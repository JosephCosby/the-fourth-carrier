using System;
using System.Collections;
using System.Linq;
using System.Reflection;
using Carrier.Core.Achievements;
using Carrier.Core.Commands;
using Carrier.Core.Economy;
using Carrier.Core.Governance;
using Carrier.Core.Law;
using Carrier.Core.Model;
using Carrier.Core.Politics;
using Carrier.Core.TickPipeline;
using Carrier.Persistence;
using Xunit;

namespace Carrier.Tests
{
    /// <summary>
    /// k34（20261209-8a5e11ed）: Fr932SaveRoundTripFuzzTests.ApplyDomain の `// (A)` の仮定（保存の codec が黙って正規化する物）が、
    /// 仕様どおりの振る舞いか不具合かを 1 件ずつ確かめた結果を固める。仮定の根拠は各試験の注（Serializer.cs の Omitted・IsOptional・各 codec の行）。
    /// 本物の流れ（EstablishedStart／FoundingStart から始めて Tick.Run で進める）がその値を作るかも合わせて確かめる。
    /// </summary>
    public sealed class K34SaveAssumptionTests
    {
        private const long Seed = 934001L;

        private static WorldState Back(WorldState s) => Serializer.FromCanonicalBytes(Serializer.ToCanonicalBytes(s));
        private static bool Wrote(WorldState s, int id) => Serializer.ToFieldSegments(s).Any(x => x.Id == id);

        // ── ① Legacy は #126〜128・#137・#139〜142 を書かない ──────────────────────────────

        [Fact]
        public void K34_Legacy_ComesOnlyFromTheDefaultWorld_NeverFromARealStart()
        {
            Assert.Equal(GovernanceMode.Legacy, new WorldState().GovernanceMode);
            Assert.Equal(GovernanceMode.Legacy, WorldState.CreateMinimal(Seed).GovernanceMode);
            // 遊びの入口（Unity GameRun・CompanyOrg・Carrier.Play）はこの 2 本だけで世界を作る。どちらも末尾で GovernanceBootstrap.Apply が Ringi にする
            Assert.Equal(GovernanceMode.Ringi, EstablishedStart.CreateFromSeed(Seed).GovernanceMode);
            Assert.Equal(GovernanceMode.Ringi, FoundingStart.Create(Seed).GovernanceMode);
        }

        [Fact]
        public void K34_Legacy_DropsGovernanceAndFiscalPlan_ButTheDroppedStateIsInvisibleToTheWrittenBytes()
        {
            WorldState s = WorldState.CreateMinimal(Seed);
            s.FiscalPlan.PlanYearIndex = 4;
            s.FiscalPlan.PlanInitialized = true;
            s.Governance.NextProposalId = 77;
            byte[] before = Serializer.ToCanonicalBytes(s);

            foreach (int id in new[] { 126, 127, 128, 137, 139, 140, 141, 142 }) Assert.False(Wrote(s, id), "#" + id);
            foreach (int id in new[] { 129, 130, 131, 132, 133, 134, 135 }) Assert.True(Wrote(s, id), "#" + id);   // #129〜135 はモードを問わず書く（answer-pbr2 の U2）

            WorldState back = Back(s);
            Assert.Equal(GovernanceMode.Legacy, back.GovernanceMode);
            Assert.Equal(0, back.FiscalPlan.PlanYearIndex);     // 統治と年度計画は保存で既定に戻る（仕様: Serializer.IsLegacyOmitted）
            Assert.False(back.FiscalPlan.PlanInitialized);
            Assert.Equal(new GovernanceState().NextProposalId, back.Governance.NextProposalId);
            Assert.Equal(before, Serializer.ToCanonicalBytes(back));   // 戻した世界を保存し直しても同じバイト（正準バイトは省いた欄を数えない）
        }

        [Fact]
        public void K34_Ringi_KeepsGovernanceAndFiscalPlan()
        {
            WorldState s = EstablishedStart.CreateFromSeed(Seed);
            foreach (int id in new[] { 126, 127, 128, 137, 139, 140, 141, 142 }) Assert.True(Wrote(s, id), "#" + id);
            s.FiscalPlan.PlanYearIndex += 3;
            s.Governance.NextProposalId += 5;
            WorldState back = Back(s);
            Assert.Equal(GovernanceMode.Ringi, back.GovernanceMode);
            Assert.Equal(s.FiscalPlan.PlanYearIndex, back.FiscalPlan.PlanYearIndex);
            Assert.Equal(s.Governance.NextProposalId, back.Governance.NextProposalId);
            Assert.Equal(Serializer.ToCanonicalBytes(s), Serializer.ToCanonicalBytes(back));
        }

        // ── ② FoundedTick の負・LateEntrantGen の負は -1 に戻る ──────────────────────────

        [Theory]
        [InlineData(-1, -1)]
        [InlineData(-7, -1)]
        [InlineData(int.MinValue, -1)]
        [InlineData(0, 0)]
        [InlineData(1, 1)]
        [InlineData(123456, 123456)]
        public void K34_FoundedTick_NegativeIsNotWrittenAndReadsAsMinusOne(int before, int after)
        {
            WorldState s = WorldState.CreateMinimal(Seed);
            s.FoundedTick = before;
            Assert.Equal(before >= 0, Wrote(s, 148));
            WorldState back = Back(s);
            Assert.Equal(after, back.FoundedTick);
            // 負の値の使い道は「0 以上か」だけ（FoundingStart.InLaunchGrace など）。-1 に戻っても判定は変わらない
            Assert.Equal(FoundingStart.InLaunchGrace(s), FoundingStart.InLaunchGrace(back));
            Assert.Equal(FoundingStart.ClosedQuarterInLaunchGrace(s), FoundingStart.ClosedQuarterInLaunchGrace(back));
        }

        [Theory]
        [InlineData(-1, -1)]
        [InlineData(-5, -1)]
        [InlineData(int.MinValue, -1)]
        [InlineData(0, 0)]
        [InlineData(2, 2)]
        public void K34_LateEntrantGen_NegativeIsNotWrittenAndReadsAsMinusOne(int before, int after)
        {
            WorldState s = WorldState.CreateMinimal(Seed);
            s.LateEntrantGen = before;
            Assert.Equal(before >= 0, Wrote(s, 150));
            Assert.Equal(after, Back(s).LateEntrantGen);
        }

        // ── ③ null の配列は空に戻る（License.Milestones・MergerCase.DivestBp／Buyer）──────

        [Fact]
        public void K34_NullArrays_ReadBackAsEmpty_AndTheWrittenBytesAreTheSame()
        {
            WorldState s = WorldState.CreateMinimal(Seed);
            s.Licenses.Add(new License { Id = new EntityId(900), Status = LicenseStatus.Returned, Milestones = null! });
            // Antitrust.File が作る受付直後の案件は DivestBp・Buyer が null（救済の案が付くのは RemedyPending から）
            s.MergerPending.Add(new MergerCase { Id = new EntityId(901), Target = new EntityId(2), State = MergerState.Filed });
            byte[] before = Serializer.ToCanonicalBytes(s);

            WorldState back = Back(s);
            Assert.NotNull(back.Licenses[0].Milestones);
            Assert.Empty(back.Licenses[0].Milestones);
            Assert.NotNull(back.MergerPending[0].DivestBp);
            Assert.Empty(back.MergerPending[0].DivestBp);
            Assert.NotNull(back.MergerPending[0].Buyer);
            Assert.Empty(back.MergerPending[0].Buyer);
            // null と空は書かれるバイトが同じ（長さ 0）。保存の前後で正準バイトも、そこから導く検査値も変わらない
            Assert.Equal(before, Serializer.ToCanonicalBytes(back));
        }

        [Fact]
        public void K34_NullAndEmptyArrays_GiveTheSameAnswerFromTheRealReaders_BeforeAndAfterSave()
        {
            // 読む側の全箇所（Licensing・SanctionLadder・DeploymentHalt・Regulation・AiFunds・Antitrust・Achievements）は null と空を同じに扱う（grep で全数: 20261209-8a5e11ed）。
            // ここでは本物の読み手 2 つ（Antitrust.OpenCases の譲渡市場の数・Achievements の A-10「分割命令つきの承認」）を、null のまま持つ世界と保存から戻した（空になる）世界に同じに当てる
            WorldState a = WorldState.CreateMinimal(Seed);
            a.MergerPending.Add(new MergerCase { Id = new EntityId(901), Target = new EntityId(2), State = MergerState.Filed });
            a.MergerPending.Add(new MergerCase { Id = new EntityId(902), Target = new EntityId(3), State = MergerState.Approved });
            Assert.Null(a.MergerPending[0].DivestBp);
            WorldState b = Back(a);
            Assert.Empty(b.MergerPending[0].DivestBp);

            int[] open(WorldState w) => Antitrust.OpenCases(w, in PresenceRule.Default).Select(v => v.DivestMarketCount).ToArray();
            Assert.Equal(open(a), open(b));
            Assert.Equal(new[] { 0 }, open(b));
            int a10 = Achievements.A10;
            Assert.False(Achievements.ShouldUnlock(a, a10));
            Assert.Equal(Achievements.ShouldUnlock(a, a10), Achievements.ShouldUnlock(b, a10));

            // 対照: 分割命令つき（譲渡の比率が 1 市場でもある）の承認は、保存の前後とも A-10 を満たす（読み手が配列を実際に読んでいる）
            WorldState c = WorldState.CreateMinimal(Seed);
            var divest = new long[Dim.Markets]; divest[0] = 5_000;
            c.MergerPending.Add(new MergerCase { Id = new EntityId(903), Target = new EntityId(2), State = MergerState.Approved, DivestBp = divest, Buyer = new EntityId[Dim.Markets] });
            Assert.True(Achievements.ShouldUnlock(c, a10));
            Assert.True(Achievements.ShouldUnlock(Back(c), a10));
        }

        // ── ④ #125 の負の件数は 0 に・#136 の柱は 2 本 ────────────────────────────────

        [Fact]
        public void K34_EndingSamplesCount_IsOnlyEverIncrementedFromZero_SoNegativeIsNotReachable()
        {
            WorldState s = WorldState.CreateMinimal(Seed);
            s.EndingSamplesCount = -3;
            Assert.Equal(0, Back(s).EndingSamplesCount);   // 読込は max(0, n)。負は書かれても 0 に戻る
            // 書き手は EndingSeries.WriteAnnualSample の `EndingSamplesCount++` だけ（grep: Core の代入は 0 からの加算のみ）。実際の流れで負にならないことは下の実流れの試験が毎期通る
            WorldState f = EstablishedStart.CreateFromSeed(Seed);
            for (int t = 0; t < 8; t++) f = Tick.Run(f, Array.Empty<ICommand>()).Next;
            Assert.True(f.EndingSamplesCount >= 0);
        }

        [Fact]
        public void K34_ShowcasePillars_TwoPillars_RoundTrip_AndLastMidtermStaysNull()
        {
            // AnnualReview.SetPlan: midterm（＝続ける遊び）の PillarCount は 2（training と listed は midterm のときに入らない）。MidtermPillars はその長さで作る
            WorldState s = WorldState.CreateMinimal(Seed);
            s.ShowcaseTerm = new ShowcaseTermState
            {
                MidtermPillars = new FiscalPillarView[2],
                LastMidtermPillars = null,
            };
            WorldState back = Back(s);
            Assert.Equal(2, back.ShowcaseTerm!.MidtermPillars!.Length);
            Assert.Null(back.ShowcaseTerm.LastMidtermPillars);
        }

        /// <summary>遊びでは起きないが、2 本でない中計が「書けるが読めないセーブ」にならないよう書込で止める（k84・WriteMidtermPillars の Expect。読込も同じ長さ 2 を検める）。</summary>
        [Fact]
        public void K34_ShowcasePillars_NotTwo_IsRejectedAtEncode_SoNoUnreadableFileIsWritten()
        {
            WorldState s = WorldState.CreateMinimal(Seed);
            s.ShowcaseTerm = new ShowcaseTermState { MidtermPillars = new FiscalPillarView[3] };
            Assert.ThrowsAny<Exception>(() => SaveFile.Encode(s));
        }

        // ── ⑤ SER-6: EntityId の Id を持つ集合は Id 昇順で持つ（書込で並べ替える）──────────

        [Fact]
        public void K34_RealFlow_KeepsEveryEntityListInIdOrder_SoTheWriteSortChangesNothing()
        {
            WorldState s = EstablishedStart.CreateFromSeed(Seed);
            for (int t = 0; t < 24; t++) s = Tick.Run(s, Array.Empty<ICommand>()).Next;
            int lists = 0;
            foreach (FieldInfo f in typeof(WorldState).GetFields(BindingFlags.Public | BindingFlags.Instance))
            {
                if (!f.FieldType.IsGenericType || f.FieldType.GetGenericTypeDefinition() != typeof(System.Collections.Generic.List<>)) continue;
                Type el = f.FieldType.GetGenericArguments()[0];
                FieldInfo? id = el.GetField("Id", BindingFlags.Public | BindingFlags.Instance);
                if (id is null || id.FieldType != typeof(EntityId)) continue;
                var list = (IList)f.GetValue(s)!;
                lists++;
                long prev = long.MinValue;
                for (int i = 0; i < list.Count; i++)
                {
                    long v = ((EntityId)id.GetValue(list[i])!).Value;
                    Assert.True(v > prev, f.Name + "[" + i + "] の Id が昇順でない: " + prev + " → " + v);
                    prev = v;
                }
            }
            Assert.True(lists > 0);
            Assert.Equal(Serializer.ToCanonicalBytes(s), Serializer.ToCanonicalBytes(Back(s)));
        }

        // ── ⑤b 実流れで SER-6 の仮定（Id 昇順で持つ）が破れる所: 繰越ロット（#95）──────────────

        private static Lot CarriedLot(int id, PoolKind pk) => new Lot { Id = new EntityId(id), Band = 0, Gen = 0, PoolKind = pk, VPub = new Money(1000), Reserve = new Money(10), Tier = 1, KBuildout = new Money(5) };

        // AuctionSettlement は売れ残りを添字の降順で足すが、AuctionAnnounce.AddCarried が Id 昇順に挿す（SER-6・k84）。書込の並べ替えと持つ並びが一致するので、読み戻しても RefreezeCarried（末尾から回して新しい Id を振る）の結果は変わらない
        [Fact]
        public void K34_CarriedLots_SamePool_DescendingIds_RefreezeIsTheSameAfterSaveLoad()
        {
            WorldState s = WorldState.CreateMinimal(Seed);
            s.NextEntityId = 100;
            AuctionAnnounce.AddCarried(s, CarriedLot(39, PoolKind.Normal)); AuctionAnnounce.AddCarried(s, CarriedLot(38, PoolKind.Normal)); AuctionAnnounce.AddCarried(s, CarriedLot(37, PoolKind.Normal));
            Assert.Equal(new[] { 37, 38, 39 }, s.CarriedLots.Select(l => l.Id.Value).ToArray());   // 降順に足しても Id 昇順で持つ（k84）
            WorldState back = Back(s);
            Assert.Equal(new[] { 37, 38, 39 }, back.CarriedLots.Select(l => l.Id.Value).ToArray());
            foreach (WorldState w in new[] { s, back })
                AuctionAnnounce.RefreezeCarried(w, 0, 1, new Money(2000), new Money(20), new Money(10), 1, new Money(7));
            Assert.Equal(s.ActiveLots.Select(l => (l.Id.Value, l.PoolKind, l.Reserve.Raw)).ToArray(), back.ActiveLots.Select(l => (l.Id.Value, l.PoolKind, l.Reserve.Raw)).ToArray());
        }

        // 同じ帯域に通常と set-aside の繰越が混ざり通常の Id が大きくても、持つ並びが Id 昇順なので、保存してから続けた対局と続けなかった対局で再凍結の Id とプールの対応は同じ（k84 前は食い違った）
        [Fact]
        public void K34_CarriedLots_MixedPools_RefreezeShouldNotDependOnSaveLoad()
        {
            WorldState s = WorldState.CreateMinimal(Seed);
            s.NextEntityId = 100;
            AuctionAnnounce.AddCarried(s, CarriedLot(41, PoolKind.Normal)); AuctionAnnounce.AddCarried(s, CarriedLot(40, PoolKind.SetAside));   // 添字の降順で足した順（通常の Id が大きい）。持つ並びは Id 昇順になる
            WorldState back = Back(s);
            foreach (WorldState w in new[] { s, back })
                AuctionAnnounce.RefreezeCarried(w, 0, 1, new Money(2000), new Money(20), new Money(10), 1, new Money(7));
            Assert.Equal(s.ActiveLots.Select(l => (l.Id.Value, l.PoolKind)).ToArray(), back.ActiveLots.Select(l => (l.Id.Value, l.PoolKind)).ToArray());
        }

        // ── ⑥ #88 は書込で（会社・市場・世代・発注ティック）順 ───────────────────────────

        [Fact]
        public void K34_RealFlow_CapexOrders_AreInTheWriteOrder()
        {
            WorldState s = EstablishedStart.CreateFromSeed(Seed);
            for (int t = 0; t < 24; t++) s = Tick.Run(s, Array.Empty<ICommand>()).Next;
            for (int i = 1; i < s.CapexOrders.Count; i++)
            {
                CapexOrder p = s.CapexOrders[i - 1], q = s.CapexOrders[i];
                var kp = (p.Company.Value, p.Market.Value, p.Gen, p.OrderTick.Value);
                var kq = (q.Company.Value, q.Market.Value, q.Gen, q.OrderTick.Value);
                Assert.True(kp.CompareTo(kq) < 0, "capex_orders[" + i + "] が書込の順（かつ鍵の重複なし）でない");
            }
        }

        // ── ⑦ Normalize: 状態は正規化済みで持つ ───────────────────────────────────────

        [Fact]
        public void K34_RealFlow_GovernanceIsAlreadyNormalized_SoSaveAndLoadChangeNothing()
        {
            WorldState s = EstablishedStart.CreateFromSeed(Seed);
            for (int t = 0; t < 8; t++) s = Tick.Run(s, Array.Empty<ICommand>()).Next;
            WorldState c = s.Clone();
            c.Governance.Normalize();   // 書込・読込が通す正規化。実際の流れの状態に当てて何も変わらない（変わるなら (A) の「正規化済みで持つ」は偽）
            Assert.Equal(Serializer.ToCanonicalBytes(s), Serializer.ToCanonicalBytes(c));
            Assert.Equal(Serializer.ToCanonicalBytes(s), Serializer.ToCanonicalBytes(Back(s)));
        }

    }
}
