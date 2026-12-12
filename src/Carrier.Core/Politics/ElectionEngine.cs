using System;
using Carrier.Core.Model;
using Carrier.Core.Rng;

namespace Carrier.Core.Politics
{
    /// <summary>
    /// **33 §3.2 選挙周期・§3.4 投票モデル**（PL-1・PL-1a・PL-2・PL-5・PL-6）と **40-03 §6.1**。
    ///
    /// ### 裏技耐性の要（本エンジンの設計意図）
    /// - **PL-2 日程は固定・公開**。途中解散・臨時選挙を実装しない。
    ///   日程が確率的だとブラックアウトの和集合が事前計算できず FR-847／FR-848 を保証できないため。
    /// - **PL-5 得票率 v_r は決定的に算出され、選挙前に公開される。**
    ///   **不確実なのは抽選のみ**であり、抽選は `u_elec = PRNG(seed, Election, t_election, 0, 0)` の
    ///   **シード束縛**であるから、**再ロードで振り直せない**（PL-12）。
    ///   得票率を隠すと偵察ロードで「測る」誘因が生まれる。公開すればその探索は
    ///   「最初から表示されている値を手間をかけて再取得するだけの無意味な行為」になる。
    /// - **抽選は丸めていない重み `e_r` の上で行う**（`Pick` を参照）。
    ///   公開した v_r と抽選の境界が食い違わないことを構成的に保証する。
    /// </summary>
    public static class ElectionEngine
    {
        /// <summary>レジームの数（LIB・SOC・IND）。</summary>
        public const int RegimeCount = 3;

        /// <summary>
        /// **PL-1／PL-1a**: `IsElectionTick(t) = (t == 19) or (t > 19 and phase(t) ∈ {9, 19})`。
        /// **cycle 0 の phase 9（t = 9）は開かない** —— 創業期には政治レイヤーが UI に存在しないため
        /// （FR-112 の段階開放）。**初期レジーム IND は 19 ティック継続する。**
        ///
        /// **スキップされた t = 9 は鍵を消費しない**（鍵は絶対ティックであり、呼ばなければ穴が空くだけ）。
        /// </summary>
        public static bool IsElectionTick(TickIndex t, PoliticsParams p)
        {
            int v = t.Value;
            if (v == p.FirstElectionTick) return true;
            if (v <= p.FirstElectionTick) return false;
            int phase = ((v % p.CycleTicks) + p.CycleTicks) % p.CycleTicks;
            return phase == 9 || phase == 19;
        }

        /// <summary>
        /// **支持スコア s_r ＝ base_r ＋ Σ_i w_{r,i} × O_i ＋ β_inc × [r ＝ 現政権] − β_fat × min(n_r, 3)**。
        /// `consecutiveTerms` は当該レジームの連続在任期数（在任していないレジームは 0）。
        /// </summary>
        public static Fx Score(Regime r, ReadOnlySpan<Fx> opinion, Regime incumbent,
                               int consecutiveTerms, PoliticsParams p)
        {
            if (opinion.Length != Dim.Opinion)
                throw new ArgumentException("Score: opinion の長さは 4");
            int ri = (int)r;
            Fx s = p.BaseScore[ri];
            for (int i = 0; i < Dim.Opinion; i++)
                s += Fx.Mul(p.IssueWeight[ri * Dim.Opinion + i], opinion[i], Rounding.Nearest);
            if (r == incumbent) s += p.BetaInc;
            int n = consecutiveTerms < 0 ? 0 : consecutiveTerms;
            if (n > p.BetaFatCap) n = p.BetaFatCap;
            if (n > 0) s -= Fx.Mul(p.BetaFat, Fx.FromInt(n), Rounding.Nearest);
            return s;
        }

        /// <summary>
        /// **得票率 v_r ＝ exp(s_r / τ) / Σ_r' exp(s_r' / τ)**（softmax）。
        /// 最大スコアを引いてから指数化する（オーバーフローと精度の劣化を避ける標準形。
        /// softmax は定数シフトに不変であるため結果は変わらない）。
        ///
        /// `outWeights` には正規化前の `e_r` を返す —— **抽選（`Pick`）はこちらを使う。**
        /// </summary>
        public static void VoteShares(ReadOnlySpan<Fx> opinion, Regime incumbent,
                                      ReadOnlySpan<int> consecutiveTerms, PoliticsParams p,
                                      Span<Fx> outShares, Span<Fx> outWeights)
        {
            if (outShares.Length != RegimeCount || outWeights.Length != RegimeCount)
                throw new ArgumentException("VoteShares: out の長さは 3");
            if (consecutiveTerms.Length != RegimeCount)
                throw new ArgumentException("VoteShares: consecutiveTerms の長さは 3");
            if (p.Tau.Raw <= 0) throw new ArgumentException("VoteShares: τ > 0");

            Span<Fx> score = stackalloc Fx[RegimeCount];
            Fx max = Fx.MinValue;
            for (int r = 0; r < RegimeCount; r++)
            {
                score[r] = Score((Regime)r, opinion, incumbent, consecutiveTerms[r], p);
                if (score[r] > max) max = score[r];
            }

            Int128 sum = Int128.Zero;
            for (int r = 0; r < RegimeCount; r++)
            {
                // (max − s_r) ≥ 0 ⇒ ExpNeg の定義域に収まる
                Fx d = Fx.Div(max - score[r], p.Tau, Rounding.Nearest);
                outWeights[r] = PoliticsNumerics.ExpNeg(d);
                sum += outWeights[r].Raw;
            }
            if (sum <= Int128.Zero)
            {
                // 到達不能（max のレジームは e = 1 を返す）。決定的な既定値を置く。
                for (int r = 0; r < RegimeCount; r++)
                    outShares[r] = PoliticsNumerics.Ratio(1, RegimeCount);
                return;
            }
            for (int r = 0; r < RegimeCount; r++)
                outShares[r] = new Fx(DivRound.NarrowToInt64(
                    DivRound.Div((Int128)outWeights[r].Raw * Fx.OneRaw, sum, Rounding.Nearest),
                    "ElectionEngine.VoteShares"));
        }

        /// <summary>
        /// 今の世論で投票したときの得票率と抽選の重み。選挙の tick の公開（PollPublished）と、選挙の前に画面へ出す見込み（PL-5「選挙前に UI で正確に表示される」）が
        /// 同じ式・同じ入力（連続在任期数は DEFER(D-54) で 0）を通るための入口。世論は確定までに動くので、選挙の前の値は見込み
        /// </summary>
        public static void Poll(WorldState s, PoliticsParams p, Span<Fx> outShares, Span<Fx> outWeights)
        {
            Span<int> consecutive = stackalloc int[RegimeCount];
            VoteShares(s.Opinion, s.Regime, consecutive, p, outShares, outWeights);
        }

        /// <summary>now の次のティックから window 個先までに選挙の確定のティックがあれば、その最初のティック（無ければ -1）。政権待ちの印（PL-13）が読む</summary>
        public static int NextElectionTick(TickIndex now, PoliticsParams p, int window)
        {
            for (int d = 1; d <= window; d++)
                if (IsElectionTick(new TickIndex(now.Value + d), p)) return now.Value + d;
            return -1;
        }

        /// <summary>
        /// **PL-5**: 得票率を累積確率とみなし `u_elec` で抽選する。
        /// **除算を行わず、正規化前の重み `weights` の上で比較する** ——
        /// `u &lt; Σ_{k≤r} v_k ⇔ u.Raw × Σw &lt; (Σ_{k≤r} w_k) × 2^32`。
        /// ∴ 公開した v と抽選結果が境界で食い違うことが構成的に起こらない。
        /// </summary>
        public static Regime Pick(ReadOnlySpan<Fx> weights, Fx u)
        {
            Int128 total = Int128.Zero;
            for (int r = 0; r < weights.Length; r++) total += weights[r].Raw;
            if (total <= Int128.Zero) return (Regime)(weights.Length - 1);

            Int128 target = (Int128)u.Raw * total;
            Int128 cum = Int128.Zero;
            for (int r = 0; r < weights.Length; r++)
            {
                cum += weights[r].Raw;
                if (target < cum * Fx.OneRaw) return (Regime)r;
            }
            return (Regime)(weights.Length - 1);
        }

        /// <summary>
        /// **u_elec の唯一の導出点**（contracts/rng-keys §1.3 #1）。
        /// `streamId = Election`・`key0 = 絶対ティック t_election`・`key1 = key2 = 0`・
        /// `purposeId = 0`・`drawIndex = 0`（40-03 §0.4「drawIndex は本書の全抽選点で 0 固定」）。
        ///
        /// **`u_elec` は `[NonDisclosure]` である**（33 §3.7c）。**状態に保持せず、事象にも載せない。**
        /// </summary>
        public static Fx DrawU(WorldState s, TickIndex electionTick)
            => Rng.Rng.ToUnitFx(Rng.Rng.Draw((ulong)s.MasterSeed, StreamId.Election,
                                             electionTick.Value, 0, 0, 0, 0));
    }
}
