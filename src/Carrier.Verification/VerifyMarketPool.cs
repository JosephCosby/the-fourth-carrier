using System;
using Carrier.Core.Ledger;
using Carrier.Core.Market;
using Carrier.Core.Model;
using Carrier.Core.TickPipeline;

namespace Carrier.Verification
{
    public static class VerifyMarketPool
    {

        public static long PoolDrawRatioBp(Money drawn, Money cap)
            => cap.Raw > 0
                ? (long)DivRound.Div((Int128)drawn.Raw * PoolParams.Bp, (Int128)cap.Raw, Rounding.Floor)
                : (drawn.Raw > 0 ? long.MaxValue : 0);

        public static void Run(TickCtx x, VerifyResult r)
        {
            var s = x.S;

            // ── PL-1: `ω_liq` の規則（仕訳から測る）─────────────────────────
            //    当ティックに A-11 から出た現金の総額 ≤ ⌊ω_liq · Pool_{t−1}⌋（32 §5.3）。
            //    **経路を列挙しない。** 補充は A-11 を増やす向きであり、符号で自然に除かれる。
            Money drawn = PoolEngine.NetPoolPurchase(s.FsLedgerTick);
            Money cap = PoolEngine.MaxNetPurchase(x.OpeningPool, PoolParams.Default);
            if (drawn.Raw > cap.Raw)
            {
                r.Add("PL-1", $"当ティックのプール純購入 {drawn.Raw} > ω_liq·Pool_(t−1) {cap.Raw}"
                            + $"（Pool_(t−1) = {x.OpeningPool.Raw}。32 §5.3。→ D-M4-2）");
            }

            // ── PL-3: 同じ規則を残高から測る（独立経路）───────────────────
            //    Pool_t ≥ Pool_(t−1) − ⌊ω_liq·Pool_(t−1)⌋ ＋（当ティックにプールへ入った額）。
            //    入った額を数えずに保守的に: Pool_t ≥ Pool_(t−1) − cap − (プールへの流入分)。
            Money inflow = Money.Zero;
            for (int i = 0; i < s.FsLedgerTick.Count; i++)
            {
                JournalEntry e = s.FsLedgerTick[i];
                if (e.Account == Account.A11_AiInvestorPoolCash && e.Amount.Raw > 0) inflow += e.Amount;
            }
            Money floorPool = x.OpeningPool - cap + inflow;
            if (s.Pool.Raw < floorPool.Raw)
            {
                r.Add("PL-3", $"Pool_t {s.Pool.Raw} < 下界 {floorPool.Raw}"
                            + $"（＝ Pool_(t−1) {x.OpeningPool.Raw} − 枠 {cap.Raw} ＋ 流入 {inflow.Raw}）");
            }

            {
                long cBps = PoolParams.Clamp(Carrier.Core.Economy.EconParams.FxToBps(s.C), -400, 400);
                long gdpiExpected = PoolEngine.GdpiNextPpm(x.OpeningGdpiPpm, cBps);

                if (x.GdpiStepCount == 1)
                {
                    // ── T13 を通ったティック ──────────────────────────────────
                    // PL-2a: `GDPI_t` の遷移そのもの（31 §3.6 の再帰）。
                    //    **`GDPI` を定数にする／進め忘れる実装はここでしか落ちない。**
                    if (s.GdpiPpm != gdpiExpected)
                        r.Add("PL-2a", $"GDPI_t {s.GdpiPpm} != 条文値 {gdpiExpected}"
                                     + $"（GDPI_(t−1) = {x.OpeningGdpiPpm}、c = {cBps} bp。"
                                     + "31 §3.6・g* = 2.00%/年）");

                    // PL-2: 補充額が条文どおりであること。**期待値は期首 GDPI から検査側で組み直す。**
                    if (x.PoolRefillPostedThisTick.Raw != 0)
                    {
                        Money expect = PoolEngine.RefillAmount(
                            PoolParams.Default, gdpiExpected, cBps,
                            PoolEngine.ScaleBase(x.OpeningIndustryAssets, PoolParams.Default));
                        if (x.PoolRefillPostedThisTick.Raw != expect.Raw)
                            r.Add("PL-2", $"補充 {x.PoolRefillPostedThisTick.Raw} != 条文値 {expect.Raw}"
                                        + $"（GDPI_t = {gdpiExpected}、c = {cBps} bp。31 §3.6）");
                    }
                }
                else if (x.GdpiStepCount > 1)
                {
                    r.Add("PL-2a", $"GDPI を当ティックに {x.GdpiStepCount} 回進めた"
                                 + "（成長率が二重に掛かる。T13 が唯一の書き手であるべき）");
                }
                else if (x.OpeningGdpiPpm != 0)
                {
                    // ── T13 を通っていない ctx（段を部分的に走らせる合成検査）────────
                    // **それでも主張できることがある**: `#102` の書き手は `T13` ただ 1 つであり、
                    // 他段が触っていれば期首値から動く。**空振りさせずに「動いていないこと」を測る。**
                    if (s.GdpiPpm != x.OpeningGdpiPpm)
                        r.Add("PL-2c", $"T13 を通らないのに GDPI が {x.OpeningGdpiPpm} → {s.GdpiPpm} と動いた"
                                     + "（#102 の書き手は T13 ただ 1 つであるべき）");
                    if (x.PoolRefillPostedThisTick.Raw != 0)
                        r.Add("PL-2a", "補充を積んだのに GDPI を進めていない"
                                     + "（31 §3.6 の成長項 g* が落ちている。D2-21）");
                }
            }

            // ── PL-9: `#103 pool_hist` の追記が 1 ティックにちょうど 1 回であること ─────
            //    0 回なら `Pool^K` が古いまま凍り、2 回以上なら同一ティックの値が窓を埋める。
            //    **どちらも `Pool^K` を静かに壊し、恒等式は 1 本も落ちない。**
            //    **∴ 回数そのものを測る。**（`T13` を通らない合成 ctx では 0 のまま空振りさせる）
            if (x.PoolHistAppendCount > 1)
                r.Add("PL-9", $"pool_hist への追記が当ティックに {x.PoolHistAppendCount} 回"
                            + "（32 §11.3 の K ティック平均は 1 ティック 1 標本を前提とする）");

            // ── PL-10: `Pool^K` の 2 つの読み口が一致すること（追記後の断面で測る）───────
            //    `PoolK`（追記前・`s.Pool` ＋ リング 3 本）と `PoolKFromRing`（追記後・リング 4 本）は
            //    **同じ 4 値を平均する**はずである。`T18` は追記後であるため、
            //    ここでは「リングの最新スロットが当ティックの `Pool_{t−1}` である」ことを直接確かめる。
            //    ズレると `Pool^K` が 1 ティック古い窓を見ることになり、**A-3 の防御が 1 ティックずれる。**
            if (x.PoolHistAppendCount == 1)
            {
                Money newest = s.PoolHist[PoolHistory.SlotForTick(s.Tick)];
                if (newest.Raw != x.OpeningPool.Raw)
                    r.Add("PL-10", $"pool_hist[tick mod {PoolHistory.K}] = {newest.Raw}"
                                 + $" != Pool_(t−1) {x.OpeningPool.Raw}（32 §11.3 の標本のずれ）");
            }

            // ── PL-4: 建玉上限 (ii) `hold_j ≤ θ_max · S_j`（32 §5.1）───────────
            //    **価格を要さないため常時検査できる。** 32 §4.2.1 は Φ の指数部の有界性を
            //    この層だけに依拠して証明しているため、破れると価格関数の定義域も同時に失われる。
            if (!PoolPositionLimits.CheckIssuerCapsAllIssuers(s, 0, out int badIssuer))
                r.Add("PL-4", $"issuer={badIssuer} hold {s.Hold[badIssuer]} > θ_max·S "
                            + $"{PoolPositionLimits.IssuerCapShares(s.S[badIssuer])}（32 §5.1(ii)）");

            // ── PL-4b: 建玉上限 (i) `株式保有総額 ≤ X · 総資産`（32 §5.1）─────
            //    **価格を要するため (ii) と分けてある。** 時価は §4.2 の
            //    `P_j = P̂_j · exp(λ·A_j/S_j)`（`A_j = hold_j`。32 §4.2.1 (1)）で評価する。
            //    **(i) を実行時に見ないと「受理判定を迂回した経路」が検出できない** ——
            //    受理判定は注文経路にしか無く、状態を直接動かす経路（M&A の取込・倒産処理）を素通りする。
            {
                var price = new Money[Dim.Companies];
                for (int j = 0; j < Dim.Companies; j++)
                    price[j] = s.S[j] > 0 ? IssuerAbsorption.MarketPriceOfOrPHat(s, j) : Money.Zero;
                Money held = PoolPositionLimits.HoldingsMarketValue(s, price, 0);
                Money ta = PoolPositionLimits.TotalAssets(s, 0);
                Money cap4b = PoolPositionLimits.PortfolioCap(ta);
                if (held.Raw > cap4b.Raw)
                    r.Add("PL-4b", $"株式保有総額 {held.Raw} > X·総資産 {cap4b.Raw}"
                                 + $"（総資産 {ta.Raw}。32 §5.1(i)）");
            }

            {
                Money company = Money.Zero, poolSide = Money.Zero;
                bool any = false;
                for (int i = 0; i < s.FsLedgerTick.Count; i++)
                {
                    JournalEntry e = s.FsLedgerTick[i];
                    if (e.Fs != FsCode.F5) continue;
                    if (!AccountInfo.IsCashAccount(e.Account)) continue;
                    any = true;
                    if (e.Company.IsValid) company += e.Amount; else poolSide += e.Amount;
                }
                // 補充の会社無効ぶんを除いてから相殺を見る（上のコメント参照）。
                Money poolSideExRefill = poolSide - x.PoolRefillPostedThisTick;
                // 補充（外生 faucet・X-1）はプール側だけを増やすため、会社側が動いたときのみ相殺を要求する。
                if (any && company.Raw != 0 && (company + poolSideExRefill).Raw != 0)
                    r.Add("PL-5", $"F5 の現金脚が相殺しない: 会社側 {company.Raw} ＋ プール側 {poolSideExRefill.Raw}"
                                + $"（補充 {x.PoolRefillPostedThisTick.Raw} 控除後）"
                                + $" != 0（31 §8.3 の中立性。FS-3 の穴 D-M4-4 を塞ぐ経路）");
            }

            // ── PL-6: 流通株式比率 `φ ≥ φ_min`（32 §14・FR-873。V-C5）──────────
            //    **§14.3 の定理 2 が主張する不変条件そのもの。違反は Blocker（32 §14.3）。**
            for (int c = 0; c < Dim.Companies; c++)
            {
                if (!s.CompaniesArr[c].Listed) continue;
                long phi = DelistingGuard.PhiBp(s, c);
                long phiMin = PoolParams.PhiMinBp;
                if (phi >= 0 && phi < phiMin)
                    r.Add("PL-6", $"company={c} φ = {phi} bp < φ_min {phiMin} bp"
                                + $"（S={s.S[c]} F_s={s.FriendlyShares[c]}。32 §14.1・FR-873）");
            }

            // ── PL-7: `S10` があるティックには `A-11` の増額脚が存在する（V-A1b）──
            //    **脚を落とすと I-1〜I-5 は 1 本も落ちない**（買収側の借方が釣り合ってしまうため）。
            //    ∴ **仕訳単位の存在検査**でしか捕まらない（40-02 §5.1 の明記どおり）。
            {
                bool anyS10 = false, poolLeg = false;
                for (int i = 0; i < s.FsLedgerTick.Count; i++)
                {
                    JournalEntry e = s.FsLedgerTick[i];
                    if (e.Fs != FsCode.S10) continue;
                    anyS10 = true;
                    if (e.Account == Account.A11_AiInvestorPoolCash && e.Amount.Raw > 0) poolLeg = true;
                }
                if (anyS10 && !poolLeg)
                    r.Add("PL-7", "S10（M&A 対価）の仕訳があるのに A-11 の増額脚が無い"
                                + "（40-02 §5.1 V-A1b・42 裁定 C-4）");
            }

            // ── PL-8: 金庫株を持たない（V-C3／V-C6。FR-869）────────────────
            //    `E-03` の残高が 0 でなくなったら仕様変更の合図（42 §7.4）。
            for (int c = 0; c < Dim.Companies; c++)
            {
                Money e03 = s.Accounts[WorldState.IdxCA(c, AccountInfo.Index(Account.E03_TreasuryStockPendingDisposal))];
                if (e03.Raw != 0)
                { r.Add("PL-8", $"company={c} E-03 残高 {e03.Raw} != 0（FR-869 は金庫株を禁じる）"); break; }
            }
            if (s.PendingDisposal < 0)
                r.Add("PL-8", $"pending_disposal = {s.PendingDisposal} < 0");
        }
    }
}
