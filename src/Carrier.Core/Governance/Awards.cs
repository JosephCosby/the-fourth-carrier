using System;
using Carrier.Core.Economy;
using Carrier.Core.Model;
using Carrier.Core.Politics;

namespace Carrier.Core.Governance
{
    /// <summary>
    /// 年次表彰（goal-system §2・§7.2）。Step は GovernanceFlow.RunQuarter で AnnualReview.Step の後に 1 期 1 回だけ呼ぶ。
    /// 期ごとに年の積み上げを足し、年度末（第 4 期）に Judge で判定して記録する。乱数は使わない。
    /// 自社の受賞の効果（世論・信任・採用）は ApplyEffects と HiringReliefBp（§2.1）。
    /// 賞は実在の表彰に手本のある 6 つ（判断 20261125-cc611ff1 の 1A）。上場後だけの AW-09 は unityroom 版で判定しない DEFER(D-107)。
    /// ルールの賞 AW-06 は通常版で取り組み賞として戻す DEFER(D-120)。番号は前の 16 賞の表のまま（三面と記録の ID を変えない）。
    /// </summary>
    public static class Awards
    {
        public const int Workplace = 1, Growth = 2, Quality = 3, Retention = 5, Rules = 6, Investor = 9, Training = 11;
        private const int Player = 0;
        private const int BpPerOne = 10000;

        /// <summary>この版で判定する賞（並びは三面の行の順）</summary>
        public static readonly int[] Judged = { Workplace, Growth, Quality, Retention, Training };

        public static void Step(WorldState next, int headcountBefore)
        {
            FiscalPlanState f = next.FiscalPlan;
            if (f.LastClosedPlanQuarter < 0) return;
            AwardState a = next.Award ??= new AwardState();
            int y = f.LastClosedPlanYearIndex;
            if (a.YearIndex != y) BeginYear(a, y);
            Accumulate(next, a, headcountBefore);
            if (f.LastClosedPlanQuarter != AnnualReview.QuartersPerYear - 1) return;
            // 判定済みの年度は二度判定しない（AnnualReview.Step が期を閉じずに戻ると LastClosedPlanQuarter が前の値のまま残り、効果が二度当たる）
            foreach (AwardRecord done in a.Records) if (done.YearIndex == y) return;

            AwardRecord[] records = Judge(Measure(next, a));
            foreach (AwardRecord r in records)
            {
                AwardRecord x = r;
                x.YearIndex = y;
                a.Records.Add(x);
            }
            ApplyEffects(next, records);
            a.PrevTurnoverBp = TurnoverBp(a);
            a.YearIndex = -1;
            a.CloseRevenueYear();
        }

        /// <summary>賞ごとの効果（§2.2 の効果の欄）。世論は下げる次元（大きいほど不満）と百分率、信任の点、採用の bp</summary>
        public readonly struct AwardEffect
        {
            public readonly int OpinionIndex, OpinionPct, Trust, HiringBp;
            public AwardEffect(int opinionIndex, int opinionPct, int trust, int hiringBp)
            { OpinionIndex = opinionIndex; OpinionPct = opinionPct; Trust = trust; HiringBp = hiringBp; }
        }

        // 世論の次元は賞の中身に近い物: 電波は圏外への不満（Cover）、売上の伸び・育成は業界の成長（Industry）、働きやすさ・お客様は大企業への反感（BigBiz）
        public static AwardEffect EffectOf(int awardId)
        {
            switch (awardId)
            {
                case Workplace: return new AwardEffect(OpinionModel.IBigBiz, AwardParams.OpinionSmallPct, 0, AwardParams.HiringSmallBp);
                case Growth: return new AwardEffect(OpinionModel.IIndustry, AwardParams.OpinionMidPct, AwardParams.TrustSmall, 0);
                case Quality: return new AwardEffect(OpinionModel.ICover, AwardParams.OpinionMidPct, 0, 0);
                case Retention: return new AwardEffect(OpinionModel.IBigBiz, AwardParams.OpinionMidPct, AwardParams.TrustSmall, 0);
                case Training: return new AwardEffect(OpinionModel.IIndustry, AwardParams.OpinionSmallPct, 0, AwardParams.HiringSmallBp);
                default: return default;
            }
        }

        // 自社の受賞の効果を当てる（§2.1）。世論は 1 度だけ下げ、あとは OpinionModel の緩和で目標へ戻る（毎期 α=0.25 で、4 期後に下げた幅の約 3 分の 1 が残る）。
        // 信任は年度の判定（AnnualReview.Step）の後に足すので、その年度の連続未達・予告は変えない。同じ期に出た解職の議案は、票を今の信任で数え直す
        public static void ApplyEffects(WorldState s, AwardRecord[] records)
        {
            int opinionPct = 0, trust = 0;
            var opinionByIndex = new int[Dim.Opinion];
            foreach (AwardRecord r in records)
            {
                if (!PlayerWon(r)) continue;
                AwardEffect e = EffectOf(r.AwardId);
                int o = GovernanceMath.Min(e.OpinionPct, AwardParams.OpinionYearCapPct - opinionPct);
                if (o > 0) { opinionByIndex[e.OpinionIndex] += o; opinionPct += o; }
                trust = GovernanceMath.Min(AwardParams.TrustYearCap, trust + e.Trust);
            }
            for (int i = 0; i < Dim.Opinion; i++)
            {
                if (opinionByIndex[i] == 0) continue;
                Fx v = s.Opinion[i] - new Fx(Pct(opinionByIndex[i]));
                s.Opinion[i] = v < Fx.Zero ? Fx.Zero : v;
            }
            if (trust == 0) return;
            FiscalPlanState f = s.FiscalPlan;
            Fx max = Fx.FromInt(100);
            for (int d = 0; d < FiscalPlanState.Directors; d++)
            {
                Fx v = f.DirectorTrust[d] + Fx.FromInt(trust);
                f.DirectorTrust[d] = v > max ? max : v;
            }
            if (!f.MotionPending) return;
            f.MotionYes = AnnualReview.CountAtMost(f, FiscalPlanParams.TrustAgainst);
            f.MotionNo = FiscalPlanState.Directors - f.MotionYes;
        }

        /// <summary>
        /// 採用の効果（§2.1「離職率の基準を 4 期だけ下げる」）: 前の年度の自社の受賞の採用の bp の和。
        /// 年度末の判定の次の期から 4 期（＝次の年度の間）だけ効くので、残り期数を持たず記録から読む
        /// </summary>
        public static int HiringReliefBp(WorldState s)
        {
            AwardState? a = s.Award;
            if (a == null) return 0;
            int year = s.FiscalPlan.PlanYearIndex - 1, bp = 0;
            foreach (AwardRecord r in a.Records)
                if (r.YearIndex == year && PlayerWon(r)) bp += EffectOf(r.AwardId).HiringBp;
            return bp;
        }

        /// <summary>
        /// Step と同じ積み上げを写しに当てた、年度末の測定値（世界も渡した状態も変えない）。閾値を複数シードで測る道具が使う（§7.5）。
        /// before は期を回す前の世界の Award、next は回した後の世界。
        /// </summary>
        public static AwardMeasure MeasureAfter(WorldState next, AwardState? before, int headcountBefore)
        {
            AwardState a = before?.Clone() ?? new AwardState();
            if (a.YearIndex != next.FiscalPlan.LastClosedPlanYearIndex) BeginYear(a, next.FiscalPlan.LastClosedPlanYearIndex);
            Accumulate(next, a, headcountBefore);
            return Measure(next, a);
        }

        private static void BeginYear(AwardState a, int y)
        {
            a.YearIndex = y;
            a.Quarters = 0;
            Array.Clear(a.QualitySumRaw, 0, a.QualitySumRaw.Length);
            Array.Clear(a.ChurnSumRaw, 0, a.ChurnSumRaw.Length);
            Array.Clear(a.ActiveQuarters, 0, a.ActiveQuarters.Length);
            Array.Clear(a.RevenueSumRaw, 0, a.RevenueSumRaw.Length);
            Array.Clear(a.RevenueQuarters, 0, a.RevenueQuarters.Length);
            a.MoraleSum = a.OverworkVoiceSum = a.LeaveSum = a.HeadcountSum = 0;
        }

        private static void Accumulate(WorldState s, AwardState a, int headcountBefore)
        {
            a.Quarters++;
            for (int c = 0; c < Dim.Companies; c++)
            {
                long subs = BusinessEconomy.SubscriberTotal(s, c);
                if (!s.CompaniesArr[c].Active || subs <= 0) continue;
                a.ActiveQuarters[c]++;
                a.QualitySumRaw[c] += CompanyQuality(s, c).Raw;
                a.ChurnSumRaw[c] += CompanyChurn(s, c, subs).Raw;
                a.RevenueSumRaw[c] += CompanyRevenue(s, c).Raw;
                a.RevenueQuarters[c]++;
            }

            GovernanceState g = s.Governance;
            long weight = 0, morale = 0;
            foreach (DepartmentState d in g.Departments)
            {
                weight += d.EmployeeCount;
                morale += (long)d.Morale * d.EmployeeCount;
            }
            a.MoraleSum += weight > 0 ? morale / weight : 0;
            foreach (EmployeeVoice v in g.Voices) if (v.Kind == VoiceKind.Overwork) a.OverworkVoiceSum++;
            a.HeadcountSum += headcountBefore;
            a.LeaveSum += GovernanceMath.Max(0, headcountBefore - (int)Headcount(g));
        }

        public static long Headcount(GovernanceState g)
        {
            long n = 0;
            foreach (DepartmentState d in g.Departments) n += d.EmployeeCount;
            return n;
        }

        // 全国の人口加重の品質（0〜1）。QualityIndex.NationalPopWeightedQuality は業界の値なので、会社ごとに同じ重みで取る
        private static Fx CompanyQuality(WorldState s, int c)
        {
            Int128 acc = Int128.Zero; long pop = 0;
            for (int m = 0; m < Dim.Markets; m++)
            {
                long popM = 0;
                for (int seg = 0; seg < Dim.Segments; seg++) popM += s.N[WorldState.IdxMS(m, seg)];
                if (popM <= 0) continue;
                acc += (Int128)QualityIndex.QualityFraction(s, c, m).Raw * popM;
                pop += popM;
            }
            return pop <= 0 ? Fx.Zero : new Fx(DivRound.NarrowToInt64(DivRound.Div(acc, (Int128)pop, Rounding.Floor), "Awards.Quality"));
        }

        // 解約率（加入者加重・Sr.A2n と同じ式を会社ごとに）
        private static Fx CompanyChurn(WorldState s, int c, long subs)
        {
            Int128 acc = Int128.Zero;
            for (int m = 0; m < Dim.Markets; m++)
                for (int seg = 0; seg < Dim.Segments; seg++)
                {
                    int k = WorldState.IdxCMS(c, m, seg);
                    acc += (Int128)s.ChurnAcc[k].Raw * s.SubN[k];
                }
            return new Fx(DivRound.NarrowToInt64(DivRound.Div(acc, (Int128)subs, Rounding.Floor), "Awards.Churn"));
        }

        // 期の売上（BusinessEconomy.Revenue と同じ式: 加入者×料金の和）
        private static Money CompanyRevenue(WorldState s, int c)
        {
            Money rev = Money.Zero;
            for (int m = 0; m < Dim.Markets; m++)
                for (int seg = 0; seg < Dim.Segments; seg++)
                {
                    int k = WorldState.IdxCMS(c, m, seg);
                    if (s.SubN[k] > 0) rev += new Money(s.SubN[k]) * s.P[k].Raw;
                }
            return rev;
        }

        private static long TurnoverBp(AwardState a)
            => a.HeadcountSum <= 0 ? -1 : a.LeaveSum * BpPerOne * a.Quarters / a.HeadcountSum;

        /// <summary>年度末の測定値（純関数の入力）。世界から読むのはここだけ</summary>
        public static AwardMeasure Measure(WorldState s, AwardState a)
        {
            var m = new AwardMeasure { Companies = new AwardCompanyMeasure[Dim.Companies] };
            for (int c = 0; c < Dim.Companies; c++)
            {
                int q = a.ActiveQuarters[c];
                long subs = BusinessEconomy.SubscriberTotal(s, c);
                if (!s.CompaniesArr[c].Active || q == 0 || subs <= 0) continue;
                // 売上の伸びは、残っている最も古い年（最大 3 年前）の年の売上から今年の年の売上まで（Fast 50 型）。1 年まるごと稼働した年だけ比べる
                int years = GovernanceMath.Max(0, GovernanceMath.Min(a.RevenueYearCount, AwardState.RevenueYears));
                long baseRev = years > 0 ? a.RevenueYearsRaw[c * AwardState.RevenueYears + years - 1] : 0;
                bool valid = years > 0 && baseRev > 0 && q == AnnualReview.QuartersPerYear;
                m.Companies[c] = new AwardCompanyMeasure
                {
                    Measured = true,
                    Subs = subs,
                    RevenueGrowthBp = valid ? (a.RevenueSumRaw[c] - baseRev) * BpPerOne / baseRev : 0,
                    GrowthYears = valid ? years : 0,
                    QualityRaw = a.QualitySumRaw[c] / q,
                    ChurnRaw = a.ChurnSumRaw[c] / q,
                };
            }

            GovernanceState g = s.Governance;
            int minTraining = 100;
            foreach (DepartmentState d in g.Departments) minTraining = GovernanceMath.Min(minTraining, d.TrainingCoverage);
            int n = GovernanceMath.Max(1, a.Quarters);
            m.Player = new AwardPlayerMeasure
            {
                MoraleAvg = (int)(a.MoraleSum / n),
                OverworkAvgX100 = a.OverworkVoiceSum * 100 / n,
                TurnoverBp = TurnoverBp(a),
                PrevTurnoverBp = a.PrevTurnoverBp,
                MinTraining = g.Departments.Count == 0 ? 0 : minTraining,
            };
            return m;
        }

        private static long Pct(int pct) => Fx.OneRaw / 100 * pct;

        /// <summary>
        /// 賞の判定（純関数・goal-system §2.2）。判定しない賞（Judged に無い物）は記録を作らない。
        /// 調査の 1 位の賞（AW-02・03・05）は測れた会社の中の最大・最小で、同点はみな受賞。
        /// 認定の賞（AW-01・11）は基準を満たせば受賞（判断 20261125-cc611ff1 の 2A）。材料（部署・声・研修）は自社の統治にしか無いので、
        /// AI 3 社は測らない DEFER(D-121)。
        /// </summary>
        public static AwardRecord[] Judge(AwardMeasure m)
        {
            AwardCompanyMeasure[] cs = m.Companies;
            AwardPlayerMeasure p = m.Player;
            AwardCompanyMeasure me = cs[Player];
            var list = new System.Collections.Generic.List<AwardRecord>();

            // AW-01 働きやすい会社（健康経営の認定型）
            {
                int fail = p.MoraleAvg < AwardParams.WorkplaceMoraleMin ? 1
                    : p.OverworkAvgX100 >= AwardParams.WorkplaceOverworkBelow * 100 ? 2
                    : p.TurnoverBp < 0 || p.TurnoverBp > AwardParams.WorkplaceTurnoverMaxBp ? 3 : 0;
                list.Add(Rec(Workplace, fail == 0 ? 1 : 0, true, p.MoraleAvg, AwardParams.WorkplaceMoraleMin, fail));
            }

            // AW-02 売上がいちばん伸びた会社（Fast 50 型）: 比べられる年数（最大 3 年）の売上の伸び率が全社で 1 位、かつ伸びている。
            // 閾値の欄は比べた年数（三面の「N年の売上の伸び」）
            {
                long best = long.MinValue;
                for (int c = 0; c < cs.Length; c++) if (cs[c].Measured && cs[c].GrowthYears > 0) best = GovernanceMath.Max(best, cs[c].RevenueGrowthBp);
                int mask = 0;
                for (int c = 0; c < cs.Length; c++)
                    if (cs[c].Measured && cs[c].GrowthYears > 0 && cs[c].RevenueGrowthBp == best && best > 0) mask |= 1 << c;
                bool eligible = me.Measured && me.GrowthYears > 0;
                int fail = !eligible ? 0 : me.RevenueGrowthBp <= 0 ? 1 : me.RevenueGrowthBp < best ? 2 : 0;
                list.Add(Rec(Growth, mask, eligible, me.RevenueGrowthBp, me.GrowthYears, fail));
            }

            // AW-03 品質の満足度調査で 1 位（J.D. パワー型）: 品質の年平均が全社で最高
            {
                long best = long.MinValue;
                for (int c = 0; c < cs.Length; c++) if (cs[c].Measured) best = GovernanceMath.Max(best, cs[c].QualityRaw);
                int mask = 0;
                for (int c = 0; c < cs.Length; c++) if (cs[c].Measured && cs[c].QualityRaw == best) mask |= 1 << c;
                list.Add(Rec(Quality, mask, me.Measured, me.QualityRaw, best == long.MinValue ? 0 : best, !me.Measured || me.QualityRaw == best ? 0 : 1));
            }

            // AW-05 顧客満足度調査で 1 位（JCSI 型）: 解約率の年平均が全社で最低
            {
                long best = long.MaxValue;
                for (int c = 0; c < cs.Length; c++) if (cs[c].Measured) best = GovernanceMath.Min(best, cs[c].ChurnRaw);
                int mask = 0;
                for (int c = 0; c < cs.Length; c++) if (cs[c].Measured && cs[c].ChurnRaw == best) mask |= 1 << c;
                list.Add(Rec(Retention, mask, me.Measured, me.ChurnRaw, best == long.MaxValue ? 0 : best, !me.Measured || me.ChurnRaw == best ? 0 : 1));
            }

            // AW-11 人を育てた会社（グッドキャリア型の認定）: 全部署の研修充足 80% 以上・離職率が前年度より低い
            {
                bool prev = p.PrevTurnoverBp >= 0 && p.TurnoverBp >= 0;
                int fail = p.MinTraining < AwardParams.TrainingMinPct ? 1 : !prev || p.TurnoverBp >= p.PrevTurnoverBp ? 2 : 0;
                list.Add(Rec(Training, fail == 0 ? 1 : 0, true, p.MinTraining, AwardParams.TrainingMinPct, fail));
            }
            return list.ToArray();
        }

        private static AwardRecord Rec(int id, int mask, bool eligible, long value, long threshold, int fail)
            => new AwardRecord { AwardId = id, WinnersMask = mask, PlayerEligible = eligible, PlayerValue = value, Threshold = threshold, FailedCondition = fail };

        /// <summary>自社がその記録で受賞したか</summary>
        public static bool PlayerWon(AwardRecord r) => (r.WinnersMask & (1 << Player)) != 0;
    }

    public struct AwardCompanyMeasure
    {
        public bool Measured;         // 稼働していて加入者がいる
        public long Subs;
        public long RevenueGrowthBp;  // GrowthYears 年前の年の売上から今年までの伸び率（bp）
        public int GrowthYears;       // 比べた年数（1〜3）。比べられなければ 0
        public long QualityRaw;       // 品質の年平均（Fx の生値・0〜1）
        public long ChurnRaw;         // 解約率の年平均（Fx の生値）
    }

    public struct AwardPlayerMeasure
    {
        public int MoraleAvg;          // 従業員加重の士気の年平均（0〜100）
        public long OverworkAvgX100;   // 「過重労働」の声の件数の年平均×100
        public long TurnoverBp;        // 年の離職率（bp）。測れなければ -1
        public long PrevTurnoverBp;    // 前年度の離職率（bp）。無ければ -1
        public int MinTraining;        // 年度末の部署の研修充足の最小
    }

    public struct AwardMeasure
    {
        public AwardCompanyMeasure[] Companies;
        public AwardPlayerMeasure Player;
    }
}
