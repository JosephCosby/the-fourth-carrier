using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Debug = UnityEngine.Debug;

// 実行中のラフ画の処理（RoomRough）を、見本と並べる。発注書 scratch/dec097/soft-room/order-rt2-api-meeting.md の完了条件 2・4・6。
// 道は 3 通り（実行中の処理・書き出した絵・ふつうの 3D）を通す。board は BoardView.TryBuildRoom3D、meeting は rough を立てた MeetingRoomView の道そのもの。
// 見本: board は make-room-rough.py が書いた board-room-rough.jpg、meeting は r1-check の meeting-room-rough.jpg。
// 合否: 道の名前・見本との差（plain は別の閾値）・実行中の処理とふつうの 3D の差（閾値は parity.txt の先頭に書く）。
// 起動: -executeMethod RoomRoughParity.Run -out <フォルダ> [-room board|meeting] [-share none]。
// 書くもの: <room>-<道>.png（1920×1080）・runtime-vs-reference.png（左: 見本・右: 実行中の処理）・parity.txt（道・時間・平均絶対差）
// -share none は取締役会の部屋の Share を外して組む（Share が無くても複製の後始末が落ちないことの確かめ・board のときだけ）。
public static class RoomRoughParity
{
    // 合否の閾値: 見本との平均絶対差（同じ Python を乱数の種 5 と 6 で回した差が 4.22）・実行中の処理とふつうの 3D の差（処理がかかっていること）
    const double MaxMadVsReference = 8;
    // 戻り道（ふつうの 3D）の見本との差。取締役会で前は 10.21・複製を先に消した壊れた版は 25.07（部品の欠けを通さない）
    const double MaxMadPlainVsReference = 15;
    const double MinMadRuntimeVsPlain = 6;
    // 作業物の置き場。環境変数 CARRIER_SCRATCH_DIR で変える（既定はリポジトリ直下の scratch）
    static readonly string ScratchDir = System.Environment.GetEnvironmentVariable("CARRIER_SCRATCH_DIR") ?? Path.GetFullPath(Path.Combine(Application.dataPath, "../../../scratch"));
    static readonly string BoardReference = ScratchDir + "/dec097/soft-room/parts/board-room-rough.jpg";
    static readonly string MeetingReference = ScratchDir + "/dec097/soft-room/r1-check/meeting-room-rough.jpg";

    // 道を 1 つ組んで描いた結果。実行中の処理の内訳は、部屋を外す前に文字にしておく
    struct Built
    {
        public Texture2D Shot;
        public string Route;
        public long BuildMs;
        public long ReadMs;
        public string Stats;
        // 段の確かめ: 採用した段・段ごとの総和・採用した段の光ありの総和
        public int Aa;
        public string Tried;
        public long LitSum;
    }

    // 直近の Check が組んだ道（段の確かめが既定の道として読む）
    static Built _last;

    public static void Run()
    {
        var outArg = Arg("-out");
        if (outArg == null) throw new InvalidOperationException("-out <フォルダ> が無い");
        var room = Arg("-room") ?? "board";
        if (room != "board" && room != "meeting" && room != "hq") throw new InvalidOperationException("-room は board・meeting・hq");
        var shareOff = Arg("-share") == "none";
        if (shareOff && room != "board") throw new InvalidOperationException("-share none は -room board のときだけ");
        var outDir = Path.GetFullPath(outArg);
        Directory.CreateDirectory(outDir);
        ShaderUtil.allowAsyncCompilation = false;
        BoardView.ShareOffForCheck = shareOff;
        var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        foreach (var g in scene.GetRootGameObjects()) UnityEngine.Object.DestroyImmediate(g);

        var reference = new Texture2D(2, 2, TextureFormat.RGBA32, false);
        var referencePath = room == "meeting" ? MeetingReference : BoardReference;
        if (!reference.LoadImage(File.ReadAllBytes(referencePath))) throw new InvalidOperationException("見本を読めない: " + referencePath);
        var report = new StringBuilder();
        var failures = 0;
        Texture2D runtime = null, plain = null;
        try
        {
            if (room == "hq") failures += RunHq(outDir, report);
            else failures += RunMeetingRooms(room, outDir, reference, report, ref runtime, ref plain);
        }
        finally
        {
            RoomRough.FailForCheck = false;
            BoardView.ShareOffForCheck = false;
            MeetingRoomView.RoughPictureOff = false;
            RoomMsaa.ResetForCheck();
            BoardView.ReleaseRoom3D();
            UnityEngine.Object.DestroyImmediate(reference);
            if (runtime != null) UnityEngine.Object.DestroyImmediate(runtime);
            if (plain != null) UnityEngine.Object.DestroyImmediate(plain);
        }
        File.WriteAllText(Path.Combine(outDir, "parity.txt"), report.ToString(), new UTF8Encoding(false));
        Debug.Log("RoomRoughParity: " + outDir + "\n" + report);
        if (failures > 0) throw new InvalidOperationException("RoomRoughParity: 戻り順か差の閾値が期待と違う（" + failures + " 件）");
    }

    static int RunMeetingRooms(string room, string outDir, Texture2D reference, StringBuilder report, ref Texture2D runtime, ref Texture2D plain)
    {
        var failures = 0;
        report.AppendFormat(CultureInfo.InvariantCulture, "debugtag={0}\n", ScreenTag.Enabled);
        // 赤の確かめ（-check red）: 光ありの総和の検査を外す。総和 0 の絵が出るか、既存の遮へいの検査（CheckOccluders）が plain に戻すかを見る
        if (Arg("-check") == "red")
        {
            RoomRough.FailForCheck = false;
            RoomMsaa.ResetForCheck();
            RoomMsaa.ZeroAboveForCheck = 0;
            RoomMsaa.CheckOffForCheck = true;
            var red = BuildRoom(room, false);
            var mad = MeanAbsDiff(reference, red.Shot);
            var broken = red.Route == "runtime" && red.LitSum == 0 && mad > MaxMadPlainVsReference;
            report.AppendFormat(CultureInfo.InvariantCulture, "red_{0} check_off path={1} aa={2} lit_sum={3} mad_vs_reference={4:F2} broken={5}\n", room, red.Route, red.Aa, red.LitSum, mad, broken);
            UnityEngine.Object.DestroyImmediate(red.Shot);
            RoomMsaa.ResetForCheck();
            return 0;
        }
        // -check route -expect runtime|plain: URL の語（-opts debugtag&rtroughfail-<段>）の確かめ。書き出した絵の道は外す（実行中の処理が戻ったことを plain で見る）
        if (Arg("-check") == "route")
        {
            var expect = Arg("-expect") ?? "runtime";
            var route = RouteOf(room, out var error);
            var routeOk = route == expect;
            report.AppendFormat(CultureInfo.InvariantCulture, "check=route expected={0} path={1} ok={2}{3}\n", expect, route, routeOk, error == null ? string.Empty : " error=" + error);
            return routeOk ? 0 : 1;
        }
        {
            report.AppendFormat(CultureInfo.InvariantCulture, "room={0} thresholds: mad_vs_reference < {1} (runtime, picture); mad_vs_reference < {2} (plain); mad_runtime_vs_plain > {3}\n",
                room, MaxMadVsReference, MaxMadPlainVsReference, MinMadRuntimeVsPlain);
            failures += Check(room, outDir, reference, report, "runtime", false, false, out runtime);
            var defaults = _last;
            // 取締役会は書き出した絵へ戻らない（BoardView.RenderRoom3D）
            if (room != "board")
            {
                failures += Check(room, outDir, reference, report, "picture", true, false, out var picture);
                UnityEngine.Object.DestroyImmediate(picture);
            }
            failures += Check(room, outDir, reference, report, "plain", true, true, out plain);
            var apart = MeanAbsDiff(runtime, plain);
            var ok = apart > MinMadRuntimeVsPlain;
            report.AppendFormat(CultureInfo.InvariantCulture, "mad_runtime_vs_plain={0:F2} ok={1}\n", apart, ok);
            if (!ok) failures++;
            // 失敗の段を真似る道（URL の語 rtroughfail-<段> と同じ道・発注 WV2）: どの段でもふつうの 3D に戻り、外へ例外が出ない
            foreach (var stage in RoomRough.RenderStages)
            {
                RoomRough.FailStageForCheck = stage;
                var route = RouteOf(room, out var error);
                var stageOk = route == "plain";
                report.AppendFormat(CultureInfo.InvariantCulture, "fail_stage={0} path={1} ok={2}{3}\n", stage, route, stageOk, error == null ? string.Empty : " error=" + error);
                if (!stageOk) failures++;
            }
            failures += RoomMsaaChecks(room, outDir, report, defaults, runtime);
        }
        return failures;
    }

    // 書き出した絵の道を外して部屋を組み、描いた道を返す。外へ出た例外は error に入れて "exception"
    static string RouteOf(string room, out string error)
    {
        error = null;
        // 直前の Check（plain）が立てたままだと、段の真似でなく FailForCheck で戻ってしまう
        RoomRough.FailForCheck = false;
        try
        {
            var built = room == "meeting" ? BuildMeeting(true) : BuildBoard();
            UnityEngine.Object.DestroyImmediate(built.Shot);
            return built.Route;
        }
        catch (Exception e)
        {
            error = e.Message;
            return "exception";
        }
        finally
        {
            RoomRough.FailStageForCheck = null;
        }
    }

    // failRuntime: 実行中の処理に投げさせる（戻り道を通す）。pictureOff: 書き出した絵の道も外す
    // shot は呼び出し側が消す
    static int Check(string room, string outDir, Texture2D reference, StringBuilder report, string expected, bool failRuntime, bool pictureOff, out Texture2D shot)
    {
        RoomRough.FailForCheck = failRuntime;
        var built = room == "meeting" ? BuildMeeting(pictureOff) : BuildBoard();
        _last = built;
        shot = built.Shot;
        File.WriteAllBytes(Path.Combine(outDir, room + "-" + expected + ".png"), shot.EncodeToPNG());
        var mad = MeanAbsDiff(reference, shot);
        var ok = built.Route == expected && (expected == "plain" ? mad < MaxMadPlainVsReference : mad < MaxMadVsReference);
        report.AppendFormat(CultureInfo.InvariantCulture, "expected={0} path={1} ok={2} build+render_ms={3} readback_ms={4} mad_vs_reference={5:F2}{6}\n",
            expected, built.Route, ok, built.BuildMs, built.ReadMs, mad, built.Stats);
        if (expected == "runtime") WriteSideBySide(Path.Combine(outDir, "runtime-vs-reference.png"), reference, shot);
        return ok ? 0 : 1;
    }

    static Built BuildBoard()
    {
        BoardView.ReleaseRoom3D();
        RoomMsaa.LastAdopted = 0;
        RoomMsaa.LastTried = null;
        var watch = Stopwatch.StartNew();
        if (!BoardView.TryBuildRoom3D()) throw new InvalidOperationException("取締役会の部屋を組めない");
        var built = watch.ElapsedMilliseconds;
        watch.Restart();
        var shot = Read(BoardView.Room3DPicture);
        return new Built { Shot = shot, Route = BoardView.Room3DPath, BuildMs = built, ReadMs = watch.ElapsedMilliseconds, Stats = StatsOf(BoardView.Room3DRough), Aa = RoomMsaa.LastAdopted, Tried = RoomMsaa.LastTried, LitSum = RoomMsaa.LastLitSum };
    }

    static Built BuildMeeting(bool pictureOff)
    {
        MeetingRoomView.RoughPictureOff = pictureOff;
        RoomMsaa.LastAdopted = 0;
        RoomMsaa.LastTried = null;
        var watch = Stopwatch.StartNew();
        var view = new MeetingRoomView(MeetingRoomView.LoadRuntimeTexture, MeetingRoomView.DefaultWidth, true);
        try
        {
            var built = watch.ElapsedMilliseconds;
            watch.Restart();
            var shot = Read(view.Target);
            return new Built { Shot = shot, Route = view.RenderPath, BuildMs = built, ReadMs = watch.ElapsedMilliseconds, Stats = StatsOf(view.Rough), Aa = RoomMsaa.LastAdopted, Tried = RoomMsaa.LastTried, LitSum = RoomMsaa.LastLitSum };
        }
        finally
        {
            view.Dispose();
        }
    }

    // 段の確かめの組み直し。前の確かめが立てた FailForCheck を外してから組む
    static Built BuildRoom(string room, bool pictureOff)
    {
        RoomRough.FailForCheck = false;
        return room == "meeting" ? BuildMeeting(pictureOff) : BuildBoard();
    }

    // 取締役会・経営会議の段の確かめ（発注書 WV3 の完了条件 3・4）。既定の道（defaults）に対して、段 4・段 1・全段 0 を Editor の変数で立てて組み直す
    static int RoomMsaaChecks(string room, string outDir, StringBuilder report, Built defaults, Texture2D defaultShot)
    {
        var failures = 0;
        var okA = defaults.Aa == 8 && defaults.Route == "runtime";
        report.AppendFormat(CultureInfo.InvariantCulture, "check_a room={0} aa={1} path={2} tried={3} ok={4}\n", room, defaults.Aa, defaults.Route, defaults.Tried, okA);
        if (!okA) failures++;

        RoomMsaa.ResetForCheck();
        RoomMsaa.ZeroAboveForCheck = 4;
        var b = BuildRoom(room, false);
        var madB = MeanAbsDiff(defaultShot, b.Shot);
        var okB = b.Aa == 4 && b.Route == "runtime" && madB < MaxMadVsReference;
        report.AppendFormat(CultureInfo.InvariantCulture, "check_b room={0} aa={1} path={2} mad_vs_default={3:F2} tried={4} ok={5}\n", room, b.Aa, b.Route, madB, b.Tried, okB);
        if (!okB) failures++;
        UnityEngine.Object.DestroyImmediate(b.Shot);

        RoomMsaa.ResetForCheck();
        RoomMsaa.ZeroAboveForCheck = 1;
        var c = BuildRoom(room, false);
        var okC = c.Aa == 1 && c.Route == "runtime";
        report.AppendFormat(CultureInfo.InvariantCulture, "check_c room={0} aa={1} path={2} tried={3} ok={4}\n", room, c.Aa, c.Route, c.Tried, okC);
        if (!okC) failures++;
        UnityEngine.Object.DestroyImmediate(c.Shot);

        RoomMsaa.ResetForCheck();
        RoomMsaa.ZeroAboveForCheck = 0;
        if (room == "board") BoardView.ReleaseRoom3D();
        var before = CountTargets(out _);
        var d = BuildRoom(room, true);
        if (room == "board") BoardView.ReleaseRoom3D();
        var after = CountTargets(out _);
        var okD = d.Route == "plain" && d.Aa == 0 && before == after;
        report.AppendFormat(CultureInfo.InvariantCulture, "check_d room={0} path={1} aa={2} tried={3} rt_before={4} rt_after={5} ok={6}\n", room, d.Route, d.Aa, d.Tried, before, after, okD);
        if (!okD) failures++;
        UnityEngine.Object.DestroyImmediate(d.Shot);
        RoomMsaa.ResetForCheck();
        return failures;
    }

    // 実行中の処理の内訳（描けたときだけ。部屋を外す前に読む）
    static string StatsOf(RoomRough rough)
    {
        if (rough == null) return string.Empty;
        return string.Format(CultureInfo.InvariantCulture, " groups={0} meshes_copied={1} in_place={2} laps[{3}]", rough.GroupCount, rough.MeshesCopied, rough.MeshesInPlace, rough.Timing);
    }

    static Texture2D Read(RenderTexture rt)
    {
        var previous = RenderTexture.active;
        var shot = new Texture2D(rt.width, rt.height, TextureFormat.RGB24, false);
        RenderTexture.active = rt;
        shot.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0);
        shot.Apply();
        RenderTexture.active = previous;
        return shot;
    }

    // 各画素・各チャンネルの差の絶対値の平均（0〜255）。大きさが違うときは NaN
    static double MeanAbsDiff(Texture2D a, Texture2D b)
    {
        if (a.width != b.width || a.height != b.height) return double.NaN;
        var pa = a.GetPixels32();
        var pb = b.GetPixels32();
        long sum = 0;
        for (var i = 0; i < pa.Length; i++)
            sum += Math.Abs(pa[i].r - pb[i].r) + Math.Abs(pa[i].g - pb[i].g) + Math.Abs(pa[i].b - pb[i].b);
        return sum / (3.0 * pa.Length);
    }

    static void WriteSideBySide(string file, Texture2D left, Texture2D right)
    {
        var both = new Texture2D(left.width + right.width, Math.Max(left.height, right.height), TextureFormat.RGB24, false);
        both.SetPixels32(0, 0, left.width, left.height, left.GetPixels32());
        both.SetPixels32(left.width, 0, right.width, right.height, right.GetPixels32());
        both.Apply();
        File.WriteAllBytes(file, both.EncodeToPNG());
        UnityEngine.Object.DestroyImmediate(both);
    }

    static string Arg(string name)
    {
        var args = Environment.GetCommandLineArgs();
        for (var i = 0; i + 1 < args.Length; i++)
            if (args[i] == name) return args[i + 1];
        return null;
    }
    // ---- 本社（-room hq）。発注書 scratch/dec097/soft-room/order-hq2-runtime.md の完了条件 3〜12 ----
    // 見本は親の Python の本社の絵（1920・コマ 0 と 53）を 2×2 の平均で 960 に縮めたもの（実行中の処理は公開先と同じ 960 で描く）。
    // -check route -expect runtime|plain: 本社を組んでコマ 0・53 を描いた道だけを見る（URL の語の確かめ: -opts rtrough0・-opts debugtag&rtroughfail-<段>）
    static readonly string HqReferenceDir = ScratchDir + "/dec097/soft-room/hq";
    // 板の重なり: 見本の桃色・緑の 2 枚から出した板の範囲と、実行中の板の RT の範囲の重なり（交わり / 結び）
    const double MinPlateOverlap = 0.90;
    // 線のゆがみ（WOB1）の基準は WOB1 の前に撮った本社の絵（wob1/baseline-hq）。w50 は語 rtwobble50 の本社の絵（rtwobble25 の確かめが、ゆがみが 50 より弱いことを読む）
    static readonly string WobbleDir = ScratchDir + "/dec097/soft-room/wob1";

    static int RunHq(string outDir, StringBuilder report)
    {
        var failures = 0;
        if (Arg("-check") == "red") return HqRedCheck(report);
        report.AppendFormat(CultureInfo.InvariantCulture, "room=hq debugtag={0} rtrough0={1} thresholds: mad_vs_reference < {2} (runtime f0,f53); < {3} (plain, frames); mad_runtime_vs_plain > {4}; plate_overlap > {5}\n",
            ScreenTag.Enabled, LaunchOptions.Has("rtrough0"), MaxMadVsReference, MaxMadPlainVsReference, MinMadRuntimeVsPlain, MinPlateOverlap);
        try
        {
            if (Arg("-check") == "route")
            {
                var expect = Arg("-expect") ?? "runtime";
                var route = HqRoute(null, out _);
                var ok = route == expect;
                report.AppendFormat(CultureInfo.InvariantCulture, "check=route expected={0} path={1} ok={2}\n", expect, route, ok);
                return ok ? 0 : 1;
            }
            var ref0 = Half(LoadPng(HqReferenceDir + "/f00/hq-rough.png"));
            var ref53 = Half(LoadPng(HqReferenceDir + "/f53/hq-rough.png"));
            var refPlate = PlateAlpha(HqReferenceDir + "/f53/hq-plates-m.png", HqReferenceDir + "/f53/hq-plates-g.png");

            // 取締役会の部屋を先に組む（取締役会の絵の置き場は静的に持ち続けるので、RT の数の比べに混ぜない）
            if (!BoardView.TryBuildRoom3D()) throw new InvalidOperationException("取締役会の部屋を組めない");

            var framesDir = Path.Combine(outDir, "frames");
            Directory.CreateDirectory(framesDir);
            RoomMsaa.LastAdopted = 0;
            var runtime = HqFrames("runtime", null, framesDir, report, out var runtimeStats, out var runtimeOk);
            var runtimeAa = RoomMsaa.LastAdopted;
            report.Append(runtimeStats);
            if (!runtimeOk) failures++;
            failures += Compare(report, "runtime f00 vs reference", ref0, runtime[0], MaxMadVsReference, true);
            failures += Compare(report, "runtime f53 vs reference", ref53, runtime[53], MaxMadVsReference, true);
            WriteSideBySide(Path.Combine(outDir, "runtime-vs-reference-f00.png"), ref0, runtime[0]);
            WriteSideBySide(Path.Combine(outDir, "runtime-vs-reference-f53.png"), ref53, runtime[53]);
            failures += WobbleChecks(report, ref0, ref53, runtime);

            // 板の重なり（コマ 53）: 机に隠れる下の半分が消えていないと、見本の範囲より大きくなる
            var view = HqProposalView.Room3D;
            if (view.Rough == null)
            {
                report.Append("plate_overlap_f53=none ok=False（ラフ画の処理が外れた。板の重なりと RT の数は見られない）\n");
                return failures + 2;
            }
            var plate = ReadRgba(view.Rough.PlateTarget);
            var overlap = Overlap(refPlate, plate);
            var overlapOk = overlap > MinPlateOverlap;
            report.AppendFormat(CultureInfo.InvariantCulture, "plate_overlap_f53={0:F3} ok={1}\n", overlap, overlapOk);
            if (!overlapOk) failures++;
            File.WriteAllBytes(Path.Combine(outDir, "plate-f53.png"), plate.EncodeToPNG());
            UnityEngine.Object.DestroyImmediate(plate);

            // RT を放す: 本社 → 取締役会 → 本社で数が前後同じ。取締役会の画面にいる間、本社の RT は 0
            var atHq = CountTargets(out var atHqCreated);
            HqProposalView.ReleaseRoom3DTargets();
            if (!BoardView.TryBuildRoom3D()) throw new InvalidOperationException("取締役会の部屋を組めない");
            var atBoard = CountTargets(out var atBoardCreated);
            if (!HqProposalView.EnsureRoom3D()) throw new InvalidOperationException("本社の部屋の置き場を作り直せない");
            view.SetFrame(0);
            view.SetFrame(53);
            var back = Read(view.Target);
            File.WriteAllBytes(Path.Combine(outDir, "hq-runtime-f53-again.png"), back.EncodeToPNG());
            var atHqAgain = CountTargets(out var atHqAgainCreated);
            var again = MeanAbsDiff(runtime[53], back);
            UnityEngine.Object.DestroyImmediate(back);
            var countOk = atHq == atHqAgain && atHqCreated == atHqAgainCreated && atHq - atBoard == 8 && view.RenderPath == "runtime" && again < 0.5;
            report.AppendFormat(CultureInfo.InvariantCulture, "render_textures hq={0}(created {1}) board={2}(created {3}) hq_again={4}(created {5}) hq_owned={6} f53_again_mad={7:F2} path={8} ok={9}\n",
                atHq, atHqCreated, atBoard, atBoardCreated, atHqAgain, atHqAgainCreated, atHq - atBoard, again, view.RenderPath, countOk);
            if (!countOk) failures++;

            // 戻り道 2: ふつうの 3D（光ありの段で失敗を返す）
            var plain = HqFrames("plain", "lit", null, report, out _, out var plainOk);
            if (!plainOk) failures++;
            failures += Compare(report, "plain f00 vs reference", ref0, plain[0], MaxMadPlainVsReference, true);
            failures += Compare(report, "plain f53 vs reference", ref53, plain[53], MaxMadPlainVsReference, true);
            foreach (var index in new[] { 0, 26, 40, 53 })
            {
                File.WriteAllBytes(Path.Combine(outDir, "hq-plain-f" + index.ToString("00", CultureInfo.InvariantCulture) + ".png"), plain[index].EncodeToPNG());
                failures += Compare(report, "runtime vs plain f" + index.ToString("00", CultureInfo.InvariantCulture), runtime[index], plain[index], MinMadRuntimeVsPlain, false);
            }

            // 失敗の段を真似る道（URL の語 rtroughfail-<段> と同じ道）: どの段でもふつうの 3D に戻り、外へ例外が出ない
            foreach (var stage in RoomRough.FrameStages)
            {
                var route = HqRoute(stage, out var error);
                var ok = route == "plain";
                report.AppendFormat(CultureInfo.InvariantCulture, "fail_stage={0} path={1} ok={2}{3}\n", stage, route, ok, error == null ? string.Empty : " error=" + error);
                if (!ok) failures++;
            }

            // 戻り道 3: 連番 JPG（ふつうの 3D の置き場も作れない）
            HqRoomView.FailForCheck = true;
            var framesRoute = HqRoute(null, out _);
            HqRoomView.FailForCheck = false;
            // 画素は元のファイルで比べる（取り込みで 2 の累乗に縮むため）。Resources にあることは道の条件として見る
            var framesOk = framesRoute == "frames" && Resources.Load<Texture2D>("Hq/hq3d-f00") != null;
            var jpg0 = LoadPng("Assets/UI/Hq/Resources/Hq/hq3d-f00.jpg");
            var jpg53 = LoadPng(Application.streamingAssetsPath + "/hq3d/f53.jpg");
            report.AppendFormat(CultureInfo.InvariantCulture, "expected=frames path={0} ok={1}\n", framesRoute, framesOk);
            if (!framesOk) failures++;
            failures += Compare(report, "frames f00 vs reference", ref0, jpg0, MaxMadPlainVsReference, true);
            failures += Compare(report, "frames f53 vs reference", ref53, jpg53, MaxMadPlainVsReference, true);
            failures += HqMsaaChecks(report, runtime, runtimeAa, runtimeOk);
        }
        finally
        {
            RoomRough.FailStageForCheck = null;
            HqRoomView.FailForCheck = false;
            HqProposalView.ResetRoom3DForCheck();
        }
        return failures;
    }

    // 本社を組んで 0〜53 を順に描く。failStage は失敗を返させる段（null は無し）。framesDir があればコマ 26〜53 と 0 を PNG に書く
    static Texture2D[] HqFrames(string expected, string failStage, string framesDir, StringBuilder report, out string stats, out bool ok)
    {
        HqProposalView.ResetRoom3DForCheck();
        RoomRough.FailStageForCheck = failStage;
        var watch = Stopwatch.StartNew();
        if (!HqProposalView.EnsureRoom3D()) throw new InvalidOperationException("本社の部屋を組めない");
        var buildMs = watch.ElapsedMilliseconds;
        var view = HqProposalView.Room3D;
        var shots = new Texture2D[HqRoomView.FrameCount];
        var paths = new System.Collections.Generic.HashSet<string>();
        double[] still = new double[5], moving = new double[5];
        int stillCount = 0, movingCount = 0;
        double firstMs = 0;
        for (var index = 0; index < HqRoomView.FrameCount; index++)
        {
            watch.Restart();
            view.SetFrame(index);
            var frameMs = watch.Elapsed.TotalMilliseconds;
            if (index == 0) firstMs = frameMs;
            paths.Add(view.RenderPath);
            if (view.Rough != null && index > 0)
            {
                var ms = view.Rough.FrameMs;
                var bucket = ms[0] > 0 ? moving : still;
                for (var k = 0; k < 5; k++) bucket[k] += ms[k];
                if (ms[0] > 0) movingCount++;
                else stillCount++;
            }
            shots[index] = Read(view.Target);
            if (framesDir != null && (index == 0 || index >= 26))
                File.WriteAllBytes(Path.Combine(framesDir, "hq-" + expected + "-f" + index.ToString("00", CultureInfo.InvariantCulture) + ".png"), shots[index].EncodeToPNG());
        }
        var path = string.Join(",", paths);
        ok = path == expected;
        report.AppendFormat(CultureInfo.InvariantCulture, "expected={0} path={1} ok={2} build+lut_ms={3} frame0_ms={4:F1} groups={5} meshes_copied={6} in_place={7}\n",
            expected, path, ok, buildMs, firstMs, view.Rough?.GroupCount ?? 0, view.Rough?.MeshesCopied ?? 0, view.Rough?.MeshesInPlace ?? 0);
        stats = string.Format(CultureInfo.InvariantCulture,
            "editor_cpu_ms moving(n={0}) lit={1:F2} id={2:F2} blur={3:F2} plate={4:F2} finish={5:F2} | still(n={6}) plate={7:F2} finish={8:F2}\n",
            movingCount, Avg(moving[0], movingCount), Avg(moving[1], movingCount), Avg(moving[2], movingCount), Avg(moving[3], movingCount), Avg(moving[4], movingCount),
            stillCount, Avg(still[3], stillCount), Avg(still[4], stillCount));
        return shots;
    }

    static double Avg(double sum, int count) => count == 0 ? 0 : sum / count;

    // 本社を組んでコマ 0・53 を描いた道（runtime・plain・frames）。外へ出た例外は error に入れて "exception" を返す
    static string HqRoute(string failStage, out string error)
    {
        error = null;
        HqProposalView.ResetRoom3DForCheck();
        RoomRough.FailStageForCheck = failStage;
        try
        {
            if (!HqProposalView.EnsureRoom3D()) return "frames";
            var view = HqProposalView.Room3D;
            view.SetFrame(0);
            var first = view.RenderPath;
            view.SetFrame(53);
            return first == view.RenderPath ? first : first + ">" + view.RenderPath;
        }
        catch (Exception e)
        {
            error = e.Message;
            return "exception";
        }
        finally
        {
            RoomRough.FailStageForCheck = null;
        }
    }

    // 本社の段の確かめ（発注書 WV3 の完了条件 3・4）。既定の道（defaultFrames・defaultAa）に対して、段 4・段 1 を組み直し、全段 0 ではふつうの 3D に戻ることを見る
    static int HqMsaaChecks(StringBuilder report, Texture2D[] defaultFrames, int defaultAa, bool defaultOk)
    {
        var failures = 0;
        var okA = defaultAa == 8 && defaultOk;
        report.AppendFormat(CultureInfo.InvariantCulture, "check_a room=hq aa={0} path_runtime_all_frames={1} ok={2}\n", defaultAa, defaultOk, okA);
        if (!okA) failures++;
        failures += HqSegmentCheck(report, "b", 4, defaultFrames, true);
        failures += HqSegmentCheck(report, "c", 1, defaultFrames, false);

        RoomRough.FailForCheck = false;
        RoomMsaa.ResetForCheck();
        RoomMsaa.ZeroAboveForCheck = 0;
        HqProposalView.ResetRoom3DForCheck();
        var before = CountTargets(out _);
        var route = HqRoute(null, out var error);
        var rough = HqProposalView.Room3D == null || HqProposalView.Room3D.Rough == null;
        var during = CountTargets(out _);
        var aaD = RoomMsaa.LastAdopted;
        var triedD = RoomMsaa.LastTried;
        HqProposalView.ResetRoom3DForCheck();
        var after = CountTargets(out _);
        var okD = route == "plain" && error == null && rough && aaD == 0 && before == after;
        report.AppendFormat(CultureInfo.InvariantCulture, "check_d room=hq path={0} aa={1} tried={2} rough_dropped={3} rt_before={4} rt_plain={5} rt_after={6} error={7} ok={8}\n", route, aaD, triedD, rough, before, during, after, error, okD);
        if (!okD) failures++;
        RoomMsaa.ResetForCheck();

        var okE = defaultOk && route == "plain";
        report.AppendFormat(CultureInfo.InvariantCulture, "check_e normal_runtime_all_frames={0} zero_path={1} ok={2}\n", defaultOk, route, okE);
        if (!okE) failures++;
        return failures;
    }

    // 本社の段（aa）の確かめ: 段 aa だけを残し（上の段は総和 0 として捨てる）、組み直して runtime で出るかを見る。requireClose は既定の絵との差の閾値を掛ける
    static int HqSegmentCheck(StringBuilder report, string name, int aa, Texture2D[] defaultFrames, bool requireClose)
    {
        RoomRough.FailForCheck = false;
        RoomMsaa.ResetForCheck();
        RoomMsaa.ZeroAboveForCheck = aa;
        RoomMsaa.LastAdopted = 0;
        var frames = HqFrames("runtime", null, null, report, out _, out var ok);
        var adopted = RoomMsaa.LastAdopted;
        var tried = RoomMsaa.LastTried;
        var mad = MeanAbsDiff(defaultFrames[53], frames[53]);
        var good = adopted == aa && ok && (!requireClose || mad < MaxMadVsReference);
        report.AppendFormat(CultureInfo.InvariantCulture, "check_{0} room=hq zero_above={1} aa={2} path_runtime_all_frames={3} mad_vs_default_f53={4:F2} tried={5} ok={6}\n", name, aa, adopted, ok, mad, tried, good);
        foreach (var frame in frames) UnityEngine.Object.DestroyImmediate(frame);
        RoomMsaa.ResetForCheck();
        return good ? 0 : 1;
    }

    // 赤の確かめ（発注書 WV3 の完了条件 3 の (d)）: 光ありの総和の検査を外すと、総和 0 の絵を採ったまま本社が出る（broken=True が赤の出方）
    static int HqRedCheck(StringBuilder report)
    {
        RoomRough.FailForCheck = false;
        RoomMsaa.ResetForCheck();
        RoomMsaa.ZeroAboveForCheck = 0;
        RoomMsaa.CheckOffForCheck = true;
        var reference = Half(LoadPng(HqReferenceDir + "/f53/hq-rough.png"));
        var frames = HqFrames("runtime", null, null, report, out _, out var ok);
        var mad = MeanAbsDiff(reference, frames[53]);
        var broken = ok && RoomMsaa.LastLitSum == 0 && mad > MaxMadPlainVsReference;
        report.AppendFormat(CultureInfo.InvariantCulture, "red_hq check_off aa={0} lit_sum={1} path_runtime_all_frames={2} mad_vs_reference_f53={3:F2} broken={4}\n", RoomMsaa.LastAdopted, RoomMsaa.LastLitSum, ok, mad, broken);
        foreach (var frame in frames) UnityEngine.Object.DestroyImmediate(frame);
        UnityEngine.Object.DestroyImmediate(reference);
        HqProposalView.ResetRoom3DForCheck();
        RoomMsaa.ResetForCheck();
        return broken ? 0 : 1;
    }

    // 線のゆがみ（WOB1）。語 rtwobble50（0.5）・rtwobble25（0.25）は ScreenTag.Enabled の中でだけ効く（RoomRough.cs）。
    // (a) 語が無い・(c) 語があっても debugtag が無い: 基準の絵と画素が同じ（差 0）
    // (b) 語が効く: 基準と違い（平均差 > 0）、見本との mad はゆがみが弱いほど小さい（mad(25) < mad(50) < mad(100)・発注書の矢印文の向き）
    static int WobbleChecks(StringBuilder report, Texture2D ref0, Texture2D ref53, Texture2D[] runtime)
    {
        var word = LaunchOptions.Has("rtwobble50") ? "rtwobble50" : LaunchOptions.Has("rtwobble25") ? "rtwobble25" : null;
        var baseline0 = LoadPng(WobbleDir + "/baseline-hq/hq-runtime-f00.png");
        var baseline53 = LoadPng(WobbleDir + "/baseline-hq/hq-runtime-f53.png");
        var failures = 0;
        if (word == null || !ScreenTag.Enabled)
        {
            var d0 = MeanAbsDiff(baseline0, runtime[0]);
            var d53 = MeanAbsDiff(baseline53, runtime[53]);
            var same = d0 == 0 && d53 == 0;
            var name = word == null ? "wobble_a default" : "wobble_c word_without_debugtag";
            report.AppendFormat(CultureInfo.InvariantCulture, "{0} word={1} debugtag={2} vs_baseline f00 mad={3:F6} f53 mad={4:F6} ok={5}\n", name, word ?? "none", ScreenTag.Enabled, d0, d53, same);
            failures += same ? 0 : 1;
        }
        else
        {
            var diff0 = MeanAbsDiff(baseline0, runtime[0]);
            var diff53 = MeanAbsDiff(baseline53, runtime[53]);
            var mad0 = MeanAbsDiff(ref0, runtime[0]);
            var mad53 = MeanAbsDiff(ref53, runtime[53]);
            var baseMad0 = MeanAbsDiff(ref0, baseline0);
            var baseMad53 = MeanAbsDiff(ref53, baseline53);
            var ok = diff0 > 0 && diff53 > 0 && mad0 < baseMad0 && mad53 < baseMad53;
            var tail = string.Empty;
            if (word == "rtwobble25")
            {
                var half0 = LoadPng(WobbleDir + "/w50/frames/hq-runtime-f00.png");
                var half53 = LoadPng(WobbleDir + "/w50/frames/hq-runtime-f53.png");
                var halfMad0 = MeanAbsDiff(ref0, half0);
                var halfMad53 = MeanAbsDiff(ref53, half53);
                ok = ok && mad0 < halfMad0 && mad53 < halfMad53;
                tail = string.Format(CultureInfo.InvariantCulture, " vs_50 mad_ref f00={0:F2} f53={1:F2}", halfMad0, halfMad53);
                UnityEngine.Object.DestroyImmediate(half0);
                UnityEngine.Object.DestroyImmediate(half53);
            }
            report.AppendFormat(CultureInfo.InvariantCulture, "wobble_b word={0} debugtag={1} diff_vs_baseline f00={2:F6} f53={3:F6} mad_ref f00={4:F2} (baseline {5:F2}) f53={6:F2} (baseline {7:F2}){8} ok={9}\n",
                word, ScreenTag.Enabled, diff0, diff53, mad0, baseMad0, mad53, baseMad53, tail, ok);
            failures += ok ? 0 : 1;
        }
        UnityEngine.Object.DestroyImmediate(baseline0);
        UnityEngine.Object.DestroyImmediate(baseline53);
        return failures;
    }

    // below: true は mad が閾値より小さいこと、false は大きいこと
    static int Compare(StringBuilder report, string name, Texture2D a, Texture2D b, double threshold, bool below)
    {
        var mad = MeanAbsDiff(a, b);
        var ok = below ? mad < threshold : mad > threshold;
        report.AppendFormat(CultureInfo.InvariantCulture, "{0} mad={1:F2} ok={2}\n", name, mad, ok);
        return ok ? 0 : 1;
    }

    static int CountTargets(out int created)
    {
        var all = Resources.FindObjectsOfTypeAll<RenderTexture>();
        created = 0;
        foreach (var rt in all)
            if (rt.IsCreated()) created++;
        return all.Length;
    }

    static Texture2D LoadPng(string file)
    {
        var texture = new Texture2D(2, 2, TextureFormat.RGB24, false);
        if (!texture.LoadImage(File.ReadAllBytes(file))) throw new InvalidOperationException("絵を読めない: " + file);
        return texture;
    }

    // 2×2 の平均で半分の大きさにする
    static Texture2D Half(Texture2D source)
    {
        int w = source.width / 2, h = source.height / 2;
        var src = source.GetPixels32();
        var dst = new Color32[w * h];
        for (var y = 0; y < h; y++)
        {
            for (var x = 0; x < w; x++)
            {
                Color32 a = src[2 * y * source.width + 2 * x], b = src[2 * y * source.width + 2 * x + 1];
                Color32 c = src[(2 * y + 1) * source.width + 2 * x], d = src[(2 * y + 1) * source.width + 2 * x + 1];
                dst[y * w + x] = new Color32((byte)((a.r + b.r + c.r + d.r + 2) / 4), (byte)((a.g + b.g + c.g + d.g + 2) / 4), (byte)((a.b + b.b + c.b + d.b + 2) / 4), 255);
            }
        }
        var half = new Texture2D(w, h, TextureFormat.RGB24, false);
        half.SetPixels32(dst);
        half.Apply();
        UnityEngine.Object.DestroyImmediate(source);
        return half;
    }

    // make-room-rough.py の plates_over の透明度（1 − |m − g| の平均 / 255）を 960 に縮めて、0.5 を超える画素を板とする
    static bool[] PlateAlpha(string magenta, string green)
    {
        var m = Half(LoadPng(magenta));
        var g = Half(LoadPng(green));
        var pm = m.GetPixels32();
        var pg = g.GetPixels32();
        var mask = new bool[pm.Length];
        for (var i = 0; i < pm.Length; i++)
        {
            var d = (Math.Abs(pm[i].r - pg[i].r) + Math.Abs(pm[i].g - pg[i].g) + Math.Abs(pm[i].b - pg[i].b)) / 3.0 / 255.0;
            mask[i] = 1 - d > 0.5;
        }
        UnityEngine.Object.DestroyImmediate(m);
        UnityEngine.Object.DestroyImmediate(g);
        return mask;
    }

    static double Overlap(bool[] reference, Texture2D plate)
    {
        var px = plate.GetPixels32();
        if (px.Length != reference.Length) return double.NaN;
        long both = 0, either = 0;
        for (var i = 0; i < px.Length; i++)
        {
            var mine = px[i].a > 127;
            if (mine && reference[i]) both++;
            if (mine || reference[i]) either++;
        }
        return either == 0 ? double.NaN : both / (double)either;
    }

    static Texture2D ReadRgba(RenderTexture rt)
    {
        var previous = RenderTexture.active;
        var shot = new Texture2D(rt.width, rt.height, TextureFormat.RGBA32, false);
        RenderTexture.active = rt;
        shot.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0);
        shot.Apply();
        RenderTexture.active = previous;
        return shot;
    }
}
