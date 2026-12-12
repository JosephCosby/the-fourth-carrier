# USS の選択子の並びの切れ残りを止める。規則を消して並びの末尾の , が残ると、次の規則（例 .map__text の高さ 18px）が
# :hover/:active に当たり、押す・乗せると釦が細くなった（7c3bcb70・58597ec2）。
# 止める形: 並びの中に空行がある／状態つき（:hover・:active・:focus・.is-pressed・.is-hover）と状態なしが混ざり、状態なしが状態つきの元の選択子でない
import glob, os, re, sys

ROOT = os.path.join(os.path.dirname(os.path.abspath(__file__)), '..', 'unity', 'CarrierMock', 'Assets')
STATE = re.compile(r':(hover|active|focus)\b|\.is-(pressed|hover)\b')
bad = []
for path in glob.glob(os.path.join(ROOT, '**', '*.uss'), recursive=True):
    text = open(path, encoding='utf-8-sig').read().replace('\r\n', '\n')
    text = re.sub(r'/\*.*?\*/', lambda m: re.sub(r'[^\n]', ' ', m.group(0)), text, flags=re.S)
    for m in re.finditer(r'([^{}]+)\{', text):
        raw = m.group(1)
        parts = [' '.join(s.split()) for s in raw.split(',') if s.strip()]
        stripped = {STATE.sub('', s) for s in parts if STATE.search(s)}
        loose = [s for s in parts if not STATE.search(s) and s not in stripped]
        line = text[:m.start(1) + len(raw) - len(raw.lstrip())].count('\n') + 1
        where = os.path.relpath(path, ROOT) + ':' + str(line)
        if re.search(r'\n[ \t]*\n', raw.strip()):
            bad.append(where + ' 並びに空行（消した規則の , の残り？）: ' + ' '.join(parts)[:160])
        elif stripped and loose:
            bad.append(where + ' 状態つきと状態なしが同じ規則: ' + ' '.join(parts)[:160])
if bad:
    print('USS の選択子の並びの切れ残り（tools/check_uss_selectors.py）:')
    print('\n'.join(bad))
    sys.exit(1)
print('uss-selectors OK')
