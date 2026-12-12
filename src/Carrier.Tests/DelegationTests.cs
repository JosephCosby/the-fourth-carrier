using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Carrier.Core.Commands;
using Carrier.Core.Delegation;
using Carrier.Core.Economy;
using Carrier.Core.Ledger;
using Carrier.Core.Model;
using Carrier.Core.TickPipeline;
using Xunit;
using Xunit.Abstractions;

namespace Carrier.Tests
{
    /// <summary>
    /// **`G-1`／`G-2` 委任執行器のコア側検査**（Phase C④・判定記録 98）。
    ///
    /// `Carrier.Tests` は `Carrier.Shell.Runtime` を参照しない（既定の規律）ため、
    /// ここでは <see cref="Delegation.Plan"/>（純関数）と `Tick.Run` の T0/T1/T17 だけを直接叩く。
    /// `GameSession` 経由（`enqueue`・feed 観測）の検査は `Carrier.Shell.Ui.Tests` 側にある。
    /// </summary>
    public class DelegationTests
    {
        private readonly ITestOutputHelper _o;
        public DelegationTests(ITestOutputHelper o) => _o = o;

        private const long Seed = 20260819;
        private static readonly EntityId Player = new EntityId(1);

        [Fact]
        public void C11_DelegationAction_ForFactories_AreLimitedToTheSixAllowedCommandTypes()
        {
            MethodInfo[] factories = typeof(DelegationAction)
                .GetMethods(BindingFlags.Public | BindingFlags.Static)
                .Where(m => m.Name == "For")
                .ToArray();

            Assert.Equal(6, factories.Length);

            Type[] argTypes = factories.Select(m => m.GetParameters()[1].ParameterType).ToArray();
            var expected = new[]
            {
                typeof(PlaceCapex), typeof(SetPlanPrice), typeof(SetAdBudget),
                typeof(DeclareDividend), typeof(TradeGovBond), typeof(SetWageIndex),
            };
            Assert.Equal(expected.OrderBy(t => t.Name), argTypes.OrderBy(t => t.Name));
        }

        [Fact]
        public void Plan_IsDeterministic_SameStateTwice()
        {
            WorldState s = NewGameWorld.Create(Seed, Difficulty.Standard);
            s.DelegationOn[0] = true;
            s.DelegationOn[2] = true;

            IReadOnlyList<DelegationAction> a = Delegation.Plan(s);
            IReadOnlyList<DelegationAction> b = Delegation.Plan(s);

            Assert.Equal(a.Count, b.Count);
            for (int i = 0; i < a.Count; i++)
            {
                Assert.Equal(a[i].Item, b[i].Item);
                Assert.Equal(a[i].Command, b[i].Command);
            }
        }

        [Fact]
        public void Plan_IncludesItem6_WhenOnAndQuarterly()
        {
            WorldState s = NewGameWorld.Create(Seed, Difficulty.Standard);
            for (int i = 0; i < Dim.DelegationItems; i++) s.DelegationOn[i] = true;

            IReadOnlyList<DelegationAction> plan = Delegation.Plan(s);
            Assert.Contains(plan, a => a.Item == Delegation.SkippedItem && a.Command is SetWageIndex);
        }

        /// <summary>**赤緑対**: `r = 0`（乗法の不動点）では項目 6 が ON でも計画されない。</summary>
        [Fact]
        public void Plan_ExcludesItem6_WhenWageIndexIsZero()
        {
            WorldState s = NewGameWorld.Create(Seed, Difficulty.Standard);
            s.WageIndex = Fx.Zero;
            s.DelegationOn[Delegation.SkippedItem] = true;

            IReadOnlyList<DelegationAction> plan = Delegation.Plan(s);
            Assert.DoesNotContain(plan, a => a.Command is SetWageIndex);
        }

        [Fact]
        public void Item1_On_PlansAnAcceptedPlaceCapex_InTheShippedWorld()
        {
            WorldState s = NewGameWorld.Create(Seed, Difficulty.Standard);
            s.Equip[WorldState.IdxCMG(0, 0, s.CurrentGen)] = new Money(1_000_000_000L);
            s.Stations[WorldState.IdxCMG(0, 0, s.CurrentGen)] = new Money(1_000_000_000L);   // 局の物量（r6）
            s.EquipAge[WorldState.IdxCMG(0, 0, s.CurrentGen)] = new Fx(DelegationDefaults.RenewalAgeTicks * Fx.OneRaw);   // 更新閾値（a_half）を満たす
            int a03 = WorldState.IdxCA(0, AccountInfo.Index(Account.A03_EquipmentCost));
            s.Accounts[a03] = s.Accounts[a03] + new Money(1_000_000_000L);
            s.DelegationOn[0] = true;

            IReadOnlyList<DelegationAction> plan = Delegation.Plan(s);
            Assert.Contains(plan, a => a.Item == 0 && a.Command is PlaceCapex);

            var cmds = new List<ICommand>();
            foreach (DelegationAction a in plan) cmds.Add(a.Command);
            // **検証フックを外す**（`null`）——本検査の主張は「`T0` が受理するか」だけであり、
            // A-03 だけを単独で立てた合成状態（貸借非対称）で `I-1` を問うのは対象外
            // （`I-1` は正規の複式仕訳を経て初めて成立する。ここは `PlaceCapex` の受理判定のみを見る）。
            TickResult res = Tick.Run(s, cmds, verificationHook: null);
            _o.WriteLine($"棄却 {res.Rejected.Count} 件");
            foreach (Rejection r in res.Rejected) _o.WriteLine($"  {r.Reason} — {r.Detail}");
            Assert.Empty(res.Rejected);
        }

        [Fact]
        public void Item1_On_ExcessiveBookValue_IsRejectedAtT0_WithCapexCapExceeded()
        {
            WorldState s = NewGameWorld.Create(Seed, Difficulty.Standard);
            s.Equip[WorldState.IdxCMG(0, 0, s.CurrentGen)] = new Money(1_000_000_000_000_000L);
            s.Stations[WorldState.IdxCMG(0, 0, s.CurrentGen)] = new Money(1_000_000_000_000_000L);   // 局の物量（r6）
            s.EquipAge[WorldState.IdxCMG(0, 0, s.CurrentGen)] = new Fx(DelegationDefaults.RenewalAgeTicks * Fx.OneRaw);   // 更新閾値（a_half）を満たす
            int a03 = WorldState.IdxCA(0, AccountInfo.Index(Account.A03_EquipmentCost));
            s.Accounts[a03] = s.Accounts[a03] + new Money(1_000_000_000_000_000L);
            s.DelegationOn[0] = true;

            IReadOnlyList<DelegationAction> plan = Delegation.Plan(s);
            Assert.Contains(plan, a => a.Item == 0 && a.Command is PlaceCapex);

            var cmds = new List<ICommand>();
            foreach (DelegationAction a in plan) cmds.Add(a.Command);
            TickResult res = Tick.Run(s, cmds, verificationHook: null);
            _o.WriteLine($"棄却 {res.Rejected.Count} 件");
            foreach (Rejection r in res.Rejected) _o.WriteLine($"  {r.Reason} — {r.Detail}");
            Assert.Contains(res.Rejected, r => r.Reason == ReasonCode.CapexCapExceeded);
        }

        [Fact]
        public void Item2_On_QuarterlyTick_PlansPriceRenewalForEveryPricedMarketSegment()
        {
            WorldState s = NewGameWorld.Create(Seed, Difficulty.Standard);
            Assert.Equal(0, s.Tick.Value % 4);   // 前提の確認（新規ゲームは四半期境界で始まる）
            s.DelegationOn[1] = true;

            IReadOnlyList<DelegationAction> plan = Delegation.Plan(s);
            List<DelegationAction> priceActions = plan.Where(a => a.Command is SetPlanPrice).ToList();
            Assert.Equal(Dim.Markets * Dim.Segments, priceActions.Count);
            Assert.All(priceActions, a => Assert.Equal(1, a.Item));

            Money price0 = s.P[WorldState.IdxCMS(0, 0, 0)];
            Assert.True(price0.Raw > 0);   // 出荷時ワールドは全 (market,segment) に初期価格を持つ前提
            Money expectedDelta = Round.Floor(price0, s.Pi.Raw, 400L * Fx.OneRaw);
            SetPlanPrice seg0 = priceActions
                .Select(a => (SetPlanPrice)a.Command)
                .Single(c => c.Market == 0 && c.Segment == 0);
            Assert.Equal(price0 + expectedDelta, seg0.Price);
        }

        /// <summary>**赤緑対**（陰）: 項目 1 が OFF なら計画は空。</summary>
        [Fact]
        public void Item1_Off_PlansNothing()
        {
            WorldState s = NewGameWorld.Create(Seed, Difficulty.Standard);
            Assert.Empty(Delegation.Plan(s));
        }

        /// <summary>
        /// **`T17` が委任執行ログへ実データを書く**（発注書 §4.3「虚偽記録の解消」の直接実証）。
        /// `Tick.Run` を素で叩き（`GameSession` を経由しない）、計画どおりのコマンドを末尾へ積んで渡すと、
        /// `#91 delegation_log` の該当スロットへ実際の実行結果が書かれる。
        /// </summary>
        [Fact]
        public void T17_WritesRealDelegationLogEntry_WhenPlanExecutes()
        {
            WorldState s = NewGameWorld.Create(Seed, Difficulty.Standard);
            s.DelegationOn[2] = true;   // 項目 3（広告費。毎ティック・条件無し・確実に成立する）

            IReadOnlyList<DelegationAction> plan = Delegation.Plan(s);
            Assert.Single(plan);
            var cmds = new List<ICommand> { plan[0].Command };

            TickResult res = Tick.Run(s, cmds);
            Assert.Empty(res.Rejected);

            // `T17` は `T18`（時計を進める段）より前に書く。進行前の tick は 0 だったため、
            // 実際のスロットは `0 % 8 = 0`。
            DelegationExec e = res.Next.DelegationLog[0];
            Assert.Equal(4, e.CommandId);           // SetAdBudget
            Assert.Equal(2, e.Item);
            Assert.Equal(0, e.Tick.Value);
        }

        /// <summary>**赤緑対**（陰）: 計画が空（委任 OFF）なら空番兵（`CommandId == 0`）が書かれる。</summary>
        [Fact]
        public void T17_WritesEmptySentinel_WhenNothingIsPlanned()
        {
            WorldState s = NewGameWorld.Create(Seed, Difficulty.Standard);   // 委任すべて OFF
            TickResult res = Tick.Run(s, new List<ICommand>());
            DelegationExec e = res.Next.DelegationLog[0];
            Assert.Equal(0, e.CommandId);
            Assert.Equal(Money.Zero, e.Amount);
        }

        /// <summary>
        /// **赤緑対**（陰。もう 1 系統）: `Tick.Run` を素で叩き、執行器を経由しない呼び手が
        /// （計画と無関係な）別のコマンドを渡しても、空番兵が書かれる——**誤って「委任が実行した」と
        /// 記録されない**（`T17` の末尾一致判定が計画に無いコマンドを拾わないことの実証）。
        /// </summary>
        [Fact]
        public void T17_WritesEmptySentinel_WhenBareCallerIgnoresThePlan()
        {
            WorldState s = NewGameWorld.Create(Seed, Difficulty.Standard);
            s.DelegationOn[2] = true;   // 計画は SetAdBudget を 1 件持つ
            // **執行器を経由しない**（GameSession.AdvanceOne を通らない）——
            // 無関係なコマンド（広告費ではなく capex）だけを渡す。
            var cmds = new List<ICommand> { new PlaceCapex(Player, 0, 0, new Money(1)) };
            TickResult res = Tick.Run(s, cmds);
            DelegationExec e = res.Next.DelegationLog[0];
            Assert.Equal(0, e.CommandId);
        }
    }
}
