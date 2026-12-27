package com.nisuach.app;

import android.app.Activity;
import android.app.AlertDialog;
import android.text.Editable;
import android.text.TextWatcher;
import android.view.View;
import android.view.ViewGroup;
import android.widget.ArrayAdapter;
import android.widget.EditText;
import android.widget.LinearLayout;
import android.widget.ListView;
import android.widget.TextView;

import org.json.JSONArray;
import org.json.JSONObject;

import java.io.BufferedReader;
import java.io.InputStreamReader;
import java.nio.charset.StandardCharsets;
import java.util.ArrayList;
import java.util.Collections;
import java.util.HashMap;
import java.util.List;
import java.util.Locale;
import java.util.Map;

/** A searchable list of OpenRouter's models with estimated prices and the saved benchmark times. */
final class ModelPicker {

    interface Picked { void model(String id); }

    static final class Model {
        final String id;
        final double per1000;     // dollars for 1,000 rewrites (same estimate as the Windows app)
        final boolean vision;

        Model(String id, double per1000, boolean vision) {
            this.id = id;
            this.per1000 = per1000;
            this.vision = vision;
        }
    }

    /** Paid text models, cheapest first. Free ones are left out: they need providers that may keep the content,
     *  and the app always asks for providers that don't. */
    static List<Model> parse(String json) throws Exception {
        JSONArray data = new JSONObject(json).getJSONArray("data");
        List<Model> list = new ArrayList<>();
        for (int i = 0; i < data.length(); i++) {
            JSONObject m = data.getJSONObject(i);
            String id = m.optString("id");
            if (id.isEmpty() || id.endsWith(":batch") || id.startsWith("scaledown/")) continue;
            JSONObject arch = m.optJSONObject("architecture"), price = m.optJSONObject("pricing");
            if (arch == null || price == null) continue;
            JSONArray out = arch.optJSONArray("output_modalities");
            if (out == null || out.length() != 1 || !"text".equals(out.optString(0))) continue;
            double in = price.optDouble("prompt", -1), completion = price.optDouble("completion", -1);
            if (!(in >= 0 && completion >= 0) || in + completion == 0) continue;
            JSONArray inputs = arch.optJSONArray("input_modalities");
            boolean vision = false;
            for (int k = 0; inputs != null && k < inputs.length(); k++) vision |= "image".equals(inputs.optString(k));
            list.add(new Model(id, (2000 * in + 400 * completion) * 1000, vision));
        }
        Collections.sort(list, (a, b) -> {
            boolean ra = Ai.ROUTER_DEFAULT.equals(a.id), rb = Ai.ROUTER_DEFAULT.equals(b.id);
            if (ra != rb) return ra ? -1 : 1;
            int c = Double.compare(a.per1000, b.per1000);
            return c != 0 ? c : a.id.compareTo(b.id);
        });
        return list;
    }

    /** id -> {average seconds, "ok" or "flag"} */
    private static Map<String, String[]> bench(Activity a) {
        Map<String, String[]> map = new HashMap<>();
        try (BufferedReader r = new BufferedReader(new InputStreamReader(a.getAssets().open("bench.txt"), StandardCharsets.UTF_8))) {
            for (String line; (line = r.readLine()) != null; ) {
                String[] p = line.split("\t");
                if (p.length == 3) map.put(p[0], new String[]{p[1], p[2]});
            }
        } catch (Exception ignored) { }
        return map;
    }

    private static String describe(Model m, String[] tested) {
        String text = m.id + "\n" + String.format(Locale.US, m.per1000 < 10 ? "$%.2f" : "$%.0f", m.per1000) + " ל-1,000 ניסוחים";
        if (Ai.ROUTER_DEFAULT.equals(m.id)) text += " · מומלץ";
        if (tested != null) text += ("ok".equals(tested[1]) ? " · ✓ " : " · ⚠ בעיות בבדיקה, ") + tested[0] + " שנ׳";
        return text;
    }

    static void show(Activity a, Picked picked) {
        LinearLayout box = new LinearLayout(a);
        box.setOrientation(LinearLayout.VERTICAL);
        box.setLayoutDirection(View.LAYOUT_DIRECTION_RTL);
        int p = Ui.dp(a, 16);
        box.setPadding(p, p, p, 0);

        EditText search = new EditText(a);
        search.setHint("חיפוש: qwen, gemini, claude...");
        search.setSingleLine();
        search.setTextDirection(View.TEXT_DIRECTION_FIRST_STRONG);
        box.addView(search);
        TextView status = Ui.label(a, "טוען את רשימת המודלים...", 13, Ui.MUTED);
        box.addView(status);

        List<Model> all = new ArrayList<>(), shown = new ArrayList<>();
        Map<String, String[]> tested = bench(a);
        ArrayAdapter<Model> adapter = new ArrayAdapter<Model>(a, android.R.layout.simple_list_item_1, shown) {
            @Override
            public View getView(int position, View reuse, ViewGroup parent) {
                TextView t = (TextView) super.getView(position, reuse, parent);
                Model m = shown.get(position);
                t.setText(describe(m, tested.get(m.id)));
                t.setTextSize(14);
                t.setTextDirection(View.TEXT_DIRECTION_LTR);
                return t;
            }
        };
        ListView list = new ListView(a);
        list.setAdapter(adapter);
        box.addView(list, new LinearLayout.LayoutParams(-1, a.getResources().getDisplayMetrics().heightPixels / 2));

        AlertDialog dialog = new AlertDialog.Builder(a)
                .setTitle("בחר מודל")
                .setView(box)
                .setNegativeButton("ביטול", null)
                .setNeutralButton("השתמש בשם שהקלדתי", (d, w) -> {
                    String typed = search.getText().toString().trim();
                    if (typed.indexOf('/') > 0) picked.model(typed);
                })
                .show();

        Runnable filter = () -> {
            String q = search.getText().toString().trim().toLowerCase(Locale.ROOT);
            shown.clear();
            for (Model m : all) if (m.id.toLowerCase(Locale.ROOT).contains(q)) shown.add(m);
            adapter.notifyDataSetChanged();
            if (!all.isEmpty()) status.setText(shown.size() + " מודלים, מהזול ליקר. ✓ = נבדק בעברית ובאנגלית");
        };
        search.addTextChangedListener(new TextWatcher() {
            @Override public void beforeTextChanged(CharSequence s, int start, int count, int after) { }
            @Override public void onTextChanged(CharSequence s, int start, int before, int count) { filter.run(); }
            @Override public void afterTextChanged(Editable s) { }
        });
        list.setOnItemClickListener((parent, view, position, id) -> {
            picked.model(shown.get(position).id);
            dialog.dismiss();
        });

        Ai.routerModels((json, error) -> {
            if (!dialog.isShowing()) return;
            try {
                if (error != null) throw new Exception(error);
                all.addAll(parse(json));
                filter.run();
            } catch (Exception e) {
                status.setText("לא הצלחתי לטעון את הרשימה. בדוק את החיבור לאינטרנט ופתח שוב.");
            }
        });
    }
}
