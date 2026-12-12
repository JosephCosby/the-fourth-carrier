# 検収用のページ: 「良し」と「不可」の組ごとに、直す前（変換なし・既定の重なり順）と直した後（保存した値）を等倍で並べる
# 使い方: python tools/face_tuner/review_page.py <出力.html> [作業フォルダ]
import base64
import io
import json
import os
import subprocess
import sys

from PIL import Image

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import render  # noqa: E402
import server  # noqa: E402

ZERO = {'dx': 0, 'dy': 0, 'rot': 0, 'scale': 1}
DEFAULT_ORDER = ['hairBack', 'body', 'neck', 'face', 'hairFront', 'glasses']
CROP = (64, 90, 424, 560)


def png(S, rec, stem):
    open(stem + '.svg', 'w', encoding='utf-8').write(render.svg_of(S, rec))
    subprocess.run([sys.executable, render.EXPORT, stem + '.svg', stem + '.png', 'paper-plain'], check=True, capture_output=True)
    im = Image.open(stem + '.png').convert('RGBA')
    bg = Image.new('RGBA', im.size, (235, 235, 235, 255))
    bg.alpha_composite(im)
    buf = io.BytesIO()
    bg.convert('RGB').crop(CROP).save(buf, 'JPEG', quality=88)
    return 'data:image/jpeg;base64,' + base64.b64encode(buf.getvalue()).decode()


def changes(rec):
    out = [f'{k} x{t["dx"]:+} y{t["dy"]:+} 傾{t["rot"]:+} 大{t["scale"]}' for k, t in rec['t'].items() if t != ZERO]
    if rec['order'] != DEFAULT_ORDER:
        out.append('重なり ' + '→'.join(rec['order']))
    return '・'.join(out) or '変更なし'


if __name__ == '__main__':
    out = os.path.abspath(sys.argv[1])
    work = os.path.abspath(sys.argv[2] if len(sys.argv) > 2 else os.path.join(os.path.dirname(out), 'review-work'))
    os.makedirs(work, exist_ok=True)
    S = server.load()
    data = server.read_data()
    rows = []
    for key in sorted(data, key=lambda k: (data[k]['verdict'] != 'ng', k)):
        rec = data[key]
        before = dict(rec, t={k: dict(ZERO) for k in rec['t']}, order=list(DEFAULT_ORDER))
        stem = os.path.join(work, key.replace('|', '_'))
        rows.append((key, rec['verdict'], changes(rec), png(S, before, stem + '-before'), png(S, rec, stem + '-after')))
        print(key, flush=True)
    cards = ''.join(
        f'<section class="card"><h2>{k}<span class="v {v}">{"良し" if v == "ok" else "不可" if v == "ng" else v}</span></h2>'
        f'<p>{c}</p><div class="pair"><figure><img src="{b}" alt="直す前"><figcaption>直す前</figcaption></figure>'
        f'<figure><img src="{a}" alt="直した後"><figcaption>直した後</figcaption></figure></div></section>'
        for k, v, c, b, a in rows)
    html = f'''<meta charset="utf-8"><title>人の組み合わせの検収</title>
<meta name="claude:viewport-fit-sides" content="cover">
<style>
:root{{--bg:#f4f2ed;--fg:#222;--sub:#666;--card:#fff;--line:#ddd;--ok:#2e7d4f;--ng:#b23b3b}}
@media (prefers-color-scheme:dark){{:root:not([data-theme=light]){{--bg:#1d1d1f;--fg:#eee;--sub:#aaa;--card:#2a2a2d;--line:#444;color-scheme:dark}}}}
:root[data-theme=dark]{{--bg:#1d1d1f;--fg:#eee;--sub:#aaa;--card:#2a2a2d;--line:#444;color-scheme:dark}}
body{{background:var(--bg);color:var(--fg);font-family:"Hiragino Sans","Meiryo",sans-serif;padding-block:16px;padding-left:max(16px,env(safe-area-inset-left,0px));padding-right:max(16px,env(safe-area-inset-right,0px))}}
h1{{font-size:1.25rem;margin:0 0 .3em}}.lead{{color:var(--sub);max-width:65ch;margin:0 0 1em}}
.grid{{display:grid;grid-template-columns:repeat(auto-fill,minmax(min(100%,360px),1fr));gap:12px}}
.card{{background:var(--card);border:1px solid var(--line);border-radius:8px;padding:8px;min-width:0}}
.card h2{{font-size:.9rem;margin:0;display:flex;justify-content:space-between;gap:8px}}.card p{{font-size:.75rem;color:var(--sub);margin:.2em 0 .4em;overflow-wrap:anywhere}}
.v{{font-size:.75rem;padding:0 6px;border-radius:4px;color:#fff;background:var(--sub)}}.v.ok{{background:var(--ok)}}.v.ng{{background:var(--ng)}}
.pair{{display:grid;grid-template-columns:1fr 1fr;gap:6px}}figure{{margin:0}}img{{width:100%;display:block;border-radius:4px}}figcaption{{font-size:.75rem;color:var(--sub);text-align:center}}
</style>
<h1>人の組み合わせの検収（{len(rows)} 組）</h1>
<p class="lead">各組の左が直す前（部品を元の位置のまま重ねた絵）、右が Terra が直した後です。等倍で、組み合わせの名前は「髪の元｜顔の元｜服の元｜眼鏡の元」。不可の組を先に並べています。</p>
<div class="grid">{cards}</div>
'''
    open(out, 'w', encoding='utf-8').write(html)
    print('rows', len(rows), 'bytes', os.path.getsize(out))
