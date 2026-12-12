using System;
using System.Collections.Generic;
using Carrier.Core.Economy;
using Carrier.Core.Market;
using Carrier.Core.Model;
using Carrier.Core.TickPipeline;

namespace Carrier.Core.Governance
{
    // α で足した種類の候補（docs/governance/core-proposal-generator.md「足した種類」）。
    // 免許を持たない最小の世界（試験用）では PlaceCapex が通らず Need の入力（競合価格・品質）も無いので候補にしない。
    public static partial class ProposalGenerator
    {
        private const int MinPriceGapPct = 1;
        private const int MinRevisionGapPct = 3;
        private const int MinChurnNeed = 10;
        private const int ValueQualityFloor = 55;
        private const int ValueQualityCeiling = 80;
        private const int QualityGoal = 70;
        private const int IpoMarginShares = 1000;
        // 18 型の Need（法定の 22・競りの 23・24 の 100 より後・core-proposal-generator.md）
        private const int ShareholderReturnNeed = 50;

        /// <summary>18 型（配当）の額（0 は出さない・増配の案は raise）。StarterTemplates.ShareholderReturnAmount の写し・試験と自動の通しが読む</summary>
        public static long ShareholderReturnAmount(WorldState state, out bool raise) => StarterTemplates.ShareholderReturnAmount(state, out raise);
        public static long DividendMax(WorldState state) => StarterTemplates.DividendMax(state);
        public static long SafeCashLevel(WorldState state) => StarterTemplates.SafeCashLevel(state);
        public static bool IsMechanicallyValid(WorldState state, ProposalState proposal) => StarterTemplates.IsMechanicallyValid(state, proposal);
        public const int DividendPayoutPct = StarterTemplates.DividendPayoutPct;
        public const int DividendRaiseCashMult = StarterTemplates.DividendRaiseCashMult;

        /// <summary>20 型（周波数確保）の今の状態（検査と自動の通しが読む）: 自社のロットの添字・段（0 出さない・1 上限・2 入札）・推奨上限</summary>
        /// <summary>22 型（制度対応）の不足の合計と、上限と現金で縮めた後の額（検査と自動の通しが読む）</summary>
        public static (long Need, long Amount) ComplianceState(WorldState state) => (StarterTemplates.ComplianceNeed(state, stackalloc long[Dim.Markets]), StarterTemplates.ComplianceAmounts(state, stackalloc long[Dim.Markets]));

        /// <summary>26 型（費用の見直し・広告）の下げ幅 bp（0 は出さない・StarterTemplates.CostReviewCutBp・試験が読む）</summary>
        public static long CostReviewCut(WorldState state) => StarterTemplates.CostReviewCutBp(state, out _);

        /// <summary>23 型の払える現金・これから払う物・安全の線（StarterTemplates の写し・試験が読む・core-proposal-generator.md）</summary>
        public static Money PayableCash(WorldState state) => StarterTemplates.PayableCash(state);
        public static long DueWithin(WorldState state, int ticks, long sameTickCapex, bool operatingDeficit) => StarterTemplates.DueWithin(state, ticks, sameTickCapex, operatingDeficit);
        public static long SafetyLine(WorldState state) => StarterTemplates.SafetyLine(state);
        public static long UsableCashOf(WorldState state) => StarterTemplates.UsableCash(state);

        /// <summary>24 型（増資）が埋める競りの不足額（StarterTemplates.SpectrumGap・試験と自動の通しが読む）</summary>
        public static long SpectrumShortfall(WorldState state) => StarterTemplates.SpectrumGap(state);

        public static (int Lot, int Step, Money Recommended) SpectrumState(WorldState state)
        {
            int lot = StarterTemplates.SpectrumLot(state, out Money recommended);
            return (lot, StarterTemplates.SpectrumStep(state), recommended);
        }

        private static void AddAlphaCandidates(WorldState state, List<ProposalCandidate> result)
        {
            if (!StarterTemplates.IsFullWorld(state))
            {
                return;
            }

            GovernanceState governance = state.Governance;
            int firstAlpha = result.Count;
            // 市場・料金の稟議は営業企画部が起案する（人物設定の組織・S19）
            int sales = DepartmentByKind(governance, DepartmentKind.SalesPlanning);
            if (sales >= 0)
            {
                for (int market = 0; market < Dim.Markets; market++)
                {
                    int quality = MarketQuality(state, market);
                    for (int segment = 0; segment < Dim.Segments; segment++)
                    {
                        int gap = PriceGapPct(state, market, segment);
                        if (segment == 0 && gap >= MinPriceGapPct)
                        {
                            AddCandidate(governance, result, NewCandidate(governance, governance.Departments[sales], ProposalKind.LowPriceService, market, segment, market, GovernanceMath.Min(100, gap * 8)));
                        }
                        else if (segment == 1 && quality >= ValueQualityFloor && quality < ValueQualityCeiling && !StarterTemplates.UsoEntryBlocked(state, market))
                        {
                            AddCandidate(governance, result, NewCandidate(governance, governance.Departments[sales], ProposalKind.ValueUpgrade, market, segment, market, GovernanceMath.Min(100, (quality - 50) * 2)));
                        }
                        else if (segment == 2 && gap >= 2)
                        {
                            AddCandidate(governance, result, NewCandidate(governance, governance.Departments[sales], ProposalKind.CompetitorCounter, market, segment, market, GovernanceMath.Min(100, gap * 6)));
                        }

                        // 25 型（料金の見直し・値上げ）: 他社の平均より 3% 以上安い市場×区分（core-proposal-generator.md「足した種類」の 25）
                        if (gap <= -MinRevisionGapPct && state.FoundedTick >= 0 && !state.ShowcaseTermEnabled && state.SubN[WorldState.IdxCMS(Player, market, segment)] > 0)
                        {
                            AddCandidate(governance, result, NewCandidate(governance, governance.Departments[sales], ProposalKind.PriceRevision, market, segment, market, GovernanceMath.Min(100, -gap * 6)));
                        }
                    }
                }
            }

            // 26 型（費用の見直し・広告）: 今年度の EBITDA が目標に届かない見込み（core-proposal-generator.md「足した種類」の 26）
            if (sales >= 0 && StarterTemplates.CostReviewCutBp(state, out int costNeed) > 0)
            {
                AddCandidate(governance, result, NewCandidate(governance, governance.Departments[sales], ProposalKind.CostReview, -1, -1, 0, costNeed));
            }

            int network = DepartmentByKind(governance, DepartmentKind.Network);
            if (network >= 0)
            {
                for (int market = 0; market < Dim.Markets; market++)
                {
                    int coverage = (int)(state.Cov[WorldState.IdxCM(Player, market)].Raw * 100 / Fx.OneRaw);
                    int need = GovernanceMath.Min(100, 100 - coverage);
                    if (need >= OutOfCoverageMinNeed && !StarterTemplates.UsoEntryBlocked(state, market))
                    {
                        AddCandidate(governance, result, NewCandidate(governance, governance.Departments[network], ProposalKind.OutOfCoverageExpansion, market, -1, market, need));
                    }
                }
            }

            int care = DepartmentByKind(governance, DepartmentKind.CustomerCare);
            if (care >= 0)
            {
                for (int market = 0; market < Dim.Markets; market++)
                {
                    int need = GovernanceMath.Min(100, (QualityGoal - MarketQuality(state, market)) * 3);
                    // 守る加入者のいない地域では起案しない（創業の会社に網 0・加入者 0 で 15 億ドルの解約の防止が届いた・検収 20261208-0bdcbdf0 の 3）
                    if (need >= MinChurnNeed && MarketSubscribers(state, market) > 0 && !StarterTemplates.UsoEntryBlocked(state, market))
                    {
                        AddCandidate(governance, result, NewCandidate(governance, governance.Departments[care], ProposalKind.ChurnPrevention, market, WeakestSegment(state, market), market, need));
                    }
                }
            }

            int finance = DepartmentByKind(governance, DepartmentKind.Finance);
            if (finance >= 0 && !state.ListedSince.HasValue && !state.IpoApplyTick.HasValue && !ShortTerm.IpoClosed(state) && BusinessEconomy.Ocf4TickSum(state, Player).Raw > 0)
            {
                CapitalParams ipoParams = CapitalParams.Default;
                long shares = IpoExecution.MinPublicShares(state.S[Player], in ipoParams) + IpoMarginShares;
                if (state.S[Player] > 0 && StarterTemplates.IpoAccepted(state, shares))
                {
                    ProposalCandidate candidate = NewCandidate(governance, governance.Departments[finance], ProposalKind.CapitalRaise, -1, -1, 0, 50);
                    candidate.Quantity = shares;
                    AddCandidate(governance, result, candidate);
                }
            }

            // 22 型（制度対応）の設備の部分。免許の被覆の義務とユニバーサルサービスの最低被覆（core-proposal-generator.md「足した種類」）
            // 設備の部分はネットワーク部が起案し、企画法務と財務に合議する（企画法務の執行役員が決めるので、企画法務が起案すると自分の案を決める形になった）
            if (network >= 0 && StarterTemplates.ComplianceAmounts(state, stackalloc long[Dim.Markets]) > 0)
            {
                AddCandidate(governance, result, NewCandidate(governance, governance.Departments[network], ProposalKind.RegulatoryCompliance, -1, -1, 0, 100));
            }

            // 24 型（増資）: 競りの入札余力が最低価格＋義務の設備に届かないときの発行承認枠と増資（core-proposal-generator.md「足した種類」の 24）
            if (finance >= 0 && StarterTemplates.CapitalIncreaseStep(state, out _) != 0)
            {
                AddCandidate(governance, result, NewCandidate(governance, governance.Departments[finance], ProposalKind.CapitalIncrease, -1, -1, 0, 100));
            }

            // 18 型（株主還元・配当）: 上場の後、年度に 1 回、払える現金が発注上限と配当額を超えるとき（core-proposal-generator.md「足した種類」の 18）
            if (finance >= 0 && StarterTemplates.ShareholderReturnAmount(state, out _) > 0)
            {
                AddCandidate(governance, result, NewCandidate(governance, governance.Departments[finance], ProposalKind.ShareholderReturn, -1, -1, 0, ShareholderReturnNeed));
            }

            // 20 型（周波数確保）: 告知中の通常の競りの上限と入札（core-proposal-generator.md「足した種類」の 23）
            if (network >= 0 && StarterTemplates.SpectrumLot(state, out _) >= 0 && StarterTemplates.SpectrumStep(state) != 0)
            {
                AddCandidate(governance, result, NewCandidate(governance, governance.Departments[network], ProposalKind.SpectrumAcquisition, -1, -1, 0, 100));
            }

            DropSuppressed(state, result, firstAlpha);
            BundleSimilar(governance, result, firstAlpha);
        }

        // 足した種類は原則地域ごとに起案し、地域だけ違う似た案は 1 件の稟議に束ねる（32 点の 8・PL 案 4fa283bc の 3）。
        // 似た案＝型・部署・客層（施策の向きは型で決まる）が同じで、必要度（標準規模 X に比例）の差が 1.2 倍以内。
        // 必要度の高い順に先頭を取り、先頭の 1.2 倍以内の候補を束に入れ、残りで繰り返す。束の得点は全体を一括で予測した見込みで付ける
        private const int BundleRatioTenths = 12;

        private static void BundleSimilar(GovernanceState governance, List<ProposalCandidate> result, int from)
        {
            var rest = result.GetRange(from, result.Count - from);
            result.RemoveRange(from, result.Count - from);
            rest.Sort((a, b) => a.Need != b.Need ? b.Need.CompareTo(a.Need) : CompareKey(a, b));
            while (rest.Count > 0)
            {
                ProposalCandidate lead = rest[0];
                var members = new List<ProposalCandidate> { lead };
                rest.RemoveAt(0);
                for (int i = 0; i < rest.Count; i++)
                {
                    ProposalCandidate c = rest[i];
                    if (lead.RegionId < 0 || c.Kind != lead.Kind || c.DepartmentId != lead.DepartmentId || c.SegmentId != lead.SegmentId || c.RegionId == lead.RegionId) continue;
                    if ((long)lead.Need * 10 > (long)c.Need * BundleRatioTenths) continue;
                    members.Add(c);
                    rest.RemoveAt(i--);
                }

                if (members.Count > 1) lead.Members = members.ToArray();
                result.Add(lead);
            }
        }
        // 自社の料金が競合の平均よりどれだけ高いか（%）。競合がいなければ 0。
        private static int PriceGapPct(WorldState state, int market, int segment)
        {
            long own = state.P[WorldState.IdxCMS(Player, market, segment)].Raw;
            long comp = StarterTemplates.CompetitorMeanPrice(state, market, segment).Raw;
            return comp <= 0 ? 0 : (int)((own - comp) * 100 / comp);
        }

        private static long MarketSubscribers(WorldState state, int market)
        {
            long n = 0;
            for (int segment = 0; segment < Dim.Segments; segment++) n += state.SubN[WorldState.IdxCMS(Player, market, segment)];
            return n;
        }

        private static int MarketQuality(WorldState state, int market)
        {
            return (int)(QualityIndex.Quality100(state, Player, market).Raw / Fx.OneRaw);
        }

        // シェアの最も低いセグメント（同点は番号の小さい方）。
        private static int WeakestSegment(WorldState state, int market)
        {
            int best = 0;
            long bestShare = long.MaxValue;
            for (int segment = 0; segment < Dim.Segments; segment++)
            {
                long population = state.N[WorldState.IdxMS(market, segment)];
                long share = population == 0 ? 0 : state.SubN[WorldState.IdxCMS(Player, market, segment)] * 10000 / population;
                if (share < bestShare)
                {
                    best = segment;
                    bestShare = share;
                }
            }

            return best;
        }
    }
}
