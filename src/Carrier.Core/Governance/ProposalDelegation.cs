using System.Collections.Generic;
using Carrier.Core.Economy;
using Carrier.Core.Model;

namespace Carrier.Core.Governance
{
    /// <summary>
    /// 専決（ringi-spec §5・§7.1）。起案・合議の直後に、限度額と審査の処理余力を満たす一番下の役職者が決める。社長の机に来るのは、限度を超えた稟議・社長留保・専決者が差し戻した稟議。
    /// 限度額＝§7.1 の表（U の倍数）× U × 役職の割合（GovernanceState.Delegation*Pct）。U＝max(1CU, 前期売上/100)。複合の束は操作の種別ごとの限度の最小。
    /// 初期の割合は課長 20・部長 10・執行役員 20%（執行役員は社長の決裁が期平均約 3 件を保ちつつ回覧が出る値・3 シード×16 期で机 3.0・回覧 1.6 件・タスク 20261119-9fdc170f）で、取締役会の改定で変わり次の期から効く。
    /// 仕様からの読み: 専決の承認は社長の承認と同じく期末の Tick で実行する（§5.2 の即時実行は期の中に時間が無いので同じ期の終わりに置く）。専決者の差し戻しは社長の机へ上げる（版を作り直さない）。
    /// </summary>
    /// <summary>§7.1 の表の行（設備・運営費〔広告・人事など設備・料金・資金以外〕・料金・資金）</summary>
    public enum DelegationKind { Capex, Running, Price, Finance }

    public static class ProposalDelegation
    {
        // §7.1 の表（U の 10 分の 1 単位）。列は 課長・部長・執行役員。0 は不可
        private static readonly int[] Capex = { 10, 50, 200 };
        private static readonly int[] Running = { 5, 20, 80 };
        private static readonly int[] Price = { 0, 10, 30 };
        private static readonly int[] Finance = { 0, 30, 100 };
        // 料金の変更は 10% を超えると社長留保（§7.1）
        private const int ReservedPriceChangeBp = 1000;
        // 初期の割合（PL の裁定・k の較正は docs/governance/ringi-spec.md の実装の読み）
        public const int InitialChiefPct = 20;
        public const int InitialDirectorPct = 10;
        public const int InitialExecutivePct = 20;

        public static void Initialize(GovernanceState g)
        {
            g.DelegationChiefPct = InitialChiefPct;
            g.DelegationDirectorPct = InitialDirectorPct;
            g.DelegationExecutivePct = InitialExecutivePct;
            g.PendingChiefPct = g.PendingDirectorPct = g.PendingExecutivePct = -1;
        }

        /// <summary>取締役会が可決した改定を置く（次の期の初めに効く・§7.2）</summary>
        public static void SetPending(GovernanceState g, int chief, int director, int executive)
        {
            g.PendingChiefPct = chief; g.PendingDirectorPct = director; g.PendingExecutivePct = executive;
        }

        /// <summary>期の初めに可決済みの改定を写し、規程の版を上げる。写したら true</summary>
        public static bool ApplyPending(GovernanceState g)
        {
            if (g.PendingChiefPct < 0) return false;
            g.DelegationChiefPct = g.PendingChiefPct; g.DelegationDirectorPct = g.PendingDirectorPct; g.DelegationExecutivePct = g.PendingExecutivePct;
            g.PendingChiefPct = g.PendingDirectorPct = g.PendingExecutivePct = -1;
            g.RuleVersion++;
            return true;
        }

        /// <summary>
        /// 次の期に入ったとき（fullgame-flow ①期首更新）、可決済みの改定を効かせ、その期の起案のうち社長の机に残る稟議を新しい割合で専決にかけ直す。
        /// 次の期の起案は前の期の経営会議で済んでおり、取締役会の可決はその後なので、ここで効かせないと施行が 1 期遅れる。決めた稟議の数を返す
        /// </summary>
        public static int StartPeriod(WorldState s)
        {
            if (s.Governance == null || !ApplyPending(s.Governance)) return 0;
            return Process(s);
        }

        public static Money Unit(WorldState s) => new Money(GovernanceMath.Max(1L, Sr.Read(s, Sr.C7_Revenue, 1) / 100));

        private static int Pct(GovernanceState g, OfficerRank rank) => rank == OfficerRank.SectionChief ? g.DelegationChiefPct : rank == OfficerRank.Director ? g.DelegationDirectorPct : g.DelegationExecutivePct;

        /// <summary>この稟議をその役職が専決できる限度額（束の操作の種別ごとの最小・不可なら 0）</summary>
        public static Money Limit(WorldState s, ProposalState p, OfficerRank rank)
        {
            int column = Column(rank);
            long tenths = long.MaxValue;
            foreach (ProposalAction a in p.Actions)
            {
                int[] row = a.CommandId == GovernanceConstants.CommandIdPlaceCapex ? Capex
                    : a.CommandId == GovernanceConstants.CommandIdSetPlanPrice ? Price
                    : a.CommandId == GovernanceConstants.CommandIdDrawOrRepayLoan || a.CommandId == GovernanceConstants.CommandIdTradeGovBond ? Finance
                    : Running;
                tenths = GovernanceMath.Min(tenths, row[column]);
            }
            if (tenths == long.MaxValue) tenths = 0;
            return Scaled(s, tenths, Pct(s.Governance, rank));
        }

        /// <summary>設備投資だけの稟議をその役職が割合 pct で専決できる限度額（規程の画面の併記・今の世界の U で換算）</summary>
        public static Money CapexLimit(WorldState s, OfficerRank rank, int pct) => KindLimit(s, DelegationKind.Capex, rank, pct);

        /// <summary>操作の種別ごとの限度額（§7.1 の表の 1 欄 × U × pct）。表で不可の欄は 0（TableAllows で見分ける）</summary>
        public static Money KindLimit(WorldState s, DelegationKind kind, OfficerRank rank, int pct) => Scaled(s, Row(kind)[Column(rank)], pct);

        public static bool TableAllows(DelegationKind kind, OfficerRank rank) => Row(kind)[Column(rank)] > 0;

        private static int[] Row(DelegationKind kind) => kind == DelegationKind.Capex ? Capex : kind == DelegationKind.Price ? Price : kind == DelegationKind.Finance ? Finance : Running;

        private static int Column(OfficerRank rank) => rank == OfficerRank.SectionChief ? 0 : rank == OfficerRank.Director ? 1 : 2;

        private static Money Scaled(WorldState s, long tenths, int pct) => new Money(Unit(s).Raw * tenths / 10 * pct / 100);

        /// <summary>社長留保（§7.1）: 上場・役職者人事・料金の 10% 超の変更</summary>
        public static bool PresidentReserved(WorldState s, ProposalState p)
        {
            // 社長が秘書を通して頼んだ稟議は社長が決める（ProposalGenerator.DraftRequest）
            if (p.PresidentRequested) return true;
            // 配当は株主への分配で、社長が決める（専決の小さい額で机に出ずに払われない・ringi-spec §2.3 の 18）
            // 増資（型 24）は希薄化の決断で社長が決める（ringi-spec §7.1・命令 IssueEquity／ProposeAuthorizedCapital）
            if (p.Kind == ProposalKind.CapitalRaise || p.Kind == ProposalKind.CapitalIncrease || p.Kind == ProposalKind.ShareholderReturn || AppointBundle.IsAppointKind(p.Kind)) return true;
            foreach (ProposalAction a in p.Actions)
            {
                if (a.CommandId == GovernanceConstants.CommandIdExecuteIpo) return true;
                if (a.CommandId != GovernanceConstants.CommandIdSetPlanPrice) continue;
                long current = s.P[WorldState.IdxCMS(0, a.Target0, a.Target1)].Raw;
                if (current <= 0) return true;
                long change = (a.Amount.Raw - current) * 10000 / current;
                if (change > ReservedPriceChangeBp || change < -ReservedPriceChangeBp) return true;
            }
            // 同じ地域×客層の料金を変える未決の稟議が机にある料金の稟議（§5.1・§7.1）。専決が先に承認すると、机の古い稟議が料金の競合で毎期断られ続けた
            return GovernanceFlow.PriceRivals(s, p, false).Count > 0;
        }

        /// <summary>
        /// 今期に起案して合議を済ませた稟議を専決にかける。決めた稟議の数を返す。
        /// 決める人: 起案した部署の役職者で、限度額≧判定額・審査の処理余力≧点・起案者でない、一番下の役職（§5.1「管轄・権限・処理余力を満たす最下位役職」）
        /// </summary>
        public static int Process(WorldState s)
        {
            GovernanceState g = s.Governance;
            if (g == null) return 0;
            var targets = new List<int>();
            foreach (ProposalState p in g.Proposals)
                if (p.Status == ProposalStatus.Consulted && p.DraftedTick.Value == s.Tick.Value) targets.Add(p.Id);
            int decided = 0;
            for (int t = 0; t < targets.Count; t++)
            {
                int id = targets[t];
                int index = g.Proposals.FindIndex(x => x.Id == id && x.Status == ProposalStatus.Consulted);
                if (index < 0) continue;
                ProposalState p = g.Proposals[index];
                if (PresidentReserved(s, p)) continue;
                int decider = Decider(s, p);
                if (decider == 0) continue;
                ProposalDecisionKind kind = Judge(s, p, decider);
                if (kind == ProposalDecisionKind.Returned) continue;
                if (kind == ProposalDecisionKind.Approved)
                {
                    if (!AmendmentProposals.CanApply(g, p)) continue;
                    // 承認の直前の確認（§6.4）。専決者は中間承認の行（R=0・T=1）で数え、見つけたら新版を合議して同じ期に決め直す
                    ProposalState? found;
                    if (HiddenError.Check(s, p, decider, ProposalReviewStage.IntermediateApproval, HiddenError.Supports(p), true, out found))
                    {
                        if (found != null) { HiddenError.Reconsult(s, found); targets.Add(found.Id); }
                        continue;
                    }
                }
                ProposalConsultationScoring.Charge(g, p, decider, s.Tick, ProposalConsultationScoring.ReviewPoints(p), false);
                if (kind == ProposalDecisionKind.Rejected)
                {
                    ProposalPresidentDecision.RecordReject(s, p, decider);
                }
                else
                {
                    ProposalPresidentDecision.RecordApprove(s, p, decider);
                    AmendmentProposals.AfterApprove(s, p);
                    // 社長へ回覧（回覧の役員は専決した人。閲で未閲の期数 L が 0 に戻る・§5.2）
                    CirculationService.Add(g, p.Id, p.Version, decider, s.Tick);
                }
                decided++;
            }
            g.Normalize();
            return decided;
        }

        // 課長・部長は起案した部署の人、執行役員は部署をまたぐ（同格の適任者がいなければ上位へ・§5.1。営業企画部は課が無く部長が起案者なので、専決は執行役員から）
        public static int Decider(WorldState s, ProposalState p)
        {
            GovernanceState g = s.Governance;
            int cost = ProposalConsultationScoring.ReviewPoints(p);
            foreach (OfficerRank rank in new[] { OfficerRank.SectionChief, OfficerRank.Director, OfficerRank.ExecutiveOfficer })
            {
                if (p.Forecast.AuthorityAmount.Raw > Limit(s, p, rank).Raw || Limit(s, p, rank).Raw <= 0) continue;
                var candidates = new List<OfficerState>();
                foreach (OfficerState o in g.Officers)
                    if (o.Rank == rank && o.Id != p.DrafterOfficerId && (o.DepartmentId == p.LeadDepartmentId || rank == OfficerRank.ExecutiveOfficer) && !GovernanceBootstrap.IsSpecialist(o)) candidates.Add(o);
                candidates.Sort((a, b) => a.Id.CompareTo(b.Id));
                foreach (OfficerState o in candidates)
                    if (ProposalConsultationScoring.Capacity(g, o.Id) - ProposalConsultationScoring.Outstanding(g, o.Id, s.Tick) >= cost) return o.Id;
            }
            return 0;
        }

        /// <summary>
        /// 専決の判断（§5.1）。専決得点＝主観会社得点（§2.4 の会社得点＋その人の見立ての誤差）＋意見補正（野心×規模点・慎重×リスク点・0.4F は Core に値が無く 0・GovernanceConstants の未定値）。
        /// −10 未満は却下・0 以上は承認・ほかは差し戻し（社長へ上げる）。合議の懸念は判定の条件にしない
        /// </summary>
        // 専決者の得点＝主観の会社得点＋意見の札（§5.3）＋回覧の放置で強まる攻め（§5.2 の B）
        public static int Score(WorldState s, ProposalState p, int officerId)
        {
            GovernanceState g = s.Governance;
            OfficerState o = g.Officers[ProposalDecisionService.OfficerIndex(g, officerId)];
            int idle = g.CirculationIdles.FindIndex(x => x.OfficerId == officerId);
            int bonus = idle < 0 ? 0 : GovernanceConstants.DelegatedBoldnessBonus(g.CirculationIdles[idle].IdleQuarters, o.Boldness, o.Ambition, o.Caution);
            return ProposalConsultationScoring.SubjectiveCompanyScore(s, p, officerId, new Money(Sr.Read(s, Sr.C7_Revenue, 1))) + CirculationService.OpinionAdjustment(g, officerId, p.Kind, s.Tick) + bonus;
        }

        public static ProposalDecisionKind Judge(WorldState s, ProposalState p, int officerId)
        {
            // 限度内は合議の懸念の有無によらず得点で決める（懸念は合議の記録に残る）。線の基準（全員 50 で承認 0）は限度内の差し戻し率を 50% 以下にする（実測 40%・懸念に攻めの条件を重ねた旧い判定は 84% で、割合を上げても社長の机が軽くならなかった。PL 裁定）
            int score = Score(s, p, officerId);
            GovernanceState g = s.Governance;
            int index = ProposalDecisionService.OfficerIndex(g, officerId);
            if (index < 0) return score < -10 ? ProposalDecisionKind.Rejected : score >= 0 ? ProposalDecisionKind.Approved : ProposalDecisionKind.Returned;
            OfficerState o = g.Officers[index];
            if (score * 50 < RejectLineFiftieths(o)) return ProposalDecisionKind.Rejected;
            return score * 50 >= ApproveLineFiftieths(o) ? ProposalDecisionKind.Approved : ProposalDecisionKind.Returned;
        }

        // 承認の線と却下の線を専決者の慎重さ・分析・傾聴で動かす（PL 裁定 scratch/dec097/pl-k29・ユーザーの答え 14）。全員 50 で 0 と −10。
        // 慎重さは両線を最大 ±4（高いほど承認しにくく却下しやすい）、分析は ∓2・±2、傾聴は ∓1・±1（高いほど差し戻しの帯が狭い）。帯の幅は 4〜16 で線は逆転しない。
        // 割り算の丸めを避けるため 50 倍の値で比べる
        public static int ApproveLineFiftieths(OfficerState o) => 4 * (o.Caution - 50) - 2 * (o.Analysis - 50) - (o.Listening - 50);

        public static int RejectLineFiftieths(OfficerState o) => -500 + 4 * (o.Caution - 50) + 2 * (o.Analysis - 50) + (o.Listening - 50);
    }
}
