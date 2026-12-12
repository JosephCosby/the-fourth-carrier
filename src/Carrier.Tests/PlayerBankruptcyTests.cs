using System;
using Carrier.Core.Commands;
using Carrier.Core.Economy;
using Carrier.Core.Ledger;
using Carrier.Core.Model;
using Carrier.Core.TickPipeline;
using Xunit;

namespace Carrier.Tests
{
    /// <summary>自社の倒産の数え（economy.md §6.1「自社の倒産」）: 借入枠を全部使っても現金が負の期が 2 期続いたら倒産、1 期目は予告。
    /// 自社は命令なしには借りず、退出も清算もしない（終わりは画面と通しの側）</summary>
    public class PlayerBankruptcyTests
    {
        private const int Player = 0;

        // 自社の現金が負で、借入枠の残りが 0 の小さな世界（Ki045 と同じく B/S を釣り合わせる）
        private static WorldState Starved(long cash)
        {
            WorldState s = WorldState.CreateMinimal(masterSeed: 1);
            int iCash = AccountInfo.Index(Account.A01_Cash);
            int iRetained = AccountInfo.Index(Account.E02_RetainedEarnings);
            long delta = cash - s.Cash[Player].Raw;
            s.Cash[Player] = new Money(cash);
            s.Accounts[WorldState.IdxCA(Player, iCash)] = s.Accounts[WorldState.IdxCA(Player, iCash)] + new Money(delta);
            s.Retained[Player] = s.Retained[Player] + new Money(delta);
            s.Accounts[WorldState.IdxCA(Player, iRetained)] = s.Accounts[WorldState.IdxCA(Player, iRetained)] - new Money(delta);
            s.Undrawn[Player] = Money.Zero;
            return s;
        }

        [Fact]
        public void FirstStarvedTick_IsAWarning_TheSecondIsBankruptcy_AndThePlayerNeitherBorrowsNorExits()
        {
            WorldState s = Starved(-1_000_000);
            Assert.True(s.CompaniesArr[Player].Active, "前提: 自社が動いている");
            long debt = s.Debt[Player].Raw;

            WorldState t1 = Tick.Run(s, Array.Empty<ICommand>()).Next;
            Assert.Equal(1, t1.NegStreak[Player]);
            Assert.True(BusinessEconomy.PlayerBankruptcyWarned(t1));
            Assert.False(BusinessEconomy.PlayerBankrupt(t1));

            WorldState t2 = Tick.Run(t1, Array.Empty<ICommand>()).Next;
            Assert.Equal(Tick.BankruptcyStreak, t2.NegStreak[Player]);
            Assert.True(BusinessEconomy.PlayerBankrupt(t2));
            Assert.False(BusinessEconomy.PlayerBankruptcyWarned(t2));
            Assert.True(t2.CompaniesArr[Player].Active, "自社は退出しない（終わりは画面と通しの側）");
            Assert.Equal(debt, t2.Debt[Player].Raw);   // 命令なしには借りない
        }

        [Fact]
        public void TheStreak_ResetsWhenCashRecovers()
        {
            WorldState s = Starved(-1_000_000);
            WorldState t1 = Tick.Run(s, Array.Empty<ICommand>()).Next;
            Assert.Equal(1, t1.NegStreak[Player]);
            WorldState healed = Starved(1_000_000_000);
            healed.NegStreak[Player] = 1;
            WorldState t2 = Tick.Run(healed, Array.Empty<ICommand>()).Next;
            Assert.Equal(0, t2.NegStreak[Player]);
            Assert.False(BusinessEconomy.PlayerBankruptcyWarned(t2));
        }
    }
}
