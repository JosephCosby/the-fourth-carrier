using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Carrier.Core.Commands;
using Carrier.Core.Economy;
using Carrier.Core.Law;
using Carrier.Core.Ledger;
using Carrier.Core.Model;
using Carrier.Core.Politics;
using Carrier.Core.Rng;
using Carrier.Core.TickPipeline;
using Carrier.Verification;
using Xunit;

namespace Carrier.Tests
{
    /// <summary>
    /// M3 政治（33 §3 選挙・世論 ／ §5 ロビイング）の検査。
    /// **`Tick.VerificationHook`（静的）を差し替える `M2Fixture.Step` を使うため、
    /// M2 と同じ非並列コレクションに閉じる。**
    /// （`PoliticsStep.Params` は get のみであり、書き換え可能な静的入力は持たない。）
    /// </summary>
    [Collection("M2")]
    public class M3PoliticsTests
    {
        // ── 補助 ──────────────────────────────────────────────────────────────

        /// <summary>較正待ちの量をすべて注入した検査用パラメータ（出荷既定では null のまま）。</summary>
        private static PoliticsParams Calibrated()
        {
            var p = PoliticsParams.Default();
            p.LobbyStandardizationNum = 1;   // 検査用の値。**正本に数値が無い**（D-M3P-1）
            p.LobbyStandardizationDen = 1;
            p.DeltaVFlipByKind[1] = new Money(1_000_000);
            p.DeltaVFlipByKind[2] = new Money(1_000_000);
            p.DeltaVFlipByKind[3] = new Money(1_000_000);
            p.IncomeIdx = new Money(30_000);
            p.AffordRef = PoliticsNumerics.Ratio(30, 100);
            p.QRef = PoliticsNumerics.Ratio(80, 100);
            p.GRef = PoliticsNumerics.Ratio(5, 100);
            return p;
        }

        private static void SetRevenueHistory(WorldState s, long perTick)
        {
            for (int back = 1; back <= 4; back++)
            {
                int slot = (((s.Tick.Value - back) % Dim.RingLen) + Dim.RingLen) % Dim.RingLen;
                s.Hist[Sr.C7_Revenue * Dim.RingLen + slot] = perTick;
            }
        }

        private static double ToD(Fx v) => v.Raw / 4294967296.0;

        // ══════════════════════════════════════════════════════════════════════
        // A. 固定小数点の初等関数（C9: System.Math・浮動小数点は Core で禁止）
        // ══════════════════════════════════════════════════════════════════════

        [Fact]
        public void Numerics_ExpNeg_MatchesReferenceValues()
        {
            Assert.Equal(Fx.OneRaw, PoliticsNumerics.ExpNeg(Fx.Zero).Raw);            // exp(0) = 1
            // exp(−ln2) = 0.5
            Assert.InRange(ToD(PoliticsNumerics.ExpNeg(new Fx(PoliticsNumerics.Ln2Raw))), 0.4999999, 0.5000001);
            // exp(−1) = 0.36787944117
            Assert.InRange(ToD(PoliticsNumerics.ExpNeg(Fx.One)), 0.3678794, 0.3678795);
            // exp(−5) = 0.00673794699
            Assert.InRange(ToD(PoliticsNumerics.ExpNeg(Fx.FromInt(5))), 0.0067379, 0.0067380);
            // exp(−10) = 4.5399929762e-5
            Assert.InRange(ToD(PoliticsNumerics.ExpNeg(Fx.FromInt(10))), 0.0000453, 0.0000455);
        }

        [Fact]
        public void Numerics_ExpNeg_IsMonotoneAndBounded()
        {
            Fx prev = Fx.One;
            for (int i = 1; i <= 40; i++)
            {
                Fx v = PoliticsNumerics.ExpNeg(Fx.FromInt(i));
                Assert.True(v <= prev, $"exp(−{i}) が単調でない");
                Assert.True(v >= Fx.Zero);
                prev = v;
            }
            Assert.Equal(0L, PoliticsNumerics.ExpNeg(Fx.FromInt(40)).Raw);
        }

        [Fact]
        public void Numerics_SqrtRatio_IsExactFloor()
        {
            // Python 検算値（isqrt(D << 62)）
            Assert.Equal(3037000499L, PoliticsNumerics.SqrtRatio(2, 4).Raw);
            Assert.Equal(3719550786L, PoliticsNumerics.SqrtRatio(3, 4).Raw);
            Assert.Equal(4294967296L, PoliticsNumerics.SqrtRatio(4, 4).Raw);
            Assert.Equal(4801919417L, PoliticsNumerics.SqrtRatio(5, 4).Raw);
            Assert.Equal(5260239168L, PoliticsNumerics.SqrtRatio(6, 4).Raw);
        }

        /// <summary>
        /// 33 §5.2 の「(D/4)^0.5 は 0.7〜1.25 でクリップ」は **D ∈ [2,6] の全域で不活性**である。
        /// AUC-9b の `cap` と同じ「不活性な安全弁」であることを記録する。
        /// </summary>
        [Fact]
        public void Lobby_DurationClip_IsInertOverTheWholeLegalDomain()
        {
            var p = PoliticsParams.Default();
            for (int d = p.LobbyMinDuration; d <= p.LobbyMaxDuration; d++)
            {
                Fx raw = PoliticsNumerics.SqrtRatio(d, 4);
                Assert.Equal(raw.Raw, LobbyEngine.DurationFactor(d, p).Raw);
            }
        }

        // ══════════════════════════════════════════════════════════════════════
        // B. 選挙・世論（33 §3）
        // ══════════════════════════════════════════════════════════════════════

        /// <summary>PL-1a: 初回選挙は t ＝ 19。**cycle 0 の phase 9（t ＝ 9）は開かない。**</summary>
        [Fact]
        public void Election_Calendar_FirstAt19_Cycle0Phase9Skipped()
        {
            var p = PoliticsParams.Default();
            Assert.False(ElectionEngine.IsElectionTick(new TickIndex(9), p));
            Assert.True(ElectionEngine.IsElectionTick(new TickIndex(19), p));
            Assert.True(ElectionEngine.IsElectionTick(new TickIndex(29), p));
            Assert.True(ElectionEngine.IsElectionTick(new TickIndex(39), p));
            Assert.False(ElectionEngine.IsElectionTick(new TickIndex(20), p));
        }

        /// <summary>
        /// ★設計書の矛盾を固定する検査（欠陥 **D-M3P-10**）★
        /// 33 §3.2 は「FR-501 の受入基準『選挙 10 回の観測』が **100 ティックの単一キャンペーンで
        /// 達成可能**になる（10 回）」と書くが、**同書 PL-1a（v1.1 で後から新設）が cycle 0 の
        /// phase 9 を閉じたため、t ∈ [0, 99] の選挙は 9 回しかない。**
        /// 10 回目は **t ＝ 109**（110 ティック）である。
        /// 実装は PL-1a（より新しく、より具体的な条文）に従い、矛盾を本検査で可視化する。
        /// </summary>
        [Fact]
        public void Election_CountIsNineIn100Ticks_TenthAt109_D_M3P_10()
        {
            var p = PoliticsParams.Default();
            int n100 = 0, n110 = 0;
            for (int t = 0; t < 100; t++) if (ElectionEngine.IsElectionTick(new TickIndex(t), p)) n100++;
            for (int t = 0; t < 110; t++) if (ElectionEngine.IsElectionTick(new TickIndex(t), p)) n110++;
            Assert.Equal(9, n100);    // 33 §3.2 は 10 と書いている（PL-1a と矛盾）
            Assert.Equal(10, n110);   // 10 回目は t = 109
        }

        [Fact]
        public void Election_VoteShares_SumToOne_AndAreDeterministic()
        {
            var p = PoliticsParams.Default();
            var opinion = new Fx[Dim.Opinion]
            {
                PoliticsNumerics.Ratio(70, 100), PoliticsNumerics.Ratio(30, 100),
                PoliticsNumerics.Ratio(55, 100), PoliticsNumerics.Ratio(40, 100),
            };
            var a1 = new Fx[3]; var w1 = new Fx[3];
            var a2 = new Fx[3]; var w2 = new Fx[3];
            var terms = new int[3];
            ElectionEngine.VoteShares(opinion, Regime.IND, terms, p, a1, w1);
            ElectionEngine.VoteShares(opinion, Regime.IND, terms, p, a2, w2);

            for (int r = 0; r < 3; r++) Assert.Equal(a1[r].Raw, a2[r].Raw);   // PL-5: 決定的
            long sum = a1[0].Raw + a1[1].Raw + a1[2].Raw;
            Assert.InRange(sum, Fx.OneRaw - 4, Fx.OneRaw + 4);                // 丸め 3 回ぶんの許容
        }

        /// <summary>
        /// **PL-5 の要**: 公開された得票率と、重み上で行う抽選が**境界で食い違わない**。
        /// u を掃引して各レジームが選ばれる区間長が v_r と一致することを確かめる。
        /// </summary>
        [Fact]
        public void Election_Pick_AgreesWithPublishedShares()
        {
            var p = PoliticsParams.Default();
            var opinion = new Fx[Dim.Opinion]
            {
                PoliticsNumerics.Ratio(60, 100), PoliticsNumerics.Ratio(20, 100),
                PoliticsNumerics.Ratio(45, 100), PoliticsNumerics.Ratio(35, 100),
            };
            var shares = new Fx[3]; var weights = new Fx[3];
            ElectionEngine.VoteShares(opinion, Regime.SOC, new int[3], p, shares, weights);

            const int N = 20000;
            var count = new int[3];
            for (int i = 0; i < N; i++)
            {
                Fx u = new Fx((long)((double)i / N * Fx.OneRaw));
                count[(int)ElectionEngine.Pick(weights, u)]++;
            }
            for (int r = 0; r < 3; r++)
            {
                double expected = ToD(shares[r]) * N;
                Assert.InRange(count[r], expected - 2.0, expected + 2.0);
            }
        }

        [Fact]
        public void Election_IncumbentBonus_And_Fatigue_MoveScoreAsSpecified()
        {
            var p = PoliticsParams.Default();
            var opinion = new Fx[Dim.Opinion];
            Fx nonIncumbent = ElectionEngine.Score(Regime.LIB, opinion, Regime.SOC, 0, p);
            Fx incumbent = ElectionEngine.Score(Regime.LIB, opinion, Regime.LIB, 0, p);
            Assert.Equal(p.BetaInc.Raw, (incumbent - nonIncumbent).Raw);       // β_inc = +0.20

            Fx tired = ElectionEngine.Score(Regime.LIB, opinion, Regime.LIB, 5, p);   // min(n,3) = 3
            Assert.Equal(Fx.Mul(p.BetaFat, Fx.FromInt(3), Rounding.Nearest).Raw, (incumbent - tired).Raw);
        }

        /// <summary>
        /// **PL-3（偵察ロードに対する構造的防御）**: `α = 0.25` により
        /// **単一ティックの操作で世論を反転させることはできない。**
        /// O ＝ 1.0 の状態で目標値 0 を与えても 1 ティック後は 0.75 であり、
        /// 4 ティックで目標との差が約 68% 縮む（(1−0.25)^4 ＝ 0.3164）。
        /// </summary>
        [Fact]
        public void Opinion_SingleTickCannotFlip_PL3()
        {
            var p = PoliticsParams.Default();
            Fx o = Fx.One;
            o = OpinionModel.Relax(o, Fx.Zero, p);
            Assert.InRange(ToD(o), 0.7499, 0.7501);
            for (int i = 0; i < 3; i++) o = OpinionModel.Relax(o, Fx.Zero, p);
            Assert.InRange(ToD(o), 0.3163, 0.3165);
        }

        /// <summary>
        /// ★陽性対照★ —— PL-3 の検査が機能していることの証明。
        /// **α ＝ 1.0（慣性なし）の変種では単一ティックで世論が反転する。**
        /// これが検出できなければ、上のテストは「α が何であっても通る」空検査である。
        /// </summary>
        [Fact]
        public void Opinion_PL3Check_DetectsDeliberateViolation()
        {
            var bad = PoliticsViolationFixture.NoInertiaParams();
            Fx o = OpinionModel.Relax(Fx.One, Fx.Zero, bad);
            Assert.Equal(0L, o.Raw);                                   // 1 ティックで反転してしまう
            Fx good = OpinionModel.Relax(Fx.One, Fx.Zero, PoliticsParams.Default());
            Assert.NotEqual(0L, good.Raw);
        }

        [Fact]
        public void Opinion_ScandalDecaysAt085_AndRaisesBy015()
        {
            var p = PoliticsParams.Default();
            Fx s0 = Fx.One;
            Assert.InRange(ToD(OpinionModel.DecayScandal(s0, p)), 0.84999, 0.85001);
            Assert.InRange(ToD(OpinionModel.RaiseScandal(PoliticsNumerics.Ratio(50, 100), p)), 0.64999, 0.65001);
            Assert.Equal(Fx.OneRaw, OpinionModel.RaiseScandal(Fx.One, p).Raw);   // 上限 1.0
        }

        [Fact]
        public void Opinion_BigBiz_UsesHhiAndStopAndScandal()
        {
            var p = PoliticsParams.Default();
            // 独占（1 社が全加入者）→ Σshare² = 1・S_top = 1
            Fx v = OpinionModel.TargetBigBiz(Fx.One, Fx.One, Fx.Zero, p);
            Assert.InRange(ToD(v), 0.8999, 0.9001);                     // 0.5×1 + 0.4×1 = 0.9
            // SCANDAL は係数 1.0 でそのまま乗る（clamp で 1.0 に達する）
            Assert.Equal(Fx.OneRaw, OpinionModel.TargetBigBiz(Fx.One, Fx.One, PoliticsNumerics.Ratio(2, 10), p).Raw);
        }

        [Fact]
        public void Opinion_NationalConcentration_MatchesHhiDefinition()
        {
            WorldState s = M2Fixture.Create(1);
            OpinionModel.NationalConcentration(s, out Fx hhi, out Fx sTop);
            // プレイヤー 5,000,000 ＋ AI 6 社 × 1,000,000 = 11,000,000
            // S_top = 5/11 = 0.4545…、Σshare² = (25 + 6×1)/121 = 31/121 = 0.2562…
            Assert.InRange(ToD(sTop), 0.4545, 0.4546);
            Assert.InRange(ToD(hhi), 0.2561, 0.2563);
        }

        /// <summary>FR-512・§14 D-33-6: t_corp は 33 §3.5 #13 と `EconParams` で同一でなければならない。</summary>
        [Fact]
        public void Regime_TCorp_MatchesEconParams()
        {
            foreach (Regime g in new[] { Regime.LIB, Regime.SOC, Regime.IND })
            {
                Fx expected = PoliticsNumerics.Ratio(EconParams.CorporateTaxNum(g), EconParams.TCorpDen);
                Assert.Equal(expected.Raw, RegimePolicy.TCorp[(int)g].Raw);
            }
        }

        /// <summary>PL-9: 連続値は 4 ティックで線形、離散値は t₀+4 に一括。</summary>
        [Fact]
        public void RegimeTransition_PL9_LinearThenDiscreteSwitch()
        {
            var p = PoliticsParams.Default();
            Fx from = RegimePolicy.Raw(RegimePolicy.Continuous.TCorp, Regime.IND);   // 0.26
            Fx to = RegimePolicy.Raw(RegimePolicy.Continuous.TCorp, Regime.SOC);     // 0.32
            Assert.Equal(from.Raw, RegimeTransition.Interpolate(from, to, 0, 4).Raw);
            Assert.InRange(ToD(RegimeTransition.Interpolate(from, to, 1, 4)), 0.27499, 0.27501);
            Assert.InRange(ToD(RegimeTransition.Interpolate(from, to, 2, 4)), 0.28999, 0.29001);
            Assert.Equal(to.Raw, RegimeTransition.Interpolate(from, to, 4, 4).Raw);

            for (int k = 0; k < p.RegimeTransitionTicks; k++)
                Assert.Equal(Regime.IND, RegimeTransition.DiscreteSource(Regime.IND, Regime.SOC, k, 4));
            Assert.Equal(Regime.SOC, RegimeTransition.DiscreteSource(Regime.IND, Regime.SOC, 4, 4));
        }

        [Fact]
        public void TShare_SingleSource_AuctionParamsReferencesRegimePolicy()
        {
            Assert.Same(RegimePolicy.TShare, AuctionParams.Default.TShare);   // 値の pin は DifficultyTests.FR111
        }

        [Fact]
        public void Regime_CHK14_TauUsoAndPsiFine_ActuallyDifferByDifficulty()
        {
            // `docs/core/game-design.md` §9.1: τ_USO 乗数 ×1.00／×1.25／×1.55。
            Assert.Equal(Fx.OneRaw, PoliticsParams.DifficultyMultiplier(Difficulty.Standard, PoliticsParams.DifficultyTunable.TauUso).Raw);
            AssertRatio(125, 100, PoliticsParams.DifficultyMultiplier(Difficulty.Challenge, PoliticsParams.DifficultyTunable.TauUso));
            AssertRatio(155, 100, PoliticsParams.DifficultyMultiplier(Difficulty.Harsh, PoliticsParams.DifficultyTunable.TauUso));

            // `docs/core/game-design.md` §9.1: ψ_fine 乗数 ×1.00／×1.30／×1.70。
            Assert.Equal(Fx.OneRaw, PoliticsParams.DifficultyMultiplier(Difficulty.Standard, PoliticsParams.DifficultyTunable.PsiFine).Raw);
            AssertRatio(130, 100, PoliticsParams.DifficultyMultiplier(Difficulty.Challenge, PoliticsParams.DifficultyTunable.PsiFine));
            AssertRatio(170, 100, PoliticsParams.DifficultyMultiplier(Difficulty.Harsh, PoliticsParams.DifficultyTunable.PsiFine));

            // tier_cov は乗数の型（Fx）で表せない加算シフトのため、本 API は Fx.One を返す
            // （射程外。実体は `DifficultyTierCovShift`。下の別検査が担当する）。
            Assert.Equal(Fx.OneRaw, PoliticsParams.DifficultyMultiplier(Difficulty.Standard, PoliticsParams.DifficultyTunable.TierCov).Raw);
            Assert.Equal(Fx.OneRaw, PoliticsParams.DifficultyMultiplier(Difficulty.Challenge, PoliticsParams.DifficultyTunable.TierCov).Raw);
            Assert.Equal(Fx.OneRaw, PoliticsParams.DifficultyMultiplier(Difficulty.Harsh, PoliticsParams.DifficultyTunable.TierCov).Raw);
        }

        /// <summary>**CHK-14（PL-8）tier_cov**: 標準・挑戦は +0、過酷のみ全レジームで +1 段。</summary>
        [Fact]
        public void Regime_CHK14_TierCovShift_OnlyHarshAddsOneTier()
        {
            Assert.Equal(0, PoliticsParams.DifficultyTierCovShift(Difficulty.Standard));
            Assert.Equal(0, PoliticsParams.DifficultyTierCovShift(Difficulty.Challenge));
            Assert.Equal(1, PoliticsParams.DifficultyTierCovShift(Difficulty.Harsh));
        }

        private static void AssertRatio(long num, long den, Fx actual)
        {
            Fx expected = PoliticsNumerics.Ratio(num, den);
            Assert.Equal(expected.Raw, actual.Raw);
        }

        // ══════════════════════════════════════════════════════════════════════
        // C. 裏技耐性（PL-12 のシード束縛・偵察ロード）
        // ══════════════════════════════════════════════════════════════════════

        /// <summary>
        /// **CHK-10 / PL-12**: 選挙の u は**絶対ティックのみ**で決まる。
        /// プレイヤーがどれだけ状態を動かしても同じ u を引く ⇒ **再ロードで振り直せない。**
        ///
        /// **検出力の所在**: `b` 側では `#61 election_index` を含む「鍵インデックス群」を動かす。
        /// `contracts/rng-keys` §1.7 はこれらを「鍵を構成するインデックス群」と呼んでおり、
        /// **実装が誤ってそれらを鍵に入れれば本検査は落ちる**（陽性対照は下の
        /// `Exploit_IndexKeyedElectionU_DetectsDeliberateViolation`）。
        /// </summary>
        [Fact]
        public void Exploit_ElectionU_DependsOnlyOnAbsoluteTick()
        {
            WorldState a = M2Fixture.Create(12345);
            WorldState b = M2Fixture.Create(12345);
            a.Tick = new TickIndex(19); b.Tick = new TickIndex(19);
            // b 側だけプレイヤーが好き放題に動かす（偵察ロード後の別行動を模す）
            for (int i = 0; i < Dim.Opinion; i++) b.Opinion[i] = Fx.Zero;
            b.Cash[0] = new Money(999_999_999);
            b.Regime = Regime.LIB;
            b.LobbyCampaigns.Add(new LobbyCampaign { Id = new EntityId(999), SubjectKind = 1 });
            b.ElectionIndex = 3;      // D-M3P-11 の「鍵インデックス群」—— 鍵に入っていないこと
            b.LobbyIndex = 5;
            b.RulingIndex = 7;
            b.MergerIndex = 9;

            Assert.Equal(ElectionEngine.DrawU(a, a.Tick).Raw, ElectionEngine.DrawU(b, b.Tick).Raw);
        }

        /// <summary>
        /// ★陽性対照★ —— 上の検査が「鍵インデックス群」の混入を検出できることの証明。
        /// **`election_index` を鍵に入れると、プレイヤーの行動で前進しうる量が u を動かす。**
        /// </summary>
        [Fact]
        public void Exploit_IndexKeyedElectionU_DetectsDeliberateViolation()
        {
            WorldState a = M2Fixture.Create(12345);
            WorldState b = M2Fixture.Create(12345);
            a.Tick = new TickIndex(19); b.Tick = new TickIndex(19);
            b.ElectionIndex = 3;
            Assert.Equal(PoliticsViolationFixture.IndexKeyedElectionU(a).Raw,
                         PoliticsViolationFixture.IndexKeyedElectionU(a).Raw);
            Assert.NotEqual(PoliticsViolationFixture.IndexKeyedElectionU(a).Raw,
                            PoliticsViolationFixture.IndexKeyedElectionU(b).Raw);
        }

        /// <summary>
        /// **PL-12 の帰結**: 同一事案への 2 回目以降のキャンペーンは**同じ u_lobby・u_expose を引く。**
        /// 中止 → 再起票（同一周期内）で u が前進しないこと。**「中止して引き直す」経路が存在しない。**
        /// </summary>
        [Fact]
        public void Exploit_LobbyWithdrawAndRefile_DrawsIdenticalU()
        {
            var p = Calibrated();
            WorldState s = M2Fixture.Create(777);
            s.Tick = new TickIndex(4);
            SetRevenueHistory(s, 1_000_000_000);

            var buf = new LedgerBuffer(); var ev = new EventBuffer();
            Assert.True(LobbyEngine.TryStart(s, p, LobbyEngine.KindRuling, 40, 0,
                                             new Money(50_000_000), 4, out EntityId id1, out _));
            LobbyCampaign c1 = s.LobbyCampaigns[s.LobbyCampaigns.Count - 1];
            Fx u1 = LobbyEngine.DrawSuccessU(s, in c1);
            Fx e1 = LobbyEngine.DrawExposeU(s, in c1);

            LobbyEngine.Step(s, p, buf, ev);                       // 1 ティック分だけ支出
            Assert.True(LobbyEngine.Cancel(s, p, id1, buf, ev));   // 中止（既支出分は戻らない）

            Assert.True(LobbyEngine.TryStart(s, p, LobbyEngine.KindRuling, 40, 0,
                                             new Money(90_000_000), 5, out EntityId id2, out _));
            LobbyCampaign c2 = s.LobbyCampaigns[s.LobbyCampaigns.Count - 1];
            Assert.NotEqual(id1, id2);                             // 別のキャンペーンである
            Assert.Equal(u1.Raw, LobbyEngine.DrawSuccessU(s, in c2).Raw);   // ★ u は前進しない
            Assert.Equal(e1.Raw, LobbyEngine.DrawExposeU(s, in c2).Raw);
        }

        [Fact]
        public void Exploit_SerialKeyedDraw_DetectsDeliberateViolation()
        {
            WorldState s = M2Fixture.Create(777);
            Fx first = PoliticsViolationFixture.SerialKeyedLobbyU(s, campaignSerial: 1);
            Fx second = PoliticsViolationFixture.SerialKeyedLobbyU(s, campaignSerial: 2);
            Assert.NotEqual(first.Raw, second.Raw);   // 通し番号なら前進する ＝ 検査に検出力がある
        }

        // ── 「規則」を「派生」で実装しないための検査（m3-auction の F-20 と同型）─────
        //
        // **上位が「規則」と定めたものを下位が「派生」で実装すると、上位の意図が消える。**
        // ∴ **規則を先に・無条件で固定する**。下記 3 本はいずれも
        // 「今たまたまそうなっている」ではなく「そうでなければ落ちる」形で書く。

        /// <summary>
        /// **LOB-4（明文規則）**: 選挙・世論・オークション形式・リザーブ係数 ρ・
        /// set-aside の発動閾値および規模・難易度パラメータは**ロビイングの対象にできない。**
        ///
        /// **禁止側を名前で固定する。** 実装が「種別コードは 1〜3」という<u>範囲</u>で書かれていると、
        /// **種別を 1 つ足して上限を広げた瞬間に LOB-4 が黙って破れる**（誰も落ちない）。
        /// ∴ 本検査は `LobbyEngine` の `Kind*` 定数を反射で列挙し、
        /// **禁止カテゴリを指す名前が 1 つも無いこと**と**総数が 3 であること**を固定する。
        /// </summary>
        [Fact]
        public void Lobby_LOB4_ForbiddenTargetsHaveNoSubjectKind()
        {
            var kinds = typeof(LobbyEngine)
                .GetFields(BindingFlags.Public | BindingFlags.Static)
                .Where(f => f.IsLiteral && f.FieldType == typeof(int) && f.Name.StartsWith("Kind", StringComparison.Ordinal))
                .ToArray();

            // 33 §5.1 LOB-2 が列挙する 3 つ。**これ以外の対象は存在してはならない。**
            Assert.Equal(3, kinds.Length);
            Assert.Equal(new[] { 1, 2, 3 },
                         kinds.Select(f => (int)f.GetRawConstantValue()!).OrderBy(v => v).ToArray());

            var hits = ScanForForbiddenSubjectKinds(typeof(LobbyEngine));
            Assert.True(hits.Count == 0,
                "LOB-4 違反: 禁止対象を指す種別コードが存在する: " + string.Join(", ", hits));

            // 列挙されていない種別は受理されない（範囲ではなく列挙で判定していること）
            WorldState s = M2Fixture.Create(55);
            SetRevenueHistory(s, 1_000_000_000);
            var p = Calibrated();
            foreach (int bad in new[] { -1, 0, 4, 5, 9, 99 })
            {
                Assert.False(LobbyEngine.IsTargetableSubjectKind(bad));
                Assert.False(LobbyEngine.TryStart(s, p, bad, 40, 0, new Money(10_000_000), 4, out _, out var r));
                Assert.Equal(LobbyRejectReason.InvalidSubjectKind, r);
            }
            foreach (int ok in new[] { 1, 2, 3 }) Assert.True(LobbyEngine.IsTargetableSubjectKind(ok));
        }

        /// <summary>
        /// LOB-4 の禁止列挙（33 §5.1 の逐語）を種別コードの**名前で**当てる。
        /// 実物と陽性対照の両方を同じ関数に通すため型を引数に取る。
        /// </summary>
        private static List<string> ScanForForbiddenSubjectKinds(Type t)
        {
            string[] forbidden =
            {
                "election", "poll", "opinion", "scandal", "regime",
                "auction", "format", "reserve", "rho", "setaside", "set_aside", "entrant",
                "difficulty",
            };
            var bad = new List<string>();
            foreach (FieldInfo f in t.GetFields(BindingFlags.Public | BindingFlags.Static))
            {
                if (!f.IsLiteral || f.FieldType != typeof(int)) continue;
                if (!f.Name.StartsWith("Kind", StringComparison.Ordinal)) continue;
                string n = f.Name.ToLowerInvariant();
                for (int i = 0; i < forbidden.Length; i++)
                    if (n.Contains(forbidden[i])) { bad.Add($"{t.Name}.{f.Name}"); break; }
            }
            return bad;
        }

        /// <summary>
        /// ★陽性対照★ —— LOB-4 の走査に検出力があることの証明。
        /// **「set-aside の発動閾値」を対象種別として足した実装**を同じ関数に通すと落ちる。
        /// これが無いと「違反 0 件」と「走査が壊れている」を区別できない。
        /// </summary>
        [Fact]
        public void Lobby_LOB4Check_DetectsDeliberateViolation()
        {
            var hits = ScanForForbiddenSubjectKinds(typeof(PoliticsViolationFixture.LobbyWithForbiddenTarget));
            Assert.True(hits.Count >= 1, "陽性対照が検出されなかった —— LOB-4 走査が機能していない");
            Assert.Contains(hits, h => h.Contains("SetAside"));
        }

        /// <summary>
        /// **PL-7（明文規則）**: 「レジーム X へ遷移せよ」というプレイヤー操作は**存在しない。**
        /// レジームを変えたければ**世論を通じて政権を変える**しかない（鎖 A）。
        ///
        /// 既存の `CommandSet_IsClosed_28` は**総数**しか見ないため、
        /// 「28 のうち 1 つを差し替える」形の違反を検出できない。**禁止操作を名前で固定する。**
        /// </summary>
        [Fact]
        public void Politics_PL7_NoCommandCanSetRegimeOrOpinion()
        {
            string[] forbidden = { "regime", "opinion", "poll", "election", "scandal" };
            var hits = typeof(WorldState).Assembly.GetTypes()
                .Where(t => typeof(ICommand).IsAssignableFrom(t) && t != typeof(ICommand))
                .Where(t => forbidden.Any(w => t.Name.ToLowerInvariant().Contains(w)))
                .Select(t => t.Name).ToArray();
            Assert.True(hits.Length == 0,
                "PL-7 違反: レジーム・世論を直接動かすコマンドが存在する: " + string.Join(", ", hits));
        }

        /// <summary>
        /// **LOB-8（明文規則）**: 効果は**分布のシフトのみ**であり、**結果を確定させない。**
        ///
        /// 構造で固定する —— `LobbyEffect` の公開 API は**すべて値を返す問い合わせ**であり、
        /// **`void`（＝ 状態を書いて終わる操作）を 1 つも持たない。**
        /// `void` が生えた時点で「効果が結果を書く」経路が開いたことになる。
        /// </summary>
        [Fact]
        public void Lobby_LOB8_EffectApiIsQueryOnly()
        {
            var voids = typeof(LobbyEffect)
                .GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly)
                .Where(m => m.ReturnType == typeof(void))
                .Select(m => m.Name).ToArray();
            Assert.True(voids.Length == 0,
                "LOB-8 違反: `LobbyEffect` に状態を書く操作がある: " + string.Join(", ", voids));

            // 返す量は「引く量」だけであり、裁定・審査の確定状態には触れない
            var names = typeof(LobbyEffect)
                .GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly)
                .Select(m => m.Name).OrderBy(n => n).ToArray();
            Assert.Equal(new[] { "MergerDelta", "RenewalRelief", "RulingDelta" }, names);
        }

        /// <summary>**LOB-6b**: 3 種の異種 ID が同一の `Lobby` ストリーム内で衝突しない。</summary>
        [Fact]
        public void Exploit_LobbyKeyNamespace_NoCollisionAcrossKinds()
        {
            WorldState s = M2Fixture.Create(3);
            var us = new List<long>();
            for (int kind = 1; kind <= 3; kind++)
            {
                var c = new LobbyCampaign { SubjectKind = kind, SubjectKey0 = 40, SubjectKey1 = 40 };
                us.Add(LobbyEngine.DrawSuccessU(s, in c).Raw);
                us.Add(LobbyEngine.DrawExposeU(s, in c).Raw);
            }
            Assert.Equal(us.Count, us.Distinct().Count());
        }

        /// <summary>
        /// **LOB-6（p_max ＝ 0.60）**: 「金を積めば必ず通る」形になっていないこと。
        /// 予算を 10^12 倍しても p_success は `p_max × (D/4)^0.5 × align` を超えない。
        /// </summary>
        [Fact]
        public void Exploit_UnlimitedBudget_CannotMakeLobbyCertain()
        {
            var p = Calibrated();
            var lRef = new Money(1_000_000);
            Fx huge = LobbyEngine.SuccessProbability(new Money(1_000_000_000_000L), lRef, 6, Regime.IND, p);
            Fx ceiling = Fx.Mul(Fx.Mul(p.LobbyPMax, LobbyEngine.DurationFactor(6, p), Rounding.Nearest),
                                p.LobbyAlign[(int)Regime.IND], Rounding.Nearest);
            Assert.True(huge <= ceiling);
            Assert.True(huge < Fx.One);
            Assert.InRange(ToD(huge), 0.84, 0.85);   // 0.60 × 1.2247 × 1.15 = 0.845
            // 逓減していること（2 倍積んでも 2 倍にならない）
            Fx small = LobbyEngine.SuccessProbability(new Money(1_000_000), lRef, 6, Regime.IND, p);
            Fx twice = LobbyEngine.SuccessProbability(new Money(2_000_000), lRef, 6, Regime.IND, p);
            Assert.True(twice < small + small);
        }

        /// <summary>**C-S9-i**: L &lt; L_min のキャンペーンは開始できない（33 §5.5）。</summary>
        [Fact]
        public void Exploit_BelowMinBudget_IsRejected()
        {
            var p = Calibrated();
            WorldState s = M2Fixture.Create(9);
            SetRevenueHistory(s, 1_000_000_000);
            Money floor = LobbyEngine.MinBudget(p.DeltaVFlipByKind[1]!.Value, 4, p);
            Assert.False(LobbyEngine.TryStart(s, p, 1, 40, 0, new Money(floor.Raw - 1), 4, out _, out var r));
            Assert.Equal(LobbyRejectReason.BelowMinBudget, r);
            Assert.True(LobbyEngine.TryStart(s, p, 1, 40, 0, floor, 4, out _, out var r2));
            Assert.Equal(LobbyRejectReason.None, r2);
            // C-S9-i の不等式そのもの: L_min × (1 + r_max × D/4) ≥ ΔV_flip
            Fx factor = Fx.One + Fx.Mul(p.RMax, PoliticsNumerics.Ratio(4, 4), Rounding.Nearest);
            Assert.True(Fx.MulToMoney(floor, factor, Rounding.Floor) >= p.DeltaVFlipByKind[1]!.Value);
        }

        /// <summary>**出荷既定では較正が無いためロビイングは起票できない**（「金を積めば通る」経路を開かない）。</summary>
        [Fact]
        public void Exploit_UncalibratedLobby_CannotStart()
        {
            var p = PoliticsParams.Default();
            Assert.False(p.LobbyCalibrated);
            WorldState s = M2Fixture.Create(9);
            Assert.False(LobbyEngine.TryStart(s, p, 1, 40, 0, new Money(long.MaxValue / 4), 4, out _, out var r));
            Assert.Equal(LobbyRejectReason.NotCalibrated, r);
        }

        /// <summary>**LOB-12**: 同時並行 1 本・累積レート 2 本/周期。</summary>
        [Fact]
        public void Exploit_LobbyCampaignLimits_LOB12()
        {
            var p = Calibrated();
            WorldState s = M2Fixture.Create(11);
            SetRevenueHistory(s, 1_000_000_000);
            Money b = LobbyEngine.MinBudget(p.DeltaVFlipByKind[1]!.Value, 2, p);

            Assert.True(LobbyEngine.TryStart(s, p, 1, 40, 0, b, 2, out _, out _));
            Assert.False(LobbyEngine.TryStart(s, p, 1, 60, 0, b, 2, out _, out var r));
            Assert.Equal(LobbyRejectReason.ConcurrentLimit, r);          // 同時 1 本

            var buf = new LedgerBuffer(); var ev = new EventBuffer();
            LobbyEngine.Step(s, p, buf, ev); LobbyEngine.Step(s, p, buf, ev);   // 2 ティックで完了
            Assert.True(LobbyEngine.TryStart(s, p, 1, 60, 0, b, 2, out _, out _));   // 2 本目は可
            LobbyEngine.Step(s, p, buf, ev); LobbyEngine.Step(s, p, buf, ev);
            Assert.False(LobbyEngine.TryStart(s, p, 1, 80, 0, b, 2, out _, out var r3));
            Assert.Equal(LobbyRejectReason.PerCycleLimit, r3);           // 周期あたり 2 本
        }

        /// <summary>
        /// **LOB-3 / 33 §0.5 #1 / X-5**: 期間按分は各ティック切り捨て・残余は最終ティック。
        /// **総和は L に厳密一致する。**（D で割り切れない予算を全て試す）
        /// </summary>
        [Fact]
        public void Lobby_InstallmentsSumExactlyToBudget()
        {
            var p = Calibrated();
            for (int d = p.LobbyMinDuration; d <= p.LobbyMaxDuration; d++)
            for (long extra = 0; extra < d; extra++)
            {
                var c = new LobbyCampaign { Budget = new Money(1_000_000 * d + extra), Duration = d };
                Money paid = Money.Zero;
                int ticks = 0;
                while (!LobbyEngine.IsFinished(c) && ticks < 20)
                {
                    Money inst = LobbyEngine.Installment(in c);
                    Assert.True(inst.Raw >= 0);
                    c.Spent += inst; paid += inst; ticks++;
                }
                Assert.Equal(c.Budget.Raw, paid.Raw);      // X-5: 総和保存
                Assert.Equal(d, ticks);                    // 期間 D で完了する
            }
        }

        /// <summary>**LOB-3**: 中止しても既支出分は戻らない（返金の仕訳が 1 本も出ない）。</summary>
        [Fact]
        public void Lobby_CancelDoesNotRefund()
        {
            var p = Calibrated();
            WorldState s = M2Fixture.Create(21);
            s.Tick = new TickIndex(4);
            SetRevenueHistory(s, 1_000_000_000);
            var buf = new LedgerBuffer(); var ev = new EventBuffer();
            Money b = LobbyEngine.MinBudget(p.DeltaVFlipByKind[1]!.Value, 4, p);
            Assert.True(LobbyEngine.TryStart(s, p, 1, 40, 0, b, 4, out EntityId id, out _));
            LobbyEngine.Step(s, p, buf, ev);

            Money outflow = Money.Zero;
            for (int i = 0; i < buf.Count; i++)
            {
                JournalEntry e = buf.At(i);
                if (e.Account == Account.P16_LobbyingExpense) outflow += e.Amount;
            }
            Assert.True(outflow.Raw > 0);

            LobbyEngine.Cancel(s, p, id, buf, ev);
            Money after = Money.Zero;
            for (int i = 0; i < buf.Count; i++)
            {
                JournalEntry e = buf.At(i);
                if (e.Account == Account.P16_LobbyingExpense) after += e.Amount;
            }
            Assert.Equal(outflow.Raw, after.Raw);          // 追加の S9 も返金も発生しない
        }

        /// <summary>**LOB-10**: 発覚時の 4 点（課徴金 L×2.0 ／ SCANDAL +0.15 ／ 効果取消 ／ 遵法フラグ 8 ティック）。</summary>
        [Fact]
        public void Lobby_Exposure_AppliesAllFourPenalties()
        {
            var p = Calibrated();
            p.ExposeCap = Fx.One;                       // 必ず発覚させる（χ×… ≥ 1）
            p.ExposeBase = Fx.One;
            WorldState s = M2Fixture.Create(31);
            s.Tick = new TickIndex(6);
            SetRevenueHistory(s, 1_000_000_000);
            Fx scandal0 = s.Scandal;
            var buf = new LedgerBuffer(); var ev = new EventBuffer();
            Money b = LobbyEngine.MinBudget(p.DeltaVFlipByKind[1]!.Value, 2, p);
            Assert.True(LobbyEngine.TryStart(s, p, 1, 40, 0, b, 2, out EntityId id, out _));
            LobbyEngine.Step(s, p, buf, ev);
            LobbyEngine.Step(s, p, buf, ev);

            LobbyCampaign c = s.LobbyCampaigns[0];
            Assert.True(c.Exposed);
            Money fine = Money.Zero;
            for (int i = 0; i < buf.Count; i++)
                if (buf.At(i).Account == Account.P15_FinesAndFees) fine += buf.At(i).Amount;
            Assert.Equal(b.Raw * 2, fine.Raw);                                   // ① L × 2.0
            Assert.True(s.Scandal > scandal0);                                   // ② SCANDAL +0.15
            Assert.Equal(Fx.Zero.Raw, LobbyEffect.RulingDelta(s, new TickIndex(40), p).Raw);  // ③ 効果取消
            Assert.Equal(s.Tick.Value + p.ComplianceFlagTicks, s.ComplianceFlagUntil.Value);  // ④ 8 ティック
            Assert.Contains(ev.Items, e => e is LobbyExposed);                   // LOB-11: 公開情報
            Assert.Equal(1, s.ScoreAcc.LobbyExposedCount);
        }

        /// <summary>**LOB-8**: 効果は分布のシフトのみ。ℓ は上限 0.20（裁定）／0.15（審査）を超えない。</summary>
        [Fact]
        public void Lobby_EffectIsBoundedShift_LOB8()
        {
            var p = Calibrated();
            p.ExposeCap = Fx.Zero;                       // 発覚させない
            WorldState s = M2Fixture.Create(41);
            s.Tick = new TickIndex(6);
            SetRevenueHistory(s, 1_000_000_000);
            var buf = new LedgerBuffer(); var ev = new EventBuffer();
            Money b = new Money(10_000_000_000L);        // 極端に大きな予算
            Assert.True(LobbyEngine.TryStart(s, p, 1, 40, 0, b, 6, out _, out _));
            for (int i = 0; i < 6; i++) LobbyEngine.Step(s, p, buf, ev);

            Fx d = LobbyEffect.RulingDelta(s, new TickIndex(40), p);
            Assert.True(d <= p.LRulingCap, "ℓ_ruling が 0.20 を超えた");
            // 審査側も同様に上限内（成功していれば正・していなければ 0）
            Assert.True(LobbyEffect.MergerDelta(s, new EntityId(2), new TickIndex(6), p) <= p.LMergerCap);
        }

        // ══════════════════════════════════════════════════════════════════════
        // D. 非開示（FR-505・LOB-5・LOB-7・CHK-15）
        // ══════════════════════════════════════════════════════════════════════

        /// <summary>
        /// **CHK-15 の事象経路**。`C10_GameEvent_CarriesNoNonDisclosureValue` は
        /// **`[NonDisclosure]` 標識の付いたメンバしか見ない**ため、`Fx` の裸の値として
        /// `p_success` を載せた事象は**その検査を通ってしまう。**
        /// ∴ **量の名前で検査する。**
        /// </summary>
        [Fact]
        public void NonDisclosure_NoEventCarriesForbiddenQuantity()
        {
            var hits = ScanEventsForForbiddenNames(typeof(WorldState).Assembly);
            Assert.True(hits.Count == 0, "非開示量を載せた事象: " + string.Join("; ", hits));
        }

        /// <summary>★陽性対照★ —— 上の走査が機能していることの証明。</summary>
        [Fact]
        public void NonDisclosure_EventScan_DetectsDeliberateViolation()
        {
            var hits = ScanEventsForForbiddenNames(typeof(M3PoliticsTests).Assembly);
            Assert.True(hits.Count >= 1, "陽性対照が検出されなかった —— 非開示走査が機能していない");
            Assert.Contains(hits, h => h.Contains(nameof(PoliticsViolationFixture)));
        }

        private static List<string> ScanEventsForForbiddenNames(Assembly asm)
        {
            string[] substrings =
            {
                "psuccess", "pexpose", "successprob", "exposeprob",
                "uelection", "ulobby", "uexpose", "uruling", "umerger", "ustrike",
                "adversity", "lruling", "lmerger", "lobbydelta",
                // オークション側の非開示量（`33` §3.7c・AUC-34／AUC-39）。m3-auction と調整のうえ追加。
                // **`Bid`・`Reserve` は入れない** —— `BidAccepted`・`AuctionAnnounced.ReserveOpen` は
                // AUC-40／AUC-1 が**公開を明示的に要求**しており、丸ごと禁止にすると誤検出になる。
                "privatevalue", "bidcapacity",
            };
            string[] exact = { "a", "u", "c1", "c2", "c3", "ell", "delta", "effectdelta" };
            var bad = new List<string>();
            foreach (Type t in asm.GetTypes())
            {
                if (!typeof(GameEvent).IsAssignableFrom(t) || t == typeof(GameEvent)) continue;
                foreach (PropertyInfo pi in t.GetProperties(BindingFlags.Public | BindingFlags.Instance))
                {
                    string n = pi.Name.ToLowerInvariant();
                    bool hit = false;
                    for (int i = 0; i < substrings.Length && !hit; i++) if (n.Contains(substrings[i])) hit = true;
                    for (int i = 0; i < exact.Length && !hit; i++) if (n == exact[i]) hit = true;
                    if (hit) bad.Add($"{t.FullName}.{pi.Name}");
                }
            }
            return bad;
        }

        /// <summary>LOB-5: `p_success` は `[NonDisclosure]` として宣言されていること。</summary>
        [Fact]
        public void NonDisclosure_PSuccessFieldIsMarked()
        {
            FieldInfo f = typeof(LobbyCampaign).GetField(nameof(LobbyCampaign.PSuccess))!;
            Assert.NotNull(f.GetCustomAttribute<NonDisclosureAttribute>());
        }

        /// <summary>
        /// **LOB-5**: ロビイングの**成否そのものを事象にしない**
        /// （成否 1 ビットが漏れると予算を振って p_success を二分探索できる）。
        /// 発行される事象は起票・中止・定性シグナル・発覚・遵法フラグ・SCANDAL に限る。
        /// </summary>
        [Fact]
        public void NonDisclosure_NoEventRevealsLobbySuccess()
        {
            string[] allowed =
            {
                nameof(LobbyCampaignStarted), nameof(LobbyCampaignCancelled), nameof(LobbySignalDisclosed),
                nameof(LobbyExposed), nameof(ComplianceFlagged), nameof(ScandalRaised),
                nameof(LobbyCampaignDiscardedUncalibrated),
            };
            var lobbyEvents = typeof(WorldState).Assembly.GetTypes()
                .Where(t => typeof(GameEvent).IsAssignableFrom(t) && t != typeof(GameEvent))
                .Where(t => t.Name.StartsWith("Lobby", StringComparison.Ordinal))
                .Select(t => t.Name).ToArray();
            foreach (string n in lobbyEvents) Assert.Contains(n, allowed);
        }

        /// <summary>**LOB-7**: 定性シグナルは 3 段階（2 ビット未満）しか漏らさない。</summary>
        [Fact]
        public void NonDisclosure_QualitativeSignalHasExactlyThreeLevels()
        {
            var p = PoliticsParams.Default();
            var levels = new HashSet<int>();
            for (int i = 0; i <= 100; i++)
                levels.Add(LobbyEngine.QuantizeSignal(PoliticsNumerics.Ratio(i, 100), p));
            Assert.Equal(3, levels.Count);
            Assert.Equal(0, LobbyEngine.QuantizeSignal(Fx.Zero, p));
            Assert.Equal(2, LobbyEngine.QuantizeSignal(Fx.One, p));
        }

        // ══════════════════════════════════════════════════════════════════════
        // E. ブラックアウト（事象④）
        // ══════════════════════════════════════════════════════════════════════

        [Fact]
        public void Blackout_ElectionContribution_IsPhases_8_9_10_18_19_0()
        {
            var set = new bool[Dim.BlackoutLen];
            ElectionBlackout.SteadyStatePhases(set);
            var expected = new[] { 0, 8, 9, 10, 18, 19 };
            for (int ph = 0; ph < Dim.BlackoutLen; ph++)
                Assert.Equal(expected.Contains(ph), set[ph]);
        }

        /// <summary>**FR-847**: 事象④は準備ウィンドウ [11, 17] と 1 ティックも重ならない。</summary>
        [Fact]
        public void Blackout_ElectionDoesNotTouchPreparationWindow()
        {
            var set = new bool[Dim.BlackoutLen];
            ElectionBlackout.SteadyStatePhases(set);
            for (int ph = 11; ph <= 17; ph++) Assert.False(set[ph], $"phase {ph} が塞がれている");
        }

        // **判定関数は `Carrier.Verification.VerifyPolitics` に一本化する。**
        // テスト側に同じ判定を書くと、**常設側とテスト側で意味がずれても誰も落ちない**
        // （「規則を派生で実装しない」と同じ理由。§4.4）。以下は別名の薄い委譲のみ。
        private const int FreeRunRequired = VerifyPolitics.FreeRunRequired;

        private static int LongestFreeRunInPreparationWindow(bool[] set)
            => VerifyPolitics.LongestFreeRunInPreparationWindow(set);

        private static int LongestFreeRunCircular(bool[] set)
            => VerifyPolitics.LongestFreeRunCircular(set);

        [Fact]
        public void Blackout_FR847_PreparationWindowKeepsSixFreeTicks_OverFortyTicks()
        {
            for (int t = 0; t < 40; t++)
            {
                WorldState s = M2Fixture.Create(200 + t);
                s.Tick = new TickIndex(t);
                s.Phase = new Phase(t % Dim.BlackoutLen);
                var (next, _, _) = M2Fixture.Step(s);

                int free = LongestFreeRunInPreparationWindow(next.BlackoutSet);
                Assert.True(free >= FreeRunRequired,
                    $"t={t}: 準備ウィンドウの連続フリー区間が {free} ティックしかない（N={FreeRunRequired}）");
                Assert.Equal(7, free);          // 事象③④のみ ⇒ phase 11〜17 の 7 連続（余裕 1）
                Assert.True(LongestFreeRunCircular(next.BlackoutSet) >= FreeRunRequired);

                for (int ph = 11; ph <= 17; ph++)
                    Assert.False(next.BlackoutSet[ph], $"t={t}: phase {ph} が塞がれている（FR-847）");
            }
        }

        /// <summary>臨時オークション（phase 6）が予告中でも自由期間は保たれる（最悪ケース）。</summary>
        [Fact]
        public void Blackout_FR847_HoldsWhenExtraordinaryAuctionIsPending()
        {
            WorldState s = M2Fixture.Create(301);
            s.Tick = new TickIndex(25);
            for (int b = 0; b < Dim.Bands; b++) s.ExtraordinaryPending[b] = true;
            // 告知した後の決済の周期だけ塞ぐ（AUC-17e）。告知済みのロットを置く
            for (int b = 0; b < Dim.Bands; b++) s.ActiveLots.Add(new Lot { Band = b, PoolKind = PoolKind.Normal });
            var (next, _, _) = M2Fixture.Step(s);
            Assert.True(next.BlackoutSet[5] && next.BlackoutSet[6] && next.BlackoutSet[7]);   // 事象③ 臨時
            Assert.Equal(7, LongestFreeRunInPreparationWindow(next.BlackoutSet));
        }

        /// <summary>
        /// ★陽性対照★ —— 事象①（規制裁定）が `T14_Blackout` へ実際に結線されていること。
        /// `Politics.RegulatoryBlackout.Contribute` 呼び出し行を消すとこの検査は落ちる
        /// （`s.RulingActive` 単体は他のどの経路からも `BlackoutSet` へ寄与しない）。
        /// </summary>
        [Fact]
        public void Blackout_T14Wiring_RegulatoryEventContributes()
        {
            WorldState s = M2Fixture.Create(301);
            s.Tick = new TickIndex(0);
            // 確定は t=2（今ティックでは未確定 ⇒ T8 の ResolveDue で除去されず T14 まで残る）。
            s.RulingActive.Add(new RulingCase { Id = new EntityId(9201), SlotTick = new TickIndex(2) });

            var (next, _, _) = M2Fixture.Step(s);

            Assert.True(next.BlackoutSet[1] && next.BlackoutSet[2] && next.BlackoutSet[3]);
            for (int ph = 4; ph <= 17; ph++) Assert.False(next.BlackoutSet[ph], $"phase {ph}");
        }

        /// <summary>
        /// ★陽性対照★ —— 事象②（独禁審査の結果）が `T14_Blackout` へ実際に結線されていること。
        /// `Politics.AntitrustBlackout.Contribute` 呼び出し行を消すとこの検査は落ちる。
        /// </summary>
        [Fact]
        public void Blackout_T14Wiring_AntitrustEventContributes()
        {
            WorldState s = M2Fixture.Create(301);
            s.Tick = new TickIndex(0);
            EntityId target = s.CompaniesArr[1].Id;
            var mc = new MergerCase
            {
                Id = new EntityId(9202), Target = target, ApplyTick = new TickIndex(0),
                State = MergerState.Filed,
            };
            TickIndex resolveAt = Antitrust.ResolveTick(s, in mc, in PresenceRule.Default);
            Assert.True(resolveAt.Value > s.Tick.Value, "この検査は確定が未来であることを前提とする");
            s.MergerPending.Add(mc);

            var (next, _, _) = M2Fixture.Step(s);

            int lo = (resolveAt.Value - 1 + Dim.BlackoutLen) % Dim.BlackoutLen;
            int hi = (resolveAt.Value + 1) % Dim.BlackoutLen;
            Assert.True(next.BlackoutSet[lo] && next.BlackoutSet[resolveAt.Value % Dim.BlackoutLen]
                        && next.BlackoutSet[hi]);
            for (int ph = 11; ph <= 17; ph++) Assert.False(next.BlackoutSet[ph], $"phase {ph}");
        }

        /// <summary>
        /// ★陽性対照★ —— 事象⑤（技術世代交代の告知）が `T14_Blackout` へ実際に結線されていること。
        /// `Politics.GenerationBlackout.Contribute` 呼び出し行を消すとこの検査は落ちる。
        /// </summary>
        [Fact]
        public void Blackout_T14Wiring_GenerationEventContributes()
        {
            WorldState s = M2Fixture.Create(301);
            s.Tick = new TickIndex(0);
            s.GenAnnTick[1] = new TickIndex(8);   // 先読み地平（0〜19）内・準備ウィンドウの外

            var (next, _, _) = M2Fixture.Step(s);

            Assert.True(next.BlackoutSet[7] && next.BlackoutSet[8] && next.BlackoutSet[9]);
            for (int ph = 11; ph <= 17; ph++) Assert.False(next.BlackoutSet[ph], $"phase {ph}");
        }

        [Fact]
        public void Blackout_FR847Check_DetectsDeliberateViolation()
        {
            var bad0 = new bool[Dim.BlackoutLen];
            PoliticsViolationFixture.InvertedBlackoutMask(bad0, new TickIndex(0));
            Assert.Equal(0, LongestFreeRunInPreparationWindow(bad0));
            Assert.True(LongestFreeRunInPreparationWindow(bad0) < FreeRunRequired);

            var bad10 = new bool[Dim.BlackoutLen];
            PoliticsViolationFixture.InvertedBlackoutMask(bad10, new TickIndex(10));
            Assert.NotEqual(LongestFreeRunInPreparationWindow(bad0),
                            LongestFreeRunInPreparationWindow(bad10));

            var good = new bool[Dim.BlackoutLen];
            ElectionBlackout.Contribute(good, new TickIndex(0), PoliticsParams.Default());
            AuctionBlackout.Contribute(good, M2Fixture.Create(1));
            Assert.Equal(7, LongestFreeRunInPreparationWindow(good));
        }

        [Fact]
        public void Verification_FR847_StandingCheck_DetectsDeliberateViolation()
        {
            // 準備ウィンドウを塞いだ状態を作る（M1 の暫定実装が実際にこうなっていた）
            WorldState s = M2Fixture.Create(401);
            s.Tick = new TickIndex(25);
            for (int ph = 11; ph <= 17; ph++) s.BlackoutSet[ph] = true;

            var r = new VerifyResult();
            VerifyPolitics.Run(new TickCtx { S = s }, r);
            Assert.False(r.Ok, "陽性対照が検出されなかった —— FR-847 常設検査が機能していない");
            Assert.Equal(7, r.Violations.Count(v => v.Id == "FR-847"));

            // ★ここが重要★ **FR-848 は 1 件も出ない。**
            // 周期の他所（phase 18, 19, 0〜10 の 13 連続）に自由区間が残るためである。
            // ∴ **「N 連続がどこかにあること」だけを見る検査では、M1 の欠陥は捕まらなかった。**
            // 実際に守らなければならないのは
            // 「**自由区間が準備ウィンドウの内側に収まっていること**」（contracts/blackout-window §1.3）であり、
            // 位相を名指しする FR-847 の検査だけがそれを固定する。
            Assert.DoesNotContain(r.Violations, v => v.Id == "FR-848");

            // FR-848 の側にも検出力があることを別の構成で示す（自由区間を 3 連続まで削る）
            WordBlockAllButThree(s.BlackoutSet);
            var r848 = new VerifyResult();
            VerifyPolitics.Run(new TickCtx { S = s }, r848);
            Assert.Contains(r848.Violations, v => v.Id == "FR-848");

            // 正常な集合では 1 件も出ない
            WorldState good = M2Fixture.Create(402);
            good.Tick = new TickIndex(25);
            var (next, _, _) = M2Fixture.Step(good);
            var r2 = new VerifyResult();
            VerifyPolitics.Run(new TickCtx { S = next }, r2);
            Assert.True(r2.Ok, "正常な集合で違反が出た: " + r2);
        }

        /// <summary>自由区間を 3 連続だけ残して全て塞ぐ（FR-848 の検出力を示すための構成）。</summary>
        private static void WordBlockAllButThree(bool[] set)
        {
            for (int ph = 0; ph < Dim.BlackoutLen; ph++) set[ph] = true;
            set[0] = false; set[1] = false; set[2] = false;
        }

        [Fact]
        public void Verification_FR847_ExemptsPlayerInitiatedMergerReview_BL5()
        {
            WorldState s = M2Fixture.Create(403);
            s.Tick = new TickIndex(25);

            // 準備ウィンドウ内の 1 位相だけを塞ぐ ⇒ 免除が無ければ FR-847 が立つ
            s.BlackoutSet[14] = true;
            var r1 = new VerifyResult();
            VerifyPolitics.Run(new TickCtx { S = s }, r1);
            Assert.Contains(r1.Violations, v => v.Id == "FR-847");

            s.MergerPending.Add(new MergerCase
            {
                Id = new EntityId(9001),
                Target = new EntityId(2),
                ApplyTick = new TickIndex(10),
                State = MergerState.UnderReview,
            });
            var r2 = new VerifyResult();
            VerifyPolitics.Run(new TickCtx { S = s }, r2);
            Assert.True(r2.Ok, "BL-5 規定 2 の免除が効いていない: " + r2);
        }

        [Fact]
        public void Verification_FR847_ExemptsEntireReviewHorizon_NotJustEndpoints()
        {
            // 申請 t = 10 ⇒ 確定は t ∈ {12, 13, 14}、ブラックアウトは ±1 ⇒ phase 11〜15
            foreach (int resolveTick in new[] { 12, 13, 14 })
            {
                WorldState s = M2Fixture.Create(404);
                s.Tick = new TickIndex(25);
                int phase = resolveTick % Dim.BlackoutLen;
                s.BlackoutSet[phase] = true;

                var noExempt = new VerifyResult();
                VerifyPolitics.Run(new TickCtx { S = s }, noExempt);
                Assert.Contains(noExempt.Violations, v => v.Id == "FR-847");   // 免除が無ければ立つ

                s.MergerPending.Add(new MergerCase
                {
                    Id = new EntityId(9100 + resolveTick),
                    Target = new EntityId(2),
                    ApplyTick = new TickIndex(10),
                    State = MergerState.Filed,
                });
                var withExempt = new VerifyResult();
                VerifyPolitics.Run(new TickCtx { S = s }, withExempt);
                Assert.True(withExempt.Ok,
                    $"確定 t={resolveTick}（申請+{resolveTick - 10}）が免除されていない: " + withExempt);
            }
        }

        /// <summary>PL-1a: cycle 0 の phase 9 は開かないため、t ＝ 0 の地平では {8,9,10} が立たない。</summary>
        [Fact]
        public void Blackout_SkipsCycle0Phase9()
        {
            var p = PoliticsParams.Default();
            var set = new bool[Dim.BlackoutLen];
            ElectionBlackout.Contribute(set, new TickIndex(0), p);
            Assert.False(set[8]); Assert.False(set[9]); Assert.False(set[10]);
            Assert.True(set[18]); Assert.True(set[19]); Assert.True(set[0]);
        }

        // ══════════════════════════════════════════════════════════════════════
        // F. ティック統合（T6・T8）
        // ══════════════════════════════════════════════════════════════════════

        /// <summary>
        /// T6 の「採取 → 上書き」により、**同段に残る M1 暫定コードの効果が完全に打ち消される**こと。
        /// SCANDAL は条文どおり ×0.85 になり、暫定コードの ×0.96875 は残らない。
        /// </summary>
        [Fact]
        public void Tick_T6_OverwritesPlaceholder_ScandalDecayIs085()
        {
            WorldState s = M2Fixture.Create(101);
            s.Scandal = Fx.One;
            var (next, _, _) = M2Fixture.Step(s);
            Assert.InRange(ToD(next.Scandal), 0.84999, 0.85001);
        }

        /// <summary>PL-9: 移行進捗は 0 → 4 に**単調増加**する（暫定コードのデクリメントが効かない）。</summary>
        [Fact]
        public void Tick_T6_RegimeProgressIncrementsToFour()
        {
            WorldState s = M2Fixture.Create(102);
            s.RegimeTransitionProgress = 0;
            for (int i = 1; i <= 6; i++)
            {
                var (next, _, _) = M2Fixture.Step(s);
                s = next;
                Assert.Equal(i < 4 ? i : 4, s.RegimeTransitionProgress);
            }
        }

        /// <summary>T8: t ＝ 19 で選挙が走り、**得票率が公開される**（PL-5）。</summary>
        [Fact]
        public void Tick_T8_ElectionRunsAtTick19_AndPublishesPoll()
        {
            WorldState s = M2Fixture.Create(103);
            s.Tick = new TickIndex(18);
            var (afterNoElection, _, ctx18) = M2Fixture.Step(s);
            Assert.DoesNotContain(ctx18.Ev.Items, e => e is PollPublished);

            var (after19, _, ctx19) = M2Fixture.Step(afterNoElection);
            Assert.Contains(ctx19.Ev.Items, e => e is PollPublished);
            Assert.Equal(1, after19.ElectionIndex);
            Assert.True(ctx19.Ev.Items.Any(e => e is RegimeChanged) ||
                        ctx19.Ev.Items.Any(e => e is RegimeRetained));
        }

        /// <summary>
        /// **偵察ロード耐性の統合検査**: 同じセーブから、選挙前ティックに**まったく違う行動**を取っても、
        /// 選挙で引かれる u は同じである。∴ 「選挙前に行動を変えて当選者を振り直す」経路が無い。
        /// （変わりうるのは得票率 v ＝ 分布だけであり、それには**実際の支出**が要る。）
        /// </summary>
        [Fact]
        public void Exploit_ReconLoad_CannotRerollElectionWinner()
        {
            WorldState save = M2Fixture.Create(104);
            save.Tick = new TickIndex(18);

            WorldState a = save.Clone();
            var (a19, _, _) = M2Fixture.Step(a);

            WorldState b = save.Clone();
            for (int m = 0; m < Dim.Markets; m++)          // 別行動: 全マーケットで値下げ
            for (int seg = 0; seg < Dim.Segments; seg++)
                b.P[WorldState.IdxCMS(0, m, seg)] = new Money(1);
            b.ElectionIndex = 6;                           // 鍵インデックス群も動かす（D-M3P-11）
            b.LobbyIndex = 4;
            var (b19, _, _) = M2Fixture.Step(b);

            Assert.Equal(ElectionEngine.DrawU(a19, new TickIndex(19)).Raw,
                         ElectionEngine.DrawU(b19, new TickIndex(19)).Raw);
        }

        /// <summary>
        /// **PL-3 が偵察ロードを封じることの統合検査**: 選挙 1 ティック前に料金を下げても、
        /// 世論は α ＝ 0.25 の分しか動かない（目標値との差の 25% まで）。
        /// </summary>
        [Fact]
        public void Exploit_LastMinutePriceCut_MovesOpinionByAtMostAlpha()
        {
            var p = Calibrated();
            Fx before = PoliticsNumerics.Ratio(80, 100);
            Fx target = Fx.Zero;                                   // 極端に有利な目標値を与えても
            Fx after = OpinionModel.Relax(before, target, p);
            Fx moved = before - after;
            Fx bound = Fx.Mul(p.AlphaOpinion, before - target, Rounding.Nearest);
            Assert.True(moved <= bound + new Fx(2));
            Assert.True(after > PoliticsNumerics.Ratio(59, 100));   // 1 ティックでは 0.6 を割らない
        }
    }

    /// <summary>
    /// 検査の陽性対照。**これは意図的な違反であり `Carrier.Core` には存在しない。**
    /// テストアセンブリ内に隔離されており、製品コードから参照されない。
    /// </summary>
    public static class PoliticsViolationFixture
    {
        /// <summary>
        /// 禁止形: **PL-12 規律 1 が名指しで禁じた「キャンペーン通し番号」による鍵付け。**
        /// 中止 → 再起票のたびに前進するため、**再抽選の手段そのものになる。**
        /// </summary>
        public static Fx SerialKeyedLobbyU(WorldState s, long campaignSerial)
            => Rng.ToUnitFx(Rng.Draw((ulong)s.MasterSeed, StreamId.Lobby, campaignSerial, 0, 0, 0, 0));

        /// <summary>
        /// 禁止形: **`#61 election_index` を鍵に入れる。**
        /// `contracts/rng-keys` §1.3 #1 の key0 は**絶対ティック**でなければならない。
        /// index はプレイヤーの行動で前進しうるため、PL-12 規律 1 に抵触する。
        /// </summary>
        public static Fx IndexKeyedElectionU(WorldState s)
            => Rng.ToUnitFx(Rng.Draw((ulong)s.MasterSeed, StreamId.Election, s.ElectionIndex, 0, 0, 0, 0));

        /// <summary>
        /// 禁止形: **LOB-4 が名指しで禁じた対象（set-aside の発動閾値）を種別コードとして足す。**
        /// 範囲検査（`1 ≤ kind ≤ 3` → `≤ 4`）で書かれていると、**これを足しても誰も落ちない。**
        /// </summary>
        public static class LobbyWithForbiddenTarget
        {
            public const int KindRuling = 1;
            public const int KindMergerReview = 2;
            public const int KindLicenseRenewal = 3;
            /// <summary>FR-513〜515 の外部係留を空文化する対象。**存在してはならない。**</summary>
            public const int KindSetAsideThreshold = 4;
        }

        /// <summary>
        /// 禁止形: **M1 の暫定ブラックアウト実装**。
        /// `set[i] = ph >= 11 && ph <= 18`（**代入**・添字は「now からの相対位置」）であり、
        /// **FR-847 が保証したいフリー区間（phase 11〜17）の逆**を塞ぐ。
        /// **`now` に依存して壊れ方が変わる**ため、単一のティックだけを見る検査では見逃されうる。
        /// </summary>
        public static void InvertedBlackoutMask(bool[] set, TickIndex now)
        {
            for (int i = 0; i < Dim.BlackoutLen; i++)
            {
                int ph = (now.Value + i) % Dim.BlackoutLen;
                set[i] = ph >= 11 && ph <= 18;
            }
        }

        /// <summary>禁止形: 慣性なし（α ＝ 1.0）。単一ティックで世論が反転する。</summary>
        public static PoliticsParams NoInertiaParams()
        {
            var p = PoliticsParams.Default();
            p.AlphaOpinion = Fx.One;
            return p;
        }

        /// <summary>禁止形: **`p_success` を事象に載せる**（LOB-5・FR-505 違反）。</summary>
        public sealed record LeakyLobbyEvent(EntityId Campaign, Fx PSuccess) : GameEvent;
    }
}
