# face-tuning.json の組を、道具と同じ組み方（部品ごとの位置・傾き・大きさ・重なり順）で SVG と PNG に描き出す
# 使い方: python tools/face_tuner/render.py <出力フォルダ> [--mode plain|paper-plain] [--records <別の記録.json>] [鍵 ...]（鍵を省くと全部）
import json
import os
import subprocess
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import server  # noqa: E402

UNITS = {'hairBack': (['hair-back'], 'hair', (244, 210)), 'body': (['body'], 'body', (244, 540)),
         'neck': (['neck'], 'neck', (244, 340)), 'face': (['face', 'eyes', 'brows', 'nose', 'mouth'], 'face', (244, 250)),
         'hairFront': (['hair-front'], 'hair', (244, 210)), 'glasses': (['glasses'], 'glasses', (244, 240))}
EXPORT = os.path.join(server.ROOT, 'scratch', 'dec097', 'immersion', 'realistic', 'export.py')


def source_of(rec, unit):
    return {'hairBack': rec['hair'], 'hairFront': rec['hair'], 'face': rec['face'], 'neck': rec['body'], 'body': rec['body']}.get(unit, rec['glasses'])


def svg_of(S, rec):
    used = [i for i in dict.fromkeys([rec['hair'], rec['face'], rec['body'], rec['glasses']]) if i]
    out = ['<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 488 672">'] + [d for i in used for d in S[i]['defs']]
    for unit in rec['order']:
        sid = source_of(rec, unit)
        if not sid:
            continue
        groups, tkey, (cx, cy) = UNITS[unit]
        t = rec['t'][tkey]
        out.append(f'<g transform="translate({t["dx"]} {t["dy"]}) translate({cx} {cy}) rotate({t["rot"]}) scale({t["scale"]}) translate({-cx} {-cy})">')
        for g in groups:
            o, inner = S[sid]['groups'][g]
            out.append(o.replace(f' id="{g}"', '') + inner + '</g>')
        out.append('</g>')
    return '\n'.join(out + ['</svg>'])


if __name__ == '__main__':
    args = sys.argv[1:]
    out_dir = os.path.abspath(args.pop(0))
    mode = args.pop(args.index('--mode') + 1) if '--mode' in args else 'paper-plain'
    records = args.pop(args.index('--records') + 1) if '--records' in args else None
    args = [a for a in args if a not in ('--mode', '--records')]
    os.makedirs(out_dir, exist_ok=True)
    S = server.load()
    data = json.load(open(records, encoding='utf-8')) if records else server.read_data()
    for key in args or sorted(data):
        stem = os.path.join(out_dir, key.replace('|', '_'))
        open(stem + '.svg', 'w', encoding='utf-8').write(svg_of(S, data[key]))
        subprocess.run([sys.executable, EXPORT, stem + '.svg', stem + '.png', mode], check=True, capture_output=True)
        print(key, data[key]['verdict'], flush=True)
