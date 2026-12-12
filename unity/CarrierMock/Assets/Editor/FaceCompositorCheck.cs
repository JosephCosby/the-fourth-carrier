using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEngine;

// 人の絵の合成の検査（Editor）。-executeMethod FaceCompositorCheck.Run で流す。結果は scratch/dec097/people/face-compositor-check.txt。
// 見本は scratch/dec097/people/runtime-ref/（tools/face_tuner/render.py が Edge で描いた同じ組。plain は重ねただけ・paper-plain は仕上げ後）。
// 比べ方: 画素は乗算した色（色×alpha）と alpha で比べる。非乗算の色は alpha が小さい所で大きく振れるため。
// 許す差（実測で決めた値。見本は Edge が SVG を描いた物、こちらは切り出した部品を重ねた物なので、部品の縁の丸めの分だけ差が出る）:
//   plain: 変換なしの組は alpha・乗算した色とも ≤ PlainLimit（実測 2〜3）
//   paper-plain: 0.9 倍（Lanczos）と裏打ちの後で ≤ FinishLimit（実測 3〜12。裏打ちの縁の 1 画素と PIL の整数の丸め）
//   傾き・拡縮のある組: Edge は線を描き直し、こちらは切り出した画素を双一次で取るので、縁の数画素は大きく違う（実測 最大 109）。
//     平均差（0〜255 の目盛り）で見る: 正しい向き 0.43・回す向きを逆にすると 2.95（2026-11-13 の実測）なので ≤ WarpMeanLimit
public static class FaceCompositorCheck
{
    private const double PlainLimit = 3;
    private const double WarpLimit = 255;
    private const double FinishLimit = 16;
    private const double WarpMeanLimit = 1.0;
    // 板（PIL の箱ぼかし 3 回に対し本物の正規分布のぼかし・Pillow の HSV の丸め）: 実測 最大 alpha 差 15〜16・最大 色差 17.5〜20.1・平均差 0.38〜0.45（2026-11-13・4 組）。余裕を 1.2〜1.8 倍
    private const double PlateLimit = 24;
    private const double PlateMeanLimit = 0.8;
    private const int AssignSeeds = 200;

    public static void Run()
    {
        var lines = new List<string>();
        var failures = 0;
        try
        {
            CheckDefault(lines, ref failures);
            CheckValidate(lines, ref failures);
            CheckReferences(lines, ref failures);
            CheckCrops(lines, ref failures);
            CheckPlates(lines, ref failures);
            CheckRoundTrip(lines, ref failures);
            CheckAssign(lines, ref failures);
            CheckMarketExtras(lines, ref failures);
            CheckFormal(lines, ref failures);
            CheckFixedAndSwitch(lines, ref failures);
            CheckSeedSwap(lines, ref failures);
            CheckLru(lines, ref failures);
            CheckWarmBusts(lines, ref failures);
        }
        catch (Exception e)
        {
            lines.Add("例外: " + e);
            failures++;
        }
        lines.Add(failures == 0 ? "FaceCompositorCheck: 全部 OK" : "FaceCompositorCheck: NG " + failures + " 件");
        var path = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", "..", "scratch", "dec097", "people", "face-compositor-check.txt"));
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        File.WriteAllText(path, string.Join("\n", lines) + "\n", new UTF8Encoding(false));
        Debug.Log("FaceCompositorCheck: NG " + failures + " 件。結果: " + path);
    }

    private static void CheckDefault(List<string> lines, ref int failures)
    {
        Report(lines, ref failures, FaceArt.Enabled, "切替えの既定は ON（組んだ絵の経路。組が足りない遊びだけ今の 1 枚絵に戻る）");
    }

    private static void CheckValidate(List<string> lines, ref int failures)
    {
        var manifest = FaceArt.Manifest();
        Report(lines, ref failures, manifest.schema == 2 && manifest.parts.Length > 0 && manifest.combos.Length > 0,
            "名簿は schema 2（部品 " + manifest.parts.Length + "・元 " + manifest.sources.Length + "・組 " + manifest.combos.Length + "）");
        ExpectThrow(lines, ref failures, "名簿が指す部品が Resources に無いと Validate が止まる", "部品が Resources に無い", () =>
        {
            var missing = manifest.parts[0].name;
            FaceCore.Validate(manifest, name => name != missing);
            return null;
        });
    }

    // 見本との一致。face-tuning.json の 3 組と、傾き・大きさ・重なり順を変えた合成の記録 1 件（runtime-ref/synthetic.json と同じ値）
    private static void CheckReferences(List<string> lines, ref int failures)
    {
        var manifest = FaceArt.Manifest();
        var combos = new List<(string File, FaceCombo Combo, bool Warped)>();
        foreach (var key in new[] { "02-1|06-4|08-4|06-4", "04-2|10-4|10-1|-", "11-5|12-4|05-4|-" })
        {
            var combo = manifest.combos.FirstOrDefault(c => c.key == key);
            if (combo == null)
            {
                Report(lines, ref failures, false, "見本の組が名簿に無い: " + key);
                continue;
            }
            combos.Add((key.Replace('|', '_'), combo, false));
        }
        combos.Add(("rot-scale-02-4", Synthetic(), true));
        foreach (var (file, combo, warped) in combos)
        {
            var plain = FaceCore.ComposePlain(manifest, combo, FaceArt.Layer);
            SavePng(Path.Combine("actual", file + "-plain.png"), plain);
            SavePng(Path.Combine("actual", file + "-finish.png"), FaceCore.Finish(plain));
            CompareWithReference("重ね " + file, Path.Combine("plain", file + ".png"), plain, warped ? WarpLimit : PlainLimit, warped ? WarpMeanLimit : double.MaxValue, lines, ref failures);
            CompareWithReference("仕上げ " + file, Path.Combine("paper-plain", file + ".png"), FaceCore.Finish(plain), warped ? WarpLimit : FinishLimit, warped ? WarpMeanLimit : double.MaxValue, lines, ref failures);
        }
    }

    private static FaceCombo Synthetic()
    {
        FaceTransform T(double dx, double dy, double rot, double scale) => new FaceTransform { dx = dx, dy = dy, rot = rot, scale = scale };
        return new FaceCombo
        {
            key = "rot-scale-02-4", hair = "02-4", face = "02-4", body = "08-2", glasses = "02-4",
            order = new[] { "hairBack", "body", "neck", "face", "glasses", "hairFront" },
            hair_t = T(3, -2, -1.5, 1.02), face_t = T(-2, 1, 2.5, 1.03), neck_t = T(0, 2, 0, 1), body_t = T(0, 0, 0, 1), glasses_t = T(0, -2, 2.5, 0.98),
        };
    }

    private static void CheckCrops(List<string> lines, ref int failures)
    {
        var appearance = new FaceAppearance { Key = "crop", PersonId = "crop", Band = "-", Combo = FaceArt.Manifest().combos[0] };
        var sheet = FaceArt.Pixels(appearance, FaceArt.Use.Sketch);
        Report(lines, ref failures, sheet.Length == FaceCore.SketchOutW * FaceCore.SketchOutH * 4, "紙の絵は 286×394 に縮める（全体の 488×672 は作って捨てる）");
        var face = FaceArt.Pixels(appearance, FaceArt.Use.Face);
        Report(lines, ref failures, face.Length == FaceCore.UseFace.OutW * FaceCore.UseFace.OutH * 4 && face.Where((b, i) => i % 4 == 3).Any(a => a > 0), "顔の切り出し 108×124 に絵がある");
    }

    // 3D の部屋の板（488×932）。make-person-art.py の plate を、組んだ絵（仕上げ後）に当てた見本（plate-ref/make_plate_ref.py）と比べる。
    // CHIN は見本の台本が別に計算した値（plate-ref/chin.txt）と一致すること。OFF のとき PlateOf は null
    private static void CheckPlates(List<string> lines, ref int failures)
    {
        var manifest = FaceArt.Manifest();
        var dir = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", "..", "scratch", "dec097", "people", "plate-ref"));
        var chinPath = Path.Combine(dir, "chin.txt");
        var chins = new Dictionary<string, int>();
        if (File.Exists(chinPath))
            foreach (var line in File.ReadAllLines(chinPath))
            {
                var parts = line.Split(' ');
                if (parts.Length == 2) chins[parts[0]] = int.Parse(parts[1]);
            }
        var cases = new List<(string File, FaceCombo Combo)>();
        foreach (var key in new[] { "02-1|06-4|08-4|06-4", "04-2|10-4|10-1|-", "11-5|12-4|05-4|-" })
            cases.Add((key.Replace('|', '_'), manifest.combos.First(c => c.key == key)));
        cases.Add(("rot-scale-02-4", Synthetic()));
        foreach (var (file, combo) in cases)
        {
            var chin = FacePlate.ChinOf(FaceArt.MouthTops(), combo);
            var hasChin = chins.TryGetValue(file, out var expectedChin);
            Report(lines, ref failures, hasChin && chin == expectedChin, "板 " + file + ": CHIN " + chin + "（見本 " + (hasChin ? expectedChin.ToString() : "無し") + "）");
            var plate = FacePlate.Make(FaceCore.Finish(FaceCore.ComposePlain(manifest, combo, FaceArt.Layer)), chin);
            Report(lines, ref failures, plate.Length == FacePlate.Width * FacePlate.Height * 4 && FacePlate.Width == 488 && FacePlate.Height == 932, "板 " + file + ": 大きさ 488×932");
            var path = Path.Combine(dir, file + ".png");
            if (!File.Exists(path)) { Report(lines, ref failures, false, "板の見本が無い " + path); continue; }
            var expected = FaceArt.Decode(File.ReadAllBytes(path), out var ew, out var eh);
            if (ew != FacePlate.Width || eh != FacePlate.Height) { Report(lines, ref failures, false, "板の見本の大きさが違う " + ew + "×" + eh); continue; }
            double maxAlpha = 0, maxColor = 0, sum = 0;
            for (var i = 0; i < expected.Length; i += 4)
            {
                var ae = expected[i + 3];
                var aa = plate[i + 3];
                maxAlpha = Math.Max(maxAlpha, Math.Abs(ae - aa));
                sum += Math.Abs(ae - aa);
                for (var c = 0; c < 3; c++)
                {
                    var d = Math.Abs(expected[i + c] * ae / 255.0 - plate[i + c] * aa / 255.0);
                    maxColor = Math.Max(maxColor, d);
                    sum += d;
                }
            }
            var mean = sum / expected.Length;
            Report(lines, ref failures, maxAlpha <= PlateLimit && maxColor <= PlateLimit && mean <= PlateMeanLimit,
                "板 " + file + ": 最大 alpha 差 " + maxAlpha + "・最大 色差 " + maxColor.ToString("F2") + "（許す " + PlateLimit + "）・平均差 " + mean.ToString("F4") + "（許す " + PlateMeanLimit + "）");
        }
        var previous = FaceArt.Enabled;
        try
        {
            FaceArt.Enabled = false;
            Report(lines, ref failures, FaceArt.PlateOf("m-planning-staff-1") == null, "切替え OFF のとき PlateOf は null（焼き込みの板）");
            FaceArt.Enabled = true;
            Report(lines, ref failures, new[] { "asakura", "kuze", "mizuno", "enomoto" }.All(k => FaceArt.PlateOf(k) == null), "切替え ON でも固定の 4 人の PlateOf は null");
            var plate = FaceArt.PlateOf("m-planning-staff-1");
            Report(lines, ref failures, plate != null && plate.isReadable, "切替え ON の席の人の PlateOf は読める絵（HqRoomBuilder.MakePlate が GetPixels32 で写す）: " + (plate == null ? "null" : "isReadable " + plate.isReadable));
            if (plate != null) UnityEngine.Object.DestroyImmediate(plate);
        }
        finally
        {
            FaceArt.Enabled = previous;
        }
    }

    // 絵を作る経路（ToTexture）と読む経路（Decode）が上下を入れ替えないことを、PNG を通して確かめる
    private static void CheckRoundTrip(List<string> lines, ref int failures)
    {
        var appearance = new FaceAppearance { Key = "rt", PersonId = "rt", Band = "-", Combo = FaceArt.Manifest().combos[0] };
        var rgba = FaceArt.Pixels(appearance, FaceArt.Use.Face);
        var texture = FaceArt.ToTexture(rgba, FaceCore.UseFace.OutW, FaceCore.UseFace.OutH, true);
        try
        {
            var back = FaceArt.Decode(texture.EncodeToPNG(), out var width, out var height);
            Report(lines, ref failures, width == FaceCore.UseFace.OutW && height == FaceCore.UseFace.OutH && back.SequenceEqual(rgba), "絵の往復（上下を入れ替えない）: 切り出し 108×124 を PNG にして読み直すと同じ画素");
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(texture);
        }
    }

    // 中途採用の候補（市場の席）は 77 席の後に配る: 77 席の配りは変わらず、尽きた帯は使い回すので例外にならない（20261125-d456931b k8）
    private static void CheckMarketExtras(List<string> lines, ref int failures)
    {
        var manifest = FaceArt.Manifest();
        var seats = PersonRoster.FaceSeats();
        var extras = PersonRoster.MarketFaceSeats();
        int same = 0, thrown = 0, filled = 0, tried = 0;
        for (var seed = 1L; seed <= AssignSeeds; seed++)
        {
            Dictionary<string, FaceAppearance> baseTable;
            try { baseTable = FaceCore.Assign(seed, seats, manifest); }
            catch (InvalidOperationException) { continue; }
            tried++;
            try
            {
                var withExtras = FaceCore.Assign(seed, seats, manifest, extras);
                if (seats.All(x => withExtras[x.Key].Combo.key == baseTable[x.Key].Combo.key)) same++;
                if (extras.All(x => withExtras.ContainsKey(x.Key))) filled++;
            }
            catch (InvalidOperationException) { thrown++; }
        }
        Report(lines, ref failures, extras.Count > 0 && tried > 0 && same == tried && filled == tried && thrown == 0,
            "市場の席 " + extras.Count + " を足しても 77 席の組は同じ・全員に組が付く（種 " + tried + " 中 同じ " + same + "・全員 " + filled + "・例外 " + thrown + "）");
    }

    // 服の決まった席（営業の役員は背広・銀行と取引先の担当は専用の服）は、配れた遊びで必ずその服になり、ほかの席は専用の服を着ない（657ea8c8・75b06bdc）
    private static void CheckFormal(List<string> lines, ref int failures)
    {
        var manifest = FaceArt.Manifest();
        var seats = PersonRoster.FaceSeats();
        var extras = PersonRoster.MarketFaceSeats();
        var after = PersonRoster.OutsideFaceSeats();
        var formal = seats.Concat(after).Where(x => x.Outfit != FaceOutfit.Any).ToList();
        var others = seats.Concat(extras).Where(x => x.Outfit == FaceOutfit.Any).ToList();
        var leaked = 0;
        int tried = 0, wrong = 0, missing = 0;
        for (var seed = 1L; seed <= AssignSeeds; seed++)
        {
            Dictionary<string, FaceAppearance> table;
            try { table = FaceCore.Assign(seed, seats, manifest, extras, after); }
            catch (InvalidOperationException) { continue; }
            tried++;
            foreach (var x in formal)
            {
                if (!table.TryGetValue(x.Key, out var a)) { missing++; continue; }
                if (!FaceCore.OutfitFits(x.Outfit, a.Combo.body)) wrong++;
            }
            foreach (var x in others)
                if (table.TryGetValue(x.Key, out var o) && !FaceCore.OutfitFits(FaceOutfit.Any, o.Combo.body)) leaked++;
        }
        Report(lines, ref failures, formal.Any(x => x.Outfit == FaceOutfit.Bank) && formal.Any(x => x.Outfit == FaceOutfit.Client) && tried > 0 && wrong == 0 && missing == 0 && leaked == 0,
            "服の決まった席 " + formal.Count + " はその服だけ・ほかの席は専用の服を着ない（種 " + tried + " 中 違う " + wrong + "・組なし " + missing + "・漏れ " + leaked + "）");
    }

    // 本当の名簿を 200 の種で回す。配れた遊びでは、組が重ならず・性別と年代が席に合い・固定の 4 人は入らない。足りない帯は数を出す（失敗にしない）
    private static void CheckAssign(List<string> lines, ref int failures)
    {
        var manifest = FaceArt.Manifest();
        var seats = PersonRoster.FaceSeats();
        Report(lines, ref failures, seats.Count == 77 && seats.Select(s => s.Key).Distinct().Count() == 77, "非固定の人は 77 人（役員 7 を含む）（席 " + seats.Count + "）");
        var sources = manifest.sources.ToDictionary(s => s.id);
        var bands = seats.GroupBy(s => s.Band).OrderBy(g => g.Key, StringComparer.Ordinal).ToList();
        foreach (var band in bands)
        {
            var have = FaceCore.CandidateCount(band.First(), manifest);
            lines.Add("帯 " + band.Key + ": 席 " + band.Count() + "・候補の組 " + have + (have < band.Count() ? "（足りない）" : string.Empty));
        }
        int ok = 0, shortage = 0, wrong = 0;
        string firstShortage = null;
        Dictionary<string, FaceAppearance> previous = null;
        var changedAcrossSeeds = false;
        for (var seed = 1; seed <= AssignSeeds; seed++)
        {
            Dictionary<string, FaceAppearance> table;
            try { table = FaceCore.Assign(seed, seats, manifest); }
            catch (InvalidOperationException e)
            {
                shortage++;
                if (firstShortage == null) firstShortage = e.Message;
                continue;
            }
            ok++;
            var duplicates = table.Values.Select(a => a.Combo.key).Distinct().Count() != table.Count;
            var mismatch = seats.Any(s =>
            {
                var face = sources[table[s.Key].Combo.face];
                return face.female != s.Female || face.decade > s.AgeHigh || face.decade + 9 < s.AgeLow;
            });
            if (duplicates || mismatch) wrong++;
            if (previous != null && seats.Any(s => previous[s.Key].Combo.key != table[s.Key].Combo.key)) changedAcrossSeeds = true;
            previous = table;
        }
        lines.Add("割り当て " + AssignSeeds + " 種: 配れた " + ok + "・足りずに止まった " + shortage + (firstShortage != null ? "（例 " + firstShortage + "）" : string.Empty));
        Report(lines, ref failures, wrong == 0, "配れた遊びでは組が重ならず、性別と年代が席に合う（合わない遊び " + wrong + "）");
        if (ok >= 2) Report(lines, ref failures, changedAcrossSeeds, "種が変われば顔ぶれが変わる");
        // 帯の足りない名簿でも割り当ての決まりを確かめる: 組の足りる小さな席の表
        var small = SmallSeats(manifest);
        var a1 = FaceCore.Assign(1, small, manifest);
        var a2 = FaceCore.Assign(1, small, manifest);
        Report(lines, ref failures, small.All(s => a1[s.Key].Combo.key == a2[s.Key].Combo.key), "同じ種で同じ割り当て（小さな席の表 " + small.Count + " 人）");
        Report(lines, ref failures, a1.Values.Select(a => a.Combo.key).Distinct().Count() == small.Count, "小さな席の表で組が重ならない");
        var changed = Enumerable.Range(2, 20).Any(seed => { var t = FaceCore.Assign(seed, small, manifest); return small.Any(s => t[s.Key].Combo.key != a1[s.Key].Combo.key); });
        Report(lines, ref failures, changed, "小さな席の表で種が変われば割り当てが変わる");
        ExpectThrow(lines, ref failures, "候補の組より多い席は容量不足で止まる", "容量不足", () =>
        {
            var n = FaceCore.CandidateCount(small[0], manifest) + 1;
            return FaceCore.Assign(1, Enumerable.Range(0, n).Select(i => new FaceSeat("over" + i, "over-" + i, small[0].Female, small[0].AgeLow, small[0].AgeHigh)).ToList(), manifest);
        });
    }

    // 組の足りる帯から 4 席（検査用）
    private static List<FaceSeat> SmallSeats(FaceManifest manifest)
    {
        foreach (var (female, low, high) in new[] { (false, 22, 34), (true, 22, 34), (false, 38, 52), (true, 38, 52) })
        {
            var probe = new FaceSeat("p", "p", female, low, high);
            if (FaceCore.CandidateCount(probe, manifest) >= 8)
                return Enumerable.Range(1, 4).Select(i => new FaceSeat("t" + i, "t-" + i, female, low, high)).ToList();
        }
        throw new InvalidOperationException("検査用の席の表を作れる帯が無い（どの帯も組が 8 未満）");
    }

    private static void CheckFixedAndSwitch(List<string> lines, ref int failures)
    {
        var fixedKeys = new[] { "asakura", "kuze", "mizuno", "enomoto" };
        var seats = PersonRoster.FaceSeats();
        Report(lines, ref failures, fixedKeys.All(k => seats.All(s => s.Key != k)), "固定の 4 人は席の表に無い（組の割り当てに入らない）");
        var previous = FaceArt.Enabled;
        var stopLogs = new List<string>();
        Application.LogCallback onLog = (condition, stack, type) =>
        {
            if (type == LogType.Error && condition.StartsWith("顔の絵を止め", StringComparison.Ordinal)) stopLogs.Add(condition);
        };
        Application.logMessageReceived += onLog;
        try
        {
            FaceArt.Enabled = false;
            Report(lines, ref failures, FaceArt.TextureOf("takase", FaceArt.Use.Sketch) == null, "切替え OFF のとき絵を作らない（今の 1 枚絵の経路）");
            FaceArt.Enabled = true;
            var nulls = fixedKeys.Count(k => FaceArt.TextureOf(k, FaceArt.Use.Sketch) == null && FaceArt.TextureOf(k, FaceArt.Use.Face) == null);
            Report(lines, ref failures, nulls == fixedKeys.Length, "切替え ON でも固定の 4 人は今の絵（" + nulls + " 人）");
            // 名簿の組で 77 人を配れるなら絵を作り、配れないなら今の 1 枚絵に戻して理由をログに 1 回だけ出す
            bool canAssign;
            try
            {
                FaceCore.Assign(PersonRoster.FaceSeed(), seats, FaceArt.Manifest());
                canAssign = true;
            }
            catch (InvalidOperationException)
            {
                canAssign = false;
            }
            var first = FaceArt.TextureOf("m-planning-staff-1", FaceArt.Use.Face);
            var second = FaceArt.TextureOf("takase", FaceArt.Use.Desk);
            if (canAssign)
                Report(lines, ref failures, first != null && second != null && stopLogs.Count == 0, "切替え ON で席の人の絵を組む（ログ " + stopLogs.Count + " 件）");
            else
                Report(lines, ref failures, first == null && second == null && stopLogs.Count == 1 && stopLogs[0].Contains("容量不足"),
                    "切替え ON で組が足りないと今の絵に戻り、理由がログに 1 回だけ出る（ログ " + stopLogs.Count + " 件）" + (stopLogs.Count > 0 ? "・" + stopLogs[0] : string.Empty));
        }
        finally
        {
            Application.logMessageReceived -= onLog;
            FaceArt.Enabled = previous;
        }
    }

    // 種を変えた後、前の種の絵は組み直しの合図（EndFrame）の前に残り、2 回目の合図の後に消える
    private static void CheckSeedSwap(List<string> lines, ref int failures)
    {
        var seats = SmallSeats(FaceArt.Manifest());
        var tableA = FaceArt.SetTable(101, seats);
        var textureA = FaceArt.TextureFor(tableA["t1"], FaceArt.Use.Face);
        FaceArt.SetTable(202, seats);
        var aliveBeforeSignal = textureA != null;
        FaceArt.EndFrame();
        var aliveAfterOne = textureA != null;
        FaceArt.EndFrame();
        var destroyed = textureA == null;
        Report(lines, ref failures, aliveBeforeSignal && aliveAfterOne && destroyed,
            "種を変えた後の前の種の絵: 合図の前は残る（" + aliveBeforeSignal + "）・1 回目の後も残る（" + aliveAfterOne + "）・2 回目の後に消える（" + destroyed + "）");
    }

    // Bust を使う人が増えても、先に表示した人の Bust は再合成しない
    private static void CheckLru(List<string> lines, ref int failures)
    {
        var combos = FaceArt.Manifest().combos;
        var people = FaceArt.LruPeople + 1;
        var sketches = new Texture2D[people];
        var busts = new Texture2D[people];
        var faces = new Texture2D[people];
        var oneCompositePerPerson = true;
        var cutAllUses = true;
        for (var i = 0; i < people; i++)
        {
            if (i > 0) FaceArt.EndFrame();
            var appearance = new FaceAppearance { Key = "lru" + i, PersonId = "lru-" + i, Band = "-", Combo = combos[i % combos.Length] };
            var before = FaceArt.Composites;
            sketches[i] = FaceArt.TextureFor(appearance, FaceArt.Use.Sketch);
            busts[i] = FaceArt.TextureFor(appearance, FaceArt.Use.Bust);
            faces[i] = FaceArt.TextureFor(appearance, FaceArt.Use.Face);
            if (FaceArt.Composites - before != 1) oneCompositePerPerson = false;
            if (FaceArt.CachedUses(appearance.PersonId) != 8) cutAllUses = false;
        }
        var oldestAliveBeforeSignal = sketches[0] != null && busts[0] != null;
        FaceArt.EndFrame();
        var oldestAliveAfterOne = sketches[0] != null && busts[0] != null;
        FaceArt.EndFrame();
        var oldestGone = sketches[0] == null && busts[0] != null;
        var newerAlive = true;
        for (var i = 1; i < people; i++)
            if (sketches[i] == null || busts[i] == null) newerAlive = false;
        Report(lines, ref failures, oldestAliveBeforeSignal && oldestAliveAfterOne && oldestGone && newerAlive,
            "Sketch は " + people + " 人目で最古の分を合図の後に外し、その人の Bust は残す");
        Report(lines, ref failures, faces[0] != null, "追い出した人の Face（ほかの用途）は残る");
        Report(lines, ref failures, oneCompositePerPerson && cutAllUses, "人ごとに合成は 1 回で、その 1 枚から全 8 用途を切り出す（合成 1 回ずつ・用途数 8）");
    }

    private static void CheckWarmBusts(List<string> lines, ref int failures)
    {
        var seats = PersonRoster.FaceSeats();
        FaceArt.SetTable(PersonRoster.FaceSeed(), seats);
        var before = FaceArt.Composites;
        var priority = new List<string> { "kuze" };   // 固定の 4 人は飛ばす
        priority.AddRange(seats.Skip(5).Select(seat => seat.Key));
        var timer = System.Diagnostics.Stopwatch.StartNew();
        var stages = FaceArt.WarmLoadingStages(priority).Count();
        timer.Stop();
        var loaded = FaceArt.Composites - before;
        var first = seats[5];
        var firstReady = FaceArt.CachedUses(first.PersonId) > 1;
        Report(lines, ref failures, stages == loaded && loaded >= 1 && loaded <= FaceArt.LoadingMaxPeople && firstReady
            && (loaded == FaceArt.LoadingMaxPeople || timer.ElapsedMilliseconds >= FaceArt.LoadingBudgetMs),
            "ローディングは渡した順の先頭から全用途を組み、" + FaceArt.LoadingBudgetMs + " ms か " + FaceArt.LoadingMaxPeople + " 人で止める（" + loaded + " 人・" + timer.ElapsedMilliseconds + " ms・1 人 " + (loaded == 0 ? 0 : timer.ElapsedMilliseconds / loaded) + " ms）");
        // 残りの人も組み、全員の Bust が追い出されずに残り、2 回目は合成し直さない（人事情報で描き直さない）
        var all = seats.Select(seat => FaceArt.TextureOf(seat.Key, FaceArt.Use.Bust)).ToArray();
        var afterAll = FaceArt.Composites;
        var again = seats.Select(seat => FaceArt.TextureOf(seat.Key, FaceArt.Use.Bust)).ToArray();
        var kept = all.All(texture => texture != null) && all.SequenceEqual(again) && FaceArt.Composites == afterAll;
        var bytes = all.Where(texture => texture != null).Sum(texture => (long)texture.width * texture.height * 4);
        Report(lines, ref failures, kept, "全員（" + seats.Count + " 人）の Bust を残し、2 回目は合成し直さない（RGBA32 " + bytes + " バイト）");
    }

    private static void CompareWithReference(string label, string relative, byte[] actual, double limit, double meanLimit, List<string> lines, ref int failures)
    {
        var path = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", "..", "scratch", "dec097", "people", "runtime-ref", relative));
        if (!File.Exists(path))
        {
            Report(lines, ref failures, false, label + ": 見本が無い " + path);
            return;
        }
        var expected = FaceArt.Decode(File.ReadAllBytes(path), out var ew, out var eh);
        if (ew != FaceCore.Width || eh != FaceCore.Height || actual.Length != expected.Length)
        {
            Report(lines, ref failures, false, label + ": 大きさが違う（見本 " + ew + "×" + eh + "）");
            return;
        }
        double maxAlpha = 0, maxColor = 0, sum = 0;
        for (var i = 0; i < expected.Length; i += 4)
        {
            var alphaE = expected[i + 3];
            var alphaA = actual[i + 3];
            maxAlpha = Math.Max(maxAlpha, Math.Abs(alphaE - alphaA));
            sum += Math.Abs(alphaE - alphaA);
            for (var c = 0; c < 3; c++)
            {
                var d = Math.Abs(expected[i + c] * alphaE / 255.0 - actual[i + c] * alphaA / 255.0);
                maxColor = Math.Max(maxColor, d);
                sum += d;
            }
        }
        var mean = sum / (expected.Length);
        var ok = maxAlpha <= limit && maxColor <= limit && mean <= meanLimit;
        Report(lines, ref failures, ok, label + ": 最大 alpha 差 " + maxAlpha + "・最大 色差 " + maxColor.ToString("F2") + "（許す " + limit + "）・平均差 " + mean.ToString("F4") + (meanLimit < double.MaxValue ? "（許す " + meanLimit + "）" : string.Empty));
    }

    // 組んだ絵を runtime-ref/actual/ に書き出す（見本と目で並べるため）
    private static void SavePng(string relative, byte[] rgba)
    {
        var path = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", "..", "scratch", "dec097", "people", "runtime-ref", relative));
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        var texture = FaceArt.ToTexture(rgba, FaceCore.Width, FaceCore.Height, true);
        try { File.WriteAllBytes(path, texture.EncodeToPNG()); }
        finally { UnityEngine.Object.DestroyImmediate(texture); }
    }

    private static void ExpectThrow(List<string> lines, ref int failures, string label, string message, Func<object> action)
    {
        try
        {
            action();
            Report(lines, ref failures, false, label + "（止まらなかった）");
        }
        catch (InvalidOperationException e)
        {
            Report(lines, ref failures, e.Message.Contains(message), label + "（" + e.Message + "）");
        }
    }

    private static void Report(List<string> lines, ref int failures, bool ok, string label)
    {
        lines.Add((ok ? "OK  " : "NG  ") + label);
        if (!ok) failures++;
    }
}
