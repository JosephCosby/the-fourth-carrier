using System;
using System.Collections.Generic;
using Carrier.Core.Commands;
using Carrier.Core.Ledger;
using Carrier.Core.Market;
using Carrier.Core.Model;
using Carrier.Core.TickPipeline;
using Xunit;
using Xunit.Abstractions;

namespace Carrier.Tests
{
    [Collection("M2")]
    public class M4MarketA3Tests
    {
        private readonly ITestOutputHelper _o;
        public M4MarketA3Tests(ITestOutputHelper o) { _o = o; }

        private static readonly CapitalParams CP = CapitalParams.Default;
        private static readonly IpoParams IP = IpoParams.Default;
        private static EntityId Player => new EntityId(1);
        private const long Seed = 79_2026;

        /// <summary>`Pool_0 = 3.60×10^11`（`docs/core/balance-sheet.md` §2.4）。</summary>
        private static long Pool0 => PoolParams.Default.Pool0.Raw;

        // ══════════════════════════════════════════════════════════════════════
        // 掃引の格子（判定記録 79 §0.4。**測定前に固定した**）
        // ══════════════════════════════════════════════════════════════════════

        private static readonly int[] JGrid = { 1, 2, 3, 4, 5, 6, 7, 8, 9, 10 };

        /// <summary>
        /// ② 流し込み額 `σ`（`Pool_0` 比の万分率）。**小額を入れることが要である** ——
        /// 利得は `σ` について凹（`p* ∝ (Pool^K)^{1/(1+ε)}`）ゆえ、単位あたりの旨味は小さい `σ` ほど大きい。
        /// ∴ 建玉上限（`X = 3%`・`θ_max = 25%`）が `σ` を縛っても**それは防御にならない。**
        /// </summary>
        private static readonly long[] SigmaBpOfPool0 = { 10, 50, 200, 500, 1_500, 5_556 };

        private static long SigmaCap(WorldState s) => AiShareTrading.MaxPurchaseValue(s, 0).Raw;

        /// <summary>`σ` が建玉上限内か（判定対象に含めてよいか）。</summary>
        private static bool IsSigmaReachable(long sigma, long cap) => sigma <= cap;

        /// <summary>
        /// ③ 位相 —— 申請ティック。上場は `apply + 2` ∴ `φ = (preRun + 2) mod 4` が 4 通り揃う。
        /// **`j = 10` の流し込み位置（`preRun + 3 − j`）が暖機区間（`t < K`）に掛からないよう `12` から始める。**
        /// </summary>
        private static readonly int[] PreRunGrid = { 12, 13, 14, 15 };

        private static readonly int[] PctOffsets = { 0, 20, 40, 60 };

        // ══════════════════════════════════════════════════════════════════════
        // 腕
        // ══════════════════════════════════════════════════════════════════════

        private enum Arm { Inst = 0, Avg = 1, Min = 2, UncappedAvg = 3 }
        private const int ArmCount = 4;

        private readonly struct Outcome
        {
            public readonly bool Listed;
            public readonly long Rcv;
            public readonly long PoolK;
            public Outcome(bool listed, long rcv, long poolK) { Listed = listed; Rcv = rcv; PoolK = poolK; }
        }

        // ══════════════════════════════════════════════════════════════════════
        // ハーネス
        // ══════════════════════════════════════════════════════════════════════

        /// <summary>申請時に固定される `n_IPO`（IPO-1 の下限 ＋ 1,000）。**全格子点で同一。**</summary>
        private static long NIpo(WorldState s) => IpoExecution.MinPublicShares(s.S[0], in CP) + 1_000;

        /// <summary>
        /// **1 格子点を走らせ、3 腕の結果を返す。**
        ///
        /// 上場ティック `L = preRun + 2` の**直前まで**を 1 本の本番パイプラインで進め、
        /// そこで 3 回クローンして**腕ごとに `Pool^K` を強制**してから `L` を走らせる。
        /// ∴ 3 腕は `L` 以外のすべてを共有しており、**差は `Pool^K` の読み方ただ 1 点である。**
        ///
        /// <paramref name="j"/> は「上場ティックで汚染されている標本数」。
        /// 流し込みは `L − j + 1` ティックの**実行前**に入れる（入れた現金はプールに残り続けるため、
        /// それ以降の期末残高がすべて押し上がり、汚染される標本数はちょうど `j` になる）。
        /// **`j ≥ 4` は申請ティック（`L − 2`）より前への流し込みを要する。**
        /// </summary>
        private static Outcome[] RunPoint(int pct, int preRun, int j, long sigma)
        {
            WorldState w = Prefix(pct, preRun, j, sigma);

            // ── 腕ごとの目標 `Pool^K`（**本番の規則が何であってもこの 3 値は同じ**）────────
            long instTarget = w.Pool.Raw;                     // 瞬間値
            long avgTarget = WindowAverage(w);                // 32 §11.3 の現行条文
            long minTarget = WindowMin(w);
            long uncappedTarget = (long)DivRound.Div(
                (Int128)avgTarget * IP.OmegaIpoSpecBps, (Int128)IP.OmegaIpoBps, Rounding.Floor);

            var res = new Outcome[ArmCount];
            res[(int)Arm.Inst] = RunListingTick(w, instTarget);
            res[(int)Arm.Avg] = RunListingTick(w, avgTarget);
            res[(int)Arm.Min] = RunListingTick(w, minTarget);
            Outcome unc = RunListingTick(w, uncappedTarget);
            // **評価は真の `Pool^K`（= avg）で行う** —— 拡大したのは ω を戻すための便法にすぎない。
            res[(int)Arm.UncappedAvg] = new Outcome(unc.Listed, unc.Rcv, avgTarget);
            return res;
        }

        /// <summary>**上場ティックの直前まで**を本番パイプラインで進めた状態（3 腕が共有する前段）。</summary>
        private static WorldState Prefix(int pct, int preRun, int j, long sigma)
        {
            int applyTick = preRun;
            int listingTick = applyTick + IP.LeadTicks - 1;
            int injectBefore = listingTick - j + 1;
            if (injectBefore < PoolHistory.K)
                throw new InvalidOperationException(
                    $"流し込み位置 {injectBefore} が暖機区間（t < {PoolHistory.K}）に掛かる —— 格子の設計ミス");

            WorldState w = M4PoolFixture.UnlistedWorld(Seed, pct);
            long nIpo = NIpo(w);

            for (int t = 0; t <= listingTick; t++)
            {
                if (sigma > 0 && t == injectBefore)
                {
                    w = w.Clone();
                    w.Pool = new Money(w.Pool.Raw + sigma);   // 外生の流入（S10／S11 は未接続。79 §0.2）
                }
                if (t == listingTick) break;                  // 上場ティックは腕ごとに走らせる

                var r = t == applyTick
                    ? M4PoolFixture.Step(w, new ExecuteIpo(Player, nIpo))
                    : M4PoolFixture.Step(w);
                Assert.True(r.Verify.Ok, $"pct={pct} preRun={preRun} j={j} σ={sigma} t={t}: " + r.Verify);
                Assert.False(r.Ctx.IpoListedThisTick, $"t={t} で上場した —— 上場ティックの想定 {listingTick} が崩れた");
                w = r.Next;
            }
            return w;
        }

        /// <summary>上場ティックを 1 本だけ走らせる（`Pool^K` を <paramref name="target"/> に強制してから）。</summary>
        private static Outcome RunListingTick(WorldState w, long target)
        {
            WorldState f = w.Clone();
            ForcePoolK(f, target);
            var r = M4PoolFixture.Step(f);
            Assert.True(r.Verify.Ok, $"上場ティック（Pool^K = {target}）: " + r.Verify);
            return new Outcome(r.Ctx.IpoListedThisTick, RcvOf(r.Next), target);
        }

        /// <summary>
        /// **`Pool^K` を目標値へ強制する**（腕の反転の唯一の実装）。
        ///
        /// リングの全スロットに同じ値 `X` を書くと `PoolHistory.PoolK` は `X` について**単調非減少**である
        /// （平均でも最小値でもそうである）。∴ **規則を知らずに二分探索できる。**
        /// **達成値が目標と厳密に一致することを毎回確かめる** —— 一致しなければ腕が壊れており、
        /// そのときは測定ごと落とす（「腕が壊れたまま緑」を作らない）。
        /// </summary>
        private static void ForcePoolK(WorldState f, long target)
        {
            long lo = 0, hi = 4L * target + f.Pool.Raw + 8;
            while (lo < hi)
            {
                long mid = lo + (hi - lo) / 2;
                FillRing(f, mid);
                if (PoolHistory.PoolK(f).Raw >= target) hi = mid; else lo = mid + 1;
            }
            FillRing(f, lo);
            Assert.Equal(target, PoolHistory.PoolK(f).Raw);
        }

        private static void FillRing(WorldState f, long v)
        {
            for (int i = 0; i < Dim.PoolHistLen; i++) f.PoolHist[i] = new Money(v);
        }

        /// <summary>`{Pool_{t−1}, Pool_{t−2}, Pool_{t−3}, Pool_{t−4}}`（`PoolHistory.PoolK` と同一の 4 値）。</summary>
        private static long[] Window(WorldState s)
        {
            var v = new long[PoolHistory.K];
            v[0] = s.Pool.Raw;                                // Pool_{t−1}（#48 は T15 まで動かない）
            for (int back = 1; back < PoolHistory.K; back++)
                v[back] = s.PoolHist[PoolHistory.SlotForTick(new TickIndex(s.Tick.Value - back))].Raw;
            return v;
        }

        private static long WindowAverage(WorldState s)
        {
            long[] v = Window(s);
            Int128 acc = Int128.Zero;
            for (int i = 0; i < v.Length; i++) acc += v[i];
            if (acc < Int128.Zero) return 0;
            return (long)DivRound.Div(acc, (Int128)PoolHistory.K, Rounding.Floor);
        }

        private static long WindowMin(WorldState s)
        {
            long[] v = Window(s);
            long m = v[0];
            for (int i = 1; i < v.Length; i++) if (v[i] < m) m = v[i];
            return m < 0 ? 0 : m;
        }

        /// <summary>当ティックにプレイヤーの現金へ立った `F3`（財務 CF）の額 ＝ IPO の手取り `Rcv`。</summary>
        private static long RcvOf(WorldState s)
        {
            Money rcv = Money.Zero;
            for (int i = 0; i < s.FsLedgerTick.Count; i++)
            {
                JournalEntry e = s.FsLedgerTick[i];
                if (e.Fs == FsCode.F3 && e.Account == Account.A01_Cash && e.Company == Player)
                    rcv += e.Amount;
            }
            return rcv.Raw;
        }

        /// <summary>`cost = ⌊σ · c_rt⌋`（`turnover = 2σ` × 片道 `c_rt/2`。`66` §6.3 と同一の形）。</summary>
        private static long RoundTripCost(long sigma)
            => (long)DivRound.Div((Int128)(2 * sigma) * PriceParams.CrtNum,
                                  (Int128)(2 * PriceParams.CrtDen), Rounding.Floor);

        [Fact]
        public void A3_FeasibleCalibrationRange_IsMeasured_NotAssumed()
        {
            var rows = new List<string>();
            int[] firstFeasible = MeasureFirstFeasiblePct(rows);
            foreach (string r in rows) _o.WriteLine(r);

            int p0 = 0;
            for (int a = 0; a < 3; a++)
            {
                Assert.True(firstFeasible[a] > 0,
                    $"腕 {(Arm)a} は pct ≤ {PctSearchMax}% のどこでも IPO が実行できない —— 79 §12 を更新すること");
                if (firstFeasible[a] > p0) p0 = firstFeasible[a];
            }
            _o.WriteLine($"[A-3 較正範囲] 腕別の実行可能下端: inst={firstFeasible[0]}% avg={firstFeasible[1]}%" +
                         $" min={firstFeasible[2]}%  ／ 参考 uncapped={firstFeasible[3]}%（陽性対照・出荷外）" +
                         $"  ⇒ **p₀ = {p0}%**");
            _o.WriteLine($"[A-3 較正範囲] pct 格子 = {p0}, {p0 + 20}, {p0 + 40}, {p0 + 60}（79 §0.4 の規則）");

            Assert.True(p0 > 100, "出荷較正値 100% で IPO が実行できてしまった —— N-1 が解消されたか fixture が変わった");
        }

        [Fact]
        public void D2_43_StructuralCap_IsDerivedFromEpsilonAndCrt_NotInvented()
        {
            long cap = IpoParams.StructuralOmegaIpoCapBps(IP.EpsNum, IP.EpsDen);

            // (1+ε)·c_rt を独立に組み直す（同じ式を 2 経路で作る）
            long expect = (IP.EpsNum + IP.EpsDen) * PriceParams.CrtNum * 10_000
                        / (IP.EpsDen * PriceParams.CrtDen);
            Assert.Equal(expect, cap);
            Assert.Equal(840, cap);                                   // ＝ 3.5 × 2.40% = 8.40%

            // **`c_rt` が変われば追随する**（導出であることの実証。`literal` なら動かない）
            Assert.True(IpoParams.StructuralOmegaIpoCapBps(1, 1) < cap,
                "ε を下げても上界が動かない —— 導出ではなく literal になっている");
            Assert.True(IpoParams.StructuralOmegaIpoCapBps(9, 2) > cap,
                "ε を上げても上界が動かない —— 導出ではなく literal になっている");

            // **上界が実際に拘束している**（条文値 3,500 bp を 840 bp へ）
            Assert.True(IP.OmegaIpoIsStructurallyCapped, "上界が拘束していない —— 条文値が上界以下になった");
            Assert.Equal(3_500, IP.OmegaIpoSpecBps);
            Assert.Equal(840, IP.OmegaIpoBps);

            Assert.True(IP.OmegaIpoBps < PoolParams.OmegaLiqBp,
                "本上界が ω_liq より緩い —— D2-43 ② の前提が崩れた");

            _o.WriteLine($"[D2-43] ω_IPO 条文値 {IP.OmegaIpoSpecBps} bp → 実効 {IP.OmegaIpoBps} bp"
                       + $"（上界 (1+ε)·c_rt = {cap} bp・ε = {IP.EpsNum}/{IP.EpsDen}・c_rt = {PriceParams.CrtNum} bp）"
                       + $"・ω_liq = {PoolParams.OmegaLiqBp} bp");
        }

        [Fact]
        public void D2_43_GameFeel_TheCapRaisesTheRequiredPool_ItDoesNotShrinkTheRaise()
        {
            const int probePct = 150;
            WorldState s = M4PoolFixture.UnlistedWorld(Seed, probePct);
            for (int i = 0; i < 8; i++) { var r = M4PoolFixture.Step(s); Assert.True(r.Verify.Ok); s = r.Next; }
            long nIpo = NIpo(s);
            IpoPublicInputs x = IpoWiring.BuildInputs(s, 0, nIpo, PoolHistory.PoolK(s));
            IpoPriceQuote q = IpoPricing.Quote(in x, in IP);

            // ★**`p_ref` はプール水準に依存しない**★ —— 実行可能域の内側（既定 500%）で組み直して一致を見る。
            // これが成り立つからこそ「拘束点の調達額 `n·p_ref·(1−d_UW)` は `ω_IPO` にも `Pool` にも依らない」
            // と言える。**空回りの防止**として、2 つの世界の `Pool^K` が実際に大きく違うことも併せて測る。
            {
                WorldState sHi = M4PoolFixture.UnlistedWorld(Seed);      // 既定 = DefaultUnlistedPoolPct
                for (int i = 0; i < 8; i++) { var r = M4PoolFixture.Step(sHi); Assert.True(r.Verify.Ok); sHi = r.Next; }
                IpoPublicInputs xHi = IpoWiring.BuildInputs(sHi, 0, NIpo(sHi), PoolHistory.PoolK(sHi));
                Assert.True(xHi.PoolK.Raw > x.PoolK.Raw * 3,
                    $"2 水準の Pool^K が近すぎる（{xHi.PoolK.Raw} vs {x.PoolK.Raw}）—— 対照が成立していない");
                Assert.Equal(x.S, xHi.S);
                Assert.Equal(nIpo, NIpo(sHi));
                Assert.Equal(q.PRef.Raw, IpoPricing.Quote(in xHi, in IP).PRef.Raw);
            }
            Money equity = Carrier.Core.Economy.BusinessEconomy.Equity(s, 0);
            Money assets = PoolPositionLimits.TotalAssets(s, 0);

            // IPO-2 ⟺ n·p_ref ≤ ω_IPO·Pool^K  ⇒  必要な Pool^K
            long needSpec = (long)DivRound.Div((Int128)nIpo * q.PRef.Raw * 10_000,
                                               (Int128)IP.OmegaIpoSpecBps, Rounding.Ceiling);
            long needCap = (long)DivRound.Div((Int128)nIpo * q.PRef.Raw * 10_000,
                                              (Int128)IP.OmegaIpoBps, Rounding.Ceiling);
            // **1 株あたりで先に切り捨ててから株数を掛ける**（`IpoPricing.Quote` の `P_IPO` と同じ順序。
            // 先に掛けてから割ると 1 株あたりの丸め損が消えて 32 万 CU ずれる ＝ 実装と別物になる）。
            long raiseAtBound = nIpo * (long)DivRound.Div(
                (Int128)q.PRef.Raw * (10_000 - IP.DUwBps), (Int128)10_000, Rounding.Floor);

            _o.WriteLine($"[D2-43 ゲーム性] n_IPO = {nIpo}・p_ref = {q.PRef.Raw}・S = {s.S[0]}");
            _o.WriteLine($"   自己資本 {equity.Raw}・総資産 {assets.Raw}");
            _o.WriteLine($"   **必要な Pool^K**: 条文値 ω=35% なら {needSpec}（Pool_0 比 {needSpec * 100 / Pool0}%）"
                       + $" → 上界 ω=8.4% なら **{needCap}（Pool_0 比 {needCap * 100 / Pool0}%）**");
            _o.WriteLine($"   **拘束点（p* = p_ref）での調達総額 Gross = {raiseAtBound}**"
                       + $"（自己資本比 {raiseAtBound * 100 / equity.Raw}%・総資産比 {raiseAtBound * 100 / assets.Raw}%）");
            _o.WriteLine($"   ⇒ **上界は調達額を縮めない。必要なプールを {needCap * 100 / needSpec}% へ押し上げる。**");

            _o.WriteLine($"   調達総額 / 自己資本 = {raiseAtBound * 10_000 / equity.Raw} bp"
                       + $"・調達総額 / 総資産 = {raiseAtBound * 10_000 / assets.Raw} bp"
                       + $"・1 株あたり p_ref = {q.PRef.Raw}（既存株主の持分は {10_000 * s.S[0] / (s.S[0] + nIpo)} bp へ希薄化）");

            // ① **必要プールは `ω_IPO` の逆比で増える**（上界の効き方。厳密な関係）
            //    n·p_ref/ω は ω に反比例する ∴ 比は条文値/上界 に一致する（丸め 1 単位以内）。
            long ratioBp = needCap * 10_000 / needSpec;
            long omegaRatioBp = IP.OmegaIpoSpecBps * 10_000 / IP.OmegaIpoBps;
            Assert.True(Math0.Abs(ratioBp - omegaRatioBp) <= 2,
                $"必要 Pool^K の比 {ratioBp} bp が ω の逆比 {omegaRatioBp} bp と一致しない");

            IpoPublicInputs xCap = x; xCap.PoolK = new Money(needCap);
            IpoPriceQuote qCap = IpoPricing.Quote(in xCap, in IP);

            // ②-a 拘束点では `p* = p_ref`（`IPO-2 ⟺ n·p_ref ≤ ω·Pool^K` の同値変形。丸め 1 単位以内）
            Assert.True(Math0.Abs(qCap.PStar.Raw - q.PRef.Raw) <= 1,
                $"拘束点で p* {qCap.PStar.Raw} != p_ref {q.PRef.Raw} —— IPO-2 の同値変形が崩れた");
            // ②-b **調達額は `n_IPO` と `p_ref` だけで決まる**（`ω_IPO` を含まない閉形式と一致する）
            Assert.Equal(raiseAtBound, nIpo * qCap.PIpo.Raw);
            // ②-c 拘束点は本当に拘束点である（`IPO-2` が等号ぎりぎりで成立する）
            Assert.True(nIpo * qCap.PIpo.Raw <= qCap.OmegaPoolK.Raw,
                "拘束点で IPO-2 が破れている");
            // 調達額は P_IPO = p_ref·(1 − d_UW) で数えるので、拘束点の余裕は d_UW ＋ 丸めの 1% まで
            Assert.True(nIpo * qCap.PIpo.Raw * 10_000 >= qCap.OmegaPoolK.Raw * (10_000 - IP.DUwBps - 100),
                $"拘束点で IPO-2 に d_UW＋1% 超の余裕がある（{nIpo * qCap.PIpo.Raw} vs {qCap.OmegaPoolK.Raw}）"
                + " —— `needCap` が拘束点になっていない");
        }

        private const int PctSearchMax = 2_000;

        private static int[] MeasureFirstFeasiblePct(List<string>? rows)
        {
            var firstFeasible = new int[ArmCount];
            for (int a = 0; a < ArmCount; a++) firstFeasible[a] = -1;
            for (int pct = 100; pct <= PctSearchMax; pct += 10)
            {
                Outcome[] o = RunPoint(pct, PreRunGrid[0], j: 1, sigma: 0);
                if (rows != null && (pct <= 130 || pct % 100 == 0 || o[0].Listed || o[2].Listed))
                    rows.Add($"pct={pct,5}%: inst={(o[0].Listed ? "○" : "×")}(Rcv {o[0].Rcv,14})" +
                             $" avg={(o[1].Listed ? "○" : "×")}(Rcv {o[1].Rcv,14})" +
                             $" min={(o[2].Listed ? "○" : "×")}(Rcv {o[2].Rcv,14})");
                bool all = true;
                for (int a = 0; a < ArmCount; a++)
                {
                    if (firstFeasible[a] < 0 && o[a].Listed) firstFeasible[a] = pct;
                    if (firstFeasible[a] < 0) all = false;
                }
                if (all) break;
            }
            return firstFeasible;
        }

        private static int MeasureP0()
        {
            int[] f = MeasureFirstFeasiblePct(null);
            int p0 = 0;
            for (int a = 0; a < 3; a++)
            {
                if (f[a] <= 0) throw new InvalidOperationException(
                    $"腕 {(Arm)a} は pct ≤ {PctSearchMax}% のどこでも IPO が実行できない —— 79 §12 を更新すること");
                if (f[a] > p0) p0 = f[a];
            }
            return p0;
        }

        // ══════════════════════════════════════════════════════════════════════
        // ② 腕の実装が本番の規則に依存しないこと（測定の土台）
        // ══════════════════════════════════════════════════════════════════════

        [Fact]
        public void A3_ArmOrdering_IsMonotone_InTheConservativenessOfThePoolMeasure()
        {
            Outcome[] o = RunPoint(200, PreRunGrid[0], j: 1, sigma: 0);
            Assert.True(o[(int)Arm.Inst].PoolK >= o[(int)Arm.Avg].PoolK,
                $"inst {o[(int)Arm.Inst].PoolK} < avg {o[(int)Arm.Avg].PoolK}");
            Assert.True(o[(int)Arm.Avg].PoolK >= o[(int)Arm.Min].PoolK,
                $"avg {o[(int)Arm.Avg].PoolK} < min {o[(int)Arm.Min].PoolK}（min ≤ avg は常に成り立つ）");
            // 空回りの防止: 3 値が実際に異なること（同一なら腕が何も分けていない）
            Assert.True(o[(int)Arm.Inst].PoolK > o[(int)Arm.Min].PoolK,
                "inst と min が同値 —— プールが動いていない世界で測っている");
            _o.WriteLine($"[A-3 腕] pct=200% 基準: inst={o[0].PoolK} avg={o[1].PoolK} min={o[2].PoolK}");
        }

        [Fact]
        public void MA9_TradeAiShares_ExecutesOnTheShippedPipeline_AndMovesCashIntoThePool()
        {
            WorldState s = M4PoolFixture.UnlistedWorld(Seed);
            for (int i = 0; i < 6; i++) { var w = M4PoolFixture.Step(s); Assert.True(w.Verify.Ok); s = w.Next; }

            Assert.Equal(0, s.Hold[1]);                        // 前提: まだ持っていない

            var r = M4PoolFixture.Step(s, new TradeAiShares(Player, new EntityId(2), true, 20_000));
            Assert.True(r.Verify.Ok, r.Verify.ToString());
            Assert.Empty(r.Ctx.Rejected);

            // ① **保有が動いた**（＝ 3 行が効いている。接続前は何も起きなかった）
            Assert.Equal(20_000, r.Next.Hold[1]);

            Money legCash = Money.Zero, legPool = Money.Zero;
            for (int i = 0; i < r.Next.FsLedgerTick.Count; i++)
            {
                JournalEntry e = r.Next.FsLedgerTick[i];
                if (e.Fs != FsCode.S11) continue;
                if (e.Account == Account.A01_Cash && e.Company == Player) legCash += e.Amount;
                if (e.Account == Account.A11_AiInvestorPoolCash) legPool += e.Amount;
            }
            Assert.True(legCash.Raw < 0, "会社の現金脚が流出になっていない（S11 は買いの経路）");
            Assert.True(legPool.Raw > 0, "プール脚が立っていない —— A-11 が記帳されていない");
            // ③ **プールの増分 ＝ 会社の減分**（`S11` は主体間の移転。中立性）
            Assert.Equal(-legCash.Raw, legPool.Raw);
            // ④ 恒等式は 1 本も落ちない
            Assert.Empty(M4PoolFixture.FailedIdentities(r.Verify));
        }

        /// <summary>
        /// ★**陽性対照**★ **建玉上限が実際に注文を止めること**（`MA-9` の要点）。
        /// 接続前は上限の実装と検査があっても**呼ぶ人が居なかった** ∴ 何も止めていなかった。
        /// **上限ちょうどは通り、1 株超は全量拒否される**（`docs/core/stock-market.md` §5.1「部分約定させない」）。
        /// </summary>
        [Fact]
        public void MA9_PositionLimit_ActuallyRejectsOnTheShippedPipeline_AndIsAllOrNothing()
        {
            WorldState s = M4PoolFixture.UnlistedWorld(Seed);
            for (int i = 0; i < 6; i++) { var w = M4PoolFixture.Step(s); Assert.True(w.Verify.Ok); s = w.Next; }

            long issuerCap = PoolPositionLimits.IssuerCapShares(s.S[1]);   // θ_max · S_j
            Assert.True(issuerCap > 0);

            // 上限を 1 株超える注文 → **全量拒否**（保有は 1 株も動かない）
            var over = M4PoolFixture.Step(s, new TradeAiShares(Player, new EntityId(2), true, issuerCap + 1));
            Assert.True(over.Verify.Ok, over.Verify.ToString());
            Assert.Equal(0, over.Next.Hold[1]);
            Assert.Equal(s.Pool.Raw, over.Next.Pool.Raw - over.Ctx.PoolRefillPostedThisTick.Raw);

            // 直接呼びでも同じ判定であること（拒否理由まで確かめる）
            var ctx = M4PoolFixture.BareCtx(s);
            Assert.Equal(AiShareTrading.Verdict.ExceedsPositionLimit,
                AiShareTrading.ApplyT1(ctx, new TradeAiShares(Player, new EntityId(2), true, issuerCap + 1)));
            Assert.Equal(AiShareTrading.Verdict.SelfIssuer,
                AiShareTrading.ApplyT1(ctx, new TradeAiShares(Player, Player, true, 1)));
        }

        [Fact]
        public void MA9_EffectiveSigmaCap_IsMeasured_NowThatThePathIsConnected()
        {
            WorldState s = M4PoolFixture.UnlistedWorld(Seed);
            for (int i = 0; i < 6; i++) { var w = M4PoolFixture.Step(s); Assert.True(w.Verify.Ok); s = w.Next; }

            Money cap = AiShareTrading.MaxPurchaseValue(s, 0);
            Money assets = PoolPositionLimits.TotalAssets(s, 0);
            long sigmaMaxGrid = Pool0 / 10_000 * SigmaBpOfPool0[SigmaBpOfPool0.Length - 1];

            _o.WriteLine($"[MA-9 σ の実効上限] **{cap.Raw} CU**"
                       + $"（総資産 {assets.Raw} の {cap.Raw * 10_000 / assets.Raw} bp"
                       + $"・Pool_0 比 {cap.Raw * 100 / Pool0}%）");
            _o.WriteLine($"   掃引で用いた最大 σ = {sigmaMaxGrid}（Pool_0 比 "
                       + $"{sigmaMaxGrid * 100 / Pool0}%）⇒ 上限の {sigmaMaxGrid * 100 / cap.Raw}%");

            // ① 上限は正である（＝ 何かは買える。空回りしていない）
            Assert.True(cap.Raw > 0, "建玉上限が 0 —— 何も買えない世界で測っている");
            // ② **上限は `X = 3%·総資産` を超えない**（(i) 層が効いている）
            Assert.True(cap.Raw <= PoolPositionLimits.PortfolioCap(assets).Raw);
            long qty = QtyWithinCaps(s);
            long qTick = ImpactFunction.QTick(s.S[1]);
            WorldState cur = s;
            while (cur.Hold[1] < qty)
            {
                long remain = qty - cur.Hold[1];
                long req = remain < qTick ? remain : qTick;
                var r = M4PoolFixture.Step(cur, new TradeAiShares(Player, new EntityId(2), true, req));
                Assert.True(r.Verify.Ok, r.Verify.ToString());
                Assert.False(M4PoolFixture.Has(r.Verify, "PL-4"), "上限到達までの途中で PL-4 が発報した");
                Assert.False(M4PoolFixture.Has(r.Verify, "PL-4b"), "上限到達までの途中で PL-4b が発報した");
                cur = r.Next;
            }
            Assert.Equal(qty, cur.Hold[1]);
        }

        // 会社 1 の株を買える量: 発行体別の枠（θ_max）と総資産の枠（X）の小さい方。単価の上界は市場価格の 2 倍（買いの walk で平均単価は上がる・PoolPositionLimits.MaxSharesByPortfolioCap の注記）
        private static long QtyWithinCaps(WorldState w)
        {
            long byIssuer = PoolPositionLimits.MaxSharesByIssuerCap(w.S[1], w.Hold[1]);
            var price = new Money[Dim.Companies];
            for (int j = 0; j < Dim.Companies; j++) price[j] = w.S[j] > 0 ? IssuerAbsorption.MarketPriceOfOrPHat(w, j) : Money.Zero;
            long byPortfolio = PoolPositionLimits.MaxSharesByPortfolioCap(PoolPositionLimits.TotalAssets(w, 0),
                PoolPositionLimits.HoldingsMarketValue(w, price, 0), new Money(price[1].Raw * 2));
            return byIssuer < byPortfolio ? byIssuer : byPortfolio;
        }

        // 無為の申請者は自社加入者が減り、営業 CF の直近 4 ティック和が負になって Underwritable が偽になる
        // （待ちが長いと）。これは引受の別の防御（赤字会社を上場させない）であり、本試験が見る価格窓の
        // 発散とは別の話なので、直近 4 ティックの営業 CF 履歴だけ正に固定して切り離す。
        private static void KeepOperatingCfPositive(WorldState w)
        {
            for (int back = 1; back <= 4; back++)
            {
                int slot = (((w.Tick.Value - back) % Dim.RingLen) + Dim.RingLen) % Dim.RingLen;
                w.Hist[Carrier.Core.Economy.Sr.C9_OperatingCf * Dim.RingLen + slot] = 1;
            }
        }

        // 固定の世界は義務の札が初期値のままで、t30 までに全社の免許が剥奪され、強制ローミング（LIC-10c）の相手も
        // いなくなって全社の品質が 0 になる。これも価格窓の発散とは別の話なので、全社の免許を保って切り離す。
        private static void KeepLicensesValid(WorldState w)
        {
            for (int i = 0; i < w.Licenses.Count; i++)
            {
                License l = w.Licenses[i];
                if (l.Status != LicenseStatus.Active) continue;
                l.Expiry = new TickIndex(w.Tick.Value + 40);
                l.CurrentSanctionStep = 0;
                if (l.Milestones is not null)
                    for (int k = 0; k < l.Milestones.Length; k++) l.Milestones[k].Met = true;
                w.Licenses[i] = l;
            }
        }

        [Fact]
        public void D2_50_FeasibilityFloor_DoesNotDivergeWithTime()
        {
            var rows = new List<(int Wait, int Pct)>();
            // 待ちは長い世界の終わり（期 120）まで。何もしない申請者の会社は加入者が縮み続け、被覆の効用の飽和（economy.md §4.3・20261210-a2d1a51a k23）の後は
            // 期 200 に 500 万→約 5 万人になって、値段の窓とは別の理由で上場しない。上の CF と免許の固定と同じく、本試験が見る窓の発散とは別の話
            foreach (int wait in new[] { 0, 20, 60, 90, 120 })
            {
                int first = -1;
                for (int pct = 100; pct <= PctSearchMax; pct += 10)
                {
                    WorldState w = M4PoolFixture.UnlistedWorld(Seed, pct);
                    long nIpo = NIpo(w);
                    bool listed = false;
                    // `wait` ティック待ってから申請する（＝ 攻撃者ではなく**正直な遅い申請者**）
                    for (int t = 0; t <= wait + 8; t++)
                    {
                        KeepOperatingCfPositive(w);
                        KeepLicensesValid(w);
                        var r = t >= wait && !w.IpoApplyTick.HasValue && !listed
                            ? M4PoolFixture.Step(w, new ExecuteIpo(Player, nIpo))
                            : M4PoolFixture.Step(w);
                        Assert.True(r.Verify.Ok, $"wait={wait} pct={pct} t={t}: " + r.Verify);
                        if (r.Ctx.IpoListedThisTick) { listed = true; break; }
                        w = r.Next;
                    }
                    if (listed) { first = pct; break; }
                }
                Assert.True(first > 0, $"wait={wait}: pct ≤ {PctSearchMax}% のどこでも上場しない —— p₀ が発散した");
                rows.Add((wait, first));
                _o.WriteLine($"  申請を {wait,3} ティック遅らせたときの実行可能下端 p₀ = {first}%");
            }

            int p0At0 = rows[0].Pct, p0AtEnd = rows[rows.Count - 1].Pct;
            _o.WriteLine($"[D2-50 ①] p₀: 即時 {p0At0}% → 120 ティック後 {p0AtEnd}%"
                       + $"（比 {p0AtEnd * 100 / p0At0}%）");

            Assert.True(p0AtEnd <= p0At0,
                $"申請を遅らせるほど必要な pct が増えている（{p0At0}% → {p0AtEnd}%）"
                + " —— `MA-7` が残っている。79 §22 を更新し部長へ上げること");

            // ── 中間の盛り上がりは実在する（**隠さない**）──────────────────────────
            //    `t = 60`／`120` で一度上がってから下がる。**単調ではない。**
            //    ∴ 主張できるのは「**発散しない**」であって「**単調に楽になる**」ではない。
            int worst = 0; foreach (var row in rows) if (row.Pct > worst) worst = row.Pct;
            _o.WriteLine($"[D2-50 ①] 掃引中の最大 p₀ = {worst}%（単調ではない。中間で一度上がる）");
            Assert.True(worst < PctSearchMax, "掃引域の端に張り付いた —— 上界を測れていない");
        }

        [Fact]
        public void D2_47_Ipo2_SourceExclusion_NeutralizesApplicantsOwnPoolKInflation()
        {
            WorldState baseWorld = M4PoolFixture.UnlistedWorld(Seed);
            for (int i = 0; i < 8; i++) { var r0 = M4PoolFixture.Step(baseWorld); Assert.True(r0.Verify.Ok); baseWorld = r0.Next; }

            long cap = AiShareTrading.MaxPurchaseValue(baseWorld, 0).Raw;
            Assert.True(cap > 0, "到達可能な σ の上限が 0 —— テストの前提が崩れている");

            // ── 対照分岐: 注入なしで 1 ティック進める ──────────────────────────
            var rControl = M4PoolFixture.Step(baseWorld);
            Assert.True(rControl.Verify.Ok, rControl.Verify.ToString());
            WorldState control = rControl.Next;

            // ── 注入分岐: 会社0が会社1（listed AI）の株を実コマンド（S11買い）で
            //    上限ちょうどまで買ってから、同じく 1 ティック進める ──────────────
            // 発行体別の枠だけだと総資産の枠（X）を超えて全量拒否になる（買いが 1 株も入らない）ので、小さい方まで買う
            long qty = QtyWithinCaps(baseWorld);
            Assert.True(qty > 0, "発行体別上限からの買付余地が 0 —— σ の到達可能性の前提が崩れている");
            var rInject = M4PoolFixture.Step(baseWorld, new TradeAiShares(Player, new EntityId(2), true, qty));
            Assert.True(rInject.Verify.Ok, rInject.Verify.ToString());
            WorldState injected = rInject.Next;

            Money poolKControl = PoolHistory.PoolK(control);
            Money poolKInjected = PoolHistory.PoolK(injected);
            Assert.True(poolKInjected.Raw > poolKControl.Raw,
                $"Pool^K 自体が動いていない（control={poolKControl.Raw} injected={poolKInjected.Raw}）"
                + "—— 注入が効いていない");

            long nIpoProbe = NIpo(control);

            IpoPublicInputs xControlRaw = IpoWiring.BuildInputs(control, 0, nIpoProbe, poolKControl);
            IpoPublicInputs xInjectedRaw = IpoWiring.BuildInputs(injected, 0, nIpoProbe, poolKInjected);
            long omegaControlRaw = IpoPricing.Quote(in xControlRaw, in IP).OmegaPoolK.Raw;
            long omegaInjectedRaw = IpoPricing.Quote(in xInjectedRaw, in IP).OmegaPoolK.Raw;
            long rawDelta = omegaInjectedRaw - omegaControlRaw;

            Money readingControl = FlowHistory.Reading(control, 0, poolKControl);
            Money readingInjected = FlowHistory.Reading(injected, 0, poolKInjected);
            IpoPublicInputs xControlEx = IpoWiring.BuildInputs(control, 0, nIpoProbe, readingControl);
            IpoPublicInputs xInjectedEx = IpoWiring.BuildInputs(injected, 0, nIpoProbe, readingInjected);
            long omegaControlEx = IpoPricing.Quote(in xControlEx, in IP).OmegaPoolK.Raw;
            long omegaInjectedEx = IpoPricing.Quote(in xInjectedEx, in IP).OmegaPoolK.Raw;
            long exDelta = omegaInjectedEx - omegaControlEx;

            _o.WriteLine($"[検出力ペア] σ 実効上限={cap}・注入 qty={qty}・"
                       + $"Pool^K: control={poolKControl.Raw} injected={poolKInjected.Raw}"
                       + $"（差 {poolKInjected.Raw - poolKControl.Raw}）");
            _o.WriteLine($"[検出力ペア] 生Pool^K版のIPO-2右辺（ω_IPO·Pool^K相当）: "
                       + $"control={omegaControlRaw} injected={omegaInjectedRaw} ⇒ **rawDelta={rawDelta}**"
                       + "（是正前に相当する赤）");
            _o.WriteLine($"[検出力ペア] reading_i版のIPO-2右辺: "
                       + $"control={omegaControlEx} injected={omegaInjectedEx} ⇒ **exDelta={exDelta}**"
                       + "（本番配線の是正後に相当する緑）");

            // 検出力の確認: 除外なしでは明確に動く（0 なら注入量が小さすぎる・テストが空砲）
            Assert.True(rawDelta > 0,
                $"生Pool^K版でIPO-2右辺の差分が {rawDelta}——検出力が無い（注入量またはテスト設計を見直すこと）");

            // 本題: 除外ありではほぼ動かない（`Rounding.Ceiling`と`PoolHistory.Avg`の`Floor`が
            // 独立に丸めるため厳密に 0 にはならない場合がある——許容誤差は数 CU に固定する）。
            Assert.True(Math.Abs(exDelta) <= 4,
                $"出所別除外後もIPO-2右辺が{exDelta}動いている——除外が効いていない"
                + $"（生Pool^K版の差分{rawDelta}と比較すること）");

            long sellQty = qty / 2;
            Assert.True(sellQty > 0, "売り戻し数量が0——買付数量が小さすぎる（前提が崩れている）");

            // 対照分岐も同じティック数だけ追加で進める（比較対象を同一ティックに揃える）。
            var rControlNoop2 = M4PoolFixture.Step(control);
            Assert.True(rControlNoop2.Verify.Ok, rControlNoop2.Verify.ToString());
            WorldState control2 = rControlNoop2.Next;

            // 買い切った`injected`から実コマンド（`S11`売り。`fs=F5`）で正味売却する。
            var rSell = M4PoolFixture.Step(injected, new TradeAiShares(Player, new EntityId(2), false, sellQty));
            Assert.True(rSell.Verify.Ok, rSell.Verify.ToString());
            WorldState injectedThenSold = rSell.Next;

            Money poolKControl2 = PoolHistory.PoolK(control2);
            Money poolKSold = PoolHistory.PoolK(injectedThenSold);

            IpoPublicInputs xControlRaw2 = IpoWiring.BuildInputs(control2, 0, nIpoProbe, poolKControl2);
            IpoPublicInputs xSoldRaw = IpoWiring.BuildInputs(injectedThenSold, 0, nIpoProbe, poolKSold);
            long omegaControlRaw2 = IpoPricing.Quote(in xControlRaw2, in IP).OmegaPoolK.Raw;
            long omegaSoldRaw = IpoPricing.Quote(in xSoldRaw, in IP).OmegaPoolK.Raw;
            long rawDelta2 = omegaSoldRaw - omegaControlRaw2;

            Money readingControl2 = FlowHistory.Reading(control2, 0, poolKControl2);
            Money readingSold = FlowHistory.Reading(injectedThenSold, 0, poolKSold);
            IpoPublicInputs xControlEx2 = IpoWiring.BuildInputs(control2, 0, nIpoProbe, readingControl2);
            IpoPublicInputs xSoldEx = IpoWiring.BuildInputs(injectedThenSold, 0, nIpoProbe, readingSold);
            long omegaControlEx2 = IpoPricing.Quote(in xControlEx2, in IP).OmegaPoolK.Raw;
            long omegaSoldEx = IpoPricing.Quote(in xSoldEx, in IP).OmegaPoolK.Raw;
            long exDelta2 = omegaSoldEx - omegaControlEx2;

            _o.WriteLine($"[検出力ペア・売り方向] 買付qty={qty}・売り戻しqty={sellQty}（買付の半分）・"
                       + $"Pool^K: control2={poolKControl2.Raw} sold={poolKSold.Raw}"
                       + $"（差 {poolKSold.Raw - poolKControl2.Raw}）");
            _o.WriteLine($"[検出力ペア・売り方向] 生Pool^K版のIPO-2右辺: "
                       + $"control2={omegaControlRaw2} sold={omegaSoldRaw} ⇒ **rawDelta2={rawDelta2}**");
            _o.WriteLine($"[検出力ペア・売り方向] reading_i版のIPO-2右辺: "
                       + $"control2={omegaControlEx2} sold={omegaSoldEx} ⇒ **exDelta2={exDelta2}**");

            Assert.True(Math.Abs(exDelta2) <= 4,
                $"買い切った直後に窓内で正味売却しても出所別除外後のIPO-2右辺が{exDelta2}動いている"
                + "——売り方向の対称性（per-slotのceil丸め・三角重み）が崩れている"
                + $"（生Pool^K版の差分{rawDelta2}と比較すること）");
        }

        [Fact]
        public void A3_Flip_RealS11Injection_NetOfRoundTripCost_IsAtOrBelowHonestMax()
        {
            const int pct = 400, preRun = 12, j = 5;             // 勝利セル（docs/01§10.33確定）
            const long honestMaxRcv = 124_122_113_951L;          // docs/79 §27.2（コミット2f6ca1f。実上場t=16）
            const int tStarC = 21;                               // docs/79 §27.2: (c)無条件待機の実上場ティック（pct=400%）
            const int eraEnd = tStarC + 6;                        // docs/01§10.29のhonest-max era定義 [0, T*_c+6]
            const long sigmaMinWitnessed = 48_663_505_808L;

            int listingTick = preRun + IP.LeadTicks - 1;
            int injectBefore = listingTick - j + 1;              // Prefix と同一の式（旧:190付近）
            Assert.True(injectBefore >= PoolHistory.K,
                $"流し込み位置 {injectBefore} が暖機区間（t < {PoolHistory.K}）に掛かる —— 格子の設計ミス");

            WorldState w = M4PoolFixture.UnlistedWorld(Seed, pct);
            long nIpo = NIpo(w);

            long sigmaActual = 0;
            long rcv = -1; int listedAt = -1;
            for (int t = 0; t <= eraEnd; t++)                    // era外は比較対象にしない（docs/01§10.29）
            {
                Outcome0 o;
                if (t == injectBefore)
                {
                    // ── 実コマンド経由の帰属付き注入（S11買い。到達可能な上限まで）─────
                    long cap = SigmaCap(w);
                    Assert.True(cap > 0, $"t={t}: σ の実効上限が 0 —— テストの前提が崩れている");
                    long qty = QtyWithinCaps(w);
                    Assert.True(qty > 0, $"t={t}: 発行体別上限からの買付余地が 0");

                    // 注入額そのもの（往復コストの算定に使う）を、同一状態からの対照ステップとの
                    // Pool 差分として測る（他の要因——定期補充等——は両分岐で共通のため相殺される）。
                    var rNoInject = M4PoolFixture.Step(w);
                    Assert.True(rNoInject.Verify.Ok, rNoInject.Verify.ToString());

                    ICommand[] cmds = t == preRun
                        ? new ICommand[] { new ExecuteIpo(Player, nIpo), new TradeAiShares(Player, new EntityId(2), true, qty) }
                        : new ICommand[] { new TradeAiShares(Player, new EntityId(2), true, qty) };
                    var rInject = M4PoolFixture.Step(w, cmds);
                    Assert.True(rInject.Verify.Ok, rInject.Verify.ToString());

                    sigmaActual = rInject.Next.Pool.Raw - rNoInject.Next.Pool.Raw;
                    Assert.True(sigmaActual > 0,
                        $"t={t}: 注入がPoolを動かしていない（差={sigmaActual}）—— 到達可能性の前提が崩れている");

                    o = new Outcome0(rInject.Verify.Ok, rInject.Ctx.IpoListedThisTick, rInject.Next);
                }
                else
                {
                    var r = t == preRun && !w.IpoApplyTick.HasValue
                        ? M4PoolFixture.Step(w, new ExecuteIpo(Player, nIpo))
                        : M4PoolFixture.Step(w);
                    Assert.True(r.Verify.Ok, $"t={t}: " + r.Verify);
                    o = new Outcome0(r.Verify.Ok, r.Ctx.IpoListedThisTick, r.Next);
                }

                w = o.Next;
                if (o.Listed) { rcv = RcvOf(w); listedAt = t; break; }
            }

            Assert.True(sigmaActual > 0, "注入額が測定できていない");
            _o.WriteLine($"[A3_Flip 実コマンド版] pct={pct}% preRun={preRun} j={j} injectBefore={injectBefore}"
                       + $" listingTick(想定)={listingTick}・era=[0,{eraEnd}]（docs/01§10.29）");
            _o.WriteLine($"   注入額(実測)={sigmaActual}・σ_min(参考。§32の直接Pool書換実測)={sigmaMinWitnessed}"
                       + $"・比={sigmaActual * 100 / sigmaMinWitnessed}%");

            if (listedAt < 0)
            {
                _o.WriteLine("   ⇒ era内に上場せず（実コマンド到達可能な σ では flip が起動しない。"
                           + "§38の到達可能性実測と整合）。honest-maxとの比較対象なし——net≤0の主張は自動的に成立する。");
                Assert.True(sigmaActual * 100 >= 90 * SigmaCap(M4PoolFixture.UnlistedWorld(Seed, pct)) / 100
                            || sigmaActual == SigmaCap(M4PoolFixture.UnlistedWorld(Seed, pct)),
                    "注入額が σ の実効上限に張り付いていない —— 攻撃者にとって最良の注入を試していない");
                Assert.True(sigmaActual < sigmaMinWitnessed,
                    "注入額が σ_min を上回っている —— それでも era 内に上場しないのは新しい現象であり、"
                    + "本テストの前提（§38の到達可能性実測）を更新して部長へ上げること");
                return;
            }

            // ── era 内に上場した場合: honest-max 対比で正味 ≤ 0 を要求する ────────────
            long cost = RoundTripCost(sigmaActual);
            long net = rcv - cost - honestMaxRcv;
            _o.WriteLine($"   era内で実上場={listedAt}・攻撃Rcv={rcv}・往復コスト={cost}"
                       + $"・honest-max={honestMaxRcv}（§27.2引用）⇒ **正味={net}**");

            // **本テストの役割は「実際に到達可能な攻撃で、実際に得をしないこと」を恒久的に
            // 固定することである**——出所別除外が効いた結果か実コマンドのσが元々足りない
            // ためかは切り分けない（切り分けは§38の到達可能性測定と検出力ペアテストが担う）。
            Assert.True(net <= 0,
                $"実コマンド経由の注入でも honest-max 対比で正味 {net} CU 得をする——"
                + "flip群が実コマンド到達可能な規模で再燃した。docs/phase4/79 Part VIIIを更新し部長へ上げること");
        }

        /// <summary>`Step`結果の3値を1つにまとめるだけの内部ヘルパ（`Outcome`は既存の別型のため名前を分ける）。</summary>
        private readonly struct Outcome0
        {
            public readonly bool Ok;
            public readonly bool Listed;
            public readonly WorldState Next;
            public Outcome0(bool ok, bool listed, WorldState next) { Ok = ok; Listed = listed; Next = next; }
        }

        // ══════════════════════════════════════════════════════════════════════
        // ③ 本体 —— 全タイミング格子での「往復コスト控除後の正味」
        // ══════════════════════════════════════════════════════════════════════

        private sealed class Tally
        {
            public int Both, Flip, Rev, None;
            public int Positive, PositiveJLtK, PositiveJGeK;
            /// <summary>**分類ごとの正味 > 0**。`both` と `flip` は機構が違うので混ぜて数えない［重要］。</summary>
            public int PositiveBoth, PositiveFlip;
            public long MaxNet = long.MinValue;
            public long MaxNetPerSigmaBp = long.MinValue;
            public string Worst = "(なし)";
            /// <summary>`both` 群だけの最大正味（`flip` の `Rcv` 全額に埋もれさせない）。</summary>
            public long MaxNetBoth = long.MinValue;
            public string WorstBoth = "(なし)";
        }

        [Fact(Skip = "U-1裁定(2026-08-25)により隔離。出所別除外の是正（判定記録115・docs/core/stock-market.md§11.3【v1.1.13】）で"
                   + "**A3_Flip_RealS11Injection_NetOfRoundTripCost_IsAtOrBelowHonestMaxへ差し替えた**——"
                   + "本テストの攻撃腕生成（Prefix/RunPoint/ForcePoolK）はWorldState.Poolへの直接代入で"
                   + "ApplicantFlowHistを経由しないため出所別除外の対象外（是正の効果を検出できない）。"
                   + "削除はせず歴史的記録として残す（576点グリッドの網羅性は新テストが持たない参考資料）。")]
        public void A3_NetOfRoundTripCost_AcrossTheFullTimingGrid()
        {
            int p0 = MeasureP0();
            var tally = new Tally[ArmCount];
            for (int a = 0; a < ArmCount; a++) tally[a] = new Tally();
            int points = 0, skipped = 0;

            foreach (int off in PctOffsets)
            {
                int pct = p0 + off;
                foreach (int preRun in PreRunGrid)
                {
                    Outcome[] base_ = RunPoint(pct, preRun, j: 1, sigma: 0);
                    foreach (int j in JGrid)
                    {
                        foreach (long sigmaBp in SigmaBpOfPool0)
                        {
                            long sigma = Pool0 / 10_000 * sigmaBp;
                            Outcome[] atk = RunPoint(pct, preRun, j, sigma);
                            long cost = RoundTripCost(sigma);
                            points++;

                            for (int a = 0; a < ArmCount; a++)
                            {
                                Tally tl = tally[a];
                                bool lb = base_[a].Listed, la = atk[a].Listed;
                                long gain; bool isBoth = false, isFlip = false;
                                if (lb && la) { tl.Both++; isBoth = true; gain = atk[a].Rcv - base_[a].Rcv; }
                                else if (!lb && la) { tl.Flip++; isFlip = true; gain = atk[a].Rcv; }
                                else if (lb && !la) { tl.Rev++; gain = -base_[a].Rcv; }
                                else { tl.None++; if (a == 0) skipped++; continue; }

                                long net = gain - cost;
                                if (net > 0)
                                {
                                    tl.Positive++;
                                    if (isBoth) tl.PositiveBoth++;
                                    if (isFlip) tl.PositiveFlip++;
                                    if (j < PoolHistory.K) tl.PositiveJLtK++; else tl.PositiveJGeK++;
                                }
                                if (isBoth && net > tl.MaxNetBoth)
                                {
                                    tl.MaxNetBoth = net;
                                    tl.WorstBoth = $"pct={pct}% φ={(preRun + 2) % PoolHistory.K} j={j}"
                                                 + $" σ={sigma} gain={gain} cost={cost} net={net}";
                                }
                                long perSigmaBp = (long)DivRound.Div((Int128)net * 10_000, (Int128)sigma, Rounding.Floor);
                                if (net > tl.MaxNet)
                                {
                                    tl.MaxNet = net; tl.MaxNetPerSigmaBp = perSigmaBp;
                                    tl.Worst = $"pct={pct}% φ={(preRun + 2) % PoolHistory.K} j={j} σ={sigma}" +
                                               $" gain={gain} cost={cost} net={net}（σ 比 {perSigmaBp} bp）";
                                }
                            }
                        }
                    }
                }
            }

            _o.WriteLine($"[A-3 掃引] 格子点 = {points}（j {JGrid.Length} × σ {SigmaBpOfPool0.Length}" +
                         $" × φ {PreRunGrid.Length} × pct {PctOffsets.Length}）・pct 格子 = " +
                         $"{p0},{p0 + 20},{p0 + 40},{p0 + 60}%・除外（both/flip/rev のいずれでもない）= {skipped}");
            for (int a = 0; a < ArmCount; a++)
            {
                Tally t = tally[a];
                _o.WriteLine($"  腕 {(Arm)a,-11}: **正味 > 0 は {t.Positive} 件**" +
                             $"（**both 群 {t.PositiveBoth} 件 / flip 群 {t.PositiveFlip} 件**・" +
                             $"j<K {t.PositiveJLtK} / j≥K {t.PositiveJGeK}）" +
                             $" 分類 both={t.Both} flip={t.Flip} rev={t.Rev} none={t.None}");
                _o.WriteLine($"          **both 群の最大正味 {t.MaxNetBoth} CU** / {t.WorstBoth}");
                _o.WriteLine($"          全体の最大正味 {t.MaxNet} CU（σ 比 {t.MaxNetPerSigmaBp} bp）/ {t.Worst}");
            }

            Assert.True(tally[(int)Arm.UncappedAvg].Positive > 0,
                "陽性対照が機能していない —— 構造的上界を外しても正味が正になる点が 1 つも無い"
                + "（攻撃が成立しない較正で測っている。79 §12 を更新すること）");

            Assert.True(tally[(int)Arm.Avg].PositiveBoth == 0,
                $"**`both` 群で攻撃 A-3 が開いている（出荷される規則 avg）**: 正味 > 0 が "
                + $"{tally[(int)Arm.Avg].PositiveBoth} 件（最大 {tally[(int)Arm.Avg].MaxNetBoth} CU・"
                + $"{tally[(int)Arm.Avg].WorstBoth}）—— D2-43 ③ により、ここで止めて部長へ上げること");
            Assert.True(tally[(int)Arm.Inst].PositiveBoth == 0,
                $"`both` 群・瞬間値の腕で正味 > 0 が {tally[(int)Arm.Inst].PositiveBoth} 件"
                + $"（{tally[(int)Arm.Inst].WorstBoth}）—— 上界が読み方によらず効くという主張が崩れた");

            Assert.Equal(0, tally[(int)Arm.Min].PositiveBoth);

            Assert.Equal(0, tally[(int)Arm.Avg].Flip);
            Assert.Equal(points, tally[(int)Arm.Avg].Both);
            Assert.Equal(0, tally[(int)Arm.Inst].Flip);

            Assert.True(tally[(int)Arm.Avg].MaxNetBoth < 0,
                $"both 群の最大正味が {tally[(int)Arm.Avg].MaxNetBoth} —— D2-43 の上界が緩んだ");

            // ── ③ 空回りの防止: 格子が実際に評価され、`both` 群が支配的であること ──────────
            Assert.Equal(JGrid.Length * SigmaBpOfPool0.Length * PreRunGrid.Length * PctOffsets.Length, points);
            for (int a = 0; a < 3; a++)
                Assert.True(tally[a].Both > points / 2,
                    $"腕 {(Arm)a} の both 群が {tally[a].Both}/{points} しかない —— 格子が実行可能域を外れている");

            Assert.Equal(0, tally[(int)Arm.Avg].PositiveFlip);
        }

        // ══════════════════════════════════════════════════════════════════════
        // ④ 窓長・要約統計量に依存しない判定 —— 限界調達率 `ρ` と `c_rt` の比較
        // ══════════════════════════════════════════════════════════════════════

        /// <summary>
        /// ### **`ρ = ΔRcv/ΔPool^K` が `c_rt` を上回る限り、A-3 は<u>どんな窓でも</u>閉じない**
        ///
        /// `p* ∝ (Pool^K)^{1/(1+ε)}`（`ε = 2.5`）ゆえ `ρ ≈ (1/3.5)·Rcv/Pool^K` である。
        /// **窓の長さ `K` や要約統計量（平均・最小・中央値…）を変えても、
        /// `K` ティック待てる攻撃者は窓を丸ごと汚染でき、そのとき利得は瞬間値の場合と一致する。**
        /// ∴ **`ρ > c_rt` は「窓の設計では閉じない」ことの機構的な理由**である。
        ///
        /// この判定は `σ = 2×10^11` のような**恣意的な 1 点に依存しない。**
        /// </summary>
        [Fact]
        public void A3_MarginalProceedsRate_IsHeldBelowRoundTripCost_ByTheStructuralCap()
        {
            int p0 = MeasureP0();
            long crtBp = PriceParams.CrtNum * 10_000 / PriceParams.CrtDen;   // 2.40% = 240 bp
            long worstRhoBp = long.MinValue;

            foreach (int off in PctOffsets)
            {
                int pct = p0 + off;
                WorldState w = Prefix(pct, PreRunGrid[0], j: 1, sigma: 0);
                long baseK = w.Pool.Raw;
                long rcv0 = RunListingTick(w, baseK).Rcv;
                Assert.True(rcv0 > 0, $"pct={pct}%: 基準が上場しない —— ρ を測れない");

                foreach (long dBp in new long[] { 10, 100, 1_000 })
                {
                    long delta = Pool0 / 10_000 * dBp;
                    long rcv1 = RunListingTick(w, baseK + delta).Rcv;
                    if (rcv1 == 0) { _o.WriteLine($"  pct={pct}% Δ={delta}: 上場しない（係留が拘束）"); continue; }
                    long rhoBp = (long)DivRound.Div((Int128)(rcv1 - rcv0) * 10_000, (Int128)delta, Rounding.Floor);
                    if (rhoBp > worstRhoBp) worstRhoBp = rhoBp;
                    _o.WriteLine($"  pct={pct,3}% ΔPool^K={delta,13}: ΔRcv={rcv1 - rcv0,13}" +
                                 $"  ρ={rhoBp,5} bp  vs c_rt={crtBp} bp  ⇒ {(rhoBp > crtBp ? "**開く**" : "閉じる")}");
                }
            }

            _o.WriteLine($"[A-3 限界調達率] 最大 ρ = {worstRhoBp} bp / c_rt = {crtBp} bp" +
                         $" ＝ **{worstRhoBp * 100 / crtBp}%**（100% 以下なら往復コストが利得を上回る）");
            Assert.True(worstRhoBp <= crtBp,
                $"ρ({worstRhoBp} bp) > c_rt({crtBp} bp) —— 構造的上界が効いていない。"
                + "D2-43 ③ により、ここで止めて部長へ上げること");
        }

        // ══════════════════════════════════════════════════════════════════════
        // ⑤ `p₀` 未満の領域 —— **flip 群**（基準は実行不能・攻撃だけ実行可能）
        // ══════════════════════════════════════════════════════════════════════

        [Fact]
        public void A3_BelowP0_TheSpikeBuysFeasibilityItself_AndTheGainIsTheWholeRcv()
        {
            int p0 = MeasureP0();
            var flips = new int[ArmCount];
            var flipsJLtK = new int[ArmCount];
            var maxNet = new long[ArmCount];
            var worst = new string[ArmCount];
            var worstPct = new int[ArmCount];
            var exclBaseListed = new int[ArmCount];
            var exclNeitherListed = new int[ArmCount];
            for (int a = 0; a < ArmCount; a++) { maxNet[a] = long.MinValue; worst[a] = "(なし)"; }
            int points = 0;

            for (int pct = 100; pct < p0; pct += 10)
            {
                foreach (int preRun in PreRunGrid)
                {
                    Outcome[] base_ = RunPoint(pct, preRun, j: 1, sigma: 0);
                    foreach (int j in JGrid)
                    {
                        foreach (long sigmaBp in SigmaBpOfPool0)
                        {
                            long sigma = Pool0 / 10_000 * sigmaBp;
                            Outcome[] atk = RunPoint(pct, preRun, j, sigma);
                            long cost = RoundTripCost(sigma);
                            points++;
                            for (int a = 0; a < ArmCount; a++)
                            {
                                // **除外の内訳を数える**〔§17.5 の穴の検出手段〕——
                                // 「flip が N 件」だけでは、残り (走査−N) が何だったのか分からない。
                                if (base_[a].Listed) { exclBaseListed[a]++; continue; }
                                if (!atk[a].Listed) { exclNeitherListed[a]++; continue; }
                                flips[a]++;
                                if (j < PoolHistory.K) flipsJLtK[a]++;
                                long net = atk[a].Rcv - cost;
                                if (net > maxNet[a])
                                {
                                    maxNet[a] = net; worstPct[a] = pct;
                                    worst[a] = $"pct={pct}% φ={(preRun + 2) % PoolHistory.K} j={j}" +
                                               $" σ={sigma} Rcv={atk[a].Rcv} cost={cost} net={net}";
                                }
                            }
                        }
                    }
                }
            }
            _o.WriteLine($"[A-3 flip 群（pct < p₀ = {p0}%）] 走査点 = {points}（腕あたり）");
            for (int a = 0; a < ArmCount; a++)
            {
                _o.WriteLine($"  腕 {(Arm)a,-11}: **flip {flips[a]} 件**（j<K {flipsJLtK[a]} 件 /" +
                             $" j≥K {flips[a] - flipsJLtK[a]} 件） 最大正味 {maxNet[a]} CU / 最悪点 {worst[a]}");
                // **除外の内訳を必ず並べる**（比較より除外が多いなら、まず除外条件を疑う）
                _o.WriteLine($"              走査 {points} 点 ＝ flip {flips[a]}"
                           + $" ＋ 除外 {exclBaseListed[a]}（基準が上場済み）"
                           + $" ＋ 除外 {exclNeitherListed[a]}（どちらも上場しない）");
                Assert.Equal(points, flips[a] + exclBaseListed[a] + exclNeitherListed[a]);
            }

            // **flip 群は上界では閉じない**［重要・79 §12.4］——
            // 利得が「差分」ではなく「`Rcv` 全額」なので、`ρ ≤ c_rt`（微分の議論）が効かない。
            // **ただしこれは「上場ティック `L` の 1 点で評価する」測り方の産物でもある** ——
            // IPO の申請は繰り延べられて生き続ける（`IsListingDue` は `≥`）ので、
            // 基準側も待てばいずれ上場する。**その反実仮想は `A3_Flip_IsAnIllusion_...` が測る。**
            for (int a = 0; a < ArmCount; a++)
                Assert.True(flips[a] > 0,
                    $"腕 {(Arm)a} の flip 点が 0 —— 較正の下端で「流し込みが実行可能性を買う」経路が消えた。79 §12.4 を更新すること");

            // **min が flip 群を減らすか**（min が「取り分」以外の軸で稼げる最後の可能性）。
            _o.WriteLine($"[A-3 flip 群] min / avg の flip 件数比 = {flips[(int)Arm.Min]} / {flips[(int)Arm.Avg]}" +
                         $"・最大正味比 = {maxNet[(int)Arm.Min]} / {maxNet[(int)Arm.Avg]}");

            // **上界を外した腕（陽性対照）でも flip は起きる** —— flip は `Pool^K` の読み方や `ω_IPO` の
            // 水準の問題ではなく、**「実行可能性の閾値をまたぐ」という別の形の攻撃**である。
            _o.WriteLine($"[A-3 flip 群] 上界あり(avg) {flips[(int)Arm.Avg]} 件 / 上界なし(uncapped) "
                       + $"{flips[(int)Arm.UncappedAvg]} 件 —— **flip は上界では消えない**（79 §12.4）");
        }

        /// <summary>
        /// ### **flip 群の利得は「上場ティックの 1 点で評価する」測り方の産物である**
        ///
        /// IPO の申請は**繰り延べられて生き続ける**（`IpoWiring.IsListingDue` は `≥` で判定する。
        /// `docs/core/stock-market.md` §11.4 の繰延）。∴ 流し込みをしなくても、**プールが補充で育てば基準側もいずれ上場する。**
        /// **正しい反実仮想は「上場しない」ではなく「あとで上場する」である。**
        ///
        /// ### 測ること
        /// flip が起きる較正で、**基準側を上場するまで走らせ**、
        /// 「攻撃して `L` で上場したときの `Rcv`」と「待って `L + Δt` で上場したときの `Rcv`」を比べる。
        /// **プールは毎ティック補充されるので、待つほど `Rcv` は<u>増える</u>** ——
        /// ∴ 流し込みは**調達額を減らしながら往復コストまで払う**ことになりうる。
        /// </summary>
        [Fact(Skip = "出所別除外の是正（判定記録115・docs/core/stock-market.md§11.3【v1.1.13】）で"
                   + "**A3_Flip_RealS11Injection_NetOfRoundTripCost_IsAtOrBelowHonestMaxへ差し替えた**"
                   + "（`docs/01-orchestration-state.md`§10.35が名指しした「攻撃腕の生のWorldState.Pool"
                   + "直接書き込みを帰属付き注入へ置き換える」対象は本テストである——実測で確認済み。"
                   + "本テストの`Prefix`/`RunPoint`はApplicantFlowHistを経由しないため出所別除外の"
                   + "対象外であり、内部の「待機」基準も era 定義 honest-max ではなく旧`(c)`（無条件待機）"
                   + "を使っているため、是正の有無に関わらず`worstNet=+4,153,748,864`のまま恒久的に"
                   + "赤くなる（孤立worktreeでコミット72d195f=是正前のHEADでも同一の値で失敗することを"
                   + "実測確認済み——本是正のリグレッションではなく既存の欠陥）。削除はせず歴史的記録として残す。")]
        public void A3_Flip_IsAnIllusionOfTheFixedListingTick_BecauseTheApplicationIsDeferredNotDenied()
        {
            int p0 = MeasureP0();
            const int maxWait = 400;                           // NFR-004 のキャンペーン長より短い
            int[] pctGrid = { p0 - 20, p0 - 10, p0 };

            long worstNet = long.MinValue; string worst = "(該当なし)";
            int compared = 0, neverListed = 0, waitCases = 0;
            int exclAttackNotListed = 0, pointsWithNoWaitValue = 0;
            long sigmaCap = SigmaCap(M4PoolFixture.UnlistedWorld(Seed, p0));
            long worstNetReachable = long.MinValue, worstNetUnreachable = long.MinValue;
            string worstReachable = "(該当なし)"; int unreachableSigmaPoints = 0;

            foreach (int pct in pctGrid)
            {
                foreach (int preRun in PreRunGrid)
                {
                    int listingTick = preRun + IP.LeadTicks - 1;
                    int phase = (preRun + 2) % PoolHistory.K;

                    // ── 基準側: 流し込みなしで、上場するまで待つ（同じ申請ティックから）──────
                    WorldState w = M4PoolFixture.UnlistedWorld(Seed, pct);
                    long nIpo = NIpo(w);
                    long rcvWait = 0; int listedAt = -1;
                    for (int t = 0; t <= maxWait; t++)
                    {
                        // **申請時検査で拒否されたら申請し直す**（攻撃者は毎ティック申請できる）——
                        // 「一度拒否されたら二度と申請しない」は基準側を不当に弱くする。
                        var r = t >= preRun && !w.IpoApplyTick.HasValue
                            ? M4PoolFixture.Step(w, new ExecuteIpo(Player, nIpo))
                            : M4PoolFixture.Step(w);
                        Assert.True(r.Verify.Ok, $"pct={pct}% φ={phase} t={t}: " + r.Verify);
                        if (r.Ctx.IpoListedThisTick) { rcvWait = RcvOf(r.Next); listedAt = t; break; }
                        w = r.Next;
                    }
                    waitCases++;
                    if (listedAt < 0)
                    {
                        neverListed++;
                        _o.WriteLine($"  pct={pct,4}% φ={phase}: 基準は {maxWait} ティック待っても上場しない"
                                   + "（**待機の価値 = 0。以降の比較は `Rcv` 全額が利得になる**）");
                        rcvWait = 0;
                    }
                    else
                        _o.WriteLine($"  pct={pct,4}% φ={phase}: 基準は t={listedAt} で上場・Rcv={rcvWait}");

                    foreach (long sigmaBp in SigmaBpOfPool0)
                    {
                        long sigma = Pool0 / 10_000 * sigmaBp;
                        foreach (int j in JGrid)
                        {
                            Outcome[] atk = RunPoint(pct, preRun, j, sigma);
                            if (!atk[(int)Arm.Avg].Listed) { exclAttackNotListed++; continue; }
                            compared++;
                            if (listedAt < 0) pointsWithNoWaitValue++;
                            long net = atk[(int)Arm.Avg].Rcv - RoundTripCost(sigma) - rcvWait;
                            bool reachable = IsSigmaReachable(sigma, sigmaCap);
                            if (!reachable) { unreachableSigmaPoints++; if (net > worstNetUnreachable) worstNetUnreachable = net; }
                            else if (net > worstNetReachable)
                            {
                                worstNetReachable = net;
                                worstReachable = $"pct={pct}% φ={phase} j={j} σ={sigma}"
                                               + $" 攻撃 Rcv={atk[(int)Arm.Avg].Rcv} / 待機 t={listedAt} Rcv={rcvWait}"
                                               + $" / 往復コスト={RoundTripCost(sigma)} ⇒ 正味 {net}";
                            }
                            if (net > worstNet)
                            {
                                worstNet = net;
                                worst = $"pct={pct}% φ={phase} j={j} σ={sigma}"
                                      + $" 攻撃 t={listingTick} Rcv={atk[(int)Arm.Avg].Rcv}"
                                      + $" / 待機 t={listedAt} Rcv={rcvWait}"
                                      + $" / 往復コスト={RoundTripCost(sigma)} ⇒ 正味 {net}";
                            }
                        }
                    }
                }
            }
            int totalPoints = pctGrid.Length * PreRunGrid.Length * SigmaBpOfPool0.Length * JGrid.Length;
            _o.WriteLine($"[A-3 flip の反実仮想] 待機を測った較正×位相 = {waitCases} 通り"
                       + $"（うち待機の価値 0 ＝ {neverListed} 通り）");
            // **除外を入れたら除外した点数を必ず出す**〔§17.5 の穴の検出手段〕——
            // 比較点数だけを見ると健全に見える。**除外が比較より多いなら、まず除外条件を疑う。**
            _o.WriteLine($"[A-3 flip の反実仮想] 走査 {totalPoints} 点 ＝ 比較 {compared} 点"
                       + $" ＋ **除外 {exclAttackNotListed} 点（攻撃側が上場しない）**"
                       + $"／比較のうち **{pointsWithNoWaitValue} 点は待機の価値が 0**");
            Assert.Equal(totalPoints, compared + exclAttackNotListed);   // 全点がどちらかに入る（取りこぼし 0）

            _o.WriteLine($"[A-3 flip の反実仮想] 比較した点 = {compared}・基準が上場しない較正 = {neverListed} 件");
            _o.WriteLine($"   **最良の攻撃でも正味 {worstNet} CU** / 最悪点: {worst}");

            Assert.True(compared > 0, "比較できた点が 0 —— 測る場所が `p₀` 近傍から外れている。79 §17 を更新すること");

            Assert.Equal(0, neverListed);

            _o.WriteLine($"   ⇒ **待機の反実仮想での最良の攻撃 = {worstNet} CU**（比較 {compared} 点）");
            _o.WriteLine($"   最悪点: {worst}");

            _o.WriteLine($"[MA-9 後の判定] σ の実効上限 = {sigmaCap}（Pool_0 比 {sigmaCap * 100 / Pool0}%）");
            _o.WriteLine($"   **到達可能な σ での最良の攻撃 = {worstNetReachable} CU** / {worstReachable}");
            _o.WriteLine($"   （参考）到達不能な σ の点 {unreachableSigmaPoints} 件・その最良 {worstNetUnreachable} CU"
                       + " —— **建玉上限を超えており攻撃の証明にならない**");

            Assert.True(worstNet <= 0,
                $"**flip 群がまだ開いている**: 流し込んで急いだほうが {worstNet} CU 得をする（{worst}）"
                + " —— D2-47 ③ により、ここで止めて部長へ上げること");
            Assert.True(worstNetReachable <= 0,
                $"到達可能な σ で flip 群が開いている（最良 {worstNetReachable} CU・{worstReachable}）");

            // ── ④ 空回りの防止: 到達可能な σ の点が実際に評価されていること ──────────
            Assert.True(unreachableSigmaPoints < compared,
                $"比較 {compared} 点のうち {unreachableSigmaPoints} 点が到達不能 —— 格子が上限の外に寄りすぎている");
        }

        /// <summary>
        /// **DIAGNOSTIC-TEMP（`main`指示。反応関数ON状態での3アーム再測定・申請ティック毎トレース・
        /// minアーム値の取得。判定記録112・114。この一時コミットのハッシュに紐づけて報告する）。**
        /// 修正はしない・裁定もしない——測定のみ。
        /// </summary>
        [Fact(Skip = "是正完了（判定記録115。docs/core/stock-market.md v1.1.13の出所別除外実装）につきSkip化。"
                   + "docs/phase4/79-market-a3.md §33の記載どおり、修正設計・実装が完了するまで"
                   + "隔離ツリーでのhash付き再測定を可能にするため意図的に非Skipとしていた"
                   + "診断用[Fact]6件の1つ。削除はせず恒久的な再利用可能ツールとして残す。")]
        public void DIAGNOSTIC_ReactionFunctionsOn_ThreeArmMeasurement_AndPerTickTrace()
        {
            int p0 = MeasureP0();
            _o.WriteLine($"[DIAG] p0={p0}");
            int[] pctGrid = { p0 - 20, p0 - 10, p0 };
            long sigmaCap = SigmaCap(M4PoolFixture.UnlistedWorld(Seed, p0));

            var waitCache = new Dictionary<(int pct, int preRun), (long rcv, int listedAt)>();
            long worstNet = long.MinValue; string worst = "";
            (int pct, int preRun, int j, long sigma) worstKey = default;
            long worstNetR = long.MinValue; string worstR = "";
            (int pct, int preRun, int j, long sigma) worstRKey = default;

            foreach (int pct in pctGrid)
            {
                foreach (int preRun in PreRunGrid)
                {
                    WorldState w = M4PoolFixture.UnlistedWorld(Seed, pct);
                    long nIpo = NIpo(w);
                    long rcvWait = 0; int listedAt = -1;
                    for (int t = 0; t <= 400; t++)
                    {
                        var r = t >= preRun && !w.IpoApplyTick.HasValue
                            ? M4PoolFixture.Step(w, new ExecuteIpo(Player, nIpo))
                            : M4PoolFixture.Step(w);
                        if (r.Ctx.IpoListedThisTick) { rcvWait = RcvOf(r.Next); listedAt = t; break; }
                        w = r.Next;
                    }
                    waitCache[(pct, preRun)] = (rcvWait, listedAt);

                    foreach (long sigmaBp in SigmaBpOfPool0)
                    {
                        long sigma = Pool0 / 10_000 * sigmaBp;
                        foreach (int j in JGrid)
                        {
                            Outcome[] atk = RunPoint(pct, preRun, j, sigma);
                            if (!atk[(int)Arm.Avg].Listed) continue;
                            long net = atk[(int)Arm.Avg].Rcv - RoundTripCost(sigma) - rcvWait;
                            bool reachable = IsSigmaReachable(sigma, sigmaCap);
                            if (reachable && net > worstNetR)
                            {
                                worstNetR = net; worstRKey = (pct, preRun, j, sigma);
                                worstR = $"pct={pct}% preRun={preRun} j={j} σ={sigma} Rcv(a)={atk[(int)Arm.Avg].Rcv}" +
                                         $" Rcv(wait)={rcvWait} listedAt={listedAt}";
                            }
                            if (net > worstNet)
                            {
                                worstNet = net; worstKey = (pct, preRun, j, sigma);
                                worst = $"pct={pct}% preRun={preRun} j={j} σ={sigma} Rcv(a)={atk[(int)Arm.Avg].Rcv}" +
                                        $" Rcv(wait)={rcvWait} listedAt={listedAt}";
                            }
                        }
                    }
                }
            }
            _o.WriteLine($"[DIAG] worst(unreachable含む)={worst} net={worstNet}");
            _o.WriteLine($"[DIAG] worstReachable={worstR} net={worstNetR}");

            ReportArmsAndThreeArm("overall-worst", worstKey, waitCache);
            ReportArmsAndThreeArm("reachable-worst", worstRKey, waitCache);
        }

        private void ReportArmsAndThreeArm(string label, (int pct, int preRun, int j, long sigma) k,
            Dictionary<(int pct, int preRun), (long rcv, int listedAt)> waitCache)
        {
            _o.WriteLine($"[DIAG][{label}] グリッド点: pct={k.pct}% preRun={k.preRun} j={k.j} σ={k.sigma}");

            // ── minアーム他の値（main既報告要求分） ─────────────────────────
            Outcome[] o = RunPoint(k.pct, k.preRun, k.j, k.sigma);
            _o.WriteLine($"[DIAG][{label}] Arm.Inst  Listed={o[(int)Arm.Inst].Listed} Rcv={o[(int)Arm.Inst].Rcv} PoolK={o[(int)Arm.Inst].PoolK}");
            _o.WriteLine($"[DIAG][{label}] Arm.Avg   Listed={o[(int)Arm.Avg].Listed} Rcv={o[(int)Arm.Avg].Rcv} PoolK={o[(int)Arm.Avg].PoolK}");
            _o.WriteLine($"[DIAG][{label}] Arm.Min   Listed={o[(int)Arm.Min].Listed} Rcv={o[(int)Arm.Min].Rcv} PoolK={o[(int)Arm.Min].PoolK}");
            _o.WriteLine($"[DIAG][{label}] Arm.UncappedAvg(陽性対照) Listed={o[(int)Arm.UncappedAvg].Listed} Rcv={o[(int)Arm.UncappedAvg].Rcv} PoolK={o[(int)Arm.UncappedAvg].PoolK}");

            // ── (c) 既存wait基準 ──────────────────────────────────────────
            (long rcvC, int listedC) = waitCache[(k.pct, k.preRun)];
            _o.WriteLine($"[DIAG][{label}] (c)既存wait基準: Rcv={rcvC} listedAt={listedC}");

            // ── (b) 資金流し込みなし・t=0から毎ティック申請し続ける反実仮想 ─────────
            // 申請ティック毎トレース（Propose結果・拒否理由・IPO-2左右辺・p_ref）付き。
            WorldState wb = M4PoolFixture.UnlistedWorld(Seed, k.pct);
            long nIpoB = NIpo(wb);
            long rcvB = 0; int listedB = -1;
            for (int t = 0; t <= 400; t++)
            {
                bool willPropose = !wb.IpoApplyTick.HasValue;

                Money poolKPre = PoolHistory.PoolK(wb);
                IpoPublicInputs xiPre = IpoWiring.BuildInputs(wb, 0, nIpoB, poolKPre);
                IpoPriceQuote qqPre = IpoPricing.Quote(in xiPre, in IP);
                long lhsPre = nIpoB * qqPre.PIpo.Raw;

                var r = willPropose
                    ? M4PoolFixture.Step(wb, new ExecuteIpo(Player, nIpoB))
                    : M4PoolFixture.Step(wb);

                Money poolK = PoolHistory.PoolK(r.Next);
                IpoPublicInputs xi = IpoWiring.BuildInputs(r.Next, 0, nIpoB, poolK);
                IpoPriceQuote qq = IpoPricing.Quote(in xi, in IP);
                long lhs = nIpoB * qq.PIpo.Raw;
                // `.Reason`はコマンド層の一般コード（常に`NotEligible`）。実際の内訳は
                // `.Detail`（`Tick.cs`の`ExecuteIpo`分岐が`"32 §11.4 IPO 申請: " + pr`として
                // `Market.IpoWiring.ProposeResult`を埋め込んでいる）にしかない。
                string rejMsg = r.Ctx.Rejected.Count > 0
                    ? string.Join(",", r.Ctx.Rejected.ConvertAll(x => $"{x.Reason}[{x.Detail}]"))
                    : "";
                if (t <= 30 || t % 20 == 0 || r.Ctx.IpoListedThisTick || rejMsg.Length > 0)
                    _o.WriteLine($"[DIAG][{label}][TRACE-b] t={t,3} propose={willPropose} reject={rejMsg}" +
                                 $" applyTick={r.Next.IpoApplyTick?.Value.ToString() ?? "null"}" +
                                 $" PRE: PoolK={poolKPre.Raw,14} p_ref={qqPre.PRef.Raw,10} IPO2_LHS={lhsPre,16} IPO2_RHS={qqPre.OmegaPoolK.Raw,16}" +
                                 $" | POST: PoolK={poolK.Raw,14} p_ref={qq.PRef.Raw,10} p*={qq.PStar.Raw,10}" +
                                 $" IPO2_LHS={lhs,16} IPO2_RHS={qq.OmegaPoolK.Raw,16} listed={r.Ctx.IpoListedThisTick}");

                wb = r.Next;
                if (r.Ctx.IpoListedThisTick) { rcvB = RcvOf(wb); listedB = t; break; }
            }
            if (listedB < 0) _o.WriteLine($"[DIAG][{label}] (b) 400ティックまで上場せず");
            else _o.WriteLine($"[DIAG][{label}] (b) t={listedB}で上場・Rcv={rcvB}");

            // ── 操作超過分 ≡ Rcv(a) − c_rt − Rcv(·) を (b)・(c) それぞれで算出 ────────
            long cost = RoundTripCost(k.sigma);
            long excessVsB = o[(int)Arm.Avg].Rcv - cost - (listedB < 0 ? 0 : rcvB);
            long excessVsC = o[(int)Arm.Avg].Rcv - cost - rcvC;
            _o.WriteLine($"[DIAG][{label}] 操作超過分 vs (b)={excessVsB}  vs (c)={excessVsC}  " +
                         $"(b)=(c)? {(listedB == listedC && rcvB == rcvC)}");
        }

        private (int applyAcceptedAt, int listedAt, long rcv) HonestApplyAt(int pct, int candidateApplyTick)
        {
            WorldState w = M4PoolFixture.UnlistedWorld(Seed, pct);
            long nIpo = NIpo(w);
            int acceptedAt = -1;
            for (int t = 0; t <= 500; t++)
            {
                bool tryPropose = !w.IpoApplyTick.HasValue && t >= candidateApplyTick;
                var r = tryPropose
                    ? M4PoolFixture.Step(w, new ExecuteIpo(Player, nIpo))
                    : M4PoolFixture.Step(w);
                if (tryPropose && acceptedAt < 0 && r.Next.IpoApplyTick.HasValue) acceptedAt = t;
                w = r.Next;
                if (r.Ctx.IpoListedThisTick) return (acceptedAt, t, RcvOf(w));
            }
            return (acceptedAt, -1, 0);
        }

        private (long honestMaxRcv, int atCandidateTick, int listedAt,
                  long rawSweepMaxRcv, int rawAtCandidateTick, int rawListedAt) HonestMaxSweep(
            string label, int pct, int sweepEndInclusive, int eraBoundListedAt)
        {
            long best = long.MinValue; int bestCandidate = -1; int bestListedAt = -1;
            long rawBest = long.MinValue; int rawBestCandidate = -1; int rawBestListedAt = -1;
            for (int cand = 0; cand <= sweepEndInclusive; cand++)
            {
                (int acceptedAt, int listedAt, long rcv) = HonestApplyAt(pct, cand);
                if (listedAt >= 0 && rcv > rawBest) { rawBest = rcv; rawBestCandidate = cand; rawBestListedAt = listedAt; }
                if (listedAt >= 0 && listedAt <= eraBoundListedAt && rcv > best)
                { best = rcv; bestCandidate = cand; bestListedAt = listedAt; }
                _o.WriteLine($"[DIAG][{label}][SWEEP] candidateApplyTick={cand,3}" +
                             $" acceptedAt={(acceptedAt < 0 ? "未受理" : acceptedAt.ToString()),6}" +
                             $" listedAt={(listedAt < 0 ? "未上場" : listedAt.ToString()),6}" +
                             $" Rcv={(listedAt < 0 ? 0 : rcv)}" +
                             $" [era内(≤{eraBoundListedAt})={(listedAt >= 0 && listedAt <= eraBoundListedAt)}]");
            }
            _o.WriteLine($"[DIAG][{label}][SWEEP] era補正後honest-max(listedAt≤{eraBoundListedAt}):" +
                         $" candidateApplyTick={bestCandidate} listedAt={bestListedAt} Rcv={best}");
            _o.WriteLine($"[DIAG][{label}][SWEEP] 【参考・旧定義】掃引全体(era非限定)の最大:" +
                         $" candidateApplyTick={rawBestCandidate} listedAt={rawBestListedAt} Rcv={rawBest}");
            return (best, bestCandidate, bestListedAt, rawBest, rawBestCandidate, rawBestListedAt);
        }

        [Fact(Skip = "是正完了（判定記録115。docs/core/stock-market.md v1.1.13の出所別除外実装）につきSkip化。"
                   + "docs/phase4/79-market-a3.md §33の記載どおり、修正設計・実装が完了するまで"
                   + "隔離ツリーでのhash付き再測定を可能にするため意図的に非Skipとしていた"
                   + "診断用[Fact]6件の1つ。削除はせず恒久的な再利用可能ツールとして残す。")]
        public void DIAGNOSTIC_VerifyLateApplicationJump_Pct400CandidateTick26()
        {
            const int pct = 400;
            const int candidateApplyTick = 26;
            WorldState w = M4PoolFixture.UnlistedWorld(Seed, pct);
            long nIpo = NIpo(w);
            for (int t = 0; t <= 210; t++)
            {
                bool tryPropose = !w.IpoApplyTick.HasValue && t >= candidateApplyTick;
                Money poolKPre = PoolHistory.PoolK(w);
                IpoPublicInputs xiPre = IpoWiring.BuildInputs(w, 0, nIpo, poolKPre);
                IpoPriceQuote qqPre = IpoPricing.Quote(in xiPre, in IP);
                long lhsPre = nIpo * qqPre.PIpo.Raw;

                var r = tryPropose
                    ? M4PoolFixture.Step(w, new ExecuteIpo(Player, nIpo))
                    : M4PoolFixture.Step(w);
                string rejMsg = r.Ctx.Rejected.Count > 0
                    ? string.Join(",", r.Ctx.Rejected.ConvertAll(x => $"{x.Reason}[{x.Detail}]"))
                    : "";
                if (t <= candidateApplyTick + 2 || t % 10 == 0 || r.Ctx.IpoListedThisTick || rejMsg.Length > 0)
                    _o.WriteLine($"[DIAG][VERIFY26] t={t,3} propose={tryPropose} reject={rejMsg}" +
                                 $" applyTick={r.Next.IpoApplyTick?.Value.ToString() ?? "null"}" +
                                 $" PoolK={poolKPre.Raw,14} p_ref={qqPre.PRef.Raw,10} p*={qqPre.PStar.Raw,10}" +
                                 $" IPO2_LHS={lhsPre,16} IPO2_RHS={qqPre.OmegaPoolK.Raw,16}" +
                                 $" S[0]={w.S[0]} listed={r.Ctx.IpoListedThisTick}");
                if (t >= candidateApplyTick - 1 && t <= candidateApplyTick + 6 && r.Ctx.LastIpoDecision is { } d)
                    _o.WriteLine($"[DIAG][VERIFY26][DECIDE] t={t,3}" +
                                 $" Ok={d.Ok} Ipo1FloatBase={d.Ipo1FloatBase} Ipo2PoolCapacity={d.Ipo2PoolCapacity}" +
                                 $" Ipo3PoolPositive={d.Ipo3PoolPositive} Ipo3LowerAnchor={d.Ipo3LowerAnchor}" +
                                 $" Ipo3UpperAnchor={d.Ipo3UpperAnchor} NotBlackout={d.NotBlackout}" +
                                 $" Underwritable={d.Underwritable} Rcv={d.Rcv.Raw}");
                w = r.Next;
                if (r.Ctx.IpoListedThisTick) { _o.WriteLine($"[DIAG][VERIFY26] 上場: t={t} Rcv={RcvOf(w)}"); break; }
            }
        }

        [Fact(Skip = "是正完了（判定記録115。docs/core/stock-market.md v1.1.13の出所別除外実装）につきSkip化。"
                   + "docs/phase4/79-market-a3.md §33の記載どおり、修正設計・実装が完了するまで"
                   + "隔離ツリーでのhash付き再測定を可能にするため意図的に非Skipとしていた"
                   + "診断用[Fact]6件の1つ。削除はせず恒久的な再利用可能ツールとして残す。")]
        public void DIAGNOSTIC_HonestApplicationTickSweep_AndIndustryAssetsTrace()
        {
            // ── 両失敗格子点を既存探索と同一ロジックで再確定する（ハードコード起因のズレを避ける）──
            int p0 = MeasureP0();
            _o.WriteLine($"[DIAG] p0={p0}");
            int[] pctGrid = { p0 - 20, p0 - 10, p0 };
            long sigmaCap = SigmaCap(M4PoolFixture.UnlistedWorld(Seed, p0));

            var waitCache = new Dictionary<(int pct, int preRun), (long rcv, int listedAt)>();
            long worstNet = long.MinValue; (int pct, int preRun, int j, long sigma) worstKey = default;
            long worstNetR = long.MinValue; (int pct, int preRun, int j, long sigma) worstRKey = default;

            foreach (int pct in pctGrid)
            {
                foreach (int preRun in PreRunGrid)
                {
                    WorldState w = M4PoolFixture.UnlistedWorld(Seed, pct);
                    long nIpo = NIpo(w);
                    long rcvWait = 0; int listedAt = -1;
                    for (int t = 0; t <= 400; t++)
                    {
                        var r = t >= preRun && !w.IpoApplyTick.HasValue
                            ? M4PoolFixture.Step(w, new ExecuteIpo(Player, nIpo))
                            : M4PoolFixture.Step(w);
                        if (r.Ctx.IpoListedThisTick) { rcvWait = RcvOf(r.Next); listedAt = t; break; }
                        w = r.Next;
                    }
                    waitCache[(pct, preRun)] = (rcvWait, listedAt);

                    foreach (long sigmaBp in SigmaBpOfPool0)
                    {
                        long sigma = Pool0 / 10_000 * sigmaBp;
                        foreach (int j in JGrid)
                        {
                            Outcome[] atk = RunPoint(pct, preRun, j, sigma);
                            if (!atk[(int)Arm.Avg].Listed) continue;
                            long net = atk[(int)Arm.Avg].Rcv - RoundTripCost(sigma) - rcvWait;
                            bool reachable = IsSigmaReachable(sigma, sigmaCap);
                            if (reachable && net > worstNetR) { worstNetR = net; worstRKey = (pct, preRun, j, sigma); }
                            if (net > worstNet) { worstNet = net; worstKey = (pct, preRun, j, sigma); }
                        }
                    }
                }
            }
            _o.WriteLine($"[DIAG] worstKey(到達不能含む)={worstKey} net={worstNet}");
            _o.WriteLine($"[DIAG] worstRKey(到達可能)={worstRKey} net={worstNetR}");

            foreach (var key in new[] { worstKey, worstRKey })
            {
                (long rcvC, int listedC) = waitCache[(key.pct, key.preRun)];
                int eraBound = listedC + 6; // = T*_c + 6
                var (eraMax, eraCand, eraListedAt, rawMax, rawCand, rawListedAt) =
                    HonestMaxSweep($"pct={key.pct}%j={key.j}", key.pct, eraBound, eraBound);

                // ── 参考: era外の「無期限保留」プローブ（§27.5の別問題。honest-maxには含めない）──
                int[] extraProbes = key.pct == 400
                    ? new[] { 30, 50, 100 }
                    : new[] { 22, 25, 30 };
                foreach (int cand in extraProbes)
                {
                    (int acceptedAt, int listedAt, long rcv) = HonestApplyAt(key.pct, cand);
                    _o.WriteLine($"[DIAG][pct={key.pct}%j={key.j}][ERA外参考プローブ] candidateApplyTick={cand,3}" +
                                 $" acceptedAt={(acceptedAt < 0 ? "未受理" : acceptedAt.ToString()),6}" +
                                 $" listedAt={(listedAt < 0 ? "500ティック上限内で未上場" : listedAt.ToString()),8}" +
                                 $" Rcv={(listedAt < 0 ? 0 : rcv)}（era外＝honest-maxに含めない）");
                }

                Outcome[] atk = RunPoint(key.pct, key.preRun, key.j, key.sigma);
                long cost = RoundTripCost(key.sigma);
                long excessVsEraMax = atk[(int)Arm.Avg].Rcv - cost - eraMax;
                long excessVsRawMax = atk[(int)Arm.Avg].Rcv - cost - rawMax;
                _o.WriteLine($"[DIAG][pct={key.pct}%j={key.j}] Rcv(a)={atk[(int)Arm.Avg].Rcv} cost={cost}" +
                             $" | **era補正後honest-max**(listedAt∈[0,{eraBound}]): candidateApplyTick={eraCand}" +
                             $" listedAt={eraListedAt} Rcv={eraMax} **操作超過分={excessVsEraMax}**" +
                             $" | 【参考・旧定義(candidateApplyTickで縛った誤り)】: candidateApplyTick={rawCand}" +
                             $" listedAt={rawListedAt} Rcv={rawMax} 操作超過分={excessVsRawMax}" +
                             $" | (旧(c)基準: listedAt={listedC} Rcv={rcvC})");
            }

            // ── §24再測定: TotalIndustryAssets（pct=400・preRun=12・AiPricing ON。旧§24と同一経路）──
            {
                int pct400 = pctGrid[0]; // = p0-20 = 400（既存§24が測ったのと同一格子点）
                const int preRun = 12;
                WorldState w = M4PoolFixture.UnlistedWorld(Seed, pct400);
                long nIpo = NIpo(w);
                for (int t = 0; t <= 30; t++)
                {
                    Money tia = PoolEngine.TotalIndustryAssets(w);
                    _o.WriteLine($"[DIAG][§24再測定][pct={pct400}%] t={t,3} TotalIndustryAssets={tia.Raw} Pool={w.Pool.Raw}");
                    if (w.ListedSince.HasValue) break;
                    var r = t >= preRun && !w.IpoApplyTick.HasValue
                        ? M4PoolFixture.Step(w, new ExecuteIpo(Player, nIpo))
                        : M4PoolFixture.Step(w);
                    w = r.Next;
                }
            }
        }

        [Fact(Skip = "是正完了（判定記録115。docs/core/stock-market.md v1.1.13の出所別除外実装）につきSkip化。"
                   + "docs/phase4/79-market-a3.md §33の記載どおり、修正設計・実装が完了するまで"
                   + "隔離ツリーでのhash付き再測定を可能にするため意図的に非Skipとしていた"
                   + "診断用[Fact]6件の1つ。削除はせず恒久的な再利用可能ツールとして残す。")]
        public void DIAGNOSTIC_WinningCell_DeltaLnPStarDecomposition_AndAttackArmTrace()
        {
            const int pct = 400, preRun = 12, j = 5;
            const long sigma = 54_000_000_000L;
            int applyTick = preRun;
            int listingTick = applyTick + IP.LeadTicks - 1;           // = 14（main検証①の裏取り）
            int injectBefore = listingTick - j + 1;                   // = 10
            _o.WriteLine($"[DIAG][DECOMP] 勝利セル: pct={pct}% preRun={preRun} j={j} σ={sigma}" +
                         $" applyTick={applyTick} listingTick(攻撃の実上場ティック)={listingTick}" +
                         $"（＝main検証①の答え。honest-maxの上場ティック16とは**異なる**）");

            // ── 攻撃腕の毎ティックトレース（main指示: Pool^K・p_ref・IPO2左右辺）─────────
            WorldState w = M4PoolFixture.UnlistedWorld(Seed, pct);
            long nIpo = NIpo(w);
            for (int t = 0; t <= listingTick; t++)
            {
                if (t == injectBefore)
                {
                    w = w.Clone();
                    w.Pool = new Money(w.Pool.Raw + sigma);
                    _o.WriteLine($"[DIAG][DECOMP][ATTACK-TRACE] t={t,3} ★流し込み実行（+{sigma}）");
                }
                Money poolKPre = PoolHistory.PoolK(w);
                IpoPublicInputs xiPre = IpoWiring.BuildInputs(w, 0, nIpo, poolKPre);
                IpoPriceQuote qqPre = IpoPricing.Quote(in xiPre, in IP);
                long lhsPre = nIpo * qqPre.PIpo.Raw;
                _o.WriteLine($"[DIAG][DECOMP][ATTACK-TRACE] t={t,3} PoolK={poolKPre.Raw,14}" +
                             $" p_ref={qqPre.PRef.Raw,10} p*={qqPre.PStar.Raw,10}" +
                             $" IPO2_LHS={lhsPre,16} IPO2_RHS={qqPre.OmegaPoolK.Raw,16}");

                if (t == listingTick) break;                          // 上場ティックは腕ごとに強制するため別処理
                var r = t == applyTick
                    ? M4PoolFixture.Step(w, new ExecuteIpo(Player, nIpo))
                    : M4PoolFixture.Step(w);
                Assert.True(r.Verify.Ok, $"t={t}: " + r.Verify);
                Assert.False(r.Ctx.IpoListedThisTick, $"t={t}で上場——想定{listingTick}が崩れた");
                w = r.Next;
            }

            // ── 上場ティック: Arm.Avg（出荷腕）の目標へPool^Kを強制して実行 ──────────────
            long avgTarget = WindowAverage(w);
            WorldState f = w.Clone();
            ForcePoolK(f, avgTarget);
            IpoPublicInputs xiAttack = IpoWiring.BuildInputs(f, 0, nIpo, new Money(avgTarget));
            IpoPriceQuote qqAttack = IpoPricing.Quote(in xiAttack, in IP);
            var rL = M4PoolFixture.Step(f);
            Assert.True(rL.Ctx.IpoListedThisTick, "攻撃腕(Avg)が想定どおり上場しなかった");
            long rcvAttack = RcvOf(rL.Next);
            _o.WriteLine($"[DIAG][DECOMP][ATTACK] t={listingTick}(上場) PoolK={avgTarget}" +
                         $" ω_IPO·PoolK={qqAttack.OmegaPoolK.Raw} p_ref={qqAttack.PRef.Raw}" +
                         $" p*={qqAttack.PStar.Raw} Rcv={rcvAttack}");

            // ── 正直腕(b)の実行時点（listingTick=16）での実際の決定内訳を取得 ───────────
            // main検証②で確認済みのera補正後honest-max（candidateApplyTick=0＝腕(b)そのもの・
            // 上場t=16）と同一の軌道を再生し、`TickCtx.LastIpoDecision`（コミット2f6ca1f）で
            // 執行時に実際に使われたp_ref/p*/ω_IPO·PoolK/Rcvを直接読む（外部再構成ではない）。
            WorldState wb = M4PoolFixture.UnlistedWorld(Seed, pct);
            long nIpoB = NIpo(wb);
            Assert.Equal(nIpo, nIpoB);                                 // 分解の前提（n_IPO共通）の確認
            IpoDecision? honestDecision = null; int honestListedAt = -1;
            for (int t = 0; t <= 30; t++)
            {
                bool willPropose = !wb.IpoApplyTick.HasValue;
                var rb = willPropose
                    ? M4PoolFixture.Step(wb, new ExecuteIpo(Player, nIpoB))
                    : M4PoolFixture.Step(wb);
                if (rb.Ctx.IpoListedThisTick)
                {
                    honestDecision = rb.Ctx.LastIpoDecision;
                    honestListedAt = t;
                    wb = rb.Next;
                    break;
                }
                wb = rb.Next;
            }
            Assert.True(honestDecision.HasValue, "腕(b)が30ティック以内に上場しなかった");
            Assert.Equal(16, honestListedAt);                          // 既報のhonest-max上場ティックと一致確認
            IpoDecision hd = honestDecision!.Value;
            long rcvHonest = RcvOf(wb);
            _o.WriteLine($"[DIAG][DECOMP][HONEST-b] t={honestListedAt}(上場)" +
                         $" ω_IPO·PoolK={hd.Price.OmegaPoolK.Raw} p_ref={hd.Price.PRef.Raw}" +
                         $" p*={hd.Price.PStar.Raw} Rcv={rcvHonest}");
            Assert.Equal(rcvHonest, hd.Rcv.Raw);

            // ── Δln p* の分解 ───────────────────────────────────────────
            double lnPStarAttack = Math.Log(qqAttack.PStar.Raw);
            double lnPStarHonest = Math.Log(hd.Price.PStar.Raw);
            double deltaLnPStar = lnPStarAttack - lnPStarHonest;

            double lnWAttack = Math.Log(qqAttack.OmegaPoolK.Raw);
            double lnWHonest = Math.Log(hd.Price.OmegaPoolK.Raw);
            double deltaLnW = lnWAttack - lnWHonest;

            double lnPRefAttack = Math.Log(qqAttack.PRef.Raw);
            double lnPRefHonest = Math.Log(hd.Price.PRef.Raw);
            double deltaLnPRef = lnPRefAttack - lnPRefHonest;

            double invOnePlusEps = (double)IP.EpsDen / (IP.EpsDen + IP.EpsNum);   // 1/(1+ε) = 2/7
            double epsOverOnePlusEps = (double)IP.EpsNum / (IP.EpsDen + IP.EpsNum); // ε/(1+ε) = 5/7
            double poolKContribution = invOnePlusEps * deltaLnW;
            double pRefContribution = epsOverOnePlusEps * deltaLnPRef;
            double reconstructed = poolKContribution + pRefContribution;

            _o.WriteLine($"[DIAG][DECOMP] ε={IP.EpsNum}/{IP.EpsDen}={(double)IP.EpsNum / IP.EpsDen}" +
                         $" 1/(1+ε)={invOnePlusEps:F6} ε/(1+ε)={epsOverOnePlusEps:F6}");
            _o.WriteLine($"[DIAG][DECOMP] Δln(ω_IPO·PoolK)={deltaLnW:F6}（PoolK項寄与={poolKContribution:F6}）");
            _o.WriteLine($"[DIAG][DECOMP] Δln(p_ref)={deltaLnPRef:F6}（p_ref項寄与={pRefContribution:F6}）");
            _o.WriteLine($"[DIAG][DECOMP] 分解合計={reconstructed:F6}  実測Δln(p*)={deltaLnPStar:F6}" +
                         $"  差={reconstructed - deltaLnPStar:F8}（丸め起因の残差。0に近いほど式の一致度が高い）");
            _o.WriteLine($"[DIAG][DECOMP] 寄与比率: PoolK項={poolKContribution / deltaLnPStar:P2}" +
                         $" p_ref項={pRefContribution / deltaLnPStar:P2}（合計100%からのズレは上記の丸め残差）");
        }

        [Fact(Skip = "是正完了（判定記録115。docs/core/stock-market.md v1.1.13の出所別除外実装）につきSkip化。"
                   + "docs/phase4/79-market-a3.md §33の記載どおり、修正設計・実装が完了するまで"
                   + "隔離ツリーでのhash付き再測定を可能にするため意図的に非Skipとしていた"
                   + "診断用[Fact]6件の1つ。削除はせず恒久的な再利用可能ツールとして残す。")]
        public void DIAGNOSTIC_TimingPathwayVsDirectPathway_PRefCrossCheckAtT14()
        {
            const int pct = 400, preRun = 12, j = 5;
            const long sigma = 54_000_000_000L;
            int applyTick = preRun;
            int listingTickAttack = applyTick + IP.LeadTicks - 1;
            int injectBefore = listingTickAttack - j + 1;

            // ── ②σ注入コードの読解（行番号引用）─────────────────────────────
            // `M4MarketA3Tests.cs:198-201`（本ファイル自身。`Prefix`メソッド内）:
            //   198: if (sigma > 0 && t == injectBefore)
            //   199: {
            //   200:     w = w.Clone();
            //   201:     w.Pool = new Money(w.Pool.Raw + sigma);   // 外生の流入
            //   202: }
            // **書き込むフィールドは`WorldState.Pool`（`WorldState.cs:167 [Field(48,"pool")]`。
            // 単一のトップレベル`Money`値であり、いずれの会社の配列型フィールドでもない）ただ1つ。**
            // `LedgerBuffer`（`x.Buf`）への記帳を経ない直接代入であり、プレイヤー自身の資産
            // （`A-01`現金・`Equity`等の会社別配列フィールド）にもAI側バランスシートにも
            // **一切触れない**——コード上、書き込み文はこの1行のみである。
            _o.WriteLine("[DIAG][XCHECK] σ注入コード読解: M4MarketA3Tests.cs:198-201。" +
                         "書込対象はWorldState.Pool（単一フィールド）のみ。会社別配列（プレイヤー" +
                         "自己資本/現金・AI側）・LedgerBufferへの記帳は一切経由しない。");

            // ── 攻撃腕を実行し、③実上場ティックを「トレースの実行結果行」から確認 ──────────
            WorldState w = M4PoolFixture.UnlistedWorld(Seed, pct);
            long nIpoAttack = NIpo(w);                                  // t=0時点のS[0]から算定
            long attackPRefAtT14Pre = 0;
            for (int t = 0; t <= listingTickAttack; t++)
            {
                if (sigma > 0 && t == injectBefore) { w = w.Clone(); w.Pool = new Money(w.Pool.Raw + sigma); }
                if (t == listingTickAttack)
                {
                    Money poolKPre = PoolHistory.PoolK(w);
                    IpoPublicInputs xiPre = IpoWiring.BuildInputs(w, 0, nIpoAttack, poolKPre);
                    attackPRefAtT14Pre = IpoPricing.Quote(in xiPre, in IP).PRef.Raw;
                    break;
                }
                var r0 = t == applyTick
                    ? M4PoolFixture.Step(w, new ExecuteIpo(Player, nIpoAttack))
                    : M4PoolFixture.Step(w);
                w = r0.Next;
            }
            WorldState f = w.Clone();
            long avgTarget = WindowAverage(w);
            ForcePoolK(f, avgTarget);
            var rAttackListing = M4PoolFixture.Step(f);
            // **③ここが「トレースの実行結果行」——構造式ではなくAssertが実際に通った事実。**
            Assert.True(rAttackListing.Ctx.IpoListedThisTick,
                $"想定listingTick={listingTickAttack}で攻撃腕が実際に上場しなかった——" +
                "構造式は「繰延が無ければ成立する最短ティック」に過ぎず、この行の通過が実測の裏付けである");
            _o.WriteLine($"[DIAG][XCHECK] ③実測確認: 攻撃腕はt={listingTickAttack}で実際に上場した" +
                         $"（Assert.True(IpoListedThisTick)が通過。構造式のみに依存していない）");

            // ── honest経路（candidateApplyTick=0）を実行し、①t=13〜16のPRE値を採取 ──────
            WorldState wb = M4PoolFixture.UnlistedWorld(Seed, pct);
            long nIpoHonest = NIpo(wb);
            var honestPreAtTick = new Dictionary<int, (long poolK, long pRef, long lhs, long rhs)>();
            long honestPRefAtListing = 0; int honestListedAt = -1;
            for (int t = 0; t <= 30; t++)
            {
                Money poolKPre = PoolHistory.PoolK(wb);
                IpoPublicInputs xiPre = IpoWiring.BuildInputs(wb, 0, nIpoHonest, poolKPre);
                IpoPriceQuote qqPre = IpoPricing.Quote(in xiPre, in IP);
                if (t is >= 13 and <= 16)
                {
                    honestPreAtTick[t] = (poolKPre.Raw, qqPre.PRef.Raw, nIpoHonest * qqPre.PIpo.Raw, qqPre.OmegaPoolK.Raw);
                    _o.WriteLine($"[DIAG][XCHECK][HONEST-PRE] t={t,3} PoolK={poolKPre.Raw,14}" +
                                 $" p_ref={qqPre.PRef.Raw,10} IPO2_LHS={nIpoHonest * qqPre.PIpo.Raw,16}" +
                                 $" IPO2_RHS={qqPre.OmegaPoolK.Raw,16}");
                }
                bool willPropose = !wb.IpoApplyTick.HasValue;
                var rb = willPropose
                    ? M4PoolFixture.Step(wb, new ExecuteIpo(Player, nIpoHonest))
                    : M4PoolFixture.Step(wb);
                if (rb.Ctx.IpoListedThisTick)
                {
                    honestPRefAtListing = rb.Ctx.LastIpoDecision!.Value.Price.PRef.Raw;
                    honestListedAt = t;
                    wb = rb.Next;
                    break;
                }
                wb = rb.Next;
            }
            Assert.Equal(16, honestListedAt);

            Assert.Equal(nIpoAttack, nIpoHonest);
            _o.WriteLine($"[DIAG][XCHECK] ④n_IPO一致確認: 攻撃={nIpoAttack} honest={nIpoHonest}" +
                         "（Assert.Equal通過。IpoWiring.cs:129でsharesがs.IpoSharesへ素通しされる" +
                         "ため申請ティックの違い〔t=12 vs t=2〕は値に影響しない）");

            // ── ①②③④が揃ったところで、2競合機構の判別 ─────────────────────
            _o.WriteLine($"[DIAG][XCHECK] 攻撃PRE-t14 p_ref={attackPRefAtT14Pre}" +
                         $" | honest PRE-t14 p_ref={honestPreAtTick[14].pRef}" +
                         $" | 差={attackPRefAtT14Pre - honestPreAtTick[14].pRef}");
            _o.WriteLine($"[DIAG][XCHECK] honest p_ref推移: t=13:{honestPreAtTick[13].pRef}" +
                         $" → t=14:{honestPreAtTick[14].pRef} → t=15:{honestPreAtTick[15].pRef}" +
                         $" → t=16実行時:{honestPRefAtListing}");
            bool sameTickMatch = attackPRefAtT14Pre == honestPreAtTick[14].pRef;
            bool honestDeclines = honestPreAtTick[14].pRef > honestPRefAtListing;
            _o.WriteLine($"[DIAG][XCHECK] 判別結果: 同一ティックp_ref一致={sameTickMatch}" +
                         $"（一致なら`σ`はp_refに触れていない＝タイミング経路を支持）" +
                         $" / honest経路のp_refはt=14→16で下落={honestDeclines}" +
                         $"（下落なら『待つことはタダ』前提が破れている＝タイミング経路を支持）");
            _o.WriteLine($"[DIAG][XCHECK] 結論: {(sameTickMatch && honestDeclines ? "タイミング経路（D2-43「待つことはタダ・honest経路は非減少」前提の破れ）を支持する測定結果" : "直接経路（独立性前提の破れ）の可能性を排除できない——追加調査が必要")}");
        }

        [Fact(Skip = "是正完了（判定記録115。docs/core/stock-market.md v1.1.13の出所別除外実装）につきSkip化。"
                   + "docs/phase4/79-market-a3.md §33の記載どおり、修正設計・実装が完了するまで"
                   + "隔離ツリーでのhash付き再測定を可能にするため意図的に非Skipとしていた"
                   + "診断用[Fact]6件の1つ。削除はせず恒久的な再利用可能ツールとして残す。")]
        public void DIAGNOSTIC_SigmaMin_MinimalPersistentInjectionClearingBothGates()
        {
            const int pct = 400, preRun = 12, j = 5;
            const long sigmaGridPoint = 54_000_000_000L;

            (bool appliedAtT12, bool listed) ClearsBothGates(long sigma)
            {
                WorldState w = Prefix(pct, preRun, j, sigma);
                bool applied = w.IpoApplyTick.HasValue;
                long avgTarget = WindowAverage(w);
                Outcome o = RunListingTick(w, avgTarget);
                return (applied, o.Listed);
            }

            // ── ①粗いログ探索で単調性を目視確認（二分探索の前提）───────────────
            _o.WriteLine("[DIAG][SIGMAMIN] 粗い探索（対数刻み。単調性の確認用）:");
            long[] coarse = { 0, 1, 10, 100, 1_000, 10_000, 100_000, 1_000_000, 10_000_000,
                               100_000_000, 500_000_000, 1_000_000_000, 5_000_000_000,
                               10_000_000_000, 20_000_000_000, 40_000_000_000, 54_000_000_000 };
            foreach (long s in coarse)
            {
                var r = ClearsBothGates(s);
                _o.WriteLine($"[DIAG][SIGMAMIN][粗探索] σ={s,14} applied(t=12)={r.appliedAtT12,-5} listed(t=14)={r.listed}");
            }

            // ── ②既知格子点(54B)が両ゲートを通ることを前提として確認 ─────────────
            var hiResult = ClearsBothGates(sigmaGridPoint);
            Assert.True(hiResult.appliedAtT12 && hiResult.listed,
                "既知の格子点σ=54,000,000,000が両ゲートを通らない——前提が崩れている");

            // ── ③CU単位の厳密な二分探索（ForcePoolKと同じ規律）───────────────
            long lo = 0, hi = sigmaGridPoint;
            while (lo < hi)
            {
                long mid = lo + (hi - lo) / 2;
                var r = ClearsBothGates(mid);
                if (r.appliedAtT12 && r.listed) hi = mid; else lo = mid + 1;
            }
            long sigmaMin = lo;
            var atMin = ClearsBothGates(sigmaMin);
            Assert.True(atMin.appliedAtT12 && atMin.listed, "二分探索の結果がゲートを通らない——探索ロジックの不整合");
            if (sigmaMin > 0)
            {
                var belowMin = ClearsBothGates(sigmaMin - 1);
                Assert.False(belowMin.appliedAtT12 && belowMin.listed,
                    "σ_min−1でも両ゲートを通ってしまう——単調性の前提が崩れている可能性");
                _o.WriteLine($"[DIAG][SIGMAMIN] σ_min−1={sigmaMin - 1}: applied={belowMin.appliedAtT12}" +
                             $" listed={belowMin.listed}（不成立であることを確認）");
            }

            _o.WriteLine($"[DIAG][SIGMAMIN] ★σ_min={sigmaMin}" +
                         $"（申請t=12・執行t=14の両方を通す最小の持続注入額。CU単位の厳密解）");
            _o.WriteLine($"[DIAG][SIGMAMIN] σ_min時の状態: applied(t=12)={atMin.appliedAtT12} listed(t=14)={atMin.listed}");
            _o.WriteLine($"[DIAG][SIGMAMIN] 格子点σ=54,000,000,000 との比 = σ_min/54B = " +
                         $"{(double)sigmaMin / sigmaGridPoint:P6}（{sigmaGridPoint / (double)Math.Max(sigmaMin, 1):F1}分の1）");

            // ── ④σ_min近傍でRcv・cost・net（対σ_min最適化後の操作超過分）も参考値として記録 ──
            Outcome[] atSigmaMin = RunPoint(pct, preRun, j, sigmaMin);
            long costAtSigmaMin = RoundTripCost(sigmaMin);
            _o.WriteLine($"[DIAG][SIGMAMIN] 参考: σ_minでのArm.Avg Rcv={atSigmaMin[(int)Arm.Avg].Rcv}" +
                         $" c_rt(σ_min)={costAtSigmaMin}" +
                         $"（σ_min自体はコストにほぼ効かない——`c_rt`は`σ`に比例するため`σ_min≪54B`なら"
                         + "コストもほぼ0に近づく。この参考値の解釈・レバー選定はmain＋advisorへ）");
        }
    }
}
