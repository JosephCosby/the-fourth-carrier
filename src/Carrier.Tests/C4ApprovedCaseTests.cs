using System.Linq;
using Carrier.Core.Law;
using Carrier.Core.Model;
using Xunit;

namespace Carrier.Tests
{
    /// <summary>
    /// **`Antitrust.HasApprovedMerger`**（Challenge C-4「上場 AI 競合 1 社の買収審査を通過させる」
    /// `docs/core/game-design.md`§10.3 M-C 用の新規公開関数。バッチ `batch-c3c4-unblock`）の単体検査。
    ///
    /// `OpenCases` が意図的に除外する終局状態 `Approved` の有無だけを返すこと、
    /// `OpenCases`（審査中・保留中専用）とは対象が排他的であることを主張する
    /// （`ChallengeC2C5Tests` の C-5/SC-30 相互一致検査と同型の「別関数と混同しない」検査）。
    /// </summary>
    public class C4ApprovedCaseTests
    {
        private static WorldState S() => WorldState.CreateMinimal(masterSeed: 1);

        private static MergerCase Case(int id, MergerState state)
            => new MergerCase { Id = new EntityId(id), Target = new EntityId(id + 1000),
                                 ApplyTick = new TickIndex(0), State = state };

        [Fact]
        public void ReturnsFalse_WhenMergerPendingIsEmpty()
        {
            WorldState s = S();
            Assert.False(Antitrust.HasApprovedMerger(s));
        }

        /// <summary>審査中・保留中の案件だけでは未達——`OpenCases` の射程と重ならないことの陰側。</summary>
        [Fact]
        public void ReturnsFalse_WhenOnlyOpenCasesPresent_NoApproved()
        {
            WorldState s = S();
            s.MergerPending.Add(Case(1, MergerState.Filed));
            s.MergerPending.Add(Case(2, MergerState.UnderReview));
            s.MergerPending.Add(Case(3, MergerState.RemedyPending));

            Assert.False(Antitrust.HasApprovedMerger(s));
            // 対照: これら3件は`OpenCases`側には現れる（射程が排他的であることの確認）。
            var open = Antitrust.OpenCases(s, in PresenceRule.Default);
            Assert.Equal(3, open.Count);
        }

        /// <summary>陽側: `Approved` が1件でもあれば真——`OpenCases`側には現れない状態である。</summary>
        [Fact]
        public void ReturnsTrue_WhenApprovedCasePresent_AndOpenCasesExcludesIt()
        {
            WorldState s = S();
            s.MergerPending.Add(Case(1, MergerState.Approved));

            Assert.True(Antitrust.HasApprovedMerger(s));
            var open = Antitrust.OpenCases(s, in PresenceRule.Default);
            Assert.Empty(open);   // `Antitrust.cs:504-505`の意図的フィルタ（`Approved`は対象外）
        }

        /// <summary>`Rejected`／`Withdrawn`は未達扱い——`Approved`とだけ一致する。</summary>
        [Theory]
        [InlineData(MergerState.Rejected)]
        [InlineData(MergerState.Withdrawn)]
        public void ReturnsFalse_ForTerminalNonApprovedStates(MergerState state)
        {
            WorldState s = S();
            s.MergerPending.Add(Case(1, state));
            Assert.False(Antitrust.HasApprovedMerger(s));
        }

        /// <summary>複数件中に1件でも`Approved`があれば真——添字順・先頭以外でも拾う。</summary>
        [Fact]
        public void ReturnsTrue_WhenApprovedIsNotTheFirstEntry()
        {
            WorldState s = S();
            s.MergerPending.Add(Case(1, MergerState.Rejected));
            s.MergerPending.Add(Case(2, MergerState.Withdrawn));
            s.MergerPending.Add(Case(3, MergerState.Approved));

            Assert.True(Antitrust.HasApprovedMerger(s));
        }

        [Fact]
        public void ApprovedCase_PersistsAcrossSubsequentReads()
        {
            WorldState s = S();
            s.MergerPending.Add(Case(1, MergerState.Approved));
            Assert.True(Antitrust.HasApprovedMerger(s));

            s.Tick = new TickIndex(50);
            Assert.True(Antitrust.HasApprovedMerger(s));
            Assert.Single(s.MergerPending, mc => mc.State == MergerState.Approved);
        }
    }
}
