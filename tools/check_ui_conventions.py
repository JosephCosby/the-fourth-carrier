"""Check UI placement, literals, numeric formats and allowances (Python 3.10+)."""

import argparse
from collections import Counter, defaultdict, deque
from hashlib import sha256
from io import BytesIO
import json
import os
from pathlib import Path
import re
import subprocess
import sys


ASSETS = "unity/CarrierMock/Assets/"
PACKAGES = "unity/CarrierMock/Packages/"
UI = ASSETS + "UI/"
EDITOR = ASSETS + "Editor/"
PRESS_AUDIT = ASSETS + "Audit/PressAudit.cs"
CORE = "src/Carrier.Core/"
BASELINE = "tools/ui_conventions_allowlist.json"
# 許可の追加を確認する課題置き場（<root>/<todo|doing|done>/<ID>/task.json）。無ければ許可の追加は常に止める
TASKS_ROOT = os.environ.get("UI_ALLOW_TASKS_ROOT", "")
CONFIRM_ASSIGNEE = os.environ.get("UI_ALLOW_CONFIRM_ASSIGNEE", "human:maintainer")
CHECKER = "tools/check_ui_conventions.py"
TESTS = "tools/test_check_ui_conventions.py"
HOOK = "tools/git-hooks/pre-commit"
TOKENS = UI + "Common/Resources/Common/Tokens.uss"
PARTS = UI + "Common/Parts.cs"
# C# の色の許可を置けるのは 3D の描き先だけ（部屋の材質・環境光・RT に描く字・撮影の地）。画面の部品の色は Tokens.uss の役を UiRole で読む
SCENE_COLOR = (UI + "Room3D/", UI + "Board/BoardView.cs", UI + "Ending/IpoCeremonyMovie.cs", UI + "Common/ShotRunner.cs")
LEGACY_SNAPSHOT = "2024571e4e1ea351d1afba75f16c900194311133"
VERSION = 4
KINDS = {"uss-color", "uss-dimension", "cs-color", "cs-dimension", "numeric-format", "ascii-sign", "cs-button", "ui-location"}
USS_COMMENT = re.compile(r"/\*.*?\*/", re.S)
USS_DECL = re.compile(r"(?:^|(?<=[{;]))\s*([\w-]+)\s*:\s*([^{};]+)")
USS_STRING = re.compile(r"\"(?:\\.|[^\"\\])*\"|'(?:\\.|[^'\\])*'")
USS_VALUE_TOKEN = re.compile(rf"{USS_STRING.pattern}|[(),]|[^\s(),]+")
HEX_COLOR = r"\#(?:[\da-f]{8}|[\da-f]{6}|[\da-f]{4}|[\da-f]{3})(?![\w-])"
NAMED_COLORS = """
aliceblue antiquewhite aqua aquamarine azure beige bisque black blanchedalmond blue blueviolet
brown burlywood cadetblue chartreuse chocolate clear coral cornflowerblue cornsilk crimson cyan
darkblue darkcyan darkgoldenrod darkgray darkgreen darkgrey darkkhaki darkmagenta darkolivegreen
darkorange darkorchid darkred darksalmon darkseagreen darkslateblue darkslategray darkslategrey
darkturquoise darkviolet deeppink deepskyblue dimgray dimgrey dodgerblue firebrick floralwhite
forestgreen fuchsia gainsboro ghostwhite gold goldenrod gray green greenyellow grey honeydew hotpink
indianred indigo ivory khaki lavender lavenderblush lawngreen lemonchiffon lightblue lightcoral
lightcyan lightgoldenrodyellow lightgray lightgreen lightgrey lightpink lightsalmon lightseagreen
lightskyblue lightslategray lightslategrey lightsteelblue lightyellow lime limegreen linen magenta
maroon mediumaquamarine mediumblue mediumorchid mediumpurple mediumseagreen mediumslateblue
mediumspringgreen mediumturquoise mediumvioletred midnightblue mintcream mistyrose moccasin
navajowhite navy oldlace olive olivedrab orange orangered orchid palegoldenrod palegreen
paleturquoise palevioletred papayawhip peachpuff peru pink plum powderblue purple rebeccapurple
red rosybrown royalblue saddlebrown salmon sandybrown seagreen seashell sienna silver skyblue
slateblue slategray slategrey snow springgreen steelblue tan teal thistle tomato transparent
turquoise violet wheat white whitesmoke yellow yellowgreen
"""
COLOR_NAMES = "|".join(NAMED_COLORS.split())
USS_COLOR = re.compile(rf"{HEX_COLOR}|\b(?:rgba?|hsla?)\s*\([^()]*\)", re.I)
USS_NON_DIMENSION = re.compile(rf"{USS_COLOR.pattern}|\burl\s*\([^()]*\)", re.I)
USS_NAMED_COLOR = re.compile(rf"(?<![\w-])(?:{COLOR_NAMES})(?![\w-])", re.I)
NUMBER = r"[+-]?(?:\d+(?:\.\d*)?|\.\d+)"
USS_DIMENSION = re.compile(rf"(?<![\w.-]){NUMBER}(?:px|%)?(?![\w.%-])")
DIMENSION = re.compile(r"font-size|(?:margin|padding)(?:-[\w-]+)?|border(?:-[\w-]+)?-(?:radius|width)")
CS_DIGITS = r"\d(?:_*\d)*"
CS_NUMBER = (
    rf"[+-]?\s*(?:0[xX][_\da-fA-F]+[uUlL]*|0[bB][_01]+[uUlL]*|"
    rf"(?:{CS_DIGITS}(?:\.{CS_DIGITS})?|\.{CS_DIGITS})(?:[eE][+-]?{CS_DIGITS})?[fFdDmMuUlL]*)"
)
NUMERIC_CAST = re.compile(r"\(\s*(?:s?byte|u?short|u?int|u?long|float|double|decimal)\s*\)\s*")
GROUP_START = re.compile(r"[+-]?\s*\(\s*")
COLOR_TYPE = r"(?:(?:global\s*::\s*)?UnityEngine\s*\.\s*)?Color(?:32)?"
CS_COLOR = re.compile(rf"\b{COLOR_TYPE}\s*\.\s*(?i:{COLOR_NAMES})\b")
CS_COLOR_CTOR = re.compile(rf"\bnew\s+{COLOR_TYPE}\s*\(")
CS_COLOR_INIT = re.compile(rf"\bnew\s+{COLOR_TYPE}\s*(?:\(\s*\)\s*)?\{{")
CS_CHANNEL = re.compile(r"\s*[rgba]\s*=\s*")
CS_HSV = re.compile(rf"\b{COLOR_TYPE}\s*\.\s*HSVToRGB\s*\(")
COLOR_ARGUMENT = re.compile(r"^\s*[rgba]\s*:\s*")
HSV_ARGUMENT = re.compile(r"^\s*[HSV]\s*:\s*")
HSV_HDR = re.compile(r"\s*(?:hdr\s*:\s*)?(?:true|false)\s*")
CS_BUTTON = re.compile(r"\bnew\s+(?:(?:global\s*::\s*)?UnityEngine\s*\.\s*UIElements\s*\.\s*)?Button\s*(?=[({])")
CS_TARGET_COLOR = re.compile(
    rf"\b{COLOR_TYPE}\s+\w+\s*(?:\{{\s*get\s*;\s*(?:(?:private\s+)?(?:set|init)\s*;\s*)?\}}\s*)?"
    rf"(?:\([^()]*\)\s*)?(?:=>|=(?!=))\s*(?P<literal>new\s*\()"
)
CS_HEX_COLOR = re.compile(rf"(?:\A\$?@?\"|<color\s*=\s*\"?){HEX_COLOR}", re.I)
CS_DIMENSION_PROP = r"fontSize|(?:margin|padding)(?:Top|Right|Bottom|Left)|border\w*(?:Radius|Width)"
CS_LENGTH = (
    rf"(?:(?:Length\s*\.\s*(?:Percent|Pixels)|new\s*(?:Length|StyleLength|StyleFloat)?)\s*\(\s*"
    rf"|{NUMERIC_CAST.pattern}|{GROUP_START.pattern})*{CS_NUMBER}(?![\w.])"
)
CS_STYLE_ALIAS = re.compile(r"\bIStyle\s+(\w+)|\bvar\s+(\w+)\s*=\s*[\w.]+\s*\.\s*style\b")
CS_STYLE_INIT = re.compile(r"(?:\{|,)\s*style\s*=\s*\{")
CS_UI_NAMESPACE = re.compile(r"\bUnityEngine\s*\.\s*UIElements\b")
CS_DIMENSION_VALUE = re.compile(
    rf"(?P<property>{CS_DIMENSION_PROP})\s*(?:[+\-*/]=|=(?!=))\s*{CS_LENGTH}"
)
REGULAR_STRING = r'"(?:\\.|[^"\\\n])*"'
VERBATIM_STRING = r'@"(?:""|[^"])*"'
CHAR = r"'(?:\\.|[^'\\\n])+'"
INTERPOLATION = rf"\{{(?!\{{)(?:{VERBATIM_STRING}|{REGULAR_STRING}|{CHAR}|[^{{}}\"'])*\}}"
CS_TOKEN = re.compile(
    rf'//[^\n]*|/\*.*?\*/|(?:\$@|@\$)"(?:\{{\{{|""|{INTERPOLATION}|[^"])*"'
    rf'|\$"(?:\{{\{{|\\.|{INTERPOLATION}|[^"\\\n])*"|{VERBATIM_STRING}|{REGULAR_STRING}|{CHAR}',
    re.S,
)
FIELD = re.compile(rf"\{{\{{|({INTERPOLATION})")
FIELD_TOKEN = re.compile(rf"{VERBATIM_STRING}|{REGULAR_STRING}|{CHAR}|::|[()\[\]:]")
COMPOSITE_INDEX = re.compile(r"\s*\d+\s*(?:,\s*[+-]?\d+\s*)?")
STANDARD_FORMAT = re.compile(r"[CcDdEeFfGgNnPpRrXxBb]\d*")
FORMAT_TEXT = re.compile(r"""'(?:[^']*)'|"(?:[^"]*)"|\\.""")
TO_STRING = r"(?:(?:\b\w+\s*\.\s*)+|\.\s*)ToString\s*\("
FORMAT_CALL = re.compile(rf"{TO_STRING}\s*(?:format\s*:\s*)?$")
TO_STRING_CALL = re.compile(TO_STRING)
NAMED_FORMAT = re.compile(r",\s*format\s*:\s*$")
CALL_DELIMITER = re.compile(r"[()\[\]{};]")
MEMBER_DELIMITER = re.compile(r"[()\[\]{},;]")
ASCII_SECTION = re.compile(r"""(?:^|;)\s*['"\\]?[+-]['"]?[#0]""")
SIGN_LITERAL = r"""(?:@?"[+-]"|'[+-]')"""
PLUS_AFTER = re.compile(r"\s*\)*\s*\+(?![+=])")
CONDITIONAL_SIGN = re.compile(rf"\s*:\s*{SIGN_LITERAL}\s*\)\s*\+(?![+=])")
CONCAT_CALL = re.compile(r"\b(?:string|(?:System\s*\.\s*)?String)\s*\.\s*Concat\s*\(\s*$")
CONCAT_ARG = re.compile(r"\s*,")
CONCAT_OPERATOR = re.compile(r"\s*\+\s*")
CS_LEXEME = re.compile(rf"{CS_TOKEN.pattern}|\w+|[^\s]", re.S)


def git(*args, data=None):
    return subprocess.run(["git", *args], input=data, stdout=subprocess.PIPE, check=True).stdout


def blank(match):
    return re.sub(r"[^\n]", " ", match[0])


# 番号の桁埋め（通し番号の 000・D4・16 進の X8）は量の表示ではないので数値書式の決まりの外（Astra 4 回目の指摘 5・20261123-edf6e3f7）
IDENTIFIER_FORMAT = re.compile(r"0{2,}|[Dd]\d+|[Xx]\d*")


def numeric_format(spec):
    if IDENTIFIER_FORMAT.fullmatch(spec):
        return None
    return STANDARD_FORMAT.fullmatch(spec) or re.search(r"[0#]", FORMAT_TEXT.sub("", spec))


def format_call_start(code, end):
    direct = FORMAT_CALL.search(code, 0, end)
    if direct:
        return direct.start()
    named = NAMED_FORMAT.search(code, 0, end)
    if named:
        for call in reversed(list(TO_STRING_CALL.finditer(code, 0, named.start()))):
            depth = 0
            for delimiter in CALL_DELIMITER.finditer(code, call.end(), named.start()):
                if delimiter[0] in "([{":
                    depth += 1
                elif delimiter[0] in ")]}":
                    depth -= 1
                elif depth == 0:
                    break
                if depth < 0:
                    break
            else:
                if depth == 0:
                    return call.start()
    return None


def sign_prefix(text):
    return text.endswith("+") or text.endswith("-") and (
        len(text) == 1 or text[-2].isspace() or text[-2] in "(:："
    )


def split_field(field):
    depth = 0
    for marker in FIELD_TOKEN.finditer(field):
        if marker[0] in ("(", "["):
            depth += 1
        elif marker[0] in (")", "]"):
            depth -= 1
        elif marker[0] == ":" and depth == 0:
            return field[:marker.start()], field[marker.end():]
    return field, ""


def uss_findings(path, text):
    code = USS_COMMENT.sub(blank, text)
    structure = USS_STRING.sub(blank, code)
    for block in re.finditer(r"([^{}]+)\{([^{}]*)\}", structure):
        selector = block[1].rsplit(";", 1)[-1].strip()
        for declaration in USS_DECL.finditer(block[2]):
            prop, unquoted = declaration.groups()
            custom = prop.startswith("--")
            if custom and path == TOKENS and selector == ":root":
                continue
            position = block.start(2) + declaration.start(2)
            line = code.count("\n", 0, position) + 1
            value = code[position:block.start(2) + declaration.end(2)].strip()
            selector = re.sub(r"\s*([>,+~])\s*", r"\1", " ".join(selector.split()))
            anchor = f"{selector} {{ {prop}: {' '.join(USS_VALUE_TOKEN.findall(value))} }}"
            if (USS_COLOR.search(unquoted) or
                    ((prop.endswith("color") or custom) and USS_NAMED_COLOR.search(unquoted))):
                yield "uss-color", line, anchor
            if (custom or DIMENSION.fullmatch(prop)) and USS_DIMENSION.search(USS_NON_DIMENSION.sub(blank, unquoted)):
                yield "uss-dimension", line, anchor


def member_spans(code, start):
    depth = 0
    spans = []
    for mark in MEMBER_DELIMITER.finditer(code, start):
        if mark[0] in "([{":
            depth += 1
        elif mark[0] == "," and depth == 0:
            spans.append((start, mark.start()))
            start = mark.end()
        elif mark[0] in ")]}":
            if depth == 0:
                return [*spans, (start, mark.start())]
            depth -= 1
        elif mark[0] == ";" and depth == 0:
            break
    return []


def numeric_literal(value):
    value = value.strip()
    while value.startswith(("(", "+", "-")):
        cast = NUMERIC_CAST.match(value)
        if cast:
            value = value[cast.end():]
        else:
            group = GROUP_START.match(value)
            if not group or not value.endswith(")"):
                break
            value = value[group.end():-1].rstrip()
    return re.fullmatch(CS_NUMBER, value) is not None


def cs_colors(code):
    for match in CS_COLOR.finditer(code):
        yield match.start(), match[0]
    for pattern, name in ((CS_COLOR_CTOR, COLOR_ARGUMENT), (CS_TARGET_COLOR, COLOR_ARGUMENT), (CS_HSV, HSV_ARGUMENT)):
        for match in pattern.finditer(code):
            spans = member_spans(code, match.end())
            if len(spans) not in (3, 4):
                continue
            args = [code[start:end] for start, end in spans]
            if pattern == CS_HSV and len(args) == 4 and not HSV_HDR.fullmatch(args.pop()):
                continue
            if all(numeric_literal(name.sub("", arg)) for arg in args):
                position = match.start("literal") if pattern == CS_TARGET_COLOR else match.start()
                yield position, code[match.start():spans[-1][1] + 1]
    for match in CS_COLOR_INIT.finditer(code):
        spans = member_spans(code, match.end())
        for start, end in spans:
            channel = CS_CHANNEL.match(code, start, end)
            if channel and numeric_literal(code[channel.end():end]):
                yield match.start(), code[match.start():spans[-1][1] + 1]
                break


def cs_matches(path, text):
    tokens = list(CS_TOKEN.finditer(text))
    content = CS_TOKEN.sub(lambda token: blank(token) if token[0].startswith("/") else token[0], text)
    code = CS_TOKEN.sub(blank, text)
    is_ui = path.startswith(UI)

    if is_ui:
        for position, anchor in cs_colors(code):
            yield "cs-color", position, anchor
        if path != PARTS:
            for match in CS_BUTTON.finditer(code):
                yield "cs-button", match.start(), match[0].rstrip()
        aliases = {"style"} | {match[1] or match[2] for match in CS_STYLE_ALIAS.finditer(code)}
        receiver = re.compile(rf"\b(?:\w+\s*\.\s*)*(?:{'|'.join(sorted(aliases))})\s*\.\s*")
        for match in receiver.finditer(code):
            dimension = CS_DIMENSION_VALUE.match(code, match.end())
            if dimension:
                yield "cs-dimension", dimension.start(), code[match.start():dimension.end()]
        for match in CS_STYLE_INIT.finditer(code):
            for start, end in member_spans(code, match.end()):
                start = end - len(code[start:end].lstrip())
                dimension = CS_DIMENSION_VALUE.match(code, start, end)
                if dimension:
                    yield "cs-dimension", dimension.start(), dimension[0]

    previous_string_end = None
    for token in tokens:
        literal = token[0]
        if literal.startswith("/"):
            continue
        start, end = token.span()
        body_offset = literal.index(literal[-1]) + 1
        body = literal[body_offset:-1]
        exact_minus = literal in ('"-"', '@"-"', "'-'")
        follows_string = previous_string_end is not None and CONCAT_OPERATOR.fullmatch(code, previous_string_end, start)
        if not literal.startswith("'"):
            previous_string_end = end
        if is_ui and sign_prefix(body) and (
            not exact_minus or literal[0] == "'" or follows_string or not code[:start].rstrip().endswith("+")
        ):
            concat = PLUS_AFTER.match(code, end) or CONDITIONAL_SIGN.match(content, end)
            if concat:
                yield "ascii-sign", start, content[start:concat.end()]
        if (is_ui and body in ("-", "+") and CONCAT_ARG.match(code, end)
                and CONCAT_CALL.search(code, 0, start)):
            yield "ascii-sign", start, literal
        if literal.startswith("'"):
            continue
        if is_ui and CS_HEX_COLOR.search(literal):
            yield "cs-color", start, literal
        interpolated = literal.startswith(("$", "@$"))
        specs = []
        if not interpolated and numeric_format(body):
            call_start = format_call_start(code, start)
            if call_start is not None:
                specs.append((body, content[call_start:end]))
        signed_field = False
        for field in FIELD.finditer(body):
            if field[1] is None:
                continue
            expression, spec = split_field(field[1][1:-1])
            if numeric_format(spec) and (interpolated or COMPOSITE_INDEX.fullmatch(expression)):
                specs.append((spec, field[1]))
            if interpolated:
                signed_field |= sign_prefix(body[:field.start()])
                offset = start + body_offset + field.start(1) + 1
                for kind, position, anchor in cs_matches(path, expression):
                    yield kind, offset + position, anchor
        for spec, anchor in specs:
            yield "numeric-format", start, anchor
        if is_ui and (signed_field or any(ASCII_SECTION.search(spec) for spec, _ in specs)):
            yield "ascii-sign", start, literal


def cs_contexts(text, positions):
    """Record statement and brace scopes without depending on indentation or line numbers."""
    contexts = {}
    positions = iter(sorted(set(positions)))
    position = next(positions, None)
    scopes = []
    statement = []
    for token in CS_LEXEME.finditer(text):
        value = token[0]
        if value.startswith(("//", "/*")):
            continue
        if value not in "{};":
            statement.append(value)
            continue
        while position is not None and position < token.start():
            contexts[position] = tuple(scopes) + (" ".join(statement),)
            position = next(positions, None)
        if position is None:
            break
        if value == "{":
            scopes.append(" ".join(statement))
        elif value == "}" and scopes:
            scopes.pop()
        statement.clear()
    while position is not None:
        contexts[position] = tuple(scopes) + (" ".join(statement),)
        position = next(positions, None)
    return contexts


def cs_findings(path, text):
    matches = list(cs_matches(path, text))
    contexts = cs_contexts(text, (position for _, position, _ in matches)) if matches else {}
    for kind, position, anchor in matches:
        normalized = " ".join(CS_LEXEME.findall(anchor))
        yield kind, text.count("\n", 0, position) + 1, anchor, (*contexts[position], normalized)


def literal_source(path):
    return path.startswith(UI) and path.endswith((".uss", ".cs")) or (
        path.startswith(CORE) and path.endswith(".cs")
    )


def relevant(path):
    return path == BASELINE or literal_source(path) or (
        path.startswith((ASSETS, PACKAGES)) and path.endswith((".cs", ".uss", ".uxml"))
    )


def placement_findings(path, text):
    if path.startswith(UI):
        return
    if path.endswith((".uss", ".uxml")):
        # エディタの窓の見た目は遊ぶ画面ではないので置き場の決まりの外（Astra 4 回目の指摘 6・20261123-edf6e3f7）
        if not path.startswith(EDITOR):
            yield "ui-location", 1, "UI asset belongs in Assets/UI/", ()
    elif not path.startswith(EDITOR) and path != PRESS_AUDIT:
        match = CS_UI_NAMESPACE.search(CS_TOKEN.sub(blank, text))
        if match:
            yield "ui-location", text.count("\n", 0, match.start()) + 1, "UI Toolkit code belongs in Assets/UI/", ()


def sources(revision=None):
    scope = [ASSETS, PACKAGES, CORE, BASELINE]
    if revision is None:
        names = git("ls-files", "--cached", "--others", "--exclude-standard", "-z", "--", *scope)
        paths = sorted(set(names.decode("utf-8").split("\0")))
        return {path: Path(path).read_bytes() for path in paths
                if relevant(path) and Path(path).is_file()}
    entries = {}
    if revision == ":":
        command = ("ls-files", "--stage", "-z")
    else:
        command = ("ls-tree", "-r", "-z", revision)
    for entry in git(*command, "--", *scope).decode("utf-8").split("\0"):
        if not entry:
            continue
        meta, path = entry.split("\t", 1)
        if not relevant(path):
            continue
        if revision == ":":
            _, oid, stage = meta.split()
            if stage != "0":
                raise ValueError(f"Unmerged index entry: {path}")
        else:
            _, _, oid = meta.split()
        entries[path] = oid
    if not entries:
        return {}
    stream = BytesIO(git("cat-file", "--batch", data="".join(f"{oid}\n" for oid in entries.values()).encode("ascii")))
    blobs = {}
    for path, oid in entries.items():
        found, kind, size = stream.readline().decode("ascii").split()
        if found != oid or kind != "blob":
            raise ValueError(f"Expected a Git blob: {path}")
        blobs[path] = stream.read(int(size))
        stream.read(1)
    return blobs


def fingerprint(kind, context):
    identity = json.dumps((kind, *context), ensure_ascii=False)
    return sha256(identity.encode("utf-8")).hexdigest()[:16]


def uss_context(kind, anchor):
    if kind == "uss-color":
        selector, declaration = anchor.split(" { ", 1)
        return selector, declaration.split(": ", 1)[0]
    return (anchor,)


def scan(blobs):
    for path, blob in sorted(blobs.items()):
        if path == BASELINE:
            continue
        text = blob.decode("utf-8-sig").replace("\r\n", "\n")
        if not literal_source(path):
            findings = placement_findings(path, text)
        elif path.endswith(".uss"):
            findings = ((kind, line, anchor, uss_context(kind, anchor))
                        for kind, line, anchor in uss_findings(path, text))
        else:
            findings = cs_findings(path, text)
        for kind, line, anchor, context in findings:
            yield path, kind, line, anchor, fingerprint(kind, context)


def fingerprints(findings):
    return Counter((path, digest) for path, _, _, _, digest in findings)


def allowances(document, *, version=VERSION):
    if not isinstance(document, dict) or document.get("version") != version or set(document) != {"version", "files"}:
        raise ValueError(f"Expected a version {version} allowlist")
    files = document["files"]
    if not isinstance(files, dict):
        raise ValueError("Expected an object of paths and fingerprints")
    result = Counter()
    for path, keys in files.items():
        if (not literal_source(path) or not isinstance(keys, list) or not keys
                or any(not isinstance(key, str) or not re.fullmatch("[0-9a-f]{16}", key) for key in keys)):
            raise ValueError(f"Invalid allowlist entry: {path}")
        result.update((path, key) for key in keys)
    return result


def previous_findings(revision):
    previous = sources(revision)
    if BASELINE not in previous:
        return []
    document = json.loads(previous[BASELINE])
    version = document.get("version") if isinstance(document, dict) else VERSION
    rows = list(scan(previous))
    if version in (None, 2):
        # Legacy manifests cannot authorize findings beyond the reviewed migration snapshot.
        if revision == LEGACY_SNAPSHOT:
            return rows
        remaining = fingerprints(scan(sources(LEGACY_SNAPSHOT)))
    else:
        remaining = allowances(document, version=3 if version == 3 else VERSION)
    approved = []
    for row in rows:
        path, kind, _, anchor, key = row
        if version == 3 and kind == "uss-color":
            key = fingerprint(kind, (anchor,))
        if remaining[path, key]:
            remaining[path, key] -= 1
            approved.append(row)
    return approved


def move_fingerprints(rows):
    # Moving an allowance between files still requires the original color value.
    return Counter((path, key, anchor if kind == "uss-color" else "")
                   for path, kind, _, anchor, key in rows)


def allowance_changes(allowed, prior_rows, rows):
    prior = fingerprints(prior_rows)
    removed, added = prior - allowed, allowed - prior
    if not added or not removed:
        return added, Counter()
    before, after = move_fingerprints(prior_rows), move_fingerprints(rows)
    available = defaultdict(deque)
    for path, key, value in sorted((before - after).elements()):
        if removed[path, key]:
            available[key, value].append(path)
    moves = Counter()
    for path, key, value in sorted((after - before).elements()):
        if not added[path, key]:
            continue
        origins = available[key, value]
        while origins:
            origin = origins.popleft()
            if removed[origin, key]:
                removed[origin, key] -= 1
                added[path, key] -= 1
                moves[origin, path, key] += 1
                break
    return +added, moves


def verify(blobs, *, report, prior=None):
    if BASELINE not in blobs:
        print(f"Missing allowlist: {BASELINE}")
        return 1
    allowed = allowances(json.loads(blobs[BASELINE]))
    rows = list(scan(blobs))
    additions, moves = allowance_changes(allowed, prior, rows) if prior is not None else (Counter(), Counter())
    total = Counter()
    remaining = allowed.copy()
    new = 0
    for path, kind, line, anchor, key in rows:
        total[kind] += 1
        status = "allowed"
        if kind == "cs-color" and not path.startswith(SCENE_COLOR):
            status = "screen color"
            new += 1
        elif remaining[path, key]:
            remaining[path, key] -= 1
        else:
            status = "new"
            new += 1
        if report or status == "new":
            print(f"{path}:{line}: {kind} [{status} {key}] {anchor}")
    stale = +remaining
    for label, entries in (("obsolete allowance", stale), ("unapproved allowance", additions)):
        for (path, key), count in sorted(entries.items()):
            print(f"{BASELINE}: {label}: {path} [{key}] ×{count}")
    for (origin, path, key), count in sorted(moves.items()):
        print(f"{BASELINE}: moved allowance: {origin} -> {path} [{key}] ×{count}")
    print("UI conventions: " + ", ".join(f"{kind}={total[kind]}" for kind in sorted(KINDS)))
    print(f"New matches: {new}, obsolete allowances: {stale.total()}, "
          f"unapproved allowances: {additions.total()}, moved allowances: {moves.total()}")
    if additions and allowance_confirmed(os.environ.get("UI_ALLOW_CONFIRM", "")):
        print(f"Allowance additions confirmed by UI_ALLOW_CONFIRM={os.environ['UI_ALLOW_CONFIRM'].strip()}")
        additions = Counter()
    return int(bool(new or stale or additions))


def allowance_confirmed(task_id):
    # 許可の追加は人の確認のタスクを指したときだけ通す（仕様の SPEC_CONFIRM と同じ形・本線の既存の違反を取り込む合流など）。
    task_id = task_id.strip()
    if not TASKS_ROOT or not re.fullmatch(r"\d{8}-[0-9a-f]{8}", task_id):
        return False
    for state in ("todo", "doing", "done"):
        path = os.path.join(TASKS_ROOT, state, task_id, "task.json")
        if os.path.isfile(path):
            with open(path, encoding="utf-8-sig") as handle:
                return json.load(handle).get("assignee") == CONFIRM_ASSIGNEE
    return False


def commit(ref):
    return git("rev-parse", "--verify", "--end-of-options", f"{ref}^{{commit}}").decode("ascii").strip()


def run_staged_tests():
    import linecache
    import types
    import unittest

    sys.modules["check_ui_conventions"] = sys.modules[__name__]
    tests = types.ModuleType("test_check_ui_conventions")
    filename = f"<index:{TESTS}>"
    source = git("show", f":{TESTS}").decode("utf-8-sig")
    linecache.cache[filename] = (len(source), None, source.splitlines(keepends=True), filename)
    exec(compile(source, filename, "exec"), vars(tests))
    suite = unittest.defaultTestLoader.loadTestsFromModule(tests)
    return suite.countTestCases() > 0 and unittest.TextTestRunner().run(suite).wasSuccessful()


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--staged", action="store_true", help="check the Git index against HEAD")
    parser.add_argument("--base", help="check the candidate against this merge target commit")
    parser.add_argument("--candidate", help="candidate commit for --base (default: HEAD)")
    parser.add_argument("--report", action="store_true", help="list all matches with paths and line numbers")
    args = parser.parse_args()
    if args.candidate and (not args.base or args.staged):
        parser.error("--candidate requires --base and cannot be used with --staged")
    try:
        if args.staged and git("diff", "--cached", "--name-only", "--no-renames", "--", CHECKER, TESTS, HOOK):
            if not run_staged_tests():
                return 1
        if args.base:
            base = commit(args.base)
            candidate = ":" if args.staged else commit(args.candidate or "HEAD")
            print(f"UI conventions: checking {candidate} against {base}")
            prior = previous_findings(base)
        elif args.staged:
            candidate = ":"
            head = subprocess.run(["git", "rev-parse", "--verify", "--quiet", "HEAD"], stdout=subprocess.DEVNULL)
            if head.returncode != 1:
                head.check_returncode()
            prior = previous_findings(commit("HEAD")) if head.returncode == 0 else []
        else:
            candidate, prior = None, None
        return verify(sources(candidate), report=args.report, prior=prior)
    except (ValueError, subprocess.CalledProcessError) as error:
        print(f"UI conventions: {error}", file=sys.stderr)
        return 1


if __name__ == "__main__":
    sys.stdout.reconfigure(encoding="utf-8")
    sys.exit(main())
