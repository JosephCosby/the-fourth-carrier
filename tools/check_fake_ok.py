"""Editor の検査（Assets/Editor/*.cs）に、判定をせず固定の "OK ..." を書き足す行が入るのを止める。

Terra が壊れた版の検査を作らずに「OK 壊れた版 … を検出」と固定で書いた（RingiSpeechCheck・2026-11-11・振り返り 4）。
コミットで足した行だけを見る。結果の字が条件で決まる行（? : を含む）と、意図して固定にする行（行末に // ok-literal: <理由>）は通す。
"""
import re
import subprocess
import sys

ADD_OK = re.compile(r'\.Add\(\s*\$?"OK[ 　]')
# 引数に差分のファイルを渡すと、それを読む（赤になることの確かめ用）
diff = open(sys.argv[1], encoding="utf-8").read() if len(sys.argv) > 1 else subprocess.run(
    ["git", "diff", "--cached", "-U0", "--", "unity/CarrierMock/Assets/Editor/*.cs"],
    capture_output=True, text=True, encoding="utf-8", errors="replace",
).stdout
path, bad = None, []
for line in diff.splitlines():
    if line.startswith("+++ "):
        path = line[6:] if line.startswith("+++ b/") else line[4:]
    elif line.startswith("+") and not line.startswith("+++"):
        body = line[1:]
        if ADD_OK.search(body) and "?" not in body and "ok-literal:" not in body:
            bad.append(f"{path}: {body.strip()}")
if bad:
    print("固定の OK を検査の結果に足している（判定で OK/NG を決めるか、意図なら行末に // ok-literal: <理由>）:")
    print("\n".join(bad))
    sys.exit(1)
