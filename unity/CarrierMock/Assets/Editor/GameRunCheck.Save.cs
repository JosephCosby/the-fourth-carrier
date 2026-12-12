using System;
using System.Linq;
using System.Text;
using Carrier.Persistence;
using UnityEngine;

public static partial class GameRunCheck
{
    // (z74) 続きから（AutoSave・20261203-9cb4361b）: 2 期進めた期 3 の始めの保存から、切らずに同じ決裁で 2 期進めた対局と、
    // 通しの状態を消して保存を読み直し同じ決裁で 2 期進めた対局とで、Core の保存のバイト列と通しの記録（数字・可決・決算・結果）が一致する。
    // 終わった対局（解職）では保存が消える。端末の保存は検査の後に元へ戻す
    private static bool CheckAutoSaveRoundTrip()
    {
        var before = PlayerPrefs.HasKey(AutoSave.Key) ? PlayerPrefs.GetString(AutoSave.Key) : null;
        var seenBefore = ChairWarning.FirstPeriodSeen;
        var enabledBefore = AutoSave.Enabled;
        AutoSave.Enabled = true;
        try
        {
            GameRun.ResetAll();
            GameRun.StartNew(GameRun.Start.Unityroom(3));
            for (var i = 0; i < 2; i++)
                if (!PlayPeriod() || !CloseAndAdvance()) return false;
            if (GameRun.PeriodNumber != 3) return Fail("2 期進めた後の期が " + GameRun.PeriodNumber);
            if (!AutoSave.Exists) return Fail("期 3 の始めに保存が無い");
            var saved = PlayerPrefs.GetString(AutoSave.Key);
            var straight = PlayTwoAndPrint();
            if (straight == null) return false;
            var savedLater = PlayerPrefs.GetString(AutoSave.Key).Length;

            GameRun.ResetAll();
            PlayerPrefs.SetString(AutoSave.Key, saved);
            if (!AutoSave.TryLoad()) return Fail("期 3 の始めの保存を読めない");
            if (GameRun.PeriodNumber != 3 || GameRun.Phase != GameRun.PhaseKind.Open) return Fail("読み直した期が " + GameRun.PeriodNumber + "・状態 " + GameRun.Phase);
            if (GameRun.Tray.Count == 0) return Fail("読み直した期 3 の未決箱が空");
            var resumed = PlayTwoAndPrint();
            if (resumed == null) return false;
            if (resumed != straight) return Fail("読み直して進めた対局が、切らずに進めた対局と違う（" + FirstDiff(straight, resumed) + "）");

            // 提出を持ち越した規程の改定の案と、「最初の予告を見た」の印も戻る（読み込みの ResetAll が印を消すので、戻していないと偽になる）
            var current = RulesSession.Current;
            var pct = current.ChiefPct >= LimitValues.MaxPct ? current.ChiefPct - LimitValues.StepPct : current.ChiefPct + LimitValues.StepPct;
            if (!LimitValues.TryCreate(pct, current.DirectorPct, current.ExecutivePct, out var proposed, out var why)) return Fail("規程の案を作れない: " + why);
            if (!RulesSession.TrySetDraft(proposed, out why) || !RulesSession.Submit(out why)) return Fail("規程の案を提出できない: " + why);
            ChairWarning.MarkFirstPeriodSeen();
            AutoSave.Write();
            GameRun.ResetAll();
            if (ChairWarning.FirstPeriodSeen || RulesSession.Submitted.HasValue) return Fail("ResetAll が印と提出を戻していない（検査の前提）");
            if (!AutoSave.TryLoad()) return Fail("提出を持ち越した期の保存を読めない");
            if (!RulesSession.Submitted.HasValue || !RulesSession.Submitted.Value.Equals(proposed)) return Fail("読み直した後に、提出した規程の案が戻らない");
            if (!ChairWarning.FirstPeriodSeen) return Fail("読み直した後に、最初の予告を見た印が戻らない");
            if (RulesSession.Submit(out why) || RulesSession.History.Count == 0) return Fail("提出済みの段が戻らない（もう一度提出できた）");

            AutoSave.Clear();
            if (AutoSave.Exists) return Fail("Clear の後も保存が残る");
            PlayerPrefs.SetString(AutoSave.Key, "壊れた保存");
            if (AutoSave.Exists) return Fail("壊れた保存を有効と読んだ");
            if (PlayerPrefs.HasKey(AutoSave.Key)) return Fail("壊れた保存を捨てていない");
            // 末尾が書き換わった保存（途中で切れた・化けた）も、読む前のハッシュで捨てる（本番の WebGL は例外を拾えない）
            PlayerPrefs.SetString(AutoSave.Key, saved.Substring(0, saved.Length - 8) + (saved.EndsWith("AAAAAAAA") ? "BBBBBBBB" : "AAAAAAAA"));
            if (AutoSave.Exists || AutoSave.TryLoad()) return Fail("末尾の化けた保存を有効と読んだ");
            _note = "期 5 の始めの世界 " + Serializer.ToCanonicalBytes(GameRun.World).Length + " バイト・保存 期 3 " + saved.Length + " 字・期 5 " + savedLater + " 字";
            return true;
        }
        finally
        {
            AutoSave.Enabled = enabledBefore;
            GameRun.ResetAll();
            if (seenBefore) ChairWarning.MarkFirstPeriodSeen();
            if (before != null) PlayerPrefs.SetString(AutoSave.Key, before);
            else PlayerPrefs.DeleteKey(AutoSave.Key);
            PlayerPrefs.Save();
        }
    }

    // 2 期進めて、期 5 の始めの Core の保存のバイト列と、通しの記録を 1 本の文にする（進められなければ null）
    private static string PlayTwoAndPrint()
    {
        for (var i = 0; i < 2; i++)
            if (!PlayPeriod() || !CloseAndAdvance()) return null;
        var text = new StringBuilder();
        text.Append("world=").Append(Convert.ToBase64String(Serializer.ToCanonicalBytes(GameRun.World))).Append('\n');
        foreach (var f in GameRun.FigureHistory) text.Append("fig ").Append(f.Period).Append(' ').Append(f.SubscribersMan).Append(' ').Append(f.CashOku).Append(' ').Append(f.OperatingOku).Append('\n');
        foreach (var p in GameRun.ApprovedHistory) text.Append("ok ").Append(p.PeriodNumber).Append(' ').Append(p.Number).Append(' ').Append(p.Title).Append(' ').Append(p.ExecutedOku).Append('\n');
        foreach (var p in GameRun.ProposalResults) text.Append("res ").Append(p.Number).Append(' ').Append(p.Judgment).Append(' ').Append(p.Execution).Append('\n');
        foreach (var s in GameRun.StatementHistory) text.Append("st ").Append(s.PeriodNumber).Append(' ').Append(s.OpeningCash).Append(' ').Append(string.Join(",", s.Accounts ?? new long[0])).Append('\n');
        text.Append("tray ").Append(string.Join(",", GameRun.Tray.Select(t => t.Number + ":" + t.Id))).Append('\n');
        return text.ToString();
    }

    private static string FirstDiff(string a, string b)
    {
        var la = a.Split('\n');
        var lb = b.Split('\n');
        for (var i = 0; i < Math.Min(la.Length, lb.Length); i++)
            if (la[i] != lb[i]) return "行 " + i + ": " + Head(la[i]) + " ／ " + Head(lb[i]);
        return "行の数 " + la.Length + " ／ " + lb.Length;
    }

    private static string Head(string line) => line.Length > 80 ? line.Substring(0, 80) + "…" : line;
}
