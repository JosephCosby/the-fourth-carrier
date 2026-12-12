using Carrier.Core.Commands;
using Carrier.Core.Ledger;
using Carrier.Core.Law;
using Carrier.Core.Model;
using Carrier.Core.Politics;
using Carrier.Core.TickPipeline;
using Xunit;

namespace Carrier.Tests
{
    public sealed class BL9520LobbyWiringTests
    {
        private static (long lRulingPpm, long lMergerPpm) LobbyPpmAsTickDoes(WorldState s, PoliticsParams pp)
            => (Scale.FxToPpm(LobbyEffect.RulingDelta(s, s.Tick, pp)),
                Scale.FxToPpm(LobbyEngine.DueMergerDelta(s, s.Tick, pp)));

        /// <summary>
        /// `RulingEngine.ARulingPpm`／`Antitrust.AMergerPpm` の入力のうち、大きな `s.Tick` を
        /// 直接代入する検査手法だと（M2Fixture 既定のマイルストーン期限を追い越して）意図せず
        /// `SanctionLadder.Step` が作動してしまう経路を塞ぐ。ロビイングの配線そのものとは無関係な
        /// 交絡を断つための前処理であり、`a` の値を検査対象にする度に使う。
        /// </summary>
        private static void ZeroOutViolationSources(WorldState s)
        {
            for (int i = 0; i < s.Licenses.Count; i++)
            {
                License l = s.Licenses[i];
                l.SanctionStep = 0;
                l.CurrentSanctionStep = 0;
                l.SanctionEnteredTick = new TickIndex(0);
                if (l.Milestones != null)
                {
                    for (int k = 0; k < l.Milestones.Length; k++)
                    {
                        Milestone m = l.Milestones[k];
                        m.Met = true;
                        l.Milestones[k] = m;
                    }
                }
                s.Licenses[i] = l;
            }
            for (int i = 0; i < s.UsoBreachSince.Length; i++) s.UsoBreachSince[i] = new TickIndex(0);
            s.ComplianceFlagUntil = new TickIndex(0);
        }

        private static RulingOutcome RulingBranchFor(long u, long a)
        {
            long c1 = RulingEngine.C1Ppm(a);
            long c2 = RulingEngine.C2Ppm(c1, a);
            long c3 = RulingEngine.C3Ppm(c2);
            return RulingEngine.Branch(u, c1, c2, c3);
        }

        private static RulingOutcome ExtractRulingOutcome(EventBuffer ev, EntityId caseId)
        {
            foreach (GameEvent e in ev.Items)
                if (e is LawEvent.RulingResolved rr && rr.CaseId == caseId) return rr.Outcome;
            throw new Xunit.Sdk.XunitException("RulingResolved イベントが見つからない（caseId 不一致か、案件が確定しなかった）");
        }

        private static MergerOutcome ExtractMergerOutcome(EventBuffer ev, EntityId target)
        {
            foreach (GameEvent e in ev.Items)
                if (e is LawEvent.MergerResolved mr && mr.Target == target) return mr.Outcome;
            throw new Xunit.Sdk.XunitException("MergerResolved イベントが見つからない（target 不一致か、案件が確定しなかった）");
        }

        // ══════════════════════════════════════════════════════════════════
        // 重要規制裁定（ℓ_ruling）
        // ══════════════════════════════════════════════════════════════════

        /// <summary>
        /// **陽性対照**: ロビイングが満額成功していれば `ARulingPpm` が下がり、
        /// `RulingEngine.ResolveDue` の分岐（`RulingResolved.Outcome`）が実際に変わる。
        /// **陰性対照**: ロビイングが無ければ配線式は `lRulingPpm == 0` を返し、
        /// 判定はロビイング無しの期待値（元の欠陥時と同じ挙動）のままである。
        /// </summary>
        [Fact]
        public void Ruling_LobbyingSuccess_FlipsResolveDueOutcome()
        {
            const long Seed = 9520;
            PoliticsParams pp = PoliticsStep.Params;

            WorldState plan = M2Fixture.Create(Seed);
            ZeroOutViolationSources(plan);
            LawParams lp = LawModule.ParamsFor(plan.Difficulty);
            long aBefore = RulingEngine.ARulingPpm(plan, lp, 0);
            long aAfter = RulingEngine.ARulingPpm(plan, lp, Scale.FxToPpm(pp.LRulingCap));
            Assert.True(aAfter <= aBefore, "満額ロビイングを与えても a が下がらない（Scale.Clamp の向きが逆？）");

            int chosenSlot = -1;
            RulingOutcome expBefore = default, expAfter = default;
            for (int slot = 1; slot <= 3000 && chosenSlot < 0; slot++)
            {
                long u = RulingEngine.UPpm(plan, new TickIndex(slot));
                RulingOutcome ob = RulingBranchFor(u, aBefore);
                RulingOutcome oa = RulingBranchFor(u, aAfter);
                if (ob != oa) { chosenSlot = slot; expBefore = ob; expAfter = oa; }
            }
            Assert.True(chosenSlot > 0,
                $"slotTick を 3000 通り探しても分岐が反転しなかった（aBefore={aBefore}, aAfter={aAfter}）。" +
                "この WorldState では ℓ_ruling の効果が判定に影響しうる u が見つからない —— 検査の前提が崩れている。");

            // ── 陰性対照: ロビイング無し ──────────────────────────────
            {
                WorldState s0 = M2Fixture.Create(Seed);
                ZeroOutViolationSources(s0);
                s0.Tick = new TickIndex(chosenSlot);
                var caseId = new EntityId(880_010_000 + chosenSlot);
                s0.RulingActive.Add(new RulingCase { Id = caseId, SlotTick = new TickIndex(chosenSlot) });

                var (lR0, lM0) = LobbyPpmAsTickDoes(s0, pp);
                Assert.Equal(0, lR0);

                var buf0 = new LedgerBuffer(); var ev0 = new EventBuffer();
                LawModule.StepT8(s0, lp, buf0, ev0, lR0, lM0);

                Assert.Equal(expBefore, ExtractRulingOutcome(ev0, caseId));
            }

            // ── 陽性対照: 満額成功のロビイングあり ────────────────────
            {
                WorldState s1 = M2Fixture.Create(Seed);
                ZeroOutViolationSources(s1);
                s1.Tick = new TickIndex(chosenSlot);
                var caseId = new EntityId(880_020_000 + chosenSlot);
                s1.RulingActive.Add(new RulingCase { Id = caseId, SlotTick = new TickIndex(chosenSlot) });
                s1.LobbyCampaigns.Add(new LobbyCampaign
                {
                    Id = new EntityId(880_030_000 + chosenSlot),
                    SubjectKind = LobbyEngine.KindRuling,
                    SubjectKey0 = chosenSlot,
                    Budget = new Money(1_000_000),
                    Spent = new Money(1_000_000),   // IsFinished（LOB-2 の完了条件を満たす）
                    PSuccess = Fx.One,              // 必ず成功（u_lobby は常に 1.0 未満）
                    Exposed = false,
                });

                var (lR1, lM1) = LobbyPpmAsTickDoes(s1, pp);
                Assert.True(lR1 > 0, "配線されていれば ℓ_ruling は正のはず（回帰: 配線が外れた）");

                var buf1 = new LedgerBuffer(); var ev1 = new EventBuffer();
                LawModule.StepT8(s1, lp, buf1, ev1, lR1, lM1);

                RulingOutcome actual = ExtractRulingOutcome(ev1, caseId);
                Assert.Equal(expAfter, actual);
                Assert.NotEqual(expBefore, actual);   // ← ロビイングで実際に判定が変わったことの直接固定
            }
        }

        // ══════════════════════════════════════════════════════════════════
        // 独禁審査（ℓ_merger）
        // ══════════════════════════════════════════════════════════════════

        /// <summary>
        /// **陽性対照**: ロビイングが満額成功していれば `AMergerPpm` が下がり、
        /// `Antitrust.Resolve` の分岐（`MergerResolved.Outcome`）が実際に変わる。
        /// **陰性対照**: ロビイング無しでは配線式が `lMergerPpm == 0` を返し、判定は変わらない。
        /// </summary>
        [Fact]
        public void Merger_LobbyingSuccess_FlipsResolveOutcome()
        {
            const long Seed = 9530;
            PoliticsParams pp = PoliticsStep.Params;

            WorldState plan = M2Fixture.Create(Seed);
            ZeroOutViolationSources(plan);
            LawParams lp = LawModule.ParamsFor(plan.Difficulty);
            EntityId target = plan.CompaniesArr[1].Id;
            var pair = new MergerPair(Antitrust.PlayerId(plan), target);
            MergerZone zone = Antitrust.Classify(plan, in pair, in PresenceRule.Default);
            int horizon = Antitrust.ReviewTicks(zone);

            long aBefore = Antitrust.AMergerPpm(plan, in pair, lp, 0);
            // ★配線が実際に渡す値と一致させる★（ruling 側と同じ理由。Ratio(15,100) の Q32.32 表現は
            // 非正確なので `Scale.FxToPpm(pp.LMergerCap)` は 150,000 ではなく 149,999）。
            long aAfter = Antitrust.AMergerPpm(plan, in pair, lp, Scale.FxToPpm(pp.LMergerCap));
            Assert.True(aAfter <= aBefore, "満額ロビイングを与えても a_merger が下がらない");

            int chosenApply = -1;
            MergerOutcome expBefore = default, expAfter = default;
            for (int k = 0; k < 3000 && chosenApply < 0; k++)
            {
                int applyTick = k * GameConstants.TEpochMerger;   // 鍵エポックを 1 つずつ進める
                long u = Antitrust.UMergerPpm(plan, target, new TickIndex(applyTick));
                long c1b = Antitrust.C1Ppm(zone, aBefore), c2b = Antitrust.C2Ppm(c1b, aBefore);
                long c1a = Antitrust.C1Ppm(zone, aAfter), c2a = Antitrust.C2Ppm(c1a, aAfter);
                MergerOutcome ob = Antitrust.Branch(u, c1b, c2b);
                MergerOutcome oa = Antitrust.Branch(u, c1a, c2a);
                if (ob != oa) { chosenApply = applyTick; expBefore = ob; expAfter = oa; }
            }
            Assert.True(chosenApply >= 0,
                $"applyTick を 3000 通り探しても分岐が反転しなかった（zone={zone}, aBefore={aBefore}, aAfter={aAfter}）。" +
                "この対象では ℓ_merger の効果が判定に影響しうる u が見つからない —— 検査の前提が崩れている。");
            int resolveTick = chosenApply + horizon;

            // ── 陰性対照: ロビイング無し ──────────────────────────────────
            {
                WorldState s0 = M2Fixture.Create(Seed);
                ZeroOutViolationSources(s0);
                s0.Tick = new TickIndex(resolveTick);
                s0.MergerPending.Add(new MergerCase
                {
                    Id = new EntityId(881_010_000 + chosenApply),
                    Target = target,
                    ApplyTick = new TickIndex(chosenApply),
                    State = MergerState.Filed,
                });

                var (lR0, lM0) = LobbyPpmAsTickDoes(s0, pp);
                Assert.Equal(0, lM0);

                var buf0 = new LedgerBuffer(); var ev0 = new EventBuffer();
                LawModule.StepT8(s0, lp, buf0, ev0, lR0, lM0);

                Assert.Equal(expBefore, ExtractMergerOutcome(ev0, target));
            }

            // ── 陽性対照: 満額成功のロビイングあり ────────────────────────
            {
                WorldState s1 = M2Fixture.Create(Seed);
                ZeroOutViolationSources(s1);
                s1.Tick = new TickIndex(resolveTick);
                s1.MergerPending.Add(new MergerCase
                {
                    Id = new EntityId(881_020_000 + chosenApply),
                    Target = target,
                    ApplyTick = new TickIndex(chosenApply),
                    State = MergerState.Filed,
                });
                long epoch = chosenApply / GameConstants.TEpochMerger;
                s1.LobbyCampaigns.Add(new LobbyCampaign
                {
                    Id = new EntityId(881_030_000 + chosenApply),
                    SubjectKind = LobbyEngine.KindMergerReview,
                    SubjectKey0 = target.Value,
                    SubjectKey1 = epoch,
                    Budget = new Money(1_000_000),
                    Spent = new Money(1_000_000),   // IsFinished
                    PSuccess = Fx.One,              // 必ず成功
                    Exposed = false,
                });

                var (lR1, lM1) = LobbyPpmAsTickDoes(s1, pp);
                Assert.True(lM1 > 0, "配線されていれば ℓ_merger は正のはず（回帰: 配線が外れた）");

                var buf1 = new LedgerBuffer(); var ev1 = new EventBuffer();
                LawModule.StepT8(s1, lp, buf1, ev1, lR1, lM1);

                MergerOutcome actual = ExtractMergerOutcome(ev1, target);
                Assert.Equal(expAfter, actual);
                Assert.NotEqual(expBefore, actual);   // ← ロビイングで実際に判定が変わったことの直接固定
            }
        }

        // ══════════════════════════════════════════════════════════════════
        // LobbyEngine.DueMergerDelta 単体（境界条件）
        // ══════════════════════════════════════════════════════════════════

        /// <summary>
        /// `DueMergerDelta` は「`t` に確定する `Filed` 案件」だけを問い合わせる。
        /// (a) 案件が無ければ 0。(b) 案件はあるが未確定（`t` がまだ確定ティックに届かない）なら、
        /// 成功済みキャンペーンが存在しても 0（`ResolveDueMergers` 自身が確定させない案件に
        /// 効果を前渡ししない）。(c) 確定ティックに達すると `LobbyEffect.MergerDelta` と同値。
        /// </summary>
        [Fact]
        public void DueMergerDelta_OnlyAppliesToTheCaseDueAtThatTick()
        {
            const long Seed = 9531;
            PoliticsParams pp = PoliticsStep.Params;
            WorldState s = M2Fixture.Create(Seed);
            EntityId target = s.CompaniesArr[1].Id;
            var pair = new MergerPair(Antitrust.PlayerId(s), target);
            int horizon = Antitrust.ReviewTicks(Antitrust.Classify(s, in pair, in PresenceRule.Default));
            const int ApplyTick = 40;
            long epoch = ApplyTick / GameConstants.TEpochMerger;

            // (a) 案件そのものが無い
            Assert.Equal(Fx.Zero, LobbyEngine.DueMergerDelta(s, new TickIndex(ApplyTick + horizon), pp));

            s.MergerPending.Add(new MergerCase
            {
                Id = new EntityId(1), Target = target, ApplyTick = new TickIndex(ApplyTick), State = MergerState.Filed,
            });
            s.LobbyCampaigns.Add(new LobbyCampaign
            {
                Id = new EntityId(2), SubjectKind = LobbyEngine.KindMergerReview,
                SubjectKey0 = target.Value, SubjectKey1 = epoch,
                Budget = new Money(100), Spent = new Money(100), PSuccess = Fx.One, Exposed = false,
            });

            // (b) 確定ティックの前 —— 案件はあるが `t` はまだ届いていない
            Assert.Equal(Fx.Zero, LobbyEngine.DueMergerDelta(s, new TickIndex(ApplyTick + horizon - 1), pp));

            // (c) 確定ティック当日 —— `LobbyEffect.MergerDelta` と同値
            Fx expected = LobbyEffect.MergerDelta(s, target, new TickIndex(ApplyTick), pp);
            Assert.True(expected > Fx.Zero, "検査前提: この構成では ℓ_merger が正であるはず");
            Assert.Equal(expected, LobbyEngine.DueMergerDelta(s, new TickIndex(ApplyTick + horizon), pp));
        }
    }
}
