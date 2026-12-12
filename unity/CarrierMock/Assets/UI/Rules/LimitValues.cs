using System;
using Carrier.Core.Governance;
using Carrier.Core.Model;

// 専決の割合の組（%・課長・部長・執行役員・不変）。Core の GovernanceState.Delegation*Pct と同じ値で、限度額＝ringi-spec §7.1 の表 × U × 割合（ProposalDelegation）。
// 根拠: PL 裁定 astra-rules-ui-answer.md（0〜100%・役職の順の制約なし・0% は専決なし）。刻みは unityroom 版で 5%（ringi-spec §7.2・ユーザーの答え 9 番）
public readonly struct LimitValues : IEquatable<LimitValues>
{
    public const int MinPct = 0;
    public const int MaxPct = 100;
    public const int StepPct = 5;

    public int ChiefPct { get; }
    public int DirectorPct { get; }
    public int ExecutivePct { get; }

    private LimitValues(int chief, int director, int executive)
    {
        ChiefPct = chief;
        DirectorPct = director;
        ExecutivePct = executive;
    }

    // 新規ゲームの規程（Core の初期値）
    public static LimitValues Initial() =>
        new LimitValues(ProposalDelegation.InitialChiefPct, ProposalDelegation.InitialDirectorPct, ProposalDelegation.InitialExecutivePct);

    public static LimitValues Of(GovernanceState g) => new LimitValues(g.DelegationChiefPct, g.DelegationDirectorPct, g.DelegationExecutivePct);

    // 可決済みで次の期を待つ改定（無ければ null）
    public static LimitValues? PendingOf(GovernanceState g) =>
        g.PendingChiefPct < 0 ? (LimitValues?)null : new LimitValues(g.PendingChiefPct, g.PendingDirectorPct, g.PendingExecutivePct);

    public static bool TryValidate(int chief, int director, int executive, out string reason)
    {
        reason = RangeReason(chief) ?? RangeReason(director) ?? RangeReason(executive);
        return reason == null;
    }

    public static bool TryCreate(int chief, int director, int executive, out LimitValues values, out string reason)
    {
        if (TryValidate(chief, director, executive, out reason))
        {
            values = new LimitValues(chief, director, executive);
            return true;
        }
        values = default;
        return false;
    }

    public int PctOf(OfficerRank rank) =>
        rank == OfficerRank.SectionChief ? ChiefPct : rank == OfficerRank.Director ? DirectorPct : ExecutivePct;

    public bool TryWith(OfficerRank rank, int pct, out LimitValues next, out string reason)
    {
        var ok = rank == OfficerRank.SectionChief ? TryCreate(pct, DirectorPct, ExecutivePct, out next, out reason)
            : rank == OfficerRank.Director ? TryCreate(ChiefPct, pct, ExecutivePct, out next, out reason)
            : TryCreate(ChiefPct, DirectorPct, pct, out next, out reason);
        if (!ok) next = this;
        return ok;
    }

    public bool Equals(LimitValues other) =>
        ChiefPct == other.ChiefPct && DirectorPct == other.DirectorPct && ExecutivePct == other.ExecutivePct;

    public override bool Equals(object obj) => obj is LimitValues other && Equals(other);

    public override int GetHashCode() => HashCode.Combine(ChiefPct, DirectorPct, ExecutivePct);

    private static string RangeReason(int pct)
    {
        if (pct < MinPct || pct > MaxPct) return L.F("割合は{0}〜{1}%です。", MinPct, MaxPct);
        if (pct % StepPct != 0) return L.F("割合は{0}%刻みにしてください。", StepPct);
        return null;
    }
}
