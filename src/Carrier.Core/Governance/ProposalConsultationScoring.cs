using System.Collections.Generic;
using Carrier.Core.Model;
using Carrier.Core.Rng;

namespace Carrier.Core.Governance
{
    // 合議の固定誤差・評点・印（97-ringi-spec §3）と、審査点の台帳（§5.1・§4.2）。
    internal static class ProposalConsultationScoring
    {
        private const int ErrorPurpose = 101;

        // 列: 利益率・シェア・品質・コスト・資金・士気。行は DepartmentKind 順（§3 の V の重み）。
        internal static readonly int[][] Weights =
        {
            new[] { 40, 60, 0, 0, 0, 0 },
            new[] { 0, 0, 80, 20, 0, 0 },
            new[] { 0, 0, 60, 0, 0, 40 },
            new[] { 0, 0, 0, 20, 0, 80 },
            new[] { 40, 0, 0, 0, 60, 0 },
            new[] { 30, 30, 0, 0, 40, 0 },
            // 営業企画部は営業と同じ重み、秘書室は企画法務と同じ重み（§3 の表は 6 部署。8 部署にしたときの読み）
            new[] { 40, 60, 0, 0, 0, 0 },
            new[] { 30, 30, 0, 0, 40, 0 },
        };

        // 会社得点の重み（利益率・シェア・品質・コスト・資金・士気＝25・20・20・10・15・10・ringi-spec §2.4）
        private static readonly int[] CompanyWeights = { 25, 20, 20, 10, 15, 10 };

        /// <summary>
        /// 専決得点の主観の部分（§5.1）＝§2.4 の会社得点＋その人の見立ての誤差 ε（合議の印と同じ乱数）＋野心×規模点/500−慎重×リスク点/200（G-05・20261209-8a5e11ed。0.4F の項は足さない）。
        /// 規模点の X は今期の支出・B は起案部署の予算の目安。リスク点は合議と同じ RiskPoints
        /// </summary>
        internal static int SubjectiveCompanyScore(WorldState state, ProposalState p, int officerId, Money previousRevenue)
        {
            EnsureSnapshot(state, p, officerId, previousRevenue);
            int error = p.ConsultationSnapshots[SnapshotIndex(p, officerId)].Error;
            int[] points = Kpis(p.Forecast, previousRevenue);
            int weighted = 0;
            for (int i = 0; i < points.Length; i++) weighted += CompanyWeights[i] * points[i];
            OfficerState o = state.Governance.Officers[ProposalDecisionService.OfficerIndex(state.Governance, officerId)];
            int lead = ProposalDecisionService.DepartmentIndex(state.Governance, p.LeadDepartmentId);
            int scale = ScalePoints(p.Forecast.CurrentQuarterSpend, lead < 0 ? Money.Zero : state.Governance.Departments[lead].BudgetGuide);
            // 切り捨ては 1 回だけ（野心×規模点/500 と 慎重×リスク点/200 を分母 1000 に通分）
            int personality = FloorDiv(o.Ambition * scale * 2 - o.Caution * RiskPoints(state, p.Forecast) * 5, 1000);
            return FloorDiv(weighted, 100) + error + personality;
        }

        /// <summary>
        /// 方針一致 F（policy.md §6）＝clip(−60,60, 5Σ s·m·w)。s は型と地域が合う札の印（全国と当該地域を合算して最大 3）・m は一致度（Core は札を型の完全一致で読むので強の 2。逆風の −1 は 22 型の対応表を Core が持たないので無い）・
        /// w は忖度の歪みの起案だけ正の成分が 2（§4）。合議は w=1 の F を忠誠で受ける（G-03・G-04）
        /// </summary>
        internal static int PolicyAlignment(GovernanceState g, ProposalKind kind, int regionId, bool deference)
        {
            int marks = 0;
            for (int i = 0; i < g.Meeting.ConfirmedPolicies.Count; i++)
            {
                PolicyCard policy = g.Meeting.ConfirmedPolicies[i];
                if (policy.PolicyKind == (int)kind && (policy.RegionId == -1 || policy.RegionId == regionId)) marks += policy.Strength;
            }

            marks = GovernanceMath.Min(GovernanceConstants.PolicyMaxMarks, marks);
            int m = GovernanceConstants.PolicyMatchStrong;
            int w = deference && m > 0 ? GovernanceConstants.PolicyDeferenceWeight : 1;
            return GovernanceMath.Max(-GovernanceConstants.PolicyAlignmentCap, GovernanceMath.Min(GovernanceConstants.PolicyAlignmentCap, GovernanceConstants.PolicyAlignmentFactor * marks * m * w));
        }

        /// <summary>規模点＝clip(0,100,100X/B)（§2.4）。B（部署予算の目安）が 0 以下なら 0（§境界値）</summary>
        internal static int ScalePoints(Money spend, Money budget)
        {
            if (budget.Raw <= 0 || spend.Raw <= 0) return 0;
            System.Int128 points = (System.Int128)100 * spend.Raw / budget.Raw;
            return points > 100 ? 100 : (int)points;
        }

        /// <summary>合議・専決のリスク点＝予測幅＋資金リスク点 L（起案得点と同じ・§2.4 のαの現行値）。品質低下のリスクは算定が未定で 0</summary>
        internal static int RiskPoints(WorldState state, ProposalForecast forecast)
        {
            int risk = GovernanceMath.Max(GovernanceConstants.UndefinedQualityDeclineRisk, GovernanceMath.Max(0, forecast.Width) + ProposalGenerator.CashRisk(state, forecast));
            return GovernanceMath.Min(100, risk);
        }

        /// <summary>§2.4 の会社得点（6 成分の加重平均・誤差なし）。起案得点の主観会社得点は、起案者の見立て（歪み・b・ε を足した見込み）をこれに通す</summary>
        internal static int CompanyScore(ProposalForecast f, Money previousRevenue)
        {
            int[] points = Kpis(f, previousRevenue);
            int weighted = 0;
            for (int i = 0; i < points.Length; i++) weighted += CompanyWeights[i] * points[i];
            return FloorDiv(weighted, 100);
        }

        internal static int ReviewPoints(ProposalState p) { return 1 + FloorDiv(p.Actions.Count - 1, 4); }

        internal static void EnsureSnapshot(WorldState state, ProposalState p, int officerId, Money previousRevenue)
        {
            GovernanceState g = state.Governance;
            if (SnapshotIndex(p, officerId) >= 0) return;
            for (int i = 0; i < g.Proposals.Count; i++)
            {
                int found = g.Proposals[i].SeriesId == p.SeriesId ? SnapshotIndex(g.Proposals[i], officerId) : -1;
                if (found >= 0)
                {
                    p.ConsultationSnapshots.Add(g.Proposals[i].ConsultationSnapshots[found]);
                    return;
                }
            }

            OfficerState o = g.Officers[ProposalDecisionService.OfficerIndex(g, officerId)];
            DepartmentKind kind = g.Departments[ProposalDecisionService.DepartmentIndex(g, o.DepartmentId)].Kind;
            int analysis = (2 * o.Analysis + Expertise(o, kind)) / 3;
            int bound = (100 - analysis) / 3;
            int error = bound == 0 ? 0 : (int)(Carrier.Core.Rng.Rng.Draw((ulong)state.MasterSeed, StreamId.Governance, p.SeriesId, officerId, 0, ErrorPurpose, 0) % (ulong)(2 * bound + 1)) - bound;
            int alignment = PolicyAlignment(g, p.Kind, p.RegionId, false);
            int risk = RiskPoints(state, p.Forecast);
            int empathy = o.Empathy >= 70 && Weights[(int)kind][5] == 0 ? GovernanceMath.Min(0, p.Forecast.MoraleDelta) : 0;
            int[] points = Kpis(p.Forecast, previousRevenue);
            int weighted = 0;
            for (int i = 0; i < points.Length; i++) weighted += Weights[(int)kind][i] * points[i];
            // 切り捨ては最後に 1 回だけ。(楽観-慎重)/5・リスク×(100-攻め)/200・10×忠誠/100×max(0,F)/60 を分母 600 に通分している。
            int numerator = weighted * 6 + (error + empathy) * 600 + (o.Optimism - o.Caution) * 120 - risk * (100 - o.Boldness) * 3 + o.Loyalty * GovernanceMath.Max(0, alignment);
            p.ConsultationSnapshots.Add(new ProposalConsultationSnapshot { OfficerId = officerId, Error = error, EffectiveAnalysis = analysis, PolicyAlignment = alignment, Risk = risk, EmpathyOtherMorale = empathy, Score = FloorDiv(numerator, 600) });
        }

        // 10 点相当は §2.4。基準売上が 0 以下のコスト・資金は不明として UnknownRevenueKpiPoints。
        private static int[] Kpis(ProposalForecast f, Money previousRevenue)
        {
            return new[]
            {
                Clip(FloorDiv(f.ProfitMarginDeltaBp * 10, 100)),
                Clip(FloorDiv(f.ShareDeltaBp * 10, 50)),
                Clip(f.QualityDelta * 2),
                RevenuePoints(-f.CostDelta.Raw, previousRevenue.Raw),
                RevenuePoints(f.CashFlowDelta.Raw, previousRevenue.Raw),
                Clip(f.MoraleDelta * 2),
            };
        }

        private static int RevenuePoints(long delta, long revenue)
        {
            if (revenue <= 0) return GovernanceConstants.UnknownRevenueKpiPoints;
            if (delta >= revenue / 10) return 100;
            if (delta <= -revenue / 10) return -100;
            return (int)FloorDiv(delta * 1000, revenue);
        }

        // EvidenceKey は懸念の根拠 KPI の番号（1=利益率 2=シェア 3=品質 4=コスト 5=資金 6=士気）。
        internal static void WriteMark(GovernanceState g, ProposalState p, RouteSlot slot, Money previousRevenue)
        {
            if (MarkIndex(p, slot) >= 0) return;
            for (int i = p.Consultations.Count - 1; i >= 0; i--) if (p.Consultations[i].DepartmentId == slot.DepartmentId) p.Consultations.RemoveAt(i);
            int score = p.ConsultationSnapshots[SnapshotIndex(p, slot.OfficerId)].Score;
            int verdict = score >= 10 ? GovernanceConstants.VerdictSupport : score <= -10 ? GovernanceConstants.VerdictConcern : GovernanceConstants.VerdictReserve;
            int evidence = 0;
            if (verdict == GovernanceConstants.VerdictConcern)
            {
                OfficerState o = g.Officers[ProposalDecisionService.OfficerIndex(g, slot.OfficerId)];
                int[] row = Weights[(int)g.Departments[ProposalDecisionService.DepartmentIndex(g, o.DepartmentId)].Kind];
                int[] points = Kpis(p.Forecast, previousRevenue);
                int worst = 0;
                for (int i = 0; i < row.Length; i++)
                {
                    if (row[i] == 0 || (evidence != 0 && row[i] * points[i] >= worst)) continue;
                    evidence = i + 1;
                    worst = row[i] * points[i];
                }
            }

            p.Consultations.Add(new ConsultationState { DepartmentId = slot.DepartmentId, OfficerId = slot.OfficerId, Score = score, Verdict = verdict, ConcernTemplateId = evidence, EvidenceKey = evidence });
        }

        // 処理能力は課長8・部長16・執行役員24 に (50+管理)/100（§5.1）。
        internal static int Capacity(GovernanceState g, int officerId)
        {
            OfficerState o = g.Officers[ProposalDecisionService.OfficerIndex(g, officerId)];
            if (o.Specialist) return 0;
            int rank = o.Rank == OfficerRank.SectionChief ? 8 : o.Rank == OfficerRank.Director ? 16 : 24;
            return rank * (50 + o.Management) / 100;
        }

        // 当期の使用点と、前期から繰り越された借越の合計。
        internal static int Outstanding(GovernanceState g, int officerId, TickIndex tick)
        {
            int used = 0;
            int debt = 0;
            for (int i = 0; i < g.ReviewCapacities.Count; i++)
            {
                OfficerReviewCapacity c = g.ReviewCapacities[i];
                if (c.OfficerId != officerId) continue;
                if (c.Quarter.Value == tick.Value) used = c.UsedPoints;
                if (c.Quarter.Value == tick.Value - 1) debt = c.MandatoryDebt;
            }

            return used + debt;
        }

        internal static void Charge(GovernanceState g, ProposalState p, int officerId, TickIndex tick, int cost, bool mandatory)
        {
            g.ReviewReceipts.Add(new ProposalReviewReceipt { ProposalId = p.Id, Version = p.Version, OfficerId = officerId, ReviewStage = ProposalReviewStage.Consultation, Points = cost, IsMandatory = mandatory });
            int index = -1;
            for (int i = 0; i < g.ReviewCapacities.Count; i++) if (g.ReviewCapacities[i].OfficerId == officerId && g.ReviewCapacities[i].Quarter.Value == tick.Value) index = i;
            if (index < 0)
            {
                g.ReviewCapacities.Add(new OfficerReviewCapacity { OfficerId = officerId, Quarter = tick });
                index = g.ReviewCapacities.Count - 1;
            }

            OfficerReviewCapacity row = g.ReviewCapacities[index];
            // 部長（階級が部長の人すべて）が他部署の稟議を審査するときは 点×(1−調整/200)。端数は 1/200 点で持ち越す（R-041）
            OfficerState officer = g.Officers[ProposalDecisionService.OfficerIndex(g, officerId)];
            bool cross = officer.Rank == OfficerRank.Director && officer.DepartmentId != p.LeadDepartmentId;
            int fraction = row.UsedFraction + cost * (cross ? 200 - officer.Coordination : 200);
            row.UsedPoints += fraction / 200;
            row.UsedFraction = fraction % 200;
            g.ReviewCapacities[index] = row;
            row.MandatoryDebt = GovernanceMath.Max(0, Outstanding(g, officerId, tick) - Capacity(g, officerId));
            g.ReviewCapacities[index] = row;
        }

        internal static bool HasReceipt(GovernanceState g, ProposalState p, int officerId)
        {
            for (int i = 0; i < g.ReviewReceipts.Count; i++)
            {
                ProposalReviewReceipt r = g.ReviewReceipts[i];
                if (r.ProposalId == p.Id && r.Version == p.Version && r.OfficerId == officerId && r.ReviewStage == ProposalReviewStage.Consultation) return true;
            }

            return false;
        }

        internal static int MarkIndex(ProposalState p, RouteSlot slot)
        {
            for (int i = 0; i < p.Consultations.Count; i++) if (p.Consultations[i].DepartmentId == slot.DepartmentId && p.Consultations[i].OfficerId == slot.OfficerId) return i;
            return -1;
        }

        private static int SnapshotIndex(ProposalState p, int officerId)
        {
            for (int i = 0; i < p.ConsultationSnapshots.Count; i++) if (p.ConsultationSnapshots[i].OfficerId == officerId) return i;
            return -1;
        }

        internal static int Expertise(OfficerState o, DepartmentKind kind)
        {
            switch (kind)
            {
                case DepartmentKind.Sales:
                case DepartmentKind.SalesPlanning: return o.SalesExpertise;
                case DepartmentKind.Network: return o.NetworkExpertise;
                case DepartmentKind.CustomerCare: return o.CustomerCareExpertise;
                case DepartmentKind.HumanResources: return o.HumanResourcesExpertise;
                case DepartmentKind.Finance: return o.FinanceExpertise;
                default: return o.StrategyLegalExpertise;
            }
        }

        private static int Clip(int value) { return GovernanceMath.Max(-100, GovernanceMath.Min(100, value)); }
        internal static int FloorDiv(int a, int b) { return a % b != 0 && a < 0 ? a / b - 1 : a / b; }
        private static long FloorDiv(long a, long b) { return a % b != 0 && a < 0 ? a / b - 1 : a / b; }
    }
}
