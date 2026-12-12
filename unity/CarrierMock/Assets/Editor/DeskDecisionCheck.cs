using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using Carrier.Core.Governance;
using Carrier.Core.Model;
using UnityEngine;
using UnityEngine.UIElements;

// 机の社長の判断（差し戻し・保留・断り・資金繰りの防衛の承認）と、保留した稟議が次の期の机に戻る流れを、Core の状態と画面の字で突き合わせる。
// 回し方: Unity -batchmode -projectPath <unity/CarrierMock> -executeMethod DeskDecisionCheck.Run -quit -logFile <log>
// 出力: scratch/dec097/tutorial-test/desk-decision.txt（OK/NG の行と合計）。製品のコードは変えない。
// 根拠: scratch/dec097/fable-review/code-desk.md #1〜#5・code-core.md #4・#5・#8・#9。直す前に赤を示すため、新しい口（CanReturn・WaitsBoard・RefusalText）は反射で読む（無ければ NG）。
public static class DeskDecisionCheck
{
    private const string OutName = "desk-decision.txt";
    private const long SeedSearch = 14;
    private const BindingFlags Inst = BindingFlags.NonPublic | BindingFlags.Instance;
    private const BindingFlags AnyStatic = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Static;
    // 吹き出しの字の幅と字の大きさ（HqProposalView の internal const・Editor のアセンブリからは見えないので読む）
    private static float SpeechWidth => (float)typeof(HqProposalView).GetField("DismissalSpeechTextWidth", AnyStatic).GetValue(null);
    private static float SpeechFontPx => (float)typeof(HqProposalView).GetField("DismissalSpeechFontPx", AnyStatic).GetValue(null);

    private static string _why;
    private static string _note;
    private static readonly List<string> Info = new List<string>();

    public static void Run()
    {
        var lines = new List<string>
        {
            Line("(D1)", "差し戻し 3 回の後の保留は、閉じた次の期の世界で決裁待ちに戻り、次の期の机に出る（件数は NextPeriodDecidableCount と机が同じ・新聞で保留・未決・差し戻しの行の数と同じ）", CheckHoldComesBack),
            Line("(D2)", "新版を作れない稟議（資金繰りの防衛・上場の申請）は差し戻しを選べない（Core の試し書き換えと一致・机に差し戻しの札が出ず理由が 1 行出る）", CheckNoReturnForFunding),
            Line("(D3)", "Core が押印を断ったとき、断りの一言が机に出る", CheckRefusalShown),
            Line("(D4)", "差し戻しの回数は Core の当期の回数と同じ（期をまたいで持ち越した稟議は 0 回から数え直す）", CheckReturnCountMatchesCore),
            Line("(D5)", "資金繰りの防衛の承認は、結果の紙が「取締役会待ち」で、確保済みは増えない（押印前の試算も増やさない）", CheckBoardWaitingPaper),
            Line("(D6)", "資金を得る稟議の行は「入金」と出て「支出」と出ない・上場の申請は支出の行を出さない", CheckInflowRow),
            Line("(D7)", "上の帯の金の札は「現金 N億N万ドル」（大きい字）と「（使える額：N億ドル｜確保済み：N億ドル）」の 2 段で、「単位：億ドル」が無い。988 万ドルの確保で確保済みが 0.10億ドルと出る", CheckCashText),
            Line("(D8)", "決裁後の場面は、1 回目の押しで起案者の返事を出し、2 回目の押しで終わる（場面の対象は場面を始めた後に設定する）", CheckResultScenePresses),
            Line("(D9)", "稟議を開く場面を Esc で飛ばした押しは、飛ばして開いた紙を同じ押しで閉じない（MeetingController の Esc の口が紙の × を読む）", CheckEscSkipKeepsPaper),
            Line("(D10)", "差し戻しの押印の後、社長の 1 言と起案者の返事が、議長の警告と同じ舞台（部屋の人の板・姿勢・吹き出し）で出て、1 字ずつ出て、押すと最後まで出て印（▶・返事は ×）が見え、もう一度押すと進み、返事の後に結果の紙へ戻る", CheckReturnScene),
            Line("(D11)", "起案者の場面は、承認の押印・却下・保留・3D の部屋が無い・板の無い起案者・チュートリアル（期 1）では出ない（条件を 1 つずつ偽にして確かめる）", CheckReturnSceneNotShown),
            Line("(D12)", "起案者の返事と社長の行は、手で切った行のまま自動の折り返しが起きず（WrapLinesFor・吹き出しの字の幅と字の大きさ）、3 行以内（理由の組 7 通り・頭の 3 通り・本社の議長の台詞）", CheckReturnRowsFit),
            Line("(D13)", "起案者の場面を Esc で飛ばした同じ押しで、結果の紙が閉じない（前提: 通常の結果の紙は CloseTop で閉じる）", CheckReturnSceneEscKeepsPaper),
            Line("(D14)", "演出の後、議長の板の絵が久世に戻る（場面の終わりの姿勢の到着と、議長の警告の入口で）", CheckKuzeRestored),
            Line("(D15)", "部長の増員（R-041）は Core の稟議として机に出て、候補 3 人の行を押すと選び直せる（Core の選択中・申請額・内容の行が揃う）。固定の札 R-041 は出ない", CheckPromotionOnDesk),
        Line("(D20)", "課長の中途採用（ringi-spec §12.1 外部管理職採用・型 21）は年度の初めの期に机に出て、期首固定の候補 3 人の行（名前つき）を押すと選び直せる", CheckExternalHireOnDesk),
            Line("(D16)", "条件付き承認の札に「次期へ回す」「今期にする」が出ない（残りを次の期に起案する作りが無い・DEFER(D-63)）。対照: 札が出る稟議が在る", CheckNoFollowUpConditions),
            Line("(D18)", "差し戻せる稟議（CanReturn）は押せる理由の札が 1 枚以上あり、差し戻した新版でも同じ（版の同期がずれて札が全部「この案には使えない」にならない・シード 1〜6 の期 1 の全稟議）", CheckReturnCardsAvailable),
            Line("(D19)", "机の稟議の起案者（シードで作る人も）は差し戻しの場面の板を出せる（HqRoomBuilder.HasRuntimeTag が実行中に作る顔の板を数える・シード 1〜6）", CheckPresenterPlates),
            Line("(D17)", "訂正の稟議（ringi-spec §6.2・空の束）は題の頭に「【訂正】」、内容の欄に元の稟議の番号と「実行する物はありません」が出る", CheckCorrectionLines),
            Line("(D21)", "出る現金の取締役会事項（総資産の 1% を超える設備投資など）は、社長の承認の時点で確保済みが今期の申請額だけ増え、押印前の試算も増やす。結果の紙は取締役会待ちで「確保はまだです」と言わない（人の答え 20261202-6f5d532c）", CheckBoardOutflowReserved),
        };
        lines.AddRange(Info);
        var passed = lines.Count(line => line.StartsWith("OK ", StringComparison.Ordinal));
        var total = lines.Count(line => line.StartsWith("OK ", StringComparison.Ordinal) || line.StartsWith("NG ", StringComparison.Ordinal));
        var unverified = lines.Count(line => line.StartsWith("未確認 ", StringComparison.Ordinal));
        lines.Add("合計 " + total + " 件中 " + passed + " 件 OK・未確認 " + unverified + " 件");
        var root = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", ".."));
        var dir = Path.Combine(root, "scratch", "dec097", "tutorial-test");
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, OutName);
        File.WriteAllText(path, string.Join("\n", lines) + "\n", new UTF8Encoding(false));
        GameRun.ResetAll();
        Debug.Log("DeskDecisionCheck: " + passed + " / " + total + " OK を書いた: " + path);
    }

    private static void Start(long seed)
    {
        GameRun.ResetAll();
        GameRun.StartNew(seed);
    }

    private static ProposalState StateOf(HqProposalView.Proposal row) => GameRun.World.Governance.Proposals.Find(x => x.Id == row.CoreId);

    // Core の当期の回数（ProposalPresidentDecision.Row・ReturnedCount と同じ式を検査の側で独立に書く）
    private static int CoreCount(WorldState world, ProposalState p)
    {
        var rows = world.Governance.Revisions.Where(x => x.SeriesId == p.SeriesId && x.Quarter.Value == world.Tick.Value).ToList();
        return rows.Count == 0 ? 0 : rows[0].ReturnedCount;
    }

    // 新しい口が無いとき（直す前）は null
    private static T Field<T>(object target, string name)
    {
        var field = target.GetType().GetField(name, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
        if (field != null) return (T)field.GetValue(target);
        var property = target.GetType().GetProperty(name, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
        return property == null ? default : (T)property.GetValue(target);
    }

    private static bool HasField(Type type, string name) => type.GetField(name, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance) != null || type.GetProperty(name, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance) != null;

    private static bool ReturnOnce(HqProposalView.Proposal row)
    {
        var before = row.CoreVersion;
        if (!ProposalBridge.Decide(row, HqProposalView.Decision.Return, out _)) return false;
        ProposalBridge.SyncAfterReturn(row);
        return row.CoreVersion > before;
    }

    // 3 回差し戻して新版ができ続ける稟議を探す（途中で新版が作れなくなる稟議は外す）
    private static bool ReturnThrice(HqProposalView.Proposal row)
    {
        for (var i = 0; i < 3; i++)
            if (!ReturnOnce(row)) return false;
        return true;
    }

    private static List<string> Texts(VisualElement root)
    {
        var texts = new List<string>();
        Collect(root, texts);
        return texts;
    }

    private static void Collect(VisualElement element, List<string> texts)
    {
        if (element.style.display.value == DisplayStyle.None) return;
        if (element is Label label) texts.Add((label.text ?? string.Empty).Replace("\n", string.Empty));
        if (element is Button button) texts.Add(button.text ?? string.Empty);
        foreach (var child in element.Children()) Collect(child, texts);
    }

    private static object HqCall(HqProposalView view, string name, params object[] args)
    {
        var method = typeof(HqProposalView).GetMethod(name, Inst) ?? throw new MissingMemberException("HqProposalView." + name + " が無い");
        try { return method.Invoke(view, args); }
        catch (TargetInvocationException e) { throw e.InnerException ?? e; }
    }

    private static void HqSet(HqProposalView view, string name, object value)
    {
        var field = typeof(HqProposalView).GetField(name, Inst) ?? throw new MissingMemberException("HqProposalView." + name + " が無い");
        field.SetValue(view, field.FieldType == typeof(MotionFlag) && value is bool flag ? (MotionFlag)flag : value);
    }

    private static object HqGet(HqProposalView view, string name) =>
        (typeof(HqProposalView).GetField(name, Inst) ?? throw new MissingMemberException("HqProposalView." + name + " が無い")).GetValue(view);

    // 机に新しい視点を作り、番号の札を開く
    private static HqProposalView OpenDesk(string number)
    {
        var view = new HqProposalView(() => { });
        var shared = (List<HqProposalView.Proposal>)typeof(HqProposalView).GetField("SharedProposals", BindingFlags.NonPublic | BindingFlags.Static).GetValue(null);
        var proposal = shared.Find(item => item.Number == number) ?? throw new InvalidOperationException("机に " + number + " が無い");
        HqCall(view, "SelectCover", proposal);
        HqCall(view, "OpenCoveredProposal");
        HqCall(view, "FinishOpeningPresenter", proposal);
        HqSet(view, "_animating", false);
        return view;
    }

    private static bool CheckHoldComesBack()
    {
        for (var seed = 1L; seed <= SeedSearch; seed++)
        {
            Start(seed);
            var rows = ProposalBridge.Build();
            HqProposalView.Proposal held = null;
            foreach (var row in rows)
            {
                if (Field<bool?>(row, "CanReturn") == false) continue;
                if (ReturnThrice(row)) { held = row; break; }
            }
            if (held == null) continue;
            var world = GameRun.World;
            var heldSeries = StateOf(held).SeriesId;
            if (!ProposalBridge.Decide(held, HqProposalView.Decision.Hold, out var why)) return Fail("シード " + seed + ": 差し戻し 3 回の後の保留を Core が断った（" + why + "）");
            var previous = rows.Count;
            if (!HqProposalView.TryClosePeriod()) return Fail("シード " + seed + ": 期を閉じられない");
            var pending = GameRun.PendingWorld;
            var back = pending.Governance.Proposals.Exists(x => x.SeriesId == heldSeries && GameRun.IsDecidable(x.Status));
            var nextCount = ProposalBridge.NextPeriodDecidableCount();
            // 3 回差し戻せる稟議を探す途中で 1〜2 回だけ差し戻した稟議も、決めないまま次の期へ回る。新聞はそれを「差し戻し」の行で書く（GameRun.KindOf）
            var newsCarried = GameRun.Outcomes.Count(o => o.Judgment == "保留" || o.Judgment == "未決" || o.Judgment == "差し戻し");
            GameRun.Advance();
            var desk = HqProposalView.PendingProposalCount;
            var newRows = ProposalBridge.Build();
            var heldBack = newRows.Exists(r => StateOf(r).SeriesId == heldSeries);
            var carriedInDesk = newRows.Count(r => rows.Exists(old => SeriesOfOld(world, old) == StateOf(r).SeriesId));
            if (!back) return Fail("シード " + seed + ": 保留した系列 " + heldSeries + " が閉じた次の世界の決裁待ちに戻っていない（件数 " + nextCount + "）");
            if (!heldBack) return Fail("シード " + seed + ": 保留した稟議が次の期の机に出ない（机 " + desk + " 件・次の世界の決裁待ち " + nextCount + " 件）");
            if (desk != nextCount) return Fail("シード " + seed + ": 次の期の机の件数 " + desk + " が NextPeriodDecidableCount " + nextCount + " と違う");
            if (newsCarried != previous || carriedInDesk != previous) return Fail("シード " + seed + ": 新聞の持越し " + newsCarried + "・机に出た持ち越し " + carriedInDesk + "・前の期の稟議 " + previous + " が揃わない");
            _note = "シード " + seed + "・前の期 " + previous + " 件（うち保留 1）・新聞の持越し " + newsCarried + "・次の期の机 " + desk + " 件";
            return true;
        }
        return Fail("シード 1〜" + SeedSearch + " に 3 回差し戻せる稟議が無い");
    }

    // 閉じる前の世界（world）での系列（Advance の後は World が替わるので、閉じる前の世界を渡す）
    private static int SeriesOfOld(WorldState world, HqProposalView.Proposal row) => world.Governance.Proposals.Find(x => x.Id == row.CoreId).SeriesId;

    // 資金繰りの防衛（Kind 15）が机に出る世界。GameRunCheck.StartShortOfCash を反射で呼ぶ（次の期の机に出た状態で返る）
    private static HqProposalView.Proposal StartFunding(long seed)
    {
        var method = typeof(GameRunCheck).GetMethod("StartShortOfCash", BindingFlags.NonPublic | BindingFlags.Static) ?? throw new MissingMemberException("GameRunCheck.StartShortOfCash が無い");
        if (!(bool)method.Invoke(null, new object[] { seed })) return null;
        foreach (var row in ProposalBridge.Build())
        {
            var state = StateOf(row);
            if (state != null && state.Kind == ProposalKind.LiquidityDefense) return row;
        }
        return null;
    }

    private static HqProposalView.Proposal FindFunding()
    {
        for (var seed = 1L; seed <= 8; seed++)
        {
            var row = StartFunding(seed);
            if (row != null) return row;
        }
        return null;
    }

    private static bool CheckNoReturnForFunding()
    {
        var row = FindFunding();
        if (row == null) return Fail("資金繰りの防衛が机に出る世界が作れない");
        if (!HasField(typeof(HqProposalView.Proposal), "CanReturn")) return Fail("Proposal に CanReturn（差し戻して新版ができるか）が無い");
        if (Field<bool>(row, "CanReturn")) return Fail("資金繰りの防衛 " + row.Number + " の CanReturn が真（差し戻しを選べてしまう）");
        // 予測が Core の実際と合うか: 差し戻して新版ができない
        var number = row.Number;
        var view = OpenDesk(number);
        var texts = Texts(view.Root);
        if (view.Root.Q<VisualElement>("hqDecisionReturn") != null) return Fail("資金繰りの防衛の机に差し戻しの札が出ている");
        if (view.Root.Q<VisualElement>("hqDecisionApprove") == null) return Fail("資金繰りの防衛の机に承認の札が出ない");
        if (!texts.Exists(t => t.Contains("差し戻せません"))) return Fail("差し戻せない理由の 1 行が机に出ない（画面の字: " + string.Join(" / ", texts.Where(t => t.Length > 0).Take(40)) + "）");
        var before = row.CoreVersion;
        if (!ProposalBridge.Decide(row, HqProposalView.Decision.Return, out _)) return Fail("Core が資金繰りの防衛の差し戻しを断った（予測の確かめができない）");
        ProposalBridge.SyncAfterReturn(row);
        if (row.CoreVersion != before) return Fail("資金繰りの防衛は差し戻すと新版ができた（予測と Core が食い違う）");
        // 上場の申請: 実行できない動詞（ExecuteIpo=25）だけの束は書き換えが全部通らない
        var canReturn = typeof(ProposalBridge).GetMethod("CanReturn", AnyStatic, null, new[] { typeof(WorldState), typeof(ProposalState) }, null);
        if (canReturn == null) return Fail("ProposalBridge.CanReturn が無い");
        var ipo = new ProposalState { Kind = ProposalKind.CapitalRaise, Actions = new List<ProposalAction> { new ProposalAction { Sequence = 1, CommandId = 25, Quantity = 1000 } } };
        if ((bool)canReturn.Invoke(null, new object[] { GameRun.World, ipo })) return Fail("上場の申請の束で CanReturn が真");
        // 対照: 差し戻せる稟議が在れば真になる（常に偽にして通る検査にしない）
        var control = 0;
        for (var seed = 1L; seed <= SeedSearch && control == 0; seed++)
        {
            Start(seed);
            control = ProposalBridge.Build().Count(r => Field<bool?>(r, "CanReturn") == true && StateOf(r).Kind != ProposalKind.LiquidityDefense);
        }
        if (control == 0) return Fail("差し戻せる稟議（CanReturn が真）が 1 件も無い");
        _note = "資金繰りの防衛 " + number + " は差し戻しの札なし・理由の 1 行あり・Core も新版を作らない／上場の束は偽／対照の差し戻せる稟議 " + control + " 件";
        return true;
    }

    private static bool CheckRefusalShown()
    {
        var refusal = typeof(ProposalBridge).GetMethod("RefusalText", AnyStatic);
        if (refusal == null) return Fail("ProposalBridge.RefusalText が無い（断りの理由を画面に出す口）");
        Start(3);
        var first = GameRun.Tray[0].Number;
        var rows = ProposalBridge.Build();
        var target = rows.Find(r => r.Number == first);
        var view = OpenDesk(first);
        // 本編の稟議は Core に関連書類が無いので入口を出さない（見本の K-042 を全稟議に出していた）
        if (view.Root.Q<VisualElement>(className: "hq__right-entry--materials") != null) return Fail("本編の机に「関連書類を開く」の入口が出ている（Core に関連書類は無い）");
        // 画面の裏で同じ稟議を先に承認する（Core は InvalidStatus で断る）
        var behind = new HqProposalView.Proposal(target.Number, target.Version, target.Title, target.Department, target.Proposer, target.Face, target.Cost, string.Empty, 0) { CoreId = target.CoreId, CoreVersion = target.CoreVersion };
        if (!ProposalBridge.Decide(behind, HqProposalView.Decision.Approve, out var why)) return Fail("前もっての承認が通らない（" + why + "）");
        HqSet(view, "_stagedDecision", HqProposalView.Decision.Approve);
        HqCall(view, "PressCommitDecision");
        var texts = Texts(view.Root);
        var expected = (string)refusal.Invoke(null, new object[] { "InvalidStatus" });
        var shown = Terms.Convert(expected);
        if (string.IsNullOrEmpty(expected)) return Fail("RefusalText が空");
        if (!texts.Contains(shown) && !texts.Contains(expected)) return Fail("断られた後の机に断りの一言「" + shown + "」が出ない（_refusalNotice=「" + HqGet(view, "_refusalNotice") + "」・_stagedDecision=" + HqGet(view, "_stagedDecision") + "・_selected=" + (HqGet(view, "_selected") != null) + "・字の数 " + texts.Count + "・「決」を含む字: " + string.Join(" / ", texts.Where(t => t.Contains("決")).Take(15)) + "・DecisionChoicesShown=" + HqCall(view, "DecisionChoicesShown") + "・showingResult=" + HqGet(view, "_showingResult") + "・承認の札 " + (view.Root.Q<VisualElement>("hqDecisionApprove") != null) + "・paperContent=" + HqGet(view, "_paperContent") + "・reason 箱 " + (view.Root.Q<VisualElement>(className: "hq__table-stamp-reason") != null) + "）");
        var hard = (string)refusal.Invoke(null, new object[] { "HardViolation" });
        var limit = (string)refusal.Invoke(null, new object[] { "BelowReturnLimit" });
        if (hard == expected || limit == expected || hard == limit) return Fail("断りの理由が種類ごとに言い分けられていない（" + hard + "／" + limit + "／" + expected + "）");
        _note = "InvalidStatus「" + expected + "」・HardViolation「" + hard + "」・回数「" + limit + "」";
        return true;
    }

    private static bool CheckReturnCountMatchesCore()
    {
        for (var seed = 1L; seed <= SeedSearch; seed++)
        {
            Start(seed);
            var rows = ProposalBridge.Build();
            var row = rows.Find(r => Field<bool?>(r, "CanReturn") != false && ReturnOnce(r));
            if (row == null) continue;
            var world = GameRun.World;
            var state = StateOf(row);
            if (row.ReturnCount != CoreCount(world, state)) return Fail("シード " + seed + ": 1 回差し戻した直後の画面の回数 " + row.ReturnCount + " が Core の当期の回数 " + CoreCount(world, state) + " と違う");
            var series = state.SeriesId;
            if (!HqProposalView.TryClosePeriod()) return Fail("シード " + seed + ": 期を閉じられない");
            GameRun.Advance();
            var carried = ProposalBridge.Build().Find(r => StateOf(r).SeriesId == series);
            if (carried == null) return Fail("シード " + seed + ": 差し戻した稟議が次の期の机に無い");
            var core = CoreCount(GameRun.World, StateOf(carried));
            if (carried.ReturnCount != core) return Fail("シード " + seed + ": 次の期の机の回数 " + carried.ReturnCount + "（版 " + carried.Version + "）が Core の当期の回数 " + core + " と違う");
            if (core != 0) return Fail("シード " + seed + ": 期をまたいだ Core の回数が 0 でない（" + core + "）");
            _note = "シード " + seed + "・次の期の版 " + carried.Version + " の回数は画面も Core も " + core;
            return true;
        }
        return Fail("シード 1〜" + SeedSearch + " に差し戻せる稟議が無い");
    }

    private static bool CheckBoardWaitingPaper()
    {
        var row = FindFunding();
        if (row == null) return Fail("資金繰りの防衛が机に出る世界が作れない");
        var number = row.Number;
        var view = OpenDesk(number);
        var reservedBefore = HqProposalView.ReservedCash;
        // 押印前の試算: 確保済みが変わらない
        HqSet(view, "_stagedDecision", HqProposalView.Decision.Approve);
        var outcome = (List<string>)HqCall(view, "DecisionOutcomeLines", HqProposalView.Decision.Approve);
        var reservedLine = outcome.Find(l => l.StartsWith("確保済み", StringComparison.Ordinal));
        if (reservedLine == null || !reservedLine.Contains("変わりません")) return Fail("押印前の試算が確保済みを増やす（" + reservedLine + "）");
        HqCall(view, "CommitStagedDecision");
        var texts = Texts(view.Root);
        if (!texts.Exists(t => t.Contains("取締役会待ち"))) return Fail("結果の紙に「取締役会待ち」が出ない（画面の字: " + string.Join(" / ", texts.Where(t => t.Length > 0).Take(50)) + "）");
        if (texts.Exists(t => t.Contains("実施を指示済み") || t == "今四半期の確保済み")) return Fail("結果の紙が「実施を指示済み」「今期の確保額」と言っている");
        if (Math.Abs(HqProposalView.ReservedCash - reservedBefore) > 0.0001f) return Fail("取締役会待ちなのに確保済みが " + reservedBefore + " → " + HqProposalView.ReservedCash + " に増えた");
        var waiting = GameRun.World.Governance.DecisionStates.Exists(x => x.ProposalId == row.CoreId && x.Kind == ProposalDecisionKind.WaitingBoard);
        if (!waiting) return Fail("Core の状態が取締役会待ちでない（検査の前提）");
        // 取締役会で借入を可決した後の上の帯。借入は入る現金なので確保済みが増えない
        ProposalBridge.CashOfPeriod(out var beginningA, out var reservedA, out var usableA);
        if (!HqProposalView.TryClosePeriod()) return Fail("期を閉じられない");
        var id = row.CoreId;
        // 可否は Core の採決（BoardVote）で決まる。可決でも否決でも確保済みは増えない
        if (!ProposalBridge.ResolveBoardItem(id, out var passed, out var yes, out var no, out var why)) return Fail("取締役会の採決が通らない（" + why + "）");
        Info.Add("INFO 取締役会の採決: 賛成 " + yes + "・反対 " + no + "・" + (passed ? "可決" : "否決"));
        GameRun.Advance();
        ProposalBridge.CashOfPeriod(out var beginningB, out var reservedB, out var usableB);
        Info.Add("INFO 取締役会で借入を可決した後の次の期の帯（億ドル）: 承認の直後 確保済み " + Money.Show(reservedA) + "・使える額 " + Money.Show(usableA) + "・現金 " + Money.Show(beginningA)
            + " → 可決して次の期の始め 確保済み " + Money.Show(reservedB) + "・使える額 " + Money.Show(usableB) + "・現金 " + Money.Show(beginningB));
        // 次の期の始めに専決で承認された稟議（執行役員も専決する・9fdc170f）の確保は借入と別なので除く
        var g = GameRun.World.Governance;
        long delegatedCu = g.Reservations.Where(r => g.Proposals.Exists(p => p.Id == r.ProposalId && p.DraftedTick.Value == GameRun.World.Tick.Value)).Sum(r => r.Cash.Raw);
        reservedB -= CoreLoop.OkuOf(delegatedCu);
        if (reservedB > reservedA + 0.0001f) return Fail("借入の可決で確保済みが " + Money.Show(reservedA) + " → " + Money.Show(reservedB) + " に増えた（借りたお金は予約に積まない）");
        _note = "結果の紙は取締役会待ち・確保済み " + Money.Show(reservedBefore) + " のまま";
        return true;
    }

    private static bool CheckBoardOutflowReserved()
    {
        HqProposalView.Proposal row = null;
        long spendCu = 0;
        for (var seed = 1L; seed <= 6 && row == null; seed++)
        {
            Start(seed);
            foreach (var candidate in ProposalBridge.Build())
            {
                var state = StateOf(candidate);
                if (state == null || !candidate.WaitsBoard || GovernanceFlow.IsInflow(state) || state.Forecast.CurrentQuarterSpend.Raw <= 0) continue;
                row = candidate;
                spendCu = state.Forecast.CurrentQuarterSpend.Raw;
                break;
            }
        }
        if (row == null) return Fail("出る現金の取締役会事項が机に出る世界が作れない（シード 1〜6）");
        if (!row.ReservesOnApproval) return Fail("出る現金の取締役会事項なのに承認で予約しない（ReservesOnApproval が偽）");
        var view = OpenDesk(row.Number);
        var before = HqProposalView.ReservedCash;
        HqSet(view, "_stagedDecision", HqProposalView.Decision.Approve);
        var outcome = (List<string>)HqCall(view, "DecisionOutcomeLines", HqProposalView.Decision.Approve);
        var reservedLine = outcome.Find(l => l.StartsWith("確保済み", StringComparison.Ordinal));
        if (reservedLine == null || reservedLine.Contains("変わりません")) return Fail("押印前の試算が確保済みを増やさない（" + reservedLine + "）");
        HqCall(view, "CommitStagedDecision");
        var texts = Texts(view.Root);
        if (!texts.Exists(t => t.Contains("取締役会待ち"))) return Fail("結果の紙に「取締役会待ち」が出ない");
        if (texts.Exists(t => t == "確保はまだです")) return Fail("確保したのに結果の紙が「確保はまだです」と言う");
        var expected = CoreLoop.OkuOf(spendCu);
        if (Math.Abs(HqProposalView.ReservedCash - before - expected) > 0.0001f)
            return Fail("確保済みが " + Money.ShowOkuFine(before) + " → " + Money.ShowOkuFine(HqProposalView.ReservedCash) + "（今期の申請額 " + Money.ShowOkuFine(expected) + " だけ増えるはず）");
        _note = row.Number + "・確保済み " + Money.ShowOkuFine(before) + " → " + Money.ShowOkuFine(HqProposalView.ReservedCash) + "億ドル";
        return true;
    }

    private static bool CheckInflowRow()
    {
        var row = FindFunding();
        if (row == null) return Fail("資金繰りの防衛が机に出る世界が作れない");
        if (row.ForecastLines.Any(l => l.StartsWith("支出", StringComparison.Ordinal))) return Fail("資金繰りの防衛の見込みに「支出」の行がある: " + string.Join(" / ", row.ForecastLines));
        var inflow = row.ForecastLines.FirstOrDefault(l => l.StartsWith("入金：", StringComparison.Ordinal));
        if (inflow == null) return Fail("資金繰りの防衛の見込みに「入金」の行が無い: " + string.Join(" / ", row.ForecastLines));
        if (inflow.Contains("不利")) return Fail("入金の行が不利と出ている: " + inflow);
        var rowsOf = typeof(ProposalBridge).GetMethod("ForecastRowsOf", AnyStatic) ?? throw new MissingMemberException("ProposalBridge.ForecastRowsOf が無い");
        var ipo = new ProposalState { Kind = ProposalKind.CapitalRaise, Actions = new List<ProposalAction>() };
        var ipoRows = (Array)rowsOf.Invoke(null, new object[] { ipo });
        foreach (var r in ipoRows)
        {
            var name = (string)r.GetType().GetField("Name").GetValue(r);
            if (name == "支出") return Fail("上場の申請に「支出」の行が出る");
        }
        _note = "「" + inflow + "」・上場の申請は支出の行なし";
        return true;
    }

    private static bool CheckCashText()
    {
        Start(1);
        var text = AppHeader.CashText();
        if (text.Contains("単位：")) return Fail("帯の字に「単位：」が残る: " + text);
        var halves = text.Split('　');
        if (halves.Length != 2) return Fail("帯の字が「現金」と「（使える額｜確保済み）」の 2 段でない: " + text);
        var wide = AppHeader.CashText(123.4f, 123.4f, 123.4f);
        if (!halves[0].StartsWith("現金 ", StringComparison.Ordinal) || !halves[0].EndsWith("ドル", StringComparison.Ordinal)) return Fail("1 段目が「現金 N億N万ドル」でない: " + text);
        if (!halves[1].StartsWith("（使える額：", StringComparison.Ordinal) || !halves[1].Contains("億ドル｜確保済み：") || !halves[1].EndsWith("億ドル）", StringComparison.Ordinal)) return Fail("2 段目が「（使える額：N億ドル｜確保済み：N億ドル）」でない: " + text);
        var header = AppHeader.Build("hq", "proposals");
        var parts = header.Q("ah-cash")?.Query<Label>(className: "ah__cash-part").ToList();
        if (parts == null || parts.Count != 2 || parts[0].text != halves[0] || parts[1].text != halves[1]) return Fail("帯の金の札の字が CashText「" + text + "」と違う");
        if (header.Q<EmblemView>() == null) return Fail("上の帯の左端に社章（EmblemView）が無い");
        var slots = header.Q("ah-cash").Query<VisualElement>(className: "ah__cash-slot").ToList();
        if (slots.Count != 2 || !slots[0].ClassListContains("ah__cash-slot--primary")) return Fail("金の札の段が 2 段でないか、現金の段が大きい字の段（primary）でない");
        // 数百万ドルの稟議を承認しても帯の確保済みが「0.0」のまま動いて見えなかった（20261202-6f5d532c）。988 万ドルを確保した帯は「0.10億ドル」と出て、確保の前と字が違う
        var tiny = Money.OkuLegacy(9_880_000L * Money.CuPerDollar);
        var beforeTiny = AppHeader.CashText(11f, 11f, 0f).Split('　')[1];
        var afterTiny = AppHeader.CashText(11f - tiny, 11f, tiny).Split('　')[1];
        if (beforeTiny == afterTiny || !afterTiny.Contains("確保済み：0.10億ドル")) return Fail("988 万ドルを確保しても帯の字が動かない: " + beforeTiny + " → " + afterTiny);
        Info.Add("INFO 金の札の字: 「" + text + "」・3 桁「" + wide + "」（" + Measure(text) + " / " + Measure(wide) + "・札の枠 354px・左余白 6px・？は右から 8〜20px）");
        _note = "1 段・「" + text + "」";
        return true;
    }

    // 太字 12px の 1 行の幅。測れなければ理由を返す
    private static string Measure(string text)
    {
        try
        {
            var label = new Label(text);
            label.style.fontSize = 12;
            label.style.whiteSpace = WhiteSpace.NoWrap;
            var font = UnityEditor.AssetDatabase.LoadAssetAtPath<UnityEngine.TextCore.Text.FontAsset>("Assets/Fonts/NotoSansJP-Bold.asset");
            if (font != null) label.style.unityFontDefinition = FontDefinition.FromSDFFont(font);
            var size = label.MeasureTextSize(text, 0, VisualElement.MeasureMode.Undefined, 20, VisualElement.MeasureMode.Undefined);
            return size.x.ToString("0.0") + "px";
        }
        catch (Exception e)
        {
            return "測れず:" + e.GetType().Name;
        }
    }

    // 決裁後の場面（HqProposalView.StartResultPresenter）を直接始める。batch では押印の札の動きが終わらず場面が出ないため。
    private static bool CheckResultScenePresses()
    {
        Start(950301);
        var view = new HqProposalView(() => { });
        var shared = (List<HqProposalView.Proposal>)typeof(HqProposalView).GetField("SharedProposals", BindingFlags.NonPublic | BindingFlags.Static).GetValue(null);
        if (shared.Count == 0) return Fail("机に稟議が無い（検査の前提）");
        HqCall(view, "StartResultPresenter", shared[0], HqProposalView.Decision.Approve, new List<string>());
        var presenter = HqGet(view, "_presenter");
        if (presenter == null) return Fail("決裁後の場面が出ない");
        var advance = (Action)typeof(Presenter).GetField("_advance", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(presenter);
        advance();
        if (!(bool)HqGet(view, "_presenterReplyShown")) return Fail("1 回目の押しで起案者の返事が出ない");
        advance();
        if (HqGet(view, "_presenter") != null) return Fail("2 回目の押しで場面が終わらない");
        return true;
    }

    // 同じフレームに MeetingController.LateUpdate が Input.GetKeyDown の Esc を読み、PaperClose.CloseTop で一番上の × を押す（撮影 ur61b の 007）。
    // 前提: 通常の開き方の紙は CloseTop で閉じる（閉じない口では検査が空になるので先に確かめる）。本番: Esc で場面を飛ばした後に同じ CloseTop を通しても紙が残る
    private static bool CheckEscSkipKeepsPaper()
    {
        var holder = new GameObject("RingiEscCheck", typeof(UIDocument));
        try
        {
            var document = holder.GetComponent<UIDocument>();
            document.panelSettings = UnityEditor.AssetDatabase.LoadAssetAtPath<PanelSettings>("Assets/UI/Meeting/MeetingPanelSettings.asset");
            var host = document.rootVisualElement;
            if (host == null || host.panel == null) return Fail("パネルが作れない（Esc の口を検査できない）");
            Start(3);
            var shared = (List<HqProposalView.Proposal>)typeof(HqProposalView).GetField("SharedProposals", BindingFlags.NonPublic | BindingFlags.Static).GetValue(null);
            var number = GameRun.Tray[0].Number;
            var proposal = shared.Find(item => item.Number == number) ?? throw new InvalidOperationException("机に " + number + " が無い");

            // 前提: 場面を正常に終えて開いた紙は、CloseTop で閉じる
            var control = new HqProposalView(() => { });
            host.Add(control.Root);
            HqCall(control, "SelectCover", proposal);
            HqCall(control, "OpenCoveredProposal");
            HqCall(control, "FinishOpeningPresenter", proposal);
            if (control.Root.Q<VisualElement>("hqProposalPaper") == null) return Fail("前提: 正常に終えた場面の後に紙が開かない");
            PaperClose.CloseTop(host);
            if (HqGet(control, "_selected") != null) return Fail("前提: 開いた紙を CloseTop が閉じない（この検査は空になる）");
            control.Root.RemoveFromHierarchy();
            // 前提の場面が通した版の印を外す（同じ版は二度目から場面を出さず、紙を直接開く）
            HqProposalView.ResetMarks();

            // 本番: 場面を Esc（Presenter.OnKey）で飛ばし、同じフレームの CloseTop を通す
            var view = new HqProposalView(() => { });
            host.Add(view.Root);
            HqCall(view, "SelectCover", proposal);
            HqCall(view, "OpenCoveredProposal");
            var presenter = HqGet(view, "_presenter");
            var scenesOn = (bool)typeof(HqProposalView).GetField("PresenterScenes", BindingFlags.NonPublic | BindingFlags.Static).GetRawConstantValue();
            if (!scenesOn)
            {
                if (presenter != null) return Fail("場面を止めた版で稟議を開く場面が出た");
                if (view.Root.Q<VisualElement>("hqProposalPaper") == null) return Fail("場面を止めた版で紙が直接開かない");
                _note = "稟議 " + proposal.Number + "・場面を止めた版は場面なしで紙が開く（Esc の検査は場面を戻したときに走る）";
                return true;
            }
            if (presenter == null) return Fail("稟議を開く場面が出ない（検査の前提）");
            var onKey = typeof(Presenter).GetMethod("OnKey", Inst) ?? throw new MissingMemberException("Presenter.OnKey が無い");
            using (var key = KeyDownEvent.GetPooled('\u001b', KeyCode.Escape, EventModifiers.None))
            {
                try { onKey.Invoke(presenter, new object[] { key }); }
                catch (TargetInvocationException e) { throw e.InnerException ?? e; }
            }
            PaperClose.CloseTop(host);
            if (HqGet(view, "_selected") == null) return Fail("Esc で場面を飛ばした同じ押しで、開いたばかりの紙が閉じて表紙に戻った");
            if (view.Root.Q<VisualElement>("hqProposalPaper") == null) return Fail("Esc で場面を飛ばした後に紙が無い");
            _note = "稟議 " + proposal.Number + "・Esc で飛ばした後も同じ押しの CloseTop で紙が残る（前提の通常の紙は閉じる）";
            return true;
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(holder);
            GameRun.ResetAll();
        }
    }

    private const string NoTailClass = "hq3d-speech--no-tail";
    private static bool _unverified;

    // 本社の 3D の部屋（HqProposalView の静的な部屋）。組めていなければ null
    private static HqRoomView Room3D() => typeof(HqProposalView).GetField("_room3D", AnyStatic).GetValue(null) as HqRoomView;

    private static object ReferenceKindOf(string name) => Enum.Parse(typeof(HqProposalView).GetNestedType("ReferenceKind", BindingFlags.NonPublic | BindingFlags.Public), name);

    // 3D の部屋が無い器では検査できない項目。NG にも OK にもせず、未確認と書く
    private static bool Unverified(string why)
    {
        _unverified = true;
        _note = why;
        return true;
    }

    // 差し戻せて、板のある起案者の稟議を探す（シードを替えて最初に見つかった物。見つけた時点の世界が残る）
    private static HqProposalView.Proposal FindReturnableWithPlate()
    {
        for (var seed = 1L; seed <= SeedSearch; seed++)
        {
            Start(seed);
            foreach (var row in ProposalBridge.Build())
                if (row.ReturnCount < 3 && row.CanReturn && !string.IsNullOrEmpty(row.Face) && HqRoomBuilder.HasRuntimeTag("meeting-person-" + row.Face)) return row;
        }
        return null;
    }

    // 机の稟議を番号で選んで紙を開く（場面は通さない）
    private static void SelectAndOpen(HqProposalView view, string number)
    {
        var shared = (List<HqProposalView.Proposal>)typeof(HqProposalView).GetField("SharedProposals", BindingFlags.NonPublic | BindingFlags.Static).GetValue(null);
        var proposal = shared.Find(item => item.Number == number) ?? throw new InvalidOperationException("机に " + number + " が無い");
        HqCall(view, "SelectCover", proposal);
        HqCall(view, "OpenCoveredProposal");
        HqCall(view, "FinishOpeningPresenter", proposal);
    }

    // 差し戻しの押印（本編は理由の札 1 枚・費用を絞る）
    private static void CommitReturnWithReasons(HqProposalView view)
    {
        HqSet(view, "_stagedDecision", HqProposalView.Decision.Return);
        HqSet(view, "_decisionNote", "費用を絞る");
        HqCall(view, "CommitStagedDecision");
    }

    // 姿勢を 2 秒ぶん進めて到着させる（StepPose の時計を戻す。1 コマずつ待たない）
    private static void ArriveAtPose(HqProposalView view)
    {
        typeof(HqProposalView).GetField("_poseClock", Inst).SetValue(view, MotionClock.Now - 2f);
        HqCall(view, "StepPose");
    }

    // 場面の次の 1 言（押しと同じ Presenter の _advance）
    // 議長の警告と起案者の場面は、出ている途中の押しで最後まで出し、出終わった後の押しで次へ進む（HqProposalView.PressSpeech）
    private static void PresenterAdvance(object presenter)
    {
        var advance = (Action)typeof(Presenter).GetField("_advance", Inst).GetValue(presenter);
        advance();
    }

    // 吹き出しの右下の印（▶・×）が見えているか（出終わるまでは Hidden で場所だけ取る）。text は印の字
    private static bool MarkShown(VisualElement speech, out string text)
    {
        var mark = speech.Q<Label>(className: "hq3d-speech-mark");
        text = mark?.text;
        return mark != null && mark.style.visibility.value != Visibility.Hidden;
    }

    private static string Joined(IEnumerable<Label> labels) => string.Join("|", labels.Select(label => label.text));

    private static bool HiddenByPose(VisualElement element)
    {
        for (var e = element; e != null; e = e.parent)
            if (e.ClassListContains("hq__pose-hidden")) return true;
        return false;
    }

    private static string PersonTagOf(PersonRoster.Person person) => string.IsNullOrEmpty(person.Role) ? person.Name : person.Name + "｜" + person.Role;

    // 差し戻しの押印の後、社長の 1 言と起案者の返事を、議長の警告と同じ舞台（人の板・姿勢・吹き出し）で出す。押すと進み、返事の後に人が引いて結果の紙へ戻る
    private static bool CheckReturnScene()
    {
        var row = FindReturnableWithPlate();
        if (row == null) return Fail("差し戻せて板のある起案者の稟議が、シード 1〜" + SeedSearch + " に無い");
        var view = OpenDesk(row.Number);
        if (Room3D() == null || !(bool)HqGet(view, "_room3DActive")) return Unverified("3D の部屋が組めない器では場面の流れを見ていない（撮影で確かめる）");
        var proposal = (HqProposalView.Proposal)HqGet(view, "_selected");
        CommitReturnWithReasons(view);
        if (!(bool)HqGet(view, "_showingResult")) return Fail("差し戻しの押印が結果の紙に進まない");
        if (view.Root.Q<VisualElement>("hqReceiptStamp") != null) return Fail("差し戻しの結果の紙に判子が出ている（差し戻しは判を押さない）");
        HqCall(view, "BeginReturnScene", proposal, HqGet(view, "_presenterReasons"));
        if (HqGet(view, "_returnScene") == null) return Fail("差し戻しの後に起案者の場面が始まらない（板の鍵「" + row.Face + "」）");
        ArriveAtPose(view);
        var presenter = HqGet(view, "_presenter");
        if (presenter == null) return Fail("姿勢が上がった後に場面の層が出ない");
        var room = Room3D().Room;
        if (room.PersonKey == null || room.PersonMaterial.mainTexture == room.Kuze.Fade) return Fail("場面の間、人の板が起案者の絵に替わっていない（板の鍵「" + room.PersonKey + "」）");
        var dismissal = (VisualElement)HqGet(view, "_dismissalSpeech");
        var tag = (Label)HqGet(view, "_nameTag");
        var person = PersonRoster.Find(row.Face);
        if (tag.text != "朝倉 透｜社長（あなた）") return Fail("社長の名札が「朝倉 透｜社長（あなた）」でない（" + tag.text + "）");
        if (!dismissal.ClassListContains("hq3d-speech--player") || !tag.ClassListContains("hq3d-name-tag--player")) return Fail("社長の行が起案者と別の位置（hq3d-speech--player）に出ていない");
        if (!dismissal.ClassListContains(NoTailClass)) return Fail("社長の行に尾を消す印（" + NoTailClass + "）が無い");
        var said = dismissal.Query<Label>(className: "hq3d-speech-text").ToList();
        if (Joined(said) == "規模を|八割に絞って|ほしい。") return Fail("社長の行が 1 字ずつ出ず、最初から全部出ている");
        if (MarkShown(dismissal, out _)) return Fail("社長の行が出終わる前に印（▶）が見えている");
        PresenterAdvance(presenter);
        if (Joined(said) != "規模を|八割に絞って|ほしい。") return Fail("送り中の押しで社長の行が費用の札の 3 行まで出ない（" + Joined(said) + "）");
        if (!MarkShown(dismissal, out var presidentMark) || presidentMark != "▶") return Fail("社長の行が出終わった後に印「▶」が見えない（" + presidentMark + "）");
        if (!dismissal.ClassListContains("hq3d-speech--player")) return Fail("送り中の押しで次の 1 言へ進んでしまった");
        PresenterAdvance(presenter);
        var replied = dismissal.Query<Label>(className: "hq3d-speech-text").ToList();
        if (MarkShown(dismissal, out _)) return Fail("起案者の返事が出終わる前に印（×）が見えている");
        PresenterAdvance(presenter);
        if (!Joined(replied).Contains("規模を直し、") || !Joined(replied).EndsWith("再提出いたします。")) return Fail("起案者の返事が「…規模を直し、／再提出いたします。」でない（" + Joined(replied) + "）");
        if (dismissal.ClassListContains(NoTailClass)) return Fail("起案者の行に尾が無い");
        if (dismissal.ClassListContains("hq3d-speech--player") || tag.ClassListContains("hq3d-name-tag--player")) return Fail("起案者の行が社長の位置に出ている");
        if (tag.text != PersonTagOf(person)) return Fail("起案者の名札が「" + PersonTagOf(person) + "」でない（" + tag.text + "）");
        if (!MarkShown(dismissal, out var replyMark) || replyMark != "×") return Fail("起案者の返事が出終わった後に印「×」が見えない（" + replyMark + "）");
        PresenterAdvance(presenter);
        if (HqGet(view, "_returnScene") != null) return Fail("起案者の返事の後に場面が終わらない");
        ArriveAtPose(view);
        if (HqGet(view, "_presenter") != null) return Fail("場面を終えた後も場面の層が残る");
        if (room.PersonKey != null) return Fail("場面の後、人の板が起案者のまま（久世に戻らない）");
        var result = FindLabel(view.Root, "起案者に差し戻しました。");
        if (result == null || HiddenByPose(result)) return Fail("到着の後に結果の紙（判子・報告）の「起案者に差し戻しました。」が見えない");
        _note = "稟議 " + row.Number + "（板の鍵 " + row.Face + "）・社長の 1 言・起案者の返事 1 言・結果の紙に戻る";
        return true;
    }

    // 承認・却下・保留の押印、3D の部屋が無いとき、板の無い起案者では起案者の場面を出さない
    private static bool CheckReturnSceneNotShown()
    {
        var funding = FindFunding();
        if (funding == null) return Fail("資金繰りの防衛が机に出る世界が作れない（承認の押印の確かめ）");
        var approve = OpenDesk(funding.Number);
        HqSet(approve, "_stagedDecision", HqProposalView.Decision.Approve);
        HqCall(approve, "CommitStagedDecision");
        if (HqGet(approve, "_returnScene") != null || HqGet(approve, "_presenter") != null) return Fail("承認の押印の後に起案者の場面が出た");

        var row = FindReturnableWithPlate();
        if (row == null) return Fail("差し戻せて板のある起案者の稟議が無い（場面の条件の確かめ）");
        var view = OpenDesk(row.Number);
        var proposal = (HqProposalView.Proposal)HqGet(view, "_selected");
        var ret = HqProposalView.Decision.Return;
        if (!(bool)HqCall(view, "ReturnSceneWanted", proposal, ret)) return Fail("場面の条件がそろった差し戻しでも場面が出ない（前提）");
        foreach (var other in new[] { HqProposalView.Decision.Approve, HqProposalView.Decision.Reject, HqProposalView.Decision.Hold })
            if ((bool)HqCall(view, "ReturnSceneWanted", proposal, other)) return Fail(other + " で起案者の場面が出る条件になっている");
        HqSet(view, "_room3DActive", false);
        if ((bool)HqCall(view, "ReturnSceneWanted", proposal, ret)) return Fail("3D の部屋が無いのに起案者の場面が出る条件になっている");
        HqSet(view, "_room3DActive", true);
        var noPlate = new HqProposalView.Proposal(proposal.Number, proposal.Version, proposal.Title, proposal.Department, proposal.Proposer, "no-such-person", proposal.Cost, string.Empty, 0);
        if ((bool)HqCall(view, "ReturnSceneWanted", noPlate, ret)) return Fail("板の無い起案者の差し戻しで場面が出る条件になっている");

        GameRun.ResetAll();
        GameRun.StartNew(3);
        _note = "承認の押印は場面なし・差し戻しは承認・却下・保留・3D の部屋・板のどれかが偽なら出ない（稟議 " + row.Number + "）";
        return true;
    }

    // 手で切った行（\n の数＋1）を WrapLinesFor（吹き出しの字の幅・字の大きさ）に通し、出た行数が同じ（自動の折り返し 0 回）で 3 行以内なら null。違えばその理由
    private static string FitError(MethodInfo wrap, string text)
    {
        var manual = text.Split('\n');
        var wrapped = (List<string>)wrap.Invoke(null, new object[] { text, SpeechWidth, SpeechFontPx });
        if (wrapped.Count != manual.Length) return "自動の折り返し " + (wrapped.Count - manual.Length) + " 回";
        if (manual.Length > 3) return "行数 " + manual.Length + "（3 行まで）";
        return null;
    }

    // 起案者の返事と社長の行を、実際の折り方に通して確かめる（理由の組 7 通り・頭の 3 通り）。計算の判定で、実画面の収まりは撮影で確かめる
    private static bool CheckReturnRowsFit()
    {
        var wrap = typeof(HqProposalView).GetMethod("WrapLinesFor", AnyStatic) ?? throw new MissingMemberException("HqProposalView.WrapLinesFor が無い");
        var reasonSets = new[]
        {
            new string[0],
            new[] { "費用内訳を足す" },
            new[] { "実施内容を示す" },
            new[] { "検証方法を示す" },
            new[] { "費用内訳を足す", "実施内容を示す" },
            new[] { "費用内訳を足す", "検証方法を示す" },
            new[] { "実施内容を示す", "検証方法を示す" },
            new[] { "費用内訳を足す", "実施内容を示す", "検証方法を示す" },
            new[] { "費用を絞る" },
            new[] { "見込みを見直す" },
            new[] { "設備に回す" },
            new[] { "対象を変える" },
        };
        var heads = new HashSet<string>();
        var replies = 0;
        for (var seed = 1L; seed <= 20; seed++)
            for (var number = 1; number <= 5; number++)
                foreach (var reasons in reasonSets)
                {
                    var reply = RingiSpeech.ReplyReturnRows(new RingiSpeech.Request(seed, number, "題", "1.0 億ドル", reasons.Length, reasons)).Text;
                    if (reasons.Length == 1) heads.Add(reply.Split('\n')[0]);
                    var error = FitError(wrap, reply);
                    if (error != null) return Fail("起案者の返事「" + reply.Replace("\n", "／") + "」（理由 " + reasons.Length + " つ）: " + error);
                    replies++;
                }
        if (heads.Count != 3) return Fail("1 理由の返事で頭の 3 通りが揃わない（" + heads.Count + " 通り）");
        var presidents = 0;
        foreach (var reasons in reasonSets)
        {
            var text = RingiSpeech.PresidentReturnRows(reasons).Text;
            var error = FitError(wrap, text);
            if (error != null) return Fail("社長の行「" + text.Replace("\n", "／") + "」: " + error);
            presidents++;
        }
        // 本社の議長の警告（文ごとに分けて出す・HqProposalView.RenderDismissalSpeech と同じ）。幅 320px で 2 言目が 4 行に折れた（b432a702 のレビュー）
        var chairLines = (string[])(typeof(HqProposalView).GetField("DismissalSpeechLines", AnyStatic) ?? throw new MissingMemberException("HqProposalView.DismissalSpeechLines が無い")).GetValue(null);
        // 1 本の文はすべて同じ箱に積む（箱は 3 行分で固定）ので、行数は 1 本ごとの合計で測る。手で切った台詞は、表示の行数が手で切った行数と同じ（自動の折り返し 0 回）
        foreach (var line in chairLines)
        {
            var shown = 0;
            foreach (var sentence in (IEnumerable<string>)typeof(HqProposalView).GetMethod("Sentences", AnyStatic).Invoke(null, new object[] { line }))
                shown += ((List<string>)wrap.Invoke(null, new object[] { sentence, SpeechWidth, SpeechFontPx })).Count;
            var manual = line.Split('\n').Length;
            if (shown > 3) return Fail("議長の台詞「" + line.Replace("\n", "／") + "」: 行数 " + shown + "（3 行まで）");
            if (line.Contains("\n") && shown != manual) return Fail("議長の台詞「" + line.Replace("\n", "／") + "」: 自動の折り返し " + (shown - manual) + " 回");
        }
        _note = "起案者の返事 " + replies + " 通り（頭 3 通り）・社長の行 " + presidents + " 通り・議長の台詞 " + chairLines.Length + " 本・WrapLinesFor " + SpeechWidth + "px・" + SpeechFontPx + "px で自動の折り返し 0 回・3 行以内（計算の判定）";
        return true;
    }

    // 起案者の場面を Esc で飛ばした同じ押しの後、結果の紙が閉じない（D9 と同じ器。前提として通常の結果の紙は CloseTop で閉じる）
    private static bool CheckReturnSceneEscKeepsPaper()
    {
        var holder = new GameObject("ReturnSceneEscCheck", typeof(UIDocument));
        try
        {
            var document = holder.GetComponent<UIDocument>();
            document.panelSettings = UnityEditor.AssetDatabase.LoadAssetAtPath<PanelSettings>("Assets/UI/Meeting/MeetingPanelSettings.asset");
            var host = document.rootVisualElement;
            if (host == null || host.panel == null) return Fail("パネルが作れない（Esc の口を検査できない）");

            // 前提: この器で稟議の紙の × は Esc（CloseTop）で閉じる。結果の紙（判子・報告）には × が無いので、前提は稟議の紙で確かめる
            Start(3);
            var number = GameRun.Tray[0].Number;
            var control = new HqProposalView(() => { });
            host.Add(control.Root);
            SelectAndOpen(control, number);
            if (control.Root.Q<VisualElement>("hqProposalPaper") == null) return Fail("前提: 稟議の紙が直接開かない");
            PaperClose.CloseTop(host);
            if (HqGet(control, "_selected") != null) return Fail("前提: 開いた稟議の紙を CloseTop が閉じない（この検査は空になる）");
            control.Root.RemoveFromHierarchy();
            if (Room3D() == null) return Unverified("3D の部屋が組めない器では起案者の場面を出せないので、Esc の口は見ていない（撮影で確かめる）");

            // 本番: 同じ差し戻しで場面を出し、Esc（Presenter.OnKey）で飛ばした同じ押しの後に CloseTop を通す
            var row = FindReturnableWithPlate();
            if (row == null) return Fail("差し戻せて板のある起案者の稟議が無い（Esc の検査の本番）");
            var view = new HqProposalView(() => { });
            host.Add(view.Root);
            SelectAndOpen(view, row.Number);
            CommitReturnWithReasons(view);
            var proposal = (HqProposalView.Proposal)HqGet(view, "_selected");
            HqCall(view, "BeginReturnScene", proposal, HqGet(view, "_presenterReasons"));
            ArriveAtPose(view);
            var presenter = HqGet(view, "_presenter");
            if (presenter == null) return Fail("Esc の検査の前提: 起案者の場面が出ない");
            var onKey = typeof(Presenter).GetMethod("OnKey", Inst) ?? throw new MissingMemberException("Presenter.OnKey が無い");
            using (var key = KeyDownEvent.GetPooled('\u001b', KeyCode.Escape, EventModifiers.None))
            {
                try { onKey.Invoke(presenter, new object[] { key }); }
                catch (TargetInvocationException e) { throw e.InnerException ?? e; }
            }
            PaperClose.CloseTop(host);
            if (!(bool)HqGet(view, "_showingResult")) return Fail("Esc で場面を飛ばした同じ押しで、差し戻しの結果の紙が閉じた");
            if (FindLabel(view.Root, "起案者に差し戻しました。") == null) return Fail("Esc の後に結果の紙（判子・報告）が無い");
            _note = "稟議 " + row.Number + "・Esc で飛ばした同じ押しの後も結果の紙が残る（結果の紙に × は無く、CloseTop は何も閉じない）";
            return true;
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(holder);
            GameRun.ResetAll();
        }
    }

    // 演出の後（起案者の場面が終わって姿勢が休みに戻った後）と、議長の警告の入口で、人の板の絵が久世に戻る
    private static bool CheckKuzeRestored()
    {
        var row = FindReturnableWithPlate();
        if (row == null) return Fail("差し戻せて板のある起案者の稟議が無い（板の確かめ）");
        var view = OpenDesk(row.Number);
        if (Room3D() == null || !(bool)HqGet(view, "_room3DActive")) return Unverified("3D の部屋が組めない器では人の板の絵を見ていない（撮影で確かめる）");
        var proposal = (HqProposalView.Proposal)HqGet(view, "_selected");
        CommitReturnWithReasons(view);
        HqCall(view, "BeginReturnScene", proposal, HqGet(view, "_presenterReasons"));
        ArriveAtPose(view);
        var presenter = HqGet(view, "_presenter");
        if (presenter == null) return Fail("場面の層が出ない（板の確かめの前提）");
        var room = Room3D().Room;
        if (room.PersonKey == null) return Fail("場面の間に人の板が起案者の絵に替わっていない");
        // 送り中の押しで最後まで出し、出終わった後の押しで次へ（社長の 1 言 → 起案者の返事 → 終わり）
        for (var press = 0; press < 4; press++) PresenterAdvance(presenter);
        ArriveAtPose(view);
        if (room.PersonKey != null || room.PersonMaterial.mainTexture != room.Kuze.Fade) return Fail("演出の後、人の板が久世に戻っていない（板の鍵「" + room.PersonKey + "」）");

        // 議長の警告の入口: 板を起案者に替えたまま、議長の警告を開く
        Room3D().SetPerson(row.Face, HqRoomBuilder.LoadRuntimeTag("meeting-person-" + row.Face));
        if (room.PersonKey == null) return Fail("検査の前提: 板を起案者の絵に替えられない");
        HqCall(view, "ToggleReference", ReferenceKindOf("Dismissal"), true);
        if (HqGet(view, "_returnScene") != null) return Fail("組み直しで止めた判子の動きから、起案者の場面が始まった（止めた動きでは場面を始めない）");
        if (room.PersonKey != null || room.PersonMaterial.mainTexture != room.Kuze.Fade) return Fail("議長の警告の入口で、人の板が久世に戻らない（板の鍵「" + room.PersonKey + "」）");
        _note = "起案者の場面の終わり（姿勢の到着）と、議長の警告の入口で、人の板の絵は久世に戻る（組み直しで止めた判子の動きからは場面が始まらない）";
        return true;
    }

    // 根の下の字（完全一致）を探す
    private static Label FindLabel(VisualElement root, string text)
    {
        if (root is Label label && label.text == text) return label;
        foreach (var child in root.Children())
        {
            var found = FindLabel(child, text);
            if (found != null) return found;
        }
        return null;
    }

    // 借越 2 期と勤続を作って起案させ（Core の OfficerPromotionTests と同じ前提）、机の紙で候補を選び直す
    private static bool CheckPromotionOnDesk()
    {
        Start(1);
        var world = GameRun.World;
        var g = world.Governance;
        var t = world.Tick.Value;
        if (t < 2) return Fail("始まりの期が " + t + " で、前の 2 期の借越を置けない");
        DebugPromotion.Prepare(world);
        // 始めの期の起案は StartNew で済んでいる（GeneratedThroughTick が同じ期の起案を止める）。1 期戻して、この期をもう一度起案させる
        g.GeneratedThroughTick = new TickIndex(t - 1);
        GovernanceFlow.OpenPeriod(world);
        var promo = g.Proposals.Find(x => x.Kind == ProposalKind.Promotion);
        if (promo == null) return Fail("借越 2 期でも部長の増員が起案されない");
        // 机の札は期の始めの Tray から作る（GameRun.BeginPeriod）
        GameRun.BeginPeriod();
        var shared = (List<HqProposalView.Proposal>)typeof(HqProposalView).GetField("SharedProposals", BindingFlags.NonPublic | BindingFlags.Static).GetValue(null);
        var row = shared.Find(x => x.CoreId == promo.Id);
        if (row == null) return Fail("机に部長の増員が無い（Core の状態 " + promo.Status + "）");
        var view = OpenDesk(row.Number);
        var texts = Texts(view.Root);
        if (view.Root.Q<VisualElement>("proposal-paper-R-041") != null) return Fail("固定の札 R-041 が出ている");
        if (!texts.Any(x => x.Contains("部長の増員"))) return Fail("題「部長の増員」が出ない");
        var rows = ProposalBridge.PromotionRowsOf(row);
        if (rows.Length != 3) return Fail("候補が " + rows.Length + " 人（3 人のはず）");
        if (rows.Count(r => r.Selected) != 1 || !rows[0].Selected) return Fail("選択中が推薦の先頭 1 人でない");
        foreach (var r in rows)
            if (!texts.Contains(r.Head)) return Fail("候補の行「" + r.Head + "」が紙の 1 頁目に出ない");
        var pick = rows[2].OfficerId;
        var before = row.Cost;
        HqCall(view, "ChoosePromotionCandidate", pick);
        var p = g.Proposals.Find(x => x.Id == promo.Id && x.Version == row.CoreVersion);
        if (OfficerPromotion.SelectedOfficerId(p) != pick) return Fail("押した候補が Core の選択中にならない");
        if (row.Cost != ProposalBridge.CostTextOf(p.Forecast.CurrentQuarterSpend.Raw)) return Fail("机の申請額 " + row.Cost + " が Core の " + ProposalBridge.CostTextOf(p.Forecast.CurrentQuarterSpend.Raw) + " と違う");
        var after = ProposalBridge.PromotionRowsOf(row);
        if (!after[2].Selected || after[0].Selected) return Fail("選び直した後の◉が押した候補に移らない");
        texts = Texts(view.Root);
        if (!texts.Contains(after[2].Head)) return Fail("選び直した後の紙に「" + after[2].Head + "」が出ない");
        if (!row.ContentLines.Any(x => x.StartsWith("昇進：", StringComparison.Ordinal))) return Fail("内容の欄に昇進の行が無い");
        row.ForgetCanReturn();
        if (!row.CanReturn) return Fail("札（人件費の低い候補・推薦点の高い候補）があるのに差し戻せない");
        var cards = ProposalBridge.ReturnCards(row).Where(c => c.Available).Select(c => c.Label).ToList();
        if (cards.Count == 0) return Fail("押せる差し戻しの札が無い");
        _note = "申請額 " + before + " → " + row.Cost + "・" + string.Join(" / ", row.ContentLines) + "・押せる札 " + string.Join("／", cards);
        return true;
    }

    // 2 年度目の初めの期にして起案させ（Core の ExternalHireYearlyTests と同じ前提）、机の紙で候補を選び直す
    private static bool CheckExternalHireOnDesk()
    {
        Start(1);
        var world = GameRun.World;
        var g = world.Governance;
        var t = world.Tick.Value;
        if (t < 1) return Fail("始まりの期が " + t + " で、起案をやり直せない");
        world.FiscalPlan.PlanYearIndex = 1;
        world.FiscalPlan.PlanQuarter = 0;
        if (ExternalHire.DueDepartment(world) < 0) return Fail("2 年度目の初めの期にしても中途採用の配属先が決まらない");
        g.GeneratedThroughTick = new TickIndex(t - 1);
        GovernanceFlow.OpenPeriod(world);
        var hire = g.Proposals.Find(x => x.Kind == ProposalKind.ExternalHire && x.Actions.Count > 0);
        if (hire == null) return Fail("2 年度目の初めの期に中途の課長採用が起案されない（人事総務部の起案の作業点が足りない年は飛ぶ）");
        GameRun.BeginPeriod();
        var shared = (List<HqProposalView.Proposal>)typeof(HqProposalView).GetField("SharedProposals", BindingFlags.NonPublic | BindingFlags.Static).GetValue(null);
        var row = shared.Find(x => x.CoreId == hire.Id);
        if (row == null) return Fail("机に中途の課長採用が無い（Core の状態 " + hire.Status + "）");
        var view = OpenDesk(row.Number);
        var texts = Texts(view.Root);
        if (!texts.Any(x => x.Contains("課長の中途採用"))) return Fail("題「課長の中途採用」が出ない");
        var rows = ProposalBridge.PromotionRowsOf(row);
        if (rows.Length != 3) return Fail("候補が " + rows.Length + " 人（3 人のはず）");
        if (rows.Count(r => r.Selected) != 1 || !rows[0].Selected) return Fail("選択中が推薦の先頭 1 人でない");
        foreach (var r in rows)
        {
            if (!PersonRoster.TryFind(r.PersonKey, out var person) || person.Name.Length == 0) return Fail("候補 " + r.PersonKey + " の人（名前）が名簿に無い");
            if (!texts.Contains(r.Head)) return Fail("候補の行「" + r.Head + "」が紙の 1 頁目に出ない");
        }
        var pick = rows[2].OfficerId;
        HqCall(view, "ChoosePromotionCandidate", pick);
        var p = g.Proposals.Find(x => x.Id == hire.Id && x.Version == row.CoreVersion);
        if (ExternalHire.SelectedPersonKey(p) != pick) return Fail("押した候補が Core の選択中にならない");
        var after = ProposalBridge.PromotionRowsOf(row);
        if (!after[2].Selected || after[0].Selected) return Fail("選び直した後の◉が押した候補に移らない");
        texts = Texts(view.Root);
        if (!texts.Contains(after[2].Head)) return Fail("選び直した後の紙に「" + after[2].Head + "」が出ない");
        _note = string.Join(" / ", after.Select(r => r.Head)) + "・" + row.Cost;
        return true;
    }

    private static bool CheckReturnCardsAvailable()
    {
        var checkedRows = 0;
        var returned = 0;
        for (var seed = 1L; seed <= 6; seed++)
        {
            Start(seed);
            foreach (var row in ProposalBridge.Build())
            {
                if (!row.CanReturn) continue;
                checkedRows++;
                var cards = ProposalBridge.ReturnCards(row);
                var usable = cards.Where(c => c.Available).ToList();
                if (usable.Count == 0) return Fail("シード " + seed + " の " + row.Number + "（版 " + row.CoreVersion + "）は差し戻せるのに押せる札が無い: " + string.Join(" / ", cards.Select(c => c.Label + "：" + c.Why)));
                for (var round = 0; round < 2; round++)
                {
                    var card = ProposalBridge.ReturnCards(row).FirstOrDefault(c => c.Available);
                    if (card == null) break;
                    if (!ProposalBridge.Decide(row, HqProposalView.Decision.Return, out var reason, default, card.Kind)) break;
                    ProposalBridge.SyncAfterReturn(row);
                    returned++;
                    row.ForgetCanReturn();
                    // 当期 3 回の後は札が「今期はもう差し戻せない」になるのが正しい（保留へ進む）
                    if (!row.CanReturn || row.ReturnCount >= 3) break;
                    var after = ProposalBridge.ReturnCards(row);
                    if (!after.Any(c => c.Available))
                    {
                        var w = GameRun.World;
                        var st = w.Governance.Proposals.Find(x => x.Id == row.CoreId && x.Version == row.CoreVersion);
                        var all = string.Join(",", w.Governance.Proposals.Where(x => st != null && x.SeriesId == st.SeriesId).Select(x => "id" + x.Id + "v" + x.Version + ":" + x.Status));
                        var route = st == null ? "無し" : Carrier.Core.Governance.ProposalDecisionService.ResolveRoute(w.Governance, st, w.Tick).Error.ToString();
                        return Fail("シード " + seed + " の " + row.Number + " を " + (round + 1) + " 回差し戻した新版（id " + row.CoreId + " 版 " + row.CoreVersion + "）で押せる札が無い・Core の稟議 " + (st == null ? "見つからない" : st.Status.ToString()) + "・経路 " + route + "・系列 " + all + "・段 " + GameRun.Phase + "・札 " + string.Join(" / ", after.Select(c => c.Label + "：" + c.Why)) + "・回数 " + row.ReturnCount);
                    }
                }
            }
        }
        if (checkedRows == 0 || returned == 0) return Fail("差し戻せる稟議が無い（対照が無い）");
        _note = "差し戻せる稟議 " + checkedRows + " 件・差し戻し " + returned + " 回";
        return true;
    }

    private static bool CheckPresenterPlates()
    {
        var faces = 0;
        var made = 0;
        for (var seed = 1L; seed <= 6; seed++)
        {
            Start(seed);
            foreach (var row in ProposalBridge.Build())
            {
                if (string.IsNullOrEmpty(row.Face)) continue;
                faces++;
                if (!HqRoomBuilder.HasRuntimeTag("meeting-person-" + row.Face)) return Fail("シード " + seed + " の " + row.Number + " の起案者 " + row.Face + " の板が無い（差し戻しの場面が出ない）");
                if (Resources.Load<TextAsset>("Room3D/meeting-person-" + row.Face + ".png") == null) made++;
            }
        }
        if (faces == 0) return Fail("顔のある起案者が居ない（対照が無い）");
        _note = "起案者 " + faces + " 件（うち Resources に絵が無く実行中に作る板 " + made + " 件）";
        return true;
    }

    private static bool CheckNoFollowUpConditions()
    {
        var shown = 0;
        for (var seed = 1L; seed <= 6; seed++)
        {
            Start(seed);
            foreach (var row in ProposalBridge.Build())
                foreach (var option in ProposalBridge.ConditionOptions(row))
                {
                    if (option.Label.Contains("翌四半期へ回す") || option.Label.Contains("今四半期にする")) return Fail("シード " + seed + " の " + row.Number + " に「" + option.Label + "」が出る");
                    shown++;
                }
        }
        if (shown == 0) return Fail("条件の札が 1 枚も出ない（対照が無い）");
        _note = "シード 1〜6 の条件の札 " + shown + " 枚";
        return true;
    }

    private static bool CheckCorrectionLines()
    {
        Start(1);
        var g = GameRun.World.Governance;
        var origin = g.Proposals.Find(x => GameRun.IsDecidable(x.Status));
        if (origin == null) return Fail("元にする稟議が無い");
        var correction = new ProposalState { Id = origin.Id + 10000, Kind = origin.Kind, RegionId = origin.RegionId, Purpose = ProposalPurpose.Correction, ParentProposalId = origin.Id, ParentVersion = origin.Version, Actions = new List<ProposalAction>(), DraftedTick = GameRun.World.Tick };
        var title = ProposalBridge.ListTitleOfState(correction);
        var lines = ProposalBridge.ContentLinesOfState(correction);
        if (!title.StartsWith("【訂正】", StringComparison.Ordinal)) return Fail("題が「" + title + "」");
        var label = ProposalBridge.LabelOf(g, origin);
        if (lines.Length != 2 || !lines[0].Contains(label) || !lines[1].Contains("実行する物はありません")) return Fail("内容の欄が「" + string.Join(" / ", lines) + "」（元 " + label + "）");
        // 人事の稟議の訂正は空束なので、部署と人数は元の稟議から読む（「訂正：の採用（0 人）」が出た・通しプレイ m22-e514）
        // 期 1 の机に人事の稟議が出るとは限らないので、元の採用の稟議（営業部・12 人）を検査の世界に置いて確かめる（Start で世界は作り直す）
        var deptIndex = g.Departments.FindIndex(d => d.Kind == DepartmentKind.Sales);
        if (deptIndex < 0) return Fail("営業部が無い");
        var dept = g.Departments[deptIndex];
        var org = new ProposalState { Id = origin.Id + 20000, Version = 1, Kind = ProposalKind.Hire, RegionId = -1, Purpose = ProposalPurpose.New, Actions = new List<ProposalAction> { new ProposalAction { Quantity = 12, OrganizationTargetId = dept.Id } }, DraftedTick = GameRun.World.Tick };
        g.Proposals.Add(org);
        var fix = new ProposalState { Id = org.Id + 10000, Kind = org.Kind, RegionId = -1, Purpose = ProposalPurpose.Correction, ParentProposalId = org.Id, ParentVersion = org.Version, Actions = new List<ProposalAction>(), DraftedTick = GameRun.World.Tick };
        var orgTitle = ProposalBridge.ListTitleOfState(fix);
        var want = ProposalBridge.ListTitleOfState(org);
        g.Proposals.Remove(org);
        if (orgTitle != "【訂正】" + want || !want.Contains("12人") || !want.Contains(ProposalBridge.DepartmentKindName(DepartmentKind.Sales))) return Fail("人事の訂正の題が「" + orgTitle + "」（元「" + want + "」）");
        _note = title + "・" + lines[0] + "・" + orgTitle;
        return true;
    }

    private static bool Fail(string why)
    {
        _why = why;
        return false;
    }

    private static string Line(string item, string text, Func<bool> test)
    {
        _why = null;
        _note = null;
        _unverified = false;
        try
        {
            if (test()) return (_unverified ? "未確認 " : "OK ") + item + " " + text + (_note == null ? string.Empty : "（" + _note + "）");
            return "NG " + item + " " + text + " 理由: " + (_why ?? "理由を書いていない条件が偽");
        }
        catch (Exception e)
        {
            return "NG " + item + " " + text + " 例外 " + e.GetType().Name + ": " + e.Message.Replace('\n', ' ');
        }
    }
}
