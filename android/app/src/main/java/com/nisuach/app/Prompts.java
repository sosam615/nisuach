package com.nisuach.app;

import java.util.ArrayList;
import java.util.List;

/** The same writing rules as the Windows app (src/Prompts.cs), without the screenshot. */
final class Prompts {
    static final String[] TARGETS = {"כללי", "וואטסאפ", "מייל", "מסנג'ר", "פייסבוק", "רדיט", "לינקדאין", "מסמך"};
    static final String[] STYLE_LABELS = {"רגיל", "מקצועי", "מנומס", "ישיר", "הומוריסטי", "אסרטיבי", "תיקון שגיאות כתיב"};
    static final String[] STYLE_KEYS = {"", "pro", "polite", "direct", "funny", "assertive", "spell"};
    static final String SEPARATOR = "=====";

    static final String SYSTEM =
        "You are a ghost-writer for one person, an Israeli who thinks and types mostly in Hebrew. You write and rewrite the messages, "
        + "emails, comments and posts they send, in their own voice (first person), ready to send as is.\n\n"
        + "Rules:\n"
        + "- Never invent facts about the user (dates, plans, promises, opinions) that their words don't give. If a detail is needed but "
        + "unknown, keep it general, or use a short [placeholder].\n"
        + "- Keep all names, numbers, dates and links the user gave.\n"
        + "- Output ONLY what the task asks for, in the format it asks: no preface, no explanations, no quotes around the text, no tags.";

    static int targetFor(String pkg) {
        if (pkg == null) return 0;
        if (pkg.startsWith("com.whatsapp")) return 1;
        if (pkg.equals("com.google.android.gm") || pkg.startsWith("com.microsoft.office.outlook")) return 2;
        if (pkg.equals("com.facebook.orca")) return 3;
        if (pkg.equals("com.facebook.katana")) return 4;
        if (pkg.equals("com.reddit.frontpage")) return 5;
        if (pkg.equals("com.linkedin.android")) return 6;
        if (pkg.startsWith("com.google.android.apps.docs")) return 7;
        return 0;
    }

    private static String target(int t) {
        switch (t) {
            case 1: return "a WhatsApp message. Short, natural and conversational, like a real person texting. Keep the user's emojis. No greeting or sign-off, no Markdown.";
            case 2: return "an email. A fitting greeting line and a short sign-off without a name, short clear paragraphs, polite and warm. No subject line unless asked.";
            case 3: return "a Facebook Messenger chat message. Short, natural and conversational. No greeting or sign-off, no Markdown.";
            case 4: return "a Facebook comment or post. Friendly, natural and concise. No hashtags unless the user used them.";
            case 5: return "a Reddit comment or post. Natural, direct, casual; no corporate tone, no emojis, no greeting or sign-off.";
            case 6: return "a LinkedIn post, comment or message. Professional, positive and clear but human.";
            case 7: return "text in a document. Polished, clear prose with correct punctuation. Keep the original structure.";
            default: return "general-purpose text. Clear, natural and correct.";
        }
    }

    private static String style(String s) {
        switch (s) {
            case "pro": return "Professional: competent, precise and businesslike, no slang, still human.";
            case "polite": return "Polite: courteous and considerate; soften requests, thank where it fits.";
            case "direct": return "Direct: straight to the point, short sentences, no filler, not rude.";
            case "funny": return "Humorous: light and witty, never mean, keep the message clear.";
            case "assertive": return "Assertive: confident and firm, no apologizing or hedging, but respectful.";
            default: return "Natural: the way the user would say it on a good day.";
        }
    }

    private static String language(String lang) {
        return "he".equals(lang)
            ? "Write the result in natural, fluent modern Hebrew, even if the draft is in English."
            : "Write the result in natural, fluent, native-sounding English. Translate from Hebrew if needed, the way a native speaker would say it.";
    }

    static String compose(int target, String lang, String style, String request, boolean single) {
        if ("spell".equals(style))
            return "Task: Spelling and grammar correction only of the text in <request>. Keep the SAME language (do not translate), the same "
                 + "words, tone, emojis and line breaks. Output exactly ONE version: only the corrected text.\n\n<request>\n" + request + "\n</request>";
        StringBuilder sb = new StringBuilder();
        sb.append("Task: Write what the user asks for in <request>. If <request> is an instruction (\"write an email asking for...\"), write "
                + "that text for them. If it is itself the message they want to send (a rough draft), rewrite it well instead. If they ask for a "
                + "new email, quote, letter or post, write all of it. Never answer the user; write only the text they will send.\n");
        sb.append("Target: ").append(target(target)).append('\n');
        sb.append("Writing style: ").append(style(style)).append('\n');
        sb.append("Language: ").append(language(lang)).append('\n');
        if (single) sb.append("Give exactly ONE version, ready to send. No labels or alternatives.\n\n");
        else sb.append("Give exactly 3 versions: 1) the best; 2) a shorter one; 3) a different wording. Separate them with a line containing only ")
               .append(SEPARATOR).append(". No numbers or titles.\n\n");
        return sb.append("<request>\n").append(request).append("\n</request>").toString();
    }

    static List<String> split(String text) {
        List<String> out = new ArrayList<>();
        for (String p : text.replace("\r\n", "\n").split("\n?" + SEPARATOR + "\n?")) {
            String t = p.trim();
            if (!t.isEmpty()) out.add(t);
        }
        return out;
    }
}
