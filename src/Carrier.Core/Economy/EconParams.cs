using System;
using Carrier.Core.Model;

namespace Carrier.Core.Economy
{
    /// <summary>
    /// 経済パラメータ。**値の正本は 42 §1（確定表）と 31 の各節**であり、本クラスは写しである。
    /// 利率はすべて **bps（1/100 %pt・年率）の整数**で保持する（浮動小数点は C9 で禁止）。
    /// </summary>
    public static class EconParams
    {
        // ── マクロ（42 §1.2・31 §3.2／§3.3／§3.4）──────────────────────────
        public const long PiTargetBps = 200;      // π*  ［確定］
        public const long RStarBps = 50;          // r*  ［確定］
        public const long TermPremiumBps = 50;    // TP  ［確定］
        public const long Erp0Bps = 450;          // ERP0［確定］実在の ERP 4〜5%（判断 20261121-ae5180e8 の E2）

        public const long CClampBps = 400;        // c ∈ ±4.00 %pt ［確定］
        public const long PiMinBps = 0, PiMaxBps = 600;      // π ∈ [0, 6.00] %
        public const long PolicyMinBps = 0, PolicyMaxBps = 800;   // i ∈ [0, 8.00] %
        public const long ZClampBps = 100;        // z ∈ ±1.00 %pt
        public const long RfMinBps = 100, RfMaxBps = 400;    // r_f ∈ [1.00, 4.00] ［確定］
        public const long ErpMinBps = 400, ErpMaxBps = 500;  // ERP ∈ [4.00, 5.00] ［確定］
        // s ∈ [0.40, 14.00]。SB は Damodaran の合成格付け（2026-01・大手非金融サービス）の信用スプレッド（realism-finance C1）。上限は CCC 以下の社債 OAS（ICE 13.61%）に合わせ、D の遅延損害金 14% を超えない
        public const long SpreadMinBps = 40, SpreadMaxBps = 1400;

        // AR(2)・テイラー則の係数（分数で保持。浮動小数点を持ち込まない）
        public const long Rho1Num = 17939, Rho1Den = 10000;   // ρ1 =  1.7939 ［確定］
        public const long Rho2Num = -8464, Rho2Den = 10000;   // ρ2 = −0.8464 ［確定］
        public const long SigmaCNum = 28, SigmaCDen = 100;    // σ_c = 0.28   ［可変 0.20〜0.40］
        public const long PhiPiNum = 35, PhiPiDen = 100;      // φ_π = 0.35   ［可変］
        public const long PsiZNum = 80, PsiZDen = 100;        // ψ_z = 0.80   ［可変］
        public const long PhiENum = 12, PhiEDen = 100;        // φ_e = 0.12   ［可変］
        public const long PhiSNum = 25, PhiSDen = 100;        // φ_s = 0.25   ［可変］

        // 格付の事業の強さの刻み（economy.md §6.2）。シェアは稼働中の会社の加入者の和に対する比。
        // 営業利益率 20% は無線通信の EBIT 率の業種平均 約 21%（Damodaran 2026-01）を「健全」の線にした較正値。
        public const long RatingShareHighBps = 3500, RatingShareMidBps = 2000, RatingShareLowBps = 1000;
        public const long RatingMarginHighBps = 2000, RatingMarginMidBps = 1000;

        /// <summary>格付別スプレッド SB（42 §1.2 #25・31 §6.2）［確定］。単位 bps。</summary>
        /// <remarks>`Rating.D` はスプレッドの上乗せでなく遅延損害金の率（<see cref="DefaultLateRateBps"/>）で利息を払う（r9）。</remarks>
        public static long SpreadByRatingBps(Rating r) => r switch
        {
            Rating.AAA => 40, Rating.AA => 55, Rating.A => 78, Rating.BBB => 111,
            Rating.BB => 184, Rating.B => 321, Rating.CCC => 885,
            _ => SpreadMaxBps,
        };

        /// <summary>
        /// デフォルト（`Rating.D`）の遅延損害金 年 14%（r9・タスク 20261116-c116bda7）。実務では期限の利益を失って残りの借入を一括で求められ、
        /// 払えない分に約定の遅延損害金がかかり、新しく借りられなくなる（金利の上乗せではない）。14% は法人向け事業性融資の約款の例
        /// （GMO あおぞらネット銀行「事業性融資」2026-08-31）。上限は営業的金銭消費貸借の年 20%（利息制限法 7 条）。
        /// 一括請求の残高は払えないまま残るので、その全額にこの率を掛ける。
        /// </summary>
        public const long DefaultLateRateBps = 1_400;

        // ── 事業・財務（42 §1.3・§1.4・31 §5／§6／§9）─────────────────────
        /// <summary>基準 ARPU（42 §1.3 #34）［不可］。§0.1 の唯一の絶対アンカー。</summary>
        public const long ArpuBase = 9_000;
        /// <summary>設備維持費率の簿価版 0.9%（31 §5.1）。REG-4 の上乗せの基数と入札の現金の見積もり（AuctionBidding）だけが使う（r4 で P-03 を局の物量に移した後も、両者の釣り合いを動かさないため）。</summary>
        public const long MaintNum = 9, MaintDen = 1000;
        /// <summary>
        /// 維持費 P-03 の率 m_maint = 1.7%／期（局の物量 Stations に掛ける・r4・c116bda7）。サイトの運用費（保守・用地賃料・電力）は局があるかぎり掛かり、
        /// 帳簿の償却では減らない。年 6.8% は新設 約 20 万ドルのマクロ局で年 約 1.3 万ドル（保守＋賃料＋電力の推定 年 1.5〜3 万ドルの下端・
        /// research/cost-calibration/sitecost.md の E）。単位運用コストの内数なので、率を変えても P-05 との分け方が変わるだけで費用の合計は変わらない
        /// </summary>
        public const long MaintStationNum = 17;
        public const int LDepTicks = 40;
        public const int LLoanTicks = 40;
        /// <summary>自己資本比率の下限 e_min = 0.25 ⇒ 1/e_min − 1 = 3（42 §1.4 #43）。</summary>
        public const long DebtToEquityMultiple = 3;
        /// <summary>担保掛目 0.70 × 固定資産簿価（42 §1.4 #45）。</summary>
        public const long CollateralNum = 70, CollateralDen = 100;
        /// <summary>インタレストカバレッジ下限 ICR_min = 2.0（42 §1.4 #44）。</summary>
        public const long IcrMinNum = 2, IcrMinDen = 1;
        /// <summary>国債保有上限 θ_gb = 0.30 × 自己資本（42 §1.4 #47）［確定］。</summary>
        public const long ThetaGbNum = 30, ThetaGbDen = 100;
        public const long ThetaCovNum = 30, ThetaCovDen = 100;
        /// <summary>国債の満期 L_gb = 20 ティック（31 §9.1）。</summary>
        public const int GovBondMaturity = 20;
        /// <summary>設備発注上限 ＝ 前 4 ティック営業 CF 合計 × 2.0（42 §1.3 #38）［不可］。</summary>
        public const long CapexCapMultiple = 2;
        /// <summary>法人実効税率 t_corp（42 §1.2 #29）。基準レジーム IND ＝ 26%。</summary>
        public const long TCorpLibNum = 22, TCorpIndNum = 26, TCorpSocNum = 32, TCorpDen = 100;
        /// <summary>ROIC の分母の下限 IC_floor ＝ 1,000,000 CU（31 §7.1）［確定］。</summary>
        public const long IcFloor = 1_000_000;
        /// <summary>ROIC 移動平均の期数 N_ma ＝ 8 ティック（31 §7.1）［確定］。</summary>
        public const int RoicMaTicks = 8;
        /// <summary>1 年 ＝ 4 ティック。年率 → ティック率の換算に用いる。</summary>
        public const long TicksPerYear = 4;

        /// <summary>繰越欠損金の控除の上限（所得に対する %）。上場後は 50%、上場前は 100%（realism-finance B1）。</summary>
        public const long LossCarryLimitListedPct = 50, LossCarryLimitUnlistedPct = 100;

        /// <summary>レジーム → 法人実効税率（33 §3.5 #13）。31 §7.1 と 31 §8.1 S8 は同一値を参照する。</summary>
        public static long CorporateTaxNum(Regime g) => g switch
        {
            Regime.LIB => TCorpLibNum,
            Regime.IND => TCorpIndNum,
            Regime.SOC => TCorpSocNum,
            _ => TCorpIndNum,
        };

        public static long Clamp(long v, long lo, long hi) => v < lo ? lo : (v > hi ? hi : v);

        /// <summary>Fx（単位 %pt）→ bps。丸めは half-to-even（40-01 §7.2.1 SC-7）。</summary>
        public static long FxToBps(Fx v)
            => DivRound.NarrowToInt64(
                DivRound.Div((Int128)v.Raw * 100, (Int128)Fx.OneRaw, Rounding.Nearest), "FxToBps");

        /// <summary>bps → Fx（単位 %pt）。</summary>
        public static Fx BpsToFx(long bps)
            => new Fx(DivRound.NarrowToInt64(
                DivRound.Div((Int128)bps * Fx.OneRaw, (Int128)100, Rounding.Nearest), "BpsToFx"));
    }

    /// <summary>
    /// 4 帯（31 §3.4）。**[Derived] であり [GameState] に存在しない**
    /// —— マクロ 3 変数（#8〜#11）＋ 格付（#37）から毎回再計算する（40-01 §3.3 の注意書き）。
    /// </summary>
    public readonly struct MacroRates : System.IEquatable<MacroRates>
    {
        public long RfBps { get; }
        public long ErpBps { get; }
        public long ReBps { get; }
        public MacroRates(long RfBps, long ErpBps, long ReBps)
        {
            this.RfBps = RfBps;
            this.ErpBps = ErpBps;
            this.ReBps = ReBps;
        }
        public void Deconstruct(out long RfBps, out long ErpBps, out long ReBps)
        {
            RfBps = this.RfBps;
            ErpBps = this.ErpBps;
            ReBps = this.ReBps;
        }
        public bool Equals(MacroRates other) => System.Collections.Generic.EqualityComparer<long>.Default.Equals(RfBps, other.RfBps) && System.Collections.Generic.EqualityComparer<long>.Default.Equals(ErpBps, other.ErpBps) && System.Collections.Generic.EqualityComparer<long>.Default.Equals(ReBps, other.ReBps);
        public override bool Equals(object? obj) => obj is MacroRates other && Equals(other);
        public override int GetHashCode() { unchecked { return ((System.Collections.Generic.EqualityComparer<long>.Default.GetHashCode(RfBps!)) * -1521134295 + System.Collections.Generic.EqualityComparer<long>.Default.GetHashCode(ErpBps!)) * -1521134295 + System.Collections.Generic.EqualityComparer<long>.Default.GetHashCode(ReBps!); } }
        public static bool operator ==(MacroRates left, MacroRates right) => left.Equals(right);
        public static bool operator !=(MacroRates left, MacroRates right) => !left.Equals(right);
        public override string ToString() => $"MacroRates {{ RfBps = {RfBps}, ErpBps = {ErpBps}, ReBps = {ReBps} }}";
        /// <summary>r_f ＝ clamp(i + TP + z, 1.00, 4.00)。</summary>
        public static MacroRates Compute(WorldState s)
        {
            long cBps = EconParams.Clamp(EconParams.FxToBps(s.C), -EconParams.CClampBps, EconParams.CClampBps);
            long piBps = EconParams.Clamp(EconParams.FxToBps(s.Pi), EconParams.PiMinBps, EconParams.PiMaxBps);
            long zBps = EconParams.Clamp(EconParams.FxToBps(s.Z), -EconParams.ZClampBps, EconParams.ZClampBps);

            // i_t = clamp( r* + π + 0.5(π − π*) + 0.5·c , 0.00 , 8.00 )   テイラー型（31 §3.3）
            long i = EconParams.RStarBps + piBps
                   + Half(piBps - EconParams.PiTargetBps)
                   + Half(cBps);
            i = EconParams.Clamp(i, EconParams.PolicyMinBps, EconParams.PolicyMaxBps);

            long rf = EconParams.Clamp(i + EconParams.TermPremiumBps + zBps,
                                       EconParams.RfMinBps, EconParams.RfMaxBps);
            // ERP_t = clamp( ERP0 − φ_e·c , 4.00 , 5.00 )
            long erp = EconParams.Clamp(
                EconParams.Erp0Bps - MulDiv(cBps, EconParams.PhiENum, EconParams.PhiEDen),
                EconParams.ErpMinBps, EconParams.ErpMaxBps);

            return new MacroRates(rf, erp, rf + erp);
        }

        /// <summary>
        /// s_t = clamp( SB(rating) + φ_s·max(0, −c) , 1.00 , 6.00 )。ERP からの床は持たない（投資適格は借入が株より安い・判断 20261121-ae5180e8 の E2）。
        /// </summary>
        public long SpreadBps(WorldState s, int company)
        {
            long cBps = EconParams.Clamp(EconParams.FxToBps(s.C), -EconParams.CClampBps, EconParams.CClampBps);
            long sb = EconParams.SpreadByRatingBps(s.RatingArr[company]);
            long neg = cBps < 0 ? -cBps : 0;
            return EconParams.Clamp(sb + MulDiv(neg, EconParams.PhiSNum, EconParams.PhiSDen),
                                    EconParams.SpreadMinBps, EconParams.SpreadMaxBps);
        }

        /// <summary>r_b,j,t ＝ r_f,t + s_{j,t}（FR-708）。</summary>
        public long BorrowRateBps(WorldState s, int company)
            => s.RatingArr[company] == Rating.D ? EconParams.DefaultLateRateBps : RfBps + SpreadBps(s, company);

        private static long Half(long v)
            => DivRound.NarrowToInt64(DivRound.Div((Int128)v, (Int128)2, Rounding.Nearest), "MacroRates.Half");

        internal static long MulDiv(long v, long num, long den)
            => DivRound.NarrowToInt64(
                DivRound.Div((Int128)v * num, (Int128)den, Rounding.Nearest), "MacroRates.MulDiv");
    
    }
}
