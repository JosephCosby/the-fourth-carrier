using System;
using Carrier.Core.Commands;
using Carrier.Core.Economy;
using Carrier.Core.Law;
using Carrier.Core.Model;
using Carrier.Core.Politics;
using Carrier.Core.TickPipeline;
using Xunit;

namespace Carrier.Tests
{
    public class BlackoutEventContributionTests
    {
        // ══ 事象①: RegulatoryBlackout ═══════════════════════════════════════════

        [Fact]
        public void RegulatoryBlackout_MarksHalfWidthAroundSlotTick()
        {
            WorldState s = M4PoolFixture.Create();
            s.RulingActive.Add(new RulingCase { Id = new EntityId(9001), SlotTick = new TickIndex(10) });

            var set = new bool[Dim.BlackoutLen];
            RegulatoryBlackout.Contribute(set, s);

            Assert.True(set[9]); Assert.True(set[10]); Assert.True(set[11]);
            Assert.False(set[8]); Assert.False(set[12]);
        }

        [Fact]
        public void RegulatoryBlackout_WrapsAroundPeriod()
        {
            WorldState s = M4PoolFixture.Create();
            s.RulingActive.Add(new RulingCase { Id = new EntityId(9002), SlotTick = new TickIndex(0) });

            var set = new bool[Dim.BlackoutLen];
            RegulatoryBlackout.Contribute(set, s);

            Assert.True(set[19]); Assert.True(set[0]); Assert.True(set[1]);
        }

        [Fact]
        public void RegulatoryBlackout_NoActiveCase_ContributesNothing()
        {
            WorldState s = M4PoolFixture.Create();
            var set = new bool[Dim.BlackoutLen];
            RegulatoryBlackout.Contribute(set, s);
            Assert.DoesNotContain(true, set);
        }

        // ══ 事象②: AntitrustBlackout ════════════════════════════════════════════

        [Fact]
        public void AntitrustBlackout_MarksHalfWidthAroundResolveTick_ForFiledCase()
        {
            WorldState s = M4PoolFixture.Create();
            s.Tick = new TickIndex(5);
            EntityId target = s.CompaniesArr[1].Id;
            var mc = new MergerCase
            {
                Id = new EntityId(9101), Target = target, ApplyTick = new TickIndex(5),
                State = MergerState.Filed,
            };
            s.MergerPending.Add(mc);
            TickIndex resolveAt = Antitrust.ResolveTick(s, in mc, in PresenceRule.Default);

            var set = new bool[Dim.BlackoutLen];
            AntitrustBlackout.Contribute(set, s);

            Assert.True(set[(resolveAt.Value - 1 + Dim.BlackoutLen) % Dim.BlackoutLen]);
            Assert.True(set[resolveAt.Value % Dim.BlackoutLen]);
            Assert.True(set[(resolveAt.Value + 1) % Dim.BlackoutLen]);
        }

        /// <summary>
        /// **回帰**: `RemedyPending`（結果は既に確定済み）は事象②の対象外 —— 対象に含めると
        /// `Antitrust.ResolveTick` が現在の集中度で再分類した「昔の確定ティック」を毎ティック
        /// 再計算し続け、プレイヤーが受諾／取り下げを選ぶまで無期限にブラックアウトが居座る
        /// （§1.1 行②は「結果」＝ 点イベントであり期間ではない）。
        /// </summary>
        [Fact]
        public void AntitrustBlackout_RemedyPendingCase_DoesNotContribute()
        {
            WorldState s = M4PoolFixture.Create();
            s.Tick = new TickIndex(500);   // 申請からとうに時間が経過した想定
            EntityId target = s.CompaniesArr[1].Id;
            s.MergerPending.Add(new MergerCase
            {
                Id = new EntityId(9102), Target = target, ApplyTick = new TickIndex(5),
                State = MergerState.RemedyPending,
            });

            var set = new bool[Dim.BlackoutLen];
            AntitrustBlackout.Contribute(set, s);
            Assert.DoesNotContain(true, set);
        }

        [Fact]
        public void AntitrustBlackout_ApprovedOrWithdrawnCase_DoesNotContribute()
        {
            WorldState s = M4PoolFixture.Create();
            s.Tick = new TickIndex(9);
            EntityId target = s.CompaniesArr[1].Id;
            s.MergerPending.Add(new MergerCase
            {
                Id = new EntityId(9103), Target = target, ApplyTick = new TickIndex(5),
                State = MergerState.Approved,
            });
            s.MergerPending.Add(new MergerCase
            {
                Id = new EntityId(9104), Target = target, ApplyTick = new TickIndex(5),
                State = MergerState.Withdrawn,
            });

            var set = new bool[Dim.BlackoutLen];
            AntitrustBlackout.Contribute(set, s);
            Assert.DoesNotContain(true, set);
        }

        // ══ 事象⑤: GenerationBlackout ═══════════════════════════════════════════

        [Fact]
        public void GenerationBlackout_MarksHalfWidthAroundAnnounceTick_WithinLookahead()
        {
            WorldState s = M4PoolFixture.Create();
            s.Tick = new TickIndex(20);
            s.GenAnnTick[1] = new TickIndex(37);   // now から 17 ティック先（先読み 20 ティック以内）

            var set = new bool[Dim.BlackoutLen];
            GenerationBlackout.Contribute(set, s);

            Assert.True(set[16]); Assert.True(set[17]); Assert.True(set[18]);
        }

        /// <summary>ジェネレーション 0（初代）は告知が無い（センチネル値 0 ＝ 未設定）。</summary>
        [Fact]
        public void GenerationBlackout_Gen0Sentinel_DoesNotMarkPhaseZero()
        {
            WorldState s = M4PoolFixture.Create();
            s.Tick = new TickIndex(0);
            // s.GenAnnTick はすべて既定値 0（未設定）のまま。

            var set = new bool[Dim.BlackoutLen];
            GenerationBlackout.Contribute(set, s);
            Assert.DoesNotContain(true, set);
        }

        /// <summary>
        /// **回帰**: 告知ティックが「今」から遠い過去（20 ティックより前）の場合は寄与しない ——
        /// 世代交代は一度きりの事象であり、`ann mod 20` の位相を毎周期・恒久的に塗ってはならない
        /// （選挙・オークションの固定位相事象とは異なる）。
        /// </summary>
        [Fact]
        public void GenerationBlackout_AnnounceTickFarInThePast_DoesNotContribute()
        {
            WorldState s = M4PoolFixture.Create();
            s.GenAnnTick[1] = new TickIndex(37);
            s.Tick = new TickIndex(100);   // 37 から 63 ティック後（先読み・尾のいずれにも掛からない）

            var set = new bool[Dim.BlackoutLen];
            GenerationBlackout.Contribute(set, s);
            Assert.DoesNotContain(true, set);
        }

        [Fact]
        public void GenerationBlackout_AnnounceTickFarInTheFuture_DoesNotContributeYet()
        {
            WorldState s = M4PoolFixture.Create();
            s.GenAnnTick[1] = new TickIndex(200);
            s.Tick = new TickIndex(0);     // 200 は先読み地平（0..19）の外

            var set = new bool[Dim.BlackoutLen];
            GenerationBlackout.Contribute(set, s);
            Assert.DoesNotContain(true, set);
        }

        [Fact]
        public void Blackout_CGenLoShift_Seed20260825_NoLongerViolatesFR847()
        {
            WorldState s = NewGameWorld.Create(20260825L, Difficulty.Standard);

            // (a) サンプリング水準 —— 全世代の告知位相がリテラルの [10,18] の外側にあること。
            //     **定数を経由しない**リテラル比較にしてある（`GenPhaseForbiddenLo`／`Hi` を
            //     一時的に書き換える検出力実験でも、この行自体が定数に追従して緑のままに
            //     ならないようにするため）。
            for (int g = 1; g < Dim.Gens; g++)
            {
                int phase = s.GenAnnTick[g].Value % NewGameWorld.AuctionCycle;
                Assert.True(phase < 10 || phase > 18,
                    $"g={g}: 告知位相 {phase} が C-GEN 禁止帯 [10,18] のリテラル範囲に入っている"
                    + "（seed=20260825）");
            }

            // (b) 効果水準 —— 107 が発見した実際の破れ（t=11 の FR-847）が実走で再現しないこと。
            //     `Carrier.Tests.TestBootstrap`（`[ModuleInitializer]`）が全数の前に
            //     `Verify.Install()` を済ませているため、2 引数の `Tick.Run` は既定の検証フック
            //     （`Verify.Hook`）を通す ⇒ FR-847 違反があれば自動的に
            //     `InvariantViolationException` として観測できる（例外が飛ばずに 18 ティックを
            //     走り切れば緑）。
            for (int t = 0; t < 18; t++)
            {
                TickResult r = Tick.Run(s, Array.Empty<ICommand>());
                s = r.Next;
            }
        }
    }
}
