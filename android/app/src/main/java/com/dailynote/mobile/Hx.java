package com.dailynote.mobile;

import android.util.Base64;

import org.json.JSONObject;

import java.io.ByteArrayOutputStream;
import java.io.File;
import java.io.FileInputStream;
import java.io.FileOutputStream;
import java.io.InputStream;
import java.nio.charset.StandardCharsets;

/** 与 Windows / 飞牛端完全一致的 .hx 加密格式：HXNOTE1 + XOR + Base64 JSON */
final class Hx {
    private static final String MAGIC = "HXNOTE1";
    private static final byte[] KEY = "DailyNote.HX.2026.hxnote.v1".getBytes(StandardCharsets.UTF_8);

    private Hx() {}

    static String encode(JSONObject obj) {
        try {
            byte[] raw = obj.toString().getBytes(StandardCharsets.UTF_8);
            byte[] enc = new byte[raw.length];
            for (int i = 0; i < raw.length; i++) enc[i] = (byte) (raw[i] ^ KEY[i % KEY.length]);
            return MAGIC + "\n" + Base64.encodeToString(enc, Base64.NO_WRAP) + "\n";
        } catch (Exception e) {
            return "";
        }
    }

    static JSONObject decode(String text) {
        try {
            if (text == null) return null;
            String[] lines = text.trim().split("\\s+");
            if (lines.length < 2 || !MAGIC.equals(lines[0])) return null;
            StringBuilder b = new StringBuilder();
            for (int i = 1; i < lines.length; i++) b.append(lines[i]);
            byte[] enc = Base64.decode(b.toString(), Base64.DEFAULT);
            byte[] raw = new byte[enc.length];
            for (int i = 0; i < enc.length; i++) raw[i] = (byte) (enc[i] ^ KEY[i % KEY.length]);
            Object o = new JSONObject(new String(raw, StandardCharsets.UTF_8));
            return (o instanceof JSONObject) ? (JSONObject) o : null;
        } catch (Exception e) {
            return null;
        }
    }

    static JSONObject decodeFile(File f) {
        try {
            if (f == null || !f.isFile()) return null;
            try (InputStream is = new FileInputStream(f)) {
                ByteArrayOutputStream bos = new ByteArrayOutputStream();
                byte[] buf = new byte[8192];
                int n;
                while ((n = is.read(buf)) > 0) bos.write(buf, 0, n);
                return decode(new String(bos.toByteArray(), StandardCharsets.UTF_8));
            }
        } catch (Exception e) {
            return null;
        }
    }

    static void writeFile(File f, JSONObject obj) {
        try {
            File parent = f.getParentFile();
            if (parent != null && !parent.exists()) parent.mkdirs();
            File tmp = new File(f.getAbsolutePath() + ".tmp");
            try (FileOutputStream os = new FileOutputStream(tmp)) {
                os.write(encode(obj).getBytes(StandardCharsets.UTF_8));
            }
            if (f.exists() && !f.delete()) f.delete();
            tmp.renameTo(f);
        } catch (Exception ignored) {}
    }
}
