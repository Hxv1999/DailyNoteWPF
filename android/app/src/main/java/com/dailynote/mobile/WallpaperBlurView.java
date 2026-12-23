package com.dailynote.mobile;

import android.app.WallpaperManager;
import android.content.Context;
import android.graphics.Bitmap;
import android.graphics.Canvas;
import android.graphics.Color;
import android.graphics.PorterDuff;
import android.graphics.Shader;
import android.graphics.drawable.BitmapDrawable;
import android.graphics.drawable.Drawable;
import android.os.Build;
import android.util.AttributeSet;
import android.view.View;

/** 真实系统壁纸模糊层：API 31+ 使用 RenderEffect GPU 实时模糊，低版本降采样模糊 */
final class WallpaperBlurView extends View {
    private Bitmap wallpaper;
    private int blurPx = 36;
    private boolean enabled = true;
    private boolean dark = false;
    private int targetW, targetH;

    public WallpaperBlurView(Context c) { super(c); init(); }
    public WallpaperBlurView(Context c, AttributeSet a) { super(c, a); init(); }
    public WallpaperBlurView(Context c, AttributeSet a, int s) { super(c, a, s); init(); }

    private void init() {
        setWillNotDraw(false);
        try {
            Drawable d = WallpaperManager.getInstance(getContext()).getDrawable();
            if (d instanceof BitmapDrawable) wallpaper = ((BitmapDrawable) d).getBitmap();
            else if (d != null) {
                int w = Math.max(1, d.getIntrinsicWidth()), h = Math.max(1, d.getIntrinsicHeight());
                Bitmap b = Bitmap.createBitmap(Math.min(w, 1440), Math.min(h, 2560), Bitmap.Config.ARGB_8888);
                Canvas cv = new Canvas(b);
                d.setBounds(0, 0, b.getWidth(), b.getHeight());
                d.draw(cv);
                wallpaper = b;
            }
        } catch (Exception ignored) {}
    }

    void configure(int blurPx, boolean enabled, boolean dark) {
        this.blurPx = blurPx;
        this.enabled = enabled;
        this.dark = dark;
        applyEffect();
        invalidate();
    }

    @Override
    protected void onSizeChanged(int w, int h, int oldw, int oldh) {
        super.onSizeChanged(w, h, oldw, oldh);
        targetW = w; targetH = h;
        applyEffect();
    }

    private void applyEffect() {
        if (Build.VERSION.SDK_INT < 31) return;
        try {
            Class<?> effCls = Class.forName("android.graphics.RenderEffect");
            Object eff = null;
            if (enabled) {
                eff = effCls.getMethod("createBlurEffect", float.class, float.class, Shader.class)
                        .invoke(null, (float) blurPx, (float) blurPx, Shader.TileMode.CLAMP);
            }
            View.class.getMethod("setRenderEffect", effCls).invoke(this, eff);
        } catch (Exception ignored) {}
    }

    @Override
    protected void onDraw(Canvas canvas) {
        super.onDraw(canvas);
        int w = getWidth(), h = getHeight();
        if (w <= 0 || h <= 0) return;
        if (wallpaper == null || !enabled) {
            canvas.drawColor(dark ? 0xFF09111F : 0xFFEEF3FB);
            return;
        }
        // 居中裁剪（cover）
        float scale = Math.max((float) w / wallpaper.getWidth(), (float) h / wallpaper.getHeight());
        if (Build.VERSION.SDK_INT < 31) {
            // 低版本降采样获得柔和模糊，避免已废弃的 RenderScript
            int sw = Math.max(8, (int) (w / Math.max(2, blurPx / 7f)));
            int sh = Math.max(8, (int) (h / Math.max(2, blurPx / 7f)));
            Bitmap small = Bitmap.createScaledBitmap(wallpaper, sw, sh, true);
            Bitmap blurred = Bitmap.createScaledBitmap(small, w, h, true);
            float dw = blurred.getWidth(), dh = blurred.getHeight();
            float left = (w - dw) / 2, top = (h - dh) / 2;
            canvas.drawBitmap(blurred, left, top, null);
        } else {
            float dw = wallpaper.getWidth() * scale, dh = wallpaper.getHeight() * scale;
            canvas.drawBitmap(wallpaper, (w - dw) / 2, (h - dh) / 2, null);
        }
        // 浅色/深色遮罩，保证文字对比度
        canvas.drawColor(dark ? 0x9909111F : 0x59EEF3FB, PorterDuff.Mode.SRC_OVER);
    }
}
