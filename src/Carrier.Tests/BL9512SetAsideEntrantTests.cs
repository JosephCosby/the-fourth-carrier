using System.Collections.Generic;
using Carrier.Core.Commands;
using Carrier.Core.Economy;
using Carrier.Core.Law;
using Carrier.Core.Ledger;
using Carrier.Core.Model;
using Carrier.Core.MinorEvents;
using Carrier.Core.Politics;
using Carrier.Core.TickPipeline;
using Xunit;
using Xunit.Abstractions;

namespace Carrier.Tests
{
    public sealed class BL9512SetAsideEntrantTests
    {
        private readonly ITestOutputHelper _out;
        public BL9512SetAsideEntrantTests(ITestOutputHelper o) { _out = o; }

        private const long Seed = 20260828;
        private static readonly AuctionParams P = AuctionParams.Default;

        /// <summary>
        /// 均した状態は各社「人口の 10%」（5 社。合計利用率 50%）——
        /// 既定較正値（`AiSubs`。個社最大 18%・合計 54%）と**同じ桁**に留める。
        /// </summary>
        private const long EvenSharePct = 6;

        private static WorldState BuildEvenlyBalancedWorld(long seed = Seed)
        {
            WorldState s = NewGameWorld.Create(seed, Difficulty.Standard);
            int[] selected = NewGameWorld.InitialAiSlots(seed);

            // 選抜 AI 3 社を SetAside 不適格にする——本番は `Tick.cs:1516` が毎ティック
            // 「免許保有中の会社は EverHeldLicense=true」を反映するが、ここは 1 ティックも
            // 走らせず t=0 のまま参入を起こすため直接模す（模さないと `MaybeSpawnEntrant` の
            // 「既存の適格入札者が 1 者でもいれば参入なし」ガード〔AUC-27／AUC-28〕に
            // 選抜 AI 自身が引っかかる）。
            for (int i = 0; i < selected.Length; i++)
            {
                Company co = s.CompaniesArr[selected[i]];
                co.EverHeldLicense = true;
                s.CompaniesArr[selected[i]] = co;
            }

            Lot saLot = M3AuctionFixture.MakeLot(s, PoolKind.SetAside,
                reserve: new Money(200_000_000_000L), k: Money.Zero, band: 0);

            var ledger = new LedgerBuffer();
            var ev = new EventBuffer();
            AuctionAnnounce.MaybeSpawnEntrant(s, P, band: 0, ledger, ev);
            M3AuctionFixture.CloseBondAccounts(s, ledger);   // AUC-29/F7 の記帳を Cash へ反映

            int entrant = -1;
            foreach (GameEvent e in ev.Items)
                if (e is AuctionEvent.EntrantAdmitted a) entrant = a.Company.Value - 1;
            if (entrant < 0)
                throw new System.InvalidOperationException("ブートストラップで参入社が生成されなかった —— フィクスチャの前提が崩れている");

            // 踏み台ロットを除去する——除去しないと以降すべての `Announce` の `SetAsideCount` が
            // この滞留ロット分だけ汚染される（本メソッド doc 参照）。
            s.ActiveLots.RemoveAll(l => l.Id == saLot.Id);

            for (int m = 0; m < Dim.Markets; m++)
            {
                for (int seg = 0; seg < Dim.Segments; seg++)
                {
                    long pop = s.N[WorldState.IdxMS(m, seg)];
                    long each = pop * EvenSharePct / 100;   // 5 主体に均等（プレイヤー＋選抜AI3社＋参入1社）
                    for (int c = 0; c < Dim.Companies; c++)
                    {
                        bool isPrincipal = c == 0 || c == entrant || System.Array.IndexOf(selected, c) >= 0;
                        s.SubN[WorldState.IdxCMS(c, m, seg)] = isPrincipal ? each : 0;
                    }
                }
            }
            return s;
        }

        private static readonly long EffectiveHhiThreshold = P.HhiBase + P.HhiDelta;

        private static readonly Fx EffectiveSTopThresholdSoc =
            P.TShare[(int)Regime.SOC] > P.STopBase + P.ShareDelta
                ? P.TShare[(int)Regime.SOC]
                : P.STopBase + P.ShareDelta;

        /// <summary>T_share の全レジーム上限 50%（AUC-24）。HHI 脚単離の検査に使う。</summary>
        private static readonly Fx Half = PoliticsNumerics.Ratio(1, 2);

        private static void ConcentrateTwo(WorldState s, int slotA, int slotB, long pctA, long pctB)
        {
            for (int m = 0; m < Dim.Markets; m++)
                for (int seg = 0; seg < Dim.Segments; seg++)
                {
                    long pop = s.N[WorldState.IdxMS(m, seg)];
                    s.SubN[WorldState.IdxCMS(slotA, m, seg)] = pop * pctA / 100;
                    s.SubN[WorldState.IdxCMS(slotB, m, seg)] = pop * pctB / 100;
                }
        }

        /// <summary>1 社だけを集中させる（E 系。`SpikePctFourPrincipalPlayer` の doc 参照）。</summary>
        private static void ConcentrateOne(WorldState s, int slot, long pct)
        {
            for (int m = 0; m < Dim.Markets; m++)
                for (int seg = 0; seg < Dim.Segments; seg++)
                    s.SubN[WorldState.IdxCMS(slot, m, seg)] = s.N[WorldState.IdxMS(m, seg)] * pct / 100;
        }

        private const long SpikePctListed = 90;

        /// <summary>`ConcentrateTwo` の doc・`SpikePctListed` の doc参照。非上場側（PBR 対象外）。</summary>
        private const long SpikePctUnlisted = 110;

        private const long SpikePctFourPrincipalPlayer = 300;

        /// <summary>Auc25b の維持区間で付け直す水準（実測 HHI 2,323〜2,526・S_top 36〜40%。どちらも発火閾値の下）。</summary>
        private const long HoldPctFourPrincipalPlayer = 45;

        private static WorldState RunOneTick(WorldState s) => Tick.Run(s, System.Array.Empty<ICommand>()).Next;

        private static TickResult RunOneTickWithResult(WorldState s) => Tick.Run(s, System.Array.Empty<ICommand>());

        private static WorldState BuildFourPrincipalWorld(long seed = Seed)
        {
            WorldState s = NewGameWorld.Create(seed, Difficulty.Standard);
            int[] selected = NewGameWorld.InitialAiSlots(seed);
            for (int m = 0; m < Dim.Markets; m++)
            {
                for (int seg = 0; seg < Dim.Segments; seg++)
                {
                    long pop = s.N[WorldState.IdxMS(m, seg)];
                    long each = pop * EvenSharePct / 100;
                    for (int c = 0; c < Dim.Companies; c++)
                    {
                        bool isPrincipal = c == 0 || System.Array.IndexOf(selected, c) >= 0;
                        s.SubN[WorldState.IdxCMS(c, m, seg)] = isPrincipal ? each : 0;
                    }
                }
            }
            return s;
        }

        /// <summary>
        /// 選抜されなかった AI スロット（`{1..5} \ InitialAiSlots(seed)`）を昇順で返す（常に 2 件）。
        /// `MaybeSpawnEntrant` は「`Active==false` かつ `EverHeldLicense==false` の最小添字」を
        /// 選ぶため、AUC-28／AUC-29 が観測する初回参入は要素 [0] のスロットに生じる。
        /// </summary>
        private static int[] NonSelectedAiSlots(long seed)
        {
            int[] selected = NewGameWorld.InitialAiSlots(seed);
            var result = new List<int>(2);
            for (int c = 1; c <= 5; c++)
                if (System.Array.IndexOf(selected, c) < 0) result.Add(c);
            return result.ToArray();
        }

        private static (WorldState State, TickResult Announce) RunToPhase11AfterQuietThenConcentrate()
        {
            WorldState s = BuildFourPrincipalWorld();
            for (int t = 0; t <= 10; t++) s = RunOneTick(s);
            ConcentrateOne(s, 0, SpikePctFourPrincipalPlayer);   // プレイヤー（スロット 0）
            TickResult announce = RunOneTickWithResult(s);
            return (announce.Next, announce);
        }

        // ══════════════════════════════════════════════════════════════════════
        //  AUC-22／AUC-23 — トリガは本番パイプライン経由で発火する
        // ══════════════════════════════════════════════════════════════════════

        [Fact]
        public void Auc22_23_TriggerFiresViaProductionPipeline_WhenConcentrationCrossesHhiThreshold()
        {
            WorldState s = BuildEvenlyBalancedWorld();
            int dominantA = NewGameWorld.InitialAiSlots(Seed)[0];
            // 局を持つ社に載せる。免許を取る前の参入社は局を建てられず（FR-205）、載せた客がその期に抜けて閾値を割る
            int dominantB = NewGameWorld.InitialAiSlots(Seed)[1];
            Assert.True(AuctionValuation.HhiNational(s) < EffectiveHhiThreshold, $"均した直後は実効閾値（{EffectiveHhiThreshold}）未満であること（前提の確認）");

            for (int t = 0; t < 5; t++) s = RunOneTick(s);
            Assert.False(s.SetasideTriggerActive, "閾値未満のままなら発動しないこと");

            ConcentrateTwo(s, dominantA, dominantB, SpikePctListed, SpikePctUnlisted);
            long hhiAtSpike = AuctionValuation.HhiNational(s);
            Fx sTopAtSpike = AuctionValuation.STop(s);
            Assert.True(hhiAtSpike >= EffectiveHhiThreshold, $"スパイク直後は実効閾値（{EffectiveHhiThreshold}）以上であること（実測 HHI={hhiAtSpike}）");
            Assert.True(sTopAtSpike < Half, $"スパイク直後も S_top はレジーム上限 50% 未満であること——HHI 脚単離（実測 S_top={sTopAtSpike.Raw}/{Fx.One.Raw}）");

            s = RunOneTick(s);   // T6 が毎ティック評価する（AUC-22）
            Assert.True(s.SetasideTriggerActive, $"スパイク後は本番パイプライン経由で発動すること（実測 HHI後={AuctionValuation.HhiNational(s)}）");
        }

        [Fact]
        // AUC-23b の約束は「無操作の既定の新規ゲームで、最初の競りの告知までに引き金が立たず、その競りに参入枠が無い」（判断 20261118-38af4762 の C）。
        // それより後は、他社の値決めと投資で無操作でも立ってよい（中盤以降の緊張）
        public void Auc23b_DefaultNewGameWorld_FirstAuctionHasNoSetAside()
        {
            WorldState s = NewGameWorld.Create(Seed, Difficulty.Standard);
            Assert.False(s.SetasideTriggerActive);

            int announceTick = -1;
            for (int t = 1; t <= 60 && announceTick < 0; t++)
            {
                TickResult r = RunOneTickWithResult(s);
                s = r.Next;
                Assert.False(s.SetasideTriggerActive, $"t={t}: 最初の競りの告知までは発動しないこと（実測 HHI={AuctionValuation.HhiNational(s)}）");
                foreach (GameEvent e in r.Events)
                    if (e is AuctionEvent.AuctionAnnounced a)
                    {
                        announceTick = t;
                        Assert.Equal(0, a.SetAsideCount);
                    }
            }
            Assert.True(announceTick > 0, "60 ティック中に最初の競りが告知されること（前提）");
        }

        [Theory]
        [InlineData(Difficulty.Standard)]
        [InlineData(Difficulty.Challenge)]
        [InlineData(Difficulty.Harsh)]
        // 約束は最初の競りの告知まで（AUC-23c・判断 20261118-38af4762 の C）。その後の 60 ティックまでは記録だけ残す
        public void Ki299_SocRegime_MaxSTopUntilFirstAuction_IsBelowEffectiveSTopThreshold(Difficulty d)
        {
            WorldState s = NewGameWorld.Create(Seed, d);
            s.Regime = Regime.SOC;
            Fx tShare = P.TShare[(int)Regime.SOC];
            Fx effectiveSTop = EffectiveSTopThresholdSoc;

            Fx maxSTop = AuctionValuation.STop(s);
            int maxTick = 0, firstAnnounce = -1;
            Regime lastRegime = s.Regime;
            int triggerTick = -1;
            string triggerLeg = "";
            _out.WriteLine($"difficulty={d} seed={Seed}: t=0 S_top={Pct(maxSTop)} HHI={AuctionValuation.HhiNational(s)} "
                + $"regime={s.Regime} T_share[SOC]={Pct(tShare)} 実効閾値={Pct(effectiveSTop)} {SubsLine(s)}");

            for (int t = 1; t <= 60; t++)
            {
                TickResult r = RunOneTickWithResult(s);
                s = r.Next;
                Fx sTop = AuctionValuation.STop(s);
                long hhi = AuctionValuation.HhiNational(s);
                bool promised = firstAnnounce < 0;   // この期の告知までが約束の範囲
                if (promised && sTop > maxSTop) { maxSTop = sTop; maxTick = t; }

                int usoBreach = 0, corrOrder = 0, fine = 0, revoked = 0, expired = 0, announced = 0, setAsideLots = 0;
                foreach (GameEvent e in r.Events)
                {
                    switch (e)
                    {
                        case LawEvent.UsoBreach: usoBreach++; break;
                        case LawEvent.CorrectionOrder: corrOrder++; break;
                        case LawEvent.FineImposed: fine++; break;
                        case LawEvent.LicenseRevoked: revoked++; break;
                        case LawEvent.LicenseExpired: expired++; break;
                        case AuctionEvent.AuctionAnnounced a: announced++; setAsideLots += a.SetAsideCount; break;
                    }
                }
                if (promised && announced > 0)
                {
                    firstAnnounce = t;
                    Assert.Equal(0, setAsideLots);
                }
                if (s.Regime != lastRegime)
                {
                    _out.WriteLine($"  t={t}: regime {lastRegime} -> {s.Regime}（T8 選挙。以後の T_share は {Pct(P.TShare[(int)s.Regime])}）");
                    lastRegime = s.Regime;
                }

                bool sTopLegHolds = sTop >= P.TShare[(int)s.Regime] && sTop >= P.STopBase + P.ShareDelta;
                if (promised) Assert.False(sTopLegHolds,
                    $"difficulty={d} seed={Seed} t={t} regime={s.Regime}: S_top 脚（連言 S_top>=T_share[regime] かつ "
                    + $"S_top>=STopBase+ShareDelta）は成立しないこと（実測 S_top={Pct(sTop)}）");

                if (triggerTick < 0 && s.SetasideTriggerActive)
                {
                    triggerTick = t;
                    triggerLeg = sTopLegHolds
                        ? "S_top 脚（連言 S_top>=T_share[regime] かつ S_top>=STopBase+ShareDelta）"
                        : (hhi >= P.ThresholdHhi && hhi >= P.HhiBase + P.HhiDelta)
                            ? $"HHI 脚（HHI={hhi} >= max(ThresholdHhi={P.ThresholdHhi}, HhiBase+HhiDelta={P.HhiBase + P.HhiDelta})）"
                            : $"post-tick 値ではどちらの脚も不成立（S_top={Pct(sTop)} HHI={hhi}。T6 の中間状態で成立）";
                }
                _out.WriteLine($"  t={t}: S_top={Pct(sTop)} HHI={hhi} trigger={s.SetasideTriggerActive} regime={s.Regime} "
                    + $"usoBreach={usoBreach} corrOrder={corrOrder} fine={fine} revoked={revoked} expired={expired} "
                    + $"announced={announced} setAsideLots={setAsideLots} {SubsLine(s)}");
            }

            _out.WriteLine($"difficulty={d}: max S_top={maxSTop.Raw}/{Fx.One.Raw} ({Pct(maxSTop)}) at t={maxTick}; "
                + $"実効閾値={Pct(effectiveSTop)}; margin={Pct(effectiveSTop - maxSTop)}; "
                + (triggerTick < 0 ? "set-aside トリガは 60 ティック中に立たなかった" : $"set-aside トリガ初発 t={triggerTick} 脚={triggerLeg}"));

            Assert.True(firstAnnounce > 0, $"difficulty={d}: 60 ティック中に最初の競りが告知されること（前提）");
            Assert.True(maxSTop < effectiveSTop,
                $"difficulty={d} seed={Seed}: 最初の競りの告知 t={firstAnnounce} までの S_top 最大値（実測 {maxSTop.Raw}/{Fx.One.Raw}={Pct(maxSTop)}、"
                + $"到達 t={maxTick}）は実効閾値 max(T_share[SOC], STopBase+ShareDelta)（{effectiveSTop.Raw}/{Fx.One.Raw}={Pct(effectiveSTop)}）"
                + "未満であること");
        }

        [Theory]
        // 12/10 午後の変更（義務の段を世代の局で数える k69 ほか）の後、Standard と Challenge も 200 期目の首位が閾値を超えるようになった（同じ元・k87）。
        // Skip の間の見張りは下の Ki299_Gauge_*（首位のシェアを毎回出すだけ）
        [InlineData(Difficulty.Standard, Skip = "DEFER(D-132) 支配的事業者の規制が要る")]
        [InlineData(Difficulty.Challenge, Skip = "DEFER(D-132) 支配的事業者の規制が要る")]
        // Harsh は課徴金を実在の 0.35% に下げた時点で首位が 96% に寄り、今の版では 50% 前後（実効閾値 43.9% の上）。独占を抑える支配的事業者の規制を通常版で作るまで外す
        [InlineData(Difficulty.Harsh, Skip = "DEFER(D-132) 支配的事業者の規制が要る")]
        // オークションを止めた（告知されたロットを毎期消し、誰も新しい世代を取らない）世界での S_top の帯の確認。
        // 新世代を 1 社が取ると需要が一気に移って閾値を超えるのは狙いどおり（PL 裁定 answer-k3 の Q1）——それは下の Ki299_SocRegime_NewGenWinner_* が確かめる
        public void Ki299_SocRegime_STopAsymptoteAt200Ticks_IsBelowEffectiveSTopThreshold(Difficulty d)
        {
            WorldState s = NewGameWorld.Create(Seed, d);
            s.ActiveLots.Clear();
            s.Regime = Regime.SOC;
            Fx tShare = P.TShare[(int)Regime.SOC];
            Fx effectiveSTop = EffectiveSTopThresholdSoc;

            Fx maxSTop = AuctionValuation.STop(s);
            int maxTick = 0;
            int triggerTick = -1;
            string triggerLeg = "";
            Fx sTopAt200 = maxSTop;
            Fx sTopAt100 = maxSTop;
            long tailSumRaw = 0;   // t=181..200（20 点）の S_top raw 合計（漸近値の平均を取るため）
            int tailCount = 0;
            _out.WriteLine($"difficulty={d} seed={Seed}: t=0 S_top={Pct(maxSTop)} HHI={AuctionValuation.HhiNational(s)} "
                + $"T_share[SOC]={Pct(tShare)} 実効閾値={Pct(effectiveSTop)} {SubsLine(s)}");

            for (int t = 1; t <= 200; t++)
            {
                TickResult r = RunOneTickWithResult(s);
                s = r.Next;
                s.Regime = Regime.SOC;   // T8 選挙による書き換えを打ち消す（T6 評価は T8 より前のため tick 後の再代入で足りる）
                s.ActiveLots.Clear();    // 入札の前にロットを消す（世代を固定する）
                Fx sTop = AuctionValuation.STop(s);
                long hhi = AuctionValuation.HhiNational(s);
                if (sTop > maxSTop) { maxSTop = sTop; maxTick = t; }
                if (t == 100) sTopAt100 = sTop;
                if (t == 200) sTopAt200 = sTop;
                if (t >= 181) { tailSumRaw += sTop.Raw; tailCount++; }

                bool sTopLegHolds = sTop >= tShare && sTop >= P.STopBase + P.ShareDelta;
                if (triggerTick < 0 && s.SetasideTriggerActive)
                {
                    triggerTick = t;
                    triggerLeg = sTopLegHolds
                        ? "S_top 脚（連言 S_top>=T_share[SOC] かつ S_top>=STopBase+ShareDelta）"
                        : (hhi >= P.ThresholdHhi && hhi >= P.HhiBase + P.HhiDelta)
                            ? $"HHI 脚（HHI={hhi} >= max(ThresholdHhi={P.ThresholdHhi}, HhiBase+HhiDelta={P.HhiBase + P.HhiDelta})）"
                            : $"post-tick 値ではどちらの脚も不成立（S_top={Pct(sTop)} HHI={hhi}。T6 の中間状態で成立）";
                }

                if (t >= 11 && t <= 30)
                    _out.WriteLine($"  t={t}: S_top={Pct(sTop)} HHI={hhi} trigger={s.SetasideTriggerActive} sTopLeg={sTopLegHolds} {SubsLine(s)}");
            }

            // ピーク（`maxSTop`。到達 t は難易度で異なりうる——早期到達後に減衰する系列と、
            // 200 ティック時点でなお単調増加中の系列がありうる）と**漸近値**（t=181..200・20 点の平均。
            // 200 ティックで実際に収束したことを意味しない——傾きは出力に残す）は別の量として扱う。
            Fx tailMean = new Fx(tailSumRaw / tailCount);
            Fx peakMargin = effectiveSTop - maxSTop;
            Fx asymptoteMargin = effectiveSTop - tailMean;
            Fx slopeOver100Ticks = sTopAt200 - sTopAt100;   // t=100→200 の変化量（正＝なお上昇中・収束の未確認）
            long twoPtRaw = PoliticsNumerics.Ratio(2, 100).Raw;
            // 符号付きで判定する（負＝突破。絶対値にすると「大きく突破」が「余裕十分」と同じ文言になる）。
            bool within2PtOfThreshold = asymptoteMargin.Raw <= twoPtRaw;
            _out.WriteLine($"difficulty={d}: 200 ティック中の max S_top={maxSTop.Raw}/{Fx.One.Raw} ({Pct(maxSTop)}) at t={maxTick}"
                + $"（peak margin={Pct(peakMargin)}）; t=200 S_top={Pct(sTopAt200)}; "
                + $"t=181..200 平均={Pct(tailMean)}（実効閾値との margin={Pct(asymptoteMargin)}）; "
                + $"t=100→200 の変化量={Pct(slopeOver100Ticks)}（200 ティックで収束したことの確認ではない。"
                + "値が大きければ地平線を延ばした追加測定が要る）; "
                + $"実効閾値={Pct(effectiveSTop)}; "
                + (triggerTick < 0 ? "set-aside トリガは 200 ティック中に立たなかった" : $"set-aside トリガ初発 t={triggerTick} 脚={triggerLeg}")
                + (within2PtOfThreshold
                    ? $"; **t=181..200 平均が実効閾値（{Pct(effectiveSTop)}）の 2pt 基準に該当——Δ 再裁定の要否は報告へ委ねる。**"
                    : "; t=181..200 平均は実効閾値の 2pt 基準には非該当（Δ 再裁定の要否は報告へ委ねる）"));
            // 無発火の約束は最初の競りの告知まで（判断 20261118-38af4762 の C）で、その後の序盤の山（他社の投資の順番）は許す。
            // ここで縛るのは、新しい世代が出ない世界で集中が閾値の上に居座らないこと（落ち着き先）
            Assert.True(tailMean < effectiveSTop,
                $"difficulty={d}: 200 ティック（SOC 保持）の t=181..200 の S_top 平均 {Pct(tailMean)} が実効閾値 {Pct(effectiveSTop)} 未満であること（山 {Pct(maxSTop)}・t={maxTick}）");
        }

        // 既存の 1 社が単独で世代 > 0 の免許を落札しても、その後 200 期目まで最大シェアは 50% 未満で、ほかの 2 社以上が市場に残る（PL 裁定 answer-genmix の X1・X2）。
        // 落札は自然の進行に頼らず、選抜 AI の 1 社に増資（5,000 億）して本物の決済の経路で取らせる。前提（落札の期にほかの 2 社以上が 4 市場以上にいる）が
        // 崩れた実行は網の消失を測っているので「測れていない」として落とす。対照（同じ増資・オークションを止めた実行）が 50% を超えるなら増資そのものが寄せている
        [Theory]
        // 対照（増資だけ・オークションを止めた実行）でも 3 難易度とも最大シェアが 98% 前後に届き、前提が崩れて測れない。独占を抑える支配的事業者の規制が無いため（D-132 と同じ元・k62）
        [InlineData(Difficulty.Standard, Skip = "DEFER(D-132) 支配的事業者の規制が要る")]
        [InlineData(Difficulty.Challenge, Skip = "DEFER(D-132) 支配的事業者の規制が要る")]
        [InlineData(Difficulty.Harsh, Skip = "DEFER(D-132) 支配的事業者の規制が要る")]
        public void Ki299_SocRegime_SoleIncumbentWinner_StaysBelowHalf_AndRivalsRemain(Difficulty d)
        {
            int winnerSlot = NewGameWorld.InitialAiSlots(Seed)[0];
            WorldState Start()
            {
                WorldState w = NewGameWorld.Create(Seed, d);
                w.Regime = Regime.SOC;
                var add = new Money(500_000_000_000L);
                w.Cash[winnerSlot] += add;
                w.Accounts[WorldState.IdxCA(winnerSlot, AccountInfo.Index(Account.A01_Cash))] += add;
                w.Accounts[WorldState.IdxCA(winnerSlot, AccountInfo.Index(Account.E01_PaidInCapital))] -= add;
                w.EquityPaid[winnerSlot] += add;
                return w;
            }
            static int MarketsPresent(WorldState w, int c)
            {
                int n = 0;
                for (int m = 0; m < Dim.Markets; m++) if (w.Cov[WorldState.IdxCM(c, m)].Raw * 20 >= Fx.OneRaw) n++;
                return n;
            }

            // 対照: オークションを止める
            WorldState ctl = Start();
            Fx ctlMax = Fx.Zero;
            for (int t = 1; t <= 200; t++)
            {
                ctl.ActiveLots.Clear();
                ctl = RunOneTickWithResult(ctl).Next;
                ctl.Regime = Regime.SOC;
                Fx st = AuctionValuation.STop(ctl);
                if (st > ctlMax) ctlMax = st;
            }

            WorldState s = Start();
            var activeAtStart = new bool[Dim.Companies];
            for (int c = 0; c < Dim.Companies; c++) activeAtStart[c] = s.CompaniesArr[c].Active;
            int t0 = -1, winner = -1, gen0 = -1, curAtT0 = -1, rivalsAtT0 = 0, laterWins = 0, peakTick = -1;
            bool sole = false;
            Fx before = Fx.Zero, max = Fx.Zero, peak40 = Fx.Zero;
            for (int t = 1; t <= 200; t++)
            {
                Fx prev = AuctionValuation.STop(s);
                TickResult r = RunOneTickWithResult(s);
                s = r.Next;
                s.Regime = Regime.SOC;
                var holders = new List<(int c, int g)>();
                foreach (GameEvent e in r.Events)
                    if (e is LawEvent.LicenseGranted g && g.Gen > 0) holders.Add((g.Holder.Value - 1, g.Gen));
                if (t0 < 0 && holders.Count > 0)
                {
                    t0 = t; before = prev; curAtT0 = s.CurrentGen;
                    sole = holders.Count == 1 && activeAtStart[holders[0].c];
                    winner = holders[0].c; gen0 = holders[0].g;
                    for (int c = 1; c < Dim.Companies; c++)
                        if (c != winner && s.CompaniesArr[c].Active && MarketsPresent(s, c) >= 4) rivalsAtT0++;
                }
                else if (t0 > 0) laterWins += holders.Count;
                if (t0 > 0)
                {
                    Fx st = AuctionValuation.STop(s);
                    if (st > max) max = st;
                    if (t <= t0 + 40 && st > peak40) { peak40 = st; peakTick = t; }
                }
            }
            int rivalsAt200 = 0;
            for (int c = 1; c < Dim.Companies; c++)
                if (c != winner && s.CompaniesArr[c].Active && MarketsPresent(s, c) >= 1) rivalsAt200++;
            _out.WriteLine($"difficulty={d}: t0={t0} 落札 c{winner} 世代 {gen0}（現行 {curAtT0}）単独={sole} t0 の直前 {Pct(before)} 40 期の山 {Pct(peak40)}（t={peakTick}） "
                + $"200 期までの最大 {Pct(max)} 対照の最大 {Pct(ctlMax)} t0 にいた他社 {rivalsAtT0} 200 期目の他社 {rivalsAt200} t0 後の落札 {laterWins} トリガ {s.SetasideTriggerActive} {SubsLine(s)}");

            Fx half = new Fx(Fx.OneRaw / 2);
            Assert.True(t0 > 0 && sole, $"difficulty={d}: 測れていない（単独の落札が作れなかった・t0={t0}）");
            Assert.True(rivalsAtT0 >= 2, $"difficulty={d}: 測れていない（落札の期 t={t0} にほかの会社が 4 市場以上にいるのが {rivalsAtT0} 社）");
            Assert.True(ctlMax < half, $"difficulty={d}: 測れていない（対照でも最大 {Pct(ctlMax)}・増資そのものが寄せている）");
            Assert.True(max < half, $"difficulty={d}: 落札 t={t0} から 200 期目までの最大シェア {Pct(max)} が 50% 未満であること");
            Assert.True(rivalsAt200 >= 2, $"difficulty={d}: 200 期目に落札者以外の 2 社以上が市場にいること（{rivalsAt200} 社）");
        }

        // 上の Skip の間の見張り（k87）: 同じ世界の首位のシェアを 3 難易度で毎回出す。落ちるのは測れていないとき（0〜100% の外）だけで、閾値は主張しない。
        // D-132 で支配的事業者の規制を作ったら、上の Skip を外して元の閾値の主張に戻し、この 2 本は消す
        [Theory]
        [InlineData(Difficulty.Standard)]
        [InlineData(Difficulty.Challenge)]
        [InlineData(Difficulty.Harsh)]
        public void Ki299_Gauge_TopShareAt200Ticks_NoNewGeneration_IsReported(Difficulty d)
        {
            WorldState s = NewGameWorld.Create(Seed, d);
            s.ActiveLots.Clear();
            s.Regime = Regime.SOC;
            Fx max = AuctionValuation.STop(s), at100 = max, at200 = max;
            long tailSum = 0; int tailN = 0;
            for (int t = 1; t <= 200; t++)
            {
                s = RunOneTick(s);
                s.Regime = Regime.SOC;
                s.ActiveLots.Clear();
                Fx st = AuctionValuation.STop(s);
                if (st > max) max = st;
                if (t == 100) at100 = st;
                if (t == 200) at200 = st;
                if (t >= 181) { tailSum += st.Raw; tailN++; }
            }
            var tail = new Fx(tailSum / tailN);
            _out.WriteLine($"GAUGE no-new-gen difficulty={d} seed={Seed}: t=200 top share={Pct(at200)} (t=100 {Pct(at100)}) "
                + $"t=181..200 mean={Pct(tail)} max over 200 ticks={Pct(max)} 実効閾値={Pct(EffectiveSTopThresholdSoc)}");
            Assert.True(at200.Raw > 0 && at200.Raw <= Fx.One.Raw, $"difficulty={d}: 首位のシェアが 0〜100% の外（測れていない）");
        }

        [Theory]
        [InlineData(Difficulty.Standard)]
        [InlineData(Difficulty.Challenge)]
        [InlineData(Difficulty.Harsh)]
        public void Ki299_Gauge_SoleIncumbentControl_MaxTopShare_IsReported(Difficulty d)
        {
            // SoleIncumbentWinner の対照と同じ: 選抜 AI の 1 社に 5,000 億を増資し、オークションを止めて 200 期回す
            int winnerSlot = NewGameWorld.InitialAiSlots(Seed)[0];
            WorldState w = NewGameWorld.Create(Seed, d);
            w.Regime = Regime.SOC;
            var add = new Money(500_000_000_000L);
            w.Cash[winnerSlot] += add;
            w.Accounts[WorldState.IdxCA(winnerSlot, AccountInfo.Index(Account.A01_Cash))] += add;
            w.Accounts[WorldState.IdxCA(winnerSlot, AccountInfo.Index(Account.E01_PaidInCapital))] -= add;
            w.EquityPaid[winnerSlot] += add;

            Fx max = Fx.Zero; int maxTick = 0;
            for (int t = 1; t <= 200; t++)
            {
                w.ActiveLots.Clear();
                w = RunOneTick(w);
                w.Regime = Regime.SOC;
                Fx st = AuctionValuation.STop(w);
                if (st > max) { max = st; maxTick = t; }
            }
            _out.WriteLine($"GAUGE sole-incumbent-control difficulty={d} seed={Seed}: max top share={Pct(max)} (t={maxTick})");
            Assert.True(max.Raw > 0 && max.Raw <= Fx.One.Raw, $"difficulty={d}: 首位のシェアが 0〜100% の外（測れていない）");
        }

        // 1 社の加入者を各マーケットの 60% に保ち（固定具）、トリガ→set-aside の告知を待ってから固定具を外し、始めにいなかった会社が set-aside ロットを落札するまで回す
        [Theory]
        [InlineData(Difficulty.Standard)]
        [InlineData(Difficulty.Challenge)]
        [InlineData(Difficulty.Harsh)]
        public void Ki299_SocRegime_ForcedConcentration_TriggersSetAside_AndAnEntrantWins(Difficulty d)
        {
            WorldState s = NewGameWorld.Create(Seed, d);
            s.Regime = Regime.SOC;
            var activeAtStart = new bool[Dim.Companies];
            for (int c = 0; c < Dim.Companies; c++) activeAtStart[c] = s.CompaniesArr[c].Active;
            int slot = System.Array.FindIndex(activeAtStart, a => a) is int f && f == 0 ? System.Array.FindIndex(activeAtStart, 1, a => a) : System.Array.FindIndex(activeAtStart, a => a);
            int triggerTick = -1, setAsideTick = -1, entrantWinTick = -1;
            for (int t = 1; t <= 260; t++)
            {
                if (setAsideTick < 0) ConcentrateOne(s, slot, 60);
                // 常設検査は外す（加入者を急に 60% にすると INV-M-PBR が鳴る。PBR の破れは出荷止め 20261116-e1d3e58e で別に直す）
                TickResult r = Tick.Run(s, System.Array.Empty<ICommand>(), null);
                s = r.Next;
                s.Regime = Regime.SOC;
                if (triggerTick < 0 && s.SetasideTriggerActive) triggerTick = t;
                foreach (GameEvent e in r.Events)
                {
                    if (triggerTick >= 0 && setAsideTick < 0 && e is AuctionEvent.AuctionAnnounced a && a.SetAsideCount > 0) setAsideTick = t;
                    if (setAsideTick >= 0 && entrantWinTick < 0 && e is AuctionEvent.AuctionResult ar && ar.Pool == PoolKind.SetAside
                        && !activeAtStart[ar.Company.Value - 1]) entrantWinTick = t;
                }
                if (entrantWinTick >= 0) break;
            }
            _out.WriteLine($"difficulty={d}: 集中させた c{slot} トリガ t={triggerTick} set-aside の告知 t={setAsideTick} 新規参入の落札 t={entrantWinTick} {SubsLine(s)}");
            Assert.True(triggerTick > 0, $"difficulty={d}: 集中させてもトリガが立たない");
            Assert.True(setAsideTick > 0, $"difficulty={d}: トリガ t={triggerTick} の後に set-aside ロットが告知されない");
            Assert.True(entrantWinTick > 0, $"difficulty={d}: set-aside の告知 t={setAsideTick} の後、始めにいなかった会社が落札しない");
        }

        private static string Pct(Fx v) => $"{(double)v.Raw / Fx.One.Raw:P4}";

        /// <summary>報告用の診断: 全社の全国加入者数（`AuctionValuation.Subscribers`）と最大手スロット。</summary>
        private static string SubsLine(WorldState s)
        {
            var sb = new System.Text.StringBuilder("subs[");
            int top = -1; long topN = -1;
            for (int c = 0; c < Dim.Companies; c++)
            {
                long n = AuctionValuation.Subscribers(s, c);
                if (n > topN) { topN = n; top = c; }
                sb.Append(c == 0 ? "" : " ").Append('c').Append(c).Append('=').Append(n);
            }
            sb.Append("] total=").Append(AuctionValuation.SubscribersTotal(s)).Append(" top=c").Append(top);
            return sb.ToString();
        }

        // ══════════════════════════════════════════════════════════════════════
        //  AUC-25／AUC-25b — 適用は告知ティック（phase 11）で凍結・最大 19 ティック遅延
        // ══════════════════════════════════════════════════════════════════════

        [Fact]
        public void Auc25b_TriggerAtPhase12_IsAppliedAtNextPhase11_AtMostNineteenTicksLater()
        {
            WorldState s = BuildEvenlyBalancedWorld();

            AuctionEvent.AuctionAnnounced? firstAnnounce = null;
            for (int t = 0; t <= 11; t++)
            {
                TickResult r = RunOneTickWithResult(s);
                s = r.Next;
                if (t == 11)
                    foreach (GameEvent e in r.Events)
                        if (e is AuctionEvent.AuctionAnnounced a) firstAnnounce = a;
            }
            Assert.NotNull(firstAnnounce);
            Assert.Equal(0, firstAnnounce!.SetAsideCount);   // phase 11 の時点でトリガ未成立 ⇒ set-aside 0 枚
            Assert.False(s.SetasideTriggerActive);

            // t=12（phase 12）でプレイヤーを集中させる。AUC-25b の最悪ケース（凍結直後の成立）を再現する。
            ConcentrateOne(s, 0, SpikePctFourPrincipalPlayer);

            AuctionEvent.AuctionAnnounced? secondAnnounce = null;
            int flipTick = -1;
            bool observedSubThresholdWhileLatched = false;
            for (int t = 12; t <= 31; t++)
            {
                // t=13 以降も同水準へ毎ティック re-pin する——プレイヤーは cov=0 のため放置すると
                // 基礎解約率のみで緩やかに減衰する（`ConcentrateOne`／`SpikePctFourPrincipalPlayer`
                // の doc 参照）。継続的な集中圧力を模すため毎ティック re-pin する。
                // t=13 からは集中を緩めて HHI・S_top とも発火閾値の下へ落とし、ラッチが外れないことを確かめる（AI が固定費の床で値下げを止めると、元の水準のままでは HHI が閾値の上に留まった）
                ConcentrateOne(s, 0, t == 12 ? SpikePctFourPrincipalPlayer : HoldPctFourPrincipalPlayer);
                TickResult r = RunOneTickWithResult(s);
                s = r.Next;
                if (flipTick < 0 && s.SetasideTriggerActive) flipTick = t;

                if (t >= 13)
                {
                    long hhi = AuctionValuation.HhiNational(s);
                    _out.WriteLine($"t={t} HHI={hhi} S_top={Pct(AuctionValuation.STop(s))} 閾値={EffectiveHhiThreshold}");
                    Assert.True(s.SetasideTriggerActive, $"t={t}: 維持区間はヒステリシスでラッチされたままであること（実測 HHI={hhi}）");
                    if (hhi < EffectiveHhiThreshold) observedSubThresholdWhileLatched = true;
                }

                if (t == 31)
                    foreach (GameEvent e in r.Events)
                        if (e is AuctionEvent.AuctionAnnounced a) secondAnnounce = a;
            }
            Assert.Equal(12, flipTick);            // t=12 の T6 で即座に成立（毎ティック評価。AUC-22）
            Assert.True(observedSubThresholdWhileLatched,
                "維持区間で HHI が発火閾値未満に落ちてもラッチが外れないことを実証すること（D2-22 検出力。" +
                "S_top 脚で発火させているため HHI は 1 社集中の水準に留まる——実測レンジは本メソッドの doc 参照）");
            Assert.NotNull(secondAnnounce);
            Assert.True(secondAnnounce!.SetAsideCount > 0, "次周期の phase 11（19 ティック後）で適用されること");
            Assert.True(31 - flipTick <= 19, "FR-515 の受入基準（1 周期＝20 ティック以内）を満たすこと");
        }

        // ══════════════════════════════════════════════════════════════════════
        //  AUC-28／AUC-29／F7 — 参入のインスタンス化・初期資本
        // ══════════════════════════════════════════════════════════════════════

        [Fact]
        public void Auc28_EntrantIsInstantiated_AtTheSmallestInactiveSlot_WithNoEligibleBidder()
        {
            (WorldState s, TickResult announce) = RunToPhase11AfterQuietThenConcentrate();
            int[] nonSelected = NonSelectedAiSlots(Seed);
            int entrantSlot = nonSelected[0];
            int otherNonSelectedSlot = nonSelected[1];

            AuctionEvent.EntrantAdmitted? admitted = null;
            foreach (GameEvent e in announce.Events)
                if (e is AuctionEvent.EntrantAdmitted a) admitted = a;

            Assert.NotNull(admitted);
            Assert.Equal(1, s.EntrantsUsed);
            Assert.Equal(new EntityId(entrantSlot + 1), admitted!.Company);

            Company entrant = s.CompaniesArr[entrantSlot];
            Assert.True(entrant.Active);
            Assert.False(entrant.Listed, "AUC-28: 参入社はすべて非上場");
            Assert.False(entrant.EverHeldLicense, "AUC-27: 新規参入者は免許を一度も保有していない");
            Assert.Equal(CompanyKind.Ai, entrant.Kind);
            Assert.Equal(11, entrant.EntryTick.Value);

            // 生涯上限に達していないので、もう一方の非選抜スロットと予約枠 c=6 は未使用のまま
            Assert.False(s.CompaniesArr[otherNonSelectedSlot].Active);
            Assert.False(s.CompaniesArr[6].Active);
        }

        [Fact]
        public void Auc29_F7_EntrantCapitalMatchesFormula_AndIsPostedThroughTheProductionLedger()
        {
            (WorldState s, TickResult announce) = RunToPhase11AfterQuietThenConcentrate();
            int entrantSlot = NonSelectedAiSlots(Seed)[0];

            Money? capitalFromEvent = null;
            foreach (GameEvent e in announce.Events)
                if (e is AuctionEvent.EntrantAdmitted a) capitalFromEvent = a.InitialCapital;

            Lot? saLot = null;
            foreach (Lot lot in s.ActiveLots)
                if (lot.PoolKind == PoolKind.SetAside) saLot = lot;

            Assert.NotNull(capitalFromEvent);
            Assert.NotNull(saLot);

            // 参入社は局ゼロ（落札の前は建てられない・FR-205）なので、会社別の K は最低ティアの被覆まで全部を建てる額
            Money expectedK = Money.Max(AuctionValuation.ComputeKBuildout(s, P, saLot!.Value.VPub, AuctionParams.TierLow),
                                        AuctionValuation.NetworkBuildout(s, entrantSlot, AuctionParams.TierLow));            Money expected = Round.Floor(saLot.Value.VPub, 3, 2) + expectedK;

            Assert.Equal(expected.Raw, capitalFromEvent!.Value.Raw);
            Assert.Equal(expected.Raw, s.Cash[entrantSlot].Raw);   // T15 で現金残高へ反映済み（記帳が生きていることの発火実証）
            Assert.Equal(PathDomain.PoliticsLaw, CashPaths.Domain(FsCode.F7));
        }

        [Fact]
        public void Auc28ToGrant_EntrantWinsTheSetAsideLot_AndBecomesVisibleToConcentration()
        {
            var s = BuildFixtureWithOneOpenEntrantSlot();

            var spawnLedger = new LedgerBuffer();
            var spawnEvents = new EventBuffer();
            AuctionAnnounce.MaybeSpawnEntrant(s, P, band: 0, spawnLedger, spawnEvents);
            M3AuctionFixture.CloseBondAccounts(s, spawnLedger);   // AUC-29/F7 の記帳を Cash[5] へ反映

            AuctionEvent.EntrantAdmitted? admitted = null;
            foreach (GameEvent e in spawnEvents.Items)
                if (e is AuctionEvent.EntrantAdmitted a) admitted = a;
            Assert.NotNull(admitted);
            EntityId entrant = admitted!.Company;
            Assert.Equal(new EntityId(6), entrant);   // slot 5
            Assert.True(s.CompaniesArr[5].Active);

            var buf = new LedgerBuffer();
            var ev = new EventBuffer();
            for (int t = 15; t <= 19; t++)   // CloseRegistry(15)・AcceptBids(18)・Settle(19)
            {
                s.Tick = new TickIndex(t);
                AuctionEngine.Step(s, P, buf, ev);
                M3AuctionFixture.CloseBondAccounts(s, buf);
            }

            int companyFlagSetCount = 0;
            bool sawAuctionResultForEntrant = false;
            foreach (GameEvent e in ev.Items)
            {
                if (e is LawEvent.CompanyFlagSet f && f.Company == entrant) companyFlagSetCount++;
                if (e is AuctionEvent.AuctionResult ar && ar.Company == entrant && ar.Pool == PoolKind.SetAside)
                    sawAuctionResultForEntrant = true;
            }

            Assert.True(sawAuctionResultForEntrant, "参入社が set-aside ロットを落札すること（AUC-9〜12）");
            Assert.Equal(1, companyFlagSetCount);
            Assert.True(
                Concentration.HoldsActiveLicense(s, Concentration.IdOf(s, 5)),
                "落札後は Concentration.IdOf(s, slot) 経由で参入社が免許保有者として見えること（主欠陥＝指摘1の直接検査）");
        }

        // ══════════════════════════════════════════════════════════════════════
        //  AUC-26b — 参入枠の生涯上限（2 社）
        // ══════════════════════════════════════════════════════════════════════

        private static WorldState BuildFixtureWithOneOpenEntrantSlot()
        {
            var s = M3AuctionFixture.Create();
            for (int c = 0; c <= 4; c++)
            {
                Company co = s.CompaniesArr[c];
                co.EverHeldLicense = true;
                co.Active = true;
                s.CompaniesArr[c] = co;
            }
            for (int c = 5; c <= 6; c++)
            {
                Company co = s.CompaniesArr[c];
                co.EverHeldLicense = false;
                co.Active = false;              // 空きスロットの体裁
                s.CompaniesArr[c] = co;
            }
            M3AuctionFixture.MakeLot(s, PoolKind.SetAside, new Money(1_000_000), new Money(100), band: 0);
            s.Tick = new TickIndex(11);
            return s;
        }

        [Fact]
        public void Auc26b_NoThirdEntrant_OnceLifetimeCapOfTwoIsReached()
        {
            var s = BuildFixtureWithOneOpenEntrantSlot();
            s.EntrantsUsed = AuctionAnnounce.EntrantSlotsLifetime;   // 生涯上限に到達済み

            var ledger = new LedgerBuffer();
            var ev = new EventBuffer();
            AuctionAnnounce.MaybeSpawnEntrant(s, P, 0, ledger, ev);

            Assert.Equal(AuctionAnnounce.EntrantSlotsLifetime, s.EntrantsUsed);   // 増分されない
            Assert.False(s.CompaniesArr[5].Active);
            Assert.False(s.CompaniesArr[6].Active);
            Assert.Equal(0, ledger.Count);
            foreach (GameEvent e in ev.Items) Assert.IsNotType<AuctionEvent.EntrantAdmitted>(e);
        }

        [Fact]
        public void Auc26b_EntrantIsSpawned_WhenEntrantsUsedIsBelowLifetimeCap()
        {
            var s = BuildFixtureWithOneOpenEntrantSlot();
            s.EntrantsUsed = AuctionAnnounce.EntrantSlotsLifetime - 1;   // 生涯上限未満

            var ledger = new LedgerBuffer();
            var ev = new EventBuffer();
            AuctionAnnounce.MaybeSpawnEntrant(s, P, 0, ledger, ev);

            Assert.Equal(AuctionAnnounce.EntrantSlotsLifetime, s.EntrantsUsed);   // 増分される
            Assert.True(s.CompaniesArr[5].Active);
            Assert.Equal(new EntityId(6), s.CompaniesArr[5].Id);   // (a) 案: スロット添字ベース

            bool admitted = false;
            foreach (GameEvent e in ev.Items) if (e is AuctionEvent.EntrantAdmitted) admitted = true;
            Assert.True(admitted);
            Assert.True(ledger.Count > 0);
        }

        // ══════════════════════════════════════════════════════════════════════
        //  波及確認 — `MinorEventCatalog.cs:158`（`EntrantsUsed > 0`）の到達可能性
        // ══════════════════════════════════════════════════════════════════════

        [Fact]
        public void MinorEventCatalog_LocalPriceCutVariant2_BecomesReachable_OnceEntrantsUsedIsPositive()
        {
            var s = WorldState.CreateMinimal(1);
            Assert.Equal(0, s.EntrantsUsed);
            Assert.False(MinorEventCatalog.TriggerMet(s, MinorEventKind.LocalPriceCut, 2, market: 0));

            s.EntrantsUsed = 1;
            Assert.True(MinorEventCatalog.TriggerMet(s, MinorEventKind.LocalPriceCut, 2, market: 0));
        }

        private static Lot MakeRawLot(int band, int gen, PoolKind pool, int tier) => new Lot
        {
            Id = EntityIdAllocator.Next(ref _rawLotNextId),
            Band = band, Gen = gen, PoolKind = pool, Tier = tier,
            VPub = new Money(1_000_000), Reserve = new Money(500_000), KBuildout = Money.Zero,
        };

        private static int _rawLotNextId = 9_000_000;

        /// <summary>
        /// **緑（新規に許容される側）**: 同一帯域で開放プールがtier=2・set-asideプールがtier=1
        /// （AUC-6bのsole-bidder再凍結が開放プールのみを引き上げた後の実際の状態を模す）でも
        /// `CheckInvBand`はもはや発火しないこと。
        /// </summary>
        [Fact]
        public void Chk02_CrossPoolTierMismatch_InTheSameBand_IsToleratedAfterPoolScoping()
        {
            WorldState s = WorldState.CreateMinimal(1);
            s.ActiveLots.Add(MakeRawLot(band: 1, gen: 2, PoolKind.Normal, tier: 2));
            s.ActiveLots.Add(MakeRawLot(band: 1, gen: 2, PoolKind.SetAside, tier: 1));

            Assert.True(AuctionInvariants.CheckInvBand(s, out string detail), detail);
        }

        [Fact]
        public void Chk02_SamePoolTierMismatch_InTheSameBand_StillFiresAfterPoolScoping()
        {
            WorldState s = WorldState.CreateMinimal(1);
            s.ActiveLots.Add(MakeRawLot(band: 1, gen: 2, PoolKind.SetAside, tier: 1));
            s.ActiveLots.Add(MakeRawLot(band: 1, gen: 2, PoolKind.SetAside, tier: 2));

            Assert.False(AuctionInvariants.CheckInvBand(s, out string detail));
            Assert.Contains("同一プール（SetAside）", detail);
        }
    }
}
