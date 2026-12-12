using System;
using Carrier.Core.Economy;
using Carrier.Core.Market;
using Carrier.Core.Model;
using Carrier.Core.TickPipeline;

namespace Carrier.Verification
{
    public static class VerifyMarketPrice
    {
        public static void Run(TickCtx x, VerifyResult r)
        {
            var s = x.S;
            Fx lambda = PriceParams.Lambda;

            for (int c = 0; c < Dim.Companies; c++)
            {
                bool listed = s.CompaniesArr[c].Listed && s.CompaniesArr[c].Active;
                long shares = s.S[c];
                Money pHat = s.PHat[c];

                long a0 = IssuerAbsorption.AbsorbOf(s, c);
                if (shares > 0)
                {
                    Fx xArg = ImpactFunction.ExponentArg(lambda, a0, shares);
                    if (Fx.Abs(xArg) > PriceMath.ExpDomain)
                        r.Add("INV-M-DOM",
                            $"company={c} |λA/S| が定義域 8.0 を超えた（A={a0} S={shares}）");
                }

                if (!listed || shares <= 0) continue;

                // ── INV-M-POS: 上場社の `P̂` は正 ────────────────────────────
                if (pHat.Raw <= 0)
                {
                    r.Add("INV-M-POS", $"company={c} 上場社の P̂ = {pHat.Raw} ≤ 0");
                    continue;                       // 以降の検査は P̂ > 0 を前提にする
                }

                // ── INV-M-PHAT（`32` §3.3）: `P̂_t = V̂^pub_t · e^{m_t}`（公開情報はその期に全部入り、残りは種から作る恒久の乱数だけ）──
                // T16 を通った期だけ見る。上場の期は IPO の P̂_0 が置くので外す（m はその期 0）
                if (x.PriceFormedThisTick && !(c == 0 && s.ListedSince.HasValue && s.ListedSince.Value.Value == s.Tick.Value))
                {
                    PublicValuationInput vIn = PriceFormation.ReadPublicInputs(s, c, MacroRates.Compute(s));
                    Fx drift = PriceFormation.DriftM(s.MasterSeed, c, PriceFormation.DriftOrigin(s, c), s.Tick.Value);
                    Money want = PriceFormation.PHatOf(PriceFormation.VHatPub(in vIn), drift);
                    if (want != pHat)
                        r.Add("INV-M-PHAT",
                            $"company={c} P̂ = {pHat.Raw} が V̂^pub·e^m = {want.Raw} と違う（m={drift.Raw}）");
                }

                // ── INV-M-RT／INV-M-SPLIT ────────────────────────────────────
                // **本番の往復と同じ β 構成で評価する**（判定記録 70 起票 `VA-6`。下の詳説を見よ）。
                // `a0` は上の INV-M-DOM で採った `IssuerAbsorption.AbsorbOf(s, c)` を再利用する。
                long q = ImpactFunction.QTick(shares);
                if (q > 0 && ImpactFunction.InDomain(lambda, a0, shares)
                          && ImpactFunction.InDomain(lambda, a0 + q, shares))
                {
                    CheckRoundTripAndSplit(c, pHat, shares, a0, q, lambda,
                                           ImpactFunction.MarketBeta(isBuy: true),
                                           ImpactFunction.MarketBeta(isBuy: false), r);
                }

                // ── INV-M-PBR（`40-02` V-V1）: `PBR ≤ 3.60` ────────────────────
                // 自己資本・投下資本が非正の局面（創業期・債務超過）は評価が定義されないため空振りする。
                Money equity = BusinessEconomy.Equity(s, c);
                Money ic = Roic.InvestedCapital(s, c);
                if (equity.Raw > 0 && ic.Raw > 0)
                {
                    MacroRates m = MacroRates.Compute(s);
                    PublicValuationInput v = PriceFormation.ReadPublicInputs(s, c, m);
                    long gVal = PriceFormation.GValBps(v.GRawBps);

                    CheckGrowthClamp(c, s, gVal, r);

                    Fx kappa = PriceFormation.Kappa(v.RoicBps, v.ReBps, gVal);
                    // IC/E は `Fx` の整数部に収まる範囲でのみ評価する（極端な薄い自己資本は空振り）
                    if (ic.Raw / equity.Raw < 1_000_000L)
                    {
                        Fx icOverE = new Fx(DivRound.NarrowToInt64(
                            DivRound.Div((Int128)ic.Raw << Fx.FracBits, (Int128)equity.Raw, Rounding.Nearest),
                            "VerifyMarketPrice.icOverE"));
                        Fx pbr = PriceFormation.Pbr(kappa, icOverE);
                        // **`IC/E ≤ 4.00` はハード上限（`e_min = 0.25`）である**（`32` §13.3）。
                        // それを超える局面は資本構成側の不変条件（別担当）が捕まえるべきものであり、
                        // 本検査は宣言上界の範囲でのみ `PBR` を判定する（責務を越えて落とさない）。
                        if (icOverE <= Fx.FromInt(PriceParams.IcOverEMaxNum) && pbr > PriceParams.PbrMax)
                            r.Add("INV-M-PBR",
                                $"company={c} PBR = {pbr.Raw}/2^32 が宣言上界 3.60 を超えた" +
                                $"（κ={kappa.Raw} IC/E={icOverE.Raw}）");
                    }
                }
            }
        }

        public static void CheckGrowthClamp(int c, WorldState s, long gVal, VerifyResult r)
        {
            // G2: clamp の構成そのもの。**これは状態に依存しない<u>パラメータ規則</u>である**
            //     —— `CHK-08`（`VA-4`）と同じ分類であり、**「実行時に守っている」と引用してはならない。**
            //     `GValMaxBps` は `static` メソッド経由で導かれ定数畳み込みされないため実行時に評価されるが、
            //     判定の内容は静的である。常設側に残すのは**帯の行が消えたら落ちる**ためである。
            if (!(PriceFormation.GValMinBps < PriceFormation.GValMaxBps
                  && PriceFormation.GValMaxBps <= PriceFormation.GRawMaxBps))
                r.Add("INV-M-GVAL",
                    $"ĝ^val の帯が壊れている（min={PriceFormation.GValMinBps} max={PriceFormation.GValMaxBps}"
                    + $" raw_max={PriceFormation.GRawMaxBps}）—— PBR_max の前提 ĝ^val ≤ +3% を clamp が守れない");

            // G1: 生成式（clamp を通さない）。
            // π の項だけで確かめる。ReadPublicInputs は加入者の 8 ティックの年率成長（#131）も入れるが、序盤の伸び（年率 25% 前後）は
            // 仕様の clamp（stock-market.md §3.2）で帯に収めるのが正しく、生成式全体を帯の内に求めると正当な局面で鳴る（74 本の試験で鳴った）。
            // π は [0, 6%] に clamp される（economy.md:229）ので、この形は実行時には鳴らないパラメータ規則（G2 と同じ分類）で、π の clamp や係数を変えたときだけ捕まえる。
            // 加入者成長は INV-M-PBR の κ の gVal（ReadPublicInputs）に入り、届くことは SubscriberGrowthToGValTests が確かめる（PL 裁定 answer-rest の k1）
            long piBps = EconParams.FxToBps(s.Pi);
            long rawG = MulDivNearest(0, 6, 10) + MulDivNearest(piBps, 4, 10);
            if (rawG > PriceFormation.GRawMaxBps || rawG < PriceFormation.GValMinBps)
            {
                long clipped = rawG - gVal;
                r.Add("INV-M-GVAL",
                    $"company={c} ĝ の生成式 = {rawG}bps が生値の帯 "
                    + $"[{PriceFormation.GValMinBps}, {PriceFormation.GRawMaxBps}] の外（π={piBps}bps）"
                    + $" —— clamp が判定を代行しており ĝ^val={gVal}bps は入力に反応しない（切られた量 {clipped}bps）");
            }
        }

        /// <summary>`PriceFormation.GRawBps` が用いる `MacroRates.MulDiv`（`internal`）と同一の丸め。</summary>
        private static long MulDivNearest(long v, long num, long den)
            => DivRound.NarrowToInt64(
                DivRound.Div((Int128)v * num, (Int128)den, Rounding.Nearest), "VerifyMarketPrice.MulDiv");

        private static long RequiredCost(long grossPaid)
            => (long)DivRound.Div((Int128)grossPaid * PriceParams.HalfSpreadNum,
                                  (Int128)PriceParams.HalfSpreadDen, Rounding.Floor);

        private static long SplitTolerance(long grossPaid)
            => 2 + (grossPaid >> 40) + ((grossPaid & ((1L << 40) - 1)) != 0 ? 1 : 0);

        public static void CheckRoundTripAndSplit(int c, Money pHat, long shares, long a0, long q,
                                                  Fx lambda, Fx betaBuy, Fx betaSell, VerifyResult r)
        {
            // ── R3: スプレッド倍率が退化していない ───────────────────────────
            // **禁止側を名前で固定する**（knowhow 十番目）。`h = 0` はここで直接落ちる。
            if (!(betaBuy > Fx.One) || !(betaSell < Fx.One))
                r.Add("INV-M-RT",
                    $"company={c} スプレッド倍率が退化している（β_buy={betaBuy.Raw} β_sell={betaSell.Raw}"
                    + $"、1 = {Fx.One.Raw}）—— 往復コスト c_rt がスプレッドぶん失われている");

            // ── 本番と同じ 2 脚構成で往復を評価する ──────────────────────────
            Money buy = ImpactFunction.CashDelta(pHat, shares, a0, a0 + q, lambda, betaBuy);
            Money sell = ImpactFunction.CashDelta(pHat, shares, a0 + q, a0, lambda, betaSell);
            long net = buy.Raw + sell.Raw;
            long grossPaid = buy.Raw < 0 ? -buy.Raw : buy.Raw;

            // ── R1: 往復が現金を増やさない ──────────────────────────────────
            if (net > 0)
                r.Add("INV-M-RT",
                    $"company={c} 同一ティックの往復で現金が +{net} CU 増えた"
                    + $"（A={a0} q={q} S={shares} P̂={pHat.Raw} 支払 {grossPaid}）");

            // ── R2: 往復コストにスプレッドが実際に含まれている ────────────────
            long need = RequiredCost(grossPaid);
            if (net > -need)
                r.Add("INV-M-RT",
                    $"company={c} 往復コストが {-net} CU しかない（h ＝ {PriceParams.HalfSpreadNum}"
                    + $"/{PriceParams.HalfSpreadDen} から要求される下限は {need} CU、支払 {grossPaid}）"
                    + " —— スプレッドが往復代金に載っていない（c_rt が消えている）");

            // ── INV-M-SPLIT: 2 分割が一括より有利にならない ───────────────────
            // **買い側の β で 3 脚とも評価する**（本番で分割するのは同一方向の発注である）。
            long half = q / 2;
            if (half <= 0) return;
            long bulk = buy.Raw;
            long split = ImpactFunction.CashDelta(pHat, shares, a0, a0 + half, lambda, betaBuy).Raw
                       + ImpactFunction.CashDelta(pHat, shares, a0 + half, a0 + q, lambda, betaBuy).Raw;
            long tol = SplitTolerance(grossPaid);
            if (split - bulk > tol)
                r.Add("INV-M-SPLIT",
                    $"company={c} 分割で現金が {split - bulk} CU 改善した"
                    + $"（規模比例の許容 {tol} CU・支払 {grossPaid}）");
        }
    }
}
