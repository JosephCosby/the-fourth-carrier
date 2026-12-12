using System;
using System.Collections.Generic;
using Carrier.Core.Commands;
using Carrier.Core.Model;

namespace Carrier.Core.Delegation
{
    /// <summary>
    /// **委任の既定方針パラメータ**（`docs/core/game-design.md` §8.2「固定方針パラメータ」）。`NewGameWorld.Create` が
    /// <see cref="Model.WorldState.DelegationParam"/> の初期値としてここから読む——**2 箇所で数値が
    /// 食い違わないよう、定数は 1 箇所にしか置かない**（判定記録 98 §2）。
    ///
    /// **項目 2・6（`π/400` 系）に対応する定数は無い** —— 改定率は毎ティック `s.Pi` から導くため、
    /// 固定パラメータを持たない（`DelegationParam[1]`／`[5]` は既定 `Fx.Zero` のまま未使用）。
    /// </summary>
    public static class DelegationDefaults
    {
        /// <summary>項目 1: 1 ティックあたり上限（保有簿価に対する比率。既定 5%）。</summary>
        public static readonly Fx CapexCapRatio = Fx.Div(Fx.FromInt(5), Fx.FromInt(100), Rounding.Nearest);
        /// <summary>項目 1: 更新閾値の経過年数（`a_half` ＝ 24 ティック。`balance-sheet.md` §1 行 40）。</summary>
        public const long RenewalAgeTicks = 24;
        /// <summary>項目 1: 更新閾値の稼働率（0.90。百分率）。</summary>
        public const long RenewalUtilizationPct = 90;
        /// <summary>項目 3: 広告・販売費（売上高比率。既定 4.0% ＝ `BusinessEconomy.AdBudgetDefaultBps`）。</summary>
        public static readonly Fx AdBudgetRatio = Fx.Div(Fx.FromInt(4), Fx.FromInt(100), Rounding.Nearest);
        /// <summary>項目 4: 配当性向（既定 30%）。</summary>
        public static readonly Fx DividendPayoutRatio = Fx.Div(Fx.FromInt(30), Fx.FromInt(100), Rounding.Nearest);
        /// <summary>項目 5: 国債への振替率（既定 50%）。</summary>
        public static readonly Fx GovBondTransferRatio = Fx.Div(Fx.FromInt(50), Fx.FromInt(100), Rounding.Nearest);
    }

    public readonly struct DelegationAction
    {
        /// <summary>許可 6 項目のうちどれか（0 始まり。0..5）。</summary>
        public readonly int Item;
        /// <summary>構築されたコマンド。型は上記 5 種のいずれかに限られる（本型の構築子が保証する）。</summary>
        public readonly ICommand Command;

        private DelegationAction(int item, ICommand command) { Item = item; Command = command; }

        public static DelegationAction For(int item, PlaceCapex c) => new(item, c);
        public static DelegationAction For(int item, SetPlanPrice c) => new(item, c);
        public static DelegationAction For(int item, SetAdBudget c) => new(item, c);
        public static DelegationAction For(int item, DeclareDividend c) => new(item, c);
        public static DelegationAction For(int item, TradeGovBond c) => new(item, c);
        public static DelegationAction For(int item, SetWageIndex c) => new(item, c);
    }

    public static class Delegation
    {
        public const int SkippedItem = 5;

        /// <summary>稼働率 ＝ 負荷/容量 ≥ 0.90（`MinorEventCatalog` の故障トリガと同じ定義。容量 0 は偽）。</summary>
        private static bool IsUtilizationHigh(WorldState s, int company, int market)
        {
            long capacity = Economy.QualityIndex.Capacity(s, company, market);
            if (capacity <= 0) return false;
            long load = Economy.QualityIndex.Load(s, company, market);
            return (Int128)load * 100 >= (Int128)capacity * DelegationDefaults.RenewalUtilizationPct;
        }

        public static IReadOnlyList<DelegationAction> Plan(WorldState s)
        {
            int player = Market.IpoWiring.PlayerSlotOf(s);
            if (player < 0) return Array.Empty<DelegationAction>();       // 防御的（通常は必ず見つかる）
            var co = new EntityId(player + 1);
            var plan = new List<DelegationAction>();

            bool quarterly = s.Tick.Value % 4 == 0;

            if (s.DelegationOn[0])
            {
                // 更新閾値（§8.2 項目 1）: 経過年数 ≥ a_half または稼働率 ≥ 0.90 を満たす市場の現行世代設備だけ。
                // 上限（保有簿価 × DelegationParam[0]）は 1 ティック全体の枠で、該当市場へ等分する。
                Span<int> due = stackalloc int[Dim.Markets];
                int dueCount = 0;
                for (int m = 0; m < Dim.Markets; m++)
                {
                    int k = WorldState.IdxCMG(player, m, s.CurrentGen);
                    if (s.Stations[k].Raw <= 0) continue;
                    if (s.EquipAge[k].Raw >= DelegationDefaults.RenewalAgeTicks * Fx.OneRaw
                        || IsUtilizationHigh(s, player, m))
                        due[dueCount++] = m;
                }
                if (dueCount > 0)
                {
                    Money bookValue = Economy.BusinessEconomy.EquipmentBookValue(s, player);
                    // E-R1 切り捨て側（上限枠。`Money.cs` の規約）。KI-041: DelegationParam に統一。
                    Money cap = Round.Floor(bookValue, s.DelegationParam[0].Raw, Fx.OneRaw);
                    Money amount = Round.Floor(cap, 1, dueCount);
                    if (amount.Raw > 0)
                        for (int i = 0; i < dueCount; i++)
                            plan.Add(DelegationAction.For(0, new PlaceCapex(co, due[i], s.CurrentGen, amount)));
                }
            }

            if (s.DelegationOn[1] && quarterly)
            {
                for (int m = 0; m < Dim.Markets; m++)
                for (int seg = 0; seg < Dim.Segments; seg++)
                {
                    Money price = s.P[WorldState.IdxCMS(player, m, seg)];
                    if (price.Raw <= 0) continue;
                    // p ← p · (1 + π/400)。E-R1 切り捨て側（プレイヤーの収入に効くため上限枠側と同待遇）。
                    Money delta = Round.Floor(price, s.Pi.Raw, 400L * Fx.OneRaw);
                    plan.Add(DelegationAction.For(1, new SetPlanPrice(co, m, seg, price + delta)));
                }
            }

            // ── 項目 3（index 2）: 広告・販売費の予算維持（DI-04。毎ティック）────────────────
            if (s.DelegationOn[2])
            {
                // Fx（比率）→ bp（`SetAdBudget.RevenueBps` の単位）。既定 0.04 → 400。
                long bp = DivRound.NarrowToInt64(
                    DivRound.Div((Int128)s.DelegationParam[2].Raw * 10_000L, (Int128)Fx.OneRaw, Rounding.Nearest),
                    "Delegation.Item3.Bps");
                plan.Add(DelegationAction.For(2, new SetAdBudget(co, bp)));
            }

            // ── 項目 4（index 3）: 配当方針の定率執行（DI-06。4 ティックごと）─────────────────
            // **`D_t > 0` の局面のみ**（`docs/core/game-design.md` §8.2）。`D_t` ＝ 有利子負債残高（`s.Debt`）。
            // 基準は前ティック確定の当期純利益（`s.PlAcc` は T15 で確定し、今ティックの T15 は
            // まだ走っていないため、ここで読む値は「前ティック確定値」——項目 2 と同じ時点規律）。
            if (s.DelegationOn[3] && quarterly && s.Debt[player].Raw > 0)
            {
                var plSpan = new ReadOnlySpan<Money>(s.PlAcc, player * Dim.PlItems, Dim.PlItems);
                Money netIncome = Economy.ChartOfAccounts.NetIncome(plSpan);
                if (netIncome.Raw > 0)
                {
                    // KI-041: DelegationParam に統一。
                    Money amount = Round.Floor(netIncome, s.DelegationParam[3].Raw, Fx.OneRaw);
                    if (amount.Raw > 0) plan.Add(DelegationAction.For(3, new DeclareDividend(co, amount)));
                }
            }

            if (s.DelegationOn[4])
            {
                // KI-041: DelegationParam に統一。
                Money amount = Round.Floor(s.Cash[player], s.DelegationParam[4].Raw, Fx.OneRaw);
                if (amount.Raw > 0) plan.Add(DelegationAction.For(4, new TradeGovBond(co, IsBuy: true, amount)));
            }

            if (s.DelegationOn[5] && quarterly)
            {
                // E-R1 切り捨て側（項目 2 と同待遇。単一ステップの切り捨てで丸め誤差の重畳を避ける）。
                long deltaRaw = DivRound.NarrowToInt64(
                    DivRound.Div((System.Int128)s.WageIndex.Raw * s.Pi.Raw, (System.Int128)(400L * Fx.OneRaw),
                                 Rounding.Floor),
                    "Delegation.Item6.WageIndexDelta");
                Fx newR = new Fx(s.WageIndex.Raw + deltaRaw);
                if (newR.Raw > 0) plan.Add(DelegationAction.For(5, new SetWageIndex(co, newR)));
            }
            return plan;
        }
    }
}
