using System.Collections.Generic;
using Carrier.Core.Commands;
using Carrier.Core.Governance;
using Carrier.Core.Ledger;
using Carrier.Core.Model;
using Carrier.Core.Politics;
using Carrier.Core.TickPipeline;
using Xunit;

namespace Carrier.Tests
{
    /// <summary>同時承認の規則 (d)（入札の期の設備と入札・docs/governance/core-proposal-generator.md）を GovernanceFlow.PreviewQuarter で確かめる</summary>
    public class BidGuardPlanTests
    {
        private const int Player = AuctionValuation.PlayerSlot;
        private const long Slack = 1_000_000_000L;
        private static readonly AuctionParams P = AuctionParams.Default;
        private static readonly EntityId Me = new EntityId(Player + 1);

        // 入札の期（決済の 1 期前）の世界。自社の発注・返済・入札を空にし、ロットの添字を返す
        private static WorldState BidTick(out Lot lot)
        {
            WorldState s = M3AuctionFixture.Create();
            var buf = new LedgerBuffer();
            var ev = new EventBuffer();
            int settle = AuctionCalendar.NormalSettleTick(s).Value;
            s.Tick = new TickIndex(settle - AuctionCalendar.AnnounceLead);
            AuctionEngine.Step(s, P, buf, ev);
            M3AuctionFixture.CloseBondAccounts(s, buf);
            s.Tick = new TickIndex(settle - AuctionCalendar.BidLead);
            Assert.Equal(AuctionStage.AcceptBids, AuctionCalendar.NormalStage(s));
            s.CapexOrders.RemoveAll(o => o.Company == Me);
            for (int k = 0; k < Dim.DebtScheduleLen; k++) s.DebtSchedule[Player * Dim.DebtScheduleLen + k] = Money.Zero;
            s.Debt[Player] = Money.Zero;
            s.Bids[Player] = Money.Zero;
            (int li, _, _) = ProposalGenerator.SpectrumState(s);
            Assert.True(li >= 0, "前提: 自社が入札資格を持つロットがある");
            lot = s.ActiveLots[li];
            Assert.Equal(0L, ProposalGenerator.ComplianceState(s).Need);   // 前提: 生成器の 22 型が無い（入札の判定は承認した 22 型だけで決まる）
            return s;
        }

        // 規則 (d) の払える現金: 現金 − この期に実行しない稟議の予約 − これから払う物（2 期・同じ期の設備 x・営業赤字）− 安全の線
        private static long Room(WorldState s, long x, long otherReservations = 0) =>
            s.Cash[Player].Raw - otherReservations - ProposalGenerator.DueWithin(s, 2, x, true) - ProposalGenerator.SafetyLine(s);

        // 入札額を払える現金 − slack に置き、上限もそこへ置く。入札が受理されることを確かめる
        private static long PlaceBidAmount(WorldState s, in Lot lot, long slack)
        {
            long bid = Room(s, 0) - slack;
            Assert.True(bid >= lot.Reserve.Raw, "前提: 入札額が最低価格以上");
            s.BidCap[Player] = new Money(bid);
            Assert.Equal(ReasonCode.None, AuctionBidding.CanSubmitBid(s, P, Player, in lot, new Money(bid)));
            return bid;
        }

        private static ProposalState Approve(WorldState s, ProposalKind kind, int decidedTick, long reservation, params ProposalAction[] actions)
        {
            GovernanceState g = s.Governance;
            int id = g.Proposals.Count + 1;
            var p = new ProposalState
            {
                Id = id, SeriesId = id, Version = 1, Kind = kind, Status = ProposalStatus.Approved,
                DecidedTick = new TickIndex(decidedTick), Actions = new List<ProposalAction>(actions),
            };
            g.Proposals.Add(p);
            g.DecisionStates.Add(new ProposalDecisionState { ProposalId = id, Version = 1, Kind = ProposalDecisionKind.Approved, DecidedTick = p.DecidedTick });
            if (reservation > 0) g.Reservations.Add(new BudgetReservation { ProposalId = id, Cash = new Money(reservation) });
            Assert.Null(ProposalDecisionService.NotExecutableReason(s, p));   // 前提: 束は機械的に実行できる（落ちるなら固定具の誤り）
            return p;
        }

        private static ProposalState Bid(WorldState s, in Lot lot, long bid, int decidedTick) =>
            Approve(s, ProposalKind.SpectrumAcquisition, decidedTick, bid,
                new ProposalAction { CommandId = GovernanceConstants.CommandIdSubmitBid, Target0 = lot.Id.Value, Amount = new Money(bid) });

        private static ProposalState Capex(WorldState s, ProposalKind kind, long amount, int decidedTick, int market = 0) =>
            Approve(s, kind, decidedTick, amount,
                new ProposalAction { CommandId = GovernanceConstants.CommandIdPlaceCapex, Target0 = market, Target1 = 0, Amount = new Money(amount) });

        private static QuarterPreviewItem Of(List<QuarterPreviewItem> preview, ProposalState p) => preview.Find(x => x.ProposalId == p.Id);

        private static void AssertExecutes(List<QuarterPreviewItem> preview, ProposalState p)
        {
            QuarterPreviewItem item = Of(preview, p);
            Assert.True(item.Executes, $"稟議 {p.Id}（{p.Kind}）は実行される（理由 {item.Reason}）");
            Assert.Equal(GovernanceFlow.ReasonNone, item.Reason);
        }

        private static void AssertReturned(List<QuarterPreviewItem> preview, ProposalState p, int reason)
        {
            QuarterPreviewItem item = Of(preview, p);
            Assert.False(item.Executes, $"稟議 {p.Id}（{p.Kind}）は実行されない");
            Assert.Equal(reason, item.Reason);
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void Plan_ReturnsDiscretionaryCapex_ThatWouldLeaveTheBidUnpayable(bool bidApprovedFirst)
        {
            WorldState s = BidTick(out Lot lot);
            long bid = PlaceBidAmount(s, in lot, 0);   // 入札額 ＝ 払える現金
            long x = Slack;
            Assert.True(Room(s, x) < bid, "前提: 設備を実行すると入札が払えない");
            int t = s.Tick.Value;
            ProposalState b = Bid(s, in lot, bid, bidApprovedFirst ? t - 2 : t - 1);
            ProposalState c = Capex(s, ProposalKind.CoreRegionAcquisition, x, bidApprovedFirst ? t - 1 : t - 2);
            List<QuarterPreviewItem> preview = GovernanceFlow.PreviewQuarter(s);
            AssertReturned(preview, c, GovernanceFlow.ReasonKeptCashForBid);
            AssertExecutes(preview, b);
        }

        // 設備が残りに収まれば両方実行。承認した稟議の予約（入札・設備）は払える現金から引かない（slack より大きい予約を置いても落ちない）
        // 同じ期の設備は 5 割と 3 割を数える: 1.25×slack でちょうど払え、1 円でも越えると割る
        [Theory]
        [InlineData(1_000_000_000L, true)]
        [InlineData(1_250_000_000L, true)]
        [InlineData(1_250_000_002L, false)]
        public void Plan_ExecutesBoth_WhenTheCapexLeavesTheBidPayable(long x, bool capexRuns)
        {
            WorldState s = BidTick(out Lot lot);
            long bid = PlaceBidAmount(s, in lot, Slack);
            Assert.Equal(capexRuns, Room(s, x) >= bid);
            int t = s.Tick.Value;
            ProposalState b = Bid(s, in lot, bid, t - 1);
            ProposalState c = Capex(s, ProposalKind.CoreRegionAcquisition, x, t - 1);
            Assert.True(x > Slack || bid > Slack, "前提: 予約を引けば割る大きさ");
            List<QuarterPreviewItem> preview = GovernanceFlow.PreviewQuarter(s);
            if (capexRuns) AssertExecutes(preview, c);
            else AssertReturned(preview, c, GovernanceFlow.ReasonKeptCashForBid);
            AssertExecutes(preview, b);
        }

        [Fact]
        public void Plan_DropsTheBid_WhenTheDutyAloneLeavesItUnpayable()
        {
            WorldState s = BidTick(out Lot lot);
            long bid = PlaceBidAmount(s, in lot, Slack);
            long duty = 2 * Slack;
            Assert.True(Room(s, duty) < bid, "前提: 22 型だけで入札が払えない");
            int t = s.Tick.Value;
            ProposalState b = Bid(s, in lot, bid, t - 2);    // 入札を先に承認しても 22 型が先に枠を取る
            ProposalState d = Capex(s, ProposalKind.RegulatoryCompliance, duty, t - 1);
            List<QuarterPreviewItem> preview = GovernanceFlow.PreviewQuarter(s);
            AssertExecutes(preview, d);
            AssertReturned(preview, b, GovernanceFlow.ReasonBidUnfunded);
        }

        // 承認した 22 型の 1 本が設備の上限で戻る期は、実行する 22 型の額だけで入札を判定する（戻る 22 型の額で入札を落とさない）
        [Fact]
        public void Plan_KeepsTheBid_WhenTheDutyThatWouldBreakItIsReturnedByTheCapexCap()
        {
            WorldState s = BidTick(out Lot lot);
            long bid = PlaceBidAmount(s, in lot, Slack);
            long cap = Tick.CapexCap(s, Me).Raw;
            Assert.True(cap > 2 * Slack, $"前提: 設備の上限が正で十分大きい（{cap}）");
            long a1 = Slack;
            long a2 = cap - a1 + 1;                           // 1 本では上限以内・2 本の和は上限を越える
            Assert.True(Room(s, a1) >= bid, "前提: 実行する 22 型だけなら払える");
            Assert.True(Room(s, a1 + a2) < bid, "前提: 戻る 22 型まで数えると割る");
            int t = s.Tick.Value;
            ProposalState d1 = Capex(s, ProposalKind.RegulatoryCompliance, a1, t - 2, 0);
            ProposalState d2 = Capex(s, ProposalKind.RegulatoryCompliance, a2, t - 1, 1);
            ProposalState b = Bid(s, in lot, bid, t - 1);
            List<QuarterPreviewItem> preview = GovernanceFlow.PreviewQuarter(s);
            AssertExecutes(preview, d1);
            AssertReturned(preview, d2, GovernanceFlow.ReasonBudgetExceeded);
            AssertExecutes(preview, b);
        }

        // この期に実行しない稟議（取締役会待ち）の予約は払える現金から引く
        [Fact]
        public void Plan_CountsTheReservationOfAProposalWaitingForTheBoard()
        {
            WorldState s = BidTick(out Lot lot);
            long bid = PlaceBidAmount(s, in lot, Slack);
            int t = s.Tick.Value;
            ProposalState w = Capex(s, ProposalKind.CoreRegionAcquisition, 2 * Slack, t - 1);
            int ds = s.Governance.DecisionStates.FindIndex(x => x.ProposalId == w.Id);
            ProposalDecisionState st = s.Governance.DecisionStates[ds];
            st.Kind = ProposalDecisionKind.WaitingBoard;
            s.Governance.DecisionStates[ds] = st;
            Assert.True(Room(s, 0, 2 * Slack) < bid, "前提: 待ちの予約を引くと割る");
            ProposalState b = Bid(s, in lot, bid, t - 1);
            List<QuarterPreviewItem> preview = GovernanceFlow.PreviewQuarter(s);
            Assert.DoesNotContain(preview, x => x.ProposalId == w.Id);   // 取締役会待ちは今期の計画に載らない
            AssertReturned(preview, b, GovernanceFlow.ReasonBidUnfunded);
        }

        // 期を回すと、見送った設備は差し戻しの理由と決裁の履歴に 8（入札の資金を残し見送った）を持つ
        [Fact]
        public void RunQuarter_RecordsKeptCashForBid_OnTheReturnedCapex()
        {
            WorldState s = BidTick(out Lot lot);
            long bid = PlaceBidAmount(s, in lot, 0);
            int t = s.Tick.Value;
            Bid(s, in lot, bid, t - 2);
            ProposalState c = Capex(s, ProposalKind.CoreRegionAcquisition, Slack, t - 1);
            WorldState next = GovernanceFlow.RunQuarter(s, new List<ICommand>(), false).Next;
            ProposalState after = next.Governance.Proposals.Find(x => x.Id == c.Id);
            Assert.Equal(ProposalStatus.Returned, after.Status);
            Assert.Equal(GovernanceFlow.ReasonKeptCashForBid, after.ReturnReasonCardId);
            Assert.Equal(GovernanceFlow.ReasonKeptCashForBid, next.Governance.Decisions.FindLast(x => x.ProposalId == c.Id).ExecutionResult);
        }

        // 22 型だけで払えない入札は、期を回すと差し戻しの理由と決裁の履歴に 9（入札額に現金が足りなかった）を持つ
        [Fact]
        public void RunQuarter_RecordsBidUnfunded_OnTheReturnedBid()
        {
            WorldState s = BidTick(out Lot lot);
            long bid = PlaceBidAmount(s, in lot, Slack);
            int t = s.Tick.Value;
            ProposalState b = Bid(s, in lot, bid, t - 2);
            Capex(s, ProposalKind.RegulatoryCompliance, 2 * Slack, t - 1);
            WorldState next = GovernanceFlow.RunQuarter(s, new List<ICommand>(), false).Next;
            ProposalState after = next.Governance.Proposals.Find(x => x.Id == b.Id);
            Assert.Equal(ProposalStatus.Returned, after.Status);
            Assert.Equal(GovernanceFlow.ReasonBidUnfunded, after.ReturnReasonCardId);
            Assert.Equal(GovernanceFlow.ReasonBidUnfunded, next.Governance.Decisions.FindLast(x => x.ProposalId == b.Id).ExecutionResult);
        }

        // 理由の番号は 1 つずつちがう（画面の理由の文は 1 コード 1 文・rationale.md）
        [Fact]
        public void ReasonCodes_AreDistinct()
        {
            var values = new List<int>();
            foreach (System.Reflection.FieldInfo f in typeof(GovernanceFlow).GetFields(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static))
                if (f.IsLiteral && f.Name.StartsWith("Reason", System.StringComparison.Ordinal)) values.Add((int)f.GetRawConstantValue()!);
            Assert.True(values.Count > 0, "Reason* を反射で拾えていない");
            Assert.Equal(values.Count - 1, System.Linq.Enumerable.Max(values));   // 0 から欠けず並ぶ（Reason を足しても試験の直しは要らない）
            Assert.Equal(values.Count, new HashSet<int>(values).Count);
        }
    }
}
