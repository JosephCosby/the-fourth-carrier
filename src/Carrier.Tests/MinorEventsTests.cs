using System.Linq;
using Carrier.Core.Commands;
using Carrier.Core.Economy;
using Carrier.Core.Ledger;
using Carrier.Core.MinorEvents;
using Carrier.Core.Model;
using Carrier.Core.TickPipeline;
using Xunit;

namespace Carrier.Tests
{
    [Collection("M2")]
    public sealed class MinorEventsTests
    {
        private static readonly EntityId Player = new EntityId(1);

        // ── 規則 1（停止）＋規則 2: 候補も 0 の場合は E1-2 を既定候補とする ─────────────
        // `WorldState.CreateMinimal` は `WageIndex` を既定 0 のまま残すため、そのままでは
        // Poaching-1（r &lt; 1.00）が常に真になり「候補 0」の検査にならない。
        // ∴ 本検査専用に、あらゆるトリガが偽になるよう最小限手当てした世界を組む。
        private static WorldState EmptyWorldWithNoTriggers()
        {
            WorldState s = WorldState.CreateMinimal(masterSeed: 1);
            s.WageIndex = Fx.One;   // Poaching-1（r<1.00）・Poaching-3（r<r_thr）を偽にする
            return s;
        }

        [Fact]
        public void Rule2_NoCandidateAnywhere_DefaultsToFailureVariant2AtRotationStart()
        {
            WorldState s = EmptyWorldWithNoTriggers();
            TickResult r = Tick.Run(s, System.Array.Empty<ICommand>());

            MinorEvent e = Assert.Single(r.Next.MinorEventLog);
            Assert.Equal(MinorEventKind.Failure, e.Kind);
            Assert.Equal(2, e.Variant);
            Assert.Equal(0, e.Target.Value);
            Assert.False(e.Resolved);
            Assert.Equal(-1, e.Choice);
        }

        [Fact]
        public void Rule2_DefaultCandidate_StartsScanAtTickModuloMarkets()
        {
            WorldState s = EmptyWorldWithNoTriggers();
            s.Tick = new TickIndex(7);
            TickResult r = Tick.Run(s, System.Array.Empty<ICommand>());

            MinorEvent e = Assert.Single(r.Next.MinorEventLog);
            Assert.Equal(MinorEventKind.Failure, e.Kind);
            Assert.Equal(2, e.Variant);
            Assert.Equal(7 % Dim.Markets, e.Target.Value);
            Assert.Equal(1, e.Target.Value);
        }

        [Fact]
        public void Rule1_DrawIsKeyedByTickMarketFamily_AndGenerationIsPurelyDeterministic()
        {
            // 発生判定は `PRNG(seed, Event, tick, market, family)` の鍵引きであり、同一状態から 2 回独立に
            // 1 ティック回しても、生成される事象が完全に一致する（再ロードで振り直せない）。
            WorldState s = EmptyWorldWithNoTriggers();
            TickResult r1 = Tick.Run(s, System.Array.Empty<ICommand>());
            TickResult r2 = Tick.Run(s, System.Array.Empty<ICommand>());
            Assert.Equal(r1.Next.MinorEventLog[0].Kind, r2.Next.MinorEventLog[0].Kind);
            Assert.Equal(r1.Next.MinorEventLog[0].Variant, r2.Next.MinorEventLog[0].Variant);
            Assert.Equal(r1.Next.MinorEventLog[0].Target, r2.Next.MinorEventLog[0].Target);
        }

        // ── 規則 2: 同一 (market,family) の候補は ID 昇順の 1 件に限る ────────────────
        [Fact]
        public void Rule2_WithinAFamily_PicksTheLowestIdVariant_WhenMultipleTriggersHold()
        {
            WorldState s = EmptyWorldWithNoTriggers();
            // 稼働率 ≥ 0.85 ⇒ headroom < 0.20 も同時に真になる（E1-1 と E1-3 が同時に成立する）。
            // ∴ SelectVariant は ID 昇順で E1-1（variant 1）を返さねばならない。
            GiveEquipmentAndLoad(s, market: 0, ageTicks: 1, loadFraction100: 90); // 90% 稼働率
            TickResult r = Tick.Run(s, System.Array.Empty<ICommand>());
            MinorEvent e = Assert.Single(r.Next.MinorEventLog);
            Assert.Equal(MinorEventKind.Failure, e.Kind);
            Assert.Equal(1, e.Variant);
        }

        /// <summary>市場 <paramref name="market"/> に設備を与え、指定の稼働率（load/capacity×100）にする。</summary>
        private static void GiveEquipmentAndLoad(WorldState s, int market, long ageTicks, long loadFraction100)
        {
            s.GenPerf[0] = Fx.One;   // `QualityIndex.Capacity` は世代 perf が正でなければ 0 を返す（判定記録に明記）
            int k = WorldState.IdxCMG(0, market, 0);
            s.Equip[k] = new Money(1_000_000_000);
            s.Stations[k] = new Money(1_000_000_000);   // 局の物量（r6）
            s.EquipAge[k] = new Fx(ageTicks * Fx.OneRaw);
            long capacity = QualityIndex.Capacity(s, 0, market);
            long load = capacity * loadFraction100 / 100;
            long perSeg = load / Dim.Segments;
            for (int seg = 0; seg < Dim.Segments; seg++) s.SubN[WorldState.IdxCMS(0, market, seg)] = perSeg;
        }

        // ── 規則 4: 同一 family を 3 ティック連続で提示しない ────────────────────────
        [Fact]
        public void Rule4_FamilyPresentedTwoTicksRunning_IsSkippedOnTheThird()
        {
            WorldState s = EmptyWorldWithNoTriggers();
            GiveEquipmentAndLoad(s, market: 0, ageTicks: 1, loadFraction100: 90); // Failure が毎ティック成立し続ける
            s.WageIndex = new Fx(Fx.OneRaw / 2);   // r=0.50<1.00 ⇒ Poaching-1 も常に成立する「次善」候補を用意する
            // Failure が直近 2 ティック連続で提示された、という履歴を直接構成する。
            s.FamilyPresentedRecent[WorldState.IdxFH((int)MinorEventKind.Failure, 0)] = true;
            s.FamilyPresentedRecent[WorldState.IdxFH((int)MinorEventKind.Failure, 1)] = true;

            TickResult r = Tick.Run(s, System.Array.Empty<ICommand>());
            MinorEvent e = Assert.Single(r.Next.MinorEventLog);
            // Failure（ブロック中）ではなく、なお成立している Poaching へ回っているはず。
            Assert.Equal(MinorEventKind.Poaching, e.Kind);
        }

        /// <summary>
        /// **規則 2 と規則 4 の境界（本担当の判断・判定記録に明記）**: 候補プール全体が空になった
        /// ときの既定候補（`E1-2`）は、規則 4 の「3 連続禁止」フィルタの**対象外**とする。
        /// `docs/core/game-design.md` 887-889 行の既定候補は「候補が本当に無い」ときの最終手段であり、
        /// 規則 4（単調化への対処）より「最低 1 件」（規則 2 本体の受入基準）を優先する。
        /// これが無いと、初期状態のように他に何も無い局面で規則 4 が発火すると
        /// 1 件も生成されず「最低 1 件」の受入基準に違反する。
        /// </summary>
        [Fact]
        public void Rule2vs4_DefaultCandidate_IsNotBlockedByRule4_WhenNoAlternativeExists()
        {
            WorldState s = EmptyWorldWithNoTriggers();   // 他に一切トリガが無い、真に候補 0 の世界
            s.FamilyPresentedRecent[WorldState.IdxFH((int)MinorEventKind.Failure, 0)] = true;
            s.FamilyPresentedRecent[WorldState.IdxFH((int)MinorEventKind.Failure, 1)] = true;

            TickResult r = Tick.Run(s, System.Array.Empty<ICommand>());
            MinorEvent e = Assert.Single(r.Next.MinorEventLog);   // 規則2「最低1件」は守られる
            Assert.Equal(MinorEventKind.Failure, e.Kind);
            Assert.Equal(2, e.Variant);
        }

        [Fact]
        public void Rule4_FamilyPresentedOnlyOnceRecently_IsNotYetBlocked()
        {
            WorldState s = EmptyWorldWithNoTriggers();
            GiveEquipmentAndLoad(s, market: 0, ageTicks: 1, loadFraction100: 90);
            s.FamilyPresentedRecent[WorldState.IdxFH((int)MinorEventKind.Failure, 0)] = true;
            // スロット 1（2 ティック前）は false のまま ∴ まだブロックされない。

            TickResult r = Tick.Run(s, System.Array.Empty<ICommand>());
            MinorEvent e = Assert.Single(r.Next.MinorEventLog);
            Assert.Equal(MinorEventKind.Failure, e.Kind);
        }

        // ── 規則 8: 繰り延べ中の (market,family) は抽選をスキップする ────────────────
        [Fact]
        public void Rule8_DeferredPairIsSkipped_EvenWhenItsTriggerStillHolds()
        {
            WorldState s = EmptyWorldWithNoTriggers();
            GiveEquipmentAndLoad(s, market: 0, ageTicks: 1, loadFraction100: 90); // Failure(m=0) が真であり続ける
            var preexisting = new MinorEvent
            {
                Id = EntityIdAllocator.Next(ref s.NextEntityId),
                Kind = MinorEventKind.Failure, Target = new EntityId(0),
                RaisedTick = new TickIndex(0), Resolved = false, Variant = 1, Choice = -1,
            };
            s.DeferredEvents.Add(preexisting);

            TickResult r = Tick.Run(s, System.Array.Empty<ICommand>());
            // 収入 0 ⇒ cap も budget も 0 ⇒ 既存の繰り延べも今ティック提示される。
            // ここで見たいのは「新規に生成された」もう 1 件が Failure(m=0) ではないこと
            // （規則 8 が (market=0, Failure) の抽選をスキップしているはず）。
            var newlyGenerated = r.Next.MinorEventLog.Where(e => e.Id != preexisting.Id).ToArray();
            Assert.Single(newlyGenerated);
            Assert.False(newlyGenerated[0].Kind == MinorEventKind.Failure && newlyGenerated[0].Target.Value == 0,
                "規則8: 繰り延べ中の (market=0, Failure) から新規候補が生成されてはならない");
        }

        // ── 規則 3: 合計影響上限（3.0%）に達したら繰り延べる ─────────────────────────
        [Fact]
        public void Rule3_OverBudget_DefersInsteadOfRaising()
        {
            WorldState s = EmptyWorldWithNoTriggers();
            // 収入 0 ⇒ 予算 0。しかし既存の繰り延べ（cap>0 相当）を 1 件持たせ、
            // 新規候補（cap=0 の Failure-2 既定）と合わせて処理させる——
            // 繰り延べ側の cap を 0 より大きくするため、収入を少し与える。
            GivePlayerRevenue(s, market: 0, priceRaw: 1_000_000, subs: 100);
            s.DeferredEvents.Add(new MinorEvent
            {
                Id = EntityIdAllocator.Next(ref s.NextEntityId),
                Kind = MinorEventKind.LocalPriceCut, Target = new EntityId(1),  // 2.0% cap
                RaisedTick = new TickIndex(-5), Resolved = false, Variant = 1, Choice = -1,
            });
            // 予算をゼロへ落とす細工: プレイヤーの売上をゼロへ戻さず、かわりに
            // 直近収入に対して 2.0% を超える cap を持つ事象だけを繰り延べ対象にする。
            // budget = 3.0%×revenue4、cap(E2-1)=2.0%×revenue4 なので通常は収まってしまう。
            // ∴ 同時に 2 件目（cap 1.5%）も積み、合計 3.5% > 3.0% を作る。
            s.DeferredEvents.Add(new MinorEvent
            {
                Id = EntityIdAllocator.Next(ref s.NextEntityId),
                Kind = MinorEventKind.LocalPriceCut, Target = new EntityId(2),
                RaisedTick = new TickIndex(-4), Resolved = false, Variant = 3, Choice = -1,  // 1.5% cap
            });

            TickResult r = Tick.Run(s, System.Array.Empty<ICommand>());
            // 2 件のうち合計で 3.0% を超える分は繰り延べに残る（消滅しない）。
            Assert.True(r.Next.DeferredEvents.Count >= 1,
                "規則3: 予算超過分は繰り延べ集合に残るはずが消えている");
            Assert.Contains(r.Events, ev => ev is MinorEventDeferred);
        }

        private static void GivePlayerRevenue(WorldState s, int market, long priceRaw, long subs)
        {
            for (int seg = 0; seg < Dim.Segments; seg++)
            {
                int k = WorldState.IdxCMS(0, market, seg);
                s.P[k] = new Money(priceRaw);
                s.SubN[k] = subs;
            }
        }

        // ── 規則 5: 同一 family の未対応（#99）が 4 件を超えるとエスカレーションする ────
        [Fact]
        public void Rule5_UnattendedBeyondFour_EscalatesInsteadOfPilingUpFurther()
        {
            WorldState s = EmptyWorldWithNoTriggers();
            GivePlayerRevenue(s, market: 0, priceRaw: 1_000_000, subs: 100);
            s.DeferredEvents.Add(new MinorEvent
            {
                Id = EntityIdAllocator.Next(ref s.NextEntityId),
                Kind = MinorEventKind.Failure, Target = new EntityId(0),
                RaisedTick = new TickIndex(-20), Resolved = false, Variant = 2, Choice = -1,   // 1.5%
            });
            s.DeferredEvents.Add(new MinorEvent
            {
                Id = EntityIdAllocator.Next(ref s.NextEntityId),
                Kind = MinorEventKind.Failure, Target = new EntityId(1),
                RaisedTick = new TickIndex(-19), Resolved = false, Variant = 2, Choice = -1,   // 1.5%（累計 3.0%）
            });
            // RegulatoryInquiry の繰り延べを 5 件（マーケット 0..4）持たせる ⇒ unattended=5 > 4。
            // 規則 3 の take(3) により、今ティック実際に処理される 3 件目はこのうち最古の 1 件
            // （上 2 件の Failure に次ぐ 3 番目）——累計 3.0%＋0.8% > 3.0% で確実に超過する。
            for (int m = 0; m < 5; m++)
                s.DeferredEvents.Add(new MinorEvent
                {
                    Id = EntityIdAllocator.Next(ref s.NextEntityId),
                    Kind = MinorEventKind.RegulatoryInquiry, Target = new EntityId(m),
                    RaisedTick = new TickIndex(-18 + m), Resolved = false, Variant = 1, Choice = -1,   // 0.8%
                });
            // 免許を 1 枚持たせ、エスカレーション先（violations）を観測可能にする。
            s.Licenses.Add(new License
            {
                Id = EntityIdAllocator.Next(ref s.NextEntityId), Holder = Player,
                Status = LicenseStatus.Active, Band = 0, Gen = 0,
                Expiry = new TickIndex(1000), Tier = 1, Milestones = System.Array.Empty<Milestone>(),
                GrantedTick = new TickIndex(0),
            });

            TickResult r = Tick.Run(s, System.Array.Empty<ICommand>());
            Assert.Contains(r.Events, ev => ev is MinorEventEscalated);
            License lic = r.Next.Licenses.Single(l => l.Id.Value == s.Licenses[0].Id.Value);
            Assert.True(lic.Violations > 0, "規則5: RegulatoryInquiry のエスカレーションは violations を上げるはず");
        }

        [Fact]
        public void Validate_UnknownEvent_IsRejectedObservably()
        {
            WorldState s = EmptyWorldWithNoTriggers();
            var cmd = new RespondToMinorEvent(Player, new EntityId(9999), 0);
            TickResult r = Tick.Run(s, new ICommand[] { cmd });
            Assert.Contains(r.Rejected, rej => rej.Reason == ReasonCode.MinorEventNotFound);
        }

        [Fact]
        public void Validate_AlreadyResolved_IsRejectedObservably()
        {
            WorldState s = EmptyWorldWithNoTriggers();
            s.MinorEventLog.Add(new MinorEvent
            {
                Id = new EntityId(500), Kind = MinorEventKind.Failure, Target = new EntityId(0),
                RaisedTick = new TickIndex(0), Resolved = true, Variant = 1, Choice = 0,
            });
            var cmd = new RespondToMinorEvent(Player, new EntityId(500), 0);
            TickResult r = Tick.Run(s, new ICommand[] { cmd });
            Assert.Contains(r.Rejected, rej => rej.Reason == ReasonCode.MinorEventAlreadyResolved);
        }

        [Fact]
        public void Validate_ChoiceOutOfRange_IsRejectedObservably()
        {
            WorldState s = EmptyWorldWithNoTriggers();
            s.MinorEventLog.Add(new MinorEvent
            {
                Id = new EntityId(500), Kind = MinorEventKind.Failure, Target = new EntityId(0),
                RaisedTick = new TickIndex(0), Resolved = false, Variant = 1, Choice = -1,
            }); // E1-1 は選択肢 2 本（0,1）
            var cmd = new RespondToMinorEvent(Player, new EntityId(500), 2);
            TickResult r = Tick.Run(s, new ICommand[] { cmd });
            Assert.Contains(r.Rejected, rej => rej.Reason == ReasonCode.MinorEventChoiceOutOfRange);
        }

        [Fact]
        public void Validate_NonPlayerCompany_IsRejectedObservably()
        {
            WorldState s = EmptyWorldWithNoTriggers();
            s.MinorEventLog.Add(new MinorEvent
            {
                Id = new EntityId(500), Kind = MinorEventKind.Failure, Target = new EntityId(0),
                RaisedTick = new TickIndex(0), Resolved = false, Variant = 1, Choice = -1,
            });
            var cmd = new RespondToMinorEvent(new EntityId(2), new EntityId(500), 0);   // AI 会社
            TickResult r = Tick.Run(s, new ICommand[] { cmd });
            Assert.Contains(r.Rejected, rej => rej.Reason == ReasonCode.MinorEventNotPlayerCompany);
        }

        // ── 応答の効果適用: 対応（S コスト支払い）と未対応（状態劣化）が両方観測できる ──
        [Fact]
        public void Apply_PayingChoice_PostsTheCashCost_AndResolvesCleanly()
        {
            WorldState s = EmptyWorldWithNoTriggers();
            GivePlayerRevenue(s, market: 0, priceRaw: 1_000_000, subs: 1000);
            Money cashBefore = s.Cash[0];
            s.MinorEventLog.Add(new MinorEvent
            {
                Id = new EntityId(500), Kind = MinorEventKind.Failure, Target = new EntityId(0),
                RaisedTick = new TickIndex(0), Resolved = false, Variant = 1, Choice = -1,
            }); // E1-1 choice 0 = 緊急修理（S2）
            var cmd = new RespondToMinorEvent(Player, new EntityId(500), 0);
            TickResult r = Tick.Run(s, new ICommand[] { cmd });

            MinorEvent after = r.Next.MinorEventLog.Single(e => e.Id.Value == 500);
            Assert.True(after.Resolved);
            Assert.Equal(0, after.Choice);
            Assert.Contains(r.Events, ev => ev is MinorEventResolved);
            // S2 の記帳（`FsLedgerTick`）に P-03（設備維持費）の仕訳が現れる。
            Assert.Contains(r.Next.FsLedgerTick, j => j.Account == Account.P03_EquipmentMaintenance);
        }

        [Fact]
        public void Apply_IgnoreChoice_DegradesSubscribers_WithoutPostingCash()
        {
            WorldState s = EmptyWorldWithNoTriggers();
            GivePlayerRevenue(s, market: 0, priceRaw: 1_000_000, subs: 1000);
            long subBefore = s.SubN[WorldState.IdxCMS(0, 0, 0)];
            s.MinorEventLog.Add(new MinorEvent
            {
                Id = new EntityId(500), Kind = MinorEventKind.Failure, Target = new EntityId(0),
                RaisedTick = new TickIndex(0), Resolved = false, Variant = 1, Choice = -1,
            }); // E1-1 choice 1 = 放置（なし）
            var cmd = new RespondToMinorEvent(Player, new EntityId(500), 1);
            TickResult r = Tick.Run(s, new ICommand[] { cmd });

            long subAfter = r.Next.SubN[WorldState.IdxCMS(0, 0, 0)];
            Assert.True(subAfter < subBefore, "規則の「放置」は加入者を減らすはず");
            Assert.DoesNotContain(r.Next.FsLedgerTick, j => j.Account == Account.P03_EquipmentMaintenance);
        }
    }
}
