from collections import Counter
from contextlib import redirect_stdout
from io import StringIO
import json
import unittest
from unittest.mock import patch

import check_ui_conventions as check


def manifest(findings, *, version=check.VERSION):
    files = {}
    for (path, key), count in findings.items():
        files.setdefault(path, []).extend([key] * count)
    return json.dumps({"version": version, "files": files}).encode()


class UiConventionTests(unittest.TestCase):
    def setUp(self):
        # コミットに付けた UI_ALLOW_CONFIRM が試験の判定を変えないようにする
        environ = patch.dict("os.environ")
        environ.start()
        self.addCleanup(environ.stop)
        __import__("os").environ.pop("UI_ALLOW_CONFIRM", None)

    def test_uss_declarations_not_selectors_comments_or_assets(self):
        text = '''/* .example { color: #bad; } */
#abc { background-image: url("picture#abc"); color: var(--color-ink);
       border-color: var(--color-border, red); padding: var(--space-8) 4px; }
.item { --local-color: rgba(1, 2, 3, 0.5); font-size: var(--font-size-body); }
.item:hover { color: coral; }
'''
        findings = list(check.uss_findings(check.UI + "Example.uss", text))
        self.assertEqual([(kind, line) for kind, line, _ in findings], [
            ("uss-color", 3), ("uss-dimension", 3), ("uss-color", 4), ("uss-color", 5),
        ])

    def test_only_shared_root_token_definitions_are_exempt(self):
        text = """:root {
    --ink: #abc; --space: 13px; --unitless: 8;
    color: #def;
}
.item { color: rgb(1, 2, 3); padding: 13px; font-size: 11px; }
.theme--f1 { --ink: #abc; --space: 8px; --local-space: 8; }
.item { --alias: var(--space-8); margin: var(--local-space); }
"""
        for path in (check.TOKENS, check.UI + "Common/ThemeF1.uss", check.UI + "Area/View.uss"):
            with self.subTest(path=path):
                self.assertEqual(
                    [(kind, line) for kind, line, _ in check.uss_findings(path, text)],
                    ([("uss-color", 2), ("uss-dimension", 2), ("uss-dimension", 2)] if path != check.TOKENS else [])
                    + [("uss-color", 3), ("uss-color", 5), ("uss-dimension", 5), ("uss-dimension", 5),
                       ("uss-color", 6), ("uss-dimension", 6), ("uss-dimension", 6)],
                )

    def test_cs_color_and_dimension(self):
        text = '''// Color.red
var readable = "Color.black";
var literal = new Color32(0xFF, 0, 0, 255);
var fromPalette = new Color(source.r, source.g, source.b, opacity);
var inline = "<color=#ff0000>test</color>";
var named = Color.green;
label.style.fontSize = 14;
Color c = new(1f, 0f, 0f);
var bytes = new Color32(2_55, 0, 0, 255);
Color32 Sample() => new(0b10, 2, 3, 255);
IStyle layout = label.style;
layout.paddingLeft = new(Length.Percent(1_3));
label.style.borderTopLeftRadius = new StyleLength(new Length(1e1f));
label.style.borderLeftWidth = Length.Pixels(2);
label.style.marginTop = Tokens.Space;
var init = new Color { r = 1f, g = 0f, b = 0f, a = 1f };
var hsv = Color.HSVToRGB(0f, 1f, 1f);
label.style.fontSize = (float)14;
var tokenColor = new Color { r = token.r, a = token.a };
var tokenHsv = Color.HSVToRGB(hue, saturation, brightness);
label.style.fontSize = (float)Tokens.Body;
'''
        found = {(kind, line) for kind, line, *_ in check.cs_findings(check.UI + "Common/Example.cs", text)}
        self.assertEqual(found, {
            ("cs-color", 3), ("cs-color", 5), ("cs-color", 6), ("cs-color", 8), ("cs-color", 9),
            ("cs-color", 10), ("cs-dimension", 7), ("cs-dimension", 12), ("cs-dimension", 13),
            ("cs-dimension", 14), ("cs-color", 16), ("cs-color", 17), ("cs-dimension", 18),
        })

    def test_only_parts_owns_explicit_button_construction(self):
        text = '''var button = new Button(onClick);
var another = new global::UnityEngine.UIElements.Button { text = label };
var shared = Parts.MakeButton(label, onClick);
var playerText = "new Button()";
// new Button();
'''
        for path, lines in ((check.UI + "Area/View.cs", [1, 2]), (check.PARTS, []),
                            (check.CORE + "Model.cs", [])):
            with self.subTest(path=path):
                self.assertEqual([(kind, line) for kind, line, *_ in check.cs_findings(path, text)],
                                 [("cs-button", line) for line in lines])

    def test_parenthesized_literals_in_style_and_color(self):
        text = """style.fontSize = (14f);
label.style.paddingLeft = new StyleLength((Length.Pixels(((float)(8)))));
var color = new Color((1f), 0f, 0f);
Color32 colorBytes = new(r: ((byte)(1)), g: 2, b: 3, a: (255));
var named = Color.HSVToRGB(H: ((0f)), S: 1f, V: (1f), hdr: true);
var channel = new Color { r = (1f), g = GetGreen(a, b) };
var mixed = new Color(0f, 0f, (tone));
var computed = new Color(0f, 0f, (1f) * opacity);
var token = new Color { r = (tone), g = Pick(1f, 0f) };
label.style.fontSize = ((float)Tokens.Body);
"""
        self.assertEqual(
            sorted((line, kind) for kind, line, *_ in check.cs_findings(check.UI + "Example.cs", text)),
            [(1, "cs-dimension"), (2, "cs-dimension")] + [(line, "cs-color") for line in range(3, 7)],
        )

    def test_style_object_initializers(self):
        text = """var label = new Label { style = { fontSize = 14 } };
var button = new Label {
    text = "style = { fontSize = 99 }",
    style = {
        marginLeft = Pick(1, 2),
        paddingTop = ((8)), borderLeftWidth = (float)2,
        fontSize = Tokens.Body,
    }
};
var options = new Options { fontSize = 14 };
"""
        findings = [(line, anchor) for kind, line, anchor, *_ in check.cs_findings(check.UI + "Example.cs", text)
                    if kind == "cs-dimension"]
        self.assertEqual(findings, [(1, "fontSize = 14"), (6, "paddingTop = ((8"), (6, "borderLeftWidth = (float)2")])

    def test_ui_location_checks_moved_code_and_markup(self):
        outside = check.ASSETS + "Misc/"
        package_view = check.PACKAGES + "local.ui/View.cs"
        ui_code = b"using Ui = global::UnityEngine /* comment */ . UIElements;"
        relocated = {
            outside + "View.cs": ui_code,
            outside + "Style.uss": b".item { color: red; }",
            outside + "View.uxml": b"<UXML />",
            package_view: b"var label = new global::UnityEngine.UIElements.Label();",
            outside + "Noise.cs": b'// UnityEngine.UIElements\nvar name = "UnityEngine.UIElements";',
            check.UI + "View.cs": ui_code,
            check.UI + "View.uxml": b"<UXML />",
            check.EDITOR + "ViewCheck.cs": ui_code,
            check.EDITOR + "Window.uss": b".window { color: var(--color-ink); }",
            check.EDITOR + "Window.uxml": b"<UXML />",
            check.PRESS_AUDIT: ui_code,
        }
        found = list(check.scan(relocated))
        self.assertEqual({(path, kind) for path, kind, *_ in found}, {
            (path, "ui-location") for path in (
                outside + "View.cs", outside + "Style.uss", outside + "View.uxml", package_view)
        })
        self.assertEqual(len(found), 4)
        self.assertTrue(all(check.relevant(path) for path in relocated))
        with redirect_stdout(StringIO()) as output:
            self.assertEqual(check.verify({**relocated, check.BASELINE: manifest(Counter())},
                                          report=False, prior=[]), 1)
        self.assertIn("New matches: 4", output.getvalue())
        with self.assertRaisesRegex(ValueError, "Invalid allowlist entry"):
            check.allowances(json.loads(manifest(check.fingerprints(found))))

    def test_cs_sign_and_numeric_format(self):
        text = '''var missing = "-";
var identifier = prefix + "-" + serial;
var negative = "-" + value;
var positive = $"+{value:N0}";
var signs = value.ToString("+0.0;-0.0;0.0");
var statement = $"△{value:#,##0}";
var expected = $"−{value:N0}";
var count = string.Format("{0:N0}", value);
var yoy = $"YoY+{delta}";
var charSign = '+' + delta.ToString();
var direction = (delta > 0 ? '+' : '-') + delta.ToString();
var named = value.ToString(format: @"N1");
var units = value.ToString("0.0 'kg'");
var braces = $"{{value:N2}}";
var text = "Don't match '+' + fake";
var trailing = "YoY+" + delta;
var signAfterText = "YoY" + '+' + delta.ToString();
var nested = $"{value.ToString("N2")}";
var formatLookalike = "Example {name:N2}";
var className = "item--" + state;
var itemId = $"item-{index}";
var minusAfterText = "YoY -" + delta;
var minusInterpolated = $"YoY -{delta}";
var providerFirst = delta.ToString(provider: GetCulture("ja-JP"), format: "N2");
var unrelatedFormat = Show(delta.ToString(), format: "N2");
var old = "前期比 " + "-" + value;
var concatenated = string.Concat("-", value);
var good = string.Concat("−", value);
var cast = System.String.Concat('+', value);
var serialText = serial.ToString("000");
var idText = id.ToString("D4");
var hexText = hash.ToString("X8");
'''
        findings = list(check.cs_findings(check.UI + "Example.cs", text))
        self.assertEqual(
            sorted(line for kind, line, *_ in findings if kind == "ascii-sign"),
            [3, 4, 5, 9, 10, 11, 11, 16, 17, 22, 23, 26, 27, 29]
        )
        self.assertEqual([line for kind, line, *_ in findings if kind == "numeric-format"], [4, 5, 6, 7, 8, 12, 13, 18, 24])
        core = list(check.cs_findings(check.CORE + "Example.cs", text))
        self.assertEqual([(kind, line) for kind, line, *_ in core], [
            ("numeric-format", line) for line in (4, 5, 6, 7, 8, 12, 13, 18, 24)
        ])

    def test_fingerprints_ignore_line_shifts_but_preserve_occurrence_counts(self):
        path = check.UI + "Example.uss"
        before = b".example > .inner { color: rgb(1,2,3); }"
        after = b"\n.example>.inner { color: rgb(1, 2, 3); }\n" + before + b"\n.other { color: #abc; }"
        allowed = Counter(row[-1] for row in check.scan({path: before}))
        scanned = Counter(row[-1] for row in check.scan({path: after}))
        self.assertEqual(sum((scanned - allowed).values()), 2)

    def test_uss_color_slots_allow_only_value_swaps(self):
        path = check.UI + "Common/ThemeF1.uss"
        before = b".a > .x:hover { color: #abc; }\n.b { background-color: #111; }"
        prior = list(check.scan({path: before}))
        listed = manifest(check.fingerprints(prior))
        swapped = b".a>.x:hover { color: rgb(1, 2, 3); }\n.b { background-color: #222; }"
        cases = (
            (path, swapped, 0, 0),
            (path, swapped + b"\n.c { color: #333; }", 1, 0),
            (path, swapped + b"\n.b { background-color: #222; }", 1, 0),
            (path, swapped.replace(b"background-color", b"border-color"), 1, 1),
            (path, swapped.replace(b"#222", b"var(--color-paper)"), 0, 1),
            (check.UI + "Other.uss", swapped, 2, 2),
        )
        for destination, text, new, stale in cases:
            with self.subTest(destination=destination, text=text), redirect_stdout(StringIO()) as output:
                status = check.verify({destination: text, check.BASELINE: listed}, report=False, prior=prior)
            self.assertEqual(status, bool(new or stale))
            self.assertIn(f"New matches: {new}, obsolete allowances: {stale}", output.getvalue())

    def test_v3_color_allowances_migrate_only_matching_fingerprints(self):
        path = check.UI + "Example.uss"
        before = b".a { color: #abc; }\n.b { color: #222; }"
        old_key = check.fingerprint("uss-color", (".a { color: #abc }",))
        with patch.object(check, "sources", return_value={
            path: before, check.BASELINE: manifest(Counter({(path, old_key): 1}), version=3)
        }):
            prior = check.previous_findings("HEAD")
        swapped = {path: b".a { color: #def; }"}
        self.assertEqual(check.fingerprints(prior), check.fingerprints(check.scan(swapped)))

    def test_cs_fingerprints_include_receiver_and_enclosing_declaration(self):
        path = check.UI + "Example.cs"
        source = b"class View { void Build() { oldLabel.style.paddingLeft = 8; } }"
        prior = list(check.scan({path: source}))
        reformatted = b"class View {\n void Build() { oldLabel\n /* keep */ .style.paddingLeft=8; } }"
        self.assertEqual(check.fingerprints(prior), check.fingerprints(check.scan({path: reformatted})))
        same_statement = b"for (oldLabel.style.paddingLeft = 8, newPanel.style.paddingLeft = 8; ; ) {}"
        self.assertEqual(len(check.fingerprints(check.scan({path: same_statement}))), 2)
        for changed in (source.replace(b"oldLabel", b"newPanel"), source.replace(b"Build", b"BuildOther"),
                        source.replace(b"View", b"OtherView")):
            for destination in (path, check.UI + "Moved.cs"):
                with self.subTest(changed=changed, destination=destination):
                    candidate = {destination: changed}
                    listed = check.fingerprints(check.scan(candidate))
                    with redirect_stdout(StringIO()) as output:
                        self.assertEqual(check.verify({**candidate, check.BASELINE: manifest(listed)},
                                                      report=False, prior=prior), 1)
                    self.assertIn("unapproved allowance", output.getvalue())

    def test_allowlist_tracks_move_split_and_stale_entries(self):
        source = check.UI + "Before.uss"
        first = check.UI + "First.uss"
        second = check.UI + "Second.uss"
        padding = b".box { padding: 13px; }"
        color = b".box { color: #abc; }"
        old = {source: padding + color}
        moved = {first: padding, second: color}
        prior = list(check.scan(old))
        listed = check.fingerprints(prior)

        def validate(blobs, listed, head=prior):
            with redirect_stdout(StringIO()) as output:
                code = check.verify({**blobs, check.BASELINE: manifest(listed)}, report=False, prior=head)
            return code, output.getvalue()

        transfers = check.fingerprints(check.scan(moved))
        status, report = validate(moved, transfers)
        self.assertEqual(status, 0)
        self.assertIn(f"moved allowance: {source} -> {first}", report)
        self.assertIn(f"moved allowance: {source} -> {second}", report)
        self.assertIn("obsolete allowance", validate({source: padding}, listed)[1])
        self.assertEqual(validate({source: padding}, check.fingerprints(check.scan({source: padding})))[0], 0)
        self.assertIn("unapproved allowance", validate(old, listed, head=[])[1])
        duplicate = old | {first: padding}
        self.assertIn("unapproved allowance", validate(duplicate, check.fingerprints(check.scan(duplicate)))[1])
        changed = {source: b".box { padding: 11px; }"}
        self.assertIn("New matches: 1", validate(changed, listed)[1])
        recolored = {first: padding, second: b".box { color: #def; }"}
        status, report = validate(recolored, transfers)
        self.assertEqual(status, 1)
        self.assertIn("unapproved allowances: 1, moved allowances: 1", report)

    def test_cs_color_allowances_only_for_scene_targets(self):
        text = b"class A { void F() { var c = Color.white; } }"
        for path, expected in ((check.UI + "Room3D/Room.cs", 0), (check.UI + "Map/MapView.cs", 1)):
            blobs = {path: text}
            listed = check.fingerprints(check.scan(blobs))
            with redirect_stdout(StringIO()):
                self.assertEqual(check.verify({**blobs, check.BASELINE: manifest(listed)}, report=False), expected, path)

    def test_allowance_additions_need_a_human_confirmation_task(self):
        import os, tempfile
        source = check.UI + "Old.uss"
        blobs = {source: b".box { padding: 13px; }"}
        listed = check.fingerprints(check.scan(blobs))
        with tempfile.TemporaryDirectory() as root:
            for task_id, assignee in (("20261123-aaaaaaaa", check.CONFIRM_ASSIGNEE), ("20261123-bbbbbbbb", "session:x")):
                os.makedirs(os.path.join(root, "done", task_id))
                with open(os.path.join(root, "done", task_id, "task.json"), "w", encoding="utf-8") as handle:
                    json.dump({"assignee": assignee}, handle)
            for task_id, expected in (("", 1), ("20261123-bbbbbbbb", 1), ("20261123-cccccccc", 1), ("20261123-aaaaaaaa", 0)):
                with patch.object(check, "TASKS_ROOT", root), patch.dict("os.environ", {"UI_ALLOW_CONFIRM": task_id}), redirect_stdout(StringIO()):
                    self.assertEqual(check.verify({**blobs, check.BASELINE: manifest(listed)}, report=False, prior=[]), expected, task_id)

    def test_merge_check_rejects_allowance_already_committed_on_candidate(self):
        blobs = {check.UI + "Example.uss": b".box { padding: 13px; }"}
        listed = check.fingerprints(check.scan(blobs))
        candidate = {**blobs, check.BASELINE: manifest(listed)}
        snapshots = {"HEAD": candidate, "target": {check.BASELINE: manifest(Counter())}}
        with patch.object(check, "commit", side_effect=lambda ref: ref), patch.object(
                check, "sources", side_effect=snapshots.__getitem__):
            for base, expected in (("HEAD", 0), ("target", 1)):
                with self.subTest(base=base), patch("sys.argv", ["checker", "--base", base]), \
                        redirect_stdout(StringIO()) as output:
                    self.assertEqual(check.main(), expected)
                    self.assertIn(f"unapproved allowances: {expected}", output.getvalue())

    def test_legacy_base_only_credits_findings_in_frozen_snapshot(self):
        path = check.UI + "Example.uss"
        existing = b".box { padding: 13px; }"
        legacy = {path: existing, check.BASELINE: b'{"version": 2, "files": {}}'}
        changed = {**legacy, path: existing + b".other { --local-space: 8; }"}
        for old_manifest in (b'{}', legacy[check.BASELINE]):
            snapshots = {"target": {**changed, check.BASELINE: old_manifest}, check.LEGACY_SNAPSHOT: legacy}
            with self.subTest(manifest=old_manifest), patch.object(check, "sources", side_effect=snapshots.__getitem__):
                self.assertEqual(check.previous_findings("target"), list(check.scan(legacy)))

    def test_new_rules_are_blocking(self):
        blobs = {
            check.UI + "Common/Example.uss": b".item { color: #abc; font-size: 11px; }",
            check.UI + "Common/Example.cs": b"""Color c = new(1, 0, 0); label.style.paddingLeft = 13; var s = $"YoY+{delta}";""",
            check.CORE + "Example.cs": b"""var formatted = value.ToString("N1");""",
            check.BASELINE: manifest(Counter()),
        }
        with redirect_stdout(StringIO()) as output:
            status = check.verify(blobs, report=False, prior=[])
        self.assertEqual(status, 1)
        self.assertIn("New matches: 6", output.getvalue())


if __name__ == "__main__":
    unittest.main()
