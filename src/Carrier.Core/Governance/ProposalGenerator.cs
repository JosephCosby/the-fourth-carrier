using System;
using System.Collections.Generic;
using Carrier.Core.Economy;
using Carrier.Core.Model;
using Carrier.Core.Politics;
using Carrier.Core.Rng;

namespace Carrier.Core.Governance
{
    public static partial class ProposalGenerator
    {
        // 品質の候補の入口（画面の「案の種なし」の理由も同じ値を読む）: 圏外の拡大は 100 − 被覆 ≥ 20、混雑の解消は苦情の弱さ ≥ 40
        public const int OutOfCoverageMinNeed = 20;
        public const int CongestionMinWeakness = 40;

        private const int Player = 0;
        private const int WorkPerProposal = 1800;
        // 起案の作業点は部署の企画担当の分だけ（ringi-spec §2.2 の N を企画担当の人数と読む・作業点 = 企画担当 × (50 + 士気)）。
        // 企画担当の割合（‰）は部署で違う（現場の多いネットワーク・顧客対応は小さい）。営業部と秘書室は起案しない（市場の稟議は営業企画部）。
        // 較正: 始まりの会社（約 5,000〜6,000 人）で企画担当が 営業企画 約 100・ネットワーク 約 40・顧客対応 約 30・人事 約 30・財務 約 30・企画法務 約 20 人になる（部署の人数を Core に持つ前の員数と同じ起案力・1 期の新しい稟議 3〜10 件）。
        // 人事は 50‰ だと 2 期に 1 件で、加入者の伸びで定員が倍になる間に採用・研修・更新が追いつかず全部承認でも士気が 63→45 に落ちた（100‰ で 56〜60・3 シード×16 期・タスク 20261117-82aa7647）。150‰ は 1 期 10 件を超える。営業企画は 125‰ だと候補（地域獲得が 5〜13 件）を 2〜3 件しか起案できず稟議が少なかったので 300‰（新しい稟議 期平均 3.1→4.8 件・3 シード×16 期・タスク 20261119-9fdc170f）
        // σ_lab を 0.4146→0.283 に下げて社員が約 32% 減った分（r4・c116bda7）、千分率を 4146/2830 倍にして期あたりの起案の件数を保つ
        // （標準の額は目安額 ÷ 起案できる件数なので、件数が減ると 1 件が膨らみ、全部承認の 1 年目の設備投資が売上の 80%→99% になった）
        private static readonly int[] DraftPermilleByKind = { 0, 29, 37, 147, 293, 147, 440, 0 };
        public static int DraftPermille(DepartmentKind kind) => DraftPermilleByKind[(int)kind];
        // 人事部が拾う声の強度の下限（初期強度は 10 から・強度 20 未満は起案まで育っていない）
        // 人事総務部が声を拾う強度の下限（これ未満は拾う確率 0）。部長の返事の「声がまだ弱い」が読む
        internal const int VoicePickStrength = 20;
        private const int MeetingVoiceBonus = 25;
        // 地域シェアの二段の目標（32 点の 11・PL 裁定 answer-v6 の H1）: 15% までは今の傾き、15〜25% はその 1/5、25% 以上は起案しない
        private const int ShareTargetBp = 1500, ShareCeilingBp = 2500;

        private static class GovernanceDrawPurpose
        {
            public const int TargetMisread = 1;
            public const int ScaleOversize = 2;
            public const int BadMix = 3;
            public const int Deference = 4;
            public const int ForecastError = 5;
            public const int ForecastBias = 6;
        }

        public static void Generate(WorldState state)
        {
            Generate(state, null);
        }

        // estimator が渡され、その世界で予測できるとき、候補すべての見込みを予測器の値（真の予測）に起案者の誤差と偏りを掛けたものにし、
        // 起案得点もその見込みで付ける（PL 裁定 4fa283bc の 2: 得点の順に机へ出すので、採用の前に全候補へ掛ける）。歪みの抽選では呼ばない。
        public static void Generate(WorldState state, IProposalEstimator? estimator)
        {
            if (state.GovernanceMode != GovernanceMode.Ringi || state.Tick.Value <= state.Governance.GeneratedThroughTick.Value)
            {
                return;
            }

            GovernanceState governance = state.Governance;
            GovernanceBootstrap.EnsureAuthorityRules(governance); // 型を足す前の保存には新しい型の規程の行が無い（ringi-spec §2.5）
            AddWork(governance);
            Misconduct.ApplyC1Work(state);
            // 前の期に社長が頼み、部署の手が空かず持ち越した稟議を、ほかの候補より先に起案する
            DraftQueuedRequests(state, estimator);
            List<ProposalCandidate> candidates = Scored(state, estimator, Candidates(state), out int reserved);
            // 年度に 1 回しか起案できない中途の課長採用は、得点の高い声由来の人事の稟議に部署の作業点を先に使われて年度ごと落ちないよう、先に採る（得点の順は保つ）
            List<ProposalCandidate> yearly = candidates.FindAll(c => c.Kind == ProposalKind.ExternalHire);
            if (yearly.Count > 0) { candidates.RemoveAll(c => c.Kind == ProposalKind.ExternalHire); candidates.InsertRange(0, yearly); }
            for (int i = 0; i < candidates.Count; i++)
            {
                ProposalCandidate candidate = candidates[i];
                int departmentIndex = Department(governance, candidate.DepartmentId);
                // 22 型（制度対応）は作業点が足りなくても起案する（法定の必須対応・ringi-spec §2.3 の 22。網の部署の作業点が 1 件分に届かない期が続き、90% の義務を落とした・seed 1 p）。
                // 15 型（資金繰りの防衛）も同じ（財務の作業点が 1 件分に届かない期が続き、安全の水準を割ったまま借入の案が出ず、更新料を払えず免許を失って倒産した・seed 25 m・k36）
                if (departmentIndex < 0 || (!HasWork(governance, candidate.DepartmentId) && candidate.Kind != ProposalKind.RegulatoryCompliance && candidate.Kind != ProposalKind.LiquidityDefense && !(candidate.Kind == ProposalKind.Hire && StarterTemplates.AnnualIntakeDue(state))))
                {
                    continue;
                }

                Misconduct.MarkOnDraft(state, Adopt(state, candidate));
            }

            governance.NextProposalSeriesId += reserved;
            if (!governance.Proposals.Exists(p => p.DraftedTick.Value == state.Tick.Value)) DraftRoutine(state, estimator);
            governance.GeneratedThroughTick = state.Tick;
        }

        // 定例の起案（ringi-spec §2.2 起案の下限）: 期首に 1 件も起案されなかった期は、営業企画部がシェアの最も低い市場×客層の地域獲得を必要度 5 で 1 件書く。
        // 地域獲得はシェア 25% 以上で必要度 0 なので、シェアを取った後は候補が尽きて机が空く期があった（gp-supply・20261210-a2d1a51a）
        private const int RoutineNeed = 5;

        private static void DraftRoutine(WorldState state, IProposalEstimator? estimator)
        {
            GovernanceState governance = state.Governance;
            int sales = DepartmentByKind(governance, DepartmentKind.SalesPlanning);
            if (sales < 0 || !StarterTemplates.IsFullWorld(state)) return;
            int market = -1, segment = -1;
            long lowest = long.MaxValue;
            for (int m = 0; m < Dim.Markets; m++)
            {
                if (StarterTemplates.UsoEntryBlocked(state, m)) continue;
                for (int g = 0; g < Dim.Segments; g++)
                {
                    long population = state.N[m * Dim.Segments + g];
                    if (population == 0) continue;
                    long share = state.SubN[WorldState.IdxCMS(Player, m, g)] * 10000 / population;
                    if (share < lowest) { lowest = share; market = m; segment = g; }
                }
            }
            if (market < 0) return;
            var result = new List<ProposalCandidate>();
            AddCandidate(governance, result, NewCandidate(governance, governance.Departments[sales], ProposalKind.CoreRegionAcquisition, market, segment, 0, RoutineNeed));
            DropSuppressed(state, result, 0);
            if (result.Count == 0) return;
            List<ProposalCandidate> scored = Scored(state, estimator, result, out int reserved);
            if (scored.Count > 0 && HasWork(governance, scored[0].DepartmentId)) Misconduct.MarkOnDraft(state, Adopt(state, scored[0]));
            governance.NextProposalSeriesId += reserved;
        }

        // 採点を済ませた候補を稟議にして並べ、起案の作業点を 1 件分使う。部署の作業点の有無は呼び出し側が見る
        private static ProposalState Adopt(WorldState state, ProposalCandidate candidate)
        {
            GovernanceState governance = state.Governance;
            int departmentIndex = Department(governance, candidate.DepartmentId);
            {
                ProposalState proposal = StarterTemplates.FromCandidate(candidate);
                proposal.Id = governance.NextProposalId++;
                proposal.SeriesId = candidate.ReservedSeriesId;
                proposal.Version = 1;
                proposal.DraftedTick = state.Tick;
                proposal.DrafterOfficerId = candidate.DrafterOfficerId;
                proposal.LeadDepartmentId = candidate.DepartmentId;
                proposal.Kind = candidate.Kind;
                proposal.RegionId = candidate.RegionId;
                proposal.SegmentId = candidate.SegmentId;
                proposal.Status = ProposalStatus.Drafted;
                DepartmentState department = governance.Departments[departmentIndex];
                // 定期採用（通常版・ringi-spec §12.1）は年度の定例で、起案の作業点を使わない（7 部署ぶんで人事部が作業点を借り切り、研修などを起案できなくなった）
                if (!(candidate.Kind == ProposalKind.Hire && StarterTemplates.AnnualIntakeDue(state)))
                {
                    department.ProposalWorkPoints -= WorkPerProposal;
                    department.ProposalWorkConsumed += WorkPerProposal;
                }
                // 作業点が足りずに起案した分（22 型）は、次の期以降の作業点から返す
                if (department.ProposalWorkPoints < 0) { department.ProposalWorkOverdraft += -department.ProposalWorkPoints; department.ProposalWorkPoints = 0; }
                governance.Departments[departmentIndex] = department;
                governance.Proposals.Add(proposal);
                if (candidate.Members == null) AddSeriesKey(governance, proposal.SeriesId, candidate, candidate.KeyRegionId, candidate.KeySegmentId, candidate.CauseId, candidate.KeyNeed);
                else foreach (ProposalCandidate m in candidate.Members) if (BundleRegions(proposal).Contains(m.RegionId)) AddSeriesKey(governance, proposal.SeriesId, candidate, m.RegionId, m.SegmentId, m.CauseId, m.Need);
                HiddenError.Initialize(state, proposal, Officer(governance, candidate.DrafterOfficerId), HiddenError.Utilization(department));
                OrganizationStep.LinkVoice(governance, proposal);
                if (proposal.Kind == ProposalKind.ExternalHire) ExternalHire.Record(governance, proposal);
                return proposal;
            }
        }

        private static void AddSeriesKey(GovernanceState governance, int seriesId, ProposalCandidate candidate, int region, int segment, int cause, int need)
        {
            if (governance.SeriesKeys.Exists(x => x.SeriesId == seriesId && x.RegionId == region)) return;
            governance.SeriesKeys.Add(new ProposalSeriesKey { SeriesId = seriesId, DepartmentId = candidate.DepartmentId, Kind = candidate.Kind, RegionId = region, SegmentId = segment, CauseId = cause, Need = need });
        }

        // 候補に歪み・見込み・起案得点を付けて得点の順に返す（採用と作業点の消費はしない）。系列 ID は NextProposalSeriesId から reserved 件を予約する
        private static List<ProposalCandidate> Scored(WorldState state, IProposalEstimator? estimator, List<ProposalCandidate> candidates, out int reserved)
        {
            GovernanceState governance = state.Governance;
            candidates.Sort(CompareKey);
            List<ProposalCandidate> valid = new List<ProposalCandidate>();
            List<ProposalState> standards = new List<ProposalState>();
            for (int i = 0; i < candidates.Count; i++)
            {
                ProposalCandidate candidate = candidates[i];
                ProposalState standard;
                if (!StarterTemplates.TryBuild(state, candidate, out standard))
                {
                    continue;
                }

                candidate.ReservedSeriesId = governance.NextProposalSeriesId + valid.Count;
                candidate.KeyRegionId = candidate.RegionId;
                candidate.KeySegmentId = candidate.SegmentId;
                candidate.KeyNeed = candidate.Need;
                valid.Add(candidate);
                standards.Add(standard);
            }

            var variants = ChooseSplits(state, governance, estimator, valid, standards);
            List<ProposalCandidate> targets = new List<ProposalCandidate>(valid);
            var results = new List<ProposalState>();
            for (int i = 0; i < valid.Count; i++)
            {
                ProposalCandidate candidate = valid[i];
                ProposalState standard = standards[i];
                OfficerState officer = Officer(governance, candidate.DrafterOfficerId);
                int pressure = Pressure(governance, candidate);
                candidate.DistortionKind = candidate.Requested ? 0 : Distortion(state, candidate, officer, pressure);
                ProposalCandidate original = candidate;
                ProposalState result = Copy(standard, candidate.Kind);
                candidate.Standard = Copy(standard, candidate.Kind);
                candidate.Standard.RegionId = candidate.RegionId;
                candidate.Standard.SegmentId = candidate.SegmentId;
                int undistortedRegion = candidate.RegionId, undistortedSegment = candidate.SegmentId, undistortedNeed = candidate.Need;
                // 社長が名指しで頼んだ稟議は、題の地域・規模を部署が書き換えない（歪みを掛けない）。見込みの誤差と偏り・隠れた誤りは付く
                if (!candidate.Requested) Distort(state, targets, ref candidate, result);
                if (!StarterTemplates.IsMechanicallyValid(state, result))
                {
                    result = standard;
                    candidate.RegionId = undistortedRegion;
                    candidate.SegmentId = undistortedSegment;
                    candidate.Need = undistortedNeed;
                }

                result.Forecast = StarterTemplates.BaseForecast(original, result.Actions, StarterTemplates.PreviousRevenue(state));
                Forecast(state, ref candidate, officer, pressure, result);
                candidate.Actions = result.Actions.ToArray();
                // 束の先頭の地域が作れず 1 地域だけ残ったときは、その地域を稟議の地域にする（題の地域と束の地域が食い違っていた・通しプレイ B 版 18）
                if (candidate.Members != null)
                {
                    List<int> built = BundleRegions(result);
                    if (built.Count == 1) candidate.RegionId = built[0];
                }
                result.RegionId = candidate.RegionId;
                result.SegmentId = candidate.SegmentId;
                results.Add(result);
                valid[i] = candidate;
            }

            // 作業点が 1 件分に満たない部署の候補は採られないので予測しない（得点の順は部署の中でしか効かない）。配分の比べで予測した束と同じ束は予測し直さない
            var estimated = new List<ProposalState>();
            var known = new ProposalForecast?[valid.Count];
            var slot = new int[valid.Count];
            bool canEstimate = estimator != null && estimator.CanEstimate(state);
            for (int i = 0; i < valid.Count; i++)
            {
                slot[i] = -1;
                if (!canEstimate || !HasWork(governance, valid[i].DepartmentId)) continue;
                known[i] = Known(variants[i], results[i]);
                if (known[i] != null) continue;
                slot[i] = estimated.Count;
                estimated.Add(results[i]);
            }

            ProposalForecast[] truth = estimated.Count > 0 ? estimator!.Estimate(state, estimated) : new ProposalForecast[0];
            long revenue = Sr.Read(state, Sr.C7_Revenue, 1);
            for (int i = 0; i < valid.Count; i++)
            {
                ProposalCandidate candidate = valid[i];
                ProposalForecast forecast = results[i].Forecast;
                ProposalForecast truthOf = known[i] ?? (slot[i] >= 0 ? truth[slot[i]] : forecast);
                candidate.Truth = known[i] ?? (slot[i] >= 0 ? truth[slot[i]] : (ProposalForecast?)null);
                forecast =ProposalEstimator.Subjective(forecast, truthOf, candidate.Bias, candidate.ErrorPoints, revenue);
                forecast.AuthorityAmount += StarterTemplates.PriceCutLoss(state, results[i].Actions, forecast.RevenueLoss);
                candidate.Forecast = forecast;
                candidate.SubjectiveScore = DraftScore(state, governance, candidate, Officer(governance, candidate.DrafterOfficerId), forecast);
                valid[i] = candidate;
            }

            valid.Sort(CompareScore);
            reserved = valid.Count;
            return valid;
        }

        private static bool HasWork(GovernanceState governance, int departmentId)
        {
            int d = Department(governance, departmentId);
            return d >= 0 && governance.Departments[d].ProposalWorkPoints >= WorkPerProposal && governance.Departments[d].ProposalWorkOverdraft == 0;
        }

        private struct SplitVariant
        {
            public int CapexPercent;
            public int PriceCutPct, AdPercent;
            public ProposalState Proposal;
            public ProposalForecast Truth;
        }

        // 設備と広告の両方を持つ型は、配分 r∈{25,50,75}% を 4 期の真の会社得点（主観の補正なし）で比べて標準束を選ぶ（PL 裁定 answer-v3 の C'）。
        // 25% と 75% は両方作れるときだけ比べる（片方だけだと配分の比べが偏る）。同点は 50→75→25。予測器が無い・作業点の無い部署は 50%
        private static List<SplitVariant>?[] ChooseSplits(WorldState state, GovernanceState governance, IProposalEstimator? estimator, List<ProposalCandidate> valid, List<ProposalState> standards)
        {
            var result = new List<SplitVariant>?[valid.Count];
            if (estimator == null || !estimator.CanEstimate(state)) return result;
            var batch = new List<ProposalState>();
            for (int i = 0; i < valid.Count; i++)
            {
                if (!HasWork(governance, valid[i].DepartmentId)) continue;
                if (valid[i].Kind == ProposalKind.LowPriceService)
                {
                    var prices = new List<SplitVariant>();
                    foreach ((int cut, int ad) in StarterTemplates.LowPriceVariants(valid[i].Need))
                    {
                        ProposalCandidate c = valid[i];
                        c.LowPriceVariant = true; c.PriceCutPct = cut; c.AdPercent = ad;
                        if (!StarterTemplates.TryBuild(state, c, out ProposalState p)) continue;
                        p.Kind = c.Kind; p.RegionId = c.RegionId; p.SegmentId = c.SegmentId;
                        prices.Add(new SplitVariant { PriceCutPct = cut, AdPercent = ad, Proposal = p });
                    }

                    if (prices.Count == 0) continue;
                    result[i] = prices;
                    foreach (SplitVariant v in prices) batch.Add(v.Proposal);
                    continue;
                }

                if (!StarterTemplates.HasSplit(valid[i].Kind)) continue;
                var list = new List<SplitVariant>();
                ProposalState? low = null, high = null;
                foreach (int r in StarterTemplates.CapexPercents)
                {
                    ProposalCandidate c = valid[i];
                    c.CapexPercent = r;
                    if (!StarterTemplates.TryBuild(state, c, out ProposalState p)) continue;
                    p.Kind = c.Kind; p.RegionId = c.RegionId; p.SegmentId = c.SegmentId;
                    if (r == 25) low = p; else if (r == 75) high = p;
                    list.Add(new SplitVariant { CapexPercent = r, Proposal = p });
                }

                if (low == null || high == null) list.RemoveAll(v => v.CapexPercent != 50);
                if (list.Count == 0) continue;
                result[i] = list;
                foreach (SplitVariant v in list) batch.Add(v.Proposal);
            }

            if (batch.Count == 0) return result;
            ProposalForecast[] truth = estimator.Estimate(state, batch);
            var revenue = new Money(Sr.Read(state, Sr.C7_Revenue, 1));
            int k = 0;
            for (int i = 0; i < valid.Count; i++)
            {
                if (result[i] == null) continue;
                List<SplitVariant> list = result[i]!;
                int best = -1, bestScore = int.MinValue;
                for (int j = 0; j < list.Count; j++)
                {
                    SplitVariant v = list[j];
                    v.Truth = truth[k++];
                    list[j] = v;
                    int score = ProposalConsultationScoring.CompanyScore(ProposalEstimator.Subjective(v.Truth, v.Truth, 0, 0, revenue.Raw), revenue);
                    if (score > bestScore) { best = j; bestScore = score; } // 並びが 50→75→25（低価格サービスは今の作りが先）なので、同点は先の物が残る
                }

                ProposalCandidate chosen = valid[i];
                if (chosen.Kind == ProposalKind.LowPriceService) { chosen.LowPriceVariant = true; chosen.PriceCutPct = list[best].PriceCutPct; chosen.AdPercent = list[best].AdPercent; }
                else chosen.CapexPercent = list[best].CapexPercent;
                valid[i] = chosen;
                ProposalState s = list[best].Proposal;
                standards[i] = new ProposalState { Kind = s.Kind, TitleTemplateId = s.TitleTemplateId, ReasonTemplateId = s.ReasonTemplateId, Actions = new List<ProposalAction>(s.Actions), Forecast = s.Forecast };
            }

            return result;
        }

        // 歪みの後の束が配分の比べで予測した束と同じ（対象も命令も同じ）なら、その真の予測
        private static ProposalForecast? Known(List<SplitVariant>? variants, ProposalState result)
        {
            if (variants == null) return null;
            foreach (SplitVariant v in variants)
            {
                if (v.Proposal.RegionId != result.RegionId || v.Proposal.SegmentId != result.SegmentId || v.Proposal.Actions.Count != result.Actions.Count) continue;
                bool same = true;
                for (int i = 0; i < result.Actions.Count && same; i++) same = v.Proposal.Actions[i].Equals(result.Actions[i]);
                if (same) return v.Truth;
            }

            return null;
        }

        /// <summary>この期の起案候補を得点の順に、採用せずに返す（作業点で切る前の全候補。検査と試験が候補の数・種類・得点を読む入口）。state は変えない</summary>
        public static List<ScoredDraft> Drafts(WorldState state, IProposalEstimator? estimator)
        {
            WorldState copy = state.Clone();
            AddWork(copy.Governance); // 標準の規模は期の作業点で決まる（NewCandidate）ので、Generate と同じく先に足す
            var result = new List<ScoredDraft>();
            foreach (ProposalCandidate c in Scored(copy, estimator, Candidates(copy), out _))
            {
                ProposalState p = StarterTemplates.FromCandidate(c);
                p.Kind = c.Kind;
                p.RegionId = c.RegionId;
                p.SegmentId = c.SegmentId;
                p.LeadDepartmentId = c.DepartmentId;
                p.DrafterOfficerId = c.DrafterOfficerId;
                result.Add(new ScoredDraft(p, c.SubjectiveScore, c.DistortionKind, c.Bias, c.ErrorPoints, c.Standard, c.Truth));
            }

            return result;
        }

        /// <summary>§2.4 の会社得点（誤差なし）。起案得点の主観会社得点の元（検査が見込みの得点を読む入口）</summary>
        public static int CompanyScoreOf(ProposalForecast forecast, Money previousRevenue) => ProposalConsultationScoring.CompanyScore(forecast, previousRevenue);

        /// <summary>
        /// 起案得点（ringi-spec §2.4・PL 裁定 pl-k29 の 1）＝主観会社得点＋0.6F＋野心×規模点/500−慎重×リスク点/250＋声の加点。
        /// 得点の符号で候補を除かず、得点の順に作業点の範囲で出す（§2.2）。主観会社得点は起案者の見立ての見込み（歪み・b・ε を足した後）の会社得点。
        /// F は ProposalConsultationScoring.PolicyAlignment（一致度 m は Core が型の完全一致だけなので強の 2・忖度の歪みの起案は正の成分の重み w が 2・policy.md §6）。
        /// 規模点＝clip(0,100,100X/B)・X＝今期の支出・B＝起案部署の予算の目安（0 以下なら規模点 0）。声の加点は VoiceBonus。
        /// リスク点＝予測幅＋資金リスク点（§2.4 のαの現行値・PL 裁定 answer-v6 の H3）。G-03〜05（20261209-8a5e11ed）
        /// </summary>
        internal static int DraftScore(WorldState state, GovernanceState governance, ProposalCandidate candidate, OfficerState officer, ProposalForecast forecast)
        {
            int subjective = ProposalConsultationScoring.CompanyScore(forecast, new Money(Sr.Read(state, Sr.C7_Revenue, 1)));
            int fit = ProposalConsultationScoring.PolicyAlignment(governance, candidate.Kind, candidate.RegionId, candidate.DistortionKind == DeferenceDistortion);
            int dept = Department(governance, candidate.DepartmentId);
            int scale = ProposalConsultationScoring.ScalePoints(forecast.CurrentQuarterSpend, dept >= 0 ? governance.Departments[dept].BudgetGuide : Money.Zero);
            return subjective + fit * 6 / 10 + officer.Ambition * scale / 500 - officer.Caution * (forecast.Width + CashRisk(state, forecast)) / 250 + VoiceBonus(candidate);
        }

        /// <summary>声の加点＝強度／2（ringi-spec §11.1「拾った声は起案得点へ強度／2」）。声から作った人事の候補（採用・研修・職場の更新）だけで、Need が声の強度。忖度の歪み（§2.5 の表「声・弱点の優先度半減」）が当たった起案者は半分</summary>
        // Distortion が返す歪みの番号（1 対象誤認・2 規模過大・3 組合せ不良・4 忖度）
        private const int DeferenceDistortion = 4;

        internal static int VoiceBonus(ProposalCandidate candidate)
        {
            if (candidate.Kind != ProposalKind.Hire && candidate.Kind != ProposalKind.Training && candidate.Kind != ProposalKind.Renewal) return 0;
            int bonus = candidate.Need / 2;
            return candidate.DistortionKind == DeferenceDistortion ? bonus / 2 : bonus;
        }

        /// <summary>資金リスク点 L＝ceil(25×不足/安全資金)。不足＝max(0, 安全資金−実行直後の使用可能現金)。将来の収益は含めない（PL 裁定 answer-v6 の H3）</summary>
        internal static int CashRisk(WorldState state, ProposalForecast forecast)
        {
            long safe = AuctionBidding.CashOpexPerTick(state, Player).Raw * GovernanceConstants.SafeCashQuarters;
            long shortfall = GovernanceMath.Max(0L, safe - (StarterTemplates.UsableCash(state) - forecast.CurrentQuarterSpend.Raw));
            Int128 scaled = (Int128)CashRiskPoints * shortfall, d = GovernanceMath.Max(1L, safe);
            Int128 risk = (scaled + d - 1) / d;
            return risk > int.MaxValue ? int.MaxValue : (int)risk;
        }

        private static void AddWork(GovernanceState governance)
        {
            for (int i = 0; i < governance.Departments.Count; i++)
            {
                DepartmentState department = governance.Departments[i];
                int added = (int)((long)department.EmployeeCount * DraftPermille(department.Kind) * (50 + department.Morale) / 1000);
                int repay = GovernanceMath.Min(added, department.ProposalWorkOverdraft);
                department.ProposalWorkOverdraft -= repay;
                added -= repay;
                // 積立の上限は 2 期分だが、1 件分（WorkPerProposal）は下回らない。部署の期の作業点が 1 件分の半分未満（顧客対応 士気 0 で 570）だと上限 2 期分が 1 件分に届かず、何期ためても 1 件も起案できなかった（gp-supply・20261210-a2d1a51a）
                department.ProposalWorkPoints = GovernanceMath.Min(GovernanceMath.Max(added * 2, WorkPerProposal), department.ProposalWorkPoints + added);
                department.ProposalWorkAvailable = department.ProposalWorkPoints;
                department.ProposalWorkConsumed = 0;
                governance.Departments[i] = department;
            }
        }

        private static List<ProposalCandidate> Candidates(WorldState state)
        {
            GovernanceState governance = state.Governance;
            List<ProposalCandidate> result = new List<ProposalCandidate>();
            // 市場・料金の稟議は営業企画部が起案する（人物設定の組織・S19）
            int sales = DepartmentByKind(governance, DepartmentKind.SalesPlanning);
            if (sales >= 0)
            {
                for (int market = 0; market < Dim.Markets; market++)
                {
                    for (int segment = 0; segment < Dim.Segments; segment++)
                    {
                        long population = state.N[market * Dim.Segments + segment];
                        long share = population == 0 ? 0 : state.SubN[WorldState.IdxCMS(Player, market, segment)] * 10000 / population;
                        // 必要度の段（answer-v6 の H1）は創業の大きさの国の人口比で決めたので、国の大きさで割り戻す（20261121-e7a18369）
                        int need = ShareNeed(share * state.DemandScalePct / 100);
                        if (need > 0 && !StarterTemplates.UsoEntryBlocked(state, market))
                        {
                            AddCandidate(governance, result, NewCandidate(governance, governance.Departments[sales], ProposalKind.CoreRegionAcquisition, market, segment, 0, need));
                        }
                    }
                }
            }

            int network = DepartmentByKind(governance, DepartmentKind.Network);
            if (network >= 0)
            {
                for (int i = 0; i < governance.CustomerSignals.Count; i++)
                {
                    CustomerSignal signal = governance.CustomerSignals[i];
                    if (signal.Kind == SignalKind.Congestion && signal.IsKnown && signal.Weakness >= CongestionMinWeakness)
                    {
                        AddCandidate(governance, result, NewCandidate(governance, governance.Departments[network], ProposalKind.CongestionRelief, signal.RegionId, -1, signal.RegionId, signal.Weakness));
                    }
                }
            }

            int finance = DepartmentByKind(governance, DepartmentKind.Finance);
            if (finance >= 0)
            {
                Money safe = AuctionBidding.CashOpexPerTick(state, Player) * GovernanceConstants.SafeCashQuarters + StarterTemplates.RenewalReserve(state);
                long shortfall = safe.Raw - StarterTemplates.UsableCash(state);
                if (safe.Raw > 0 && shortfall > 0)
                {
                    AddCandidate(governance, result, NewCandidate(governance, governance.Departments[finance], ProposalKind.LiquidityDefense, -1, -1, 0, GovernanceMath.Min(100, (int)(shortfall * 100 / safe.Raw))));
                }
            }

            // 人事部が社員の声を拾って起案する（ringi-spec §11.1・§12.1）。残業・人手不足・苦情疲れは採用、研修不足は研修、設備が古いは職場の更新。
            // 対象の部署は CauseId（歪みで付け替わらない）、重複の鍵は SegmentId に部署 ID。起案得点の Need は声の強度
            int hr = DepartmentByKind(governance, DepartmentKind.HumanResources);
            if (hr >= 0)
            {
                foreach (EmployeeVoice voice in governance.Voices)
                {
                    int pick = PickChance(governance, voice, governance.Meeting.AgendaVoiceIds.Contains(voice.Id));
                    if (pick <= 0) continue;
                    ulong roll = OrganizationStep.PickRoll(state, voice);
                    if ((int)(roll % 100UL) >= pick) continue;
                    ProposalKind kind = voice.Kind == VoiceKind.TrainingGap ? ProposalKind.Training : voice.Kind == VoiceKind.WorkplaceAging ? ProposalKind.Renewal : ProposalKind.Hire;
                    AddCandidate(governance, result, NewCandidate(governance, governance.Departments[hr], kind, -1, voice.DepartmentId, voice.DepartmentId, voice.Strength));
                }

                // 定期採用（通常版・ringi-spec §12.1）: 年度の第 1 四半期に部署ごとに起案する
                if (StarterTemplates.AnnualIntakeDue(state))
                    foreach (DepartmentState d in governance.Departments)
                        if (d.Kind != DepartmentKind.Secretariat && StarterTemplates.AnnualIntakeHeads(state, d) > 0)
                            AddCandidate(governance, result, NewCandidate(governance, governance.Departments[hr], ProposalKind.Hire, -1, d.Id, d.Id, 100));
            }

            // 部長の増員（R-041）。審査の借越が 2 期続いたら人事総務部が起案する。構造の不足なので声より先に起案の作業点を使う（Need 100）
            if (hr >= 0 && OfficerPromotion.IsDue(governance, state.Tick))
                AddCandidate(governance, result, NewCandidate(governance, governance.Departments[hr], ProposalKind.Promotion, -1, -1, 0, 100));

            // 中途の課長採用（ringi-spec §12.1 外部管理職採用）。年度の初めの期に負荷の最も高い部署へ。配属先は CauseId に持つ
            int hireDepartment = hr >= 0 ? ExternalHire.DueDepartment(state) : -1;
            if (hireDepartment > 0)
                AddCandidate(governance, result, NewCandidate(governance, governance.Departments[hr], ProposalKind.ExternalHire, -1, -1, hireDepartment, 100));

            DropSuppressed(state, result, 0);
            AddAlphaCandidates(state, result);
            return result;
        }

        // 却下の後に会議で確定した方針の札が、この候補の型と地域に当たる（起案得点の F と同じ当て方）なら方針変更として抑止を解く（ringi-spec §4.1）
        private static bool PolicyChangedSince(GovernanceState g, ProposalCandidate c, int seriesId)
        {
            int r = g.RejectionSuppressions.FindIndex(x => x.SeriesId == seriesId);
            if (r < 0) return false;
            TickIndex rejected = g.RejectionSuppressions[r].RejectedQuarter;
            return g.Meeting.ConfirmedPolicies.Exists(p => p.PolicyKind == (int)c.Kind && p.Strength > 0 && (p.RegionId == -1 || p.RegionId == c.RegionId) && p.EffectiveTick.Value > rejected.Value);
        }

        // 却下した稟議と同じ鍵（部署×型×地域×客層×起因）の候補を、却下の翌期から 4 期落とす（ringi-spec §4.1 の却下の行）。束ねる前に落とすので、束は残りの地域で組む。社長が頼んだ稟議はここを通らない
        private static void DropSuppressed(WorldState state, List<ProposalCandidate> result, int from)
        {
            GovernanceState g = state.Governance;
            if (g.RejectionSuppressions.Count == 0) return;
            for (int i = result.Count - 1; i >= from; i--)
            {
                ProposalCandidate c = result[i];
                if (c.Kind == ProposalKind.ExternalHire) continue; // 候補が年度ごとに別人なので、前の年度の却下で今年度を止めない
                if (g.SeriesKeys.Exists(k => k.DepartmentId == c.DepartmentId && k.Kind == c.Kind && k.RegionId == c.RegionId && k.SegmentId == c.SegmentId && k.CauseId == c.CauseId && ProposalPresidentDecision.IsSuppressed(g, k.SeriesId, state.Tick, c.Need, default) && !PolicyChangedSince(g, c, k.SeriesId)))
                    result.RemoveAt(i);
            }
        }

        /// <summary>
        /// 人事総務部がこの声を次の起案で拾う確率（%）。強度が足りない・もう稟議に結ばれた声は 0。
        /// p_拾う = clip(0,95, 20 + 0.45共感 + 0.25傾聴 + 0.2強度 − 0.25野心 + 会議加点)%（ringi-spec §11.1）。会議加点 25 は議題に載った声（MeetingState.AgendaVoiceIds）だけ。聞き手は人事総務部の起案者
        /// </summary>
        public static int PickChance(GovernanceState governance, EmployeeVoice voice, bool onAgenda)
        {
            if (voice.Strength < VoicePickStrength || voice.RelatedProposalId != 0) return 0;
            int hr = DepartmentByKind(governance, DepartmentKind.HumanResources);
            if (hr < 0) return 0;
            OfficerState listener = SelectOfficer(governance, governance.Departments[hr]);
            int bonus = onAgenda ? MeetingVoiceBonus : 0;
            return GovernanceMath.Max(0, GovernanceMath.Min(95, 20 + 45 * listener.Empathy / 100 + 25 * listener.Listening / 100 + 20 * voice.Strength / 100 - 25 * listener.Ambition / 100 + bonus));
        }

        private static void AddCandidate(GovernanceState governance, List<ProposalCandidate> result, ProposalCandidate candidate)
        {
            for (int i = 0; i < governance.Proposals.Count; i++)
            {
                ProposalState proposal = governance.Proposals[i];
                // 中途の課長採用の「同時 1 件」は ExternalHire.DueDepartment が見る（札なしで差し戻した前年度の稟議が今年度を止めない）。
                // 新しい版がある版は数えない（差し戻した版は札なしの Returned のまま残り、新しい版が実行された後も同じ種類・地域の起案を以後ずっと止めた・通常版の関門の 22 型）
                if (candidate.Kind != ProposalKind.ExternalHire && !governance.Proposals.Exists(y => y.SeriesId == proposal.SeriesId && y.Version > proposal.Version) && proposal.Status != ProposalStatus.Executed && proposal.Status != ProposalStatus.Rejected && !(proposal.Status == ProposalStatus.Returned && proposal.ReturnReasonCardId != 0) && proposal.LeadDepartmentId == candidate.DepartmentId && proposal.Kind == candidate.Kind && proposal.SegmentId == candidate.SegmentId && (proposal.RegionId == candidate.RegionId || BundleRegions(proposal).Contains(candidate.RegionId)))
                {
                    return;
                }
            }

            for (int i = 0; i < result.Count; i++)
            {
                if (CompareKey(result[i], candidate) == 0)
                {
                    if (candidate.Need > result[i].Need)
                    {
                        result[i] = candidate;
                    }

                    return;
                }
            }

            result.Add(candidate);
        }

        /// <summary>稟議の対象の地域（設備・料金の命令の地域を出てきた順に重複なく。命令に地域が無ければ RegionId だけ）。束の稟議は複数（32 点の 8）</summary>
        public static List<int> BundleRegions(ProposalState proposal)
        {
            var regions = new List<int>();
            foreach (ProposalAction a in proposal.Actions)
                if ((a.CommandId == GovernanceConstants.CommandIdPlaceCapex || a.CommandId == GovernanceConstants.CommandIdSetPlanPrice) && a.Target0 >= 0 && !regions.Contains(a.Target0)) regions.Add(a.Target0);
            if (regions.Count == 0) regions.Add(proposal.RegionId);
            return regions;
        }

        /// <summary>エリア獲得の必要度（0〜100）。0%：85・15%：10・20%：5・25% 以上：0（PL 裁定 answer-v6 の H1）</summary>
        public static int ShareNeed(long shareBp)
        {
            if (shareBp >= ShareCeilingBp) return 0;
            if (shareBp >= ShareTargetBp) return (int)CeilDiv(ShareCeilingBp - shareBp, 100);
            return (int)GovernanceMath.Min(100L, GovernanceMath.Max(0L, 10 + CeilDiv(ShareTargetBp - shareBp, 20)));
        }

        private static long CeilDiv(long a, long b) => a >= 0 ? (a + b - 1) / b : -((-a) / b);

        private static ProposalCandidate NewCandidate(GovernanceState governance, DepartmentState department, ProposalKind kind, int region, int segment, int cause, int need)
        {
            OfficerState officer = SelectOfficer(governance, department);
            int proposable = GovernanceMath.Max(1, department.ProposalWorkPoints / WorkPerProposal);
            return new ProposalCandidate
            {
                DepartmentId = department.Id,
                Kind = kind,
                RegionId = region,
                SegmentId = segment,
                CauseId = cause,
                Need = need,
                DrafterOfficerId = officer.Id,
                StandardSize = new Money(department.BudgetGuide.Raw * need / (100 * proposable)),
            };
        }

        /// <summary>
        /// 歪みの抽選率（bp）。分析 40 未満・楽観 70 以上・忠誠 70 以上のどれかは 5000、そうでなく分析 70 以上かつ慎重 60 以上は 1200、ほかは 2500。
        /// 重なれば 5000 を優先。人物の境界で段になる初期バランス値で、閾値に実証の根拠は無い（ringi-spec §2.4・PL 裁定 answer-v10 の M1）
        /// </summary>
        public static int DistortionRateBp(OfficerState officer)
        {
            if (officer.Analysis < 40 || officer.Optimism >= 70 || officer.Loyalty >= 70) return 5000;
            return officer.Analysis >= 70 && officer.Caution >= 60 ? 1200 : 2500;
        }

        private static int Distortion(WorldState state, ProposalCandidate candidate, OfficerState officer, int pressure)
        {
            ulong first = Draw(state, candidate, GovernanceDrawPurpose.TargetMisread);
            Draw(state, candidate, GovernanceDrawPurpose.ScaleOversize);
            Draw(state, candidate, GovernanceDrawPurpose.BadMix);
            Draw(state, candidate, GovernanceDrawPurpose.Deference);
            Draw(state, candidate, GovernanceDrawPurpose.ForecastError);
            Draw(state, candidate, GovernanceDrawPurpose.ForecastBias);
            if (first / 100UL % 10000UL >= (ulong)DistortionRateBp(officer))
            {
                return 0;
            }
            int kind = (int)(first % 100UL);
            return kind < 30 ? 1 : kind < 60 ? 2 : kind < 80 ? 3 : 4;
        }

        // 束の設備・料金の行の地域・セグメントを付け替える。対象誤認の歪みと、差し戻しの札「対象」（ProposalReturnCards）が共用する。
        internal static void Retarget(WorldState state, List<ProposalAction> actions, int region, int segment)
        {
            for (int i = 0; i < actions.Count; i++)
            {
                ProposalAction action = actions[i];
                if (action.CommandId == 3)
                {
                    // 価格の額は元の市場・セグメントの現行価格に対する割合。付け替え先の現行価格に同じ割合で当てる（額を写すと別市場の価格水準になる）。
                    long from = state.P[WorldState.IdxCMS(Player, action.Target0, action.Target1)].Raw;
                    long to = state.P[WorldState.IdxCMS(Player, region, segment)].Raw;
                    if (from > 0)
                    {
                        action.Amount = new Money((long)((Int128)action.Amount.Raw * to / from));
                    }

                    action.Target1 = segment;
                }

                if (action.CommandId == 1 || action.CommandId == 3)
                {
                    action.Target0 = region;
                }
                actions[i] = action;
            }
        }

        // 現在の State で同じ種類の候補を作り直し、必要度が最大の対象（同点は部署・地域・セグメントの昇順）を返す。
        // 未終結の稟議による候補の除外は外す（稟議自身が候補を塞ぐため）。Proposals を一時的に空の一覧と入れ替えて戻すので State は変わらない。
        internal static bool TryMaxNeedTarget(WorldState state, ProposalKind kind, out int region, out int segment)
        {
            region = -1;
            segment = -1;
            GovernanceState governance = state.Governance;
            List<ProposalState> saved = governance.Proposals;
            List<ProposalCandidate> same;
            governance.Proposals = new List<ProposalState>();
            try { same = Candidates(state).FindAll(x => x.Kind == kind); }
            finally { governance.Proposals = saved; }
            if (same.Count == 0) return false;
            ProposalCandidate best = same[0];
            for (int i = 1; i < same.Count; i++)
                if (same[i].Need > best.Need || (same[i].Need == best.Need && CompareKey(same[i], best) < 0)) best = same[i];
            region = best.RegionId;
            segment = best.SegmentId;
            return true;
        }

        private static void Distort(WorldState state, List<ProposalCandidate> candidates, ref ProposalCandidate candidate, ProposalState proposal)
        {
            // 束は対象を 1 地域へ付け替えると同じ地域の料金が重なるので、対象誤認では変えない
            if (candidate.DistortionKind == 1 && candidate.Members == null)
            {
                ProposalKind kind = candidate.Kind;
                // 同じ型の別の対象のうち必要度が最小の物へ、元の規模のまま付け替える。最小が元より小さくなければ変えない（PL 裁定 answer-v9 の L1）
                int self = candidate.RegionId, selfSeg = candidate.SegmentId;
                List<ProposalCandidate> same = candidates.FindAll(x => x.Kind == kind && x.Members == null && (x.RegionId != self || x.SegmentId != selfSeg));
                int minNeed = int.MaxValue;
                foreach (ProposalCandidate x in same) minNeed = GovernanceMath.Min(minNeed, x.Need);
                if (same.Count == 0 || minNeed >= candidate.Need) return;
                same.RemoveAll(x => x.Need != minNeed);
                same.Sort(CompareKey);
                ProposalCandidate target = same[(int)(Draw(state, candidate, GovernanceDrawPurpose.ScaleOversize) % (ulong)same.Count)];
                candidate.RegionId = target.RegionId;
                candidate.SegmentId = target.SegmentId;
                candidate.Need = target.Need;
                Retarget(state, proposal.Actions, target.RegionId, target.SegmentId);
            }
            else if (candidate.DistortionKind == 2)
            {
                for (int i = 0; i < proposal.Actions.Count; i++)
                {
                    ProposalAction action = proposal.Actions[i];
                    // 規模過大（PL 裁定 answer-v9 の L2）: 設備 ×2.5、広告は増やす案だけ増分を 1 件の幅 50bp に、料金は今の料金からの変化率を 2 倍（向きは保つ）
                    if (action.CommandId == 1)
                    {
                        action.Amount = new Money(action.Amount.Raw * 5 / 2);
                    }

                    if (action.CommandId == 4)
                    {
                        long baseBp = action.Quantity;
                        if (action.RateBp > baseBp) action.RateBp = (int)(baseBp + StarterTemplates.MaxAdStepBp);
                    }

                    if (action.CommandId == 3)
                    {
                        Money price = state.P[WorldState.IdxCMS(Player, action.Target0, action.Target1)];
                        action.Amount = new Money(price.Raw + 2 * (action.Amount.Raw - price.Raw));
                    }
                    proposal.Actions[i] = action;
                }
            }
            else if (candidate.DistortionKind == 3)
            {
                if (candidate.Kind == ProposalKind.LiquidityDefense)
                {
                    long total = 0;
                    for (int i = 0; i < proposal.Actions.Count; i++)
                    {
                        total += proposal.Actions[i].Amount.Raw;
                    }

                    // 国債だけで埋まる束にも借入の行を作る（売却の行を消すだけだと束が変わらない）。枠を超えたら後の再検証で標準束へ戻る
                    proposal.Actions.Clear();
                    proposal.Actions.Add(new ProposalAction { Sequence = 0, CommandId = 8, Target0 = 0, Amount = new Money(total) });
                }
                else
                {
                    // 広告の設定を、どの型も標準＋100bp にする（54 点の 107 へのユーザーの答え A・獲得強化の 0 は得になる稟議だったので選び直しの『あ』でそろえた・タスク 20261116-55a8f399）。
                    // 社長が広告の欄を見て見抜ける形。配分の逆転（answer-v3 の C'）は答えと食い違っていたのでやめた
                    for (int i = 0; i < proposal.Actions.Count; i++)
                    {
                        if (proposal.Actions[i].CommandId == 4)
                        {
                            ProposalAction action = proposal.Actions[i];
                            // 1 件の幅 50bp の 2 倍。設定の 2 倍は起案時の設定に比例して戻せない（PL 裁定 answer-combo の Y1-2）
                            action.RateBp += 2 * (int)StarterTemplates.MaxAdStepBp;
                            proposal.Actions[i] = action;
                        }
                    }
                }
            }
        }

        // 起案者の見立て（ringi-spec §2.4）: Δ^＝Δ(100+b)/100＋ε。ε は 6 成分で同じ向き・同じ点（PL 裁定 answer-v2 の A。z と幅は answer-v6 の H2）。
        // 成分ごとに独立に振ると会社得点で打ち消し合い、能力が順位に効かない。見込みへの掛け方は ProposalEstimator.Subjective
        private static void Forecast(WorldState state, ref ProposalCandidate candidate, OfficerState officer, int pressure, ProposalState proposal)
        {
            int ability = (2 * officer.Analysis + Expertise(officer, KindDepartment(candidate.Kind))) / 3;
            // 幅は下限 5 点（能力 100 でも外れる）、z は +1 が 60%（楽観の偏り）。PL 裁定 answer-v6 の H2
            int width = GovernanceMath.Max(MinForecastWidth, (300 - 2 * officer.Analysis - Expertise(officer, KindDepartment(candidate.Kind)) + 11) / 12);
            int z = Draw(state, candidate, GovernanceDrawPurpose.ForecastError) % 100UL < OptimisticZPercent ? 1 : -1;
            candidate.Bias = (100 - ability) * (officer.Optimism - 50) / 100 + officer.Loyalty * pressure / (5 * PressureThirds);
            candidate.ErrorPoints = width * z;
            proposal.Forecast.Width = width;
        }

        private static ulong Draw(WorldState state, ProposalCandidate candidate, int purpose)
        {
            return Carrier.Core.Rng.Rng.Draw((ulong)state.MasterSeed, StreamId.Governance, candidate.ReservedSeriesId, state.Tick.Value, (int)candidate.Kind, purpose, 0);
        }

        // 方針圧は「正の一致がある札の最大の強さ／3」（policy.md §2）。0〜1 の割合を 3 分の 1 単位の整数（0〜3）で持ち、使う式で 3 で割る（強さ 1・2 が 0 に丸められていた）
        private const int PressureThirds = 3;
        private const int MinForecastWidth = 5, OptimisticZPercent = 60, CashRiskPoints = 25;

        private static int Pressure(GovernanceState governance, ProposalCandidate candidate)
        {
            int result = 0;
            for (int i = 0; i < governance.Meeting.ConfirmedPolicies.Count; i++)
            {
                PolicyCard policy = governance.Meeting.ConfirmedPolicies[i];
                if (policy.PolicyKind == (int)candidate.Kind && (policy.RegionId == -1 || policy.RegionId == candidate.RegionId))
                {
                    result = GovernanceMath.Max(result, GovernanceMath.Min(PressureThirds, policy.Strength));
                }
            }

            return result;
        }

        private static ProposalState Copy(ProposalState source, ProposalKind kind)
        {
            return new ProposalState
            {
                Kind = kind,
                TitleTemplateId = source.TitleTemplateId,
                ReasonTemplateId = source.ReasonTemplateId,
                Actions = new List<ProposalAction>(source.Actions),
                Forecast = source.Forecast,
            };
        }

        private static OfficerState SelectOfficer(GovernanceState governance, DepartmentState department)
        {
            OfficerState result = new OfficerState();
            int score = Int32.MinValue;
            for (int i = 0; i < governance.Officers.Count; i++)
            {
                // 昇進で増えた部長（責任者でない部長）は起案者から外れる（R-041・課長と主任専門員が起案する）
                if (governance.Officers[i].DepartmentId == department.Id && !(governance.Officers[i].Rank == OfficerRank.Director && governance.Officers[i].Id != department.LeaderOfficerId))
                {
                    OfficerState officer = governance.Officers[i];
                    // 専門性＋実行−現在の起案負荷×10（ringi-spec §2.2 の 3）。負荷は本人が起案して終わっていない稟議の数
                    int value = officer.Execution + Expertise(officer, department.Kind) - 10 * OpenDrafts(governance, officer.Id);
                    if (value > score || value == score && officer.Id < result.Id)
                    {
                        result = officer;
                        score = value;
                    }
                }
            }
            return result;
        }

        private static int OpenDrafts(GovernanceState governance, int officerId)
        {
            int count = 0;
            foreach (ProposalState p in governance.Proposals)
                if (p.DrafterOfficerId == officerId && p.Status != ProposalStatus.Executed && p.Status != ProposalStatus.Rejected && !(p.Status == ProposalStatus.Returned && p.ReturnReasonCardId != 0)) count++;
            return count;
        }

        private static OfficerState Officer(GovernanceState governance, int id)
        {
            for (int i = 0; i < governance.Officers.Count; i++)
            {
                if (governance.Officers[i].Id == id)
                {
                    return governance.Officers[i];
                }
            }
            return new OfficerState();
        }

        private static int DepartmentByKind(GovernanceState governance, DepartmentKind kind)
        {
            for (int i = 0; i < governance.Departments.Count; i++)
            {
                if (governance.Departments[i].Kind == kind)
                {
                    return i;
                }
            }
            return -1;
        }

        private static int Department(GovernanceState governance, int id)
        {
            for (int i = 0; i < governance.Departments.Count; i++)
            {
                if (governance.Departments[i].Id == id)
                {
                    return i;
                }
            }
            return -1;
        }

        private static DepartmentKind KindDepartment(ProposalKind kind)
        {
            switch (kind)
            {
                case ProposalKind.CoreRegionAcquisition:
                case ProposalKind.LowPriceService:
                case ProposalKind.ValueUpgrade:
                case ProposalKind.CompetitorCounter:
                case ProposalKind.PriceRevision:
                case ProposalKind.CostReview:
                case ProposalKind.AdIncrease:
                    return DepartmentKind.Sales;
                case ProposalKind.CongestionRelief:
                case ProposalKind.OutOfCoverageExpansion:
                    return DepartmentKind.Network;
                case ProposalKind.ChurnPrevention:
                    return DepartmentKind.CustomerCare;
                case ProposalKind.Hire:
                case ProposalKind.Training:
                case ProposalKind.Renewal:
                case ProposalKind.Promotion:
                case ProposalKind.ExternalHire:
                    return DepartmentKind.HumanResources;
                case ProposalKind.RegulatoryCompliance:
                case ProposalKind.SpectrumAcquisition:
                    return DepartmentKind.Network;
                default:
                    return DepartmentKind.Finance;
            }
        }

        // 合議と同じ部署の専門性（ringi-spec §2.3・§2.4）。人事総務・企画法務・秘書室も 0 にしない
        private static int Expertise(OfficerState officer, DepartmentKind kind) => ProposalConsultationScoring.Expertise(officer, kind);

        private static int Clip(int value)
        {
            return GovernanceMath.Max(-10000, GovernanceMath.Min(10000, value));
        }

        private static int CompareKey(ProposalCandidate left, ProposalCandidate right)
        {
            int compare = left.DepartmentId.CompareTo(right.DepartmentId);
            if (compare != 0) return compare;
            compare = ((int)left.Kind).CompareTo((int)right.Kind);
            if (compare != 0) return compare;
            compare = left.RegionId.CompareTo(right.RegionId);
            if (compare != 0) return compare;
            compare = left.SegmentId.CompareTo(right.SegmentId);
            return compare != 0 ? compare : left.CauseId.CompareTo(right.CauseId);
        }

        private static int CompareScore(ProposalCandidate left, ProposalCandidate right)
        {
            int compare = right.SubjectiveScore.CompareTo(left.SubjectiveScore);
            return compare != 0 ? compare : CompareKey(left, right);
        }
    }

    public readonly struct ScoredDraft
    {
        public readonly ProposalState Proposal;
        public readonly int Score;
        public readonly int DistortionKind;
        public readonly int Bias;
        public readonly int ErrorPoints;
        // 歪める前の標準案（元の地域・元の配分。悪案の判定で対象誤認・規模過大を比べる相手・PL 裁定 answer-v2 の C）と、出す束の真の見込み（予測器が無い・作業点の無い部署は null）
        public readonly ProposalState? Standard;
        public readonly ProposalForecast? Truth;
        public ScoredDraft(ProposalState proposal, int score, int distortionKind, int bias, int errorPoints, ProposalState? standard = null, ProposalForecast? truth = null) { Proposal = proposal; Score = score; DistortionKind = distortionKind; Bias = bias; ErrorPoints = errorPoints; Standard = standard; Truth = truth; }
    }

    internal struct ProposalCandidate
    {
        public int DepartmentId;
        public ProposalKind Kind;
        public int RegionId;
        public int SegmentId;
        public int CauseId;
        public int Need;
        public int DrafterOfficerId;
        public int SubjectiveScore;
        public Money StandardSize;
        public ProposalAction[] Actions;
        public ProposalForecast Forecast;
        public int DistortionKind;
        public int ReservedSeriesId;
        // 歪みの前の地域・客層・必要度（系列の鍵 ProposalSeriesKey に書く）
        public int KeyRegionId, KeySegmentId, KeyNeed;
        public long Quantity;
        public int Bias;
        public int ErrorPoints;
        public int CapexPercent;
        public bool LowPriceVariant;
        public int PriceCutPct;
        public int AdPercent;
        public ProposalState? Standard;
        public ProposalForecast? Truth;
        // 地域だけ違う似た案の束（先頭が自分）。null は 1 地域の案（BundleSimilar）
        public ProposalCandidate[]? Members;
        // 社長が秘書を通して頼んだ候補（ProposalGenerator.DraftRequest）
        public bool Requested;
    }
}
