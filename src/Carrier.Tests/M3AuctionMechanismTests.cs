using System;
using System.Collections.Generic;
using Carrier.Core.Ai;
using Carrier.Core.Commands;
using Carrier.Core.Ledger;
using Carrier.Core.Model;
using Carrier.Core.Politics;
using Carrier.Core.TickPipeline;
using Carrier.Verification;
using Xunit;

namespace Carrier.Tests
{
    /// <summary>
    /// M3 オークション機構の検査（`33` §2 の条文 → `40-03` §3 の写像）。
    /// 裏技耐性の検査は <see cref="M3AuctionExploitTests"/> に分けてある。
    /// </summary>
    public class M3AuctionMechanismTests
    {
        private static readonly AuctionParams P = AuctionParams.Default;

        // ══════════════════════════════════════════════════════════════════════
        //  A. 部長裁定 3（OQ-D → D-1）—— 反復順序が結果に影響しないこと
        // ══════════════════════════════════════════════════════════════════════

        /// <summary>
        /// **裁定 3 の条件**: 「順序が結果に影響しない」は**主張であって検査されていない」ため、機械で固定する。
        /// 各社の `b ＝ min(V_i, C_i − K)` は自社状態のみから決まり、`CanSubmitBid` の 6 条件も
        /// 他社の入札に依存しない ⇒ **AI ループの順序を反転しても結果は同一**でなければならない。
        /// 同着（`AUC-10` タイブレーク）を通る経路も含めて、決済まで通して比較する。
        /// </summary>
        [Fact]
        public void D1_AiBidRoundOrderDoesNotAffectAnyOutcome()
        {
            WorldState Prepare()
            {
                var w = M3AuctionFixture.Create();
                var b = new LedgerBuffer();
                var e = new EventBuffer();
                w.Tick = new TickIndex(11); AuctionEngine.Step(w, P, b, e);
                w.Tick = new TickIndex(15); AuctionEngine.Step(w, P, b, e);
                M3AuctionFixture.CloseBondAccounts(w, b);
                w.Tick = new TickIndex(18);
                return w;
            }

            var sAsc = Prepare();
            var sDesc = Prepare();
            int band = AuctionCalendar.BandOf(sAsc.AuctionIndex);

            var bufAsc = new LedgerBuffer(); var evAsc = new EventBuffer();
            var bufDesc = new LedgerBuffer(); var evDesc = new EventBuffer();

            Span<int> asc = stackalloc int[Dim.Companies];
            Span<int> desc = stackalloc int[Dim.Companies];
            for (int i = 0; i < Dim.Companies; i++) { asc[i] = i; desc[i] = Dim.Companies - 1 - i; }

            AuctionEngine.RunAiBidRound(sAsc, P, band, bufAsc, evAsc, asc);
            AuctionEngine.RunAiBidRound(sDesc, P, band, bufDesc, evDesc, desc);

            // ① 入札の集合が同一
            int bidders = 0;
            for (int c = 0; c < Dim.Companies; c++)
            {
                Assert.Equal(sAsc.Bids[c].Raw, sDesc.Bids[c].Raw);
                if (sAsc.Bids[c].Raw != 0) bidders++;
            }
            Assert.True(bidders >= 2, $"前提: 2 社以上が入札していること（実測 {bidders}）");

            // ② 仕訳の合計が会社別・勘定別に同一（順序は変わるが合計は変わらない）
            Assert.Equal(M3AuctionFixture.LedgerTotals(bufAsc), M3AuctionFixture.LedgerTotals(bufDesc));

            // ③ 決済まで通しても同一（落札者・決定価格・免許）
            M3AuctionFixture.CloseBondAccounts(sAsc, bufAsc);
            M3AuctionFixture.CloseBondAccounts(sDesc, bufDesc);
            sAsc.Tick = new TickIndex(19); sDesc.Tick = new TickIndex(19);
            AuctionSettlement.Settle(sAsc, P, band, bufAsc, evAsc);
            AuctionSettlement.Settle(sDesc, P, band, bufDesc, evDesc);

            Assert.Equal(Winners(evAsc), Winners(evDesc));
            Assert.Equal(M3AuctionFixture.LedgerTotals(bufAsc), M3AuctionFixture.LedgerTotals(bufDesc));
            for (int c = 0; c < Dim.Companies; c++) Assert.Equal(sAsc.Cash[c].Raw, sDesc.Cash[c].Raw);
            Assert.Equal(sAsc.Licenses.Count, sDesc.Licenses.Count);
        }

        private static List<string> Winners(EventBuffer ev)
        {
            var l = new List<string>();
            foreach (var e in ev.Items)
                if (e is AuctionEvent.AuctionResult r)
                    l.Add($"{r.Company.Value}:{r.Lot.Value}:{r.ClearingPrice.Raw}:{(int)r.Pool}");
            l.Sort(StringComparer.Ordinal);
            return l;
        }

        // ══════════════════════════════════════════════════════════════════════
        //  B. 規律 X-1 ＝ CHK-07 —— 公的な式にプレイヤーが支配する量を入れない
        // ══════════════════════════════════════════════════════════════════════

        [Fact]
        public void Chk07_PlayerCannotMoveVpubOrReserve()
        {
            var s = M3AuctionFixture.Create();
            Money vBefore = AuctionValuation.ComputeVpub(s, P, 2);
            Money arpuBefore = AuctionValuation.ArpuRef(s);

            // プレイヤーだけ料金を半減し、加入者を 2 倍にする（A-2 の攻撃形）
            for (int m = 0; m < Dim.Markets; m++)
                for (int g = 0; g < Dim.Segments; g++)
                {
                    int i = WorldState.IdxCMS(0, m, g);
                    s.P[i] = new Money(s.P[i].Raw / 2);
                    s.SubN[i] *= 2;
                }

            Assert.Equal(arpuBefore.Raw, AuctionValuation.ArpuRef(s).Raw);
            Assert.Equal(vBefore.Raw, AuctionValuation.ComputeVpub(s, P, 2).Raw);

            Assert.NotEqual(arpuBefore.Raw, ArpuIncludingPlayer(s));
        }

        private static long ArpuIncludingPlayer(WorldState s)
        {
            Int128 num = Int128.Zero; long den = 0;
            for (int c = 0; c < Dim.Companies; c++)
                for (int m = 0; m < Dim.Markets; m++)
                    for (int g = 0; g < Dim.Segments; g++)
                    {
                        int i = WorldState.IdxCMS(c, m, g);
                        long n = s.SubN[i];
                        if (n <= 0) continue;
                        num += (Int128)s.P[i].Raw * n; den += n;
                    }
            return den <= 0 ? 0 : (long)(num / den);
        }

        // ══════════════════════════════════════════════════════════════════════
        //  C. AUC-4／AUC-5（INV-LOT）・AUC-21・AUC-9b
        // ══════════════════════════════════════════════════════════════════════

        /// <summary>
        /// `Announce` が AUC-4（`N_lots ＝ clamp(n_op−1, 1, 5)`）と
        /// **CHK-01 ＝ INV-LOT（開放プール限定）**・**CHK-02 ＝ INV-BAND** を満たすこと。
        /// </summary>
        [Fact]
        public void Announce_SatisfiesAuc4_InvLot_InvBand()
        {
            var s = M3AuctionFixture.Create();
            var ev = new EventBuffer();
            s.Tick = new TickIndex(11);
            AuctionAnnounce.Announce(s, P, ev);

            Assert.Equal(5, AuctionValuation.CountActiveLicensedOperators(s));   // 0〜4
            Assert.Equal(3, s.ActiveLots.Count);                                  // 5−1 = 4 を INV-LOT（開放の適格 4 者 − 1）で 3 に
            Assert.True(AuctionInvariants.CheckInvLot(s, 0, out string d1), d1);
            Assert.True(AuctionInvariants.CheckInvBand(s, out string d2), d2);

            // トリガ非発動なので set-aside は 0 枚（AUC-26b）
            Assert.Equal(0, AuctionAnnounce.CountSetAsideLots(s, 0));
        }

        /// <summary>
        /// **AUC-21**: set-aside ロットのリザーブ ＝ `ceil(0.5 × R_open)`。
        /// トリガを立てて参入枠が残っている局面で検査する。
        /// </summary>
        [Fact]
        public void Auc21_SetAsideReserveIsHalfOfOpen()
        {
            var s = M3AuctionFixture.Create();
            s.SetasideTriggerActive = true;
            s.EntrantsUsed = 0;
            var ev = new EventBuffer();
            s.Tick = new TickIndex(11);
            AuctionAnnounce.Announce(s, P, ev);

            Money open = Money.Zero, sa = Money.Zero;
            foreach (var lot in s.ActiveLots)
                if (lot.PoolKind == PoolKind.Normal) open = lot.Reserve; else sa = lot.Reserve;

            Assert.True(sa.Raw > 0, "set-aside ロットが供出されていること");
            Assert.True(open.Raw > 0, "開放ロットが供出されていること");
            Assert.Equal(Round.Ceil(open, 1, 2).Raw, sa.Raw);
        }

        /// <summary>AUC-6: 単独入札者の全国シェアが T_share 未満なら、告知の R と義務ティアのまま（再凍結しない）</summary>
        [Fact]
        public void Auc6_NonDominantSoleBidder_KeepsTheAnnouncedReserveAndTier()
        {
            var s = M3AuctionFixture.Create();
            for (int c = 1; c < Dim.Companies; c++)
            {
                Company co = s.CompaniesArr[c];
                co.EverHeldLicense = false;
                s.CompaniesArr[c] = co;
            }
            var ev = new EventBuffer();
            s.Tick = new TickIndex(11);
            AuctionAnnounce.Announce(s, P, ev);
            Lot before = s.ActiveLots[0];
            Assert.True(AuctionValuation.NationalShare(s, 0) < P.TShare[(int)s.Regime], "前提: 単独入札者のシェアが T_share 未満");

            s.Tick = new TickIndex(15);
            AuctionAnnounce.CloseRegistry(s, P, 0, ev);
            Lot after = s.ActiveLots[0];

            Assert.Equal(before.Reserve.Raw, after.Reserve.Raw);
            Assert.Equal(before.Tier, after.Tier);
            foreach (var e in ev.Items) Assert.False(e is AuctionEvent.SoleBidderRepricing);
        }

        /// <summary>
        /// **AUC-6／AUC-6b ＝ CHK-19**: 開放プールの適格者が 1 者のみで全国シェアが T_share 以上なら、
        /// `reserve` は `ceil((ρ_high + Δρ) × V_pub)` へ、`tier` は最上位へ、
        /// `k_buildout` はティア係数比で引き上がること。**`V_pub` は再評価しない。**
        /// </summary>
        [Fact]
        public void Chk19_SoleBidderRepricingRaisesReserveTierAndBuildout()
        {
            var s = M3AuctionFixture.Create();
            // 開放適格を 1 者だけにする（0 のみ ever_held_license = true）
            for (int c = 1; c < Dim.Companies; c++)
            {
                Company co = s.CompaniesArr[c];
                co.EverHeldLicense = false;
                s.CompaniesArr[c] = co;
            }
            M3AuctionFixture.MakeDominant(s, 0);                              // AUC-6 は支配的な単独入札者だけ
            var ev = new EventBuffer();
            s.Tick = new TickIndex(11);
            AuctionAnnounce.Announce(s, P, ev);
            Lot before = s.ActiveLots[0];

            s.Tick = new TickIndex(15);
            AuctionAnnounce.CloseRegistry(s, P, 0, ev);
            Lot after = s.ActiveLots[0];

            Assert.Equal(before.VPub.Raw, after.VPub.Raw);                   // V_pub は据え置き
            Assert.Equal(AuctionParams.TierHigh, after.Tier);                // 最上位へ
            Assert.True(after.Reserve.Raw > before.Reserve.Raw, "reserve が引き上がること");
            Assert.True(after.KBuildout.Raw > before.KBuildout.Raw, "k_buildout が増加すること");

            Money expected = Fx.MulToMoney(after.VPub, P.RhoSoleBidder(s.Regime), Rounding.Ceiling);
            Assert.Equal(expected.Raw, after.Reserve.Raw);

            bool announced = false;
            foreach (var e in ev.Items) if (e is AuctionEvent.SoleBidderRepricing) announced = true;
            Assert.True(announced, "SoleBidderRepricing を発行すること（黙って値を変えない）");
        }

        // ══════════════════════════════════════════════════════════════════════
        //  D. AUC-9（第二価格）・AUC-11・裁定 1（B-1）
        // ══════════════════════════════════════════════════════════════════════

        /// <summary>
        /// **AUC-9／AUC-11**: 落札者は全員が同一の `P_clear` を支払い、
        /// `P_clear` は「第 (N_open+1) 位の価格算入額」と `R` の大きい方に一致すること
        /// （`cap` は不活性であるため拘束しない ＝ C-BETA）。
        /// **CHK-03**: `Σ 現金減少 ＝ P_clear × 落札者数` に厳密一致すること。
        /// </summary>
        [Fact]
        public void Auc9_SecondPriceAndUniformPayment()
        {
            var s = M3AuctionFixture.Create();
            M3AuctionFixture.DropPlayer(s);
            // 未使用の枠は本番と同じく決済で実際に借りられる額にそろえる（この世界は利益が無く 0）。手で置いた枠のままだと AI が払えない額まで入れる（AUC-31・AUC-8c）
            for (int c = 0; c < Dim.Companies; c++) s.Undrawn[c] = Money.Zero;
            var buf = new LedgerBuffer();
            var ev = new EventBuffer();
            for (int t = 11; t <= 18; t++)
            {
                s.Tick = new TickIndex(t);
                AuctionEngine.Step(s, P, buf, ev);
                M3AuctionFixture.CloseBondAccounts(s, buf);
            }

            // 有効入札を降順に並べ、N_open + 1 位を求める（期待値の独立計算。N_open はロットの数で、決済では削らない・AUC-5）
            var bids = new List<long>();
            for (int c = 0; c < Dim.Companies; c++)
                if (s.Bids[c].Raw != 0 && AuctionBidding.IsEligible(s, c, PoolKind.Normal)) bids.Add(s.Bids[c].Raw);
            bids.Sort(); bids.Reverse();
            int nEff = AuctionAnnounce.CountLots(s, 0);
            Assert.True(bids.Count > nEff, $"前提: 有効入札 {bids.Count} がロット {nEff} より多い（第二価格が R でなく次点で決まる）");
            long expected = bids[nEff];
            if (expected < s.ActiveLots[0].Reserve.Raw) expected = s.ActiveLots[0].Reserve.Raw;

            var settleBuf = new LedgerBuffer();
            s.Tick = new TickIndex(19);
            AuctionSettlement.Settle(s, P, 0, settleBuf, ev);

            var prices = new List<long>();
            foreach (var e in ev.Items) if (e is AuctionEvent.AuctionResult r) prices.Add(r.ClearingPrice.Raw);
            Assert.NotEmpty(prices);
            foreach (long p in prices) Assert.Equal(expected, p);          // AUC-11: 全員同一

            // CHK-03: S6 の現金減少合計 ＝ P_clear × 落札者数
            long s6CashOut = 0;
            for (int i = 0; i < settleBuf.Count; i++)
            {
                ref readonly JournalEntry e = ref settleBuf.At(i);
                if (e.Account == Account.A01_Cash && e.Fs == FsCode.S6) s6CashOut += -e.Amount.Raw;
            }
            Assert.Equal(expected * prices.Count, s6CashOut);

            // cap は拘束していないこと（C-BETA）
            foreach (var e in ev.Items) Assert.False(e is AuctionEvent.CapBoundDiagnostic, "cap が拘束した（C-BETA 較正不足）");
        }

        [Fact]
        public void B1_BidsClearedAtSettle_SoTheNextAuctionIsNotLockedOut()
        {
            var s = M3AuctionFixture.Create();
            M3AuctionFixture.DropPlayer(s);   // 1 周目で 1 者が負け、2 周目にも需要が残る形にする
            var buf = new LedgerBuffer();
            var ev = new EventBuffer();
            for (int t = 11; t <= 19; t++)
            {
                s.Tick = new TickIndex(t);
                AuctionEngine.Step(s, P, buf, ev);
                M3AuctionFixture.CloseBondAccounts(s, buf);
            }
            for (int c = 0; c < Dim.Companies; c++) Assert.Equal(0, s.Bids[c].Raw);

            // 2 周目（次の 20 ティック）でも入札が成立すること
            int bidders2 = 0;
            for (int t = 31; t <= 38; t++)
            {
                s.Tick = new TickIndex(t);
                AuctionEngine.Step(s, P, buf, ev);
                M3AuctionFixture.CloseBondAccounts(s, buf);
            }
            for (int c = 0; c < Dim.Companies; c++) if (s.Bids[c].Raw != 0) bidders2++;
            // DEC-076: 1 周目で世代を獲得した AI は 2 周目で入札しない（需要ゼロ）ため、閾値は残存者数まで下がる。
            Assert.True(bidders2 >= 1, $"2 回目のオークションで入札が成立すること（実測 {bidders2} 社）");

            var s2 = M3AuctionFixture.Create();
            s2.Tick = new TickIndex(18);
            Lot lot = M3AuctionFixture.MakeLot(s2, PoolKind.Normal,
                new Money(10_000_000_000L), new Money(1_000_000_000L));
            for (int c = 0; c < Dim.Companies; c++) s2.Bids[c] = new Money(1);   // 前回の残骸
            int lockedOut = 0;
            for (int c = 0; c <= M3AuctionFixture.LastIncumbent; c++)
                if (AuctionBidding.CanSubmitBid(s2, P, c, in lot, new Money(20_000_000_000L)) == ReasonCode.AlreadyBid)
                    lockedOut++;
            Assert.Equal(M3AuctionFixture.LastIncumbent + 1, lockedOut);
        }

        // ══════════════════════════════════════════════════════════════════════
        //  E. AUC-38 ＝ CHK-20（義務 capex の按分）
        // ══════════════════════════════════════════════════════════════════════

        /// <summary>
        /// **CHK-20**: AI の落札のたびに `Σ_m CapexOrderPlaced.amount == lot.k_buildout` に**厳密一致**し、
        /// `market` が 6 マーケットの部分集合で `amount > 0` であること。
        /// **プレイヤーの落札は対象外**（`33` §2.7.5 は「AI が落札した場合」の条文。裁定 1 (iv)）。
        /// </summary>
        [Fact]
        public void Chk20_BuildoutCommitmentSumsExactlyAndExcludesPlayer()
        {
            var s = M3AuctionFixture.Create();
            var ev = new EventBuffer();
            var lot = new Lot
            {
                Id = new EntityId(999), Band = 0, Gen = 2, PoolKind = PoolKind.Normal,
                VPub = new Money(400_000_000_000L), Reserve = new Money(1),
                Tier = AuctionParams.TierLow, KBuildout = new Money(100_000_000_007L),   // 端数の出る額
            };

            AuctionSettlement.RegisterBuildoutCommitment(s, new EntityId(2), in lot, ev);

            long sum = 0; int count = 0;
            foreach (var e in ev.Items)
                if (e is AuctionEvent.CapexOrderPlaced cp)
                {
                    Assert.InRange(cp.Market, 0, Dim.Markets - 1);
                    Assert.True(cp.Amount.Raw > 0, "0 額は発行しない");
                    Assert.Equal(2, cp.Gen);
                    sum += cp.Amount.Raw; count++;
                }
            Assert.True(count > 0);
            Assert.Equal(lot.KBuildout.Raw, sum);                 // ★厳密一致（要件 (i)）

            // 決定的であること（同じ入力で同じ出力。乱数を引かない ＝ 要件 (ii)）
            var ev2 = new EventBuffer();
            var s2 = M3AuctionFixture.Create();
            AuctionSettlement.RegisterBuildoutCommitment(s2, new EntityId(2), in lot, ev2);
            Assert.Equal(Dump(ev), Dump(ev2));
        }

        private static List<string> Dump(EventBuffer ev)
        {
            var l = new List<string>();
            foreach (var e in ev.Items)
                if (e is AuctionEvent.CapexOrderPlaced cp) l.Add($"{cp.Market}:{cp.Amount.Raw}");
            return l;
        }

        /// <summary>プレイヤーが落札しても `CapexOrder` は 1 件も積まれないこと（裁定 1 (iv)・FR-201）。</summary>
        [Fact]
        public void Auc38_PlayerWinDoesNotAutoPlaceCapex()
        {
            var s = M3AuctionFixture.Create();
            var buf = new LedgerBuffer();
            var ev = new EventBuffer();
            s.Tick = new TickIndex(11); AuctionEngine.Step(s, P, buf, ev);
            s.Tick = new TickIndex(15); AuctionEngine.Step(s, P, buf, ev);
            Lot lot = s.ActiveLots[0];

            s.BidCap[0] = new Money(long.MaxValue / 4);
            s.Tick = new TickIndex(18);
            AuctionBidding.AcceptBids(s, P, 0, in lot, lot.Reserve, buf, ev);
            M3AuctionFixture.CloseBondAccounts(s, buf);

            int before = s.CapexOrders.Count;
            s.Tick = new TickIndex(19);
            AuctionSettlement.Settle(s, P, 0, buf, ev);

            bool playerWon = false;
            foreach (var e in ev.Items)
                if (e is AuctionEvent.AuctionResult r && r.Company.Value == 1) playerWon = true;
            Assert.True(playerWon, "前提: プレイヤーが落札していること");

            foreach (var e in ev.Items)
                if (e is AuctionEvent.CapexOrderPlaced cp)
                    Assert.NotEqual(1, cp.Company.Value);   // プレイヤー（EntityId 1）には発行しない
            Assert.Equal(before, s.CapexOrders.Count);
        }

        // ══════════════════════════════════════════════════════════════════════
        //  F. AUC-8c（デフォルト処理）
        // ══════════════════════════════════════════════════════════════════════

        /// <summary>
        /// **AUC-8c**: 落札代金を払えない落札者は ①保証金を没収（**S7**・どの主体の現金も増やさない）
        /// ②当該ロットは規制当局へ ③20 ティック資格停止。**繰り上げ落札を行わない**（AUC-8c-2）。
        /// </summary>
        [Fact]
        public void Auc8c_DefaultForfeitsBondAndReturnsLot_WithoutPromotingRunnerUp()
        {
            var s = M3AuctionFixture.Create();
            M3AuctionFixture.DropPlayer(s);   // 資格者が全員入札し次点が残る形（繰り上げなしを試す）
            // 未使用の枠は本番と同じく決済で実際に借りられる額にそろえる（この世界は利益が無く 0）。手で置いた枠のままだと AI が払えない額まで入れる（AUC-31・AUC-8c）
            for (int c = 0; c < Dim.Companies; c++) s.Undrawn[c] = Money.Zero;
            var buf = new LedgerBuffer();
            var ev = new EventBuffer();
            for (int t = 11; t <= 18; t++)
            {
                s.Tick = new TickIndex(t);
                AuctionEngine.Step(s, P, buf, ev);
                M3AuctionFixture.CloseBondAccounts(s, buf);
            }
            // 最上位入札者の現金を枯らす
            int top = -1; long best = 0;
            for (int c = 0; c < Dim.Companies; c++) if (s.Bids[c].Raw > best) { best = s.Bids[c].Raw; top = c; }
            Assert.True(top >= 0);
            s.Cash[top] = new Money(1);

            // 決済前のロット数と、有効入札から定まる落札枠（Settle はロットを消費するため先に測る）
            int lotsBefore = AuctionAnnounce.CountLots(s, 0);
            int validBefore = 0;
            for (int c = 0; c < Dim.Companies; c++)
                if (s.Bids[c].Raw != 0 && AuctionBidding.IsEligible(s, c, PoolKind.Normal)
                    && s.Bids[c] >= s.ActiveLots[0].Reserve) validBefore++;
            int expectedWinnerSlots = lotsBefore < validBefore ? lotsBefore : validBefore;   // 決済では削らない（AUC-5）
            Assert.True(expectedWinnerSlots >= 2, $"前提: 落札枠が 2 以上（実測 {expectedWinnerSlots}）");
            Assert.True(validBefore > lotsBefore, $"前提: 次点がいる（有効入札 {validBefore}・ロット {lotsBefore}）");

            var settleBuf = new LedgerBuffer();
            var settleEv = new EventBuffer();
            int carriedBefore = s.CarriedLots.Count;
            s.Tick = new TickIndex(19);
            AuctionSettlement.Settle(s, P, 0, settleBuf, settleEv);
            Assert.Equal(carriedBefore + 1, s.CarriedLots.Count);   // AUC-8c ②: 決済不能のロットは次の同じ帯域の競りへ繰り越す

            bool returned = false, suspended = false;
            foreach (var e in settleEv.Items)
            {
                if (e is AuctionEvent.LotReturnedToRegulator) returned = true;
                if (e is AuctionEvent.BidderSuspended bs && bs.Company.Value == top + 1)
                {
                    suspended = true;
                    int want = 0;
                    for (int i = 0; want <= 19; i++) want = AuctionCalendar.NormalSettleTick(s.MasterSeed, i).Value;
                    Assert.Equal(want, bs.Until.Value);   // 期 19 の後の最初の通常の競りの決済まで（競りの回で数える）
                    Assert.Equal(bs.Until.Value, s.BidderSuspendedUntil[top]);
                }
            }
            Assert.True(returned, "AUC-8c ②: ロットが規制当局へ戻ること");
            Assert.True(suspended, "AUC-8c ③: 次の通常オークションまでの資格停止が発行されること");

            // ①没収は S7・P-15 借方（faucet ではない ＝ どの主体の現金も増やさない）
            long p15 = 0, a02 = 0;
            for (int i = 0; i < settleBuf.Count; i++)
            {
                ref readonly JournalEntry e = ref settleBuf.At(i);
                if (e.Company.Value != top + 1) continue;
                if (e.Account == Account.P15_FinesAndFees && e.Fs == FsCode.S7) p15 += e.Amount.Raw;
                if (e.Account == Account.A02_RestrictedCashBidBond && e.Fs == FsCode.S7) a02 += e.Amount.Raw;
            }
            Assert.True(p15 > 0, "没収が P-15 に計上されること");
            Assert.Equal(p15, -a02);

            // **AUC-8c-2: 繰り上げ落札を行わない。**
            // 落札枠 expectedWinnerSlots のうち 1 者がデフォルトしたので、成立した落札は 1 件少ない。
            // 次順位者へ回していれば枠と同数になるはずであり、そうなっていないことで検証する。
            int wins = 0;
            var winnerIds = new List<int>();
            foreach (var e in settleEv.Items)
                if (e is AuctionEvent.AuctionResult r) { wins++; winnerIds.Add(r.Company.Value); }
            Assert.Equal(expectedWinnerSlots - 1, wins);
            Assert.DoesNotContain(top + 1, winnerIds);   // デフォルト者は落札者に含まれない
        }

        // ══════════════════════════════════════════════════════════════════════
        //  G. フェーズ暦（`33` §11.2 段 14・AUC-17e）
        // ══════════════════════════════════════════════════════════════════════

        // 通常オークションは phase 19 で、開く周期がシードで決まる（20 期が約 80%・40 期が約 20%・連続の見送りなし。PL 裁定 J1）
        [Fact]
        public void NormalAuction_IsIrregular_SkipsSomeCyclesAtPhase19()
        {
            int skipped = 0, n = 0;
            for (long seed = 1; seed <= 200; seed++)
            {
                for (int i = 0; i < 6; i++)
                {
                    int gap = AuctionCalendar.NormalSettleTick(seed, i + 1).Value - AuctionCalendar.NormalSettleTick(seed, i).Value;
                    Assert.True(gap == 20 || gap == 40, "gap " + gap);
                    Assert.Equal(19, AuctionCalendar.PhaseOf(AuctionCalendar.NormalSettleTick(seed, i + 1)));
                    if (gap == 40) skipped++;
                    n++;
                }
                Assert.Equal(AuctionCalendar.NormalSettleTick(seed, 3), AuctionCalendar.NormalSettleTick(seed, 3));
            }
            Assert.InRange(skipped * 100 / n, 15, 25);
        }

        // 臨時は通常の開催・見送りに関わらず、phase 18 の告知から 8 期後の phase 6 に決済する（重なりで送らない。PL 裁定 answer-v8 の K1）
        [Fact]
        public void ExtraordinaryAuction_SettlesEightAfterNotice_WhetherNormalCycleOpensOrSkips()
        {
            bool sawOpen = false, sawSkip = false;
            for (long seed = 1; seed <= 50; seed++)
            {
                var settles = new HashSet<int>();
                for (int i = 0; i < 8; i++) settles.Add(AuctionCalendar.NormalSettleTick(seed, i).Value);
                for (int notice = 18; notice < 160; notice += 20)
                {
                    bool normalOpens = settles.Contains(notice + 1);
                    if (normalOpens) sawOpen = true; else sawSkip = true;
                    Assert.Equal(AuctionStage.Announce, AuctionCalendar.ExtraordinaryStageAt(AuctionCalendar.PhaseOf(new TickIndex(notice))));
                    TickIndex settle = AuctionCalendar.FirstPhase6AtLeastNTicksAfter(new TickIndex(notice), 8);
                    Assert.Equal(notice + 8, settle.Value);
                    Assert.Equal(AuctionStage.Settle, AuctionCalendar.ExtraordinaryStageAt(AuctionCalendar.PhaseOf(settle)));
                }
            }
            Assert.True(sawOpen && sawSkip);
        }

        [Fact]
        public void Calendar_MatchesTheNormativePhaseTable()
        {
            // 通常は不定期（32 点の 19）: 段は決済からの相対 −8／−4／−1／0。初回の決済は t=19
            var first = new TickIndex(19);
            Assert.Equal(first, AuctionCalendar.NormalSettleTick(12345L, 0));
            Assert.Equal(AuctionStage.Announce, AuctionCalendar.NormalStageAt(new TickIndex(11), first));
            Assert.Equal(AuctionStage.CloseRegistry, AuctionCalendar.NormalStageAt(new TickIndex(15), first));
            Assert.Equal(AuctionStage.AcceptBids, AuctionCalendar.NormalStageAt(new TickIndex(18), first));
            Assert.Equal(AuctionStage.Settle, AuctionCalendar.NormalStageAt(first, first));
            Assert.Equal(AuctionStage.None, AuctionCalendar.NormalStageAt(new TickIndex(0), first));

            // AUC-17e: 決済 −8／−4／−1 の相対オフセット
            Assert.Equal(AuctionStage.Announce, AuctionCalendar.ExtraordinaryStageAt(18));
            Assert.Equal(AuctionStage.CloseRegistry, AuctionCalendar.ExtraordinaryStageAt(2));
            Assert.Equal(AuctionStage.AcceptBids, AuctionCalendar.ExtraordinaryStageAt(5));
            Assert.Equal(AuctionStage.Settle, AuctionCalendar.ExtraordinaryStageAt(6));

            // 「予告から 8 ティック以上後に到来する最初の phase 6」
            for (int t = 0; t < 40; t++)
            {
                TickIndex settle = AuctionCalendar.FirstPhase6AtLeastNTicksAfter(new TickIndex(t), 8);
                Assert.Equal(6, AuctionCalendar.PhaseOf(settle));
                Assert.True(settle.Value >= t + 8);
            }
        }

        // ══════════════════════════════════════════════════════════════════════
        //  G2. AUC-17（返還免許のロット化・F-10）と AUC-17d（INV-LOT・F-21）
        // ══════════════════════════════════════════════════════════════════════

        [Fact]
        public void Auc17_ReturnedLicensesAreAddedToTheNextAuctionOfTheSameBand()
        {
            // 対照: 返還免許が無いときの供出数
            var baseline = M3AuctionFixture.Create();
            var evB = new EventBuffer();
            baseline.Tick = new TickIndex(11);
            AuctionAnnounce.Announce(baseline, P, evB);
            int lotsWithoutReturned = AuctionAnnounce.CountLots(baseline, 0);
            Assert.Equal(3, lotsWithoutReturned);                     // AUC-4: 5−1 を INV-LOT で 3 に

            // 帯域 0（＝ BandOf(0)）に返還免許を 2 枚置く
            var s = M3AuctionFixture.Create();
            for (int i = 0; i < 2; i++)
                s.Licenses.Add(new License
                {
                    Id = EntityIdAllocator.Next(ref s.NextEntityId),
                    Holder = EntityId.None, Status = LicenseStatus.Returned,
                    Band = 0, Gen = 2, Tier = AuctionParams.TierLow,
                    Milestones = AuctionLicenseTerms.MakeMilestones(new TickIndex(0), AuctionParams.TierLow),
                });
            Assert.Equal(2, AuctionLotSupply.Stagnant(s, 0));

            var ev = new EventBuffer();
            s.Tick = new TickIndex(11);
            AuctionAnnounce.Announce(s, P, ev);

            // 新規 4 ＋ 返還 1（AUC-17d の 5 まで）＝ 5 のうち 2 枚は繰越（DEC-076: 会社2は世代2保有で適格外・lim=max(1,4-1)=3）。
            // 新規だけで INV-LOT の上限に届くので、返還分は枚数を増やさず繰越に回る（4C）
            Assert.Equal(3, AuctionAnnounce.CountLots(s, 0));
            int carried = 0;
            foreach (Lot l in s.CarriedLots) if (l.Band == 0) carried++;
            Assert.Equal(5, AuctionAnnounce.CountLots(s, 0) + carried);   // 返還免許が供出に加わること（F-10）
            // 返還由来は開放プール（AUC-5b (iii): set-aside は新規供出分にのみ適用）
            Assert.Equal(0, AuctionAnnounce.CountSetAsideLots(s, 0));
            Assert.True(AuctionInvariants.CheckInvLot(s, 0, out string d), d);
            Assert.True(AuctionInvariants.CheckInvBand(s, out string d2), d2);
        }

        [Fact]
        public void Auc17d_InvLotIsEnforcedOnTotalSupply_AndExcessIsCarried()
        {
            var s = M3AuctionFixture.Create();
            // 帯域 0 に返還免許を 10 枚置く（適格者 5 → 上限 max(1, 5−1) = 4）
            for (int i = 0; i < 10; i++)
                s.Licenses.Add(new License
                {
                    Id = EntityIdAllocator.Next(ref s.NextEntityId),
                    Holder = EntityId.None, Status = LicenseStatus.Returned,
                    Band = 0, Gen = 2, Tier = AuctionParams.TierLow,
                    Milestones = AuctionLicenseTerms.MakeMilestones(new TickIndex(0), AuctionParams.TierLow),
                });

            var ev = new EventBuffer();
            s.Tick = new TickIndex(11);
            AuctionAnnounce.Announce(s, P, ev);

            int gen = AuctionCalendar.GenOf(s);
            int eligible = 0;
            for (int c = 0; c < Dim.Companies; c++)
                if (AuctionBidding.IsEligible(s, c, PoolKind.Normal, gen)) eligible++;
            int lim = eligible - 1; if (lim < 1) lim = 1;

            Assert.Equal(4, eligible);   // DEC-076: 会社2は世代2保有で適格外
            Assert.Equal(3, lim);
            Assert.Equal(lim, AuctionAnnounce.CountLots(s, 0));            // 上限まで供出
            Assert.True(s.CarriedLots.Count > 0, "超過分は次回へ繰り越されること");
            Assert.True(AuctionInvariants.CheckInvLot(s, 0, out string d), d);

            for (int i = s.CarriedLots.Count - 1; i >= 0; i--)
            {
                if (s.CarriedLots[i].Band != 0) continue;
                s.ActiveLots.Add(s.CarriedLots[i]);
                s.CarriedLots.RemoveAt(i);
            }
            Assert.False(AuctionInvariants.CheckInvLot(s, 0, out string d2));
            Assert.Contains("CHK-01", d2);
        }

        /// <summary>
        /// **二重供出の禁止**（§3.3 の保守側の規則）: 繰越に居る枚数は滞留から差し引く。
        /// **供給が過少になることはあっても過大にはならない** —— 過大は INV-LOT を破り FR-402 を壊すため。
        /// </summary>
        [Fact]
        public void Auc17_ReturnedLicensesAreNotSuppliedTwiceViaCarriedLots()
        {
            var s = M3AuctionFixture.Create();
            for (int i = 0; i < 2; i++)
                s.Licenses.Add(new License
                {
                    Id = EntityIdAllocator.Next(ref s.NextEntityId),
                    Holder = EntityId.None, Status = LicenseStatus.Returned,
                    Band = 0, Gen = 2, Tier = AuctionParams.TierLow,
                    Milestones = AuctionLicenseTerms.MakeMilestones(new TickIndex(0), AuctionParams.TierLow),
                });
            // 既に 2 枚が繰越に居る ＝ 滞留 2 枚は既に代表されている
            for (int i = 0; i < 2; i++)
                s.CarriedLots.Add(new Lot
                {
                    Id = EntityIdAllocator.Next(ref s.NextEntityId),
                    Band = 0, Gen = 2, PoolKind = PoolKind.Normal,
                    VPub = Money.Zero, Reserve = Money.Zero,
                    Tier = AuctionParams.TierLow, KBuildout = Money.Zero,
                });

            var ev = new EventBuffer();
            s.Tick = new TickIndex(11);
            AuctionAnnounce.Announce(s, P, ev);

            // 新規 2 ＋ 繰越 2 ＝ 4 のうち 1 枚は繰越（DEC-076: 会社2は世代2保有で適格外・lim=3）。返還由来の追加は 0（max(0, 2 − 2)）
            Assert.Equal(3, AuctionAnnounce.CountLots(s, 0));
            Assert.True(AuctionInvariants.CheckInvLot(s, 0, out string d), d);
        }

        [Fact]
        public void Auc17_ScopeIsAllThreeReturnPaths_IncludingRenewalRefusal()
        {
            var s = M3AuctionFixture.Create();
            // 3 経路それぞれ 1 枚ずつ（帯域 0 ＝ BandOf(0)）
            LicenseStatus[] paths =
            {
                LicenseStatus.Revoked,    // 剥奪（§7.4）
                LicenseStatus.Returned,
                LicenseStatus.Expired,    // 更新拒否（§7.3 LIC-7）★ 2 値の定義では抜ける
            };
            foreach (LicenseStatus st in paths)
                s.Licenses.Add(new License
                {
                    Id = EntityIdAllocator.Next(ref s.NextEntityId),
                    Holder = EntityId.None, Status = st,
                    Band = 0, Gen = 2, Tier = AuctionParams.TierLow,
                    Milestones = AuctionLicenseTerms.MakeMilestones(new TickIndex(0), AuctionParams.TierLow),
                });

            Assert.Equal(3, AuctionLotSupply.Stagnant(s, 0));                 // ★3 経路すべて数える
            foreach (LicenseStatus st in paths)
                Assert.True(AuctionLotSupply.IsReturnedToRegulator(st), $"{st} が AUC-17 の射程に入ること");
            Assert.False(AuctionLotSupply.IsReturnedToRegulator(LicenseStatus.Active));

            foreach (LicenseStatus st in Enum.GetValues<LicenseStatus>())
                Assert.Equal(Carrier.Core.Law.LicenseRules.IsReturnedToRegulator(st),
                             AuctionLotSupply.IsReturnedToRegulator(st));

            // ロット化まで到達すること（新規 2 ＋ 返還 3 → DEC-076 適格 4 者の lim=3 まで繰越）
            var ev = new EventBuffer();
            s.Tick = new TickIndex(11);
            AuctionAnnounce.Announce(s, P, ev);
            Assert.Equal(3, AuctionAnnounce.CountLots(s, 0));
            Assert.True(AuctionInvariants.CheckInvLot(s, 0, out string d), d);

            int mutant = 0;
            for (int i = 0; i < s.Licenses.Count; i++)
            {
                License l = s.Licenses[i];
                if (l.Band != 0) continue;
                if (l.Status == LicenseStatus.Returned || l.Status == LicenseStatus.Revoked) mutant++;
            }
            Assert.Equal(2, mutant);
            Assert.True(mutant < 3, "陽性対照: 2 値の定義では更新拒否が滞留から抜けること");
        }

        // ══════════════════════════════════════════════════════════════════════
        //  H. AUC-3 の受理窓（欠陥 F-22）
        // ══════════════════════════════════════════════════════════════════════

        [Fact]
        public void Auc3_BidIsOnlyAcceptedInTheBidPhase()
        {
            var s = M3AuctionFixture.Create();
            var buf = new LedgerBuffer();
            var ev = new EventBuffer();
            s.Tick = new TickIndex(11);
            AuctionEngine.Step(s, P, buf, ev);
            Lot lot = s.ActiveLots[0];
            s.BidCap[0] = new Money(long.MaxValue / 4);
            Money bid = lot.Reserve;

            // phase 11〜17・19 では棄却され、18 だけが通る
            for (int t = 11; t <= 19; t++)
            {
                s.Tick = new TickIndex(t);
                ReasonCode rc = AuctionBidding.CanSubmitBid(s, P, 0, in lot, bid);
                if (t == 18) Assert.Equal(ReasonCode.None, rc);
                else Assert.Equal(ReasonCode.NotBidPhase, rc);
            }

            s.Tick = new TickIndex(12);
            AuctionBidding.AcceptBids(s, P, 0, in lot, bid, buf, ev);   // 窓検査を通さず直接適用＝変異の再現
            M3AuctionFixture.CloseBondAccounts(s, buf);
            Assert.False(AuctionInvariants.CheckBondInvariant(s, P, out string d));
            Assert.Contains("CHK-06(i)", d);
        }

        /// <summary>コマンド経路（T0 の受理判定）でも AUC-3 の窓が効くこと。</summary>
        [Fact]
        public void Auc3_SubmitBidCommandIsRejectedOutsideTheBidPhase()
        {
            var s = M3AuctionFixture.Create();
            var buf = new LedgerBuffer();
            var ev = new EventBuffer();
            s.Tick = new TickIndex(11);
            AuctionEngine.Step(s, P, buf, ev);
            Lot lot = s.ActiveLots[0];
            s.BidCap[0] = new Money(long.MaxValue / 4);

            s.Tick = new TickIndex(12);
            var cmds = new List<ICommand> { new SubmitBid(new EntityId(1), lot.Id, lot.Reserve) };
            TickResult res = Tick.Run(s, cmds);

            Assert.Single(res.Rejected);
            Assert.Equal(ReasonCode.NotBidPhase, res.Rejected[0].Reason);
            Assert.Equal(0, res.Next.Bids[0].Raw);              // 適用されていない
            Assert.Equal(0, res.Next.BidBondLocked[0].Raw);     // 拘束も載っていない
        }

        // ══════════════════════════════════════════════════════════════════════
        //  I. 臨時オークション（AUC-17c／AUC-17e）—— 通し検査（欠陥 F-23）
        // ══════════════════════════════════════════════════════════════════════

        /// <summary>
        /// 臨時オークションを **予告 → phase 18 告知 → phase 2 登録 → phase 5 入札 → phase 6 決済**まで通し、
        /// **`auction_index` が動かない**ことを検査する。
        ///
        /// **［欠陥 F-23］**`Settle` が無条件に `auction_index` を前進させていると、
        /// **臨時が 1 回起きるたびに通常オークションの帯域列が 1 つずれる。**
        /// `33` **AUC-1** は「開催ティック・**帯域**・世代」を
        /// **「キャンペーン開始時に全期間分公開・変更しない」**の行に置いており、
        /// **滞留（AUC-17c）を引き金に公開カレンダーが動くことは同条に反する。**
        /// </summary>
        [Fact]
        public void Auc17e_ExtraordinaryAuctionRunsEndToEnd_WithoutMovingThePublishedBandCalendar()
        {
            var s = M3AuctionFixture.Create();
            var buf = new LedgerBuffer();
            var ev = new EventBuffer();

            // 帯域 3 に滞留 3 枚を作る（AUC-17c）。帯域 3 は当面の通常オークション対象ではない
            int band = 3;
            Assert.False(AuctionLotSupply.HasScheduledAuction(s, band));
            for (int i = 0; i < 3; i++)
                s.Licenses.Add(new License
                {
                    Id = EntityIdAllocator.Next(ref s.NextEntityId),
                    Holder = EntityId.None, Status = LicenseStatus.Returned,
                    Band = band, Gen = 2, Tier = AuctionParams.TierLow,
                    Milestones = AuctionLicenseTerms.MakeMilestones(new TickIndex(0), AuctionParams.TierLow),
                });
            Assert.Equal(3, AuctionLotSupply.Stagnant(s, band));

            int indexBefore = s.AuctionIndex;
            int normalBandBefore = AuctionCalendar.BandOf(s.AuctionIndex);

            // 予告（phase 7。通常オークションのどの段にも当たらないティックを選ぶ）
            s.Tick = new TickIndex(7);
            AuctionLotSupply.Step(s, P, ev);
            Assert.True(s.ExtraordinaryPending[band], "臨時が予告されること");
            bool noticed = false;
            foreach (var e in ev.Items)
                if (e is AuctionEvent.ExtraordinaryAuctionNoticed n && n.Band == band)
                {
                    noticed = true;
                    Assert.Equal(6, AuctionCalendar.PhaseOf(n.SettleTick));       // AUC-17e
                    Assert.True(n.SettleTick.Value >= 7 + P.ExtraordinaryNoticeLead);
                }
            Assert.True(noticed);

            // 告知（phase 18）→ 登録（phase 2）→ 入札（phase 5）→ 決済（phase 6）
            s.Tick = new TickIndex(18); AuctionEngine.Step(s, P, buf, ev);
            M3AuctionFixture.CloseBondAccounts(s, buf);
            Assert.True(AuctionAnnounce.CountLots(s, band) > 0, "臨時のロットが供出されること");

            s.Tick = new TickIndex(22); AuctionEngine.Step(s, P, buf, ev);   // phase 2
            M3AuctionFixture.CloseBondAccounts(s, buf);

            s.Tick = new TickIndex(25); AuctionEngine.Step(s, P, buf, ev);   // phase 5
            M3AuctionFixture.CloseBondAccounts(s, buf);
            int bidders = 0;
            for (int c = 0; c < Dim.Companies; c++) if (s.Bids[c].Raw != 0) bidders++;
            Assert.True(bidders > 0, "臨時オークションで入札が成立すること");
            Assert.True(AuctionInvariants.CheckBondInvariant(s, P, out string dBid), dBid);   // phase 5 は拘束窓

            s.Tick = new TickIndex(26); AuctionEngine.Step(s, P, buf, ev);   // phase 6
            M3AuctionFixture.CloseBondAccounts(s, buf);
            Assert.False(s.ExtraordinaryPending[band], "決済で予告フラグが下りること");
            for (int c = 0; c < Dim.Companies; c++) Assert.Equal(0, s.Bids[c].Raw);           // 裁定 1（B-1）
            Assert.True(AuctionInvariants.CheckBondInvariant(s, P, out string dEnd), dEnd);   // 決済後は 0

            // ★F-23: 公開カレンダー（帯域列）が動いていないこと
            Assert.Equal(indexBefore, s.AuctionIndex);
            Assert.Equal(normalBandBefore, AuctionCalendar.BandOf(s.AuctionIndex));
        }

        [Fact]
        public void M65_ExtraordinaryAnnounce_EnforcesInvLotCapAndDoubleSupplyGuard()
        {
            var s = M3AuctionFixture.Create();
            const int band = 3;   // fixture の注記どおり「臨時オークションが使う」帯域
            // 適格 5 社 → INV-LOT の上限は max(1, 5-1) = 4。AUC-17d の室は 5。
            // 10 枚の滞留を用意し、両方の上限が利くことを確かめる。
            for (int i = 0; i < 10; i++)
                s.Licenses.Add(new License
                {
                    Id = EntityIdAllocator.Next(ref s.NextEntityId),
                    Holder = EntityId.None, Status = LicenseStatus.Returned,
                    Band = band, Gen = 2, Tier = AuctionParams.TierLow,
                    Milestones = AuctionLicenseTerms.MakeMilestones(new TickIndex(0), AuctionParams.TierLow),
                });
            Assert.Equal(10, AuctionLotSupply.Stagnant(s, band));

            s.ExtraordinaryPending[band] = true;
            s.Tick = new TickIndex(18);                 // 臨時公告の phase

            var buf = new LedgerBuffer();
            var ev = new EventBuffer();
            AuctionEngine.Step(s, P, buf, ev);           // ★実際の経路（GameHost が呼ぶのと同じ関数）

            Assert.True(AuctionAnnounce.HasLot(s, band, PoolKind.Normal), "臨時公告でロットが立つこと");
            Assert.True(AuctionAnnounce.CountLots(s, band) <= AuctionAnnounce.MaxLotsPerAuction,
                        "AUC-17d: 5 枚上限が臨時公告にも適用されること");
            Assert.True(AuctionInvariants.CheckInvLot(s, band, out string d), d);
            Assert.True(s.CarriedLots.Count > 0,
                        "上限超過分は次回へ繰り越されること（EnforceInvLotOnSupply 由来）");

            var bad = M3AuctionFixture.Create();
            for (int i = 0; i < 10; i++)
                bad.ActiveLots.Add(new Lot
                {
                    Id = EntityIdAllocator.Next(ref bad.NextEntityId),
                    Band = band, Gen = 2, PoolKind = PoolKind.Normal,
                    VPub = new Money(100_000), Reserve = new Money(10_000),
                    Tier = AuctionParams.TierLow, KBuildout = Money.Zero,
                });
            Assert.False(AuctionInvariants.CheckInvLot(bad, band, out string d2),
                        "陽性対照: 是正前の無条件追加では CHK-01 が実際に破れること");
            Assert.Contains("CHK-01", d2);
        }

        [Fact]
        public void Blackout_ContributesSettlementOnly_AndIsInvariantAcrossTicks()
        {
            var s = M3AuctionFixture.Create();

            for (int t = 0; t < 40; t++)                              // ★t の掃引
            {
                s.Tick = new TickIndex(t);
                var set = new bool[Dim.BlackoutLen];
                AuctionBlackout.Contribute(set, s);

                Assert.True(set[18] && set[19] && set[0], $"t={t}: 通常決済 phase 19 ± 1");
                // **準備ウィンドウ phase 11〜17 を 1 つも塞がない**（`33` §10.4「落札資金はそこで用意できる」）
                for (int ph = 11; ph <= 17; ph++)
                    Assert.False(set[ph], $"t={t}: phase {ph} を塞いではならない（FR-847 の準備ウィンドウ）");
                Assert.False(set[5] || set[6] || set[7], $"t={t}: 臨時未予告なら加えない");
            }

            // 臨時予告中でも告知（ロットの供出）の前は足さない（AUC-17e: 告知した後の決済の周期だけ）
            s.ExtraordinaryPending[3] = true;
            s.ActiveLots.RemoveAll(l => l.Band == 3);
            var before = new bool[Dim.BlackoutLen];
            AuctionBlackout.Contribute(before, s);
            Assert.False(before[6], "告知の前の予告中は phase 6 を塞がない");

            // 告知の後は決済 phase 6 ± 1 のみを足す（告知 18・登録 2・入札 5 は事象ではない）
            s.ActiveLots.Add(new Lot { Band = 3, PoolKind = PoolKind.Normal });
            for (int t = 0; t < 40; t++)
            {
                s.Tick = new TickIndex(t);
                var set2 = new bool[Dim.BlackoutLen];
                AuctionBlackout.Contribute(set2, s);
                Assert.True(set2[5] && set2[6] && set2[7], $"t={t}: 臨時決済 phase 6 ± 1");
                Assert.False(set2[2], $"t={t}: 臨時の登録（phase 2）は事象ではない");
                for (int ph = 11; ph <= 17; ph++)
                    Assert.False(set2[ph], $"t={t}: 臨時予告中でも準備ウィンドウは塞がない");
            }
        }

        [Fact]
        public void Ki70_BankruptcyDuringAuction_RecoversInvLot_ViaT12()
        {
            var s = M3AuctionFixture.Create();
            var ev = new EventBuffer();
            s.Tick = new TickIndex(11);
            AuctionAnnounce.Announce(s, P, ev);

            Assert.Equal(5, AuctionValuation.CountActiveLicensedOperators(s));
            Assert.Equal(3, s.ActiveLots.Count);
            Assert.True(AuctionInvariants.CheckInvLot(s, 0, out string dBefore), dBefore);

            // 3社（1〜3）を破産させる（NegStreak が本ティックで2に達する条件を満たす）
            for (int c = 1; c <= 3; c++)
            {
                s.Cash[c] = new Money(-1);
                s.Undrawn[c] = Money.Zero;
                s.NegStreak[c] = 1;
            }

            TickCtx x = M4PoolFixture.BareCtx(s);
            Tick.T12_AiBankruptcy(x);

            Assert.Equal(2, AuctionValuation.CountActiveLicensedOperators(x.S));

            var r = new VerifyResult();
            VerifyAuction.Run(x, r);
            Assert.True(r.Ok, r.ToString());

            // 告知で 4 枚のうち 1 枚が繰越済み（INV-LOT の上限 3・4C）。破産で上限が 1 になり、さらに 2 枚が繰越
            Assert.Equal(3, x.S.CarriedLots.Count);
            Assert.Equal(1, AuctionAnnounce.CountLots(x.S, 0) - AuctionAnnounce.CountSetAsideLots(x.S, 0));

            Assert.Contains(x.Ev.Items, e => e is AuctionEvent.AuctionUnsold u && u.Band == 0 && u.CarriedLots == 2);

            var bad = M3AuctionFixture.Create();
            var evBad = new EventBuffer();
            bad.Tick = new TickIndex(11);
            AuctionAnnounce.Announce(bad, P, evBad);
            for (int c = 1; c <= 3; c++)
            {
                Company co = bad.CompaniesArr[c];
                co.Active = false;
                bad.CompaniesArr[c] = co;
            }
            Assert.False(AuctionInvariants.CheckInvLot(bad, 0, out string dBad),
                        "陽性対照: 回復処理を経由しなければ CHK-01 が実際に破れること");
            Assert.Contains("CHK-01", dBad);
        }

        [Fact]
        public void Ki70_ActiveChangedOutsideT12_StillRecoversInvLot()
        {
            var s = M3AuctionFixture.Create();
            var ev = new EventBuffer();
            s.Tick = new TickIndex(11);
            AuctionAnnounce.Announce(s, P, ev);
            Assert.True(AuctionInvariants.CheckInvLot(s, 0, out string dBefore), dBefore);

            // T1／T8相当: M&A決済等で3社が先に Active=false になる
            // （NegStreak条件は満たさないため T12 の破産ループ自体は何も検出しない）。
            for (int c = 1; c <= 3; c++)
            {
                Company co = s.CompaniesArr[c];
                co.Active = false;
                s.CompaniesArr[c] = co;
            }

            TickCtx x = M4PoolFixture.BareCtx(s);
            Tick.T12_AiBankruptcy(x);   // 破産ループは無処理だが、末尾の無条件再実行が働く

            var r = new VerifyResult();
            VerifyAuction.Run(x, r);
            Assert.True(r.Ok, r.ToString());
        }
    }
}
