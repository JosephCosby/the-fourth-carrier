using System;
using Carrier.Core.Model;

namespace Carrier.Core.Politics
{
    /// <summary>
    /// 政治・世論・選挙・ロビイングのパラメータ束。
    /// **40-03 §0.3［拘束的］「較正待ちの量をコード中の literal にしてはならない。
    /// すべて `PoliticsParams` 経由で注入する」** に従う。
    ///
    /// 既定値は **33 が ［本書］ として数値を与えているものに限る。**
    /// 数値が正本に無いものは `null` のまま出荷し、`*Calibrated` が false になる
    /// （＝ 当該機構は作動しない。**発明で埋めない**）。
    /// </summary>
    /// <remarks>
    /// **`partial` で宣言する理由**: 40-03 §0.4 は全政治ドメインが単一の `PoliticsParams` を共有する署名を
    /// 定めている。
    /// **各担当が自分の節のパラメータを `partial` 宣言で足せる形にしておく**（同名クラスの二重宣言でビルドが落ちるのを避ける）。
    /// 追加側は `public sealed partial class PoliticsParams` と一字一句同じ修飾子で宣言すること。
    /// </remarks>
    public sealed partial class PoliticsParams
    {
        // ── 33 §3.4 投票モデル ────────────────────────────────────────────────
        /// <summary>τ（温度）＝ 0.35 ［33 §3.4］。</summary>
        public Fx Tau = PoliticsNumerics.Ratio(35, 100);
        /// <summary>β_inc（現職効果）＝ +0.20 ［33 §3.4］。</summary>
        public Fx BetaInc = PoliticsNumerics.Ratio(20, 100);
        /// <summary>β_fat（連続在任の疲れ）＝ 0.12 ［33 §3.4］。</summary>
        public Fx BetaFat = PoliticsNumerics.Ratio(12, 100);
        /// <summary>β_fat の項は min(n_r, 3) で頭打ち ［33 §3.4］。</summary>
        public int BetaFatCap = 3;

        /// <summary>base_r ［33 §3.4］: LIB ＝ 0.10、SOC ＝ 0.00、IND ＝ 0.05。添字は `Regime` の値。</summary>
        public readonly Fx[] BaseScore =
        {
            PoliticsNumerics.Ratio(10, 100),   // LIB
            PoliticsNumerics.Ratio(0, 100),    // SOC
            PoliticsNumerics.Ratio(5, 100),    // IND
        };

        /// <summary>
        /// 争点重み w_{r,i} ［33 §3.4］。添字は `r * Dim.Opinion + i`。
        /// i の並びは #59 `opinion[4]` と同一（O_afford・O_cover・O_bigbiz・O_industry）。
        /// </summary>
        public readonly Fx[] IssueWeight =
        {
            // LIB
            PoliticsNumerics.Ratio(-30, 100), PoliticsNumerics.Ratio(-10, 100),
            PoliticsNumerics.Ratio(-40, 100), PoliticsNumerics.Ratio(35, 100),
            // SOC
            PoliticsNumerics.Ratio(70, 100), PoliticsNumerics.Ratio(45, 100),
            PoliticsNumerics.Ratio(65, 100), PoliticsNumerics.Ratio(-20, 100),
            // IND
            PoliticsNumerics.Ratio(-10, 100), PoliticsNumerics.Ratio(40, 100),
            PoliticsNumerics.Ratio(-5, 100), PoliticsNumerics.Ratio(55, 100),
        };

        // ── 33 §3.3 世論 ─────────────────────────────────────────────────────
        /// <summary>PL-3 の慣性係数 α ＝ 0.25 ［33 §3.3］。</summary>
        public Fx AlphaOpinion = PoliticsNumerics.Ratio(25, 100);
        /// <summary>SCANDAL の毎ティック減衰 ＝ ×0.85 ［33 §3.3］。</summary>
        public Fx ScandalDecay = PoliticsNumerics.Ratio(85, 100);
        /// <summary>SCANDAL の 1 事象あたり加算 ＝ +0.15、上限 1.0 ［33 §3.3・LOB-10②］。</summary>
        public Fx ScandalStep = PoliticsNumerics.Ratio(15, 100);
        /// <summary>O_bigbiz の係数 a₁ ＝ 0.5（HHI_nat/10000 の係数）［33 §3.3］。</summary>
        public Fx BigBizA1 = PoliticsNumerics.Ratio(5, 10);
        /// <summary>O_bigbiz の係数 a₂ ＝ 0.4（S_top の係数）［33 §3.3］。</summary>
        public Fx BigBizA2 = PoliticsNumerics.Ratio(4, 10);
        /// <summary>O_bigbiz の係数 a₃ ＝ 1.0（SCANDAL の係数）［33 §3.3］。</summary>
        public Fx BigBizA3 = Fx.One;

        // ── 33 §3.2 暦（値の正本は contracts/calendar-and-phases §1.1）──────────
        /// <summary>オークション周期 A ＝ 20 ティック。</summary>
        public int CycleTicks = 20;
        /// <summary>PL-1a: 初回選挙は絶対ティック t ＝ 19（cycle 0 の phase 9 は開かない）。</summary>
        public int FirstElectionTick = 19;
        /// <summary>PL-9: 政権交代の激変緩和は 4 ティック。</summary>
        public int RegimeTransitionTicks = 4;

        // ── 33 §5 ロビイング ─────────────────────────────────────────────────
        /// <summary>LOB-6: p_max ＝ 0.60。**いくら積んでも確実にはならない上限** ［33 §5.2］。</summary>
        public Fx LobbyPMax = PoliticsNumerics.Ratio(60, 100);
        /// <summary>align(LIB / SOC / IND) ＝ (1.00 / 0.75 / 1.15) ［33 §5.2］。添字は `Regime` の値。</summary>
        public readonly Fx[] LobbyAlign =
        {
            Fx.One,                              // LIB 1.00
            PoliticsNumerics.Ratio(75, 100),     // SOC 0.75
            PoliticsNumerics.Ratio(115, 100),    // IND 1.15
        };
        /// <summary>(D/4)^0.5 のクリップ下限 0.7 ［33 §5.2］。</summary>
        public Fx LobbyDurationClipLo = PoliticsNumerics.Ratio(7, 10);
        /// <summary>(D/4)^0.5 のクリップ上限 1.25 ［33 §5.2］。</summary>
        public Fx LobbyDurationClipHi = PoliticsNumerics.Ratio(125, 100);
        /// <summary>LOB-2: 期間 D の下限 2 ティック。</summary>
        public int LobbyMinDuration = 2;
        /// <summary>LOB-2: 期間 D の上限 6 ティック。</summary>
        public int LobbyMaxDuration = 6;
        /// <summary>LOB-12: 1 オークション周期（20 ティック）に開始できるのは 2 本まで。</summary>
        public int LobbyMaxPerCycle = 2;
        /// <summary>LOB-12: 同時並行は 1 本まで。</summary>
        public int LobbyMaxConcurrent = 1;

        /// <summary>LOB-9: p_expose の定数項 0.05 ［33 §5.4］。</summary>
        public Fx ExposeBase = PoliticsNumerics.Ratio(5, 100);
        /// <summary>LOB-9: p_expose の可変項の係数 0.25 ［33 §5.4］。</summary>
        public Fx ExposeSlope = PoliticsNumerics.Ratio(25, 100);
        /// <summary>LOB-9: p_expose の上限 0.45 ［33 §5.4］。</summary>
        public Fx ExposeCap = PoliticsNumerics.Ratio(45, 100);
        /// <summary>LOB-10①: 課徴金 ＝ L × 2.0（S7）［33 §5.4］。</summary>
        public long ExposeFineNum = 2, ExposeFineDen = 1;
        /// <summary>LOB-10④: 遵法フラグの持続 8 ティック ［33 §5.4］。</summary>
        public int ComplianceFlagTicks = 8;

        /// <summary>LOB-3: L_ref ＝ 直近 4 ティック売上高 × 0.5% ［33 §5.2］。</summary>
        public long LRefRevenueNum = 5, LRefRevenueDen = 1000;

        /// <summary>ℓ_ruling ＝ min(0.20, 0.25 × p_success) ［33 §5.3］。</summary>
        public Fx LRulingCap = PoliticsNumerics.Ratio(20, 100);
        public Fx LRulingCoef = PoliticsNumerics.Ratio(25, 100);
        /// <summary>ℓ_merger ＝ min(0.15, 0.20 × p_success) ［33 §5.3］。</summary>
        public Fx LMergerCap = PoliticsNumerics.Ratio(15, 100);
        public Fx LMergerCoef = PoliticsNumerics.Ratio(20, 100);

        /// <summary>C-S9-i の r_max ＝ 0.15（本業 ROIC 帯の上限）［33 §5.5］。</summary>
        public Fx RMax = PoliticsNumerics.Ratio(15, 100);

        // DEFER(D-138): 通常版 1.0 はロビイングを開始できない（較正の値を置かず LobbyCalibrated を偽のままにする）。C-S9-i の下では偵察しない遊び手に必ず損な手になる（lobbying.md の冒頭・判断 20261210-c03dbf5c）
        public long? LobbyStandardizationNum, LobbyStandardizationDen;

        public readonly Money?[] DeltaVFlipByKind = new Money?[4];

        /// <summary>ロビイングを作動させてよいか（較正が揃っているか）。</summary>
        public bool LobbyCalibrated =>
            LobbyStandardizationNum.HasValue && LobbyStandardizationDen.HasValue
            && LobbyStandardizationDen.Value != 0
            && DeltaVFlipByKind[1].HasValue && DeltaVFlipByKind[2].HasValue && DeltaVFlipByKind[3].HasValue;

        public Money? IncomeIdx = new Money(Economy.EconParams.ArpuBase);
        public Fx? AffordRef = Fx.One;
        public Fx? QRef = Fx.One;
        public Fx? GRef = PoliticsNumerics.Ratio(Economy.IndustryAggregate.GRefNum,
                                                 Economy.IndustryAggregate.GRefDen);

        /// <summary>
        /// LOB-7 の定性シグナル 3 段階の境界。**33 §5.3 は「3 段階」とのみ定め境界を与えていない**
        /// （→ 欠陥 D-M3P-8）。null のとき `LobbyEngine.QuantizeSignal` は
        /// **[0,1] の等 3 分位（1/3・2/3）**を用いる（自由なパラメータを導入しない唯一の分割）。
        /// </summary>
        public Fx? SignalThreshold1, SignalThreshold2;

        public bool AffordCalibrated => IncomeIdx.HasValue && AffordRef.HasValue
                                        && IncomeIdx.Value.Raw != 0 && AffordRef.Value.Raw != 0;
        public bool CoverCalibrated => QRef.HasValue && QRef.Value.Raw != 0;
        public bool IndustryCalibrated => GRef.HasValue && GRef.Value.Raw != 0;

        public static Fx DifficultyMultiplier(Difficulty d, DifficultyTunable which) => which switch
        {
            DifficultyTunable.TauUso => d switch
            {
                Difficulty.Standard => Fx.One,
                Difficulty.Challenge => PoliticsNumerics.Ratio(125, 100),
                Difficulty.Harsh => PoliticsNumerics.Ratio(155, 100),
                _ => throw new ArgumentOutOfRangeException(nameof(d), d, "難易度は3値のみ"),
            },
            DifficultyTunable.PsiFine => d switch
            {
                Difficulty.Standard => Fx.One,
                Difficulty.Challenge => PoliticsNumerics.Ratio(130, 100),
                Difficulty.Harsh => PoliticsNumerics.Ratio(170, 100),
                _ => throw new ArgumentOutOfRangeException(nameof(d), d, "難易度は3値のみ"),
            },
            DifficultyTunable.TierCov => Fx.One,          // ★射程外。DifficultyTierCovShift を見よ
            _ => throw new ArgumentOutOfRangeException(nameof(which), which, "PL-8 の3項目のみ"),
        };

        /// <summary>
        /// PL-8 の `tier_cov`（免許義務ティア）: 標準・挑戦は変更なし（+0）、
        /// **過酷は全レジームで +1 段**（`docs/core/game-design.md` §9.1「全レジームで +1 段（上限「高」）」）。
        /// 乗数ではなく**加算シフト**であるため <see cref="DifficultyMultiplier"/>（`Fx` 乗数）
        /// とは別の API を持つ。上限のクランプ（「高」＝ 2）は呼び出し側
        /// （<see cref="Law.LawParams.ForDifficulty"/>）が行う。
        /// </summary>
        public static int DifficultyTierCovShift(Difficulty d) => d switch
        {
            Difficulty.Standard => 0,
            Difficulty.Challenge => 0,
            Difficulty.Harsh => 1,
            _ => throw new ArgumentOutOfRangeException(nameof(d), d, "難易度は3値のみ"),
        };

        /// <summary>PL-8 が難易度可変と認める 3 項。ここに無い項を難易度で動かしてはならない。</summary>
        public enum DifficultyTunable { TauUso = 0, TierCov = 1, PsiFine = 2 }

        /// <summary>出荷既定値（較正待ちの量は null のまま）。</summary>
        public static PoliticsParams Default() => new PoliticsParams();
    }
}
