package com.nisuach.app;

import android.Manifest;
import android.app.Activity;
import android.content.ActivityNotFoundException;
import android.content.ComponentName;
import android.content.Intent;
import android.content.pm.PackageManager;
import android.graphics.Color;
import android.net.Uri;
import android.os.Bundle;
import android.provider.Settings;
import android.text.InputType;
import android.view.View;
import android.view.inputmethod.InputMethodManager;
import android.widget.ArrayAdapter;
import android.widget.Button;
import android.widget.EditText;
import android.widget.LinearLayout;
import android.widget.ScrollView;
import android.widget.Spinner;
import android.widget.TextView;
import android.widget.Toast;

/** Compose screen + settings. */
public class MainActivity extends Activity {
    private final Recorder recorder = new Recorder();
    private EditText input;
    private Button mic, go, en, he, geminiChip, routerChip;
    private TextView status, bubbleState;
    private LinearLayout bubbleSteps;
    private LinearLayout results;
    private Spinner target, style;
    private String lang, provider;

    @Override
    protected void onCreate(Bundle saved) {
        super.onCreate(saved);
        lang = Store.get(this, "lang", "en");
        provider = Store.get(this, "provider", "gemini");

        ScrollView scroll = new ScrollView(this);
        scroll.setBackgroundColor(Ui.BG);
        scroll.setFitsSystemWindows(true);
        LinearLayout root = new LinearLayout(this);
        root.setOrientation(LinearLayout.VERTICAL);
        root.setLayoutDirection(View.LAYOUT_DIRECTION_RTL);
        int p = Ui.dp(this, 16);
        root.setPadding(p, p, p, p);
        scroll.addView(root);

        root.addView(Ui.label(this, "מנסח", 26, Ui.ACCENT));
        root.addView(Ui.label(this, "מה לכתוב? טיוטה בעברית, או בקשה כמו \"תענה לו שאני מגיע מחר\"", 13, Ui.MUTED));
        bubbleSetup(root);

        input = field("", false);
        input.setMinLines(3);
        input.setInputType(InputType.TYPE_CLASS_TEXT | InputType.TYPE_TEXT_FLAG_MULTI_LINE);
        root.addView(input);

        target = spinner(Prompts.TARGETS);
        style = spinner(Prompts.STYLE_LABELS);
        root.addView(Ui.row(this, target, style));

        en = Ui.button(this, "אנגלית", false);
        he = Ui.button(this, "עברית", false);
        en.setOnClickListener(v -> setLang("en"));
        he.setOnClickListener(v -> setLang("he"));
        root.addView(Ui.row(this, en, he));

        mic = Ui.button(this, "הכתב", false);
        mic.setOnClickListener(v -> dictate());
        go = Ui.button(this, "כתוב", true);
        go.setOnClickListener(v -> write());
        root.addView(Ui.row(this, go, mic));

        status = Ui.label(this, "", 13, Ui.MUTED);
        root.addView(status);
        results = new LinearLayout(this);
        results.setOrientation(LinearLayout.VERTICAL);
        root.addView(results);

        settings(root);
        setContentView(scroll);
        setLang(lang);
        setProvider(provider);

        Intent in = getIntent();
        if (Intent.ACTION_SEND.equals(in.getAction()) && in.getStringExtra(Intent.EXTRA_TEXT) != null)
            input.setText(in.getStringExtra(Intent.EXTRA_TEXT));
        if (in.getBooleanExtra("askMic", false)) askMic();
    }

    /** The floating button that works inside other apps. */
    private void bubbleSetup(LinearLayout root) {
        LinearLayout box = new LinearLayout(this);
        box.setOrientation(LinearLayout.VERTICAL);
        box.setBackground(Ui.box(this, Color.WHITE, Ui.ACCENT, 14));
        int p = Ui.dp(this, 12);
        box.setPadding(p, p, p, p);
        LinearLayout.LayoutParams lp = new LinearLayout.LayoutParams(-1, -2);
        lp.setMargins(0, Ui.dp(this, 8), 0, Ui.dp(this, 12));
        root.addView(box, lp);

        box.addView(Ui.label(this, "🎤 כפתור צף: להכתיב בתוך כל אפליקציה", 17, Ui.ACCENT));
        bubbleState = Ui.label(this, "", 13, Ui.INK);
        box.addView(bubbleState);

        bubbleSteps = new LinearLayout(this);
        bubbleSteps.setOrientation(LinearLayout.VERTICAL);
        Button allow = Ui.button(this, "1. אשר מיקרופון", false);
        allow.setOnClickListener(v -> askMic());
        Button enable = Ui.button(this, "2. הפעל את \"מנסח – כפתור צף\"", true);
        enable.setOnClickListener(v -> startActivity(new Intent(Settings.ACTION_ACCESSIBILITY_SETTINGS)));
        Button unlock = Ui.button(this, "כתוב \"הגדרה מוגבלת\"? לחץ כאן", false);
        unlock.setOnClickListener(v -> startActivity(new Intent(Settings.ACTION_APPLICATION_DETAILS_SETTINGS,
                Uri.parse("package:" + getPackageName()))));
        bubbleSteps.addView(Ui.row(this, allow));
        bubbleSteps.addView(Ui.row(this, enable));
        bubbleSteps.addView(Ui.row(this, unlock));
        bubbleSteps.addView(Ui.label(this, "אם אנדרואיד חוסם: במסך \"פרטי האפליקציה\" לוחצים על ⋮ למעלה, בוחרים \"אפשר הגדרות "
                + "מוגבלות\", וחוזרים לשלב 2. כדי לכתוב בתיבה השירות צריך גישה למסך; מנסח משתמש בה רק כשלוחצים על הכפתור.", 12, Ui.MUTED));
        box.addView(bubbleSteps);
    }

    @Override
    protected void onResume() {
        super.onResume();
        showBubbleState();
    }

    private void showBubbleState() {
        String enabled = Settings.Secure.getString(getContentResolver(), Settings.Secure.ENABLED_ACCESSIBILITY_SERVICES);
        boolean on = enabled != null && enabled.contains(new ComponentName(this, BubbleService.class).flattenToString());
        bubbleSteps.setVisibility(on && micAllowed() ? View.GONE : View.VISIBLE);
        bubbleState.setText(on && micAllowed()
                ? "✓ פעיל. פתח וואטסאפ או כל אפליקציה ולחץ בתיבת טקסט: הכפתור יופיע מעל המקלדת. לחיצה – דבר – לחיצה. לחיצה ארוכה – אפשרויות."
                : "כפתור קטן שמופיע מעל המקלדת שלך, בכל אפליקציה.");
    }

    @Override
    public void onRequestPermissionsResult(int code, String[] permissions, int[] results) {
        super.onRequestPermissionsResult(code, permissions, results);
        showBubbleState();
    }

    private void settings(LinearLayout root) {
        root.addView(Ui.label(this, "מקלדת מנסח – הכתבה וניסוח בתוך וואטסאפ, מייל ועוד", 17, Ui.INK));
        Button enable = Ui.button(this, "1. הפעל את המקלדת", false);
        enable.setOnClickListener(v -> startActivity(new Intent(Settings.ACTION_INPUT_METHOD_SETTINGS)));
        Button allow = Ui.button(this, "2. אשר מיקרופון", false);
        allow.setOnClickListener(v -> askMic());
        Button pick = Ui.button(this, "3. בחר מקלדת", false);
        pick.setOnClickListener(v -> ((InputMethodManager) getSystemService(INPUT_METHOD_SERVICE)).showInputMethodPicker());
        for (Button b : new Button[]{enable, allow, pick}) root.addView(Ui.row(this, b));

        root.addView(Ui.label(this, "מנוע ומפתח (המפתח נשמר מוצפן בטלפון)", 17, Ui.INK));
        geminiChip = Ui.button(this, "Gemini", false);
        routerChip = Ui.button(this, "OpenRouter", false);
        geminiChip.setOnClickListener(v -> setProvider("gemini"));
        routerChip.setOnClickListener(v -> setProvider("openrouter"));
        root.addView(Ui.row(this, geminiChip, routerChip));

        root.addView(Ui.label(this, "מפתח Gemini (חובה להכתבה)" + saved("gemini_key"), 13, Ui.MUTED));
        Button getGemini = Ui.button(this, "קבלת מפתח API חינם (Google)", false);
        getGemini.setOnClickListener(v -> open("https://aistudio.google.com/apikey"));
        root.addView(Ui.row(this, getGemini));
        root.addView(Ui.label(this, "נכנסים עם חשבון Google, לוחצים Create API key, מעתיקים ומדביקים כאן. בלי כרטיס אשראי.", 12, Ui.MUTED));
        EditText gk = field("", true);
        root.addView(gk);
        root.addView(Ui.label(this, "מפתח OpenRouter (לא חובה)" + saved("router_key"), 13, Ui.MUTED));
        Button getRouter = Ui.button(this, "קבלת מפתח OpenRouter (בתשלום)", false);
        getRouter.setOnClickListener(v -> open("https://openrouter.ai/keys"));
        root.addView(Ui.row(this, getRouter));
        EditText rk = field("", true);
        root.addView(rk);
        root.addView(Ui.label(this, "מודל OpenRouter (לחץ לבחירה מהרשימה, עם מחירים)", 13, Ui.MUTED));
        Button model = Ui.button(this, Store.get(this, "router_model", Ai.ROUTER_DEFAULT) + "  ▾", false);
        model.setTextDirection(View.TEXT_DIRECTION_LTR);
        model.setOnClickListener(v -> ModelPicker.show(this, id -> {
            Store.put(this, "router_model", id);
            model.setText(id + "  ▾");
            if (!Store.secret(this, "router_key").isEmpty()) setProvider("openrouter");
        }));
        root.addView(Ui.row(this, model));

        Button save = Ui.button(this, "שמור ובדוק", true);
        TextView result = Ui.label(this, "", 13, Ui.MUTED);
        save.setOnClickListener(v -> {
            try {
                if (gk.length() > 0) Store.saveSecret(this, "gemini_key", gk.getText().toString().trim());
                if (rk.length() > 0) Store.saveSecret(this, "router_key", rk.getText().toString().trim());
                gk.setText("");
                rk.setText("");
                result.setText("בודק...");
                Ai.write(this, "Reply with the single word OK.", (t, err) ->
                        result.setText(err == null ? "✓ עובד" : err));
            } catch (Exception e) {
                result.setText("לא הצלחתי לשמור: " + e.getClass().getSimpleName());
            }
        });
        root.addView(Ui.row(this, save));
        root.addView(result);
        root.addView(Ui.label(this, "הטקסט וההקלטה נשלחים לשירות שבחרת. במפתח Gemini חינמי גוגל רשאית להשתמש בתוכן.", 12, Ui.MUTED));
    }

    private void open(String url) {
        try {
            startActivity(new Intent(Intent.ACTION_VIEW, Uri.parse(url)));
        } catch (ActivityNotFoundException e) {
            Toast.makeText(this, "לא נמצא דפדפן. הכתובת: " + url, Toast.LENGTH_LONG).show();
        }
    }

    private String saved(String name) { return Store.secret(this, name).isEmpty() ? "" : " – ✓ שמור"; }

    private EditText field(String text, boolean secret) {
        EditText e = new EditText(this);
        e.setText(text);
        e.setTextSize(16);
        e.setTextColor(Ui.INK);
        e.setBackground(Ui.box(this, Color.WHITE, Ui.LINE, 12));
        int p = Ui.dp(this, 12);
        e.setPadding(p, p, p, p);
        e.setInputType(secret ? InputType.TYPE_CLASS_TEXT | InputType.TYPE_TEXT_VARIATION_PASSWORD : InputType.TYPE_CLASS_TEXT);
        return e;
    }

    private Spinner spinner(String[] items) {
        Spinner s = new Spinner(this);
        ArrayAdapter<String> a = new ArrayAdapter<>(this, android.R.layout.simple_spinner_item, items);
        a.setDropDownViewResource(android.R.layout.simple_spinner_dropdown_item);
        s.setAdapter(a);
        s.setBackground(Ui.box(this, Color.WHITE, Ui.LINE, 12));
        return s;
    }

    private void chips(Button on, Button off) {
        Ui.paint(on, Ui.ACCENT, Color.WHITE);
        Ui.paint(off, Color.WHITE, Ui.INK);
    }

    private void setLang(String l) {
        lang = l;
        Store.put(this, "lang", l);
        if ("en".equals(l)) chips(en, he); else chips(he, en);
    }

    private void setProvider(String v) {
        provider = v;
        Store.put(this, "provider", v);
        if ("gemini".equals(v)) chips(geminiChip, routerChip); else chips(routerChip, geminiChip);
    }

    private boolean micAllowed() {
        return checkSelfPermission(Manifest.permission.RECORD_AUDIO) == PackageManager.PERMISSION_GRANTED;
    }

    private void askMic() {
        if (micAllowed()) Toast.makeText(this, "המיקרופון מאושר", Toast.LENGTH_SHORT).show();
        else requestPermissions(new String[]{Manifest.permission.RECORD_AUDIO}, 1);
    }

    private void dictate() {
        if (!recorder.active()) {
            if (!micAllowed()) { askMic(); return; }
            if (!recorder.start()) { status.setText("לא הצלחתי לפתוח את המיקרופון"); return; }
            mic.setText("סיים הקלטה");
            Ui.paint(mic, Ui.RED, Color.WHITE);
            status.setText("● מקליט...");
            return;
        }
        byte[] wav = recorder.stop();
        mic.setText("הכתב");
        Ui.paint(mic, Color.WHITE, Ui.INK);
        if (wav == null) { status.setText("ההקלטה קצרה מדי"); return; }
        status.setText("מתמלל...");
        Ai.transcribe(this, wav, (text, error) -> {
            if (error != null) { status.setText(error); return; }
            if (text.isEmpty()) { status.setText("לא שמעתי דיבור"); return; }
            String old = input.getText().toString();
            input.append((old.isEmpty() || old.endsWith(" ") ? "" : " ") + text);
            status.setText("✓ הוכתב");
        });
    }

    private void write() {
        String request = input.getText().toString().trim();
        if (request.isEmpty()) { status.setText("כתוב או הכתב משהו קודם"); return; }
        status.setText("כותב...");
        go.setEnabled(false);
        results.removeAllViews();
        Ai.write(this, Prompts.compose(target.getSelectedItemPosition(), lang,
                Prompts.STYLE_KEYS[style.getSelectedItemPosition()], request, false), (text, error) -> {
            go.setEnabled(true);
            if (error != null) { status.setText(error); return; }
            status.setText("");
            for (String version : Prompts.split(text)) card(version);
        });
    }

    private void card(String text) {
        TextView t = Ui.label(this, text, 16, Ui.INK);
        t.setTextIsSelectable(true);
        t.setTextDirection(View.TEXT_DIRECTION_FIRST_STRONG);
        t.setBackground(Ui.box(this, Color.WHITE, Ui.LINE, 12));
        int p = Ui.dp(this, 12);
        t.setPadding(p, p, p, p);
        results.addView(t);
        Button copy = Ui.button(this, "העתק", false);
        copy.setOnClickListener(v -> { Ui.copy(this, text); status.setText("✓ הועתק"); });
        Button share = Ui.button(this, "שתף", false);
        share.setOnClickListener(v -> startActivity(Intent.createChooser(
                new Intent(Intent.ACTION_SEND).setType("text/plain").putExtra(Intent.EXTRA_TEXT, text), "שתף")));
        results.addView(Ui.row(this, copy, share));
    }

    @Override
    protected void onStop() {
        super.onStop();
        if (recorder.active()) {
            recorder.stop();
            mic.setText("הכתב");
            Ui.paint(mic, Color.WHITE, Ui.INK);
            status.setText("");
        }
    }
}
