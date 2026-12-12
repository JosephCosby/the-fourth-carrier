# 人の元の SVG（gpt-run/astra-*.svg）を手で直した後、書き出しの前に流す。写し（直す前）と比べ、変わった元が書き出しの前提を外していないかを挙げる。
# 使い方: python tools/face_tuner/check_src.py <写しのフォルダ>
# 前提（外すと黙って使われなくなるか絵が壊れる）: 10 個の組が入れ子なしでそろう（compose_people.load_sources）・path の d は絶対座標（blush・collar が座標を読む）・
# 塗りは fill="#…" の属性（服の色を順番に戻す style_composed）・名前空間つきの属性が無い（組んだ SVG は顔の元の開始タグを使うので、服に付いた sodipodi: などが未宣言になる）
import os
import re
import sys

import server
import compose_people as cp


def rel_count(inner):
    return sum(bool(re.search(r'[mlhvcsqtaz](?=[\s\d.-])', d.replace('Z', '').replace('z', ''))) for d in re.findall(r'\sd="([^"]+)"', inner))


def problems(svg, before):
    out = []
    groups = {gid: cp.group_of(svg, gid) for gid in cp.GROUPS}
    bad = [gid for gid, g in groups.items() if g is None or g[2]]
    if bad:
        out.append(f'組が欠けるか入れ子: {bad}（この元はまるごと使われない）')
    inner = ''.join(g[0] + g[1] for g in groups.values() if g)
    ns = sorted(set(re.findall(r'\s((?:inkscape|sodipodi|xlink|xml)[:][\w-]+)=', inner)))
    if ns:
        out.append(f'名前空間つきの属性: {ns}')
    rel, rel0 = rel_count(inner), rel_count(before)
    if rel > rel0:  # 元からある相対座標の path は除く
        out.append(f'相対座標の path が増えた: {rel0} → {rel} 本')
    if re.search(r'\sstyle="[^"]*fill', inner):
        out.append('塗りが style= に入っている')
    if re.search(r'\stransform="', inner):
        out.append('transform が付いている')
    return out


def main(backup):
    changed = 0
    for name in sorted(os.listdir(backup)):
        if not re.fullmatch(r'astra-\d\d-\d\.svg', name):
            continue
        now = open(os.path.join(server.SRC, name), encoding='utf-8').read()
        before = open(os.path.join(backup, name), encoding='utf-8').read()
        if now == before:
            continue
        changed += 1
        found = problems(now, before)
        print(name, 'OK' if not found else 'NG', *found, sep='\n  ' if found else ' ', flush=True)
    print('変わった元', changed, flush=True)


if __name__ == '__main__':
    main(sys.argv[1])
