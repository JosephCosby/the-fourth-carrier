using System;
using System.Collections.Generic;
using Carrier.Core.Commands;
using Carrier.Core.Delegation;
using Carrier.Core.Economy;
using Carrier.Core.Ledger;
using Carrier.Core.Market;
using Carrier.Core.Model;
using Carrier.Core.TickPipeline;
using Xunit;
using Xunit.Abstractions;

namespace Carrier.Tests
{
    public class BL957GovBondCovenantTests
    {
        private readonly ITestOutputHelper _o;
        public BL957GovBondCovenantTests(ITestOutputHelper o) => _o = o;

        private const long Seed = 20260827;
        private static readonly EntityId Player = new EntityId(1);
        private static readonly EntityId Rival = new EntityId(2);   // s.CompaniesArr[1]（Listed）

        /// <summary>`T1` 単独で回すための素の ctx（`M4PoolFixture.BareCtx` と同型。段は走らせない）。</summary>
        private static TickCtx BareCtx(WorldState s, params ICommand[] cmds)
            => new TickCtx { S = s, Buf = new LedgerBuffer(), Ev = new EventBuffer(), Commands = cmds };

        private static bool RejectedWith(TickCtx ctx, ReasonCode rc)
        {
            foreach (Rejection r in ctx.Rejected) if (r.Reason == rc) return true;
            return false;
        }

        // ══════════════════════ 算出関数の単体検査 ══════════════════════════

        /// <summary>`GovBondBookValue` は保有 `BondLot` の額面合計（`31` §9.1）。</summary>
        [Fact]
        public void GovBondBookValue_SumsFaceAcrossLots()
        {
            WorldState s = M2Fixture.Create(Seed);
            Assert.Equal(0, BusinessEconomy.GovBondBookValue(s, 0).Raw);

            s.Bonds[0].Add(new BondLot { Face = new Money(1_000), IssueTick = s.Tick, Accrued = Money.Zero });
            s.Bonds[0].Add(new BondLot { Face = new Money(2_500), IssueTick = s.Tick, Accrued = Money.Zero });
            Assert.Equal(3_500, BusinessEconomy.GovBondBookValue(s, 0).Raw);
        }

        /// <summary>`CovenantCap = ⌊θ_cov·E⌋`（`31` §6.1・FR-706。42 §1.4 #46）。独立に再計算して照合する。</summary>
        [Fact]
        public void CovenantCap_Equals30PercentOfEquity_FloorRounding()
        {
            WorldState s = M2Fixture.Create(Seed);
            Money e = BusinessEconomy.Equity(s, 0);
            Assert.True(e.Raw > 0, "前提: fixture の自己資本は正");

            long expected = e.Raw * EconParams.ThetaCovNum / EconParams.ThetaCovDen;   // floor（非負同士）
            Assert.Equal(expected, BusinessEconomy.CovenantCap(s, 0).Raw);
            // θ_gb と同率（42 #46・#47 がいずれも 0.30）——同じ E から出す限り両者は一致する
            Assert.Equal(BusinessEconomy.GovBondCap(s, 0).Raw, BusinessEconomy.CovenantCap(s, 0).Raw);
        }

        /// <summary>`AiShareMarketValue` は `AiShareTrading` と同一の価格式（自己流の式を作らない。発注書§1）。</summary>
        [Fact]
        public void AiShareMarketValue_MatchesHoldingsMarketValueWithSharedPriceFormula()
        {
            WorldState s = M2Fixture.Create(Seed);
            s.Hold[1] = 10_000;
            s.Hold[2] = 5_000;

            var price = new Money[Dim.Companies];
            for (int j = 0; j < Dim.Companies; j++)
                price[j] = s.S[j] > 0
                    ? ImpactFunction.MarketPrice(s.PHat[j], s.S[j], s.Hold[j], PriceParams.Lambda)
                    : Money.Zero;
            Money expected = PoolPositionLimits.HoldingsMarketValue(s, price, 0);

            Assert.True(expected.Raw > 0);
            Assert.Equal(expected.Raw, BusinessEconomy.AiShareMarketValue(s, 0).Raw);
        }

        /// <summary>`FinancialAssets = 国債簿価 + AI 株時価`（`31` §6.1。現金は含めない）。</summary>
        [Fact]
        public void FinancialAssets_IsBondBookValuePlusAiShareValue()
        {
            WorldState s = M2Fixture.Create(Seed);
            s.Bonds[0].Add(new BondLot { Face = new Money(7_000), IssueTick = s.Tick, Accrued = Money.Zero });
            s.Hold[1] = 1_000;

            Money bonds = BusinessEconomy.GovBondBookValue(s, 0);
            Money shares = BusinessEconomy.AiShareMarketValue(s, 0);
            Assert.Equal(bonds.Raw + shares.Raw, BusinessEconomy.FinancialAssets(s, 0).Raw);
        }

        /// <summary>無借金局面は `θ_gb·E` のみが拘束する（コベナンツ層は素通り。`31` §6.1「D_t>0 の局面でのみ」）。</summary>
        [Fact]
        public void GovBondBuyCap_NoDebt_EqualsThetaGbOnly()
        {
            WorldState s = M2Fixture.Create(Seed);
            s.Debt[0] = Money.Zero;
            s.Hold[1] = 500_000;   // AI 株を大量保有していても無借金なら無関係

            Assert.Equal(BusinessEconomy.GovBondCap(s, 0).Raw, BusinessEconomy.GovBondBuyCap(s, 0).Raw);
        }

        /// <summary>
        /// 有利子負債があり AI 株時価がある局面は `min(θ_gb·E, θ_cov·E − AI株時価)` が拘束する（`31` §9.1）。
        /// AI 株時価を θ_gb·E 未満・θ_cov·E に食い込む額へ調整し、**コベナンツ側が国債側を拘束する**ことを見る。
        /// </summary>
        [Fact]
        public void GovBondBuyCap_WithDebtAndAiShares_CovenantCanBeTighterThanThetaGb()
        {
            WorldState s = M2Fixture.Create(Seed);
            Assert.True(s.Debt[0].Raw > 0, "前提: fixture は有利子負債を持つ");

            Money e = BusinessEconomy.Equity(s, 0);
            Money thetaGb = BusinessEconomy.GovBondCap(s, 0);
            // AI 株時価を θ_cov·E の 40% 相当にしてコベナンツ残余を θ_gb·E の 60% まで削る。
            // 具体額は「時価が一意に定まる」よう `s.Hold` を price=1 の会社（S>0 の任意）へ入れて逆算する。
            Money targetShareValue = new Money(thetaGb.Raw * 40 / 100);
            long price1 = ImpactFunction.MarketPrice(s.PHat[1], s.S[1], 0, PriceParams.Lambda).Raw;
            Assert.True(price1 > 0);
            s.Hold[1] = targetShareValue.Raw / price1;
            Assert.True(s.Hold[1] > 0);

            Money aiValue = BusinessEconomy.AiShareMarketValue(s, 0);
            Money covRoom = new Money(BusinessEconomy.CovenantCap(s, 0).Raw - aiValue.Raw);
            Money expectedCap = Money.Min(thetaGb, covRoom);

            Assert.Equal(expectedCap.Raw, BusinessEconomy.GovBondBuyCap(s, 0).Raw);
            _o.WriteLine($"θ_gb·E={thetaGb.Raw} covRoom={covRoom.Raw} cap={expectedCap.Raw}");
        }

        /// <summary>コベナンツ残余がマイナスになる場合は 0 に切り下げる（負の上限は意味を持たない）。</summary>
        [Fact]
        public void GovBondBuyCap_CovenantRoomNegative_ClampsToZero()
        {
            WorldState s = M2Fixture.Create(Seed);
            Assert.True(s.Debt[0].Raw > 0);

            // AI 株だけで θ_cov·E を超過させる。
            Money cov = BusinessEconomy.CovenantCap(s, 0);
            long price1 = ImpactFunction.MarketPrice(s.PHat[1], s.S[1], 0, PriceParams.Lambda).Raw;
            s.Hold[1] = cov.Raw / price1 + 1_000_000;

            Assert.True(BusinessEconomy.AiShareMarketValue(s, 0).Raw > cov.Raw, "前提: AI 株だけで θ_cov·E 超過");
            Assert.Equal(0, BusinessEconomy.GovBondBuyCap(s, 0).Raw);
        }

        // ══════════════════════ `TradeGovBond`（C-12）T1 拒否 ══════════════════════

        [Fact]
        public void TradeGovBond_Buy_AtCap_Accepted_OneOver_RejectedInFull()
        {
            WorldState atCap = M2Fixture.Create(Seed);
            atCap.Debt[0] = Money.Zero;
            Money cap = BusinessEconomy.GovBondBuyCap(atCap, 0);
            Assert.True(cap.Raw > 0);

            TickCtx okCtx = BareCtx(atCap, new TradeGovBond(Player, IsBuy: true, cap));
            Tick.T1_ApplyCommands(okCtx);
            Assert.Empty(okCtx.Rejected);
            Assert.Equal(cap.Raw, BusinessEconomy.GovBondBookValue(atCap, 0).Raw);

            WorldState over = M2Fixture.Create(Seed);
            over.Debt[0] = Money.Zero;
            TickCtx badCtx = BareCtx(over, new TradeGovBond(Player, IsBuy: true, new Money(cap.Raw + 1)));
            Tick.T1_ApplyCommands(badCtx);
            Assert.True(RejectedWith(badCtx, ReasonCode.GovBondCapExceeded));
            Assert.Equal(0, BusinessEconomy.GovBondBookValue(over, 0).Raw);   // 全量拒否（一部も約定しない）
        }

        /// <summary>有利子負債があり AI 株を保有する局面で、コベナンツ側が国債側を拘束すること（`31` §9.1）。</summary>
        [Fact]
        public void TradeGovBond_Buy_WithDebtAndAiShares_CovenantSideBinds_RejectsBelowThetaGb()
        {
            WorldState s = M2Fixture.Create(Seed);
            Assert.True(s.Debt[0].Raw > 0);
            Money thetaGb = BusinessEconomy.GovBondCap(s, 0);

            long price1 = ImpactFunction.MarketPrice(s.PHat[1], s.S[1], 0, PriceParams.Lambda).Raw;
            s.Hold[1] = (thetaGb.Raw * 60 / 100) / price1;   // コベナンツ残余を θ_gb·E の 40% 相当に削る

            Money cap = BusinessEconomy.GovBondBuyCap(s, 0);
            Assert.True(cap.Raw < thetaGb.Raw, "前提: コベナンツ側が θ_gb·E より厳しい");

            // θ_gb·E の範囲内だが実効上限 cap は超える金額 → 拒否されること（θ_gb だけを見ていたら通ってしまう）
            Money amount = new Money((cap.Raw + thetaGb.Raw) / 2);
            Assert.True(amount.Raw > cap.Raw && amount.Raw <= thetaGb.Raw);

            TickCtx ctx = BareCtx(s, new TradeGovBond(Player, IsBuy: true, amount));
            Tick.T1_ApplyCommands(ctx);
            Assert.True(RejectedWith(ctx, ReasonCode.GovBondCapExceeded));
        }

        /// <summary>売り（途中売却）は数量上限の対象外（`31` §9.1 は「保有」上限であり売却を制限しない）。</summary>
        [Fact]
        public void TradeGovBond_Sell_IsNotGatedByTheCap()
        {
            WorldState s = M2Fixture.Create(Seed);
            s.Bonds[0].Add(new BondLot { Face = new Money(1_000_000), IssueTick = s.Tick, Accrued = Money.Zero });

            TickCtx ctx = BareCtx(s, new TradeGovBond(Player, IsBuy: false, new Money(500_000)));
            Tick.T1_ApplyCommands(ctx);
            Assert.False(RejectedWith(ctx, ReasonCode.GovBondCapExceeded));
            Assert.Equal(500_000, BusinessEconomy.GovBondBookValue(s, 0).Raw);
        }

        // ══════════════════════ `DrawOrRepayLoan`（C-08）T1 拒否（FR-707） ══════════════════════

        /// <summary>通常の借入（コベナンツ内）は受理される（緑）。</summary>
        [Fact]
        public void DrawOrRepayLoan_Draw_UnderCovenantCap_Accepted()
        {
            WorldState s = M2Fixture.Create(Seed);
            Money before = s.Debt[0];
            TickCtx ctx = BareCtx(s, new DrawOrRepayLoan(Player, new Money(1_000_000), IsRepay: false));
            Tick.T1_ApplyCommands(ctx);
            Assert.Empty(ctx.Rejected);
            Assert.Equal(before.Raw + 1_000_000, s.Debt[0].Raw);
        }

        [Fact]
        public void DrawOrRepayLoan_Draw_NoPriorDebt_ButFinancialAssetsAlreadyExceedCovenant_IsRejected()
        {
            WorldState s = M2Fixture.Create(Seed);
            s.Debt[0] = Money.Zero;   // 無借金
            Money cov = BusinessEconomy.CovenantCap(s, 0);
            s.Bonds[0].Add(new BondLot { Face = new Money(cov.Raw + 1_000), IssueTick = s.Tick, Accrued = Money.Zero });
            Assert.True(BusinessEconomy.FinancialAssets(s, 0).Raw > cov.Raw, "前提: 金融資産が既に θ_cov·E 超過");

            TickCtx ctx = BareCtx(s, new DrawOrRepayLoan(Player, new Money(1_000_000), IsRepay: false));
            Tick.T1_ApplyCommands(ctx);

            Assert.True(RejectedWith(ctx, ReasonCode.LoanCovenantCapExceeded));
            Assert.Equal(0, s.Debt[0].Raw);   // 拒否 ＝ 状態不変
        }

        /// <summary>**返済（`isRepay=true`）はコベナンツ判定の対象外**（発注書 §3 要点 3）。</summary>
        [Fact]
        public void DrawOrRepayLoan_Repay_IsExemptFromCovenantCheck_EvenWhenOverCap()
        {
            WorldState s = M2Fixture.Create(Seed);
            Money cov = BusinessEconomy.CovenantCap(s, 0);
            s.Bonds[0].Add(new BondLot { Face = new Money(cov.Raw + 1_000), IssueTick = s.Tick, Accrued = Money.Zero });
            Assert.True(BusinessEconomy.FinancialAssets(s, 0).Raw > cov.Raw);
            Money debtBefore = s.Debt[0];
            Assert.True(debtBefore.Raw > 0);

            Money repay = new Money(1_000_000);
            TickCtx ctx = BareCtx(s, new DrawOrRepayLoan(Player, repay, IsRepay: true));
            Tick.T1_ApplyCommands(ctx);

            Assert.False(RejectedWith(ctx, ReasonCode.LoanCovenantCapExceeded));
            Assert.Equal(debtBefore.Raw - repay.Raw, s.Debt[0].Raw);
        }

        // ══════════════════════ `TradeAiShares`（C-11）T1 拒否（コベナンツ層） ══════════════════════

        /// <summary>無借金局面はコベナンツ層を評価しない（`31` §6.1「D_t>0の局面でのみ」）。</summary>
        [Fact]
        public void TradeAiShares_Buy_NoDebt_CovenantLayerDoesNotFire()
        {
            WorldState s = M2Fixture.Create(Seed);
            s.Debt[0] = Money.Zero;
            var cmd = new TradeAiShares(Player, Rival, IsBuy: true, Shares: 1_000);
            Assert.False(AiShareTrading.ExceedsCovenantCap(s, cmd));
        }

        [Fact]
        public void TradeAiShares_Buy_WithDebt_OverCovenantCap_IsObservablyRejected()
        {
            WorldState s = M2Fixture.Create(Seed);
            Assert.True(s.Debt[0].Raw > 0);
            Money cov = BusinessEconomy.CovenantCap(s, 0);
            long price1 = ImpactFunction.MarketPrice(s.PHat[1], s.S[1], 0, PriceParams.Lambda).Raw;
            long overShares = cov.Raw / price1 + 1_000_000;   // 時価が θ_cov·E をはっきり超える株数

            var cmd = new TradeAiShares(Player, Rival, IsBuy: true, Shares: overShares);
            Assert.True(AiShareTrading.ExceedsCovenantCap(s, cmd));

            TickCtx ctx = BareCtx(s, cmd);
            Tick.T1_ApplyCommands(ctx);
            Assert.True(RejectedWith(ctx, ReasonCode.PositionLimitExceeded));
            Assert.Equal(0, s.Hold[1]);   // 拒否 ＝ 状態不変（ApplyT1 が呼ばれていない）
        }

        /// <summary>コベナンツ上限は国債の取り分（簿価）を先に差し引いた残りである（`31` §6.1）。</summary>
        [Fact]
        public void TradeAiShares_Buy_CovenantAccountsForExistingGovBondBookValue()
        {
            WorldState s = M2Fixture.Create(Seed);
            Assert.True(s.Debt[0].Raw > 0);
            Money cov = BusinessEconomy.CovenantCap(s, 0);

            // 国債だけで θ_cov·E の 90% を使い切る。残り 10% 分だけが AI 株側の枠。
            s.Bonds[0].Add(new BondLot
            { Face = new Money(cov.Raw * 90 / 100), IssueTick = s.Tick, Accrued = Money.Zero });

            long price1 = ImpactFunction.MarketPrice(s.PHat[1], s.S[1], 0, PriceParams.Lambda).Raw;
            long roomShares = (cov.Raw - BusinessEconomy.GovBondBookValue(s, 0).Raw) / price1;
            Assert.True(roomShares > 0);

            // 残り枠のわずか内側 → 受理されるはず（コベナンツ層は不発火）
            var okCmd = new TradeAiShares(Player, Rival, IsBuy: true, Shares: roomShares / 2);
            Assert.False(AiShareTrading.ExceedsCovenantCap(s, okCmd));

            // 残り枠を超える → 拒否
            var badCmd = new TradeAiShares(Player, Rival, IsBuy: true, Shares: roomShares + 1_000_000);
            Assert.True(AiShareTrading.ExceedsCovenantCap(s, badCmd));
        }

        // ══════════════════════ 委任項目 5 との相互作用（`I-7g`） ══════════════════════

        /// <summary>
        /// **`I-7g`**: 委任項目 5（国債定率振替）が発行した `TradeGovBond` が新設の量的上限で拒否された場合、
        /// `#91 delegation_log` に「実行された」と記録されないこと（`C-15`/`G-06`）。
        /// `ResolveDelegationExec`（`Tick.cs`）は既に `x.Rejected` を見て棄却済み計画をスキップする
        /// 実装になっている——本検査はその既存経路が新設の拒否についても正しく働くことを確かめる。
        /// </summary>
        [Fact]
        public void Delegation_Item5_RejectedByGovBondCap_IsNotRecordedAsExecutedInLog()
        {
            WorldState s = NewGameWorld.Create(Seed, Difficulty.Standard);
            s.DelegationOn[4] = true;   // 項目 5（0 始まり index 4）
            // 余剰資金の 50% を国債へ、という委任の定率式が「上限を確実に超える」よう現金を積む。
            Money cap = BusinessEconomy.GovBondBuyCap(s, 0);
            s.Cash[0] = new Money(cap.Raw * 4);   // 50% でも cap の 2 倍相当 → 確実に超過

            IReadOnlyList<DelegationAction> plan = Delegation.Plan(s);
            Assert.Contains(plan, a => a.Item == 4 && a.Command is TradeGovBond);

            var cmds = new List<ICommand>();
            foreach (DelegationAction a in plan) cmds.Add(a.Command);
            TickResult res = Tick.Run(s, cmds, verificationHook: null);

            _o.WriteLine($"棄却 {res.Rejected.Count} 件");
            foreach (Rejection r in res.Rejected) _o.WriteLine($"  idx={r.CommandIndex} {r.Reason} — {r.Detail}");
            Assert.Contains(res.Rejected, r => r.Reason == ReasonCode.GovBondCapExceeded);

            // `#91 delegation_log`（当ティック枠。Tick=0 開始なので index 0）は空番兵（CommandId=0）のまま。
            DelegationExec logged = res.Next.DelegationLog[0];
            Assert.Equal(0, logged.CommandId);
        }

        /// <summary>対照（緑）: 上限内に収まる金額なら委任項目 5 は正常に記録される。</summary>
        [Fact]
        public void Delegation_Item5_WithinCap_IsRecordedAsExecuted()
        {
            WorldState s = NewGameWorld.Create(Seed, Difficulty.Standard);
            s.DelegationOn[4] = true;
            Money cap = BusinessEconomy.GovBondBuyCap(s, 0);
            // 50% が cap の内側に収まるよう現金を絞る。
            s.Cash[0] = new Money(cap.Raw / 4);

            IReadOnlyList<DelegationAction> plan = Delegation.Plan(s);
            DelegationAction item5 = Assert.Single(plan, a => a.Item == 4);
            var tb = Assert.IsType<TradeGovBond>(item5.Command);
            Assert.True(tb.Amount.Raw <= cap.Raw, "前提: 計画額が cap の内側");

            var cmds = new List<ICommand>();
            foreach (DelegationAction a in plan) cmds.Add(a.Command);
            TickResult res = Tick.Run(s, cmds, verificationHook: null);

            Assert.DoesNotContain(res.Rejected, r => r.Reason == ReasonCode.GovBondCapExceeded);
            DelegationExec logged = res.Next.DelegationLog[0];
            Assert.Equal(12, logged.CommandId);   // TradeGovBond.CommandId
            Assert.Equal(4, logged.Item);
        }

        // ══════════════════════ 結線の陽性対照（出荷パイプライン） ══════════════════════

        /// <summary>
        /// ★**陽性対照**★ `Tick.T1_ApplyCommands` の結線行（`GovBondCapExceeded` の判定）が
        /// **出荷経路（`Tick.Run`。T0〜T18 フル実走）**でも実際に発火すること
        /// （`MA9_PositionLimit_...` と同型。`ApplyT1` の直接呼びだけでは接続そのものは検査できない）。
        /// </summary>
        [Fact]
        public void Wiring_TradeGovBond_RejectionFiresOnTheShippedPipeline()
        {
            WorldState s = M2Fixture.Create(Seed);
            s.Debt[0] = Money.Zero;
            Money cap = BusinessEconomy.GovBondBuyCap(s, 0);

            TickResult res = Tick.Run(s, new ICommand[] { new TradeGovBond(Player, true, new Money(cap.Raw + 1)) },
                                      verificationHook: null);

            Assert.Contains(res.Rejected, r => r.Reason == ReasonCode.GovBondCapExceeded);
            Assert.Equal(0, BusinessEconomy.GovBondBookValue(res.Next, 0).Raw);
        }
    }
}
