using System;
using Carrier.Core.Economy;
using Carrier.Core.Model;
using Carrier.Core.Rng;

namespace Carrier.Core.Market
{
    /// <summary>
    /// 評価系の入力（`32` §3.2 が列挙する **公開情報のみ**）。
    /// **`V̂`（非公開理論値）・`Ψ` を格納する枠を<u>持たない</u>** —— 型の側で FR-825 を担保する
    /// （`40-02` 検査点 V-M5c は「`ComputeVHat` の戻り値が `P̂` の更新経路に到達しないこと」を求めるが、
    /// 到達しうる引数の枠が無ければ静的に不可能になる）。
    /// </summary>
    public readonly struct PublicValuationInput : System.IEquatable<PublicValuationInput>
    {
        public Money InvestedCap { get; } // IC（有利子負債 ＋ 自己資本 − 現金 − 金融資産。のれんを含む）
        public Money Debt { get; } // 有利子負債
        public Money Cash { get; } // 現金
        public Money FinAssets { get; } // 金融資産（国債簿価 ＋ AI 競合株）
        public long Shares { get; } // S（発行済株式数）
        public long RoicBps { get; } // ROIC（年率・bps。100 bps = 1.00%）
        public long ReBps { get; } // r_e（年率・bps）
        public long GRawBps { get; }
        public PublicValuationInput(Money InvestedCap, Money Debt, Money Cash, Money FinAssets, long Shares, long RoicBps, long ReBps, long GRawBps)
        {
            this.InvestedCap = InvestedCap;
            this.Debt = Debt;
            this.Cash = Cash;
            this.FinAssets = FinAssets;
            this.Shares = Shares;
            this.RoicBps = RoicBps;
            this.ReBps = ReBps;
            this.GRawBps = GRawBps;
        }
        public void Deconstruct(out Money InvestedCap, out Money Debt, out Money Cash, out Money FinAssets, out long Shares, out long RoicBps, out long ReBps, out long GRawBps)
        {
            InvestedCap = this.InvestedCap;
            Debt = this.Debt;
            Cash = this.Cash;
            FinAssets = this.FinAssets;
            Shares = this.Shares;
            RoicBps = this.RoicBps;
            ReBps = this.ReBps;
            GRawBps = this.GRawBps;
        }
        public bool Equals(PublicValuationInput other) => System.Collections.Generic.EqualityComparer<Money>.Default.Equals(InvestedCap, other.InvestedCap) && System.Collections.Generic.EqualityComparer<Money>.Default.Equals(Debt, other.Debt) && System.Collections.Generic.EqualityComparer<Money>.Default.Equals(Cash, other.Cash) && System.Collections.Generic.EqualityComparer<Money>.Default.Equals(FinAssets, other.FinAssets) && System.Collections.Generic.EqualityComparer<long>.Default.Equals(Shares, other.Shares) && System.Collections.Generic.EqualityComparer<long>.Default.Equals(RoicBps, other.RoicBps) && System.Collections.Generic.EqualityComparer<long>.Default.Equals(ReBps, other.ReBps) && System.Collections.Generic.EqualityComparer<long>.Default.Equals(GRawBps, other.GRawBps);
        public override bool Equals(object? obj) => obj is PublicValuationInput other && Equals(other);
        public override int GetHashCode() { unchecked { return (((((((System.Collections.Generic.EqualityComparer<Money>.Default.GetHashCode(InvestedCap!)) * -1521134295 + System.Collections.Generic.EqualityComparer<Money>.Default.GetHashCode(Debt!)) * -1521134295 + System.Collections.Generic.EqualityComparer<Money>.Default.GetHashCode(Cash!)) * -1521134295 + System.Collections.Generic.EqualityComparer<Money>.Default.GetHashCode(FinAssets!)) * -1521134295 + System.Collections.Generic.EqualityComparer<long>.Default.GetHashCode(Shares!)) * -1521134295 + System.Collections.Generic.EqualityComparer<long>.Default.GetHashCode(RoicBps!)) * -1521134295 + System.Collections.Generic.EqualityComparer<long>.Default.GetHashCode(ReBps!)) * -1521134295 + System.Collections.Generic.EqualityComparer<long>.Default.GetHashCode(GRawBps!); } }
        public static bool operator ==(PublicValuationInput left, PublicValuationInput right) => left.Equals(right);
        public static bool operator !=(PublicValuationInput left, PublicValuationInput right) => !left.Equals(right);
        public override string ToString() => $"PublicValuationInput {{ InvestedCap = {InvestedCap}, Debt = {Debt}, Cash = {Cash}, FinAssets = {FinAssets}, Shares = {Shares}, RoicBps = {RoicBps}, ReBps = {ReBps}, GRawBps = {GRawBps} }}";
    }      // ĝ（年率・bps。clamp 前）

    public static class PriceFormation
    {
        // ── §3.2 κ・PBR ───────────────────────────────────────────────────────

        /// <summary>1 ティックの割引率 `ρ = r_e/4`。bps → Fx（比率）。</summary>
        public static Fx TickRate(long annualBps)
            => PriceMath.Ratio(annualBps, 100L * 100L * PriceParams.TicksPerYear);

        /// <summary>bps 表記（100 bps ＝ 1.00%）へ。`PriceParams` は設計書どおり分数で値を持つ。</summary>
        public static long ToBps(long num, long den) => num * 10_000 / den;

        /// <summary>`ĝ^val` の上限 ＝ +300 bps、下限 ＝ −500 bps（`32` §3.2 ［確定］）。</summary>
        public static long GValMaxBps => ToBps(PriceParams.GValMaxNum, PriceParams.GValMaxDen);
        public static long GValMinBps => ToBps(PriceParams.GValMinNum, PriceParams.GValMinDen);
        /// <summary>`ĝ`（生）の上限 ＝ +800 bps。**評価式には入らない**（UI・KPI 予測のみ）。</summary>
        public static long GRawMaxBps => ToBps(PriceParams.GRawMaxNum, PriceParams.GRawMaxDen);

        /// <summary>`ĝ^val = clamp(ĝ, −5%, +3%)`（`32` §3.2 ［確定］。**評価式に入るのはこれのみ**）。</summary>
        public static long GValBps(long gRawBps)
        {
            long hi = GValMaxBps, lo = GValMinBps;
            return gRawBps > hi ? hi : (gRawBps < lo ? lo : gRawBps);
        }

        /// <summary>`ĝ = clamp(加入者成長×0.6 + π×0.4, −5%, +8%)`（`32` §3.2）。UI・KPI 用の生の値。</summary>
        public static long GRawBps(long subGrowthBps, long piBps)
        {
            long g = MacroRates.MulDiv(subGrowthBps, 6, 10) + MacroRates.MulDiv(piBps, 4, 10);
            return g > GRawMaxBps ? GRawMaxBps : (g < GValMinBps ? GValMinBps : g);
        }

        /// <summary>等比 `q = (1+γ)/(1+ρ)`（γ ＝ ĝ^val/4、ρ ＝ r_e/4）。</summary>
        public static Fx GeoRatio(long gValBps, long reBps)
            => Fx.Div(Fx.One + TickRate(gValBps), Fx.One + TickRate(reBps), Rounding.Nearest);

        /// <summary>
        /// `Σ_{h=1..20} q^h` と `q^20` を**同一のループから**返す（`40-02` §2.1 ［拘束的］）。
        /// `q^20` はループの最終値をそのまま使うため両者が必ず整合する。
        /// </summary>
        public static (Fx Sum, Fx QPowH) Annuity(Fx q, int hFc)
        {
            Fx pow = Fx.One;
            Fx sum = Fx.Zero;
            for (int h = 1; h <= hFc; h++)
            {
                pow = Fx.Mul(pow, q, Rounding.Nearest);
                sum += pow;
            }
            return (sum, pow);
        }

        /// <summary>
        /// **`κ ≜ 事業価値^pub / IC`**（`32` §3.2）。
        /// <code>κ = (ROIC/4)·(1 − ĝ^val/ROIC)·Σ + q^H</code>
        /// **`(ROIC/4)(1 − ĝ^val/ROIC) = (ROIC − ĝ^val)/4` は恒等式**であり、
        /// 本実装は後者を用いる —— **`ROIC = 0` で 0 除算にならない**ためである（早期局面で実際に起きる）。
        /// 値は同一。
        /// </summary>
        public static Fx Kappa(long roicBps, long reBps, long gValBps, int hFc = PriceParams.HFc)
        {
            Fx q = GeoRatio(gValBps, reBps);
            (Fx sum, Fx qh) = Annuity(q, hFc);
            Fx coeff = TickRate(roicBps - gValBps);          // (ROIC − ĝ^val)/4
            return Fx.Mul(coeff, sum, Rounding.Nearest) + qh;
        }

        /// <summary>**`PBR = 1 + (κ − 1)·(IC/E)`**（`32` §3.2・§13.3。`40-02` 検査点 V-V1）。</summary>
        public static Fx Pbr(Fx kappa, Fx icOverE)
            => Fx.One + Fx.Mul(kappa - Fx.One, icOverE, Rounding.Nearest);

        // ── §3.2 V̂^pub ───────────────────────────────────────────────────────

        /// <summary>
        /// **公開ファンダメンタル指標 `V̂^pub`**（1 株あたり。`32` §3.2）。
        /// <code>
        /// 事業価値^pub = κ(ROIC, r_e, ĝ^val)·IC          （成長整合。ROIC は 4 期平均の利益）
        /// E^pub        = 事業価値^pub − 有利子負債 + 現金 + 金融資産
        /// V̂^pub        = E^pub / S
        /// </code>
        /// 丸めは切り捨て（`32` §4.7 R-1。プレイヤーの評価が増えない側）。下限 1 CU。
        /// </summary>
        public static Money VHatPub(in PublicValuationInput v, int hFc = PriceParams.HFc)
        {
            if (v.Shares <= 0)
                throw new ArgumentOutOfRangeException(nameof(v), v.Shares, "V̂^pub: S ≤ 0");
            Money ev = Fx.MulToMoney(v.InvestedCap, Kappa(v.RoicBps, v.ReBps, GValBps(v.GRawBps), hFc), Rounding.Floor);
            Money equity = ev - v.Debt + v.Cash + v.FinAssets;
            if (equity.Raw < v.Shares) equity = new Money(v.Shares);      // 1 株 1 CU を下限とする
            return new Money(DivRound.NarrowToInt64(
                DivRound.Div((Int128)equity.Raw, (Int128)v.Shares, Rounding.Floor), "VHatPub"));
        }

        // ── §3.3 微細構造ノイズ ξ ─────────────────────────────────────────────

        /// <summary>
        /// **`ξ_t` ～ i.i.d. `N(0, σ_ξ²)` を `±3σ_ξ` で切断**（`32` §3.3・`40-02` V-M5d）。
        ///
        /// **正規乱数の作り方**: Irwin–Hall（一様 12 個の和 − 6）。
        /// 分散はちょうど 1、値域は `[−6, +6]` で構造的に有界であり、**棄却も `System.Math` も要らない**。
        /// 12 個の一様乱数は `Microstructure` ストリームから **drawIndex ＝ 添字**（位置由来）で引く
        /// （`contracts/rng-keys` §1.5。大域カウンタを使わない ＝ C9 の IL 検査対象）。
        /// 得た `z` を `±3` で切断してから `σ_ξ` を掛ける。
        /// </summary>
        public static Fx Xi(long masterSeed, int companySlot, int tick, Fx sigmaXi)
        {
            const int N = 12;
            Int128 acc = Int128.Zero;
            for (int i = 0; i < N; i++)
            {
                ulong u = Rng.Rng.Draw((ulong)masterSeed, StreamId.Microstructure,
                                       tick, companySlot, 0, 0, i);
                acc += (Int128)(long)(u >> 32);          // [0, 2^32) ＝ Q32.32 の [0,1)
            }
            Int128 z = acc - (Int128)6 * Fx.OneRaw;      // ≒ N(0,1)、|z| ≤ 6
            Int128 lim = (Int128)PriceParams.XiTruncSigma * Fx.OneRaw;
            z = PriceMath.Clamp128(z, -lim, lim);        // ±3σ で切断
            return Fx.Mul(new Fx(DivRound.NarrowToInt64(z, "PriceFormation.Xi")), sigmaXi, Rounding.Nearest);
        }

        // ── §3.3 P̂ の更新 ────────────────────────────────────────────────────

        /// <summary>
        /// **会社ごとの恒久の乱数 `m_t = Σ_{k=k0+1..t} ε_k`**（`32` §3.3）。`ε_k` は種・期・会社から引き ±3σ_ε で切る。
        /// 状態に持たず毎期作り直す（保存の型を変えない）。帯 ±M_max で止める（Exp の定義域を守る・帯の幅は DEFER(D-84)）。
        /// </summary>
        public static Fx DriftM(long masterSeed, int companySlot, int fromTickExclusive, int tick)
        {
            Fx m = Fx.Zero;
            Fx lim = PriceParams.MMax;
            for (int k = fromTickExclusive + 1; k <= tick; k++)
            {
                m += Xi(masterSeed, companySlot, k, PriceParams.SigmaEps);
                if (m > lim) m = lim;
                else if (m < -lim) m = -lim;
            }
            return m;
        }

        /// <summary>`P̂_t = V̂^pub_t · e^{m_t}`（`32` §3.3。公開情報はその期に全部入る）。丸めは Nearest（無偏）・下限 1 CU。</summary>
        public static Money PHatOf(Money vHatPub, Fx m)
        {
            if (vHatPub.Raw <= 0)
                throw new ArgumentOutOfRangeException(nameof(vHatPub), vHatPub.Raw, "PHatOf: V̂^pub ≤ 0");
            Money p = Fx.MulToMoney(vHatPub, PriceMath.Exp(m), Rounding.Nearest);
            return p.Raw < 1 ? new Money(1) : p;
        }

        /// <summary>乱数を積み始める期（その期は m = 0）。自社は上場の期、始めから上場している AI は 0。</summary>
        public static int DriftOrigin(WorldState s, int c)
            => c == 0 && s.ListedSince.HasValue ? s.ListedSince.Value.Value : 0;

        /// <summary>
        /// **段 `T16`**（三表確定 `T15` の<u>後</u>・記帳なし）。
        /// 読む: `#42 S`・`#27 accounts`・マクロ。書く: `#46 P̂`。
        /// `T1` の約定は `#45 A` を動かすが `#46 P̂` を動かさない ∴ `P̂` の更新点はティック内に 1 つだけ。
        /// </summary>
        public static void StepT16(WorldState s)
        {
            MacroRates m = MacroRates.Compute(s);
            for (int c = 0; c < Dim.Companies; c++)
            {
                if (!s.CompaniesArr[c].Listed || !s.CompaniesArr[c].Active) continue;
                if (s.S[c] <= 0) continue;
                PublicValuationInput v = ReadPublicInputs(s, c, m);
                Fx drift = DriftM(s.MasterSeed, c, DriftOrigin(s, c), s.Tick.Value);
                s.PHat[c] = PHatOf(VHatPub(in v), drift);
            }
        }

        /// <summary>
        /// 状態 → 公開入力の写像。**`31` §7.4 の非公開 5 項目を一切含まない**（`40-02` V-M5b）。
        ///
        /// **既知の制約（欠陥 P-3 に登録）**:
        /// 直近 4 ティックの FCF 履歴は `#85 hist` の C9／C10 系列にしか存在せず、
        /// **同系列は会社次元を持たない（D-8。プレイヤー #0 のみ）**。
        /// ∴ AI 発行体の `FCF̄` は当ティックの CF から代用する。**回付先は `41`（会社次元の履歴）**。
        /// </summary>
        public static PublicValuationInput ReadPublicInputs(WorldState s, int c, MacroRates m)
        {
            Money ic = Roic.InvestedCapital(s, c);
            Money cash = Roic.CashAndEquivalents(s, c);
            Money fin = Roic.FinancialAssets(s, c);
            long roicBps = Roic.RoicBps(
                Roic.Nopat(EbitFor(s, c), s.Regime), ic, ic);
            long piBps = EconParams.FxToBps(s.Pi);
            long gRaw = GRawBps(SubscriberGrowthBps(s, c), piBps);

            return new PublicValuationInput(ic, s.Debt[c], cash, fin, s.S[c], roicBps, m.ReBps, gRaw);
        }

        /// <summary>
        /// 加入者数の直近 8 ティックの年率成長（bps・stock-market.md §3.2）＝ (N_t − N_{t−8}) ÷ N_{t−8} ÷ 2 年。
        /// 8 ティック前の記録が無い（始まって 8 ティック未満・加入者 0）ときは 0
        /// </summary>
        public static long SubscriberGrowthBps(WorldState s, int c)
        {
            long now = s.SubsHist9[c * Dim.SubsHistLen + (s.Tick.Value % Dim.SubsHistLen)];
            int back = s.Tick.Value - 8;
            if (back < 0) return 0;
            long then = s.SubsHist9[c * Dim.SubsHistLen + (back % Dim.SubsHistLen)];
            if (then <= 0) return 0;
            return DivRound.NarrowToInt64(
                DivRound.Div((Int128)(now - then) * 10_000, (Int128)then * 2, Rounding.Floor), "PriceFormation.SubscriberGrowthBps");
        }

        // 4 期平均の EBIT。リングは始まりが 0 なので入っている数で割る（4 で割ると始まりの 3 期に ROIC が助走で上がり株価が続けて上がる・CreditRating と同じ）
        private static Money EbitFor(WorldState s, int c)
        {
            Money acc = Money.Zero;
            int filled = 0;
            for (int i = 0; i < Dim.EbitMa4Len; i++)
            {
                Money e = s.EbitMa4[c * Dim.EbitMa4Len + i];
                acc += e;
                if (e.Raw != 0) filled++;
            }
            if (filled == 0) return Money.Zero;
            return new Money(DivRound.NarrowToInt64(
                DivRound.Div((Int128)acc.Raw, (Int128)filled, Rounding.Floor), "PriceFormation.Ebit"));
        }
    }
}
