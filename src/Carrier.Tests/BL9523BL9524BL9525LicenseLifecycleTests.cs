using Carrier.Core.Law;
using Carrier.Core.Ledger;
using Carrier.Core.Market;
using Carrier.Core.Model;
using Carrier.Core.Politics;
using Carrier.Core.TickPipeline;
using Xunit;

namespace Carrier.Tests
{
    public sealed class BL9523BL9524BL9525LicenseLifecycleTests
    {
        private static readonly TradingParams TP = TradingParams.Default;

        [Fact]
        public void MergerSettle_TransfersLicense_FromTargetToAcquirer()
        {
            WorldState s = M4PoolFixture.Create();
            EntityId acquirer = s.CompaniesArr[0].Id;
            EntityId target = s.CompaniesArr[1].Id;

            Assert.True(Concentration.HoldsActiveLicense(s, target), "前提: 被取得社は決済前に Active 免許を持つ");

            TickCtx x = M4PoolFixture.BareCtx(s);
            MergerSnapshot snap = MergerSettlement.Capture(x.S, 0, 1, selfSharesHeldByTarget: 0, in TP);
            MergerSettleResult res = MergerSettlement.Settle(x.S, snap, x.Buf);
            Assert.True(res.Accepted, $"決済が拒否された: {res.Rejection}");

            Assert.False(Concentration.HoldsActiveLicense(x.S, target),
                "被取得社が決済後も免許を保有している（BL-95-23 主欠陥そのもの）");
            Assert.True(Concentration.HoldsActiveLicense(x.S, acquirer),
                "買収社が被取得社の免許を引き継いでいない");
        }

        /// <summary>
        /// 設備（`Equip`／`EquipCost`）・加入者（`SubN`）が市場×世代セル単位で
        /// 「買収社の保有＋被取得社の保有」の単純加算になることを検査する（審査モデルの前提
        /// `Concentration.SubsInMarketPost` が実際の状態遷移として実現されること）。
        /// </summary>
        [Fact]
        public void MergerSettle_TransfersEquipmentAndSubscribers_AsSimpleAddition()
        {
            WorldState s = M4PoolFixture.Create();

            long subsA0 = s.SubN[WorldState.IdxCMS(0, 0, 0)];
            long subsT0 = s.SubN[WorldState.IdxCMS(1, 0, 0)];
            Money equipA00 = s.Equip[WorldState.IdxCMG(0, 0, 0)];
            Money equipT00 = s.Equip[WorldState.IdxCMG(1, 0, 0)];
            Assert.True(subsT0 > 0, "前提: 被取得社は市場0に加入者を持つ");
            Assert.True(equipT00.Raw > 0, "前提: 被取得社は市場0世代0に設備を持つ");

            TickCtx x = M4PoolFixture.BareCtx(s);
            MergerSnapshot snap = MergerSettlement.Capture(x.S, 0, 1, selfSharesHeldByTarget: 0, in TP);
            MergerSettleResult res = MergerSettlement.Settle(x.S, snap, x.Buf);
            Assert.True(res.Accepted, $"決済が拒否された: {res.Rejection}");

            Assert.Equal(subsA0 + subsT0, x.S.SubN[WorldState.IdxCMS(0, 0, 0)]);
            Assert.Equal(0, x.S.SubN[WorldState.IdxCMS(1, 0, 0)]);
            Assert.Equal(equipA00.Raw + equipT00.Raw, x.S.Equip[WorldState.IdxCMG(0, 0, 0)].Raw);
            Assert.Equal(0, x.S.Equip[WorldState.IdxCMG(1, 0, 0)].Raw);
        }

        private static WorldState RemedyWorld()
        {
            WorldState s = M3Fixture.New();
            M3Fixture.GrantAll(s);
            for (int c = 0; c < Dim.Companies; c++) M3Fixture.SetCovAll(s, c, 5_000);
            for (int m = 0; m < Dim.Markets; m++)
            {
                M3Fixture.SetSubs(s, 0, m, 3_000);
                M3Fixture.SetSubs(s, 1, m, 2_500);
                for (int c = 2; c < Dim.Companies; c++) M3Fixture.SetSubs(s, c, m, 900);
                // 設備簿価を加入者と同じ比率で置く（`Consideration`/`EquipmentComponent` が非ゼロになるように）。
                M3Fixture.SetEquip(s, 0, m, 0, 3_000_000, 3_000_000);
                M3Fixture.SetEquip(s, 1, m, 0, 2_500_000, 2_500_000);
            }
            return s;
        }

        private static MergerPair Pair(WorldState s) => new MergerPair(M3Fixture.Id(s, 0), M3Fixture.Id(s, 1));

        [Fact]
        public void RemedyOrder_ExecutesOnMergedBasis_SoPostStateSatisfiesThePlanCondition()
        {
            WorldState s = RemedyWorld();
            MergerPair pair = Pair(s);
            RemedyPlan plan = RemedyPlanner.Plan(s, in pair, in PresenceRule.Default);
            Assert.True(plan.Feasible);
            Assert.True(plan.MarketsWithDivestiture() > 0, "前提: 譲渡が必要な局面");

            var (buf, ev) = M3Fixture.Buffers();
            RemedyPlanner.Order(s, in pair, in plan, M3Fixture.P(), buf, ev);

            var rule = new PresenceRule(PresenceRule.PresenceCovThresholdBp, RequireCoverage: false,
                                        RequireActiveLicense: true);
            for (int m = 0; m < Dim.Markets; m++)
            {
                if (plan.DivestBp[m] <= 0) continue;
                // 譲渡は既に物理的に執行済みなので、実状態に対して追加譲渡 0 で判定する。
                Assert.True(RemedyPlanner.Satisfied(s, m, in pair, in rule, 0, EntityId.None),
                    $"market {m}: 執行後の実状態が是正条件を満たしていない（プラン基準との不一致）");
            }
        }

        [Fact]
        public void RemedyOrder_DeductsFromBothAcquirerAndTarget_NotAcquirerOnly()
        {
            WorldState s = RemedyWorld();
            MergerPair pair = Pair(s);
            RemedyPlan plan = RemedyPlanner.Plan(s, in pair, in PresenceRule.Default);
            Assert.True(plan.Feasible);

            int m0 = -1;
            for (int m = 0; m < Dim.Markets; m++) if (plan.DivestBp[m] > 0) { m0 = m; break; }
            Assert.True(m0 >= 0, "前提: 少なくとも1マーケットで譲渡が発生する");

            long subsTBefore = s.SubN[WorldState.IdxCMS(1, m0, 0)];
            Money equipTBefore = s.Equip[WorldState.IdxCMG(1, m0, 0)];

            var (buf, ev) = M3Fixture.Buffers();
            RemedyPlanner.Order(s, in pair, in plan, M3Fixture.P(), buf, ev);

            Assert.True(s.SubN[WorldState.IdxCMS(1, m0, 0)] < subsTBefore,
                "被取得社の加入者が執行で全く減っていない（買収社のみから控除する旧実装の再発）");
            Assert.True(s.Equip[WorldState.IdxCMG(1, m0, 0)].Raw < equipTBefore.Raw,
                "被取得社の設備が執行で全く減っていない（買収社のみから控除する旧実装の再発）");
        }

        private static WorldState BankruptcyWorld(out int licenseIndex)
        {
            WorldState s = M3Fixture.New();
            EntityId holder = M3Fixture.Id(s, 1);
            s.Licenses.Add(new License
            {
                Id = EntityIdAllocator.Next(ref s.NextEntityId),
                Holder = holder,
                Status = LicenseStatus.Active,
                Band = 0,
                Gen = 0,
                Expiry = new TickIndex(1_000),
                Tier = 0,
                Milestones = new[] { new Milestone { Deadline = new TickIndex(5), TargetCov = Fx.One, Met = false } },
                Violations = 0,
                RenewalCount = 0,
                SanctionStep = 0,
                VPubFrozen = new Money(1_000_000),
                GrantedTick = new TickIndex(0),
                SanctionEnteredTick = new TickIndex(0),
                ViolationsAtStep4Entry = 0,
                CurrentSanctionStep = 0,
            });
            licenseIndex = s.Licenses.Count - 1;
            s.Tick = new TickIndex(10);                     // マイルストーン期限（5）を過ぎている
            s.Cov[WorldState.IdxCM(1, 0)] = Fx.Zero;         // 未達（TargetCov=100% に対し 0%）
            return s;
        }

        /// <summary>
        /// **制裁ラダーが「生きている」ことの確認（対照）**: 倒産させない場合、未解消の違反
        /// （マイルストーン未達）を持つ `Active` 免許に対して `SanctionLadder.Step` を呼ぶと
        /// 段が実際に前進し事象が出ることを確認する——この対照が無いと、下のテストで
        /// 「そもそも何も起きない fixture」を非punitiveと誤認しうる。
        /// </summary>
        [Fact]
        public void SanctionLadder_AdvancesOnUnresolvedBreach_WhenLicenseIsActive_Control()
        {
            WorldState s = BankruptcyWorld(out int idx);
            var (buf, ev) = M3Fixture.Buffers();
            SanctionLadder.Step(s, idx, M3Fixture.P(), buf, ev);
            Assert.Equal(1, s.Licenses[idx].CurrentSanctionStep);
            Assert.Equal(1, M3Fixture.CountEvents<LawEvent.SanctionStepAdvanced>(ev));
        }

        [Fact]
        public void Bankruptcy_ReturnsLicense_AndStopsSanctionLadderAndAnnualFee()
        {
            WorldState s = BankruptcyWorld(out int idx);
            s.Cash[1] = new Money(-1);
            s.Undrawn[1] = Money.Zero;
            s.NegStreak[1] = 1;                              // このティックで 2 に達し倒産

            TickCtx x = M4PoolFixture.BareCtx(s);
            Tick.T12_AiBankruptcy(x);

            Assert.False(x.S.CompaniesArr[1].Active, "前提: 倒産で非活動化していること");
            Assert.Equal(LicenseStatus.Returned, x.S.Licenses[idx].Status);
            Assert.Equal(EntityId.None, x.S.Licenses[idx].Holder);
            Assert.True(AuctionLotSupply.Stagnant(x.S, 0) == 1, "免許が AUC-17 の滞留計数に入っていない");

            int stepBefore = x.S.Licenses[idx].CurrentSanctionStep;
            var (buf1, ev1) = M3Fixture.Buffers();
            SanctionLadder.Step(x.S, idx, M3Fixture.P(), buf1, ev1);
            Assert.Equal(stepBefore, x.S.Licenses[idx].CurrentSanctionStep);
            Assert.Empty(ev1.Items);
            Assert.Equal(0, buf1.Count);

            x.S.Tick = new TickIndex(4);                      // 年次免許料の周期に乗る値
            var (buf2, ev2) = M3Fixture.Buffers();
            License licAfter = x.S.Licenses[idx];
            Money fee = LicenseFees.PostAnnualFee(x.S, in licAfter, buf2, ev2);
            Assert.Equal(0, fee.Raw);
            Assert.Equal(0, buf2.Count);
        }

        /// <summary>生涯値（`id`・`renewal_count`・`violations`）は倒産による返還でも保持される（LIC-13c）。</summary>
        [Fact]
        public void Bankruptcy_PreservesLifetimeLicenseValues()
        {
            WorldState s = BankruptcyWorld(out int idx);
            License lic0 = s.Licenses[idx];
            lic0.Violations = 3;
            lic0.RenewalCount = 2;
            s.Licenses[idx] = lic0;
            EntityId licId = s.Licenses[idx].Id;
            s.Cash[1] = new Money(-1);
            s.Undrawn[1] = Money.Zero;
            s.NegStreak[1] = 1;

            TickCtx x = M4PoolFixture.BareCtx(s);
            Tick.T12_AiBankruptcy(x);

            Assert.Equal(licId, x.S.Licenses[idx].Id);
            Assert.Equal(3, x.S.Licenses[idx].Violations);
            Assert.Equal(2, x.S.Licenses[idx].RenewalCount);
        }
    }
}
