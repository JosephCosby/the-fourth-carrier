# 社長室の掛け軸「誠実」の絵（Assets/Resources/Room3D/scroll.png.bytes・160×440）を書道体 Yuji Syuku（OFL・fonts/YujiSyuku-Regular.ttf）で描く
# 紙と墨の色・字の範囲は前の絵と同じ（タスク 20261118-25889b09「誠実の掛け軸、書道の字っぽいフォントを使って」）
from pathlib import Path
from PIL import Image, ImageDraw, ImageFont

HERE = Path(__file__).resolve().parent
OUT = HERE.parent / "Assets/Resources/Room3D/scroll.png.bytes"
W, H, TOP, BOTTOM = 160, 440, 104, 346
font = ImageFont.truetype(str(HERE / "fonts/YujiSyuku-Regular.ttf"), 104)
im = Image.new("RGBA", (W, H), (240, 232, 208, 255))
d = ImageDraw.Draw(im)
chars = "誠実"
boxes = [d.textbbox((0, 0), c, font=font) for c in chars]
heights = [b[3] - b[1] for b in boxes]
gap = (BOTTOM - TOP - sum(heights)) / (len(chars) - 1)
y = TOP
for c, b, h in zip(chars, boxes, heights):
    d.text(((W - (b[2] - b[0])) / 2 - b[0], y - b[1]), c, font=font, fill=(24, 22, 22, 255))
    y += h + gap
im.save(OUT, format="PNG")
print(OUT)
