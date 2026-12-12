using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.ExceptionServices;
using Carrier.Core.Governance;
using Carrier.Core.Model;
using Xunit;

namespace Carrier.Tests
{
    /// <summary>
    /// 社長の机の見込みの表の読み方（ForecastReading・ringi-spec §2.4 末尾に貼る文）。行は 得る物（Gain）・払う物（Pay）・危うさ（Risk）・内訳（Detail）の 4 段で、
    /// 有利・不利・中立（読みの幅の内）を付けるのは シェア・品質・人事の士気・1 年の正味の現金・資金の安全だけ。型が無い間は「直す前」として落ちる。
    /// 形: ForecastReading.Rows(ProposalState, Money 前期売上, Money 使える額, Money 1 期の営業費用) → 行の列（Section・Kind・Rating・Value・Band）
    /// </summary>
    public class ForecastReadingTests
    {
        private const long Revenue = 1_000_000_000;
        private const long Opex = 100_000_000;
        private const long Plenty = 1_000_000_000_000;

        private static readonly string[] Rated = { "Share", "Quality", "Morale", "PeopleGain", "NetCash", "CashSafety" };
        private static readonly string[] Detail = { "CurrentSpend", "FourQuarterSpend", "RevenueLoss", "Cost", "OperatingCf", "ProfitMargin" };

        private sealed class Row
        {
            public string Section = "", Kind = "", Rating = "";
            public long Value, Band;
            public override string ToString() => Section + "/" + Kind + "/" + Rating + "/" + Value + "/" + Band;
        }

        // 反射の口。まだ無い型を直に呼ぶと試験の DLL ごとビルドが落ちるので、ここで探す（形が違えばここだけ直す）
        private static Row[] Read(ProposalState p, long previousRevenue = Revenue, long usable = Plenty, long quarterOpex = Opex)
        {
            Type? t = typeof(ProposalState).Assembly.GetType("Carrier.Core.Governance.ForecastReading");
            if (t == null) Assert.Fail("直す前: Carrier.Core.Governance.ForecastReading が無い");
            MethodInfo? m = t!.GetMethod("Rows", BindingFlags.Public | BindingFlags.Static, null, new[] { typeof(ProposalState), typeof(Money), typeof(Money), typeof(Money) }, null);
            if (m == null) Assert.Fail("直す前: ForecastReading.Rows(ProposalState, Money, Money, Money) が無い");
            object? result = null;
            try { result = m!.Invoke(null, new object[] { p, new Money(previousRevenue), new Money(usable), new Money(quarterOpex) }); }
            catch (TargetInvocationException e) when (e.InnerException != null) { ExceptionDispatchInfo.Capture(e.InnerException).Throw(); }
            var rows = new List<Row>();
            foreach (object r in (IEnumerable)result!)
                rows.Add(new Row { Section = Get(r, "Section").ToString()!, Kind = Get(r, "Kind").ToString()!, Rating = Get(r, "Rating").ToString()!, Value = Long(Get(r, "Value")), Band = Long(Get(r, "Band")) });
            return rows.ToArray();
        }

        private static object Get(object o, string name)
        {
            Type t = o.GetType();
            PropertyInfo? pi = t.GetProperty(name);
            if (pi != null) return pi.GetValue(o)!;
            FieldInfo? fi = t.GetField(name);
            if (fi != null) return fi.GetValue(o)!;
            Assert.Fail("直す前: 行の型 " + t.Name + " に " + name + " が無い");
            return null!;
        }

        private static long Long(object v) => v is Money money ? money.Raw : Convert.ToInt64(v);

        private static ProposalState Proposal(ProposalKind kind, ProposalForecast f) => new ProposalState { Id = 1, SeriesId = 1, Version = 1, Kind = kind, RegionId = 0, SegmentId = -1, Forecast = f };

        // 全部の欄に幅の外の値を入れた見込み（同じお金が何行に出るかを見る）
        private static ProposalForecast Busy(int width = 10) => new ProposalForecast
        {
            CurrentQuarterSpend = new Money(300_000_000),
            FourQuarterSpend = new Money(900_000_000),
            FixedCostDelta = new Money(2_150_000_000),
            RevenueLoss = new Money(-400_000_000),
            CapitalLocked = new Money(800_000_000),
            AuthorityAmount = new Money(300_000_000),
            ProfitMarginDeltaBp = -7700,
            ShareDeltaBp = 120,
            QualityDelta = 9,
            CostDelta = new Money(600_000_000),
            CashFlowDelta = new Money(1_000_000_000),
            MoraleDelta = 12,
            Width = width,
        };

        private static Row One(Row[] rows, string kind)
        {
            Row[] hit = rows.Where(r => r.Kind == kind).ToArray();
            Assert.True(hit.Length == 1, kind + " の行が " + hit.Length + " 本: " + string.Join(" | ", rows.Select(r => r.ToString())));
            return hit[0];
        }

        private static string Key(IEnumerable<Row> rows) => string.Join(" | ", rows.Select(r => r.ToString()));

        // ① 同じお金を 2 行以上で評価しない: 評価の付く行は Rated の 6 種だけで各 1 本、内訳の欄は評価なし
        [Theory]
        [InlineData(ProposalKind.CoreRegionAcquisition)]
        [InlineData(ProposalKind.Hire)]
        [InlineData(ProposalKind.PriceRevision)]
        public void RatedRows_AreOnlyShareQualityMoraleNetCashAndCashSafety_EachOnce(ProposalKind kind)
        {
            Row[] rows = Read(Proposal(kind, Busy()));
            Row[] rated = rows.Where(r => r.Rating != "None").ToArray();
            Assert.All(rated, r => Assert.Contains(r.Kind, Rated));
            Assert.All(rated.GroupBy(r => r.Kind), g => Assert.Single(g));
            Assert.All(rows.Where(r => Detail.Contains(r.Kind)), r => Assert.Equal("None", r.Rating));
            One(rows, "NetCash");
            One(rows, "CashSafety");
        }

        // ① 内訳の欄（今期と 4 期の支出・増収／減収・費用・利益率）を動かしても、評価の付く行は変わらない（資金の安全の値だけは今期の支出で動く）
        [Fact]
        public void ChangingDetailFields_DoesNotChangeRatedRows()
        {
            ProposalForecast a = Busy();
            ProposalForecast b = a;
            b.CurrentQuarterSpend = new Money(5_000_000);
            b.FourQuarterSpend = new Money(9_000_000_000);
            b.CostDelta = new Money(-3_000_000_000);
            b.RevenueLoss = new Money(3_000_000_000);
            b.ProfitMarginDeltaBp = 9000;
            static string RatedKey(Row[] rows) => Key(rows.Where(r => r.Rating != "None").Select(r => r.Kind == "CashSafety" ? new Row { Section = r.Section, Kind = r.Kind, Rating = r.Rating } : r));
            Assert.Equal(RatedKey(Read(Proposal(ProposalKind.CoreRegionAcquisition, a))), RatedKey(Read(Proposal(ProposalKind.CoreRegionAcquisition, b))));
        }

        // ② 起案者の読みの幅（ε を単位に直した値）の内の差は中立。真の効果 0 で ε＝±Width の見込み（ProposalEstimator.Subjective）は、評価の付く行が全部中立になる
        [Theory]
        // 前期売上が 1000 の倍数でない場合も入れる（幅は 前期売上×Width/1000 の順で割る。前期売上/1000×Width だと ε のお金が幅を超える）
        [InlineData(ProposalKind.CoreRegionAcquisition, 10, 1, Revenue)]
        [InlineData(ProposalKind.CoreRegionAcquisition, 10, -1, Revenue)]
        [InlineData(ProposalKind.CoreRegionAcquisition, 10, 1, 1_234_567_891)]
        [InlineData(ProposalKind.CoreRegionAcquisition, 7, -1, 1_234_567_891)]
        [InlineData(ProposalKind.Hire, 5, 1, Revenue)]
        [InlineData(ProposalKind.Hire, 5, -1, Revenue)]
        [InlineData(ProposalKind.CongestionRelief, 7, 1, Revenue)]
        public void PureForecastError_IsNeutral(ProposalKind kind, int width, int sign, long revenue)
        {
            ProposalForecast shown = ProposalEstimator.Subjective(new ProposalForecast { Width = width }, new ProposalForecast(), 0, sign * width, revenue);
            Row[] rows = Read(Proposal(kind, shown), previousRevenue: revenue);
            // 人事の得る物（人数・研修・老朽）は ε と関係なく有利になり得るので見ない
            Row[] rated = rows.Where(r => r.Rating != "None" && (r.Kind == "Share" || r.Kind == "Quality" || r.Kind == "Morale" || r.Kind == "NetCash")).ToArray();
            Assert.NotEmpty(rated);
            Assert.All(rated, r => Assert.True(r.Rating == "Neutral", r.ToString()));
        }

        // ② 幅の境: 幅ちょうどは中立、幅を 1 超えると有利・不利。幅はシェア Width×5bp・品質と士気 Width/2・お金 前期売上×Width/1000
        [Theory]
        [InlineData("Share", 10, 50, "Neutral", 50)]
        [InlineData("Share", 10, -50, "Neutral", 50)]
        [InlineData("Share", 10, 51, "Favorable", 50)]
        [InlineData("Share", 10, -51, "Unfavorable", 50)]
        [InlineData("Quality", 10, 5, "Neutral", 5)]
        [InlineData("Quality", 10, 6, "Favorable", 5)]
        [InlineData("Quality", 10, -6, "Unfavorable", 5)]
        [InlineData("Quality", 5, 3, "Favorable", 2)]
        [InlineData("Morale", 10, 5, "Neutral", 5)]
        [InlineData("Morale", 10, 6, "Favorable", 5)]
        [InlineData("Morale", 5, -3, "Unfavorable", 2)]
        [InlineData("NetCash", 10, 10_000_000, "Neutral", 10_000_000)]
        [InlineData("NetCash", 10, 10_000_001, "Favorable", 10_000_000)]
        [InlineData("NetCash", 10, -10_000_001, "Unfavorable", 10_000_000)]
        public void RatingBand_IsTheDrafterWidthInEachUnit(string kind, int width, long value, string rating, long band)
        {
            var f = new ProposalForecast { Width = width };
            if (kind == "Share") f.ShareDeltaBp = (int)value;
            if (kind == "Quality") f.QualityDelta = (int)value;
            if (kind == "Morale") f.MoraleDelta = (int)value;
            if (kind == "NetCash") f.CashFlowDelta = new Money(value);
            Row row = One(Read(Proposal(ProposalKind.Hire, f)), kind);
            Assert.Equal(rating, row.Rating);
            Assert.Equal(band, row.Band);
        }

        // ③ 1 年の正味の現金＝4 期の営業 CF の差 − 設備の支出（CapitalLocked）。今期と 4 期の支出・費用・減収・現金余力は混ぜない
        [Theory]
        [InlineData(300_000_000, 800_000_000, -500_000_000, "Unfavorable")]
        [InlineData(900_000_000, 200_000_000, 700_000_000, "Favorable")]
        [InlineData(0, 0, 0, "Neutral")]
        public void NetCash_IsOperatingCfDeltaMinusCapitalLocked(long cashFlow, long capital, long net, string rating)
        {
            ProposalForecast f = Busy();
            f.CashFlowDelta = new Money(cashFlow);
            f.CapitalLocked = new Money(capital);
            Row row = One(Read(Proposal(ProposalKind.CoreRegionAcquisition, f)), "NetCash");
            Assert.Equal("Pay", row.Section);
            Assert.Equal(net, row.Value);
            Assert.Equal(rating, row.Rating);
        }

        // ④ 資金の安全: 使える額 − 今期の支出 が営業費用 2 期分を割れば不利。ちょうどは不利でない。足りるときも有利にはしない（票を水増ししない）
        [Theory]
        [InlineData(300_000_000, 500_000_000, false)]
        [InlineData(300_000_000, 499_999_999, true)]
        [InlineData(300_000_000, 10_000_000_000, false)]
        [InlineData(0, 150_000_000, true)]
        public void CashSafety_IsUnfavorableBelowTwoQuartersOfOpex(long spend, long usable, bool unfavorable)
        {
            ProposalForecast f = Busy();
            f.CurrentQuarterSpend = new Money(spend);
            Row row = One(Read(Proposal(ProposalKind.CoreRegionAcquisition, f), usable: usable, quarterOpex: Opex), "CashSafety");
            Assert.Equal("Risk", row.Section);
            if (unfavorable) Assert.Equal("Unfavorable", row.Rating);
            else Assert.True(row.Rating != "Unfavorable" && row.Rating != "Favorable", row.ToString());
        }

        // ⑤ 士気の行は人事の型だけ。予測器が対象部署の士気を測る採用・研修・職場の更新には出し、人事でない型には出さない（昇格・中途採用は決めていないので見ない）
        [Theory]
        [InlineData(ProposalKind.CoreRegionAcquisition)]
        [InlineData(ProposalKind.CongestionRelief)]
        [InlineData(ProposalKind.PriceRevision)]
        [InlineData(ProposalKind.CostReview)]
        [InlineData(ProposalKind.RegulatoryCompliance)]
        public void MoraleRow_IsAbsentForNonPeopleKinds(ProposalKind kind)
        {
            Row[] rows = Read(Proposal(kind, Busy()));
            Assert.DoesNotContain(rows, r => r.Kind == "Morale");
        }

        [Theory]
        [InlineData(ProposalKind.Hire)]
        [InlineData(ProposalKind.Training)]
        [InlineData(ProposalKind.Renewal)]
        public void MoraleRow_IsAGainForPeopleKinds(ProposalKind kind)
        {
            Row row = One(Read(Proposal(kind, Busy())), "Morale");
            Assert.Equal("Gain", row.Section);
            Assert.Equal("Favorable", row.Rating);
            Assert.Equal(12, row.Value);
        }

        // ⑥ 現金余力（FixedCostDelta＝4 期末の現金＋未使用の借入枠の差）は机の行に出ない。借入枠が担保と EBIT で跳ねるので（#63 の「現金余力 +2.15 億（有利）」）
        [Theory]
        [InlineData(ProposalKind.CoreRegionAcquisition)]
        [InlineData(ProposalKind.LiquidityDefense)]
        [InlineData(ProposalKind.Hire)]
        public void FixedCostDelta_DoesNotReachTheDesk(ProposalKind kind)
        {
            ProposalForecast a = Busy();
            ProposalForecast b = a;
            b.FixedCostDelta = new Money(-777_777_777_777);
            Row[] withA = Read(Proposal(kind, a));
            Row[] withB = Read(Proposal(kind, b));
            Assert.Equal(Key(withA), Key(withB));
            Assert.DoesNotContain(withA, r => r.Value == a.FixedCostDelta.Raw);
        }

        // ① 段の振り分け: 得る物＝シェア・品質・士気、払う物＝正味の現金、危うさ＝資金の安全と見込みの幅（評価なし・値は Width）、内訳は評価なし
        [Fact]
        public void Rows_AreGroupedIntoGainPayRiskDetail()
        {
            Row[] rows = Read(Proposal(ProposalKind.Hire, Busy(width: 10)));
            Assert.Equal("Gain", One(rows, "Share").Section);
            Assert.Equal("Gain", One(rows, "Quality").Section);
            Assert.Equal("Gain", One(rows, "Morale").Section);
            Assert.Equal("Pay", One(rows, "NetCash").Section);
            Assert.Equal("Risk", One(rows, "CashSafety").Section);
            Row range = One(rows, "Range");
            Assert.Equal("Risk", range.Section);
            Assert.Equal("None", range.Rating);
            Assert.Equal(10, range.Value);
            Assert.All(rows.Where(r => Detail.Contains(r.Kind)), r => Assert.Equal("Detail", r.Section));
            Assert.All(rows, r => Assert.Contains(r.Section, new[] { "Gain", "Pay", "Risk", "Detail" }));
        }

        // 幅の単位の元（今ある式の特性・直す前から通る）: ε 点はシェア ×5bp・品質と士気 /2（0 へ切り捨て）・お金は前期売上×ε/1000
        [Fact]
        public void Subjective_ErrorUnits_AreTheBandUnits()
        {
            var truth = new ProposalForecast { FixedCostDelta = new Money(123) };
            ProposalForecast up = ProposalEstimator.Subjective(new ProposalForecast(), truth, 0, 10, Revenue);
            Assert.Equal(50, up.ShareDeltaBp);
            Assert.Equal(5, up.QualityDelta);
            Assert.Equal(5, up.MoraleDelta);
            Assert.Equal(10_000_000, up.CashFlowDelta.Raw);
            Assert.Equal(-10_000_000, up.CostDelta.Raw);
            Assert.Equal(100, up.ProfitMarginDeltaBp);
            Assert.Equal(123, up.FixedCostDelta.Raw);
            ProposalForecast down = ProposalEstimator.Subjective(new ProposalForecast(), truth, 0, -5, Revenue);
            Assert.Equal(-25, down.ShareDeltaBp);
            Assert.Equal(-2, down.QualityDelta);
            Assert.Equal(-2, down.MoraleDelta);
            Assert.Equal(-5_000_000, down.CashFlowDelta.Raw);
        }
    }
}
