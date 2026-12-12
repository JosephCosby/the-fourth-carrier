"""人の名前の部品（姓・名）のローマ字の表を作る。使い方: <Sudachi を入れた python> ArtSource/name-romaji.py

読みは SudachiPy＋SudachiDict（Apache-2.0）で引き、ヘボン式（長音は書かない: サトウ→Sato・トオル→Toru）にする。
出力は Assets/UI/Common/Resources/Common/name-romaji.txt（「漢字<TAB>ローマ字」）。他言語の画面で PersonNames が名前をこの表で読む（20261201-d623f9db）。
名前の部品は Core の名前の表（NameTables.Data.g.cs）と、PersonRoster.cs の固定の人の名前から集める。
"""
import pathlib
import re
import sys

from sudachipy import dictionary

ROOT = pathlib.Path(__file__).resolve().parent.parent
CORE = ROOT.parent.parent / "src" / "Carrier.Core" / "People" / "NameTables.Data.g.cs"
UI = ROOT / "Assets" / "UI" / "Common"
OUT = UI / "Resources" / "Common" / "name-romaji.txt"
KANJI_NAME = re.compile(r'"([々一-鿿ぁ-ゖァ-ヺ]{1,4})"')
# 固定の人（new Person("asakura", "朝倉 透", …）の第 2 引数だけ。部署と役職の「商品課 主任」などを拾わない
FULL_NAME = re.compile(r'new Person\("[a-z0-9-]+", (?:L\.T\()?"([々一-鿿]{1,4}) ([々一-鿿ぁ-ゖ]{1,4})"')

parts = set(KANJI_NAME.findall(CORE.read_text(encoding="utf-8")))
for path in (UI / "PersonRoster.cs",):
    for surname, given in FULL_NAME.findall(path.read_text(encoding="utf-8")):
        parts.update((surname, given))

KANA = {
    "キャ": "kya", "キュ": "kyu", "キョ": "kyo", "シャ": "sha", "シュ": "shu", "ショ": "sho", "チャ": "cha", "チュ": "chu", "チョ": "cho",
    "ニャ": "nya", "ニュ": "nyu", "ニョ": "nyo", "ヒャ": "hya", "ヒュ": "hyu", "ヒョ": "hyo", "ミャ": "mya", "ミュ": "myu", "ミョ": "myo",
    "リャ": "rya", "リュ": "ryu", "リョ": "ryo", "ギャ": "gya", "ギュ": "gyu", "ギョ": "gyo", "ジャ": "ja", "ジュ": "ju", "ジョ": "jo",
    "ビャ": "bya", "ビュ": "byu", "ビョ": "byo", "ピャ": "pya", "ピュ": "pyu", "ピョ": "pyo",
}
SINGLE = dict(zip(
    "アイウエオカキクケコサシスセソタチツテトナニヌネノハヒフヘホマミムメモヤユヨラリルレロワヲガギグゲゴザジズゼゾダヂヅデドバビブベボパピプペポ",
    "a i u e o ka ki ku ke ko sa shi su se so ta chi tsu te to na ni nu ne no ha hi fu he ho ma mi mu me mo ya yu yo ra ri ru re ro wa o "
    "ga gi gu ge go za ji zu ze zo da ji zu de do ba bi bu be bo pa pi pu pe po".split()))


def hepburn(kana):
    out, i = [], 0
    while i < len(kana):
        two = kana[i:i + 2]
        if two in KANA: out.append(KANA[two]); i += 2; continue
        c = kana[i]
        if c == "ッ" and i + 1 < len(kana):
            nxt = KANA.get(kana[i + 1:i + 3]) or SINGLE.get(kana[i + 1], "")
            out.append("t" if nxt.startswith("ch") else nxt[:1]); i += 1; continue
        if c == "ン":
            nxt = SINGLE.get(kana[i + 1], "") if i + 1 < len(kana) else ""
            out.append("m" if nxt[:1] in ("b", "m", "p") else "n"); i += 1; continue
        if c == "ー": i += 1; continue
        out.append(SINGLE.get(c, "")); i += 1
    text = "".join(out)
    # 長音は書かない（ou・oo→o・uu→u）。名前の切れ目の「おう」の区別までは追わない
    text = re.sub("ou|oo", "o", text)
    text = re.sub("uu", "u", text)
    return text[:1].upper() + text[1:]


tokenizer = dictionary.Dictionary().create()
rows, unknown = [], []
# 辞書に無い字（人名の読みを手で足す）
OVERRIDE = {"凜": "Rin"}
for part in sorted(parts):
    if part in OVERRIDE: rows.append(f"{part}\t{OVERRIDE[part]}"); continue
    morphemes = tokenizer.tokenize(part)
    reading = "".join(m.reading_form() for m in morphemes)
    if not reading or not re.fullmatch(r"[ァ-ー]+", reading):
        unknown.append(part); continue
    rows.append(f"{part}\t{hepburn(reading)}")
OUT.write_text("\n".join(rows) + "\n", encoding="utf-8")
sys.stdout.reconfigure(encoding="utf-8")
print(f"parts {len(parts)} rows {len(rows)} unknown {len(unknown)}: {' '.join(unknown[:30])}")
