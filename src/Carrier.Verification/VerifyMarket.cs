using System;
using Carrier.Core.Economy;
using Carrier.Core.Ledger;
using Carrier.Core.Market;
using Carrier.Core.Model;
using Carrier.Core.TickPipeline;

namespace Carrier.Verification
{
    public static class VerifyMarket
    {
        /// <summary>
        /// 会社側の現金とプール側（`A-11`）が対当しなければならない経路。
        /// **`F4`・`F5`・`S10` は `VerifyMarketPool`（`PL-5`／`PL-7`）の担当のため含めない。**
        /// `S11` は**国債分に外部脚（`A-07`）がある**ため `VerifyMarketPool` の対象から外れており、
        /// **株式分のプール脚は誰も見ていない** —— ここで見る。
        /// </summary>
        private static readonly FsCode[] PoolPaths = { FsCode.F3, FsCode.S5, FsCode.S11 };

        public static void Run(TickCtx x, VerifyResult r)
        {
            var s = x.S;
            var tp = TradingParams.Default;
            var cp = CapitalParams.Default;

            for (int i = 0; i < s.FsLedgerTick.Count; i++)
            {
                JournalEntry e = s.FsLedgerTick[i];
                if (e.Account == Account.P17_ShortSwingDisgorgement && e.Fs != FsCode.S7)
                {
                    r.Add("TR-1", $"P-17（(A) 没収額）の fs が {(e.Fs.HasValue ? e.Fs.Value.ToString() : "null")}"
                                + "（S7 でなければならない。42 §7.5・32 §7.3）");
                    break;
                }
                if (e.Account == Account.A11_AiInvestorPoolCash && e.Fs == FsCode.S7)
                {
                    r.Add("TR-1", "S7（制裁金・課徴金）に A-11 の脚がある —— 没収額がプールへ逆流している"
                                + "（S7 → P-15・P-17・P-23・A-02 に A-11 は無い）");
                    break;
                }
            }

            // ── TR-2: `F3`／`S5`／`S11` のプール脚の対当性 ────────────────────
            //    **会社側の現金増減 ＋ プール側（A-11）＋ 外部相手方の脚 ＝ 0。**
            //    脚の欠落・符号誤り・金額違いはここでしか落ちない。
            //    `S11` の外部脚は国債（A-07・A-08・P-09 ＝ 国庫）である。
            for (int pi = 0; pi < PoolPaths.Length; pi++)
            {
                FsCode fs = PoolPaths[pi];
                Money net = Money.Zero;
                bool any = false;
                for (int i = 0; i < s.FsLedgerTick.Count; i++)
                {
                    JournalEntry e = s.FsLedgerTick[i];
                    if (e.Fs != fs) continue;
                    if (Verify.IsUnattributedPoolRefill(e)) continue;    // 明示的例外 X-1
                    any = true;
                    if (AccountInfo.IsCashAccount(e.Account)) net += e.Amount;          // A-01・A-02・A-11
                    else if (e.Account == Account.A07_GovBond
                          || e.Account == Account.A08_AccruedBondInterest
                          || e.Account == Account.P09_InterestIncomeBond) net += e.Amount;   // 国庫
                }
                if (any && net.Raw != 0)
                    r.Add("TR-2", $"{fs}: 会社側現金 ＋ A-11 ＋ 外部脚 の合計が {net.Raw}（0 でなければならない）"
                                + " —— A-11 の脚の欠落・符号誤りは I-1〜I-5 を通過する");
            }

            // ── TR-3: 期間あたりの自己株式取得量上限（32 §9.4）─────────────────
            //    `#53 buyback_recent` は tick 印を持たない長さ 4 のリングであり、
            //    **次スロットを空け損ねると `t+4` で 4 ティック前の数量が窓に残り上限が緩む。**
            //    **壊れ方が `t` に依存するため単一ティック検査では落ちない。**
            if (s.ListedSince.HasValue && s.S[0] > 0)
            {
                long used = CapitalActions.BuybackRecentSum(s, in cp);
                // **`S_t` は<u>執行時点</u>の発行済株式数である**（32 §9.4 は「執行後」と書いていない。
                // §14.1 が「執行後に」と明記しているのと対照的である）。
                // **自社株買いは `S` を減らす**ため、執行後の `S` で測ると
                // **正当な執行そのものが上限を超えて見える** —— 常設検査が正当な操作で発火する形になる。
                // ∴ **窓内に消却された分を戻した `S`** に対して測る（＝ 執行時点の `S` の下界）。
                long cap = CapitalActions.BuybackCapShares(s.S[0] + used, in cp);
                if (used > cap)
                    r.Add("TR-3", $"直近 {cp.BuybackWindow} ティックの自己株式取得 {used} > 上限 {cap}"
                                + $"（0.02·S、S = {s.S[0]} ＋ 窓内消却 {used}）—— 32 §9.4");
            }
            for (int i = 0; i < s.BuybackRecent.Length; i++)
                if (s.BuybackRecent[i] < 0)
                { r.Add("TR-3", $"buyback_recent[{i}] = {s.BuybackRecent[i]} < 0"); break; }

            // ── TR-4: 発行承認枠（32 §9.3。検査点 V-C1／V-C2）───────────────
            if (s.AuthRemaining < 0)
                r.Add("TR-4", $"auth_remaining = {s.AuthRemaining} < 0");
            if (s.AuthPendingTick.HasValue && s.Tick.Value >= s.AuthExpiry.Value && s.AuthRemaining > 0)
                r.Add("TR-4", $"失効済み（t = {s.Tick.Value} ≥ expiry = {s.AuthExpiry.Value}）なのに残枠が {s.AuthRemaining}"
                            + " —— 未使用分は消滅し繰り越さない（FR-849①）");
            if (s.ListedSince.HasValue && s.S[0] > 0
                && s.AuthRemaining > CapitalAuthorization.MaxResolutionShares(s.S[0], in cp) * 2)
                r.Add("TR-4", $"auth_remaining = {s.AuthRemaining} が g_max·S の 2 倍を超えている"
                            + "（都度の発行承認の枠として過大。32 §9.3）");

            // ── TR-5: `trade_log` は直近 `W+1` ティック分・残数量は正（40-02 V-C9）───
            //    **突合済み（残数量 0）が残ると二重没収になる。**
            for (int i = 0; i < s.TradeLog.Count; i++)
            {
                TradeRecord tr = s.TradeLog[i];
                if (tr.Qty <= 0)
                { r.Add("TR-5", $"trade_log[{i}] の残数量が {tr.Qty} —— 確定済みは除去されなければならない（二重没収の防止）"); break; }
                if (tr.Tick.Value > s.Tick.Value || tr.Tick.Value < s.Tick.Value - tp.W)
                { r.Add("TR-5", $"trade_log[{i}].tick = {tr.Tick.Value} が窓 [t−W, t] = [{s.Tick.Value - tp.W}, {s.Tick.Value}] の外"); break; }
            }

            CheckBlackoutPhaseIndexing(s, r);
        }

        public delegate bool BlackoutReader(WorldState s, TickIndex t);

        /// <summary>本番の読み手。**毎ティックの割当を避けるため静的に保持する。**</summary>
        private static readonly BlackoutReader ProductionReader =
            static (w, t) => TradingBlackout.IsBlackout(w, t);

        public static void CheckBlackoutPhaseIndexing(WorldState s, VerifyResult r)
            => CheckBlackoutPhaseIndexing(s, r, ProductionReader);

        public static void CheckBlackoutPhaseIndexing(WorldState s, VerifyResult r, BlackoutReader reader)
        {
            // 長さの検査は `FR-847` が所有する。ここで重ねない（`VA-5`）。空振りして戻る。
            if (s.BlackoutSet is null || s.BlackoutSet.Length != TradingBlackout.Period) return;

            // 周期 1 本ぶん（＋ 負のティックを含む）を掃引する。
            // **1 点では相対実装と区別できない位相があるため、区間全体で見る。**
            for (int d = -TradingBlackout.Period; d < TradingBlackout.Period; d++)
            {
                var t = new TickIndex(s.Tick.Value + d);
                // ★ 規則そのものを書き下す（`TradingBlackout.PhaseOf` を呼ばない）
                int phase = ((t.Value % TradingBlackout.Period) + TradingBlackout.Period)
                            % TradingBlackout.Period;
                if (reader(s, t) != s.BlackoutSet[phase])
                {
                    r.Add("TR-6",
                        $"t={t.Value}: IsBlackout が blackout_set[位相 {phase}] と一致しない"
                        + $"（現在 t={s.Tick.Value}・差 {d}）—— 添字が位相（絶対ティック mod "
                        + $"{TradingBlackout.Period}）ではなく相対位置になっている。"
                        + "ブラックアウト中の資本政策取引が素通りする（32 §8.4・BL-4）");
                    break;                          // 1 ティックにつき 1 件で足りる
                }
            }
        }
    }
}
