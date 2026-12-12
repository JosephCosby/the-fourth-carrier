using Carrier.Core.Commands;
using Carrier.Core.Economy;
using Carrier.Core.Ledger;
using Carrier.Core.Model;
using Carrier.Core.TickPipeline;
using Xunit;

namespace Carrier.Tests
{
    public class BorrowingFrameTests
    {
        private const int Ai1 = 1;

        private static WorldState MinimalWorld()
        {
            var s = new WorldState
            {
                MasterSeed = 1L,
                Tick = new TickIndex(10),
                Phase = new Phase(0),
                Difficulty = Difficulty.Standard,
                Regime = Regime.IND,
                Stage = Stage.Growth,
                NextEntityId = Dim.Companies + 1,
                CurrentGen = 0,
            };
            NewGameWorld.InitGenerations(s, 1L);
            for (int c = 0; c < Dim.Companies; c++)
            {
                s.CompaniesArr[c] = new Company
                {
                    Id = new EntityId(c + 1),
                    Kind = c == 0 ? CompanyKind.Player : CompanyKind.Ai,
                    Active = c == Ai1,
                    EntryTick = new TickIndex(0),
                };
            }
            return s;
        }

        private static void SetEquity(WorldState s, int c, Money equity)
        {
            // Equity(s,c) = -(E01+E02+E03)。E01（払込資本）に -equity を置き E02/E03=0 のまま。
            int e01 = WorldState.IdxCA(c, AccountInfo.Index(Account.E01_PaidInCapital));
            s.Accounts[e01] = -equity;
        }

        private static void SetFixedAssets(WorldState s, int c, Money fixedAssets)
        {
            // FixedAssets(s,c) = EquipmentBookValue + A05 + A06。設備を使わず A05 だけで作る。
            int a05 = WorldState.IdxCA(c, AccountInfo.Index(Account.A05_LicenseIntangible));
            s.Accounts[a05] = fixedAssets;
        }

        private static TickCtx NewCtx(WorldState s) => new TickCtx { S = s, Buf = new LedgerBuffer(), Ev = new EventBuffer() };

        // ── L885 の独立オラクル（min/max のネストのみを再計算する。AvailableBorrowing を呼ばない）──
        private static Money ExpectedAvailableBorrowing(Money equity, Money fixedAssets, Money lT, Money debt)
        {
            Money dMaxA = equity * EconParams.DebtToEquityMultiple;
            Money dMaxC = Round.Floor(fixedAssets, EconParams.CollateralNum, EconParams.CollateralDen);
            Money bc = dMaxC;                              // EverPositiveEbit=false 前提（D_max^B 適用なし）
            Money floored = Money.Max(bc, lT);
            Money cap = Money.Min(dMaxA, floored);
            return Money.Max(Money.Zero, cap - debt);
        }

        [Fact]
        public void AvailableBorrowing_LtFloor_RescuesZero_WhenNormalConstraintsAreBelowIt()
        {
            WorldState s = MinimalWorld();
            SetEquity(s, Ai1, new Money(60_000_000_000L));
            SetFixedAssets(s, Ai1, Money.Zero);
            s.Debt[Ai1] = Money.Zero;
            s.InitialCreditRemaining[Ai1] = new Money(40_000_000_000L);
            var rates = MacroRates.Compute(s);

            Money expected = ExpectedAvailableBorrowing(
                new Money(60_000_000_000L), Money.Zero, new Money(40_000_000_000L), Money.Zero);
            Assert.Equal(new Money(40_000_000_000L), expected);   // 前提の再確認（floor が効くケースであること）

            Money actual = BusinessEconomy.AvailableBorrowing(s, Ai1, rates);
            Assert.Equal(expected, actual);
            Assert.True(actual.Raw > 0, "floor 追加前は 0 になっていた症状（31 §6.1 L868-870）が解消していること");
        }

        [Fact]
        public void AvailableBorrowing_LtFloorDoesNotRescue_OnceEquityCollapsesBelowDMaxA()
        {
            WorldState s = MinimalWorld();
            SetEquity(s, Ai1, new Money(-440_000_000_000L));   // 深刻な債務超過
            SetFixedAssets(s, Ai1, Money.Zero);
            s.Debt[Ai1] = new Money(100_000_000_000L);
            s.InitialCreditRemaining[Ai1] = new Money(40_000_000_000L);   // 正のまま（AI が使い切っていない想定）
            var rates = MacroRates.Compute(s);

            Money expected = ExpectedAvailableBorrowing(
                new Money(-440_000_000_000L), Money.Zero, new Money(40_000_000_000L), new Money(100_000_000_000L));
            Assert.Equal(Money.Zero, expected);   // 前提の再確認（D_max^A が支配し 0 になるケースであること）

            Money actual = BusinessEconomy.AvailableBorrowing(s, Ai1, rates);
            Assert.Equal(Money.Zero, actual);
        }

        // economy.md §7.1 (2)・M-9: 累積 EBIT が一度正になったら D_max^B は恒久に適用。
        // EBIT_ma4 ≤ 0 に落としても B が min から外れて担保枠 C まで広がってはならない（赤字化で枠を広げる経路）。
        [Fact]
        public void AvailableBorrowing_OnceEverPositiveEbit_LossDoesNotWidenToCollateral()
        {
            WorldState s = MinimalWorld();
            SetEquity(s, Ai1, new Money(100_000_000_000L));       // D_max^A = 300B
            SetFixedAssets(s, Ai1, new Money(100_000_000_000L));  // D_max^C = 70B
            s.Debt[Ai1] = Money.Zero;
            s.InitialCreditRemaining[Ai1] = new Money(5_000_000_000L);
            s.EverPositiveEbit[Ai1] = true;
            for (int k = 0; k < Dim.EbitMa4Len; k++)
                s.EbitMa4[Ai1 * Dim.EbitMa4Len + k] = new Money(-1_000_000_000L);
            var rates = MacroRates.Compute(s);

            Assert.Equal(new Money(5_000_000_000L), BusinessEconomy.AvailableBorrowing(s, Ai1, rates));   // B = 0 → 床 L_t だけ

            s.EverPositiveEbit[Ai1] = false;   // 創業期（一度も正でない）は B を当てず C の 70B
            Assert.Equal(new Money(70_000_000_000L), BusinessEconomy.AvailableBorrowing(s, Ai1, rates));
        }

        [Fact]
        public void ApplyLoan_DecrementsInitialCreditRemaining_OnDrawOnly_FlooredAtZero()
        {
            WorldState s = MinimalWorld();
            SetEquity(s, Ai1, new Money(100_000_000_000L));       // D_max^A = 300B（系列内のどの引出しより十分大きい）
            SetFixedAssets(s, Ai1, new Money(100_000_000_000L));  // D_max^C = 70B（同上）
            s.InitialCreditRemaining[Ai1] = new Money(40_000_000_000L);
            var buf = new LedgerBuffer();

            BusinessEconomy.ApplyLoan(s, buf, Ai1, new Money(15_000_000_000L), isRepay: false);
            Assert.Equal(new Money(25_000_000_000L), s.InitialCreditRemaining[Ai1]);
            Assert.Equal(new Money(15_000_000_000L), s.Debt[Ai1]);

            BusinessEconomy.ApplyLoan(s, buf, Ai1, new Money(5_000_000_000L), isRepay: true);
            Assert.Equal(new Money(25_000_000_000L), s.InitialCreditRemaining[Ai1]);   // 返済では不変
            Assert.Equal(new Money(10_000_000_000L), s.Debt[Ai1]);

            BusinessEconomy.ApplyLoan(s, buf, Ai1, new Money(30_000_000_000L), isRepay: false);   // 残存 25B を超える引出し
            Assert.Equal(Money.Zero, s.InitialCreditRemaining[Ai1]);                              // 0 未満にはならない
            Assert.Equal(new Money(40_000_000_000L), s.Debt[Ai1]);
        }

        [Fact]
        public void T12AiBankruptcy_NeverFires_WhenUndrawnIsFrozen_EvenWithNegativeCashRepeatedly()
        {
            WorldState s = MinimalWorld();
            s.Cash[Ai1] = new Money(-1);
            s.Undrawn[Ai1] = new Money(5_767_200_000L);   // 凍結値（初期化時の値のまま。書き戻しを一度も呼ばない）

            TickCtx ctx = NewCtx(s);
            for (int i = 0; i < 5; i++) Tick.T12_AiBankruptcy(ctx);   // 5 回連続で負の現金でも Undrawn>0 のため不発火

            Assert.True(s.CompaniesArr[Ai1].Active, "Undrawn が凍結されたままだと倒産が発火しないこと（旧欠陥の再現）");
        }

        [Fact]
        public void T10ThenT12_RealWiring_FiresBankruptcy_WhenEquityHasCollapsed()
        {
            WorldState s = MinimalWorld();
            SetEquity(s, Ai1, new Money(-440_000_000_000L));
            SetFixedAssets(s, Ai1, Money.Zero);
            s.Debt[Ai1] = new Money(100_000_000_000L);
            s.InitialCreditRemaining[Ai1] = Money.Zero;   // AI（main 裁定2: L_0(AI)=0）
            s.Cash[Ai1] = new Money(-1);

            TickCtx ctx = NewCtx(s);
            Tick.T10_Funding(ctx);   // 書き戻し（実際の結線どおり）
            Assert.Equal(Money.Zero, s.Undrawn[Ai1]);   // 自己資本崩壊により 0 に到達している前提を確認
            Tick.T12_AiBankruptcy(ctx);
            Assert.True(s.CompaniesArr[Ai1].Active, "1 回目はまだ NegStreak=1 のため存続すること（前提の再確認）");

            Tick.T10_Funding(ctx);
            Tick.T12_AiBankruptcy(ctx);
            Assert.False(s.CompaniesArr[Ai1].Active, "2 ティック連続の飢餓で倒産が発火すること（本欠陥是正の核心）");
        }

        [Fact]
        public void Genesis_AiUndrawnIsPositive_AndT12DoesNotMisfire()
        {
            WorldState s = NewGameWorld.Create(20260827L, Difficulty.Standard);

            // **創世時点で在籍しない AI 枠（新規参入予約分）がある**——両ループとも在籍中の会社に限る
            // （在籍していない会社は`Active`が最初から`false`であり、それ自体は倒産判定の誤発火ではない）。
            bool[] activeAtGenesis = new bool[Dim.Companies];
            for (int c = 1; c < Dim.Companies; c++)
            {
                activeAtGenesis[c] = s.CompaniesArr[c].Active;
                if (!activeAtGenesis[c]) continue;
                Assert.True(s.Undrawn[c].Raw > 0,
                    $"c={c}: L_0(AI)=0 でも創世時点の実行可能借入は非零であること（担保・自己資本のみで正になる設計）");
            }

            TickCtx ctx = NewCtx(s);
            Tick.T12_AiBankruptcy(ctx);
            for (int c = 1; c < Dim.Companies; c++)
            {
                if (!activeAtGenesis[c]) continue;
                Assert.True(s.CompaniesArr[c].Active, $"c={c}: 創世直後に倒産判定が誤発火しないこと");
            }
        }
    }
}
