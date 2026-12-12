using System;
using System.Collections.Generic;
using Carrier.Core.Economy;
using Carrier.Core.Ledger;
using Carrier.Core.Model;
using Carrier.Core.TickPipeline;

namespace Carrier.Verification
{
    public readonly record struct Violation(string Id, string Detail);

    public sealed class VerifyResult
    {
        public readonly List<Violation> Violations = new List<Violation>();
        public bool Ok => Violations.Count == 0;
        public void Add(string id, string detail) => Violations.Add(new Violation(id, detail));
        public override string ToString()
        {
            if (Ok) return "OK";
            var sb = new System.Text.StringBuilder();
            for (int i = 0; i < Violations.Count; i++)
                sb.Append(Violations[i].Id).Append(": ").Append(Violations[i].Detail).Append('\n');
            return sb.ToString();
        }
    }

    /// <summary>
    /// 恒等式 I-1〜I-6 ＋ 健全性 I-7a〜I-7h。正本は 41 §8。
    /// 許容誤差ゼロ。整数厳密一致（NFR-012）。全ティック・リリース同梱。
    /// </summary>
    public static class Verify
    {
        /// <summary>
        /// **本番の検証フック（不変とする単一の実体）。**
        ///
        /// `Install` が呼ぶたびに新しいラムダを作ると、**冪等性を参照同値で判定できない**
        /// （＝ 2 度目の `Install` が「別のフックによる上書き」に見えて落ちる）。
        /// ∴ 実体はここに 1 つだけ置き、`Install` はそれを据えるだけにする。
        ///
        /// テストが `T18` の配線を確かめるときは、**このフックを ctx に載せる**か
        /// `Tick.DefaultVerificationHook` を読む。**代入はしない**（判定記録 74）。
        /// </summary>
        public static readonly Action<TickCtx> Hook = ctx =>
        {
            VerifyResult r = Run(ctx);
            if (!r.Ok) throw new InvariantViolationException(r);
        };

        /// <summary>
        /// Carrier.Verification を Tick に差し込む（リリースでも有効。R-4）。
        /// **冪等**（同じフックの再設置は無害）。**下ろす口は無い**（判定記録 74）。
        /// </summary>
        public static void Install() => Tick.InstallDefaultVerificationHook(Hook);

        public static VerifyResult Run(TickCtx x)
        {
            var s = x.S;
            var r = new VerifyResult();

            // ── I-1: 資産 ＝ 負債 ＋ 純資産 ───────────────────────────────
            // 借方正の符号規約では、決算振替後の試算表合計が 0 であることと同値。
            for (int c = 0; c < Dim.Companies; c++)
            {
                Money trial = Money.Zero;
                for (int a = 0; a < Dim.Accounts; a++)
                    trial += s.Accounts[WorldState.IdxCA(c, a)];
                if (trial.Raw != 0)
                    r.Add("I-1", $"company={c} 試算表残高 {trial.Raw} != 0（資産 ≠ 負債＋純資産）");
            }

            // ── I-2: 期首現金 ＋ 純 CF ＝ 期末現金 ─────────────────────────
            // 「現金」＝ A-01 ＋ A-02 ＋ A-11（42 裁定 C-3／C-4）。
            // **A-11（プール）の CF は #31 cf_acc に枠が無いため ctx.PoolCf が持つ**（M2 で分離。D-10）。
            Money closing = Tick.CashTotal(s);
            Money netCf = Money.Zero;
            for (int i = 0; i < s.CfAcc.Length; i++) netCf += s.CfAcc[i];
            for (int i = 0; i < x.PoolCf.Length; i++) netCf += x.PoolCf[i];
            if ((x.OpeningCashTotal + netCf).Raw != closing.Raw)
                r.Add("I-2", $"期首 {x.OpeningCashTotal.Raw} ＋ 純CF {netCf.Raw} != 期末 {closing.Raw}");

            Money deltaCash = closing - x.OpeningCashTotal;

            Money retNow = Money.Zero;
            for (int c = 0; c < Dim.Companies; c++) retNow += s.Retained[c];
            Money deltaRetained = retNow - x.OpeningRetainedTotal;
            Money i4Rhs = deltaRetained + x.DividendsThisTick + x.EquityWriteOffThisTick;
            if (x.NetIncomeThisTick.Raw != i4Rhs.Raw)
                r.Add("I-4", $"NI {x.NetIncomeThisTick.Raw} != Δ利益剰余金 {deltaRetained.Raw} ＋ 配当 {x.DividendsThisTick.Raw} ＋ M&A消滅 {x.EquityWriteOffThisTick.Raw}");

            // ── I-5: 全主体の現金増減の合計 ＝ faucet 合計 − sink 合計 ─────────
            // XFER は faucet でも sink でもないため集計から除外する（42 v1.2 裁定 C-3）。
            Money faucet = Money.Zero, sink = Money.Zero;
            for (int i = 0; i < s.FsLedgerTick.Count; i++)
            {
                JournalEntry e = s.FsLedgerTick[i];
                if (!AccountInfo.IsCashAccount(e.Account)) continue;
                if (e.Fs is null || e.Fs == FsCode.XFER) continue;
                if (IsFaucet(e.Fs.Value)) faucet += e.Amount; else sink += e.Amount;
            }
            if (deltaCash.Raw != (faucet + sink).Raw)
                r.Add("I-5", $"現金増減 {deltaCash.Raw} != faucet {faucet.Raw} ＋ sink {sink.Raw}");

            // ── I-6: すべての現金仕訳に FaucetSinkId が付与されている ────────
            for (int i = 0; i < s.FsLedgerTick.Count; i++)
            {
                JournalEntry e = s.FsLedgerTick[i];
                if (AccountInfo.IsCashAccount(e.Account) && e.Fs is null)
                    r.Add("I-6", $"現金仕訳 #{i}（{e.Account}）に FaucetSinkId が無い");
            }

            for (int c = 0; c < Dim.Companies; c++)
                if (s.Cash[c].Raw == long.MaxValue || s.Cash[c].Raw == long.MinValue)
                    r.Add("I-7a", $"company={c} cash が Int64 境界");

            // ── I-7b: プレイヤー支配法人が常に 1 ──────────────────────────
            int players = 0;
            for (int c = 0; c < Dim.Companies; c++)
                if (s.CompaniesArr[c].Kind == CompanyKind.Player) players++;
            if (players != 1) r.Add("I-7b", $"Player 会社が {players} 社（1 でなければならない）");

            // ── I-7c: 株式数・加入者数・設備基数が非負 ─────────────────────
            for (int i = 0; i < s.SubN.Length; i++)
                if (s.SubN[i] < 0) { r.Add("I-7c", $"n[{i}] < 0"); break; }
            for (int c = 0; c < Dim.Companies; c++)
            {
                if (s.S[c] < 0) { r.Add("I-7c", $"S[{c}] < 0"); break; }
                if (s.FriendlyShares[c] < 0) { r.Add("I-7c", $"F_s[{c}] < 0"); break; }
                if (s.Hold[c] < 0) { r.Add("I-7c", $"hold[{c}] < 0"); break; }
            }
            for (int i = 0; i < s.Equip.Length; i++)
                if (s.Equip[i].Raw < 0) { r.Add("I-7c", $"equip[{i}] < 0"); break; }

            // ── I-7d: EntityId 割当子が単調増加で再利用が無い ────────────────
            int maxId = 0;
            for (int c = 0; c < Dim.Companies; c++)
                if (s.CompaniesArr[c].Id.Value > maxId) maxId = s.CompaniesArr[c].Id.Value;
            for (int i = 0; i < s.Licenses.Count; i++)
                if (s.Licenses[i].Id.Value > maxId) maxId = s.Licenses[i].Id.Value;
            if (s.NextEntityId <= maxId)
                r.Add("I-7d", $"next_entity_id {s.NextEntityId} <= 発行済み最大 {maxId}（再利用の恐れ）");

            // ── I-7e: 個人資産・株主・労働組合のエンティティが型として存在しない ──
            // 静的検査（Carrier.Tests の C10）。実行時は該当なし。

            // ── I-7f: 生涯フラグの単調性（true → false に戻らない）──────────
            // KI-1314: スロット生誕ティックは例外（新会社）
            for (int c = 0; c < Dim.Companies; c++)
            {
                bool slotReborn = s.CompaniesArr[c].EntryTick.Value > 0
                    && s.CompaniesArr[c].EntryTick == s.Tick;
                if (!slotReborn && x.PrevEverPositiveOcf[c] && !s.EverPositiveOcf[c])
                    r.Add("I-7f", $"ever_positive_ocf[{c}] が true → false");
                if (!slotReborn && x.PrevEverPositiveEbit[c] && !s.EverPositiveEbit[c])
                    r.Add("I-7f", $"ever_positive_ebit[{c}] が true → false");
                if (x.PrevEverHeldLicense[c] && !s.CompaniesArr[c].EverHeldLicense)
                    r.Add("I-7f", $"ever_held_license[{c}] が true → false");
            }

            // ── I-7g: delegation_log の健全性 ───────────────────────────────
            for (int i = 0; i < s.DelegationLog.Length; i++)
            {
                DelegationExec d = s.DelegationLog[i];
                if (d.CommandId == 0) continue;   // 未書込
                if (d.Tick.Value > s.Tick.Value || d.Tick.Value < s.Tick.Value - 7)
                    r.Add("I-7g", $"delegation_log[{i}].tick {d.Tick.Value} が [t−7, t] の外");
                if (d.Item < 0 || d.Item > 5)
                    r.Add("I-7g", $"delegation_log[{i}].item {d.Item} が 0..5 の外");
                if (!IsDelegatableCommand(d.CommandId))
                    r.Add("I-7g", $"delegation_log[{i}].command_id {d.CommandId} が許可 6 コマンドの外");
            }

            // ── I-7h: deferred_events の健全性（要素数 ≤ 30・(market, family) 一意）──
            if (s.DeferredEvents.Count > Dim.DeferredEventsMax)
                r.Add("I-7h", $"deferred_events {s.DeferredEvents.Count} > {Dim.DeferredEventsMax}");
            for (int i = 0; i < s.DeferredEvents.Count; i++)
            for (int j = i + 1; j < s.DeferredEvents.Count; j++)
                if (s.DeferredEvents[i].Target == s.DeferredEvents[j].Target &&
                    s.DeferredEvents[i].Kind == s.DeferredEvents[j].Kind)
                { r.Add("I-7h", $"deferred_events に (market, family) の重複"); i = s.DeferredEvents.Count; break; }

            // ── 兄弟不変条件（M1 で検査可能なもの）───────────────────────
            if (s.Pool.Raw < 0) r.Add("INV-E3", $"Pool_t = {s.Pool.Raw} < 0");
            if (s.EntrantsUsed > 2) r.Add("参入上限", $"entrants_used = {s.EntrantsUsed} > 2");

            // ── M2 で追加した検査（FR-702／FR-721／FR-722／NFR-013）──────────
            RunM2(x, r);

            // ── M3 オークションの検査（CHK-06 ＝ INV-BOND ほか）────────────────
            // **恒等式では 1 本も落ちない欠陥（二重ロック・二重解放）を捕まえる唯一の経路である。**
            VerifyAuction.Run(x, r);

            // ── M3 政治の検査（FR-847／FR-848 ＝ ブラックアウトの自由期間）──────
            // **ブラックアウト集合は 5 事象クラスの OR 合成であり、単一担当のテストでは守れない。**
            // 誰が寄与を足しても効くよう、**最終形の #74 blackout_set** に対して常設で見る。
            VerifyPolitics.Run(x, r);

            // ── M4 プール・建玉上限・M&A 決済・上場廃止の検査（PL-1〜PL-8）────
            // **本担当が守る性質はどれも恒等式では落ちない**（VerifyMarketPool 冒頭の対応表）。
            // 検査は「経路の列挙」ではなく**規則**を見るため、経路が増えても壊れない。
            VerifyMarketPool.Run(x, r);

            // ── M4 取引制限（(A)・(D-2)）・資本政策・IPO の検査（TR-1〜TR-6）─────
            // **(A) の没収の誤帰属・プール脚の欠落・窓の持ち越し・枠の繰り越しは
            //   いずれも恒等式では落ちない**（VerifyMarket 冒頭の対応表）。
            VerifyMarket.Run(x, r);

            // ── M3 規制の検査（REG-LIC／REG-LADDER／REG-S7／REG-USO）─────────────
            // **判定記録 70 の申し送り: 規制ドメインには常設検査が 1 本も無かった。**
            // ∴ 規制だけが他担当の長時間走行に相乗りできていなかった。
            // **いずれも恒等式では落ちない** —— 免許の保有関係・ラダーの生涯値・時刻印は
            // 現金を 1 CU も動かさず、`S7` の正の脚は `I-5` が sink に足すだけで通る。
            VerifyRegulation.Run(x, r);

            // ── M4 価格形成・マーケットインパクトの検査（INV-M-*）──────────────
            // **δ_max のハード上限・`Φ` の定義域・往復非収穫性・分割非有利性・PBR 上界。**
            // いずれも**恒等式では落ちない** —— 同一主体内の振替であり合計を動かさないため。
            // **本検査は前提を満たさない状態では空振りし、他担当の走行を落とさない。**
            VerifyMarketPrice.Run(x, r);

            return r;
        }

        /// <summary>
        /// M2 の追加検査。**恒等式が閉じていることを正しさの証拠に使わない**ための、
        /// 恒等式では検出できない誤りを狙った検査群である
        /// （帰属の誤り・会社別の不整合・写像表に無い脚）。
        /// </summary>
        public static void RunM2(TickCtx x, VerifyResult r)
        {
            var s = x.S;

            // ── I-2c／I-3c: **会社別**の期首現金 ＋ CF 三区分 ＝ 期末現金 ────────
            // I-2／I-3 は全社合計しか見ないため、社をまたぐ誤帰属を素通りする（FR-721 の受入基準は各表の相互整合）。
            for (int c = 0; c < Dim.Companies; c++)
            {
                Money cfSum = Money.Zero;
                for (int k = 0; k < Dim.CfSections; k++) cfSum += s.CfAcc[c * Dim.CfSections + k];
                Money closeC = s.Cash[c] + s.BidBondLocked[c];
                if ((x.OpeningCashByCompany[c] + cfSum).Raw != closeC.Raw)
                    r.Add("I-2c", $"company={c} 期首 {x.OpeningCashByCompany[c].Raw} ＋ CF {cfSum.Raw} != 期末 {closeC.Raw}");
            }

            // ── I-2p: プールの期首残高 ＋ プール CF ＝ 期末残高 ──────────────
            {
                Money poolCf = Money.Zero;
                for (int k = 0; k < Dim.CfSections; k++) poolCf += x.PoolCf[k];
                if ((x.OpeningPool + poolCf).Raw != s.Pool.Raw)
                    r.Add("I-2p", $"プール 期首 {x.OpeningPool.Raw} ＋ CF {poolCf.Raw} != 期末 {s.Pool.Raw}");
            }

            // ── I-4c: **会社別**の当期純利益 ＝ 利益剰余金の増減 ＋ 配当 ＋ M&A決済消滅 ──
            for (int c = 0; c < Dim.Companies; c++)
            {
                Money delta = s.Retained[c] - x.OpeningRetainedByCompany[c];
                Money i4cRhs = delta + x.DividendsByCompany[c] + x.EquityWriteOffByCompany[c];
                if (x.NetIncomeByCompany[c].Raw != i4cRhs.Raw)
                    r.Add("I-4c", $"company={c} NI {x.NetIncomeByCompany[c].Raw} != Δ利益剰余金 {delta.Raw} ＋ 配当 {x.DividendsByCompany[c].Raw} ＋ M&A消滅 {x.EquityWriteOffByCompany[c].Raw}");
            }

            // ── FS-1: 全仕訳の (経路, 科目) が 42 §7.6 の写像表にある（FR-703 の 1 対 1 対応）─
            for (int i = 0; i < s.FsLedgerTick.Count; i++)
            {
                JournalEntry e = s.FsLedgerTick[i];
                if (e.Fs is null) continue;                       // 非現金仕訳は写像表の対象外
                if (IsUnattributedPoolRefill(e)) continue;        // 下記の明示的例外
                if (!CashPaths.IsLegAllowed(e.Fs.Value, e.Account))
                    r.Add("FS-1", $"仕訳 #{i}: 写像表に無い脚 {e.Fs.Value} → {e.Account}");
            }

            // ── FS-2: A-11（プール現金）の脚は会社 ID を持たない ────────────────
            for (int i = 0; i < s.FsLedgerTick.Count; i++)
            {
                JournalEntry e = s.FsLedgerTick[i];
                if (e.Account == Account.A11_AiInvestorPoolCash && e.Company.IsValid)
                    r.Add("FS-2", $"仕訳 #{i}: A-11 に会社 ID {e.Company.Value} が付いている");
            }

            // ── FS-3: **中立性の分類**（31 §8.3）。
            //    **外部脚（国庫・銀行・供給者・加入者・社外株主）を 1 本も持たない経路は、
            //      モデル内の主体間の移転であり現金合計にちょうど中立でなければならない。**
            //    **これは I-5 では検出できない**（I-5 は合計しか見ず、誰の現金が動いたかを区別しない）。
            //    **F4-b に A-11 の脚を与える誤りはここで落ちる**（cash-paths §5 判断事項 (5)）。
            for (int p = 0; p < CashPaths.All.Length; p++)
            {
                FsCode fs = CashPaths.All[p];
                if (fs == FsCode.XFER) continue;
                bool anyExternal = false;
                Money net = Money.Zero;
                bool any = false;
                for (int i = 0; i < s.FsLedgerTick.Count; i++)
                {
                    JournalEntry e = s.FsLedgerTick[i];
                    if (e.Fs != fs) continue;
                    if (IsUnattributedPoolRefill(e)) { any = false; break; }   // 例外 X-1 は判定しない
                    any = true;
                    if (AccountInfo.IsCashAccount(e.Account)) net += e.Amount;
                    else if (CashPaths.IsExternalCounterpartyLeg(fs, e.Account)) anyExternal = true;
                }
                if (!any || anyExternal) continue;
                if (net.Raw != 0)
                    r.Add("FS-3", $"{fs} は外部脚を持たない（＝ 主体間の移転）が現金合計を {net.Raw} 動かしている");
            }

            // ── FS-4: XFER は同一会社内の A-01 ↔ A-02 振替であり総和 0 ────────
            {
                Money net = Money.Zero;
                for (int i = 0; i < s.FsLedgerTick.Count; i++)
                {
                    JournalEntry e = s.FsLedgerTick[i];
                    if (e.Fs != FsCode.XFER) continue;
                    if (!AccountInfo.IsCashAccount(e.Account)) continue;
                    net += e.Amount;
                }
                if (net.Raw != 0) r.Add("FS-4", $"XFER の現金脚の総和が {net.Raw}（0 でなければならない）");
            }

            // ── FS-5: 会社別の試算表と #32 retained／#33 equity_paid の整合 ────────
            //    retained は E-02、equity_paid は E-01 から一意に導かれる（二重管理の検出）。
            for (int c = 0; c < Dim.Companies; c++)
            {
                Money e02 = -s.Accounts[WorldState.IdxCA(c, AccountInfo.Index(Account.E02_RetainedEarnings))];
                if (s.Retained[c].Raw != e02.Raw)
                    r.Add("FS-5", $"company={c} retained {s.Retained[c].Raw} != −E-02 {e02.Raw}");
                Money e01 = -s.Accounts[WorldState.IdxCA(c, AccountInfo.Index(Account.E01_PaidInCapital))];
                if (s.EquityPaid[c].Raw != e01.Raw)
                    r.Add("FS-5", $"company={c} equity_paid {s.EquityPaid[c].Raw} != −E-01 {e01.Raw}");
            }

            // ── FS-6: 減価償却累計額が取得原価を超えない（A-04 は A-03 の控除科目）──
            for (int c = 0; c < Dim.Companies; c++)
            {
                Money cost = s.Accounts[WorldState.IdxCA(c, AccountInfo.Index(Account.A03_EquipmentCost))];
                Money accum = -s.Accounts[WorldState.IdxCA(c, AccountInfo.Index(Account.A04_EquipmentAccumDep))];
                if (accum > cost)
                    r.Add("FS-6", $"company={c} 減価償却累計 {accum.Raw} > 取得原価 {cost.Raw}");
                Money gw = s.Accounts[WorldState.IdxCA(c, AccountInfo.Index(Account.A12_Goodwill))];
                Money gwAccum = -s.Accounts[WorldState.IdxCA(c, AccountInfo.Index(Account.A13_GoodwillAccumAmort))];
                if (gwAccum > gw)
                    r.Add("FS-6", $"company={c} のれん償却累計 {gwAccum.Raw} > のれん {gw.Raw}（balance-sheet.md §8.7）");
            }

            // V2 の残りの不変条件（FR-710・FR-836・FR-716・FR-724・FR-305・ROIC 帯・FR-111）は先送り DEFER(D-42)
            // ── FR-709: 序列 r_f < r_e と r_f < r_b（r_e と r_b の大小は格付で決まる・判断 20261121-ae5180e8 の E2。コメント上の名は FS-7）
            CheckRateOrdering(s, r);
        }

        public static void CheckRateOrdering(WorldState s, VerifyResult r)
            => CheckRateOrdering(s, r, EconParams.Erp0Bps, EconParams.PhiENum, EconParams.PhiEDen);

        public static void CheckRateOrdering(WorldState s, VerifyResult r, long erp0Bps, long phiENum, long phiEDen)
        {
            MacroRates rates = MacroRates.Compute(s);
            long cBps = EconParams.Clamp(EconParams.FxToBps(s.C), -EconParams.CClampBps, EconParams.CClampBps);
            long erpRaw = erp0Bps - MulDivNearest(cBps, phiENum, phiEDen);

            // O1: ERP の生成式が正（序列 r_f < r_e を clamp に作らせない）
            if (erpRaw <= 0)
                r.Add("FR-709",
                    $"ERP の生成式が {erpRaw}bps（非正）—— 序列 r_f < r_e を clamp が作っている"
                    + $"（ERP0={erp0Bps} φ_e={phiENum}/{phiEDen} c={cBps}bps）");
            if (!(rates.RfBps < rates.ReBps))
                r.Add("FR-709", $"r_f {rates.RfBps} >= r_e {rates.ReBps}");

            // O2: r_f < r_b（s の下限 1.00 が担う。格付 D は遅延損害金の率）
            for (int c = 0; c < Dim.Companies; c++)
            {
                long rb = rates.BorrowRateBps(s, c);
                if (!(rates.RfBps < rb))
                    r.Add("FR-709", $"company={c} r_f {rates.RfBps} >= r_b {rb}");
            }
        }

        /// <summary>`MacroRates.MulDiv`（`internal`）と同一の丸め。→ `VR-5`。</summary>
        private static long MulDivNearest(long v, long num, long den)
            => DivRound.NarrowToInt64(
                DivRound.Div((Int128)v * num, (Int128)den, Rounding.Nearest), "Verify.MulDiv");

        public static bool IsUnattributedPoolRefill(JournalEntry e)
            => e.Fs == FsCode.F5
            && !e.Company.IsValid
            && (e.Account == Account.A11_AiInvestorPoolCash || e.Account == Account.E01_PaidInCapital);

        private static bool IsFaucet(FsCode fs) => (int)fs >= 1 && (int)fs <= 7;

        /// <summary>委任可能 6 コマンド（C-01・C-03・C-04・C-05・C-06・C-12）。41 §7.6。</summary>
        private static bool IsDelegatableCommand(int id)
            => id == 1 || id == 3 || id == 4 || id == 5 || id == 6 || id == 12;
    }

    /// <summary>
    /// 恒等式違反は Blocker（20 §6.4）。
    /// リリース: 緊急セーブ（emergency/）＋ 安全停止。開発・CI: テスト失敗として即停止。
    /// </summary>
    public sealed class InvariantViolationException : Exception
    {
        public VerifyResult Result { get; }
        public InvariantViolationException(VerifyResult r)
            : base("内部整合性エラー（恒等式違反）:\n" + r) { Result = r; }
    }
}
