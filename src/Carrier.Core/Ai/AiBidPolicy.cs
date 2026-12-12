using System;
using Carrier.Core.Commands;
using Carrier.Core.Economy;
using Carrier.Core.Ledger;
using Carrier.Core.Model;
using Carrier.Core.Politics;

namespace Carrier.Core.Ai
{
    public static class AiBidPolicy
    {
        /// <summary>AUC-35: b ＝ min(V_i, C_i − K_duty,i)（入札と名簿の判定が共に使う）</summary>
        public static Money BidAmount(WorldState s, AuctionParams P, int c, in Lot lot) =>
            Money.Min(PrivateValue(s, P, c, in lot), AuctionBidding.ComputeBidCapacity(s, c) - AuctionBidding.DutyBuildout(s, c, in lot));

        public static void Submit(WorldState s, AuctionParams P, int c, int band,
                                  LedgerBuffer ledger, EventBuffer events)
        {
            if (c < 0 || c >= Dim.Companies) return;
            if (!s.CompaniesArr[c].Active) return;
            if (c == AuctionValuation.PlayerSlot) return;   // プレイヤーの入札は T1 のコマンド経路（40-01 §5.2 規約 6）

            // ★23 OBS-1: プール判定は §3.4 `IsEligible` と同一。AUC-7 のプール排他により選択の余地は無い
            PoolKind pool = s.CompaniesArr[c].EverHeldLicense ? PoolKind.Normal : PoolKind.SetAside;

            int found = -1;
            for (int i = 0; i < s.ActiveLots.Count; i++)
                if (s.ActiveLots[i].Band == band && s.ActiveLots[i].PoolKind == pool) { found = i; break; }
            if (found < 0) return;                          // 当該プールは不成立（§3.6 と同一の前提）

            Lot lot = s.ActiveLots[found];                  // プール内のロットは id 以外すべて同一

            Money b = BidAmount(s, P, c, in lot);

            // ★M-8: 実行不能なら**入札しない**（切り下げない）。`b` が FreeCash に依存して下がると
            //   `P_clear` が AI の現金繰りに依存し、プレイヤーが 50/30/20 スケジュールを読んで安く落札できる。
            if (b.Raw <= 0) return;
            if (AuctionBidding.CanSubmitBid(s, P, c, in lot, b) != ReasonCode.None) return;

            AuctionBidding.AcceptBids(s, P, c, in lot, b, ledger, events);
        }

        /// <summary>
        /// `V_i ＝ Σ_m POP_m × cov_target × (ARPU_i,m − MC_i,m) × A_i − K_buildout,i − OBLIG_i`、
        /// `A_i ＝ Σ_{k=1..T_lic} (1 + WACC_i/4)^{−k}`（`33` §2.7.3・PL 裁定 answer-k2 の P1）。**状態から 1 回の評価で定まる閉じた式**（AUC-33）。
        ///
        /// **［欠陥 F-14〜F-16］**正本は次の 3 項の**関数形・数値を与えていない**:
        ///   `cov_i,m^target`（「現状カバレッジと規模の経済から決定的に決まる」とのみ）／
        ///   `δ_i`（「格付から決定的」とのみ。数値なし）／`OBLIG_i`（定義のみ）。
        /// 本実装の代用（いずれも**決定的・乱数なし・他社状態非依存**であり AUC-33／AUC-37 を破らない）:
        ///   `cov_target` ＝ max(現状カバレッジ, 当該ティアの最終マイルストーン目標)（LIC-3 の義務水準）／
        ///   `δ_i` ＝ WACC_i の年金現価係数 A_i（<see cref="WaccBps"/>）／`OBLIG_i` ＝ 0。
        /// </summary>
        public static Money PrivateValue(WorldState s, AuctionParams P, int c, in Lot lot)
        {
            if (AuctionBidding.HoldsGeneration(s, c, lot.Gen)) return Money.Zero;   // AUC-7b (1)・§2.7.3

            Fx tierTarget = AuctionLicenseTerms.FinalTargetCov(lot.Tier);
            Money gross = Money.Zero;

            for (int m = 0; m < Dim.Markets; m++)
            {
                long pop = AuctionValuation.Pop(s, m);
                if (pop <= 0) continue;

                Fx cur = s.Cov[WorldState.IdxCM(c, m)];
                Fx covTarget = cur > tierTarget ? cur : tierTarget;     // ［F-14］代用
                if (covTarget.Raw <= 0) continue;

                Money unitMargin = UnitGrossMarginForValuation(s, c, m);
                if (unitMargin.Raw <= 0) continue;

                // POP_m × cov_target（Fx × Count → Count・切り捨て。41 §1.2）
                Int128 reach = DivRound.Div((Int128)pop * covTarget.Raw, (Int128)Fx.OneRaw, Rounding.Floor);
                long reachN = DivRound.NarrowToInt64(reach, "PrivateValue.reach");
                if (reachN <= 0) continue;

                gross += unitMargin * reachN;
            }

            // gross は 1 期分。T_lic 期にわたり WACC で割り引いた年金現価係数を掛ける（PL 裁定 answer-k2 の P1）。
            // 公的な δ（0.08）と T_eff（年）を掛けると期と年がずれ、K_buildout を引く前でも V_i が K の 3〜5 割に留まり AI が一度も入札しなかった
            Money v = Fx.MulToMoney(gross, new Fx(AnnuityFactorRaw(WaccBps(s, c), P.TLic)), Rounding.Floor);
            v -= BuildoutCost(s, c, in lot);                             // − K_buildout,i（会社別）
            // − OBLIG_i ＝ 0 ［F-16］ DEFER(D-137)
            return v.Raw < 0 ? Money.Zero : v;
        }

        /// <summary>
        /// 会社別の義務履行 capex K_buildout,i（auction.md:823）＝ max(ロットの K, 今の設備から各市場で最終マイルストーンの被覆に届くまでの設備額の和)。
        /// ロット共通の K だけを引くと、今の網では守れない免許にも入札し、落札した免許のほぼ全部がその先で制裁の第 4 段に落ちた（PL 裁定 answer-cash2 の W1 の 2）
        /// </summary>
        public static Money BuildoutCost(WorldState s, int c, in Lot lot)
            => Money.Max(lot.KBuildout, AuctionValuation.NetworkBuildout(s, c, lot.Tier));

        /// <summary>
        /// 告知済みのオークションのために取っておく資金（混雑と採算の投資のゲートに使う現金から引く・PL 裁定 answer-cash の V1・answer-cash2 の W1 の 3）。
        /// 参加できて、展開停止でなく、私的価値 ≥ 最低価格のロットごとに「最低価格（入札済みなら入札額）＋会社別の建設費」。
        /// 同じ帯域（1 回のオークション）は 1 度だけ数える。未告知のロットと他社の入札額は使わない
        /// </summary>
        public static Money AuctionReserve(WorldState s, AuctionParams P, int c)
        {
            if (c <= 0 || c >= Dim.Companies || !s.CompaniesArr[c].Active) return Money.Zero;
            if (!Law.DeploymentHalt.PermitsDiscretionaryExpansion(s, Law.Concentration.IdOf(s, c))) return Money.Zero;
            PoolKind pool = s.CompaniesArr[c].EverHeldLicense ? PoolKind.Normal : PoolKind.SetAside;
            Span<bool> seen = stackalloc bool[Dim.Bands];
            Money sum = Money.Zero;
            for (int i = 0; i < s.ActiveLots.Count; i++)
            {
                Lot lot = s.ActiveLots[i];
                if (lot.PoolKind != pool || lot.Band < 0 || lot.Band >= Dim.Bands || seen[lot.Band]) continue;
                if (!AuctionBidding.IsEligible(s, c, pool, lot.Gen, lot.Band) || AuctionSecondChance.IsLot(s, in lot)) continue;   // AUC-17f の 1 枚は自社だけ
                if (PrivateValue(s, P, c, in lot) < lot.Reserve) continue;
                seen[lot.Band] = true;
                Money price = s.Bids[c].Raw > 0 ? s.Bids[c] : lot.Reserve;
                sum += price + BuildoutCost(s, c, in lot);
            }
            return sum;
        }

        /// <summary>
        /// 年率 WACC（bps）＝ 簿価の自己資本比 × r_e ＋ 負債比 × r_b × (1 − τ)。r_b は格付のスプレッドを含む（auction.md §2.7.3「δ_i は格付から決定的」）。
        /// 自己資本が 0 以下なら負債だけ、負債も 0 なら r_e。
        /// </summary>
        public static long WaccBps(WorldState s, int c)
        {
            MacroRates r = MacroRates.Compute(s);
            long rbAfterTax = r.BorrowRateBps(s, c) * (EconParams.TCorpDen - EconParams.CorporateTaxNum(s.Regime)) / EconParams.TCorpDen;
            long e = BusinessEconomy.Equity(s, c).Raw;
            long d = s.Debt[c].Raw;
            if (e < 0) e = 0;
            if (d < 0) d = 0;
            if (e + d == 0) return r.ReBps;
            return DivRound.NarrowToInt64(
                DivRound.Div((Int128)e * r.ReBps + (Int128)d * rbAfterTax, (Int128)(e + d), Rounding.Nearest), "AiBidPolicy.WaccBps");
        }

        /// <summary>
        /// 年金現価係数 Σ_{k=1..T} (1 + w/4)^{−k} の Q32.32 raw（w ＝ 0 なら T）。期の率は w/4（IpoPricing.DiscountFactorRaw と同じ取り方）。
        /// </summary>
        public static long AnnuityFactorRaw(long waccBps, int ticks)
        {
            Int128 num = 40_000, den = 40_000 + (waccBps < 0 ? 0 : waccBps);
            Int128 v = Fx.OneRaw, sum = 0;
            for (int k = 0; k < ticks; k++)
            {
                v = DivRound.Div(v * num, den, Rounding.Nearest);
                sum += v;
            }
            return DivRound.NarrowToInt64(sum, "AiBidPolicy.AnnuityFactorRaw");
        }

        /// <summary>
        /// 設備投資の採算（`AiEquipmentInvestment.CoverageNeed`）の単位粗利 `ARPU − c_base × 物価`（`31` §4.6・`BusinessEconomy.IndexedCBase`・規模の係数なし）。
        /// 私的価値は会社別の原価の <see cref="UnitGrossMarginForValuation"/>。
        /// 加入者が 0 のマーケットでは当該会社の**全国平均価格**を ARPU の代理に用いる（0 で潰さない）。
        /// </summary>
        public static Money UnitGrossMargin(WorldState s, int c, int market) => UnitArpu(s, c, market) - BusinessEconomy.IndexedCBase(s);

        /// <summary>
        /// 私的価値の単位粗利 `ARPU_i,m − MC_i,m`（`33` §2.7.3）。MC_i,m は会社 i の単位運用コスト ＝ `IndexedCBase × min(1, 規模の係数)`。
        /// 規模の係数（`BusinessEconomy.ScaleFactor48`）は加入者が n_ref を超えると 1 を割る。n_ref 未満（参入直後）の係数は 1 を超えるので 1 で頭打ちにし、
        /// 小さい社の見積もりを係数なしの値から下げず、加入者 0 → 1 人で値が跳ばないようにする。加入者 0 は係数 1。
        /// 設備投資の採算（<see cref="UnitGrossMargin"/>）は別の式のまま
        /// </summary>
        public static Money UnitGrossMarginForValuation(WorldState s, int c, int market)
            => UnitArpu(s, c, market) - UnitOperatingCost(s, c);

        /// <summary>会社 c の 1 加入者あたりの単位運用コスト（物価・規模の係数込み。係数は 1 で頭打ち・切り上げ）</summary>
        public static Money UnitOperatingCost(WorldState s, int c)
        {
            Money cBase = BusinessEconomy.IndexedCBase(s);
            long n = BusinessEconomy.SubscriberTotal(s, c);
            if (n <= 0) return cBase;
            Int128 one = Market.PriceMath.One48;
            Int128 f = BusinessEconomy.ScaleFactor48(n);
            if (f >= one) return cBase;
            return new Money(DivRound.NarrowToInt64(DivRound.Div((Int128)cBase.Raw * f, one, Rounding.Ceiling), "UnitOperatingCost"));
        }

        private static Money UnitArpu(WorldState s, int c, int market)
        {
            Int128 num = Int128.Zero;
            long den = 0;
            for (int g = 0; g < Dim.Segments; g++)
            {
                int i = WorldState.IdxCMS(c, market, g);
                long n = s.SubN[i];
                if (n <= 0) continue;
                num += (Int128)s.P[i].Raw * n;
                den += n;
            }
            Money arpu;
            if (den > 0)
            {
                arpu = new Money(DivRound.NarrowToInt64(
                    DivRound.Div(num, (Int128)den, Rounding.Floor), "UnitGrossMargin"));
            }
            else
            {
                // 加入者 0: 当該マーケットの掲示価格の単純平均（決定的・自社状態のみ）
                Money sum = Money.Zero;
                for (int g = 0; g < Dim.Segments; g++) sum += s.P[WorldState.IdxCMS(c, market, g)];
                arpu = Round.Floor(sum, 1, Dim.Segments);
                // 値をまだ掲げていない社（免許を取る前の参入社）は相場 p_ref で見積もる。免許の無い世代を建てられなくなり（FR-205・4C）、
                // 参入社は落札の前に客も値も持たない
                if (arpu.Raw <= 0) arpu = SubscriberChoice.ReferencePrice(s);
            }
            return arpu;
        }
    }
}
