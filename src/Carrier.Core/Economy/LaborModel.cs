using Carrier.Core.Ledger;
using Carrier.Core.Model;
using Carrier.Core.Politics;

namespace Carrier.Core.Economy
{
    public static class LaborModel
    {
        private const int PlayerSlot = AuctionValuation.PlayerSlot;

        // ── 確定値（`docs/core/detailed-design/40-03-politics-law.md` 冒頭の確定値表。以後の較正対象は τ0・σ0・p_cap の 3 項のみで
        //    あり—`docs/core/politics-law.md` LAB-4—η_lab・γ_lab・r_thr は較正対象ですらない。本発注は再較正
        //    UI を作らないため全 9 項を等しく `literal` として扱う）───────────────────
        public static readonly Fx Tau0 = PoliticsNumerics.Ratio(6, 100);
        public static readonly Fx TauMin = PoliticsNumerics.Ratio(2, 100);
        public static readonly Fx TauMax = PoliticsNumerics.Ratio(30, 100);
        public static readonly Fx Sigma0 = PoliticsNumerics.Ratio(120, 100);
        public static readonly Fx RThr = PoliticsNumerics.Ratio(95, 100);
        public static readonly Fx PCap = PoliticsNumerics.Ratio(30, 100);

        /// <summary>`λ_labor(LIB/SOC/IND) = (0.0/+0.4/+0.1)`（`docs/core/detailed-design/40-03-politics-law.md` 冒頭・`labor-and-ai-exit.md` §8）。</summary>
        private static readonly Fx[] LambdaLabor =
            { Fx.Zero, PoliticsNumerics.Ratio(40, 100), PoliticsNumerics.Ratio(10, 100) };

        /// <summary>`w_base` ＝ 2,126,000 CU／人／ティック（`docs/core/balance-sheet.md` §1.10 #5 が正本）。</summary>
        public const long WBase = 2_126_000;

        /// <summary>
        /// `QualityPenalty` の「−0.15 の最大幅」（`docs/core/detailed-design/40-03-politics-law.md` §6.4）。
        /// </summary>
        private static readonly Fx QualityPenaltyMax = PoliticsNumerics.Ratio(15, 100);

        /// <summary>
        /// `StrikeOccurred` の品質係数倍率（×0.75。修理の遅れ）・新規獲得の倍率（×0.40。開通できない）・SCANDAL 加算（+0.15）
        /// （`labor-and-ai-exit.md` §8 LAB-2）。解約とブランドには効かせない（r8・タスク 20261116-c116bda7）:
        /// 通信会社のストで確かめられたのは開通の減少・修理の遅れ・減益で、解約率やブランドの低下の資料は見つからなかった
        /// （Verizon 2016・AT&T 2024・BT 2022）。×0.40 は AT&T 南東部 2024（約 30 日）でファイバー純増が約 5 万減った（四半期 22.6 万）を、
        /// ストの期間に寄せた目安（要約のみ・未確認）。
        /// </summary>
        public static readonly Fx StrikeQualityMultiplier = PoliticsNumerics.Ratio(75, 100);
        public static readonly Fx StrikeAcquisitionMultiplier = PoliticsNumerics.Ratio(40, 100);
        public static readonly Fx StrikeScandalDelta = PoliticsNumerics.Ratio(15, 100);

        /// <summary>
        /// **離職率**: `turnover(r) = clamp(τ0 × r^(−η_lab), τ_min, τ_max)`。`η_lab = 2.0`（整数冪）。
        /// `r ≤ 0` は防御的に `τ_max` を返す（呼び手は `C-05`（T0）で `r &gt; 0` を保証済み）。
        /// </summary>
        public static Fx Turnover(Fx r)
        {
            if (r.Raw <= 0) return TauMax;
            Fx rSquared = Fx.Mul(r, r, Rounding.Nearest);
            if (rSquared.Raw <= 0) return TauMax;
            Fx t = Fx.Div(Tau0, rSquared, Rounding.Nearest);
            if (t < TauMin) return TauMin;
            if (t > TauMax) return TauMax;
            return t;
        }

        /// <summary>
        /// **ストライキ発生確率**:
        /// `p_strike(r) = clamp(σ0 × max(0, r_thr − r)^γ_lab × (1 + λ_labor[regime]), 0, p_cap)`。
        /// `γ_lab = 1.5` は `x^1.5 = x·√x`（`PoliticsNumerics.Sqrt`）で決定論的に計算する。
        /// </summary>
        public static Fx PStrike(Fx r, Regime regime)
        {
            Fx baseVal = RThr - r;
            if (baseVal.Raw < 0) baseVal = Fx.Zero;
            Fx sqrtBase = PoliticsNumerics.Sqrt(baseVal);
            Fx pow15 = Fx.Mul(baseVal, sqrtBase, Rounding.Nearest);
            Fx withRegime = Fx.Mul(pow15, Fx.One + LambdaLabor[(int)regime], Rounding.Nearest);
            Fx scaled = Fx.Mul(Sigma0, withRegime, Rounding.Nearest);
            if (scaled.Raw < 0) return Fx.Zero;
            if (scaled > PCap) return PCap;
            return scaled;
        }

        /// <summary>
        /// **`QualityPenalty` の減衰幅**: `(turnover(r) − τ_min)/(τ_max − τ_min) × 0.15`。
        /// `turnover` が `[τ_min, τ_max]` にクランプ済みのため、この比は常に `[0, 1]` に収まる。
        ///
        /// **`labor-and-ai-exit.md` §8 L116 の丸括弧は誤植**（正しく閉じると
        /// 「×(1 − 比) × 0.15」となり品質が最大 85% 毀損する誤読を招く）。
        /// **`docs/core/detailed-design/40-03-politics-law.md` §6.4 の疑似コードのペイロード** `(turnover−τ_min)/(τ_max−τ_min)×0.15`
        /// （最大 −15%）**が正しい読みである**——両文書とも同一の LAB-1(b) を指しており、
        /// 数値ペイロードを持つ `docs/core/detailed-design/40-03-politics-law.md` 側を正本として採用する（判定記録 103 §2 に明記。
        /// A-18 の分類訂正と同型の「複数正本間の食い違いを実装判断で解決し記録する」パターン）。
        /// **返り値は「減衰幅」（0〜0.15）そのもの**であり、品質への乗率は `1 − 減衰幅`。
        /// </summary>
        public static Fx QualityPenaltyFraction(Fx r)
        {
            Fx t = Turnover(r);
            Fx ratio = Fx.Div(t - TauMin, TauMax - TauMin, Rounding.Nearest);
            if (ratio.Raw < 0) ratio = Fx.Zero;
            if (ratio > Fx.One) ratio = Fx.One;
            return Fx.Mul(ratio, QualityPenaltyMax, Rounding.Nearest);
        }

        /// <summary>
        /// **人件費（プレイヤー・賃金指数込み）**: `floor(Personnel(s, player) × r)`。
        ///
        /// `docs/core/economy.md` §4.6.1 の正本式は `人件費 = σ_lab·単位運用コスト·加入者数·r` だが、
        /// **既存 `Personnel(s,c)` は改変しない**（`Round.Floor(unitTotal, σ_lab)` のまま）——
        /// `OperatingCostsAndDepreciation` の「その他営業費用 ＝ unitTotal − Personnel」が
        /// `Personnel` に依存しており、`Personnel` 自体を `×r` すると `r = 1` の基準ケースで
        /// 既存の元帳フィクスチャがビット単位で変わってしまう（判定記録 103 §2）。
        /// ∴ **`×r` は本関数だけが担う独立した層**とし、呼び出し箇所は
        /// **`T7` の P-02 記帳**と**`ComputeEmployeesPlayer` の分子**の 2 箇所に限定する
        /// （`docs/core/economy.md` §4.6.1 の「その他運用コスト」側は `r` を含まないため、`Personnel` の
        /// 基準値自体は不変のままでよい）。
        /// </summary>
        public static Money PersonnelForPlayer(WorldState s)
        {
            Money baseline = BusinessEconomy.Personnel(s, PlayerSlot);
            Fx r = s.WageIndex;
            if (r.Raw <= 0) return Money.Zero;
            return Round.Floor(baseline, r.Raw, Fx.OneRaw);
        }

        /// <summary>
        /// **LAB-0（従業員数の数値意味論）**: `E_t = floor(人件費_t ÷ (r_t × w_base))`。
        /// `docs/core/economy.md` §16 E-12 は「賃金指数 `r_t` は厳密に約分される」と明記する
        /// （代数的には `E_t = Θ·(n/n_ref)^{−η}·n` に帰着し `r` に依存しない）——
        /// 本実装は疑似コードの割り算の形をそのまま実装し、この不変量を単体テストで検証する
        /// （2 回の `floor` を経るため厳密な等式ではなく ±1 の許容誤差で検査する。判定記録 103）。
        /// **`[Derived]`**——状態として保持しない（`docs/core/politics-law.md` LAB-0 が明示。毎回この関数で導出する）。
        /// </summary>
        /// <summary>
        /// **曲線表示用サンプル点数**（「賃金→離職率・ストライキ確率の曲線を
        /// 散布または折れ線で」）。`r ∈ [0.50, 1.50]` を 0.10 刻みで 11 点——**表示レンジの選択は
        /// UI 判断であり正本に規定は無い**（`r` の定義域そのものに上限は無いため、`r_thr = 0.95` を
        /// 挟む「読んで意味のある」帯を選んだ。判定記録 103 §2）。ゲームの力学には影響しない。
        /// </summary>
        public const int CurveSampleCount = 11;
        private static readonly Fx CurveRMin = PoliticsNumerics.Ratio(50, 100);
        private static readonly Fx CurveRStep = PoliticsNumerics.Ratio(10, 100);

        /// <summary>`(R, Turnover(R), PStrike(R, regime))` を `CurveSampleCount` 点、`R` 昇順で返す。</summary>
        public static (Fx R, Fx Turnover, Fx PStrike)[] CurveSamples(Regime regime)
        {
            var result = new (Fx, Fx, Fx)[CurveSampleCount];
            for (int i = 0; i < CurveSampleCount; i++)
            {
                Fx r = new Fx(CurveRMin.Raw + (long)i * CurveRStep.Raw);
                result[i] = (r, Turnover(r), PStrike(r, regime));
            }
            return result;
        }

        /// <summary>
        /// 自社が払う人件費（P-02 の記帳・入札の安全の線・不正の節約額が読む）。創業から始めた会社は 在籍（部署の人数の和）× 1 人 1 期の単価 を下限にする
        /// （部署は下限の 2,000 人を抱えるのに、加入者 0 の間は人件費が 0 で給与を払っていなかった・founding-start.md の人件費の下限）。従業員数 E の数え方は変えない
        /// </summary>
        public static Money PayrollPlayer(WorldState s)
        {
            Money personnel = PersonnelForPlayer(s);
            if (s.FoundedTick < 0 || s.Governance == null) return personnel;
            long staff = 0;
            foreach (Carrier.Core.Model.DepartmentState d in s.Governance.Departments) staff += d.EmployeeCount;
            Money floor = WagePerHead(s) * staff;
            return floor.Raw > personnel.Raw ? floor : personnel;
        }

        /// <summary>1 人 1 期の給与の単価 ⌊⌊w_base × 物価⌋ × r⌋（E の分母・創業から始めた会社の基準給与・founding-start.md）</summary>
        public static Money WagePerHead(WorldState s)
        {
            Fx r = s.WageIndex;
            if (r.Raw <= 0) return Money.Zero;
            // w_base も運用費と同じ物価の指数で動かす（人件費だけが GDPI で増えて頭数が膨らまないように。r4）
            Money wIndexed = Round.Floor(new Money(WBase), BusinessEconomy.CostIndexPpm(s), Politics.OpinionModel.GdpiScalePpm);
            return Round.Floor(wIndexed, r.Raw, Fx.OneRaw);
        }

        public static long ComputeEmployeesPlayer(WorldState s)
        {
            Fx r = s.WageIndex;
            if (r.Raw <= 0) return 0;
            Money laborCost = PersonnelForPlayer(s);
            if (laborCost.Raw <= 0) return 0;
            // w_base も運用費と同じ物価の指数で動かす（人件費だけが GDPI で増えて頭数が膨らまないように。r4）
            Money denom = WagePerHead(s);
            if (denom.Raw <= 0) return 0;
            return DivRound.NarrowToInt64(
                DivRound.Div((System.Int128)laborCost.Raw, (System.Int128)denom.Raw, Rounding.Floor),
                "LaborModel.ComputeEmployeesPlayer");
        }
    }
}
