using Carrier.Core.Commands;
using Carrier.Core.Ledger;
using Carrier.Core.Model;
using Carrier.Core.TickPipeline;
using Carrier.Verification;
using Xunit;

namespace Carrier.Tests
{
    /// <summary>
    /// KI-1314: I-7f のスロット生誕ティック例外（`Verify.cs`）の境界を固定する。
    /// スロット再利用（`AuctionAnnounce.ResetCompanySlotArrays`／KI-005・KI-019）で
    /// `EverPositiveOcf`／`EverPositiveEbit` が true → false になるのは、そのスロットが
    /// 新会社に切り替わった生誕ティック（`Company.EntryTick == s.Tick`）に限って正当。
    /// </summary>
    [Collection("M2")]
    public sealed class Ki1314Tests
    {
        private const int Slot = 0;

        private static WorldState MakeWorld(int tick, int entryTick)
        {
            WorldState s = M4PoolFixture.Create();
            s.Tick = new TickIndex(tick);
            Company c = s.CompaniesArr[Slot];
            c.EntryTick = new TickIndex(entryTick);
            s.CompaniesArr[Slot] = c;
            return s;
        }

        private static TickCtx CaptureWithPriorFlags(WorldState s)
        {
            var x = new TickCtx { S = s, Buf = new LedgerBuffer(), Ev = new EventBuffer() };
            M4PoolFixture.CaptureOpening(x);
            x.PrevEverPositiveOcf[Slot] = true;
            x.PrevEverPositiveEbit[Slot] = true;
            return x;
        }

        /// <summary>生誕ティック（`EntryTick == Tick`）は例外対象で I-7f を発報しない。</summary>
        [Fact]
        public void I7f_OnSlotSpawnTick_DoesNotFire()
        {
            WorldState s = MakeWorld(tick: 31, entryTick: 31);
            s.EverPositiveOcf[Slot] = false;
            s.EverPositiveEbit[Slot] = false;
            TickCtx x = CaptureWithPriorFlags(s);

            VerifyResult r = Verify.Run(x);

            Assert.False(M4PoolFixture.Has(r, "I-7f"), "生誕ティックなのに I-7f が発報した:\n" + r);
        }

        /// <summary>生誕ティックの翌ティック以降（同一スロットが使い続けられる間）は例外が効かない。</summary>
        [Fact]
        public void I7f_AfterSlotSpawnTick_StillFires()
        {
            WorldState s = MakeWorld(tick: 32, entryTick: 31);
            s.EverPositiveOcf[Slot] = false;
            s.EverPositiveEbit[Slot] = false;
            TickCtx x = CaptureWithPriorFlags(s);

            VerifyResult r = Verify.Run(x);

            Assert.True(M4PoolFixture.Has(r, "I-7f"), "生誕ティックでないのに I-7f が発報しない:\n" + r);
        }

        /// <summary>初期世界（`EntryTick == Tick == 0`）は生誕ティック扱いにしない（境界値）。</summary>
        [Fact]
        public void I7f_AtGenesisTickZero_DoesNotExempt()
        {
            WorldState s = MakeWorld(tick: 0, entryTick: 0);
            s.EverPositiveOcf[Slot] = false;
            s.EverPositiveEbit[Slot] = false;
            TickCtx x = CaptureWithPriorFlags(s);

            VerifyResult r = Verify.Run(x);

            Assert.True(M4PoolFixture.Has(r, "I-7f"), "tick=0 が生誕ティック例外に誤って乗った:\n" + r);
        }
    }
}
