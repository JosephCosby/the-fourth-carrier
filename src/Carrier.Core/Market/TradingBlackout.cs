using System;
using Carrier.Core.Model;

namespace Carrier.Core.Market
{
    public enum BlackoutReason
    {
        /// <summary>① 規制当局の裁定（phase 0 と 4 に固定）。</summary>
        RegulatoryRuling = 1,
        AntitrustReview = 2,
        /// <summary>③ 周波数オークションの結果（phase 19 固定・臨時は phase 6）。</summary>
        AuctionResult = 3,
        /// <summary>④ 選挙結果（phase 9 と 19 に固定）。</summary>
        ElectionResult = 4,
        /// <summary>⑤ 技術世代交代の告知（制約 C-GEN により phase ∉ [10,18]）。</summary>
        GenerationAnnouncement = 5,
    }

    public enum CapitalOperation
    {
        /// <summary>増資（公募・第三者割当）。C-09。</summary>
        IssueEquity = 1,
        /// <summary>IPO。C-25。</summary>
        Ipo = 2,
        /// <summary>自社株買い。C-10。</summary>
        Buyback = 3,
        /// <summary>M&amp;A の着手（審査申請）。C-17。</summary>
        MergerInitiation = 4,
        /// <summary>発行承認枠の拡大決議。C-13。</summary>
        AuthorizedCapitalResolution = 5,
        /// <summary>上場 AI 競合株の市場売買。C-11。**資本政策取引ではない**（32 §8.4）。</summary>
        MarketTradeAiShares = 6,
        /// <summary>§9.6 の段階的売出し。**資本政策取引であり (A) の対象**（§7.4）だが、(D-2) の禁止列挙には無い。</summary>
        SecondaryDisposal = 7,
    }

    public static class TradingBlackout
    {
        /// <summary>周期長（＝ `#74 blackout_set` の長さ ＝ オークション周期 20）。</summary>
        public const int Period = Dim.BlackoutLen;

        /// <summary>32 §8.4 の事由表の行数（＝ 5 クラス）。V-C10 の期待値。</summary>
        public const int ReasonCount = 5;

        /// <summary>絶対ティック → 位相（0..19）。負のティックでも非負に正規化する。</summary>
        public static int PhaseOf(TickIndex t) => ((t.Value % Period) + Period) % Period;

        /// <summary>
        /// ティック `t` がブラックアウト中か。**`#74 blackout_set` を位相で引く。**
        /// **`s.Tick` からの相対位置で引いてはならない**（本クラスの冒頭を見よ）。
        /// </summary>
        public static bool IsBlackout(WorldState s, TickIndex t)
        {
            if (s is null) throw new ArgumentNullException(nameof(s));
            return s.BlackoutSet[PhaseOf(t)];
        }

        /// <summary>
        /// 当該操作が (D-2) の禁止対象か（32 §8.4 の閉じた列挙）。
        /// **市場売買（C-11）と段階的売出しは対象外である。**
        ///
        /// > **40-02 §2.3 判定 1 および §3.5 検査点 V-C11 は `C-11` を禁止対象に含めているが、
        /// > これは 32 §8.4・contracts/blackout-window §1.4 と食い違う。**
        /// > 32 §8.4 は「禁止されない操作」に「上場 AI 競合株の**市場売買**」を明記し、
        /// > 理由（(A) と (B) が担っており重複防御になる／C-CAL が厳しくなる）まで述べている。
        /// > **上位（32）を正とする。**→ 判定記録 67 §4 の欠陥 DF-1。
        /// </summary>
        public static bool IsProhibitedDuringBlackout(CapitalOperation op) => op switch
        {
            CapitalOperation.IssueEquity => true,
            CapitalOperation.Ipo => true,
            CapitalOperation.Buyback => true,
            CapitalOperation.MergerInitiation => true,
            CapitalOperation.AuthorizedCapitalResolution => true,
            CapitalOperation.MarketTradeAiShares => false,   // 32 §8.4「禁止されない操作」
            CapitalOperation.SecondaryDisposal => false,
            _ => throw new ArgumentOutOfRangeException(nameof(op), op, "未知の CapitalOperation"),
        };

        /// <summary>
        /// 事象確定ティック `t_e` の寄与を位相集合へ OR 合成する（32 §8.4）。
        /// `BO(e) = [t_e − (L_bo−1)/2 , t_e + (L_bo−1)/2]`。**代入ではなく OR**（二重適用しない）。
        /// </summary>
        public static void Contribute(bool[] set, TickIndex eventTick, int lBo)
        {
            if (set is null) throw new ArgumentNullException(nameof(set));
            if (set.Length != Period)
                throw new ArgumentException($"blackout_set の長さは {Period}", nameof(set));
            if (lBo < 1 || (lBo % 2) == 0)
                throw new ArgumentOutOfRangeException(nameof(lBo), lBo, "L_bo は 1 以上の奇数（32 §8.4）");
            int h = (lBo - 1) / 2;
            for (int d = -h; d <= h; d++)
            {
                int idx = (((eventTick.Value + d) % Period) + Period) % Period;
                set[idx] = true;
            }
        }

        /// <summary>
        /// 事象ティック列から和集合 `U` を構成する純関数（32 §8.5.2 の `UNION_FREE` の第 1・2 段）。
        /// **器は呼び出し側が持ち、本関数は寄与だけを合成する**（Tick の T14 と同じ規律）。
        /// </summary>
        public static bool[] BuildUnion(ReadOnlySpan<TickIndex> eventTicks, int lBo)
        {
            var set = new bool[Period];
            for (int i = 0; i < eventTicks.Length; i++) Contribute(set, eventTicks[i], lBo);
            return set;
        }

        /// <summary>
        /// 準備ウィンドウ `[lo, hi]`（既定 [11, 18]）内の**最長連続フリー区間長**（32 §8.5.2 の第 3・4 段）。
        /// **周期の巻き戻りを跨がない** —— 準備ウィンドウは周期内の連続区間として定義されているため。
        /// </summary>
        public static int LongestFreeRun(bool[] union, int lo = 11, int hi = 18)
        {
            if (union is null) throw new ArgumentNullException(nameof(union));
            if (union.Length != Period) throw new ArgumentException("長さ不一致", nameof(union));
            if (lo < 0 || hi >= Period || lo > hi) throw new ArgumentOutOfRangeException(nameof(lo));
            int best = 0, run = 0;
            for (int p = lo; p <= hi; p++)
            {
                if (union[p]) { run = 0; continue; }
                run++;
                if (run > best) best = run;
            }
            return best;
        }

        /// <summary>
        /// 32 §8.5.6 の静的検査 ⑤: `W ≤ L_bo ≤ K`・`L_bo` は奇数・`W ≥ 2`。
        /// 破れは Blocker（資本政策が恒常的に不能になる）。
        /// </summary>
        public static bool StaticConstraintsHold(in TradingParams p, out string detail)
        {
            if (p.LBo % 2 == 0) { detail = $"L_bo = {p.LBo} が偶数（32 §8.4: 奇数）"; return false; }
            if (!(p.W <= p.LBo)) { detail = $"W = {p.W} > L_bo = {p.LBo}（FR-845）"; return false; }
            if (!(p.LBo <= p.K)) { detail = $"L_bo = {p.LBo} > K = {p.K}（FR-845）"; return false; }
            if (p.W < 2) { detail = $"W = {p.W} < 2（FR-831）"; return false; }
            detail = "";
            return true;
        }

        /// <summary>
        /// 32 §8.5.6 の静的検査 ④: `N ≥ K + D_auth`。`N` は §8.5.1 のフリー区間長の要求値。
        /// </summary>
        public static bool FreeRunRequirementHolds(in TradingParams tp, in CapitalParams cp, int n, out string detail)
        {
            if (n < tp.K + cp.DAuth)
            {
                detail = $"N = {n} < K + D_auth = {tp.K} + {cp.DAuth}";
                return false;
            }
            detail = "";
            return true;
        }

        /// <summary>
        /// FR-846 の窓 ＝ 技術世代交代の判定時点（**告知ティック `t_ann` および切替ティック `t_sw`
        /// の両方**）の前後 `L_bo`。**`IsBlackout`（`#74` の 5 クラス和集合）とは別の窓であり、
        /// 経由しない**——`Politics.GenerationBlackout` の事象⑤契約（`contracts/blackout-window`
        /// §1.1 行⑤）は「告知」のみを和集合へ寄与させ、**`t_sw` を明示的に対象外としている**
        /// （同クラスの doc:「切替ティック `t_sw` は本事象クラスの対象に含めない」）。
        /// 対して `32` §8.4 の本節は t_ann と t_sw の**両方**を明記する。∴ 和集合経由では
        /// `t_sw` 側の窓が構造的に欠落するため、`#23 gen_ann_tick`／`#24 gen_sw_tick` を
        /// 直接参照する独立の窓を持つ。
        /// `g = 0`（初代）は告知・切替を持たない（値 0 以下 ＝ 未設定。`NewGameWorld` の規約）。
        /// </summary>
        public static bool IsGenerationTransitionWindow(WorldState s, TickIndex t, int lBo)
        {
            if (s is null) throw new ArgumentNullException(nameof(s));
            if (lBo < 1 || (lBo % 2) == 0)
                throw new ArgumentOutOfRangeException(nameof(lBo), lBo, "L_bo は 1 以上の奇数（32 §8.4）");
            int h = (lBo - 1) / 2;
            for (int g = 1; g < Dim.Gens; g++)
            {
                long ann = s.GenAnnTick[g].Value;
                if (ann > 0 && WithinAbsDistance(t.Value, ann, h)) return true;
                long sw = s.GenSwTick[g].Value;
                if (sw > 0 && WithinAbsDistance(t.Value, sw, h)) return true;
            }
            return false;
        }

        /// <summary>
        /// `|a − b| ≤ h` を `System.Math` を経由せず判定する（C9: `Carrier.Core` から禁止 API。
        /// `Carrier.Tests.ForbiddenApiTests.C9_NoNonDeterministicApis_InCore` が機械的に検査する）。
        /// </summary>
        private static bool WithinAbsDistance(long a, long b, int h)
        {
            long diff = a - b;
            if (diff < 0) diff = -diff;
            return diff <= h;
        }

        /// <summary>「大量売却」の閾値 `X_eq = 10%`（32 §8.4［確定］。難易度不変 FR-111 対象 16 項目の 1 つ）。</summary>
        public const long XEqNum = 10, XEqDen = 100;

        /// <summary>
        /// `removedBookValue`（1 ティックで実際に除却される簿価の累計）が
        /// `totalHeldBookValue`（保有設備簿価。判定基準は呼び出し側が固定した値）の
        /// `X_eq = 10%` を超えるか。**超過（`&gt;`）で拒否——ちょうど 10% は許容**
        /// （32 §8.4「`X_eq` を超えること」の文言どおり）。オーバーフロー回避のため `Int128` で判定する。
        /// </summary>
        public static bool ExceedsEquipmentDisposalCap(long removedBookValue, long totalHeldBookValue)
        {
            if (removedBookValue <= 0 || totalHeldBookValue <= 0) return false;
            return (Int128)removedBookValue * XEqDen > (Int128)totalHeldBookValue * XEqNum;
        }
    }
}
