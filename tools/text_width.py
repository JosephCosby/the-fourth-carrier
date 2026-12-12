# 画面の文が枠に入るかを、Assets/Fonts の書体（ASSETS.md で入れる）で測る（PL が文面を決める前に使う・枠を超えた文面で往復した実測）
# 使い方: python tools/text_width.py <幅px> <字の大きさpx> [bold|regular|serif|serif-bold] "文" ["文" ...]
import sys
from pathlib import Path
from PIL import ImageFont
from fontTools.ttLib import TTFont

FONTS = Path(__file__).resolve().parent.parent / "unity/CarrierMock/Assets/Fonts"
FILES = {"regular": "NotoSansJP-Regular.otf", "bold": "NotoSansJP-Bold.otf",
         "serif": "NotoSerifJP-Regular.otf", "serif-bold": "NotoSerifJP-Bold.otf"}

def main(argv):
    sys.stdout.reconfigure(encoding="utf-8")
    if len(argv) < 4:
        print(__doc__ or "usage: text_width.py <幅px> <字px> <書体> 文 ..."); return 2
    box, size, face, texts = float(argv[0]), int(argv[1]), argv[2], argv[3:]
    # 日本語の書体に無い字は、ゲームと同じ代わりの書体の列（MockBuilder・20261201-d623f9db）から引いて測る
    bold = face.endswith("bold")
    chain = [FILES[face]] + [f"{n}-{'Bold' if bold else 'Regular'}.{x}" for n, x in (("NotoSans", "ttf"), ("NotoSansKR", "otf"), ("NotoSansTC", "otf"))]
    fonts = [(ImageFont.truetype(str(FONTS / f), size), set(TTFont(str(FONTS / f)).getBestCmap())) for f in chain if (FONTS / f).exists()]
    if not fonts:
        print("fonts not found in unity/CarrierMock/Assets/Fonts (see ASSETS.md)"); return 2
    def length(text):
        if all(ord(c) in fonts[0][1] for c in text):
            return fonts[0][0].getlength(text)
        return sum(next((f for f, cmap in fonts if ord(c) in cmap), fonts[0][0]).getlength(c) for c in text)
    worst = 0
    for t in texts:
        w = length(t)
        worst = max(worst, w)
        print(f"{'OK ' if w <= box else 'NG '} {w:7.1f}px / {box:.0f}px  {t}")
    return 0 if worst <= box else 1

if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
