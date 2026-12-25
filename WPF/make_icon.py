# -*- coding: utf-8 -*-
"""生成「每日速记」应用图标：蓝色圆角底 + 便签纸 + 编号行 + 铅笔。"""
from PIL import Image, ImageDraw, ImageFont
import os

S = 4                      # 超采样倍数
BASE = 64                  # 基准尺寸
N = BASE * S               # 256


def P(v):
    return int(v * S)


def rounded_base():
    img = Image.new('RGBA', (N, N), (0, 0, 0, 0))
    grad = Image.new('RGBA', (N, N))
    gd = ImageDraw.Draw(grad)
    for y in range(N):
        t = y / (N - 1)
        r = int(74 + (104 - 74) * t)
        g = int(127 + (95 - 127) * t)
        b = int(193 + (181 - 193) * t)
        gd.line([(0, y), (N, y)], fill=(r, g, b, 255))
    mask = Image.new('L', (N, N), 0)
    ImageDraw.Draw(mask).rounded_rectangle([0, 0, N - 1, N - 1], radius=P(14), fill=255)
    img.paste(grad, (0, 0), mask)
    return img


def main():
    img = rounded_base()

    # 纸张投影
    shadow = Image.new('RGBA', (N, N), (0, 0, 0, 0))
    sd = ImageDraw.Draw(shadow)
    sd.rounded_rectangle([P(14) + P(1), P(11) + P(2), P(50) + P(1), P(55) + P(2)],
                         radius=P(3), fill=(20, 30, 60, 90))
    shadow = shadow.filter(__import__('PIL.ImageFilter', fromlist=['GaussianBlur']).GaussianBlur(P(3)))
    img = Image.alpha_composite(img, shadow)

    d = ImageDraw.Draw(img)

    # 便签纸
    d.rounded_rectangle([P(14), P(11), P(50), P(55)], radius=P(3),
                        fill=(255, 253, 246, 255))

    # 顶部小色条
    d.rounded_rectangle([P(14), P(11), P(50), P(16)], radius=P(3),
                        fill=(110, 142, 107, 255))
    d.rectangle([P(14), P(14), P(50), P(16)], fill=(110, 142, 107, 255))

    # 编号行（用系统黑体，清晰）
    num_font = None
    for fp in ("C:/Windows/Fonts/arialbd.ttf", "C:/Windows/Fonts/segoeuib.ttf"):
        if os.path.exists(fp):
            num_font = ImageFont.truetype(fp, P(9))
            break
    if num_font is None:
        num_font = ImageFont.load_default()

    line_color = (198, 212, 232, 255)
    num_color = (63, 110, 168, 255)
    rows = [(21, "1."), (30, "2."), (39, "3.")]
    for y, txt in rows:
        d.text((P(18), P(y - 1)), txt, font=num_font, fill=num_color)
        d.rounded_rectangle([P(25), P(y + 1), P(46), P(y + 3)], radius=P(1), fill=line_color)

    # 右下角铅笔（单独绘制后旋转合成）
    pen = Image.new('RGBA', (P(9), P(27)), (0, 0, 0, 0))
    pd = ImageDraw.Draw(pen)
    pd.rectangle([P(1), P(7), P(8), P(21)], fill=(255, 183, 77, 255))     # 笔身
    pd.rectangle([P(1), P(7), P(8), P(8)], fill=(120, 90, 40, 255))        # 笔身高光边
    pd.rectangle([P(1), P(2), P(8), P(7)], fill=(244, 143, 177, 255))      # 橡皮
    pd.rectangle([P(1), P(6), P(8), P(7)], fill=(190, 190, 195, 255))      # 金属箍
    pd.polygon([(P(1), P(21)), (P(8), P(21)), (P(4.5), P(27))], fill=(235, 200, 150, 255))  # 木尖
    pd.polygon([(P(3.4), P(24.6)), (P(5.6), P(24.6)), (P(4.5), P(27))], fill=(45, 45, 50, 255))  # 石墨
    pen = pen.rotate(45, expand=True, resample=Image.Resampling.BICUBIC)
    img.alpha_composite(pen, (N - pen.width - P(0), N - pen.height - P(0)))

    # 缩小到 256 预览（输出到脚本所在目录，不依赖仓库绝对路径）
    here = os.path.dirname(os.path.abspath(__file__))
    preview = img.resize((256, 256), Image.Resampling.LANCZOS)
    preview.save(os.path.join(here, 'app_icon_preview.png'))

    # 多尺寸 ICO
    sizes = [(16, 16), (24, 24), (32, 32), (48, 48), (64, 64), (128, 128), (256, 256)]
    ico = img.resize((256, 256), Image.Resampling.LANCZOS)
    ico.save(os.path.join(here, 'app.ico'), format='ICO', sizes=sizes)
    print('icon generated: app.ico + app_icon_preview.png')


if __name__ == '__main__':
    main()
