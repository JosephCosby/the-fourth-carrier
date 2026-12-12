"""Assets/Fonts の書体を、画面に出る字だけに絞って作り直す。使い方: python ArtSource/subset-fonts.py

元の書体は ArtSource/fonts/ に置き、ビルドの前に毎回ここから作る（後から足した字も拾うため）。
元の 4 本は合わせて約 21MB で、書体は圧縮済みの形式なので WebGL の gzip でも縮まず、
1Mbps の回線では読み込みに 3 分以上かかった（ビルド 58・2026-10-13）。
"""
import pathlib
import re
import sys
import unicodedata

from fontTools import subset
from fontTools.ttLib import TTFont

ROOT = pathlib.Path(__file__).resolve().parent.parent
SRC = ROOT / "ArtSource" / "fonts"
DST = ROOT / "Assets" / "Fonts"
# 表示する文字列は Assets/UI の C#・USS・UXML と、Core（人の名前の表・経歴など、シードから作る字）にある。
# C# は文字列リテラルだけを集めて、コメントやエディタ用の説明文を書体へ混ぜない。
UI = ROOT / "Assets" / "UI"
# シードの名前は Core の名前の表から引くので、UI だけを拾うと表にしか無い字が化けた（ur56 の開始の確認で秘書が「□本 □」）
CORE = ROOT.parent.parent / "src" / "Carrier.Core"
STRING = re.compile(r'(?s)(?:\$?@"(?:[^"]|"")*"|\$?"(?:\\.|[^"\\])*")')


def displayed_chars(paths):
    result = set()
    for path in paths:
        source = path.read_text(encoding="utf-8", errors="ignore")
        if path.suffix == ".cs":
            for literal in STRING.findall(source):
                if literal.startswith(("@\"", "$@\"", "@$\"")):
                    literal = literal[literal.index('"') + 1:-1].replace('""', '"')
                else:
                    literal = literal[literal.index('"') + 1:-1]
                    literal = re.sub(r"\\u([0-9A-Fa-f]{4})", lambda match: chr(int(match.group(1), 16)), literal)
                result.update(literal)
        else:
            result.update(source)
    return result


ui_paths = [path for pattern in ("*.cs", "*.uss", "*.uxml") for path in UI.rglob(pattern)]
core_chars = displayed_chars(CORE.rglob("*.cs"))
all_chars = displayed_chars(ui_paths) | core_chars


def serif_modules(asset_name):
    modules = set()
    for path in UI.rglob("*.uss"):
        source = path.read_text(encoding="utf-8", errors="ignore")
        if asset_name in source or 'font-family: "Noto Serif JP"' in source:
            modules.add(path.relative_to(UI).parts[0])
    # Common の案内（Tutorial.cs）と言葉の置き換え（Terms.cs）は明朝の画面の中にも出る。新聞だけを明朝にした 292 で「開」「判断待ち」などがゴシックに化けた
    if modules:
        modules.add("Common")
    return modules


def module_chars(modules):
    # 人の名前は新聞など明朝の画面にも出る
    return displayed_chars(path for module in modules for pattern in ("*.cs", "*.uss", "*.uxml")
                           for path in (UI / module).rglob(pattern)) | (core_chars if modules else set())


# 画面の字の多言語の表（Localization/ui.csv・20261201-d623f9db）。日本語の列は日本語の書体へ、ほかの列は言語の書体へ入れる
import csv as _csv
L10N_COLUMNS = {}
with open(ROOT / "Localization" / "ui.csv", encoding="utf-8", newline="") as _f:
    for _row in _csv.DictReader(_f):
        for _code, _value in _row.items():
            if _code not in ("key", "context") and _value:
                L10N_COLUMNS.setdefault(_code, set()).update(_value)
# 言語ごとの人の名前（ArtSource/name-locale.py の表・「言語<TAB>種<TAB>日本語<TAB>名…」）の字も、その言語の列に足す
# （name-locale.txt は公開リポジトリには含めない。無ければ飛ばす・ASSETS.md）
_names = UI / "Common" / "Resources" / "Common" / "name-locale.txt"
if _names.exists():
    with open(_names, encoding="utf-8") as _f:
        for _line in _f:
            _cells = _line.rstrip("\n").split("\t")
            if len(_cells) >= 5:
                L10N_COLUMNS.setdefault(_cells[0], set()).update("".join(_cells[3:5]))
l10n_ja = L10N_COLUMNS.get("ja", set())
l10n_other = set().union(*(v for k, v in L10N_COLUMNS.items() if k not in ("ja", "ko", "zh-TW")))

# 明朝は指定している画面モジュールだけから集める。各モジュールの全表示文字列を残すため、
# クラスの付け替え・親からの継承・条件分岐で出る字も漏らさない。
font_chars = {
    "NotoSansJP-Regular.otf": all_chars | l10n_ja,
    "NotoSansJP-Bold.otf": all_chars | l10n_ja,
    "NotoSerifJP-Regular.otf": module_chars(serif_modules("NotoSerifJP-Regular.asset")) | l10n_ja,
    "NotoSerifJP-Bold.otf": module_chars(serif_modules("NotoSerifJP-Bold.asset")) | l10n_ja,
}
# 日本語の書体に無い字（ラテン拡張・キリル・ベトナム・ハングル・繁体字）を受ける代わりの書体（MockBuilder が日本語の書体の代わりの列に並べる）。
# 社名の入力の字（NAME_CHARS）は日本語の書体が持つので入れない
fallback_chars = {
    "NotoSans-Regular.ttf": all_chars | l10n_other,
    "NotoSans-Bold.ttf": all_chars | l10n_other,
    "NotoSansKR-Regular.otf": all_chars | L10N_COLUMNS.get("ko", set()),
    "NotoSansKR-Bold.otf": all_chars | L10N_COLUMNS.get("ko", set()),
    "NotoSansTC-Regular.otf": all_chars | L10N_COLUMNS.get("zh-TW", set()),
    "NotoSansTC-Bold.otf": all_chars | L10N_COLUMNS.get("zh-TW", set()),
}


def jis_level1_kanji():
    # JIS X 0208 の第 1 水準の漢字（Shift_JIS の 0x889F〜0x9872・2965 字）
    out = []
    for lead in range(0x88, 0x99):
        for trail in list(range(0x40, 0x7F)) + list(range(0x80, 0xFD)):
            code = lead << 8 | trail
            if 0x889F <= code <= 0x9872:
                try:
                    out.append(bytes([lead, trail]).decode("cp932"))
                except UnicodeDecodeError:
                    pass
    return out


# 社名の入力欄で受ける字（docs/ui/credits.md と同じく決めの正本はタスク 20261119-e767ea10 の k15）: ASCII・かな・全角英数・々・ー・第 1 水準の漢字。
# 入力欄（FoundingView）はこの表の字だけを受けるので、全部の書体に残し、表を Resources へ書き出す
NAME_CHARS = set(chr(c) for c in range(0x21, 0x7F) if chr(c) not in "<>") | set(chr(c) for c in range(0x3041, 0x3097)) | set(chr(c) for c in range(0x30A1, 0x30FB)) \
    | set(chr(c) for c in range(0xFF01, 0xFF5F)) | {"々", "ー", "・"} | set(jis_level1_kanji())
(UI / "Common" / "Resources" / "Common" / "company-name-chars.txt").write_text("".join(sorted(NAME_CHARS)), encoding="utf-8")
for key in font_chars:
    font_chars[key] = set(font_chars[key]) | NAME_CHARS
font_chars.update(fallback_chars)

def complete(chars):
    # 組み立てる数字や記号の取りこぼしに備え、ASCII・かな・全角英数・矢印や丸数字などの記号は丸ごと残す。
    chars = set(chars)
    for first, last in ((0x20, 0x7E), (0x2010, 0x2312), (0x2460, 0x27BF), (0x3000, 0x30FF), (0xFF01, 0xFF9F)):
        chars.update(chr(c) for c in range(first, last + 1))
    # str.isprintable() は全角の空白（U+3000）も捨て、画面で四角い箱になった（ビルド 59）。除くのは制御文字だけ。
    return "".join(sorted(c for c in chars if unicodedata.category(c)[0] != "C"))

options = subset.Options()
options.layout_features = ["*"]
options.name_IDs = ["*"]
options.notdef_outline = True
for src in sorted([*SRC.glob("*.otf"), *SRC.glob("*.ttf")]):
    # 字の表に無い書体（作業中に置かれた題字の候補など）は削らずに飛ばす。使うなら上の font_chars に足す
    if src.name not in font_chars:
        print(f"skip {src.name}: font_chars に無い")
        continue
    text = complete(font_chars[src.name])
    font = subset.load_font(str(src), options)
    subsetter = subset.Subsetter(options)
    subsetter.populate(text=text)
    subsetter.subset(font)
    out = DST / src.name
    subset.save_font(font, str(out), options)
    # 元の書体にある字が絞った後に 1 字でも欠けたら止める（欠けた字は画面で四角い箱になる）
    had = TTFont(str(src)).getBestCmap()
    kept = TTFont(str(out)).getBestCmap()
    lost = [f"U+{ord(c):04X}" for c in text if ord(c) in had and ord(c) not in kept]
    print(f"{src.name}: chars {len(text)}, {src.stat().st_size // 1024} KB -> {out.stat().st_size // 1024} KB, lost {len(lost)}")
    if lost:
        sys.exit(f"subset lost glyphs: {lost[:20]}")
# 元の書体にそもそも無い字は、絞る前から四角い箱になる（「▾」が箱になった・ビルド 62）。lost の検査では見えないので別に出す。
# コメントの字も混ざるので止めずに並べ、画面に出す字ならコードを直す
base = TTFont(str(SRC / "NotoSansJP-Regular.otf")).getBestCmap()
missing = sorted(c for c in all_chars if unicodedata.category(c)[0] not in "CZ" and ord(c) > 0x7E and ord(c) not in base)
print(f"missing in NotoSansJP {len(missing)}: {' '.join(f'{c}(U+{ord(c):04X})' for c in missing[:40])}")
