# 3D の部屋の書き出し（Assets/Editor/RoomPartsExport.cs が書く 5 枚）を、部品ごとのラフ画の絵にする。
# 使い方: python -I make-room-rough.py <5 枚の置き場> <名前> <出力ファイル> [--size 1920x1080]
#   入力（<名前>-lit.png 光あり・<名前>-id.png 部品ごとの色・<名前>-flat.png 無光・<名前>-plates-m.png／-g.png 人の板）と parts.tsv。
#   出力が .jpg なら品質 92 の JPEG、それ以外は PNG。--size を省くと入力と同じ大きさ。
# 根拠: ユーザー「それぞれの部品をラフ画みたいな感じにしたい」「B3d」（2026-11-02）。見本は scratch/dec097/soft-room/parts/rough-parts-B3d.png。
#   部品の境にだけゆらした茶の線を引き、中は光ありの絵の部品ごとの色で平らに塗る（無光の色だと暖かい光の色味が落ちて「薄暗い」と言われた）。
#   人の板は書き出した透明度で、元のまま上に重ねる（部品と同じ処理をかけると人物のラフ画が崩れる）。
import re
import sys
import numpy as np
from PIL import Image, ImageFilter

LINE = np.array([88, 66, 50], np.float32)  # person-sketch の線の茶色
# 元の柄を残す部品（地図の画面・窓の外・壁の額の絵）。柄を平らに塗ると字が消える
IMAGE_PARTS = {'screen-map', 'panel', 'frame-paper', 'frame-hill', 'frame-seal'}
# 部品の中に引く短い線: 名前の前方一致 → (角度°・間隔 px・濃さ)
STROKES = [('floor', (8, 15, 0.16)), ('desk-body', (90, 20, 0.15)), ('desk-top', (0, 22, 0.10)), ('wainscot', (90, 17, 0.13)),
           ('wall', (90, 26, 0.09)), ('chair-back', (82, 11, 0.12)), ('ceiling', (0, 26, 0.07))]
# 見本 B3d の値（1920×1080 の画素で指定）
PARAMS = dict(shade_blur=6, shadow_th=0.90, light_th=1.10, light_mix=0.16, shadow_mul=(0.86, 0.85, 0.92), sat=0.95, pale=0.94,
              wash=0.014, pool=0.09, pool_r=5, hatch=0.90, hatch_gap=12, hatch_w=1.5, line_w=3, wobble=2.0, second=0.45,
              line=0.80, strokes=0.30)
SEED = 5

# 本社（名前 'hq'）の表。部品名は scratch/dec097/soft-room/hq/f00/parts.tsv（RoomPartsExport -room hq）。取締役会・経営会議の表は変えない
# 字・絵・板目の柄を持つ部品（平らに塗ると字や景色が消える）・窓の外・小さくて周りの暗い色に引かれて影の斜線が乗る白い花
HQ_IMAGE_PARTS = IMAGE_PARTS | {'scroll', 'nameplate-face', 'tray-tag', 'panel-back', 'clock-face', 'sky', 'street', 'far', 'low',
                                'pic-sky', 'pic-hill', 'pic-sun', 'frame-art', 'cert-paper', 'cert-line', 'cert-title', 'cert-seal',
                                'orchid-petal', 'orchid-bud', 'orchid-heart'}
HQ_STROKES = STROKES + [('top', (0, 22, 0.10)), ('front-panel', (90, 20, 0.15)), ('drawers', (90, 20, 0.15)), ('leg', (90, 20, 0.15)),
                        ('back', (90, 17, 0.13)), ('door', (90, 14, 0.12)), ('cred', (0, 20, 0.11)), ('slat', (90, 17, 0.13)),
                        ('sofa-back', (82, 11, 0.12)), ('lounge-rug', (0, 9, 0.12)), ('rug', (0, 9, 0.12))]
HQ_MERGE = [(r'wainscot-back-[lmr]', 'wainscot-back'), (r'wainscot-cap-[lr]', 'wainscot-cap'), (r'(gold|cert|rug-edge)-[lnrs]', None),
            (r'frame-(l|r|top)', 'frame'), (r'mold-[blr]', 'mold'), (r'back-(above|below|left|right)', 'back')]


class Pass:
    def __init__(self, folder, name):
        self.folder, self.name = folder, name

    def image(self, suffix):
        return np.asarray(Image.open('%s/%s-%s.png' % (self.folder, self.name, suffix)).convert('RGB'))


def make_noise(rng):
    def noise(h, w, cell, amp=1.0):
        small = rng.normal(0, 1, (h // cell + 3, w // cell + 3)).astype(np.float32)
        return np.asarray(Image.fromarray(small).resize((w, h), Image.BICUBIC)) * amp
    return noise


def blur(a, r):
    return np.asarray(Image.fromarray(np.clip(a, 0, 255).astype(np.uint8)).filter(ImageFilter.GaussianBlur(r))).astype(np.float32)


def warp(a, dx, dy):
    h, w = a.shape[:2]
    yy, xx = np.mgrid[0:h, 0:w]
    return a[np.clip((yy + dy).round().astype(int), 0, h - 1), np.clip((xx + dx).round().astype(int), 0, w - 1)]


def hq_group(name):
    # 同じ面・同じ枠を区切っただけの境（壁の腰板・金の縁・敷物の縁・額・窓の周りの壁）には線を引かない
    for pattern, group in HQ_MERGE:
        m = re.fullmatch(pattern, name)
        if m:
            return group or m.group(1)
    return merge_group(name)


def merge_group(name):
    # 同じ面を区切っただけの境（床の前と傾き・右の壁の 4 つ）には線を引かない
    if name.startswith('floor-'):
        return 'floor'
    if name.startswith('wall-right'):
        return 'wall-right'
    return name


def labels(p, group_of=None):
    group_of = group_of or merge_group
    ids = p.image('id')
    q = np.clip(np.rint(ids / 32.0), 0, 7).astype(np.int32)
    raw = q[..., 0] * 64 + q[..., 1] * 8 + q[..., 2]
    rows = [l.split('\t') for l in open(p.folder + '/parts.tsv', encoding='utf-8').read().strip().split('\n')[1:]]
    index, names, lut = {'(背景)': 0}, {0: '(背景)'}, np.zeros(512, np.int32)
    for r, g, b, name in rows:
        group = group_of(name)
        if group not in index:
            index[group] = len(index)
            names[index[group]] = group
        lut[(int(r) // 32) * 64 + (int(g) // 32) * 8 + int(b) // 32] = index[group]
    return lut[raw], names


def part_colors(lab, lit):
    order = np.argsort(lab.ravel(), kind='stable')
    sorted_lab = lab.ravel()[order]
    bounds = np.flatnonzero(np.diff(sorted_lab)) + 1
    starts, ends = np.r_[0, bounds], np.r_[bounds, sorted_lab.size]
    px = lit.reshape(-1, 3)
    lum = lit.mean(axis=2).ravel()
    color, med = {}, {}
    for s, e in zip(starts, ends):
        k, sel = int(sorted_lab[s]), order[s:e]
        color[k] = np.median(px[sel], axis=0)
        med[k] = float(np.median(lum[sel]))
    return color, med


def stylize(lab, names, lit, v, noise, image_parts=None, strokes=None):
    image_parts = IMAGE_PARTS if image_parts is None else image_parts
    strokes = STROKES if strokes is None else strokes
    h, w = lab.shape
    color, med = part_colors(lab, lit)
    base = np.zeros((h, w, 3), np.float32)
    med_lum = np.ones((h, w), np.float32)
    keep = np.zeros((h, w), bool)
    for k, c in color.items():
        m = lab == k
        base[m] = c
        med_lum[m] = max(med[k], 1.0)
        if names[k] in image_parts:
            keep |= m
    base = np.where(keep[..., None], lit, base)

    # 明るさの面: 光ありの明るさを部品の中央値で割り、なだらかにしてから 3 段にする
    smooth = blur(np.clip(lit.mean(axis=2) / med_lum * 128, 0, 255), v['shade_blur']) / 128.0
    shadow = (smooth < v['shadow_th']) & ~keep
    light = (smooth > v['light_th']) & ~keep
    fill = base.copy()
    fill[light] = fill[light] + (255 - fill[light]) * v['light_mix']
    fill[shadow] = fill[shadow] * np.array(v['shadow_mul'], np.float32)
    gray = fill.mean(axis=2, keepdims=True)
    fill = gray + (fill - gray) * v['sat']
    fill = fill * v['pale'] + 255 * (1 - v['pale'])

    # 水彩のむらと、部品の縁の絵の具だまり
    fill = fill * (1 + v['wash'] * noise(h, w, 80)[..., None] + v['wash'] * 0.5 * noise(h, w, 22)[..., None])
    edge = np.zeros((h, w), bool)
    edge[:-1] |= lab[:-1] != lab[1:]
    edge[:, :-1] |= lab[:, :-1] != lab[:, 1:]
    pool = blur(edge.astype(np.float32) * 255, v['pool_r']) / 255.0
    fill = fill * (1 - v['pool'] * np.clip(pool * 2.5, 0, 1))[..., None]

    yy, xx = np.mgrid[0:h, 0:w].astype(np.float32)
    # 影の面の斜線（短く途切れさせ、線ごとにゆらす）
    u = xx * 0.82 + yy * 0.57 + noise(h, w, 40, 2.5)
    hatch = ((u % v['hatch_gap']) < v['hatch_w']).astype(np.float32) * (noise(h, w, 36) > -0.35) * shadow
    fill = fill * (1 - v['hatch'] * hatch[..., None]) + LINE * (v['hatch'] * hatch[..., None]) * 0.55
    # 部品の中の短い線（木目・毛足・壁の塗り筋）
    # 1 つの部品には、最初に当たった接頭辞の筋だけをかける（実行中の C# の RoomRough と同じ）
    claimed = set()
    for prefix, (ang, gap, op) in strokes:
        ids = [k for k, n in names.items() if n.startswith(prefix) and k not in claimed]
        if not ids:
            continue
        claimed.update(ids)
        a = np.deg2rad(ang)
        u = xx * np.sin(a) + yy * np.cos(a) + noise(h, w, 50, 3.0)
        s_ = ((u % gap) < 1.5).astype(np.float32) * (noise(h, w, 28) > 0.05) * np.isin(lab, ids) * op * v['strokes']
        fill = fill * (1 - s_[..., None]) + LINE * s_[..., None]

    # 部品の縁の鉛筆の線: ゆらして、二重に引き、濃さにむらをつける
    thick = np.asarray(Image.fromarray((edge * 255).astype(np.uint8)).filter(ImageFilter.MaxFilter(v['line_w']))).astype(np.float32) / 255.0
    l1 = warp(thick, noise(h, w, 48, v['wobble']), noise(h, w, 48, v['wobble']))
    l2 = warp(thick, noise(h, w, 70, v['wobble'] * 1.4) + 2, noise(h, w, 70, v['wobble'] * 1.4) - 2) * v['second']
    ln = np.clip(l1 + l2, 0, 1) * np.clip(0.7 + 0.45 * noise(h, w, 90), 0.2, 1.0) * v['line']
    return np.clip(fill * (1 - ln[..., None]) + LINE * ln[..., None], 0, 255)


def plates_over(room, p):
    # 背景を桃色・緑にした 2 枚の差から、人の板の透明度と元の色を取り出す
    m, g = p.image('plates-m').astype(np.float32), p.image('plates-g').astype(np.float32)
    alpha = np.clip(1 - np.abs(m - g).mean(axis=2) / 255.0, 0, 1)
    fg = np.clip((m - (1 - alpha)[..., None] * np.array([255, 0, 255], np.float32)) / np.maximum(alpha, 1e-3)[..., None], 0, 255)
    return room * (1 - alpha[..., None]) + fg * alpha[..., None]


def main(argv):
    size = None
    if '--size' in argv:
        i = argv.index('--size')
        size = tuple(int(x) for x in argv[i + 1].split('x'))
        argv = argv[:i] + argv[i + 2:]
    folder, name, out = argv
    p = Pass(folder, name)
    rng = np.random.default_rng(SEED)
    hq = name == 'hq'
    lab, names = labels(p, hq_group if hq else None)
    room = stylize(lab, names, p.image('lit').astype(np.float32), PARAMS, make_noise(rng),
                   HQ_IMAGE_PARTS if hq else None, HQ_STROKES if hq else None)
    room = plates_over(room, p) + rng.normal(0, 2.0, lab.shape)[..., None]
    img = Image.fromarray(np.clip(room, 0, 255).astype(np.uint8))
    if size and size != img.size:
        img = img.resize(size, Image.LANCZOS)
    if out.lower().endswith('.jpg'):
        img.save(out, quality=92)
    else:
        img.save(out)
    print('saved', out, img.size, 'parts', len(names) - 1)


if __name__ == '__main__':
    main(sys.argv[1:])
