using System;
using System.Collections.Generic;
using System.Linq;
using Carrier.Core.Commands;
using Carrier.Core.Economy;
using Carrier.Core.Lessons;
using Carrier.Core.Model;
using Carrier.Core.Politics;
using Carrier.Core.TickPipeline;
using Carrier.Persistence;
using Xunit;
using Xunit.Abstractions;

namespace Carrier.Tests
{
    /// <summary>
    /// **`G-3` 教育機構のコア側検査**（判定記録 99）。
    ///
    /// `Carrier.Tests` は `Carrier.Shell.Runtime` を参照しない（既定の規律）ため、
    /// ここでは <see cref="Lessons.ShouldPresent"/>／<see cref="Lessons.IsUnlocked"/>（純関数）と
    /// <see cref="ILessonLog"/>（`Carrier.Core.Lessons.LessonLog`）だけを直接叩く。
    /// `GameSession` 経由（`SC-02` の enqueue・feed 観測）の検査は `Carrier.Shell.Ui.Tests` 側にある。
    /// </summary>
    public class LessonsTests
    {
        private readonly ITestOutputHelper _o;
        public LessonsTests(ITestOutputHelper o) => _o = o;

        private const long Seed = 20260826;

        // ── 表そのものの整合性 ──────────────────────────────────────────────

        [Fact]
        public void Table_Has21EntriesWithSequentialIds()
        {
            Assert.Equal(21, Lessons.Table.Count);
            for (int i = 0; i < 21; i++) Assert.Equal(i, Lessons.Table[i].Id);
        }

        /// <summary>`docs/core/game-design.md` §10.3: M-A 11 件／M-B 6 件／M-C 3 件／M-D 1 件 ＝ 21 件。</summary>
        [Fact]
        public void Table_MilestoneCounts_MatchGameDesign()
        {
            var counts = new Dictionary<LessonMilestone, int>();
            foreach (LessonInfo info in Lessons.Table)
                counts[info.Milestone] = counts.GetValueOrDefault(info.Milestone) + 1;
            Assert.Equal(11, counts[LessonMilestone.MA]);
            Assert.Equal(6, counts[LessonMilestone.MB]);
            Assert.Equal(3, counts[LessonMilestone.MC]);
            Assert.Equal(1, counts[LessonMilestone.MD]);
        }

        /// <summary>L-DEL-2（項目 6 と同じ「委任禁止」系統）だけが How カードを持たない（`docs/core/game-design.md` §10.2）。</summary>
        [Fact]
        public void Table_OnlyLDel2_HasNoHowCard()
        {
            for (int i = 0; i < Lessons.Table.Count; i++)
            {
                if (i == Lessons.LDel2) Assert.Null(Lessons.Table[i].HowLocKey);
                else Assert.NotNull(Lessons.Table[i].HowLocKey);
            }
        }

        // ── トリガの決定性 ──────────────────────────────────────────────────

        [Fact]
        public void ShouldPresent_IsDeterministic_SameStateTwice()
        {
            WorldState s = NewGameWorld.Create(Seed, Difficulty.Standard);
            for (int i = 0; i < Lessons.Table.Count; i++)
                Assert.Equal(Lessons.ShouldPresent(s, i), Lessons.ShouldPresent(s, i));
        }

        [Fact]
        public void LDel_Trigger_IsOffBeforeT3_OnFromT3()
        {
            WorldState s = NewGameWorld.Create(Seed, Difficulty.Standard);
            s.Tick = new TickIndex(2);
            Assert.False(Lessons.ShouldPresent(s, Lessons.LDel));
            s.Tick = new TickIndex(3);
            Assert.True(Lessons.ShouldPresent(s, Lessons.LDel));
        }

        [Fact]
        public void LDel2_Trigger_OnlyFollowsTheUiTransientFlag_IgnoringWorldStateEntirely()
        {
            WorldState s = NewGameWorld.Create(Seed, Difficulty.Standard);
            s.LessonRead[Lessons.LDel] = true;   // 既読にしても
            s.DelegationOn[0] = true;            // 何を触っても
            Assert.False(Lessons.ShouldPresent(s, Lessons.LDel2, lDelWhyOpened: false));
            Assert.True(Lessons.ShouldPresent(s, Lessons.LDel2, lDelWhyOpened: true));
        }

        [Fact]
        public void LEvt_Trigger_OffWithNoMinorEvents_OnAfterFirst()
        {
            WorldState s = NewGameWorld.Create(Seed, Difficulty.Standard);
            Assert.False(Lessons.ShouldPresent(s, Lessons.LEvt));
            s.MinorEventLog.Add(new MinorEvent
            { Id = new EntityId(1), Kind = MinorEventKind.Complaint, Target = new EntityId(1), RaisedTick = s.Tick, Resolved = false });
            Assert.True(Lessons.ShouldPresent(s, Lessons.LEvt));
        }

        [Fact]
        public void LReg_Trigger_RequiresSpecificallyARegulatoryInquiry_NotAnyMinorEvent()
        {
            WorldState s = NewGameWorld.Create(Seed, Difficulty.Standard);
            s.MinorEventLog.Add(new MinorEvent
            { Id = new EntityId(1), Kind = MinorEventKind.Complaint, Target = new EntityId(1), RaisedTick = s.Tick, Resolved = false });
            Assert.False(Lessons.ShouldPresent(s, Lessons.LReg));   // 小粒事象はあるが規制照会ではない
            s.MinorEventLog.Add(new MinorEvent
            { Id = new EntityId(2), Kind = MinorEventKind.RegulatoryInquiry, Target = new EntityId(1), RaisedTick = s.Tick, Resolved = false });
            Assert.True(Lessons.ShouldPresent(s, Lessons.LReg));
        }

        [Theory]
        [InlineData(Lessons.LIpo)] [InlineData(Lessons.LEq)] [InlineData(Lessons.LCap)]
        [InlineData(Lessons.LBo)] [InlineData(Lessons.LGb)] [InlineData(Lessons.LLob)]
        public void MbLessons_Trigger_OffAtFounding_OnAtGrowth(int lessonIndex)
        {
            WorldState s = NewGameWorld.Create(Seed, Difficulty.Standard);
            s.Stage = Stage.Founding;
            Assert.False(Lessons.ShouldPresent(s, lessonIndex));
            s.Stage = Stage.Growth;
            Assert.True(Lessons.ShouldPresent(s, lessonIndex));
        }

        [Theory]
        [InlineData(Lessons.LMa)] [InlineData(Lessons.LAt)] [InlineData(Lessons.LAcc)]
        public void McLessons_Trigger_OffAtGrowth_OnAtNational(int lessonIndex)
        {
            WorldState s = NewGameWorld.Create(Seed, Difficulty.Standard);
            s.Stage = Stage.Growth;
            Assert.False(Lessons.ShouldPresent(s, lessonIndex));
            s.Stage = Stage.National;
            Assert.True(Lessons.ShouldPresent(s, lessonIndex));
        }

        [Fact]
        public void LGen_Trigger_OffBeforeFirstAnnounceTick_OnFromIt()
        {
            WorldState s = NewGameWorld.Create(Seed, Difficulty.Standard);
            int annTick = s.GenAnnTick[1].Value;
            Assert.True(annTick > 0);   // NewGameWorld.InitGenerationSchedule の doc コメントどおり
            s.Tick = new TickIndex(annTick - 1);
            Assert.False(Lessons.ShouldPresent(s, Lessons.LGen));
            s.Tick = new TickIndex(annTick);
            Assert.True(Lessons.ShouldPresent(s, Lessons.LGen));
        }

        [Fact]
        public void LEle_Trigger_UsesPoliticsParams_FirstElectionTickMinus4()
        {
            WorldState s = NewGameWorld.Create(Seed, Difficulty.Standard);
            int threshold = PoliticsStep.Params.FirstElectionTick - 4;
            s.Tick = new TickIndex(threshold - 1);
            Assert.False(Lessons.ShouldPresent(s, Lessons.LEle));
            s.Tick = new TickIndex(threshold);
            Assert.True(Lessons.ShouldPresent(s, Lessons.LEle));
        }

        [Fact]
        public void LAuc_Trigger_OffWithNoLotsEver_OnOnceAnnounced()
        {
            WorldState s = NewGameWorld.Create(Seed, Difficulty.Standard);
            Assert.False(Lessons.ShouldPresent(s, Lessons.LAuc));
            s.ActiveLots.Add(new Lot { Id = new EntityId(1), Band = 0, Gen = 0, PoolKind = PoolKind.Normal,
                VPub = Money.Zero, Reserve = Money.Zero, Tier = 0, KBuildout = Money.Zero });
            Assert.True(Lessons.ShouldPresent(s, Lessons.LAuc));
        }

        [Fact]
        public void LEnd_Trigger_OffUntilCampaignAchieved()
        {
            WorldState s = NewGameWorld.Create(Seed, Difficulty.Standard);
            Assert.False(Lessons.ShouldPresent(s, Lessons.LEnd));
            s.CampaignAchievedTick = s.Tick;
            Assert.True(Lessons.ShouldPresent(s, Lessons.LEnd));
        }

        // ── `ILessonLog`（唯一の例外）── ────────────────────────────────────

        [Fact]
        public void LessonLog_MarkLessonRead_SetsOnlyTheTargetIndex()
        {
            WorldState s = NewGameWorld.Create(Seed, Difficulty.Standard);
            var log = new LessonLog();
            log.MarkLessonRead(s, Lessons.LFin);
            for (int i = 0; i < Lessons.Table.Count; i++)
                Assert.Equal(i == Lessons.LFin, s.LessonRead[i]);
        }

        [Fact]
        public void LessonLog_MarkLessonRead_RejectsOutOfRange()
        {
            WorldState s = NewGameWorld.Create(Seed, Difficulty.Standard);
            var log = new LessonLog();
            Assert.Throws<ArgumentOutOfRangeException>(() => log.MarkLessonRead(s, -1));
            Assert.Throws<ArgumentOutOfRangeException>(() => log.MarkLessonRead(s, 21));
        }

        /// <summary>
        /// **`MarkAchievement` は型として存在するが、本発注では書ける状態にしてよい**
        /// （呼び出し箇所が本番コードに 0 件であることは `grep` で別途確認する。判定記録 99 §8）。
        /// ここでは「型として機能する」ことだけを実証する——将来 `G-4` が拡張して使う前提の確認。
        /// </summary>
        [Fact]
        public void LessonLog_MarkAchievement_WorksAsATypeEvenThoughUnused()
        {
            WorldState s = NewGameWorld.Create(Seed, Difficulty.Standard);
            var log = new LessonLog();
            log.MarkAchievement(s, 3);
            for (int i = 0; i < Dim.Achievements; i++) Assert.Equal(i == 3, s.Achievements[i]);
        }

        /// <summary>
        /// **赤（陰）**: 一方だけレッスンを既読にした 2 つの世界を同じコマンド列で複数ティック進めても、
        /// 各ティックの `TickResult`（事象・棄却）は完全に一致し、最終状態も `#81`／`#83` を正規化
        /// （両者とも全消去）すればバイト一致する——既読状態が `Tick` のどの規則の入力にもならないことの
        /// 直接証明（契約 §1.2.1 条件 2）。
        /// </summary>
        [Fact]
        public void LessonReadState_NeverAffectsTickOutput_AcrossMultipleTicks()
        {
            WorldState s1 = NewGameWorld.Create(Seed, Difficulty.Standard);
            WorldState s2 = NewGameWorld.Create(Seed, Difficulty.Standard);
            var log = new LessonLog();
            log.MarkLessonRead(s2, Lessons.LDel);
            log.MarkLessonRead(s2, Lessons.LEnd);
            log.MarkAchievement(s2, 0);

            IReadOnlyList<ICommand> cmds = Array.Empty<ICommand>();
            for (int t = 0; t < 6; t++)
            {
                TickResult r1 = Tick.Run(s1, cmds, verificationHook: null);
                TickResult r2 = Tick.Run(s2, cmds, verificationHook: null);
                Assert.Equal(r1.Events.Count, r2.Events.Count);
                Assert.Equal(r1.Rejected.Count, r2.Rejected.Count);
                for (int i = 0; i < r1.Events.Count; i++) Assert.Equal(r1.Events[i], r2.Events[i]);
                s1 = r1.Next;
                s2 = r2.Next;
            }

            Array.Clear(s1.LessonRead); Array.Clear(s2.LessonRead);
            Array.Clear(s1.Achievements); Array.Clear(s2.Achievements);
            byte[] b1 = SaveFile.Encode(s1);
            byte[] b2 = SaveFile.Encode(s2);
            _o.WriteLine($"encoded bytes: {b1.Length} / {b2.Length}");
            Assert.Equal(b1, b2);
        }

        /// <summary>緑（成立の裏）: 正規化前は「既読にした」効果自体はちゃんと残っている（比較が空振りでない自己検査）。</summary>
        [Fact]
        public void LessonReadState_DoesActuallyDifferBeforeNormalization_SelfCheck()
        {
            WorldState s1 = NewGameWorld.Create(Seed, Difficulty.Standard);
            WorldState s2 = NewGameWorld.Create(Seed, Difficulty.Standard);
            new LessonLog().MarkLessonRead(s2, Lessons.LDel);
            Assert.NotEqual(SaveFile.Encode(s1), SaveFile.Encode(s2));
        }
    }
}
