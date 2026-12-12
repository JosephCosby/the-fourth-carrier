using System;
using System.Collections.Generic;
using Carrier.Core.Ai;
using Carrier.Core.Commands;
using Carrier.Core.Law;
using Carrier.Core.Ledger;
using Carrier.Core.Model;
using Carrier.Core.Politics;
using Xunit;

namespace Carrier.Tests
{
    /// <summary>
    /// 入札の逆起こしで見つけた 3 件（C1 世代違いの返還免許が滞留から抜けない・C2 臨時の段が告知の決済の時刻を無視する・
    /// A1 名簿が入札できない AI も数える）を、直す前に落ちる形で固定する。「前提:」の Assert は固定具の確かめで、落ちる理由ではない。
    /// </summary>
    public class AuctionReverseCheckFixTests
    {
        private static readonly AuctionParams P = AuctionParams.Default;

        private static License Returned(WorldState s, int band, int gen, LicenseStatus st = LicenseStatus.Returned)
            => new License
            {
                Id = EntityIdAllocator.Next(ref s.NextEntityId),
                Holder = EntityId.None, Status = st,
                Band = band, Gen = gen, Tier = AuctionParams.TierLow,
                Milestones = AuctionLicenseTerms.MakeMilestones(new TickIndex(0), AuctionParams.TierLow),
            };

        private static int CarriedIn(WorldState s, int band)
        {
            int n = 0;
            foreach (Lot l in s.CarriedLots) if (l.Band == band) n++;
            return n;
        }

        private static void Step(WorldState s, int tick, LedgerBuffer buf, EventBuffer ev)
        {
            s.Tick = new TickIndex(tick);
            AuctionEngine.Step(s, P, buf, ev);
            M3AuctionFixture.CloseBondAccounts(s, buf);
        }

        /// <summary>入札余力を現金だけにする（固定具の借入枠は実際には借りられず、余力いっぱいの落札が決済不能になるため）。</summary>
        private static void CashOnly(WorldState s)
        {
            for (int c = 0; c < Dim.Companies; c++) { s.Cash[c] += s.Undrawn[c]; s.Undrawn[c] = Money.Zero; }
        }

        private static void NoFunds(WorldState s, int c)
        {
            s.Cash[c] = Money.Zero;
            s.Undrawn[c] = Money.Zero;
        }

        // ══════════════════════════════════════════════════════════════════════
        //  C1 世代違いの返還免許（LIC-13c・AUC-17・AUC-17c）
        // ══════════════════════════════════════════════════════════════════════

        /// <summary>今の世代のロットとして売った古い世代の返還免許は、その記録を使い直し世代をロットの世代に移す（ID・更新回・違反履歴は保つ）。</summary>
        [Fact]
        public void Lic13c_RegrantOfOlderGenReturnedLicense_ReusesSameIdAndMovesToLotGen()
        {
            var s = M3AuctionFixture.Create();
            License older0 = Returned(s, 0, 0);
            older0.Violations = 2; older0.RenewalCount = 1;
            License older1 = Returned(s, 0, 1);
            s.Licenses.Add(older0);
            s.Licenses.Add(older1);
            Assert.True(older0.Id.Value < older1.Id.Value, "前提: 若い ID の記録が先");
            int countBefore = s.Licenses.Count;
            var winner = new EntityId(2);   // 会社 1（世代 2 を持たない）

            EntityId got = LicenseGrant.Grant(s, 0, 2, AuctionParams.TierLow, new Money(1_000_000), winner, new EventBuffer());

            Assert.True(got.Value == older0.Id.Value,
                $"帯域 0 の返還の記録（世代 0 の ID {older0.Id.Value}・世代 1 の ID {older1.Id.Value}）を使い直さず、世代 2 の新しい免許 ID {got.Value} を採番した（直す前の Grant は同じ世代の記録しか探さない）");
            Assert.True(s.Licenses.Count == countBefore, $"免許の記録が {countBefore} から {s.Licenses.Count} に増えた（返還の記録が残る）");
            License l = s.Licenses[LicenseRules.IndexOf(s, got)];
            Assert.Equal(LicenseStatus.Active, l.Status);
            Assert.Equal(2, l.Gen);
            Assert.Equal(winner, l.Holder);
            Assert.Equal(2, l.Violations);
            Assert.Equal(1, l.RenewalCount);
            Assert.Equal(LicenseStatus.Returned, s.Licenses[LicenseRules.IndexOf(s, older1.Id)].Status);
        }

        /// <summary>同じ世代の返還の記録があれば、ID の若い古い世代の記録より先に使う（直す前も後も通る）。</summary>
        [Fact]
        public void Lic13c_Regrant_PrefersSameGenReturnedRecord()
        {
            var s = M3AuctionFixture.Create();
            License older = Returned(s, 0, 1);
            License same = Returned(s, 0, 2);
            s.Licenses.Add(older);
            s.Licenses.Add(same);
            Assert.True(older.Id.Value < same.Id.Value, "前提: 古い世代の記録の ID が若い");

            EntityId got = LicenseGrant.Grant(s, 0, 2, AuctionParams.TierLow, new Money(1_000_000), new EntityId(2), new EventBuffer());

            Assert.Equal(same.Id, got);
            Assert.Equal(LicenseStatus.Returned, s.Licenses[LicenseRules.IndexOf(s, older.Id)].Status);
            Assert.Equal(1, s.Licenses[LicenseRules.IndexOf(s, older.Id)].Gen);
        }

        /// <summary>
        /// 通常の競りで売れた世代違いの返還免許は滞留から抜け、次の告知で二度供出されない。
        /// 売れ残りの繰越が滞留を隠さないよう、全ロットが売れる形（参入候補 5・6 を開放プールの適格に・既存 3・4 の免許を外す）にする。
        /// 同じ手順を世代 2 の返還で回した対照の世界と比べる。
        /// </summary>
        [Fact]
        public void Auc17_OlderGenReturn_IsSuppliedOnceNotAfterSale()
        {
            (int stagnant, int licenses, int addedOnResupply, EntityId recId, WorldState s) Run(int returnGen)
            {
                var s = M3AuctionFixture.Create();
                CashOnly(s);
                for (int c = 5; c <= 6; c++) { Company co = s.CompaniesArr[c]; co.EverHeldLicense = true; s.CompaniesArr[c] = co; }
                s.Licenses.RemoveAll(l => l.Holder == new EntityId(4) || l.Holder == new EntityId(5));   // 会社 3・4 の免許
                License rec = Returned(s, 0, returnGen);
                s.Licenses.Add(rec);
                Assert.True(AuctionLotSupply.Stagnant(s, 0) == 1, "前提: 帯域 0 の滞留 1");

                var buf = new LedgerBuffer();
                var ev = new EventBuffer();
                Step(s, 11, buf, ev);
                int newLots = AuctionValuation.CountActiveLicensedOperators(s) - 1;
                Assert.True(AuctionAnnounce.CountLots(s, 0) + CarriedIn(s, 0) == newLots + 1,
                    $"前提: 返還が 1 回供出される（新規 {newLots}＋返還 1・実際 {AuctionAnnounce.CountLots(s, 0)}＋繰越 {CarriedIn(s, 0)}）");
                Assert.True(CarriedIn(s, 0) == 0, "前提: 告知で繰越に回らない");
                int lots = AuctionAnnounce.CountLots(s, 0);

                Step(s, 15, buf, ev);
                Step(s, 18, buf, ev);
                Step(s, 19, buf, ev);
                int sold = 0;
                foreach (var e in ev.Items) if (e is AuctionEvent.AuctionResult r && r.Band == 0) sold++;
                Assert.True(sold == lots && CarriedIn(s, 0) == 0, $"前提: 帯域 0 の {lots} 枚が全部売れる（落札 {sold}・繰越 {CarriedIn(s, 0)}）");

                int before = AuctionAnnounce.CountLots(s, 0);
                AuctionAnnounce.SupplyReturnedLicenses(s, 0, AuctionCalendar.GenOf(s), new Money(1), new Money(1), AuctionParams.TierLow, Money.Zero);
                int added = AuctionAnnounce.CountLots(s, 0) - before;
                return (AuctionLotSupply.Stagnant(s, 0), s.Licenses.Count, added, rec.Id, s);
            }

            var control = Run(2);
            Assert.True(control.stagnant == 0, "前提: 同じ世代の返還は売れた後に滞留から抜ける（対照）");
            var got = Run(1);

            Assert.True(got.addedOnResupply == control.addedOnResupply,
                $"売れた後の帯域 0 の返還の供出が {got.addedOnResupply} 枚（対照 {control.addedOnResupply}）。世代 1 の返還の記録が Returned のまま残り、次の告知で同じ免許がもう一度ロットになる");
            Assert.True(got.stagnant == control.stagnant,
                $"売れた後の帯域 0 の滞留が {got.stagnant}（対照 {control.stagnant}）。落札は世代 2 の新しい免許を採番し、世代 1 の記録を使い直さない");
            Assert.True(got.licenses == control.licenses, $"免許の記録 {got.licenses} 件（対照 {control.licenses}）");
            License rec1 = got.s.Licenses[LicenseRules.IndexOf(got.s, got.recId)];
            Assert.Equal(LicenseStatus.Active, rec1.Status);
            Assert.Equal(2, rec1.Gen);
        }

        /// <summary>AUC-8c ③: 停止中に告知された臨時は、決済の期が停止の終わりを越えても決済まで入札できない（告知の数え方と入札の資格をそろえる）</summary>
        [Fact]
        public void Auc8c_SuspensionAtExtraordinaryNotice_LastsUntilItsSettle()
        {
            var s = M3AuctionFixture.Create();
            CashOnly(s);
            var buf = new LedgerBuffer();
            var ev = new EventBuffer();
            const int band = 3;
            for (int i = 0; i < 3; i++) s.Licenses.Add(Returned(s, band, 1));
            s.Tick = new TickIndex(7);
            AuctionLotSupply.Step(s, P, ev);
            Assert.True(s.ExtraordinaryPending[band], "前提: 臨時が予告される");

            s.BidderSuspendedUntil[1] = 19;   // 臨時の告知（18）の次の期で明けるはずの停止
            Step(s, 18, buf, ev);
            Assert.True(AuctionAnnounce.CountLots(s, band) > 0, "前提: 臨時のロットが供出される");
            Assert.Equal(26, s.BidderSuspendedUntil[1]);   // 臨時の決済（次の phase 6）まで延びる
            Step(s, 22, buf, ev);
            Step(s, 25, buf, ev);
            Assert.Equal(0, s.Bids[1].Raw);
            Assert.False(AuctionBidding.IsEligible(s, 1, PoolKind.Normal));
        }

        /// <summary>M3AuctionMechanismTests の臨時の通しを世代 1 の返還で回す。売れた分だけ滞留が減り、次のティックに臨時を立て直さない。</summary>
        [Fact]
        public void Auc17e_ExtraordinaryWithOlderGenReturns_ClearsStagnationAfterSale()
        {
            var s = M3AuctionFixture.Create();
            CashOnly(s);
            var buf = new LedgerBuffer();
            var ev = new EventBuffer();
            const int band = 3;
            Assert.False(AuctionLotSupply.HasScheduledAuction(s, band));
            for (int i = 0; i < 3; i++) s.Licenses.Add(Returned(s, band, 1));
            Assert.Equal(3, AuctionLotSupply.Stagnant(s, band));

            s.Tick = new TickIndex(7);
            AuctionLotSupply.Step(s, P, ev);
            Assert.True(s.ExtraordinaryPending[band], "前提: 臨時が予告される");

            Step(s, 18, buf, ev);
            Assert.True(AuctionAnnounce.CountLots(s, band) > 0, "前提: 臨時のロットが供出される");
            Step(s, 22, buf, ev);
            Step(s, 25, buf, ev);
            Step(s, 26, buf, ev);
            Assert.False(s.ExtraordinaryPending[band], "前提: 決済で予告の旗が下りる");
            int winners = 0;
            foreach (var e in ev.Items) if (e is AuctionEvent.AuctionResult r && r.Band == band) winners++;
            Assert.True(winners >= 1, "前提: 臨時で 1 枚以上売れる");

            int stagnant = AuctionLotSupply.Stagnant(s, band);
            var ev2 = new EventBuffer();
            s.Tick = new TickIndex(27);
            AuctionLotSupply.Step(s, P, ev2);
            bool reNoticed = false;
            foreach (var e in ev2.Items) if (e is AuctionEvent.ExtraordinaryAuctionNoticed n && n.Band == band) reNoticed = true;

            Assert.True(stagnant == 3 - winners,
                $"臨時で {winners} 枚売れた後も帯域 {band} の滞留が {stagnant}（期待 {3 - winners}）。世代 1 の返還の記録が使い直されず Returned のまま残る");
            Assert.False(reNoticed, $"決済の次のティックに帯域 {band} の臨時をもう一度予告した（滞留 {stagnant}・繰越 {CarriedIn(s, band)}）");
        }

        /// <summary>臨時で売れ残ったロットは繰越になり、繰越が代表している返還は滞留に数えない（臨時を立て直さない）。</summary>
        [Fact]
        public void Auc17c_UnsoldExtraordinaryLots_DoNotReNotice()
        {
            var s = M3AuctionFixture.Create();
            for (int c = 0; c < Dim.Companies; c++) NoFunds(s, c);
            var buf = new LedgerBuffer();
            var ev = new EventBuffer();
            const int band = 3;
            for (int i = 0; i < 3; i++) s.Licenses.Add(Returned(s, band, 2));   // 今の世代（C1 と切り離す）

            s.Tick = new TickIndex(7);
            AuctionLotSupply.Step(s, P, ev);
            Assert.True(s.ExtraordinaryPending[band], "前提: 臨時が予告される");
            Step(s, 18, buf, ev);
            int lots = AuctionAnnounce.CountLots(s, band);
            Assert.True(lots > 0, "前提: 臨時のロットが供出される");
            Step(s, 22, buf, ev);
            Step(s, 25, buf, ev);
            Step(s, 26, buf, ev);
            foreach (var e in ev.Items) Assert.False(e is AuctionEvent.AuctionResult r && r.Band == band, "前提: 誰も落札しない");
            Assert.True(CarriedIn(s, band) == 3, $"前提: 返還 3 枚がすべて繰越にいる（繰越 {CarriedIn(s, band)}）");
            Assert.True(AuctionLotSupply.Stagnant(s, band) == 3, "前提: 返還の記録は 3 枚のまま");

            var ev2 = new EventBuffer();
            s.Tick = new TickIndex(27);
            AuctionLotSupply.Step(s, P, ev2);
            bool reNoticed = false;
            foreach (var e in ev2.Items) if (e is AuctionEvent.ExtraordinaryAuctionNoticed n && n.Band == band) reNoticed = true;
            Assert.False(reNoticed,
                $"売れ残り 3 枚が繰越にいるのに、決済の次のティックに帯域 {band} の臨時をもう一度予告した（引き金が滞留 3 だけを数え、繰越を引かない）");
            Assert.False(s.ExtraordinaryPending[band], "臨時の予告の旗が立ち直った");
        }

        // ══════════════════════════════════════════════════════════════════════
        //  C2 臨時の段は予告で決まった決済ティックから数える（AUC-17e）
        // ══════════════════════════════════════════════════════════════════════

        /// <summary>
        /// 予告の phase 0〜19 を回し、予告は 1 回・旗は決済まで立ちっぱなし・告知 −8／名簿 −4／決済 0 を確かめる。
        /// 予告が phase 19・0〜6 だと告知より先に phase 2・5・6 を通り、直す前は空の決済で旗を下ろして予告し直す。
        /// </summary>
        [Fact]
        public void Auc17e_ExtraordinaryStagesFollowNoticedSettleTick_ForEveryNoticePhase()
        {
            const int band = 5;
            var failures = new List<string>();
            for (int p = 0; p < 20; p++)
            {
                var s = M3AuctionFixture.Create();
                Assert.False(AuctionLotSupply.HasScheduledAuction(s, band));
                for (int i = 0; i < 3; i++) s.Licenses.Add(Returned(s, band, 2));
                int notice = 40 + p;                 // AuctionIndex 0 の通常の決済（19）より後・次の回は開かない
                Assert.Equal(p, AuctionCalendar.PhaseOf(new TickIndex(notice)));

                var buf = new LedgerBuffer();
                int settle = -1, notices = 0;
                var announced = new List<int>(); var roster = new List<int>(); var settled = new List<int>();
                var flagDown = new List<int>();
                for (int t = notice; settle < 0 || t <= settle; t++)
                {
                    if (t > notice + 40) { failures.Add($"phase {p}: 予告が立たない"); break; }
                    var ev = new EventBuffer();
                    s.Tick = new TickIndex(t);
                    AuctionLotSupply.Step(s, P, ev);
                    AuctionEngine.Step(s, P, buf, ev);
                    M3AuctionFixture.CloseBondAccounts(s, buf);
                    foreach (var e in ev.Items)
                    {
                        if (e is AuctionEvent.ExtraordinaryAuctionNoticed n && n.Band == band)
                        {
                            notices++;
                            if (settle < 0) settle = n.SettleTick.Value;
                        }
                        else if (e is AuctionEvent.AuctionAnnounced a && a.Band == band) announced.Add(t);
                        else if (e is AuctionEvent.BidderRosterEntry r && r.Band == band && !roster.Contains(t)) roster.Add(t);
                        else if (e is AuctionEvent.AuctionResult res && res.Band == band && !settled.Contains(t)) settled.Add(t);
                        else if (e is AuctionEvent.AuctionUnsold u && u.Band == band && !settled.Contains(t)) settled.Add(t);
                    }
                    if (settle >= 0 && t < settle && !s.ExtraordinaryPending[band]) flagDown.Add(t);
                }
                if (settle < 0) continue;

                var why = new List<string>();
                if (notices != 1) why.Add($"予告 {notices} 回");
                if (flagDown.Count > 0) why.Add($"決済 {settle} より前の t={string.Join(",", flagDown)} に旗が下りた");
                if (announced.Count != 1 || announced[0] != settle - 8) why.Add($"告知 t=[{string.Join(",", announced)}]（期待 {settle - 8}）");
                if (roster.Count != 1 || roster[0] != settle - 4) why.Add($"名簿 t=[{string.Join(",", roster)}]（期待 {settle - 4}）");
                if (settled.Count != 1 || settled[0] != settle) why.Add($"決済 t=[{string.Join(",", settled)}]（期待 {settle}）");
                if (s.ExtraordinaryPending[band]) why.Add("決済の後も旗が立ったまま");
                if (why.Count > 0) failures.Add($"phase {p}（予告 t={notice}・決済 t={settle}）: {string.Join("／", why)}");
            }
            Assert.True(failures.Count == 0,
                "臨時の段が予告の決済ティックに従わない（phase だけで段を決め、告知前の phase 6 で空の決済をして旗を下ろす）:\n" + string.Join("\n", failures));
        }

        // ══════════════════════════════════════════════════════════════════════
        //  A1 名簿は入札できる社だけ（AUC-2・AUC-5・AUC-6）
        // ══════════════════════════════════════════════════════════════════════

        private static List<int> RosterNormal(EventBuffer ev, int band)
        {
            var list = new List<int>();
            foreach (var e in ev.Items)
                if (e is AuctionEvent.BidderRosterEntry r && r.Band == band && r.Pool == PoolKind.Normal) list.Add(r.Company.Value - 1);
            list.Sort();
            return list;
        }

        private static Money AiBid(WorldState s, int c, in Lot lot)
            => Money.Min(AiBidPolicy.PrivateValue(s, P, c, in lot),
                         AuctionBidding.ComputeBidCapacity(s, c) - AuctionBidding.DutyBuildout(s, c, in lot));   // AiBidPolicy.Submit の b

        /// <summary>支配的な自社のほかに適格な AI はいるが、どれも入札の余力が無い ⇒ 自社が単独入札者で AUC-6 が発火する。</summary>
        [Fact]
        public void Auc6_DominantPlayer_RivalsWithoutBidCapacity_TriggersSoleBidderRepricing()
        {
            var s = M3AuctionFixture.Create();
            M3AuctionFixture.MakeDominant(s, 0);
            int[] rivals = { 1, 3, 4 };
            foreach (int c in rivals) NoFunds(s, c);
            var ev = new EventBuffer();
            s.Tick = new TickIndex(11);
            AuctionAnnounce.Announce(s, P, ev);
            Lot before = s.ActiveLots[0];
            Assert.True(AuctionValuation.NationalShare(s, 0) >= P.TShare[(int)s.Regime], "前提: 自社のシェアが T_share 以上");
            for (int c = 1; c < Dim.Companies; c++)
                Assert.True(AuctionBidding.IsEligible(s, c, PoolKind.Normal, before.Gen) == Array.IndexOf(rivals, c) >= 0, $"前提: 開放プールの適格な AI は 1・3・4（会社 {c}）");
            foreach (int c in rivals)
                Assert.True(AiBid(s, c, in before).Raw <= 0, $"前提: AI {c} の b ＝ min(V, C−K_duty) ≤ 0（入札しない）");

            s.Tick = new TickIndex(15);
            AuctionAnnounce.CloseRegistry(s, P, 0, ev);
            Lot after = s.ActiveLots[0];

            bool repriced = false;
            foreach (var e in ev.Items) if (e is AuctionEvent.SoleBidderRepricing) repriced = true;
            Assert.True(repriced,
                $"入札できない AI 1・3・4 も名簿に数え（名簿 [{string.Join(",", RosterNormal(ev, 0))}]）、自社が単独入札者にならず AUC-6 が発火しない");
            Assert.Equal(AuctionParams.TierHigh, after.Tier);
            Assert.Equal(Fx.MulToMoney(after.VPub, P.RhoSoleBidder(s.Regime), Rounding.Ceiling).Raw, after.Reserve.Raw);
            Assert.Equal(before.VPub.Raw, after.VPub.Raw);
        }

        /// <summary>名簿に載る AI は入札の余力がある社だけ。自社は資格があれば載る。</summary>
        [Fact]
        public void Auc2_RosterListsOnlyCompaniesThatWouldBid()
        {
            var s = M3AuctionFixture.Create();
            NoFunds(s, 1);
            var ev = new EventBuffer();
            s.Tick = new TickIndex(11);
            AuctionAnnounce.Announce(s, P, ev);
            Lot lot = s.ActiveLots[0];
            Assert.True(AuctionBidding.IsEligible(s, 1, PoolKind.Normal, lot.Gen), "前提: AI 1 は適格");
            Assert.True(AiBid(s, 1, in lot).Raw <= 0, "前提: AI 1 は入札の余力が無い");
            foreach (int c in new[] { 3, 4 }) Assert.True(AiBid(s, c, in lot) >= lot.Reserve, $"前提: AI {c} は R 以上を入れられる");

            s.Tick = new TickIndex(15);
            AuctionAnnounce.CloseRegistry(s, P, 0, ev);
            List<int> roster = RosterNormal(ev, 0);
            Assert.True(roster.SequenceEqualTo(new List<int> { 0, 3, 4 }),
                $"名簿 [{string.Join(",", roster)}]（期待 0,3,4）。資格だけで数え、入札の余力が無い AI 1 も載せた");
        }

        /// <summary>締切から入札の期まで状態が変わらなければ、名簿の AI と実際に入札する AI は一致する（余力 0 の AI 1・保証金の現金が 0 の AI 3）。</summary>
        [Fact]
        public void Auc2_RosterMatchesAiBidsWhenStateUnchanged()
        {
            var s = M3AuctionFixture.Create();
            NoFunds(s, 1);
            s.Cash[3] = Money.Zero;   // 借入枠だけ残す: 余力はあるが保証金（AUC-8b）を払えない
            var buf = new LedgerBuffer();
            var ev = new EventBuffer();
            s.Tick = new TickIndex(11);
            AuctionAnnounce.Announce(s, P, ev);
            s.Tick = new TickIndex(15);
            AuctionAnnounce.CloseRegistry(s, P, 0, ev);
            var aiRoster = RosterNormal(ev, 0);
            aiRoster.Remove(AuctionValuation.PlayerSlot);

            s.Tick = new TickIndex(18);
            AuctionEngine.RunAiBidRound(s, P, 0, buf, ev);
            var aiBidders = new List<int>();
            int eligibleNoBid = 0;
            for (int c = 1; c < Dim.Companies; c++)
            {
                if (s.Bids[c].Raw != 0) aiBidders.Add(c);
                else if (AuctionBidding.IsEligible(s, c, PoolKind.Normal, s.ActiveLots[0].Gen)) eligibleNoBid++;
            }
            Assert.True(aiBidders.Count >= 1, "前提: 入札する AI がいる");
            Assert.True(eligibleNoBid >= 2, $"前提: 適格だが入札しない AI が 2 社（実際 {eligibleNoBid}）");
            Assert.True(s.Bids[1].Raw == 0 && s.Bids[3].Raw == 0, "前提: AI 1・3 は入札しない");

            Assert.True(aiRoster.SequenceEqualTo(aiBidders),
                $"名簿の AI [{string.Join(",", aiRoster)}] と入札した AI [{string.Join(",", aiBidders)}] が違う（名簿は資格だけで数える）");
        }

        /// <summary>自社は締切に現金も借入枠も無くても、資格があれば名簿に載る（締切後の資本政策の窓を残す。直す前も後も通る）。</summary>
        [Fact]
        public void Auc2_PlayerOnRosterWithoutCashAtDeadline()
        {
            var s = M3AuctionFixture.Create();
            NoFunds(s, AuctionValuation.PlayerSlot);
            var ev = new EventBuffer();
            s.Tick = new TickIndex(11);
            AuctionAnnounce.Announce(s, P, ev);
            Assert.True(AuctionBidding.ComputeBidCapacity(s, AuctionValuation.PlayerSlot).Raw <= 0, "前提: 自社の入札余力は 0 以下");
            s.Tick = new TickIndex(15);
            AuctionAnnounce.CloseRegistry(s, P, 0, ev);
            Assert.Contains(AuctionValuation.PlayerSlot, RosterNormal(ev, 0));
        }
    }

    internal static class AuctionReverseCheckFixListExt
    {
        public static bool SequenceEqualTo(this List<int> a, List<int> b)
        {
            if (a.Count != b.Count) return false;
            for (int i = 0; i < a.Count; i++) if (a[i] != b[i]) return false;
            return true;
        }
    }
}
