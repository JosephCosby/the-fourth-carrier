using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using UnityEngine;
using UnityEngine.UIElements;

// 取締役会の左の棚を、02・03 の有無と取締役会待ち 1〜6 件の 24 通りで組み、札が 01・02・03・待ち（1 件ずつ・番号の順）・閲覧資料・年度計画の順に重ならず並び、
// 列のスクロール（board__shelf-scroll）が帯（Board.uss の .board__footer の上端）の上に収まり、中身の高さが最後の札まであり、最後の待ちの札を押すと紙に採決する・持ち越しが出ることを見る（20261202-248a6593）。
// batch は layout を解かないので、札の上端・高さは板の inline の値（スクロールの中身から）を読み、スクロールの位置は Board.uss の値を読む。
// 回し方: Unity -batchmode -projectPath <unity/CarrierMock> -executeMethod BoardShelfCheck.Run -quit -logFile <log>
// 出力: <作業コピー>/scratch/dec097/tutorial-test/board-shelf-check.txt（最後の行に「合計 N 件中 M 件 OK」）
// 根拠: 発注書 scratch/dec097/tutorial-test/order-board-fix.md の項目 1（議決ボタンが帯の下に入り押せない）
public static class BoardShelfCheck
{
    // GameRunCheck の SeedA と同じ値（期 1 の既定の板）
    private const long SeedA = 950301L;
    private const string WaitingCardName = "取締役会待ち";
    private const string OutputDir = "scratch/dec097/tutorial-test";
    private const string OutputName = "board-shelf-check.txt";
    private static readonly string[] DecisionTexts = { BoardView.WaitingVoteText, BoardView.WaitingDeferText };

    public static void Run()
    {
        var uss = File.ReadAllText(Path.Combine(Application.dataPath, "UI", "Board", "Resources", "Board", "Board.uss"));
        var shelfRule = Block(uss, ".board__shelf");
        var footerRule = Block(uss, ".board__footer");
        var cardRule = Block(uss, ".board__agenda-item");
        var buttonRule = Block(uss, ".board__rule-action");
        if (shelfRule == null || footerRule == null || cardRule == null || buttonRule == null)
            throw new InvalidOperationException("Board.uss に棚・帯・札・ボタンの規則が無い");
        var shelfTop = Px(shelfRule, "top");
        var bandTop = Px(footerRule, "top");

        var lines = new List<string>();
        var passed = 0;
        var total = 0;
        foreach (var revision in new[] { true, false })
            foreach (var dismissal in new[] { false, true })
                for (var waiting = 1; waiting <= 6; waiting++)
                {
                    total++;
                    var label = "02 " + (revision ? "あり" : "なし") + "・03 " + (dismissal ? "あり" : "なし") + "・取締役会待ち " + waiting + " 件";
                    List<string> failures;
                    string detail;
                    try
                    {
                        failures = Check(shelfTop, bandTop, cardRule, buttonRule, revision, dismissal, waiting, out detail);
                    }
                    catch (Exception error)
                    {
                        failures = new List<string> { "例外: " + error.Message };
                        detail = string.Empty;
                    }

                    if (failures.Count == 0)
                    {
                        passed++;
                        lines.Add(label + ": OK（" + detail + "）");
                    }
                    else lines.Add(label + ": NG " + string.Join("・", failures) + "（" + detail + "）");
                }

        RulesSession.ResetForNewGame();
        GameRun.ResetAll();
        lines.Add("合計 " + total + " 件中 " + passed + " 件 OK");
        var dir = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", "..", OutputDir));
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, OutputName);
        File.WriteAllText(path, string.Join("\n", lines) + "\n", new UTF8Encoding(false));
        Debug.Log("BoardShelfCheck: 合計 " + total + " 件中 " + passed + " 件 OK（" + path + "）");
    }

    private static List<string> Check(float shelfTop, float bandTop, Dictionary<string, float> cardRule, Dictionary<string, float> buttonRule,
        bool revision, bool dismissal, int waiting, out string detail)
    {
        var failures = new List<string>();
        var parts = new List<string>();
        detail = string.Empty;
        var error = Build(revision, dismissal, waiting, out var board);
        if (error != null)
        {
            failures.Add(error);
            return failures;
        }

        var shelf = board.Root.Q<VisualElement>(className: "board__shelf");
        if (shelf == null)
        {
            failures.Add("棚の箱（board__shelf）が板に無い");
            return failures;
        }

        var scroll = shelf.Q<ScrollView>(className: "board__shelf-scroll");
        if (scroll == null)
        {
            failures.Add("棚にスクロール（board__shelf-scroll）が無い");
            return failures;
        }
        var scrollRule = Block(File.ReadAllText(UssPath()), ".board__shelf-scroll");
        var scrollBottom = shelfTop + Px(scrollRule, "top") + Px(scrollRule, "height");
        if (scrollBottom > bandTop) failures.Add("列のスクロールの下端 " + scrollBottom + " が帯（上 " + bandTop + "）の下に入る");

        var cards = new List<(string Name, VisualElement Element)>();
        foreach (var child in scroll.contentContainer.Children())
        {
            var name = CardName(child);
            if (name != null) cards.Add((name, child));
        }

        var names = cards.Select(card => card.Name).ToList();
        var expected = new List<string> { "01" };
        if (revision) expected.Add("02");
        if (dismissal) expected.Add("03");
        for (var i = 0; i < waiting; i++) expected.Add(WaitingCardName);
        expected.Add("閲覧資料");
        expected.Add("年度計画");
        if (!names.SequenceEqual(expected))
            failures.Add("札の並びが " + string.Join(" → ", names) + "（想定 " + string.Join(" → ", expected) + "）");

        var contentHeight = scroll.contentContainer.style.height.value.value;
        for (var i = 0; i < cards.Count; i++)
        {
            var element = cards[i].Element;
            var top = element.style.top.value.value;
            var height = element.style.height.value.value;
            if (height <= 0f) failures.Add(cards[i].Name + " の高さが板に無い");
            if (top + height > contentHeight) failures.Add(cards[i].Name + " の下端 " + (top + height) + " がスクロールの中身の高さ " + contentHeight + " を越える（下へ送っても見えない）");
            if (i > 0)
            {
                var above = cards[i - 1].Element;
                if (top < above.style.top.value.value + above.style.height.value.value) failures.Add(cards[i].Name + " が " + cards[i - 1].Name + " と重なる");
            }
        }

        // 待ちの札の題は議題の番号の順（01・02・03 の後ろから 2 桁）
        var number = 1 + (revision ? 1 : 0) + (dismissal ? 1 : 0);
        foreach (var waitingCard in cards.Where(card => card.Name == WaitingCardName))
        {
            number++;
            var title = waitingCard.Element.Q<Label>(className: "board__agenda-title")?.text ?? string.Empty;
            if (!title.StartsWith(number.ToString("00", CultureInfo.InvariantCulture) + " ", StringComparison.Ordinal)) failures.Add("待ちの札の題「" + title + "」が議題 " + number.ToString("00", CultureInfo.InvariantCulture) + " でない");
            if (!(waitingCard.Element is Button)) failures.Add("待ちの札「" + title + "」が押せる札でない");
        }

        if (waiting > 0)
        {
            var lastId = 900 + waiting - 1;
            typeof(BoardView).GetMethod("SelectWaiting", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(board, new object[] { lastId });
            var docButtons = board.Root.Query<Button>(className: "board__doc-materials").ToList();
            foreach (var text in DecisionTexts)
                if (!docButtons.Exists(item => item.text == text)) failures.Add("最後の待ちの札を押しても紙に「" + text + "」が出ない");
        }

        parts.Add("中身の高さ " + contentHeight + "・スクロールの下端 " + scrollBottom);
        parts.Add("帯の上端 " + bandTop);
        detail = string.Join("・", parts);
        return failures;
    }

    // 02・03 の有無と取締役会待ちの件数で板を組む（GameRunCheck の ShelfCombination と同じ組み方）
    private static string Build(bool revision, bool dismissal, int waiting, out BoardView board)
    {
        board = null;
        RulesSession.ResetForNewGame();
        GameRun.ResetAll();
        GameRun.StartNew(SeedA);
        if (!RulesSession.TrySetDraft(revision ? RulesSessionCheck.Revised() : RulesSession.Current, out var reason)) return "02 を" + (revision ? "出せない" : "消せない") + "（" + reason + "）";
        if (dismissal)
        {
            if (!HqProposalView.TryClosePeriod()) return "期 1 を閉じられない（議案の板の前提）";
            if (!CoreLoop.ForceDismissalMotion(GameRun.PendingWorld)) return "議案を出せない（ForceDismissalMotion が偽）";
        }

        var hasRevision = Array.Exists(BoardView.RequiredAgendaTitles(), title => title.StartsWith("02", StringComparison.Ordinal));
        if (hasRevision != revision) return "02 の有無が組みたい形と違う（板の 02 は " + (hasRevision ? "あり" : "なし") + "）";
        board = new BoardView(() => { });
        new VisualElement().Add(board.Root);
        var rows = (List<ProposalBridge.BoardWaitingItem>)typeof(BoardView).GetField("_waiting", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(board);
        rows.Clear();
        for (var i = 0; i < waiting; i++) rows.Add(new ProposalBridge.BoardWaitingItem { Id = 900 + i, Title = "稟議 " + (i + 1), Detail = WaitingCardName });
        typeof(BoardView).GetMethod("RefreshAll", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(board, null);
        return null;
    }

    private static string CardName(VisualElement child)
    {
        if (child.ClassListContains("board__agenda-item--report")) return "01";
        if (child.ClassListContains("board__agenda-item--revision")) return "02";
        if (child.ClassListContains("board__agenda-item--dismissal")) return "03";
        if (child.ClassListContains("board__agenda-item--plan")) return "年度計画";
        if (child.ClassListContains("board__agenda-item")) return WaitingCardName;
        if (child is Label label && label.text == "閲覧資料") return "閲覧資料";
        return null;
    }

    private static string UssPath() => Path.Combine(Application.dataPath, "UI", "Board", "Resources", "Board", "Board.uss");

    // Board.uss の 1 つの規則の px の値（position などの字は読まない）。規則が無いときは null
    private static Dictionary<string, float> Block(string uss, string selector)
    {
        var match = Regex.Match(uss, @"(?m)^" + Regex.Escape(selector) + @"\s*\{([^}]*)\}");
        if (!match.Success) return null;
        var values = new Dictionary<string, float>();
        foreach (Match item in Regex.Matches(match.Groups[1].Value, @"([a-z-]+)\s*:\s*(-?[0-9.]+)px"))
            values[item.Groups[1].Value] = float.Parse(item.Groups[2].Value, NumberStyles.Float, CultureInfo.InvariantCulture);
        return values;
    }

    private static float Px(Dictionary<string, float> values, string key) => values != null && values.TryGetValue(key, out var value) ? value : 0f;
}
