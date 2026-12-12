"""画面のコードにゲームの中身（自社の名前など、遊ぶ人が変えられる値）を直書きしていないかを、コミットする .cs で調べる。

持ち主（AppHeader.CompanyName など）から読む決まり（AGENTS.md「守ること」）。直書きを見つけたら止める。
許すのは持ち主の既定値と、既定の名で固定の物語（オープニング・序章）だけ。
"""
import pathlib
import re
import subprocess
import sys

ROOT = pathlib.Path(__file__).resolve().parent.parent
# 直書きしてはいけない値 → 読む先
VALUES = {"あけぼの通信": "AppHeader.CompanyName"}
# 既定値の持ち主と、既定の名で固定の物語
ALLOWED = {
    "unity/CarrierMock/Assets/UI/Common/AppHeader.cs",
    "unity/CarrierMock/Assets/UI/Opening/OpeningView.cs",
    "unity/CarrierMock/Assets/UI/Prologue/PrologueNewspaperSource.cs",
}
STRING = re.compile(r'(?s)(?:\$?@"(?:[^"]|"")*"|\$?"(?:\\.|[^"\\])*")')


def main():
    staged = subprocess.run(["git", "diff", "--cached", "--name-only", "--diff-filter=ACM"], cwd=ROOT,
                            capture_output=True, text=True, encoding="utf-8").stdout.split()
    bad = []
    for name in staged:
        if not name.endswith(".cs") or not name.startswith(("unity/CarrierMock/Assets/", "src/")) or name in ALLOWED:
            continue
        source = subprocess.run(["git", "show", ":" + name], cwd=ROOT, capture_output=True, text=True, encoding="utf-8").stdout
        for number, line in enumerate(source.splitlines(), 1):
            if line.lstrip().startswith("//"):
                continue
            for literal in STRING.findall(line):
                for value, owner in VALUES.items():
                    if value in literal:
                        bad.append(f"{name}:{number}: 「{value}」を直書きしている。{owner} から読む")
    if bad:
        print("\n".join(bad))
        return 1
    print("hardcode OK")
    return 0


if __name__ == "__main__":
    sys.exit(main())
