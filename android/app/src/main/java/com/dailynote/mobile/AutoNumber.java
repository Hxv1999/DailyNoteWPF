package com.dailynote.mobile;

import org.json.JSONArray;
import org.json.JSONObject;

import java.util.ArrayList;
import java.util.HashMap;
import java.util.List;
import java.util.Map;
import java.util.regex.Matcher;
import java.util.regex.Pattern;

/** 多规则自动编号引擎（移植自 autonumber.js / 桌面版 AutoNumber.cs） */
final class AutoNumber {
    private static final String[] TOKENS = {"{n}", "{A}", "{a}", "{C}", "{O}"};
    private static final String CN_DIGITS = "一二三四五六七八九十百零";
    private static final String[] CN = {"", "一", "二", "三", "四", "五", "六", "七", "八", "九"};
    private static final Pattern MULTI_RE = Pattern.compile("^([ \\t]*)([0-9]+(?:\\.[0-9]+)+)([ \\t]*)");

    static final class Rule {
        String template;
        int start = 1;
        boolean enabled = true;
        String prefix;
        String token;
        String suffix;
        int count;
        boolean multi;
    }

    static final class Match {
        Rule rule;
        String indent;
        int[] parts;
        int numberEnd;
        String gap;
    }

    private AutoNumber() {}

    static JSONArray DEFAULT_RULES() {
        JSONArray a = new JSONArray();
        String[][] defs = {
                {"数字点", "{n}.", "1"},
                {"数字顿号", "{n}、", "1"},
                {"括号数字", "({n})", "1"},
                {"大写字母", "{A}.", "1"},
                {"圈号", "{O}", "1"},
                {"中文数字", "{C}、", "1"},
                {"多级数字", "{n}.{n}", "1"},
        };
        for (String[] d : defs) {
            JSONObject o = new JSONObject();
            try {
                o.put("name", d[0]).put("template", d[1]).put("start", Integer.parseInt(d[2])).put("enabled", true);
            } catch (Exception ignored) {}
            a.put(o);
        }
        return a;
    }

    private static Rule normalize(Object obj) {
        Rule r = new Rule();
        JSONObject o = (obj instanceof JSONObject) ? (JSONObject) obj : new JSONObject();
        String t = o.optString("template", "{n}.").trim();
        if (t.isEmpty()) t = "{n}.";
        r.template = t;
        r.start = Math.max(1, Math.min(9999, o.optInt("start", 1)));
        r.enabled = o.optBoolean("enabled", true);
        Split sp = splitTemplate(t);
        if (sp != null) {
            r.prefix = sp.prefix;
            r.token = sp.token;
            r.suffix = sp.suffix;
            r.count = sp.count;
        }
        r.multi = sp != null && sp.count >= 2 && "{n}".equals(sp.token);
        return r;
    }

    static List<Rule> enabledRules(JSONArray rules) {
        List<Rule> out = new ArrayList<>();
        JSONArray src = (rules != null && rules.length() > 0) ? rules : DEFAULT_RULES();
        for (int i = 0; i < src.length(); i++) {
            Rule r = normalize(src.opt(i));
            if (r.enabled && r.token != null) out.add(r);
        }
        return out;
    }

    private static final class Split {
        String prefix, token, suffix;
        int count;
    }

    private static Split splitTemplate(String template) {
        if (template == null || template.isEmpty()) return null;
        for (String token : TOKENS) {
            int first = template.indexOf(token);
            if (first < 0) continue;
            int cnt = 0, pos = 0;
            while ((pos = template.indexOf(token, pos)) >= 0) { cnt++; pos += token.length(); }
            String prefix = template.substring(0, first);
            String suffix = template.substring(first + token.length());
            if (cnt > 1) suffix = suffix.replace(token, "");
            Split sp = new Split();
            sp.prefix = prefix; sp.token = token; sp.suffix = suffix; sp.count = cnt;
            return sp;
        }
        return null;
    }

    private static String letterOf(int n, boolean lower) {
        StringBuilder s = new StringBuilder();
        while (n > 0) {
            n--;
            s.insert(0, (char) (65 + (n % 26)));
            n = n / 26;
        }
        if (s.length() == 0) s.append('A');
        return lower ? s.toString().toLowerCase() : s.toString();
    }

    private static int letterToInt(String s) {
        int n = 0;
        s = s.toUpperCase();
        for (int i = 0; i < s.length(); i++) {
            int c = s.charAt(i) - 64;
            if (c >= 1 && c <= 26) n = n * 26 + c;
        }
        return n;
    }

    private static String circledOf(int n) {
        if (n >= 1 && n <= 20) return String.valueOf((char) (0x2460 + n - 1));
        if (n >= 21 && n <= 50) return String.valueOf((char) (0x3251 + n - 21));
        return "(" + n + ")";
    }

    private static String chineseOf(int n) {
        if (n <= 0 || n > 999) return String.valueOf(n);
        StringBuilder s = new StringBuilder();
        int h = n / 100, t = (n % 100) / 10, o = n % 10;
        if (h > 0) s.append(CN[h]).append('百');
        if (t > 0) {
            if (!(h > 0 && t == 1)) s.append(CN[t]);
            s.append('十');
        } else if (h > 0 && o > 0) s.append('零');
        if (o > 0) s.append(CN[o]);
        return s.toString();
    }

    private static int chineseToInt(String s) {
        int total = 0, cur = 0;
        for (int i = 0; i < s.length(); i++) {
            char ch = s.charAt(i);
            int idx = -1;
            for (int k = 1; k < CN.length; k++) if (CN[k].charAt(0) == ch) { idx = k; break; }
            if (idx > 0) cur = idx;
            else if (ch == '零') cur = 0;
            else if (ch == '十') { total += (cur == 0 ? 1 : cur) * 10; cur = 0; }
            else if (ch == '百') { total += (cur == 0 ? 1 : cur) * 100; cur = 0; }
        }
        return total + cur;
    }

    private static String formatValue(int v, String token) {
        switch (token) {
            case "{A}": return letterOf(v, false);
            case "{a}": return letterOf(v, true);
            case "{C}": return chineseOf(v);
            case "{O}": return circledOf(v);
            default: return String.valueOf(v);
        }
    }

    private static String render(Rule r, int value) {
        return r.prefix + formatValue(value, r.token) + r.suffix;
    }

    private static String renderMulti(Rule r, int parent, int child) {
        String res = r.template;
        int first = res.indexOf("{n}");
        if (first < 0) return parent + "." + child;
        res = res.substring(0, first) + parent + res.substring(first + 3);
        int second = res.indexOf("{n}");
        if (second < 0) return res;
        return res.substring(0, second) + child + res.substring(second + 3);
    }

    private static final class Parsed {
        int indentLen, value, numberEnd;
        String gap;
    }

    private static Parsed tryParseNumber(String line, String prefix, String token, String suffix) {
        int i = 0;
        while (i < line.length() && (line.charAt(i) == ' ' || line.charAt(i) == '\t')) i++;
        int indentLen = i;
        if (prefix.length() > 0) {
            if (!line.startsWith(prefix, i)) return null;
            i += prefix.length();
        }
        int numStart = i;
        if ("{n}".equals(token)) {
            while (i < line.length() && Character.isDigit(line.charAt(i))) i++;
        } else if ("{A}".equals(token)) {
            while (i < line.length() && line.charAt(i) >= 'A' && line.charAt(i) <= 'Z') i++;
        } else if ("{a}".equals(token)) {
            while (i < line.length() && line.charAt(i) >= 'a' && line.charAt(i) <= 'z') i++;
        } else if ("{C}".equals(token)) {
            while (i < line.length() && CN_DIGITS.indexOf(line.charAt(i)) >= 0) i++;
        } else if ("{O}".equals(token)) {
            while (i < line.length()) {
                int cp = line.charAt(i);
                if ((cp >= 0x2460 && cp <= 0x2473) || (cp >= 0x3251 && cp <= 0x327F)) i++;
                else break;
            }
        } else {
            while (i < line.length() && Character.isDigit(line.charAt(i))) i++;
        }
        if (i == numStart) return null;
        String numStr = line.substring(numStart, i);
        if (suffix.length() > 0) {
            if (!line.startsWith(suffix, i)) return null;
            i += suffix.length();
        }
        if (suffix.endsWith(".") && i < line.length() && Character.isDigit(line.charAt(i))) return null;
        int numberEnd = i;
        int g = i;
        while (g < line.length() && (line.charAt(g) == ' ' || line.charAt(g) == '\t')) g++;
        String gap = line.substring(i, g);
        int value;
        if ("{A}".equals(token) || "{a}".equals(token)) value = letterToInt(numStr);
        else if ("{C}".equals(token)) value = chineseToInt(numStr);
        else if ("{O}".equals(token)) {
            int c0 = numStr.charAt(0);
            value = c0 <= 0x2473 ? c0 - 0x2460 + 1 : c0 - 0x3251 + 21;
        } else {
            try { value = Integer.parseInt(numStr); } catch (Exception e) { value = 0; }
        }
        if (value <= 0) return null;
        Parsed p = new Parsed();
        p.indentLen = indentLen; p.value = value; p.numberEnd = numberEnd; p.gap = gap;
        return p;
    }

    static Match tryMatchLine(String line, List<Rule> rules) {
        for (Rule rule : rules) {
            if (!rule.multi) continue;
            Matcher m = MULTI_RE.matcher(line);
            if (!m.find()) continue;
            String[] seg = m.group(2).split("\\.");
            if (seg.length != 2) continue;
            Match r = new Match();
            r.rule = rule;
            r.indent = m.group(1);
            int parent = parseInt(seg[0], 0);
            int child = seg.length >= 2 ? parseInt(seg[1], 1) : 1;
            r.parts = new int[]{parent, child};
            r.numberEnd = m.group(1).length() + m.group(2).length();
            r.gap = m.group(3);
            return r;
        }
        for (Rule rule : rules) {
            if (rule.multi) continue;
            Parsed p = tryParseNumber(line, rule.prefix, rule.token, rule.suffix);
            if (p == null) continue;
            Match r = new Match();
            r.rule = rule;
            r.indent = line.substring(0, p.indentLen);
            r.parts = new int[]{p.value};
            r.numberEnd = p.numberEnd;
            r.gap = p.gap;
            return r;
        }
        return null;
    }

    private static int parseInt(String s, int def) {
        try { return Integer.parseInt(s); } catch (Exception e) { return def; }
    }

    private static void markInterrupted(Map<String, Boolean> interrupted, Map<String, Integer> counters, List<Rule> rules) {
        for (String k : counters.keySet()) interrupted.put(k, true);
        for (Rule r : rules) interrupted.put(r.template, true);
    }

    /** 全文重排，行数不变 */
    static List<String> renumberLines(List<String> lines, JSONArray rulesJson) {
        if (lines == null || lines.isEmpty()) return lines;
        List<Rule> rules = enabledRules(rulesJson);
        Map<String, Integer> counters = new HashMap<>();
        Map<String, Boolean> interrupted = new HashMap<>();
        List<String> out = new ArrayList<>(lines.size());
        for (String line : lines) {
            if (line.trim().isEmpty()) {
                markInterrupted(interrupted, counters, rules);
                out.add(line);
                continue;
            }
            Match m = tryMatchLine(line, rules);
            if (m != null) {
                boolean isMulti = m.parts.length >= 2;
                String key = isMulti ? m.rule.template + "\u0001" + m.parts[0] : m.rule.template;
                boolean follows = counters.containsKey(key) && !Boolean.TRUE.equals(interrupted.get(key));
                String body;
                if (isMulti) {
                    int child = follows ? counters.get(key) + 1 : m.parts[1];
                    counters.put(key, child);
                    interrupted.remove(key);
                    body = renderMulti(m.rule, m.parts[0], child);
                } else {
                    int startValue = m.rule.start;
                    int value = m.parts[0];
                    int order = (!follows && value == startValue) ? 0 : (counters.containsKey(key) ? counters.get(key) + 1 : 0);
                    counters.put(key, order);
                    interrupted.remove(key);
                    body = render(m.rule, m.rule.start + order);
                }
                String content = line.substring(m.numberEnd + m.gap.length());
                out.add(m.indent + body + m.gap + content);
            } else {
                markInterrupted(interrupted, counters, rules);
                out.add(line);
            }
        }
        return out;
    }

    /** 回车计算下一行编号前缀；exitList=true 表示空编号行退出列表 */
    static Map<String, Object> nextPrefix(String beforeCaretInLine, JSONArray rulesJson) {
        Map<String, Object> res = new HashMap<>();
        res.put("prefix", "");
        res.put("exitList", true);
        List<Rule> rules = enabledRules(rulesJson);
        if (rules.isEmpty()) return res;
        Match m = tryMatchLine(beforeCaretInLine, rules);
        if (m == null) return res;
        String contentAfter = beforeCaretInLine.substring(m.numberEnd + m.gap.length());
        if (contentAfter.trim().isEmpty()) return res;
        String body = m.parts.length >= 2
                ? renderMulti(m.rule, m.parts[0], m.parts[1] + 1)
                : render(m.rule, m.parts[0] + 1);
        res.put("prefix", m.indent + body + (m.gap.length() > 0 ? m.gap : " "));
        res.put("exitList", false);
        return res;
    }

    static int leadingNumberLength(String line, JSONArray rulesJson) {
        Match m = tryMatchLine(line, enabledRules(rulesJson));
        return m == null ? 0 : m.numberEnd + m.gap.length();
    }
}
