using System;
using Carrier.Core.Commands;
using Carrier.Core.Economy;
using Carrier.Core.Model;
using Carrier.Core.TickPipeline;
using Xunit;
using Xunit.Abstractions;

namespace Carrier.Tests
{
    public sealed class KI117EquipmentGenerationAnnouncedTests
    {
        private readonly ITestOutputHelper _o;
        public KI117EquipmentGenerationAnnouncedTests(ITestOutputHelper o) { _o = o; }

        private static WorldState StepTick(WorldState s)
        {
            var ctx = new TickCtx
            {
                S = s.Clone(),
                Buf = new Carrier.Core.Ledger.LedgerBuffer(),
                Ev = new EventBuffer(),
                Commands = Array.Empty<ICommand>(),
                VerificationHook = c => { },
            };
            Tick.RunOn(ctx);
            return ctx.S;
        }

        [Fact]
        public void KI117_AnnouncedFiresExactlyOnce_BeforeAdvanced_AtTheirRespectiveTicks()
        {
            var s = NewGameWorld.Create(4242L, Difficulty.Standard);
            int ann1 = s.GenAnnTick[1].Value;
            int sw1 = s.GenSwTick[1].Value;
            Assert.True(ann1 > 0, "世代1の告知ティックが敷かれていない");
            Assert.Equal(ann1 + NewGameWorld.LAnn, sw1);

            var run = s;
            int annFireCount = 0, annFireTick = -1;
            int swFireCount = 0, swFireTick = -1;
            for (int t = 0; t < sw1 + 5; t++)
            {
                int tickBefore = run.Tick.Value;
                var ctx = new TickCtx
                {
                    S = run.Clone(),
                    Buf = new Carrier.Core.Ledger.LedgerBuffer(),
                    Ev = new EventBuffer(),
                    Commands = Array.Empty<ICommand>(),
                    VerificationHook = c => { },
                };
                Tick.RunOn(ctx);
                foreach (GameEvent ev in ctx.Ev.Items)
                {
                    if (ev is EquipmentGenerationAnnounced a)
                    {
                        annFireCount++; annFireTick = tickBefore;
                        Assert.Equal(1, a.Gen);
                    }
                    if (ev is EquipmentGenerationAdvanced adv)
                    {
                        swFireCount++; swFireTick = tickBefore;
                        Assert.Equal(1, adv.NewGen);
                    }
                }
                run = ctx.S;
            }
            _o.WriteLine($"ann1={ann1} sw1={sw1} annFireCount={annFireCount}@{annFireTick} "
                       + $"swFireCount={swFireCount}@{swFireTick}");

            Assert.Equal(1, annFireCount);
            Assert.Equal(ann1, annFireTick);
            Assert.Equal(1, swFireCount);
            Assert.Equal(sw1, swFireTick);
            Assert.True(annFireTick < swFireTick, "告知が切替より先に発火していない（KI-117の設計意図に反する）");
        }

        [Fact]
        public void KI117_AnnouncedDoesNotFire_BeforeTheAnnouncementTickIsReached()
        {
            var s = NewGameWorld.Create(4242L, Difficulty.Standard);
            int ann1 = s.GenAnnTick[1].Value;
            Assert.True(ann1 > 1, "告知ティックが小さすぎて『到達前』区間を確保できない（fixture前提の変化）");

            var run = s;
            int annFireCount = 0;
            for (int t = 0; t < ann1 - 1; t++)
            {
                run = StepTick(run);
            }
            // ここまでで `run.Tick.Value == ann1 - 1`（告知ティックにまだ到達していない）はずである。
            Assert.Equal(ann1 - 1, run.Tick.Value);

            var ctx = new TickCtx
            {
                S = run.Clone(),
                Buf = new Carrier.Core.Ledger.LedgerBuffer(),
                Ev = new EventBuffer(),
                Commands = Array.Empty<ICommand>(),
                VerificationHook = c => { },
            };
            // この1ティックはまだ `ann1 - 1 == GenAnnTick[1]` を満たさない（`ann1 - 1 < ann1`）。
            Tick.RunOn(ctx);
            foreach (GameEvent ev in ctx.Ev.Items)
                if (ev is EquipmentGenerationAnnounced) annFireCount++;
            Assert.Equal(0, annFireCount);
        }
    }
}
