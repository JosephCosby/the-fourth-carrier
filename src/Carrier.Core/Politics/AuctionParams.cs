using System;
using Carrier.Core.Model;

namespace Carrier.Core.Politics
{
    public sealed class AuctionParams
    {
        // ── 義務ティア（`33` §7.2 LIC-3。`Lot.Tier`／`License.Tier` は int）───────────
        public const int TierLow = 0;
        public const int TierMid = 1;
        public const int TierHigh = 2;

        // ── オークション（`33` §2.4・§2.5）───────────────────────────────────────
        /// <summary>AUC-9b 価格算入額の上限係数 β ＝ 5.0 ［33 L483］。**不活性な安全弁**（C-BETA）。</summary>
        public readonly Fx Beta = PoliticsNumerics.Ratio(5, 1);
        /// <summary>AUC-8b 入札保証金率 γ_bond ＝ 0.15 ［33 L386］。**切り上げで用いる**（支出側）。</summary>
        public readonly long GammaBondNum = 15, GammaBondDen = 100;
        /// <summary>AUC-20 リザーブ係数 ρ_low ＝ 0.20 ［33 L752］。</summary>
        public readonly Fx RhoLow = PoliticsNumerics.Ratio(20, 100);
        /// <summary>AUC-20 リザーブ係数 ρ_high ＝ 0.45 ［33 L753］。</summary>
        public readonly Fx RhoHigh = PoliticsNumerics.Ratio(45, 100);
        /// <summary>AUC-21 set-aside リザーブ ＝ 0.5 × R ［33 L757］。</summary>
        public readonly long ReserveSetAsideNum = 1, ReserveSetAsideDen = 2;
        /// <summary>V_pub の割引・実効化係数 δ ＝ 0.08 ［33 L696］。</summary>
        public readonly Fx Delta = PoliticsNumerics.Ratio(8, 100);
        /// <summary>LIC-1 免許有効期間 T_lic ＝ 40 ティック ［33 L2247］。</summary>
        public readonly int TLic = 40;
        /// <summary>AUC-4 の clamp 上限（N_lots ≤ 5。AUC-17d の 1 回の上限と同じ・判断 20261118-f8916e94 の 4C）。</summary>
        public readonly int NLotsMax = 5;
        /// <summary>AUC-17c 臨時オークションの滞留閾値 ＝ 3 枚 ［33 L615］。</summary>
        public readonly int StagnantThreshold = 3;
        /// <summary>AUC-17e 予告から開催までの最短距離 ＝ 8 ティック ［33 L633］。</summary>
        public readonly int ExtraordinaryNoticeLead = 8;

        // ── 集中トリガ（`33` §2.6.1 AUC-22／AUC-23・`40-03` §3.2）────────────────
        /// <summary>T_HHI ＝ 2500（レジーム不変）［33 L781］。0..10000 スケール。</summary>
        public readonly long ThresholdHhi = 2500;
        /// <summary>ヒステリシスの解除側 HHI ＝ 2200 ［40-03 §3.2］。</summary>
        public readonly long ThresholdHhiRelease = 2200;
        /// <summary>ヒステリシスの解除側シェア差 ＝ 0.05 ［40-03 §3.2］。</summary>
        public readonly Fx ShareHysteresis = PoliticsNumerics.Ratio(5, 100);
        public readonly long HhiBase = 3395;
        public readonly long HhiDelta = 150;
        public readonly Fx STopBase = Fx.Div(Fx.FromInt(7), Fx.FromInt(18), Rounding.Floor);
        /// <summary>
        /// Δ_share ＝ 0.05（AUC-23c・`auction.md` v1.2.15）。`ShareHysteresis`（解除側のシェア差）と
        /// 同値を発火側にも流用する——別の値を持たせる根拠がないため（フィールド初期化子は同一クラスの
        /// 非静的フィールドを参照できない〔CS0236〕ため `ShareHysteresis` への直接参照ではなく
        /// 同じ literal で独立に持つ。値がずれたらここと `ShareHysteresis` の両方を直す）。実効発火閾値は
        /// `S_top ≥ max(T_share[regime], STopBase + ShareDelta)`（発火判定のみに適用。
        /// 解除判定は絶対値のまま据え置く。AUC-23c は解除判定を変更しない）。
        /// </summary>
        public readonly Fx ShareDelta = PoliticsNumerics.Ratio(5, 100);

        public readonly Fx[] TShare = RegimePolicy.TShare;
        /// <summary>#9 λ_SA: LIB 1/4 ／ SOC 1/2 ／ IND 1/4 ［33 §3.5 #9］。</summary>
        public readonly long[] LambdaSaNum = { 1, 1, 1 };
        public readonly long[] LambdaSaDen = { 4, 2, 4 };
        /// <summary>#10 Δρ: LIB −0.05 ／ SOC 0.00 ／ IND +0.05 ［33 §3.5 #10］。</summary>
        public readonly Fx[] DeltaRho =
        {
            PoliticsNumerics.Ratio(-5, 100),   // LIB
            Fx.Zero,                           // SOC
            PoliticsNumerics.Ratio(5, 100),    // IND
        };
        /// <summary>#6 tier_cov: LIB 低 ／ SOC 中 ／ IND 高 ［33 §3.5 #6］。</summary>
        public readonly int[] TierCov = { TierLow, TierMid, TierHigh };
        /// <summary>ティア係数 ×0.8 ／ ×1.0 ／ ×1.3 ［33 §3.5 #6］。AUC-6b はこの**比**を用いる。</summary>
        public readonly long[] TierMultNum = { 80, 100, 130 };
        public readonly long TierMultDen = 100;

        // ── K_buildout の κ（`33` §2.10.2 L1276-1279。LIC-4 が唯一の定義）────────────
        /// <summary>κ₀ ＝ 0.35 ［33 L1279］。</summary>
        public readonly Fx Kappa0 = PoliticsNumerics.Ratio(35, 100);
        /// <summary>λ_c ＝ 0.20 ［33 L1279］。</summary>
        public readonly Fx LambdaCov = PoliticsNumerics.Ratio(20, 100);
        /// <summary>λ_s ＝ 0.35 ［33 L1279］。</summary>
        public readonly Fx LambdaShare = PoliticsNumerics.Ratio(35, 100);
        /// <summary>ε ＝ 0.05 ［33 L1279］。</summary>
        public readonly Fx KappaEps = PoliticsNumerics.Ratio(5, 100);
        /// <summary>κ_max ＝ 2.00 ［33 L1279］。</summary>
        public readonly Fx KappaMax = PoliticsNumerics.Ratio(200, 100);

        // ── 免許料（`33` §7.1・§7.3）──────────────────────────────────────────
        /// <summary>LIC-2 年次免許料 ＝ 0.02 × V_pub ［33 L2248］。</summary>
        public readonly long AnnualFeeNum = 2, AnnualFeeDen = 100;
        /// <summary>LIC-6 更新料 ＝ 0.15 × V_pub ［33 L2292］。</summary>
        public readonly long RenewalFeeNum = 15, RenewalFeeDen = 100;

        /// <summary>
        /// **［較正待ち。正本に数値が無い］** μ_gen（世代性能係数。`docs/core/economy.md` が供給）。
        /// `40-03` §0.3 が「真に較正待ち」に分類した 1 項。
        /// **未注入のときは 1.0**（＝ 世代差を持たない）で作動させる ——
        /// V_pub は 0 にしてはならない（R も免許料も K_buildout も 0 になり、
        /// **リザーブ 0 で免許を総取りできる**という較正欠落より重い欠陥が開くため）。
        /// → 判定記録の F-3。
        /// </summary>
        public readonly Fx[] MuGen = NewOnes(Dim.Gens);   // FR-207 は世代に単調増加。表が仕様に無い DEFER(D-137)

        private static Fx[] NewOnes(int n)
        {
            var a = new Fx[n];
            for (int i = 0; i < n; i++) a[i] = Fx.One;
            return a;
        }

        /// <summary>
        /// 既定インスタンス。**生成後に変更しない**（決定性のため）。
        /// 較正値が入るまでティック経路はこれを読む。
        /// </summary>
        public static readonly AuctionParams Default = new AuctionParams();

        /// <summary>T_eff ＝ T_lic / 4（年数換算。`33` §2.5.1 の記号表）。</summary>
        public int TEff => TLic / 4;

        /// <summary>ρ_open ＝ (トリガ発動 ? ρ_high : ρ_low) ＋ Δρ[regime]（`40-03` §3.3）。</summary>
        public Fx RhoOpen(Regime regime, bool triggerActive)
            => (triggerActive ? RhoHigh : RhoLow) + DeltaRho[(int)regime];

        /// <summary>AUC-6b の ρ_hi ＝ ρ_high ＋ Δρ[regime]（`40-03` §3.4）。</summary>
        public Fx RhoSoleBidder(Regime regime) => RhoHigh + DeltaRho[(int)regime];
    }
}
