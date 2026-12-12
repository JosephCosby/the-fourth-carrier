# 服の部品の中で、シャツの襟をネクタイの結び目より手前へ回す。元のラフ画の一部は結び目を襟の後に描いていて、結び目が襟の上に乗って見えた。
# 襟と結び目は形と位置で見分ける（形は動かさず、描く順だけを変える）。server.load の塗りを戻した後に掛ける（styled は服の塗りを順に戻すため）。
import re

PATH = re.compile(r'<path\b[^>]*?/>')
MID = 244  # 488 幅の絵の中心


def _bbox(d):
    n = [float(x) for x in re.findall(r'-?\d+(?:\.\d+)?', d)]
    return min(n[0::2]), min(n[1::2]), max(n[0::2]), max(n[1::2])


def _lum(f):
    f = f.lstrip('#')
    f = ''.join(c * 2 for c in f) if len(f) == 3 else f
    r, g, b = (int(f[i:i + 2], 16) for i in (0, 2, 4))
    return (0.299 * r + 0.587 * g + 0.114 * b) / 255


def collar_over_knot(inner):
    els = []
    for m in PATH.finditer(inner):
        f = re.search(r'fill="(#[0-9a-fA-F]{3,6})"', m.group(0))
        d = re.search(r'\bd="([^"]+)"', m.group(0))
        if f and d:
            els.append((m.start(), m.end(), f.group(1), _bbox(d.group(1))))
    cx = lambda e: (e[3][0] + e[3][2]) / 2  # noqa: E731
    w = lambda e: e[3][2] - e[3][0]  # noqa: E731
    # 襟のひれ: 中心の左右に寄った幅 35〜85 の塗りで、上端が 400 より上・下端が 430〜495
    flaps = [e for e in els if 35 <= w(e) <= 85 and abs(cx(e) - MID) > 20 and e[3][1] < 400 and 430 < e[3][3] < 495]
    if not flaps:
        return inner
    first = flaps[0][0]
    # 結び目: 襟より後の、中央・幅 70 未満・上端が 375〜435 の濃い塗り（明るいリボンのブラウスは襟の上が正しいので外す）
    knot = [e for e in els if e[0] > first and abs(cx(e) - MID) < 28 and w(e) < 70 and 375 < e[3][1] < 435 and _lum(e[2]) < 0.65]
    if not knot:
        return inner
    # 動かすのは襟のひれから結び目の手前まで（襟の陰影を含む）。結び目の柄（結び目の下端より上で始まる中央の塗り）より後へ置く。柄だけ襟の手前に残ると襟の上に浮いた
    ky1 = knot[0][3][3]
    last = max(e[0] for e in els if e[0] >= knot[0][0] and abs(cx(e) - MID) < 45 and e[3][1] < ky1)
    end = next(e[1] for e in els if e[0] == last)
    start = knot[0][0]
    return inner[:first] + inner[start:end] + inner[first:start] + inner[end:]
