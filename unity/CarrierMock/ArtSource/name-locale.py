"""人の名前を言語ごとのよくある名前に置き換える表を作る（20261201-3d60edea の答え 2・20261201-d623f9db）。
使い方: python ArtSource/name-locale.py <Faker を置いたフォルダ>（pip install --target <フォルダ> faker）

言語ごとの名前の一覧は Faker（MIT・https://github.com/joke2k/faker）の faker/providers/person/<locale> から取る（重みつきの表は多い順、ほかは並びのまま）。
日本語の名の部品（Core の名前の表 NameTables.Data.g.cs と PersonRoster.cs の固定の人）を、多い順どうしで決まった対応に写す。
名の男女は Core の表の列（前 5 列が男・後 5 列が女）で決め、表に無い固定の人の名は FIXED_SEX で決める。
姓が男女で変わる言語（ru・uk・cs・pl）は男の形を一覧から取り、女の形を語尾の決まりで作る。
出力は Assets/UI/Common/Resources/Common/name-locale.txt（「言語<TAB>s<TAB>日本語の姓<TAB>男の形<TAB>女の形」「言語<TAB>g<TAB>日本語の名<TAB>名<TAB>m|f」）。
"""
import importlib
import pathlib
import re
import sys

sys.path.insert(0, sys.argv[1])
ROOT = pathlib.Path(__file__).resolve().parent.parent
CORE = ROOT.parent.parent / "src" / "Carrier.Core" / "People" / "NameTables.Data.g.cs"
UI = ROOT / "Assets" / "UI" / "Common"
OUT = UI / "Resources" / "Common" / "name-locale.txt"
FULL_NAME = re.compile(r'new Person\("[a-z0-9-]+", (?:L\.T\()?"([々一-鿿]{1,4}) ([々一-鿿ぁ-ゖ]{1,4})"')
# 表に無い固定の人の名の男女（人物設定 docs/showcase/characters.md・朝倉は既婚の男性）
FIXED_SEX = {"透": "m", "修": "m", "圭": "m", "茜": "f"}
LOCALES = {
    "en": "en_US", "de": "de_DE", "fr": "fr_FR", "es": "es_ES", "pt-BR": "pt_BR", "it": "it_IT", "nl": "nl_NL", "pl": "pl_PL",
    "cs": "cs_CZ", "hu": "hu_HU", "ro": "ro_RO", "sv": "sv_SE", "da": "da_DK", "nb": "no_NO", "fi": "fi_FI", "ru": "ru_RU",
    "uk": "uk_UA", "tr": "tr_TR", "ko": "ko_KR", "zh-TW": "zh_TW", "vi": "vi_VN", "id": "id_ID",
}

core = CORE.read_text(encoding="utf-8")
surnames = re.findall(r'"([^"]+)"', re.search(r"SurnameText = \{(.*?)\};", core, re.S).group(1))
given_block = re.search(r"GivenText =\s*\{(.*?)\n\s*\};", core, re.S).group(1)
columns = [re.findall(r'"([^"]+)"', col) for col in re.findall(r"new\[\] \{(.*?)\}", given_block, re.S)]
given_sex = {}
for i, col in enumerate(columns):
    for name in col:
        given_sex.setdefault(name, "m" if i < 5 else "f")
for surname, given in FULL_NAME.findall((UI / "PersonRoster.cs").read_text(encoding="utf-8")):
    if surname not in surnames:
        surnames.append(surname)
    if given not in given_sex:
        given_sex[given] = FIXED_SEX.get(given)
missing = [g for g, s in given_sex.items() if s is None]
if missing:
    sys.exit("男女の分からない名: " + " ".join(missing))


def ordered(values):
    if isinstance(values, dict):
        return [k for k, _ in sorted(values.items(), key=lambda kv: -kv[1])]
    seen, out = set(), []
    for v in values:
        if v not in seen:
            seen.add(v)
            out.append(v)
    return out


def female_surname(code, male):
    if code in ("ru", "uk"):
        for a, b in (("ский", "ская"), ("цкий", "цкая"), ("ський", "ська"), ("цький", "цька"), ("ой", "ая"), ("ов", "ова"), ("ев", "ева"), ("ёв", "ёва"), ("ин", "ина"), ("ын", "ына")):
            if male.endswith(a):
                return male[: -len(a)] + b
        return male
    if code == "pl":
        for a, b in (("ski", "ska"), ("cki", "cka"), ("dzki", "dzka")):
            if male.endswith(a):
                return male[: -len(a)] + b
        return male
    if code == "cs":
        if male.endswith("ý"):
            return male[:-1] + "á"
        if male.endswith("a"):
            return male[:-1] + "ová"
        if male.endswith("ek"):
            return male[:-2] + "ková"
        return male + "ová"
    return male


# 固定の 4 人（物語の顔）は言語ごとにその国でよくある名前を決めて当てる（姓・名の順。女の姓は female_surname で作る）。
# 朝倉 透＝社長の男性 36 歳・榎本 茜＝女性 34 歳・水野 圭＝財務の男性 41 歳・久世 修＝年長の議長の男性（docs/showcase/characters.md）
FIXED = {
    "en": ("Carter", "Daniel", "Hayes", "Emily", "Ellison", "Mark", "Kane", "Richard"),
    "de": ("Becker", "Thomas", "Hoffmann", "Julia", "Wagner", "Stefan", "Richter", "Klaus"),
    "fr": ("Martin", "Nicolas", "Bernard", "Camille", "Dubois", "Laurent", "Lefèvre", "Michel"),
    "es": ("García", "Javier", "Martínez", "Lucía", "Romero", "Carlos", "Navarro", "Antonio"),
    "pt-BR": ("Souza", "Rafael", "Oliveira", "Ana", "Costa", "Marcelo", "Almeida", "Roberto"),
    "it": ("Rossi", "Marco", "Bianchi", "Giulia", "Ricci", "Andrea", "Conti", "Giorgio"),
    "nl": ("de Vries", "Daan", "Jansen", "Sanne", "Bakker", "Mark", "Visser", "Hans"),
    "pl": ("Kowalski", "Piotr", "Nowak", "Anna", "Wiśniewski", "Marek", "Zieliński", "Andrzej"),
    "cs": ("Novák", "Tomáš", "Svoboda", "Lucie", "Dvořák", "Martin", "Černý", "Jiří"),
    "hu": ("Nagy", "Gábor", "Kovács", "Eszter", "Tóth", "Péter", "Szabó", "László"),
    "ro": ("Popescu", "Andrei", "Ionescu", "Ioana", "Dumitrescu", "Mihai", "Stan", "Gheorghe"),
    "sv": ("Andersson", "Erik", "Johansson", "Emma", "Lindberg", "Johan", "Nilsson", "Lars"),
    "da": ("Jensen", "Mads", "Nielsen", "Sofie", "Hansen", "Henrik", "Pedersen", "Jens"),
    "nb": ("Johansen", "Martin", "Olsen", "Ingrid", "Larsen", "Lars", "Berg", "Knut"),
    "fi": ("Virtanen", "Mikko", "Korhonen", "Laura", "Mäkinen", "Juha", "Nieminen", "Kari"),
    "ru": ("Смирнов", "Алексей", "Кузнецов", "Анна", "Попов", "Дмитрий", "Волков", "Сергей"),
    "uk": ("Коваленко", "Андрій", "Шевченко", "Олена", "Бондаренко", "Олег", "Мельник", "Віктор"),
    "tr": ("Yılmaz", "Emre", "Kaya", "Elif", "Demir", "Murat", "Şahin", "Mehmet"),
    "ko": ("이", "준호", "박", "지현", "최", "성민", "정", "영수"),
    "zh-TW": ("陳", "志明", "林", "雅婷", "王", "建宏", "張", "文雄"),
    "vi": ("Nguyễn", "Minh Tuấn", "Trần", "Thu Hà", "Lê", "Quang Huy", "Phạm", "Văn Hùng"),
    "id": ("Santoso", "Budi", "Rahmawati", "Siti", "Wijaya", "Agus", "Gunawan", "Hendra"),
}
FIXED_JA = ("朝倉", "透", "榎本", "茜", "水野", "圭", "久世", "修")


def stable(text):
    # 起動ごとに変わらない数（Python の hash は起動ごとに変わる）
    value = 0
    for ch in text:
        value = (value * 131 + ord(ch)) % 2_147_483_647
    return value


def assign(sources, targets, weighted, taken):
    # 重みのある一覧は多い順どうしで写す。並びが字の順の一覧は、頭文字が偏らないよう決まった数で散らす。固定の 4 人の名は使わない
    pool = [t for t in targets if t not in taken] or targets
    if weighted:
        return {s: pool[i % len(pool)] for i, s in enumerate(sources)}
    return {s: pool[stable(s) % len(pool)] for s in sources}


rows = []
male_given = [g for g, s in given_sex.items() if s == "m"]
female_given = [g for g, s in given_sex.items() if s == "f"]
for code, locale in LOCALES.items():
    p = importlib.import_module(f"faker.providers.person.{locale}").Provider
    if code == "pl":
        last_source = p.male_last_names
    elif hasattr(p, "last_names_male") and code in ("ru", "uk", "cs"):
        last_source = p.last_names_male
    else:
        last_source = p.last_names
    fixed = dict(zip(FIXED_JA, FIXED[code]))
    taken = set(FIXED[code])
    surname_map = assign(surnames, ordered(last_source), isinstance(last_source, dict), taken)
    surname_map.update({ja: fixed[ja] for ja in FIXED_JA[0::2]})
    for ja, local in surname_map.items():
        rows.append(f"{code}\ts\t{ja}\t{local}\t{female_surname(code, local)}")
    for sex, names, source in (("m", male_given, p.first_names_male), ("f", female_given, p.first_names_female)):
        given_map = assign(names, ordered(source), isinstance(source, dict), taken | set(surname_map.values()))
        given_map.update({ja: fixed[ja] for ja in FIXED_JA[1::2] if given_sex[ja] == sex})
        for ja, local in given_map.items():
            rows.append(f"{code}\tg\t{ja}\t{local}\t{sex}")
OUT.write_text("\n".join(rows) + "\n", encoding="utf-8")
sys.stdout.reconfigure(encoding="utf-8")
print(f"surnames {len(surnames)} given m {len(male_given)} f {len(female_given)} rows {len(rows)}")
for code in ("en", "de", "ko", "zh-TW", "ru", "hu"):
    pick = {r.split("\t")[2]: r.split("\t")[3:] for r in rows if r.startswith(code + "\t")}
    print(code, [(k, pick.get(k)) for k in ("朝倉", "透", "榎本", "茜", "水野", "圭", "久世", "修")])
