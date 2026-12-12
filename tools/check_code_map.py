"""docs/code-map.md が実際のフォルダと食い違っていないかを見る（pre-commit から呼ぶ）。

- .cs を直に含むフォルダは、code-map.md の表に 1 行ずつ載っていること。
- 表の第 1 列のパスは、実在すること（消した・改名したフォルダやファイルが残っていない）。
使い方: python tools/check_code_map.py   終了コード 0=一致・1=食い違い
"""
import os
import re
import sys

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
MAP = os.path.join(ROOT, "docs", "code-map.md")
SOURCE_ROOTS = ["src/Carrier.Core", "unity/CarrierMock/Assets/UI", "unity/CarrierMock/Assets/Editor", "unity/CarrierMock/Assets/Audit"]
SKIP = {"bin", "obj", "Library", "Temp", "node_modules"}
ROW = re.compile(r"^\|\s*`([^`]+)`\s*\|")


def listed_paths():
    rows = []
    with open(MAP, encoding="utf-8") as f:
        for line in f:
            m = ROW.match(line)
            if m:
                rows.append(m.group(1))
    return rows


def folders_with_cs():
    found = []
    for src in SOURCE_ROOTS:
        for dirpath, dirnames, filenames in os.walk(os.path.join(ROOT, src)):
            dirnames[:] = [d for d in dirnames if d not in SKIP]
            if any(n.endswith(".cs") for n in filenames):
                found.append(os.path.relpath(dirpath, ROOT).replace(os.sep, "/") + "/")
    return found


def main():
    if not os.path.exists(MAP):
        print("docs/code-map.md がありません")
        return 1
    rows = listed_paths()
    listed = set(rows)
    missing = [d for d in folders_with_cs() if d not in listed]
    dead = [p for p in rows if not os.path.exists(os.path.join(ROOT, p))]
    for d in missing:
        print("code-map.md に無いフォルダ: " + d)
    for p in dead:
        print("code-map.md にあるが実在しないパス: " + p)
    if missing or dead:
        print("docs/code-map.md を直してからコミットしてください（フォルダを足したら 1 行・消したら行も消す）")
        return 1
    print("code-map OK（フォルダ %d・行 %d）" % (len(folders_with_cs()), len(rows)))
    return 0


if __name__ == "__main__":
    sys.exit(main())
