using System;
using System.Collections.Generic;
using Carrier.Core.Campaign;
using Carrier.Core.Commands;
using Carrier.Core.Ledger;
using Carrier.Core.Log;
using Carrier.Core.Model;
using Carrier.Core.Rng;

namespace Carrier.Core.TickPipeline
{
    /// <summary>定数。値を式中に散らさず 1 箇所に置く（40-01 §4.2）。</summary>
    public static class GameConstants
    {
        public const int LCapex = 2;        // 31 §13.3.1: 支払 50/30/20%
        public const int LDep = Economy.EconParams.LDepTicks;
        public const int TGw = 40;
        public const int HFc = 20;          // DCF の期数（32）
        public const int TEpochMerger = 20; // 独禁審査の鍵エポック

        public const long AdBudgetMaxBps = 10_000;

        public const long GenMixMaxBps = 10_000;
    }

    /// <summary>ティックの実行文脈。呼び出し側から観測できる副作用を持たない（40-01 §1.1）。</summary>
    public sealed class TickCtx
    {
        public WorldState S = null!;
        public LedgerBuffer Buf = null!;
        public EventBuffer Ev = null!;
        public IReadOnlyList<ICommand> Commands = Array.Empty<ICommand>();
        public List<Rejection> Rejected = new List<Rejection>();

        public Action<TickCtx>? VerificationHook;

        /// <summary>
        /// **委任執行器の計画**（`G-1`／`G-2`。判定記録 98）。`Run` の入口で、クローン前の `s`
        /// （＝前ティック確定状態）から <see cref="Delegation.Delegation.Plan"/> を 1 度だけ計算して
        /// ここへ置く。呼び手（ゲーム本体）は**同じ関数を同じ入力で独立に呼び**、
        /// `cmds` の末尾へ計画どおりのコマンドを積む——`T17`（本ファイル下方）は、この計画と
        /// 実際の `Commands` の末尾を突き合わせて `#91 delegation_log` を書く。
        /// `Tick.Run` を素で叩く呼び手（ハーネス・単体テスト）が執行器を経由しなかった場合、
        /// 突き合わせが不一致になり「今ティックは何も実行されなかった」の空番兵が正しく書かれる
        /// （`Delegation.Delegation` のクラス doc）。
        /// </summary>
        public IReadOnlyList<Delegation.DelegationAction> DelegationPlan = Array.Empty<Delegation.DelegationAction>();

        // T15 の集計に用いる期首値（T0 で採取）
        public Money OpeningCashTotal;
        public Money OpeningRetainedTotal;
        public Money DividendsThisTick;
        public Money NetIncomeThisTick;
        /// <summary>M&amp;A 決済（`Market.MergerSettlement.PostAbsorption`）が被取得社の利益剰余金を
        /// 非現金・非 P&amp;L で消滅させた額（配当と同型の I-4 加算項。判定記録 93 §4）。</summary>
        public Money EquityWriteOffThisTick;

        // 生涯フラグの単調性検査（I-7f）の前ティック値
        public bool[] PrevEverPositiveOcf = new bool[Dim.Companies];
        public bool[] PrevEverPositiveEbit = new bool[Dim.Companies];
        public bool[] PrevEverHeldLicense = new bool[Dim.Companies];

        // 作業領域（ティック処理でヒープ確保を行わない。34 §8.4）
        public readonly Money[] Scratch3 = new Money[3];
        public readonly Money[] ScratchGens = new Money[Dim.Gens];

        // ── M2 で追加 ────────────────────────────────────────────────
        /// <summary>会社別の期首現金（A-01 ＋ A-02）。**会社別 I-2／I-3** の基準。</summary>
        public readonly Money[] OpeningCashByCompany = new Money[Dim.Companies];
        /// <summary>会社別の期首利益剰余金。**会社別 I-4** の基準。</summary>
        public readonly Money[] OpeningRetainedByCompany = new Money[Dim.Companies];
        /// <summary>会社別の当ティック配当額（I-4 の右辺）。</summary>
        public readonly Money[] DividendsByCompany = new Money[Dim.Companies];
        /// <summary>会社別の M&amp;A 決済による利益剰余金消滅額（I-4c の右辺。配当と同型）。</summary>
        public readonly Money[] EquityWriteOffByCompany = new Money[Dim.Companies];
        /// <summary>会社別の当期純利益（I-4 の左辺）。T15 が書く。</summary>
        public readonly Money[] NetIncomeByCompany = new Money[Dim.Companies];
        /// <summary>会社別の営業利益 P-08（＝ EBIT。#94 `cum_ebit` の入力）。T15 が書く。</summary>
        public readonly Money[] OperatingIncomeByCompany = new Money[Dim.Companies];
        /// <summary>期首のプール残高（#48）。プールは会社ではないため cf_acc の枠を持たない。</summary>
        public Money OpeningPool;
        /// <summary>
        /// **AI 投資家プールの CF 三区分。**#31 `cf_acc` は `Money[7,3]` であり会社 7 社ぶんしか無く、
        /// プールの現金移動を収める枠が無い（41 §8.2 は I-2 の写像に pool を含めるにもかかわらず）。
        /// ∴ 当ティック限りの併走枠として ctx に置く（→ 欠陥 D-10）。
        /// </summary>
        public readonly Money[] PoolCf = new Money[Dim.CfSections];
        /// <summary>当ティックの会社別売上高（USO 拠出・広告費の基数）。T4 が書く。</summary>
        public readonly Money[] RevenueThisTick = new Money[Dim.Companies];
        /// <summary>当ティックに C-30 が足した売上（T4 が RevenueThisTick を書き直した後に足す）。</summary>
        public readonly Money[] MisconductRevenue = new Money[Dim.Companies];

        /// <summary>
        /// **当ティックに業界全体が支払った capex（`S1`）の合計。**〔`DC-17`〕
        /// `T2` が積み、`T17` が `#107 industry_capex_hist` へ書く。
        /// **状態ではなく当ティック内の集計である**（`RevenueThisTick` と同じ性格）。
        /// **投資 CF ではない** —— 投資 CF は免許取得・設備売却を含み「産業が設備に投じた額」ではない。
        /// </summary>
        public Money IndustryCapexThisTick;
        /// <summary>当ティックの会社別 P/L（借方正・pl_acc と同じ並び）。段の途中で参照する作業領域。</summary>
        public readonly Money[] PlScratch = new Money[Dim.Companies * Dim.PlItems];

        // ── M3（政治・世論・選挙）で追加 ──────────────────────────────────
        /// <summary>
        /// **T6 冒頭で採取する世論 4 変数の期首値**（33 §3.3 PL-3 の唯一の入力）。
        /// 同段の暫定コードによる摂動を受けない値から `O ← O + α(O* − O)` を評価するために置く。
        /// </summary>
        public readonly Fx[] OpeningOpinion = new Fx[Dim.Opinion];
        /// <summary>T6 冒頭で採取する SCANDAL の期首値（減衰は ×0.85。33 §3.3）。</summary>
        public Fx OpeningScandal;
        /// <summary>T6 冒頭で採取するレジーム移行進捗の期首値（PL-9 は 0 → 4 の単調増加）。</summary>
        public int OpeningRegimeProgress;

        private Market.PoolEngine.PoolBudget? _poolBudget;

        /// <summary>当ティックの `ω_liq` 枠を返す（初回アクセスで `Pool_{t−1}` から生成）。</summary>
        public Market.PoolEngine.PoolBudget PoolBudget(Market.PoolParams p)
            => _poolBudget ??= Market.PoolEngine.PoolBudget.ForTick(OpeningPool, p);

        /// <summary>枠が生成済みか（未使用ティックで検査を空振りさせるための問い合わせ）。</summary>
        public bool HasPoolBudget => _poolBudget != null;

        /// <summary>生成済みの枠（未生成なら null）。検査側が枠を<u>作らずに</u>覗くための口。</summary>
        public Market.PoolEngine.PoolBudget? PoolBudgetOrNull => _poolBudget;

        /// <summary>
        /// 当ティックに <see cref="Market.PoolEngine.PostRefill"/> 経由で積んだ補充額。
        /// **`VerifyMarketPool` の `PL-2` が条文値と突き合わせる測点。**
        /// 0 のときは「本 API を通っていない」ことを意味し、検査は空振りする
        /// （T13 の M1 暫定補充が残っている間、他担当の走行を落とさないため）。
        /// </summary>
        public Money PoolRefillPostedThisTick;

        public long OpeningGdpiPpm;

        /// <summary>
        /// 当ティックに `#102 gdpi` を進めた回数（`PL-2a` の測点）。**ちょうど 1 回**でなければならない。
        /// **`T13` が `#102` の唯一の書き手である。** 0 回なら `GDPI` が凍り（＝ 定数化と同じ帰結）、
        /// 2 回以上なら成長率が二重に掛かる。**どちらも補充額を静かに変え、恒等式では落ちない。**
        /// **段を部分的にしか走らせない合成 ctx では 0 のまま**であり、その場合は
        /// 検査側が「`GDPI` が期首から動いていないこと」（＝ 余計な書き手がいないこと）を測る。
        /// </summary>
        public int GdpiStepCount;

        /// <summary>
        /// 当ティックに <see cref="Market.PoolHistory.Append"/> を呼んだ回数（`PL-9` の測点）。
        /// **`#103 pool_hist` への追記は 1 ティックにつきちょうど 1 回**でなければならない ——
        /// 0 回なら `Pool^K` が古いまま凍り、2 回以上なら同一ティックの値で窓が埋まる。
        /// **どちらも `Pool^K` を静かに壊し、恒等式では 1 本も落ちない。**
        /// </summary>
        public int PoolHistAppendCount;

        /// <summary>当ティックに IPO が上場したか（`T18` の検査と事後測定の測点）。</summary>
        public bool IpoListedThisTick;

        public Market.IpoDecision? LastIpoDecision;

        /// <summary>上場の期に T0 が期首の公表情報で決めた公開価格と実行条件（T13 が使う。FR-890 ③）。</summary>
        public Market.IpoWiring.IpoQuote? IpoAtOpen;

        // ── M4（価格形成・マーケットインパクト）で追加 ────────────────────────

        /// <summary>T16 が P̂ を置いたか。INV-M-PHAT はこの期だけ見る（T16 を通さず P̂ を手で置く試験の世界で鳴らさない）。</summary>
        public bool PriceFormedThisTick;

        public readonly long[] OpeningSubN = new long[Dim.Markets * Dim.Segments];

        public Money OpeningIndustryAssets;

        public readonly long[] TradeVolumeThisTick = new long[Dim.Companies];
    }

    public sealed record TickResult(
        WorldState Next,
        IReadOnlyList<GameEvent> Events,
        IReadOnlyList<Rejection> Rejected);

    public static class Tick
    {
        /// <summary>
        /// 段の順序表。Tick.Run とハーネスの段別計測はこの同一の配列を反復する
        /// （順序の二重定義を作らないため）。
        /// </summary>
        public static readonly (string Id, Action<TickCtx> Fn)[] Pipeline = new (string, Action<TickCtx>)[]
        {
            ("T0",  T0_ValidateCommands),
            ("T1",  T1_ApplyCommands),
            ("T2",  T2_CapexPayment),
            ("T3",  T3_Macro),
            ("T4",  T4_SubscriberMarket),
            ("T5",  T5_EquipmentGenerations),
            ("T6",  T6_Politics),
            ("T7",  T7_Labor),
            ("T8",  T8_LicensingAuction),
            ("T9",  T9_OpexNonCash),
            ("T10", T10_Funding),
            ("T11", T11_CorporateTax),
            ("T12", T12_AiBankruptcy),
            ("T13", T13_StockAutoExec),
            ("T14", T14_Blackout),
            ("T15", T15_CloseStatements),
            ("T16", T16_PriceFormation),
            ("T17", T17_HistoryRing),
            ("T18", T18_Verify),
        };

        /// <summary>
        /// ティックの唯一の入口。純関数（s は変更しない）。
        /// 検証フックは**合成ルートが据えた既定**を用いる（`InstallDefaultVerificationHook`）。
        /// </summary>
        public static TickResult Run(WorldState s, IReadOnlyList<ICommand> commands)
            => Run(s, commands, _defaultVerificationHook);

        /// <summary>
        /// 検証フックを**明示して**1 ティック回す。
        /// テストが「検証を止める／捕捉する」ときはこの口を使う ——
        /// **グローバルを書き換えないため、他のテストに影響しない**（判定記録 74）。
        /// </summary>
        public static TickResult Run(WorldState s, IReadOnlyList<ICommand> commands,
                                     Action<TickCtx>? verificationHook)
        {
            var ctx = new TickCtx
            {
                S = s.Clone(),
                Buf = new LedgerBuffer(),
                Ev = new EventBuffer(),
                Commands = commands,
                VerificationHook = verificationHook,
                DelegationPlan = Delegation.Delegation.Plan(s),
            };
            RunOn(ctx);
            return new TickResult(ctx.S, ctx.Ev.Items, ctx.Rejected);
        }

        /// <summary>与えられた ctx 上で全段を順に実行する（ハーネスの段別計測と共用）。</summary>
        public static void RunOn(TickCtx ctx)
        {
            for (int i = 0; i < Pipeline.Length; i++) Pipeline[i].Fn(ctx);
        }

        // ── T0: コマンドの受理判定（純関数。状態を変更しない）─────────────────
        public static void T0_ValidateCommands(TickCtx x)
        {
            var s = x.S;
            // 期首値の採取（I-2・I-4・I-7f の基準）
            x.OpeningCashTotal = CashTotal(s);
            Money ret = Money.Zero;
            for (int c = 0; c < Dim.Companies; c++) ret += s.Retained[c];
            x.OpeningRetainedTotal = ret;
            x.DividendsThisTick = Money.Zero;
            x.NetIncomeThisTick = Money.Zero;
            x.EquityWriteOffThisTick = Money.Zero;
            x.OpeningPool = s.Pool;
            x.OpeningGdpiPpm = s.GdpiPpm;
            x.GdpiStepCount = 0;
            x.PoolHistAppendCount = 0;
            x.IpoListedThisTick = false;
            x.LastIpoDecision = null;
            for (int i = 0; i < Dim.CfSections; i++) x.PoolCf[i] = Money.Zero;
            for (int c = 0; c < Dim.Companies; c++)
            {
                x.PrevEverPositiveOcf[c] = s.EverPositiveOcf[c];
                x.PrevEverPositiveEbit[c] = s.EverPositiveEbit[c];
                x.PrevEverHeldLicense[c] = s.CompaniesArr[c].EverHeldLicense;
                // M2: 会社別 I-2／I-3／I-4 の期首値
                x.OpeningCashByCompany[c] = s.Cash[c] + s.BidBondLocked[c];
                x.OpeningRetainedByCompany[c] = s.Retained[c];
                x.DividendsByCompany[c] = Money.Zero;
                x.EquityWriteOffByCompany[c] = Money.Zero;
                x.NetIncomeByCompany[c] = Money.Zero;
                x.OperatingIncomeByCompany[c] = Money.Zero;
                x.RevenueThisTick[c] = Money.Zero;
            }
            x.IndustryCapexThisTick = Money.Zero;   // #107 の当ティック集計（DC-17）

            for (int m = 0; m < Dim.Markets; m++)
                for (int g = 0; g < Dim.Segments; g++)
                    x.OpeningSubN[m * Dim.Segments + g] = s.SubN[WorldState.IdxCMS(0, m, g)];

            x.OpeningIndustryAssets = Market.PoolEngine.TotalIndustryAssets(s);
            x.IpoAtOpen = Market.IpoWiring.QuoteAtOpen(s, in Market.CapitalParams.Default, in Market.IpoParams.Default);

            for (int i = 0; i < x.Commands.Count; i++)
            {
                ICommand cmd = x.Commands[i];
                if (cmd is PlaceCapex pc)
                {
                    if (!Licensing.CanDeployGeneration(s, pc.Company, pc.Gen, pc.Market, pc.Amount))
                    {
                        bool halted = Licensing.HasActiveLicenseForGeneration(s, pc.Company, pc.Gen);
                        x.Rejected.Add(new Rejection(i, halted ? ReasonCode.CapexDeploymentHalted : ReasonCode.NoLicenseForGeneration,
                            halted ? "LIC-10/REG-16" : "AUC-16/FR-205"));
                        continue;
                    }
                    if (pc.Amount > CapexCap(s, pc.Company))
                    { x.Rejected.Add(new Rejection(i, ReasonCode.CapexCapExceeded, "40-01 §3.3")); continue; }
                }
                else if (cmd is SetAdBudget sab)
                {
                    int ac = sab.Company.Value - 1;
                    if (ac < 0 || ac >= Dim.Companies)
                    { x.Rejected.Add(new Rejection(i, ReasonCode.UnknownCompany, "C-04")); continue; }
                    if (sab.RevenueBps < 0 || sab.RevenueBps > GameConstants.AdBudgetMaxBps)
                    { x.Rejected.Add(new Rejection(i, ReasonCode.AdBudgetOutOfRange,
                          "contracts/commands-events C-04: 0 ≤ bps ≤ 10000（M6-33）")); continue; }
                }
                else if (cmd is SwitchGeneration sg)
                {
                    // ── Phase C① `C-07 SwitchGeneration`（判定記録 92）─────────────────
                    // **妥当性検証は 2 段だけ**（会社の存在・`TargetGenMix` の定義域）。
                    // **「対象世代が存在するか」の検証は本コマンドには当てはまらない** ——
                    // `TargetGenMix` は世代番号ではなく genmix の目標値（bp）であり、
                    // `QualityIndex.GenMix` の定義域 `[0,1]` に世代番号との対応が無い
                    // （判定記録 92 §1 論点 2 で確認済み）。
                    // **`X_eq = 10%` 大量売却禁止との整合**は `C-02 SellEquipment` 側の判定であり
                    // （`32` §8.4）、`SwitchGeneration` 自体は保有設備を動かさない
                    // （判定記録 92 §1 論点 1 で確認済み）∴ ここでは判定しない。
                    int gc = sg.Company.Value - 1;
                    if (gc < 0 || gc >= Dim.Companies)
                    { x.Rejected.Add(new Rejection(i, ReasonCode.UnknownCompany, "C-07")); continue; }
                    if (sg.TargetGenMix < 0 || sg.TargetGenMix > GameConstants.GenMixMaxBps)
                    { x.Rejected.Add(new Rejection(i, ReasonCode.GenMixOutOfRange,
                          "contracts/commands-events C-07: 0 ≤ bp ≤ 10000（判定記録 92）")); continue; }
                }
                else if (cmd is SubmitBid sb)
                {
                    // 規約 6［拘束的］: CanSubmitBid を必ず呼ぶ（40-01 §5.2）。述語の正本は 40-03 §3.5。
                    // **Validate は副作用を持たない**（規約 1）。書き込みは T1 の Apply に置く。
                    int ci = sb.Company.Value - 1;
                    if (ci < 0 || ci >= Dim.Companies)
                    { x.Rejected.Add(new Rejection(i, ReasonCode.UnknownCompany, "AUC-7")); continue; }
                    int li = Politics.AuctionBidding.FindLotIndex(s, sb.Lot);
                    if (li < 0)
                    { x.Rejected.Add(new Rejection(i, ReasonCode.BidLotNotFound, "lot not in active_lots")); continue; }
                    ReasonCode rc = Politics.AuctionBidding.CanSubmitBid(
                        s, Politics.AuctionParams.Default, ci, s.ActiveLots[li], sb.Bid);
                    if (rc != ReasonCode.None)
                    { x.Rejected.Add(new Rejection(i, rc, "40-03 §3.5 CanSubmitBid")); continue; }
                }
                else if (cmd is SetDelegation sd)
                {
                    int dc = sd.Company.Value - 1;
                    if (dc < 0 || dc >= Dim.Companies)
                    { x.Rejected.Add(new Rejection(i, ReasonCode.UnknownCompany, "C-24")); continue; }
                    if (sd.Index < 0 || sd.Index >= Dim.DelegationItems)
                    { x.Rejected.Add(new Rejection(i, ReasonCode.DelegationIndexOutOfRange,
                          "contracts/commands-events §1.1.6: 0 ≤ Index ≤ 5")); continue; }
                    if (!Market.CapitalActions.IsPlayer(s, dc))
                    { x.Rejected.Add(new Rejection(i, ReasonCode.DelegationNotPlayerCompany, "30 §8")); continue; }
                }
                else if (cmd is PayOrganizationCost poc)
                {
                    int oc = poc.Company.Value - 1;
                    if (oc < 0 || oc >= Dim.Companies)
                    { x.Rejected.Add(new Rejection(i, ReasonCode.UnknownCompany, "C-29")); continue; }
                    if (poc.Amount.Raw <= 0)
                    { x.Rejected.Add(new Rejection(i, ReasonCode.NonPositiveQuantity, "C-29: 額は正")); continue; }
                }
                else if (cmd is PostMisconductRevenue pmr)
                {
                    int mc = pmr.Company.Value - 1;
                    if (mc < 0 || mc >= Dim.Companies)
                    { x.Rejected.Add(new Rejection(i, ReasonCode.UnknownCompany, "C-30")); continue; }
                    if (pmr.Amount.Raw <= 0)
                    { x.Rejected.Add(new Rejection(i, ReasonCode.NonPositiveQuantity, "C-30: 額は正")); continue; }
                }
                else if (cmd is PostMisconductSaving pms)
                {
                    int sc = pms.Company.Value - 1;
                    if (sc < 0 || sc >= Dim.Companies)
                    { x.Rejected.Add(new Rejection(i, ReasonCode.UnknownCompany, "C-32")); continue; }
                    if (pms.Amount.Raw <= 0)
                    { x.Rejected.Add(new Rejection(i, ReasonCode.NonPositiveQuantity, "C-32: 額は正")); continue; }
                }
                else if (cmd is PayMisconductPenalty pmp)
                {
                    int mpc = pmp.Company.Value - 1;
                    if (mpc < 0 || mpc >= Dim.Companies)
                    { x.Rejected.Add(new Rejection(i, ReasonCode.UnknownCompany, "C-31")); continue; }
                    if (pmp.Amount.Raw <= 0)
                    { x.Rejected.Add(new Rejection(i, ReasonCode.NonPositiveQuantity, "C-31: 額は正")); continue; }
                }
                else if (cmd is SetWageIndex swi)
                {
                    int wc = swi.Company.Value - 1;
                    if (wc < 0 || wc >= Dim.Companies)
                    { x.Rejected.Add(new Rejection(i, ReasonCode.UnknownCompany, "C-05")); continue; }
                    if (!Market.CapitalActions.IsPlayer(s, wc))
                    { x.Rejected.Add(new Rejection(i, ReasonCode.DelegationNotPlayerCompany,
                          "labor-and-ai-exit.md §8 R-4")); continue; }
                    // `r ≤ 0` は `ComputeEmployees` の分母 `r×w_base` を破綻させる（唯一の確定下限。
                    // 上限は正本に規定が無いため発明しない。判定記録 103 §2）。
                    if (swi.Index.Raw <= 0)
                    { x.Rejected.Add(new Rejection(i, ReasonCode.WageIndexOutOfRange,
                          "40-03 §6.4: r > 0")); continue; }
                }
                else if (cmd is SetBidCap sbc)
                {
                    int bc = sbc.Company.Value - 1;
                    if (bc < 0 || bc >= Dim.Companies)
                    { x.Rejected.Add(new Rejection(i, ReasonCode.UnknownCompany, "C-15")); continue; }
                    // **下限のみ確定**（負値は「常にどんな入札も拒否する」という罠になる）。
                    // **上限は正本に規定が無いため発明しない**（`WageIndexOutOfRange` と同じ判断）。
                    if (sbc.Cap.Raw < 0)
                    { x.Rejected.Add(new Rejection(i, ReasonCode.BidCapNegative,
                          "40-03 §3.5 AboveSelfCap（FR-408）: #78 bid_cap は負値であってはならない")); continue; }
                }
                else if (cmd is RespondToMinorEvent rme)
                {
                    ReasonCode rc = MinorEvents.MinorEventEngine.Validate(s, rme);
                    if (rc != ReasonCode.None)
                    { x.Rejected.Add(new Rejection(i, rc, "docs/core/game-design.md §11.2/§11.3・C-23")); continue; }
                }
            }
        }

        public static void T1_ApplyCommands(TickCtx x)
        {
            T1a_ApplyCommands(x);
            T1b_AiDividendReaction(x);
            T1c_DividendBookkeeping(x);
            T1d_AiPricingAndEquipmentInvestment(x);
        }

        // ── T1a: コマンドの適用本体（AI決定を含まない。`Projection` が直接呼ぶ）─────
        public static void T1a_ApplyCommands(TickCtx x)
        {
            var s = x.S;

            bool genBlackout = Market.TradingBlackout.IsGenerationTransitionWindow(
                s, s.Tick, Market.TradingParams.Default.LBo);
            long[]? equipSoldThisTickByCompany = null;
            long[]? openingEquipBookByCompany = null;
            if (genBlackout)
            {
                equipSoldThisTickByCompany = new long[Dim.Companies];
                openingEquipBookByCompany = new long[Dim.Companies];
                for (int cc = 0; cc < Dim.Companies; cc++)
                {
                    long total = 0;
                    for (int mm = 0; mm < Dim.Markets; mm++)
                    for (int gg = 0; gg < Dim.Gens; gg++)
                        total += s.Equip[WorldState.IdxCMG(cc, mm, gg)].Raw;
                    openingEquipBookByCompany[cc] = total;
                }
            }

            for (int i = 0; i < x.Commands.Count; i++)
            {
                bool rejected = false;
                for (int r = 0; r < x.Rejected.Count; r++)
                    if (x.Rejected[r].CommandIndex == i) { rejected = true; break; }
                if (rejected) continue;

                switch (x.Commands[i])
                {
                    case PlaceCapex pc:
                        s.AddCapexOrder(new CapexOrder
                        {
                            Company = pc.Company, Market = new EntityId(pc.Market), Gen = pc.Gen,
                            Amount = pc.Amount, OrderTick = s.Tick,
                        });
                        x.Ev.Add(new GameEvent.CapexPlaced(pc.Company, pc.Amount));
                        break;
                    case DeclareDividend dd:
                    {
                        int c = dd.Company.Value - 1;
                        if (c < 0 || c >= Dim.Companies) break;
                        // KI-1325: C-06 は自社（プレイヤー会社）のみ。AI 会社を名指す経路を閉じる
                        // （T1b AiDividendReaction との二重計上を断つ）。
                        if (!Market.CapitalActions.IsPlayer(s, c))
                        {
                            x.Rejected.Add(new Rejection(i, ReasonCode.NotPlayerCompany,
                                "FR-606: 配当宣言はプレイヤー会社のみ"));
                            break;
                        }
                        if (dd.Amount.Raw <= 0)
                        {
                            x.Rejected.Add(new Rejection(i, ReasonCode.DividendAmountNotPositive,
                                "C-06 DeclareDividend: Amount は正でなければならない"));
                            break;
                        }
                        // KI-001/1325: INV-E1 上限（超過分は減額）。
                        // 会社×ティックで残余を消費する（同一ティックの複数 C-06 が合算で上限を超えない）。
                        // 未上場（`null`）は上限の定義域外——通す（AI 側も未上場は対象外）。
                        Money divAmount = dd.Amount;
                        Money? divCap = Economy.BusinessEconomy.DividendCapInvE1(s, c);
                        if (divCap.HasValue)
                        {
                            Money remaining = divCap.Value - x.DividendsByCompany[c];
                            if (remaining.Raw < 0) remaining = Money.Zero;
                            if (divAmount.Raw > remaining.Raw) divAmount = remaining;
                        }
                        // KI-1324: 上限でゼロまで減額されたら拒否として明示する（無言消失を禁じる）。
                        if (divAmount.Raw <= 0)
                        {
                            x.Rejected.Add(new Rejection(i, ReasonCode.DividendCapZero,
                                "KI-1324: INV-E1 上限（直近ティック純利益基準）でゼロ"));
                            break;
                        }
                        // 会社法 461 条: 上場を問わず分配可能額まで（同じティックに払った分を引く）。
                        Money distRemaining = Economy.BusinessEconomy.DistributableAmount(s, c) - x.DividendsByCompany[c];
                        if (divAmount.Raw > distRemaining.Raw) divAmount = distRemaining.Raw > 0 ? distRemaining : Money.Zero;
                        if (divAmount.Raw <= 0)
                        {
                            x.Rejected.Add(new Rejection(i, ReasonCode.DividendNoDistributable,
                                "会社法 461 条: 分配可能額がゼロ"));
                            break;
                        }
                        // KI-1327: 保有現金を超える配当は拒否（未上場の素通りを閉じる。部分減額はしない）。
                        if (divAmount.Raw > s.Cash[c].Raw)
                        {
                            x.Rejected.Add(new Rejection(i, ReasonCode.InsufficientCash,
                                "C-06 DeclareDividend: 現金が足りません"));
                            break;
                        }
                        // S4 配当（E-02 / A-01）。**純粋な sink**（どの主体にも入らない。FR-714）。
                        Economy.BusinessEconomy.ApplyDividend(x.Buf, dd.Company, divAmount);
                        x.DividendsThisTick += divAmount;
                        x.DividendsByCompany[c] += divAmount;
                        break;
                    }
                    case SetAdBudget ab:
                    {
                        int c = ab.Company.Value - 1;
                        if (c >= 0 && c < Dim.Companies) s.AdBudget[c] = new Money(ab.RevenueBps);
                        break;
                    }
                    case DrawOrRepayLoan dl:
                    {
                        int c = dl.Company.Value - 1;
                        if (c < 0 || c >= Dim.Companies) break;
                        if (!dl.IsRepay && dl.Amount.Raw > 0
                            && Economy.BusinessEconomy.FinancialAssets(s, c).Raw
                               > Economy.BusinessEconomy.CovenantCap(s, c).Raw)
                        {
                            x.Rejected.Add(new Rejection(i, ReasonCode.LoanCovenantCapExceeded,
                                "31 §6.1（FR-706・FR-707）: 借入実行時点で金融資産保有（国債簿価+AI株時価）が"
                                + "θ_cov·E を超過"));
                            break;
                        }
                        // F2 借入の実行 ／ S3 元本の返済（31 §6.1）
                        Economy.BusinessEconomy.ApplyLoan(s, x.Buf, c, dl.Amount, dl.IsRepay);
                        break;
                    }
                    case TradeGovBond tb:
                    {
                        int c = tb.Company.Value - 1;
                        if (c < 0 || c >= Dim.Companies) break;
                        if (tb.IsBuy && tb.Amount.Raw > 0
                            && Economy.BusinessEconomy.GovBondBookValue(s, c).Raw + tb.Amount.Raw
                               > Economy.BusinessEconomy.GovBondBuyCap(s, c).Raw)
                        {
                            x.Rejected.Add(new Rejection(i, ReasonCode.GovBondCapExceeded,
                                "31 §9.1／§6.1（FR-713・FR-706）: 国債保有上限 min(θ_gb·E, θ_cov·E−AI株時価) を超過"));
                            break;
                        }
                        // S11 国債の購入 ／ F6 途中売却（31 §9.1）
                        Economy.BusinessEconomy.ApplyGovBondTrade(s, x.Buf, c, tb.Amount, tb.IsBuy);
                        break;
                    }
                    case SellEquipment se:
                    {
                        int c = se.Company.Value - 1;
                        if (c < 0 || c >= Dim.Companies) break;
                        if (Law.UsoRules.IsWithdrawalBlocked(
                                s, Law.LawModule.ParamsFor(s.Difficulty), c, se.Market, se.Gen, se.BookValue))
                        {
                            x.Rejected.Add(new Rejection(i, ReasonCode.UsoWithdrawalBlocked,
                                "docs/core/domains/politics-law/regulation.md REG-8: 設備売却によりUSO対象" +
                                "マーケットのカバレッジ義務（60%）または presence 閾値（5%）の境界を割り込む"));
                            break;
                        }
                        if (genBlackout)
                        {
                            int kEq = WorldState.IdxCMG(c, se.Market, se.Gen);
                            long removed = Money.Min(s.Equip[kEq], se.BookValue).Raw;   // `System.Math` 禁止（C9）
                            if (removed > 0)
                            {
                                long cumulative = equipSoldThisTickByCompany![c] + removed;
                                if (Market.TradingBlackout.ExceedsEquipmentDisposalCap(
                                        cumulative, openingEquipBookByCompany![c]))
                                {
                                    x.Rejected.Add(new Rejection(i, ReasonCode.BlackoutWindow,
                                        "32 §8.4（FR-846・BL-95-29）: 技術世代交代ブラックアウト中は" +
                                        "1ティックあたりの売却設備簿価合計が保有簿価のX_eq=10%を超えられない"));
                                    break;
                                }
                                equipSoldThisTickByCompany![c] = cumulative;
                            }
                        }
                        Economy.BusinessEconomy.ApplySellEquipmentToPool(
                            s, x.Buf, c, se.Market, se.Gen, se.BookValue,
                            x.PoolBudget(Market.PoolParams.Default));
                        break;
                    }
                    case SwitchGeneration sg:
                    {
                        int c = sg.Company.Value - 1;
                        if (c < 0 || c >= Dim.Companies) break;
                        s.TargetGenMix[c] = sg.TargetGenMix;
                        break;
                    }
                    case SetDelegation sd:
                    {
                        // ── `C-24`（`G-1`／`G-2`。判定記録 98）。**Phase C④**（`SwitchGeneration` の
                        // コメントが判定記録 92 の時点から予告していた発注）。T0 で範囲・会社を検証済み。
                        int c = sd.Company.Value - 1;
                        if (c < 0 || c >= Dim.Companies) break;
                        if (sd.Index < 0 || sd.Index >= Dim.DelegationItems) break;
                        s.DelegationOn[sd.Index] = sd.On;
                        s.DelegationParam[sd.Index] = sd.Param;
                        break;
                    }
                    case SetWageIndex swi:
                    {
                        s.WageIndex = swi.Index;
                        break;
                    }
                    case PayOrganizationCost poc:
                    {
                        int c = poc.Company.Value - 1;
                        if (c < 0 || c >= Dim.Companies) break;
                        if (poc.Amount.Raw > s.Cash[c].Raw)
                        {
                            x.Rejected.Add(new Rejection(i, ReasonCode.InsufficientCash, "C-29 PayOrganizationCost: 現金が足りません"));
                            break;
                        }
                        // S2 その他営業費用（P-05）。採用・研修・職場の更新の費用（ringi-spec §12.1）
                        Economy.EconomyLedger.PostCash(x.Buf, poc.Company, Ledger.Account.P05_OtherOperating, -poc.Amount, Ledger.FsCode.S2);
                        break;
                    }
                    case PostMisconductRevenue pmr:
                    {
                        int c = pmr.Company.Value - 1;
                        if (c < 0 || c >= Dim.Companies) break;
                        // 本物の売上（F1・P-01）。BusinessEconomy.Revenue が T4 で RevenueThisTick を書き直すので、別に持って T4 で足す
                        Economy.EconomyLedger.PostCash(x.Buf, pmr.Company, Ledger.Account.P01_Revenue, pmr.Amount, Ledger.FsCode.F1);
                        x.MisconductRevenue[c] += pmr.Amount;
                        break;
                    }
                    case PostMisconductSaving pms:
                    {
                        int c = pms.Company.Value - 1;
                        if (c < 0 || c >= Dim.Companies) break;
                        // 人件費の戻し（P-02・S2）。残業の過少申告で払わずに済んだ分
                        Economy.EconomyLedger.PostCash(x.Buf, pms.Company, Ledger.Account.P02_Personnel, pms.Amount, Ledger.FsCode.S2);
                        break;
                    }
                    case PayMisconductPenalty pmp:
                    {
                        int c = pmp.Company.Value - 1;
                        if (c < 0 || c >= Dim.Companies) break;
                        Money pay = pmp.Amount.Raw > s.Cash[c].Raw ? s.Cash[c] : pmp.Amount;
                        if (pay.Raw <= 0) break;
                        Economy.EconomyLedger.PostCash(x.Buf, pmp.Company, Ledger.Account.P15_FinesAndFees, -pay, Ledger.FsCode.S7);
                        break;
                    }
                    case SetBidCap sbc:
                    {
                        int c = sbc.Company.Value - 1;
                        if (c < 0 || c >= Dim.Companies) break;
                        s.BidCap[c] = sbc.Cap;
                        break;
                    }
                    case RespondToMinorEvent rme:
                        MinorEvents.MinorEventEngine.Apply(s, x.Buf, x.Ev, rme);
                        break;
                    case SetPlanPrice sp:
                    {
                        int c = sp.Company.Value - 1;
                        if (c < 0 || c >= Dim.Companies) break;
                        if (sp.Market < 0 || sp.Market >= Dim.Markets) break;
                        if (sp.Segment < 0 || sp.Segment >= Dim.Segments) break;
                        if (sp.Price.Raw < 0)
                        {
                            x.Rejected.Add(new Rejection(i, ReasonCode.PlanPriceNegative,
                                "C-03 SetPlanPrice: Price は負であってはならない"));
                            break;
                        }
                        if (!Law.PriceCapRules.IsPriceAllowed(
                                s, Law.LawModule.ParamsFor(s.Difficulty), sp.Market, sp.Segment, sp.Price))
                        {
                            x.Rejected.Add(new Rejection(i, ReasonCode.PriceAboveRegulatedCap,
                                "docs/core/domains/politics-law/regulation.md REG-1: 規制対象セグメントの提示" +
                                "ARPUが上限φ_price×ARPU_refを超過"));
                            break;
                        }
                        s.P[WorldState.IdxCMS(c, sp.Market, sp.Segment)] = sp.Price;
                        break;
                    }
                    case SubmitBid sb:
                    {
                        // 規約 6［拘束的］: 受理された入札の副作用（#77 への記録・保証金の拘束記帳）は
                        // 40-03 §3.5 の AcceptBids を Apply から呼ぶ。**AI 経路と同一の実体である。**
                        int ci = sb.Company.Value - 1;
                        if (ci < 0 || ci >= Dim.Companies) break;
                        int li = Politics.AuctionBidding.FindLotIndex(s, sb.Lot);
                        if (li < 0) break;
                        Politics.AuctionBidding.AcceptBids(
                            s, Politics.AuctionParams.Default, ci, s.ActiveLots[li], sb.Bid, x.Buf, x.Ev);
                        break;
                    }

                    // ── M4 資本政策取引（32 §9・40-02 §3.1／§3.2）──────────────────
                    // **約定の基準は `P̂_{t−1}`**（32 §8.1 の確定）。T1 の時点の `s.PHat` が
                    // まさに前ティック末の値である（`P̂` の更新 T16 は T1 より後）。
                    case ProposeAuthorizedCapital pac:
                    {
                        int c = pac.Company.Value - 1;
                        if (c < 0 || c >= Dim.Companies) break;
                        // 発行承認枠の付議（C-13）。ブラックアウト中は付議できない（FR-849②）。
                        Market.AuthRejectReason ar = Market.CapitalAuthorization.CanPropose(
                            s, c, pac.Shares, s.Tick, in Market.CapitalParams.Default);
                        if (ar == Market.AuthRejectReason.None)
                        {
                            Market.CapitalAuthorization.Propose(
                                s, c, pac.Shares, s.Tick, in Market.CapitalParams.Default);
                            break;
                        }
                        (ReasonCode Rc, string Detail) mp = ar switch
                        {
                            Market.AuthRejectReason.UnknownCompany => (ReasonCode.UnknownCompany, "32 §9.3 ProposeAuthorizedCapital: 会社不明"),
                            Market.AuthRejectReason.NotPlayerCompany => (ReasonCode.NotPlayerCompany, "32 §5.7・FR-606: 資本政策はプレイヤー会社のみ"),
                            Market.AuthRejectReason.NonPositive => (ReasonCode.CapitalSharesNotPositive, "32 §9.3: Shares は正でなければならない"),
                            Market.AuthRejectReason.Blackout => (ReasonCode.BlackoutWindow, "FR-849②: ブラックアウト中は付議できない"),
                            Market.AuthRejectReason.NotListed => (ReasonCode.NotListed, "32 §9.7: 上場後にのみ有効化される"),
                            Market.AuthRejectReason.ExceedsGMax => (ReasonCode.CapitalAuthExceedsGMax, "32 §9.3: 付議株数が g_max=0.07・S を超過"),
                            Market.AuthRejectReason.AlreadyOutstanding => (ReasonCode.CapitalAuthAlreadyOutstanding, "32 §9.3・FR-849①: 既に付議済み・発効中の枠がある間は重ねて付議できない"),
                            _ => throw new ArgumentOutOfRangeException(nameof(ar), ar,
                                "AuthRejectReason の定義域外の値（列挙の生値キャスト等）"),
                        };
                        x.Rejected.Add(new Rejection(i, mp.Rc, mp.Detail));
                        break;
                    }
                    case IssueEquity ie:
                    {
                        int c = ie.Company.Value - 1;
                        if (c < 0 || c >= Dim.Companies) break;
                        Market.PoolEngine.PoolBudget budget = x.PoolBudget(Market.PoolParams.Default);
                        var q = Market.CapitalActions.QuoteIssue(
                            s, c, ie.Shares, s.Tick, s.PHat[c],
                            in Market.TradingParams.Default, in Market.CapitalParams.Default,
                            Market.CapitalActions.ConvexWalk, thirdParty: false, budget: budget);
                        if (q.Reason == Market.CapitalRejectReason.None)
                        {
                            Market.CapitalActions.ApplyIssue(s, x.Buf, c, in q, s.Tick, budget);
                            x.TradeVolumeThisTick[c] += q.Shares;
                            break;
                        }
                        (ReasonCode Rc, string Detail) mi = q.Reason switch
                        {
                            Market.CapitalRejectReason.UnknownCompany => (ReasonCode.UnknownCompany, "32 §9.2 IssueEquity: 会社不明"),
                            Market.CapitalRejectReason.NotPlayerCompany => (ReasonCode.NotPlayerCompany, "32 §5.7・FR-606: 資本政策はプレイヤー会社のみ"),
                            Market.CapitalRejectReason.NotListed => (ReasonCode.NotListed, "FR-704: 上場前は増資できない"),
                            Market.CapitalRejectReason.NonPositive => (ReasonCode.CapitalSharesNotPositive, "32 §9.2: Shares は正でなければならない"),
                            Market.CapitalRejectReason.Blackout => (ReasonCode.BlackoutWindow, "32 §8.4: ブラックアウト中は増資できない"),
                            Market.CapitalRejectReason.NoAuthorizedCapital => (ReasonCode.CapitalNoAuthorizedCapital, "32 §9.3: 発行承認枠が無い（先に ProposeAuthorizedCapital が必要）"),
                            Market.CapitalRejectReason.AuthorizedCapitalExceeded => (ReasonCode.AuthorizedCapitalExceeded, "32 §9.3: 発行承認枠を超える発行は拒否（部分執行しない）"),
                            Market.CapitalRejectReason.PoolCapacity => (ReasonCode.CapitalPoolCapacity, "32 §5.5: 払込額がプールの受入枠 ω_liq·Pool_t の残余を超過"),
                            _ => throw new ArgumentOutOfRangeException(nameof(q.Reason), q.Reason,
                                "CapitalRejectReason の定義域外の値（列挙の生値キャスト等）"),
                        };
                        x.Rejected.Add(new Rejection(i, mi.Rc, mi.Detail));
                        break;
                    }
                    case BuybackShares bs:
                    {
                        int c = bs.Company.Value - 1;
                        if (c < 0 || c >= Dim.Companies) break;
                        Money usedThisTick = Market.CapitalActions.BuybackCashUsedThisTick(x.Buf, bs.Company);
                        var q = Market.CapitalActions.QuoteBuyback(
                            s, c, bs.Shares, s.Tick, s.PHat[c],
                            in Market.TradingParams.Default, in Market.CapitalParams.Default,
                            Market.CapitalActions.ConvexWalk, cashUsedThisTick: usedThisTick);
                        if (q.Reason == Market.CapitalRejectReason.None)
                        {
                            Market.CapitalActions.ApplyBuyback(s, x.Buf, c, in q, s.Tick,
                                in Market.CapitalParams.Default);
                            x.TradeVolumeThisTick[c] += q.Shares;
                            break;
                        }
                        (ReasonCode Rc, string Detail) mb = q.Reason switch
                        {
                            Market.CapitalRejectReason.UnknownCompany => (ReasonCode.UnknownCompany, "32 §9.1 BuybackShares: 会社不明"),
                            Market.CapitalRejectReason.NotPlayerCompany => (ReasonCode.NotPlayerCompany, "32 §5.7・FR-606: 資本政策はプレイヤー会社のみ"),
                            Market.CapitalRejectReason.NotListed => (ReasonCode.NotListed, "FR-704: 上場前は自社株買いできない"),
                            Market.CapitalRejectReason.NonPositive => (ReasonCode.CapitalSharesNotPositive, "32 §9.1: Shares は正でなければならない"),
                            Market.CapitalRejectReason.Blackout => (ReasonCode.BlackoutWindow, "32 §8.4: ブラックアウト中は自社株買いできない"),
                            Market.CapitalRejectReason.BuybackRateCap => (ReasonCode.CapitalBuybackRateCap, "32 §9.4: 期間あたり取得量上限により買付余地が無い"),
                            Market.CapitalRejectReason.InsufficientCash => (ReasonCode.InsufficientCash, "32 §9.1: 現金が足りません"),
                            Market.CapitalRejectReason.FloatRatioGuard => (ReasonCode.CapitalFloatRatioGuard, "32 §14.1: 最低流通株式比率を割り込む買付は拒否"),
                            _ => throw new ArgumentOutOfRangeException(nameof(q.Reason), q.Reason,
                                "CapitalRejectReason の定義域外の値（列挙の生値キャスト等）"),
                        };
                        x.Rejected.Add(new Rejection(i, mb.Rc, mb.Detail));
                        break;
                    }
                    case ExecuteIpo ipo:
                    {
                        int c = ipo.Company.Value - 1;
                        if (c < 0 || c >= Dim.Companies) break;
                        Market.IpoWiring.ProposeResult pr =
                            Market.IpoWiring.Propose(s, c, ipo.PublicShares, s.Tick);
                        if (pr != Market.IpoWiring.ProposeResult.Accepted)
                        {
                            // KI-1578: 原因ごとに文言を分けるため個別コードへ写す。
                            ReasonCode ipoRc = pr switch
                            {
                                Market.IpoWiring.ProposeResult.NotPlayerCompany => ReasonCode.IpoNotPlayerCompany,
                                Market.IpoWiring.ProposeResult.AlreadyListed => ReasonCode.IpoAlreadyListed,
                                Market.IpoWiring.ProposeResult.AlreadyPending => ReasonCode.IpoAlreadyPending,
                                Market.IpoWiring.ProposeResult.NonPositiveShares => ReasonCode.IpoNonPositiveShares,
                                Market.IpoWiring.ProposeResult.Blackout => ReasonCode.IpoBlackout,
                                Market.IpoWiring.ProposeResult.PoolTooThinAtApplication => ReasonCode.IpoPoolTooThin,
                                _ => throw new ArgumentOutOfRangeException(nameof(pr), pr,
                                    "IpoWiring.ProposeResult の定義域外の値（列挙の生値キャスト等）"),
                            };
                            x.Rejected.Add(new Rejection(i, ipoRc, "32 §11.4 IPO 申請: " + pr));
                        }
                        break;
                    }
                    case TradeAiShares ts:
                        {
                            Market.AiShareTrading.Verdict v = Market.AiShareTrading.ApplyT1(x, ts);
                            if (v == Market.AiShareTrading.Verdict.Executed) break;

                            (ReasonCode Rc, string Detail) m = v switch
                            {
                                Market.AiShareTrading.Verdict.Executed =>
                                    throw new InvalidOperationException("到達しないはず（上のガードで break 済み）"),
                                Market.AiShareTrading.Verdict.MergerReviewPending =>
                                    (ReasonCode.MergerReviewPending, "AT-7: 審査中の対象企業への追加の市場買い集めは実行不能"),
                                Market.AiShareTrading.Verdict.ExceedsCovenantCap =>
                                    (ReasonCode.PositionLimitExceeded,
                                     "31 §6.1（FR-706）: コベナンツ上限 θ_cov·E−国債簿価 を超過（32 §5.1 の建玉上限と併存）"),
                                // `NotListed`（既存未使用コードを転用。判定記録 109）。
                                Market.AiShareTrading.Verdict.IssuerNotTradable =>
                                    (ReasonCode.NotListed,
                                     "32 §4.2.1(1)・§9.7: 発行体が範囲外・退出済み（S_j≤0）・未上場のいずれか"),
                                // `PositionLimitExceeded`（既存コード 4 を転用。元の citation そのもの。
                                // 上の ExceedsCovenantCap の腕と値を共有するが citation で層を書き分ける）。
                                Market.AiShareTrading.Verdict.ExceedsPositionLimit =>
                                    (ReasonCode.PositionLimitExceeded,
                                     "32 §5.1: 建玉上限（発行体別 θ_max・ポートフォリオ X 層）を超過（全量拒否）"),
                                Market.AiShareTrading.Verdict.NotPlayerCompany =>
                                    (ReasonCode.NotPlayerCompany, "FR-606・32 §14.2 E13: プレイヤー会社以外は AI 競合株を保有しない"),
                                Market.AiShareTrading.Verdict.SelfIssuer =>
                                    (ReasonCode.SelfIssuer, "32 §4.5・FR-869: 自社株は建玉に入らない"),
                                Market.AiShareTrading.Verdict.NonPositiveQuantity =>
                                    (ReasonCode.NonPositiveQuantity, "数量が非正、または約定代金が実質 0"),
                                Market.AiShareTrading.Verdict.ShortSaleNotAllowed =>
                                    (ReasonCode.ShortSaleNotAllowed, "FR-806: 保有株数を超える売り（空売り不採用）"),
                                Market.AiShareTrading.Verdict.PoolBudgetInsufficient =>
                                    (ReasonCode.PoolBudgetInsufficient,
                                     "32 §5.3: 売却代金がプールの受入枠 ω_liq·Pool_t の残余を超過（全量拒否）"),
                                Market.AiShareTrading.Verdict.OutOfImpactDomain =>
                                    (ReasonCode.OutOfImpactDomain,
                                     "32 §4.2.1(2): |λ·A/S| ≤ 8.0 の定義域外（既知の残差: 正本は数量切り下げを求めるが" +
                                     "本経路は全量拒否のまま。ApplyT1 不変のため本発注のスコープ外。判定記録 109 §6）"),
                                _ => throw new ArgumentOutOfRangeException(nameof(v), v,
                                    "AiShareTrading.Verdict の定義域外の値（列挙の生値キャスト等）"),
                            };
                            x.Rejected.Add(new Rejection(i, m.Rc, m.Detail));
                        }
                        break;

                    // ── C-17／C-18 独禁 M&A 審査（Phase C①-2・判定記録 93）─────────────────
                    // 処理系は `Law.Antitrust`（申請・受諾・取り下げ）。確定（3 分岐）は T8
                    // `Law.LawModule.ResolveDueMergers` が別途行う（本段はコマンドの受理のみ）。
                    case ApplyMergerReview amr:
                    {
                        // F-04: コマンドは取得予定持分を引数に持たない。呼び出し側（本段）が
                        // 「未取得株数」（= 決済時に買い取る対象。`MergerSettlement.UntakenShares` と同じ読み）
                        // を渡す（判定記録 93 §5 に根拠）。
                        int tSlot = Law.Concentration.SlotOf(s, amr.Target);
                        long sharesToAcquire = 0;
                        if (tSlot >= 0)
                        {
                            long untaken = s.S[tSlot] - s.Hold[tSlot];
                            sharesToAcquire = untaken > 0 ? untaken : 0;
                        }
                        Law.MergerFilingRejection fr = Law.Antitrust.File(
                            s, amr.Company, amr.Target, sharesToAcquire,
                            Law.LawModule.ParamsFor(s.Difficulty), x.Buf, x.Ev);
                        if (fr != Law.MergerFilingRejection.None)
                        {
                            ReasonCode rc = fr switch
                            {
                                Law.MergerFilingRejection.OnePerEpoch => ReasonCode.MergerOnePerEpoch,
                                Law.MergerFilingRejection.TargetNotListedAi => ReasonCode.MergerTargetNotListedAi,
                                Law.MergerFilingRejection.CannotPayFilingFee => ReasonCode.MergerCannotPayFilingFee,
                                Law.MergerFilingRejection.AcquirerNotEligible => ReasonCode.MergerAcquirerNotEligible,
                                Law.MergerFilingRejection.Blackout => ReasonCode.BlackoutWindow,
                                _ => ReasonCode.NotImplemented,
                            };
                            string citation = fr == Law.MergerFilingRejection.Blackout
                                ? "contracts/blackout-window §1.2・§1.4（BL-4）: "
                                : "contracts/antitrust-review §1.1: ";
                            x.Rejected.Add(new Rejection(i, rc, citation + fr));
                        }
                        break;
                    }
                    case AcceptRemedyOrWithdraw arw:
                    {
                        Law.MergerDecisionRejection dr = Law.Antitrust.AcceptOrWithdraw(
                            s, arw.Company, arw.Case, arw.IsWithdraw,
                            Law.LawModule.ParamsFor(s.Difficulty), x.Buf, x.Ev);
                        if (dr != Law.MergerDecisionRejection.None)
                        {
                            ReasonCode rc = dr switch
                            {
                                Law.MergerDecisionRejection.CaseNotFound => ReasonCode.MergerCaseNotFound,
                                Law.MergerDecisionRejection.AcquirerNotEligible => ReasonCode.MergerAcquirerNotEligible,
                                Law.MergerDecisionRejection.NotPending => ReasonCode.MergerCaseNotPending,
                                _ => ReasonCode.NotImplemented,
                            };
                            x.Rejected.Add(new Rejection(i, rc, "docs/core/game-design.md §2.2 R4: " + dr));
                        }
                        break;
                    }

                    case FileLobbyCampaign:
                    case CancelLobbyCampaign:
                        break;

                    default:
                        x.Rejected.Add(new Rejection(i, ReasonCode.NotImplemented,
                            "M6-8: T1 に処理系が無い（" + x.Commands[i].GetType().Name +
                            "）。可否判定はコアが行う — contracts/commands-events §1.3.2 規約 2"));   // C-14・C-19・C-22・C-27 は画面から送らない DEFER(D-55)
                        break;
                }
            }
        }

        // ── T1b: AI の配当（AI決定。`Projection` は呼ばない）───────────────────
        public static void T1b_AiDividendReaction(TickCtx x)
        {
            Economy.AiDividendReaction.Apply(x);
        }

        // ── T1c: 配当簿記の確定（記帳。`Projection` が直接呼ぶ）───────────────────
        public static void T1c_DividendBookkeeping(TickCtx x)
        {
            var s = x.S;

            for (int c = 0; c < Dim.Companies; c++)
            {
                if (!s.CompaniesArr[c].Active) continue;
                Money dividend = x.DividendsByCompany[c];
                bool paid = dividend.Raw > 0;

                if (paid)
                {
                    var pl = new ReadOnlySpan<Money>(s.PlAcc, c * Dim.PlItems, Dim.PlItems);
                    Money ni = Economy.ChartOfAccounts.NetIncome(pl);
                    Fx ratio = ni.Raw > 0
                        ? Economy.CreditRating.ClampRatioFloor(dividend, ni)
                        : Fx.One;
                    s.PayoutRatio[c] = ratio;
                    s.PayoutRatioHist[c * Dim.PayoutRatioHistLen + (s.Tick.Value % Dim.PayoutRatioHistLen)] = ratio;
                    s.DividendStreak[c]++;
                }
                else
                {
                    s.PayoutRatioHist[c * Dim.PayoutRatioHistLen + (s.Tick.Value % Dim.PayoutRatioHistLen)] = Fx.Zero;
                    s.DividendStreak[c] = 0;
                }
            }
        }

        // ── T1d: AI の料金設定・非義務設備投資（AI決定。`Projection` は呼ばない）─────
        public static void T1d_AiPricingAndEquipmentInvestment(TickCtx x)
        {
            Economy.AiPricing.Apply(x);
            Economy.AiEquipmentInvestment.Apply(x);
        }

        // ── T2: capex 支払（L_capex の 50/30/20%）。31 §13.3.1・記帳あり（S1）───
        public static void T2_CapexPayment(TickCtx x)
        {
            var s = x.S;
            for (int i = 0; i < s.CapexOrders.Count; i++)
            {
                CapexOrder o = s.CapexOrders[i];
                Money inst = Installment(in o, s.Tick);
                if (inst.Raw != 0)
                {
                    // 設備（取得原価）/ 現金。S1（設備投資。CF 区分 ＝ 投資活動。31 §5.1）
                    Economy.EconomyLedger.PostCash(x.Buf, o.Company, Account.A03_EquipmentCost, -inst, FsCode.S1);
                    // 業界 capex の当ティック集計（#107 の入力。DC-17）。**全社ぶんを足す** ——
                    // `#85 hist` はプレイヤー #0 しか持てない（欠陥 D-8）ため業界次元はここでしか作れない。
                    x.IndustryCapexThisTick += inst;
                    // 設備の物量側（#17 equip・#18 equip_cost）も同時に進める。
                    // 勘定・現金・pool ではないため T15 以外の段で書いてよい（statement-close §1.1）。
                    int cc = o.Company.Value - 1;
                    int mm = o.Market.Value;
                    // 裏の手 D2: 自社の発注は物量の着地が 1 期早まることがある（払う現金は変えない）
                    Money land = cc == 0 ? Governance.Misconduct.D2Landing(s, in o, inst) : inst;
                    if (cc >= 0 && cc < Dim.Companies && mm >= 0 && mm < Dim.Markets
                        && o.Gen >= 0 && o.Gen < Dim.Gens && land.Raw != 0)
                    {
                        int k = WorldState.IdxCMG(cc, mm, o.Gen);
                        // 新しい局が入った分だけ経年を若返らせる（局の物量の加重平均。r6・合併の EquipAgeMerge と同じ形）
                        long oldStations = s.Stations[k].Raw;
                        if (oldStations > 0 && land.Raw > 0)
                            s.EquipAge[k] = new Fx(DivRound.NarrowToInt64(DivRound.Div(
                                (Int128)s.EquipAge[k].Raw * oldStations, (Int128)oldStations + land.Raw, Rounding.Floor),
                                "T2.EquipAgeBlend"));
                        s.Stations[k] += land;
                        s.EquipCost[k] += land;
                        Economy.DepreciationSchedule.Add(s, k, land);   // 着地した分をこの期から 40 期に配る
                        s.Equip[k] += land;
                    }
                }
            }
            // 支払完了の発注は列から除去する（41 §2.7b）
            for (int i = s.CapexOrders.Count - 1; i >= 0; i--)
                if (s.Tick.Value > s.CapexOrders[i].OrderTick.Value + GameConstants.LCapex)
                    s.CapexOrders.RemoveAt(i);
        }

        // ── T3: マクロ更新（3 変数）。記帳なし ─────────────────────────────
        public static void T3_Macro(TickCtx x)
        {
            Economy.BusinessEconomy.Macro(x.S);
        }

        // ── T4: 加入者市場。6×3×7 = 126 セル。記帳あり（F1）────────────────
        public static void T4_SubscriberMarket(TickCtx x)
        {
            var s = x.S;
            // ① 料金収入 F1（31 §8.1）。**先に当ティックの売上高を確定させる** ——
            //    USO 拠出（P-23）・広告費（P-04）の基数であり、後段が参照する。
            Economy.BusinessEconomy.Revenue(s, x.Buf, x.RevenueThisTick);
            for (int c = 0; c < Dim.Companies; c++) x.RevenueThisTick[c] += x.MisconductRevenue[c];

            Economy.SubscriberChoice.StepAdStock(s, x.RevenueThisTick);

            // N_t（§4.2）。選択関数が当ティックの N を上限に使うので Step の前。
            Economy.DemandGrowth.Step(s);
            Economy.SubscriberChoice.Step(s);
        }

        public static void T5_EquipmentGenerations(TickCtx x)
        {
            var s = x.S;

            for (int g = s.CurrentGen + 1; g < Dim.Gens; g++)
                if (s.GenAnnTick[g].Value > 0 && s.Tick.Value == s.GenAnnTick[g].Value)
                    x.Ev.Add(new Economy.EquipmentGenerationAnnounced(g));

            for (int g = s.CurrentGen + 1; g < Dim.Gens; g++)
                if (s.GenSwTick[g].Value > 0 && s.Tick.Value >= s.GenSwTick[g].Value)
                {
                    s.CurrentGen = g;
                    x.Ev.Add(new Economy.EquipmentGenerationAdvanced(g));
                }
            for (int c = 0; c < Dim.Companies; c++)
            for (int m = 0; m < Dim.Markets; m++)
            {
                Fx capAcc = Fx.Zero;
                long equipRawSum = 0;
                int running = Law.ForcedRoaming.RunningGenMask(s, c);   // LIC-10d: 免許の無い世代の局は寿命・経年だけ進め、被覆と容量に数えない
                for (int g = 0; g < Dim.Gens; g++)
                {
                    int k = WorldState.IdxCMG(c, m, g);
                    if (s.Stations[k].Raw == 0) continue;
                    s.Stations[k] -= Economy.StationLife.Retired(s.Stations[k], s.EquipAge[k]);   // 寿命（r6）
                    if (s.Stations[k].Raw == 0) { s.EquipAge[k] = Fx.Zero; continue; }
                    s.EquipAge[k] = new Fx(s.EquipAge[k].Raw + Fx.OneRaw);
                    if ((running & (1 << g)) == 0) continue;
                    capAcc = new Fx(capAcc.Raw + (s.Stations[k].Raw >> 20));
                    equipRawSum += s.Stations[k].Raw;
                }
                int km = WorldState.IdxCM(c, m);
                s.Cap[km] = capAcc;
                // 被覆は `NetworkPhysics` の 1 か所だけが定義する（`NewGameWorld` と共有。→ 判定記録 88 §6）。
                s.Cov[km] = Economy.NetworkPhysics.Coverage(equipRawSum, m);
            }
        }

        // ── T6: 集中指標・世論・レジーム・規制手段（33 第 2〜6 段）。記帳あり（S2）─
        public static void T6_Politics(TickCtx x)
        {
            var s = x.S;
            Politics.PoliticsStep.CaptureT6(x);

            s.SetasideTriggerActive = Politics.AuctionValuation.EvaluateTrigger(s, Politics.AuctionParams.Default);

            for (int c = 0; c < Dim.Companies; c++)
            {
                if (!s.CompaniesArr[c].Active) continue;
                if (!s.AccessActive[c]) continue;
                // REG-4: 義務者の設備維持費 × 0.20 × η_eff（P-03 への上乗せ）。
                Money extra = Law.AccessRules.MaintenanceIncrement(s, Law.LawModule.ParamsFor(s.Difficulty), c);
                if (extra.Raw > 0)
                    Economy.EconomyLedger.PostCash(x.Buf, new EntityId(c + 1),
                        Account.P03_EquipmentMaintenance, -extra, FsCode.S2);
            }
            Politics.PoliticsStep.T6(x);

            Law.LawModule.StepT6(s, Law.LawModule.ParamsFor(s.Difficulty), x.Ev);

            MinorEvents.MinorEventEngine.Generate(s, x.Buf, x.Ev);
        }

        public static void T7_Labor(TickCtx x)
        {
            T7a_Personnel(x);
            T7b_Strike(x);
        }

        // ── T7a: 人件費（記帳あり。AI決定を含まず Rng も引かない。`Projection` が直接呼ぶ）──
        public static void T7a_Personnel(TickCtx x)
        {
            var s = x.S;
            const int player = Politics.AuctionValuation.PlayerSlot;
            Fx r = s.WageIndex;

            // LAB-1(b): ネットワーク品質係数への減衰幅（毎ティック・r の純関数）。
            // `#115 strike_pending` を要しない（QualityPenalty は「今の r」だけに依存し、
            // T4 が T7 より先に走る配管制約の影響を受けない。ストライキのみ 1 ティック遅延する）。
            Fx penalty = Economy.LaborModel.QualityPenaltyFraction(r);
            x.Ev.Add(new Economy.QualityPenalty(s.Tick, penalty));

            // LAB-1(a) 前段: 人件費 P-02（S2）。**単位運用コストの内数**（31 §8.1 裁定 1）。
            // プレイヤーのみ賃金指数 r を乗じる（`docs/core/detailed-design/40-03-politics-law.md` §6.4 の `LaborModel.Step` が
            // 終始 player のみを扱うため。AI は基準どおり r=1 相当のまま）。
            for (int c = 0; c < Dim.Companies; c++)
            {
                if (!s.CompaniesArr[c].Active) continue;
                Money personnel = (c == player)
                    ? Economy.LaborModel.PayrollPlayer(s)
                    : Economy.BusinessEconomy.Personnel(s, c);
                if (personnel.Raw <= 0) continue;
                Economy.EconomyLedger.PostCash(x.Buf, new EntityId(c + 1),
                    Account.P02_Personnel, -personnel, FsCode.S2);
            }
        }

        // ── T7b: ストライキ判定（Rng を引く。`Projection` は呼ばない）──────────────
        public static void T7b_Strike(TickCtx x)
        {
            var s = x.S;
            Fx r = s.WageIndex;

            if (s.Tick.Value % 4 == 0)
            {
                ulong u = Rng.Rng.Draw((ulong)s.MasterSeed, StreamId.Labor, s.Tick.Value / 4, 0, 0, 0, 0);
                Fx uFrac = Rng.Rng.ToUnitFx(u);
                Fx pStrike = Economy.LaborModel.PStrike(r, s.Regime);
                if (uFrac < pStrike)
                {
                    // 効果（品質×0.75・新規獲得×0.40）は配管順序（T4 が T7 より前）により
                    // **翌ティックの T4** が `#115` を読んで適用する。SCANDAL は本ティックで即加算する
                    // （SCANDAL は T6 で確定済み・T8 の書込より前であり本段の加算がドリフトしない）。
                    s.StrikePending = true;
                    x.Ev.Add(new Economy.StrikeOccurred(s.Tick));
                    s.Scandal = Politics.OpinionModel.RaiseScandal(s.Scandal, Politics.PoliticsStep.Params);
                }
            }
        }

        // ── T8a: 免許の年次料と制裁ラダー（記帳あり。AI決定を含まず Rng も引かない）───
        // **`Projection` は本メソッドと `Politics.PoliticsStep.ApplyLobbyCommands` を
        // 合わせて「T8a」段として呼ぶ**（設計裁定の表）。`ApplyLobbyCommands` は既に
        // `PoliticsStep.cs` の独立した public static メソッドであり、本ファイルへの
        // 抽出は不要（呼び出し位置を動かすと `T8_LicensingAuction` 複合体の実行順序が
        // 変わってしまうため、複合体側は一切変更しない）。
        public static void T8a_AnnualLicenseFees(TickCtx x)
        {
            var s = x.S;
            // 免許（高々 30 枚）の年次料と制裁ラダー
            for (int i = 0; i < s.Licenses.Count; i++)
            {
                License lic = s.Licenses[i];
                if (lic.Status != LicenseStatus.Active) continue;
                int c = lic.Holder.Value - 1;
                if (c < 0 || c >= Dim.Companies) continue;
                Law.LicenseFees.PostAnnualFee(s, in lic, x.Buf, x.Ev);
                // 生涯フラグ（単調・I-7f）
                Company co = s.CompaniesArr[c];
                if (!co.EverHeldLicense) { co.EverHeldLicense = true; s.CompaniesArr[c] = co; }
            }
        }

        // ── T8: 免許・制裁・裁定・独禁・ロビイング・選挙・オークション（33 第 8〜14 段）─
        // **複合体は殻の一部**（免許年次料の実体は `T8a_AnnualLicenseFees` へ抽出。
        // 呼び出し位置・実行順序は一切変えない）。
        public static void T8_LicensingAuction(TickCtx x)
        {
            var s = x.S;
            T8a_AnnualLicenseFees(x);

            Politics.PoliticsParams lobbyP = Politics.PoliticsStep.Params;
            long lRulingPpm = Law.Scale.FxToPpm(Politics.LobbyEffect.RulingDelta(s, s.Tick, lobbyP));
            long lMergerPpm = Law.Scale.FxToPpm(Politics.LobbyEngine.DueMergerDelta(s, s.Tick, lobbyP));
            Law.LawModule.StepT8(s, Law.LawModule.ParamsFor(s.Difficulty), x.Buf, x.Ev, lRulingPpm, lMergerPpm);

            Politics.PoliticsStep.T8WithLobbyTick(x);
            // オークションのロット（高々 5）
            for (int i = 0; i < s.ActiveLots.Count; i++) { Lot lot = s.ActiveLots[i]; s.ActiveLots[i] = lot; }

            // ── 段 14 オークション（33 §11.2 の第 8〜14 段の**最後**。40-03 §2.2）──────
            // オークションが免許義務・制裁より後にあるため、当ティックに発行された免許は
            // 当ティックの義務判定・制裁判定の対象にならない（40-03 §2.2）。
            // unityroom 版は競りを開かないが、免許の更新審査（LIC-7・AuctionEngine.Step の先頭）は回す（始まりの免許は tick 40＝37 期に満了する・Opus のレビュー P1）
            if (Governance.ShortTerm.AuctionsClosed(s))
            {
                Politics.LicenseRenewalCycle.Step(s, Politics.AuctionParams.Default, x.Buf, x.Ev);
                return;
            }
            Politics.AuctionLotSupply.Step(s, Politics.AuctionParams.Default, x.Ev);   // 40-03 §3.9（Announce の前）
            Politics.AuctionEngine.Step(s, Politics.AuctionParams.Default, x.Buf, x.Ev);
        }

        // ── T9: 営業費用・非現金仕訳（維持費・減価償却・のれん償却）。210 セル ──
        public static void T9_OpexNonCash(TickCtx x)
        {
            var s = x.S;
            // 維持費 P-03（S2）・広告費 P-04（S2）・その他営業費用 P-05（S2）・
            // USO 基金拠出 P-23（**S7**）・減価償却 P-06 / A-04（非現金）
            Economy.BusinessEconomy.OperatingCostsAndDepreciation(s, x.Buf, x.RevenueThisTick);

            for (int c = 0; c < Dim.Companies; c++)
            {
                if (!s.CompaniesArr[c].Active) continue;
                int gwIdx = WorldState.IdxCA(c, AccountInfo.Index(Account.A12_Goodwill));
                if (s.Accounts[gwIdx].Raw > 0)
                {
                    Money amort = GoodwillAmortization(s.Accounts[gwIdx],
                        -s.Accounts[WorldState.IdxCA(c, AccountInfo.Index(Account.A13_GoodwillAccumAmort))]);
                    if (amort.Raw > 0)
                        Economy.EconomyLedger.PostNonCash(x.Buf, new EntityId(c + 1),
                            Account.P22_GoodwillAmortization, Account.A13_GoodwillAccumAmort, amort);
                }
            }
        }

        /// <summary>
        /// 当ティックののれん償却額（T_gw = 40。balance-sheet.md §8.7）。⌊G/40⌋ を 39 回、40 回目に残余の全部で、40 ティックで簿価が厳密に 0。
        /// 回数は累計 ÷ ⌊G/40⌋ から読む（状態を足さない）。2 件目の M&amp;A で G が増えると回数の読みがずれる（M&amp;A の入口が画面に無い間は起きない）。
        /// </summary>
        public static Money GoodwillAmortization(Money cost, Money accum)
        {
            Money remaining = cost - accum;
            if (remaining.Raw <= 0) return Money.Zero;
            Money amort = Round.Floor(cost, 1, GameConstants.TGw);
            if (amort.Raw <= 0 || accum.Raw / amort.Raw >= GameConstants.TGw - 1 || amort > remaining)
                return remaining;
            return amort;
        }

        // ── T10: 資金調達・格付・利払（7 社）。記帳あり（S3・F2）──────────────
        public static void T10_Funding(TickCtx x)
        {
            var s = x.S;
            Economy.MacroRates rates = Economy.MacroRates.Compute(s);

            Economy.BusinessEconomy.InterestExpense(s, x.Buf, rates);
            // 国債の受取利息・満期償還 F6（31 §9.1）
            Economy.BusinessEconomy.GovernmentBonds(s, x.Buf, rates);

            Economy.LoanAmortization.RepayDueInstallments(s, x.Buf);

            for (int c = 0; c < Dim.Companies; c++)
            {
                if (!s.CompaniesArr[c].Active) continue;
                s.Undrawn[c] = Economy.BusinessEconomy.AvailableBorrowing(s, c, rates);
            }

            for (int c = 0; c < Dim.Companies; c++)
            {
                if (!s.CompaniesArr[c].Active) continue;
                s.RatingArr[c] = Economy.CreditRating.Compute(s, c);
            }

            // ── #109 credit_streak（A-07「投資適格」用。Phase C⑦・判定記録 101）─────────
            // プレイヤー専用。格付が確定した直後（本ループの直後）に連続ティック数を更新する
            // ——`Rating` は良いほど数値が小さい（`AAA=0 … A=2 …`）ため「A 以上」は `<= Rating.A`。
            if ((int)s.RatingArr[0] <= (int)Rating.A) s.CreditStreak++;
            else s.CreditStreak = 0;

        }

        // ── T11: 法人税（31 §8.1 S8）。記帳あり ────────────────────────────
        public static void T11_CorporateTax(TickCtx x)
        {
            Economy.BusinessEconomy.AccumulatePl(x.Buf, x.PlScratch);
            Economy.BusinessEconomy.CorporateTax(x.S, x.Buf, x.PlScratch);
        }

        // 自社の倒産の数え（economy.md §6.1「自社の倒産」）: 当ティックの現金の移動を済ませた現金が、借入枠を全部使っても負なら数える。
        // 自社は命令なしには借りず（数えるときだけ借りたとみなす）、退出も清算もしない（終わりは画面と通しの側が BankruptcyStreak で決める）
        private static void PlayerStarvation(TickCtx x)
        {
            var s = x.S;
            const int c = 0;
            if (!s.CompaniesArr[c].Active) return;
            Money cashNow = s.Cash[c];
            for (int i = 0; i < x.Buf.Count; i++)
            {
                ref readonly JournalEntry je = ref x.Buf.At(i);
                if (je.Company.Value - 1 == c && je.Account == Account.A01_Cash) cashNow += je.Amount;
            }
            Money room = Money.Min(s.Undrawn[c], Economy.BusinessEconomy.AvailableBorrowing(s, c, Economy.MacroRates.Compute(s)));
            bool starved = cashNow.Raw + room.Raw < 0;   // room は 0 以上（Undrawn と AvailableBorrowing の小さい方）
            s.NegStreak[c] = starved ? s.NegStreak[c] + 1 : 0;
        }


        // ── T12: AI の倒産判定・退出（33 第 15 段。EXT-1）。記帳あり（清算）───────
        // プレイヤーの保有株の全損（A-10・P-14）と Hold の片付けは、発行体別の取得原価の欄が無いので先送り DEFER(D-39)
        // （V_floor は PriceFormation.VHatPub の下限で守る・stock-market.md §5.6.1）
        // 倒産の連続の期数（AI の退出と自社の倒産で同じ・economy.md §6.1・FR-899 の対称）
        public const int BankruptcyStreak = 2;

        public static void T12_AiBankruptcy(TickCtx x)
        {
            var s = x.S;
            PlayerStarvation(x);
            for (int c = 1; c < Dim.Companies; c++)   // c = 0 はプレイヤー
            {
                if (!s.CompaniesArr[c].Active) continue;
                // 現金が負なら、既存の借入枠の内でその分を借りる（F2・負債・返済予定は ApplyLoan。economy.md:1329 の F2・PL 裁定 answer-cash2 の W1 の 3）。
                // 借りないと、枠があるのに無利子の現金マイナスが残り、枠が尽きたところで退出していた
                // 枠は飢餓の判定と同じ未使用枠（Undrawn）でも頭打ちにする（枠 0 で倒産する会社に貸さない・FR-899）。
                // 現金は当ティックの現金移動が済んだ残高で見る（s.Cash は T15 でしか動かない。tick-order.md:113・PL 裁定 answer-rest の 1。
                // 期首の現金で見ていた頃は、落札の翌期の建設の頭金で負になっても枠が残る期に借りず、次の期に枠 0 で退出していた）
                Money cashNow = s.Cash[c];
                for (int i = 0; i < x.Buf.Count; i++)
                {
                    ref readonly JournalEntry je = ref x.Buf.At(i);
                    if (je.Company.Value - 1 == c && je.Account == Account.A01_Cash) cashNow += je.Amount;
                }
                if (cashNow.Raw < 0)
                {
                    Money room = Money.Min(s.Undrawn[c], Economy.BusinessEconomy.AvailableBorrowing(s, c, Economy.MacroRates.Compute(s)));
                    Money draw = Money.Min(new Money(-cashNow.Raw), room);
                    if (draw.Raw > 0)
                    {
                        Economy.BusinessEconomy.ApplyLoan(s, x.Buf, c, draw, isRepay: false);
                        cashNow += draw;
                    }
                }
                bool starved = cashNow.Raw < 0 && s.Undrawn[c].Raw == 0;
                s.NegStreak[c] = starved ? s.NegStreak[c] + 1 : 0;
                if (s.NegStreak[c] >= BankruptcyStreak)
                {
                    Company co = s.CompaniesArr[c];
                    co.Active = false;
                    co.Listed = false;
                    s.CompaniesArr[c] = co;   // 生涯フラグは戻さない（I-7f）

                    s.PHat[c] = Money.Zero;

                    Market.TradingShortSwing.DiscardIssuer(s, co.Id);

                    Law.LicenseBankruptcyExit.ReturnAll(s, co.Id, x.Buf, x.Ev);

                    // KI-045: 最小の清算記帳。現金以外の資産・負債・E-01 をゼロ化し
                    // （MergerSettlement.IsAssetOrLiability／IsEquity と同型。非現金・fs=null）、
                    // E-02 は現金残高の符号反転を引き受ける（現金自体は据え置く。KI-1320 で報告）。
                    // **`s.Accounts` は T15 まで未反映**（T15 のみが残高を動かす）ため、T1〜T11 が
                    // 当ティック中に `x.Buf` へ積んだ同社宛の仕訳を足し込んだ「見なし現在残高」で判定する
                    // （そうしないと T9 減価償却など同ティック内の未反映分だけゼロ化を取り逃し、
                    // FS-6 のような会計別の恒等式が破れる）。
                    {
                        var live = new Money[Dim.Accounts];
                        for (int a = 0; a < Dim.Accounts; a++) live[a] = s.Accounts[WorldState.IdxCA(c, a)];
                        for (int i = 0; i < x.Buf.Count; i++)
                        {
                            ref readonly JournalEntry pending = ref x.Buf.At(i);
                            if (pending.Company.Value - 1 != c) continue;
                            live[AccountInfo.Index(pending.Account)] += pending.Amount;
                        }

                        int iCash = AccountInfo.Index(Account.A01_Cash);
                        int iCashRestricted = AccountInfo.Index(Account.A02_RestrictedCashBidBond);
                        int iE02 = AccountInfo.Index(Account.E02_RetainedEarnings);
                        Money cashBal = live[iCash] + live[iCashRestricted];
                        Money oldE02 = live[iE02];

                        // T15 の「決算振替」は Active を見ず全社に効くため、当ティックに残る
                        // P 勘定（非現金の損益。T9 減価償却・T10 利払い等）は本段が何もしなくても
                        // 後で E-02 へ合算される。ここで E-02 を決め切ると二重に動くため、
                        // その合算ぶんを先取りして差し引いておく。
                        Money plSum = Money.Zero;
                        for (int a = 0; a < Dim.Accounts; a++)
                        {
                            Account plAcct = AccountInfo.All[a];
                            if (!IsPlAccount(plAcct) || plAcct == Account.P08_OperatingIncome
                                                      || plAcct == Account.P20_NetIncome) continue;
                            plSum += live[a];
                        }

                        for (int a = 0; a < Dim.Accounts; a++)
                        {
                            Account acct = AccountInfo.All[a];
                            if (acct == Account.E02_RetainedEarnings) continue;   // 下で残差として確定
                            if (AccountInfo.IsCashAccount(acct)) continue;         // 現金は据え置く
                            bool zeroOut = Market.MergerSettlement.IsAssetOrLiability(acct)
                                        || Market.MergerSettlement.IsEquity(acct);
                            if (!zeroOut) continue;
                            Money bal = live[a];
                            if (bal.Raw == 0) continue;
                            Ledger.Ledger.Post(x.Buf, new JournalEntry(co.Id, acct, -bal, null), -1);
                        }

                        Money newE02 = new Money(-cashBal.Raw) - plSum;
                        Money deltaE02 = newE02 - oldE02;
                        if (deltaE02.Raw != 0)
                        {
                            Ledger.Ledger.Post(x.Buf, new JournalEntry(co.Id, Account.E02_RetainedEarnings, deltaE02, null), -1);
                            x.EquityWriteOffThisTick += deltaE02;
                            x.EquityWriteOffByCompany[c] += deltaE02;
                        }
                    }

                    // KI-1310/1328: 鏡像は T15 が同期しない（現金鏡像は KI-1320 待ち）。
                    s.Debt[c] = Money.Zero;
                    for (int k = 0; k < Dim.DebtScheduleLen; k++) s.DebtSchedule[c * Dim.DebtScheduleLen + k] = Money.Zero;
                    s.Bonds[c].Clear();
                    s.Undrawn[c] = Money.Zero;
                    s.InitialCreditRemaining[c] = Money.Zero;
                    s.LeaseRent[c] = Money.Zero;
                    s.TaxYtd[c] = Money.Zero;
                    s.TaxLossCarry[c] = Money.Zero;
                }
            }

            for (int band = 0; band < Dim.Bands; band++)
            {
                int? t12Gen = Politics.AuctionCalendar.NormalLotGenOf(s, band);   // KI-1493: 走査を 1 本に集約
                if (!t12Gen.HasValue) continue;   // KI-1492: 開放ロットが無い帯域は適格数の再適用をスキップ

                int before = Politics.AuctionAnnounce.CountLots(s, band)
                           - Politics.AuctionAnnounce.CountSetAsideLots(s, band);   // Normalのみ
                Politics.AuctionAnnounce.EnforceInvLotOnSupply(s, band, t12Gen.Value);
                int after = Politics.AuctionAnnounce.CountLots(s, band)
                          - Politics.AuctionAnnounce.CountSetAsideLots(s, band);
                if (after < before)
                    x.Ev.Add(new Politics.AuctionEvent.AuctionUnsold(s.Tick, band, PoolKind.Normal, before - after));
            }
        }

        // ── T13: 株式市場の自動執行（仕訳のみ。残高反映は T15 に一本化）──────
        public static void T13_StockAutoExec(TickCtx x)
        {
            var s = x.S;

            long cBpsForGdpi = Market.PoolParams.Clamp(Economy.EconParams.FxToBps(s.C), -400, 400);
            s.GdpiPpm = Market.PoolEngine.GdpiNextPpm(s.GdpiPpm, cBpsForGdpi);
            x.GdpiStepCount++;                      // PL-2a の測点（本段が #102 の唯一の書き手）
            Market.PoolEngine.StepRefill(x, Market.PoolParams.Default, s.GdpiPpm);

            long disposedThisTick = Market.CapitalActions.ApplyStagedDisposal(
                s, x.Buf, s.Tick, in Market.TradingParams.Default, in Market.CapitalParams.Default,
                Market.CapitalActions.ConvexWalk, x.PoolBudget(Market.PoolParams.Default));
            x.TradeVolumeThisTick[Market.CapitalActions.PlayerSlot] += disposedThisTick;

            // ── ② IPO の上場（C-25 の後半。32 §11.4）──────────────────────────────────
            // **`#103 pool_hist` への追記より<u>前</u>に置く。**
            //   `PoolHistory.PoolK` は「追記前」の読み口であり `Pool^K_t` を
            //   `{Pool_{t−1}, Pool_{t−2}, Pool_{t−3}, Pool_{t−4}}` の平均として返す。
            //   **順序を入れ替えると同じ値を 2 回数える**（`Pool_{t−1}` が `s.Pool` とリングの両方に現れる）。
            // **記帳を伴うため T15 より前でなければならない**（40-01 §2.1.1［拘束的］）。
            Market.CapitalParams ipoCapital = Market.CapitalParams.Default;
            x.IpoListedThisTick = Market.IpoWiring.StepT13(
                x, Market.PoolHistory.PoolK(s),
                in ipoCapital, in Market.IpoParams.Default);

            // ── ③ プール残高履歴リングの追記（`Pool^K_t` の入力。32 §11.3）────────────────
            // **本リングへの書込点はここ 1 箇所だけである**（`tick mod 4` のスロットへ `Pool_{t−1}` を置く）。
            // 1 ティックにちょうど 1 回であることは `PL-9` が検査する。
            Market.PoolHistory.Append(s);
            x.PoolHistAppendCount++;

            // ── M4 (A) ショートスイングの確定（32 §7.3）────────────────────────
            // **「没収は当該ティックの末尾に確定する」**（32 §7.3）。記帳は T15 より前でなければならない。
            // fs = S7・科目 P-17。**A-11 の脚を持たない**（持つと没収額がプールへ逆流する）。
            Market.TradingShortSwing.SettleTick(
                s, x.Buf, new EntityId(1), s.Tick, in Market.TradingParams.Default);

            // ── M4 発行承認枠の失効（32 §9.3。未使用分は消滅・繰り越さない）────────
            // **可用性の判定は `CapitalAuthorization.StateAt`（ティックの関数）が持つ**ため、
            // 本呼び出しは状態の掃除であり、段の配置で境界がずれることはない。
            Market.CapitalAuthorization.Step(s, s.Tick, in Market.CapitalParams.Default);

            // ── M4 処分待ち株式の期限（FR-866。期限超過を上場廃止のトリガにしない）──
            Market.CapitalActions.ExtendDisposalDeadlineIfNeeded(s, s.Tick, in Market.CapitalParams.Default);

            // ── M4 取得量上限の窓を次ティックへ進める（32 §9.4）──────────────────
            // **ティックの末尾に<u>次</u>スロットを空ける。** 当スロットを空けると
            // 当ティックの取得数量が消え、**毎ティック上限いっぱいまで買い戻せてしまう**
            // （`M4TradingExploitTests.PositiveControl_WrongRingSlotCleared_QuadruplesTheBuybackRate`）。
            Market.CapitalActions.RollBuybackWindow(s, s.Tick, in Market.CapitalParams.Default);

            Market.FlowHistory.RollWindow(s, s.Tick);
        }

        // ── T14: ブラックアウト集合の再計算（33 第 16 段）。記帳なし ───────────
        public static void T14_Blackout(TickCtx x)
        {
            var s = x.S;
            for (int i = 0; i < Dim.BlackoutLen; i++) s.BlackoutSet[i] = false;
            if (!Governance.ShortTerm.AuctionsClosed(s))
                Politics.AuctionBlackout.Contribute(s.BlackoutSet, s);                    // 事象③ 決済（phase 19・臨時 6）
            if (!s.ShowcaseTermEnabled)
                Politics.ElectionBlackout.Contribute(s.BlackoutSet, s.Tick, Politics.PoliticsStep.Params);
            Politics.RegulatoryBlackout.Contribute(s.BlackoutSet, s);                     // 事象① 規制裁定（phase 0・4）
            Politics.AntitrustBlackout.Contribute(s.BlackoutSet, s);
            Politics.GenerationBlackout.Contribute(s.BlackoutSet, s);                     // 事象⑤ 技術世代交代の告知
        }

        // ── T15: 三表の確定（＝ LedgerBuffer の集計）。残高が動く唯一の段 ───────
        public static void T15_CloseStatements(TickCtx x)
        {
            var s = x.S;

            // 0) M&A 決済（`Law.Antitrust.SettleApproved`）による被取得社の利益剰余金消滅を
            //    I-4／I-4c の加算項として計上する（配当と同型。判定記録 93 §4）。
            //    `MergerSettled` は T1（受諾）または T8（無条件許可の即時決済）で発火済みで、
            //    このティックの `x.Ev` に既に載っている。
            foreach (GameEvent gev in x.Ev.Items)
            {
                if (gev is Law.LawEvent.MergerSettled ms)
                {
                    x.EquityWriteOffThisTick += ms.RetainedEarningsWrittenOff;
                    int tc = ms.Target.Value - 1;
                    if (tc >= 0 && tc < Dim.Companies) x.EquityWriteOffByCompany[tc] += ms.RetainedEarningsWrittenOff;
                }
            }

            // 1) 仕訳を勘定へ集計（借方正の符号規約）
            //    **A-11（プール現金）は EntityId.None にしか立たない。**会社 ID 付きの A-11 は
            //    その会社の I-1 を汚すため受け付けない（42 §7.4 A-11 行）。
            for (int i = 0; i < x.Buf.Count; i++)
            {
                ref readonly JournalEntry e = ref x.Buf.At(i);
                int c = e.Company.Value - 1;

                if (e.Account == Account.A11_AiInvestorPoolCash)
                {
                    if (c >= 0)
                        throw new InvalidOperationException(
                            "A-11（プール現金）の仕訳に会社 ID が付いている（プールは会社ではない。42 §7.4）");
                    s.Pool += e.Amount;
                    continue;
                }

                if (c < 0 || c >= Dim.Companies) continue;
                s.Accounts[WorldState.IdxCA(c, AccountInfo.Index(e.Account))] += e.Amount;
                if (e.Account == Account.A01_Cash) s.Cash[c] += e.Amount;
                else if (e.Account == Account.A02_RestrictedCashBidBond) s.BidBondLocked[c] += e.Amount;
            }

            // 2) CF 三区分（I-3）。非 XFER の現金仕訳のみを分類する。
            //    XFER（A-01 ↔ A-02 の振替）は現金合計を動かさないため三区分に算入しない。
            //    **プール（EntityId.None）は cf_acc に枠が無いため ctx.PoolCf へ分ける**（D-10）。
            for (int i = 0; i < s.CfAcc.Length; i++) s.CfAcc[i] = Money.Zero;
            for (int i = 0; i < x.Buf.Count; i++)
            {
                ref readonly JournalEntry e = ref x.Buf.At(i);
                if (!AccountInfo.IsCashAccount(e.Account)) continue;
                if (e.Fs is null || e.Fs == FsCode.XFER) continue;
                int sec = x.Buf.SectionAt(i);
                if (sec < 0 || sec >= Dim.CfSections) sec = CfSection(e.Fs.Value);   // 旧経路の後方互換
                int cc = e.Company.Value - 1;
                if (cc < 0 || cc >= Dim.Companies) x.PoolCf[sec] += e.Amount;
                else s.CfAcc[cc * Dim.CfSections + sec] += e.Amount;
            }

            // 3) 当期累計 P/L（#30 pl_acc）を当ティックの仕訳から確定させる（借方正）。
            Economy.BusinessEconomy.AccumulatePl(x.Buf, s.PlAcc);

            // 4) 営業利益 P-08 と当期純利益 P-20（42 §7.5.1 が正本の分解）。
            Money netIncome = Money.Zero;
            for (int c = 0; c < Dim.Companies; c++)
            {
                var pl = new ReadOnlySpan<Money>(s.PlAcc, c * Dim.PlItems, Dim.PlItems);
                Money ebit = Economy.ChartOfAccounts.OperatingIncome(pl);
                Money ni = Economy.ChartOfAccounts.NetIncome(pl);
                x.OperatingIncomeByCompany[c] = ebit;
                x.NetIncomeByCompany[c] = ni;
                netIncome += ni;

                // 決算振替: P 勘定を E-02 へ closing（借方正のまま加算すれば貸方残が増える）
                for (int a = 0; a < Dim.Accounts; a++)
                {
                    Account acct = AccountInfo.All[a];
                    if (!IsPlAccount(acct) || acct == Account.P08_OperatingIncome || acct == Account.P20_NetIncome) continue;
                    int idx = WorldState.IdxCA(c, a);
                    Money bal = s.Accounts[idx];
                    if (bal.Raw == 0) continue;
                    s.Accounts[idx] = Money.Zero;
                    s.Accounts[WorldState.IdxCA(c, AccountInfo.Index(Account.E02_RetainedEarnings))] += bal;
                }

                // #32 retained は E-02 の残高から一意に導く（二重管理を作らない）。
                // 借方正では E-02 は貸方残＝負なので符号を反転する。
                // これにより Δretained ＝ NI − 配当 が構成上成立する（I-4。会社別にも成立）。
                s.Retained[c] = -s.Accounts[WorldState.IdxCA(c, AccountInfo.Index(Account.E02_RetainedEarnings))];
                // #33 equity_paid も同様に E-01 から導く
                s.EquityPaid[c] = -s.Accounts[WorldState.IdxCA(c, AccountInfo.Index(Account.E01_PaidInCapital))];
            }
            x.NetIncomeThisTick = netIncome;

            // 5) 累積値とフラグの更新（40-01 §3.3。**累積 → 判定** の順）。
            //    **EBIT は営業利益 P-08 である**。
            for (int c = 0; c < Dim.Companies; c++)
            {
                Money ocf = s.CfAcc[c * Dim.CfSections + Economy.CfSectionId.Operating];
                Money ebit = x.OperatingIncomeByCompany[c];
                s.CumOcf[c] += ocf;
                s.CumEbit[c] += ebit;
                if (!s.EverPositiveOcf[c] && s.CumOcf[c] > Money.Zero) s.EverPositiveOcf[c] = true;
                if (!s.EverPositiveEbit[c] && s.CumEbit[c] > Money.Zero) s.EverPositiveEbit[c] = true;
                // #38 ebit_ma4 は**当ティックの EBIT** のリング（D_max^B の入力。42 §1.4 #44b）
                s.EbitMa4[c * Dim.EbitMa4Len + (s.Tick.Value % Dim.EbitMa4Len)] = ebit;
                s.OcfMa4[c * Dim.EbitMa4Len + (s.Tick.Value % Dim.EbitMa4Len)] = ocf;
                s.IcfMa4[c * Dim.EbitMa4Len + (s.Tick.Value % Dim.EbitMa4Len)] = s.CfAcc[c * Dim.CfSections + Economy.CfSectionId.Investing];
                s.SubsHist9[c * Dim.SubsHistLen + (s.Tick.Value % Dim.SubsHistLen)] = Economy.BusinessEconomy.SubscriberTotal(s, c);
            }

            // 6) 当ティックの仕訳列を状態へ移す（#29。I-5・I-6 の検査対象）
            s.FsLedgerTick.Clear();
            for (int i = 0; i < x.Buf.Count; i++) s.FsLedgerTick.Add(x.Buf.At(i));
        }

        // ── T16: 株式市場の価格形成（三表確定の後。記帳なし）───────────────
        public static void T16_PriceFormation(TickCtx x)
        {
            var s = x.S;
            x.PriceFormedThisTick = true;

            int ipoSlot = x.IpoListedThisTick ? Market.IpoWiring.PlayerSlotOf(s) : -1;
            Money ipoInitialPHat = ipoSlot >= 0 ? s.PHat[ipoSlot] : Money.Zero;

            for (int c = 0; c < Dim.Companies; c++)
            {
                if (!s.CompaniesArr[c].Listed || !s.CompaniesArr[c].Active) continue;
                // DCF（H_fc = 20 期）の骨格
                Money v = Money.Zero;
                Money baseCf = s.CumOcf[c];
                for (int h = 1; h <= GameConstants.HFc; h++)
                    v += Round.Floor(baseCf, 100, 100L + h * 5L);
                // 微細構造ノイズ ξ_t（Microstructure: 絶対ティック／発行体／0）
                ulong u = Rng.Rng.Draw((ulong)s.MasterSeed, StreamId.Microstructure, s.Tick.Value, c + 1, 0, 0, 0);
                long xi = (long)(u % 25UL) - 12;
                long praw = (v.Raw >> 10) + xi;
                if (praw < 1) praw = 1;
                Money pnew = new Money(praw);
                s.PHat[c] = pnew;
                int head = s.PriceHistHead[c];
                s.PriceHistPrice[c * Dim.RingLen + head] = pnew;
                s.PriceHistVol[c * Dim.RingLen + head] = x.TradeVolumeThisTick[c];
                s.PriceHistHead[c] = (head + 1) % Dim.RingLen;
            }

            // ── M4（価格形成担当）─────────────────────────────────────────
            // 上の DCF の骨格の #46 P̂ への書込は本呼び出しが 32 §3.3 の式（P̂ = V̂^pub·e^m）で上書きする。ティック終了時点の P̂ を決めるのはこれだけ（V-M5e）
            Market.PriceFormation.StepT16(s);

            // KI-085: `#47 price_hist` の当ティック分を StepT16 確定値へ書き戻す（IPO 分岐と同型）。
            for (int c = 0; c < Dim.Companies; c++)
            {
                if (!s.CompaniesArr[c].Listed || !s.CompaniesArr[c].Active) continue;
                int last = (s.PriceHistHead[c] - 1 + Dim.RingLen) % Dim.RingLen;
                s.PriceHistPrice[c * Dim.RingLen + last] = s.PHat[c];
            }

            // 上場ティックの `P̂_0`（＝ `V̂^pub_0`）を戻す。`#47 price_hist` の当ティック分も同値に揃える
            // （`R_t` の K=4 VWAP に DCF 骨格の値が混ざらないようにする）。
            if (ipoSlot >= 0 && ipoInitialPHat.Raw > 0)
            {
                s.PHat[ipoSlot] = ipoInitialPHat;
                int last = (s.PriceHistHead[ipoSlot] - 1 + Dim.RingLen) % Dim.RingLen;
                s.PriceHistPrice[ipoSlot * Dim.RingLen + last] = ipoInitialPHat;
            }
        }

        // ── T17: 履歴リングの更新（35 §9.1b）─────────────────────────────
        public static void T17_HistoryRing(TickCtx x)
        {
            var s = x.S;
            // #86 `hist_head` の方式［**M2 の選択。41 §10 #6**］: **導出方式**（`hist_head = tick mod 20`）。
            // フィールドは直列化目録の都合で保持するが、値は導出式からのみ書く（二重管理を作らない）。
            int head = Economy.Sr.HeadForTick(s.Tick);

            // T15 の**確定値**を書く（contracts/statement-close §2 の消費側義務）。
            // 系列は **プレイヤー（#0）** のもの（hist は会社次元を持たない。D-8）。
            var rates = Economy.MacroRates.Compute(s);
            var pl0 = new ReadOnlySpan<Money>(s.PlAcc, 0, Dim.PlItems);

            Economy.Sr.Write(s, Economy.Sr.C1_Cash, s.Cash[0].Raw);
            Economy.Sr.Write(s, Economy.Sr.C2_Rating, (long)s.RatingArr[0]);
            Economy.Sr.Write(s, Economy.Sr.C3_Spread, rates.SpreadBps(s, 0));
            Economy.Sr.Write(s, Economy.Sr.C4_EquityRatio, Economy.BusinessEconomy.EquityRatio(s, 0)?.Raw ?? 0L);
            Economy.Sr.Write(s, Economy.Sr.C5_Icr, Economy.BusinessEconomy.Icr(s, 0)?.Raw ?? 0L);
            // SR-C6 営業費用（WC_min の基数）。科目集合の正本は 42 §7.7。
            Economy.Sr.Write(s, Economy.Sr.C6_OperatingExpense, Economy.ChartOfAccounts.WcMinBase(pl0).Raw);
            Economy.Sr.Write(s, Economy.Sr.C7_Revenue, x.RevenueThisTick[0].Raw);
            Economy.Sr.Write(s, Economy.Sr.C8_OperatingIncome, x.OperatingIncomeByCompany[0].Raw);
            Economy.Sr.Write(s, Economy.Sr.C9_OperatingCf, s.CfAcc[0 * Dim.CfSections + Economy.CfSectionId.Operating].Raw);
            Economy.Sr.Write(s, Economy.Sr.C10_InvestingCf, s.CfAcc[0 * Dim.CfSections + Economy.CfSectionId.Investing].Raw);

            Economy.Sr.Write(s, Economy.Sr.E1_Rf, rates.RfBps);
            Economy.Sr.Write(s, Economy.Sr.E2_Erp, rates.ErpBps);
            Economy.Sr.Write(s, Economy.Sr.E3_Re, rates.ReBps);
            Economy.Sr.Write(s, Economy.Sr.E4_Rb, rates.BorrowRateBps(s, 0));
            Economy.Sr.Write(s, Economy.Sr.E5_C, Economy.EconParams.FxToBps(s.C));
            Economy.Sr.Write(s, Economy.Sr.E6_Pi, Economy.EconParams.FxToBps(s.Pi));

            for (int i = 0; i < Dim.Opinion; i++)
                Economy.Sr.Write(s, Economy.Sr.F1 + i, s.Opinion[i].Raw);

            for (int m = 0; m < Dim.Markets; m++)
                Economy.Sr.Write(s, Economy.Sr.B1 + m, Economy.QualityIndex.MarketQuality(s, m).Raw);
            Economy.Sr.Write(s, Economy.Sr.B1n, Economy.QualityIndex.NationalPopWeightedQuality(s).Raw);

            {
                long natNetAdd = 0, natSelfSubN = 0, natAllSubN = 0;
                Int128 churnAcc = Int128.Zero; long churnWeight = 0;   // A2n: 自社加入者数加重平均
                for (int m = 0; m < Dim.Markets; m++)
                {
                    for (int g = 0; g < Dim.Segments; g++)
                    {
                        int sid = m * Dim.Segments + g;
                        int k = WorldState.IdxCMS(0, m, g);
                        long selfSubN = s.SubN[k];

                        // A2: 解約率（自社。#15 churn_acc をそのまま書く。既にFx値）
                        Fx churn = s.ChurnAcc[k];
                        Economy.Sr.Write(s, Economy.Sr.A2 + sid, churn.Raw);
                        churnAcc += (Int128)churn.Raw * selfSubN;
                        churnWeight += selfSubN;

                        // A3: 純増数（自社。期首SubNとの差分。`x.OpeningSubN`はT0で採取済み）
                        long netAdd = selfSubN - x.OpeningSubN[sid];
                        Economy.Sr.Write(s, Economy.Sr.A3 + sid, netAdd);
                        natNetAdd += netAdd;

                        long segTotal = 0;
                        for (int c = 0; c < Dim.Companies; c++)
                            if (s.CompaniesArr[c].Active) segTotal += s.SubN[WorldState.IdxCMS(c, m, g)];
                        Fx share = segTotal > 0 ? Fx.Div(Fx.FromInt(selfSubN), Fx.FromInt(segTotal), Rounding.Floor) : Fx.Zero;
                        Economy.Sr.Write(s, Economy.Sr.A4 + sid, share.Raw);

                        natSelfSubN += selfSubN;
                        natAllSubN += segTotal;
                    }
                }
                Economy.Sr.Write(s, Economy.Sr.A2n,
                    churnWeight > 0 ? DivRound.NarrowToInt64(DivRound.Div(churnAcc, (Int128)churnWeight, Rounding.Floor), "Sr.A2n") : 0);
                Economy.Sr.Write(s, Economy.Sr.A3n, natNetAdd);
                Economy.Sr.Write(s, Economy.Sr.A4n,
                    (natAllSubN > 0 ? Fx.Div(Fx.FromInt(natSelfSubN), Fx.FromInt(natAllSubN), Rounding.Floor) : Fx.Zero).Raw);
            }

            Economy.IndustryAggregate.WriteCapex(s, x.IndustryCapexThisTick);

            // 群 A（加入者）・G（規制寄与）・H（弾力性）は引き続き待ち。
            // **書込段は本段に置き終えている**（引き渡し #24 の HS-1）。
            s.HistHead = head;
            // 委任執行ログ（長さ 8・書込位置は tick mod 8 から導出。`G-1`／`G-2`。判定記録 98）。
            s.DelegationLog[s.Tick.Value % Dim.DelegationLogLen] = ResolveDelegationExec(x);

            CampaignJudgment.EvaluateAndRecord(x);

            WriteEventLog(x);
            WriteCommandLog(x);

            if (s.Tick.Value % 4 == 0)
                Economy.EndingSeries.WriteAnnualSample(s);
        }

        /// <summary>`#121 event_log` への当ティック分の書込（`EventCatalog.Encode` のホワイトリスト
        /// で絞る）。書込位置は `EventLogSeq % Dim.EventLogLen`。</summary>
        private static void WriteEventLog(TickCtx x)
        {
            var s = x.S;
            IReadOnlyList<GameEvent> events = x.Ev.Items;
            for (int i = 0; i < events.Count; i++)
            {
                if (!EventCatalog.Encode(s, events[i], out LogEntry entry)) continue;
                entry.Tick = s.Tick;
                s.EventLog[s.EventLogSeq % Dim.EventLogLen] = entry;
                s.EventLogSeq++;
            }
        }

        /// <summary>`#122 command_log` への当ティック分の書込。**受理された手動コマンドのみ**
        /// （棄却・委任計画分は除外。`ResolveDelegationExec` と同じ末尾一致判定を用いる）。</summary>
        private static void WriteCommandLog(TickCtx x)
        {
            var s = x.S;
            bool hasTail = TryGetDelegationTailStart(x, out int tailStart);
            for (int i = 0; i < x.Commands.Count; i++)
            {
                if (hasTail && i >= tailStart) continue;   // 委任計画分は除外（#91 と重複させない）

                bool rejected = false;
                for (int r = 0; r < x.Rejected.Count; r++)
                    if (x.Rejected[r].CommandIndex == i) { rejected = true; break; }
                if (rejected) continue;

                ICommand cmd = x.Commands[i];
                // `26 AdvanceTick`／`28 SaveOrLoadGame` は行動列に含まれない契約
                // （`commands-events.md` §1.1.3）——到達しないはずだが念のため明示的に除外する。
                if (cmd.CommandId == 26 || cmd.CommandId == 28) continue;

                LogEntry entry = EventCatalog.EncodeCommand(s, cmd);
                entry.Tick = s.Tick;
                s.CommandLog[s.CommandLogSeq % Dim.CommandLogLen] = entry;
                s.CommandLogSeq++;
            }
        }

        /// <summary>`ResolveDelegationExec`（本ファイル下方）と同じ末尾一致判定を独立に行う
        /// （`#122` は委任計画分を除外するため。ロジックの複製は意図的——`ResolveDelegationExec`
        /// 自身は既存の委任ログ・関連テストへの影響を避けるため触らない）。</summary>
        private static bool TryGetDelegationTailStart(TickCtx x, out int tailStart)
        {
            IReadOnlyList<Delegation.DelegationAction> plan = x.DelegationPlan;
            if (plan.Count > 0 && x.Commands.Count >= plan.Count)
            {
                int start = x.Commands.Count - plan.Count;
                bool tailMatches = true;
                for (int k = 0; k < plan.Count; k++)
                    if (!x.Commands[start + k].Equals(plan[k].Command)) { tailMatches = false; break; }
                if (tailMatches) { tailStart = start; return true; }
            }
            tailStart = -1;
            return false;
        }

        private static DelegationExec ResolveDelegationExec(TickCtx x)
        {
            IReadOnlyList<Delegation.DelegationAction> plan = x.DelegationPlan;
            if (plan.Count > 0 && x.Commands.Count >= plan.Count)
            {
                int tailStart = x.Commands.Count - plan.Count;
                bool tailMatches = true;
                for (int k = 0; k < plan.Count; k++)
                    if (!x.Commands[tailStart + k].Equals(plan[k].Command)) { tailMatches = false; break; }

                if (tailMatches)
                {
                    for (int k = 0; k < plan.Count; k++)
                    {
                        int idx = tailStart + k;
                        bool rejected = false;
                        for (int r = 0; r < x.Rejected.Count; r++)
                            if (x.Rejected[r].CommandIndex == idx) { rejected = true; break; }
                        if (rejected) continue;

                        Money amount = plan[k].Command switch
                        {
                            PlaceCapex pc => pc.Amount,
                            SetPlanPrice sp => sp.Price,
                            SetAdBudget ab => new Money(ab.RevenueBps),
                            DeclareDividend dd => dd.Amount,
                            TradeGovBond tb => tb.Amount,
                            SetWageIndex swi => new Money(swi.Index.Raw),
                            _ => Money.Zero,           // 到達しない（DelegationAction が型を閉じている）
                        };
                        return new DelegationExec
                        { Tick = x.S.Tick, Item = plan[k].Item,
                          CommandId = plan[k].Command.CommandId, Amount = amount };
                    }
                }
            }
            // 空番兵（`CommandId = 0`）。`I-7g` はこれを「未書込」として扱う（`Verify.cs`）。
            return new DelegationExec { Tick = x.S.Tick, Item = 0, CommandId = 0, Amount = Money.Zero };
        }

        // ── T18: 不変条件の検査（I-1〜I-6 ＋ I-7a〜I-7h）───────────────────
        public static void T18_Verify(TickCtx x)
        {
            // 実装は Carrier.Verification 側。Core は委譲点のみを持つ（R-4）。
            // すべての記帳と確定が済んだ状態で恒等式を評価する（40-01 §2.1 の順序根拠表）。
            // **フックは ctx が運ぶ**（可変のグローバルを持たない。判定記録 74）。
            x.VerificationHook?.Invoke(x);

            // 検査が済んでから時計を進める。
            AdvanceClock(x);
            x.Ev.Add(new GameEvent.TickAdvanced(x.S.Tick));
        }

        public static void AdvanceClock(TickCtx x)
        {
            x.S.Tick = new TickIndex(x.S.Tick.Value + 1);
            x.S.Phase = new Phase(x.S.Tick.Value % 20);
        }

        private static Action<TickCtx>? _defaultVerificationHook;

        /// <summary>
        /// 合成ルートが据えた既定の検証フック（読み取り専用）。
        /// リリース構成でも有効（NFR-012／013・34 §4.1 R-4）。
        /// </summary>
        public static Action<TickCtx>? DefaultVerificationHook => _defaultVerificationHook;

        /// <summary>
        /// **合成ルート専用**（`Carrier.Verification.Verify.Install`）。
        /// 同じフックでの再呼び出しは冪等。異なるフックでの上書きは**例外**。
        /// </summary>
        public static void InstallDefaultVerificationHook(Action<TickCtx> hook)
        {
            if (hook is null) throw new ArgumentNullException(nameof(hook));
            Action<TickCtx>? cur = _defaultVerificationHook;
            if (cur is null) { _defaultVerificationHook = hook; return; }
            if (!ReferenceEquals(cur, hook))
                throw new InvalidOperationException(
                    "既定の検証フックは一度しか据えられない（判定記録 74）。"
                    + "テストで別のフックを使うときは TickCtx.VerificationHook に載せること。");
        }

        // ── 補助 ────────────────────────────────────────────────────────
        public static Money CashTotal(WorldState s)
        {
            Money t = Money.Zero;
            for (int c = 0; c < Dim.Companies; c++) t += s.Cash[c] + s.BidBondLocked[c];
            return t + s.Pool;
        }

        public static bool IsPlAccount(Account a) => (int)a >= 41 && (int)a <= 63;

        /// <summary>
        /// 課税所得の骨格（借方正合計の符号反転）。課税所得は `Economy.ChartOfAccounts.NetIncome`
        /// （42 §7.5.1 の `P-20` 分解）で組むため、現在の呼び出し元は無い。
        /// </summary>
        public static Money PlSubtotal(WorldState s, int c) => -PlTotal(s, c);

        private static Money PlTotal(WorldState s, int c)
        {
            Money t = Money.Zero;
            for (int a = 0; a < Dim.Accounts; a++)
            {
                Account acct = AccountInfo.All[a];
                if (!IsPlAccount(acct) || acct == Account.P08_OperatingIncome || acct == Account.P20_NetIncome) continue;
                t += s.Accounts[WorldState.IdxCA(c, a)];
            }
            return t;
        }

        public static int CfSection(FsCode fs) => fs switch
        {
            FsCode.F1 or FsCode.S2 or FsCode.S6 or FsCode.S7 or FsCode.S8 or FsCode.S9 => Economy.CfSectionId.Operating,
            FsCode.F4 or FsCode.F5 or FsCode.F6 or FsCode.S1 or FsCode.S10 or FsCode.S11 => Economy.CfSectionId.Investing,
            _ => Economy.CfSectionId.Financing,
        };

        /// <summary>31 §2.1 #19: 発注額 P の 50/30/20% 分割。残余は最終期（t+2）。</summary>
        public static Money Installment(in CapexOrder o, TickIndex t)
        {
            int k = t.Value - o.OrderTick.Value;
            if (k < 0 || k > GameConstants.LCapex) return Money.Zero;
            Money a = o.Amount;
            Money i0 = Round.Floor(a, 50, 100);
            Money i1 = Round.Floor(a, 30, 100);
            return k switch { 0 => i0, 1 => i1, _ => a - i0 - i1 };
        }

        /// <summary>COMMIT_i は状態ではない。列から毎回再計算する（40-01 §3.2）。</summary>
        public static Money Commit(WorldState s, EntityId co)
        {
            Money sum = Money.Zero;
            for (int i = 0; i < s.CapexOrders.Count; i++)
            {
                CapexOrder o = s.CapexOrders[i];
                if (o.Company != co) continue;
                for (int k = s.Tick.Value - o.OrderTick.Value + 1; k <= GameConstants.LCapex; k++)
                    sum += Installment(in o, new TickIndex(o.OrderTick.Value + k));
            }
            return sum;
        }

        /// <summary>KI-1001: 当ティック分を含む未払残。下限を`Commit`より1早く取るだけの
        /// 同型ループ（REV-027重大1）。UIが「今この瞬間」表示するのはこちらで、`Commit`
        /// （当ティック分を除く）とは別の量——両者の差は当ティック分の分割額に一致する。</summary>
        public static Money CapexOutstanding(WorldState s, EntityId co)
        {
            Money sum = Money.Zero;
            for (int i = 0; i < s.CapexOrders.Count; i++)
            {
                CapexOrder o = s.CapexOrders[i];
                if (o.Company != co) continue;
                for (int k = s.Tick.Value - o.OrderTick.Value; k <= GameConstants.LCapex; k++)
                    sum += Installment(in o, new TickIndex(o.OrderTick.Value + k));
            }
            return sum;
        }

        /// <summary>
        /// CS-1／CS-2（31 §4.8-1）。CS-1 上限は cash を起点に独立評価する。
        /// FreeCash・C_i の出力を入力にしてはならない（40-01 §3.3.1［拘束的］・CHK-16）。
        /// </summary>
        public static Money CapexCap(WorldState s, EntityId co)
        {
            int c = co.Value - 1;
            if (c < 0 || c >= Dim.Companies) return Money.Zero;
            // 創業から始めた自社の立ち上げ期も CS-1 のまま。営業 CF が一度正になった直後に上限が営業 CF の 2 倍へ落ちると加入者 20 万人で網を建てられなかった（20261208-0bdcbdf0）。
            // 案の大きさは GovernanceBootstrap.RefreshBudgetGuides が立ち上げ期に絞る（ここを絞ると目安の 3 倍の網の案が実行で断られた）
            if (!s.EverPositiveOcf[c] || (c == 0 && Economy.FoundingStart.InLaunchGrace(s)))
                return s.Cash[c] + AvailableBorrowing(s, c) - Commit(s, co);   // CS-1
            // 通常規則: 前 4 ティック営業 CF 合計 × 2.0（42 §1.3 #38）
            Money cap = Ocf4TickSum(s, c) * Economy.EconParams.CapexCapMultiple;
            // 規則 CS-3（economy.md）: 自社の上限は法定の義務（免許の被覆・ユニバーサルサービスの最低被覆）に届く不足を、現金 − WC_min − 発注済みの内で下回らない
            if (c == 0)
            {
                Money duty = Money.Min(new Money(Governance.StarterTemplates.ComplianceNeed(s, stackalloc long[Dim.Markets])), s.Cash[c] - Politics.AuctionBidding.WcMin(s, c) - Commit(s, co));
                if (duty > cap) cap = duty;
            }
            return cap;
        }

        public static Money Ocf4TickSum(WorldState s, int c) => Economy.BusinessEconomy.Ocf4TickSum(s, c);

        /// <summary>31 §6.1 の借入枠 3 制約 − 既存有利子負債。r_b は [Derived]（s.Rb は存在しない）。</summary>
        public static Money AvailableBorrowing(WorldState s, int c)
            => Economy.BusinessEconomy.AvailableBorrowing(s, c, Economy.MacroRates.Compute(s));
    }

    /// <summary>免許の述語。正本は 40-03 §4.5b（本実装は接続点のみ）。</summary>
    public static class Licensing
    {
        /// <summary>
        /// 免許が status == Active かつ gen 一致かつ deployment_halted に無いこと。
        /// deployment_halted は sanction_step == 4 と同値（[Derived]。D-4003-18 ①）。
        /// 免許は帯域単位・全国 1 枚のため market の一致要件は無い（裁定 1）。market は呼び出し面のため受け取る。
        /// </summary>
        public static bool CanDeployGeneration(WorldState s, EntityId company, int gen, int market)
            => CanDeployGeneration(s, company, gen, market, Money.Zero);

        /// <summary>
        /// 当該世代の有効な免許を持つか（敷設停止の可否は問わない）。<see cref="CanDeployGeneration(WorldState, EntityId, int, int, Money)"/> が
        /// 偽のとき、これが真なら拒否の原因は敷設停止（第 4 段）、偽なら免許が無い。
        /// </summary>
        public static bool HasActiveLicenseForGeneration(WorldState s, EntityId company, int gen)
        {
            for (int i = 0; i < s.Licenses.Count; i++)
            {
                License lic = s.Licenses[i];
                if (lic.Holder == company && lic.Status == LicenseStatus.Active && lic.Gen == gen) return true;
            }
            return false;
        }

        public static bool CanDeployGeneration(WorldState s, EntityId company, int gen, int market,
                                               Money amount)
        {
            for (int i = 0; i < s.Licenses.Count; i++)
            {
                License lic = s.Licenses[i];
                if (lic.Holder != company) continue;
                if (lic.Status != LicenseStatus.Active) continue;
                if (lic.Gen != gen) continue;
                if (!Carrier.Core.Law.DeploymentHalt.PermitsDeploymentAmount(s, in lic, market, amount))
                    continue;
                return true;
            }
            return false;
        }
    }
}
