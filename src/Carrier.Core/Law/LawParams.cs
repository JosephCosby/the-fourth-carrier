using System;
using Carrier.Core.Model;
using Carrier.Core.Politics;

namespace Carrier.Core.Law
{
    /// <summary>
    /// 尺度の規約。**確率・指数は ppm（100 万分率）・比率と閾値は bp（1 万分率）**で持つ。
    ///
    /// 理由: `docs/core/politics-law.md` §0.5 は「上表に無い按分・丸めを新設してはならない」と定めるが、
    /// 同表は HHI・不利度指数 a・分岐点 c の丸めを 1 行も持たない。
    /// ∴ **判定に丸めを持ち込まない**——ゾーン判定・シェア比較はすべて Int128 の
    /// 有理数厳密比較（`Fx.RatioGe` と同型）で行い、丸めが避けられない箇所
    /// （a の 2 項・u の量子化）だけを本ファイルで一意に固定して §12 の疑義に登録する。
    /// </summary>
    public static class Scale
    {
        /// <summary>1.0 ＝ 10000（比率・シェア・レジームパラメータ）。</summary>
        public const long Bp = 10_000;
        /// <summary>1.0 ＝ 1000000（確率・不利度指数・分岐点）。</summary>
        public const long Ppm = 1_000_000;

        public static long FxToPpm(Fx v)
            => DivRound.NarrowToInt64(
                DivRound.Div((Int128)v.Raw * Ppm, (Int128)Fx.OneRaw, Rounding.Floor), "Scale.FxToPpm");

        /// <summary>RNG の [0,1) 一様値 → ppm（0..999999）。切り捨て。</summary>
        public static long UnitToPpm(ulong u)
            => DivRound.NarrowToInt64(
                DivRound.Div((Int128)(long)(u >> 32) * Ppm, (Int128)Fx.OneRaw, Rounding.Floor), "Scale.UnitToPpm");

        /// <summary>clamp(v, lo, hi)。System.Math を用いない（C9）。</summary>
        public static long Clamp(long v, long lo, long hi) => v < lo ? lo : (v > hi ? hi : v);
    }

    public sealed class LawParams
    {
        // ── §3.5 レジーム表（添字は Regime: 0 LIB・1 SOC・2 IND）──────────────────

        /// <summary>#1 φ_price（料金上限係数、bp）。LIB は上限なし（`NoPriceCap`）。</summary>
        public readonly long[] PhiPriceBp = { NoPriceCap, 11_000, 13_500 };
        /// <summary>φ_price「なし」の標識。</summary>
        public const long NoPriceCap = -1;

        /// <summary>#2 n_USO（USO 対象マーケット数）。</summary>
        public readonly int[] NUso = { 0, 3, 2 };

        /// <summary>#3 τ_USO（USO 基金拠出率、bp）。**PL-8: 難易度で変えてよい 3 項の 1**。</summary>
        public readonly long[] TauUsoBp = { 0, 120, 60 };

        /// <summary>#4 θ_access（接続義務の発動シェア閾値、bp）。IND は 4200。</summary>
        public readonly long[] ThetaAccessBp = { 5_000, 3_000, 4_200 };

        /// <summary>#5 η_access（品質移転率、bp）。</summary>
        public readonly long[] EtaAccessBp = { 3_000, 6_000, 3_500 };

        /// <summary>#6 tier_cov（免許カバレッジ義務ティア。0 低・1 中・2 高）。**PL-8 の 3 項の 1**。</summary>
        public readonly int[] TierCov = { 0, 1, 2 };

        /// <summary>#7 σ_AT（独禁審査の厳格度、ppm）。0.00 / +0.35 / −0.25。</summary>
        public readonly long[] SigmaAtPpm = { 0, 350_000, -250_000 };

        /// <summary>#11 ψ_fine（制裁金水準、bp）。**PL-8 の 3 項の 1**。</summary>
        public readonly long[] PsiFineBp = { 8_000, 14_000, 10_000 };

        /// <summary>§4.2.3 σ_reg（重要規制裁定の厳格度、ppm）。−0.10 / +0.25 / 0.00。</summary>
        public readonly long[] SigmaRegPpm = { -100_000, 250_000, 0 };

        // ── §4 規制 ──────────────────────────────────────────────────────────
        /// <summary>REG-3 ヒステリシス幅（解除は θ − 5%pt）。</summary>
        public const long AccessReleaseDeltaBp = 500;
        /// <summary>REG-4 線形立ち上げ幅（10%pt で全量）。</summary>
        public const long AccessRampWidthBp = 1_000;
        /// <summary>REG-4 維持費増分係数（OPEX ← OPEX × (1 + 0.20 × η_eff)）。</summary>
        public const long AccessOpexCoefBp = 2_000;
        /// <summary>REG-7 USO の最低カバレッジ（60%）。</summary>
        public const long UsoMinCoverageBp = 6_000;
        /// <summary>REG-7 USO の最低品質ティア（持っている最良の世代が現行世代からこの数以内・UsoRules.MeetsMinimum）。</summary>
        public const int UsoMinQualityTier = 2;
        /// <summary>REG-8 「2 ティック継続」。</summary>
        public const int UsoBreachTicks = 2;
        /// <summary>REG-10 重要性の閾値（直近 4 ティック売上高の 3%）。</summary>
        public const long MaterialityBp = 300;
        /// <summary>REG-16-2 課徴金の基準額（当該マーケット直近 4 ティック売上高の 0.35%・ψ_fine 0.8〜1.4 を掛けて 0.28〜0.49%、加重で ×2 の最大 0.98%）。
        /// 電気通信事業法・電波法に課徴金は無く、海外の通信制裁も売上の 0.1% 前後（realism-telecom R-1）。</summary>
        public const long FineBaseBp = 35;
        /// <summary>REG-16-3 加重課徴金の倍率。</summary>
        public const long FineAggravatedMultiple = 2;

        public const long SittingFineMultiple = 0;      // 段 4 の滞在中の課徴金は仕様に無い（regulation.md:174〜179）
        public const int CorrectionGraceTicks = 4;
        /// <summary>裁定の是正命令の期限（確定から。regulation.md §4.2.3「是正命令の帰結」）。制裁ラダーの猶予 CorrectionGraceTicks とは別。</summary>
        public const int RulingCorrectionDeadlineTicks = 8;
        public const int DeploymentHaltCureTicks = 8;
        /// <summary>制裁ラダーの最終段（`docs/core/data-model.md`: sanction_step ∈ 0..5）。</summary>
        public const int SanctionStepMax = 5;

        public const int RecidivistEntryStep = 0;      // 新たな付与の現在段（LIC-13c）
        /// <summary>§4.2.3 a の係数（ppm）。0.15 × n_violation。</summary>
        public const long RulingViolationCoefPpm = 150_000;
        /// <summary>§4.2.3 a の係数（ppm）。0.5 × O_afford。</summary>
        public const long RulingAffordCoefPpm = 500_000;
        /// <summary>§4.2.3 a の係数（ppm）。0.4 × O_bigbiz。</summary>
        public const long RulingBigbizCoefPpm = 400_000;
        /// <summary>§4.2.3 c₁ ＝ clamp(0.75 − 0.80 a)。</summary>
        public const long RulingC1BasePpm = 750_000, RulingC1SlopePpm = 800_000;
        /// <summary>§4.2.3 c₂ ＝ clamp(c₁ + 0.45 − 0.20 a)。</summary>
        public const long RulingC2BasePpm = 450_000, RulingC2SlopePpm = 200_000;
        /// <summary>§4.2.3 c₃ ＝ clamp(c₂ + 0.35)。</summary>
        public const long RulingC3BasePpm = 350_000;
        /// <summary>§5.3 ℓ_ruling の上限（0.20）。本担当は値を持たず上限のみを検査する。</summary>
        public const long LobbyRulingCapPpm = 200_000;
        /// <summary>`40-03` §5.4 LOB-10 ④ 遵法フラグの加算（+0.15）。</summary>
        public const long ComplianceFlagPenaltyPpm = 150_000;
        /// <summary>REG-12 裁定スロットの位相（t ≡ 0, 4 (mod 20)）。</summary>
        public static readonly int[] RulingSlotPhases = { 0, 4 };
        /// <summary>REG-13/REG-14 開催判定と公示の先行ティック数。</summary>
        public const int RulingNoticeLeadTicks = 4;
        /// <summary>REG-13 の参照窓（直近 8 ティック）。</summary>
        public const int RulingLookbackTicks = 8;
        /// <summary>REG-13 条件 3 の O_afford 閾値（0.65、ppm）。</summary>
        public const long RulingAffordThresholdPpm = 650_000;
        /// <summary>REG-13 条件 3 の ARPU 超過（市場平均の 1.15 倍、bp）。</summary>
        public const long RulingArpuExcessBp = 11_500;
        /// <summary>`40-03` §5.2 m-7: 課徴金による SCANDAL 加算（0.15）。</summary>
        public const long FineScandalPpm = 150_000;

        // ── §6 独禁 ──────────────────────────────────────────────────────────
        /// <summary>AT-6 審査期間。</summary>
        public const int TReview = 4;
        /// <summary>セーフハーバー時の短縮審査期間。</summary>
        public const int TReviewSafeHarbor = 2;
        /// <summary>AT-17 の鍵エポック（20 ティック）。</summary>
        public const int TEpoch = 20;
        /// <summary>AT-6b 審査申請手数料率（0.5%）。</summary>
        public const long MergerFilingFeeBp = 50;
        /// <summary>§6.2.2 セーフハーバーの HHI 下限（1500）。</summary>
        public const long HhiSafeLow = 1_500;
        /// <summary>§6.2.2 セーフハーバーの HHI 上限（2500）。</summary>
        public const long HhiSafeHigh = 2_500;
        /// <summary>§6.2.2 セーフハーバーの ΔHHI（150）。</summary>
        public const long DeltaHhiSafe = 150;
        /// <summary>§6.2.2 セーフハーバーの全国シェア（40%、bp）。</summary>
        public const long SnatSafeBp = 4_000;
        /// <summary>§6.2.2 ハードブロックの全国シェア（55%、bp）。</summary>
        public const long SnatHardBlockBp = 5_500;
        /// <summary>AT-8 ハードブロックの最小事業者数（n_m^post &lt; 3）。</summary>
        public const int MinOperatorsPost = 3;
        /// <summary>§6.4.1 b₁（ppm）。</summary>
        public const long MergerB1Ppm = 350_000;
        /// <summary>§6.4.1 b₂（ppm）。</summary>
        public const long MergerB2Ppm = 300_000;
        /// <summary>§6.4.1 b₃（ppm）。</summary>
        public const long MergerB3Ppm = 450_000;
        /// <summary>§6.4.1 b₄（ppm）。</summary>
        public const long MergerB4Ppm = 250_000;
        /// <summary>§6.4.2 c₁ ＝ clamp(0.85 − 0.95 a)。</summary>
        public const long MergerC1BasePpm = 850_000, MergerC1SlopePpm = 950_000;
        /// <summary>§6.4.2 c₂ ＝ clamp(c₁ + 0.60 − 0.25 a)。</summary>
        public const long MergerC2BasePpm = 600_000, MergerC2SlopePpm = 250_000;
        /// <summary>§5.3 ℓ_merger の上限（0.15）。</summary>
        public const long LobbyMergerCapPpm = 150_000;
        public const long RemedyStepBp = 500;
        public const int RemedyTranches = 4;
        /// <summary>AT-11 加入者基盤成分の係数 ν ＝ 6.0（bp）。</summary>
        public const long NuBp = 60_000;
        /// <summary>AT-11 の (1 − churn)^4 の指数。</summary>
        public const int NuChurnHorizon = 4;

        // ── §7 免許 ──────────────────────────────────────────────────────────
        /// <summary>LIC-1 免許の有効期間。</summary>
        public const int TLic = 40;
        /// <summary>LIC-2 年次免許料率（0.02）。**4 ティックごと**。</summary>
        public const long AnnualFeeBp = 200;
        /// <summary>LIC-2 の支払周期。</summary>
        public const int AnnualFeePeriod = 4;
        /// <summary>LIC-6 更新料率（0.15）。</summary>
        public const long RenewalFeeBp = 1_500;
        /// <summary>LIC-6 更新申請可能ティック（満了の 4 ティック前）。</summary>
        public const int RenewalWindowTicks = 4;
        /// <summary>LIC-7 条件 2 の参照窓（直近 16 ティックに第 3 段以上が無いこと）。</summary>
        public const int RenewalSanctionLookback = 16;
        /// <summary>LIC-7 条件 2 の段（第 3 段 ＝ 加重課徴金 ＝ sanction_step 3）。</summary>
        public const int RenewalSanctionBlockingStep = 3;

        /// <summary>
        /// LIC-3 の 3 マイルストーン（ティア × 3。単位 bp）。段 0 は開局（各市場）5/7.5/10%・段 1・2 は全国 低 45/60・中 60/78・高 72/90。期限は取得 +8/+16/+24。
        /// 競りの条件（AuctionLicenseTerms）もここから読む（二重に持たない）
        /// </summary>
        public static readonly long[,] MilestoneCoverageBp =
        {
            { 500, 4_500, 6_000 },     // 低
            { 750, 6_000, 7_800 },     // 中
            { 1_000, 7_200, 9_000 },   // 高
        };

        /// <summary>LIC-3 のマイルストーン期限（取得ティックからの相対）。</summary>
        public static readonly int[] MilestoneDeadlineOffsets = { 8, 16, 24 };

        public static LawParams ForDifficulty(Difficulty d)
        {
            var p = new LawParams();
            Fx tauMult = PoliticsParams.DifficultyMultiplier(d, PoliticsParams.DifficultyTunable.TauUso);
            Fx fineMult = PoliticsParams.DifficultyMultiplier(d, PoliticsParams.DifficultyTunable.PsiFine);
            int shift = PoliticsParams.DifficultyTierCovShift(d);
            for (int r = 0; r < p.TauUsoBp.Length; r++)
            {
                p.TauUsoBp[r] = MulByFxNearest(p.TauUsoBp[r], tauMult);
                p.PsiFineBp[r] = MulByFxNearest(p.PsiFineBp[r], fineMult);
                // tier_cov（加算シフト。§9.1「全レジームで +1 段（上限「高」）」）。
                // 「高」＝ 2（TierCov の値域は 0 低・1 中・2 高）でクランプする。
                p.TierCov[r] = (int)Scale.Clamp(p.TierCov[r] + shift, 0, 2);
            }
            return p;
        }

        private static long MulByFxNearest(long bp, Fx mult)
            => DivRound.NarrowToInt64(
                DivRound.Div((Int128)bp * mult.Raw, (Int128)Fx.OneRaw, Rounding.Nearest), "LawParams.ForDifficulty");

        /// <summary>難易度で変えてよいフィールド名（CHK-14 の検査対象外リスト）。PL-8。</summary>
        public static readonly string[] DifficultyVariableFields =
            { nameof(TauUsoBp), nameof(TierCov), nameof(PsiFineBp) };

        private static int R(Regime r) => (int)r;

        public long PhiPrice(Regime r) => PhiPriceBp[R(r)];
        public int NUsoOf(Regime r) => NUso[R(r)];
        public long TauUso(Regime r) => TauUsoBp[R(r)];
        public long ThetaAccess(Regime r) => ThetaAccessBp[R(r)];
        public long EtaAccess(Regime r) => EtaAccessBp[R(r)];
        public int TierCovOf(Regime r) => TierCov[R(r)];
        public long SigmaAt(Regime r) => SigmaAtPpm[R(r)];
        public long PsiFine(Regime r) => PsiFineBp[R(r)];
        public long SigmaReg(Regime r) => SigmaRegPpm[R(r)];
    }
}
