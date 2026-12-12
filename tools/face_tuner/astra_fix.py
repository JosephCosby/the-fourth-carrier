# 元の人の SVG の部品の位置を、Astra が写真を手本に返した数値で直す（部品の形は変えない・ユーザー「パーツは悪くないから位置調整だけ」）。
# 使い方:
#   python tools/face_tuner/astra_fix.py prepare <方向の決め.md> <元> ...   … 発注の材料（写真・今の絵・番号つきの絵・要素の表・実測）を scratch/dec097/people/astra-fix/shots-<元>/ に作る。
#     方向の決め（Astra が目標と許す幅を決めた md）が無いと作らない（方向を決める前に 1 人ずつ直させ、2 周を捨てた・振り返り 21）
#   python tools/face_tuner/astra_fix.py apply <元> <moves.json>  … 写し（直す前）に数値を当てて gpt-run/astra-<元>.svg を書く。毎回写しから作る（重ねて当てると移動が倍になる）
# moves.json: [{"target": "eyes.L" | "body.7" | "mouth" | ..., "dx": 0, "dy": 0, "rot": 0, "scale": 1}]。軸は対象の外接矩形の中心
import json
import math
import os
import re
import sys

from PIL import Image, ImageDraw

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import server  # noqa: E402
import compose_people as cp  # noqa: E402

BACKUP = os.path.join(server.ROOT, 'scratch', 'dec097', 'people', 'gpt-run-backup-20261113')
WORK = os.path.join(server.ROOT, 'scratch', 'dec097', 'people', 'astra-fix')
PHOTOS = os.path.join(server.SKETCH, 'gpt-ages', 'faces')
RENDERS = os.path.join(server.ROOT, 'scratch', 'dec097', 'people', 'astra-fix', 'renders')
LIMIT = {'dx': 30, 'dy': 30, 'rot': 12, 'scale': (1.0, 1.0)}  # 大きさは変えない（ユーザー「位置調整だけ」・Astra の決め shots-variety）
SPLIT = ('eyes', 'brows')  # 左右に分けて動かせる組（x の中心 244 で分ける）
NUMBERED = ('body',)  # 要素ごとに番号を振る組
EL = re.compile(r'<(path|ellipse|circle)\b[^>]*?/>')
TOKEN = re.compile(r'[MmLlHhVvCcSsQqTtAaZz]|-?(?:\d+\.?\d*|\.\d+)(?:e-?\d+)?')
ARITY = {'M': 2, 'L': 2, 'H': 1, 'V': 1, 'C': 6, 'S': 4, 'Q': 4, 'T': 2, 'A': 7, 'Z': 0}


def parse(d):
    out, cmd, nums = [], None, []
    for t in TOKEN.findall(d):
        if t.isalpha():
            if cmd:
                out.append((cmd, nums))
            cmd, nums = t, []
        else:
            nums.append(float(t))
    if cmd:
        out.append((cmd, nums))
    segs = []
    for c, n in out:
        k = ARITY[c.upper()]
        if k == 0:
            segs.append((c, []))
            continue
        for i in range(0, len(n), k):
            segs.append((c if i == 0 or c.upper() != 'M' else ('l' if c == 'm' else 'L'), n[i:i + k]))
    return segs


def points(d):
    """path の端点・制御点を絶対座標で（外接矩形用）"""
    x = y = sx = sy = 0.0
    pts = []
    for c, n in parse(d):
        U, rel = c.upper(), c.islower()
        if U == 'Z':
            x, y = sx, sy
            continue
        if U == 'H':
            x = x + n[0] if rel else n[0]
        elif U == 'V':
            y = y + n[0] if rel else n[0]
        elif U == 'A':
            x, y = (x + n[5], y + n[6]) if rel else (n[5], n[6])
        else:
            pairs = [(n[i], n[i + 1]) for i in range(0, len(n), 2)]
            for px, py in pairs[:-1]:
                pts.append((x + px, y + py) if rel else (px, py))
            x, y = (x + pairs[-1][0], y + pairs[-1][1]) if rel else pairs[-1]
        if U == 'M':
            sx, sy = x, y
        pts.append((x, y))
    return pts


def el_points(e):
    d = re.search(r'\sd="([^"]+)"', e)
    if d:
        return points(d.group(1))
    a = lambda k: float(re.search(rf'\s{k}="([-\d.]+)"', e).group(1))  # noqa: E731
    cx, cy = a('cx'), a('cy')
    rx = a('r') if 'circle' in e[:8] else a('rx')
    ry = a('r') if 'circle' in e[:8] else a('ry')
    return [(cx - rx, cy - ry), (cx + rx, cy + ry)]


def bbox(pts):
    xs, ys = [p[0] for p in pts], [p[1] for p in pts]
    return min(xs), min(ys), max(xs), max(ys)


def fmt(v):
    return ('%.2f' % v).rstrip('0').rstrip('.')


def subpaths(d):
    """M で始まる区切りごとの命令（元の path は区切りの頭がどれも絶対の M）"""
    out = []
    for seg in parse(d):
        if seg[0] in 'Mm' or not out:
            out.append([])
        out[-1].append(seg)
    return out


def side_of(points_):
    b = bbox(points_)
    return 'L' if (b[0] + b[2]) / 2 < 244 else 'R'


def picked(points_, side):
    """区切りを選ぶか。side は 'L'・'R'（中心の側）か、矩形（中心がその中）"""
    if isinstance(side, str):
        return side_of(points_) == side
    b = bbox(points_)
    cx, cy = (b[0] + b[2]) / 2, (b[1] + b[3]) / 2
    return side[0] <= cx <= side[2] and side[1] <= cy <= side[3]


def unparse(segs):
    return ' '.join(c + ' '.join(fmt(v) for v in n) for c, n in segs)


def bake_d(d, m, side=None):
    """絶対・相対の命令を保ったまま、点に m（a b c d e f）を当てる。相対の差には線形部分だけ。
    side を渡すと、その側（L・R）の区切りだけを動かす（左右の目を 1 本の path に描いた元がある）"""
    if side is not None:
        return ' '.join(bake_d(unparse(sp), m) if picked(points(unparse(sp)), side) else unparse(sp) for sp in subpaths(d))
    a, b, c, dd, e, f = m
    P = lambda x, y: (a * x + c * y + e, b * x + dd * y + f)  # noqa: E731
    L = lambda x, y: (a * x + c * y, b * x + dd * y)  # noqa: E731
    rot = math.degrees(math.atan2(b, a))
    sc = math.hypot(a, b)
    out = []
    x = y = 0.0
    for cmd, n in parse(d):
        U, rel = cmd.upper(), cmd.islower()
        if U == 'Z':
            out.append(cmd)
            continue
        if U in 'HV':  # 傾くと水平・垂直でなくなるので L に直す
            dx_, dy_ = (n[0], 0.0) if U == 'H' else (0.0, n[0])
            if rel:
                q = L(dx_, dy_)
                out.append('l' + fmt(q[0]) + ' ' + fmt(q[1]))
                x, y = x + dx_, y + dy_
            else:
                nx, ny = (n[0], y) if U == 'H' else (x, n[0])
                q = P(nx, ny)
                out.append('L' + fmt(q[0]) + ' ' + fmt(q[1]))
                x, y = nx, ny
            continue
        if U == 'A':
            rx, ry, phi, la, sw, ex, ey = n
            q = L(ex, ey) if rel else P(ex, ey)
            out.append(cmd + ' '.join(fmt(v) for v in (rx * sc, ry * sc, phi + rot, la, sw, q[0], q[1])))
            x, y = (x + ex, y + ey) if rel else (ex, ey)
            continue
        vals = []
        for i in range(0, len(n), 2):
            q = L(n[i], n[i + 1]) if rel else P(n[i], n[i + 1])
            vals += [q[0], q[1]]
        out.append(cmd + ' '.join(fmt(v) for v in vals))
        x, y = (x + n[-2], y + n[-1]) if rel else (n[-2], n[-1])
    return ' '.join(out)


def bake(e, m, side=None):
    d = re.search(r'(\sd=")([^"]+)(")', e)
    if d:
        return e[:d.start(2)] + bake_d(d.group(2), m, side) + e[d.end(2):]
    if side is not None and not picked(el_points(e), side):
        return e
    a, b, c, dd, ee, f = m
    sc = math.hypot(a, b)
    get = lambda k: float(re.search(rf'\s{k}="([-\d.]+)"', e).group(1))  # noqa: E731
    cx, cy = get('cx'), get('cy')
    nx, ny = a * cx + c * cy + ee, b * cx + dd * cy + f
    e = re.sub(r'(\scx=")[-\d.]+"', lambda g: g.group(1) + fmt(nx) + '"', e)
    e = re.sub(r'(\scy=")[-\d.]+"', lambda g: g.group(1) + fmt(ny) + '"', e)
    for k in ('r', 'rx', 'ry'):
        e = re.sub(rf'(\s{k}=")([-\d.]+)"', lambda g: g.group(1) + fmt(float(g.group(2)) * sc) + '"', e)
    return e


def matrix(mv, box):
    cx, cy = (box[0] + box[2]) / 2, (box[1] + box[3]) / 2
    r = math.radians(mv.get('rot', 0))
    s = mv.get('scale', 1)
    a, b, c, d = s * math.cos(r), s * math.sin(r), -s * math.sin(r), s * math.cos(r)
    return a, b, c, d, cx - a * cx - c * cy + mv.get('dx', 0), cy - b * cx - d * cy + mv.get('dy', 0)


def elements(svg):
    """対象の名前 → [(組, 組の中の要素の番号, 側)]。組まるごと（側 None）・左右（区切りごとに L・R）・番号つき"""
    T = {}
    for g in cp.GROUPS:
        found = cp.group_of(svg, g)
        if not found:
            continue
        els = [m.group(0) for m in EL.finditer(found[1])]
        if not els:
            continue
        T[g] = [(g, i, None) for i in range(len(els))]
        if g in SPLIT:
            for i, e in enumerate(els):
                d = re.search(r'\sd="([^"]+)"', e)
                sides = {side_of(points(unparse(sp))) for sp in subpaths(d.group(1))} if d else {side_of(el_points(e))}
                for s in sides:
                    T.setdefault(f'{g}.{s}', []).append((g, i, s))
        if g in NUMBERED:
            for i in range(len(els)):
                T[f'{g}.{i + 1}'] = [(g, i, None)]
    # 目の下のしわ・影は face の組に描かれている。目のまわり（目の外接矩形を左右 8・上 8・下 16 広げた中）に中心がある区切りを目と一緒に動かす
    face = cp.group_of(svg, 'face')
    if face:
        fels = [m.group(0) for m in EL.finditer(face[1])]
        for name in ('eyes.L', 'eyes.R'):
            if name not in T:
                continue
            b = target_box(svg, T[name])
            near = (b[0] - 8, b[1] - 8, b[2] + 8, b[3] + 16)
            for i, e in enumerate(fels):
                d = re.search(r'\sd="([^"]+)"', e)
                parts = [points(unparse(sp)) for sp in subpaths(d.group(1))] if d else [el_points(e)]
                if any(picked(p, near) for p in parts):
                    for t in (name, 'eyes'):
                        T[t].append(('face', i, near))
    return T


def group_elements(svg, g):
    return [m.group(0) for m in EL.finditer(cp.group_of(svg, g)[1])]


def member_points(svg, g, i, side):
    e = group_elements(svg, g)[i]
    d = re.search(r'\sd="([^"]+)"', e)
    if side is None:
        return el_points(e)
    if not d:
        return el_points(e) if picked(el_points(e), side) else []
    return [p for sp in subpaths(d.group(1)) for p in points(unparse(sp)) if picked(points(unparse(sp)), side)]


def target_box(svg, members):
    pts = []
    for g, i, side in members:
        pts += member_points(svg, g, i, side)
    return bbox(pts)


def apply(sid, moves):
    svg = open(os.path.join(BACKUP, f'astra-{sid}.svg'), encoding='utf-8').read()
    T = elements(svg)
    per = {}
    for mv in moves:
        name = mv['target']
        if name not in T:
            raise SystemExit(f'{sid}: 知らない対象 {name}')
        mv = clamp(mv)
        m = matrix(mv, target_box(svg, T[name]))
        for g, i, side in T[name]:
            per.setdefault((g, i), []).append((m, side))
    for g in cp.GROUPS:
        found = cp.group_of(svg, g)
        if not found:
            continue
        idx = iter(range(10 ** 6))

        def one(match, g=g):
            i = next(idx)
            e = match.group(0)
            for m, side in per.get((g, i), []):
                e = bake(e, m, side)
            return e
        inner = EL.sub(one, found[1])
        start = svg.index(found[0])
        svg = svg[:start] + found[0] + svg[start + len(found[0]):].replace(found[1], inner, 1)
    return svg


def clamp(mv):
    out = dict(mv)
    for k in ('dx', 'dy', 'rot'):
        out[k] = max(-LIMIT[k], min(LIMIT[k], float(mv.get(k, 0))))
    out['scale'] = max(LIMIT['scale'][0], min(LIMIT['scale'][1], float(mv.get('scale', 1))))
    return out


def shape_sig(svg):
    """形の印: 要素の数・順・塗り・命令の並び（座標は除く）"""
    sig = []
    for g in cp.GROUPS:
        found = cp.group_of(svg, g)
        for e in EL.finditer(found[1] if found else ''):
            s = e.group(0)
            d = re.search(r'\sd="([^"]+)"', s)
            cmds = ''.join(c.upper() if c.upper() in 'HV' else c for c, _ in parse(d.group(1))) if d else s[1:6]
            cmds = cmds.replace('H', 'L').replace('V', 'L')
            attrs = re.sub(r'\s(d|cx|cy|r|rx|ry)="[^"]*"', '', s)
            sig.append((g, cmds.replace('h', 'l').replace('v', 'l'), attrs))
    return sig


def prepare(sid):
    out = os.path.join(WORK, 'shots-' + sid)  # Invoke-AstraUiReview は shots-* のフォルダだけを受ける
    os.makedirs(out, exist_ok=True)
    svg = open(os.path.join(BACKUP, f'astra-{sid}.svg'), encoding='utf-8').read()
    photo = Image.open(os.path.join(PHOTOS, f'{sid}.png')).convert('RGB')
    photo.thumbnail((640, 640))
    photo.save(os.path.join(out, '1-photo.png'))
    now = Image.open(os.path.join(RENDERS, f'{sid}.png')).convert('RGB')
    now.save(os.path.join(out, '2-now.png'))
    T = elements(svg)
    rows, tiles = [], []
    faded = Image.blend(now, Image.new('RGB', now.size, (255, 255, 255)), 0.55)
    for name, members in T.items():
        box = target_box(svg, members)
        rows.append(f'- {name}: 外接矩形 x {box[0]:.0f}〜{box[2]:.0f}・y {box[1]:.0f}〜{box[3]:.0f}')
        if '.' in name and name.split('.')[0] in NUMBERED:
            # 番号の要素だけを赤く塗った札（点は制御点も含むので形はおおよそ）
            ov = Image.new('RGBA', now.size, (0, 0, 0, 0))
            g, i, _ = members[0]
            pts = el_points(group_elements(svg, g)[i])
            if len(pts) >= 3:
                ImageDraw.Draw(ov).polygon(pts, fill=(220, 30, 30, 150), outline=(160, 0, 0, 255))
            tile = Image.alpha_composite(faded.convert('RGBA'), ov).convert('RGB').crop((0, 330, 488, 672))
            tile.thumbnail((180, 180))
            ImageDraw.Draw(tile).text((4, 2), name, fill=(160, 0, 0))
            tiles.append(tile)
    if tiles:
        cols = 6
        w, h = tiles[0].size
        sheet = Image.new('RGB', (w * cols, h * ((len(tiles) + cols - 1) // cols)), (255, 255, 255))
        for k, t in enumerate(tiles):
            sheet.paste(t, ((k % cols) * w, (k // cols) * h))
        sheet.save(os.path.join(out, '3-body-parts.png'))
    open(os.path.join(out, 'targets.md'), 'w', encoding='utf-8').write('\n'.join(rows) + '\n')
    return out


def main():
    mode, args = sys.argv[1], sys.argv[2:]
    if mode == 'prepare':
        decision, args = args[0], args[1:]
        if not decision.endswith('.md') or not os.path.exists(decision) or '決' not in open(decision, encoding='utf-8').read():
            raise SystemExit('方向の決め（Astra の決定の md）を最初に渡す。無ければ先に Astra に目標と許す幅を決めさせる')
        for s in args:
            out = prepare(s)
            svg = open(os.path.join(BACKUP, f'astra-{s}.svg'), encoding='utf-8').read()
            m = metrics(svg)
            with open(os.path.join(out, 'brief.md'), 'w', encoding='utf-8') as f:
                f.write(f'対象の人物: 元の絵 {s}\n方向の決め: {os.path.basename(os.path.dirname(decision))}/{os.path.basename(decision)}\n\n')
                f.write(f'今の実測（H={m["H"]}px）: ' + '・'.join(f'{k} {v}' for k, v in m.items() if k != 'H') + '\n\n動かせる対象と今の外接矩形:\n')
                f.write(open(os.path.join(out, 'targets.md'), encoding='utf-8').read())
            print(out)
    elif mode == 'apply':
        sid, path = args
        moves = json.load(open(path, encoding='utf-8'))
        before = open(os.path.join(BACKUP, f'astra-{sid}.svg'), encoding='utf-8').read()
        after = apply(sid, moves)
        if shape_sig(after) != shape_sig(before):
            raise SystemExit(f'{sid}: 形の印が変わった（位置以外が変わった）')
        open(os.path.join(server.SRC, f'astra-{sid}.svg'), 'w', encoding='utf-8', newline='').write(after)
        print(sid, '当てた', len(moves))


def metrics(svg):
    """頭の高さ H（髪を含む上端〜あご先）に対する比率。Astra の決め（shots-ratio・shots-variety）の物差し"""
    T = elements(svg)
    box = lambda n: target_box(svg, [x for x in T[n] if x[0] != 'face' or n == 'face']) if n in T else None  # noqa: E731  目の下の線は測りに入れない
    hair = [b for b in (box('hair-back'), box('hair-front')) if b]
    face = box('face')
    top = min(b[1] for b in hair) if hair else face[1]
    H = face[3] - top
    r = lambda y: (y - top) / H  # noqa: E731
    c = lambda b: ((b[0] + b[2]) / 2, (b[1] + b[3]) / 2)  # noqa: E731
    out = {'H': round(H)}
    if box('eyes.L') and box('eyes.R'):
        l, rr = c(box('eyes.L')), c(box('eyes.R'))
        out['目の高さ'] = r((l[1] + rr[1]) / 2)
        out['目の間隔'] = abs(rr[0] - l[0]) / H
    if box('brows.L') and box('brows.R'):
        out['眉の高さ'] = r((c(box('brows.L'))[1] + c(box('brows.R'))[1]) / 2)
    if box('nose'):
        out['鼻先の高さ'] = r(box('nose')[3])
    if box('mouth'):
        out['口の高さ'] = r(c(box('mouth'))[1])
    if '目の高さ' in out and '鼻先の高さ' in out:
        out['目→鼻先'] = out['鼻先の高さ'] - out['目の高さ']
    if '鼻先の高さ' in out and '口の高さ' in out:
        out['鼻先→口'] = out['口の高さ'] - out['鼻先の高さ']
    if '眉の高さ' in out and '目の高さ' in out:
        out['眉→目'] = out['目の高さ'] - out['眉の高さ']
    return {k: (round(v, 3) if isinstance(v, float) else v) for k, v in out.items()}


if __name__ == '__main__':
    main()
