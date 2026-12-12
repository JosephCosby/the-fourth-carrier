using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Carrier.Core.Commands;
using Carrier.Core.Economy;
using Carrier.Core.Law;
using Carrier.Core.Ledger;
using Carrier.Core.Market;
using Carrier.Core.Model;
using Carrier.Core.TickPipeline;
using Xunit;
using Xunit.Abstractions;

namespace Carrier.Tests
{
    /// <summary>
    /// FR-823・FR-958: 発注前の見積りと同じ期の約定が一致すること。
    /// 見積りは発注前の状態（ティック開始時）に公開の見積り関数を本番と同じ引数で当てて取り、
    /// 約定は本番のパイプライン（`M4PoolFixture.Step`）で取って、仕訳・状態・取引記録の観測値と比べる
    /// （見積りの構造体を約定の関数へ渡して比べると恒等式になるため）。
    /// </summary>
    public class Fr823QuoteEqualsFillTests
    {
        private readonly ITestOutputHelper _out;
        public Fr823QuoteEqualsFillTests(ITestOutputHelper o) => _out = o;

        private static readonly TradingParams TP = TradingParams.Default;
        private static readonly CapitalParams CP = CapitalParams.Default;
        private static readonly long[] Seeds = { 4242, 20261210, 7 };

        // ── 取引の種類の網羅（32 §7.2 の A1〜A9）────────────────────────────
        private enum Coverage { QuoteVsFill, NoQuoteApi, NotPlayerOrder, NoOrderPath }

        private static readonly Dictionary<TradeKind, Coverage> Kinds = new Dictionary<TradeKind, Coverage>
        {
            [TradeKind.A1] = Coverage.QuoteVsFill,     // AiShareTrading.QuoteAtOpen ↔ TradeAiShares 売り（T1）
            [TradeKind.A2] = Coverage.QuoteVsFill,     // AiShareTrading.QuoteAtOpen ↔ TradeAiShares 買い（T1）
            [TradeKind.A3] = Coverage.QuoteVsFill,     // QuoteIssue ↔ IssueEquity（T1）
            [TradeKind.A4] = Coverage.NoOrderPath,     // IssueEquity は第三者割当の欄を持たず、T1 は thirdParty: false 固定
            [TradeKind.A5] = Coverage.QuoteVsFill,     // IpoExecution.Decide ↔ 上場（T13）
            [TradeKind.A6] = Coverage.NotPlayerOrder,  // 段階的売出しは強制執行で発注が無い
            [TradeKind.A7] = Coverage.QuoteVsFill,     // QuoteBuyback ↔ BuybackShares（T1）
            [TradeKind.A8] = Coverage.QuoteVsFill,     // Consideration(Capture) ↔ 独禁審査の決済（T8）
            [TradeKind.A9] = Coverage.NoOrderPath,     // SettleApproved は n_a = 0 固定（32 §7.2 の到達不能）
        };

        [Fact]
        public void Fr823_EveryTradeKind_IsClassified()
        {
            var all = ((TradeKind[])Enum.GetValues(typeof(TradeKind))).ToList();
            var missing = all.Where(k => !Kinds.ContainsKey(k)).ToList();
            Assert.True(missing.Count == 0,
                "見積り＝約定の試験の分類に無い取引の種類: " + string.Join(",", missing) + "（Kinds に足し、見積り＝約定の試験を書く）");
            Assert.Equal(all.Count, Kinds.Count);
        }

        [Fact]
        public void Fr823_EveryPlayerOrderKind_HasQuoteApi()
        {
            var gaps = Kinds.Where(p => p.Value == Coverage.NoQuoteApi).Select(p => p.Key).ToList();
            Assert.True(gaps.Count == 0,
                "発注できるのに発注前の見積りの関数が無い取引の種類: " + string.Join(",", gaps));
        }

        // ── 共通 ────────────────────────────────────────────────────────
        private static WorldState Listed(long seed) => M4PoolFixture.Create(seed);

        private static void SetCash(WorldState s, int c, long cash)
        {
            Money d = new Money(cash) - s.Cash[c];
            s.Cash[c] += d;
            s.Accounts[WorldState.IdxCA(c, AccountInfo.Index(Account.A01_Cash))] += d;
            s.Accounts[WorldState.IdxCA(c, AccountInfo.Index(Account.E01_PaidInCapital))] -= d;
            s.EquityPaid[c] += d;
        }

        private static Money Sum(LedgerBuffer buf, FsCode fs, Account a, EntityId? co)
        {
            Money t = Money.Zero;
            for (int i = 0; i < buf.Count; i++)
            {
                JournalEntry e = buf.At(i);
                if (e.Fs == fs && e.Account == a && (co is null || e.Company == co.Value)) t += e.Amount;
            }
            return t;
        }

        private static TradeRecord? RecordOf(WorldState next, TickIndex t, TradeKind kind)
        {
            foreach (TradeRecord r in next.TradeLog)
                if (r.Tick == t && r.Kind == kind) return r;
            return null;
        }

        /// <summary>
        /// 約定の観測値を見積りと比べる。`companyCash` は会社の現金の動き（受取は正・支払は負）。
        /// </summary>
        private static void AssertFill(string label, WorldState pre, (WorldState Next, Carrier.Verification.VerifyResult Verify, TickCtx Ctx) r,
                                       bool quoteAccepted, FsCode fs, TradeKind kind, long dS, long shares,
                                       Money companyCash, bool isSell, int volumeSlot = 0, bool poolLegOnly = false)
        {
            EntityId co = pre.CompaniesArr[0].Id;
            bool rejected = r.Ctx.Rejected.Any(x => x.CommandIndex == 0);
            Assert.True(quoteAccepted == !rejected,
                $"{label}: 見積りの受否 {(quoteAccepted ? "受理" : "拒否")} と約定の受否 {(rejected ? "拒否" : "受理")} が違う"
                + (rejected ? $"（{r.Ctx.Rejected.First(x => x.CommandIndex == 0).Reason}）" : ""));

            Money fillCash = Sum(r.Ctx.Buf, fs, Account.A01_Cash, co);
            Money fillPool = Sum(r.Ctx.Buf, fs, Account.A11_AiInvestorPoolCash, EntityId.None);
            long fillDS = r.Next.S[0] - pre.S[0];
            TradeRecord? rec = RecordOf(r.Next, pre.Tick, kind);

            if (!quoteAccepted)
            {
                Assert.True(fillCash.Raw == 0 && fillDS == 0 && rec is null, $"{label}: 拒否なのに約定した（現金 {fillCash.Raw}・ΔS {fillDS}）");
                return;
            }
            Assert.True(dS == fillDS, $"{label}: 数量 見積り {dS} ≠ 約定 {fillDS}");
            Assert.True(companyCash == fillCash, $"{label}: 会社の現金 見積り {companyCash.Raw} ≠ 約定 {fillCash.Raw}（差 {fillCash.Raw - companyCash.Raw}）");
            if (poolLegOnly)
            {
                // F5 の A-11 には同じ期のプールの補充なども載るので、この取引の 1 脚があるかで見る
                bool leg = false;
                for (int i = 0; i < r.Ctx.Buf.Count; i++)
                {
                    JournalEntry e = r.Ctx.Buf.At(i);
                    if (e.Fs == fs && e.Account == Account.A11_AiInvestorPoolCash && e.Company == EntityId.None && e.Amount == -companyCash) leg = true;
                }
                Assert.True(leg, $"{label}: プールの脚 {(-companyCash).Raw} が無い");
            }
            else Assert.True(-companyCash == fillPool, $"{label}: プールの現金 見積り {(-companyCash).Raw} ≠ 約定 {fillPool.Raw}");
            Assert.True(rec.HasValue, $"{label}: 取引記録 {kind} が無い");
            Money unit = TradingShortSwing.NetUnitPrice(Money.Abs(companyCash), shares, isSell);
            Assert.True(rec!.Value.Qty == shares && rec.Value.UnitPrice == unit,
                $"{label}: 取引記録 見積り {shares} 株 @ {unit.Raw} ≠ 約定 {rec.Value.Qty} 株 @ {rec.Value.UnitPrice.Raw}");
            Assert.True(r.Ctx.TradeVolumeThisTick[volumeSlot] == shares, $"{label}: 出来高 見積り {shares} ≠ 約定 {r.Ctx.TradeVolumeThisTick[volumeSlot]}");
        }

        public enum StateCase { Plain, Truncated, CashBound, RBelowP, RAboveP, Absorbed, Blackout, FloatGuard, PoolBound, NoAuth, AuthExceeded }

        private static void Shape(WorldState s, StateCase c)
        {
            long p = s.PHat[0].Raw;
            switch (c)
            {
                case StateCase.RBelowP: M4TradingFixture.FillPriceHist(s, 0, p * 8 / 10, vol: 50_000, count: Dim.RingLen); break;
                case StateCase.RAboveP: M4TradingFixture.FillPriceHist(s, 0, p * 12 / 10, vol: 50_000, count: Dim.RingLen); break;
                case StateCase.Absorbed: s.CumAbsorb[0] = s.S[0] / 50; break;
                case StateCase.Blackout: M4TradingFixture.PlaceBlackout(s, s.Tick.Value + 1); break;
                case StateCase.FloatGuard: s.FriendlyShares[0] = s.S[0] - s.S[0] * CP.PhiMinBps / 10_000; break;   // φ = φ_min ちょうど
                case StateCase.CashBound: SetCash(s, 0, p * 300); break;
                case StateCase.PoolBound: s.Pool = new Money(p * 4_000); break;
                case StateCase.NoAuth: s.AuthRemaining = 0; break;
            }
        }

        // ── A7 自社株買い ─────────────────────────────────────────────────
        public static IEnumerable<object[]> BuybackCases()
        {
            var cs = new[] { StateCase.Plain, StateCase.Truncated, StateCase.CashBound, StateCase.RBelowP,
                             StateCase.RAboveP, StateCase.Absorbed, StateCase.Blackout, StateCase.FloatGuard };
            foreach (long seed in Seeds) foreach (StateCase c in cs) yield return new object[] { seed, c };
        }

        [Theory]
        [MemberData(nameof(BuybackCases))]
        public void Fr823_A7_Buyback_QuoteEqualsFill(long seed, StateCase c)
        {
            WorldState pre = Listed(seed);
            Shape(pre, c);
            long req = c == StateCase.Truncated || c == StateCase.CashBound ? pre.S[0] : 1_000;

            BuybackQuote q = CapitalActions.QuoteBuyback(pre, 0, req, pre.Tick, pre.PHat[0], in TP, in CP, CapitalActions.ConvexWalk);
            // 状態が狙いどおり効いているか（効いていなければ比べても弁別しない）
            if (c == StateCase.Truncated || c == StateCase.CashBound) Assert.True(q.Truncated, $"{c}: 切り下げが起きていない");
            if (c == StateCase.Blackout) Assert.Equal(CapitalRejectReason.Blackout, q.Reason);
            if (c == StateCase.FloatGuard) Assert.Equal(CapitalRejectReason.FloatRatioGuard, q.Reason);

            var r = M4PoolFixture.Step(pre, new BuybackShares(pre.CompaniesArr[0].Id, req));
            _out.WriteLine($"seed={seed} {c}: 見積り {q.Reason} {q.Shares} 株 支払 {q.Pay.Raw} 基準 {q.BasePrice.Raw}");
            AssertFill($"A7 seed={seed} {c}", pre, r, q.Reason == CapitalRejectReason.None, FsCode.S5, TradeKind.A7,
                       -q.Shares, q.Shares, -q.Pay, isSell: false);
        }

        // ── A3 増資（公募）────────────────────────────────────────────────
        public static IEnumerable<object[]> IssueCases()
        {
            var cs = new[] { StateCase.Plain, StateCase.Truncated, StateCase.PoolBound, StateCase.RBelowP,
                             StateCase.RAboveP, StateCase.Absorbed, StateCase.Blackout, StateCase.NoAuth, StateCase.AuthExceeded };
            foreach (long seed in Seeds) foreach (StateCase c in cs) yield return new object[] { seed, c };
        }

        [Theory]
        [MemberData(nameof(IssueCases))]
        public void Fr823_A3_PublicIssue_QuoteEqualsFill(long seed, StateCase c)
        {
            WorldState pre = Listed(seed);
            // 発行承認枠を発効させる（M4PoolFixture.Create は付議ティックを置かないので枠が発効していない）
            M4TradingFixture.GrantAuth(pre, pre.S[0] * CP.GMaxBps / 10_000, new TickIndex(0), in CP);
            pre.Tick = new TickIndex(CP.DAuth);
            pre.Phase = new Phase(CP.DAuth % 20);
            Shape(pre, c);
            long req = c switch
            {
                StateCase.Truncated or StateCase.PoolBound => pre.AuthRemaining,
                StateCase.AuthExceeded => pre.AuthRemaining + 1,
                _ => 1_000,
            };

            IssueQuote q = CapitalActions.QuoteIssue(pre, 0, req, pre.Tick, pre.PHat[0], in TP, in CP, CapitalActions.ConvexWalk);
            if (c == StateCase.Truncated || c == StateCase.PoolBound) Assert.True(q.Truncated, $"{c}: 切り下げが起きていない（{q.Reason}）");
            if (c == StateCase.Blackout) Assert.Equal(CapitalRejectReason.Blackout, q.Reason);
            if (c == StateCase.NoAuth) Assert.Equal(CapitalRejectReason.NoAuthorizedCapital, q.Reason);
            if (c == StateCase.AuthExceeded) Assert.Equal(CapitalRejectReason.AuthorizedCapitalExceeded, q.Reason);

            var r = M4PoolFixture.Step(pre, new IssueEquity(pre.CompaniesArr[0].Id, req));
            _out.WriteLine($"seed={seed} {c}: 見積り {q.Reason} {q.Shares} 株 受取 {q.Rcv.Raw} 基準 {q.BasePrice.Raw}");
            AssertFill($"A3 seed={seed} {c}", pre, r, q.Reason == CapitalRejectReason.None, FsCode.F3, TradeKind.A3,
                       q.Shares, q.Shares, q.Rcv, isSell: true);
        }

        // ── A5 IPO ──────────────────────────────────────────────────────
        private static IpoDecision QuoteIpo(WorldState s, long nIpo)
            => IpoWiring.Quote(s, 0, nIpo, PoolHistory.PoolK(s), CapitalParams.Default, IpoParams.Default).Decision;

        /// <summary>診断: T0〜T12 を走らせ、IPO の公開指標のうちティック開始時から値が変わった欄を並べる。</summary>
        private static string InputsChangedBeforeT13(WorldState pre)
        {
            var x = new TickCtx { S = pre.Clone(), Buf = new LedgerBuffer(), Ev = new EventBuffer(), Commands = Array.Empty<ICommand>() };
            foreach (var st in Tick.Pipeline) { if (st.Id == "T13") break; st.Fn(x); }
            IpoPublicInputs a = IpoWiring.BuildInputs(pre, 0, pre.IpoShares, FlowHistory.Reading(pre, 0, PoolHistory.PoolK(pre)));
            IpoPublicInputs b = IpoWiring.BuildInputs(x.S, 0, pre.IpoShares, FlowHistory.Reading(x.S, 0, PoolHistory.PoolK(x.S)));
            var diffs = new List<string>();
            foreach (FieldInfo f in typeof(IpoPublicInputs).GetFields(BindingFlags.Public | BindingFlags.Instance))
            {
                object? va = f.GetValue(a), vb = f.GetValue(b);
                if (!Equals(va, vb)) diffs.Add($"{f.Name} {(va is Money ma ? ma.Raw : va)}→{(vb is Money mb ? mb.Raw : vb)}");
            }
            // T13 の冒頭で gdpi が 1 段進むので、それを入れた見積りが約定に届くかも出す（届けば差はティック内の入力の動きだけで説明できる）
            WorldState y = x.S.Clone();
            long cBps = PoolParams.Clamp(EconParams.FxToBps(y.C), -400, 400);
            y.GdpiPpm = PoolEngine.GdpiNextPpm(y.GdpiPpm, cBps);
            IpoDecision q = QuoteIpo(y, pre.IpoShares);
            return (diffs.Count == 0 ? "なし" : string.Join("、", diffs)) + $" / T13 直前＋gdpi の見積り P_IPO {q.Price.PIpo.Raw}";
        }

        public static IEnumerable<object[]> IpoSeeds() => Seeds.Select(x => new object[] { x });

        [Theory]
        [MemberData(nameof(IpoSeeds))]
        public void Fr823_A5_Ipo_QuoteAtListingTickEqualsFill(long seed)
        {
            WorldState w = M4PoolFixture.UnlistedWorld(seed);
            long nIpo = IpoExecution.MinPublicShares(w.S[0], CapitalParams.Default) + 1_000;
            IpoDecision atApply = QuoteIpo(w, nIpo);
            {
                IpoPublicInputs ax = IpoWiring.BuildInputs(w, 0, nIpo, FlowHistory.Reading(w, 0, PoolHistory.PoolK(w)));
                _out.WriteLine($"seed={seed}: 申請時の入力 PoolK {ax.PoolK.Raw}・NetIncome4 {ax.NetIncome4.Raw}・Revenue4 {ax.Revenue4.Raw}・p* {atApply.Price.PStar.Raw}"
                             + $"・IPO-1 {atApply.Ipo1FloatBase} IPO-2 {atApply.Ipo2PoolCapacity} IPO-3a {atApply.Ipo3PoolPositive} 3b {atApply.Ipo3LowerAnchor} 3c {atApply.Ipo3UpperAnchor} 引受 {atApply.Underwritable}");
            }

            var r0 = M4PoolFixture.Step(w, new ExecuteIpo(w.CompaniesArr[0].Id, nIpo));
            Assert.True(!r0.Ctx.Rejected.Any(), $"seed={seed}: IPO の申請が拒否された（{string.Join(",", r0.Ctx.Rejected.Select(x => x.Reason))}）");
            WorldState pre = r0.Next;
            for (int i = 1; i < IpoParams.Default.LeadTicks - 1; i++) pre = M4PoolFixture.Step(pre).Next;

            IpoWiring.IpoQuote? open = IpoWiring.QuoteAtOpen(pre);
            Assert.True(open.HasValue, $"seed={seed}: 上場の期の期首に見積もりが出ない");
            IpoDecision q = open!.Value.Decision;
            var r = M4PoolFixture.Step(pre);
            Assert.True(r.Ctx.IpoListedThisTick, $"seed={seed}: 上場ティックに上場しない（見積り Ok={q.Ok}）: " + M4PoolFixture.WhyNotListed(pre, nIpo));
            Assert.True(q.Ok, $"seed={seed}: 見積りは実行不能と言うのに上場した");

            IpoListed ev = r.Ctx.Ev.Items.OfType<IpoListed>().Single();
            _out.WriteLine($"seed={seed}: ティック開始時から T13 の直前までに動いた公開指標: " + InputsChangedBeforeT13(pre)
                         + $" / gdpi {pre.GdpiPpm} → T13 で {r.Next.GdpiPpm}");
            EntityId co = pre.CompaniesArr[0].Id;
            _out.WriteLine($"seed={seed}: 申請時の見積り P_IPO {atApply.Price.PIpo.Raw}・手取り {atApply.Rcv.Raw}（Ok={atApply.Ok}）"
                         + $" / 上場ティック開始時の見積り P_IPO {q.Price.PIpo.Raw}・手取り {q.Rcv.Raw} / 約定 P_IPO {ev.Price.Raw}");

            Assert.True(ev.Shares == nIpo && ev.Price == q.Price.PIpo,
                $"seed={seed}: 公開価格 見積り {nIpo} 株 @ {q.Price.PIpo.Raw} ≠ 約定 {ev.Shares} 株 @ {ev.Price.Raw}");
            Assert.True(r.Next.S[0] - pre.S[0] == nIpo, $"seed={seed}: ΔS 見積り {nIpo} ≠ 約定 {r.Next.S[0] - pre.S[0]}");
            Money cash = Sum(r.Ctx.Buf, FsCode.F3, Account.A01_Cash, co);
            Assert.True(cash == q.Rcv, $"seed={seed}: 手取り 見積り {q.Rcv.Raw} ≠ 約定 {cash.Raw}（差 {cash.Raw - q.Rcv.Raw}）");
            Assert.True(Sum(r.Ctx.Buf, FsCode.F3, Account.E01_PaidInCapital, co) == -q.Gross, $"seed={seed}: 調達総額が違う");
            Assert.True(Sum(r.Ctx.Buf, FsCode.F3, Account.A11_AiInvestorPoolCash, EntityId.None) == -q.Rcv, $"seed={seed}: プールの現金が違う");
            Money fee = Money.Zero;
            for (int i = 0; i < r.Ctx.Buf.Count; i++)
                if (r.Ctx.Buf.At(i).Company == co && r.Ctx.Buf.At(i).Account == Account.P21_ShareIssuanceCost) fee += r.Ctx.Buf.At(i).Amount;
            Assert.True(fee == q.Fee, $"seed={seed}: 手数料 見積り {q.Fee.Raw} ≠ 約定 {fee.Raw}");
            TradeRecord? rec = RecordOf(r.Next, pre.Tick, TradeKind.A5);
            Assert.True(rec.HasValue && rec.Value.Qty == nIpo && rec.Value.UnitPrice == TradingShortSwing.NetUnitPrice(q.Rcv, nIpo, isSell: true),
                $"seed={seed}: 取引記録 A5 が見積りと違う");
        }

        // ── A1・A2 他社株の売り買い ─────────────────────────────────────────
        public enum PeerCase { Plain, Truncated, PoolBound, ExceedsPositionLimit, ShortSale }

        public static IEnumerable<object[]> PeerCases()
        {
            foreach (long seed in Seeds)
                foreach (bool buy in new[] { true, false })
                    foreach (PeerCase c in Enum.GetValues(typeof(PeerCase)))
                    {
                        if (buy && (c == PeerCase.PoolBound || c == PeerCase.ShortSale)) continue;
                        if (!buy && c == PeerCase.ExceedsPositionLimit) continue;
                        yield return new object[] { seed, buy, c };
                    }
        }

        private static int ListedPeer(WorldState s)
        {
            for (int j = 1; j < Dim.Companies; j++)
                if (s.S[j] > 0 && s.CompaniesArr[j].Listed) return j;
            throw new InvalidOperationException("上場した他社が無い");
        }

        [Theory]
        [MemberData(nameof(PeerCases))]
        public void Fr823_A1A2_PeerShares_QuoteEqualsFill(long seed, bool buy, PeerCase c)
        {
            WorldState pre = Listed(seed);
            int j = ListedPeer(pre);
            long qTick = ImpactFunction.QTick(pre.S[j]);
            if (!buy) pre.Hold[j] = c == PeerCase.ShortSale ? 10 : qTick * 2;
            if (c == PeerCase.PoolBound) pre.Pool = new Money(pre.PHat[j].Raw * 50);
            long req = c switch
            {
                PeerCase.Truncated => qTick * 2,
                PeerCase.ExceedsPositionLimit => pre.S[j],
                PeerCase.ShortSale => 11,
                PeerCase.PoolBound => qTick,
                _ => Math.Max(1, qTick / 4),
            };
            var cmd = new TradeAiShares(pre.CompaniesArr[0].Id, pre.CompaniesArr[j].Id, IsBuy: buy, Shares: req);

            AiShareTrading.AiTradeQuote q = AiShareTrading.QuoteAtOpen(pre, cmd);
            if (c == PeerCase.Truncated) Assert.True(q.Verdict == AiShareTrading.Verdict.Executed && q.Qty == qTick, $"{c}: 切り下げが起きていない（{q.Verdict} {q.Qty}）");
            if (c == PeerCase.PoolBound) Assert.Equal(AiShareTrading.Verdict.PoolBudgetInsufficient, q.Verdict);
            if (c == PeerCase.ExceedsPositionLimit) Assert.Equal(AiShareTrading.Verdict.ExceedsPositionLimit, q.Verdict);
            if (c == PeerCase.ShortSale) Assert.Equal(AiShareTrading.Verdict.ShortSaleNotAllowed, q.Verdict);

            var r = M4PoolFixture.Step(pre, cmd);
            _out.WriteLine($"seed={seed} {(buy ? "買い" : "売り")} {c}: 見積り {q.Verdict} {q.Qty} 株 現金 {q.NetCash.Raw} 手数料 {q.Fee.Raw}");
            AssertFill($"A{(buy ? 2 : 1)} seed={seed} {c}", pre, r, q.Verdict == AiShareTrading.Verdict.Executed,
                       buy ? FsCode.S11 : FsCode.F5, buy ? TradeKind.A2 : TradeKind.A1,
                       0, q.Qty, q.NetCash, isSell: !buy, volumeSlot: j, poolLegOnly: true);
            if (q.Verdict == AiShareTrading.Verdict.Executed)
                Assert.True(r.Next.Hold[j] == q.HeldAfter, $"保有 見積り {q.HeldAfter} ≠ 約定 {r.Next.Hold[j]}");
        }

        // 見積もりに移した T1 の受付の拒否 2 種（AT-7・コベナンツ）が、見積もりと約定で同じ理由になる
        [Fact]
        public void Fr823_A2_MergerReviewPending_QuoteAndFillRejectAlike()
        {
            MethodInfo make = typeof(M3MaReviewCoreTests).GetMethod("LowConcentrationWorld", BindingFlags.NonPublic | BindingFlags.Static)
                ?? throw new InvalidOperationException("M3MaReviewCoreTests.LowConcentrationWorld が無い");
            var w = (WorldState)make.Invoke(null, new object[] { 2L })!;
            EntityId player = w.CompaniesArr[0].Id, target = w.CompaniesArr[1].Id;
            var r0 = M4PoolFixture.Step(w, new ApplyMergerReview(player, target));
            Assert.Empty(r0.Ctx.Rejected);
            WorldState pre = r0.Next;
            var cmd = new TradeAiShares(player, target, IsBuy: true, Shares: 1_000);

            Assert.Equal(AiShareTrading.Verdict.MergerReviewPending, AiShareTrading.QuoteAtOpen(pre, cmd).Verdict);
            var r = M4PoolFixture.Step(pre, cmd);
            Assert.Equal(ReasonCode.MergerReviewPending, Assert.Single(r.Ctx.Rejected, x => x.CommandIndex == 0).Reason);
        }

        [Fact]
        public void Fr823_A2_ExceedsCovenantCap_QuoteAndFillRejectAlike()
        {
            WorldState pre = Listed(Seeds[0]);
            Assert.True(pre.Debt[0].Raw > 0, "前提: 借入があるとコベナンツ上限が効く");
            int j = ListedPeer(pre);
            Money cov = BusinessEconomy.CovenantCap(pre, 0);
            long price = ImpactFunction.MarketPrice(pre.PHat[j], pre.S[j], 0, PriceParams.Lambda).Raw;
            pre.Hold[j] = cov.Raw / price + 1;   // 時価だけでコベナンツ上限に届く保有（上限の判定は建玉上限より先・q_tick の前）
            var cmd = new TradeAiShares(pre.CompaniesArr[0].Id, pre.CompaniesArr[j].Id, IsBuy: true, Shares: Math.Max(1, pre.S[j] / 10));
            Assert.True(AiShareTrading.ExceedsCovenantCap(pre, cmd), "前提: この買いでコベナンツ上限を超える");

            Assert.Equal(AiShareTrading.Verdict.ExceedsCovenantCap, AiShareTrading.QuoteAtOpen(pre, cmd).Verdict);
            var r = M4PoolFixture.Step(pre, cmd);
            Rejection rej = Assert.Single(r.Ctx.Rejected, x => x.CommandIndex == 0);
            Assert.Equal(ReasonCode.PositionLimitExceeded, rej.Reason);
            Assert.Contains("コベナンツ", rej.Detail);
        }

        // ── A8 M&A の決済 ────────────────────────────────────────────────
        [Fact]
        public void Fr823_A8_MergerConsideration_QuoteAtSettlementTickEqualsFill()
        {
            // 無条件承認に届く世界は M3MaReviewCoreTests の LowConcentrationWorld（seed 2）だけが確かめられている
            MethodInfo make = typeof(M3MaReviewCoreTests).GetMethod("LowConcentrationWorld", BindingFlags.NonPublic | BindingFlags.Static)
                ?? throw new InvalidOperationException("M3MaReviewCoreTests.LowConcentrationWorld が無い");
            var w = (WorldState)make.Invoke(null, new object[] { 2L })!;
            EntityId player = w.CompaniesArr[0].Id, target = w.CompaniesArr[1].Id;
            MergerSnapshot filing = MergerSettlement.Capture(w, 0, 1, 0, in TP);
            Money atFiling = MergerSettlement.Consideration(filing);
            _out.WriteLine($"申請時: 未取得株 {filing.UntakenShares}・基準価格 {filing.BasisB.Raw}・PHat {w.PHat[1].Raw}");

            var r0 = M4PoolFixture.Step(w, new ApplyMergerReview(player, target));
            Assert.Empty(r0.Ctx.Rejected);
            WorldState pre = r0.Next;
            int horizon = Antitrust.ReviewTicks(Antitrust.Classify(pre, new MergerPair(player, target), in PresenceRule.Default));
            for (int i = 1; i < horizon; i++) pre = M4PoolFixture.Step(pre).Next;

            Money q = MergerSettlement.Consideration(MergerSettlement.Capture(pre, 0, 1, 0, in TP));
            var r = M4PoolFixture.Step(pre);
            var settled = r.Ctx.Ev.Items.OfType<LawEvent.MergerSettled>().SingleOrDefault();
            Assert.True(settled is not null, "決済ティックに決済されない: " + string.Join(",", r.Ctx.Ev.Items.Select(e => e.GetType().Name)));
            _out.WriteLine($"申請時の見積り {atFiling.Raw} / 決済ティック開始時の見積り {q.Raw} / 約定 {settled!.Consideration.Raw}");

            Assert.True(settled.Consideration == q, $"対価 見積り {q.Raw} ≠ 約定 {settled.Consideration.Raw}（差 {settled.Consideration.Raw - q.Raw}）");
            // S10 の A-01 には被取得社の現金の取り込み（PostAbsorption）も載るので、両社の和が対価の流出になる
            Money cash = Sum(r.Ctx.Buf, FsCode.S10, Account.A01_Cash, player) + Sum(r.Ctx.Buf, FsCode.S10, Account.A01_Cash, target);
            Assert.True(cash == -q, $"会社の現金の動き 見積り {(-q).Raw} ≠ 約定 {cash.Raw}");
            Assert.True(Sum(r.Ctx.Buf, FsCode.S10, Account.A11_AiInvestorPoolCash, EntityId.None) == q, "プールの現金の動きが見積りと違う");
            Assert.True(r.Next.Hold[1] == 0 && r.Next.S[1] == 0, "被取得社が残っている");
        }
    }
}
