using System;
using System.Collections.Generic;
using System.Text;
using Carrier.Core.Commands;
using Carrier.Core.Economy;
using Carrier.Core.Law;
using Carrier.Core.Model;
using Carrier.Core.TickPipeline;
using Xunit;
using Xunit.Abstractions;

namespace Carrier.Tests
{
    public class Ki348UsoBreachOnsetTests
    {
        private const long Seed = 20260907;
        private const int PlayerSlot = 0;

        private readonly ITestOutputHelper _o;
        public Ki348UsoBreachOnsetTests(ITestOutputHelper o) => _o = o;

        private static string TableRow(WorldState s, LawParams p)
        {
            Span<bool> designated = stackalloc bool[Dim.Markets];
            UsoRules.Designate(s, p, designated);
            var sb = new StringBuilder();
            sb.Append($"t={s.Tick.Value,2} | ");
            for (int m = 0; m < Dim.Markets; m++)
            {
                long since = s.UsoBreachSince[WorldState.IdxCM(PlayerSlot, m)].Value;
                sb.Append($"m{m}(desig={(designated[m] ? "Y" : "n")},since={since}) ");
            }
            return sb.ToString();
        }

        [Fact]
        public void NewGame_NoCommands_PlayerNeverFlaggedForUsoBreach_Through8Ticks()
        {
            WorldState s = NewGameWorld.Create(Seed, Difficulty.Standard);
            LawParams p = M3Fixture.P();
            Assert.Equal(Regime.IND, s.Regime);   // 前提（33 PL-1a）の確認

            Span<bool> designated0 = stackalloc bool[Dim.Markets];
            UsoRules.Designate(s, p, designated0);
            Assert.Equal(new[] { false, false, false, false, true, true },
                new[] { designated0[0], designated0[1], designated0[2], designated0[3], designated0[4], designated0[5] });

            var rows = new List<string> { TableRow(s, p) };
            bool anyBreach = false;
            for (int i = 0; i < 8; i++)
            {
                TickResult r = Tick.Run(s, Array.Empty<ICommand>());
                s = r.Next;
                rows.Add(TableRow(s, p));
                for (int m = 0; m < Dim.Markets; m++)
                    if (s.UsoBreachSince[WorldState.IdxCM(PlayerSlot, m)].Value != 0) anyBreach = true;
            }
            string table = string.Join(Environment.NewLine, rows);
            _o.WriteLine(table);

            Assert.False(anyBreach,
                "KI-348: 無投資の t=0..8 でどこかのマーケットに UsoBreachSince が立った。" +
                Environment.NewLine + table);
        }

        [Fact]
        public void Step_NoPresenceInDesignatedMarket_NeverSetsBreachSince()
        {
            WorldState s = M3Fixture.New(Seed);
            s.Regime = Regime.SOC;                 // n_USO > 0 を確実にする
            LawParams p = M3Fixture.P();
            M3Fixture.GrantAll(s);                  // 全社に免許（全国 1 枚。マーケット非依存）

            // 会社 0（プレイヤー）はどのマーケットにも加入者・設備を置かない（cov = 0% 一律）。
            Span<bool> designated = stackalloc bool[Dim.Markets];
            UsoRules.Designate(s, p, designated);
            int market = -1;
            for (int m = 0; m < Dim.Markets; m++) if (designated[m]) { market = m; break; }
            Assert.True(market >= 0, "前提: 少なくとも1市場がUSO指定される");

            long cov0 = s.Cov[WorldState.IdxCM(0, market)].Raw;
            Assert.Equal(0, cov0);   // 前提: presence 無し（cov = 0% < 5% 閾値）
            Assert.True(Concentration.HoldsActiveLicense(s, Concentration.IdOf(s, 0)),
                "前提: 会社0は免許を保有している（全国1枚。presenceとは無関係）");
            Assert.False(Concentration.IsPresent(s, 0, market, in PresenceRule.Default),
                "前提: 会社0はこのマーケットで presence が無い（免許保有 ∧ cov≥5% を満たさない）");

            s.Tick = new TickIndex(1);   // #96 は 0 を「未割込み」の標識に使うため t≥1 から検査（F-27）
            var ev = new EventBuffer();
            for (int i = 0; i < 10; i++)
            {
                UsoRules.Step(s, p, ev);
                s.Tick = new TickIndex(s.Tick.Value + 1);
            }

            long since = s.UsoBreachSince[WorldState.IdxCM(0, market)].Value;
            Assert.True(since == 0,
                $"presence の無いマーケットで UsoBreachSince={since}（0 でない）——" +
                "免許保有のみで義務者と誤判定している（KI-348 の欠陥そのもの）");
        }

        [Fact]
        public void Step_PresentButBelowMinimumCoverage_StillFlagsBreachAfterTwoTicks()
        {
            WorldState s = M3Fixture.New(Seed);
            s.Regime = Regime.SOC;
            LawParams p = M3Fixture.P();
            M3Fixture.GrantAll(s);

            Span<bool> designated = stackalloc bool[Dim.Markets];
            UsoRules.Designate(s, p, designated);
            int market = -1;
            for (int m = 0; m < Dim.Markets; m++) if (designated[m]) { market = m; break; }
            Assert.True(market >= 0);

            // 30%（5%閾値は超えるが60%未達）——presence はあるが未達。
            M3Fixture.SetCovBp(s, 0, market, 3000);

            Assert.True(Concentration.IsPresent(s, 0, market, in PresenceRule.Default),
                "前提: presence はある（cov≥5%かつ免許保有）");
            Assert.False(UsoRules.MeetsMinimum(s, 0, market, UsoRules.QualityTier(s, 0, market)),
                "前提: 60%未達");

            s.Tick = new TickIndex(1);
            var ev = new EventBuffer();
            UsoRules.Step(s, p, ev);                                   // 違反開始ティック（#96 セット）
            s.Tick = new TickIndex(s.Tick.Value + 1);
            UsoRules.Step(s, p, ev);                                   // 継続1ティック目（まだ未達）
            bool breachAtOneTick = HasUsoBreach(ev);
            s.Tick = new TickIndex(s.Tick.Value + 1);
            UsoRules.Step(s, p, ev);                                   // 継続2ティック目（閾値）
            bool breachAtTwoTicks = HasUsoBreach(ev);

            Assert.False(breachAtOneTick, "2ティック継続の閾値に達する前に発火してはならない");
            Assert.True(breachAtTwoTicks, "presence がある本物の未達は引き続き検知されるはず（陽性対照）");
            Assert.NotEqual(0, s.UsoBreachSince[WorldState.IdxCM(0, market)].Value);
        }

        private static bool HasUsoBreach(EventBuffer ev)
        {
            for (int i = 0; i < ev.Items.Count; i++) if (ev.Items[i] is LawEvent.UsoBreach) return true;
            return false;
        }

        [Fact]
        public void RealisticCapexIntoCore_CoreIsNeverDesignated_SinceNeverSet()
        {
            WorldState s = NewGameWorld.Create(Seed, Difficulty.Standard);
            LawParams p = M3Fixture.P();
            EntityId player = s.CompaniesArr[0].Id;
            Span<bool> designated = stackalloc bool[Dim.Markets];
            var rows = new List<string>();
            long firstSinceNonZero = 0;
            bool sawDesignatedWithPresenceBelowMinimum = false;

            for (int i = 0; i < 20; i++)
            {
                var cmds = new ICommand[] { new PlaceCapex(player, 0, 0, new Money(300_000_000L)) };
                TickResult r = Tick.Run(s, cmds);
                s = r.Next;
                UsoRules.Designate(s, p, designated);
                long cov = s.Cov[WorldState.IdxCM(0, 0)].Raw;
                long since = s.UsoBreachSince[WorldState.IdxCM(0, 0)].Value;
                rows.Add($"t={s.Tick.Value,2} covCorePct={(double)cov / Fx.OneRaw * 100:F2} designated[0]={designated[0]} sinceCore={since}");

                if (designated[0] && Concentration.IsPresent(s, 0, 0, in PresenceRule.Default)
                    && !UsoRules.MeetsMinimum(s, 0, 0, UsoRules.QualityTier(s, 0, 0)))
                    sawDesignatedWithPresenceBelowMinimum = true;
                if (firstSinceNonZero == 0 && since != 0) firstSinceNonZero = since;
            }
            string table = string.Join(Environment.NewLine, rows);
            _o.WriteLine(table);

            Assert.False(sawDesignatedWithPresenceBelowMinimum,
                "CORE が presence(5%)～60%の間で designated のままになっている（(B) 未是正）。" +
                Environment.NewLine + table);
            Assert.Equal(0L, firstSinceNonZero);
        }
    }
}
