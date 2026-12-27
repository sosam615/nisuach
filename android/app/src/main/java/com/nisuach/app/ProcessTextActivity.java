package com.nisuach.app;

import android.app.Activity;
import android.content.Intent;
import android.os.Bundle;
import android.widget.TextView;
import android.widget.Toast;

/** Select text in any app, tap "מנסח": the selection is rewritten and replaced. */
public class ProcessTextActivity extends Activity {
    @Override
    protected void onCreate(Bundle saved) {
        super.onCreate(saved);
        CharSequence selected = getIntent().getCharSequenceExtra(Intent.EXTRA_PROCESS_TEXT);
        if (selected == null || selected.toString().trim().isEmpty()) { finish(); return; }
        boolean readOnly = getIntent().getBooleanExtra(Intent.EXTRA_PROCESS_TEXT_READONLY, false);

        TextView t = Ui.label(this, "✎  מנסח...", 18, Ui.INK);
        int p = Ui.dp(this, 24);
        t.setPadding(p, p, p, p);
        setContentView(t);

        String prompt = Prompts.compose(0, Store.get(this, "lang", "en"), "", selected.toString(), true);
        Ai.write(this, prompt, (text, error) -> {
            if (isFinishing() || isDestroyed()) return;
            if (error != null) { t.setText(error); return; }
            if (readOnly) {
                Ui.copy(this, text);
                Toast.makeText(this, "הניסוח הועתק", Toast.LENGTH_SHORT).show();
            } else {
                setResult(RESULT_OK, new Intent().putExtra(Intent.EXTRA_PROCESS_TEXT, text));
            }
            finish();
        });
    }
}
