"""人物画（顔・胸像・会議室の板）を、現在のラフ画 person-sketch-<鍵>.png（作業コピー・縁なし）から作る。同じファイル名・同じ大きさ・同じ枠。
使い方: python -I unity/CarrierMock/ArtSource/make-person-art.py <リポジトリの根> <出力フォルダ>
出力を、textures は Assets/Art/Textures へ・plates は Assets/Resources/Room3D/meeting-person-<名前>.png.bytes へ手で写す（会議室の板を替えたら RuntimeMeetingCompare.ExportFallback で meeting-room-3d.png も作り直す）。
元の絵は Assets/Art/Textures/person-sketch-<鍵>.png（現在のラフ画・縁なし）だけ。デフォルメや古い世代の絵を元にしない（メモリ econ-tycoon-person-art-sketch-only）。
出力: <出力フォルダ>/textures/*.png（Assets/Art/Textures へ）・<出力フォルダ>/plates/meeting-person-<名前>.png（Resources/Room3D/*.png.bytes へ）・<出力フォルダ>/plates/name-card.png（字の無い札の地・1 枚・Resources/Room3D/name-card.png.bytes へ）
"""
import glob
import os
import sys

import numpy as np
from PIL import Image, ImageDraw, ImageFilter

ROOT = sys.argv[1]
OUT = sys.argv[2]
TEX = os.path.join(ROOT, "unity/CarrierMock/Assets/Art/Textures")
os.makedirs(os.path.join(OUT, "textures"), exist_ok=True)
os.makedirs(os.path.join(OUT, "plates"), exist_ok=True)


def sketch(key):
    return Image.open(os.path.join(TEX, "person-sketch-%s.png" % key)).convert("RGBA")


def hair_top(im):
    rows = np.where((np.asarray(im)[:, :, 3] >= 128).any(axis=1))[0]
    return int(rows[0])


def face(key, out_w, out_h, head_cy_frac, crop_w):
    im = sketch(key)
    head_cy = hair_top(im) + 118            # 髪の上からあごまで約 222 行の中心
    crop_h = crop_w * out_h / out_w
    left = im.width / 2.0 - crop_w / 2.0
    y0 = head_cy - head_cy_frac * crop_h
    box = (round(left), round(y0), round(left + crop_w), round(y0 + crop_h))
    return im.crop(box).resize((out_w, out_h), Image.LANCZOS)


def panel(img, fill, radius, inset=0, border=None, border_w=1):
    w, h = img.size
    out = Image.new("RGBA", (w, h), (0, 0, 0, 0))
    mask = Image.new("L", (w, h), 0)
    ImageDraw.Draw(mask).rounded_rectangle((inset, inset, w - 1 - inset, h - 1 - inset), radius=radius, fill=255)
    body = Image.new("RGBA", (w, h), fill + (255,))
    body.alpha_composite(img)
    out.paste(body, (0, 0), mask)
    if border is not None:
        ImageDraw.Draw(out).rounded_rectangle((inset, inset, w - 1 - inset, h - 1 - inset), radius=radius, outline=border + (255,), width=border_w)
    return out


def circle(img, fill, ring, ring_w):
    w, h = img.size
    out = Image.new("RGBA", (w, h), (0, 0, 0, 0))
    mask = Image.new("L", (w * 4, h * 4), 0)
    ImageDraw.Draw(mask).ellipse((4, 4, w * 4 - 5, h * 4 - 5), fill=255)
    mask = mask.resize((w, h), Image.LANCZOS)
    body = Image.new("RGBA", (w, h), fill + (255,))
    body.alpha_composite(img)
    out.paste(body, (0, 0), mask)
    ring_img = Image.new("RGBA", (w * 4, h * 4), (0, 0, 0, 0))
    ImageDraw.Draw(ring_img).ellipse((4, 4, w * 4 - 5, h * 4 - 5), outline=ring + (255,), width=ring_w * 4)
    ring_img = ring_img.resize((w, h), Image.LANCZOS)
    out.alpha_composite(ring_img)
    return out


# 会議室の板（幅 488・高さ 932・白縁つき・腰までの座った体）。あごは行 470・あごから下は 462 行。
# 作り方の根拠: 色 Y は V_OUT の写像（V の値ごとに一意・scratch/dec097/immersion/sd-redesign/y-src の対応から）と彩度 1.3 倍。
# 縁 15px は export.py の paper_sticker、頭 1.1 倍は bighead.py（支点はあごの下 14 行）、腰は make_full_figs.py の伸ばし方。
# 照明を受けない板（Unlit）の明るさ 0.95 は D-3a の FullBright（Room3DMeetingShot）と同じ。
PLATE_NAMES = ["nishimura", "miyamoto", "kobayashi", "tanabe", "hara", "takase", "enomoto", "mizuno", "kuze", "aihara", "seo", "asakura"]
# CHIN は名前に反して上唇の上縁の行（あごの輪郭ではない）。6 人は従来の実測、取締役 4 人（enomoto 以降）は faceoff/measure-head.py（f1a48bd4 の直前）の規則で測った
# seo の CHIN は規則の最初の一致（303）が鼻の穴の縁なので、上唇の上縁（342）を目で取った
HAIR = [122, 113, 123, 131, 129, 131, 137, 126, 118, 133, 118, 116]
CHIN = [338, 342, 345, 341, 334, 342, 329, 338, 325, 325, 342, 344]
PLATE_W = 488
CHIN_ROW = 470
BELOW = 462
PLATE_H = CHIN_ROW + BELOW
HEAD_SCALE = 1.1
EDGE_PX = 15
EDGE_RAMP = 60
PAPER = (247, 242, 230)
BRIGHT = 0.95
V_IN = [0, 60, 72, 84, 96, 108, 120, 132, 144, 156, 168, 180, 192, 204, 216, 228, 240, 255]
V_OUT = [0, 60, 72, 84, 94, 101, 108, 116, 127, 138, 149, 162, 174, 188, 202, 217, 233, 255]
V_LUT = np.interp(np.arange(256), V_IN, V_OUT).round().clip(0, 255).astype(np.uint8)


def color_y(rgba):
    hsv = np.asarray(Image.fromarray(rgba[..., :3], "RGB").convert("HSV")).copy()
    hsv[..., 1] = np.clip(hsv[..., 1].astype(np.float32) * 1.3, 0, 255).astype(np.uint8)
    hsv[..., 2] = V_LUT[hsv[..., 2]]
    rgb = np.asarray(Image.fromarray(hsv, "HSV").convert("RGB"))
    return np.dstack([rgb, rgba[..., 3]])


def outline_solid(alpha):
    m = alpha.point(lambda v: 255 if v > 12 else 0)
    m = m.filter(ImageFilter.MaxFilter(9)).filter(ImageFilter.MinFilter(9))
    seed = m.copy()
    w, h = seed.size
    for x in range(0, w, 8):
        if seed.getpixel((x, 0)) == 0:
            ImageDraw.floodfill(seed, (x, 0), 128)
    for y in range(0, h, 8):
        for x in (0, w - 1):
            if seed.getpixel((x, y)) == 0:
                ImageDraw.floodfill(seed, (x, y), 128)
    return seed.point(lambda v: 0 if v == 128 else 255)


def paper_sticker(fig):
    w, h = fig.size
    solid = outline_solid(fig.getchannel("A"))
    solid = solid.filter(ImageFilter.GaussianBlur(5)).point(lambda v: 255 if v > 100 else 0)
    field = solid.filter(ImageFilter.GaussianBlur(EDGE_PX * 0.7))
    grown = field.point(lambda v: max(0, min(255, (v - 2) * 255 // EDGE_RAMP)))
    shadow = grown.filter(ImageFilter.GaussianBlur(4)).point(lambda v: v * 90 // 255)
    base = Image.new("RGBA", (w, h), (0, 0, 0, 0))
    base.paste((30, 36, 34, 255), (3, 5), shadow)
    sheet = Image.new("RGBA", (w, h), PAPER + (0,))
    sheet.putalpha(grown)
    base.alpha_composite(sheet)
    base.alpha_composite(fig)
    return base


def bighead(fig, anchor):
    im = np.asarray(fig).astype(np.float32)
    h, w = im.shape[:2]
    extra = int((anchor - 100) * (HEAD_SCALE - 1)) + 20
    out_h = h + extra
    blend_end = anchor + 60
    ys, xs = np.mgrid[0:out_h, 0:w].astype(np.float32)
    y = ys - extra
    s = np.where(y < anchor, HEAD_SCALE,
                 np.where(y < blend_end, HEAD_SCALE + (1 - HEAD_SCALE) * (y - anchor) / (blend_end - anchor), 1.0))
    sx = w / 2.0 + (xs - w / 2.0) / s
    sy = np.where(y < anchor, anchor + (y - anchor) / HEAD_SCALE, y)
    x0 = np.clip(np.floor(sx).astype(int), 0, w - 2)
    y0 = np.clip(np.floor(sy).astype(int), 0, h - 2)
    fx = np.clip(sx - x0, 0, 1)[..., None]
    fy = np.clip(sy - y0, 0, 1)[..., None]
    a = im[y0, x0] * (1 - fx) + im[y0, x0 + 1] * fx
    b = im[y0 + 1, x0] * (1 - fx) + im[y0 + 1, x0 + 1] * fx
    px = a * (1 - fy) + b * fy
    outside = (sx < 0) | (sx > w - 1) | (sy < 0) | (sy > h - 1)
    px[outside] = 0
    return Image.fromarray(px.clip(0, 255).astype(np.uint8), "RGBA"), extra


def plate(name):
    i = PLATE_NAMES.index(name)
    anchor = CHIN[i] + 14
    edged = paper_sticker(Image.fromarray(color_y(np.asarray(sketch(name))), "RGBA"))
    big, extra = bighead(edged, anchor)
    a = np.asarray(big)
    h, w = a.shape[:2]
    chin_out = round(anchor - (anchor - CHIN[i]) * HEAD_SCALE + extra)
    hair_out = round(anchor - (anchor - HAIR[i]) * HEAD_SCALE + extra)
    bottom = a[h - 120:]
    ext_rows = BELOW - (h - chin_out) + 120
    ext = np.zeros((ext_rows, w, 4), np.uint8)
    for k, yy in enumerate(np.linspace(0, 119, ext_rows)):
        row = bottom[int(yy)].astype(np.float32)
        s = 1.0 - 0.10 * k / ext_rows
        xs = w / 2.0 + (np.arange(w) - w / 2.0) / s
        x0 = np.clip(np.floor(xs).astype(int), 0, w - 2)
        f = np.clip(xs - x0, 0, 1)[:, None]
        r = row[x0] * (1 - f) + row[x0 + 1] * f
        r[(xs < 0) | (xs > w - 1)] = 0
        ext[k] = r.clip(0, 255).astype(np.uint8)
    full = np.concatenate([a[: h - 120], ext], 0)
    top = chin_out - CHIN_ROW
    if top >= 0:
        full = full[top:]
    else:
        full = np.concatenate([np.zeros((-top, w, 4), np.uint8), full], 0)
    full = full[:PLATE_H].copy()
    full[..., :3] = (full[..., :3].astype(np.float32) * BRIGHT).round().clip(0, 255).astype(np.uint8)
    return Image.fromarray(full, "RGBA"), hair_out - top


def name_card():
    im = Image.new("RGBA", (480, 190), (0, 0, 0, 0))
    d = ImageDraw.Draw(im)
    d.rounded_rectangle([4, 4, 475, 185], 22, fill=(252, 250, 242, 255), outline=(120, 110, 95, 255), width=6)
    im.save(os.path.join(OUT, "plates", "name-card.png"))


def save(img, fn):
    img.save(os.path.join(OUT, "textures", fn), optimize=True)
    written.append(fn)


written = []

# 取締役の胸像 320x320・肖像 64x64
for k in ["aihara", "asakura", "enomoto", "kuze", "mizuno"]:
    save(face(k, 320, 320, 0.40, 460), "board-bust-%s.png" % k)
    save(face(k, 64, 64, 0.42, 340), "board-portrait-%s.png" % k)

# 人物の紙・事務所の丸枠つきの小さな顔 88x88
for k in ["aoki", "endo", "hara", "ishii", "kobayashi", "kuroda", "mori", "nishimura", "sato", "takase"]:
    save(panel(face(k, 88, 88, 0.45, 360), (143, 156, 128), 18, inset=0, border=(83, 103, 80), border_w=4), "h1-face-%s.png" % k)

# 会議の名札・進行役・人物の紙（会議の頭）108x124 と、名簿の 72 人。人事の小さい顔（50px 未満）は画像の上半分だけ出す決まり（S19）なので、頭（髪の上からあごまで）が上半分に収まる大きさで切る
HEAD_FRAC, HEAD_CROP = 0.249, 480
for i, k in {0: "takase", 1: "nishimura", 2: "miyamoto", 3: "kobayashi", 4: "tanabe", 5: "hara"}.items():
    save(face(k, 108, 124, HEAD_FRAC, HEAD_CROP), "meeting-person-head-%d.png" % i)
for p in sorted(glob.glob(os.path.join(TEX, "person-face-*.png"))):
    k = os.path.basename(p)[len("person-face-"):-4]
    save(face(k, 108, 124, HEAD_FRAC, HEAD_CROP), "person-face-%s.png" % k)

# 回覧の顔（円形）・秘書・肖像
for fn, k in (("a", "circ-a"), ("b", "circ-b")):
    save(circle(face(k, 96, 96, 0.45, 340), (243, 233, 209), (106, 90, 61), 3), "circulation-face-%s.png" % fn)
save(face("miura", 56, 60, 0.40, 340), "circulation-secretary.png")
save(face("miura", 60, 64, 0.40, 340), "h2-secretary.png")
save(face("miura", 160, 180, 0.40, 380), "portrait-miura.png")
save(face("takase", 320, 360, 0.40, 380), "portrait-takase.png")

# 人事の肖像 128x140（ベージュの角丸）・規程の肖像 72x80
for k in ["hara", "manabe", "onishi", "yuzuki"]:
    save(panel(face(k, 128, 140, 0.40, 330), (216, 206, 179), 12, inset=2, border=(120, 98, 76), border_w=1), "h13-portrait-%s.png" % k)
for k in ["kuroda", "mori", "ono", "sakaki"]:
    save(face(k, 72, 80, 0.40, 340), "rules-portrait-%s.png" % k)

head_rows = {}
for n in PLATE_NAMES:
    img, hair_row = plate(n)
    img.save(os.path.join(OUT, "plates", "meeting-person-%s.png" % n), optimize=True)
    head_rows[n] = hair_row

name_card()
print(len(written), "textures,", len(PLATE_NAMES), "plates, 1 name card")
print("plate size %dx%d, chin row %d, hair top row (figure, without paper edge):" % (PLATE_W, PLATE_H, CHIN_ROW))
for n in PLATE_NAMES:
    print("  %-10s hair %d  chin %d  head rows %d" % (n, head_rows[n], CHIN_ROW, CHIN_ROW - head_rows[n]))
