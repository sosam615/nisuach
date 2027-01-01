package com.nisuach.app;

import android.Manifest;
import android.accessibilityservice.AccessibilityService;
import android.content.Intent;
import android.content.pm.PackageManager;
import android.graphics.Color;
import android.graphics.PixelFormat;
import android.graphics.Rect;
import android.graphics.drawable.GradientDrawable;
import android.os.Build;
import android.os.Bundle;
import android.os.Handler;
import android.os.Looper;
import android.provider.Settings;
import android.view.Gravity;
import android.view.MotionEvent;
import android.view.View;
import android.view.ViewConfiguration;
import android.view.WindowManager;
import android.view.accessibility.AccessibilityEvent;
import android.view.accessibility.AccessibilityNodeInfo;
import android.view.accessibility.AccessibilityWindowInfo;
import android.widget.Button;
import android.widget.LinearLayout;
import android.widget.TextView;
import android.widget.Toast;

/**
 * The floating microphone: it appears above whatever keyboard is open, in any app.
 * Tap, speak, tap again, and the text is typed into the focused box. Long press for the options.
 * Nothing is recorded, read or sent before a tap.
 */
public class BubbleService extends AccessibilityService {
    private static final int IDLE = 0, RECORDING = 1, WORKING = 2;

    private final Recorder recorder = new Recorder();
    private final Handler handler = new Handler(Looper.getMainLooper());
    private final Runnable refresh = this::refresh;

    private WindowManager windows;
    private TextView bubble;
    private WindowManager.LayoutParams where;
    private View menu;
    private int state = IDLE, keyboardTop;
    private String target = "";      // the text box we started in

    @Override
    protected void onServiceConnected() {
        windows = (WindowManager) getSystemService(WINDOW_SERVICE);
        schedule();
    }

    @Override
    public void onAccessibilityEvent(AccessibilityEvent event) { schedule(); }

    @Override
    public void onInterrupt() { }

    private void schedule() {
        handler.removeCallbacks(refresh);
        handler.postDelayed(refresh, 150);
    }

    @Override
    public boolean onUnbind(Intent intent) {
        handler.removeCallbacks(refresh);
        if (recorder.active()) recorder.stop();
        closeMenu();
        hide();
        return super.onUnbind(intent);
    }

    // ---------- showing and hiding ----------

    private void refresh() {
        Rect keyboard = null;
        for (AccessibilityWindowInfo w : getWindows()) {
            if (w.getType() != AccessibilityWindowInfo.TYPE_INPUT_METHOD) continue;
            Rect r = new Rect();
            w.getBoundsInScreen(r);
            if (r.height() > Ui.dp(this, 80)) keyboard = r;
        }
        // our own keyboard already has a microphone
        String current = Settings.Secure.getString(getContentResolver(), Settings.Secure.DEFAULT_INPUT_METHOD);
        boolean ours = current != null && current.startsWith(getPackageName() + "/");
        boolean wanted = keyboard != null && !ours && !passwordFocused();
        if (keyboard != null) keyboardTop = keyboard.top;
        if (wanted || state != IDLE) show();
        else { closeMenu(); hide(); }
    }

    private void show() {
        int size = Ui.dp(this, 58);
        int width = getResources().getDisplayMetrics().widthPixels;
        int height = getResources().getDisplayMetrics().heightPixels;
        int x = Store.prefs(this).getInt("bubble_x", width - size - Ui.dp(this, 10));
        int gap = Store.prefs(this).getInt("bubble_gap", Ui.dp(this, 10));
        int y = (keyboardTop > 0 ? keyboardTop : height / 2) - size - gap;
        x = Math.max(0, Math.min(x, width - size));
        y = Math.max(Ui.dp(this, 30), Math.min(y, height - size));

        if (bubble != null) {
            if (where.x != x || where.y != y) {
                where.x = x;
                where.y = y;
                windows.updateViewLayout(bubble, where);
            }
            return;
        }
        bubble = new TextView(this);
        bubble.setGravity(Gravity.CENTER);
        bubble.setTextColor(Color.WHITE);
        bubble.setTextSize(24);
        bubble.setContentDescription("מנסח: הכתבה");
        where = overlay(size, size);
        where.x = x;
        where.y = y;
        touch(bubble);
        paint();
        windows.addView(bubble, where);
    }

    private void hide() {
        if (bubble == null) return;
        windows.removeView(bubble);
        bubble = null;
    }

    private WindowManager.LayoutParams overlay(int w, int h) {
        WindowManager.LayoutParams p = new WindowManager.LayoutParams(w, h,
                WindowManager.LayoutParams.TYPE_ACCESSIBILITY_OVERLAY,
                WindowManager.LayoutParams.FLAG_NOT_FOCUSABLE      // the text box keeps the focus
                        | WindowManager.LayoutParams.FLAG_LAYOUT_IN_SCREEN
                        | WindowManager.LayoutParams.FLAG_LAYOUT_NO_LIMITS,
                PixelFormat.TRANSLUCENT);
        p.gravity = Gravity.TOP | Gravity.LEFT;
        return p;
    }

    private void paint() {
        if (bubble == null) return;
        GradientDrawable d = new GradientDrawable();
        d.setShape(GradientDrawable.OVAL);
        d.setColor(state == RECORDING ? Ui.RED : state == WORKING ? Color.rgb(176, 122, 30) : Ui.ACCENT);
        d.setStroke(Ui.dp(this, 2), Color.WHITE);
        bubble.setBackground(d);
        bubble.setText(state == RECORDING ? "■" : state == WORKING ? "…" : "🎤");
    }

    private void set(int s) {
        state = s;
        paint();
        if (s == IDLE) schedule();
    }

    private void touch(View view) {
        int slop = ViewConfiguration.get(this).getScaledTouchSlop();
        float[] down = new float[2];
        int[] start = new int[2];
        boolean[] moved = new boolean[1], held = new boolean[1];
        Runnable longPress = () -> { held[0] = true; openMenu(); };
        view.setOnTouchListener((v, e) -> {
            switch (e.getActionMasked()) {
                case MotionEvent.ACTION_DOWN:
                    down[0] = e.getRawX();
                    down[1] = e.getRawY();
                    start[0] = where.x;
                    start[1] = where.y;
                    moved[0] = held[0] = false;
                    handler.postDelayed(longPress, ViewConfiguration.getLongPressTimeout());
                    return true;
                case MotionEvent.ACTION_MOVE:
                    float dx = e.getRawX() - down[0], dy = e.getRawY() - down[1];
                    if (!moved[0] && Math.hypot(dx, dy) < slop) return true;
                    moved[0] = true;
                    handler.removeCallbacks(longPress);
                    where.x = start[0] + (int) dx;
                    where.y = start[1] + (int) dy;
                    if (bubble != null) windows.updateViewLayout(bubble, where);
                    return true;
                case MotionEvent.ACTION_UP:
                    handler.removeCallbacks(longPress);
                    if (moved[0]) {
                        int gap = keyboardTop > 0 ? keyboardTop - where.y - where.height : 0;
                        Store.prefs(this).edit().putInt("bubble_x", where.x).putInt("bubble_gap", gap).apply();
                    } else if (!held[0]) tap();
                    return true;
                case MotionEvent.ACTION_CANCEL:
                    handler.removeCallbacks(longPress);
                    return true;
                default:
                    return false;
            }
        });
    }

    // ---------- the options (long press) ----------

    private void openMenu() {
        closeMenu();
        if (state != IDLE) return;
        LinearLayout panel = new LinearLayout(this);
        panel.setOrientation(LinearLayout.VERTICAL);
        panel.setLayoutDirection(View.LAYOUT_DIRECTION_RTL);
        panel.setBackground(Ui.box(this, Ui.BG, Ui.LINE, 16));
        int p = Ui.dp(this, 10);
        panel.setPadding(p, p, p, p);
        panel.addView(Ui.label(this, "מה לכתוב כשאני מדבר?", 14, Ui.MUTED));
        String mode = Store.get(this, "bubble_mode", "clean");
        String[][] modes = {{"clean", "כמו שאמרתי (מנוקה)"}, {"en", "מנוסח באנגלית"}, {"he", "מנוסח בעברית"}};
        for (String[] m : modes) {
            boolean on = m[0].equals(mode);
            add(panel, (on ? "✓ " : "") + m[1], on, () -> Store.put(this, "bubble_mode", m[0]));
        }
        add(panel, "✎ נסח את מה שבתיבה", false, this::rewriteField);
        add(panel, "סגור", false, () -> { });

        WindowManager.LayoutParams lp = overlay(Ui.dp(this, 250), WindowManager.LayoutParams.WRAP_CONTENT);
        lp.gravity = Gravity.CENTER;
        menu = panel;
        windows.addView(menu, lp);
    }

    private void add(LinearLayout panel, String text, boolean on, Runnable action) {
        Button b = Ui.button(this, text, on);
        b.setOnClickListener(v -> {
            closeMenu();
            action.run();
        });
        LinearLayout.LayoutParams lp = new LinearLayout.LayoutParams(-1, Ui.dp(this, 46));
        lp.topMargin = Ui.dp(this, 6);
        panel.addView(b, lp);
    }

    private void closeMenu() {
        if (menu == null) return;
        windows.removeView(menu);
        menu = null;
    }

    // ---------- dictation ----------

    private void tap() {
        if (menu != null) { closeMenu(); return; }
        if (state == WORKING) return;
        if (state == IDLE) start();
        else finish();
    }

    private void start() {
        if (passwordFocused()) { say("לא מקליטים בשדה סיסמה"); return; }
        if (checkSelfPermission(Manifest.permission.RECORD_AUDIO) != PackageManager.PERMISSION_GRANTED) {
            startActivity(new Intent(this, MainActivity.class).addFlags(Intent.FLAG_ACTIVITY_NEW_TASK).putExtra("askMic", true));
            return;
        }
        target = fieldKey();
        if (!recorder.start()) { say("לא הצלחתי לפתוח את המיקרופון"); return; }
        set(RECORDING);
    }

    private void finish() {
        byte[] wav = recorder.stop();
        if (wav == null) { set(IDLE); say("ההקלטה קצרה מדי"); return; }
        if (recorder.silent()) { set(IDLE); say("לא נקלט קול. אם זה חוזר, בדוק שהמיקרופון מאושר למנסח."); return; }
        set(WORKING);
        String mode = Store.get(this, "bubble_mode", "clean");
        Ai.dictate(this, wav, mode, Prompts.targetFor(packageName()), (text, error) -> {
            set(IDLE);
            if (error != null) { say(error); return; }
            if (text.isEmpty()) { say("לא שמעתי דיבור"); return; }
            if (!target.equals(fieldKey()) || passwordFocused() || !insert(text)) {
                Ui.copy(this, text);
                say("הטקסט הועתק. הדבק אותו בתיבה.");
            }
        });
    }

    // ---------- the focused text box ----------

    private AccessibilityNodeInfo focused() {
        AccessibilityNodeInfo n = findFocus(AccessibilityNodeInfo.FOCUS_INPUT);
        return n != null && n.isEditable() ? n : null;
    }

    private boolean passwordFocused() {
        AccessibilityNodeInfo n = findFocus(AccessibilityNodeInfo.FOCUS_INPUT);
        if (n != null && n.isPassword()) return true;
        return Build.VERSION.SDK_INT >= 33 && Typing.password(this);
    }

    private String packageName() {
        AccessibilityNodeInfo n = findFocus(AccessibilityNodeInfo.FOCUS_INPUT);
        return n == null || n.getPackageName() == null ? "" : n.getPackageName().toString();
    }

    private String fieldKey() {
        if (Build.VERSION.SDK_INT >= 33) {
            String k = Typing.key(this);
            if (k != null) return k;
        }
        AccessibilityNodeInfo n = focused();
        return n == null ? "" : n.getPackageName() + "/" + n.getViewIdResourceName() + "/" + n.getWindowId();
    }

    /** Types into the focused box. false when there is no box we can write to. */
    private boolean insert(String text) {
        // Android 13+: type like a keyboard does, which works in nearly every app
        if (Build.VERSION.SDK_INT >= 33 && Typing.commit(this, text)) return true;
        AccessibilityNodeInfo n = focused();
        if (n == null) return false;
        Ui.copy(this, text);
        if (n.performAction(AccessibilityNodeInfo.ACTION_PASTE)) return true;
        String old = n.isShowingHintText() || n.getText() == null ? "" : n.getText().toString();
        return setText(n, old + (old.isEmpty() || old.endsWith(" ") ? "" : " ") + text);
    }

    private static boolean setText(AccessibilityNodeInfo n, String text) {
        Bundle b = new Bundle();
        b.putCharSequence(AccessibilityNodeInfo.ACTION_ARGUMENT_SET_TEXT_CHARSEQUENCE, text);
        return n.performAction(AccessibilityNodeInfo.ACTION_SET_TEXT, b);
    }

    private String fieldText() {
        if (Build.VERSION.SDK_INT >= 33) {
            String t = Typing.read(this);
            if (t != null) return t;
        }
        AccessibilityNodeInfo n = focused();
        if (n == null || n.isShowingHintText() || n.getText() == null) return "";
        return n.getText().toString();
    }

    private void rewriteField() {
        if (passwordFocused()) { say("לא שולחים שדה סיסמה"); return; }
        String draft = fieldText();
        if (draft.trim().isEmpty()) { say("אין טקסט בתיבה"); return; }
        if (draft.length() > 6000) { say("הטקסט ארוך מדי"); return; }
        String mode = Store.get(this, "bubble_mode", "clean");
        String lang = "clean".equals(mode) ? Store.get(this, "lang", "en") : mode;
        String here = fieldKey();
        set(WORKING);
        Ai.write(this, Prompts.compose(Prompts.targetFor(packageName()), lang, "", draft, true), (text, error) -> {
            set(IDLE);
            if (error != null) { say(error); return; }
            boolean same = here.equals(fieldKey()) && draft.equals(fieldText());
            if (same && replace(draft, text)) return;
            Ui.copy(this, text);
            say("הניסוח הועתק. הדבק אותו בתיבה.");
        });
    }

    private boolean replace(String old, String text) {
        if (Build.VERSION.SDK_INT >= 33 && Typing.replaceAll(this, old, text)) return true;
        AccessibilityNodeInfo n = focused();
        return n != null && setText(n, text);
    }

    private void say(String text) { Toast.makeText(this, text, Toast.LENGTH_LONG).show(); }
}
