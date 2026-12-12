using System;
using System.Collections.Generic;
using Carrier.Core.Ai;
using Carrier.Core.Commands;
using Carrier.Core.Economy;
using Carrier.Core.Ledger;
using Carrier.Core.Model;
using Carrier.Core.Politics;
using Carrier.Core.TickPipeline;
using Xunit;
using Xunit.Abstractions;

namespace Carrier.Tests
{
    public sealed class M3AuctionBidCapacityLiveWiringTests
    {
        private static readonly AuctionParams P = AuctionParams.Default;
        private const int Player = M3AuctionFixture.PlayerSlot;   // 0
        private const int Target = 1;                             // 検査対象の AI（既存事業者）

        private readonly ITestOutputHelper _o;
        public M3AuctionBidCapacityLiveWiringTests(ITestOutputHelper o) => _o = o;

        // ══════════════════════════════════════════════════════════════════════
        //  構築ヘルパ（`BorrowingFrameTests` と同型の勘定注入。`AvailableBorrowing` は呼ばない）
        // ══════════════════════════════════════════════════════════════════════

        /// <summary>
        /// 均衡した複式仕訳で `D_max^C` の担保脚だけを立てる（`I-1` を満たしたまま注入する）。
        /// `A05（固定資産）＝ +amount`・`E01（払込資本）＝ −amount` の対仕訳 ——
        /// 「固定資産 amount を払込資本で全額調達した」という均衡した世界になる。
        /// </summary>
        private static void FundCollateralLegViaPaidInCapital(WorldState s, int c, Money amount)
        {
            int a05 = WorldState.IdxCA(c, AccountInfo.Index(Account.A05_LicenseIntangible));
            int e01 = WorldState.IdxCA(c, AccountInfo.Index(Account.E01_PaidInCapital));
            s.Accounts[a05] = amount;
            s.Accounts[e01] = -amount;
        }

        /// <summary>
        /// `M3AuctionFixture.Create()` を土台に、`s.Undrawn` への直接代入をやめて
        /// 会計勘定（`D_max^C` の担保脚のみ可変）を注入する。
        /// `Target` の `FixedAssets`／`Cash` だけがテストごとに変わる可変パラメータ。
        /// </summary>
        private static WorldState BuildWorld(long targetFixedAssetsRaw, long targetCashRaw)
        {
            WorldState s = M3AuctionFixture.Create();

            // プレイヤーの自己内部上限（#78）を解放する — 既定 0 のままだと AboveSelfCap で
            // 即座に弾かれ、ComputeBidCapacity の検査対象にすら届かない（既存テストと同じ手当て）。
            s.BidCap[Player] = new Money(long.MaxValue / 4);

            s.Debt[Player] = Money.Zero;
            s.InitialCreditRemaining[Player] = Money.Zero;   // L_t = 0（floor を無効化）
            s.Debt[Target] = Money.Zero;
            s.InitialCreditRemaining[Target] = Money.Zero;

            // プレイヤー（境界検査用）: D_max^C = floor(10B × 0.70) = 7B で固定。
            FundCollateralLegViaPaidInCapital(s, Player, new Money(10_000_000_000L));

            // 検査対象 AI: D_max^C はテストごとに変える可変脚。
            FundCollateralLegViaPaidInCapital(s, Target, new Money(targetFixedAssetsRaw));
            s.Cash[Target] = new Money(targetCashRaw);

            return s;
        }

        /// <summary>`Tick.Run` を空コマンドで `untilTick` まで進める（複数ティックループパターン）。</summary>
        private static WorldState DriveTo(WorldState s, int untilTick)
        {
            while (s.Tick.Value < untilTick)
                s = Tick.Run(s, Array.Empty<ICommand>()).Next;
            return s;
        }

        /// <summary>独立オラクル: `D_max^C` 脚のみを再計算する（`AvailableBorrowing` を呼ばない）。</summary>
        private static Money ExpectedUndrawnFromCollateralLeg(Money fixedAssets)
            => Round.Floor(fixedAssets, EconParams.CollateralNum, EconParams.CollateralDen);

        private static Lot FindNormalLot(WorldState s)
        {
            foreach (Lot lot in s.ActiveLots)
                if (lot.PoolKind == PoolKind.Normal) return lot;
            throw new InvalidOperationException("Normal プールのロットが見つからない（前提が崩れている）");
        }

        // ══════════════════════════════════════════════════════════════════════
        //  A. `Undrawn` が `Tick.Run`／`T10_Funding` 経由で生きた値になっていること
        // ══════════════════════════════════════════════════════════════════════

        [Fact]
        public void Undrawn_BecomesLive_AfterFirstTickRunCall_NotTheFixtureConstant()
        {
            WorldState s = BuildWorld(targetFixedAssetsRaw: 5_000_000_000L, targetCashRaw: 5_000_000_000L);
            Assert.Equal(100_000_000_000L, s.Undrawn[Target].Raw);   // 前提: フィクスチャ既定はまだ固定値

            s = Tick.Run(s, Array.Empty<ICommand>()).Next;           // 1 ティックだけで T10 が上書きする

            Assert.NotEqual(100_000_000_000L, s.Undrawn[Target].Raw);
            Assert.Equal(ExpectedUndrawnFromCollateralLeg(new Money(5_000_000_000L)).Raw, s.Undrawn[Target].Raw);
        }

        [Fact]
        public void Undrawn_AtBidPhase_MatchesIndependentCollateralLegOracle_ForPlayerAndAi()
        {
            // T10 が読む固定資産は期首の残高（記帳は T15）。注入した A-05 は免許の償却（P-07）で毎期少しずつ減るので、前の期末の値をオラクルに使う
            WorldState s = DriveTo(BuildWorld(targetFixedAssetsRaw: 5_000_000_000L, targetCashRaw: 5_000_000_000L), 17);
            Money faPlayer = BusinessEconomy.FixedAssets(s, Player), faTarget = BusinessEconomy.FixedAssets(s, Target);
            s = DriveTo(s, 18);
            Assert.Equal(18, s.Tick.Value);

            // プレイヤーは設備投資も借入もしないので担保脚と一致する。検査対象の AI は設備投資と借入をする（4d0b4fae の「他社の投資」）ので設備も債務も前提にしない
            Assert.Equal(Money.Zero, s.Debt[Player]);
            Assert.Equal(Money.Zero, s.InitialCreditRemaining[Player]);
            Assert.Equal(Money.Zero, s.InitialCreditRemaining[Target]);
            _o.WriteLine($"EverPositiveEbit: player={s.EverPositiveEbit[Player]} target={s.EverPositiveEbit[Target]}");

            // 前提の再確認: プレイヤーは設備投資をしていないので、担保脚は注入値から免許の償却の分だけ減っている（9 割以上残る）
            Assert.InRange(faPlayer.Raw, 9_000_000_000L, 10_000_000_000L);
            Assert.True(faTarget.Raw >= 4_500_000_000L, "前提: AI の担保脚は注入値から免許の償却の分しか減らない（投資で増えることはある）");

            Money expectedPlayer = ExpectedUndrawnFromCollateralLeg(faPlayer);
            // AI は前の期末の固定資産から借入済みの債務を引いた額まで借りられる（FR-706 の `max(0, 担保脚 − Debt)`。A・B の脚は拘束しない）
            Money expectedTarget = Money.Max(Money.Zero, ExpectedUndrawnFromCollateralLeg(faTarget) - s.Debt[Target]);
            _o.WriteLine($"Undrawn 実測: player={s.Undrawn[Player].Raw} (期待 {expectedPlayer.Raw}) " +
                         $"target={s.Undrawn[Target].Raw} (期待 {expectedTarget.Raw}・債務 {s.Debt[Target].Raw})");

            Assert.Equal(expectedPlayer, s.Undrawn[Player]);
            Assert.Equal(expectedTarget, s.Undrawn[Target]);

            Assert.NotEqual(100_000_000_000L, s.Undrawn[Player].Raw);
            Assert.NotEqual(100_000_000_000L, s.Undrawn[Target].Raw);
        }

        // ══════════════════════════════════════════════════════════════════════
        //  B. `ComputeBidCapacity` が生きた `Undrawn` を式のとおり取り込んでいること
        // ══════════════════════════════════════════════════════════════════════

        [Fact]
        public void ComputeBidCapacity_IncorporatesLiveUndrawn_ByFormula_AtBidPhase()
        {
            WorldState s = DriveTo(BuildWorld(targetFixedAssetsRaw: 5_000_000_000L, targetCashRaw: 5_000_000_000L), 18);

            foreach (int c in new[] { Player, Target })
            {
                Money wcMin = AuctionBidding.WcMin(s, c);
                Money commit = AuctionBidding.CommitFrom(s, c, s.Tick);
                Money expectedCap = s.Cash[c] + s.Undrawn[c] - wcMin - commit;
                Money actualCap = AuctionBidding.ComputeBidCapacity(s, c);
                _o.WriteLine($"c={c}: cash={s.Cash[c].Raw} undrawn={s.Undrawn[c].Raw} wcMin={wcMin.Raw} " +
                             $"commit={commit.Raw} 期待cap={expectedCap.Raw} 実測cap={actualCap.Raw}");
                Assert.Equal(expectedCap, actualCap);
            }
        }

        // ══════════════════════════════════════════════════════════════════════
        //  C. プレイヤー経路（T0 の `SubmitBid` 受理判定）が生きた容量の境界で切り替わること
        // ══════════════════════════════════════════════════════════════════════

        [Fact]
        public void PlayerSubmitBid_ViaTickRunT0_AcceptsAtLiveCapacity_RejectsOneOverIt_AndWouldWronglyAcceptUnderOldFixedUndrawn()
        {
            WorldState s = DriveTo(BuildWorld(targetFixedAssetsRaw: 5_000_000_000L, targetCashRaw: 5_000_000_000L), 18);
            Assert.Equal(18, s.Tick.Value);

            Lot lot = FindNormalLot(s);
            EntityId playerCompany = new EntityId(Player + 1);

            Money wcMin = AuctionBidding.WcMin(s, Player);
            Money commit = AuctionBidding.CommitFrom(s, Player, s.Tick);
            Money liveCap = s.Cash[Player] + s.Undrawn[Player] - wcMin - commit;
            Assert.Equal(liveCap, AuctionBidding.ComputeBidCapacity(s, Player));   // 前提の再確認（B と同一式）

            Money acceptable = liveCap - AuctionBidding.DutyBuildout(s, Player, in lot);
            Money tooMuch = acceptable + new Money(1);
            Assert.True(acceptable.Raw >= lot.Reserve.Raw,
                $"前提: 生きた容量での上限入札額（{acceptable.Raw}）がリザーブ（{lot.Reserve.Raw}）以上であること");

            // ── 受理（境界ちょうど）──────────────────────────────────────────
            {
                var cmds = new List<ICommand> { new SubmitBid(playerCompany, lot.Id, acceptable) };
                TickResult res = Tick.Run(s, cmds);
                Assert.Empty(res.Rejected);
                Assert.Equal(acceptable.Raw, res.Next.Bids[Player].Raw);
            }

            // ── 拒否（境界 +1）────────────────────────────────────────────────
            {
                var cmds = new List<ICommand> { new SubmitBid(playerCompany, lot.Id, tooMuch) };
                TickResult res = Tick.Run(s, cmds);
                Assert.Single(res.Rejected);
                Assert.Equal(ReasonCode.NoCapacity, res.Rejected[0].Reason);
            }

            {
                Money oldFixtureCap = s.Cash[Player] + new Money(100_000_000_000L) - wcMin - commit;
                Assert.True(oldFixtureCap.Raw > liveCap.Raw,
                    "前提: 旧フィクスチャの固定 Undrawn（100B）による容量のほうが、生きた容量より大きいこと");
                Money bidSizedForOldFixedValue = oldFixtureCap - AuctionBidding.DutyBuildout(s, Player, in lot);

                var cmds = new List<ICommand> { new SubmitBid(playerCompany, lot.Id, bidSizedForOldFixedValue) };
                TickResult res = Tick.Run(s, cmds);
                Assert.Single(res.Rejected);
                Assert.Equal(ReasonCode.NoCapacity, res.Rejected[0].Reason);
            }
        }

        // ══════════════════════════════════════════════════════════════════════
        //  D. AI 経路（T8 の `AiBidPolicy.Submit`）が生きた容量に連動すること（差分検査）
        // ══════════════════════════════════════════════════════════════════════

        /// <summary>
        /// **差分検査（AUC-37 の `Perturb` と同型の手法）**: `Target` の `FixedAssets`（＝担保脚。
        /// `Undrawn` の唯一の可変入力）だけを 2 つの世界で変え、他は一切変えない。
        /// `WcMin`・`Commit`・市場ダイナミクス（`SubN`・`P`）は `FixedAssets` に依存しないため
        /// 両世界で同一に推移する ∴ **容量の差 ＝ `Undrawn` の差**が厳密に成立する。
        /// 両世界とも AI の入札が容量拘束（`V_i` 拘束ではない）であれば、
        /// **`Bids[Target]` の差もちょうど `Undrawn` の差に一致する**——
        /// これは `WcMin`／`Commit` を T8 の途中断面で再現する必要がない、より頑健な証拠である。
        /// </summary>
        [Fact]
        public void AiBid_ViaTickRunT8_TracksLiveUndrawnDelta_WhenCapacityBinds()
        {
            const long CashTarget = 5_000_000_000L;
            const long FaLow = 5_000_000_000L;
            // USO の政権別の率・市場の成長で余力が増え、250 億では V_i 拘束になったので 200 億（差 105 億 < V_i−(cap_low−K)）
            const long FaHigh = 20_000_000_000L;
            // 土台が設備を持つようになり（M3AuctionFixture）維持の分 WC_min が増えたので 2,500 億（cap − K がリザーブ以上に残る）
            const long PinnedCashAtT18 = 250_000_000_000L;

            // 2 世界を別々に 18 期進めると、AI の借入枠の差が設備投資・加入者の分岐を生み WcMin・Reserve が両世界でずれる
            // （31ac4a6a で法人税が期ごとに現金から出るようになってから）。同じ Tick 18 の状態を Clone し、high にだけ担保脚を足して軌道をそろえる。
            // Undrawn の再計算に製品の AvailableBorrowing を使うのは、T10 を回さずに Clone 直後の担保脚の差を Undrawn に反映するため
            // （この試験の本検査は T8 の入札が Undrawn に追うことで、Undrawn の値そのものは A 節が独立オラクルで確かめている）。
            WorldState b18 = DriveTo(BuildWorld(FaLow, CashTarget), 18);
            WorldState sLow = b18.Clone();
            WorldState sHigh = b18.Clone();
            FundCollateralLegViaPaidInCapital(sHigh, Target,
                BusinessEconomy.FixedAssets(sHigh, Target) + new Money(FaHigh - FaLow));
            sLow.Undrawn[Target] = BusinessEconomy.AvailableBorrowing(sLow, Target, MacroRates.Compute(sLow));
            sHigh.Undrawn[Target] = BusinessEconomy.AvailableBorrowing(sHigh, Target, MacroRates.Compute(sHigh));
            sLow.Cash[Target] = new Money(PinnedCashAtT18);
            sHigh.Cash[Target] = new Money(PinnedCashAtT18);

            // ── 前提: 他条件同一（ceteris paribus）─────────────────────────────
            Assert.Equal(sLow.Cash[Target].Raw, sHigh.Cash[Target].Raw);
            Assert.Equal(AuctionBidding.WcMin(sLow, Target).Raw, AuctionBidding.WcMin(sHigh, Target).Raw);
            Assert.Equal(AuctionBidding.CommitFrom(sLow, Target, sLow.Tick).Raw,
                         AuctionBidding.CommitFrom(sHigh, Target, sHigh.Tick).Raw);

            Money undrawnLow = sLow.Undrawn[Target];
            Money undrawnHigh = sHigh.Undrawn[Target];
            Money undrawnDelta = undrawnHigh - undrawnLow;
            _o.WriteLine($"Undrawn: low={undrawnLow.Raw} high={undrawnHigh.Raw} delta={undrawnDelta.Raw}");
            Assert.True(undrawnDelta.Raw > 0, "前提: high 世界の Undrawn が low より真に大きいこと");

            Lot lotLow = FindNormalLot(sLow);
            Lot lotHigh = FindNormalLot(sHigh);
            Assert.Equal(lotLow.Reserve.Raw, lotHigh.Reserve.Raw);       // AUC-19b: ロットは凍結されている
            Assert.Equal(lotLow.KBuildout.Raw, lotHigh.KBuildout.Raw);

            Money capLow = AuctionBidding.ComputeBidCapacity(sLow, Target);
            Money capHigh = AuctionBidding.ComputeBidCapacity(sHigh, Target);
            // 私的価値は会社の今の設備に依存する（0105160d の K_buildout の会社別化と同じ流れ）ので、2 世界の V_i は一致しない。両世界それぞれで容量拘束を確かめる
            Money vLow = AiBidPolicy.PrivateValue(sLow, P, Target, in lotLow);
            Money vHigh = AiBidPolicy.PrivateValue(sHigh, P, Target, in lotHigh);

            _o.WriteLine($"cap: low={capLow.Raw} high={capHigh.Raw} / V_i low={vLow.Raw} high={vHigh.Raw} / " +
                         $"K={lotLow.KBuildout.Raw} / Reserve={lotLow.Reserve.Raw}");

            // 前提: 両世界とも容量拘束であること（V_i 拘束だと差分が消える）。
            Assert.True(capLow.Raw - lotLow.KBuildout.Raw < vLow.Raw,
                "前提: low 世界は容量拘束であること（V_i 拘束だと Undrawn の変化が反映されない）");
            Assert.True(capHigh.Raw - lotHigh.KBuildout.Raw < vHigh.Raw,
                "前提: high 世界も容量拘束であること");
            // 前提: 容量拘束下の入札額（cap−K）がリザーブ以上であること（さもないと BelowReserve で入札 0）。
            Assert.True(capLow.Raw - lotLow.KBuildout.Raw >= lotLow.Reserve.Raw,
                "前提: low 世界の容量拘束入札額がリザーブ以上であること");

            TickResult resLow = Tick.Run(sLow, Array.Empty<ICommand>());
            TickResult resHigh = Tick.Run(sHigh, Array.Empty<ICommand>());

            long bidLow = resLow.Next.Bids[Target].Raw;
            long bidHigh = resHigh.Next.Bids[Target].Raw;
            _o.WriteLine($"AI bid: low={bidLow} high={bidHigh} delta={bidHigh - bidLow}");

            Assert.True(bidLow > 0, "前提: low 世界でも AI が入札していること（0 だと差分検査が成立しない）");
            Assert.True(bidHigh > 0, "前提: high 世界でも AI が入札していること");

            // ★本検査の核心: AI の入札額の差が、Undrawn の差にちょうど一致する
            //   （T8 の AiBidPolicy.Submit が生きた ComputeBidCapacity を経由していることの直接証拠）。
            Assert.Equal(undrawnDelta.Raw, bidHigh - bidLow);
        }
    }
}
