using System;
using Carrier.Core.Model;

namespace Carrier.Core.Politics
{
    /// <summary>
    /// **33 §3.5 レジーム × 規制パラメータの写像（13 項）**（FR-501・FR-502・FR-503）。
    /// 添字はすべて `Regime` の値（LIB ＝ 0・SOC ＝ 1・IND ＝ 2）。
    ///
    /// **PL-7**: レジームは政権と 1 対 1 に対応し、政権と独立に遷移しない。
    /// 「レジーム X へ遷移せよ」というプレイヤー操作は**型として存在しない**
    /// （`ICommand` の閉集合 28 種にそのような命令は無い）。
    /// **LOB-4**: 本表の値をロビイングの対象にしてはならない（§5.1）。
    ///
    /// **本表は 3 担当の共有面である** —— tier_cov・T_share・λ_SA はオークション／免許側、
    /// σ_AT は独禁審査側が消費する。**正本は 33 §3.5 であり、本クラスがその唯一の写しである。**
    /// </summary>
    public static class RegimePolicy
    {
        // ── 連続値 8 項（PL-9 の 4 ティック線形移行の対象）────────────────────────

        /// <summary>#1 料金上限係数 φ_price。**LIB は「なし」**（上限そのものが存在しない）。</summary>
        public static readonly bool[] HasPriceCap = { false, true, true };
        /// <summary>#1 φ_price。LIB は無効値（`HasPriceCap` が false）。SOC 1.10・IND 1.35。</summary>
        public static readonly Fx[] PhiPrice =
        {
            Fx.Zero,
            PoliticsNumerics.Ratio(110, 100),
            PoliticsNumerics.Ratio(135, 100),
        };

        /// <summary>#3 USO 基金拠出率 τ_USO（売上高比）。0.0% / 1.2% / 0.6%。</summary>
        public static readonly Fx[] TauUso =
        {
            PoliticsNumerics.Ratio(0, 1000),
            PoliticsNumerics.Ratio(12, 1000),
            PoliticsNumerics.Ratio(6, 1000),
        };

        /// <summary>#4 接続義務の発動シェア閾値 θ_access。50% / 30% / **42%**（§3.5b）。</summary>
        public static readonly Fx[] ThetaAccess =
        {
            PoliticsNumerics.Ratio(50, 100),
            PoliticsNumerics.Ratio(30, 100),
            PoliticsNumerics.Ratio(42, 100),
        };

        /// <summary>#5 接続義務の品質移転率 η_access。0.30 / 0.60 / 0.35。</summary>
        public static readonly Fx[] EtaAccess =
        {
            PoliticsNumerics.Ratio(30, 100),
            PoliticsNumerics.Ratio(60, 100),
            PoliticsNumerics.Ratio(35, 100),
        };

        /// <summary>#10 リザーブ係数の修正 Δρ。−0.05 / 0.00 / +0.05。</summary>
        public static readonly Fx[] DeltaRho =
        {
            PoliticsNumerics.Ratio(-5, 100),
            PoliticsNumerics.Ratio(0, 100),
            PoliticsNumerics.Ratio(5, 100),
        };

        /// <summary>#11 制裁金水準 ψ_fine。0.8 / 1.4 / 1.0。</summary>
        public static readonly Fx[] PsiFine =
        {
            PoliticsNumerics.Ratio(8, 10),
            PoliticsNumerics.Ratio(14, 10),
            PoliticsNumerics.Ratio(10, 10),
        };

        /// <summary>#12 ロビイング発覚係数 χ_expose。0.9 / 1.5 / 0.7。</summary>
        public static readonly Fx[] ChiExpose =
        {
            PoliticsNumerics.Ratio(9, 10),
            PoliticsNumerics.Ratio(15, 10),
            PoliticsNumerics.Ratio(7, 10),
        };

        /// <summary>
        /// #13 法人実効税率 t_corp。22% / 32% / 26%。
        /// **`EconParams.CorporateTaxNum` と同一値でなければならない**（FR-512。§14 D-33-6）。
        /// 一致は `M3PoliticsTests.Regime_TCorp_MatchesEconParams` が機械検査する。
        /// </summary>
        public static readonly Fx[] TCorp =
        {
            PoliticsNumerics.Ratio(22, 100),
            PoliticsNumerics.Ratio(32, 100),
            PoliticsNumerics.Ratio(26, 100),
        };

        // ── 離散値 5 項（t₀+4 に一括切替）───────────────────────────────────────

        /// <summary>#2 USO 対象マーケット数 n_USO。0 / 3 / 2。</summary>
        public static readonly int[] NUso = { 0, 3, 2 };

        /// <summary>#6 免許カバレッジ義務ティア tier_cov。低(0) / 中(1) / 高(2)。</summary>
        public static readonly int[] TierCov = { 0, 1, 2 };

        /// <summary>#6 tier_cov に対応する κ₀ の倍率（×0.8 / ×1.0 / ×1.3）。**添字はティアであってレジームではない。**</summary>
        public static readonly Fx[] TierKappa =
        {
            PoliticsNumerics.Ratio(8, 10),
            PoliticsNumerics.Ratio(10, 10),
            PoliticsNumerics.Ratio(13, 10),
        };

        /// <summary>#7 独禁審査の厳格度 σ_AT。0.00 / +0.35 / −0.25。</summary>
        public static readonly Fx[] SigmaAt =
        {
            PoliticsNumerics.Ratio(0, 100),
            PoliticsNumerics.Ratio(35, 100),
            PoliticsNumerics.Ratio(-25, 100),
        };

        public static readonly Fx[] TShare =
        {
            PoliticsNumerics.Ratio(50, 100),
            PoliticsNumerics.Ratio(40, 100),
            PoliticsNumerics.Ratio(50, 100),
        };

        /// <summary>#9 set-aside 規模係数 λ_SA ＝ 1/4 / 1/2 / 1/4。**分数のまま保持する**（N_SA は天井関数を取るため）。</summary>
        public static readonly long[] LambdaSaNum = { 1, 1, 1 };
        public static readonly long[] LambdaSaDen = { 4, 2, 4 };

        /// <summary>PL-9 の対象となる連続値 8 項の識別子。</summary>
        public enum Continuous
        {
            PhiPrice = 0, TauUso = 1, ThetaAccess = 2, EtaAccess = 3,
            DeltaRho = 4, PsiFine = 5, ChiExpose = 6, TCorp = 7,
        }

        /// <summary>PL-9 の対象となる離散値 5 項の識別子。</summary>
        public enum Discrete { NUso = 0, TierCov = 1, SigmaAt = 2, TShare = 3, LambdaSa = 4 }

        /// <summary>連続値 8 項の素の値（移行を考慮しない当該レジームの値）。</summary>
        public static Fx Raw(Continuous p, Regime g)
        {
            int i = (int)g;
            return p switch
            {
                Continuous.PhiPrice => PhiPrice[i],
                Continuous.TauUso => TauUso[i],
                Continuous.ThetaAccess => ThetaAccess[i],
                Continuous.EtaAccess => EtaAccess[i],
                Continuous.DeltaRho => DeltaRho[i],
                Continuous.PsiFine => PsiFine[i],
                Continuous.ChiExpose => ChiExpose[i],
                Continuous.TCorp => TCorp[i],
                _ => throw new ArgumentOutOfRangeException(nameof(p)),
            };
        }
    }

    /// <summary>
    /// **PL-9／PL-9b／PL-10／PL-11 —— 政権交代時の適用規則**（33 §3.6・40-03 §6.2）。
    ///
    /// **PL-9**: 交代の確定ティックを t₀ とすると、**連続値 8 項は t₀+1 から t₀+4 の 4 ティックで
    /// 線形に旧値から新値へ移行**し、**離散値 5 項は t₀+4 に一括で切り替わる。**
    ///
    /// **なぜこれが裏技耐性なのか**（33 §3.6 の注記）: 偵察ロードで選挙結果を先取りしても、
    /// **効き始めるまでに 4 ティックかかる。** ∴ 選挙前ティックに先回りしても即座の裁定利得が立たない。
    ///
    /// ### ★ 配線上の制約（欠陥 D-M3P-3）
    /// **本規則は「旧レジーム」を必要とするが、`[GameState]` には #57 `regime`（1 個）と
    /// #58 `regime_transition_progress`（0..4）しか無く、旧レジームを保持する場所が無い。**
    /// ∴ **本クラスの純関数は完全に実装しテストするが、`PoliticsStep` からの配線では
    /// 移行を適用できない**。
    /// </summary>
    public static class RegimeTransition
    {
        /// <summary>
        /// PL-9 の線形移行。`cur ＝ old ＋ (new − old) × k / total`。
        /// **k は 0（未着手）〜total（完了）**。33 §0.5 #9「パラメータ自体は有理数で保持し、
        /// 金額化の時点で X-4 を適用」に従い、**ここでは金額化しない**（Q32.32 の最近接丸めのみ）。
        /// </summary>
        public static Fx Interpolate(Fx oldValue, Fx newValue, int k, int total)
        {
            if (total <= 0) throw new ArgumentOutOfRangeException(nameof(total));
            if (k < 0) k = 0;
            if (k > total) k = total;
            if (k == 0) return oldValue;
            if (k == total) return newValue;
            Int128 diff = (Int128)newValue.Raw - oldValue.Raw;
            Int128 add = DivRound.Div(diff * k, (Int128)total, Rounding.Nearest);
            return new Fx(DivRound.NarrowToInt64((Int128)oldValue.Raw + add, "RegimeTransition.Interpolate"));
        }

        /// <summary>PL-9: 移行中の連続値パラメータの現在値。</summary>
        public static Fx Continuous(RegimePolicy.Continuous p, Regime from, Regime to, int progress, int total)
            => Interpolate(RegimePolicy.Raw(p, from), RegimePolicy.Raw(p, to), progress, total);

        /// <summary>
        /// PL-9: 離散値パラメータは **t₀+4 に一括で切り替わる** ——
        /// すなわち `progress &lt; total` の間は**旧レジームの値**を返す。
        /// </summary>
        public static Regime DiscreteSource(Regime from, Regime to, int progress, int total)
            => progress >= total ? to : from;

        /// <summary>
        /// PL-9b（遡及の禁止）: 移行中のパラメータは**当該ティックに新たに発生する事案にのみ**適用し、
        /// 既に開始している事案には遡及しない。すなわち
        /// (a) 課徴金は違反が確定したティックの ψ_fine、
        /// (b) 発行済み免許の tier_cov は変更しない（PL-11）、
        /// (c) 開始済みロビイングの χ_expose は**開始ティックの値**で固定、
        /// (d) 申請済み独禁審査の σ_AT は申請ティックの値で固定。
        ///
        /// **本メソッドは (c) の「開始ティックの値で固定」を表現するための入口である。**
        /// 呼び出し側は「事案が開始したティックのレジームと移行進捗」を渡さなければならない。
        /// </summary>
        public static Fx FrozenAtStart(RegimePolicy.Continuous p, Regime fromAtStart, Regime toAtStart,
                                       int progressAtStart, int total)
            => Continuous(p, fromAtStart, toAtStart, progressAtStart, total);

        /// <summary>
        /// PL-10: 移行スケジュールは t₀ に全期間分が公開される。
        /// 呼び出し側（UI）が t₀+1 〜 t₀+total の値を一度に得るための列挙。
        /// </summary>
        public static void Schedule(RegimePolicy.Continuous p, Regime from, Regime to, int total, Span<Fx> outValues)
        {
            if (outValues.Length != total)
                throw new ArgumentException("Schedule: outValues の長さは total と一致すること");
            for (int k = 1; k <= total; k++) outValues[k - 1] = Continuous(p, from, to, k, total);
        }
    }
}
