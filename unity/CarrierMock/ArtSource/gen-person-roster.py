# 課員の表（MemberRoster.g.cs）と絵の行（PersonArt.g.uss）を people.json から作る。出力は手で直さない。
# 使い方: python -I unity/CarrierMock/ArtSource/gen-person-roster.py
import json
import os
import sys

sys.stdout.reconfigure(encoding="utf-8")

HERE = os.path.dirname(os.path.abspath(__file__))
PROJECT = os.path.normpath(os.path.join(HERE, ".."))
TEXTURES = os.path.join(PROJECT, "Assets", "Art", "Textures")
COMMON = os.path.join(PROJECT, "Assets", "UI", "Common")
CS_OUT = os.path.join(COMMON, "MemberRoster.g.cs")
USS_OUT = os.path.join(COMMON, "Resources", "Common", "PersonArt.g.uss")
HEADER = "生成: ArtSource/gen-person-roster.py（手で直さない）"
CS_HEADER = HEADER + "。氏名・入社年度は席から生成する（PersonRoster.cs）ので空"
TEXTURE_URL = "project://database/Assets/Art/Textures/"

DEPT_NAME = {
    "planning": "営業企画部",
    "sales": "営業部",
    "network": "ネットワーク部",
    "support": "顧客対応部",
    "finance": "財務部",
    "general": "人事総務部",
    "legal": "経営企画法務室",
    "secretary": "秘書室",
}


def cs(text):
    return json.dumps(text, ensure_ascii=False)


def main():
    with open(os.path.join(HERE, "people.json"), encoding="utf-8") as f:
        data = json.load(f)
    members = data["members"]
    named = data["named"]
    textures = set(os.listdir(TEXTURES))

    person_lines = []
    groups = {}
    for m in members:
        if m["dept"] not in DEPT_NAME:
            raise SystemExit(f"部署の鍵が無い: {m['key']} {m['dept']}")
        if len(m["abilities"]) != 5:
            raise SystemExit(f"能力が 5 本でない: {m['key']}")
        role = m["role"] if m["section"] is None else f"{m['section']} {m['role']}"
        abilities = ", ".join(str(v) for v in m["abilities"])
        person_lines.append(
            f"        new Person({cs(m['key'])}, string.Empty, {cs(DEPT_NAME[m['dept']])}, "
            f"{cs(role)}, string.Empty, Ability({abilities}), null, null),"
        )
        groups.setdefault((m["dept"], m["section"]), []).append(m["key"])

    band = {"young": (22, 34), "mid": (38, 52), "senior": (56, 64)}
    art_lines = [
        f"        ({cs(m['key'])}, {'true' if m['sex'] == 'f' else 'false'}, {band[m['age']][0]}, {band[m['age']][1]}),"
        for m in members
    ]

    group_lines = []
    for (dept, section), keys in groups.items():
        sec = "null" if section is None else cs(section)
        key_list = ", ".join(cs(k) for k in keys)
        group_lines.append(f"        {{ ({cs(dept)}, {sec}), new[] {{ {key_list} }} }},")

    voice_keys = {}
    for m in members:
        if not m["voice"]:
            continue
        if m["voice"] in voice_keys:
            raise SystemExit(f"声の番号が重なっている: {m['voice']}")
        voice_keys[m["voice"]] = m["key"]
    voice_lines = [f"        {{ {cs(v)}, {cs(k)} }}," for v, k in sorted(voice_keys.items())]

    art_keys = [m["key"] for m in members] + [n["key"] for n in named]
    sketch = [k for k in art_keys if f"person-sketch-{k}.png" in textures]
    face = [k for k in art_keys if f"person-face-{k}.png" in textures]

    cs_text = "\n".join(
        [
            f"// {CS_HEADER}",
            "using System.Collections.Generic;",
            "",
            "public static partial class PersonRoster",
            "{",
            "    private static readonly Person[] Members =",
            "    {",
            *person_lines,
            "    };",
            "",
            "    // 絵に合わせる席の性別・年齢の帯（ArtSource/people.json の sex・age。帯は scratch/dec097/immersion/people-sketch/gpt_assign.py の BAND の中心 27・47・62 の前後）",
            "    private static readonly (string Key, bool Female, int AgeLow, int AgeHigh)[] MemberArt =",
            "    {",
            *art_lines,
            "    };",
            "",
            "    private static readonly Dictionary<(string Dept, string Section), string[]> MemberKeys =",
            "        new Dictionary<(string Dept, string Section), string[]>",
            "    {",
            *group_lines,
            "    };",
            "",
            "    private static readonly HashSet<string> ArtSketchKeys = new HashSet<string>",
            "    {",
            *(f"        {cs(k)}," for k in sketch),
            "    };",
            "",
            "    private static readonly HashSet<string> ArtFaceKeys = new HashSet<string>",
            "    {",
            *(f"        {cs(k)}," for k in face),
            "    };",
            "",
            "    private static readonly Dictionary<string, string> VoiceKeys =",
            "        new Dictionary<string, string>",
            "    {",
            *voice_lines,
            "    };",
            "",
            "    public static string KeyOfVoice(string voiceId)",
            "    {",
            "        return VoiceKeys.TryGetValue(voiceId, out var key) ? key : null;",
            "    }",
            "",
            "    public static string[] MembersOf(string dept, string section)",
            "    {",
            "        return MemberKeys.TryGetValue((dept, section), out var keys) ? keys : null;",
            "    }",
            "}",
            f"// 課員 {len(members)} 人",
            "",
        ]
    )

    uss = [f"/* {HEADER} */"]
    for k in sketch:
        uss.append(f'.hi__sketch--{k} {{ background-image: url("{TEXTURE_URL}person-sketch-{k}.png"); }}')
    for k in face:
        uss.append(f'.hi__face--{k} {{ background-image: url("{TEXTURE_URL}person-face-{k}.png"); }}')

    with open(CS_OUT, "w", encoding="utf-8", newline="\n") as f:
        f.write(cs_text)
    with open(USS_OUT, "w", encoding="utf-8", newline="\n") as f:
        f.write("\n".join(uss) + "\n")

    print(f"課員 {len(members)} 人・名前のある人 {len(named)} 人・ラフ画 {len(sketch)} 枚・顔 {len(face)} 枚")
    print(f"書き出し: {CS_OUT}")
    print(f"書き出し: {USS_OUT}")


if __name__ == "__main__":
    main()
