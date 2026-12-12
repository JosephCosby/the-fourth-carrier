using System.Collections.Generic;
using Carrier.Core.Governance;
using Carrier.Core.Model;

// 承認のルール（専決の割合）の改定の段。施行中・可決済みの値は Core（GameRun.ReadWorld の GovernanceState）だけが持ち、ここは編集中の案と提出の段だけを持つ。
// 根拠: ringi-spec §7.2（規程の改定は取締役会で決議・次の期から施行）・設計 WP6 §7（編集中 → 提出済み → 可決（発効待ち）→ 次期開始）
public static class RulesSession
{
    private enum Stage { Editing, Submitted, Approved }

    private static Stage _stage = Stage.Editing;
    private static readonly List<string> HistoryRows = new List<string>();

    private static GovernanceState Governance => GameRun.ReadWorld?.Governance;

    // 施行中の割合。世界が無い間（タイトル・検査の単体）は新規ゲームの規程
    public static LimitValues Current => Governance == null ? LimitValues.Initial() : LimitValues.Of(Governance);

    // 可決済み・次期開始を待つ改定（Core の Pending*Pct）
    public static LimitValues? PendingEffective => Governance == null ? null : LimitValues.PendingOf(Governance);

    public static int RuleVersion => Governance?.RuleVersion ?? 1;

    // 編集中の案（現行とは別の値）。null は「現行のまま」
    private static LimitValues? _draft;
    public static LimitValues Draft => _draft ?? Current;

    // 提出時に固定した案（取締役会の議題 02 の内容）。提出していなければ空
    public static LimitValues? Submitted { get; private set; }

    public static IReadOnlyList<string> History => HistoryRows.ToArray();

    public static bool TrySetDraft(LimitValues next, out string reason)
    {
        reason = StageRefusal();
        if (reason != null) return false;
        if (!LimitValues.TryValidate(next.ChiefPct, next.DirectorPct, next.ExecutivePct, out reason)) return false;
        _draft = next;
        return true;
    }

    private static string StageRefusal()
    {
        switch (_stage)
        {
            case Stage.Submitted: return L.T("取締役会へ提出済みです。");
            case Stage.Approved: return L.T("可決済みです。翌四半期の開始を待ってください。");
            default: return null;
        }
    }

    public static bool Submit(out string reason)
    {
        reason = StageRefusal();
        if (reason == null && Draft.Equals(Current)) reason = L.T("変更がありません");
        if (reason != null) return false;
        Submitted = Draft;
        _stage = Stage.Submitted;
        HistoryRows.Add(L.T("提出"));
        return true;
    }

    // 可決: 提出した案を Core に発効待ちとして置く（次の期の初めに GameRun.Advance が効かせる）
    public static bool Approve()
    {
        if (_stage != Stage.Submitted || Governance == null) return false;
        var v = Submitted.Value;
        ProposalDelegation.SetPending(Governance, v.ChiefPct, v.DirectorPct, v.ExecutivePct);
        _stage = Stage.Approved;
        HistoryRows.Add(L.F("可決（第{0}版・翌四半期から発効）", (RuleVersion + 1)));
        return true;
    }

    // 否決: 案は編集中に戻す（案の値は残し、直して次の取締役会に出せる）
    public static bool Reject()
    {
        if (_stage != Stage.Submitted) return false;
        Submitted = null;
        _stage = Stage.Editing;
        HistoryRows.Add(L.T("否決"));
        return true;
    }

    // 規程の改定の採決（Core の取締役の信任で決まる）。世界が無ければ null
    public static BoardVoteResult? Tally() => GameRun.ReadWorld == null ? (BoardVoteResult?)null : BoardVote.TallyRuleRevision(GameRun.ReadWorld);

    // 次の期に入った後（GameRun.Advance が Core の改定を効かせた後）に呼ぶ。可決済みの段だけを編集に戻す
    public static bool StartNextQuarter()
    {
        if (_stage != Stage.Approved) return false;
        Submitted = null;
        _draft = null;
        _stage = Stage.Editing;
        HistoryRows.Add(L.F("翌四半期開始（第{0}版が発効）", RuleVersion));
        return true;
    }

    // 続きから（AutoSave）が戻す改定の履歴
    public static void RestoreHistory(IEnumerable<string> rows)
    {
        HistoryRows.Clear();
        HistoryRows.AddRange(rows);
    }

    // 続きから（AutoSave）が保存する編集の段・編集中の案・提出した案。提出を持ち越した期（DeferRevisionRules）の始めに消えないよう戻す。
    // 並び: 段・案の有無・案の 3 割合・提出の有無・提出の 3 割合
    public static int[] SaveStage()
    {
        var draft = _draft;
        var submitted = Submitted;
        return new[]
        {
            (int)_stage,
            draft.HasValue ? 1 : 0, draft?.ChiefPct ?? 0, draft?.DirectorPct ?? 0, draft?.ExecutivePct ?? 0,
            submitted.HasValue ? 1 : 0, submitted?.ChiefPct ?? 0, submitted?.DirectorPct ?? 0, submitted?.ExecutivePct ?? 0,
        };
    }

    public static void LoadStage(int[] v)
    {
        if (v.Length != 9 || v[0] < 0 || v[0] > (int)Stage.Approved) throw new System.IO.InvalidDataException("規程の段が読めない");
        _draft = ReadValues(v, 1);
        Submitted = ReadValues(v, 5);
        _stage = (Stage)v[0];
    }

    private static LimitValues? ReadValues(int[] v, int at)
    {
        if (v[at] == 0) return null;
        if (!LimitValues.TryCreate(v[at + 1], v[at + 2], v[at + 3], out var values, out var reason)) throw new System.IO.InvalidDataException("規程の割合が読めない: " + reason);
        return values;
    }

    public static void ResetForNewGame()
    {
        _draft = null;
        Submitted = null;
        _stage = Stage.Editing;
        HistoryRows.Clear();
    }

    // 設備投資だけの稟議の専決の限度額（ドル・今の世界の U で換算）。世界が無ければ null
    public static long? CapexLimitDollars(OfficerRank rank, int pct)
    {
        var world = GameRun.ReadWorld;
        if (world == null) return null;
        return ProposalDelegation.CapexLimit(world, rank, pct).Raw / Money.CuPerDollar;
    }
}
