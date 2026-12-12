using Carrier.Core.Economy;
using Carrier.Core.Ledger;
using Carrier.Core.Model;
using Xunit;

namespace Carrier.Tests
{
    /// <summary>
    /// 開始時の借入の返済予定（LoanAmortization.ScheduleOpeningDebt・PL 裁定 answer-pbr2 の U1・answer-cash の V2）。
    /// 予定の元本の合計 ＝ 開始時の借入残高、入金は起こさない、EstablishedStart が残高を変えても重複しない
    /// </summary>
    public sealed class OpeningDebtScheduleTests
    {
        private static long ScheduledPrincipal(WorldState s, int c)
        {
            long sum = 0;
            for (int k = 0; k < Dim.DebtScheduleLen; k++) sum += s.DebtSchedule[c * Dim.DebtScheduleLen + k].Raw;
            return sum;
        }

        private static void AssertScheduleMatchesDebt(WorldState s)
        {
            for (int c = 0; c < Dim.Companies; c++)
            {
                if (!s.CompaniesArr[c].Active) continue;
                Assert.Equal(s.Debt[c].Raw, ScheduledPrincipal(s, c));
                // 入金は起こさない: 現金の状態と A-01 の勘定が一致したまま
                Assert.Equal(s.Cash[c].Raw, s.Accounts[WorldState.IdxCA(c, AccountInfo.Index(Account.A01_Cash))].Raw);
                Assert.Equal(s.Debt[c].Raw, -s.Accounts[WorldState.IdxCA(c, AccountInfo.Index(Account.L01_InterestBearingDebt))].Raw);
            }
        }

        [Theory]
        [InlineData(1L)]
        [InlineData(777L)]
        public void NewGameWorld_SchedulesExactlyTheOpeningDebt(long seed)
            => AssertScheduleMatchesDebt(NewGameWorld.Create(seed, Difficulty.Standard));

        [Theory]
        [InlineData(1L)]
        [InlineData(950301L)]
        public void EstablishedStart_ReschedulesTheChangedDebt_WithoutDuplicates(long seed)
            => AssertScheduleMatchesDebt(EstablishedStart.CreateFromSeed(seed));
    }
}
