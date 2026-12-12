using System;
using Carrier.Core.Economy;
using Carrier.Core.Model;

namespace Carrier.Core.Politics
{
    public static class AuctionValuation
    {
        /// <summary>プレイヤーの会社スロット。`33` の `player`。</summary>
        public const int PlayerSlot = 0;

        // ── 人口・シェア・カバレッジ ─────────────────────────────────────────────

        public static long Pop(WorldState s, int market)
        {
            long p = 0;
            for (int g = 0; g < Dim.Segments; g++) p += s.N[WorldState.IdxMS(market, g)];
            return p;
        }

        /// <summary>全国人口 ＝ Σ_m POP_m（`40-03` §3.3.1「Σ POP_m ＝ 全国人口」）。</summary>
        public static long NationalPop(WorldState s)
        {
            long p = 0;
            for (int m = 0; m < Dim.Markets; m++) p += Pop(s, m);
            return p;
        }

        /// <summary>会社 c の全国加入者数。</summary>
        public static long Subscribers(WorldState s, int c)
        {
            long n = 0;
            for (int m = 0; m < Dim.Markets; m++)
                for (int g = 0; g < Dim.Segments; g++)
                    n += s.SubN[WorldState.IdxCMS(c, m, g)];
            return n;
        }

        /// <summary>全事業者の全国加入者合計。</summary>
        public static long SubscribersTotal(WorldState s)
        {
            long n = 0;
            for (int c = 0; c < Dim.Companies; c++) n += Subscribers(s, c);
            return n;
        }

        /// <summary>会社 c の全国シェア（加入者ベース）。合計 0 なら 0。</summary>
        public static Fx NationalShare(WorldState s, int c)
        {
            long total = SubscribersTotal(s);
            if (total <= 0) return Fx.Zero;
            return Fx.Div(Fx.FromInt(Subscribers(s, c)), Fx.FromInt(total), Rounding.Floor);
        }

        /// <summary>
        /// 会社 c の全国人口カバレッジ ＝ Σ_m POP_m × cov[c,m] ÷ Σ_m POP_m。
        /// **免許は帯域単位・全国 1 枚**（裁定 1）であるため、`κ` の `cov` は全国集計で読む。
        /// </summary>
        public static Fx NationalCoverage(WorldState s, int c)
        {
            long totalPop = NationalPop(s);
            if (totalPop <= 0) return Fx.Zero;
            Int128 acc = Int128.Zero;
            for (int m = 0; m < Dim.Markets; m++)
                acc += (Int128)Pop(s, m) * s.Cov[WorldState.IdxCM(c, m)].Raw;
            Int128 q = DivRound.Div(acc, (Int128)totalPop, Rounding.Floor);
            return new Fx(DivRound.NarrowToInt64(q, "NationalCoverage"));
        }

        // ── §3.2 集中指標と set-aside トリガ（T6）───────────────────────────────

        /// <summary>`S_top ＝ max_i (subs_i / Σ_j subs_j)`（AUC-22。全事業者・全国）。</summary>
        public static Fx STop(WorldState s)
        {
            long total = SubscribersTotal(s);
            if (total <= 0) return Fx.Zero;
            long top = 0;
            for (int c = 0; c < Dim.Companies; c++)
            {
                long n = Subscribers(s, c);
                if (n > top) top = n;
            }
            return Fx.Div(Fx.FromInt(top), Fx.FromInt(total), Rounding.Floor);
        }

        /// <summary>
        /// `HHI_nat ＝ Σ_i (share_i × 100)²`（0..10000。AUC-22）。
        /// **有理数の厳密計算**（`Σ subs_i² × 10000 ÷ total²`）を Int128 で行い、最後に 1 度だけ floor する
        /// （`contracts/rounding-determinism` §1.2「閾値の可否判定に固定小数点の丸め誤差を持ち込まない」）。
        /// </summary>
        public static long HhiNational(WorldState s)
        {
            long total = SubscribersTotal(s);
            if (total <= 0) return 0;
            Int128 num = Int128.Zero;
            for (int c = 0; c < Dim.Companies; c++)
            {
                Int128 n = Subscribers(s, c);
                num += n * n;
            }
            num *= 10000;
            Int128 den = (Int128)total * total;
            return DivRound.NarrowToInt64(DivRound.Div(num, den, Rounding.Floor), "HhiNational");
        }

        /// <summary>
        /// AUC-23（ヒステリシス）。`40-03` §3.2。**適用は phase 11 で凍結する**（AUC-25）——
        /// 本関数は T6 で毎ティック評価し、`Announce` は結果を 1 度だけ読む。
        /// 発火側は S_top 脚・HHI 脚とも t=0 ベースライン相対化（AUC-23b・AUC-23c）。
        /// </summary>
        public static bool EvaluateTrigger(WorldState s, AuctionParams P)
        {
            Fx sTop = STop(s);
            long hhi = HhiNational(s);
            Fx t = P.TShare[(int)s.Regime];
            if (!s.SetasideTriggerActive)
                // AUC-23c（`auction.md` v1.2.15）: S_top 脚・HHI 脚とも t=0 ベースライン相対化する
                // （各々の絶対閾値との連言。発火判定のみに適用。解除側は下のとおり絶対値のまま）。
                return (sTop >= t && sTop >= P.STopBase + P.ShareDelta)
                    || (hhi >= P.ThresholdHhi && hhi >= P.HhiBase + P.HhiDelta);
            // 解除側: S_top < T − 0.05 かつ HHI < 2200（絶対値のまま据え置く。AUC-23b・AUC-23c とも解除判定を変更しない）
            return !(sTop < t - P.ShareHysteresis && hhi < P.ThresholdHhiRelease);
        }

        // ── §3.3.1 ComputeVpub（`33` §2.5.1・§2.5.1b）──────────────────────────

        public static Money ArpuRival(WorldState s)
        {
            Int128 num = Int128.Zero;
            long den = 0;
            for (int c = 0; c < Dim.Companies; c++)
            {
                if (c == PlayerSlot) continue;               // ★X-1: プレイヤー除外
                if (!s.CompaniesArr[c].Active) continue;
                for (int m = 0; m < Dim.Markets; m++)
                    for (int g = 0; g < Dim.Segments; g++)
                    {
                        int i = WorldState.IdxCMS(c, m, g);
                        long n = s.SubN[i];
                        if (n <= 0) continue;
                        num += (Int128)s.P[i].Raw * n;
                        den += n;
                    }
            }
            if (den <= 0) return Money.Zero;
            return new Money(DivRound.NarrowToInt64(
                DivRound.Div(num, (Int128)den, Rounding.Floor), "ArpuRival"));
        }

        /// <summary>
        /// `ARPU_macro` ＝ 外生系列の床（`33` §2.5.1b）。
        /// **［欠陥 F-4］`40-03` §3.3.1 が読む `s.macro.arpu_index` は `41`／`data/gamestate-catalog` に存在しない。**
        /// 本実装は `42` §1.3 #34 の基準 ARPU（`EconParams.ArpuBase`。**§0.1 の唯一の絶対アンカー**）を床に用いる ——
        /// プレイヤー非依存・外生・不変であり、`33` §2.5.1b が床に求める性質
        /// （「競合が一社も残らなくても V_pub に外生的な床を与える」）を満たす。
        /// </summary>
        public static Money ArpuMacroFloor() => new Money(EconParams.ArpuBase);   // 景気での名目成長（economy.md §3.6）は先送り DEFER(D-41)

        /// <summary>`ARPU_ref ＝ max(ARPU_rival, ARPU_macro)`（`33` §2.5.1b）。</summary>
        public static Money ArpuRef(WorldState s) => Money.Max(ArpuRival(s), ArpuMacroFloor());

        /// <summary>
        /// `V_pub ＝ Σ_m POP_m × ARPU_ref × μ_gen × T_eff × δ`（`40-03` §3.3.1）。
        /// **凍結時点で整数化する**（同 §3.3 の `floor(...)`）。
        /// </summary>
        public static Money ComputeVpub(WorldState s, AuctionParams P, int gen)
        {
            long totalPop = NationalPop(s);
            if (totalPop <= 0) return Money.Zero;
            Money basePop = ArpuRef(s) * totalPop;                                  // Money × long（checked）
            Money withMu = Fx.MulToMoney(basePop, P.MuGen[gen], Rounding.Floor);    // μ_gen
            Money withT = withMu * P.TEff;                                          // T_eff ＝ T_lic/4
            return Fx.MulToMoney(withT, P.Delta, Rounding.Floor);                   // δ・最後に floor
        }

        // ── K_buildout（`docs/core/domains/politics-law/auction.md` §2.10.2 L1103-1106 ＝ LIC-4 の唯一の定義）───

        /// <summary>
        /// `κ ＝ clamp( κ₀ × (1 ＋ λ_c × cov/(1−cov+ε) ＋ λ_s × share/(1−share+ε)), κ₀, κ_max )`。
        /// 入力は**プレイヤーの** cov・share（`auction.md` §2.10.2 L1103「κ(cov_player, share_player)」・規律 X-2）。
        /// 丸めは**切り上げ側**（E-R1「支出・課税は切り上げ」。K_buildout は義務履行 capex）。
        /// </summary>
        public static Fx Kappa(WorldState s, AuctionParams P)
        {
            Fx cov = NationalCoverage(s, PlayerSlot);
            Fx share = NationalShare(s, PlayerSlot);
            Fx covDen = Fx.One - cov + P.KappaEps;      // ≥ ε > 0
            Fx shareDen = Fx.One - share + P.KappaEps;
            Fx tc = Fx.Mul(P.LambdaCov, Fx.Div(cov, covDen, Rounding.Ceiling), Rounding.Ceiling);
            Fx ts = Fx.Mul(P.LambdaShare, Fx.Div(share, shareDen, Rounding.Ceiling), Rounding.Ceiling);
            Fx k = Fx.Mul(P.Kappa0, Fx.One + tc + ts, Rounding.Ceiling);
            return PoliticsNumerics.Clamp(k, P.Kappa0, P.KappaMax);
        }

        /// <summary>
        /// `K_buildout ＝ κ(cov, share) × V_pub × tierMult(tier)`（`40-03` §3.3 の注記）。
        ///
        /// **［欠陥 F-7］**`docs/core/domains/politics-law/elections-and-opinion.md` §3.5 #6 は
        /// 「**κ₀ を** ×0.8／×1.0／×1.3」と書くが、
        /// `40-03` §3.3 は「κ(cov,share) × v_pub × **tierMult(tier)**」（全体に乗じる）と書き、
        /// `docs/core/domains/politics-law/auction.md` §2.4.3 AUC-6b も
        /// 「`K_buildout ← K_buildout_告知時 × (tier係数_最上位 ÷ tier係数_告知時)`」と**比を全体に乗じる。**
        /// κ には clamp があるため両者は一致しない。**本実装は AUC-6b と両立する後者を採る。**
        /// </summary>
        public static Money ComputeKBuildout(WorldState s, AuctionParams P, Money vPub, int tier)
        {
            Money k = Fx.MulToMoney(vPub, Kappa(s, P), Rounding.Ceiling);
            return Round.Ceil(k, P.TierMultNum[tier], P.TierMultDen);   // 33 §0.5 E-R1: 支出は切り上げ
        }

        /// <summary>
        /// 会社 c の今の局から、各市場でティア tier の最終マイルストーンの被覆に届くまでに足りない設備額の和（会社別の K_buildout,i の網の側）
        /// </summary>
        public static Money NetworkBuildout(WorldState s, int c, int tier) => NetworkBuildoutTo(s, c, AuctionLicenseTerms.FinalTargetCov(tier));

        /// <summary>
        /// 会社 c の世代 minGen 以上の今の局から、各市場で被覆 targetCov に届くまでに足りない設備額の和（minGen 0 は全世代）。
        /// K_duty は lot.Gen で呼び、USO 指定で未参入の市場を外す（LIC-3: 開局の対象にしない）。V_i の網の側は全世代のまま・外さない
        /// </summary>
        public static Money NetworkBuildoutTo(WorldState s, int c, Fx targetCov, int minGen = 0, bool skipUsoBlocked = false)
        {
            long target = targetCov.Raw;
            long need = 0;
            Span<bool> blocked = stackalloc bool[Dim.Markets];
            if (skipUsoBlocked) Law.LicenseRules.UsoEntryBlockedMask(s, c, blocked);
            for (int m = 0; m < Dim.Markets; m++)
            {
                if (blocked[m]) continue;
                long have = Law.LicenseRules.StationsRawFromGen(s, c, m, minGen);
                long req = NetworkPhysics.RequiredEquipRawFor(target, m);
                if (req > have) need += req - have;
            }
            return new Money(need);
        }

        /// <summary>`cap ＝ floor(β × v_pub)`（AUC-9b。**不活性な安全弁**）。`40-03` §3.3。</summary>
        public static Money Cap(AuctionParams P, Money vPub)
            => Fx.MulToMoney(vPub, P.Beta, Rounding.Floor);

        /// <summary>
        /// `n_op ＝ CountActiveLicensedOperators(s)` —— **`status == Active` の免許の保有者数**（`40-03` §3.3・m-6b）。
        /// 会社は重複して数えない。
        /// </summary>
        public static int CountActiveLicensedOperators(WorldState s)
        {
            Span<bool> seen = stackalloc bool[Dim.Companies];
            for (int i = 0; i < Dim.Companies; i++) seen[i] = false;
            for (int i = 0; i < s.Licenses.Count; i++)
            {
                License lic = s.Licenses[i];
                if (lic.Status != LicenseStatus.Active) continue;
                int c = lic.Holder.Value - 1;
                if (c < 0 || c >= Dim.Companies) continue;
                if (!s.CompaniesArr[c].Active) continue;
                seen[c] = true;
            }
            int n = 0;
            for (int i = 0; i < Dim.Companies; i++) if (seen[i]) n++;
            return n;
        }
    }
}
