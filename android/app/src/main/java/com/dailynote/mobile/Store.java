package com.dailynote.mobile;

import android.content.Context;

import org.json.JSONArray;
import org.json.JSONObject;

import java.io.BufferedReader;
import java.io.ByteArrayOutputStream;
import java.io.File;
import java.io.FileInputStream;
import java.io.FileOutputStream;
import java.io.InputStream;
import java.io.InputStreamReader;
import java.io.OutputStream;
import java.net.HttpURLConnection;
import java.net.URL;
import java.nio.charset.StandardCharsets;
import java.text.SimpleDateFormat;
import java.util.ArrayList;
import java.util.Collections;
import java.util.Comparator;
import java.util.Date;
import java.util.HashMap;
import java.util.List;
import java.util.Locale;
import java.util.Map;
import java.util.regex.Pattern;

/** 本地 .hx 存储 + 飞牛 NAS 批量同步（与 Windows / 飞牛端同格式） */
final class Store {
    private static final Pattern KEY_RE = Pattern.compile("^\\d{4}-\\d{2}-\\d{2}(-\\d+)?$");
    private static final Pattern DATE_RE = Pattern.compile("^\\d{4}-\\d{2}-\\d{2}$");
    private final File root;
    private final File notesDir;
    private final File stickiesFile;
    private final File settingsFile;

    Store(Context ctx) {
        root = new File(ctx.getFilesDir(), "dailynote");
        notesDir = new File(root, "notes");
        stickiesFile = new File(root, "stickies.hx");
        settingsFile = new File(root, "settings.json");
        notesDir.mkdirs();
    }

    static String today() {
        return new SimpleDateFormat("yyyy-MM-dd", Locale.CHINA).format(new Date());
    }

    static String nowIso() {
        return new SimpleDateFormat("yyyy-MM-dd'T'HH:mm:ss", Locale.CHINA).format(new Date());
    }

    static boolean isKey(String s) { return s != null && KEY_RE.matcher(s).matches(); }
    static boolean isDate(String s) { return s != null && DATE_RE.matcher(s).matches(); }

    private File noteFile(String key) { return new File(notesDir, key + ".hx"); }

    List<String> listKeys() {
        List<String> keys = new ArrayList<>();
        File[] fs = notesDir.listFiles((dir, name) -> name.endsWith(".hx") && KEY_RE.matcher(name.substring(0, name.length() - 3)).matches());
        if (fs != null) for (File f : fs) keys.add(f.getName().substring(0, f.getName().length() - 3));
        Collections.sort(keys, (a, b) -> {
            String da = a.length() >= 10 ? a.substring(0, 10) : a;
            String db = b.length() >= 10 ? b.substring(0, 10) : b;
            int c = db.compareTo(da);
            if (c != 0) return c;
            int na = suffixNum(a), nb = suffixNum(b);
            return Integer.compare(nb, na);
        });
        return keys;
    }

    private static int suffixNum(String key) {
        int dash = key.indexOf('-', 11);
        if (dash < 0) return 0;
        try { return Integer.parseInt(key.substring(dash + 1)); } catch (Exception e) { return 0; }
    }

    String nextKeyForDate(String date) {
        if (!isDate(date)) return today();
        if (!noteFile(date).exists()) return date;
        int n = 1;
        while (noteFile(date + "-" + n).exists()) n++;
        return date + "-" + n;
    }

    JSONObject readNote(String key) {
        JSONObject d = Hx.decodeFile(noteFile(key));
        if (d == null) return new JSONObject();
        return d;
    }

    void writeNote(String key, String html, String text) {
        try {
            JSONObject o = new JSONObject();
            o.put("html", html == null ? "" : html);
            o.put("text", text == null ? "" : text);
            o.put("updated", nowIso());
            o.put("rich", "");
            Hx.writeFile(noteFile(key), o);
        } catch (Exception ignored) {}
    }

    void deleteNote(String key) {
        File f = noteFile(key);
        if (f.exists()) f.delete();
    }

    String moveNote(String key, String newDate) {
        if (!isKey(key) || !isDate(newDate)) return key;
        JSONObject d = readNote(key);
        String target = nextKeyForDate(newDate);
        writeNote(target, d.optString("html", ""), d.optString("text", ""));
        deleteNote(key);
        return target;
    }

    JSONObject readStickies() {
        JSONObject d = Hx.decodeFile(stickiesFile);
        if (d == null) {
            try { return new JSONObject().put("stickies", new JSONArray()).put("updated", ""); }
            catch (Exception e) { return new JSONObject(); }
        }
        if (!d.has("stickies")) {
            try { d.put("stickies", new JSONArray()); } catch (Exception ignored) {}
        }
        return d;
    }

    void writeStickies(JSONArray list) {
        try {
            JSONObject o = new JSONObject();
            o.put("stickies", list == null ? new JSONArray() : list);
            o.put("updated", nowIso());
            Hx.writeFile(stickiesFile, o);
        } catch (Exception ignored) {}
    }

    JSONObject loadSettings() {
        try {
            if (settingsFile.isFile()) {
                try (InputStream is = new FileInputStream(settingsFile)) {
                    ByteArrayOutputStream bos = new ByteArrayOutputStream();
                    byte[] buf = new byte[8192];
                    int n;
                    while ((n = is.read(buf)) > 0) bos.write(buf, 0, n);
                    return new JSONObject(new String(bos.toByteArray(), StandardCharsets.UTF_8));
                }
            }
        } catch (Exception ignored) {}
        return new JSONObject();
    }

    void saveSettings(JSONObject s) {
        try (OutputStream os = new FileOutputStream(settingsFile)) {
            os.write(s.toString().getBytes(StandardCharsets.UTF_8));
        } catch (Exception ignored) {}
    }

    List<JSONObject> search(String q) {
        List<JSONObject> out = new ArrayList<>();
        String needle = q == null ? "" : q.trim().toLowerCase();
        for (String key : listKeys()) {
            JSONObject d = readNote(key);
            String text = d.optString("text", "");
            if (needle.isEmpty() || text.toLowerCase().contains(needle)) {
                try {
                    out.add(new JSONObject().put("date", key).put("text", text));
                } catch (Exception ignored) {}
            }
        }
        return out;
    }

    JSONObject exportAll() {
        try {
            JSONObject o = new JSONObject();
            o.put("app", "每日速记").put("version", "1.0.8.7").put("exported", nowIso());
            JSONArray arr = new JSONArray();
            for (String key : listKeys()) {
                JSONObject d = readNote(key);
                arr.put(new JSONObject()
                        .put("date", key)
                        .put("html", d.optString("html", ""))
                        .put("text", d.optString("text", ""))
                        .put("updated", d.optString("updated", "")));
            }
            o.put("notes", arr).put("stickies", readStickies().optJSONArray("stickies"));
            return o;
        } catch (Exception e) {
            return new JSONObject();
        }
    }

    int importAll(String content, boolean merge) {
        JSONObject obj = Hx.decode(content);
        if (obj == null) {
            try { obj = new JSONObject(content); } catch (Exception e) { return -1; }
        }
        JSONArray arr = obj.optJSONArray("notes");
        if (arr == null) {
            // 单篇 .hx
            if (obj.has("html") || obj.has("text")) {
                String key = today();
                if (merge) key = nextKeyForDate(key);
                writeNote(key, obj.optString("html", ""), obj.optString("text", ""));
                return 1;
            }
            return -1;
        }
        int count = 0;
        for (int i = 0; i < arr.length(); i++) {
            JSONObject it = arr.optJSONObject(i);
            if (it == null) continue;
            String key = it.optString("date", "");
            if (!isKey(key)) continue;
            if (merge && noteFile(key).exists() && !isNewer(it.optString("updated", ""), readNote(key).optString("updated", ""))) {
                continue;
            }
            writeNote(key, it.optString("html", ""), it.optString("text", ""));
            count++;
        }
        JSONArray st = obj.optJSONArray("stickies");
        if (st != null && (st.length() > 0 || !merge)) writeStickies(st);
        return count;
    }

    private static boolean isNewer(String a, String b) {
        return a != null && (b == null || b.isEmpty() || a.compareTo(b) > 0);
    }

    /** 从飞牛拉取全部笔记与便签，按 updated 较新者覆盖本地 */
    JSONObject syncFromNas(String baseUrl) throws Exception {
        Map<String, JSONObject> remote = new HashMap<>();
        String resp = request("GET", baseUrl + "/api/sync/notes", null);
        JSONArray notes = new JSONObject(resp).optJSONArray("notes");
        if (notes != null) for (int i = 0; i < notes.length(); i++) {
            JSONObject n = notes.optJSONObject(i);
            if (n != null && isKey(n.optString("date", ""))) remote.put(n.optString("date"), n);
        }
        int updated = 0;
        for (Map.Entry<String, JSONObject> e : remote.entrySet()) {
            String key = e.getKey();
            JSONObject n = e.getValue();
            JSONObject local = readNote(key);
            if (local.has("html") && !isNewer(n.optString("updated", ""), local.optString("updated", ""))) continue;
            writeNote(key, n.optString("html", ""), n.optString("text", ""));
            updated++;
        }
        String sr = request("GET", baseUrl + "/api/stickies", null);
        JSONObject sObj = new JSONObject(sr);
        JSONArray st = sObj.optJSONArray("stickies");
        if (st != null && (st.length() > 0 || readStickies().optJSONArray("stickies").length() == 0)
                && isNewer(sObj.optString("updated", ""), readStickies().optString("updated", ""))) {
            writeStickies(st);
        }
        return new JSONObject().put("notes", remote.size()).put("updated", updated);
    }

    /** 把本地笔记与便签推送到飞牛，服务端按 updated 决定是否接受 */
    void syncToNas(String baseUrl) throws Exception {
        JSONArray arr = new JSONArray();
        for (String key : listKeys()) {
            JSONObject d = readNote(key);
            arr.put(new JSONObject()
                    .put("date", key)
                    .put("html", d.optString("html", ""))
                    .put("text", d.optString("text", ""))
                    .put("updated", d.optString("updated", "")));
        }
        request("POST", baseUrl + "/api/sync/notes", new JSONObject().put("notes", arr).toString());
        request("POST", baseUrl + "/api/stickies", readStickies().toString());
    }

    static String request(String method, String urlStr, String body) throws Exception {
        URL url = new URL(urlStr);
        HttpURLConnection conn = (HttpURLConnection) url.openConnection();
        conn.setRequestMethod(method);
        conn.setConnectTimeout(6000);
        conn.setReadTimeout(10000);
        conn.setRequestProperty("Accept", "application/json");
        if (body != null) {
            conn.setDoOutput(true);
            conn.setRequestProperty("Content-Type", "application/json; charset=utf-8");
            try (OutputStream os = conn.getOutputStream()) {
                os.write(body.getBytes(StandardCharsets.UTF_8));
            }
        }
        int status = conn.getResponseCode();
        InputStream is = status >= 400 ? conn.getErrorStream() : conn.getInputStream();
        StringBuilder sb = new StringBuilder();
        if (is != null) {
            try (BufferedReader br = new BufferedReader(new InputStreamReader(is, StandardCharsets.UTF_8))) {
                String line;
                while ((line = br.readLine()) != null) sb.append(line);
            }
        }
        conn.disconnect();
        if (status < 200 || status >= 300) throw new Exception("HTTP " + status + " " + sb);
        return sb.toString();
    }

    static String htmlToText(String html) {
        if (html == null) return "";
        return html.replaceAll("<br\\s*/?>", "\n")
                .replaceAll("</(p|div|li|h[1-6])>", "\n")
                .replaceAll("<[^>]+>", "")
                .replace("&nbsp;", " ").replace("&amp;", "&")
                .replace("&lt;", "<").replace("&gt;", ">").trim();
    }
}
