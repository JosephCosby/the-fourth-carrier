using System;
using Carrier.Core.Commands;
using Carrier.Core.Economy;
using Carrier.Core.Model;
using Carrier.Core.TickPipeline;
using Carrier.Verification;
using Xunit;

namespace Carrier.Tests
{
    public sealed class EstablishedStartTests
    {
        private const long Seed = 950301L;

        private static long Subs(WorldState s, int c)
        {
            long t = 0;
            for (int m = 0; m < Dim.Markets; m++)
                for (int g = 0; g < Dim.Segments; g++)
                    t += s.SubN[WorldState.IdxCMS(c, m, g)];
            return t;
        }

        [Fact]
        public void FourTicks_NoViolations_PlayerGrows_CfEqualsCashDelta()
        {
            WorldState s = EstablishedStart.Create(Seed, 6_840_000, new Money(610_200_000_000));
            Assert.Equal(6_840_000, Subs(s, 0));

            for (int q = 1; q <= 4; q++)
            {
                VerifyResult? captured = null;
                long cashBefore = s.Cash[0].Raw;
                var ctx = new TickCtx
                {
                    S = s.Clone(),
                    Buf = new Carrier.Core.Ledger.LedgerBuffer(),
                    Ev = new EventBuffer(),
                    Commands = Array.Empty<Carrier.Core.Commands.ICommand>(),
                    VerificationHook = c => captured = Verify.Run(c),
                };
                Tick.RunOn(ctx);
                s = ctx.S;

                Assert.NotNull(captured);
                Assert.True(captured!.Ok, "tick " + q + " violations: " + string.Join(",", System.Linq.Enumerable.Select(captured.Violations, v => v.Id)));
                if (q == 1) Assert.True(Subs(s, 0) > 0);

                Money cf = s.CfAcc[0 * Dim.CfSections + CfSectionId.Operating]
                         + s.CfAcc[0 * Dim.CfSections + CfSectionId.Investing]
                         + s.CfAcc[0 * Dim.CfSections + CfSectionId.Financing];
                Assert.Equal(s.Cash[0].Raw - cashBefore, cf.Raw);
            }
        }

        [Fact]
        public void Start_PlayerHasPreIpoShares_AiSharesUnchanged()
        {
            WorldState founding = NewGameWorld.Create(Seed, Difficulty.Standard);
            WorldState s = EstablishedStart.Create(Seed, 6_840_000, new Money(610_200_000_000));

            Assert.False(s.CompaniesArr[0].Listed);
            Assert.False(s.ListedSince.HasValue);
            Assert.Equal(20_000_000L, s.S[0]);
            Assert.Equal(s.S[0], s.FriendlyShares[0]);

            int listedAi = 0;
            for (int c = 1; c < Dim.Companies; c++)
            {
                Assert.Equal(founding.S[c], s.S[c]);
                Assert.Equal(founding.FriendlyShares[c], s.FriendlyShares[c]);
                if (!s.CompaniesArr[c].Listed) continue;
                listedAi++;
                Assert.Equal(NewGameWorld.AiListedShares, s.S[c]);
            }
            Assert.Equal(3, listedAi);
        }
    }
}
