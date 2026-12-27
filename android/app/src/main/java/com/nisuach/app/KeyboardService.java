package com.nisuach.app;

import android.Manifest;
import android.content.Intent;
import android.content.pm.PackageManager;
import android.graphics.Color;
import android.inputmethodservice.InputMethodService;
import android.text.InputType;
import android.view.KeyEvent;
import android.view.View;
import android.view.inputmethod.EditorInfo;
import android.view.inputmethod.ExtractedText;
import android.view.inputmethod.ExtractedTextRequest;
import android.view.inputmethod.InputConnection;
import android.view.inputmethod.InputMethodManager;
import android.widget.Button;
import android.widget.LinearLayout;
import android.widget.TextView;

/** A small keyboard: one big microphone, one "rewrite what I typed" button, and the keys needed around them. */
public class KeyboardService extends InputMethodService {
    private final Recorder recorder = new Recorder();
    private TextView status;
    private Button mic, rewrite, language;
    private int field;          // changes when another text box gets focus
    private boolean busy;

    @Override
    public View onCreateInputView() {
        LinearLayout root = new LinearLayout(this);
        root.setOrientation(LinearLayout.VERTICAL);
        root.setLayoutDirection(View.LAYOUT_DIRECTION_RTL);
        root.setBackgroundColor(Ui.BG);
        int p = Ui.dp(this, 8);
        root.setPadding(p, p, p, p);

        status = Ui.label(this, "", 13, Ui.MUTED);
        status.setGravity(android.view.Gravity.CENTER);
        root.addView(status);

        mic = Ui.button(this, "🎤  דבר", true);
        mic.setTextSize(22);
        mic.setOnClickListener(v -> dictate());
        LinearLayout.LayoutParams big = new LinearLayout.LayoutParams(-1, Ui.dp(this, 84));
        big.setMargins(Ui.dp(this, 3), Ui.dp(this, 3), Ui.dp(this, 3), Ui.dp(this, 3));
        root.addView(mic, big);

        rewrite = Ui.button(this, "✎ נסח את מה שכתבתי", false);
        rewrite.setOnClickListener(v -> rewrite());
        language = Ui.button(this, "", false);
        language.setOnClickListener(v -> {
            Store.put(this, "lang", "en".equals(Store.get(this, "lang", "en")) ? "he" : "en");
            showLanguage();
        });
        LinearLayout top = Ui.row(this, rewrite, language);
        ((LinearLayout.LayoutParams) rewrite.getLayoutParams()).weight = 2;
        root.addView(top);
        showLanguage();

        Button keyboard = key("⌨", v -> {
            if (!switchToPreviousInputMethod())
                ((InputMethodManager) getSystemService(INPUT_METHOD_SERVICE)).showInputMethodPicker();
        });
        Button comma = key(",", v -> type(","));
        Button space = key("רווח", v -> type(" "));
        Button dot = key(".", v -> type("."));
        Button question = key("?", v -> type("?"));
        Button back = key("⌫", v -> sendDownUpKeyEvents(KeyEvent.KEYCODE_DEL));
        Button enter = key("⏎", v -> {
            if (!sendDefaultEditorAction(true)) sendKeyChar('\n');
        });
        LinearLayout keys = Ui.row(this, keyboard, comma, space, dot, question, back, enter);
        ((LinearLayout.LayoutParams) space.getLayoutParams()).weight = 2;
        keys.setLayoutDirection(View.LAYOUT_DIRECTION_LTR);
        root.addView(keys);
        return root;
    }

    private Button key(String text, View.OnClickListener click) {
        Button b = Ui.button(this, text, false);
        b.setPadding(0, 0, 0, 0);
        b.setMinWidth(0);
        b.setMinimumWidth(0);
        b.setOnClickListener(click);
        return b;
    }

    private void showLanguage() {
        language.setText("en".equals(Store.get(this, "lang", "en")) ? "ניסוח: EN" : "ניסוח: עב");
    }

    private void type(String s) {
        InputConnection ic = getCurrentInputConnection();
        if (ic != null) ic.commitText(s, 1);
    }

    private boolean passwordField() {
        EditorInfo e = getCurrentInputEditorInfo();
        if (e == null) return false;
        int cls = e.inputType & InputType.TYPE_MASK_CLASS, var = e.inputType & InputType.TYPE_MASK_VARIATION;
        return (cls == InputType.TYPE_CLASS_TEXT && (var == InputType.TYPE_TEXT_VARIATION_PASSWORD
                    || var == InputType.TYPE_TEXT_VARIATION_WEB_PASSWORD || var == InputType.TYPE_TEXT_VARIATION_VISIBLE_PASSWORD))
                || (cls == InputType.TYPE_CLASS_NUMBER && var == InputType.TYPE_NUMBER_VARIATION_PASSWORD);
    }

    private void idleMic() {
        mic.setText("🎤  דבר");
        Ui.paint(mic, Ui.ACCENT, Color.WHITE);
    }

    private void dictate() {
        if (busy) return;
        if (!recorder.active()) {
            if (passwordField()) { status.setText("לא מקליטים בשדה סיסמה"); return; }
            if (checkSelfPermission(Manifest.permission.RECORD_AUDIO) != PackageManager.PERMISSION_GRANTED) {
                startActivity(new Intent(this, MainActivity.class).addFlags(Intent.FLAG_ACTIVITY_NEW_TASK).putExtra("askMic", true));
                return;
            }
            if (!recorder.start()) { status.setText("לא הצלחתי לפתוח את המיקרופון"); return; }
            mic.setText("■  סיים");
            Ui.paint(mic, Ui.RED, Color.WHITE);
            status.setText("מקליט... עברית או אנגלית");
            return;
        }
        byte[] wav = recorder.stop();
        idleMic();
        if (wav == null) { status.setText("ההקלטה קצרה מדי"); return; }
        status.setText("מתמלל...");
        busy = true;
        int here = field;
        Ai.transcribe(this, wav, (text, error) -> {
            busy = false;
            if (error != null) { status.setText(error); return; }
            if (text.isEmpty()) { status.setText("לא שמעתי דיבור"); return; }
            InputConnection ic = getCurrentInputConnection();
            if (here != field || ic == null) { Ui.copy(this, text); status.setText("עברת שדה – הטקסט הועתק"); return; }
            ic.commitText(text, 1);
            status.setText("✓");
        });
    }

    private String fieldText(InputConnection ic) {
        ExtractedText e = ic.getExtractedText(new ExtractedTextRequest(), 0);
        return e == null || e.text == null ? "" : e.text.toString();
    }

    private void rewrite() {
        InputConnection ic = getCurrentInputConnection();
        if (busy || ic == null) return;
        if (passwordField()) { status.setText("לא שולחים שדה סיסמה"); return; }
        CharSequence sel = ic.getSelectedText(0);
        boolean selection = sel != null && sel.length() > 0;
        String draft = selection ? sel.toString() : fieldText(ic);
        if (draft.trim().isEmpty()) { status.setText("אין טקסט בשדה"); return; }
        if (draft.length() > 6000) { status.setText("ארוך מדי – סמן קטע"); return; }
        EditorInfo info = getCurrentInputEditorInfo();
        String prompt = Prompts.compose(Prompts.targetFor(info == null ? null : info.packageName),
                Store.get(this, "lang", "en"), "", draft, true);
        status.setText("מנסח...");
        busy = true;
        int here = field;
        Ai.write(this, prompt, (text, error) -> {
            busy = false;
            if (error != null) { status.setText(error); return; }
            InputConnection now = getCurrentInputConnection();
            if (here != field || now == null) { Ui.copy(this, text); status.setText("עברת שדה – הניסוח הועתק"); return; }
            CharSequence selNow = now.getSelectedText(0);
            boolean same = selection ? selNow != null && draft.equals(selNow.toString()) : draft.equals(fieldText(now));
            if (!same) { Ui.copy(this, text); status.setText("הטקסט השתנה – הניסוח הועתק"); return; }
            now.beginBatchEdit();
            if (!selection) now.setSelection(0, draft.length());
            now.commitText(text, 1);
            now.endBatchEdit();
            status.setText("✓ נוסח");
        });
    }

    @Override
    public void onStartInput(EditorInfo attribute, boolean restarting) {
        super.onStartInput(attribute, restarting);
        if (!restarting) field++;
    }

    @Override
    public void onFinishInputView(boolean finishingInput) {
        if (recorder.active()) {
            recorder.stop();
            idleMic();
        }
        if (status != null && !busy) status.setText("");
        super.onFinishInputView(finishingInput);
    }
}
