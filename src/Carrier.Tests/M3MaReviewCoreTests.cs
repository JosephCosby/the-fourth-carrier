using System;
using System.Collections.Generic;
using System.Linq;
using Carrier.Core.Commands;
using Carrier.Core.Economy;
using Carrier.Core.Law;
using Carrier.Core.Ledger;
using Carrier.Core.Market;
using Carrier.Core.Model;
using Carrier.Core.TickPipeline;
using Xunit;
using Xunit.Abstractions;

namespace Carrier.Tests
{
    public class M3MaReviewCoreTests
    {
        private readonly ITestOutputHelper _out;
        public M3MaReviewCoreTests(ITestOutputHelper o) { _out = o; }

        // ══ 論点1: RemedyPending の保存プランは再計算されない（AcceptOrWithdraw 単体）══════

        [Fact]
        public void AcceptOrWithdraw_AcceptOnFiled_IsRejected_NotPending()
        {
            WorldState s = M3Fixture.New(1);
            M3Fixture.GrantAll(s);
            for (int c = 0; c < Dim.Companies; c++) M3Fixture.SetCovAll(s, c, 5_000);
            var (buf, ev) = M3Fixture.Buffers();
            Antitrust.File(s, M3Fixture.Id(s, 0), M3Fixture.Id(s, 1), 10, M3Fixture.P(), buf, ev);
            EntityId caseId = s.MergerPending[0].Id;

            MergerDecisionRejection r = Antitrust.AcceptOrWithdraw(
                s, M3Fixture.Id(s, 0), caseId, isWithdraw: false, M3Fixture.P(), buf, ev);
            Assert.Equal(MergerDecisionRejection.NotPending, r);
            Assert.Equal(MergerState.Filed, s.MergerPending[0].State);
        }

        /// <summary>審査中（`Filed`）の取り下げは常に成功する（AT-17 が「取り下げ・再申請」を前提）。</summary>
        [Fact]
        public void AcceptOrWithdraw_WithdrawOnFiled_Succeeds()
        {
            WorldState s = M3Fixture.New(1);
            M3Fixture.GrantAll(s);
            for (int c = 0; c < Dim.Companies; c++) M3Fixture.SetCovAll(s, c, 5_000);
            var (buf, ev) = M3Fixture.Buffers();
            Antitrust.File(s, M3Fixture.Id(s, 0), M3Fixture.Id(s, 1), 10, M3Fixture.P(), buf, ev);
            EntityId caseId = s.MergerPending[0].Id;
            int journalCountAtFiling = buf.Count;

            MergerDecisionRejection r = Antitrust.AcceptOrWithdraw(
                s, M3Fixture.Id(s, 0), caseId, isWithdraw: true, M3Fixture.P(), buf, ev);
            Assert.Equal(MergerDecisionRejection.None, r);
            Assert.Equal(MergerState.Withdrawn, s.MergerPending[0].State);
            Assert.Contains(ev.Items, e => e is LawEvent.MergerWithdrawn);
            // 手数料（AT-6b）は返還しない —— 取り下げが新たに仕訳を積まないこと（申請時の記帳のみで終わる）。
            Assert.Equal(journalCountAtFiling, buf.Count);
        }

        [Fact]
        public void AcceptOrWithdraw_CaseNotFound()
        {
            WorldState s = M3Fixture.New(1);
            var (buf, ev) = M3Fixture.Buffers();
            MergerDecisionRejection r = Antitrust.AcceptOrWithdraw(
                s, M3Fixture.Id(s, 0), new EntityId(9_999), isWithdraw: true, M3Fixture.P(), buf, ev);
            Assert.Equal(MergerDecisionRejection.CaseNotFound, r);
        }

        [Fact]
        public void AcceptOrWithdraw_AcquirerNotEligible_WhenCompanyIsNotThePlayer()
        {
            WorldState s = M3Fixture.New(1);
            M3Fixture.GrantAll(s);
            for (int c = 0; c < Dim.Companies; c++) M3Fixture.SetCovAll(s, c, 5_000);
            var (buf, ev) = M3Fixture.Buffers();
            Antitrust.File(s, M3Fixture.Id(s, 0), M3Fixture.Id(s, 1), 10, M3Fixture.P(), buf, ev);
            EntityId caseId = s.MergerPending[0].Id;

            MergerDecisionRejection r = Antitrust.AcceptOrWithdraw(
                s, M3Fixture.Id(s, 1), caseId, isWithdraw: true, M3Fixture.P(), buf, ev);
            Assert.Equal(MergerDecisionRejection.AcquirerNotEligible, r);
        }

        /// <summary>
        /// **論点1の核心**: `Resolve` が `ConditionalApproval` を出したら `RemedyPending` で保留し、
        /// `RemedyPlanner.Order` を自動実行しない。`AcceptOrWithdraw`（受諾）で初めて執行され、
        /// 続けて株式側決済（`MergerSettled`）が走る。
        /// </summary>
        [Fact]
        public void Resolve_ConditionalApproval_StaysPending_UntilAccepted()
        {
            WorldState s = ConcentratedWorld(4);   // ZZZ 探索で確認済み: seed=4 → ConditionalApproval
            var (buf, ev) = M3Fixture.Buffers();
            Antitrust.File(s, M3Fixture.Id(s, 0), M3Fixture.Id(s, 1), 10, M3Fixture.P(), buf, ev);
            s.Tick = new TickIndex(LawParams.TReview);
            MergerOutcome outcome = Antitrust.Resolve(s, 0, M3Fixture.P(), 0, buf, ev);
            Assert.Equal(MergerOutcome.ConditionalApproval, outcome);

            // ── 保留（論点1）: RemedyPlanner.Order がまだ走っていないこと ──
            MergerCase mc = s.MergerPending[0];
            Assert.Equal(MergerState.RemedyPending, mc.State);
            Assert.DoesNotContain(ev.Items, e => e is LawEvent.RemedyOrdered);
            Assert.DoesNotContain(ev.Items, e => e is LawEvent.MergerSettled);
            Assert.NotNull(mc.DivestBp);
            Assert.Equal(Dim.Markets, mc.DivestBp!.Length);

            // ── 受諾: 保存済みプランを執行し、続けて株式側決済が走る ──
            EntityId caseId = mc.Id;
            MergerDecisionRejection r = Antitrust.AcceptOrWithdraw(
                s, M3Fixture.Id(s, 0), caseId, isWithdraw: false, M3Fixture.P(), buf, ev);
            Assert.Equal(MergerDecisionRejection.None, r);
            Assert.Equal(MergerState.Approved, s.MergerPending[0].State);
            Assert.Contains(ev.Items, e => e is LawEvent.RemedyOrdered);
            bool settled = ev.Items.Any(e => e is LawEvent.MergerSettled);
            bool settleRejected = ev.Items.Any(e => e is LawEvent.MergerSettlementRejected);
            Assert.True(settled || settleRejected, "決済が観測可能な形で発生していない（D2-58）");
            _out.WriteLine($"[Resolve_ConditionalApproval] settled={settled} settleRejected={settleRejected}");
        }

        /// <summary>受諾を 2 度打っても 2 度目は `NotPending`（既に `Approved`）。</summary>
        [Fact]
        public void AcceptOrWithdraw_Accept_IsNotReentrant()
        {
            WorldState s = ConcentratedWorld(4);
            var (buf, ev) = M3Fixture.Buffers();
            Antitrust.File(s, M3Fixture.Id(s, 0), M3Fixture.Id(s, 1), 10, M3Fixture.P(), buf, ev);
            s.Tick = new TickIndex(LawParams.TReview);
            Antitrust.Resolve(s, 0, M3Fixture.P(), 0, buf, ev);
            EntityId caseId = s.MergerPending[0].Id;
            Antitrust.AcceptOrWithdraw(s, M3Fixture.Id(s, 0), caseId, false, M3Fixture.P(), buf, ev);

            MergerDecisionRejection r2 = Antitrust.AcceptOrWithdraw(
                s, M3Fixture.Id(s, 0), caseId, false, M3Fixture.P(), buf, ev);
            Assert.Equal(MergerDecisionRejection.NotPending, r2);
        }

        // ══ 論点3: AT-7（審査中の対象企業への追加の市場買い集め禁止）══════════════════

        [Fact]
        public void TradeAiShares_Buy_BlockedWhileFiled()
        {
            WorldState s = M4PoolFixture.Create();
            EntityId target = s.CompaniesArr[1].Id;
            s.MergerPending.Add(new MergerCase
            { Id = new EntityId(9_001), Target = target, ApplyTick = new TickIndex(0), State = MergerState.Filed });

            var x = new TickCtx { S = s, Buf = new LedgerBuffer(), Ev = new EventBuffer(),
                Commands = new ICommand[] { new TradeAiShares(s.CompaniesArr[0].Id, target, true, 10) } };
            Tick.T1_ApplyCommands(x);

            Assert.Single(x.Rejected);
            Assert.Equal(ReasonCode.MergerReviewPending, x.Rejected[0].Reason);
        }

        [Fact]
        public void TradeAiShares_Buy_BlockedWhileRemedyPending()
        {
            WorldState s = M4PoolFixture.Create();
            EntityId target = s.CompaniesArr[1].Id;
            s.MergerPending.Add(new MergerCase
            { Id = new EntityId(9_001), Target = target, ApplyTick = new TickIndex(0),
              State = MergerState.RemedyPending, DivestBp = new long[Dim.Markets], Buyer = new EntityId[Dim.Markets] });

            var x = new TickCtx { S = s, Buf = new LedgerBuffer(), Ev = new EventBuffer(),
                Commands = new ICommand[] { new TradeAiShares(s.CompaniesArr[0].Id, target, true, 10) } };
            Tick.T1_ApplyCommands(x);

            Assert.Single(x.Rejected);
            Assert.Equal(ReasonCode.MergerReviewPending, x.Rejected[0].Reason);
        }

        [Fact]
        public void TradeAiShares_Sell_NotBlockedByAt7()
        {
            WorldState s = M4PoolFixture.Create();
            EntityId target = s.CompaniesArr[1].Id;
            s.Hold[1] = 10;   // 売れる分を保有させる
            s.MergerPending.Add(new MergerCase
            { Id = new EntityId(9_001), Target = target, ApplyTick = new TickIndex(0), State = MergerState.Filed });

            var x = new TickCtx { S = s, Buf = new LedgerBuffer(), Ev = new EventBuffer(),
                Commands = new ICommand[] { new TradeAiShares(s.CompaniesArr[0].Id, target, false, 5) } };
            Tick.T1_ApplyCommands(x);

            Assert.DoesNotContain(x.Rejected, r => r.Reason == ReasonCode.MergerReviewPending);
        }

        [Fact]
        public void TradeAiShares_Buy_NotBlockedAfterWithdrawn()
        {
            WorldState s = M4PoolFixture.Create();
            EntityId target = s.CompaniesArr[1].Id;
            s.MergerPending.Add(new MergerCase
            { Id = new EntityId(9_001), Target = target, ApplyTick = new TickIndex(0), State = MergerState.Withdrawn });

            var x = new TickCtx { S = s, Buf = new LedgerBuffer(), Ev = new EventBuffer(),
                Commands = new ICommand[] { new TradeAiShares(s.CompaniesArr[0].Id, target, true, 10) } };
            Tick.T1_ApplyCommands(x);

            Assert.DoesNotContain(x.Rejected, r => r.Reason == ReasonCode.MergerReviewPending);
        }

        [Fact]
        public void ApplyMergerReview_IsDispatched_NotImplementedIsNotReturned()
        {
            WorldState s = M4PoolFixture.Create();
            var x = new TickCtx { S = s, Buf = new LedgerBuffer(), Ev = new EventBuffer(),
                Commands = new ICommand[] { new ApplyMergerReview(s.CompaniesArr[0].Id, s.CompaniesArr[1].Id) } };
            Tick.T1_ApplyCommands(x);
            Assert.DoesNotContain(x.Rejected, r => r.Reason == ReasonCode.NotImplemented);
        }

        [Fact]
        public void AcceptRemedyOrWithdraw_IsDispatched_NotImplementedIsNotReturned()
        {
            WorldState s = M4PoolFixture.Create();
            var x = new TickCtx { S = s, Buf = new LedgerBuffer(), Ev = new EventBuffer(),
                Commands = new ICommand[]
                    { new AcceptRemedyOrWithdraw(s.CompaniesArr[0].Id, new EntityId(1), true) } };
            Tick.T1_ApplyCommands(x);
            Assert.DoesNotContain(x.Rejected, r => r.Reason == ReasonCode.NotImplemented);
            // 存在しない Case なので別の理由（CaseNotFound）で観測可能に棄却される。
            Assert.Equal(ReasonCode.MergerCaseNotFound, x.Rejected.Single().Reason);
        }

        [Fact]
        public void ApplyMergerReview_TargetNotListedAi_IsObservablyRejected()
        {
            WorldState s = M4PoolFixture.Create();
            EntityId nonAi = s.CompaniesArr[0].Id;   // プレイヤー自身は対象になれない
            var x = new TickCtx { S = s, Buf = new LedgerBuffer(), Ev = new EventBuffer(),
                Commands = new ICommand[] { new ApplyMergerReview(s.CompaniesArr[0].Id, nonAi) } };
            Tick.T1_ApplyCommands(x);
            Assert.Equal(ReasonCode.MergerTargetNotListedAi, x.Rejected.Single().Reason);
        }

        [Fact]
        public void ApplyMergerReview_AcquirerNotEligible_IsObservablyRejected()
        {
            WorldState s = M4PoolFixture.Create();
            var x = new TickCtx { S = s, Buf = new LedgerBuffer(), Ev = new EventBuffer(),
                Commands = new ICommand[]
                    { new ApplyMergerReview(s.CompaniesArr[1].Id, s.CompaniesArr[2].Id) } };  // 発行者がプレイヤーでない
            Tick.T1_ApplyCommands(x);
            Assert.Equal(ReasonCode.MergerAcquirerNotEligible, x.Rejected.Single().Reason);
        }

        [Fact]
        public void ApplyMergerReview_OnePerEpoch_IsObservablyRejected()
        {
            WorldState s = M4PoolFixture.Create();
            s.MergerPending.Add(new MergerCase
            { Id = new EntityId(9_001), Target = s.CompaniesArr[2].Id, ApplyTick = new TickIndex(0),
              State = MergerState.Filed });
            var x = new TickCtx { S = s, Buf = new LedgerBuffer(), Ev = new EventBuffer(),
                Commands = new ICommand[]
                    { new ApplyMergerReview(s.CompaniesArr[0].Id, s.CompaniesArr[1].Id) } };
            Tick.T1_ApplyCommands(x);
            Assert.Equal(ReasonCode.MergerOnePerEpoch, x.Rejected.Single().Reason);
        }

        [Fact]
        public void ApplyMergerReview_CannotPayFilingFee_IsObservablyRejected()
        {
            WorldState s = M4PoolFixture.Create();
            s.Cash[0] = Money.Zero;
            var x = new TickCtx { S = s, Buf = new LedgerBuffer(), Ev = new EventBuffer(),
                Commands = new ICommand[]
                    { new ApplyMergerReview(s.CompaniesArr[0].Id, s.CompaniesArr[1].Id) } };
            Tick.T1_ApplyCommands(x);
            Assert.Equal(ReasonCode.MergerCannotPayFilingFee, x.Rejected.Single().Reason);
        }

        [Fact]
        public void ApplyMergerReview_None_IsAccepted()
        {
            WorldState s = M4PoolFixture.Create();
            var x = new TickCtx { S = s, Buf = new LedgerBuffer(), Ev = new EventBuffer(),
                Commands = new ICommand[]
                    { new ApplyMergerReview(s.CompaniesArr[0].Id, s.CompaniesArr[1].Id) } };
            Tick.T1_ApplyCommands(x);
            Assert.Empty(x.Rejected);
            Assert.Single(s.MergerPending);
            Assert.Equal(MergerState.Filed, s.MergerPending[0].State);
        }

        [Fact]
        public void ApplyMergerReview_Blackout_IsObservablyRejected()
        {
            WorldState s = M4PoolFixture.Create();
            s.Tick = new TickIndex(4);
            s.BlackoutSet[4] = true;
            var x = new TickCtx { S = s, Buf = new LedgerBuffer(), Ev = new EventBuffer(),
                Commands = new ICommand[]
                    { new ApplyMergerReview(s.CompaniesArr[0].Id, s.CompaniesArr[1].Id) } };
            Tick.T1_ApplyCommands(x);
            Assert.Equal(ReasonCode.BlackoutWindow, x.Rejected.Single().Reason);
            Assert.Empty(s.MergerPending);
        }

        [Fact]
        public void ApplyMergerReview_OutsideBlackout_IsAccepted()
        {
            WorldState s = M4PoolFixture.Create();
            s.Tick = new TickIndex(4);
            s.BlackoutSet[4] = false;
            var x = new TickCtx { S = s, Buf = new LedgerBuffer(), Ev = new EventBuffer(),
                Commands = new ICommand[]
                    { new ApplyMergerReview(s.CompaniesArr[0].Id, s.CompaniesArr[1].Id) } };
            Tick.T1_ApplyCommands(x);
            Assert.Empty(x.Rejected);
            Assert.Single(s.MergerPending);
        }

        private const long Seed = 20260825;

        private const long LowConcentrationSeed = 2;

        private static WorldState ConcentratedWorld(long seed)
        {
            WorldState s = NewGameWorld.Create(seed, Difficulty.Standard);
            s.Regime = Regime.LIB;
            ListPlayer(s);
            for (int c = 1; c <= 6; c++) EnsureActiveAi(s, c, listed: c == 1);   // 対象社＝1 は listed 必須
            for (int c = 0; c < Dim.Companies; c++) M3Fixture.SetCovAll(s, c, 9_000);
            for (int m = 0; m < Dim.Markets; m++)
            {
                M3Fixture.SetSubs(s, 0, m, 6_000);
                M3Fixture.SetSubs(s, 1, m, 5_000);
                for (int c = 2; c <= 6; c++) M3Fixture.SetSubs(s, c, m, 1_800);
            }
            ShrinkTarget(s, 1, 1_000_000);
            ShrinkTargetEquipment(s, 1, 100);
            return s;
        }

        private static WorldState DeniedWorld(long seed)
        {
            WorldState s = NewGameWorld.Create(seed, Difficulty.Standard);
            s.Regime = Regime.SOC;
            ListPlayer(s);
            for (int c = 1; c <= 4; c++) EnsureActiveAi(s, c, listed: c == 1);
            for (int c = 0; c < Dim.Companies; c++) M3Fixture.SetCovAll(s, c, 5_000);
            for (int m = 0; m < Dim.Markets; m++)
            {
                M3Fixture.SetSubs(s, 0, m, 6_000);
                M3Fixture.SetSubs(s, 1, m, 5_000);
                for (int c = 2; c <= 4; c++) M3Fixture.SetSubs(s, c, m, 3_000);
            }
            ShrinkTarget(s, 1, 1_000_000);
            return s;
        }

        private static WorldState LowConcentrationWorld(long seed)
        {
            WorldState s = NewGameWorld.Create(seed, Difficulty.Standard);
            s.Regime = Regime.IND;
            ListPlayer(s);
            {
                int iCash = AccountInfo.Index(Account.A01_Cash);
                int iPaid = AccountInfo.Index(Account.E01_PaidInCapital);
                Money extra = new Money(200_000_000_000_000L);
                s.Cash[0] += extra;
                s.Accounts[WorldState.IdxCA(0, iCash)] += extra;
                s.Accounts[WorldState.IdxCA(0, iPaid)] -= extra;
                s.EquityPaid[0] += extra;
            }
            for (int c = 1; c <= 4; c++) EnsureActiveAi(s, c, listed: c == 1);
            for (int c = 0; c < Dim.Companies; c++) M3Fixture.SetCovAll(s, c, 9_000);
            for (int m = 0; m < Dim.Markets; m++)
            {
                M3Fixture.SetSubs(s, 0, m, 200_000);
                M3Fixture.SetSubs(s, 1, m, 200_000);
                for (int c = 2; c <= 4; c++) M3Fixture.SetSubs(s, c, m, 550_000);
                for (int c = 5; c <= 6; c++) M3Fixture.SetSubs(s, c, m, 0);
            }
            ShrinkTarget(s, 1, 1_000_000);
            return s;
        }

        private static void ListPlayer(WorldState s)
        {
            Company p = s.CompaniesArr[0]; p.Listed = true; s.CompaniesArr[0] = p;
            s.S[0] = 12_000_000;
            long floatShares = 12_000_000L * NewGameWorld.FloatNum / NewGameWorld.FloatDen;
            s.FriendlyShares[0] = 12_000_000L - floatShares;
            s.PHat[0] = new Money(10_648);
            s.ListedSince = new TickIndex(0);
        }

        private static void EnsureActiveAi(WorldState s, int slot, bool listed = false)
        {
            Company existing = s.CompaniesArr[slot];
            if (existing.Active && (!listed || existing.Listed)) return;   // 必要条件を既に満たす
            int iCash = AccountInfo.Index(Account.A01_Cash);
            int iPaid = AccountInfo.Index(Account.E01_PaidInCapital);
            Company co = s.CompaniesArr[slot];
            co.Active = true;
            if (listed) co.Listed = true;
            s.CompaniesArr[slot] = co;
            var cash = new Money(9_000_000_000L);
            s.Cash[slot] = cash;
            s.Accounts[WorldState.IdxCA(slot, iCash)] = cash;
            s.Accounts[WorldState.IdxCA(slot, iPaid)] = -cash;
            s.EquityPaid[slot] = cash;
            s.RatingArr[slot] = Rating.A;
            if (listed)
            {
                s.S[slot] = NewGameWorld.AiListedShares;
                long floatShares = NewGameWorld.AiListedShares * NewGameWorld.FloatNum / NewGameWorld.FloatDen;
                s.FriendlyShares[slot] = NewGameWorld.AiListedShares - floatShares;
                s.PHat[slot] = new Money(10_648);   // `docs/core/balance-sheet.md` §2.3: 旧 d_UW 5% のときの P_IPO = 11,209×0.95 = 10,648 CU。この試験は株価の水準を置くだけ。
                                                     // `NewGameWorld` 側に対応する公開定数は無い（IPO 執行時に `IpoPricing.Quote` が
                                                     // 都度算出する派生値であり、Create() が保持する定数ではないため）。
            }
            if (!Carrier.Core.Law.Concentration.HoldsActiveLicense(s, s.CompaniesArr[slot].Id))
            {
                int band = FirstFreeBand(s);
                if (band < 0)
                {
                    return;
                }
                EntityId granted = M3Fixture.Grant(s, slot, band: band, gen: 0, tier: 1, vPub: 1_000_000_000);
                if (granted == EntityId.None)
                    throw new InvalidOperationException(
                        $"EnsureActiveAi: slot {slot} への band={band}（FirstFreeBand が空きと判定）の付与が "
                        + "Grant で EntityId.None を返した —— (band,gen) 衝突の是正が効いていない（D2-44 ④の再発）。");
            }
        }

        /// <summary>Active な免許（`gen=0`）の無い最小 band（`0..Dim.Bands-1`）。無ければ -1。</summary>
        private static int FirstFreeBand(WorldState s)
        {
            for (int band = 0; band < Dim.Bands; band++)
            {
                bool taken = false;
                for (int i = 0; i < s.Licenses.Count; i++)
                {
                    License l = s.Licenses[i];
                    if (l.Band == band && l.Gen == 0 && Carrier.Core.Law.LicenseRules.IsActive(l.Status))
                    { taken = true; break; }
                }
                if (!taken) return band;
            }
            return -1;
        }

        [Fact]
        public void EnsureActiveAi_AllNonSelectedSlotsActivated_HoldActiveLicense()
        {
            void AssertLicensed(WorldState s, int slot)
                => Assert.True(Carrier.Core.Law.Concentration.HoldsActiveLicense(s, s.CompaniesArr[slot].Id),
                    $"slot={slot} が HoldsActiveLicense=false —— EnsureActiveAi の band 付与が衝突で失敗した（D2-44 ④の再発）");

            WorldState low = LowConcentrationWorld(LowConcentrationSeed);
            for (int c = 1; c <= 4; c++) AssertLicensed(low, c);

            WorldState denied = DeniedWorld(1);
            for (int c = 1; c <= 4; c++) AssertLicensed(denied, c);

            WorldState conc4 = ConcentratedWorld(4);
            for (int c = 1; c <= 5; c++) AssertLicensed(conc4, c);   // 6 は構造的に対象外（doc 参照）

            WorldState conc6 = ConcentratedWorld(6);
            for (int c = 1; c <= 5; c++) AssertLicensed(conc6, c);   // 6 は構造的に対象外（doc 参照）
        }

        private static void ShrinkTargetEquipment(WorldState s, int slot, long divisor)
        {
            Money costBefore = Money.Zero, bookBefore = Money.Zero;
            for (int m = 0; m < Dim.Markets; m++)
            for (int g = 0; g < Dim.Gens; g++)
            {
                int k = WorldState.IdxCMG(slot, m, g);
                costBefore += s.EquipCost[k];
                bookBefore += s.Equip[k];
                s.Equip[k] = new Money(s.Equip[k].Raw / divisor);
                s.Stations[k] = new Money(s.Stations[k].Raw / divisor);   // 局の物量（r6）
                s.EquipCost[k] = new Money(s.EquipCost[k].Raw / divisor);
            }
            Money costAfter = Money.Zero, bookAfter = Money.Zero;
            for (int m = 0; m < Dim.Markets; m++)
            for (int g = 0; g < Dim.Gens; g++)
            {
                int k = WorldState.IdxCMG(slot, m, g);
                costAfter += s.EquipCost[k];
                bookAfter += s.Equip[k];
            }

            int iEquip = AccountInfo.Index(Account.A03_EquipmentCost);
            int iAccumDep = AccountInfo.Index(Account.A04_EquipmentAccumDep);
            int iCash = AccountInfo.Index(Account.A01_Cash);
            s.Accounts[WorldState.IdxCA(slot, iEquip)] = costAfter;
            s.Accounts[WorldState.IdxCA(slot, iAccumDep)] = new Money(-(costAfter.Raw - bookAfter.Raw));
            Money bookDelta = bookBefore - bookAfter;   // 減った純資産（正）を現金へ付け替え（I-1 維持）
            s.Accounts[WorldState.IdxCA(slot, iCash)] += bookDelta;
            s.Cash[slot] += bookDelta;
        }

        private static TickResult JumpToResolution(WorldState cur, EntityId player, EntityId target)
        {
            // 審査の期間は毎ティックのゾーンで決まる（申請時に固定しない・PL-9b (d)）ので、申請直後のゾーンから数えた期間では確定の期を外す。
            // 案件が審査中でなくなった最初のティックで止め、その期の結果を返す（上限は最長の TReview）
            TickResult last = null!;
            for (int i = 0; i < LawParams.TReview; i++)
            {
                last = Tick.Run(cur, Array.Empty<ICommand>());
                cur = last.Next;
                if (cur.MergerPending.Single().State != MergerState.Filed) break;
            }
            return last;
        }

        /// <summary>
        /// 対象社の発行済株式数を縮める（決済対価・申請手数料をプレイヤーの初期現金
        /// （`NewGameWorld.InitialCash` ＝ 600 億）の範囲に収める。既定の 1,200 万株のままだと
        /// 決済対価だけで 1,000 億超になり `InsufficientCash` に埋もれて分岐が読めなくなる）。
        /// **流通比率 `φ` は既定と同じ比（`FloatNum`／`FloatDen`）を保つ**（`PL-6` を割らないため）。
        /// </summary>
        private static void ShrinkTarget(WorldState s, int slot, long shares)
        {
            s.S[slot] = shares;
            long floatShares = shares * NewGameWorld.FloatNum / NewGameWorld.FloatDen;
            s.FriendlyShares[slot] = shares - floatShares;
        }

        [Fact]
        public void PT21_UnconditionalApproval_SettlesAtResolution()
        {
            WorldState w = LowConcentrationWorld(LowConcentrationSeed);
            EntityId player = w.CompaniesArr[0].Id;
            EntityId target = w.CompaniesArr[1].Id;

            TickResult r0 = Tick.Run(w, new List<ICommand> { new ApplyMergerReview(player, target) });
            Assert.Empty(r0.Rejected);
            Assert.Contains(r0.Events, e => e is LawEvent.MergerFiled);
            WorldState s1 = r0.Next;
            Assert.Single(s1.MergerPending);

            // 確定ティックへジャンプ（<see cref="JumpToResolution"/> の doc を見よ）。
            TickResult last = JumpToResolution(s1, player, target);
            WorldState cur = last.Next;

            MergerCase mc = cur.MergerPending.Single();
            _out.WriteLine($"[PT21-Approved] final state={mc.State} events="
                + string.Join(",", last.Events.Select(e => e.GetType().Name)));
            Assert.Equal(MergerState.Approved, mc.State);
            Assert.Contains(last.Events, e => e is LawEvent.MergerResolved mr && mr.Outcome == MergerOutcome.Approved);
            Assert.Contains(last.Events, e => e is LawEvent.MergerSettled);
            Assert.DoesNotContain(last.Events, e => e is LawEvent.MergerSettlementRejected);
        }

        [Fact]
        public void PT21_ConditionalApproval_ThenAccept_OrdersRemedyAndSettles()
        {
            WorldState w = ConcentratedWorld(6);
            EntityId player = w.CompaniesArr[0].Id;
            EntityId target = w.CompaniesArr[1].Id;

            TickResult r0 = Tick.Run(w, new List<ICommand> { new ApplyMergerReview(player, target) });
            Assert.Empty(r0.Rejected);
            WorldState s1 = r0.Next;

            TickResult last = JumpToResolution(s1, player, target);
            WorldState cur = last.Next;

            MergerCase mc = cur.MergerPending.Single();
            _out.WriteLine($"[PT21-Conditional] resolved state={mc.State} events="
                + string.Join(",", last.Events.Select(e => e.GetType().Name)));
            Assert.Equal(MergerState.RemedyPending, mc.State);
            Assert.Contains(last.Events,
                e => e is LawEvent.MergerResolved mr && mr.Outcome == MergerOutcome.ConditionalApproval);
            // 論点1: この時点ではまだ RemedyPlanner.Order も株式側決済も走っていない。
            Assert.DoesNotContain(last.Events, e => e is LawEvent.RemedyOrdered);
            Assert.DoesNotContain(last.Events, e => e is LawEvent.MergerSettled);

            // 受諾（C-18）。
            TickResult r2 = Tick.Run(cur, new List<ICommand> { new AcceptRemedyOrWithdraw(player, mc.Id, false) });
            Assert.Empty(r2.Rejected);
            MergerCase mc2 = r2.Next.MergerPending.Single();
            _out.WriteLine($"[PT21-Conditional] after accept state={mc2.State} events="
                + string.Join(",", r2.Events.Select(e => e.GetType().Name)));
            Assert.Equal(MergerState.Approved, mc2.State);
            Assert.Contains(r2.Events, e => e is LawEvent.RemedyOrdered);
            // seed=6 はフルパイプライン掃引でハッピーパス（`MergerSettled`）に到達することを確認済み
            // （判定記録 93 §4）。
            Assert.Contains(r2.Events, e => e is LawEvent.MergerSettled);
            Assert.DoesNotContain(r2.Events, e => e is LawEvent.MergerSettlementRejected);
        }

        [Fact]
        public void PT21_Denied_NoSettlement_NoRemedy()
        {
            WorldState w = DeniedWorld(1);
            EntityId player = w.CompaniesArr[0].Id;
            EntityId target = w.CompaniesArr[1].Id;

            TickResult r0 = Tick.Run(w, new List<ICommand> { new ApplyMergerReview(player, target) });
            Assert.Empty(r0.Rejected);
            WorldState s1 = r0.Next;

            TickResult last = JumpToResolution(s1, player, target);
            WorldState cur = last.Next;

            MergerCase mc = cur.MergerPending.Single();
            _out.WriteLine($"[PT21-Denied] state={mc.State} events="
                + string.Join(",", last.Events.Select(e => e.GetType().Name)));
            Assert.Equal(MergerState.Rejected, mc.State);
            Assert.Contains(last.Events, e => e is LawEvent.MergerResolved mr && mr.Outcome == MergerOutcome.Denied);
            Assert.DoesNotContain(last.Events, e => e is LawEvent.RemedyOrdered);
            Assert.DoesNotContain(last.Events, e => e is LawEvent.MergerSettled);

            // 不許可の案件に受諾／取り下げを打つと NotPending（取り下げも終局状態からは受け付けない）。
            TickResult r2 = Tick.Run(cur, new List<ICommand> { new AcceptRemedyOrWithdraw(player, mc.Id, true) });
            Assert.Equal(ReasonCode.MergerCaseNotPending, r2.Rejected.Single().Reason);
        }

        [Fact]
        public void E2E_ApplyMergerReview_RejectedDuringBlackoutPhase_AcceptedInFreeWindow()
        {
            EntityId player0 = LowConcentrationWorld(LowConcentrationSeed).CompaniesArr[0].Id;
            EntityId target0 = LowConcentrationWorld(LowConcentrationSeed).CompaniesArr[1].Id;

            // ── 緑: フリー区間（phase 12。準備ウィンドウ 11〜17 の内側）で受理される ──────
            WorldState free = LowConcentrationWorld(LowConcentrationSeed);
            free.Tick = new TickIndex(12);
            free.Phase = new Phase(12);
            // free.BlackoutSet は既定の全 false のまま（＝ どの事象からも塞がれていない）。

            TickResult rFree = Tick.Run(free, new List<ICommand> { new ApplyMergerReview(player0, target0) });
            _out.WriteLine($"[E2E-free] rejected={string.Join(",", rFree.Rejected.Select(r => r.Reason))}");
            Assert.Empty(rFree.Rejected);
            Assert.Contains(rFree.Events, e => e is LawEvent.MergerFiled);

            // ── 赤: ブラックアウト区間（phase 18）で拒否される ───────────────────────
            WorldState black = LowConcentrationWorld(LowConcentrationSeed);
            black.Tick = new TickIndex(18);
            black.Phase = new Phase(18);
            black.BlackoutSet[18] = true;    // 直前ティック（17）の T14 が計算済みだったと仮定

            TickResult rBlack = Tick.Run(black, new List<ICommand> { new ApplyMergerReview(player0, target0) });
            _out.WriteLine($"[E2E-black] rejected={string.Join(",", rBlack.Rejected.Select(r => r.Reason))}");
            Assert.Equal(ReasonCode.BlackoutWindow, rBlack.Rejected.Single().Reason);
            Assert.DoesNotContain(rBlack.Events, e => e is LawEvent.MergerFiled);
            Assert.Empty(rBlack.Next.MergerPending);
        }
    }
}
