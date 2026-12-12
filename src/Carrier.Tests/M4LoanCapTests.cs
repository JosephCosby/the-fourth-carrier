using Carrier.Core.Commands;
using Carrier.Core.Economy;
using Carrier.Core.Ledger;
using Carrier.Core.Model;
using Carrier.Core.TickPipeline;
using Xunit;

namespace Carrier.Tests
{
    public class M4LoanCapTests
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

        /// <summary>
        /// **`min(B,C)=0`・`D_max^A` 健全・`L_t=40B` という `BorrowingFrameTests` と同一の前提
        /// （`AvailableBorrowing_LtFloor_RescuesZero_WhenNormalConstraintsAreBelowIt` で
        /// `実行可能借入 = 40B` と独立に確認済み）で、実行可能借入枠 ＝ 40,000,000,000。</summary>
        private static WorldState WorldWithCap40B()
        {
            WorldState s = MinimalWorld();
            SetEquity(s, Ai1, new Money(60_000_000_000L));   // D_max^A = 60B × 3 = 180B（拘束しない）
            SetFixedAssets(s, Ai1, Money.Zero);               // D_max^C = 0
            s.Debt[Ai1] = Money.Zero;
            s.InitialCreditRemaining[Ai1] = new Money(40_000_000_000L);   // L_t = 40B が floor を決める
            return s;
        }

        [Fact]
        public void ApplyLoan_ClampsDraw_ToAvailableBorrowing_WhenRequestExceedsCap()
        {
            WorldState s = WorldWithCap40B();
            var buf = new LedgerBuffer();

            BusinessEconomy.ApplyLoan(s, buf, Ai1, new Money(100_000_000_000L), isRepay: false);   // 枠 40B を大幅に超える申込み

            Assert.Equal(new Money(40_000_000_000L), s.Debt[Ai1]);
            Assert.Equal(Money.Zero, s.InitialCreditRemaining[Ai1]);   // L_t を使い切った分だけ減る
            Assert.Equal(2, buf.Count);   // PostCash は現金脚＋相手科目脚の2仕訳
            Assert.Equal(new Money(40_000_000_000L), buf.At(0).Amount);   // 現金脚（A-01）＝ 実行額（クランプ後）
        }

        /// <summary>**陽性対照**: 申込額が枠内であれば、申込額どおり全額実行される
        /// （クランプが「常に減額する」壊れ方をしていないことの確認）。</summary>
        [Fact]
        public void ApplyLoan_ExecutesFullAmount_WhenWithinBorrowingCap()
        {
            WorldState s = WorldWithCap40B();
            var buf = new LedgerBuffer();

            BusinessEconomy.ApplyLoan(s, buf, Ai1, new Money(25_000_000_000L), isRepay: false);   // 枠 40B の内側

            Assert.Equal(new Money(25_000_000_000L), s.Debt[Ai1]);
            Assert.Equal(new Money(15_000_000_000L), s.InitialCreditRemaining[Ai1]);
            Assert.Equal(2, buf.Count);   // PostCash は現金脚＋相手科目脚の2仕訳
            Assert.Equal(new Money(25_000_000_000L), buf.At(0).Amount);   // 現金脚（A-01）＝ 申込額どおり
        }

        [Fact]
        public void ApplyLoan_NoOps_WhenAvailableBorrowingIsZero()
        {
            WorldState s = MinimalWorld();   // Equity=0・FixedAssets=0・L_t=0 → 実行可能借入 = 0
            var buf = new LedgerBuffer();

            BusinessEconomy.ApplyLoan(s, buf, Ai1, new Money(15_000_000_000L), isRepay: false);

            Assert.Equal(Money.Zero, s.Debt[Ai1]);
            Assert.Equal(Money.Zero, s.InitialCreditRemaining[Ai1]);
            Assert.Equal(0, buf.Count);
        }

        /// <summary>**回帰**: 返済経路は借入枠クランプの対象外のまま
        /// （31§6.1 L878「返済しても復活しない」・返済は `min(申込額, D_t)` のみで拘束される）。</summary>
        [Fact]
        public void ApplyLoan_RepayPath_IsUnaffectedByBorrowingCap()
        {
            WorldState s = MinimalWorld();   // 実行可能借入 = 0 の世界でも返済は影響を受けない
            s.Debt[Ai1] = new Money(10_000_000_000L);
            var buf = new LedgerBuffer();

            BusinessEconomy.ApplyLoan(s, buf, Ai1, new Money(5_000_000_000L), isRepay: true);

            Assert.Equal(new Money(5_000_000_000L), s.Debt[Ai1]);
        }

        [Fact]
        public void ProductionPipeline_HugeLoanRequest_IsClampedNotExecutedInFull()
        {
            WorldState s = M2Fixture.Create(4242L);
            Money equityBefore = BusinessEconomy.Equity(s, 0);
            Assert.True(equityBefore.Raw > 0, "前提の再確認: プレイヤーの自己資本が正であること");
            Money dMaxA = equityBefore * EconParams.DebtToEquityMultiple;   // L885 の外側の min（構造的な上界）
            Money debtBefore = s.Debt[0];
            Money huge = new Money(dMaxA.Raw * 1000);

            var (next, _, _) = M2Fixture.Step(s, new DrawOrRepayLoan(new EntityId(1), huge, IsRepay: false));

            Money drawn = next.Debt[0] - debtBefore;
            Assert.True(drawn.Raw < huge.Raw,
                $"申込額 {huge.Raw} どおり全額実行された（クランプ欠如の再発。実測増分 {drawn.Raw}）");
            Assert.True(drawn.Raw <= dMaxA.Raw,
                $"D_max^A={dMaxA.Raw} を超えて実行された（実測増分 {drawn.Raw}）");
        }
    }
}
