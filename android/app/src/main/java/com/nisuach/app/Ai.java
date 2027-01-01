package com.nisuach.app;

import android.content.Context;
import android.os.Handler;
import android.os.Looper;
import android.util.Base64;

import org.json.JSONArray;
import org.json.JSONObject;

import java.io.ByteArrayOutputStream;
import java.io.InputStream;
import java.io.OutputStream;
import java.net.HttpURLConnection;
import java.net.URL;
import java.nio.charset.StandardCharsets;
import java.util.ArrayList;
import java.util.List;
import java.util.concurrent.ExecutorService;
import java.util.concurrent.Executors;

/** HTTPS calls to Gemini or OpenRouter with the user's own key. Speech to text always uses Gemini. */
final class Ai {
    static final String GEMINI_DEFAULT = "gemini-3.5-flash-lite";
    static final String ROUTER_DEFAULT = "qwen/qwen4-35b-a3b";

    interface Done { void result(String text, String error); }

    private static final ExecutorService pool = Executors.newCachedThreadPool();
    private static final Handler main = new Handler(Looper.getMainLooper());

    private interface Work { String run() throws Exception; }

    private static void async(Work w, Done done) {
        pool.execute(() -> {
            String text = null, error = null;
            try { text = w.run(); }
            catch (Exception e) { error = e.getMessage() == null ? "אין חיבור" : e.getMessage(); }
            String t = text, err = error;
            main.post(() -> done.result(t, err));
        });
    }

    static void write(Context c, String prompt, Done done) {
        Context app = c.getApplicationContext();
        async(() -> "openrouter".equals(Store.get(app, "provider", "gemini"))
                ? openRouter(app, prompt) : gemini(app, Prompts.SYSTEM, prompt, null), done);
    }

    static void transcribe(Context c, byte[] wav, Done done) {
        Context app = c.getApplicationContext();
        async(() -> gemini(app,
                "You are a speech-to-text transcriber for an Israeli who speaks Hebrew and English, often mixing both.",
                "Transcribe the audio exactly as spoken. Write Hebrew words in Hebrew letters and English words in English letters "
                + "(do not translate). Add natural punctuation. Output only the transcript. If nobody is speaking, output nothing.", wav), done);
    }

    /** OpenRouter's public model list (no key needed), as the raw JSON. */
    static void routerModels(Done done) {
        async(() -> {
            HttpURLConnection h = (HttpURLConnection) new URL("https://openrouter.ai/api/v1/models").openConnection();
            try {
                h.setConnectTimeout(10000);
                h.setReadTimeout(30000);
                if (h.getResponseCode() != 200) throw new Exception("HTTP " + h.getResponseCode());
                try (InputStream in = h.getInputStream()) { return readAll(in); }
            } finally {
                h.disconnect();
            }
        }, done);
    }

    private static String readAll(InputStream in) throws Exception {
        ByteArrayOutputStream bytes = new ByteArrayOutputStream();
        byte[] buf = new byte[8192];
        for (int n; (n = in.read(buf)) > 0; ) bytes.write(buf, 0, n);
        return new String(bytes.toByteArray(), StandardCharsets.UTF_8);
    }

    /** Speech from the floating button: cleaned up as spoken ("clean"), or written out in English ("en") or Hebrew ("he"). */
    static void dictate(Context c, byte[] wav, String mode, int target, Done done) {
        Context app = c.getApplicationContext();
        boolean clean = !"en".equals(mode) && !"he".equals(mode);
        String system = clean ? "You turn speech into typed text for an Israeli who speaks Hebrew and English, often mixing both."
                              : Prompts.SYSTEM;
        String task = clean
                ? "Write down what the speaker means to type. Hebrew words in Hebrew letters and English words in English letters; do not "
                  + "translate. Remove filler words, repetitions and false starts, apply the speaker's own corrections, and punctuate. "
                  + "Add nothing. Output only the text. If nobody is speaking, output nothing."
                : "The audio is the user dictating a message, in Hebrew and/or English. Write it as polished, natural "
                  + ("en".equals(mode) ? "English" : "modern Hebrew") + ", in their own voice, for " + Prompts.target(target)
                  + " Do not answer it and add no facts. Output only the message. If nobody is speaking, output nothing.";
        async(() -> gemini(app, system, task, wav), done);
    }

    private static String gemini(Context c, String system, String message, byte[] wav) throws Exception {
        String key = Store.secret(c, "gemini_key");
        if (key.isEmpty()) throw new Exception("לא הוגדר מפתח Gemini. פתח את אפליקציית מנסח והדבק אותו.");

        JSONArray parts = new JSONArray();
        if (wav != null)
            parts.put(new JSONObject().put("inlineData", new JSONObject().put("mimeType", "audio/wav")
                    .put("data", Base64.encodeToString(wav, Base64.NO_WRAP))));
        parts.put(new JSONObject().put("text", message));
        String body = new JSONObject()
                .put("systemInstruction", new JSONObject().put("parts", new JSONArray().put(new JSONObject().put("text", system))))
                .put("contents", new JSONArray().put(new JSONObject().put("role", "user").put("parts", parts)))
                .toString();

        List<String> models = new ArrayList<>();
        models.add(Store.get(c, "gemini_model", GEMINI_DEFAULT));
        for (String m : new String[]{GEMINI_DEFAULT, "gemini-3.8-flash", "gemini-4-hydrogen"})
            if (!models.contains(m)) models.add(m);

        Exception last = null;
        for (String model : models) {
            String[] r = post("https://generativelanguage.googleapis.com/v1beta/models/" + model + ":generateContent",
                    "x-goog-api-key", key, body);
            int code = Integer.parseInt(r[0]);
            if (code == 200) {
                JSONArray candidates = new JSONObject(r[1]).optJSONArray("candidates");
                if (candidates == null || candidates.length() == 0) return "";
                JSONObject content = candidates.getJSONObject(0).optJSONObject("content");
                JSONArray out = content == null ? null : content.optJSONArray("parts");
                StringBuilder sb = new StringBuilder();
                for (int i = 0; out != null && i < out.length(); i++) {
                    JSONObject p = out.getJSONObject(i);
                    if (!p.optBoolean("thought")) sb.append(p.optString("text"));
                }
                return sb.toString().trim();
            }
            if (code == 401 || code == 403 || (code == 400 && r[1].contains("API key"))) throw new Exception("מפתח Gemini לא התקבל");
            last = new Exception(code == 429 ? "נגמרה המכסה החינמית לרגע. נסה שוב בעוד דקה." : "שגיאה מ-Gemini (" + code + ")");
            if (code != 404 && code != 429 && code < 500) break;
        }
        throw last;
    }

    private static String openRouter(Context c, String prompt) throws Exception {
        String key = Store.secret(c, "router_key");
        if (key.isEmpty()) throw new Exception("לא הוגדר מפתח OpenRouter. פתח את אפליקציית מנסח והדבק אותו.");
        JSONObject body = new JSONObject()
                .put("model", Store.get(c, "router_model", ROUTER_DEFAULT))
                .put("max_tokens", 4000)
                .put("provider", new JSONObject().put("data_collection", "deny"))
                .put("messages", new JSONArray()
                        .put(new JSONObject().put("role", "system").put("content", Prompts.SYSTEM))
                        .put(new JSONObject().put("role", "user").put("content", prompt)));
        String[] r = post("https://openrouter.ai/api/v1/chat/completions", "Authorization", "Bearer " + key, body.toString());
        int code = Integer.parseInt(r[0]);
        if (code == 401 || code == 402) throw new Exception("מפתח OpenRouter לא התקבל או שאין יתרה");
        if (code != 200) throw new Exception("שגיאה מ-OpenRouter (" + code + ")");
        String text = new JSONObject(r[1]).getJSONArray("choices").getJSONObject(0).getJSONObject("message").optString("content").trim();
        if (text.isEmpty()) throw new Exception("המודל לא החזיר טקסט");
        return text;
    }

    /** returns {status code, body} */
    private static String[] post(String url, String header, String value, String body) throws Exception {
        HttpURLConnection h = (HttpURLConnection) new URL(url).openConnection();
        try {
            h.setRequestMethod("POST");
            h.setConnectTimeout(10000);
            h.setReadTimeout(45000);
            h.setDoOutput(true);
            h.setRequestProperty("Content-Type", "application/json; charset=utf-8");
            h.setRequestProperty(header, value);
            try (OutputStream o = h.getOutputStream()) { o.write(body.getBytes(StandardCharsets.UTF_8)); }
            int code = h.getResponseCode();
            InputStream in = code < 400 ? h.getInputStream() : h.getErrorStream();
            String text = "";
            if (in != null) {
                text = readAll(in);
                in.close();
            }
            return new String[]{String.valueOf(code), text};
        } finally {
            h.disconnect();
        }
    }
}
