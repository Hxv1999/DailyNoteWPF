package com.dailynote.mobile;

import android.annotation.SuppressLint;
import android.app.Activity;
import android.app.AlertDialog;
import android.app.Dialog;
import android.content.ComponentName;
import android.content.ContentResolver;
import android.content.Intent;
import android.content.pm.PackageManager;
import android.content.res.ColorStateList;
import android.graphics.Bitmap;
import android.graphics.Canvas;
import android.graphics.Color;
import android.graphics.PorterDuff;
import android.graphics.Typeface;
import android.graphics.drawable.Drawable;
import android.graphics.drawable.GradientDrawable;
import android.net.Uri;
import android.os.Build;
import android.os.Bundle;
import android.os.Handler;
import android.os.Looper;
import android.text.Editable;
import android.text.TextWatcher;
import android.util.TypedValue;
import android.view.Gravity;
import android.view.MotionEvent;
import android.view.View;
import android.view.animation.OvershootInterpolator;
import android.view.ViewGroup;
import android.view.Window;
import android.view.WindowManager;
import android.view.inputmethod.InputMethodManager;
import android.widget.Button;
import android.widget.CalendarView;
import android.widget.EditText;
import android.widget.FrameLayout;
import android.widget.HorizontalScrollView;
import android.widget.ImageView;
import android.widget.LinearLayout;
import android.widget.ScrollView;
import android.widget.SeekBar;
import android.widget.TextView;
import android.widget.Toast;

import androidx.core.view.ViewCompat;
import androidx.core.view.WindowCompat;
import androidx.core.view.WindowInsetsCompat;
import androidx.core.view.WindowInsetsControllerCompat;

import org.json.JSONArray;
import org.json.JSONObject;

import java.io.BufferedReader;
import java.io.InputStream;
import java.io.InputStreamReader;
import java.io.OutputStream;
import java.nio.charset.StandardCharsets;
import java.text.SimpleDateFormat;
import java.util.ArrayList;
import java.util.Calendar;
import java.util.Date;
import java.util.List;
import java.util.Locale;
import java.util.concurrent.ExecutorService;
import java.util.concurrent.Executors;

/** 每日速记 · 全原生安卓端（无 WebView） */
public class MainActivity extends Activity {
    private static final int REQ_OPEN = 1001, REQ_SAVE = 1002;
    private static final String[] TABS = {"notes", "stickies", "settings"};
    private static final int[] TAB_ICONS = {R.drawable.ic_tab_note, R.drawable.ic_tab_sticky, R.drawable.ic_tab_settings};
    private static final String[] TAB_LABELS = {"每日速记", "便签", "设置"};
    private static final int[] ACCENTS = {0xFF3676F5, 0xFF0D9488, 0xFF7C5CF6, 0xFFEA8A0C, 0xFFE11D68, 0xFF475569};
    private static final String[] ACCENT_KEYS = {"azure", "teal", "violet", "amber", "rose", "ink"};

    private Store store;
    private JSONObject S;
    private final ExecutorService pool = Executors.newCachedThreadPool();
    private final Handler ui = new Handler(Looper.getMainLooper());

    private View ambient;
    private FrameLayout root;
    private LinearLayout rootShell;
    private View statusSpacer;
    private FrameLayout pageHost;
    private View pageNotes, pageStickies, pageSettings;
    private GlassView navBar;
    private LinearLayout navRow;
    private View navIndicator;
    private final List<View> navItems = new ArrayList<>();
    private final List<GlassView> glassCards = new ArrayList<>();

    private int statusTop = 0, navBottom = 0;
    private String currentTab = "notes";
    private String currentKey = "";
    private boolean dark = false;
    private int accent = ACCENTS[0];
    private String lastNativeIcon = "";

    private RichEditor editor;
    private LinearLayout dateStrip;
    private TextView dateLabel, saveBadge, wordCount, stickySub;
    private ImageView aboutLogo;
    private LinearLayout stickyList;
    private TextView undoBtn, redoBtn;
    private Runnable saveTask;
    private boolean dirty = false;
    private Dialog openDialog;

    /* ---------- 工具 ---------- */
    private float dp(float v) { return TypedValue.applyDimension(TypedValue.COMPLEX_UNIT_DIP, v, getResources().getDisplayMetrics()); }
    private int px(float v) { return Math.round(dp(v)); }
    private void putS(String key, Object value) {
        try { S.put(key, value); } catch (Exception ignored) {}
    }

    private boolean isNightNow() {
        return (getResources().getConfiguration().uiMode & android.content.res.Configuration.UI_MODE_NIGHT_MASK)
                == android.content.res.Configuration.UI_MODE_NIGHT_YES;
    }

    @SuppressLint("UseCompatLoadingForDrawables")
    private Drawable icon(int res, int color) {
        Drawable d = getResources().getDrawable(res, null).mutate();
        d.setColorFilter(color, PorterDuff.Mode.SRC_IN);
        return d;
    }

    private static GradientDrawable round(int fill, float radiusDp) {
        GradientDrawable g = new GradientDrawable();
        g.setColor(fill);
        g.setCornerRadius(radiusDp);
        return g;
    }

    private TextView label(String text, int sizeSp, int color, boolean bold) {
        TextView t = new TextView(this);
        t.setText(text);
        t.setTextSize(TypedValue.COMPLEX_UNIT_SP, sizeSp);
        t.setTextColor(color);
        if (bold) t.setTypeface(null, Typeface.BOLD);
        return t;
    }

    private LinearLayout row(int gravity) {
        LinearLayout l = new LinearLayout(this);
        l.setOrientation(LinearLayout.HORIZONTAL);
        l.setGravity(gravity);
        return l;
    }

    private LinearLayout col() {
        LinearLayout l = new LinearLayout(this);
        l.setOrientation(LinearLayout.VERTICAL);
        return l;
    }

    private GlassView glassCard(int radiusDp) {
        GlassView g = new GlassView(this);
        g.configure(S.optString("glass", "mi"), S.optInt("alpha", 62), px(radiusDp), S.optInt("gloss", 70), dark);
        glassCards.add(g);
        return g;
    }

    private TextView iconButton(int res, int sizeDp, int color, View.OnClickListener l) {
        TextView b = new TextView(this);
        b.setBackground(round(dark ? 0x33FFFFFF : 0xB3FFFFFF, sizeDp * 0.36f));
        b.setCompoundDrawablesWithIntrinsicBounds(icon(res, color), null, null, null);
        b.setPadding(px(8), px(8), px(8), px(8));
        b.setGravity(Gravity.CENTER);
        b.setMinimumWidth(px(sizeDp));
        b.setMinimumHeight(px(sizeDp));
        b.setOnClickListener(l);
        return b;
    }

    private void toast(String s) { Toast.makeText(this, s, Toast.LENGTH_SHORT).show(); }

    /* ---------- 生命周期 ---------- */
    @SuppressLint("SetJavaScriptEnabled")
    @Override
    protected void onCreate(Bundle savedInstanceState) {
        super.onCreate(savedInstanceState);
        store = new Store(this);
        S = store.loadSettings();
        if (!S.has("glass")) {
            try {
                S.put("glass", "mi").put("nav", "ios").put("icon", "light").put("theme", "auto")
                        .put("accent", "azure").put("fontSize", 16).put("blur", 32)
                        .put("alpha", 62).put("radius", 22).put("gloss", 70).put("ambient", true).put("nasUrl", "");
            } catch (Exception ignored) {}
        }
        // 启动第一时间规范化桌面入口，避免覆盖安装后出现双图标
        String initIcon = S.optString("icon", "light");
        lastNativeIcon = "auto".equals(initIcon) ? "auto" : initIcon;
        setNativeIcon("auto".equals(initIcon) ? (isNightNow() ? "dark" : "light") : initIcon);

        Window w = getWindow();
        // 小米原生状态栏：同色不透明，不穿透、不透壁纸；内容由 statusSpacer 精确避让状态栏
        WindowCompat.setDecorFitsSystemWindows(w, false);
        w.addFlags(WindowManager.LayoutParams.FLAG_DRAWS_SYSTEM_BAR_BACKGROUNDS);
        if (Build.VERSION.SDK_INT >= 28) w.setNavigationBarDividerColor(Color.TRANSPARENT);
        if (Build.VERSION.SDK_INT >= 29) w.setNavigationBarContrastEnforced(false);
        w.getDecorView().setSystemUiVisibility(
                View.SYSTEM_UI_FLAG_LAYOUT_STABLE | View.SYSTEM_UI_FLAG_LAYOUT_FULLSCREEN
                        | View.SYSTEM_UI_FLAG_LAYOUT_HIDE_NAVIGATION);

        buildRoot();
        ViewCompat.setOnApplyWindowInsetsListener(w.getDecorView(), (v, insets) -> {
            statusTop = insets.getInsets(WindowInsetsCompat.Type.statusBars()).top;
            navBottom = insets.getInsets(WindowInsetsCompat.Type.navigationBars()).bottom;
            statusSpacer.getLayoutParams().height = statusTop;
            statusSpacer.setBackgroundColor(pageBgColor());
            statusSpacer.requestLayout();
            applyNavLayout();
            return insets;
        });
        applySettings();
        buildNotesPage();
        buildStickiesPage();
        buildSettingsPage();
        buildNavBar();
        switchTab("notes");
        loadKeysAndOpenFirst();
        root.post(this::captureBackdrop);
    }

    private void buildRoot() {
        root = new FrameLayout(this);
        ambient = new View(this);
        ambient.setBackground(new GradientDrawable(GradientDrawable.Orientation.TL_BR,
                new int[]{0x144A7CFF, 0x0C22C3D6, 0x0A7C6CF6}));
        root.addView(ambient, new FrameLayout.LayoutParams(-1, -1));

        rootShell = col();
        statusSpacer = new View(this);
        rootShell.addView(statusSpacer, new LinearLayout.LayoutParams(-1, 0));
        pageHost = new FrameLayout(this);
        rootShell.addView(pageHost, new LinearLayout.LayoutParams(-1, 0, 1));
        root.addView(rootShell, new FrameLayout.LayoutParams(-1, -1));
        setContentView(root);
    }

    private int pageBgColor() { return dark ? 0xFF0F1726 : 0xFFF1F5FB; }

    /* ---------- 设置应用 ---------- */
    private void applySettings() {
        String theme = S.optString("theme", "auto");
        dark = "dark".equals(theme) || ("auto".equals(theme) && isNightNow());
        String ak = S.optString("accent", "azure");
        accent = ACCENTS[0];
        for (int i = 0; i < ACCENT_KEYS.length; i++) if (ACCENT_KEYS[i].equals(ak)) accent = ACCENTS[i];

        int blur = S.optInt("blur", 32);
        String glass = S.optString("glass", "mi");
        int bg = pageBgColor();
        root.setBackgroundColor(bg);
        statusSpacer.setBackgroundColor(bg);
        ambient.setAlpha(0.35f + Math.max(8, Math.min(64, blur)) / 64f * 0.65f);
        ambient.setVisibility(S.optBoolean("ambient", true) && !"solid".equals(glass) ? View.VISIBLE : View.GONE);

        String nav = S.optString("nav", "auto");
        applyNavLayout();
        for (GlassView g : glassCards) {
            g.configure(glass, S.optInt("alpha", 62), px(S.optInt("radius", 22)), S.optInt("gloss", 70), dark);
        }
        int textColor = dark ? 0xFFEAF1FF : 0xFF16253D;
        int muted = dark ? 0xFF93A4C2 : 0xFF6D7F9C;
        if (editor != null) editor.setEditorStyle(textColor, dark ? 0xFF647694 : 0xFF9AA9C0, S.optInt("fontSize", 16));
        if (dateLabel != null) dateLabel.setTextColor(accent);
        if (saveBadge != null) saveBadge.setTextColor(muted);
        if (wordCount != null) wordCount.setTextColor(muted);
        if (stickySub != null) stickySub.setTextColor(muted);
        Window w = getWindow();
        w.setStatusBarColor(bg);
        w.setNavigationBarColor(bg);
        WindowInsetsControllerCompat c = WindowCompat.getInsetsController(w, w.getDecorView());
        c.setAppearanceLightStatusBars(!dark);
        c.setAppearanceLightNavigationBars(!dark);

        String iconMode = "auto".equals(S.optString("icon", "light")) ? (dark ? "dark" : "light") : S.optString("icon", "light");
        if (aboutLogo != null) aboutLogo.setImageResource("dark".equals(iconMode) ? R.mipmap.ic_launcher_dark_flat : R.mipmap.ic_launcher_light_flat);
        if (!iconMode.equals(lastNativeIcon)) {
            setNativeIcon(iconMode);
            lastNativeIcon = iconMode;
        }
        root.post(this::captureBackdrop);
    }

    private void setNativeIcon(String which) {
        try {
            PackageManager pm = getPackageManager();
            ComponentName light = new ComponentName(this, "com.dailynote.mobile.AliasLight");
            ComponentName darkC = new ComponentName(this, "com.dailynote.mobile.AliasDark");
            boolean wantDark = "dark".equals(which);
            ComponentName target = wantDark ? darkC : light;
            ComponentName other = wantDark ? light : darkC;
            // 绝不禁用当前正在启动的入口：否则小米会直接把刚启动的 Activity 杀掉（表现为闪退）
            String started = "";
            Intent it = getIntent();
            if (it != null && it.getComponent() != null) started = it.getComponent().getShortClassName();
            boolean otherIsCurrent = started.endsWith(other.getShortClassName());
            if (!otherIsCurrent) {
                pm.setComponentEnabledSetting(other, PackageManager.COMPONENT_ENABLED_STATE_DISABLED, PackageManager.DONT_KILL_APP);
            }
            pm.setComponentEnabledSetting(target, PackageManager.COMPONENT_ENABLED_STATE_ENABLED, PackageManager.DONT_KILL_APP);
        } catch (Throwable ignored) {}
    }

    /* ---------- 每日速记页 ---------- */
    private void buildNotesPage() {
        ScrollView scroll = new ScrollView(this);
        scroll.setFillViewport(true);
        LinearLayout body = col();
        body.setPadding(px(16), px(6), px(16), px(10));
        int textColor = dark ? 0xFFEAF1FF : 0xFF16253D;
        int muted = dark ? 0xFF93A4C2 : 0xFF6D7F9C;

        // 顶栏：不显示应用图标与标题，仅保留搜索与日期按钮
        LinearLayout head = row(Gravity.END);
        head.setPadding(0, px(2), 0, px(10));
        head.addView(iconButton(R.drawable.ic_search, 40, textColor, v -> openSearch()));
        head.addView(iconButton(R.drawable.ic_calendar, 40, textColor, v -> openDatePicker(null)));
        body.addView(head, new LinearLayout.LayoutParams(-1, -2));

        dateStrip = new LinearLayout(this);
        dateStrip.setOrientation(LinearLayout.HORIZONTAL);
        HorizontalScrollView hsv = new HorizontalScrollView(this);
        hsv.setHorizontalScrollBarEnabled(false);
        hsv.addView(dateStrip);
        body.addView(hsv, new LinearLayout.LayoutParams(-1, -2, 0));
        ((LinearLayout.LayoutParams) hsv.getLayoutParams()).bottomMargin = px(12);

        GlassView card = glassCard(S.optInt("radius", 22));
        LinearLayout cardBody = col();
        cardBody.setPadding(px(14), px(12), px(14), px(10));

        LinearLayout cardHead = row(Gravity.CENTER_VERTICAL);
        dateLabel = label("—", 15, accent, true);
        dateLabel.setBackground(round(dark ? 0x22FFFFFF : 0x1A3676F5, 12));
        dateLabel.setPadding(px(12), px(6), px(12), px(6));
        dateLabel.setOnClickListener(v -> openDatePicker(null));
        cardHead.addView(dateLabel);
        View spacer = new View(this);
        cardHead.addView(spacer, new LinearLayout.LayoutParams(0, 1, 1));
        saveBadge = label("已保存", 11, muted, false);
        cardHead.addView(saveBadge);
        cardHead.addView(iconButton(R.drawable.ic_more, 32, textColor, v -> openNoteMenu()));
        cardBody.addView(cardHead, new LinearLayout.LayoutParams(-1, -2));

        HorizontalScrollView fmtScroll = new HorizontalScrollView(this);
        fmtScroll.setHorizontalScrollBarEnabled(false);
        LinearLayout fmt = row(Gravity.CENTER_VERTICAL);
        fmt.setPadding(0, px(8), 0, px(6));
        fmt.setBackground(round(dark ? 0x14FFFFFF : 0x0D000000, 12));
        undoBtn = fmtText("↶", textColor, v -> { editor.doUndo(); syncUndoButtons(); });
        redoBtn = fmtText("↷", textColor, v -> { editor.doRedo(); syncUndoButtons(); });
        fmt.addView(undoBtn);
        fmt.addView(redoBtn);
        TextView sep = fmtText("|", muted, null);
        sep.setMinWidth(px(8));
        fmt.addView(sep);
        fmt.addView(fmtText("B", textColor, v -> editor.applyFormat("bold")));
        fmt.addView(fmtText("I", textColor, v -> editor.applyFormat("italic")));
        fmt.addView(fmtText("U", textColor, v -> editor.applyFormat("underline")));
        fmt.addView(fmtText("S", textColor, v -> editor.applyFormat("strike")));
        fmt.addView(fmtText("A−", textColor, v -> editor.applyFormat("sizeDown")));
        fmt.addView(fmtText("A+", textColor, v -> editor.applyFormat("sizeUp")));
        fmt.addView(fmtText("●", accent, v -> editor.applyFormat("color")));
        fmtScroll.addView(fmt);
        cardBody.addView(fmtScroll, new LinearLayout.LayoutParams(-1, -2));

        editor = new RichEditor(this);
        editor.setHint("写下今天的第一条…");
        editor.setRules(new JSONArray());
        editor.setAccentColor(accent);
        editor.setEditorStyle(textColor, dark ? 0xFF647694 : 0xFF9AA9C0, S.optInt("fontSize", 16));
        editor.setMinHeight(px(380));
        editor.setOnChangedListener(d -> {
            dirty = true;
            setSaveBadge("保存中…", accent);
            scheduleSave();
        });
        cardBody.addView(editor, new LinearLayout.LayoutParams(-1, -2, 1));

        LinearLayout foot = row(Gravity.CENTER_VERTICAL);
        wordCount = label("0 字", 11, muted, false);
        foot.addView(wordCount);
        View sp2 = new View(this);
        foot.addView(sp2, new LinearLayout.LayoutParams(0, 1, 1));
        foot.addView(label("自动编号 · 自动保存", 11, muted, false));
        cardBody.addView(foot, new LinearLayout.LayoutParams(-1, -2));

        card.addView(cardBody, new FrameLayout.LayoutParams(-1, -1));
        body.addView(card, new LinearLayout.LayoutParams(-1, -2, 1));
        scroll.addView(body, new ScrollView.LayoutParams(-1, -1));
        pageNotes = scroll;
    }

    private TextView fmtText(String text, int color, View.OnClickListener l) {
        TextView t = label(text, 14, color, true);
        t.setGravity(Gravity.CENTER);
        t.setMinWidth(px(28));
        t.setPadding(px(3), px(5), px(3), px(5));
        t.setOnClickListener(l);
        return t;
    }

    private void syncUndoButtons() {
        if (undoBtn != null) undoBtn.setAlpha(editor.canUndo() ? 1f : 0.35f);
        if (redoBtn != null) redoBtn.setAlpha(editor.canRedo() ? 1f : 0.35f);
    }

    private void setSaveBadge(String text, int color) {
        if (saveBadge != null) { saveBadge.setText(text); saveBadge.setTextColor(color); }
    }

    private void renderDateStrip() {
        dateStrip.removeAllViews();
        int muted = dark ? 0xFF93A4C2 : 0xFF6D7F9C;
        for (String key : store.listKeys()) {
            TextView chip = label(key.length() >= 10 ? key.substring(5) : key, 12,
                    key.equals(currentKey) ? Color.WHITE : muted, true);
            chip.setPadding(px(12), px(6), px(12), px(6));
            chip.setBackground(round(key.equals(currentKey) ? accent : (dark ? 0x2AFFFFFF : 0x8FFFFFFF), 14));
            chip.setOnClickListener(v -> openNote(key));
            dateStrip.addView(chip, new LinearLayout.LayoutParams(-2, -2));
            ((LinearLayout.LayoutParams) chip.getLayoutParams()).setMargins(0, 0, px(8), 0);
        }
        TextView add = label("＋ 新建", 12, muted, true);
        add.setPadding(px(12), px(6), px(12), px(6));
        add.setBackground(round(dark ? 0x22FFFFFF : 0x8FFFFFFF, 14));
        add.setOnClickListener(v -> openDatePicker(null));
        dateStrip.addView(add, new LinearLayout.LayoutParams(-2, -2));
    }

    private void loadKeysAndOpenFirst() {
        List<String> keys = store.listKeys();
        String key = keys.isEmpty() ? Store.today() : keys.get(0);
        openNote(key);
    }

    private void openNote(String key) {
        if (dirty) saveNow();
        currentKey = key;
        JSONObject d = store.readNote(key);
        editor.setHtml(d.optString("html", ""));
        dateLabel.setText(key.length() >= 10 ? key.substring(0, 10) + " " + weekdayOf(key) : key);
        wordCount.setText(editor.getText().toString().replaceAll("\\s", "").length() + " 字");
        syncUndoButtons();
        setSaveBadge("已保存", dark ? 0xFF93A4C2 : 0xFF6D7F9C);
        renderDateStrip();
        dirty = false;
    }

    private static String weekdayOf(String date) {
        try {
            Date d = new SimpleDateFormat("yyyy-MM-dd", Locale.CHINA).parse(date.substring(0, 10));
            return new SimpleDateFormat("EEE", Locale.CHINA).format(d);
        } catch (Exception e) { return ""; }
    }

    private void scheduleSave() {
        if (saveTask != null) ui.removeCallbacks(saveTask);
        saveTask = this::saveNow;
        ui.postDelayed(saveTask, 600);
    }

    private void saveNow() {
        if (saveTask != null) { ui.removeCallbacks(saveTask); saveTask = null; }
        if (editor == null || currentKey.isEmpty()) return;
        String html = editor.getHtml();
        String text = Store.htmlToText(html);
        store.writeNote(currentKey, html, text);
        wordCount.setText(text.replaceAll("\\s", "").length() + " 字");
        setSaveBadge("已保存", dark ? 0xFF93A4C2 : 0xFF6D7F9C);
        dirty = false;
        syncUndoButtons();
        final String url = S.optString("nasUrl", "");
        if (!url.isEmpty()) {
            pool.execute(() -> {
                try { store.syncToNas(url); }
                catch (Exception ignored) {}
            });
        }
    }

    @Override
    protected void onPause() {
        super.onPause();
        saveNow();
    }

    /* ---------- 便签页 ---------- */
    private void buildStickiesPage() {
        ScrollView scroll = new ScrollView(this);
        LinearLayout body = col();
        body.setPadding(px(16), px(6), px(16), px(10));
        int textColor = dark ? 0xFFEAF1FF : 0xFF16253D;
        int muted = dark ? 0xFF93A4C2 : 0xFF6D7F9C;

        LinearLayout head = row(Gravity.CENTER_VERTICAL);
        LinearLayout titleBox = col();
        titleBox.addView(label("便签", 22, textColor, true));
        stickySub = label("0 张便签", 12, muted, false);
        titleBox.addView(stickySub);
        head.addView(titleBox, new LinearLayout.LayoutParams(0, -2, 1));
        head.addView(iconButton(R.drawable.ic_plus, 40, textColor, v -> editSticky(null)));
        body.addView(head, new LinearLayout.LayoutParams(-1, -2));
        body.addView(label("轻松记下临时事项，与 Windows / 飞牛端共用数据", 11, muted, false));

        stickyList = col();
        body.addView(stickyList, new LinearLayout.LayoutParams(-1, -2));
        scroll.addView(body, new ScrollView.LayoutParams(-1, -1));
        pageStickies = scroll;
    }

    private void renderStickies() {
        stickyList.removeAllViews();
        JSONArray arr = store.readStickies().optJSONArray("stickies");
        int count = arr == null ? 0 : arr.length();
        stickySub.setText(count + " 张便签");
        if (count == 0) {
            TextView empty = label("还没有便签，点右上角 ＋ 新建", 13, dark ? 0xFF93A4C2 : 0xFF6D7F9C, false);
            empty.setGravity(Gravity.CENTER);
            empty.setPadding(0, px(70), 0, px(70));
            stickyList.addView(empty);
            return;
        }
        int textColor = dark ? 0xFFEAF1FF : 0xFF16253D;
        int muted = dark ? 0xFF93A4C2 : 0xFF6D7F9C;
        for (int i = 0; i < count; i++) {
            JSONObject it = arr.optJSONObject(i);
            if (it == null) continue;
            GlassView card = glassCard(S.optInt("radius", 22));
            LinearLayout c = col();
            c.setPadding(px(14), px(12), px(14), px(12));
            c.addView(label(it.optString("name", "未命名便签"), 14, textColor, true));
            String txt = Store.htmlToText(it.optString("html", ""));
            if (txt.isEmpty()) txt = it.optString("text", "");
            if (txt.length() > 120) txt = txt.substring(0, 120) + "…";
            c.addView(label(txt.isEmpty() ? "（空白便签）" : txt, 12, muted, false));
            c.addView(label(it.optString("updated", ""), 10, muted, false));
            card.addView(c, new FrameLayout.LayoutParams(-1, -2));
            card.setOnClickListener(v -> editSticky(it));
            stickyList.addView(card, new LinearLayout.LayoutParams(-1, -2));
            ((LinearLayout.LayoutParams) card.getLayoutParams()).bottomMargin = px(10);
        }
    }

    /* ---------- 设置页 ---------- */
    private final List<Runnable> settingsRefresh = new ArrayList<>();
    private TextView syncTitle, syncDesc;

    private void buildSettingsPage() {
        ScrollView scroll = new ScrollView(this);
        LinearLayout body = col();
        body.setPadding(px(16), px(6), px(16), px(10));
        int textColor = dark ? 0xFFEAF1FF : 0xFF16253D;
        int muted = dark ? 0xFF93A4C2 : 0xFF6D7F9C;

        body.addView(label("设置", 22, textColor, true));
        body.addView(label("外观 · 显示效果 · 数据", 12, muted, false));

        // ===== 显示效果 =====
        body.addView(groupTitle("显示效果", muted));
        GlassView g1 = glassCard(S.optInt("radius", 22));
        LinearLayout c1 = col();
        c1.setPadding(px(14), px(14), px(14), px(14));
        android.widget.GridLayout modeGrid = new android.widget.GridLayout(this);
        modeGrid.setColumnCount(2);
        String[] modes = {"mi", "ios", "blur", "solid"};
        String[] names = {"小米透明", "iPhone 玻璃", "柔和模糊", "纯净实色"};
        String[] descs = {"通栏 · 壁纸模糊", "折射 · 色散高光", "轻盈毛玻璃", "省电低负载"};
        for (int i = 0; i < 4; i++) {
            final String m = modes[i];
            LinearLayout item = col();
            item.setBackground(round(dark ? 0x18FFFFFF : 0x0D000000, 14));
            item.setPadding(px(9), px(9), px(9), px(9));
            item.addView(label(names[i], 12, textColor, true));
            item.addView(label(descs[i], 10, muted, false));
            item.setOnClickListener(v -> { putS("glass", m); store.saveSettings(S); applySettings(); refreshSettingsUI(); });
            android.widget.GridLayout.LayoutParams lp = new android.widget.GridLayout.LayoutParams();
            lp.width = 0;
            lp.columnSpec = android.widget.GridLayout.spec(i % 2, 1f);
            lp.setMargins(i % 2 == 0 ? 0 : px(8), 0, 0, px(8));
            modeGrid.addView(item, lp);
            settingsRefresh.add(() -> {
                boolean on = m.equals(S.optString("glass", "mi"));
                item.setBackground(round(on ? (dark ? 0x33FFFFFF : 0x224A7CFF) : (dark ? 0x18FFFFFF : 0x0D000000), 14));
            });
        }
        c1.addView(modeGrid, new LinearLayout.LayoutParams(-1, -2));
        c1.addView(segRow("导航栏", new String[]{"ios", "mi"}, new String[]{"悬浮玻璃胶囊", "小米通栏"}, "nav"));
        c1.addView(sliderRow("氛围强度", "blur", 8, 64));
        c1.addView(sliderRow("通透度", "alpha", 30, 95));
        c1.addView(sliderRow("圆角", "radius", 10, 30));
        c1.addView(sliderRow("边缘光泽", "gloss", 0, 100));
        g1.addView(c1, new FrameLayout.LayoutParams(-1, -2));
        body.addView(g1);

        // ===== 外观 =====
        body.addView(groupTitle("外观", muted));
        GlassView g2 = glassCard(S.optInt("radius", 22));
        LinearLayout c2 = col();
        c2.setPadding(px(14), px(10), px(14), px(10));
        c2.addView(segRow("主题", new String[]{"light", "dark", "auto"}, new String[]{"浅色", "深色", "跟随系统"}, "theme"));
        c2.addView(segRow("桌面图标", new String[]{"light", "dark", "auto"}, new String[]{"浅色", "深色", "跟随主题"}, "icon"));
        c2.addView(segRow("正文字号", new String[]{"15", "16", "18", "20"}, new String[]{"小", "标准", "大", "特大"}, "fontSize"));
        LinearLayout accentRow = row(Gravity.CENTER_VERTICAL);
        accentRow.setPadding(0, px(8), 0, px(8));
        accentRow.addView(label("强调色", 13, textColor, true), new LinearLayout.LayoutParams(0, -2, 1));
        LinearLayout dots = row(Gravity.CENTER_VERTICAL);
        for (int i = 0; i < ACCENTS.length; i++) {
            final int col = ACCENTS[i]; final String key = ACCENT_KEYS[i];
            View dot = new View(this);
            dot.setBackground(round(col, 20));
            dot.setOnClickListener(v -> { putS("accent", key); store.saveSettings(S); applySettings(); refreshSettingsUI(); });
            dots.addView(dot, new LinearLayout.LayoutParams(px(24), px(24)));
            ((LinearLayout.LayoutParams) dot.getLayoutParams()).setMarginStart(px(8));
            settingsRefresh.add(() -> {
                boolean on = S.optString("accent", "azure").equals(key);
                dot.setScaleX(on ? 1.18f : 1f);
                dot.setScaleY(on ? 1.18f : 1f);
            });
        }
        accentRow.addView(dots);
        c2.addView(accentRow);
        g2.addView(c2, new FrameLayout.LayoutParams(-1, -2));
        body.addView(g2);

        // ===== 数据与同步 =====
        body.addView(groupTitle("数据与同步", muted));
        GlassView g3 = glassCard(S.optInt("radius", 22));
        LinearLayout c3 = col();
        c3.setPadding(px(14), px(14), px(14), px(14));
        LinearLayout syncRow = row(Gravity.CENTER_VERTICAL);
        syncRow.addView(iconButton(R.drawable.ic_cloud, 38, accent, null));
        LinearLayout st = col();
        syncTitle = label("本地模式", 13, textColor, true);
        syncDesc = label("数据保存在手机本地，可随时连接飞牛同步", 11, muted, false);
        st.addView(syncTitle); st.addView(syncDesc);
        syncRow.addView(st, new LinearLayout.LayoutParams(0, -2, 1));
        c3.addView(syncRow);

        LinearLayout urlRow = row(Gravity.CENTER_VERTICAL);
        EditText urlInput = new EditText(this);
        urlInput.setHint("飞牛地址，如 http://192.168.1.10:8080");
        urlInput.setText(S.optString("nasUrl", ""));
        urlInput.setTextSize(TypedValue.COMPLEX_UNIT_SP, 12);
        urlInput.setSingleLine(true);
        urlInput.setTextColor(textColor);
        urlInput.setHintTextColor(muted);
        urlRow.addView(urlInput, new LinearLayout.LayoutParams(0, -2, 1));
        TextView conn = pill("连接", true, v -> {
            String u = urlInput.getText().toString().trim().replaceAll("/+$", "");
            putS("nasUrl", u); store.saveSettings(S);
            if (u.isEmpty()) { refreshSyncLabel(); toast("已切换为本地模式"); return; }
            toast("正在连接…");
            pool.execute(() -> {
                try {
                    JSONObject h = new JSONObject(Store.request("GET", u + "/api/health", null));
                    ui.post(() -> { refreshSyncLabel(); toast("连接成功 · v" + h.optString("version", "")); });
                    store.syncFromNas(u);
                    ui.post(() -> { openNote(currentKey); renderStickies(); });
                } catch (Exception e) {
                    ui.post(() -> toast("连接失败：" + e.getMessage()));
                }
            });
        });
        urlRow.addView(conn, new LinearLayout.LayoutParams(-2, -2));
        c3.addView(urlRow, new LinearLayout.LayoutParams(-1, -2));

        LinearLayout btns = row(Gravity.CENTER_VERTICAL);
        btns.addView(pill("立即同步", false, v -> syncNow()));
        btns.addView(pill("导出备份", false, v -> doExport()));
        btns.addView(pill("导入 .hx", false, v -> doImport()));
        c3.addView(btns);
        g3.addView(c3, new FrameLayout.LayoutParams(-1, -2));
        body.addView(g3);

        // ===== 关于 =====
        body.addView(groupTitle("关于", muted));
        GlassView g4 = glassCard(S.optInt("radius", 22));
        LinearLayout c4 = row(Gravity.CENTER_VERTICAL);
        c4.setPadding(px(14), px(14), px(14), px(14));
        ImageView logo = new ImageView(this);
        aboutLogo = logo;
        String curIcon = "auto".equals(S.optString("icon", "light")) ? (dark ? "dark" : "light") : S.optString("icon", "light");
        logo.setImageResource("dark".equals(curIcon) ? R.mipmap.ic_launcher_dark_flat : R.mipmap.ic_launcher_light_flat);
        c4.addView(logo, new LinearLayout.LayoutParams(px(52), px(52)));
        LinearLayout at = col();
        at.addView(label("每日速记 · 安卓版", 14, textColor, true));
        at.addView(label("v1.0.8.7 · 少年如故", 11, accent, false));
        at.addView(label("轻量、顺手的日常记录工具。与 Windows 桌面版、飞牛版共用 .hx 数据格式，可连接飞牛实现多端同步。", 11, muted, false));
        LinearLayout.LayoutParams atLp = new LinearLayout.LayoutParams(0, -2, 1);
        atLp.setMarginStart(px(12));
        c4.addView(at, atLp);
        g4.addView(c4, new FrameLayout.LayoutParams(-1, -2));
        body.addView(g4);

        scroll.addView(body, new ScrollView.LayoutParams(-1, -1));
        pageSettings = scroll;
        refreshSettingsUI();
        refreshSyncLabel();
    }

    private TextView groupTitle(String text, int muted) {
        TextView t = label(text, 12, muted, true);
        t.setPadding(px(4), px(14), px(4), px(8));
        return t;
    }

    private View segRow(String title, String[] vals, String[] labels, String key) {
        LinearLayout r = row(Gravity.CENTER_VERTICAL);
        r.setPadding(0, px(8), 0, px(8));
        r.addView(label(title, 13, dark ? 0xFFEAF1FF : 0xFF16253D, true), new LinearLayout.LayoutParams(0, -2, 1));
        LinearLayout seg = row(Gravity.CENTER_VERTICAL);
        seg.setBackground(round(dark ? 0x22FFFFFF : 0x1A000000, 11));
        seg.setPadding(px(3), px(3), px(3), px(3));
        final List<TextView> btns = new ArrayList<>();
        for (int i = 0; i < vals.length; i++) {
            final String v = vals[i];
            TextView b = label(labels[i], 11, dark ? 0xFF93A4C2 : 0xFF6D7F9C, false);
            b.setPadding(px(9), px(5), px(9), px(5));
            b.setOnClickListener(vv -> {
                putS(key, v); store.saveSettings(S); applySettings(); refreshSettingsUI();
            });
            seg.addView(b, new LinearLayout.LayoutParams(-2, -2));
            btns.add(b);
        }
        settingsRefresh.add(() -> {
            for (int i = 0; i < btns.size(); i++) {
                boolean on = vals[i].equals(String.valueOf(S.optString(key, "")))
                        || (key.equals("fontSize") && String.valueOf(S.optInt("fontSize", 16)).equals(vals[i]));
                btns.get(i).setTextColor(on ? Color.WHITE : (dark ? 0xFF93A4C2 : 0xFF6D7F9C));
                btns.get(i).setBackground(round(on ? accent : Color.TRANSPARENT, 8));
                btns.get(i).setTypeface(null, on ? Typeface.BOLD : Typeface.NORMAL);
            }
        });
        r.addView(seg);
        return r;
    }

    private View sliderRow(String title, String key, int min, int max) {
        LinearLayout r = row(Gravity.CENTER_VERTICAL);
        r.setPadding(0, px(6), 0, px(6));
        r.addView(label(title, 12, dark ? 0xFF93A4C2 : 0xFF6D7F9C, true), new LinearLayout.LayoutParams(px(64), -2));
        SeekBar sb = new SeekBar(this);
        sb.setMax(max - min);
        sb.setProgress(S.optInt(key, 24) - min);
        TextView val = label("", 11, dark ? 0xFF93A4C2 : 0xFF6D7F9C, false);
        val.setMinWidth(px(40));
        val.setGravity(Gravity.END);
        sb.setOnSeekBarChangeListener(new SeekBar.OnSeekBarChangeListener() {
            @Override public void onProgressChanged(SeekBar s, int p, boolean fromUser) {
                if (!fromUser) return;
                putS(key, p + min);
                val.setText((p + min) + (key.equals("gloss") ? "%" : ""));
                store.saveSettings(S);
                applySettings();
            }
            @Override public void onStartTrackingTouch(SeekBar s) {}
            @Override public void onStopTrackingTouch(SeekBar s) {}
        });
        settingsRefresh.add(() -> {
            sb.setProgress(S.optInt(key, 24) - min);
            val.setText(S.optInt(key, 24) + (key.equals("gloss") ? "%" : ""));
        });
        r.addView(sb, new LinearLayout.LayoutParams(0, -2, 1));
        r.addView(val);
        return r;
    }

    private TextView pill(String text, boolean primary, View.OnClickListener l) {
        TextView t = label(text, 12, primary ? Color.WHITE : (dark ? 0xFFEAF1FF : 0xFF16253D), true);
        t.setGravity(Gravity.CENTER);
        t.setPadding(px(12), px(8), px(12), px(8));
        t.setBackground(round(primary ? accent : (dark ? 0x2AFFFFFF : 0x8FFFFFFF), 11));
        t.setOnClickListener(l);
        return t;
    }

    private void refreshSettingsUI() {
        for (Runnable r : settingsRefresh) r.run();
    }

    private void refreshSyncLabel() {
        if (syncTitle == null || syncDesc == null) return;
        String u = S.optString("nasUrl", "");
        if (u.isEmpty()) {
            syncTitle.setText("本地模式");
            syncDesc.setText("数据保存在手机本地，可随时连接飞牛同步");
        } else {
            syncTitle.setText("飞牛同步");
            syncDesc.setText(u);
        }
    }

    private void syncNow() {
        String u = S.optString("nasUrl", "");
        if (u.isEmpty()) { toast("未设置飞牛地址，当前为本地模式"); return; }
        toast("同步中…");
        pool.execute(() -> {
            try {
                store.syncFromNas(u);
                store.syncToNas(u);
                ui.post(() -> {
                    openNote(currentKey);
                    renderStickies();
                    toast("同步完成");
                });
            } catch (Exception e) {
                ui.post(() -> toast("同步失败：" + e.getMessage()));
            }
        });
    }

    /* ---------- 底部导航 ---------- */
    private void buildNavBar() {
        navBar = new GlassView(this);
        navIndicator = new View(this);
        navBar.addView(navIndicator, new FrameLayout.LayoutParams(-2, -2));
        navRow = new LinearLayout(this);
        navRow.setOrientation(LinearLayout.HORIZONTAL);
        for (int i = 0; i < 3; i++) {
            LinearLayout item = col();
            item.setGravity(Gravity.CENTER);
            ImageView iv = new ImageView(this);
            iv.setImageResource(TAB_ICONS[i]);
            item.addView(iv, new LinearLayout.LayoutParams(px(21), px(21)));
            TextView tv = label(TAB_LABELS[i], 10, Color.WHITE, false);
            item.addView(tv, new LinearLayout.LayoutParams(-2, -2));
            item.setTag(new Object[]{iv, tv});
            final String tab = TABS[i];
            item.setOnClickListener(v -> { if (dirty) saveNow(); switchTab(tab); });
            // GlassNavigationBar 的按下 / 回弹反馈
            item.setOnTouchListener((v, e) -> {
                if (e.getAction() == MotionEvent.ACTION_DOWN) {
                    v.animate().scaleX(0.94f).scaleY(0.94f).setDuration(90).start();
                } else if (e.getAction() == MotionEvent.ACTION_UP || e.getAction() == MotionEvent.ACTION_CANCEL) {
                    v.animate().scaleX(1f).scaleY(1f).setDuration(200)
                            .setInterpolator(new OvershootInterpolator(1.2f)).start();
                }
                return false;
            });
            navRow.addView(item, new LinearLayout.LayoutParams(0, -1, 1f));
            navItems.add(item);
        }
        navBar.addView(navRow, new FrameLayout.LayoutParams(-1, -1));
        root.addView(navBar, new FrameLayout.LayoutParams(-1, -2, Gravity.BOTTOM));
        applyNavLayout();
    }

    private void applyNavLayout() {
        String nav = S.optString("nav", "auto");
        // 默认按 Miuix GlassNavigationBar 悬浮玻璃胶囊；可选小米通栏
        String mode = "auto".equals(nav) ? "ios" : nav;
        boolean mi = "mi".equals(mode);
        // 页面内容统一避让底部导航与系统手势条，避免重叠
        rootShell.setPadding(0, 0, 0, mi ? px(56) + navBottom : px(54) + px(12) + navBottom + px(8));
        if (navBar == null) return;
        FrameLayout.LayoutParams lp = (FrameLayout.LayoutParams) navBar.getLayoutParams();
        int muted = dark ? 0xFF93A4C2 : 0xFF6D7F9C;
        if (mi) {
            navBar.configure("mi", 0, 0, 0, dark);
            navBar.setBackgroundColor(Color.TRANSPARENT);
            navBar.setElevation(0);
            lp.setMargins(0, 0, 0, navBottom);
            lp.height = px(56);
            navBar.setPadding(px(10), px(6), px(10), 0);
            navIndicator.setLayoutParams(new FrameLayout.LayoutParams(px(96), px(38)));
            navIndicator.setBackground(round(dark ? 0x26FFFFFF : 0x123676F5, 13));
        } else {
            // GlassNavigationBar：左右 24dp、高 54dp、全圆角胶囊、描边与投影、避让手势条
            navBar.configure(S.optString("glass", "ios"), S.optInt("alpha", 62), px(27), S.optInt("gloss", 70), dark);
            navBar.setBackgroundColor(Color.TRANSPARENT);
            navBar.setElevation(px(10));
            lp.setMargins(px(24), 0, px(24), navBottom + px(12));
            lp.height = px(54);
            navBar.setPadding(px(5), px(5), px(5), px(5));
            navIndicator.setLayoutParams(new FrameLayout.LayoutParams(px(96), px(44)));
            GradientDrawable ind = round(dark ? 0x30FFFFFF : 0x8CFFFFFF, 20);
            ind.setStroke(1, dark ? 0x2AFFFFFF : 0xB8FFFFFF);
            navIndicator.setBackground(ind);
        }
        navBar.setLayoutParams(lp);
        navBar.post(() -> { positionNavIndicator(); captureBackdrop(); });
        for (int i = 0; i < navItems.size(); i++) {
            View item = navItems.get(i);
            Object[] tags = (Object[]) item.getTag();
            boolean on = TABS[i].equals(currentTab);
            ((ImageView) tags[0]).setColorFilter(on ? accent : muted, PorterDuff.Mode.SRC_IN);
            ((TextView) tags[1]).setTextColor(on ? accent : muted);
        }
    }

    private void positionNavIndicator() {
        if (navIndicator == null || navBar == null) return;
        int idx = Math.max(0, TABS_INDEX(currentTab));
        int usable = navBar.getWidth() - navBar.getPaddingLeft() - navBar.getPaddingRight();
        float step = usable / 3f;
        navIndicator.setX(navBar.getPaddingLeft() + idx * step + (step - navIndicator.getWidth()) / 2f);
        navIndicator.setY(navBar.getPaddingTop());
    }

    private int TABS_INDEX(String tab) {
        for (int i = 0; i < TABS.length; i++) if (TABS[i].equals(tab)) return i;
        return 0;
    }

    private void switchTab(String tab) {
        currentTab = tab;
        pageHost.removeAllViews();
        View page = "notes".equals(tab) ? pageNotes : ("stickies".equals(tab) ? pageStickies : pageSettings);
        pageHost.addView(page, new FrameLayout.LayoutParams(-1, -1));
        if ("stickies".equals(tab)) renderStickies();
        if ("settings".equals(tab)) { refreshSettingsUI(); refreshSyncLabel(); }
        int muted = dark ? 0xFF93A4C2 : 0xFF6D7F9C;
        for (int i = 0; i < navItems.size(); i++) {
            View item = navItems.get(i);
            Object[] tags = (Object[]) item.getTag();
            boolean on = TABS[i].equals(tab);
            ((ImageView) tags[0]).setColorFilter(on ? accent : muted, PorterDuff.Mode.SRC_IN);
            ((TextView) tags[1]).setTextColor(on ? accent : muted);
            ((TextView) tags[1]).setTypeface(null, on ? Typeface.BOLD : Typeface.NORMAL);
        }
        navBar.post(this::positionNavIndicator);
        root.post(this::captureBackdrop);
    }

    private long lastBackdropCapture = 0;
    /** 采样页面内容供悬浮玻璃导航模糊（Miuix layerBackdrop 等价），不含玻璃栏自身 */
    private void captureBackdrop() {
        if (navBar == null || pageHost == null || pageHost.getWidth() <= 0 || pageHost.getHeight() <= 0) return;
        long now = System.currentTimeMillis();
        if (now - lastBackdropCapture < 120) return;
        lastBackdropCapture = now;
        int blur = Math.max(8, Math.min(64, S.optInt("blur", 32)));
        int scale = Math.max(3, Math.round(14 - blur / 7f));
        int bw = Math.max(1, pageHost.getWidth() / scale);
        int bh = Math.max(1, pageHost.getHeight() / scale);
        Bitmap b = Bitmap.createBitmap(bw, bh, Bitmap.Config.ARGB_8888);
        Canvas c = new Canvas(b);
        c.drawColor(pageBgColor());
        c.scale(1f / scale, 1f / scale);
        pageHost.draw(c);
        b = blurBitmap(b, Math.max(1, Math.round(blur / 12f)));
        int[] loc = new int[2];
        pageHost.getLocationOnScreen(loc);
        navBar.setBackdrop(b, loc[0], loc[1], pageHost.getWidth(), pageHost.getHeight());
    }

    /** 可分离均值模糊，3 遍近似高斯，消除低采样拉伸造成的竖条纹 */
    private static Bitmap blurBitmap(Bitmap src, int radius) {
        int w = src.getWidth(), h = src.getHeight();
        int[] px = new int[w * h];
        src.getPixels(px, 0, w, 0, 0, w, h);
        int[] tmp = new int[w * h];
        for (int pass = 0; pass < 3; pass++) {
            for (int y = 0; y < h; y++) {
                int row = y * w;
                long r = 0, g = 0, b = 0, a = 0;
                int cnt = 0;
                for (int x = 0; x <= radius && x < w; x++) {
                    int p = px[row + x];
                    a += (p >>> 24); r += (p >>> 16) & 0xFF; g += (p >>> 8) & 0xFF; b += p & 0xFF; cnt++;
                }
                for (int x = 0; x < w; x++) {
                    tmp[row + x] = ((int) (a / cnt) << 24) | ((int) (r / cnt) << 16)
                            | ((int) (g / cnt) << 8) | (int) (b / cnt);
                    int out = x - radius, in = x + radius + 1;
                    if (out >= 0) {
                        int p = px[row + out];
                        a -= (p >>> 24); r -= (p >>> 16) & 0xFF; g -= (p >>> 8) & 0xFF; b -= p & 0xFF; cnt--;
                    }
                    if (in < w) {
                        int p = px[row + in];
                        a += (p >>> 24); r += (p >>> 16) & 0xFF; g += (p >>> 8) & 0xFF; b += p & 0xFF; cnt++;
                    }
                }
            }
            for (int x = 0; x < w; x++) {
                long r = 0, g = 0, b = 0, a = 0;
                int cnt = 0;
                for (int y = 0; y <= radius && y < h; y++) {
                    int p = tmp[y * w + x];
                    a += (p >>> 24); r += (p >>> 16) & 0xFF; g += (p >>> 8) & 0xFF; b += p & 0xFF; cnt++;
                }
                for (int y = 0; y < h; y++) {
                    px[y * w + x] = ((int) (a / cnt) << 24) | ((int) (r / cnt) << 16)
                            | ((int) (g / cnt) << 8) | (int) (b / cnt);
                    int out = y - radius, in = y + radius + 1;
                    if (out >= 0) {
                        int p = tmp[out * w + x];
                        a -= (p >>> 24); r -= (p >>> 16) & 0xFF; g -= (p >>> 8) & 0xFF; b -= p & 0xFF; cnt--;
                    }
                    if (in < h) {
                        int p = tmp[in * w + x];
                        a += (p >>> 24); r += (p >>> 16) & 0xFF; g += (p >>> 8) & 0xFF; b += p & 0xFF; cnt++;
                    }
                }
            }
        }
        Bitmap out = Bitmap.createBitmap(w, h, Bitmap.Config.ARGB_8888);
        out.setPixels(px, 0, w, 0, 0, w, h);
        return out;
    }

    @Override
    protected void onResume() {
        super.onResume();
        root.post(this::captureBackdrop);
    }

    /* ---------- 弹窗 ---------- */
    private void showSheet(View content, int heightDp) {
        if (openDialog != null && openDialog.isShowing()) openDialog.dismiss();
        Dialog d = new Dialog(this, android.R.style.Theme_Translucent_NoTitleBar_Fullscreen);
        d.setContentView(content);
        Window w = d.getWindow();
        if (w != null) {
            w.setLayout(-1, heightDp > 0 ? px(heightDp) : -2);
            w.setGravity(Gravity.BOTTOM);
            w.setDimAmount(0.42f);
            w.setBackgroundDrawable(null);
        }
        content.setBackground(round(dark ? 0xFF19243A : 0xFFF8FAFE, 24));
        content.setPadding(px(16), px(16), px(16), px(16) + navBottom);
        openDialog = d;
        d.show();
    }

    private String pendingMoveKey = "";

    private void openDatePicker(String initialDate, String moveKey) {
        pendingMoveKey = moveKey == null ? "" : moveKey;
        LinearLayout box = col();
        box.addView(label(moveKey == null ? "选择日期" : "调整到其它日期", 16, dark ? 0xFFEAF1FF : 0xFF16253D, true));
        CalendarView cal = new CalendarView(this);
        try {
            long ms = new SimpleDateFormat("yyyy-MM-dd", Locale.CHINA).parse(initialDate != null ? initialDate : Store.today()).getTime();
            cal.setDate(ms);
        } catch (Exception ignored) {}
        cal.setOnDateChangeListener((v, y, m, d) -> {
            String date = String.format(Locale.CHINA, "%04d-%02d-%02d", y, m + 1, d);
            openDialog.dismiss();
            if (!pendingMoveKey.isEmpty()) {
                String moved = store.moveNote(pendingMoveKey, date);
                pendingMoveKey = "";
                loadKeysAndOpenFirst();
                toast("已调整到 " + moved);
            } else {
                openNote(store.nextKeyForDate(date));
            }
        });
        box.addView(cal, new LinearLayout.LayoutParams(-1, -2));
        TextView add = pill("＋ 在这一天新建一篇", true, v -> {
            Calendar c = Calendar.getInstance();
            c.setTimeInMillis(cal.getDate());
            String y = String.format(Locale.CHINA, "%04d-%02d-%02d",
                    c.get(Calendar.YEAR), c.get(Calendar.MONTH) + 1, c.get(Calendar.DAY_OF_MONTH));
            openDialog.dismiss();
            openNote(store.nextKeyForDate(y));
        });
        box.addView(add, new LinearLayout.LayoutParams(-1, -2));
        showSheet(box, 480);
    }

    private void openDatePicker(String initialDate) { openDatePicker(initialDate, null); }

    private void openSearch() {
        LinearLayout box = col();
        box.addView(label("搜索笔记", 16, dark ? 0xFFEAF1FF : 0xFF16253D, true));
        EditText input = new EditText(this);
        input.setHint("输入关键词…");
        input.setTextColor(dark ? 0xFFEAF1FF : 0xFF16253D);
        input.setHintTextColor(dark ? 0xFF93A4C2 : 0xFF6D7F9C);
        input.setSingleLine(true);
        box.addView(input, new LinearLayout.LayoutParams(-1, -2));
        LinearLayout results = col();
        box.addView(results, new LinearLayout.LayoutParams(-1, px(320)));
        TextWatcher tw = new TextWatcher() {
            @Override public void beforeTextChanged(CharSequence s, int a, int b, int c) {}
            @Override public void onTextChanged(CharSequence s, int a, int b, int c) {}
            @Override public void afterTextChanged(Editable s) {
                results.removeAllViews();
                for (JSONObject it : store.search(s.toString())) {
                    TextView t = label(it.optString("date", "") + "  " + it.optString("text", "").replace('\n', ' '), 12,
                            dark ? 0xFFEAF1FF : 0xFF16253D, false);
                    t.setSingleLine(true);
                    t.setPadding(px(10), px(10), px(10), px(10));
                    t.setOnClickListener(v -> { openDialog.dismiss(); switchTab("notes"); openNote(it.optString("date", "")); });
                    results.addView(t, new LinearLayout.LayoutParams(-1, -2));
                }
            }
        };
        input.addTextChangedListener(tw);
        tw.afterTextChanged(null);
        showSheet(box, 430);
        input.post(() -> {
            input.requestFocus();
            ((InputMethodManager) getSystemService(INPUT_METHOD_SERVICE)).showSoftInput(input, 0);
        });
    }

    private void openNoteMenu() {
        LinearLayout box = col();
        box.addView(label("笔记操作", 16, dark ? 0xFFEAF1FF : 0xFF16253D, true));
        int tc = dark ? 0xFFEAF1FF : 0xFF16253D;
        box.addView(menuButton("在同一天新建一篇", tc, v -> { openDialog.dismiss(); openNote(store.nextKeyForDate(Store.today())); }));
        box.addView(menuButton("调整到其它日期", tc, v -> {
            openDialog.dismiss();
            openDatePicker(currentKey.length() >= 10 ? currentKey.substring(0, 10) : Store.today(), currentKey);
        }));
        box.addView(menuButton("清空当前内容", tc, v -> { openDialog.dismiss(); editor.setText(""); saveNow(); toast("已清空"); }));
        box.addView(menuButton("删除当前这篇", 0xFFEF4444, v -> {
            openDialog.dismiss();
            new AlertDialog.Builder(this).setTitle("删除笔记").setMessage("确定删除 " + currentKey + " 吗？")
                    .setNegativeButton("取消", null)
                    .setPositiveButton("删除", (d, w) -> {
                        store.deleteNote(currentKey);
                        loadKeysAndOpenFirst();
                        toast("已删除");
                    }).show();
        }));
        showSheet(box, 0);
    }

    private TextView menuButton(String text, int color, View.OnClickListener l) {
        TextView t = label(text, 14, color, false);
        t.setPadding(px(12), px(13), px(12), px(13));
        t.setBackground(round(dark ? 0x1AFFFFFF : 0x0D000000, 12));
        t.setOnClickListener(l);
        return t;
    }

    private void editSticky(final JSONObject item) {
        LinearLayout box = col();
        boolean isNew = item == null;
        box.addView(label(isNew ? "新建便签" : "编辑便签", 16, dark ? 0xFFEAF1FF : 0xFF16253D, true));
        EditText name = new EditText(this);
        name.setHint("便签名称");
        name.setText(isNew ? "" : item.optString("name", ""));
        name.setTextSize(TypedValue.COMPLEX_UNIT_SP, 15);
        name.setTextColor(dark ? 0xFFEAF1FF : 0xFF16253D);
        name.setSingleLine(true);
        box.addView(name, new LinearLayout.LayoutParams(-1, -2));
        EditText content = new EditText(this);
        content.setHint("写点什么…");
        content.setText(isNew ? "" : Store.htmlToText(item.optString("html", "")));
        content.setTextSize(TypedValue.COMPLEX_UNIT_SP, 14);
        content.setTextColor(dark ? 0xFFEAF1FF : 0xFF16253D);
        content.setGravity(Gravity.TOP);
        content.setMinLines(6);
        box.addView(content, new LinearLayout.LayoutParams(-1, px(260)));
        {
            LinearLayout btns = row(Gravity.END);
            if (!isNew) {
                btns.addView(pill("删除", false, v -> {
                    JSONArray arr = store.readStickies().optJSONArray("stickies");
                    JSONArray out = new JSONArray();
                    String id = item.optString("id", "");
                    if (arr != null) for (int i = 0; i < arr.length(); i++) {
                        JSONObject it = arr.optJSONObject(i);
                        if (it != null && !id.equals(it.optString("id", ""))) out.put(it);
                    }
                    store.writeStickies(out);
                    openDialog.dismiss();
                    renderStickies();
                }));
            }
            btns.addView(pill("保存", true, v -> {
                JSONArray arr = store.readStickies().optJSONArray("stickies");
                if (arr == null) arr = new JSONArray();
                JSONObject obj = isNew ? new JSONObject() : item;
                try {
                    obj.put("id", isNew ? String.valueOf(System.currentTimeMillis()) : item.optString("id", ""));
                    obj.put("name", name.getText().toString().trim().isEmpty() ? "未命名便签" : name.getText().toString().trim());
                    obj.put("html", "<p>" + content.getText().toString().replace("\n", "<br>") + "</p>");
                    obj.put("text", content.getText().toString());
                    obj.put("updated", Store.nowIso());
                } catch (Exception ignored) {}
                if (isNew) arr.put(obj);
                store.writeStickies(arr);
                openDialog.dismiss();
                renderStickies();
                final String url = S.optString("nasUrl", "");
                if (!url.isEmpty()) pool.execute(() -> { try { store.syncToNas(url); } catch (Exception ignored) {} });
            }));
            box.addView(btns, new LinearLayout.LayoutParams(-1, -2));
        }
        showSheet(box, 460);
    }

    /* ---------- 导入导出 ---------- */
    private void doExport() {
        Intent intent = new Intent(Intent.ACTION_CREATE_DOCUMENT);
        intent.addCategory(Intent.CATEGORY_OPENABLE);
        intent.setType("text/plain");
        intent.putExtra(Intent.EXTRA_TITLE, "每日速记备份_" + Store.today() + ".hx");
        try { startActivityForResult(intent, REQ_SAVE); } catch (Exception e) { toast("导出失败：" + e.getMessage()); }
    }

    private void doImport() {
        Intent intent = new Intent(Intent.ACTION_OPEN_DOCUMENT);
        intent.addCategory(Intent.CATEGORY_OPENABLE);
        intent.setType("*/*");
        try { startActivityForResult(intent, REQ_OPEN); } catch (Exception e) { toast("导入失败：" + e.getMessage()); }
    }

    @Override
    protected void onActivityResult(int req, int res, Intent data) {
        super.onActivityResult(req, res, data);
        if (res != RESULT_OK || data == null || data.getData() == null) return;
        Uri uri = data.getData();
        if (req == REQ_SAVE) {
            pool.execute(() -> {
                try (OutputStream os = getContentResolver().openOutputStream(uri)) {
                    if (os != null) os.write(Hx.encode(store.exportAll()).getBytes(StandardCharsets.UTF_8));
                    ui.post(() -> toast("已导出 .hx 备份"));
                } catch (Exception e) { ui.post(() -> toast("导出失败：" + e.getMessage())); }
            });
        } else if (req == REQ_OPEN) {
            pool.execute(() -> {
                try (InputStream is = getContentResolver().openInputStream(uri)) {
                    BufferedReader br = new BufferedReader(new InputStreamReader(is, StandardCharsets.UTF_8));
                    StringBuilder sb = new StringBuilder();
                    String line;
                    while ((line = br.readLine()) != null) sb.append(line).append('\n');
                    int n = store.importAll(sb.toString(), true);
                    ui.post(() -> {
                        if (n < 0) toast("无法识别的 .hx 文件");
                        else { toast("已导入 " + n + " 篇笔记"); loadKeysAndOpenFirst(); renderStickies(); }
                    });
                } catch (Exception e) { ui.post(() -> toast("导入失败：" + e.getMessage())); }
            });
        }
    }

    @Override
    public void onBackPressed() { moveTaskToBack(true); }

    @Override
    protected void onDestroy() { pool.shutdownNow(); super.onDestroy(); }
}
