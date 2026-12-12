using Carrier.Core.Economy;
using Carrier.Core.Ledger;
using Carrier.Core.Model;
using Xunit;

namespace Carrier.Tests
{
    /// <summary>KI-002: AI 初期 B/S から免許分 ψ・IC（A-05）が消えていた
    /// （`NewGameWorld.Create` が設備分 (1-ψ)% だけを A-03 へ計上し、残り ψ% を捨てていた）。
    /// 是正後は A-05 に ψ・IC が計上され、t=0 の試算表が引き続き 0 で閉じることを固定する。</summary>
    public class Ki002InitialBsTests
    {
        private const long Seed = 20260908;

        [Fact]
        public void AiInitialBalanceSheet_BooksLicenseIntangible_AndTrialBalanceStaysZero()
        {
            WorldState s = NewGameWorld.Create(Seed, Difficulty.Standard);
            int[] aiSlots = NewGameWorld.InitialAiSlots(Seed);

            int iLic = AccountInfo.Index(Account.A05_LicenseIntangible);
            foreach (int c in aiSlots)
            {
                Money license = s.Accounts[WorldState.IdxCA(c, iLic)];
                Assert.True(license.Raw > 0, $"company={c} A-05（免許無形資産）が計上されていない");

                Money trial = Money.Zero;
                for (int a = 0; a < Dim.Accounts; a++) trial += s.Accounts[WorldState.IdxCA(c, a)];
                Assert.Equal(0L, trial.Raw);
            }
        }
    }
}
