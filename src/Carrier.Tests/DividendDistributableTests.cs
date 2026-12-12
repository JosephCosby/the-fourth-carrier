using Carrier.Core.Commands;
using Carrier.Core.Economy;
using Carrier.Core.Ledger;
using Carrier.Core.Model;
using Carrier.Core.TickPipeline;
using Xunit;

namespace Carrier.Tests
{
    /// <summary>会社法 461 条・458 条: プレイヤーの配当は分配可能額（E-02 − 自己株式・純資産 − 下限の小さい方）まで。上場を問わない。</summary>
    public class DividendDistributableTests
    {
        private const long Seed = 20260826;

        private static int Idx(int c, Account a) => WorldState.IdxCA(c, AccountInfo.Index(a));

        private static void SetRetained(WorldState s, int c, Money retained)
        {
            Money old = -s.Accounts[Idx(c, Account.E02_RetainedEarnings)];
            s.Accounts[Idx(c, Account.E02_RetainedEarnings)] = -retained;
            s.Accounts[Idx(c, Account.E01_PaidInCapital)] += retained - old;   // 純資産を変えない
        }

        private static TickCtx NewCtx(WorldState s, params ICommand[] cmds) =>
            new TickCtx { S = s, Buf = new LedgerBuffer(), Ev = new EventBuffer(), Commands = cmds };

        [Fact]
        public void Distributable_IsZero_AtStart_BecauseRetainedEarningsAreZero()
        {
            WorldState s = NewGameWorld.Create(Seed, Difficulty.Standard);
            Assert.Equal(Money.Zero, BusinessEconomy.DistributableAmount(s, 0));
        }

        [Fact]
        public void UnlistedPlayer_WithNoRetainedEarnings_IsRejected_EvenWithCash()
        {
            WorldState s = NewGameWorld.Create(Seed, Difficulty.Standard);
            Assert.False(s.CompaniesArr[0].Listed);
            Assert.True(s.Cash[0].Raw > 1_000_000);

            var ctx = NewCtx(s, new DeclareDividend(new EntityId(1), new Money(1_000_000)));
            Tick.T1a_ApplyCommands(ctx);

            Assert.Equal(Money.Zero, ctx.DividendsByCompany[0]);
            Assert.Equal(ReasonCode.DividendNoDistributable, Assert.Single(ctx.Rejected).Reason);
            Assert.Equal(0, ctx.Buf.Count);
        }

        [Fact]
        public void UnlistedPlayer_IsReducedToDistributable_AcrossCommandsInOneTick()
        {
            WorldState s = NewGameWorld.Create(Seed, Difficulty.Standard);
            SetRetained(s, 0, new Money(3_000_000));

            var ctx = NewCtx(s,
                new DeclareDividend(new EntityId(1), new Money(2_000_000)),
                new DeclareDividend(new EntityId(1), new Money(2_000_000)));
            Tick.T1a_ApplyCommands(ctx);

            Assert.Equal(3_000_000, ctx.DividendsByCompany[0].Raw);
            Assert.Empty(ctx.Rejected);
        }

        [Fact]
        public void NetAssetsFloor_Binds_WhenPaidInCapitalIsSmall()
        {
            WorldState s = NewGameWorld.Create(Seed, Difficulty.Standard);
            Money equity = BusinessEconomy.Equity(s, 0);
            // 純資産 ＝ 下限 ＋ 1,000 CU。そのうち利益剰余金は純資産の全額 ⇒ 下限の側で 1,000 CU に止まる
            s.Accounts[Idx(0, Account.E01_PaidInCapital)] = Money.Zero;
            s.Accounts[Idx(0, Account.E02_RetainedEarnings)] = -(new Money(BusinessEconomy.NetAssetsFloorCu + 1_000));
            s.Accounts[Idx(0, Account.A01_Cash)] -= equity - new Money(BusinessEconomy.NetAssetsFloorCu + 1_000);

            Assert.Equal(1_000, BusinessEconomy.DistributableAmount(s, 0).Raw);
        }

    }
}
