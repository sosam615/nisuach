package com.nisuach.app;

import android.accessibilityservice.AccessibilityService;
import android.accessibilityservice.InputMethod;
import android.annotation.TargetApi;
import android.text.InputType;
import android.view.inputmethod.EditorInfo;
import android.view.inputmethod.SurroundingText;

/** Android 13+: an accessibility service may type into the focused box the way a keyboard does. */
@TargetApi(33)
final class Typing {
    private static final int LIMIT = 8000;

    private static InputMethod.AccessibilityInputConnection connection(AccessibilityService s) {
        InputMethod im = s.getInputMethod();
        return im == null || !im.getCurrentInputStarted() ? null : im.getCurrentInputConnection();
    }

    private static EditorInfo info(AccessibilityService s) {
        InputMethod im = s.getInputMethod();
        return im == null || !im.getCurrentInputStarted() ? null : im.getCurrentInputEditorInfo();
    }

    static boolean password(AccessibilityService s) {
        EditorInfo e = info(s);
        if (e == null) return false;
        int cls = e.inputType & InputType.TYPE_MASK_CLASS, var = e.inputType & InputType.TYPE_MASK_VARIATION;
        return (cls == InputType.TYPE_CLASS_TEXT && (var == InputType.TYPE_TEXT_VARIATION_PASSWORD
                    || var == InputType.TYPE_TEXT_VARIATION_WEB_PASSWORD || var == InputType.TYPE_TEXT_VARIATION_VISIBLE_PASSWORD))
                || (cls == InputType.TYPE_CLASS_NUMBER && var == InputType.TYPE_NUMBER_VARIATION_PASSWORD);
    }

    /** Which box is focused, or null when Android did not tell us. */
    static String key(AccessibilityService s) {
        EditorInfo e = info(s);
        return e == null || e.inputType == InputType.TYPE_NULL ? null : e.packageName + "/" + e.fieldId + "/" + e.inputType;
    }

    static boolean commit(AccessibilityService s, String text) {
        InputMethod.AccessibilityInputConnection c = connection(s);
        if (c == null || key(s) == null) return false;
        c.commitText(text, 1, null);
        return true;
    }

    private static SurroundingText around(AccessibilityService s) {
        InputMethod.AccessibilityInputConnection c = connection(s);
        return c == null || key(s) == null ? null : c.getSurroundingText(LIMIT, LIMIT, 0);
    }

    /** All the text in the box, or null when the app does not hand it over. */
    static String read(AccessibilityService s) {
        SurroundingText t = around(s);
        return t == null ? null : t.getText().toString();
    }

    static boolean replaceAll(AccessibilityService s, String old, String text) {
        SurroundingText t = around(s);
        if (t == null || !old.equals(t.getText().toString())) return false;
        InputMethod.AccessibilityInputConnection c = connection(s);
        int from = Math.max(0, t.getOffset());
        c.setSelection(from, from + old.length());
        c.commitText(text, 1, null);
        return true;
    }
}
