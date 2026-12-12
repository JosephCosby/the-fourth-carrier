using System;
using System.Collections.Generic;
using Carrier.Core.Commands;
using Carrier.Core.Law;
using Carrier.Core.Ledger;
using Carrier.Core.Model;
using Carrier.Core.TickPipeline;
using Xunit;
using Xunit.Abstractions;

namespace Carrier.Tests
{
    public class BL9526DiscretionaryExpansionFreezeTests
    {
        private readonly ITestOutputHelper _o;
        public BL9526DiscretionaryExpansionFreezeTests(ITestOutputHelper o) => _o = o;

        /// <summary>`M3AntitrustTests.World`／`ScrutinyWorld` と同型の最小世界（本ファイル専用に複製）。</summary>
        private static WorldState World(long seed = 1)
        {
            WorldState s = M3Fixture.New(seed);
            M3Fixture.GrantAll(s);
            for (int c = 0; c < Dim.Companies; c++) M3Fixture.SetCovAll(s, c, 5_000);
            for (int m = 0; m < Dim.Markets; m++)
                for (int c = 0; c < Dim.Companies; c++) M3Fixture.SetSubs(s, c, m, 1_000);
            return s;
        }

        /// <summary>
        /// `GrantAll` が会社 0 へ付与した免許（band=0・gen=0）の段位を書き換える
        /// （`M3LawRemediationTests.D2_41_Step4_CannotBidInNewAuctions_...` と同じ構成規律：
        /// 既存免許を流用し、新規帯域の占有トラブルを避ける）。
        /// </summary>
        private static void SetPlayerSanctionStep(WorldState s, int step)
        {
            EntityId holder = M3Fixture.Id(s, 0);
            for (int i = 0; i < s.Licenses.Count; i++)
            {
                License l = s.Licenses[i];
                if (l.Holder != holder) continue;
                l.SanctionStep = step;
                l.CurrentSanctionStep = step;
                l.SanctionEnteredTick = new TickIndex(0);
                s.Licenses[i] = l;
                return;
            }
            throw new InvalidOperationException("前提: GrantAll が会社0へ免許を付与しているはず");
        }

        // ══════════════════════ `CanFile`（副作用なし） ══════════════════════

        /// <summary>第 4 段（敷設停止）のプレイヤーは M&amp;A 申請を拒否される。</summary>
        [Fact]
        public void CanFile_Step4_IsRejected_WithDiscretionaryExpansionFrozen()
        {
            WorldState s = World();
            SetPlayerSanctionStep(s, 4);

            MergerFilingRejection rc = Antitrust.CanFile(s, M3Fixture.Id(s, 0), M3Fixture.Id(s, 1), 10);

            Assert.Equal(MergerFilingRejection.DiscretionaryExpansionFrozen, rc);
        }

        [Fact]
        public void CanFile_OnlyStep4Rejects_LowerStepsAreUnaffected()
        {
            var results = new List<(int Step, MergerFilingRejection Rc)>();
            foreach (int step in new[] { 0, 1, 2, 3, 4 })
            {
                WorldState s = World();
                SetPlayerSanctionStep(s, step);
                MergerFilingRejection rc = Antitrust.CanFile(s, M3Fixture.Id(s, 0), M3Fixture.Id(s, 1), 10);
                results.Add((step, rc));
                _o.WriteLine($"  段 {step}: CanFile = {rc}");
            }

            Assert.Equal(MergerFilingRejection.None, results[0].Rc);
            Assert.Equal(MergerFilingRejection.None, results[1].Rc);
            Assert.Equal(MergerFilingRejection.None, results[2].Rc);
            Assert.Equal(MergerFilingRejection.None, results[3].Rc);
            Assert.Equal(MergerFilingRejection.DiscretionaryExpansionFrozen, results[4].Rc);
        }

        /// <summary>免許を保有しない・非稼働の免許しか持たない会社は本判定の対象外（`IsHalted` は `Active` のみを見る）。</summary>
        [Fact]
        public void CanFile_NoActiveLicense_IsNotFrozen()
        {
            WorldState s = M3Fixture.New(1);   // `GrantAll` を呼ばない ＝ 免許無し
            for (int m = 0; m < Dim.Markets; m++)
                for (int c = 0; c < Dim.Companies; c++) M3Fixture.SetSubs(s, c, m, 1_000);
            for (int c = 0; c < Dim.Companies; c++) M3Fixture.SetCovAll(s, c, 5_000);

            MergerFilingRejection rc = Antitrust.CanFile(s, M3Fixture.Id(s, 0), M3Fixture.Id(s, 1), 10);

            Assert.NotEqual(MergerFilingRejection.DiscretionaryExpansionFrozen, rc);
        }

        // ══════════════════════ `File`（副作用あり。状態不変の実証） ══════════════════════

        /// <summary>
        /// 第 4 段のプレイヤーが `File` を呼んでも、審査中案件は 1 件も登録されず、
        /// 手数料も引き落とされない（拒否 ＝ 状態不変）。
        /// </summary>
        [Fact]
        public void File_Step4_RegistersNoMergerCase_AndDoesNotChargeTheFilingFee()
        {
            WorldState s = World();
            SetPlayerSanctionStep(s, 4);
            Money cashBefore = s.Cash[0];
            var (buf, ev) = M3Fixture.Buffers();

            MergerFilingRejection rc = Antitrust.File(s, M3Fixture.Id(s, 0), M3Fixture.Id(s, 1), 10,
                                                      M3Fixture.P(), buf, ev);

            Assert.Equal(MergerFilingRejection.DiscretionaryExpansionFrozen, rc);
            Assert.Empty(s.MergerPending);
            Assert.Equal(cashBefore.Raw, s.Cash[0].Raw);
            Assert.Equal(0, buf.Count);
        }

        [Fact]
        public void File_Step3_StillSucceeds()
        {
            WorldState s = World();
            SetPlayerSanctionStep(s, 3);
            var (buf, ev) = M3Fixture.Buffers();

            MergerFilingRejection rc = Antitrust.File(s, M3Fixture.Id(s, 0), M3Fixture.Id(s, 1), 10,
                                                      M3Fixture.P(), buf, ev);

            Assert.Equal(MergerFilingRejection.None, rc);
            Assert.Single(s.MergerPending);
        }

        [Fact]
        public void CanFile_CuringBackToStep3_UnfreezesFiling()
        {
            WorldState s = World();
            SetPlayerSanctionStep(s, 4);
            Assert.Equal(MergerFilingRejection.DiscretionaryExpansionFrozen,
                Antitrust.CanFile(s, M3Fixture.Id(s, 0), M3Fixture.Id(s, 1), 10));

            SetPlayerSanctionStep(s, 3);
            Assert.Equal(MergerFilingRejection.None,
                Antitrust.CanFile(s, M3Fixture.Id(s, 0), M3Fixture.Id(s, 1), 10));
        }

        // ══════════════════════ 結線の陽性対照（出荷パイプライン） ══════════════════════

        [Fact]
        public void Wiring_ApplyMergerReview_Step4_IsObservablyRejected_OnTheShippedPipeline()
        {
            WorldState s = World();
            SetPlayerSanctionStep(s, 4);

            TickResult res = Tick.Run(s,
                new ICommand[] { new ApplyMergerReview(M3Fixture.Id(s, 0), M3Fixture.Id(s, 1)) },
                verificationHook: null);

            Assert.Contains(res.Rejected, r => r.Detail.Contains("DiscretionaryExpansionFrozen"));
            Assert.Empty(res.Next.MergerPending);
        }
    }
}
