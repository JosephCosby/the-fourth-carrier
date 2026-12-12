using System.Collections.Generic;
using Carrier.Core.Model;

// 専決の割合から作る表示の文（副作用なし）。限度額は今の世界の U で換算したドル（次の期は売上で変わる）。
// 根拠: PL 裁定 astra-rules-ui-answer.md（議題 02 の 1 行の形・今期U換算・0% は「専決なし」）
public static class RulesPresentation
{
    public static readonly OfficerRank[] Ranks = { OfficerRank.SectionChief, OfficerRank.Director, OfficerRank.ExecutiveOfficer };

    // 限度額を換算した U の期。期中は今の期の世界（前期の売上）、期を閉じた後（取締役会）は次の期の世界（閉じた期の売上）で、改定が効く期の額になる（GameRun.ReadWorld）
    public static string UnitWord => GameRun.Phase == GameRun.PhaseKind.Closed || GameRun.Phase == GameRun.PhaseKind.Ended ? L.T("翌四半期の売上で換算") : L.T("今四半期の売上で換算");

    public static string RankName(OfficerRank rank) =>
        rank == OfficerRank.SectionChief ? L.T("課長") : rank == OfficerRank.Director ? L.T("部長") : L.T("執行役員");

    // 設備単独の限度額の字。0% は「専決なし」、世界が無ければ空
    public static string CapexLimitText(OfficerRank rank, int pct)
    {
        if (pct == 0) return L.T("専決なし");
        var dollars = RulesSession.CapexLimitDollars(rank, pct);
        return dollars.HasValue ? DollarText(dollars.Value) : string.Empty;
    }

    public static string DollarText(long dollars)
    {
        if (dollars < 10_000) return L.T("1万ドル未満");
        return L.F("{0}ドル", Limits.Man((int)System.Math.Min(int.MaxValue, dollars / 10_000)));
    }

    // 社長の説明の行（割合が変わった役職だけ）
    public static string[] BuildRemarkRows(LimitValues current, LimitValues submitted)
    {
        var rows = new List<string>();
        foreach (var rank in Ranks)
        {
            int from = current.PctOf(rank), to = submitted.PctOf(rank);
            if (from != to) rows.Add(L.F("{0}の割合を{1}%から{2}%に改めます。", RankName(rank), from, to));
        }
        return rows.ToArray();
    }

    // 議題 02 の行（割合が変わった役職だけ・課長・部長・執行役員の順）
    public static string[] BuildBoardAgenda(LimitValues current, LimitValues submitted)
    {
        var rows = new List<string>();
        foreach (var rank in Ranks)
        {
            int from = current.PctOf(rank), to = submitted.PctOf(rank);
            if (from == to) continue;
            var limit = to == 0 ? L.T("専決なし") : L.F("設備単独 {0}まで", CapexLimitText(rank, to));
            rows.Add(L.F("専決改定：{0} {1}% → {2}%（{3}）・翌四半期から施行", RankName(rank), from, to, limit));
        }
        return rows.ToArray();
    }
}
