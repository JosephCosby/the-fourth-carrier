using System.Collections.Generic;
using Carrier.Core.Commands;
using Carrier.Core.Economy;
using Carrier.Core.Model;
using Carrier.Core.Politics;
using Carrier.Core.TickPipeline;

namespace Carrier.Core.Governance
{
    /// <summary>
    /// 政権待ちの印 1 件（PL-13〜15・docs/core/domains/politics-law/elections-and-opinion.md §3.9）。系列（SeriesId）で持つ（再開・差し戻しは新しい Id の版を作る）。
    /// E0〜E2 は政権（LIB・SOC・IND）ごとの 4 期の効き（営業 CF の束あり−なし・Money.Raw）で、束を選挙の確定の翌期に実行した場合を、その政権の下で測った真値。
    /// Phase: 0 印・1 回した（保留中）・2 結果が出た。Resumed・Expired は結果が出た後の再開／期限切れ。Verdict: 0 なし・1 待って正解・2 待ち損・3 どちらでも同じ
    /// </summary>
    public struct RegimeWaitRecord
    {
        public int SeriesId;
        public int ProposalId;
        public int MarkTick;
        public int ElectionTick;
        public int Regime0;
        public long E0, E1, E2;
        public int Phase;
        public int HoldTick;
        public int ResultRegime;
        public int DelayPeriods;
        public int Verdict;
        public int Resumed;
        public int Expired;

        public long EffectOf(int regime) => regime == 0 ? E0 : regime == 1 ? E1 : E2;
    }

    /// <summary>PL-15 の返り 1 件。画面は選挙の号の「待った案」の段落（r*・E_r*・E_r0・D・判定）をこれから作る</summary>
    public readonly struct RegimeWaitReturn
    {
        public readonly int SeriesId;
        public readonly int ElectionTick;
        public readonly int ProposalId;
        public readonly Regime Before;
        public readonly Regime Result;
        public readonly long EffectBefore;
        public readonly long EffectResult;
        public readonly long WaitCost;
        public readonly int DelayPeriods;
        public readonly int Verdict;
        public readonly bool Expired;

        public RegimeWaitReturn(RegimeWaitRecord r)
        {
            SeriesId = r.SeriesId; ElectionTick = r.ElectionTick; ProposalId = r.ProposalId; Before = (Regime)r.Regime0; Result = (Regime)r.ResultRegime;
            EffectBefore = r.EffectOf(r.Regime0); EffectResult = r.EffectOf(r.ResultRegime); WaitCost = RegimeWait.WaitCost(r, r.DelayPeriods);
            DelayPeriods = r.DelayPeriods; Verdict = r.Verdict; Expired = r.Expired != 0;
        }
    }

    public static class RegimeWait
    {
        public const int PhaseMarked = 0, PhaseWaiting = 1, PhaseSettled = 2;
        public const int VerdictNone = 0, VerdictCorrect = 1, VerdictLoss = 2, VerdictSame = 3;

        // 印を付ける稟議の型: 政権で効きが動きうる収益の案（人事・資金繰り・資本・義務・競りは外す。義務と競りは期限が選挙に合わせて動かせない）
        private static bool IsCandidateKind(ProposalKind k)
        {
            switch (k)
            {
                case ProposalKind.CoreRegionAcquisition: case ProposalKind.LowPriceService: case ProposalKind.ValueUpgrade: case ProposalKind.CompetitorCounter:
                case ProposalKind.CongestionRelief: case ProposalKind.OutOfCoverageExpansion: case ProposalKind.ChurnPrevention: case ProposalKind.Promotion:
                case ProposalKind.PriceRevision: case ProposalKind.CostReview:
                    return true;
                default: return false;
            }
        }

        private static bool IsOpen(ProposalStatus st) => st == ProposalStatus.Drafted || st == ProposalStatus.Consulted || st == ProposalStatus.WaitingPresident || st == ProposalStatus.WaitingReDecision;

        /// <summary>系列の印の行（無ければ -1）</summary>
        public static int IndexOf(GovernanceState g, int seriesId) => g.RegimeWaits.FindIndex(x => x.SeriesId == seriesId);

        /// <summary>この稟議（版）に今「選挙の後に回す」を選べるか。印があり、まだ回しておらず、選挙の確定のティックを過ぎていない</summary>
        public static bool CanWait(WorldState s, ProposalState p) => MarkedIndex(s, p) >= 0;

        internal static int MarkedIndex(WorldState s, ProposalState p)
        {
            if (s.Governance == null) return -1;
            int i = IndexOf(s.Governance, p.SeriesId);
            return i >= 0 && s.Governance.RegimeWaits[i].Phase == PhaseMarked && s.Tick.Value <= s.Governance.RegimeWaits[i].ElectionTick ? i : -1;
        }

        /// <summary>系列の印の行（画面が見込みの表に並べる E_r と状態を読む）。印が無ければ false</summary>
        public static bool TryGet(WorldState s, ProposalState p, out RegimeWaitRecord record)
        {
            record = default;
            if (s.Governance == null) return false;
            int i = IndexOf(s.Governance, p.SeriesId);
            if (i < 0) return false;
            record = s.Governance.RegimeWaits[i];
            return true;
        }

        /// <summary>画面が見込みとして出す効き: 印・回した間は今の政権 r0 の E_r0、結果が出た後は結果の政権の E_r（PL-14）</summary>
        public static long DisplayedEffect(RegimeWaitRecord r, out Regime regime)
        {
            int at = r.Phase == PhaseSettled ? r.ResultRegime : r.Regime0;
            regime = (Regime)at;
            return r.EffectOf(at);
        }

        /// <summary>今の世論で投票したときの 3 政権の得票率（PL-5 と同じ式・u_elec は使わない）。見込みの表に並べる</summary>
        public static Fx[] Shares(WorldState s)
        {
            var shares = new Fx[ElectionEngine.RegimeCount];
            var weights = new Fx[ElectionEngine.RegimeCount];
            ElectionEngine.Poll(s, PoliticsStep.Params, shares, weights);
            return shares;
        }

        /// <summary>待つ費用 D＝E_r0 × 遅れた期数 ÷ 4（PL-15）</summary>
        public static long WaitCost(RegimeWaitRecord r, int delayPeriods) => r.EffectOf(r.Regime0) * delayPeriods / ProposalEstimator.Horizon;

        /// <summary>選挙の確定の翌期に再開するまでに遅れる期数（今決めて回した場合）</summary>
        public static int DelayIfHeldNow(WorldState s, RegimeWaitRecord r) => r.ElectionTick + 1 - s.Tick.Value;

        /// <summary>得票率で重みを付けた、今の政権から外れたときの効きの下振れ Σ_r v_r × max(0, E_r0 − E_r)（Money.Raw）。自動の遊び手が D と比べる</summary>
        public static long ExpectedShortfall(WorldState s, RegimeWaitRecord r)
        {
            Fx[] v = Shares(s);
            long e0 = r.EffectOf(r.Regime0);
            System.Int128 sum = 0;
            for (int i = 0; i < ElectionEngine.RegimeCount; i++)
            {
                long gap = e0 - r.EffectOf(i);
                if (gap > 0) sum += (System.Int128)v[i].Raw * gap;
            }

            return (long)(sum / Fx.OneRaw);
        }

        /// <summary>PL-15 の判定。結果の政権だけを使う（u_elec は使わない）。仕様の順に当てる: 正解 → 待ち損 → 同じ</summary>
        public static int Judge(RegimeWaitRecord r)
        {
            long e0 = r.EffectOf(r.Regime0), es = r.EffectOf(r.ResultRegime), d = WaitCost(r, r.DelayPeriods);
            if (es < e0 - d) return VerdictCorrect;
            return es >= e0 ? VerdictLoss : VerdictSame;
        }

        /// <summary>選挙の確定のティックを過ぎた回した稟議の結果を決める（期の確定の中と再開の前に呼ぶ・何度呼んでも同じ）</summary>
        public static void Settle(WorldState s)
        {
            GovernanceState? g = s.Governance;
            if (g == null) return;
            for (int i = 0; i < g.RegimeWaits.Count; i++)
            {
                RegimeWaitRecord r = g.RegimeWaits[i];
                if (r.Phase != PhaseWaiting || s.Tick.Value <= r.ElectionTick) continue;
                r.Phase = PhaseSettled;
                r.ResultRegime = (int)s.Regime;
                r.DelayPeriods = s.Tick.Value - r.HoldTick;
                r.Verdict = Judge(r);
                g.RegimeWaits[i] = r;
            }
        }

        /// <summary>結果が出た回した稟議の返り（選挙の号の「待った案」）。系列の順。electionTick を渡すとその選挙の分だけ（選挙の確定のティック＝その号の前のティック）</summary>
        public static List<RegimeWaitReturn> Returns(WorldState s, int electionTick = -1)
        {
            var list = new List<RegimeWaitReturn>();
            if (s.Governance == null) return list;
            foreach (RegimeWaitRecord r in s.Governance.RegimeWaits)
                if (r.Phase == PhaseSettled && r.Verdict != VerdictNone && (electionTick < 0 || r.ElectionTick == electionTick)) list.Add(new RegimeWaitReturn(r));
            return list;
        }

        // 保留の決裁（ProposalPresidentDecision.Hold）から: 印の行を回した状態にする
        internal static void OnHeld(GovernanceState g, int index, TickIndex tick)
        {
            RegimeWaitRecord r = g.RegimeWaits[index];
            r.Phase = PhaseWaiting;
            r.HoldTick = tick.Value;
            g.RegimeWaits[index] = r;
        }

        // 再開（ProposalPresidentDecision.Resume）から。-1: 印なし／0: 再開してよい／1: まだ選挙の確定を待つ
        internal static int ResumeGate(GovernanceState g, ProposalState p, TickIndex tick, out int index)
        {
            index = IndexOf(g, p.SeriesId);
            if (index < 0 || g.RegimeWaits[index].Phase == PhaseMarked || g.RegimeWaits[index].Resumed != 0 || g.RegimeWaits[index].Expired != 0) return -1;
            return g.RegimeWaits[index].Phase == PhaseWaiting && tick.Value <= g.RegimeWaits[index].ElectionTick ? 1 : 0;
        }

        // 再開した新版の見込み: 営業 CF を結果の政権の E_r に替える（今の政権 E_r0 との差だけ動かし、起案者の見立ての偏りは保つ）。束と他の欄は据え置く
        internal static void OnResumed(GovernanceState g, int index, ProposalState resumed)
        {
            RegimeWaitRecord r = g.RegimeWaits[index];
            r.Resumed = 1;
            r.ProposalId = resumed.Id;
            g.RegimeWaits[index] = r;
            resumed.Forecast.CashFlowDelta = new Money(resumed.Forecast.CashFlowDelta.Raw + r.EffectOf(r.ResultRegime) - r.EffectOf(r.Regime0));
        }

        internal static void OnExpired(GovernanceState g, int index)
        {
            if (index < 0) return;
            RegimeWaitRecord r = g.RegimeWaits[index];
            r.Expired = 1;
            g.RegimeWaits[index] = r;
        }

        /// <summary>
        /// 期首の起案の後に印を付ける（PL-13）。次の選挙の確定まで 1〜3 期なら、その期に起案された収益の案の E_r（3 政権）を出し、
        /// 差（最大−最小）が閾値以上の物を差の大きい順に、1 回の選挙で合わせて 2 件まで印にする。
        /// 1 歩が Tick.Run 1 回までの刻み（WebGL・PL 裁定 answer-v2 の D）。選挙の前の区間は 3 政権で共通なので 1 回だけ回して分ける。
        /// 計算は選挙の確定のティックまで回した写し（派生シード）で行い、u_elec の本物の抽選は引かない（写しの政権を上書きするため結果は漏れない）
        /// </summary>
        public static IEnumerable<bool> MarkSteps(WorldState s)
        {
            if (s.Governance == null || s.ShowcaseTermEnabled || !ProposalEstimator.Default.CanEstimate(s)) yield break;
            int electionTick = ElectionEngine.NextElectionTick(s.Tick, PoliticsStep.Params, GovernanceConstants.RegimeWaitMarkWindow);
            if (electionTick < 0) yield break;
            GovernanceState g = s.Governance;
            int room = GovernanceConstants.RegimeWaitMaxMarks - g.RegimeWaits.FindAll(x => x.ElectionTick == electionTick).Count;
            if (room <= 0) yield break;
            long revenue = 0;
            for (int k = 1; k <= ProposalEstimator.Horizon; k++) revenue += Sr.Read(s, Sr.C7_Revenue, k);
            if (revenue <= 0) yield break;

            var candidates = new List<ProposalState>();
            var bundles = new List<List<ICommand>>();
            foreach (ProposalState p in g.Proposals)
            {
                if (p.DraftedTick.Value != s.Tick.Value || p.Purpose != ProposalPurpose.New || !IsOpen(p.Status) || !IsCandidateKind(p.Kind) || IndexOf(g, p.SeriesId) >= 0) continue;
                if (!CommandBundleExecutor.TryBuild(p, out List<ICommand>? commands)) continue;
                candidates.Add(p);
                bundles.Add(commands!);
            }

            if (candidates.Count == 0) yield break;

            // 選挙の確定のティックまで束なしで回す（3 政権で共通）。そこから政権を r に置き換えて、束あり・なしの 4 期の営業 CF を比べる
            WorldState w = s.Clone();
            w.MasterSeed = ProposalEstimator.ForecastSeed(s.MasterSeed);
            var none = new List<ICommand>();
            for (int t = s.Tick.Value; t <= electionTick; t++)
            {
                w = Tick.Run(w, none).Next;
                yield return false;
            }

            var effects = new long[candidates.Count, ElectionEngine.RegimeCount];
            for (int r = 0; r < ElectionEngine.RegimeCount; r++)
            {
                long baseline = 0;
                foreach (bool _ in Cf(w, (Regime)r, none, v => baseline = v)) yield return false;
                for (int i = 0; i < candidates.Count; i++)
                {
                    long with = 0;
                    foreach (bool _ in Cf(w, (Regime)r, bundles[i], v => with = v)) yield return false;
                    effects[i, r] = with - baseline;
                }
            }

            long threshold = revenue * GovernanceConstants.RegimeWaitThresholdBp / 10_000;
            var order = new List<int>();
            for (int i = 0; i < candidates.Count; i++) if (Spread(effects, i) >= threshold) order.Add(i);
            order.Sort((a, b) => Spread(effects, a) != Spread(effects, b) ? Spread(effects, b).CompareTo(Spread(effects, a)) : candidates[a].Id.CompareTo(candidates[b].Id));
            for (int k = 0; k < order.Count && k < room; k++)
            {
                int i = order[k];
                g.RegimeWaits.Add(new RegimeWaitRecord
                {
                    SeriesId = candidates[i].SeriesId, ProposalId = candidates[i].Id, MarkTick = s.Tick.Value, ElectionTick = electionTick, Regime0 = (int)s.Regime,
                    E0 = effects[i, 0], E1 = effects[i, 1], E2 = effects[i, 2],
                });
            }
        }

        /// <summary>同期の呼び出し（試験・Play 用）</summary>
        public static void Mark(WorldState s)
        {
            foreach (bool _ in MarkSteps(s)) { }
        }

        private static long Spread(long[,] e, int i)
        {
            long lo = e[i, 0], hi = e[i, 0];
            for (int r = 1; r < ElectionEngine.RegimeCount; r++) { if (e[i, r] < lo) lo = e[i, r]; if (e[i, r] > hi) hi = e[i, r]; }
            return hi - lo;
        }

        // 政権 regime に置き換えた写しで、commands を最初のティックに出して 4 期回した営業 CF の合計。1 歩が Tick.Run 1 回
        private static IEnumerable<bool> Cf(WorldState from, Regime regime, List<ICommand> commands, System.Action<long> result)
        {
            WorldState x = from.Clone();
            x.Regime = regime;
            x.RegimeTransitionProgress = 0;
            x = Tick.Run(x, commands).Next;
            yield return false;
            for (int k = 1; k < ProposalEstimator.Horizon; k++)
            {
                x = Tick.Run(x, new List<ICommand>()).Next;
                yield return false;
            }

            long sum = 0;
            for (int k = 1; k <= ProposalEstimator.Horizon; k++) sum += Sr.Read(x, Sr.C9_OperatingCf, k);
            result(sum);
        }
    }
}
