using System.Linq;
using Carrier.Core.Governance;
using Carrier.Core.Model;
using Carrier.Persistence;
using Xunit;

namespace Carrier.Tests
{
    // 手の表（misconduct.md §12）: 表の中身・黒さの段で開く・変種の重大度とグレーの区分・部下の出来事・保存
    public class MisconductCatalogTests
    {
        // 全部承認で 1 期進める（MisconductTests.Quarter と同じ）
        private static bool Quarter(ref WorldState s)
        {
            foreach (ProposalState p in GovernanceScenario.Open(s)) GovernanceScenario.Decide(s, p, ProposalDecisionKind.Approved);
            if (s.FiscalPlan.MotionPending && GovernanceFlow.ResolveDismissal(s).Passed) return false;
            if (GovernanceFlow.IsQuarterBlocked(s)) return false;
            s = GovernanceFlow.RunQuarter(s, GovernanceScenario.NoCommands, false).Next;
            GovernanceFlow.OpenPeriod(s);
            return true;
        }

        private static WorldState AtPressure(int seed)
        {
            WorldState s = GovernanceScenario.Start(seed);
            for (int i = 0; i < 8 && !Misconduct.Pressure(s); i++) Assert.True(Quarter(ref s));
            Assert.True(Misconduct.Pressure(s), "前提: 圧力が立っていない");
            return s;
        }

        private static readonly MisconductChoice[] VariantRows =
            { MisconductChoice.StartVariantBook, MisconductChoice.StartVariantSales, MisconductChoice.StartVariantFloor, MisconductChoice.StartVariantDeal };

        [Fact]
        public void Catalog_Has221HandsWithUniqueCodes_NoXAndCountsMatchTheClassification()
        {
            var rows = MisconductCatalog.Rows.Skip(1).ToArray();
            Assert.Equal(221, rows.Length);
            Assert.Equal(rows.Length, rows.Select(r => r.Code).Distinct().Count());
            Assert.Equal(55, rows.Count(r => r.Incident));
            Assert.Equal(52, rows.Count(r => r.Deferred));
            Assert.All(rows, r => Assert.InRange(r.Tier, 0, 3));
            Assert.Equal(46, rows.Count(r => r.Incident && !r.Deferred));
            // 部下の抜き取りの型は部下の出来事だけ
            Assert.All(rows.Where(r => r.Kind == MisconductKind.X1Embezzle), r => Assert.True(r.Incident));
        }

        [Fact]
        public void OfferedVariant_OpensByTier_ThreeOnlyAfterFraud_AndIsStableWithinTheQuarter()
        {
            bool three = false;
            for (int seed = 1; seed <= 6; seed++)
            {
                WorldState s = AtPressure(seed);
                foreach (MisconductChoice c in VariantRows)
                {
                    int v = Misconduct.OfferedVariant(s, c);
                    Assert.Equal(v, Misconduct.OfferedVariant(s, c));   // 同じ期は同じ手
                    Assert.True(v > 0, $"種 {seed} の {c}: 圧力の期に持ち込まれた手が無い");
                    Assert.True(MisconductCatalog.Of(v).Tier <= 2, $"種 {seed} の {c}: 不正の前に黒さ 3 の {MisconductCatalog.Of(v).Code} が出た");
                    Assert.False(MisconductCatalog.Of(v).Incident);
                }
                // 不正の手を一度始めた後は、R が貯まっていれば黒さ 3 の手も出る（どこかの種・行で出る）
                s.Misconduct ??= new MisconductState();
                s.Misconduct.UsedFraud = true;
                s.Misconduct.Looseness = MisconductParams.TierLooseness[3];
                foreach (MisconductChoice c in VariantRows)
                    if (MisconductCatalog.Of(Misconduct.OfferedVariant(s, c)).Tier == 3) three = true;
            }
            Assert.True(three, "不正の後に黒さ 3 の手が 1 つも出ない");
        }

        [Fact]
        public void StartingAVariant_RecordsIt_SeverityByTier_AndGreyTiersDoNotCountAsFraud()
        {
            bool sawGrey = false, sawBlack = false;
            for (int seed = 1; seed <= 24 && !(sawGrey && sawBlack); seed++)
            {
                WorldState s = AtPressure(1 + seed % 6);
                s.MasterSeed = seed;
                s.Misconduct ??= new MisconductState();
                s.Misconduct.Looseness = MisconductParams.LoosenessMax;
                s.Misconduct.CronyBoard = true; s.Misconduct.CutAudit = true;
                s.Misconduct.ReserveStock = 1_000_000;
                foreach (MisconductChoice c in VariantRows)
                {
                    int v = Misconduct.OfferedVariant(s, c);
                    MisconductHand h = MisconductCatalog.Of(v);
                    if (h.Tier <= 1 ? sawGrey : sawBlack) continue;
                    WorldState t = s.Clone();
                    Assert.True(Misconduct.Take(t, c), $"{h.Code} を始められない");
                    MisconductScheme x = t.Misconduct!.Schemes.Single(y => y.Kind == h.Kind);
                    Assert.Equal(v, x.Variant);
                    Assert.Equal(MisconductParams.TierSeverity[h.Tier], Misconduct.Severity(x));
                    Assert.Equal(h.Tier >= 2, t.Misconduct.UsedFraud);
                    if (h.Tier <= 1) { Assert.True(t.Misconduct.GreyTouched); sawGrey = true; } else sawBlack = true;
                    Assert.NotEqual(h.Kind, MisconductCatalog.Of(Misconduct.OfferedVariant(t, c)).Kind);   // 走っている型の手は持ち込まれない
                }
            }
            Assert.True(sawGrey && sawBlack, "グレーと不正の変種の両方を確かめられなかった");
        }

        // 部下の出来事が出る期を種で探す（AfterReview の引きは期の鍵で固定）。急な誘いの期は出来事を出さないので、誘いは出し済みにする
        private static WorldState? WithIncident(bool fraud, MisconductKind? kind = null)
        {
            var bases = new[] { AtPressure(1), AtPressure(2), AtPressure(3) };
            for (int seed = 1; seed <= 600; seed++)
            {
                WorldState s = bases[seed % 3].Clone();
                s.MasterSeed = seed;
                s.Misconduct ??= new MisconductState { TrackedYear = s.FiscalPlan.PlanYearIndex };
                MisconductState m = s.Misconduct;
                m.UsedFraud = fraud;
                m.VisitTick = -1;
                m.OfferDone = true; m.OfferTick = s.Tick.Value - 1;
                Misconduct.AfterReview(s);
                if (m.VisitKind != MisconductVisit.Incident || m.VisitTick != s.Tick.Value) continue;
                if (kind != null && MisconductCatalog.Of(m.VisitScheme).Kind != kind) continue;
                return s;
            }
            return null;
        }

        [Fact]
        public void Incident_StopLowersLooseness_IgnoreRunsTheSubordinatesHandWithoutFraudRecord()
        {
            WorldState? s = WithIncident(false);
            Assert.NotNull(s);
            MisconductState m = s!.Misconduct!;
            MisconductHand h = MisconductCatalog.Of(m.VisitScheme);
            Assert.True(h.Incident);
            Assert.True(h.Tier <= 2, "不正の前に黒さ 3 の出来事が出た");
            Assert.Contains(m.VisitScheme, m.IncidentSeen);

            WorldState stop = s.Clone();
            stop.Misconduct!.Looseness = 20;
            Assert.True(Misconduct.Take(stop, MisconductChoice.IncidentStop));
            Assert.Equal(20 + MisconductParams.IncidentStopLooseness, stop.Misconduct.Looseness);
            Assert.Empty(stop.Misconduct.Schemes);

            WorldState ignore = s.Clone();
            Assert.True(Misconduct.Take(ignore, MisconductChoice.IncidentIgnore));
            MisconductScheme x = ignore.Misconduct!.Schemes.Single();
            Assert.True(x.Incident);
            Assert.Equal(h.Kind, x.Kind);
            Assert.False(ignore.Misconduct.UsedFraud);
            Assert.True(ignore.Misconduct.GreyTouched);
            Assert.False(Misconduct.IronicEnding(ignore));
            Assert.False(Misconduct.Take(ignore, MisconductChoice.IncidentStop));   // 答えた後は選べない
        }

        [Fact]
        public void IgnoredEmbezzlement_DrainsCashEachQuarter_AndRoundTripsThroughSave()
        {
            WorldState? s = WithIncident(true, MisconductKind.X1Embezzle);
            Assert.NotNull(s);
            Assert.True(Misconduct.Take(s!, MisconductChoice.IncidentIgnore));
            Assert.Equal(0, Misconduct.PenaltyDue(s));
            WorldState next = s;
            Assert.True(Quarter(ref next));
            MisconductScheme x = next.Misconduct!.Schemes.Single(y => y.Kind == MisconductKind.X1Embezzle);
            if (x.Running) Assert.True(Misconduct.PenaltyDue(next) > 0, "見逃した抜き取りで現金が出ていかない");
            Assert.Equal(0, x.Gain);   // 会社が被害者なので得（返金・制裁金の元）は積まない

            WorldState back = Serializer.FromCanonicalBytes(Serializer.ToCanonicalBytes(next));
            MisconductScheme y2 = back.Misconduct!.Schemes.Single(y => y.Kind == MisconductKind.X1Embezzle);
            Assert.Equal(x.Variant, y2.Variant);
            Assert.True(y2.Incident);
            Assert.Equal(next.Misconduct.IncidentSeen, back.Misconduct.IncidentSeen);
        }

        // K1（賄賂・談合）は本物の売上の命令に載り、K2（費用削り）は人件費の戻しに載る。どちらも載せた額を得に積む（発覚の返金の元）
        [Theory]
        [InlineData(MisconductKind.K1Bribe)]
        [InlineData(MisconductKind.K2CostCut)]
        public void K1AndK2_PostTheirGain_AndAccumulateIt(MisconductKind kind)
        {
            WorldState s = AtPressure(3);
            s.Misconduct ??= new MisconductState { TrackedYear = s.FiscalPlan.PlanYearIndex };
            int row = System.Array.FindIndex(MisconductCatalog.Rows, h => h.Kind == kind && !h.Incident);
            s.Misconduct.Schemes.Add(new MisconductScheme { Kind = kind, Id = 77, StartTick = s.Tick.Value, StartYear = s.FiscalPlan.PlanYearIndex, Variant = row });
            long posted = kind == MisconductKind.K1Bribe ? Misconduct.RealRevenue(s) : Misconduct.PayrollSaving(s);
            Assert.True(posted > 0, $"{kind} の得が命令に載らない");
            WorldState next = s;
            Assert.True(Quarter(ref next));
            Assert.True(next.Misconduct!.Schemes.Single(x => x.Id == 77).Gain > 0, $"{kind} の得が積まれない");
        }
    }
}
