package com.dailynote.mobile;

import android.annotation.SuppressLint;
import android.app.Activity;
import android.content.ComponentName;
import android.content.ContentResolver;
import android.content.Intent;
import android.content.pm.PackageManager;
import android.content.SharedPreferences;
import android.graphics.Color;
import android.graphics.drawable.ColorDrawable;
import android.net.Uri;
import android.os.Build;
import android.os.Bundle;
import android.text.TextUtils;
import android.view.View;
import android.view.Window;
import android.view.WindowManager;
import android.webkit.JavascriptInterface;
import android.webkit.ValueCallback;
import android.webkit.WebChromeClient;
import android.webkit.WebSettings;
import android.webkit.WebView;
import android.webkit.WebViewClient;
import android.widget.Toast;

import androidx.core.view.WindowCompat;
import androidx.core.view.WindowInsetsCompat;
import androidx.core.view.WindowInsetsControllerCompat;

import org.json.JSONObject;

import java.io.BufferedReader;
import java.io.InputStream;
import java.io.InputStreamReader;
import java.io.OutputStream;
import java.net.HttpURLConnection;
import java.net.URL;
import java.nio.charset.StandardCharsets;
import java.util.concurrent.ExecutorService;
import java.util.concurrent.Executors;

public class MainActivity extends Activity {
    private static final String TAG = "DailyNote";
    private static final int REQ_OPEN_FILE = 1001;
    private static final int REQ_SAVE_FILE = 1002;
    private static final String ASSET_URL = "file:///android_asset/web/index.html";

    private WebView web;
    private ValueCallback<Uri[]> filePathCallback;
    private String pendingSaveName;
    private String pendingSaveText;
    private boolean darkMode = false;
    private final ExecutorService pool = Executors.newCachedThreadPool();

    @SuppressLint("SetJavaScriptEnabled")
    @Override
    protected void onCreate(Bundle savedInstanceState) {
        super.onCreate(savedInstanceState);
        Window w = getWindow();
        WindowCompat.setDecorFitsSystemWindows(w, false);
        w.setStatusBarColor(Color.TRANSPARENT);
        w.setNavigationBarColor(Color.TRANSPARENT);
        if (Build.VERSION.SDK_INT >= 29) {
            w.setNavigationBarContrastEnforced(false);
        }
        w.setBackgroundDrawable(new ColorDrawable(Color.parseColor("#eef3fb")));
        w.getDecorView().setSystemUiVisibility(
                View.SYSTEM_UI_FLAG_LAYOUT_STABLE
                        | View.SYSTEM_UI_FLAG_LAYOUT_FULLSCREEN
                        | View.SYSTEM_UI_FLAG_LAYOUT_HIDE_NAVIGATION);

        web = new WebView(this);
        web.setBackgroundColor(Color.TRANSPARENT);
        setContentView(web);

        WebSettings st = web.getSettings();
        st.setJavaScriptEnabled(true);
        st.setDomStorageEnabled(true);
        st.setDatabaseEnabled(true);
        st.setAllowFileAccess(true);
        st.setAllowContentAccess(true);
        st.setMixedContentMode(WebSettings.MIXED_CONTENT_ALWAYS_ALLOW);
        st.setUseWideViewPort(true);
        st.setLoadWithOverviewMode(false);
        st.setSupportZoom(false);
        st.setBuiltInZoomControls(false);
        st.setTextZoom(100);
        st.setCacheMode(WebSettings.LOAD_DEFAULT);

        web.addJavascriptInterface(new JsBridge(), "DnBridge");
        web.setWebViewClient(new WebViewClient() {
            @Override
            public boolean shouldOverrideUrlLoading(WebView v, android.webkit.WebResourceRequest req) {
                String url = req.getUrl().toString();
                if (url.startsWith("http://") || url.startsWith("https://")) {
                    try {
                        startActivity(new Intent(Intent.ACTION_VIEW, Uri.parse(url)));
                    } catch (Exception ignored) {}
                    return true;
                }
                return false;
            }
        });
        web.setWebChromeClient(new WebChromeClient() {
            @Override
            public boolean onShowFileChooser(WebView v, ValueCallback<Uri[]> cb, FileChooserParams params) {
                if (filePathCallback != null) filePathCallback.onReceiveValue(null);
                filePathCallback = cb;
                Intent intent = new Intent(Intent.ACTION_OPEN_DOCUMENT);
                intent.addCategory(Intent.CATEGORY_OPENABLE);
                intent.setType("*/*");
                try {
                    startActivityForResult(Intent.createChooser(intent, "选择 .hx 文件"), REQ_OPEN_FILE);
                    return true;
                } catch (Exception e) {
                    filePathCallback = null;
                    return false;
                }
            }
        });

        // 状态栏与小米手势小白条安全区
        WindowCompat.getInsetsController(w, w.getDecorView()).setAppearanceLightStatusBars(!darkMode);
        ViewCompatOnApply(w.getDecorView());

        web.loadUrl(ASSET_URL);
    }

    private void ViewCompatOnApply(View decor) {
        androidx.core.view.ViewCompat.setOnApplyWindowInsetsListener(decor, (v, insets) -> {
            int top = insets.getInsets(WindowInsetsCompat.Type.statusBars()).top;
            int bottom = insets.getInsets(WindowInsetsCompat.Type.navigationBars()).bottom;
            String js = "window.__dnInsets && window.__dnInsets('{\"top\":" + top
                    + ",\"bottom\":" + bottom + "}')";
            web.evaluateJavascript(js, null);
            return insets;
        });
    }

    @Override
    protected void onActivityResult(int requestCode, int resultCode, Intent data) {
        super.onActivityResult(requestCode, resultCode, data);
        if (requestCode == REQ_OPEN_FILE && filePathCallback != null) {
            Uri uri = (resultCode == RESULT_OK && data != null) ? data.getData() : null;
            ValueCallback<Uri[]> cb = filePathCallback;
            filePathCallback = null;
            if (uri == null) {
                cb.onReceiveValue(new Uri[0]);
                return;
            }
            pool.execute(() -> {
                try {
                    String text = readUri(uri);
                    runOnUiThread(() -> web.evaluateJavascript(
                            "window.__dnPickCb && window.__dnPickCb(true, " + JSONObject.quote(text) + ")", null));
                } catch (Exception e) {
                    runOnUiThread(() -> web.evaluateJavascript(
                            "window.__dnPickCb && window.__dnPickCb(false, " + JSONObject.quote(e.getMessage()) + ")", null));
                }
                cb.onReceiveValue(new Uri[]{uri});
            });
        } else if (requestCode == REQ_SAVE_FILE) {
            if (resultCode == RESULT_OK && data != null && data.getData() != null && pendingSaveText != null) {
                Uri uri = data.getData();
                String text = pendingSaveText;
                pool.execute(() -> {
                    try (OutputStream os = getContentResolver().openOutputStream(uri)) {
                        if (os != null) os.write(text.getBytes(StandardCharsets.UTF_8));
                        runOnUiThread(() -> toast("已保存备份文件"));
                    } catch (Exception e) {
                        runOnUiThread(() -> toast("保存失败：" + e.getMessage()));
                    }
                });
            }
            pendingSaveName = null;
            pendingSaveText = null;
        }
    }

    private String readUri(Uri uri) throws Exception {
        ContentResolver cr = getContentResolver();
        try (InputStream is = cr.openInputStream(uri)) {
            if (is == null) throw new Exception("无法读取文件");
            BufferedReader br = new BufferedReader(new InputStreamReader(is, StandardCharsets.UTF_8));
            StringBuilder sb = new StringBuilder();
            char[] buf = new char[8192];
            int n;
            while ((n = br.read(buf)) > 0) sb.append(buf, 0, n);
            return sb.toString();
        }
    }

    private void toast(String msg) {
        Toast.makeText(this, msg, Toast.LENGTH_SHORT).show();
    }

    @Override
    public void onBackPressed() {
        // 笔记类应用切到后台更稳妥，避免误触退出导致未保存内容丢失
        moveTaskToBack(true);
    }

    @Override
    protected void onDestroy() {
        pool.shutdownNow();
        super.onDestroy();
    }

    private class JsBridge {
        @JavascriptInterface
        public String getInsets() {
            Window w = getWindow();
            androidx.core.view.WindowInsetsCompat insets =
                    androidx.core.view.WindowInsetsCompat.toWindowInsetsCompat(w.getDecorView().getRootWindowInsets());
            int top = 0, bottom = 0;
            if (insets != null) {
                top = insets.getInsets(WindowInsetsCompat.Type.statusBars()).top;
                bottom = insets.getInsets(WindowInsetsCompat.Type.navigationBars()).bottom;
            }
            return "{\"top\":" + top + ",\"bottom\":" + bottom + "}";
        }

        @JavascriptInterface
        public void setGlass(String mode, int blur, int alpha) {
            runOnUiThread(() -> {
                Window w = getWindow();
                boolean mi = "mi".equals(mode);
                if (Build.VERSION.SDK_INT >= 31) {
                    WindowManager.LayoutParams lp = w.getAttributes();
                    if (mi) {
                        w.addFlags(WindowManager.LayoutParams.FLAG_BLUR_BEHIND);
                        w.setDimAmount(0f);
                        lp.setBlurBehindRadius(Math.max(24, Math.min(80, blur * 2)));
                        w.setAttributes(lp);
                        w.setBackgroundDrawable(new ColorDrawable(Color.TRANSPARENT));
                    } else {
                        w.clearFlags(WindowManager.LayoutParams.FLAG_BLUR_BEHIND);
                        lp.setBlurBehindRadius(0);
                        w.setAttributes(lp);
                        w.setBackgroundDrawable(new ColorDrawable(
                                Color.parseColor(darkMode ? "#09111f" : "#eef3fb")));
                    }
                } else if (!mi) {
                    w.setBackgroundDrawable(new ColorDrawable(
                            Color.parseColor(darkMode ? "#09111f" : "#eef3fb")));
                } else {
                    w.setBackgroundDrawable(new ColorDrawable(Color.TRANSPARENT));
                }
            });
        }

        /** 小米透明导航栏：底部手势区完全透明、无系统遮罩与分割线，内容贯穿至小白条 */
        @JavascriptInterface
        public void setTransparentNav(boolean on) {
            runOnUiThread(() -> {
                Window w = getWindow();
                if (Build.VERSION.SDK_INT >= 28) w.setNavigationBarDividerColor(Color.TRANSPARENT);
                w.setNavigationBarColor(Color.TRANSPARENT);
                if (Build.VERSION.SDK_INT >= 29) w.setNavigationBarContrastEnforced(false);
                if (on) {
                    w.addFlags(WindowManager.LayoutParams.FLAG_DRAWS_SYSTEM_BAR_BACKGROUNDS);
                    if (Build.VERSION.SDK_INT < 29) {
                        w.addFlags(WindowManager.LayoutParams.FLAG_TRANSLUCENT_NAVIGATION);
                    } else if (Build.VERSION.SDK_INT == 29) {
                        w.clearFlags(WindowManager.LayoutParams.FLAG_TRANSLUCENT_NAVIGATION);
                    }
                    String maker = Build.MANUFACTURER == null ? "" : Build.MANUFACTURER.toLowerCase();
                    boolean miui = maker.contains("xiaomi") || maker.contains("redmi") || maker.contains("poco");
                    if (miui && Build.VERSION.SDK_INT >= 31) {
                        WindowManager.LayoutParams lp = w.getAttributes();
                        lp.setBlurBehindRadius(Math.max(36, Math.min(96, 64)));
                        w.setAttributes(lp);
                        w.addFlags(WindowManager.LayoutParams.FLAG_BLUR_BEHIND);
                        w.setDimAmount(0f);
                    }
                } else if (Build.VERSION.SDK_INT < 29) {
                    w.clearFlags(WindowManager.LayoutParams.FLAG_TRANSLUCENT_NAVIGATION);
                }
            });
        }

        /** 切换桌面启动图标：light / dark（通过 activity-alias 生效） */
        @JavascriptInterface
        public void setAppIcon(String which) {
            runOnUiThread(() -> {
                PackageManager pm = getPackageManager();
                ComponentName light = new ComponentName(MainActivity.this, "com.dailynote.mobile.AliasLight");
                ComponentName dark = new ComponentName(MainActivity.this, "com.dailynote.mobile.AliasDark");
                boolean wantDark = "dark".equals(which);
                try {
                    // 先启用目标再禁用旧入口，避免桌面图标短暂消失
                    pm.setComponentEnabledSetting(
                            wantDark ? dark : light,
                            PackageManager.COMPONENT_ENABLED_STATE_ENABLED,
                            PackageManager.DONT_KILL_APP);
                    pm.setComponentEnabledSetting(
                            wantDark ? light : dark,
                            PackageManager.COMPONENT_ENABLED_STATE_DISABLED,
                            PackageManager.DONT_KILL_APP);
                } catch (Exception ignored) {}
            });
        }

        @JavascriptInterface
        public void setDark(boolean dark) {
            darkMode = dark;
            runOnUiThread(() -> {
                Window w = getWindow();
                WindowInsetsControllerCompat c = WindowCompat.getInsetsController(w, w.getDecorView());
                c.setAppearanceLightStatusBars(!dark);
                c.setAppearanceLightNavigationBars(!dark);
            });
        }

        @JavascriptInterface
        public void toast(String msg) {
            runOnUiThread(() -> toast(msg));
        }

        @JavascriptInterface
        public String getPref(String key) {
            SharedPreferences sp = getSharedPreferences("dn_prefs", MODE_PRIVATE);
            return sp.getString(key, "");
        }

        @JavascriptInterface
        public void setPref(String key, String value) {
            getSharedPreferences("dn_prefs", MODE_PRIVATE).edit().putString(key, value).apply();
        }

        /** 原生代理飞牛 HTTP API，绕开 file:// 页面直连局域网 HTTP 的 CORS 限制 */
        @JavascriptInterface
        public void apiRequest(String method, String urlStr, String body, String callbackId) {
            pool.execute(() -> {
                int status = 0;
                String resp = "";
                try {
                    URL url = new URL(urlStr);
                    String proto = url.getProtocol();
                    if (!"http".equals(proto) && !"https".equals(proto)) {
                        throw new Exception("不支持的协议");
                    }
                    HttpURLConnection conn = (HttpURLConnection) url.openConnection();
                    conn.setRequestMethod(method);
                    conn.setConnectTimeout(6000);
                    conn.setReadTimeout(8000);
                    conn.setRequestProperty("Accept", "application/json");
                    if (!TextUtils.isEmpty(body)) {
                        conn.setDoOutput(true);
                        conn.setRequestProperty("Content-Type", "application/json; charset=utf-8");
                        try (OutputStream os = conn.getOutputStream()) {
                            os.write(body.getBytes(StandardCharsets.UTF_8));
                        }
                    }
                    status = conn.getResponseCode();
                    InputStream is = status >= 400 ? conn.getErrorStream() : conn.getInputStream();
                    if (is != null) {
                        BufferedReader br = new BufferedReader(new InputStreamReader(is, StandardCharsets.UTF_8));
                        StringBuilder sb = new StringBuilder();
                        String line;
                        while ((line = br.readLine()) != null) sb.append(line);
                        resp = sb.toString();
                    }
                    conn.disconnect();
                } catch (Exception e) {
                    resp = e.getMessage() == null ? "网络错误" : e.getMessage();
                }
                final int st = status;
                final String out = resp;
                runOnUiThread(() -> web.evaluateJavascript(
                        "window.__dnApiCb && window.__dnApiCb(" + JSONObject.quote(callbackId)
                                + "," + (st >= 200 && st < 300) + "," + JSONObject.quote(out) + ")", null));
            });
        }

        @JavascriptInterface
        public void pickFile() {
            runOnUiThread(() -> {
                Intent intent = new Intent(Intent.ACTION_OPEN_DOCUMENT);
                intent.addCategory(Intent.CATEGORY_OPENABLE);
                intent.setType("*/*");
                try {
                    startActivityForResult(intent, REQ_OPEN_FILE);
                } catch (Exception e) {
                    web.evaluateJavascript("window.__dnPickCb && window.__dnPickCb(false,"
                            + JSONObject.quote(e.getMessage()) + ")", null);
                }
            });
        }

        @JavascriptInterface
        public void saveFile(String name, String text) {
            runOnUiThread(() -> {
                pendingSaveName = name;
                pendingSaveText = text;
                Intent intent = new Intent(Intent.ACTION_CREATE_DOCUMENT);
                intent.addCategory(Intent.CATEGORY_OPENABLE);
                intent.setType("text/plain");
                intent.putExtra(Intent.EXTRA_TITLE, name);
                try {
                    startActivityForResult(intent, REQ_SAVE_FILE);
                } catch (Exception e) {
                    toast("保存失败：" + e.getMessage());
                }
            });
        }
    }
}
