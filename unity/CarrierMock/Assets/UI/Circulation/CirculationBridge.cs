using System;
using System.Collections.Generic;
using System.Linq;
using Carrier.Core.Governance;
using Carrier.Core.Model;

// 社長に届く回覧（専決の承認・ringi-spec §5.2）を Core の世界から読み、閲と意見の札を Core に書く。社長宛ては「回覧の役員＝専決者」の行（ProposalDelegation が専決者の名で置く）。
// 読むのは GameRun.ReadWorld。閲と意見を書けるのは期中（Open）だけ: 期を閉じた後の次の期の世界は、期首の放置の数え（EvaluateIdle）と専決（Process）を済ませているので、その後に書いた閲と意見は効かない
public static class CirculationBridge
{
    // 意見の札の補正（§5.3: 次期・同種に最大 −5／＋5）
    public const int OpinionWeight = 5;
    public const string Favorable = "賛成";
    public const string Cautious = "慎重";
    public const string BoardWaiting = "取締役会待ち";
    public const string BoardRejected = "取締役会で否決";
    public const string NotExecuted = "実行されず";
    public const string Withdrawn = "取り下げ";

    public sealed class Document
    {
        public int ProposalId;
        public int Version;
        public int OfficerId;
        public ProposalKind Kind;
        public string ListTitle;
        public string Title;
        public string Department;
        public string Number;
        public string[] ContentLines;
        public string[] KeyPoints;
        public string Proposer;
        public string Approver;
        // 名簿の席の人でなければ null（顔を出さない）
        public string ProposerKey;
        public string ApproverKey;
        // 承認者を決めた額（§7.1 の判定額）
        public string AmountText;
        public long DueTick;
        public long CirculatedTick;

        private CirculationState Row => Find(this, out var row) ? row : default;

        public bool IsRead => Row.ViewedQuarter.Value != 0;

        // 未閲のまま期限の期の初めに綴じた（もう閲は押せない）
        public bool ClosedUnread => Row.UnreadClosedQuarter.Value != 0;

        // 専決の後に止まった・実行されなかった稟議の語（取締役会待ち・否決は ringi-spec §8「決議前実行不可」、ほかは RunQuarter の未実行と変更稟議の置き換え、部署の取り下げは「取り下げ」）。実行した・実行待ちは null（実行済）
        public string BoardWord
        {
            get
            {
                var g = GameRun.ReadWorld?.Governance;
                if (g == null) return null;
                var i = g.DecisionStates.FindIndex(x => x.ProposalId == ProposalId && x.Version == Version);
                if (i >= 0 && g.DecisionStates[i].Kind == ProposalDecisionKind.WaitingBoard) return BoardWaiting;
                var p = g.Proposals.Find(x => x.Id == ProposalId && x.Version == Version);
                if (p == null || p.Status != ProposalStatus.Returned) return null;
                if (p.ReturnReasonCardId == GovernanceFlow.ReasonBoardRejected) return BoardRejected;
                // 期の初めに実行できなくなった稟議を起案した部署が取り下げた（GovernanceFlow.ReasonWithdrawn）。実行しようとして止まった未実行とは言い分ける
                return p.ReturnReasonCardId == GovernanceFlow.ReasonWithdrawn ? Withdrawn : NotExecuted;
            }
        }

        public string Opinion
        {
            get
            {
                var g = GameRun.ReadWorld?.Governance;
                if (g == null) return null;
                var i = g.Opinions.FindIndex(x => x.ProposalId == ProposalId && x.OfficerId == OfficerId);
                if (i < 0) return null;
                return g.Opinions[i].Adjustment > 0 ? Favorable : Cautious;
            }
        }
    }

    private static Document[] _documents;
    private static WorldState _builtFrom;
    private static int _builtCount;

    // 新しい順。世界か回覧の数が変わったら作り直す（閲・意見は Document が世界から読むので作り直さない）
    public static Document[] Documents
    {
        get
        {
            var world = GameRun.ReadWorld;
            if (world == null) return Array.Empty<Document>();
            if (_documents == null || !ReferenceEquals(_builtFrom, world) || _builtCount != world.Governance.Circulations.Count)
            {
                _documents = Build(world);
                _builtFrom = world;
                _builtCount = world.Governance.Circulations.Count;
            }
            return _documents;
        }
    }

    public static int UnreadCount => Documents.Count(InTray);

    public static int LedgerCount => Documents.Count(d => !InTray(d));

    // 机の束に載るのは未閲で綴じていない回覧。閲覧済みと未閲で綴じた回覧は台帳へ
    public static bool InTray(Document d) => !d.IsRead && !d.ClosedUnread;

    public static void Reset()
    {
        _documents = null;
        _builtFrom = null;
    }

    // 閲と意見の札を押せる段（期中だけ）
    public static bool CanWrite => GameRun.Phase == GameRun.PhaseKind.Open && GameRun.World != null;

    public static string StateText(Document d) => d.IsRead ? L.T("既読") : d.ClosedUnread ? L.T("未読で綴じた") : L.T("未読");

    // 閲の期限（§5.2: 専決の期 Q の Q+2 期の開始で未閲を綴じる）
    public static string DeadlineInline(Document d) => L.F("{0}の開始まで", GameRun.LabelOf(DuePeriod(d)));

    public static string DeadlineTwoLines(Document d) => L.F("{0}年度\n第{1}四半期の開始まで", GameRun.YearOf(DuePeriod(d)), GameRun.QuarterOf(DuePeriod(d)));

    private static int DuePeriod(Document d) => Math.Max(1, GameRun.PeriodOfTick(d.DueTick));

    // 閲を Core に記録する。綴じた回覧・期中でないときは false
    public static bool MarkRead(Document d)
    {
        var world = GameRun.World;
        return CanWrite && CirculationService.View(world.Governance, d.ProposalId, d.Version, d.OfficerId, world.Tick);
    }

    // 意見の札を Core に記録する（同じ人・同じ種類は最新 1 件・§5.3）。閲の前は付けない
    public static bool AddOpinion(Document d, bool favorable)
    {
        var world = GameRun.World;
        if (!CanWrite || !d.IsRead) return false;
        CirculationService.SubmitOpinion(world.Governance, d.ProposalId, d.OfficerId, d.Kind, world.Tick, favorable ? OpinionWeight : -OpinionWeight);
        return true;
    }

    private static bool Find(Document d, out CirculationState row)
    {
        row = default;
        var g = GameRun.ReadWorld?.Governance;
        if (g == null) return false;
        var i = g.Circulations.FindIndex(x => x.ProposalId == d.ProposalId && x.Version == d.Version && x.OfficerId == d.OfficerId);
        if (i < 0) return false;
        row = g.Circulations[i];
        return true;
    }

    private static Document[] Build(WorldState world)
    {
        var g = world.Governance;
        var list = new List<(CirculationState row, ProposalState p)>();
        foreach (var row in g.Circulations)
        {
            var p = g.Proposals.Find(x => x.Id == row.ProposalId && x.Version == row.Version);
            if (p != null && p.DeciderOfficerId == row.OfficerId) list.Add((row, p));
        }
        return list
            .OrderByDescending(x => x.row.CirculatedQuarter.Value)
            .ThenByDescending(x => x.row.ProposalId)
            .Select(x => Make(g, x.row, x.p))
            .ToArray();
    }

    private static Document Make(GovernanceState g, CirculationState row, ProposalState p)
    {
        var approverKey = PersonRoster.KeyOfOfficer(row.OfficerId);
        var proposerKey = PersonRoster.KeyOfOfficer(p.DrafterOfficerId);
        return new Document
        {
            ProposalId = row.ProposalId,
            Version = row.Version,
            OfficerId = row.OfficerId,
            Kind = p.Kind,
            ListTitle = ProposalBridge.ListTitleOfState(p),
            Title = ProposalBridge.TitleOfState(p),
            Department = ProposalBridge.DepartmentNameOf(g, p),
            Number = ProposalBridge.LabelOf(g, p),
            ContentLines = ProposalBridge.ContentLinesOfState(p),
            KeyPoints = ProposalBridge.KeyPointsOfState(p),
            Proposer = ProposalBridge.ProposerOf(g, p),
            Approver = OfficerName(approverKey),
            ProposerKey = FaceKey(proposerKey),
            ApproverKey = FaceKey(approverKey),
            AmountText = RulesPresentation.DollarText(p.Forecast.AuthorityAmount.Raw / Money.CuPerDollar),
            DueTick = row.ObjectionDueQuarter.Value,
            CirculatedTick = row.CirculatedQuarter.Value
        };
    }

    private static string OfficerName(string key) => key != null && PersonRoster.TryFind(key, out var person) ? person.Name + " " + person.Role : L.T("役職者");

    private static string FaceKey(string key) => key != null && PersonRoster.IsFaceKey(key) ? key : null;
}
