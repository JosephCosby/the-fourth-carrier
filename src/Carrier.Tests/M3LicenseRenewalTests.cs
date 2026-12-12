using System;
using Carrier.Core.Commands;
using Carrier.Core.Law;
using Carrier.Core.Ledger;
using Carrier.Core.Model;
using Carrier.Core.Politics;
using Xunit;

namespace Carrier.Tests
{
    public class M3LicenseRenewalTests
    {
        private static readonly AuctionParams P = AuctionParams.Default;

        private const int Expiry = LawParams.TLic;

        [Fact]
        public void LIC7_Denial_LeavesExpired_AndIsNotCountedAsASanction()
        {
            WorldState s = M3Fixture.New(21);
            EntityId id = M3Fixture.Grant(s, 0, 0, 0, 2, 1_000_000);   // 高ティア ＝ cov 0 では必ず未達
            int i = LicenseRules.IndexOf(s, id);
            License before = s.Licenses[i];
            before.RenewalCount = 3; before.Violations = 5; before.SanctionStep = 1; before.CurrentSanctionStep = 1;
            s.Licenses[i] = before;

            s.Tick = new TickIndex(Expiry);
            var (buf, ev) = M3Fixture.Buffers();
            RenewalDenial d = LicenseRenewalReview.Review(s, i, M3Fixture.P(), new Money(1_000_000), false, buf, ev);

            Assert.Equal(RenewalDenial.MilestonesUnmet, d);
            License after = s.Licenses[i];
            Assert.Equal(LicenseStatus.Expired, after.Status);
            Assert.NotEqual(LicenseStatus.Returned, after.Status);       // AT-15 の自発的返上と別
            Assert.NotEqual(LicenseStatus.Revoked, after.Status);        // LIC-10 第 5 段の制裁と別
            Assert.Equal(EntityId.None, after.Holder);
            Assert.Equal(0, s.ScoreAcc.LicenseRevokedCount);             // ★制裁として計上しない

            // 生涯値は 1 つも動かない（LIC-13b／LIC-13c）
            Assert.Equal(id, after.Id);
            Assert.Equal(3, after.RenewalCount);
            Assert.Equal(5, after.Violations);
            Assert.Equal(1, after.SanctionStep);

            // AUC-17 の射程に入る（＝ 再供給される）
            Assert.True(LicenseRules.IsReturnedToRegulator(after.Status));
            Assert.Equal(1, M3Fixture.CountEvents<LawEvent.LicenseRenewalDenied>(ev));
            Assert.Equal(1, M3Fixture.CountEvents<LawEvent.LicenseExpired>(ev));
            Assert.Equal(1, M3Fixture.CountEvents<LawEvent.LotReturnedToRegulator>(ev));
        }

        /// <summary>適格なら更新される（失効しない）。LIC-8: 有効期間 +T_lic・更新回 +1。</summary>
        [Fact]
        public void LIC7_EligibleLicense_IsRenewed_NotExpired()
        {
            WorldState s = M3Fixture.New(22);
            EntityId id = M3Fixture.Grant(s, 0, 0, 0, 0, 1_000_000);
            M3Fixture.SetCovAll(s, 0, 9_500);
            var (buf, ev) = M3Fixture.Buffers();
            LicenseRules.EvaluateMilestones(s, 0, ev);

            s.Tick = new TickIndex(Expiry);
            int i = LicenseRules.IndexOf(s, id);
            RenewalDenial d = LicenseRenewalReview.Review(s, i, M3Fixture.P(), new Money(1_000_000), false, buf, ev);

            Assert.Equal(RenewalDenial.None, d);
            License after = s.Licenses[i];
            Assert.Equal(LicenseStatus.Active, after.Status);
            Assert.Equal(Expiry + LawParams.TLic, after.Expiry.Value);
            Assert.Equal(1, after.RenewalCount);
            Assert.Equal(0, M3Fixture.CountEvents<LawEvent.LicenseExpired>(ev));
        }

        [Fact]
        public void LIC7_RenewalSucceedsThroughTheDriver_WithTheRealVpub()
        {
            WorldState s = M3AuctionFixture.Create();
            EntityId licId = AddExpiringLicense(s, band: 0, gen: 2, holderSlot: 0, expiry: 5);
            int i = LicenseRules.IndexOf(s, licId);
            License lic = s.Licenses[i];
            lic.Tier = AuctionParams.TierLow;
            for (int k = 0; k < lic.Milestones.Length; k++)          // 義務を満たした世界
            { Milestone m = lic.Milestones[k]; m.Met = true; lic.Milestones[k] = m; }
            s.Licenses[i] = lic;
            int renewalCountBefore = lic.RenewalCount;

            Money vPub = AuctionValuation.ComputeVpub(s, AuctionParams.Default, 2);
            Assert.True(LicenseFees.RenewalFee(vPub) <= s.Cash[0],
                $"更新料 {LicenseFees.RenewalFee(vPub).Raw} が現金 {s.Cash[0].Raw} を超えている "
                + "—— この局面では LIC-7 条件 3 により更新が構造的に不可能である");

            var buf = new LedgerBuffer();
            var ev = new EventBuffer();
            s.Tick = new TickIndex(5);
            s.Phase = new Phase(AuctionCalendar.PhaseOf(s.Tick));
            LicenseRenewalCycle.Step(s, AuctionParams.Default, buf, ev);   // ★駆動部そのもの

            License after = s.Licenses[LicenseRules.IndexOf(s, licId)];
            Assert.Equal(LicenseStatus.Active, after.Status);              // 失効していない
            Assert.Equal(5 + LawParams.TLic, after.Expiry.Value);          // LIC-8: +T_lic
            Assert.Equal(renewalCountBefore + 1, after.RenewalCount);      // LIC-13b: 単調非減少
            Assert.Equal(1, M3Fixture.CountEvents<LawEvent.LicenseRenewed>(ev));
            Assert.Equal(0, M3Fixture.CountEvents<LawEvent.LicenseExpired>(ev));
            // 更新料は **A-05（資産計上・借方正）／現金は S6 で同額の減**
            // （LIC-6・`42` §7 の P-18 注記「年次免許料**のみ**が期間費用」）
            Money fee = LicenseFees.RenewalFee(vPub);
            Assert.Equal(fee.Raw, M3Fixture.Sum(buf, Account.A05_LicenseIntangible).Raw);
            Assert.Equal(-fee.Raw, M3Fixture.CashSum(buf, FsCode.S6).Raw);
        }

        /// <summary>
        /// **審査の到来判定は `≥` である**（`==` ではない）。
        /// 1 ティックでも取りこぼすと免許が不死になり、`Expired` を書く経路が二度と来ない。
        /// **「今たまたま毎ティック呼ばれている」に依存させない。**
        /// </summary>
        [Fact]
        public void LIC7_DueAt_CatchesEveryTickAtOrAfterExpiry()
        {
            WorldState s = M3Fixture.New(23);
            M3Fixture.Grant(s, 0, 0, 0, 0, 1_000_000);
            License lic = s.Licenses[0];
            Assert.False(LicenseRenewalReview.DueAt(in lic, new TickIndex(Expiry - 1)));
            Assert.True(LicenseRenewalReview.DueAt(in lic, new TickIndex(Expiry)));
            Assert.True(LicenseRenewalReview.DueAt(in lic, new TickIndex(Expiry + 1)));
            Assert.True(LicenseRenewalReview.DueAt(in lic, new TickIndex(Expiry + 137)));

            lic.Status = LicenseStatus.Expired;                          // 既に失効したものは審査しない
            Assert.False(LicenseRenewalReview.DueAt(in lic, new TickIndex(Expiry + 1)));
        }

        // ══════════════════════════════════════════════════════════════════════
        //  B. end-to-end —— 更新拒否 → Expired → AUC-17 → 次のオークションのロット
        // ══════════════════════════════════════════════════════════════════════

        /// <summary>
        /// **★本作業の中心の検査★**
        /// **更新拒否 → `Expired` → AUC-17 の射程 → 滞留計数 → 次の通常オークションのロット → 再付与**を
        /// **実経路で 1 本に通す**（`AuctionEngine.Step` をティックごとに回す。免許側の関数を直接叩かない）。
        ///
        /// 対照は「更新拒否が 1 件も起きない同じ世界」であり、**差はロット 1 枚**である。
        /// **この差が出なければ、更新拒否された電波は誰にも再配分されない。**
        /// </summary>
        [Fact]
        public void LIC7_DeniedRenewal_ReachesTheNextAuctionLot_AndIsRegranted_EndToEnd()
        {
            // ── 対照: 更新拒否が起きない世界 ────────────────────────────────
            WorldState baseline = M3AuctionFixture.Create();
            var evBase = new EventBuffer();
            baseline.Tick = new TickIndex(11);
            AuctionAnnounce.Announce(baseline, P, evBase);
            int lotsWithoutExpiry = AuctionAnnounce.CountLots(baseline, 0);
            Assert.Equal(3, lotsWithoutExpiry);                       // AUC-4: 5−1 を INV-LOT で 3 に

            // ── 本番: 帯域 0・世代 2 の免許が t = 5 に満了し、義務未達で更新拒否される ──
            WorldState s = M3AuctionFixture.Create();
            EntityId licId = AddExpiringLicense(s, band: 0, gen: 2, holderSlot: 0, expiry: 5);
            Assert.Equal(5, AuctionValuation.CountActiveLicensedOperators(s));   // n_op は動かない

            var buf = new LedgerBuffer();
            var ev = new EventBuffer();
            for (int t = 0; t <= 11; t++)
            {
                s.Tick = new TickIndex(t);
                s.Phase = new Phase(AuctionCalendar.PhaseOf(s.Tick));
                AuctionLotSupply.Step(s, P, ev);                      // Tick.cs T8 と同じ順序
                AuctionEngine.Step(s, P, buf, ev);                    // ⓪ LIC-7 → 通常/臨時の phase 分岐

                if (t < 5) Assert.Equal(LicenseStatus.Active, StatusOf(s, licId));
                if (t >= 5) Assert.Equal(LicenseStatus.Expired, StatusOf(s, licId));   // ★遷移
            }

            // ① 更新拒否 → Expired（制裁ではない）
            Assert.Equal(1, M3Fixture.CountEvents<LawEvent.LicenseExpired>(ev));
            Assert.Equal(0, s.ScoreAcc.LicenseRevokedCount);
            // ② AUC-17 の射程に入る
            Assert.True(LicenseRules.IsReturnedToRegulator(StatusOf(s, licId)));
            Assert.Equal(1, AuctionLotSupply.Stagnant(s, 0));
            // ③ 次の通常オークションの供出に加わる（新規だけで INV-LOT の上限に届くので、新規 4 ＋返還 1 のうち 2 枚は繰越・4C）
            int lotsWithExpiry = AuctionAnnounce.CountLots(s, 0);
            Assert.Equal(lotsWithoutExpiry, lotsWithExpiry);
            int carriedLots = 0;
            foreach (Lot l in s.CarriedLots) if (l.Band == 0) carriedLots++;
            Assert.Equal(2, carriedLots);
            Assert.True(AuctionInvariants.CheckInvLot(s, 0, out string detail), detail);

            // ④ そのロットが落札されると、**同じ免許が**再付与される（LIC-13c・AUC-17a）
            Lot returned = LastLotOf(s, band: 0);
            int i = LicenseRules.IndexOf(s, licId);
            License beforeGrant = s.Licenses[i];
            AuctionSettlement.GrantLicense(s, in returned, new EntityId(2), ev);

            License after = s.Licenses[LicenseRules.IndexOf(s, licId)];
            Assert.Equal(licId, after.Id);                            // 免許 ID は不変
            Assert.Equal(LicenseStatus.Active, after.Status);         // 電波が使われる状態に戻った
            Assert.Equal(new EntityId(2), after.Holder);
            Assert.Equal(beforeGrant.RenewalCount, after.RenewalCount);   // 生涯値は保存（洗い流されない）
            Assert.Equal(beforeGrant.Violations, after.Violations);
            Assert.Equal(beforeGrant.SanctionStep, after.SanctionStep);
            Assert.Equal(s.Tick + LawParams.TLic, after.Expiry);          // AUC-17a: 常に新規 T_lic
        }

        /// <summary>
        /// **★陽性対照 ①★ 遷移そのものを外すと電波は永久に戻らない。**
        /// LIC-7 の審査を 1 度も走らせない世界（＝ 本作業の前の実装）を **5 周期**回す ——
        /// 免許は満了後も `Active` のまま留まり、**滞留は常に 0・ロットは 1 枚も増えない。**
        /// これが「電波が恒久的に遊休化する」の実体である（F-10 と同型）。
        /// </summary>
        [Fact]
        public void PositiveControl_WithoutTheRenewalReview_TheSpectrumIsIdleForever()
        {
            WorldState s = M3AuctionFixture.Create();
            EntityId licId = AddExpiringLicense(s, band: 0, gen: 2, holderSlot: 0, expiry: 5);
            var ev = new EventBuffer();

            for (int cycle = 0; cycle < 5; cycle++)
            {
                // **`AuctionEngine.Step` を通さない** ＝ LIC-7 の駆動部が存在しない世界
                s.Tick = new TickIndex(11 + AuctionCalendar.CycleTicks * cycle);
                s.Phase = new Phase(AuctionCalendar.PhaseOf(s.Tick));
                AuctionAnnounce.Announce(s, P, ev);

                Assert.Equal(LicenseStatus.Active, StatusOf(s, licId));         // 満了しても Active のまま
                Assert.False(LicenseRules.IsReturnedToRegulator(StatusOf(s, licId)));
                Assert.Equal(0, AuctionLotSupply.Stagnant(s, 0));               // ★誰も数えない

                // ★初回の告知でロットは **2 枚**（AUC-4 の新規供出分のみ・INV-LOT の上限。資格者は世代 2 を持たない AI 3 社で、
                //   同じ帯域・世代を持つ自社は数えない AUC-7b）—— **返還由来の 1 枚が永久に出てこない。**
                if (cycle == 0) Assert.Equal(2, AuctionAnnounce.CountLots(s, 0));
            }

            Assert.False(LicenseRules.NoActiveLicenseOutlivesExpiry(s, out string detail));
            Assert.Contains("遊休化", detail);
        }

        /// <summary>
        /// **★陽性対照 ②★ 述語を 2 値に狭めると、`Expired` になった免許がロット化から落ちる。**
        /// F-26 の実体を、**LIC-7 が実装された後の世界**で再現する
        /// （以前は「`Expired` を書く経路が無い」ため潜在的だった）。
        /// `SupplyReturnedLicenses` は `stagnant &lt;= 0` で即 return するため、**ロットは 1 枚も増えない。**
        /// </summary>
        [Fact]
        public void PositiveControl_TwoValuePredicate_DropsTheExpiredLicenseFromTheLotSupply()
        {
            WorldState s = M3AuctionFixture.Create();
            EntityId licId = AddExpiringLicense(s, band: 0, gen: 2, holderSlot: 0, expiry: 5);
            var buf = new LedgerBuffer();
            var ev = new EventBuffer();
            s.Tick = new TickIndex(5);
            s.Phase = new Phase(AuctionCalendar.PhaseOf(s.Tick));
            AuctionEngine.Step(s, P, buf, ev);
            Assert.Equal(LicenseStatus.Expired, StatusOf(s, licId));

            // 正しい述語（3 経路）
            Assert.Equal(1, AuctionLotSupply.Stagnant(s, 0));

            // 変異述語（`41` v1.1.11 ／ `40-03` §3.9 が書いていた 2 値）
            int mutant = 0;
            for (int i = 0; i < s.Licenses.Count; i++)
            {
                License l = s.Licenses[i];
                if (l.Band != 0) continue;
                if (l.Status == LicenseStatus.Returned || l.Status == LicenseStatus.Revoked) mutant++;
            }
            Assert.Equal(0, mutant);
            Assert.True(mutant < AuctionLotSupply.Stagnant(s, 0),
                "陽性対照: 2 値の定義では更新拒否された免許が滞留から抜ける");
        }

        [Fact]
        public void INV_LIC_EXP_FiresWhenTheRenewalReviewIsSkipped_WhileTheLedgerIsUntouched()
        {
            WorldState s = M3Fixture.New(31);
            M3Fixture.Grant(s, 0, 0, 0, 2, 1_000_000);          // 高ティア ＝ 未達 → 満了時に更新拒否
            M3Fixture.Grant(s, 1, 1, 0, 0, 500_000);
            for (int c = 0; c < Dim.Companies; c++)
            {
                M3Fixture.SetCovAll(s, c, 2_000);
                for (int m = 0; m < Dim.Markets; m++)
                {
                    M3Fixture.SetSubs(s, c, m, 1_000 + 37 * c + 11 * m);
                    M3Fixture.SetPrice(s, c, m, 100);
                }
            }

            for (int t = 0; t < 45; t++)
            {
                s = Carrier.Core.TickPipeline.Tick.Run(s, Array.Empty<ICommand>()).Next;
                Assert.True(LicenseRules.NoActiveLicenseOutlivesExpiry(s, out string d), d);
            }
            Assert.Equal(45, s.Tick.Value);                     // ★(b) 対照が成立する t

            // 少なくとも 1 枚が満了を迎え、`Expired` を経て AUC-17 の射程に入っていること
            // （＝ この 45 ティックで LIC-7 が実際に発動している。空回りの検査ではない）
            int returnedToRegulator = 0;
            for (int i = 0; i < s.Licenses.Count; i++)
                if (LicenseRules.IsReturnedToRegulator(s.Licenses[i].Status)) returnedToRegulator++;
            Assert.True(returnedToRegulator > 0, "45 ティックで満了が 1 件も起きていない —— 対照が成立していない");

            // ── ここから発報実証 ────────────────────────────────────────────
            long[] cashBefore = Snapshot(s.Cash);
            long[] acctBefore = Snapshot(s.Accounts);
            int ledgerBefore = s.FsLedgerTick.Count;

            // 「LIC-7 が走らなかった」状態を注入する（＝ 満了を過ぎた免許が Active のまま残る）
            int k = FirstIndexOfReturned(s);
            License l = s.Licenses[k];
            l.Status = LicenseStatus.Active;
            l.Holder = M3Fixture.Id(s, 0);
            l.Expiry = new TickIndex(s.Tick.Value - 1);         // 満了は過去
            s.Licenses[k] = l;

            // (a) 恒等式側 —— 会計量は 1 つも動いていない
            Assert.Equal(cashBefore, Snapshot(s.Cash));
            Assert.Equal(acctBefore, Snapshot(s.Accounts));
            Assert.Equal(ledgerBefore, s.FsLedgerTick.Count);
            // (a) 当該検査側 —— **これだけが落ちる**
            Assert.False(LicenseRules.NoActiveLicenseOutlivesExpiry(s, out string fired));
            Assert.Contains("INV-LIC-EXP", fired);
        }

        [Fact]
        public void D2_27_TheStatusPredicateHasExactlyOneDefinition()
        {
            foreach (LicenseStatus st in Enum.GetValues<LicenseStatus>())
                Assert.Equal(LicenseRules.IsReturnedToRegulator(st),
                             AuctionLotSupply.IsReturnedToRegulator(st));

            // 規則の中身（`33` L569-570 の 3 経路）
            Assert.True(LicenseRules.IsReturnedToRegulator(LicenseStatus.Revoked));    // 剥奪
            Assert.True(LicenseRules.IsReturnedToRegulator(LicenseStatus.Returned));   // 返上
            Assert.True(LicenseRules.IsReturnedToRegulator(LicenseStatus.Expired));    // 更新拒否
            Assert.False(LicenseRules.IsReturnedToRegulator(LicenseStatus.Active));
            Assert.True(LicenseRules.IsActive(LicenseStatus.Active));
            foreach (LicenseStatus st in Enum.GetValues<LicenseStatus>())
                Assert.NotEqual(LicenseRules.IsActive(st), LicenseRules.IsReturnedToRegulator(st));
        }

        // ── 補助 ────────────────────────────────────────────────────────────

        /// <summary>
        /// 帯域・世代を指定して「満了が来る免許」を 1 枚置く。
        /// 保有者は**既に別帯域の免許を持つ会社**にする —— `n_op`（AUC-4 の入力）を動かさないため。
        /// </summary>
        private static EntityId AddExpiringLicense(WorldState s, int band, int gen, int holderSlot, int expiry)
        {
            var lic = new License
            {
                Id = EntityIdAllocator.Next(ref s.NextEntityId),
                Holder = new EntityId(holderSlot + 1),
                Status = LicenseStatus.Active,
                Band = band,
                Gen = gen,
                Expiry = new TickIndex(expiry),
                Tier = AuctionParams.TierHigh,                 // cov 0 の fixture では必ず未達
                Milestones = AuctionLicenseTerms.MakeMilestones(
                    new TickIndex(expiry - LawParams.TLic), AuctionParams.TierHigh),
                VPubFrozen = new Money(1_000_000),
                GrantedTick = new TickIndex(expiry - LawParams.TLic),
                RenewalCount = 2,
                Violations = 4,
                SanctionStep = 1,
            };
            s.Licenses.Add(lic);
            return lic.Id;
        }

        private static LicenseStatus StatusOf(WorldState s, EntityId id)
            => s.Licenses[LicenseRules.IndexOf(s, id)].Status;

        private static Lot LastLotOf(WorldState s, int band)
        {
            for (int i = s.ActiveLots.Count - 1; i >= 0; i--)
                if (s.ActiveLots[i].Band == band) return s.ActiveLots[i];
            throw new InvalidOperationException($"帯域 {band} のロットが無い");
        }

        private static int FirstIndexOfReturned(WorldState s)
        {
            for (int i = 0; i < s.Licenses.Count; i++)
                if (LicenseRules.IsReturnedToRegulator(s.Licenses[i].Status)) return i;
            throw new InvalidOperationException("規制当局に戻った免許が無い");
        }

        private static long[] Snapshot(Money[] a)
        {
            var v = new long[a.Length];
            for (int i = 0; i < a.Length; i++) v[i] = a[i].Raw;
            return v;
        }
    }
}
