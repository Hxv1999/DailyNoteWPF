package com.dailynote.mobile;

import android.content.Context;
import android.graphics.Bitmap;
import android.graphics.Canvas;
import android.graphics.Color;
import android.graphics.Rect;
import android.graphics.LinearGradient;
import android.graphics.Outline;
import android.graphics.Paint;
import android.graphics.Path;
import android.graphics.RadialGradient;
import android.graphics.RectF;
import android.graphics.Shader;
import android.graphics.SweepGradient;
import android.util.AttributeSet;
import android.view.View;
import android.view.ViewOutlineProvider;
import android.widget.FrameLayout;

/** 原生玻璃容器：半透明渐变 + 顶部镜面高光 + 棱镜色散描边 + 内发光
 *  背景壁纸模糊由父层 WallpaperBlurView 提供（API 31+ RenderEffect 实时模糊） */
final class GlassView extends FrameLayout {
    private String mode = "ios";
    private int alphaPct = 62;
    private int radiusPx = 48;
    private int glossPct = 70;
    private boolean dark = false;
    private final Paint bgPaint = new Paint(Paint.ANTI_ALIAS_FLAG);
    private final Paint glossPaint = new Paint(Paint.ANTI_ALIAS_FLAG);
    private final Paint edgePaint = new Paint(Paint.ANTI_ALIAS_FLAG);
    private final Paint innerPaint = new Paint(Paint.ANTI_ALIAS_FLAG);
    private final RectF rect = new RectF();
    private final Path roundPath = new Path();
    private Bitmap backdrop;
    private int hostLeft, hostTop, hostW, hostH;
    private final Paint backdropPaint = new Paint(Paint.ANTI_ALIAS_FLAG | Paint.FILTER_BITMAP_FLAG);

    public GlassView(Context c) { super(c); init(); }
    public GlassView(Context c, AttributeSet a) { super(c, a); init(); }
    public GlassView(Context c, AttributeSet a, int s) { super(c, a, s); init(); }

    private void init() {
        setWillNotDraw(false);
        setOutlineProvider(new ViewOutlineProvider() {
            @Override
            public void getOutline(View v, Outline o) {
                int w = v.getWidth(), h = v.getHeight();
                if (w <= 0 || h <= 0) return;
                o.setRoundRect(0, 0, w, h, Math.min(radiusPx, Math.min(w, h) / 2f));
            }
        });
        setClipToOutline(true);
    }

    void configure(String mode, int alphaPct, int radiusPx, int glossPct, boolean dark) {
        this.mode = mode;
        this.alphaPct = alphaPct;
        this.radiusPx = radiusPx;
        this.glossPct = glossPct;
        this.dark = dark;
        invalidateOutline();
        invalidate();
    }

    /** 页面内容采样源（Miuix layerBackdrop 等价）：不含玻璃栏自身，避免自采样 */
    void setBackdrop(Bitmap b, int hostLeft, int hostTop, int hostW, int hostH) {
        this.backdrop = b;
        this.hostLeft = hostLeft;
        this.hostTop = hostTop;
        this.hostW = hostW;
        this.hostH = hostH;
        invalidate();
    }

    private void drawBackdrop(Canvas canvas, int w, int h) {
        if (backdrop == null || hostW <= 0 || hostH <= 0 || "solid".equals(mode)) return;
        int[] loc = new int[2];
        getLocationOnScreen(loc);
        float sx = (float) backdrop.getWidth() / hostW;
        float sy = (float) backdrop.getHeight() / hostH;
        int left = Math.max(0, Math.min(backdrop.getWidth() - 1, (int) ((loc[0] - hostLeft) * sx)));
        int top = Math.max(0, Math.min(backdrop.getHeight() - 1, (int) ((loc[1] - hostTop) * sy)));
        int right = Math.max(left + 1, Math.min(backdrop.getWidth(), left + (int) Math.ceil(w * sx)));
        int bottom = Math.max(top + 1, Math.min(backdrop.getHeight(), top + (int) Math.ceil(h * sy)));
        canvas.drawBitmap(backdrop, new Rect(left, top, right, bottom), new RectF(0, 0, w, h), backdropPaint);
    }

    @Override
    protected void onDraw(Canvas canvas) {
        super.onDraw(canvas);
        int w = getWidth(), h = getHeight();
        if (w <= 0 || h <= 0) return;
        rect.set(0, 0, w, h);
        roundPath.reset();
        roundPath.addRoundRect(rect, radiusPx, radiusPx, Path.Direction.CW);
        drawBackdrop(canvas, w, h);

        int base = dark ? 0xFF1C283E : (mode.equals("mi") ? 0xFFF8FAFE : 0xFFFFFFFF);
        float a = alphaPct / 100f;
        if (backdrop != null) a *= dark ? 0.68f : 0.62f;

        if ("solid".equals(mode)) {
            bgPaint.setShader(null);
            bgPaint.setColor(dark ? 0xFF19243A : 0xFFFFFFFF);
            canvas.drawPath(roundPath, bgPaint);
            return;
        }
        if ("blur".equals(mode)) {
            bgPaint.setShader(null);
            bgPaint.setColor(withAlpha(base, a));
            canvas.drawPath(roundPath, bgPaint);
            return;
        }
        if ("mi".equals(mode)) {
            // 小米透明：低饱和、克制通透，由系统壁纸模糊透出层次
            bgPaint.setShader(null);
            bgPaint.setColor(withAlpha(base, Math.min(0.92f, a * (dark ? 0.72f : 0.82f))));
            canvas.drawPath(roundPath, bgPaint);
            if (glossPct > 0) {
                innerPaint.setShader(null);
                innerPaint.setStrokeWidth(2);
                innerPaint.setColor(withAlpha(0xFFFFFFFF, 0.05f + glossPct / 100f * 0.22f));
                canvas.drawLine(radiusPx, 1, w - radiusPx, 1, innerPaint);
            }
            return;
        }

        // iPhone 液态玻璃：斜向渐变 + 镜面高光 + 棱边色散 + 内发光
        float hi = Math.min(0.95f, a + (dark ? 0.12f : 0.20f));
        float lo = Math.max(0.08f, a - (dark ? 0.06f : 0.08f));
        bgPaint.setShader(new LinearGradient(0, 0, w * 0.6f, h,
                withAlpha(base, hi), withAlpha(base, lo), Shader.TileMode.CLAMP));
        canvas.drawPath(roundPath, bgPaint);

        float g = glossPct / 100f;
        glossPaint.setShader(new RadialGradient(w * 0.16f, -h * 0.12f, Math.max(w, h) * 0.9f,
                withAlpha(0xFFFFFFFF, g * (dark ? 0.18f : 0.46f)),
                withAlpha(0xFFFFFFFF, 0f), Shader.TileMode.CLAMP));
        canvas.drawPath(roundPath, glossPaint);

        if (g > 0.01f) {
            int[] cols = {
                    withAlpha(0xFFFFFFFF, g * (dark ? 0.34f : 0.92f)),
                    withAlpha(0xFFA8E0FF, g * (dark ? 0.18f : 0.48f)),
                    withAlpha(0xFFFFFFFF, g * 0.08f),
                    withAlpha(0xFFF8C4F0, g * (dark ? 0.16f : 0.42f)),
                    withAlpha(0xFFFFFFFF, g * (dark ? 0.34f : 0.92f))
            };
            edgePaint.setShader(new SweepGradient(w / 2f, h / 2f, cols, null));
            edgePaint.setStrokeWidth(dark ? 2.2f : 2.6f);
            edgePaint.setStyle(Paint.Style.STROKE);
            canvas.drawPath(roundPath, edgePaint);

            innerPaint.setShader(null);
            innerPaint.setStyle(Paint.Style.STROKE);
            innerPaint.setStrokeWidth(2f);
            innerPaint.setColor(withAlpha(0xFFFFFFFF, g * (dark ? 0.26f : 0.72f)));
            RectF inner = new RectF(2, 2, w - 2, h - 2);
            canvas.drawRoundRect(inner, Math.max(1, radiusPx - 2), Math.max(1, radiusPx - 2), innerPaint);
        }
    }

    private static int withAlpha(int color, float alpha) {
        int a = Math.max(0, Math.min(255, Math.round(Color.alpha(color) * alpha)));
        return (a << 24) | (color & 0x00FFFFFF);
    }
}
