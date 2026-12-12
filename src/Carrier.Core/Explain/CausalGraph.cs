using System.Collections.Generic;
using Carrier.Core.Economy;
using Carrier.Core.Law;
using Carrier.Core.Model;

namespace Carrier.Core.Explain
{
    public enum Sign
    {
        /// <summary>源の増加が先の値を増やす（単調増加。または優勢な向き）。</summary>
        Positive = 0,
        /// <summary>源の増加が先の値を減らす（単調減少。または優勢な向き）。</summary>
        Negative = 1,
        /// <summary>
        /// 符号が源の値域全体で一定しない（列挙体の非単調な写像・複数世代間の相対比較など）。
        /// **「向きが無い」ではなく「一定の向きを主張できない」という誠実な申告**（嘘の単調性を描かない。
        /// 裁定 §2「嘘の太さ（相関・目分量）は描かない」と同じ規律を符号にも適用する）。
        /// </summary>
        Mixed = 2,
    }

    public readonly struct PublicFunction
    {
        public readonly int Id;
        /// <summary>Loc キー（表示名。日英対訳は Shell 側。本バッチは UI を持たないためキーのみ）。</summary>
        public readonly string NameKey;
        /// <summary><see cref="Member"/> を宣言する型の単純名（`nameof(TypeName)`）。</summary>
        public readonly string CoreType;
        /// <summary>public な static または instance メンバの名前（`nameof(TypeName.Member)`）。</summary>
        public readonly string Member;
        /// <summary>出所（正本文書の節番号／識別子。code line は <see cref="CausalEdge.DocRef"/> 側に持つ）。</summary>
        public readonly string DocRef;

        public PublicFunction(int id, string nameKey, string coreType, string member, string docRef)
        {
            Id = id; NameKey = nameKey; CoreType = coreType; Member = member; DocRef = docRef;
        }
    }

    /// <summary>
    /// 因果グラフの 1 ノード。**<see cref="StateField"/> と (<see cref="CoreType"/>,<see cref="Member"/>) は
    /// 排他**——前者は `WorldState` の生フィールド（末端の入力）、後者は公開関数が返す導出値。
    /// どちらの経路であっても FR-889 の非開示メンバはゲート 2（解決性）・ゲート 5（非開示属性検査）
    /// により構造的に入れられない（裁定 §5）。
    /// </summary>
    public readonly struct CausalNode
    {
        public readonly int Id;
        public readonly string NameKey;
        /// <summary>`WorldState` の public フィールド名（`nameof` の文字列）。末端ノードはこちら。</summary>
        public readonly string? StateField;
        /// <summary>導出ノードの場合: 定義する型の単純名。</summary>
        public readonly string? CoreType;
        /// <summary>導出ノードの場合: 定義する public メンバの名前。<see cref="PublicFunction"/> 表の行と対応する。</summary>
        public readonly string? Member;

        public CausalNode(int id, string nameKey, string? stateField, string? coreType, string? member)
        {
            Id = id; NameKey = nameKey; StateField = stateField; CoreType = coreType; Member = member;
        }
    }

    /// <summary>
    /// 因果グラフの 1 エッジ。<see cref="FunctionId"/>（<see cref="PublicFunction.Id"/> への参照）の
    /// IL が、源ノード（<see cref="Src"/>）の <see cref="CausalNode.StateField"/> か
    /// (<see cref="CausalNode.CoreType"/>,<see cref="CausalNode.Member"/>) を参照していることを
    /// `CausalGraphTests` のゲート 3 が機械検査する（**先ノードは検査しない**——符号とともに
    /// 「この関数が Dst を計算する」は `DocRef` を人が読んで確認する。裁定 §「符号は人が読む」）。
    /// </summary>
    public readonly struct CausalEdge
    {
        public readonly int Id;
        public readonly int Src;
        public readonly int Dst;
        public readonly Sign Sign;
        public readonly int FunctionId;
        public readonly string DocRef;

        public CausalEdge(int id, int src, int dst, Sign sign, int functionId, string docRef)
        {
            Id = id; Src = src; Dst = dst; Sign = sign; FunctionId = functionId; DocRef = docRef;
        }
    }

    public static class CausalGraph
    {
        // ══════════════════════════════════════════════════════════════════
        //  PublicFunction（因果エッジの定義関数。将来の正本）
        // ══════════════════════════════════════════════════════════════════
        public const int FnStep = 0;
        public const int FnBrand = 1;
        public const int FnChurn = 2;
        public const int FnPriceRatio = 3;
        public const int FnMarketAverageQuality = 4;
        public const int FnCombine = 5;
        public const int FnHeadroom = 6;
        public const int FnGenMix = 7;
        public const int FnLoad = 8;
        public const int FnCapacity = 9;
        public const int FnTurnover = 10;
        public const int FnQualityPenaltyFraction = 11;
        public const int FnPersonnelForPlayer = 12;
        public const int FnMacroCompute = 13;
        public const int FnSpreadBps = 14;
        public const int FnBorrowRateBps = 15;
        public const int FnEbitMa4Sum = 16;
        public const int FnFLev = 17;
        public const int FnFIcr = 18;
        public const int FnScore = 19;
        public const int FnDiscretize = 20;
        public const int FnPriceCap = 21;
        public const int FnIsPriceAllowed = 22;

        public static readonly IReadOnlyList<PublicFunction> Functions = BuildFunctions();

        private static PublicFunction[] BuildFunctions() => new[]
        {
            new PublicFunction(FnStep, "fn.step", nameof(SubscriberChoice), nameof(SubscriberChoice.Step),
                "docs/core/economy.md §4.3/§4.4; SubscriberChoice.cs:124-280"),
            new PublicFunction(FnBrand, "fn.brand", nameof(SubscriberChoice), nameof(SubscriberChoice.Brand),
                "docs/core/economy.md §4.3 L433; SubscriberChoice.cs:349-356(Brand)"),
            new PublicFunction(FnChurn, "fn.churn", nameof(SubscriberChoice), nameof(SubscriberChoice.Churn),
                "docs/core/economy.md §4.4 L511-513; SubscriberChoice.cs:314-324(Churn)"),
            new PublicFunction(FnPriceRatio, "fn.price_ratio", nameof(SubscriberChoice), nameof(SubscriberChoice.PriceRatio),
                "docs/core/economy.md §4.3 L423; SubscriberChoice.cs:458-466(PriceRatio)"),
            new PublicFunction(FnMarketAverageQuality, "fn.market_avg_quality", nameof(SubscriberChoice),
                nameof(SubscriberChoice.MarketAverageQuality), "docs/core/economy.md §4.4 L511; SubscriberChoice.cs:481-496(MarketAverageQuality)"),
            new PublicFunction(FnCombine, "fn.quality_combine", nameof(QualityIndex), nameof(QualityIndex.Combine),
                "docs/core/economy.md §4.5 L529; QualityIndex.cs:194-207"),
            new PublicFunction(FnHeadroom, "fn.headroom", nameof(QualityIndex), nameof(QualityIndex.Headroom),
                "docs/core/economy.md §4.5.1(2); QualityIndex.cs:116-123"),
            new PublicFunction(FnGenMix, "fn.genmix", nameof(QualityIndex), nameof(QualityIndex.GenMix),
                "docs/core/economy.md §4.5; QualityIndex.cs:141-174"),
            new PublicFunction(FnLoad, "fn.load", nameof(QualityIndex), nameof(QualityIndex.Load),
                "docs/core/economy.md §4.5(次元からの導出。判定記録88§1.4); QualityIndex.cs:102-108"),
            new PublicFunction(FnCapacity, "fn.capacity", nameof(QualityIndex), nameof(QualityIndex.Capacity),
                "docs/core/economy.md §4.5.1(2); QualityIndex.cs:79-100"),
            new PublicFunction(FnTurnover, "fn.turnover", nameof(LaborModel), nameof(LaborModel.Turnover),
                "docs/core/detailed-design/40-03-politics-law.md §6.4; labor-and-ai-exit.md §8; LaborModel.cs:66-75"),
            new PublicFunction(FnQualityPenaltyFraction, "fn.quality_penalty", nameof(LaborModel),
                nameof(LaborModel.QualityPenaltyFraction), "docs/core/detailed-design/40-03-politics-law.md §6.4; LaborModel.cs:107-114"),
            new PublicFunction(FnPersonnelForPlayer, "fn.personnel_cost", nameof(LaborModel),
                nameof(LaborModel.PersonnelForPlayer), "docs/core/economy.md §4.6.1; LaborModel.cs:129-135"),
            new PublicFunction(FnMacroCompute, "fn.macro_compute", nameof(MacroRates), nameof(MacroRates.Compute),
                "docs/core/economy.md §3.3; EconParams.cs:127-147"),
            new PublicFunction(FnSpreadBps, "fn.spread_bps", nameof(MacroRates), nameof(MacroRates.SpreadBps),
                "docs/core/economy.md §3.3(FR-709/FR-716); EconParams.cs:153-163"),
            new PublicFunction(FnBorrowRateBps, "fn.borrow_rate_bps", nameof(MacroRates), nameof(MacroRates.BorrowRateBps),
                "docs/core/economy.md §3.3(FR-708); EconParams.cs:166"),
            new PublicFunction(FnEbitMa4Sum, "fn.ebit_ma4", nameof(BusinessEconomy), nameof(BusinessEconomy.EbitMa4Sum),
                "docs/core/economy.md §6.2; BusinessEconomy.cs:360-372"),
            new PublicFunction(FnFLev, "fn.financial_strength", nameof(CreditRating), nameof(CreditRating.FinancialStrength),
                "docs/core/economy.md §6.2; CreditRating.cs:39-58"),
            new PublicFunction(FnFIcr, "fn.business_strength", nameof(CreditRating), nameof(CreditRating.BusinessStrength),
                "docs/core/economy.md §6.2; CreditRating.cs:65-86"),
            new PublicFunction(FnScore, "fn.rating_notch", nameof(CreditRating), nameof(CreditRating.Notch),
                "docs/core/economy.md §6.2; CreditRating.cs:92-97"),
            new PublicFunction(FnDiscretize, "fn.rating_discretize", nameof(CreditRating), nameof(CreditRating.Discretize),
                "docs/core/economy.md §6.2; CreditRating.cs:100-106"),
            new PublicFunction(FnPriceCap, "fn.price_cap", nameof(PriceCapRules), nameof(PriceCapRules.Cap),
                "docs/core/domains/politics-law/regulation.md REG-1; auction.md §2.5.1b; Regulation.cs:35-41"),
            new PublicFunction(FnIsPriceAllowed, "fn.price_allowed", nameof(PriceCapRules), nameof(PriceCapRules.IsPriceAllowed),
                "docs/core/domains/politics-law/regulation.md REG-1; Regulation.cs:44-48"),
        };

        // ══════════════════════════════════════════════════════════════════
        //  CausalNode（許可リスト。FR-889 の閉集合はこの列挙そのものが担う）
        // ══════════════════════════════════════════════════════════════════
        public const int NPrice = 0;
        public const int NCoverage = 1;
        public const int NAdStock = 2;
        public const int NBrand = 3;
        public const int NSubscribers = 4;
        public const int NQuality = 5;
        public const int NMarketAvgQuality = 6;
        public const int NPriceRatio = 7;
        public const int NChurn = 8;
        public const int NStrikePending = 9;
        public const int NHeadroom = 10;
        public const int NGenMix = 11;
        public const int NLoad = 12;
        public const int NCapacity = 13;
        public const int NEquip = 14;
        public const int NGenPerf = 15;
        public const int NWageIndex = 16;
        public const int NTurnover = 17;
        public const int NRegime = 18;
        public const int NQualityPenalty = 19;
        public const int NPersonnelCost = 20;
        public const int NC = 21;
        public const int NMacroRates = 22;
        public const int NSpread = 23;
        public const int NBorrowRate = 24;
        public const int NDebt = 25;
        public const int NEbitMa4 = 26;
        public const int NFLev = 27;
        public const int NFIcr = 28;
        public const int NScore = 29;
        public const int NRating = 30;
        public const int NPriceCap = 31;
        public const int NCurrentGen = 32;
        public const int NRiskFreeRate = 33;
        public const int NEquityRiskPremium = 34;

        public static readonly IReadOnlyList<CausalNode> Nodes = BuildNodes();

        private static CausalNode[] BuildNodes() => new[]
        {
            // ── 効用/シェア ──────────────────────────────────────────
            new CausalNode(NPrice, "node.price", nameof(WorldState.P), null, null),
            new CausalNode(NCoverage, "node.coverage", nameof(WorldState.Cov), null, null),
            new CausalNode(NAdStock, "node.adstock", nameof(WorldState.AdStock), null, null),
            new CausalNode(NBrand, "node.brand", null, nameof(SubscriberChoice), nameof(SubscriberChoice.Brand)),
            new CausalNode(NSubscribers, "node.subscribers", nameof(WorldState.SubN), null, null),
            new CausalNode(NQuality, "node.quality", null, nameof(QualityIndex), nameof(QualityIndex.Combine)),
            // ── 解約率 ──────────────────────────────────────────────
            new CausalNode(NMarketAvgQuality, "node.market_avg_quality", null,
                nameof(SubscriberChoice), nameof(SubscriberChoice.MarketAverageQuality)),
            new CausalNode(NPriceRatio, "node.price_ratio", null, nameof(SubscriberChoice), nameof(SubscriberChoice.PriceRatio)),
            new CausalNode(NChurn, "node.churn", null, nameof(SubscriberChoice), nameof(SubscriberChoice.Churn)),
            new CausalNode(NStrikePending, "node.strike_pending", nameof(WorldState.StrikePending), null, null),
            // ── 品質 ────────────────────────────────────────────────
            new CausalNode(NHeadroom, "node.headroom", null, nameof(QualityIndex), nameof(QualityIndex.Headroom)),
            new CausalNode(NGenMix, "node.genmix", null, nameof(QualityIndex), nameof(QualityIndex.GenMix)),
            new CausalNode(NLoad, "node.load", null, nameof(QualityIndex), nameof(QualityIndex.Load)),
            new CausalNode(NCapacity, "node.capacity", null, nameof(QualityIndex), nameof(QualityIndex.Capacity)),
            new CausalNode(NEquip, "node.equip", nameof(WorldState.Stations), null, null),   // 設備は局の物量で数える（r6）
            new CausalNode(NGenPerf, "node.gen_perf", nameof(WorldState.GenPerf), null, null),
            // ── 労働 ────────────────────────────────────────────────
            new CausalNode(NWageIndex, "node.wage_index", nameof(WorldState.WageIndex), null, null),
            new CausalNode(NTurnover, "node.turnover", null, nameof(LaborModel), nameof(LaborModel.Turnover)),
            new CausalNode(NRegime, "node.regime", nameof(WorldState.Regime), null, null),
            new CausalNode(NQualityPenalty, "node.quality_penalty", null,
                nameof(LaborModel), nameof(LaborModel.QualityPenaltyFraction)),
            new CausalNode(NPersonnelCost, "node.personnel_cost", null,
                nameof(LaborModel), nameof(LaborModel.PersonnelForPlayer)),
            // ── マクロ ──────────────────────────────────────────────
            new CausalNode(NC, "node.c", nameof(WorldState.C), null, null),
            new CausalNode(NMacroRates, "node.macro_rates", null, nameof(MacroRates), nameof(MacroRates.Compute)),
            new CausalNode(NSpread, "node.spread", null, nameof(MacroRates), nameof(MacroRates.SpreadBps)),
            new CausalNode(NBorrowRate, "node.borrow_rate", null, nameof(MacroRates), nameof(MacroRates.BorrowRateBps)),
            // ── 格付 ────────────────────────────────────────────────
            new CausalNode(NDebt, "node.debt", nameof(WorldState.Debt), null, null),
            new CausalNode(NEbitMa4, "node.ebit_ma4", null, nameof(BusinessEconomy), nameof(BusinessEconomy.EbitMa4Sum)),
            new CausalNode(NFLev, "node.financial_strength", null, nameof(CreditRating), nameof(CreditRating.FinancialStrength)),
            new CausalNode(NFIcr, "node.business_strength", null, nameof(CreditRating), nameof(CreditRating.BusinessStrength)),
            new CausalNode(NScore, "node.rating_notch", null, nameof(CreditRating), nameof(CreditRating.Notch)),
            new CausalNode(NRating, "node.rating", nameof(WorldState.RatingArr), null, null),
            // ── 規制 ────────────────────────────────────────────────
            new CausalNode(NPriceCap, "node.price_cap", null, nameof(PriceCapRules), nameof(PriceCapRules.Cap)),
            new CausalNode(NCurrentGen, "node.current_gen", nameof(WorldState.CurrentGen), null, null),
            new CausalNode(NRiskFreeRate, "node.risk_free_rate", null, nameof(MacroRates), nameof(MacroRates.Compute)),
            new CausalNode(NEquityRiskPremium, "node.equity_risk_premium", null, nameof(MacroRates), nameof(MacroRates.Compute)),
        };

        public static readonly IReadOnlyList<CausalEdge> Edges = BuildEdges();

        private static CausalEdge[] BuildEdges() => new[]
        {
            // ── 効用/シェア（docs/core/economy.md §4.3 L421-424。SubscriberChoice.cs:207-229）───────
            new CausalEdge(0, NPrice, NSubscribers, Sign.Negative, FnStep,
                "docs/core/economy.md §4.3 L423(−α_g·p/p̄); SubscriberChoice.cs:218-222"),
            new CausalEdge(1, NQuality, NSubscribers, Sign.Positive, FnStep,
                "docs/core/economy.md §4.3 L423(+β_g·Q/100); SubscriberChoice.cs:223"),
            new CausalEdge(2, NCoverage, NSubscribers, Sign.Positive, FnStep,
                "docs/core/economy.md §4.3 L423(+θ_g·cov); SubscriberChoice.cs:225"),
            new CausalEdge(3, NBrand, NSubscribers, Sign.Positive, FnStep,
                "docs/core/economy.md §4.3 L423/L433(+ω·brand); SubscriberChoice.cs:226"),
            new CausalEdge(4, NSubscribers, NSubscribers, Sign.Positive, FnStep,
                "docs/core/economy.md §4.3 L423(+γ·ln(1+share^nat)。自己ループ=前ティック加入者→全国シェア→効用→当ティック加入者); " +
                "SubscriberChoice.cs:156-178,224"),
            new CausalEdge(5, NAdStock, NBrand, Sign.Positive, FnBrand,
                "docs/core/economy.md §4.3 L433(brand=clamp(AdStock×0.15,0,1)); SubscriberChoice.cs:349-356(Brand)"),

            // ── 解約率（docs/core/economy.md §4.4 L511-513。SubscriberChoice.cs:314-324(Churn)。Churn は引数経由で
            //    入力を受けるため、包含は Churn 自身または同じ宣言型 SubscriberChoice の public
            //    呼出し元 Step で判定する——Step が MarketAverageQuality/PriceRatio を呼び Churn も
            //    呼ぶ単一箇所であるため実際に緩めが効く）───────────────────────────
            new CausalEdge(6, NMarketAvgQuality, NChurn, Sign.Positive, FnChurn,
                "docs/core/economy.md §4.4 L511-512(κ_q·max(0,Q̄−Q)); SubscriberChoice.cs:319(Churn)/201,266(Step が両方呼ぶ)"),
            new CausalEdge(7, NQuality, NChurn, Sign.Negative, FnChurn,
                "docs/core/economy.md §4.4 L511-512(κ_q·max(0,Q̄−Q)); SubscriberChoice.cs:319(Churn)/145-148,266(Step)"),
            new CausalEdge(8, NPriceRatio, NChurn, Sign.Positive, FnChurn,
                "docs/core/economy.md §4.4 L512-513(κ_p·max(0,p/p̄−1)); SubscriberChoice.cs:320(Churn)/218,266(Step)"),
            new CausalEdge(9, NStrikePending, NSubscribers, Sign.Negative, FnStep,
                "labor-and-ai-exit.md §8 LAB-2(新規獲得×0.40); SubscriberChoice.cs:240-242(Step)"),
            new CausalEdge(10, NStrikePending, NQuality, Sign.Negative, FnStep,
                "labor-and-ai-exit.md §8 LAB-2(×0.75); SubscriberChoice.cs:150-151"),

            // ── 品質（docs/core/economy.md §4.5 L525-529。QualityIndex.cs）────────────────────────
            new CausalEdge(11, NCoverage, NQuality, Sign.Positive, FnCombine,
                "docs/core/economy.md §4.5 L529(w_c=0.40); QualityIndex.cs:202/QualityFraction:181-187(呼出し元)"),
            new CausalEdge(12, NHeadroom, NQuality, Sign.Positive, FnCombine,
                "docs/core/economy.md §4.5 L529(w_h=0.35); QualityIndex.cs:203/QualityFraction:181-187"),
            new CausalEdge(13, NGenMix, NQuality, Sign.Positive, FnCombine,
                "docs/core/economy.md §4.5 L529(w_g=0.25); QualityIndex.cs:204/QualityFraction:181-187"),
            new CausalEdge(14, NLoad, NHeadroom, Sign.Negative, FnHeadroom,
                "docs/core/economy.md §4.5.1(2)(headroom=clamp(1−負荷/容量,0,1)); QualityIndex.cs:116-123/QualityFraction:184"),
            new CausalEdge(15, NCapacity, NHeadroom, Sign.Positive, FnHeadroom,
                "docs/core/economy.md §4.5.1(2); QualityIndex.cs:116-123/QualityFraction:184"),
            new CausalEdge(16, NSubscribers, NLoad, Sign.Positive, FnLoad,
                "判定記録88§1.4(負荷=Σ_seg n); QualityIndex.cs:106"),
            new CausalEdge(17, NEquip, NCapacity, Sign.Positive, FnCapacity,
                "docs/core/economy.md §4.5.1(2); QualityIndex.cs:79-100(:88)"),
            new CausalEdge(18, NGenPerf, NCapacity, Sign.Positive, FnCapacity,
                "docs/core/economy.md §4.5.1(2); QualityIndex.cs:79-100(:81,90)"),
            new CausalEdge(19, NEquip, NGenMix, Sign.Mixed, FnGenMix,
                "docs/core/economy.md §4.5(genmix=Σ容量比率×perf比。世代構成に依存し単調でない); QualityIndex.cs:141-174(:159)"),
            new CausalEdge(20, NGenPerf, NGenMix, Sign.Mixed, FnGenMix,
                "docs/core/economy.md §4.5; QualityIndex.cs:141-174(:145,161)"),

            // ── 労働（docs/core/detailed-design/40-03-politics-law.md §6.4。実際に検証できた 2 本のみ。他 3 本は上のコメント参照）──
            new CausalEdge(21, NTurnover, NQualityPenalty, Sign.Positive, FnQualityPenaltyFraction,
                "docs/core/detailed-design/40-03-politics-law.md §6.4(LAB-1(b)); LaborModel.cs:107-114(:109)"),
            new CausalEdge(22, NWageIndex, NPersonnelCost, Sign.Positive, FnPersonnelForPlayer,
                "docs/core/economy.md §4.6.1; LaborModel.cs:129-135(:132)"),

            new CausalEdge(23, NC, NRiskFreeRate, Sign.Positive, FnMacroCompute,
                "docs/core/economy.md §3.3(テイラー型政策金利 i_t)→§3.4(r_f); EconParams.cs:127-140(:129,134-140)"),
            new CausalEdge(24, NC, NEquityRiskPremium, Sign.Negative, FnMacroCompute,
                "docs/core/economy.md §3.4(ERP=ERP0−φ_e·c); EconParams.cs:127-147(:142-144)"),
            new CausalEdge(25, NC, NSpread, Sign.Negative, FnSpreadBps,
                "docs/core/economy.md §3.4(負のcのみ+φ_s項。非負側は無効=非増加); EconParams.cs:153-163(:155,160-161)"),
            new CausalEdge(26, NRating, NSpread, Sign.Positive, FnSpreadBps,
                "docs/core/economy.md §3.4; EconParams.cs:153-163(:158)。符号はRating列挙の序数(AAA=0..D=7=悪化方向)に対して"),
            new CausalEdge(27, NSpread, NBorrowRate, Sign.Positive, FnBorrowRateBps,
                "docs/core/economy.md §3.4(FR-708 r_b=r_f+s); EconParams.cs:166"),

            // ── 格付（docs/core/economy.md §6.2。CreditRating.cs。強さ・Notch・Discretize は引数経由入力のため
            //    同じ宣言型 CreditRating の public 呼出し元 Compute で緩める）───────────
            new CausalEdge(28, NDebt, NFLev, Sign.Negative, FnFLev,
                "docs/core/economy.md §6.2(財務の強さ: 純有利子負債/EBITDA と 純有利子負債/(純有利子負債+E) の悪い方); CreditRating.cs:39-58(FinancialStrength)/161-192(Compute)"),
            new CausalEdge(29, NEbitMa4, NFIcr, Sign.Positive, FnFIcr,
                "docs/core/economy.md §6.2(事業の強さ: 営業利益率の点); CreditRating.cs:65-86(BusinessStrength)/161-192(Compute)"),
            new CausalEdge(30, NFLev, NScore, Sign.Negative, FnScore,
                "docs/core/economy.md §6.2(表の列。強いほどノッチは小さい); CreditRating.cs:92-97(Notch)/161-192(Compute)"),
            new CausalEdge(31, NFIcr, NScore, Sign.Negative, FnScore,
                "docs/core/economy.md §6.2(表の行。強いほどノッチは小さい); CreditRating.cs:92-97(Notch)/161-192(Compute)"),
            new CausalEdge(32, NScore, NRating, Sign.Positive, FnDiscretize,
                "docs/core/economy.md §6.2(ノッチを 7 段へ畳む。序数は同じ向き); CreditRating.cs:100-106(Discretize)/161-192(Compute)"),

            // ── 規制（docs/core/domains/politics-law/regulation.md REG-1。Regulation.cs）───
            new CausalEdge(33, NRegime, NPriceCap, Sign.Mixed, FnPriceCap,
                "regulation.md REG-1(φ_price[LIB=無制限,SOC=110%,IND=135%]、regime非単調); " +
                "Regulation.cs:35-41(:40)/AuctionValuation.cs:160/LawParams.cs:52,298"),
            new CausalEdge(34, NPriceCap, NPrice, Sign.Positive, FnIsPriceAllowed,
                "regulation.md REG-1(price<=Cap); Regulation.cs:44-48"),

            new CausalEdge(35, NCurrentGen, NGenMix, Sign.Negative, FnGenMix,
                "docs/core/economy.md §4.5(genmix=Σw_g·(perf_g/perf_cur)/Σw_g。perf_gは世代gの性能で設備構成に" +
                "依存し不変、perf_curのみがcurrent_genの増加で単調増加するため(NewGameWorld.cs:135-146。" +
                "uBp∈[3500,7500]bpの正の増分のみでperf_g=perf_{g-1}+正の増分。判定記録は無いが実装が" +
                "保証する不変条件)、設備構成を固定すればgenmixはcurrent_genの単調減少。" +
                "GenMix自身が直接読む=ゲート3直接包含); QualityIndex.cs:141-174(:143 int cur = " +
                "s.CurrentGen; :164 perfCurが分母)"),
            new CausalEdge(36, NPrice, NPriceRatio, Sign.Positive, FnPriceRatio,
                "docs/core/economy.md §4.3 L423(p/p̄の分子); PriceRatio 自身は Money 引数のみを取るため同じ宣言型 " +
                "SubscriberChoice の public 呼出し元 Step で緩める; SubscriberChoice.cs:218(Step が s.P を読み" +
                "同一式で PriceRatio を呼ぶ)/458-465(PriceRatio)"),
        };
    }
}
