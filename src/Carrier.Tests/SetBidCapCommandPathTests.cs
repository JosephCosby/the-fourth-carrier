using System;
using System.Collections.Generic;
using Carrier.Core.Ai;
using Carrier.Core.Commands;
using Carrier.Core.Ledger;
using Carrier.Core.Model;
using Carrier.Core.Politics;
using Carrier.Core.TickPipeline;
using Xunit;
using Xunit.Abstractions;

namespace Carrier.Tests
{
    public sealed class SetBidCapCommandPathTests
    {
        private const int Player = M3AuctionFixture.PlayerSlot;   // 0
        private static readonly EntityId PlayerCo = new EntityId(Player + 1);

        private readonly ITestOutputHelper _o;
        public SetBidCapCommandPathTests(ITestOutputHelper o) => _o = o;

        // ── 補助 ────────────────────────────────────────────────────────────────

        /// <summary>`Tick.Run` を空コマンドで `untilTick` まで進める（`M3AuctionBidCapacityLiveWiringTests.DriveTo` と同型）。</summary>
        private static WorldState DriveTo(WorldState s, int untilTick)
        {
            while (s.Tick.Value < untilTick)
                s = Tick.Run(s, Array.Empty<ICommand>()).Next;
            return s;
        }

        private static Lot FindNormalLot(WorldState s)
        {
            foreach (Lot lot in s.ActiveLots)
                if (lot.PoolKind == PoolKind.Normal) return lot;
            throw new InvalidOperationException("Normal プールのロットが見つからない（前提が崩れている）");
        }

        private static string Describe(IReadOnlyList<Rejection> rejected)
        {
            if (rejected.Count == 0) return "(棄却なし)";
            var parts = new List<string>();
            foreach (Rejection r in rejected)
                parts.Add($"idx={r.CommandIndex} {r.Reason}({(int)r.Reason}) \"{r.Detail}\"");
            return string.Join(" | ", parts);
        }

        private void Dump(string label, TickResult res)
            => _o.WriteLine($"[{label}] Rejected={res.Rejected.Count}: {Describe(res.Rejected)}");

        // ══════════════════════════════════════════════════════════════════════
        //  A. `SetBidCap` 単体の到達性（コマンド経路で `#78 bid_cap` が書かれるか）
        // ══════════════════════════════════════════════════════════════════════

        [Fact]
        public void SetBidCap_ViaCommandPath_IsAcceptedAndWritesBidCap()
        {
            WorldState s = M3AuctionFixture.Create();
            Assert.Equal(0, s.BidCap[Player].Raw);   // 前提: 既定値 0

            var cap = new Money(50_000_000_000L);
            TickResult res = Tick.Run(s, new ICommand[] { new SetBidCap(PlayerCo, cap) });
            Dump("t=0 SetBidCap", res);
            _o.WriteLine($"BidCap[player] 実測={res.Next.BidCap[Player].Raw} 期待={cap.Raw}");

            Assert.True(res.Rejected.Count == 0,
                $"SetBidCap が棄却された: {Describe(res.Rejected)}");
            Assert.True(res.Next.BidCap[Player].Raw == cap.Raw,
                $"BidCap[player] 実測={res.Next.BidCap[Player].Raw} 期待={cap.Raw}");
        }

        /// <summary>
        /// **陰性対照（今緑）**: 同じ `Tick.Run` 経路で、処理系のある `C-04 SetAdBudget` は棄却されず
        /// 状態に反映される。∴ 上の棄却は経路や fixture の問題ではなく `SetBidCap` 固有である。
        /// </summary>
        [Fact]
        public void Control_SetAdBudget_ViaSameCommandPath_IsAcceptedAndApplied()
        {
            WorldState s = M3AuctionFixture.Create();
            const long bps = 123;
            Assert.NotEqual(bps, s.AdBudget[Player].Raw);   // 前提: 変化が観測できること

            TickResult res = Tick.Run(s, new ICommand[] { new SetAdBudget(PlayerCo, bps) });
            Dump("t=0 SetAdBudget", res);

            Assert.True(res.Rejected.Count == 0, $"SetAdBudget が棄却された: {Describe(res.Rejected)}");
            Assert.Equal(bps, res.Next.AdBudget[Player].Raw);
        }

        /// <summary>
        /// **新設 `ReasonCode.BidCapNegative`（値 16）の回帰止め**: `SetBidCap` の唯一の確定制約
        /// （T0）は下限 0 ——負値は `BidCapNegative` で棄却され、`s.BidCap[player]` は既定値 0 の
        /// ままであること。この検査が無いまま T0 の下限判定を壊しても他のテストは気づけない
        /// （`SetBidCap_ViaCommandPath_IsAcceptedAndWritesBidCap` は正の値しか通らない）。
        /// </summary>
        [Fact]
        public void SetBidCap_NegativeCap_IsRejectedWithBidCapNegative_AndBidCapStaysZero()
        {
            WorldState s = M3AuctionFixture.Create();
            Assert.Equal(0, s.BidCap[Player].Raw);   // 前提: 既定値 0

            var cap = new Money(-1L);
            TickResult res = Tick.Run(s, new ICommand[] { new SetBidCap(PlayerCo, cap) });
            Dump("t=0 SetBidCap(-1)", res);

            Assert.True(res.Rejected.Count == 1,
                $"棄却件数が 1 でない: {Describe(res.Rejected)}");
            Assert.Equal(ReasonCode.BidCapNegative, res.Rejected[0].Reason);
            Assert.Equal(0, res.Next.BidCap[Player].Raw);
        }

        // ══════════════════════════════════════════════════════════════════════
        //  B. 通しの帰結（tick 17 `SetBidCap` → tick 18 `SubmitBid` → tick 19 決済）
        // ══════════════════════════════════════════════════════════════════════

        [Fact]
        public void Player_SubmitBid_IsAccepted_WhenBidCapWasSetViaCommandInPriorTick()
        {
            WorldState s = DriveTo(M3AuctionFixture.Create(), 17);
            Assert.Equal(17, s.Tick.Value);

            // tick 17: 登録＋自己上限の設定（いずれもコマンド経路）
            var cap = new Money(long.MaxValue / 4);
            TickResult r17 = Tick.Run(s, new ICommand[]
            {
                new RegisterForAuction(PlayerCo),
                new SetBidCap(PlayerCo, cap),
            });
            Dump("t=17 RegisterForAuction+SetBidCap", r17);
            s = r17.Next;
            Assert.Equal(18, s.Tick.Value);
            _o.WriteLine($"t=18 開始時 BidCap[player]={s.BidCap[Player].Raw}");

            // tick 18: 入札フェーズ
            Lot lot = FindNormalLot(s);
            _o.WriteLine($"lot: id={lot.Id.Value} band={lot.Band} pool={lot.PoolKind} " +
                         $"reserve={lot.Reserve.Raw} K={lot.KBuildout.Raw}");
            _o.WriteLine($"player: cash={s.Cash[Player].Raw} undrawn={s.Undrawn[Player].Raw} " +
                         $"capacity={AuctionBidding.ComputeBidCapacity(s, Player).Raw} " +
                         $"freeCash={AuctionBidding.FreeCash(s, Player).Raw}");
            ReasonCode preCheck = AuctionBidding.CanSubmitBid(s, AuctionParams.Default, Player, in lot, lot.Reserve);
            _o.WriteLine($"CanSubmitBid(player, reserve) 事前判定={preCheck}({(int)preCheck})");

            TickResult r18 = Tick.Run(s, new ICommand[] { new SubmitBid(PlayerCo, lot.Id, lot.Reserve) });
            Dump("t=18 SubmitBid(reserve)", r18);

            // 対照の記録: 同一ティックの T8 で AI は入札できているか
            int aiBidders = 0;
            for (int c = 1; c <= M3AuctionFixture.LastIncumbent; c++)
            {
                _o.WriteLine($"  AI c={c} Bids={r18.Next.Bids[c].Raw} BidBondLocked={r18.Next.BidBondLocked[c].Raw}");
                if (r18.Next.Bids[c].Raw > 0) aiBidders++;
            }
            _o.WriteLine($"  player Bids={r18.Next.Bids[Player].Raw} BidBondLocked={r18.Next.BidBondLocked[Player].Raw} " +
                         $"/ AI 入札社数={aiBidders}");

            // tick 19: 決済結果の記録
            TickResult r19 = Tick.Run(r18.Next, Array.Empty<ICommand>());
            int playerWins = 0, aiWins = 0;
            foreach (GameEvent e in r19.Events)
                if (e is AuctionEvent.AuctionResult ar)
                {
                    _o.WriteLine($"  AuctionResult: company={ar.Company.Value} lot={ar.Lot.Value} pool={ar.Pool} clearing={ar.ClearingPrice.Raw}");
                    if (ar.Company.Value == Player + 1) playerWins++; else aiWins++;
                }
            _o.WriteLine($"t=19 決済: player 落札={playerWins} AI 落札={aiWins}");

            Assert.True(r18.Rejected.Count == 0,
                $"SubmitBid(reserve) が棄却された: {Describe(r18.Rejected)} " +
                $"（t=17 の棄却: {Describe(r17.Rejected)} / BidCap[player]={s.BidCap[Player].Raw} / " +
                $"AI 入札社数={aiBidders} / 決済 player={playerWins} AI={aiWins}）");
            Assert.Equal(lot.Reserve.Raw, r18.Next.Bids[Player].Raw);
        }

        [Fact]
        public void Player_ActuallyWinsTheAuction_WhenBidExceedsAllAiValuations()
        {
            WorldState s = DriveTo(M3AuctionFixture.Create(), 17);
            Assert.Equal(17, s.Tick.Value);

            var cap = new Money(1_000_000_000_000L);
            TickResult r17 = Tick.Run(s, new ICommand[]
            {
                new RegisterForAuction(PlayerCo),
                new SetBidCap(PlayerCo, cap),
            });
            Dump("t=17 RegisterForAuction+SetBidCap", r17);
            s = r17.Next;
            Assert.Equal(18, s.Tick.Value);

            Lot lot = FindNormalLot(s);
            // AI の入札額 min(V_i, C_i − K_duty,i) の最高を同じ状態から求め、それを 10 億上回る
            long aiMax = 0;
            for (int c = 1; c <= M3AuctionFixture.LastIncumbent; c++)
            {
                // AiBidPolicy.Submit と同じ条件の AI だけを数える（Active・プール一致・CanSubmitBid が None）
                if (!s.CompaniesArr[c].Active) continue;
                PoolKind aiPool = s.CompaniesArr[c].EverHeldLicense ? PoolKind.Normal : PoolKind.SetAside;
                if (aiPool != lot.PoolKind) continue;
                Money b = Money.Min(AiBidPolicy.PrivateValue(s, AuctionParams.Default, c, in lot),
                                    AuctionBidding.ComputeBidCapacity(s, c) - AuctionBidding.DutyBuildout(s, c, in lot));
                if (b.Raw <= 0) continue;
                if (AuctionBidding.CanSubmitBid(s, AuctionParams.Default, c, in lot, b) != ReasonCode.None) continue;
                if (b.Raw > aiMax) aiMax = b.Raw;
            }
            _o.WriteLine($"AI の入札額の最高={aiMax}");
            Assert.True(aiMax > 0, "AI がこの回に入札しない（比べにならない）");
            var bid = new Money(aiMax + 1_000_000_000L);
            // プレイヤーの余力が AI に届くよう、増資として現金と払込資本を同額足す（貸借は釣り合ったまま）
            var add = new Money(bid.Raw * 2);
            s.Cash[Player] += add;
            s.Accounts[WorldState.IdxCA(Player, AccountInfo.Index(Account.A01_Cash))] += add;
            s.Accounts[WorldState.IdxCA(Player, AccountInfo.Index(Account.E01_PaidInCapital))] -= add;
            s.EquityPaid[Player] += add;
            ReasonCode preCheck = AuctionBidding.CanSubmitBid(s, AuctionParams.Default, Player, in lot, bid);
            _o.WriteLine($"CanSubmitBid(player, {bid.Raw}) 事前判定={preCheck}({(int)preCheck})");

            TickResult r18 = Tick.Run(s, new ICommand[] { new SubmitBid(PlayerCo, lot.Id, bid) });
            Dump("t=18 SubmitBid(90B)", r18);
            Assert.True(r18.Rejected.Count == 0,
                $"SubmitBid({bid.Raw}) が棄却された: {Describe(r18.Rejected)}（事前判定={preCheck}）");

            TickResult r19 = Tick.Run(r18.Next, Array.Empty<ICommand>());
            int playerWins = 0;
            foreach (GameEvent e in r19.Events)
                if (e is AuctionEvent.AuctionResult ar)
                {
                    _o.WriteLine($"  AuctionResult: company={ar.Company.Value} lot={ar.Lot.Value} pool={ar.Pool} clearing={ar.ClearingPrice.Raw}");
                    if (ar.Company.Value == Player + 1) playerWins++;
                }
            _o.WriteLine($"t=19 決済: player 落札={playerWins}");

            Assert.True(playerWins >= 1,
                $"プレイヤーが 1 件も落札していない（{bid.Raw} の入札で AI 最高 {aiMax} を上回るはずだった）: "
                + $"落札={playerWins}");
        }

        /// <summary>
        /// **陰性対照（今緑）**: 同じ世界・同じティックで AI の入札は T8 経路で受理され、
        /// 決済で AI が落札する。∴ オークション自体は生きており、封じられているのはプレイヤーだけである。
        /// </summary>
        [Fact]
        public void Control_AiBidsAreAcceptedAndAiWins_InTheSameWorld()
        {
            WorldState s = DriveTo(M3AuctionFixture.Create(), 18);
            Assert.Equal(18, s.Tick.Value);
            Assert.True(s.ActiveLots.Count > 0, "前提: 入札フェーズにロットが存在すること");

            TickResult r18 = Tick.Run(s, Array.Empty<ICommand>());
            int aiBidders = 0;
            for (int c = 1; c <= M3AuctionFixture.LastIncumbent; c++)
            {
                _o.WriteLine($"  AI c={c} Bids={r18.Next.Bids[c].Raw}");
                if (r18.Next.Bids[c].Raw > 0) aiBidders++;
            }
            Assert.True(aiBidders >= 1, $"AI が 1 社も入札していない（入札社数={aiBidders}）");

            TickResult r19 = Tick.Run(r18.Next, Array.Empty<ICommand>());
            int aiWins = 0;
            foreach (GameEvent e in r19.Events)
                if (e is AuctionEvent.AuctionResult ar && ar.Company.Value != Player + 1)
                {
                    _o.WriteLine($"  AuctionResult: company={ar.Company.Value} clearing={ar.ClearingPrice.Raw}");
                    aiWins++;
                }
            Assert.True(aiWins >= 1, $"AI が 1 社も落札していない（落札数={aiWins}）");
        }
    }
}
