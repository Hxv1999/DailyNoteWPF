package com.dailynote.mobile;

import android.content.Context;
import android.graphics.Color;
import android.text.Editable;
import android.text.Html;
import android.text.Spannable;
import android.text.SpannableStringBuilder;
import android.text.Spanned;
import android.text.TextWatcher;
import android.text.style.AbsoluteSizeSpan;
import android.text.style.ForegroundColorSpan;
import android.text.style.StrikethroughSpan;
import android.text.style.StyleSpan;
import android.text.style.UnderlineSpan;
import android.graphics.Typeface;
import android.util.AttributeSet;
import android.view.Gravity;
import android.view.KeyEvent;
import android.widget.EditText;

import org.json.JSONArray;

import java.util.ArrayList;
import java.util.List;
import java.util.Map;

/** 原生富文本编辑器：自动编号、行首回车上方插行、撤销/还原、HTML 互通 */
final class RichEditor extends EditText {
    private JSONArray rules = AutoNumber.DEFAULT_RULES();
    private int textSizeSp = 16;
    private int accentColor = 0xFF3676F5;
    private boolean programmatic = false;
    private final List<Snapshot> undoStack = new ArrayList<>();
    private final List<Snapshot> redoStack = new ArrayList<>();
    private long lastCommit = 0;
    private String lastSnapshot = "";
    private OnChangedListener changedListener;

    interface OnChangedListener { void onChanged(boolean dirty); }

    public RichEditor(Context c) { super(c); init(); }
    public RichEditor(Context c, AttributeSet a) { super(c, a); init(); }
    public RichEditor(Context c, AttributeSet a, int s) { super(c, a, s); init(); }

    private void init() {
        setBackgroundColor(Color.TRANSPARENT);
        setTextColor(0xFF16253D);
        setHintTextColor(0xFF9AA9C0);
        setTextSize(textSizeSp);
        setLineSpacing(0, 1.65f);
        setGravity(Gravity.TOP | Gravity.START);
        setPadding(0, 8, 0, 16);
        addTextChangedListener(new TextWatcher() {
            @Override public void beforeTextChanged(CharSequence s, int start, int count, int after) {}
            @Override public void onTextChanged(CharSequence s, int start, int before, int count) {}
            @Override public void afterTextChanged(Editable s) {
                if (programmatic) return;
                commitSnapshot(false);
                if (changedListener != null) changedListener.onChanged(true);
            }
        });
        resetHistory();
    }

    void setOnChangedListener(OnChangedListener l) { changedListener = l; }
    void setRules(JSONArray r) { rules = (r != null && r.length() > 0) ? r : AutoNumber.DEFAULT_RULES(); }
    void setAccentColor(int c) { accentColor = c; }
    void setEditorStyle(int textColor, int hintColor, float sp) {
        setTextColor(textColor);
        setHintTextColor(hintColor);
        textSizeSp = (int) sp;
        setTextSize(sp);
    }

    private static final class Snapshot {
        final CharSequence text;
        final int sel;
        Snapshot(CharSequence t, int s) { text = new SpannableStringBuilder(t); sel = s; }
    }

    void resetHistory() {
        undoStack.clear();
        redoStack.clear();
        lastSnapshot = getText().toString();
    }

    private void commitSnapshot(boolean force) {
        long now = System.currentTimeMillis();
        String cur = getText().toString();
        if (cur.equals(lastSnapshot)) return;
        if (!force && !undoStack.isEmpty() && now - lastCommit < 350 && undoStack.size() > 1) {
            undoStack.remove(undoStack.size() - 1);
        }
        undoStack.add(new Snapshot(getText(), getSelectionStart()));
        if (undoStack.size() > 120) undoStack.remove(0);
        redoStack.clear();
        lastSnapshot = cur;
        lastCommit = now;
    }

    boolean canUndo() { return undoStack.size() > 1; }
    boolean canRedo() { return !redoStack.isEmpty(); }

    void doUndo() {
        commitSnapshot(true);
        if (undoStack.size() <= 1) return;
        redoStack.add(undoStack.remove(undoStack.size() - 1));
        Snapshot s = undoStack.get(undoStack.size() - 1);
        restore(s);
    }

    void doRedo() {
        if (redoStack.isEmpty()) return;
        Snapshot s = redoStack.remove(redoStack.size() - 1);
        undoStack.add(s);
        restore(s);
    }

    private void restore(Snapshot s) {
        programmatic = true;
        setText(s.text);
        setSelection(Math.min(s.sel, length()));
        lastSnapshot = s.text.toString();
        programmatic = false;
        if (changedListener != null) changedListener.onChanged(true);
    }

    /** 光标所在行的 [start, end) 与行文本 */
    private int[] lineRange(Editable text, int pos) {
        int start = pos;
        while (start > 0 && text.charAt(start - 1) != '\n') start--;
        int end = pos;
        while (end < text.length() && text.charAt(end) != '\n') end++;
        return new int[]{start, end};
    }

    @Override
    public boolean onKeyDown(int keyCode, KeyEvent event) {
        if (keyCode == KeyEvent.KEYCODE_ENTER) {
            Editable text = getText();
            int pos = getSelectionStart();
            int[] range = lineRange(text, pos);
            String line = text.subSequence(range[0], range[1]).toString();
            int numberLen = AutoNumber.leadingNumberLength(line, rules);
            boolean atLineStart = (pos == range[0]);

            if (atLineStart && numberLen > 0) {
                // 行首回车：在上方新增一行并顺延编号
                commitSnapshot(true);
                programmatic = true;
                String prefix = line.substring(0, numberLen);
                text.insert(range[0], prefix + "\n");
                int newEnd = range[0] + prefix.length();
                renumberAllInPlace();
                setSelection(newEnd);
                programmatic = false;
                commitSnapshot(true);
                return true;
            }

            String before = line.substring(0, Math.min(pos - range[0], line.length()));
            Map<String, Object> next = AutoNumber.nextPrefix(before, rules);
            String insert = "\n" + (Boolean.TRUE.equals(next.get("exitList")) ? "" : String.valueOf(next.get("prefix")));
            commitSnapshot(true);
            programmatic = true;
            text.insert(pos, insert);
            renumberAllInPlace();
            setSelection(Math.min(pos + insert.length(), length()));
            programmatic = false;
            commitSnapshot(true);
            if (changedListener != null) changedListener.onChanged(true);
            return true;
        }
        if (keyCode == KeyEvent.KEYCODE_DEL) {
            int pos = getSelectionStart();
            int end = getSelectionEnd();
            if (pos == end && pos > 0) {
                Editable text = getText();
                int[] range = lineRange(text, pos);
                String line = text.subSequence(range[0], range[1]).toString();
                int numberLen = AutoNumber.leadingNumberLength(line, rules);
                int offsetInLine = pos - range[0];
                if (numberLen > 0 && offsetInLine <= numberLen) {
                    // 光标在编号区内退格：整行退出编号
                    commitSnapshot(true);
                    programmatic = true;
                    text.delete(range[0], range[0] + numberLen);
                    renumberAllInPlace();
                    setSelection(range[0]);
                    programmatic = false;
                    commitSnapshot(true);
                    return true;
                }
            }
        }
        return super.onKeyDown(keyCode, event);
    }

    /** 逐行重排编号，尽量保留已有 Span，并保持光标位置 */
    void renumberAllInPlace() {
        Editable text = getText();
        int sel = getSelectionStart();
        int selEnd = getSelectionEnd();
        List<String> lines = new ArrayList<>();
        List<int[]> ranges = new ArrayList<>();
        int start = 0;
        while (true) {
            int nl = text.toString().indexOf('\n', start);
            int end = nl < 0 ? text.length() : nl;
            lines.add(text.subSequence(start, end).toString());
            ranges.add(new int[]{start, end});
            if (nl < 0) break;
            start = nl + 1;
        }
        List<String> updated = AutoNumber.renumberLines(lines, rules);
        programmatic = true;
        for (int i = lines.size() - 1; i >= 0; i--) {
            if (lines.get(i).equals(updated.get(i))) continue;
            int a = ranges.get(i)[0], b = ranges.get(i)[1];
            CharSequence sub = updated.get(i);
            int delta = sub.length() - (b - a);
            text.replace(a, b, sub);
            if (sel >= b) { sel += delta; selEnd += delta; }
            else if (sel > a) { sel = Math.min(sel, a + sub.length()); }
        }
        setSelection(Math.min(sel, length()), Math.min(selEnd, length()));
        programmatic = false;
    }

    String getHtml() {
        return Html.toHtml(new SpannableStringBuilder(getText()), Html.FROM_HTML_MODE_LEGACY).trim();
    }

    void setHtml(String html) {
        programmatic = true;
        if (html == null || html.trim().isEmpty()) setText("");
        else setText(Html.fromHtml(html, Html.FROM_HTML_MODE_LEGACY));
        renumberAllInPlace();
        programmatic = false;
        resetHistory();
    }

    void applyFormat(String act) {
        int s = getSelectionStart(), e = getSelectionEnd();
        if (s < 0 || e < 0) return;
        if (s == e) {
            // 无选区时插入示例字符并选中，便于直接设置格式
            programmatic = true;
            getText().insert(s, " ");
            setSelection(s, s + 1);
            programmatic = false;
            e = s + 1;
        }
        Editable ed = getText();
        switch (act) {
            case "bold": toggleSpan(ed, s, e, new StyleSpan(Typeface.BOLD), StyleSpan.class); break;
            case "italic": toggleSpan(ed, s, e, new StyleSpan(Typeface.ITALIC), StyleSpan.class); break;
            case "underline": toggleSpan(ed, s, e, new UnderlineSpan(), UnderlineSpan.class); break;
            case "strike": toggleSpan(ed, s, e, new StrikethroughSpan(), StrikethroughSpan.class); break;
            case "sizeUp":
            case "sizeDown": {
                int delta = "sizeUp".equals(act) ? 2 : -2;
                int newSp = Math.max(10, Math.min(36, textSizeSp + delta));
                textSizeSp = newSp;
                ed.setSpan(new AbsoluteSizeSpan(newSp, true), s, e, Spannable.SPAN_EXCLUSIVE_EXCLUSIVE);
                break;
            }
            case "color":
                ed.setSpan(new ForegroundColorSpan(accentColor), s, e, Spannable.SPAN_EXCLUSIVE_EXCLUSIVE);
                break;
            default: break;
        }
        commitSnapshot(true);
    }

    private static void toggleSpan(Editable ed, int s, int e, Object span, Class<?> cls) {
        Object[] found = ed.getSpans(s, e, cls);
        if (found.length > 0) {
            for (Object o : found) if ((o instanceof StyleSpan && ((StyleSpan) o).getStyle() == ((StyleSpan) span).getStyle()) || !(o instanceof StyleSpan)) {
                ed.removeSpan(o);
            }
        } else {
            ed.setSpan(span, s, e, Spannable.SPAN_EXCLUSIVE_EXCLUSIVE);
        }
    }
}
