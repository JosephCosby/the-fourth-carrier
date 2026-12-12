using System;
using Carrier.Core.Law;
using Carrier.Core.Market;
using Carrier.Core.Model;

namespace Carrier.Core.Economy
{
    public static class SubscriberChoice
    {
        // ── §4.3 の係数（`docs/core/economy.md` L479-486 の表。添字 0=P・1=S・2=V）───────────────
        /// <summary>`α_g` 価格感応度 2.2／4.0／6.5［可変 ±30%］。</summary>
        private static readonly long[] AlphaNum = { 22, 40, 65 };
        /// <summary>`β_g` 品質感応度 5.0／3.0／1.4［可変 ±30%］。</summary>
        private static readonly long[] BetaNum = { 50, 30, 14 };
        /// <summary>`θ_g` カバレッジ感応度 3.0（共通）［確定］。</summary>
        private static readonly long[] ThetaNum = { 30, 30, 30 };
        /// <summary>`u0_g` 非加入の効用 −1.6／−2.2／−2.8［可変］。</summary>
        private static readonly long[] U0Num = { -16, -22, -28 };
        private const long CoefDen = 10;

        /// <summary>`γ` ＝ 0.45（全事業者共通）［可変 0.30〜0.60］。</summary>
        private const long GammaNum = 45, GammaDen = 100;
        /// <summary>`ω` ＝ 0.60（全事業者共通）［可変］。`brand` はブランドの蓄え（StepAdStock）。</summary>
        private const long OmegaNum = 60, OmegaDen = 100;
        /// <summary>`λ_in` ＝ 0.35（慣性。`docs/core/economy.md` §4.3）。流入だけに掛かり解約には掛からないので、下げると釣り合いの加入者が目標の λ/(λ+解約率) に縮む
        /// （0.10 では目標の約 83%・会社が毎年縮み 16 期の遊びがほぼ全部解職になった・タスク 20261126-2bfa2d83）。速さは下の上限で抑える。</summary>
        private const long LambdaInNum = 35, LambdaInDen = 100;
        /// <summary>1 ティックに 1 社が 1 つの市場・区分で増やせる純増の上限＝その区分の人口の 0.8pt（流入の上限は流出＋0.8pt）。釣り合いは変えずに速さだけを抑える。
        /// 2.0pt では承認を続けるだけで期 40 に全国 31.5% へ届いた。後発の伸びは毎年縮む（Free Mobile・楽天。economy.md §4.3）。</summary>
        private const long MaxGainBp = 80, BpDen = 10000;
        /// <summary>被覆の効用の飽和 `k(cov)`（§4.3）: 0.90 を超えた分は傾き 1/4。</summary>
        public const long CovKneeBp = 9_000, CovSlopeAboveDen = 4;
        private static readonly Fx CovKnee = PriceMath.Ratio(CovKneeBp, BpDen);

        // ── §4.4 の係数（`docs/core/economy.md` L512-513）──────────────────────────────────────
        /// <summary>`churn0_g` 基礎解約率／ティック P 1.8%／S 2.5%／V 3.6%［可変］。</summary>
        private static readonly long[] Churn0Num = { 18, 25, 36 };
        private const long Churn0Den = 1_000;
        /// <summary>`κ_q` 0.16／`κ_p` 0.09［いずれも可変 ±40%］。ストライキは解約に効かせない（新規獲得 ×0.40・LAB-2・r8）。</summary>
        private const long KappaQNum = 16, KappaPNum = 9, KappaDen = 100;
        /// <summary>`clamp(churn, 0.005, 0.150)`。</summary>
        private const long ChurnMinNum = 5, ChurnMinDen = 1_000, ChurnMaxNum = 150, ChurnMaxDen = 1_000;

        /// <summary>
        /// **`presence` の閾値 `cov ≥ 0.05` は `Law.Concentration` が<u>唯一の出所</u>である**
        /// （同ファイル L21「本定数がこの値のコード上の単一の出所である。他所に 0.05 を書かない」）。
        /// ∴ **ここでは持たずに引く。**`docs/core/economy.md` §4.3 の `cov &lt; 0.05 ⇒ share = 0` と同一の閾値。
        /// **免許の保有は問わない**（§4.3 の条件は被覆だけである。`AT-4` の presence とは要件が違う）。
        /// </summary>
        private static readonly PresenceRule CoverageOnly =
            new PresenceRule(PresenceRule.PresenceCovThresholdBp, true, false);

        /// <summary>`exp` の引数の下限。これを下回る項は 0 とする（<see cref="Step"/> の注記）。</summary>
        private static readonly long ExpFloorRaw = -PriceMath.ExpDomain.Raw;

        // ── 係数を Fx へ畳んだ表（**性能予算のため**。`contracts/performance-budget` §1.2）─────
        //
        // **`T4` の予算は 0.30ms／ティック**（同 §1.2 の表）で、**ヘッドレス 1 ティック中央値 ≦ 3ms**［本契約］。
        // `PriceMath.Ratio` は **Int128 の除算 1 回**である。係数を毎セル作り直すと
        // **126 セル × 8 個 ＝ 1,000 回／ティックの除算が定数の再構築に消える。**
        // ∴ **不変な係数は起動時に 1 度だけ畳む。**値は 1 つも変えていない。
        private static readonly Fx[] Alpha = Fold(AlphaNum, CoefDen);
        private static readonly Fx[] Beta = Fold(BetaNum, CoefDen);
        private static readonly Fx[] Theta = Fold(ThetaNum, CoefDen);
        private static readonly Fx[] U0 = Fold(U0Num, CoefDen);
        private static readonly Fx[] Churn0 = Fold(Churn0Num, Churn0Den);
        private static readonly Fx Gamma = PriceMath.Ratio(GammaNum, GammaDen);
        private static readonly Fx KappaQ = PriceMath.Ratio(KappaQNum, KappaDen);
        private static readonly Fx KappaP = PriceMath.Ratio(KappaPNum, KappaDen);
        private static readonly Fx ChurnLo = PriceMath.Ratio(ChurnMinNum, ChurnMinDen);
        private static readonly Fx ChurnHi = PriceMath.Ratio(ChurnMaxNum, ChurnMaxDen);

        private static Fx[] Fold(long[] num, long den)
        {
            var r = new Fx[num.Length];
            for (int i = 0; i < num.Length; i++) r[i] = PriceMath.Ratio(num[i], den);
            return r;
        }

        /// <summary>
        /// **`T4` の本体。**126 セル（7×6×3）の加入者を `docs/core/economy.md` §4.3／§4.4 で動かす。
        ///
        /// ### 期首値のスナップショットを取る理由
        /// `p̄`・`share^nat`・`Q̄`・`負荷` は**他のセルの加入者数**を読む。
        /// 書きながら読むと**添字の順序が結果を変える**（＝ 決定論ではあるが設計に無い経路依存）。
        /// ∴ **期首の `n` を 1 度だけ複製し、すべての読みをそちらへ向ける。**
        /// </summary>
        public static void Step(WorldState s) => Step(s, QualityIndex.DefaultWeights);

        private const int PlayerSlot = 0;

        public static void Step(WorldState s, in QualityWeights w)
        {
            long[] nPrev = (long[])s.SubN.Clone();

            bool strikeActive = s.StrikePending;
            if (strikeActive) s.StrikePending = false;

            // ── 事前計算 1: 品質 `Q/100`（7×6）。**期首の `n` に対する `負荷` で評価する** ──
            Fx[] qFrac = new Fx[Dim.Companies * Dim.Markets];
            for (int c = 0; c < Dim.Companies; c++)
            {
                if (!s.CompaniesArr[c].Active) continue;
                for (int m = 0; m < Dim.Markets; m++)
                {
                    long load = 0;
                    for (int seg = 0; seg < Dim.Segments; seg++) load += nPrev[WorldState.IdxCMS(c, m, seg)];
                    Fx q = QualityIndex.Combine(
                        s.Cov[WorldState.IdxCM(c, m)],
                        QualityIndex.Headroom(load, QualityIndex.Capacity(s, c, m)),
                        QualityIndex.GenMix(s, c, m), in w);
                    if (strikeActive && c == PlayerSlot)
                        q = Fx.Mul(q, LaborModel.StrikeQualityMultiplier, Rounding.Nearest);
                    qFrac[WorldState.IdxCM(c, m)] = q;
                }
            }

            // ── 事前計算 1a: LIC-10c の強制ローミング。免許を全部失った会社は相手の網の品質 × 85%（相手は免許を持つので自社網の値）──
            for (int c = 0; c < Dim.Companies; c++)
            {
                if (!Law.ForcedRoaming.IsRoaming(s, c)) continue;
                for (int m = 0; m < Dim.Markets; m++)
                {
                    int host = Law.ForcedRoaming.Host(s, c, m);
                    Fx q = host < 0 ? Fx.Zero : Law.ForcedRoaming.Quality(qFrac[WorldState.IdxCM(host, m)]);
                    if (strikeActive && c == PlayerSlot)
                        q = Fx.Mul(q, LaborModel.StrikeQualityMultiplier, Rounding.Nearest);
                    qFrac[WorldState.IdxCM(c, m)] = q;
                }
            }

            // ── 事前計算 1b: REG-4 の品質移転（`docs/core/economy.md` §4.5 L538。Q' を §4.3・§4.4 の入力に使う）──
            //    全国シェアは期首の `SubN` から読む（本体が `SubN` を書く前）。
            Law.AccessRules.ApplyQualityTransfer(s, Law.LawModule.ParamsFor(s.Difficulty), qFrac);

            // ── 事前計算 2: 全国シェア `share^nat_j`（`docs/core/economy.md` L423 の γ 項）─────────
            long[] natTotal = new long[Dim.Companies];
            long natAll = 0;
            for (int c = 0; c < Dim.Companies; c++)
            {
                if (!s.CompaniesArr[c].Active) continue;
                long t = 0;
                for (int m = 0; m < Dim.Markets; m++)
                for (int seg = 0; seg < Dim.Segments; seg++)
                    t += nPrev[WorldState.IdxCMS(c, m, seg)];
                natTotal[c] = t;
                natAll += t;
            }
            Fx[] lnNat = new Fx[Dim.Companies];
            for (int c = 0; c < Dim.Companies; c++)
            {
                if (!s.CompaniesArr[c].Active || natAll <= 0) { lnNat[c] = Fx.Zero; continue; }
                // share^nat ∈ [0,1] ⇒ 1 + share^nat ∈ [1,2] ⇒ ln ∈ [0, ln2]。定義域は安全。
                long shareRaw = DivRound.NarrowToInt64(
                    DivRound.Div((Int128)natTotal[c] * Fx.OneRaw, (Int128)natAll, Rounding.Floor),
                    "SubscriberChoice.shareNat");
                lnNat[c] = PriceMath.Ln(new Fx(checked(Fx.OneRaw + shareRaw)));
            }

            // ── 事前計算 2b: `brand`（`#106 adstock` の正規化。`docs/core/economy.md` L433。`DC-1`）───────
            Fx[] brandOf = new Fx[Dim.Companies];
            for (int c = 0; c < Dim.Companies; c++)
                if (s.CompaniesArr[c].Active) brandOf[c] = Brand(s.AdStock[c]);

            // ── 事前計算 3: 参入判定（`cov ≥ 0.05`）────────────────────────────────
            bool[] present = new bool[Dim.Companies * Dim.Markets];
            for (int c = 0; c < Dim.Companies; c++)
            for (int m = 0; m < Dim.Markets; m++)
                present[WorldState.IdxCM(c, m)] =
                    s.CompaniesArr[c].Active && Concentration.CoverageMeetsThreshold(s, c, m, in CoverageOnly);

            // ── 本体 ────────────────────────────────────────────────────────────────
            Span<Fx> u = stackalloc Fx[Dim.Companies];
            Span<bool> inMarket = stackalloc bool[Dim.Companies];
            Span<long> weight = stackalloc long[Dim.Companies];
            Span<Fx> priceRatio = stackalloc Fx[Dim.Companies];
            Span<long> outflowOf = stackalloc long[Dim.Companies];
            Span<long> inflowOf = stackalloc long[Dim.Companies];

            for (int m = 0; m < Dim.Markets; m++)
            {
                // `Q̄_{m,t}` ＝ 当該マーケットの**加入者加重平均品質**（§4.4 L511）。期首の `n` で加重する。
                Fx qBar = MarketAverageQuality(s, nPrev, qFrac, m);

                for (int seg = 0; seg < Dim.Segments; seg++)
                {
                    Money pBar = AveragePrice(s, nPrev, present, m, seg);
                    Money pRef = ReferencePrice(s);

                    // ① 効用 `U_j`
                    Fx maxU = U0[seg];                                     // 外部選択肢 u0_g も max に含める
                    Fx u0 = maxU;
                    for (int c = 0; c < Dim.Companies; c++)
                    {
                        inMarket[c] = present[WorldState.IdxCM(c, m)];
                        weight[c] = 0;
                        priceRatio[c] = Fx.Zero;
                        if (!inMarket[c]) { u[c] = Fx.Zero; continue; }

                        int k = WorldState.IdxCMS(c, m, seg);
                        Fx ratio = PriceRatio(s.P[k], pRef);
                        priceRatio[c] = PriceRatio(s.P[k], pBar);   // 解約の割高（§4.4）は相手との比のまま

                        // U = −α·(p/p_ref) + β·(Q/100) + γ·ln(1+share^nat) + θ·k(cov) + ω·brand
                        // p_ref は世の中の相場（所得に比例。r2）: 全社そろった値上げも外部選択肢へ客を押し出す
                        Fx price = Fx.Mul(Alpha[seg], ratio, Rounding.Nearest);
                        Fx qual = Fx.Mul(Beta[seg], qFrac[WorldState.IdxCM(c, m)], Rounding.Nearest);
                        Fx net = Fx.Mul(Gamma, lnNat[c], Rounding.Nearest);
                        Fx covT = Fx.Mul(Theta[seg], CoverageTerm(s.Cov[WorldState.IdxCM(c, m)]), Rounding.Nearest);
                        Fx brand = Fx.Mul(OmegaFx, brandOf[c], Rounding.Nearest);
                        u[c] = qual + net + covT + brand - price;
                        if (u[c] > maxU) maxU = u[c];
                    }

                    // ② softmax。**シフト不変性を使う**（`PriceMath.Exp` の定義域は |x| ≤ 8）——
                    //    share_j = e^{U_j−M} / ( e^{u0−M} + Σ_k e^{U_k−M} )  は恒等変形であり、
                    //    引数は必ず ≤ 0 になる。`U_j − M < −8` の項は **exp を呼ばず 0** とする。
                    //    （下限でクランプすると e^{−8} ＝ 3.4×10^-4 の**床シェア**が立ち、
                    //      効用が最悪の事業者に幽霊加入者が湧く。切り捨てる向きを採る。）
                    Int128 wSum = ExpShifted(u0, maxU);
                    for (int c = 0; c < Dim.Companies; c++)
                    {
                        if (!inMarket[c]) continue;
                        long wc = (long)ExpShifted(u[c], maxU);
                        weight[c] = wc;
                        wSum += wc;
                    }

                    // ③ 目標 → 解約 → 未加入の溜まりからの獲得（§4.3 の保存則・§4.4）。
                    //    解約した人は未加入に戻り、獲得は未加入（N − Σ残った加入者）からだけ取る。
                    //    求める流入の和が溜まりを超えたら比で削る ⇒ Σ n ≤ max(N, Σ 残り)。
                    long nCap = s.N[WorldState.IdxMS(m, seg)];
                    long kept = 0, want = 0;
                    for (int c = 0; c < Dim.Companies; c++)
                    {
                        if (!s.CompaniesArr[c].Active) { outflowOf[c] = 0; inflowOf[c] = 0; continue; }
                        int k = WorldState.IdxCMS(c, m, seg);
                        long prev = nPrev[k];

                        long target = 0;
                        if (inMarket[c] && wSum > Int128.Zero && weight[c] > 0 && nCap > 0)
                            target = DivRound.NarrowToInt64(
                                DivRound.Div((Int128)nCap * weight[c], wSum, Rounding.Floor),
                                "SubscriberChoice.target");   // 31 §2.1 #2（切り捨て・人数）

                        Fx churn = Churn(seg, qBar, qFrac[WorldState.IdxCM(c, m)], priceRatio[c], inMarket[c], Fx.One);
                        s.ChurnAcc[k] = churn;                 // #15 churn_acc（`Law.RemedyPlanner` が読む）

                        long outflow = prev <= 0 ? 0 : DivRound.NarrowToInt64(
                            DivRound.Div((Int128)prev * churn.Raw, (Int128)Fx.OneRaw, Rounding.Floor),
                            "SubscriberChoice.outflow");        // 同 #2

                        long inflow = 0;
                        if (target > prev)
                        {
                            inflow = DivRound.NarrowToInt64(
                                DivRound.Div((Int128)(target - prev) * LambdaInNum, (Int128)LambdaInDen,
                                             Rounding.Floor), "SubscriberChoice.inflow");   // 同 #2
                            // 上限は純増に掛ける（流出＋人口の 0.8pt）。流入の総量に掛けると、解約の多い区分で釣り合いが人口の 0.8%÷解約率で頭打ちになる（review.md P2-2）
                            long cap = outflow + DivRound.NarrowToInt64(DivRound.Div((Int128)nCap * MaxGainBp, (Int128)BpDen, Rounding.Floor), "SubscriberChoice.inflowCap");
                            if (inflow > cap) inflow = cap;
                        }

                        if (strikeActive && c == PlayerSlot && inflow > 0)   // ストの期は開通できず新規獲得が減る（LAB-2・r8）
                            inflow = DivRound.NarrowToInt64(DivRound.Div((Int128)inflow * LaborModel.StrikeAcquisitionMultiplier.Raw,
                                (Int128)Fx.OneRaw, Rounding.Floor), "SubscriberChoice.strikeInflow");

                        outflowOf[c] = outflow;
                        inflowOf[c] = inflow;
                        kept += prev - outflow;
                        want += inflow;
                    }

                    long pool = nCap - kept;
                    if (pool < 0) pool = 0;
                    for (int c = 0; c < Dim.Companies; c++)
                    {
                        if (!s.CompaniesArr[c].Active) continue;
                        int k = WorldState.IdxCMS(c, m, seg);
                        long inflow = inflowOf[c];
                        if (want > pool)
                            inflow = DivRound.NarrowToInt64(
                                DivRound.Div((Int128)inflow * pool, (Int128)want, Rounding.Floor),
                                "SubscriberChoice.inflowScaled");   // 同 #2
                        long next = nPrev[k] - outflowOf[c] + inflow;
                        if (next < 0) next = 0;
                        s.SubN[k] = next;
                    }
                }
            }
        }

        public static Fx Churn(int seg, Fx qBar, Fx q, Fx priceRatio, bool present, Fx strikeChurnMult)
        {
            Fx acc = Churn0[seg];
            if (present)
            {
                if (qBar > q) acc += Fx.Mul(KappaQ, qBar - q, Rounding.Nearest);
                if (priceRatio > Fx.One) acc += Fx.Mul(KappaP, priceRatio - Fx.One, Rounding.Nearest);
            }
            if (strikeChurnMult != Fx.One) acc = Fx.Mul(acc, strikeChurnMult, Rounding.Nearest);
            return PriceMath.Clamp(acc, ChurnLo, ChurnHi);
        }

        /// <summary>`ω` ＝ 0.60（`docs/core/economy.md` L486・`docs/core/balance-sheet.md` §1 行 102）。</summary>
        public static Fx Omega => OmegaFx;

        // ── `docs/core/economy.md` §4.3 の `brand`（`#106 adstock` をブランドの蓄えそのものとして持つ。r7）──────────
        /// <summary>ブランドの蓄えの四半期の減衰 30%（広告の効果が続くのは 6〜9 か月・Leone 1995。効果が四半期に約 3 割ずつ抜ける形）。</summary>
        private const long BrandKeepNum = 70, BrandKeepDen = 100;
        /// <summary>広告費が業界平均と同じときの 1 期の積み増し 0.15（定常 0.15/0.30 = 0.5）。</summary>
        private const long BrandGainNum = 15, BrandGainDen = 100;
        /// <summary>業界平均に対する広告費の比の上限（ln の定義域の内に収める）。</summary>
        private const long AdRatioMax = 8;
        /// <summary>開始の世界のブランド（業界平均と同じ広告費を続けたときの定常 0.5）。</summary>
        public static readonly Fx BrandSteadyState = PriceMath.Ratio(1, 2);

        /// <summary>`brand = clamp(AdStock, 0, 1)`（蓄えそのもの）。</summary>
        public static Fx Brand(Fx adStock)
            => adStock.Raw <= 0 ? Fx.Zero : adStock.Raw >= Fx.OneRaw ? Fx.One : adStock;

        /// <summary>
        /// ブランドの蓄え（Nerlove-Arrow 型。r7・タスク 20261116-c116bda7）:
        /// `B_t = 0.70·B_{t−1} + 0.15·ln(1 + A_j/Ā)/ln2`（A_j は当期の広告費、Ā は広告を出した会社の平均）。
        /// 何もしなければ四半期に 3 割ずつ弱まり、伸びは使う額が増えるほど鈍り（収穫逓減）、競合の広告費との比で決まる
        /// （大きい会社ほど同じ効きに多くの額が要る・競合の広告が効きを下げる。Sethuraman, Tellis, Briesch 2011）。
        /// 業界平均の広告費で定常 0.5。ω = 0.60 の効用で長期の広告弾力性はおよそ 0.16（同論文の長期の平均 0.24・中央値 0.10 の間）。
        /// **呼ぶ段**: `T4` の料金収入 `F1` を確定させた直後（当ティックの brand を §4.3 が読む）。
        /// </summary>
        public static void StepAdStock(WorldState s, ReadOnlySpan<Money> revenueThisTick)
        {
            Span<long> spend = stackalloc long[Dim.Companies];
            Int128 total = Int128.Zero; int payers = 0;
            for (int c = 0; c < Dim.Companies; c++)
            {
                spend[c] = 0;
                if (!s.CompaniesArr[c].Active) continue;
                long adBps = s.AdBudget[c].Raw;
                if (adBps <= 0 || revenueThisTick[c].Raw <= 0) continue;
                spend[c] = DivRound.NarrowToInt64(DivRound.Div((Int128)revenueThisTick[c].Raw * adBps, (Int128)10_000, Rounding.Floor),
                                                  "SubscriberChoice.AdSpend");
                total += spend[c]; payers++;
            }
            long avg = payers == 0 ? 0 : DivRound.NarrowToInt64(DivRound.Div(total, (Int128)payers, Rounding.Floor), "SubscriberChoice.AdAvg");
            for (int c = 0; c < Dim.Companies; c++)
            {
                if (!s.CompaniesArr[c].Active) continue;
                Int128 b = DivRound.Div((Int128)s.AdStock[c].Raw * BrandKeepNum, (Int128)BrandKeepDen, Rounding.Floor);
                if (spend[c] > 0 && avg > 0)
                {
                    Int128 ratio = DivRound.Div((Int128)spend[c] * Fx.OneRaw, (Int128)avg, Rounding.Floor);
                    if (ratio > (Int128)AdRatioMax * Fx.OneRaw) ratio = (Int128)AdRatioMax * Fx.OneRaw;
                    Fx ln = PriceMath.Ln(new Fx(checked(Fx.OneRaw + (long)ratio)));
                    b += DivRound.Div((Int128)ln.Raw * BrandGainNum * Fx.OneRaw, (Int128)PriceMath.Ln2Raw * BrandGainDen, Rounding.Floor);
                }
                if (b > (Int128)Fx.OneRaw) b = Fx.OneRaw;
                s.AdStock[c] = new Fx((long)b);
            }
        }

        private static readonly Fx OmegaFx = PriceMath.Ratio(OmegaNum, OmegaDen);

        /// <summary>`e^{x − M}` を Q32.32 の raw で返す。`x − M &lt; −8` は 0（定義域外を呼ばない）。</summary>
        private static Int128 ExpShifted(Fx x, Fx max)
        {
            long d = checked(x.Raw - max.Raw);
            if (d < ExpFloorRaw) return Int128.Zero;
            if (d > 0) d = 0;                       // max の定義により起こらない。防御的に押さえる。
            return (Int128)PriceMath.Exp(new Fx(d)).Raw;
        }

        /// <summary>
        /// 世の中の相場 `p_ref = ARPU_base × GDPI`（r2・タスク 20261116-c116bda7）。効用の価格項の分母。
        /// 相場との比で見るので、全社がそろって値上げしても外部選択肢（持たない・減らす）へ客が出る（仏 Free Mobile 参入の推定と同じ型）。
        /// </summary>
        public static Money ReferencePrice(WorldState s)
        {
            long g = s.GdpiPpm > 0 ? s.GdpiPpm : Politics.OpinionModel.GdpiScalePpm;
            return new Money(DivRound.NarrowToInt64(DivRound.Div(
                (Int128)EconParams.ArpuBase * g, (Int128)Politics.OpinionModel.GdpiScalePpm, Rounding.Floor),
                "SubscriberChoice.ReferencePrice"));
        }

        /// <summary>`α_g`（価格感応度）。AI の値決め（AiPricing）が利益最大の値を出すのに読む。</summary>
        public static Fx AlphaOf(int seg) => Alpha[seg];
        /// <summary>`β_g`・`θ_g`。AI の投資（AiEquipmentInvestment）が被覆を広げたときの客の増えを見積もるのに読む。</summary>
        public static Fx BetaOf(int seg) => Beta[seg];
        public static Fx ThetaOf(int seg) => Theta[seg];

        /// <summary>被覆の効用の `k(cov)`（§4.3）。</summary>
        public static Fx CoverageTerm(Fx cov) => cov <= CovKnee ? cov : CovKnee + new Fx((cov.Raw - CovKnee.Raw) / CovSlopeAboveDen);

        internal static Money AveragePrice(WorldState s, long[] nPrev, bool[] present, int m, int seg)
        {
            Int128 acc = Int128.Zero; long w = 0;
            for (int c = 0; c < Dim.Companies; c++)
            {
                if (!s.CompaniesArr[c].Active) continue;
                int k = WorldState.IdxCMS(c, m, seg);
                long n = nPrev[k];
                if (n <= 0) continue;
                acc += (Int128)s.P[k].Raw * n;
                w += n;
            }
            if (w > 0)
                return new Money(DivRound.NarrowToInt64(
                    DivRound.Div(acc, (Int128)w, Rounding.Floor), "SubscriberChoice.pBar"));

            Int128 sum = Int128.Zero; int cnt = 0;
            for (int c = 0; c < Dim.Companies; c++)
            {
                if (!present[WorldState.IdxCM(c, m)]) continue;
                sum += s.P[WorldState.IdxCMS(c, m, seg)].Raw;
                cnt++;
            }
            if (cnt == 0) return Money.Zero;
            return new Money(DivRound.NarrowToInt64(
                DivRound.Div(sum, (Int128)cnt, Rounding.Floor), "SubscriberChoice.pBarFlat"));
        }

        private const long PriceRatioMax = 1L << 20;

        public static Fx PriceRatio(Money p, Money pBar)
        {
            if (pBar.Raw <= 0) return Fx.One;
            if (p.Raw <= 0) return Fx.Zero;
            Int128 q = DivRound.Div((Int128)p.Raw * Fx.OneRaw, (Int128)pBar.Raw, Rounding.Nearest);
            Int128 cap = (Int128)PriceRatioMax * Fx.OneRaw;
            if (q > cap) q = cap;
            return new Fx(DivRound.NarrowToInt64(q, "SubscriberChoice.priceRatio"));
        }

        public static Fx MarketAverageQuality(WorldState s, long[] nPrev, Fx[] qFrac, int m)
        {
            Int128 acc = Int128.Zero; long w = 0;
            for (int c = 0; c < Dim.Companies; c++)
            {
                if (!s.CompaniesArr[c].Active) continue;
                long n = 0;
                for (int seg = 0; seg < Dim.Segments; seg++) n += nPrev[WorldState.IdxCMS(c, m, seg)];
                if (n <= 0) continue;
                acc += (Int128)qFrac[WorldState.IdxCM(c, m)].Raw * n;
                w += n;
            }
            if (w <= 0) return Fx.Zero;
            return new Fx(DivRound.NarrowToInt64(
                DivRound.Div(acc, (Int128)w, Rounding.Floor), "SubscriberChoice.qBar"));
        }
    }
}
