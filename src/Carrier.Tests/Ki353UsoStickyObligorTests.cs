using Carrier.Core.Commands;
using Carrier.Core.Law;
using Carrier.Core.Model;
using Xunit;
using Xunit.Abstractions;

namespace Carrier.Tests
{
    public class Ki353UsoStickyObligorTests
    {
        private readonly ITestOutputHelper _o;
        public Ki353UsoStickyObligorTests(ITestOutputHelper o) => _o = o;

        private const long Seed = 20260907;

        /// <summary>会社 0（プレイヤー）に免許を与え、USO 指定市場を 1 つ選んで返す。</summary>
        private static (WorldState s, LawParams p, int m) DesignatedWorldWithLicense()
        {
            WorldState s = M3Fixture.New(Seed);
            s.Regime = Regime.SOC;      // n_USO = 3（指定 3 市場＋非指定 3 市場を確実に残す。`Designate` は人口・売上を読まない）
            LawParams p = M3Fixture.P();
            M3Fixture.GrantAll(s);
            System.Span<bool> designated = stackalloc bool[Dim.Markets];
            UsoRules.Designate(s, p, designated);
            int m = -1;
            for (int mm = 0; mm < Dim.Markets; mm++) if (designated[mm]) { m = mm; break; }
            Assert.True(m >= 0, "前提: 少なくとも1市場がUSO指定される");
            return (s, p, m);
        }

        /// <summary>
        /// ★**spawn 条件 (a)**★ presence（cov≥5%）を失っても `since` は 0 へ戻らず粘着し、
        /// `HasUnresolvedBreach` が真であり続け、`RulingEngine.OpenConditionMet` の条件 2 も真になる
        /// （0〜5% 帯まで cov が減耗した局面。設備の減耗・売却いずれで到達しても同じ状態）。
        /// </summary>
        [Fact]
        public void PresenceLostAfterBreachBegins_SinceStaysSticky_UnresolvedBreachAndRulingCondition2StayTrue()
        {
            (WorldState s, LawParams p, int m) = DesignatedWorldWithLicense();
            int k = WorldState.IdxCM(0, m);

            // t=1: presence あり（cov=10%≥5%）だが 60% 未達 ⇒ isObligor=true（presence 経由）・since セット。
            M3Fixture.SetCovBp(s, 0, m, 1_000);
            s.Tick = new TickIndex(1);
            var ev = new EventBuffer();
            UsoRules.Step(s, p, ev);
            Assert.NotEqual(0, s.UsoBreachSince[k].Value);
            int since = s.UsoBreachSince[k].Value;

            // t=2: 継続 1 ティック目（まだ2ティック未満）。
            s.Tick = new TickIndex(2);
            UsoRules.Step(s, p, ev);
            Assert.Equal(0, M3Fixture.CountEvents<LawEvent.UsoBreach>(ev));

            // t=3: presence を失う（cov を 0〜5% 帯まで落とす。減耗・売却いずれの経路でも同じ状態）。
            M3Fixture.SetCovBp(s, 0, m, 200);   // 2%（0% より大きく 5% 未満）
            Assert.False(Concentration.IsPresent(s, 0, m, in PresenceRule.Default), "前提: presence を失っている");
            s.Tick = new TickIndex(3);
            UsoRules.Step(s, p, ev);

            _o.WriteLine($"[KI-353 §1 実測] presence 喪失後の since={s.UsoBreachSince[k].Value}"
                       + $"（開始時 {since}）・UsoBreach 件数={M3Fixture.CountEvents<LawEvent.UsoBreach>(ev)}");

            Assert.NotEqual(0, s.UsoBreachSince[k].Value);
            Assert.Equal(since, s.UsoBreachSince[k].Value);   // 値そのものも変わらない（新規開始と混同しない）

            // ★HasUnresolvedBreach が真（elapsed = 3-1 = 2 ≥ UsoBreachTicks）。
            License lic = FindLicense(s, M3Fixture.Id(s, 0));
            Assert.True(SanctionLadder.HasUnresolvedBreach(s, in lic));

            // ★RulingEngine 条件 2 も真（player=0 の since が非0）。他条件は混入しない
            //   （マイルストーン期限は t=8+・世論/ロビイングは初期値で不成立）。
            Assert.True(RulingEngine.OpenConditionMet(s, p));
        }

        /// <summary>
        /// 対照: presence を一度も獲得していない（`since` が一度も立っていない）会社は、
        /// 粘着の対象にならない——`since` が既に 0 のまま非義務者として扱われる。
        /// </summary>
        [Fact]
        public void NeverObtainedPresence_NoStickySince_StaysNonObligor()
        {
            (WorldState s, LawParams p, int m) = DesignatedWorldWithLicense();
            int k = WorldState.IdxCM(0, m);
            M3Fixture.SetCovBp(s, 0, m, 200);   // 最初から 2%（presence 無し）
            s.Tick = new TickIndex(1);
            var ev = new EventBuffer();
            UsoRules.Step(s, p, ev);

            Assert.Equal(0, s.UsoBreachSince[k].Value);
        }

        /// <summary>
        /// 終端 1: `designated` を失えば（USO 対象から外れれば）粘着した `since` も 0 へ戻る。
        /// </summary>
        [Fact]
        public void DesignationLost_ClearsStickySince()
        {
            (WorldState s, LawParams p, int m) = DesignatedWorldWithLicense();
            int k = WorldState.IdxCM(0, m);
            M3Fixture.SetCovBp(s, 0, m, 1_000);
            s.Tick = new TickIndex(1);
            var ev = new EventBuffer();
            UsoRules.Step(s, p, ev);
            Assert.NotEqual(0, s.UsoBreachSince[k].Value);

            // レジームを LIB へ切り替える ＝ n_USO = 0 ＝ どの市場も指定されなくなる。
            s.Regime = Regime.LIB;
            s.Tick = new TickIndex(2);
            UsoRules.Step(s, p, ev);

            Assert.Equal(0, s.UsoBreachSince[k].Value);
        }

        /// <summary>終端 2: `MeetsMinimum`（cov≥60%）へ回復すれば粘着した `since` も 0 へ戻る。</summary>
        [Fact]
        public void ComplianceRecovered_ClearsStickySince()
        {
            (WorldState s, LawParams p, int m) = DesignatedWorldWithLicense();
            int k = WorldState.IdxCM(0, m);
            M3Fixture.SetCovBp(s, 0, m, 1_000);
            s.Tick = new TickIndex(1);
            var ev = new EventBuffer();
            UsoRules.Step(s, p, ev);
            Assert.NotEqual(0, s.UsoBreachSince[k].Value);

            M3Fixture.SetCovBp(s, 0, m, 6_500);                       // 65% ≥ 60%
            M3Fixture.SetEquip(s, 0, m, 2, 1, 1);                     // 品質ティア 2（MeetsMinimum の両方の条件）
            s.Tick = new TickIndex(2);
            UsoRules.Step(s, p, ev);

            Assert.Equal(0, s.UsoBreachSince[k].Value);
        }

        private static License FindLicense(WorldState s, EntityId holder)
        {
            for (int i = 0; i < s.Licenses.Count; i++)
                if (s.Licenses[i].Holder == holder) return s.Licenses[i];
            Assert.Fail("前提: 会社の免許が見つからない");
            return default;
        }
    }
}
