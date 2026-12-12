# pre-commit: 変えた USS の規則（セレクタ）を Editor の検査が名指しで見ているなら止める（振り返り 19）。
# 頁送りの縁を札へ移したら GameRunCheck z49 が古いセレクタの下縁を探して落ち、検査とビルドの 13 分をやり直した。
# 検査も同じコミットで直した（Editor の .cs を同時に含む）か、USS_REFS_OK=1 で見たと示したときだけ通す。
import os, re, subprocess, sys

root = subprocess.run(['git', 'rev-parse', '--show-toplevel'], capture_output=True, text=True).stdout.strip()
commit = sys.argv[1] if len(sys.argv) > 1 else None  # 試すとき: 過去のコミットを渡す
rng = [commit + '^', commit] if commit else ['--cached']
staged = subprocess.run(['git', 'diff', *rng, '--name-only'], capture_output=True, text=True, encoding='utf-8').stdout.split()
uss = [p for p in staged if p.endswith('.uss')]
if not uss or os.environ.get('USS_REFS_OK') == '1' or any(p.startswith('unity/CarrierMock/Assets/Editor/') for p in staged):
    sys.exit(0)
selectors = set()
for path in uss:
    diff = subprocess.run(['git', 'diff', *rng, '-U0', '--', path], capture_output=True, text=True, encoding='utf-8').stdout
    full = subprocess.run(['git', 'show', (commit or '') + ':' + path], capture_output=True, text=True, encoding='utf-8').stdout.split('\n')
    for m in re.finditer(r'^@@ -\d+(?:,\d+)? \+(\d+)(?:,(\d+))? @@', diff, re.M):
        start, count = int(m.group(1)), int(m.group(2) or 1)
        for n in range(max(start - 1, 0), min(start - 1 + max(count, 1), len(full))):
            # 変えた行を含む規則の頭（上へ遡って最初の「{」の行）
            k = n
            while k >= 0 and '{' not in full[k]:
                k -= 1
            if k >= 0:
                for s in re.findall(r'\.[A-Za-z0-9_-]+', full[k].split('{')[0]):
                    selectors.add(s)
editor = os.path.join(root, 'unity', 'CarrierMock', 'Assets', 'Editor')
hits = []
for dirpath, _, files in os.walk(editor):
    for f in files:
        if not f.endswith('.cs'):
            continue
        p = os.path.join(dirpath, f)
        for i, line in enumerate(open(p, encoding='utf-8', errors='replace'), 1):
            for s in selectors:
                if re.search(re.escape('"' + s) + r'["\s:]', line) or re.search(re.escape('"' + s[1:]) + r'"', line):
                    hits.append(f'{os.path.relpath(p, root)}:{i}: {s}')
if hits:
    print('変えた USS の規則を Editor の検査が見ている。検査が新しい形でも通るかを見て、検査も直すなら同じコミットに入れる。見て直す要が無ければ USS_REFS_OK=1 を付けてコミットし直す:')
    print('\n'.join(sorted(set(hits))[:20]))
    sys.exit(1)
