# 顔の部品（face の組）から頬の赤みを外す。男性は 30 代まで残し、40 代以上で外す（ユーザーの答え 20261113-9167f6f3「30代まで。」）。
# 頬は、久世調にする（kuzeify で彩度を落とす）前の元の SVG で、赤みの強い塗り（赤 − 緑 ＋（赤 − 青）/2 が 64 以上）のうち頬の高さ（上端 245 以上・下端 285 以下・高さ 30 以内）にある物。
# 落とした後は肌の陰と同じ赤み（40 前後）になり色で分けられない。同じ赤みの陰（あごの影・口元）は上端か下端がこの帯をはみ出す（男性 40 代以上の 15 枚で確かめた）。
import re

REDNESS = 64
TOP, BOTTOM, HEIGHT = 245, 285, 30


def _redness(hex6):
    r, g, b = (int(hex6[i:i + 2], 16) for i in (0, 2, 4))
    return (r - g) + (r - b) / 2


def _bbox(element):
    d = re.search(r'\sd="([^"]+)"', element)
    if not d:
        return None
    n = [float(x) for x in re.findall(r'-?\d+(?:\.\d+)?', d.group(1))]
    return min(n[0::2]), min(n[1::2]), max(n[0::2]), max(n[1::2])


def is_blush(element):
    m = re.search(r'fill="#([0-9a-fA-F]{6})"', element)
    box = _bbox(element)
    return bool(m) and box is not None and _redness(m.group(1).lower()) >= REDNESS \
        and box[1] >= TOP and box[3] <= BOTTOM and box[3] - box[1] <= HEIGHT


def keeps_blush(sex, decade):
    return sex != 'm' or decade < 40


def strip_blush(svg):
    """元の SVG の face の組から頬の塗りを外す（ほかの組は触らない）。"""
    return re.sub(r'(<g\b[^>]*\bid="face"[^>]*>)([\s\S]*?)(</g>)',
                  lambda g: g.group(1) + re.sub(r'\s*<path\b[^>]*/>', lambda m: '' if is_blush(m.group(0)) else m.group(0), g.group(2)) + g.group(3),
                  svg, count=1)
