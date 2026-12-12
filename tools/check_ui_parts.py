"""Common 以外の USS に、角丸の値と色の直書きが何件あるかを数えて出す（共通部品への置き換えの進み具合）。
- 角丸: border-radius と border-*-radius の宣言で、値が var(...) でない物。
- 色: #rgb・#rrggbb・rgb()・rgba() の直書き（var(--...) 経由は数えない）。--変数の定義行（:root の色表）は数えない。
値の正本は docs/ui/tokens.md。共通部品は unity/CarrierMock/Assets/UI/Common/Parts.cs と Resources/Common/Parts.uss。
使い方: python tools/check_ui_parts.py [--files]   終了コードは常に 0（今は件数を見るだけ・置き換えが済んだら 0 件を要求する）
"""
import os
import re
import sys
from collections import Counter

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
UI = os.path.join(ROOT, "unity", "CarrierMock", "Assets", "UI")
COMMON = os.path.join(UI, "Common")
COMMENT = re.compile(r"/\*.*?\*/", re.S)
RADIUS = re.compile(r"(?<![\w-])(border(?:-(?:top|bottom)-(?:left|right))?-radius)\s*:\s*([^;}]+)")
COLOR = re.compile(r"#[0-9a-fA-F]{3,8}\b|\brgba?\s*\(")
VAR_DEF = re.compile(r"^\s*--[\w-]+\s*:")


def uss_files():
    for base, _, files in os.walk(UI):
        if os.path.abspath(base).startswith(os.path.abspath(COMMON)):
            continue
        for name in files:
            if name.endswith(".uss"):
                yield os.path.join(base, name)


def main():
    sys.stdout.reconfigure(encoding="utf-8")
    show_files = "--files" in sys.argv
    radii = Counter()
    per_file = {}
    colors = 0
    files = 0
    for path in sorted(uss_files()):
        files += 1
        with open(path, encoding="utf-8") as f:
            text = COMMENT.sub("", f.read())
        r = c = 0
        for m in RADIUS.finditer(text):
            value = m.group(2).strip()
            if "var(" in value:
                continue
            radii[value] += 1
            r += 1
        for line in text.splitlines():
            if VAR_DEF.match(line):
                continue
            c += len(COLOR.findall(line))
        colors += c
        per_file[os.path.relpath(path, ROOT).replace(os.sep, "/")] = (r, c)
    total_radius = sum(radii.values())
    print("USS（Common 以外）: %d ファイル" % files)
    print("角丸の直書き: %d 件・値は %d 種類" % (total_radius, len(radii)))
    for value, n in radii.most_common():
        print("  %s: %d" % (value, n))
    print("色の直書き: %d 件" % colors)
    if show_files:
        for path, (r, c) in sorted(per_file.items(), key=lambda kv: -(kv[1][0] + kv[1][1])):
            if r or c:
                print("  %s 角丸 %d・色 %d" % (path, r, c))
    return 0


if __name__ == "__main__":
    sys.exit(main())
