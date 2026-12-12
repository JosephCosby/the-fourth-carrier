using System;
using System.Linq;
using Carrier.Core.Commands;
using Carrier.Core.Economy;
using Carrier.Core.Ledger;
using Carrier.Core.Model;
using Carrier.Core.Politics;
using Carrier.Core.TickPipeline;
using Xunit;

namespace Carrier.Tests
{
    /// <summary>
    /// AI の決済の不足分と負の現金を既存の借入枠の内で借りる（PL 裁定 answer-cash の V1・answer-cash2 の W1 の 3 と W2・auction.md §2.4.3）。
    /// 入札余力 C は未使用の枠を含む（AUC-31）のに、決済は現金＋自分の保証金しか見ず、枠を当てにした入札は必ず不履行になっていた
    /// </summary>
    public sealed class AuctionSettlementBorrowTests
    {
        private const int Ai = 4;   // M3AuctionFixture の既存事業者（開放プール適格）
        private static readonly Money PClear = new Money(1_000_000);

        // 勘定の資本金と開業時の枠で、借入枠 ＝ limit を作る（AvailableBorrowing ＝ min(A, max(min(B,C), L_t)) − 負債）
        private static void GiveBorrowingFrame(WorldState s, int c, Money limit)
        {
            s.Accounts[WorldState.IdxCA(c, AccountInfo.Index(Account.E01_PaidInCapital))] = new Money(-limit.Raw);
            s.InitialCreditRemaining[c] = limit;
            s.Debt[c] = Money.Zero;
        }

        private static (WorldState s, LedgerBuffer ledger, EventBuffer ev) Settle(int w, Money cash, Money frame)
        {
            WorldState s = M3AuctionFixture.Create();
            M3AuctionFixture.MakeLot(s, PoolKind.Normal, reserve: PClear, k: Money.Zero, band: 0);
            s.Bids[w] = PClear;
            s.Cash[w] = cash;
            s.BidBondLocked[w] = AuctionBidding.Bond(AuctionParams.Default, s.Bids[w]);   // 150,000
            GiveBorrowingFrame(s, w, frame);
            var ledger = new LedgerBuffer();
            var ev = new EventBuffer();
            AuctionSettlement.Settle(s, AuctionParams.Default, band: 0, ledger, ev);
            return (s, ledger, ev);
        }

        private static long Sum(LedgerBuffer buf, int c, Account a, FsCode? fs = null)
        {
            long sum = 0;
            for (int i = 0; i < buf.Count; i++)
            {
                JournalEntry e = buf.At(i);
                if (e.Company.Value == c + 1 && e.Account == a && (fs is null || e.Fs == fs)) sum += e.Amount.Raw;
            }
            return sum;
        }

        private static long ScheduledPrincipal(WorldState s, int c)
        {
            long sum = 0;
            for (int k = 0; k < Dim.DebtScheduleLen; k++) sum += s.DebtSchedule[c * Dim.DebtScheduleLen + k].Raw;
            return sum;
        }

        // 枠の内で借りて決済すると、負債・F2 の入金・返済予定の元本の合計がどれも不足分と一致する
        [Fact]
        public void Ai_BorrowsExactlyTheShortfall_WithinTheFrame_AndWins()
        {
            var cash = new Money(500_000);
            (WorldState s, LedgerBuffer ledger, EventBuffer ev) = Settle(Ai, cash, new Money(10_000_000));
            long shortfall = PClear.Raw - cash.Raw - AuctionBidding.Bond(AuctionParams.Default, PClear).Raw;   // 350,000

            Assert.Contains(ev.Items, e => e is AuctionEvent.AuctionResult r && r.Company == new EntityId(Ai + 1));
            Assert.DoesNotContain(ev.Items, e => e is AuctionEvent.BidderSuspended bs && bs.Company == new EntityId(Ai + 1));
            Assert.Equal(shortfall, s.Debt[Ai].Raw);
            Assert.Equal(shortfall, -Sum(ledger, Ai, Account.L01_InterestBearingDebt, FsCode.F2));   // 負債は貸方（借方正では負）
            Assert.Equal(shortfall, ScheduledPrincipal(s, Ai));
        }

        // 枠でも足りなければ借りずに、従来どおり決済不能
        [Fact]
        public void Ai_DoesNotBorrow_WhenTheFrameIsShort_AndDefaults()
        {
            (WorldState s, LedgerBuffer ledger, EventBuffer ev) = Settle(Ai, new Money(500_000), new Money(349_999));
            Assert.Contains(ev.Items, e => e is AuctionEvent.BidderSuspended bs && bs.Company == new EntityId(Ai + 1));
            Assert.Equal(0, s.Debt[Ai].Raw);
            Assert.Equal(0, Sum(ledger, Ai, Account.L01_InterestBearingDebt));
        }

        // プレイヤーは決済の期に命令なしでは借りない（不足分の払い方は入札の稟議で決める）
        [Fact]
        public void Player_DoesNotBorrowAtSettlement()
        {
            const int player = 0;
            (WorldState s, LedgerBuffer ledger, EventBuffer ev) = Settle(player, new Money(500_000), new Money(10_000_000));
            Assert.Equal(0, s.Debt[player].Raw);
            Assert.Equal(0, Sum(ledger, player, Account.L01_InterestBearingDebt));
            Assert.DoesNotContain(ev.Items, e => e is AuctionEvent.AuctionResult r && r.Company == new EntityId(player + 1));
        }

        // 保証金の解放と借入が二重にならない: 決済の後の現金はちょうど 0（現金＋借入＋保証金 − 落札額）
        [Fact]
        public void Ai_BondReleaseAndBorrowing_DoNotDoubleCount()
        {
            var cash = new Money(500_000);
            (WorldState s, LedgerBuffer ledger, EventBuffer _) = Settle(Ai, cash, new Money(10_000_000));
            long cashAfter = cash.Raw + Sum(ledger, Ai, Account.A01_Cash);
            Assert.Equal(0, cashAfter);
            Assert.Equal(0, s.BidBondLocked[Ai].Raw + Sum(ledger, Ai, Account.A02_RestrictedCashBidBond));
        }

        // 現金が負になった AI は、その期の終わりに枠の内で借りて 0 に戻す（K の分割払いで現金がマイナスのまま残らない）
        [Fact]
        public void Ai_WithNegativeCash_BorrowsBackToZero_WithinTheFrame()
        {
            const long seed = 20260826;
            WorldState s = NewGameWorld.Create(seed, Difficulty.Standard);
            int c = NewGameWorld.InitialAiSlots(seed)[0];
            var ctx0 = new TickCtx { S = s.Clone(), Buf = new LedgerBuffer(), Ev = new EventBuffer(), Commands = Array.Empty<ICommand>(), VerificationHook = _ => { } };
            Tick.RunOn(ctx0);
            s = ctx0.S;
            s.InitialCreditRemaining[c] = s.Debt[c] + new Money(10_000_000_000L);   // 開業時の枠で未使用の枠を作る（D_max^A の内）
            Money frame = BusinessEconomy.AvailableBorrowing(s, c, MacroRates.Compute(s));
            Assert.True(frame.Raw > 0, $"枠 {frame.Raw}");
            Money debtBefore = s.Debt[c];
            // T12 は当期の現金移動の後の残高で見るので、現金 0 から 1 期回した期末の現金 c0 を先に測り、当期の残高がちょうど −枠/2 になるように置く（K の分割払いで現金が負になった形）
            var probe = s.Clone();
            probe.Cash[c] = Money.Zero;
            var ctxP = new TickCtx { S = probe, Buf = new LedgerBuffer(), Ev = new EventBuffer(), Commands = Array.Empty<ICommand>(), VerificationHook = _ => { } };
            Tick.RunOn(ctxP);
            Money c0 = ctxP.S.Cash[c];
            Assert.True(ctxP.S.Debt[c] <= debtBefore, "前提: 現金 0 からでは借りない");
            s.Cash[c] = new Money(-c0.Raw - frame.Raw / 2);

            var ctx = new TickCtx { S = s.Clone(), Buf = new LedgerBuffer(), Ev = new EventBuffer(), Commands = Array.Empty<ICommand>(), VerificationHook = _ => { } };
            Tick.RunOn(ctx);
            s = ctx.S;
            Assert.True(s.Cash[c].Raw >= 0, $"現金 {s.Cash[c].Raw}");
            Assert.Equal(0, s.NegStreak[c]);
            Assert.True(s.Debt[c] > debtBefore, $"負債 {debtBefore.Raw}→{s.Debt[c].Raw}");
        }

        // 期首の現金は正でも、当期の支払（落札の翌期の建設の頭金など）で負になれば、その期のうちに枠の内で借りて飢餓にしない
        // （期首の現金で見ていた頃は借りず、次の期に D_max^B ＝ 0 で枠が尽きて退出した・PL 裁定 answer-rest の 1）
        [Fact]
        public void Ai_GoingNegativeWithinTheTick_BorrowsTheSameTick()
        {
            const int c = 1;
            WorldState s = M2Fixture.Create(20260829);
            s.Cash[c] = new Money(1_000);
            s.InitialCreditRemaining[c] = s.Debt[c] + new Money(10_000_000_000L);
            s.Undrawn[c] = BusinessEconomy.AvailableBorrowing(s, c, MacroRates.Compute(s));
            Assert.True(s.Undrawn[c].Raw > 1_000_000);
            Money debtBefore = s.Debt[c];
            var x = new TickCtx { S = s, Buf = new LedgerBuffer(), Ev = new EventBuffer() };
            EconomyLedger.PostCash(x.Buf, new EntityId(c + 1), Account.A03_EquipmentCost, new Money(-1_000_000), FsCode.S1);   // 当期の設備の支払 100 万

            Tick.T12_AiBankruptcy(x);

            Assert.True(s.CompaniesArr[c].Active);
            Assert.Equal(0, s.NegStreak[c]);
            Assert.Equal(debtBefore.Raw + 999_000, s.Debt[c].Raw);
        }

        // 陰性対照: 枠が 0 なら借りず、当期の残高が負のまま 2 期続けば退出する
        [Fact]
        public void Ai_GoingNegativeWithinTheTick_WithNoFrame_ExitsAfterTwoTicks()
        {
            const int c = 1;
            WorldState s = M2Fixture.Create(20260829);
            s.Cash[c] = new Money(1_000);
            s.Undrawn[c] = Money.Zero;
            long draws = 0;
            for (int t = 0; t < 2; t++)
            {
                var x = new TickCtx { S = s, Buf = new LedgerBuffer(), Ev = new EventBuffer() };
                EconomyLedger.PostCash(x.Buf, new EntityId(c + 1), Account.A03_EquipmentCost, new Money(-1_000_000), FsCode.S1);
                Tick.T12_AiBankruptcy(x);
                draws += Sum(x.Buf, c, Account.L01_InterestBearingDebt, FsCode.F2);
            }
            Assert.False(s.CompaniesArr[c].Active);
            Assert.Equal(0, draws);   // 枠 0 では借りない（退出の清算で負債は消えるので、負債の残高でなく借入の仕訳で見る）
        }
    }
}
