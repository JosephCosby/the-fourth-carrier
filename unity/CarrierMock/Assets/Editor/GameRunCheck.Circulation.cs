using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Carrier.Core.Governance;
using Carrier.Core.Model;
using UnityEngine;
using UnityEngine.UIElements;

public static partial class GameRunCheck
{
    // 机の束の見出し（字は「回覧」だけ）と未読の印の数字。印が無ければ空を返す
    private static string CirculationHeading(HqProposalView view) => view.Root.Q<Label>(className: "hq__circ-heading")?.text;

    private static string CirculationBadge(HqProposalView view) => view.Root.Q<Label>(className: "parts-count-badge")?.text;

    // 本物の回覧を作る: 今のゲームの専決の割合を 100% にして机の稟議を Core の専決にかける（ProposalDelegation が専決者の名で社長へ回覧を置く）。
    // 足りなければ期を閉じて進め（次の期の起案も 100% で専決にかかる）、最大 maxAdvances 期まで繰り返す。できた件数を返す
    internal static int GrowCirculations(int atLeast, int maxAdvances)
    {
        for (var step = 0; ; step++)
        {
            var g = GameRun.World.Governance;
            g.DelegationChiefPct = 100;
            g.DelegationDirectorPct = 100;
            g.DelegationExecutivePct = 100;
            ProposalDelegation.Process(GameRun.World);
            CirculationBridge.Reset();
            var count = CirculationBridge.Documents.Count(CirculationBridge.InTray);
            if (count >= atLeast || step >= maxAdvances) return count;
            TermDecide();
            if (!HqProposalView.TryClosePeriod() || !GameRun.CanAdvance) return count;
            GameRun.Advance();
        }
    }

    // 種を順に試し、未閲の回覧が atLeast 件以上できた種を返す（できなければ 0）。回覧ができた期は GameRun.PeriodNumber
    private static long SeedCirculations(int atLeast)
    {
        for (long seed = 1; seed <= 6; seed++)
        {
            CirculationBridge.Reset();
            GameRun.ResetAll();
            GameRun.StartNew(seed);
            if (GrowCirculations(atLeast, 3) >= atLeast) return seed;
        }
        return 0;
    }

    // (z16) 回覧の束（段 A）。Core の回覧の数が束の見出し・札と一致し、閲を Core に記録すると束から減り、札を開くと紙が出て × で戻る。期限は専決の期の 2 期後の開始。
    // 本物の順（閲と意見の札 → 期を閉じる → 進める）で閲・意見・放置の期数 L が次の期に残り、意見の札が次の期の専決の得点に効く。回覧が無い束は「回覧なし」と用途を出す
    private static bool CheckCirculationTray()
    {
        CirculationBridge.Reset();
        GameRun.ResetAll();
        GameRun.StartNew(1);
        var empty = new HqProposalView(() => { });
        HqMethod("ShowDesk").Invoke(empty, null);
        var emptyTexts = ShownTexts(empty.Root);
        if (CirculationBridge.Documents.Length != 0) return Fail("初期の割合の新しいゲームに回覧がある（" + CirculationBridge.Documents.Length + " 件）");
        if (!emptyTexts.Contains("回覧なし") || !emptyTexts.Contains(HqProposalView.EmptyTrayNote) || CirculationBadge(empty) != null
            || empty.Root.Query<Button>(className: "hq__circ-tab").ToList().Count != 0)
            return Fail("回覧の無い束に「回覧なし」と用途が出ない（または印・札が出る）");

        var seed = SeedCirculations(2);
        if (seed == 0) return Fail("種 1〜6 の 4 期までのどれでも、割合 100% の専決で未閲の回覧が 2 件以上できない");
        var documents = CirculationBridge.Documents.Where(CirculationBridge.InTray).ToArray();
        var n = documents.Length;
        var view = new HqProposalView(() => { });
        HqMethod("ShowDesk").Invoke(view, null);
        if (CirculationHeading(view) != "回覧" || CirculationBadge(view) != n.ToString()) return Fail("机の束の見出しが「回覧」で未読の印の数字が " + n + " でない（" + CirculationBadge(view) + "）");
        if (view.Root.Query<Button>(className: "hq__circ-tab").ToList().Count != 2) return Fail("机の束の札が 1 頁に 2 枚でない");
        if (n > 2 && !ViewTexts(view.Root).Contains("1 / " + ((n + 1) / 2))) return Fail("札の頁送り（1 / " + ((n + 1) / 2) + "）が出ない");

        var first = documents[0];
        // 綴じの検査に使う、閲を押さないもう 1 件（束に載っている今のうちに選ぶ）
        var other = documents[1];
        var circulated = GameRun.PeriodOfTick(first.CirculatedTick);
        var dueOk = GameRun.PeriodOfTick(first.DueTick) == circulated + 2
            && CirculationBridge.DeadlineInline(first) == GameRun.LabelOf(circulated + 2) + "の開始まで";
        if (!dueOk) return Fail("確認の期限が専決の期の 2 期後の開始でない（" + CirculationBridge.DeadlineInline(first) + "）");

        HqMethod("OpenCirculationPaper").Invoke(view, new object[] { Array.IndexOf(CirculationBridge.Documents, first) });
        var shown = ViewTexts(view.Root);
        if (view.Root.Q<VisualElement>(className: "hq__circ-layer") == null || !shown.Contains("1 / " + n + "件") || !shown.Contains("押す") || !shown.Contains(first.ListTitle))
            return Fail("札を開いた机に回覧の紙（件名・押す・1 / " + n + "件）が出ない");
        if (!shown.Exists(text => text.Contains("確認の期限 ") && text.Contains("四半期の開始まで"))) return Fail("紙の右の欄に確認の期限の札が出ない");
        OpenDeskDetail(view);
        HqMethod("MoveCirculationPaper").Invoke(view, new object[] { 1 });
        var overlay = view.Root.Q<VisualElement>(className: "circ__overlay");
        if (overlay != null && overlay.ClassListContains("circ__overlay--open")) return Fail("紙の全文の幕が次の紙へ送った後も開いたまま（R2）");
        var stampButton = view.Root.Q<Button>(name: "circulationStampButton");
        if (stampButton == null || stampButton.style.display.value == DisplayStyle.None) return Fail("次の紙の確認印（押す）が押せる形で出ていない（R2）");
        HqMethod("CloseCirculationPaper").Invoke(view, null);
        if (view.Root.Q<VisualElement>(className: "hq__circ-layer") != null) return Fail("× で回覧の紙が閉じない");

        // 閲と意見の札を Core に書く。閲の前は意見を付けられない
        if (CirculationBridge.AddOpinion(first, true)) return Fail("閲の前に意見の札が付いた");
        if (!CirculationBridge.MarkRead(first) || !first.IsRead) return Fail("閲が Core に記録されない");
        if (!CirculationBridge.AddOpinion(first, true) || first.Opinion != CirculationBridge.Favorable) return Fail("閲の後に意見の札（賛成の意見）が Core に記録されない");
        HqMethod("ShowDesk").Invoke(view, null);
        if (CirculationBadge(view) != (n - 1).ToString()) return Fail("閲の後の束の未読の数が " + (n - 1) + " でない（" + CirculationBadge(view) + "）");

        // 本物の順: 期を閉じて進めても閲と意見が残り、意見は次の期の同種の専決の得点に効き、閲があった専決者の L は 0
        var officer = first.OfficerId;
        var kind = first.Kind;
        TermDecide();
        if (!HqProposalView.TryClosePeriod() || !GameRun.CanAdvance) return Fail("回覧の期を閉じて進められない（回覧の検査）");
        // 閉じた後の次の期の世界は期首の数えと専決を済ませているので、閲と意見は押せない（押しても効かないため）
        var closedView = CirculationBridge.Documents.FirstOrDefault(d => d.ProposalId == other.ProposalId && d.OfficerId == other.OfficerId);
        if (CirculationBridge.CanWrite || (closedView != null && CirculationBridge.MarkRead(closedView))) return Fail("期を閉じた後に閲が押せる（次の期に効かない）");
        GameRun.Advance();
        var g = GameRun.World.Governance;
        var kept = CirculationBridge.Documents.FirstOrDefault(d => d.ProposalId == first.ProposalId && d.OfficerId == officer);
        if (kept == null || !kept.IsRead || kept.Opinion != CirculationBridge.Favorable) return Fail("期を進めた後に閲か意見の札が残らない");
        if (CirculationService.OpinionAdjustment(g, officer, kind, GameRun.World.Tick) != CirculationBridge.OpinionWeight) return Fail("意見の札が次の期の専決の得点に +" + CirculationBridge.OpinionWeight + " で効かない");
        var idle = g.CirculationIdles.FindIndex(x => x.OfficerId == officer);
        if (idle < 0 || g.CirculationIdles[idle].IdleQuarters != 0) return Fail("閲があった専決者の放置の期数 L が 0 でない");

        // 未閲のまま 2 期後の開始で綴じる。綴じた回覧は束に載らず、台帳に「未閲で綴じた」で出て、押せない
        var unread = CirculationBridge.Documents.FirstOrDefault(d => d.ProposalId == other.ProposalId && d.Version == other.Version && d.OfficerId == other.OfficerId);
        if (unread == null) return Fail("閲を押していない回覧が次の期に見つからない（綴じの検査）");
        var due = GameRun.PeriodOfTick(unread.DueTick);
        if (GameRun.PeriodNumber < due && !CirculationBridge.InTray(unread)) return Fail("綴じの期の前に、閲を押していない回覧が束から消えた");
        while (GameRun.PeriodNumber < due)
        {
            TermDecide();
            if (!HqProposalView.TryClosePeriod() || !GameRun.CanAdvance) return Fail("綴じの期まで進められない（回覧の検査・期 " + GameRun.PeriodNumber + "）");
            GameRun.Advance();
        }
        unread = CirculationBridge.Documents.First(d => d.ProposalId == unread.ProposalId && d.OfficerId == unread.OfficerId);
        if (!unread.ClosedUnread || CirculationBridge.InTray(unread) || CirculationBridge.StateText(unread) != "未読で綴じた" || CirculationBridge.MarkRead(unread))
            return Fail("2 期後の開始で未閲の回覧が綴じられない（束に残る・押せる）");

        CirculationBridge.Reset();
        GameRun.ResetAll();
        _note = "種 " + seed + " の本物の回覧 " + n + " 件が束の印・札と一致・期限は 2 期後の開始・閲と意見が期を越えて残り意見は次期の得点に +" + CirculationBridge.OpinionWeight + "・L＝0・未閲は 2 期後に綴じる・回覧の無い束に「回覧なし」";
        return true;
    }

    // (z17) 回覧の台帳と紙の折り目（段 B）。副タブ「回覧」の行き先は台帳（閲覧済みと未閲で綴じた回覧）。台帳 0 件で「台帳の回覧はありません」。二度目に開いた紙にも意見の操作が出る。
    // 紙の「全文・費用・承認記録」に Core から作った基準額・版・承認者・確認の期限が出て、Core に元が無い字（現金変動・完成・異議）は出ない
    private static bool CheckReadCirculations()
    {
        var probeRoot = new VisualElement();
        probeRoot.Add(new Label("見える"));
        var hidden = new Label("隠れる");
        hidden.style.display = DisplayStyle.None;
        probeRoot.Add(hidden);
        var probe = ShownTexts(probeRoot);
        if (!probe.Contains("見える") || probe.Contains("隠れる")) return Fail("表示中の字だけを数える補助関数が display:none の字を数える（バッチで display が効いていない）");
        if (SeedCirculations(2) == 0) return Fail("割合 100% の専決で未閲の回覧が 2 件以上できない");
        var view = new HqProposalView(() => { });
        HqMethod("ShowDesk").Invoke(view, null);
        var all = CirculationBridge.Documents;
        HqMethod("OpenReadCirculations").Invoke(view, null);
        if (all.All(CirculationBridge.InTray) && !ShownTexts(view.Root).Contains("台帳の回覧はありません")) return Fail("台帳 0 件の一覧に「台帳の回覧はありません」が出ない");

        var ledgerBefore = CirculationBridge.LedgerCount;
        var documents = all.Where(CirculationBridge.InTray).Take(2).ToArray();
        CirculationBridge.MarkRead(documents[0]);
        CirculationBridge.MarkRead(documents[1]);
        var ledger = ledgerBefore + 2;
        var readIndices = new[] { Array.IndexOf(all, documents[0]), Array.IndexOf(all, documents[1]) };
        HqMethod("OpenReadCirculations").Invoke(view, null);
        if (!ShownTexts(view.Root).Contains("回覧の台帳　" + ledger + "件")) return Fail("台帳の見出しが「回覧の台帳　" + ledger + "件」でない");
        if (ShownButtons(view.Root, "hq__circ-read-row").Count != Math.Min(ledger, 5)) return Fail("台帳の行が " + Math.Min(ledger, 5) + " 件と合わない");
        if (!ShownTexts(view.Root).Contains(CirculationBridge.DeadlineInline(documents[0]))) return Fail("台帳の行に Core の確認の期限が出ない");

        HqMethod("ShowReadCirculationPaper").Invoke(view, new object[] { readIndices[0] });
        HqMethod("ShowReadCirculationPaper").Invoke(view, new object[] { readIndices[1] });
        if (!ShownTexts(view.Root).Contains(CirculationBridge.Favorable)) return Fail("二度目に開いた紙に意見の操作（賛成の意見）が出ない");
        OpenDeskDetail(view);
        var detail = ShownTexts(view.Root);
        foreach (var item in new[] { "基準額 " + documents[1].AmountText, "第" + documents[1].Version + "版", "承認者：" + documents[1].Approver, "確認の期限：" })
            if (!detail.Exists(text => text.Contains(item))) return Fail("紙の「全文・費用・承認記録」に「" + item + "」が出ない");
        foreach (var item in new[] { "現金変動", "完成：", "異議", "合議：技術・財務" })
            if (detail.Exists(text => text.Contains(item))) return Fail("紙の「全文・費用・承認記録」に Core に元が無い「" + item + "」が出る");

        CirculationBridge.Reset();
        GameRun.ResetAll();
        _note = "台帳 0 件で「台帳の回覧はありません」・閲覧済みを足した台帳（見出し・行・Core の期限）・二度目に開いた紙に意見の操作・折り目に Core の基準額・版・承認者・期限があり、現金変動・完成・異議・作り物の合議は無い";
        return true;
    }

    // 机の回覧の紙の「全文・費用・承認記録」を開く（OpenOverlay を反射で呼ぶ。引数は B の bool、C では無し）
    private static void OpenDeskDetail(HqProposalView view)
    {
        var desk = typeof(HqProposalView).GetField("_deskCirculation", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(view);
        var open = desk.GetType().GetMethod("OpenOverlay", BindingFlags.NonPublic | BindingFlags.Instance);
        open.Invoke(desk, open.GetParameters().Length == 0 ? null : new object[] { false });
    }

    // (z18) 旧い回覧の画面の語（段 C）と出さない操作。本社の机・机の紙・台帳の字に「回覧の一覧を開く」「ほかの束」「単独承認の一覧」「判断は本社の提案」「異議」「見本」が出ない（異議は未実装・PL 裁定）
    private static bool CheckOldCirculationWords()
    {
        if (SeedCirculations(1) == 0) return Fail("割合 100% の専決で回覧ができない");
        var view = new HqProposalView(() => { });
        HqMethod("ShowDesk").Invoke(view, null);
        var shown = CirculationTexts(view);
        // 束・紙・台帳のどれかが字を出さないと、語が無いことを確かめたことにならない（下限）
        if (shown.Count == 0) return Fail("机の回覧の束に字が無い（検査が空振り）");
        HqMethod("OpenCirculationPaper").Invoke(view, new object[] { 0 });
        if (view.Root.Q<VisualElement>(className: "circ") == null) return Fail("回覧の紙が開いていない");
        shown.AddRange(CirculationTexts(view));
        OpenDeskDetail(view);
        shown.AddRange(CirculationTexts(view));
        HqMethod("OpenReadCirculations").Invoke(view, null);
        shown.AddRange(CirculationTexts(view));
        foreach (var word in new[] { "回覧の一覧を開く", "ほかの束", "単独承認の一覧", "判断は本社の提案", "異議", "見本" })
            if (shown.Exists(text => text.Contains(word))) return Fail("机と紙と台帳の字に「" + word + "」が出る");
        CirculationBridge.Reset();
        GameRun.ResetAll();
        _note = "机・札を開いた紙（折り目を開いた後）・台帳の字 " + shown.Count + " 件に旧い語・異議・見本 0 件（6 語）";
        return true;
    }

    // 回覧の部品（机の束と紙・台帳の層）の字。机のほかの紙の字は数えない
    private static List<string> CirculationTexts(HqProposalView view)
    {
        var texts = new List<string>();
        foreach (var className in new[] { "hq__circ-tray", "hq__circ-layer" })
            foreach (var element in view.Root.Query<VisualElement>(className: className).ToList())
                texts.AddRange(ViewTexts(element));
        return texts;
    }

    // (z21) 回覧の紙・束・台帳の枠は、上の帯の下端と下の帯の上端の間に入り、左の稟議の箱（右端 230）に食い込まない。層は押しを通す（Ignore）。位置は HqProposalView が定数から置く。
    // 実行の印の期の字は回覧が置かれた期（期 1）で、期を進めても変わらない
    private static bool CheckCirculationFrames()
    {
        if (SeedCirculations(1) == 0) return Fail("割合 100% の専決で回覧ができない");
        var view = new HqProposalView(() => { });
        HqMethod("ShowDesk").Invoke(view, null);
        HqMethod("OpenCirculationPaper").Invoke(view, new object[] { 0 });
        var layer = view.Root.Q<VisualElement>(className: "hq__circ-layer");
        if (layer == null || layer.pickingMode != PickingMode.Ignore) return Fail("回覧の層が押しを通さない（Ignore でない）");
        var paper = view.Root.Q<VisualElement>(className: "circ");
        var tray = view.Root.Q<VisualElement>(className: "hq__circ-tray");
        if (paper == null || tray == null) return Fail("机の上に回覧の紙か束が出ていない");
        var failure = Frame("回覧の紙", paper, 0f) ?? Frame("束", tray, HqProposalView.ViewTop);
        if (failure != null) return Fail(failure);
        if (tray.style.display.value != DisplayStyle.None) return Fail("回覧の紙を開いた間に机の束が出ている（束の札の切れ端が紙の外の右に残る）");
        HqMethod("OpenReadCirculations").Invoke(view, null);
        var readFrame = view.Root.Q<VisualElement>(className: "hq__circ-read-frame");
        if (readFrame == null) return Fail("台帳の枠が出ていない");
        failure = Frame("台帳", readFrame, 0f);
        if (failure != null) return Fail(failure);
        var deskTray = view.Root.Q<VisualElement>(className: "hq__circ-tray");
        if (deskTray != null && deskTray.style.display.value != DisplayStyle.None) return Fail("台帳を開いた間に机の束が出ている");
        var id = CirculationBridge.Documents[0].ProposalId;
        var circulated = GameRun.PeriodOfTick(CirculationBridge.Documents[0].CirculatedTick);
        if (!ReceivedPeriodIs(paper, circulated)) return Fail("実行の印の期の字が回覧の期の「" + GameRun.LabelOf(circulated) + "」でない");
        TermDecide();
        if (!HqProposalView.TryClosePeriod() || !GameRun.CanAdvance) return Fail("次の期へ進められない（実行の印の検査）");
        GameRun.Advance();
        var index = Array.FindIndex(CirculationBridge.Documents, d => d.ProposalId == id);
        if (index < 0) return Fail("次の期で前の期の回覧が見つからない");
        var viewPeriod2 = new HqProposalView(() => { });
        HqMethod("ShowDesk").Invoke(viewPeriod2, null);
        HqMethod("OpenCirculationPaper").Invoke(viewPeriod2, new object[] { index });
        var paperPeriod2 = viewPeriod2.Root.Q<VisualElement>(className: "circ");
        if (paperPeriod2 == null || !ReceivedPeriodIs(paperPeriod2, circulated)) return Fail("次の期に開いた回覧の実行の印が「" + GameRun.LabelOf(circulated) + "」でない");
        CirculationBridge.Reset();
        GameRun.ResetAll();
        _note = "回覧の紙（上端 " + paper.style.top.value.value + "・下端 " + (paper.style.top.value.value + paper.style.height.value.value) + "）・束（下端 " + (HqProposalView.ViewTop + tray.style.top.value.value + tray.style.height.value.value) + "）・台帳の枠が上の帯の下端 " + HqProposalView.HeaderBottom + " と下の帯の上端 " + HqProposalView.FooterTop + " の間に入り、左の稟議の箱（右端 " + HqProposalView.ProposalTrayRight + "）に食い込まない（層は押しを通す）・実行の印は回覧の期";
        return true;

        // 枠の上端・下端・左端を、HqProposalView が置いた値（inline）で比べる。offsetY は .hq__view の上端（束だけ）
        string Frame(string name, VisualElement element, float offsetY)
        {
            var top = offsetY + element.style.top.value.value;
            var bottom = top + element.style.height.value.value;
            var left = element.style.left.value.value;
            if (top < HqProposalView.HeaderBottom) return name + "の上端 " + top + " が上の帯の下端 " + HqProposalView.HeaderBottom + " より上";
            if (bottom > HqProposalView.FooterTop) return name + "の下端 " + bottom + " が下の帯の上端 " + HqProposalView.FooterTop + " を越える";
            if (left < HqProposalView.ProposalTrayRight) return name + "の左端 " + left + " が左の稟議の箱の右端 " + HqProposalView.ProposalTrayRight + " に食い込む";
            return null;
        }
    }

    // (z23) 紙の × と期限の札と「？」の窓の矩形。紙の × と期限の札は inline の位置と大きさを読む（USS だけの位置は 0 になるので大きさの 0 は失敗）。窓は確認印の「？」と同じ経路（HelpHost）の上に開く。窓の × は PaperClose.uss（right 12px・top 12px・28×28）の位置
    private static bool CheckCirculationRects()
    {
        if (SeedCirculations(1) == 0) return Fail("割合 100% の専決で回覧ができない");
        var view = new HqProposalView(() => { });
        HqMethod("ShowDesk").Invoke(view, null);
        HqMethod("OpenCirculationPaper").Invoke(view, new object[] { 0 });
        var close = view.Root.Q<Button>(className: "hq__circ-close");
        var deadline = view.Root.Q<VisualElement>(className: "circ__deadline");
        if (close == null || deadline == null) return Fail("紙の × か期限の札が机に出ていない");
        var failures = new List<string>();
        var closeBox = BoxOf("紙の ×", close, view.Root, failures);
        var deadlineBox = BoxOf("期限の札", deadline, view.Root, failures);

        var desk = typeof(HqProposalView).GetField("_deskCirculation", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(view);
        var host = (VisualElement)desk.GetType().GetMethod("HelpHost", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(desk, null);
        President.ShowTerm(host, "確認印");
        var card = host.Q<VisualElement>(className: "slip");
        if (card == null) return Fail("「？」の窓が出ていない");
        var windowBox = BoxOf("「？」の窓", card, view.Root, failures);
        var windowClose = new Rect(windowBox.xMax - 12f - 28f, windowBox.yMin + 12f, 28f, 28f);

        var screen = new Rect(0f, 0f, 960f, 540f);
        if (!Inside(screen, closeBox)) failures.Add("紙の × が画面の外（" + closeBox + "）");
        if (!Inside(screen, windowBox)) failures.Add("「？」の窓が画面の外（" + windowBox + "）");
        if (!Inside(windowBox, windowClose) || !Inside(screen, windowClose)) failures.Add("「？」の窓の × が窓か画面の外（" + windowClose + "）");
        if (Overlaps(closeBox, deadlineBox)) failures.Add("紙の × と期限の札が重なる（× " + closeBox + "・札 " + deadlineBox + "）");
        if (Overlaps(closeBox, windowClose)) failures.Add("紙の × と「？」の窓の × が重なる");
        if (Overlaps(deadlineBox, windowClose)) failures.Add("期限の札と「？」の窓の × が重なる");
        // 全文の幕には × を置かない（紙の × が幕を先に閉じる）。置くと紙の × と同じ場所に重なる
        OpenDeskDetail(view);
        var fold = view.Root.Q<VisualElement>(className: "circ__detail");
        if (fold == null) failures.Add("全文の幕が出ていない");
        else if (fold.Query<Button>(className: "paper-close").ToList().Count != 0) failures.Add("全文の幕に × がある（紙の × と重なる）");

        CirculationBridge.Reset();
        GameRun.ResetAll();
        if (failures.Count > 0) return Fail(string.Join("；", failures));
        _note = "紙の × " + closeBox + "・期限の札 " + deadlineBox + "・「？」の窓 " + windowBox + "（× " + windowClose + "）が画面 960×540 の内にあり、互いに重ならない";
        return true;
    }

    // 要素の矩形（層の座標・画面の左上が原点）。要素と上の親の inline の位置を足す。大きさが inline で無い（0 以下）ときは失敗に書く
    private static Rect BoxOf(string name, VisualElement element, VisualElement root, List<string> failures)
    {
        var x = 0f;
        var y = 0f;
        for (var e = element; e != null && e != root; e = e.parent)
        {
            x += e.style.left.value.value;
            y += e.style.top.value.value;
        }
        var width = element.style.width.value.value;
        var height = element.style.height.value.value;
        if (width <= 0f || height <= 0f) failures.Add(name + "の大きさが inline でない（" + width + "×" + height + "）");
        return new Rect(x, y, width, height);
    }

    private static bool Inside(Rect outer, Rect inner)
    {
        return inner.xMin >= outer.xMin && inner.xMax <= outer.xMax && inner.yMin >= outer.yMin && inner.yMax <= outer.yMax;
    }

    private static bool Overlaps(Rect a, Rect b)
    {
        return a.xMin < b.xMax && b.xMin < a.xMax && a.yMin < b.yMax && b.yMin < a.yMax;
    }

    // (z68) 専決の後に取締役会事項で止まった・否決された・実行されなかった稟議の回覧は「実行済」と書かず、状態と印を Core の決裁の記録から出す
    private static bool CheckBoardCirculationWords()
    {
        if (SeedCirculations(1) == 0) return Fail("割合 100% の専決で未閲の回覧ができない");
        var document = CirculationBridge.Documents.First(CirculationBridge.InTray);
        var g = GameRun.World.Governance;
        var ds = g.DecisionStates.FindIndex(x => x.ProposalId == document.ProposalId && x.Version == document.Version);
        var proposal = g.Proposals.Find(x => x.Id == document.ProposalId && x.Version == document.Version);
        if (ds < 0 || proposal == null) return Fail("回覧の稟議に決裁の記録が無い");
        var approved = (Kind: g.DecisionStates[ds].Kind, Status: proposal.Status);
        var cases = new[]
        {
            (Kind: approved.Kind, Proposal: approved.Status, Reason: 0, Text: "専決済み・実行済み", Stamp: "実行済み"), // 印の字は af593172 で「実行済み」に
            (Kind: ProposalDecisionKind.WaitingBoard, Proposal: approved.Status, Reason: 0, Text: "専決済み・取締役会待ち", Stamp: "決議待"),
            (Kind: ProposalDecisionKind.Returned, Proposal: ProposalStatus.Returned, Reason: GovernanceFlow.ReasonBoardRejected, Text: "専決済み・取締役会で否決", Stamp: "否決"),
            (Kind: approved.Kind, Proposal: ProposalStatus.Returned, Reason: GovernanceFlow.ReasonBudgetExceeded, Text: "専決済み・実行されず", Stamp: "未実行"),
            (Kind: approved.Kind, Proposal: ProposalStatus.Returned, Reason: GovernanceFlow.ReasonWithdrawn, Text: "専決済み・取り下げ", Stamp: "取り下げ"),
        };
        var ok = true;
        var failure = string.Empty;
        foreach (var c in cases)
        {
            var state = g.DecisionStates[ds];
            state.Kind = c.Kind;
            g.DecisionStates[ds] = state;
            proposal.Status = c.Proposal;
            proposal.ReturnReasonCardId = c.Reason;
            var view = new HqProposalView(() => { });
            HqMethod("ShowDesk").Invoke(view, null);
            HqMethod("OpenCirculationPaper").Invoke(view, new object[] { Array.IndexOf(CirculationBridge.Documents, document) });
            var paper = ShownTexts(view.Root);
            OpenDeskDetail(view);
            var detail = ShownTexts(view.Root);
            if (!paper.Contains(c.Stamp)) { ok = false; failure = "紙の印が「" + c.Stamp + "」でない（" + c.Text + "）"; break; }
            if (!detail.Contains(c.Text) || !detail.Contains(c.Stamp)) { ok = false; failure = "全文の幕に「" + c.Text + "」と印「" + c.Stamp + "」が出ない"; break; }
            if (c.Stamp != "実行済み" && paper.Concat(detail).Any(text => text.Contains("実行済"))) { ok = false; failure = c.Text + "の回覧に「実行済」が出る"; break; }
        }

        CirculationBridge.Reset();
        GameRun.ResetAll();
        if (!ok) return Fail(failure);
        _note = "決裁の記録が承認なら「専決済・実行済」、取締役会待ちなら「専決済・取締役会待ち」と印「決議待」、取締役会の否決なら「専決済・取締役会で否決」と印「否決」、実行されなかった承認なら「専決済・実行されず」と印「未実行」、部署の取り下げなら「専決済・取り下げ」と印「取り下げ」で、どれも「実行済」を出さない";
        return true;
    }

    // (z24) 全文の幕（折り目）。開くと右の欄の札は出ず、幕の中の「押す」が紙の内で押せる（押印の途中の印 _stamping が立つ）。押印の後は幕の既読の印と「現在：閲覧済」が映り、閉じると右の欄と紙の押すが読了の状態に戻る。押印と幕のアニメは batch で終わらないので、途中の印（_stamping）と終わった後の処理（RecordRead・CloseOverlay）を直接呼んで見る
    private static bool CheckFoldStamp()
    {
        if (SeedCirculations(2) == 0) return Fail("割合 100% の専決で未閲の回覧が 2 件以上できない");
        var document = CirculationBridge.Documents.First(CirculationBridge.InTray);
        var view = new HqProposalView(() => { });
        HqMethod("ShowDesk").Invoke(view, null);
        HqMethod("OpenCirculationPaper").Invoke(view, new object[] { Array.IndexOf(CirculationBridge.Documents, document) });
        var actions = view.Root.Q<VisualElement>(className: "circ__actions");
        var frame = view.Root.Q<VisualElement>(className: "circ");
        if (actions == null || frame == null) return Fail("紙か右の欄（circ__actions）が机に無い");
        var failures = new List<string>();
        var frameBox = BoxOf("紙", frame, view.Root, failures);

        OpenDeskDetail(view);
        var detail = view.Root.Q<VisualElement>(className: "circ__detail");
        if (detail == null) return Fail("全文の幕が出ていない");
        if (actions.style.display.value != DisplayStyle.None) failures.Add("幕を開いた間に右の欄（札・意見）が出ている");
        var foldStamp = view.Root.Q<Button>(name: "circulationFoldStampButton");
        if (foldStamp == null || foldStamp.style.display.value == DisplayStyle.None) failures.Add("幕を開いた間に幕の「押す」が出ていない");
        else
        {
            var stampBox = BoxOf("幕の「押す」", foldStamp, view.Root, failures);
            if (!Inside(frameBox, stampBox)) failures.Add("幕の「押す」が紙の外（" + stampBox + "・紙 " + frameBox + "）");
        }

        var desk = typeof(HqProposalView).GetField("_deskCirculation", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(view);
        foreach (var name in new[] { "hq__circ-paper-prev", "hq__circ-paper-next", "hq__circ-paper-count" })
            foreach (var element in view.Root.Query<VisualElement>(className: name).ToList())
                if (element.style.display.value != DisplayStyle.None) failures.Add("幕を開いた間に頁送り（" + name + "）が出ている（幕の中の押す・確認印の字と重なる）");
        var deskType = desk.GetType();
        var stampingField = deskType.GetField("_stamping", BindingFlags.NonPublic | BindingFlags.Instance);
        deskType.GetMethod("MarkRead", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(desk, null);
        if (!(bool)(MotionFlag)stampingField.GetValue(desk)) failures.Add("幕の中の「押す」が押せない（押印が始まらない）");
        stampingField.SetValue(desk, (MotionFlag)false);

        deskType.GetMethod("RecordRead", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(desk, new object[] { document });
        if (!document.IsRead) failures.Add("押印の後に閲が Core に記録されない");
        var foldRead = view.Root.Q<VisualElement>(name: "circulationFoldReadStamp");
        if (foldRead == null || !foldRead.ClassListContains("circ__read-stamp--visible")) failures.Add("押印の後に幕の中の既読の印が出ない");
        if (foldStamp != null && foldStamp.style.display.value != DisplayStyle.None) failures.Add("押印の後も幕の「押す」が出ている");
        var circulatedPeriod = GameRun.PeriodOfTick(document.CirculatedTick);
        if (!ReceivedPeriodIs(detail, circulatedPeriod)) failures.Add("全文の幕の実行の印の期の字が回覧の期（" + GameRun.LabelOf(circulatedPeriod) + "）でない");
        var foldReceived = detail.Q<VisualElement>(className: "circ__d-received");
        if (foldReceived == null) failures.Add("全文の幕の実行の印が無い");
        else CheckReceivedFits(foldReceived, failures);
        var state = detail.Q<Label>(className: "circ__d-state");
        if (state == null || !state.text.Contains("既読")) failures.Add("押印の後に幕の「現在」が閲覧済にならない（" + (state == null ? "無" : state.text) + "）");

        deskType.GetField("_overlayBusy", BindingFlags.NonPublic | BindingFlags.Instance).SetValue(desk, (MotionFlag)false);
        deskType.GetMethod("CloseOverlay", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(desk, null);
        if (actions.style.display.value == DisplayStyle.None) failures.Add("幕を閉じても右の欄が出ない");
        if (view.Root.Q<VisualElement>(className: "circ__detail") != null) failures.Add("幕を閉じても全文の幕が残る");
        foreach (var name in new[] { "hq__circ-paper-prev", "hq__circ-paper-next", "hq__circ-paper-count" })
            foreach (var element in view.Root.Query<VisualElement>(className: name).ToList())
                if (element.style.display.value == DisplayStyle.None) failures.Add("幕を閉じても頁送り（" + name + "）が出ない");
        var paperStamp = view.Root.Q<Button>(name: "circulationStampButton");
        if (paperStamp == null || paperStamp.style.display.value != DisplayStyle.None) failures.Add("読了の後の紙の「押す」が消えていない");

        CirculationBridge.Reset();
        GameRun.ResetAll();
        if (failures.Count > 0) return Fail(string.Join("；", failures));
        _note = "幕を開くと右の欄が出ず、幕の「押す」（紙の内）が押せて押印が始まり、押印の後は閲が Core に入り、幕の既読の印と「現在：閲覧済」、閉じると右の欄と紙の押すが読了の状態に戻る";
        return true;
    }

    // 実行の印の字が箱に収まり、箱が枠の内側に収まる。行の高さは字の大きさの CirculationView.ReceivedLineFactor 倍（画像で測った値）。字と箱の大きさは inline の値を読む（無ければ失敗）
    private static void CheckReceivedFits(VisualElement stamp, List<string> failures)
    {
        var inner = stamp.style.height.value.value - 2f * CirculationView.ReceivedBorderWidth;
        foreach (var child in stamp.Children())
        {
            var label = child as Label;
            if (label == null) continue;
            var height = label.style.height.value.value;
            var size = label.style.fontSize.value.value;
            var top = label.style.top.value.value;
            var text = label.text.Replace("\n", "／");
            if (height <= 0f || size <= 0f)
            {
                failures.Add("実行の印の字「" + text + "」の大きさが inline でない");
                continue;
            }
            var lines = label.text.Split('\n').Length;
            var needed = lines * size * CirculationView.ReceivedLineFactor;
            if (needed > height) failures.Add("実行の印の字「" + text + "」が箱に収まらない（" + lines + " 行・字 " + size + "・必要 " + Math.Round(needed, 1) + "・箱 " + height + "）");
            if (top + height > inner) failures.Add("実行の印の字「" + text + "」の箱が枠の内側（" + inner + "）を出る（下端 " + (top + height) + "）");
        }
    }

    // 実行の印の期の字（年と四半期の 2 行）が、その期の GameRun.LabelOf と一致する（空白を改行にした字）
    private static bool ReceivedPeriodIs(VisualElement root, int period)
    {
        var label = root.Q<Label>(className: "circ__received-period");
        return label != null && label.text == GameRun.LabelOf(period).Replace(" ", "\n");
    }
}
