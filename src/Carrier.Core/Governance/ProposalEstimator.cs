using System.Collections.Generic;
using Carrier.Core.Commands;
using Carrier.Core.Economy;
using Carrier.Core.Model;
using Carrier.Core.Rng;
using Carrier.Core.TickPipeline;

namespace Carrier.Core.Governance
{
    public interface IProposalEstimator
    {
        bool CanEstimate(WorldState state);
        ProposalForecast[] Estimate(WorldState state, IReadOnlyList<ProposalState> proposals);
    }

    /// <summary>
    /// 見込みの予測器。<c>MasterSeed</c> を派生値に替えた世界の写しで、束を実行した場合としない場合の 4 期先の差を取る。
    /// 同じ派生シードで両方を回す（共通乱数）ので差は束の効果だけになり、そのシードで実際に起きる将来（選挙・規制・事件）は漏れない。
    /// 返す値は「真の予測」（起案者の歪み・幅を掛ける前）。欄の対応は docs/governance/core-proposal-generator.md「予測器」。
    /// </summary>
    public sealed class ProposalEstimator : IProposalEstimator
    {
        public static readonly ProposalEstimator Default = new ProposalEstimator();
        public const int Horizon = 4;
        private const int Player = 0;
        private const int ForecastPurpose = 7;

        public bool CanEstimate(WorldState state)
        {
            return state.GovernanceMode == GovernanceMode.Ringi && StarterTemplates.IsFullWorld(state);
        }

        public static long ForecastSeed(long masterSeed)
        {
            return (long)Rng.Rng.Draw((ulong)masterSeed, StreamId.Governance, -1, 0, 0, ForecastPurpose, 0);
        }

        private struct Outcome
        {
            public long ShareBp;
            public long QualityTenths;
            public long Revenue, Cost, OperatingIncome, OperatingCf;
            public long CashCapacity;
        }

        public ProposalForecast[] Estimate(WorldState state, IReadOnlyList<ProposalState> proposals)
        {
            var result = new ProposalForecast[proposals.Count];
            if (proposals.Count == 0) return result;
            var session = new Session(state);
            for (int i = 0; i < proposals.Count; i++)
                foreach (bool _ in session.Steps(proposals[i], result, i)) { }
            return result;
        }

        /// <summary>
        /// 1 つの世界の写しに対する予測の続き物。束ごとの予測を Tick.Run 1 回ずつに刻んで進められる（WebGL で 1 フレームに収めるため・PL 裁定 answer-v2 の D）。
        /// 命令なしの 4 期（と人事の変化つきの 4 期）は最初に要ったときに 1 回だけ回して共有する。束の結果は束の順や刻み方によらず <see cref="Estimate"/> と同じ
        /// </summary>
        public sealed class Session
        {
            private readonly WorldState _state;
            private readonly WorldState _fork;
            private WorldState? _baseEnd, _orgBaseEnd;
            private static readonly List<ICommand> None = new List<ICommand>();

            public Session(WorldState state)
            {
                _state = state;
                _fork = state.Clone();
                _fork.MasterSeed = ForecastSeed(state.MasterSeed);
            }

            /// <summary>束 p の真の予測を into[index] に書く。列挙の 1 歩が Tick.Run 1 回まで</summary>
            public IEnumerable<bool> Steps(ProposalState p, ProposalForecast[] into, int index)
            {
                var box = new Box();
                if (_baseEnd == null)
                {
                    foreach (bool step in Run(_fork, None, null, false, box)) yield return step;
                    _baseEnd = box.World;
                }

                List<ICommand>? commands;
                if (!CommandBundleExecutor.TryBuild(p, out commands)) yield break;
                foreach (bool step in Run(_fork, commands!, null, false, box)) yield return step;
                into[index] = Diff(Measure(box.World!, p), Measure(_baseEnd!, p));
                // 人事の稟議（採用・研修・職場の更新）は、部署の期ごとの変化（OrganizationStep）も 4 期回し、対象部署の士気の差を見込みの士気にする（54 点の 102・ringi-spec §2.4 の士気の成分）
                int department = MoraleTarget(p);
                if (department < 0 || _state.Governance == null) yield break;
                if (_orgBaseEnd == null)
                {
                    foreach (bool step in Run(_fork, None, null, true, box)) yield return step;
                    _orgBaseEnd = box.World;
                }

                foreach (bool step in Run(_fork, commands!, p, true, box)) yield return step;
                into[index].MoraleDelta = Clip(MoraleOf(box.World!, department) - MoraleOf(_orgBaseEnd!, department));
            }

            private sealed class Box { public WorldState? World; }

            // 4 期を 1 期ずつ回す。organization は期の確定（GovernanceFlow.RunQuarter）と同じ順: 最初の期を回し、実行した人事の効きを当て、部署の期ごとの変化を当てる。残りの期も回すたびに部署の変化を当てる
            private static IEnumerable<bool> Run(WorldState fork, IReadOnlyList<ICommand> first, ProposalState? executed, bool organization, Box box)
            {
                WorldState s = Tick.Run(fork, first).Next;
                if (organization)
                {
                    if (executed != null) OrganizationStep.ApplyExecuted(s.Governance, executed);
                    OrganizationStep.Run(s);
                }

                yield return false;
                for (int k = 1; k < Horizon; k++)
                {
                    s = Tick.Run(s, None).Next;
                    if (organization) OrganizationStep.Run(s);
                    yield return false;
                }

                box.World = s;
            }
        }
        public ProposalForecast EstimateOne(WorldState state, ProposalState proposal)
        {
            return Estimate(state, new[] { proposal })[0];
        }

        // 条件付き承認・差し戻しで束が変わったとき: 新しい束の真の予測に、原案の「表示 − 真」の差（起案者の誤差と偏り）を足す。
        public static ProposalForecast Reforecast(WorldState state, ProposalState original, List<ProposalAction> actions, ProposalForecast spend, int? region = null, int? segment = null)
        {
            ProposalEstimator e = Default;
            // region・segment は対象を付け替えた束（差し戻しの札「対象」）の測定範囲
            var changed = new ProposalState { Kind = original.Kind, RegionId = region ?? original.RegionId, SegmentId = segment ?? original.SegmentId, Actions = actions };
            ProposalForecast[] t = e.Estimate(state, new[] { original, changed });
            ProposalForecast o = original.Forecast;
            ProposalForecast r = spend;
            r.ShareDeltaBp = Clip(t[1].ShareDeltaBp + o.ShareDeltaBp - t[0].ShareDeltaBp);
            r.ProfitMarginDeltaBp = Clip(t[1].ProfitMarginDeltaBp + o.ProfitMarginDeltaBp - t[0].ProfitMarginDeltaBp);
            r.QualityDelta = t[1].QualityDelta + o.QualityDelta - t[0].QualityDelta;
            r.MoraleDelta = t[1].MoraleDelta + o.MoraleDelta - t[0].MoraleDelta;
            r.CostDelta = new Money(t[1].CostDelta.Raw + o.CostDelta.Raw - t[0].CostDelta.Raw);
            r.CashFlowDelta = new Money(t[1].CashFlowDelta.Raw + o.CashFlowDelta.Raw - t[0].CashFlowDelta.Raw);
            r.RevenueLoss = t[1].RevenueLoss;
            r.FixedCostDelta = t[1].FixedCostDelta;
            // 判定額は束から作り直した値（Spend）に、新しい束の値下げの減収を足す（ringi-spec §7.1）
            r.AuthorityAmount += StarterTemplates.PriceCutLoss(state, actions, r.RevenueLoss);
            return r;
        }

        // 起案者の見立ての見込み（ringi-spec §2.4）: 会社得点の 6 成分それぞれ Δ^＝Δ(100+b)/100＋ε。ε は会社得点の点（各成分を −100〜100 に直した点）で、
        // 6 成分に同じ点を足すので会社得点はちょうど ε 動く（重みの和 100）。点から成分の単位へは ProposalConsultationScoring.Kpis の逆
        // （利益率 1 点＝10bp・シェア 1 点＝5bp・品質と士気 1 点＝0.5・費用と CF 1 点＝前期売上の 0.1%）。支出の欄は shown のまま
        public static ProposalForecast Subjective(ProposalForecast shown, ProposalForecast truth, int bias, int errorPoints, long previousRevenue)
        {
            long k = 100 + bias;
            long money = previousRevenue > 0 ? previousRevenue * errorPoints / 1000 : 0;
            shown.ProfitMarginDeltaBp = Clip(truth.ProfitMarginDeltaBp * k / 100 + errorPoints * 10L);
            shown.ShareDeltaBp = Clip(truth.ShareDeltaBp * k / 100 + errorPoints * 5L);
            shown.QualityDelta = (int)(truth.QualityDelta * k / 100) + errorPoints / 2;
            shown.MoraleDelta = (int)(truth.MoraleDelta * k / 100) + errorPoints / 2;
            shown.CostDelta = new Money(truth.CostDelta.Raw / 100 * k - money);
            shown.CashFlowDelta = new Money(truth.CashFlowDelta.Raw / 100 * k + money);
            shown.RevenueLoss = truth.RevenueLoss;
            shown.FixedCostDelta = truth.FixedCostDelta;
            return shown;
        }

        private static int Clip(long value)
        {
            return (int)GovernanceMath.Max(-10000L, GovernanceMath.Min(10000L, value));
        }

        // 人事の稟議の対象部署（無ければ -1）
        private static int MoraleTarget(ProposalState p)
        {
            if (!StarterTemplates.IsOrganization(p.Kind)) return -1;
            foreach (ProposalAction a in p.Actions)
                if (a.OrganizationEffect != OrganizationEffectKind.None) return a.OrganizationTargetId;
            return -1;
        }

        private static int MoraleOf(WorldState s, int departmentId)
        {
            int at = s.Governance.Departments.FindIndex(d => d.Id == departmentId);
            return at < 0 ? 0 : s.Governance.Departments[at].Morale;
        }

        private static Outcome Measure(WorldState s, ProposalState p)
        {
            var o = new Outcome();
            long sub = 0, pop = 0;
            long qualityAcc = 0, qualityPop = 0;
            for (int m = 0; m < Dim.Markets; m++)
            {
                if (p.RegionId >= 0 && m != p.RegionId) continue;
                long marketPop = 0;
                for (int seg = 0; seg < Dim.Segments; seg++)
                {
                    if (p.SegmentId >= 0 && seg != p.SegmentId) continue;
                    sub += s.SubN[WorldState.IdxCMS(Player, m, seg)];
                    pop += s.N[WorldState.IdxMS(m, seg)];
                    marketPop += s.N[WorldState.IdxMS(m, seg)];
                }

                qualityAcc += QualityIndex.Quality100(s, Player, m).Raw / 1000 * marketPop;
                qualityPop += marketPop;
            }

            o.ShareBp = pop == 0 ? 0 : sub * 10000 / pop;
            o.QualityTenths = qualityPop == 0 ? 0 : qualityAcc / qualityPop * 10000 / Fx.OneRaw;
            for (int k = 1; k <= Horizon; k++)
            {
                o.Revenue += Sr.Read(s, Sr.C7_Revenue, k);
                o.Cost += Sr.Read(s, Sr.C6_OperatingExpense, k);
                o.OperatingIncome += Sr.Read(s, Sr.C8_OperatingIncome, k);
                o.OperatingCf += Sr.Read(s, Sr.C9_OperatingCf, k);
            }

            o.CashCapacity = s.Cash[Player].Raw + s.Undrawn[Player].Raw;
            return o;
        }

        private static long RoundTenths(long d)
        {
            return (d >= 0 ? d + 5 : d - 5) / 10;
        }

        private static ProposalForecast Diff(Outcome with, Outcome without)
        {
            long marginWith = with.Revenue == 0 ? 0 : with.OperatingIncome * 10000 / with.Revenue;
            long marginWithout = without.Revenue == 0 ? 0 : without.OperatingIncome * 10000 / without.Revenue;
            return new ProposalForecast
            {
                ShareDeltaBp = Clip(with.ShareBp - without.ShareBp),
                QualityDelta = Clip(RoundTenths(with.QualityTenths - without.QualityTenths)),
                ProfitMarginDeltaBp = Clip(marginWith - marginWithout),
                CashFlowDelta = new Money(with.OperatingCf - without.OperatingCf),
                RevenueLoss = new Money(without.Revenue - with.Revenue),
                CostDelta = new Money(with.Cost - without.Cost),
                FixedCostDelta = new Money(with.CashCapacity - without.CashCapacity),
            };
        }
    }
}
