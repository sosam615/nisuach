package com.nisuach.app;

import android.content.ClipData;
import android.content.ClipboardManager;
import android.content.Context;
import android.graphics.Color;
import android.graphics.drawable.GradientDrawable;
import android.view.Gravity;
import android.view.View;
import android.widget.Button;
import android.widget.LinearLayout;
import android.widget.TextView;

final class Ui {
    static final int ACCENT = Color.rgb(31, 95, 108);
    static final int BG = Color.rgb(247, 246, 242);
    static final int INK = Color.rgb(32, 38, 40);
    static final int MUTED = Color.rgb(110, 118, 120);
    static final int RED = Color.rgb(150, 52, 44);
    static final int LINE = Color.rgb(214, 212, 204);

    static int dp(Context c, int v) { return Math.round(v * c.getResources().getDisplayMetrics().density); }

    static GradientDrawable box(Context c, int fill, int stroke, int radius) {
        GradientDrawable d = new GradientDrawable();
        d.setColor(fill);
        d.setCornerRadius(dp(c, radius));
        d.setStroke(dp(c, 1), stroke);
        return d;
    }

    static Button button(Context c, String text, boolean primary) {
        Button b = new Button(c);
        b.setText(text);
        b.setAllCaps(false);
        b.setTextSize(15);
        paint(b, primary ? ACCENT : Color.WHITE, primary ? Color.WHITE : INK);
        b.setStateListAnimator(null);
        return b;
    }

    static void paint(Button b, int fill, int text) {
        b.setBackground(box(b.getContext(), fill, fill == Color.WHITE ? LINE : fill, 12));
        b.setTextColor(text);
    }

    static TextView label(Context c, String text, int size, int color) {
        TextView t = new TextView(c);
        t.setText(text);
        t.setTextSize(size);
        t.setTextColor(color);
        t.setPadding(0, dp(c, 4), 0, dp(c, 4));
        return t;
    }

    static LinearLayout row(Context c, View... views) {
        LinearLayout r = new LinearLayout(c);
        r.setGravity(Gravity.CENTER_VERTICAL);
        for (View v : views) {
            LinearLayout.LayoutParams p = new LinearLayout.LayoutParams(0, dp(c, 48), 1);
            p.setMargins(dp(c, 3), dp(c, 3), dp(c, 3), dp(c, 3));
            r.addView(v, p);
        }
        return r;
    }

    static void copy(Context c, String text) {
        ((ClipboardManager) c.getSystemService(Context.CLIPBOARD_SERVICE)).setPrimaryClip(ClipData.newPlainText("nisuach", text));
    }
}
