# ゲームの中で人を組むための部品を書き出す。元は今のラフ画の SVG（server.load と同じ塗り）で、部品は新しく描かない。
# 部品は 6 つ（髪の後ろ・服・首・顔・髪の前・眼鏡）。488×672 で描いて、絵のある範囲だけを切り出し、位置を名簿に書く。
# 名簿には face-tuning.json の「良し」の組だけを入れる（ゲームはこの組からだけ選ぶ）。
# 使い方: python tools/face_tuner/export_parts.py [--only-manifest]
import json
import os
import subprocess
import sys
import tempfile

from PIL import Image

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import render  # noqa: E402
import server  # noqa: E402

OUT = os.path.join(server.ROOT, 'unity', 'CarrierMock', 'Assets', 'Resources', 'FaceParts', 'sketch')
UNIT_FILE = {'hairBack': 'hair-back', 'body': 'body', 'neck': 'neck', 'face': 'face', 'hairFront': 'hair-front', 'glasses': 'glasses'}


def unit_svg(S, sid, unit):
    groups = render.UNITS[unit][0]
    body = ''.join(S[sid]['groups'][g][0].replace(f' id="{g}"', '') + S[sid]['groups'][g][1] + '</g>' for g in groups)
    return '<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 488 672">' + ''.join(S[sid]['defs']) + body + '</svg>'


def export_part(S, sid, unit, tmp):
    stem = os.path.join(tmp, f'{unit}-{sid}')
    open(stem + '.svg', 'w', encoding='utf-8').write(unit_svg(S, sid, unit))
    subprocess.run([sys.executable, render.EXPORT, stem + '.svg', stem + '.png', 'plain'], check=True, capture_output=True)
    im = Image.open(stem + '.png').convert('RGBA')
    box = im.getchannel('A').getbbox()
    if box is None:
        return None
    name = f'{UNIT_FILE[unit]}-{sid}'
    im.crop(box).save(os.path.join(OUT, name + '.png.bytes'), format='PNG', optimize=True)
    return {'name': name, 'x': box[0], 'y': box[1], 'w': box[2] - box[0], 'h': box[3] - box[1]}


def mouth_tops(S, tmp):
    # 元ごとの上唇の上縁の行（口だけを描いた絵の alpha の上端・488×672 の元の座標）。3D の部屋の板が頭を大きくする基準にする
    tops = {}
    for sid in sorted(S):
        stem = os.path.join(tmp, f'mouth-{sid}')
        o, inner = S[sid]['groups']['mouth']
        svg = '<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 488 672">' + ''.join(S[sid]['defs']) + o.replace(' id="mouth"', '') + inner + '</g></svg>'
        open(stem + '.svg', 'w', encoding='utf-8').write(svg)
        subprocess.run([sys.executable, render.EXPORT, stem + '.svg', stem + '.png', 'plain'], check=True, capture_output=True)
        box = Image.open(stem + '.png').getchannel('A').getbbox()
        tops[sid] = box[1] if box else None
    return tops


def manifest(S, parts, tops):
    data = server.read_data()
    combos = []
    for key in sorted(data):
        rec = data[key]
        if rec.get('verdict') != 'ok':
            continue
        combos.append({'key': key, 'hair': rec['hair'], 'face': rec['face'], 'body': rec['body'], 'glasses': rec['glasses'] or '',
                       'order': rec['order'], 'hair_t': rec['t']['hair'], 'face_t': rec['t']['face'], 'neck_t': rec['t']['neck'],
                       'body_t': rec['t']['body'], 'glasses_t': rec['t']['glasses']})
    sources = [{'id': sid, 'female': S[sid]['sex'] == 'f', 'decade': S[sid]['decade'], 'mouthTop': tops.get(sid) or 0} for sid in sorted(S)]
    return {'schema': 2, 'parts': parts, 'sources': sources, 'combos': combos}


if __name__ == '__main__':
    os.makedirs(OUT, exist_ok=True)
    S = server.load()
    path = os.path.join(OUT, 'manifest.json.bytes')
    old = json.load(open(path, encoding='utf-8')) if os.path.exists(path) else {}
    tops = {s['id']: s.get('mouthTop') for s in old.get('sources', [])}
    if '--only-manifest' in sys.argv:
        parts = old['parts']
        if '--mouth' in sys.argv or not all(tops.get(sid) for sid in S):
            with tempfile.TemporaryDirectory(prefix='face-mouth-') as tmp:
                tops = mouth_tops(S, tmp)
    else:
        parts = []
        with tempfile.TemporaryDirectory(prefix='face-parts-') as tmp:
            for sid in sorted(S):
                for unit in UNIT_FILE:
                    p = export_part(S, sid, unit, tmp)
                    if p:
                        parts.append(p)
                print(sid, flush=True)
            tops = mouth_tops(S, tmp)
    m = manifest(S, parts, tops)
    json.dump(m, open(path, 'w', encoding='utf-8'), ensure_ascii=False, indent=1)
    print('parts', len(parts), 'combos', len(m['combos']))
