using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Carrier.Core.Economy;
using Carrier.Core.Governance;
using Carrier.Core.Law;
using Carrier.Core.Model;
using Carrier.Core.TickPipeline;
using Carrier.Persistence;
using Xunit;

namespace Carrier.Tests
{
    // 承認を断られて机に残る稟議（設計 scratch/design-hardviolation/plan.md）の試験。
    //  A: 同じ料金を変える未決の稟議が机にある料金の稟議は、限度内でも社長留保（専決が先取りしない）
    //  B: 期の初め・起案の前に、机の未決の稟議で承認が断られる物を部署が取り下げる（Returned＋ReasonWithdrawn）
    //  NotExecutableReason の PlaceCapex を License と Halt に分ける
    // まだ無い型・名前はリフレクションで探し、無ければ Assert.Fail で落とす（直す前の今は落ちる）。見張りの試験は直す前から通る。
    internal static class HvFixture
    {
        public const int Player = 0;

        // 設計の「ReasonWithdrawn」。GovernanceFlow の Reason* の続き（k37 の 8・9 の次）に置く
        public static int ReasonWithdrawn()
        {
            FieldInfo? f = typeof(GovernanceFlow).GetField("ReasonWithdrawn", BindingFlags.Public | BindingFlags.Static);
            if (f == null) Assert.Fail("直す前: GovernanceFlow.ReasonWithdrawn が無い");
            int v = (int)f!.GetRawConstantValue()!;
            Assert.True(v > 0, "ReasonWithdrawn は 0（理由なし）にしない（重複の決まり ProposalGenerator の Returned＋理由 0 でない物は塞がない、に頼る）");
            foreach (FieldInfo other in typeof(GovernanceFlow).GetFields(BindingFlags.Public | BindingFlags.Static))
                if (other.Name != "ReasonWithdrawn" && other.Name.StartsWith("Reason", StringComparison.Ordinal) && other.FieldType == typeof(int))
                    Assert.NotEqual((int)other.GetRawConstantValue()!, v);
            return v;
        }

        // OpenPeriodJob.Withdrawn（取り下げた稟議の ID）。無ければ null（見張りの試験は無いまま通る）
        public static List<int>? WithdrawnOf(GovernanceFlow.OpenPeriodJob job)
        {
            PropertyInfo? prop = typeof(GovernanceFlow.OpenPeriodJob).GetProperty("Withdrawn", BindingFlags.Public | BindingFlags.Instance);
            FieldInfo? field = prop == null ? typeof(GovernanceFlow.OpenPeriodJob).GetField("Withdrawn", BindingFlags.Public | BindingFlags.Instance) : null;
            if (prop == null && field == null) return null;
            object? value = prop != null ? prop.GetValue(job) : field!.GetValue(job);
            var ids = new List<int>();
            if (value is IEnumerable e)
                foreach (object? item in e)
                {
                    if (item is int i) ids.Add(i);
                    else if (item is ProposalState p) ids.Add(p.Id);
                    else if (item != null)
                    {
                        PropertyInfo? idProp = item.GetType().GetProperty("ProposalId") ?? item.GetType().GetProperty("Id");
                        FieldInfo? idField = idProp == null ? item.GetType().GetField("ProposalId") ?? item.GetType().GetField("Id") : null;
                        ids.Add((int)(idProp != null ? idProp.GetValue(item)! : idField!.GetValue(item)!));
                    }
                }
            return ids;
        }

        public static ProposalAction Price(int market, int segment, long raw) => new ProposalAction
        {
            CommandId = GovernanceConstants.CommandIdSetPlanPrice, Target0 = market, Target1 = segment, Amount = new Money(raw),
        };

        public static ProposalAction Capex(int market, int gen, long raw) => new ProposalAction
        {
            CommandId = GovernanceConstants.CommandIdPlaceCapex, Target0 = market, Target1 = gen, Amount = new Money(raw),
        };

        // 机に載った稟議（決裁の記録なし）を足す
        public static ProposalState Add(WorldState s, ProposalKind kind, ProposalStatus status, int draftedTick, params ProposalAction[] actions)
        {
            GovernanceState g = s.Governance;
            var p = new ProposalState
            {
                Id = g.NextProposalId++, SeriesId = g.NextProposalSeriesId++, Version = 1, Kind = kind, Status = status,
                DraftedTick = new TickIndex(draftedTick), Actions = new List<ProposalAction>(actions),
            };
            g.Proposals.Add(p);
            return p;
        }

        // 自社の料金が付いている地域×客層（先頭から n 番目）
        public static (int Market, int Segment, long Price) PricedCell(WorldState s, int n)
        {
            int seen = 0;
            for (int m = 0; m < Dim.Markets; m++)
                for (int sg = 0; sg < Dim.Segments; sg++)
                {
                    long v = s.P[WorldState.IdxCMS(Player, m, sg)].Raw;
                    if (v > 0 && seen++ == n) return (m, sg, v);
                }
            Assert.Fail("前提: 自社の料金のある地域×客層が " + (n + 1) + " 個無い（固定具の誤り）");
            return default;
        }

        // 期の初め（OpenPeriod の済んだ）世界。専決は止め（限度 0%）、机に全部載せる。quarters 期進めた後の期首
        public static WorldState DeskWorld(int seed, int quarters)
        {
            WorldState s = EstablishedStart.CreateFromSeed(seed);
            SetDelegation(s, 0);
            GovernanceFlow.OpenPeriod(s);
            for (int q = 0; q < quarters; q++) s = GovernanceFlow.RunQuarter(s, GovernanceScenario.NoCommands).Next;
            return s;
        }

        public static void SetDelegation(WorldState s, int pct)
        {
            GovernanceState g = s.Governance;
            g.DelegationChiefPct = g.DelegationDirectorPct = g.DelegationExecutivePct = pct;
            g.PendingChiefPct = g.PendingDirectorPct = g.PendingExecutivePct = -1;
        }

        public static bool HasDecision(GovernanceState g, ProposalState p) => g.DecisionStates.Exists(x => x.ProposalId == p.Id && x.Version == p.Version);

        public static bool HasPrice(ProposalState p) => p.Actions.Exists(a => a.CommandId == GovernanceConstants.CommandIdSetPlanPrice);

        // 版・保存の欄まで同じ複製（Id・系列だけ新しくする）。机の別の稟議にする
        public static ProposalState CopyAsOld(WorldState s, ProposalState from, ProposalKind kind)
        {
            GovernanceState g = s.Governance;
            ProposalState c = (ProposalState)typeof(ProposalState).GetMethod("MemberwiseClone", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(from, null)!;
            c.Id = g.NextProposalId++;
            c.SeriesId = g.NextProposalSeriesId++;
            c.Version = 1;
            c.Kind = kind;
            c.DraftedTick = new TickIndex(s.Tick.Value - 1);
            c.Status = ProposalStatus.Consulted;
            c.Actions = new List<ProposalAction>(from.Actions);
            c.Consultations = new List<ConsultationState>(from.Consultations);
            c.RelatedDepartmentIds = new List<int>(from.RelatedDepartmentIds);
            c.ApprovalRouteOfficerIds = new List<int>(from.ApprovalRouteOfficerIds);
            c.ConsultationSnapshots = new List<ProposalConsultationSnapshot>(from.ConsultationSnapshots);
            c.VoiceIds = new List<int>(from.VoiceIds);
            c.ReputationIds = new List<int>(from.ReputationIds);
            c.ActionKinds = new List<int>(from.ActionKinds);
            c.ConditionSelections = new List<ConditionSelection>(from.ConditionSelections);
            c.ParentProposalId = 0;
            g.Proposals.Add(c);
            return c;
        }
    }

    // A: 専決が同じ料金の新しい稟議を先に承認し、机の古い稟議が毎期「同じ料金の承認済みがある」で断られる形（8 シード × 120 期の実測で料金の競合が 1,034/1,042 件）を断つ
    public class HardViolationDeskDelegationTests
    {
        // 直す前は落ちる（社長留保にならない）
        [Fact]
        public void PresidentReserved_WhenOpenDeskPriceRival()
        {
            WorldState s = GovernanceScenario.Start(1);
            (int m, int sg, long price) = HvFixture.PricedCell(s, 0);
            // 10% 以内の変更は料金だけでは社長留保にならない（§7.1）。机に同じ料金を変える稟議が無ければ専決に回る
            ProposalState p = HvFixture.Add(s, ProposalKind.PriceRevision, ProposalStatus.Consulted, s.Tick.Value, HvFixture.Price(m, sg, price * 105 / 100));
            Assert.Empty(GovernanceFlow.PriceRivals(s, p, false));
            Assert.False(ProposalDelegation.PresidentReserved(s, p), "前提: 机に競う稟議が無い 10% 以内の料金の変更は留保でない");

            foreach (ProposalStatus onDesk in new[] { ProposalStatus.Drafted, ProposalStatus.Consulted, ProposalStatus.WaitingPresident })
            {
                WorldState w = s.Clone();
                ProposalState subject = w.Governance.Proposals.Find(x => x.Id == p.Id)!;
                HvFixture.Add(w, ProposalKind.ValueUpgrade, onDesk, w.Tick.Value - 1, HvFixture.Price(m, sg, price * 98 / 100));
                Assert.Single(GovernanceFlow.PriceRivals(w, subject, false));
                Assert.True(ProposalDelegation.PresidentReserved(w, subject), "同じ地域×客層の料金を変える未決の稟議（" + onDesk + "）が机にある料金の稟議は限度内でも社長留保");
            }
        }

        // 見張り（直す前から通る・直した後も通る）: 留保を広げすぎない。別の地域×客層・閉じた稟議・新しい版のある稟議・承認済みで実行待ちの稟議・料金を変えない稟議は競合にしない
        [Fact]
        public void PresidentReserved_NotForOtherCellsOrClosedRivals()
        {
            WorldState s = GovernanceScenario.Start(1);
            (int m, int sg, long price) = HvFixture.PricedCell(s, 0);
            (int m2, int sg2, long price2) = HvFixture.PricedCell(s, 1);
            Assert.True(m != m2 || sg != sg2);
            ProposalState p = HvFixture.Add(s, ProposalKind.PriceRevision, ProposalStatus.Consulted, s.Tick.Value, HvFixture.Price(m, sg, price * 105 / 100));
            // 別の地域×客層
            HvFixture.Add(s, ProposalKind.ValueUpgrade, ProposalStatus.WaitingPresident, s.Tick.Value - 1, HvFixture.Price(m2, sg2, price2 * 98 / 100));
            // 同じ料金でも閉じた稟議（却下・実行済み・差し戻し）
            foreach (ProposalStatus closed in new[] { ProposalStatus.Rejected, ProposalStatus.Executed, ProposalStatus.Returned })
                HvFixture.Add(s, ProposalKind.ChurnPrevention, closed, s.Tick.Value - 1, HvFixture.Price(m, sg, price * 98 / 100));
            // 料金を変えない机の稟議
            HvFixture.Add(s, ProposalKind.CongestionRelief, ProposalStatus.Consulted, s.Tick.Value - 1, HvFixture.Capex(0, 0, 1));
            // 同じ料金でも新しい版がある（旧い版は机の未決でない）
            ProposalState old = HvFixture.Add(s, ProposalKind.ValueUpgrade, ProposalStatus.Consulted, s.Tick.Value - 1, HvFixture.Price(m, sg, price * 98 / 100));
            ProposalState newer = HvFixture.Add(s, ProposalKind.ValueUpgrade, ProposalStatus.Drafted, s.Tick.Value - 1, HvFixture.Price(m2, sg2, price2 * 98 / 100));
            newer.SeriesId = old.SeriesId; newer.Version = 2;
            // 承認済みで実行待ち（机でなく BuildPlan の先勝ちの相手）
            ProposalState waiting = HvFixture.Add(s, ProposalKind.ValueUpgrade, ProposalStatus.Approved, s.Tick.Value - 1, HvFixture.Price(m, sg, price * 98 / 100));
            s.Governance.DecisionStates.Add(new ProposalDecisionState { ProposalId = waiting.Id, Version = 1, Kind = ProposalDecisionKind.Approved, DecidedTick = s.Tick });

            Assert.False(ProposalDelegation.PresidentReserved(s, p));
        }
    }

    public class HardViolationDeskGovernanceFlowTests
    {
        // 直す前は落ちる: 専決が同じ料金の新しい稟議を承認して、机の古い稟議が承認できなくなる
        [Fact]
        public void DelegationNoLongerStarvesDeskPriceProposal()
        {
            int tried = 0;
            for (int seed = 1; seed <= 8; seed++)
                for (int quarters = 1; quarters <= 6; quarters++)
                {
                    WorldState w = HvFixture.DeskWorld(seed, quarters);
                    HvFixture.SetDelegation(w, 100);
                    foreach (ProposalState a in w.Governance.Proposals.Where(x => x.Status == ProposalStatus.Consulted && x.DraftedTick.Value == w.Tick.Value && HvFixture.HasPrice(x) && !x.PresidentRequested && !HvFixture.HasDecision(w.Governance, x)).ToList())
                    {
                        // 前提 1: 机に競う稟議が無く、専決に回れば承認される新しい稟議（今の専決が先取りする形）
                        WorldState baseline = w.Clone();
                        ProposalState ba = baseline.Governance.Proposals.Find(x => x.Id == a.Id)!;
                        if (GovernanceFlow.PriceRivals(baseline, ba, false).Count > 0 || ProposalDelegation.PresidentReserved(baseline, ba)) continue;
                        ProposalDelegation.Process(baseline);
                        if (ba.Status != ProposalStatus.Approved) continue;

                        // 前提 2: 同じ料金を変える机の古い稟議（前の期の起案）。今は社長が承認できる
                        WorldState scenario = w.Clone();
                        ProposalState sa = scenario.Governance.Proposals.Find(x => x.Id == a.Id)!;
                        ProposalState desk = HvFixture.CopyAsOld(scenario, sa, ProposalKind.ValueUpgrade);
                        WorldState probe = scenario.Clone();
                        if (GovernanceScenario.Decide(probe, probe.Governance.Proposals.Find(x => x.Id == desk.Id)!, ProposalDecisionKind.Approved) != DecisionOutcome.Ok) continue;
                        tried++;

                        ProposalDelegation.Process(scenario);
                        Assert.Equal(ProposalStatus.Consulted, sa.Status);
                        Assert.False(HvFixture.HasDecision(scenario.Governance, sa), "机に同じ料金の未決の稟議がある新しい稟議は、専決が先に決めない（社長の机に残る）");
                        Assert.False(ProposalDecisionService.ApprovalIsHardViolation(scenario, desk));
                        Assert.Empty(GovernanceFlow.PriceRivals(scenario, desk, true));
                        Assert.Equal(DecisionOutcome.Ok, GovernanceScenario.Decide(scenario, desk, ProposalDecisionKind.Approved));
                        return;
                    }
                }
            Assert.Fail("固定具が組めない: 専決に回れば承認される料金の稟議が 8 シード × 6 期に無い（tried=" + tried + "）");
        }

        // 机の稟議 1 件を、実行できない形（cause）に書き換える。書き換え後は承認が断られる（ApprovalIsHardViolation）
        private static ProposalState MakeUnexecutable(WorldState s, string cause)
        {
            GovernanceState g = s.Governance;
            ProposalState d = g.Proposals.Find(x => x.Status == ProposalStatus.Consulted && !HvFixture.HasDecision(g, x) && x.Purpose == ProposalPurpose.New && x.Actions.Count > 0)!;
            Assert.NotNull(d);
            int licensed = s.Licenses.FindIndex(l => l.Holder == s.CompaniesArr[HvFixture.Player].Id && l.Status == LicenseStatus.Active);
            Assert.True(licensed >= 0, "前提: 自社の有効な免許がある");
            License lic = s.Licenses[licensed];
            switch (cause)
            {
                case "CapexCap":
                    d.Actions = new List<ProposalAction> { HvFixture.Capex(0, lic.Gen, Tick.CapexCap(s, new EntityId(1)).Raw * 2 + 1) };
                    break;
                case "Halt":
                    lic.CurrentSanctionStep = DeploymentHalt.HaltedStep; lic.SanctionStep = DeploymentHalt.HaltedStep;
                    lic.Violations = DeploymentHalt.HaltedStep; lic.ViolationsAtStep4Entry = DeploymentHalt.HaltedStep;
                    lic.SanctionEnteredTick = s.Tick;
                    s.Licenses[licensed] = lic;
                    d.Actions = new List<ProposalAction> { HvFixture.Capex(0, lic.Gen, 1_000_000_000L) };
                    break;
                case "License":
                    int gen = Enumerable.Range(0, Dim.Gens).First(x => !s.Licenses.Exists(l => l.Holder == lic.Holder && l.Status == LicenseStatus.Active && l.Gen == x));
                    d.Actions = new List<ProposalAction> { HvFixture.Capex(0, gen, 1) };
                    break;
                default: throw new ArgumentException(cause);
            }
            Assert.True(ProposalDecisionService.ApprovalIsHardViolation(s, d), "前提: " + cause + " の稟議は承認が断られる（固定具の誤り）");
            return d;
        }

        // 期の終わりを閉じ、次の期の初め（起案の前）の世界。机の稟議は前の期から残る
        private static WorldState NextPeriodBeforeOpen(int seed)
        {
            WorldState s = GovernanceScenario.Start(seed);
            WorldState next = GovernanceFlow.RunQuarter(s, GovernanceScenario.NoCommands, false).Next;
            Assert.True(next.Governance.Proposals.Count(x => x.Status == ProposalStatus.Consulted && !HvFixture.HasDecision(next.Governance, x)) >= 3, "前提: 机に未決の稟議が 3 件以上残る");
            return next;
        }

        [Theory]
        [InlineData("CapexCap")]
        [InlineData("Halt")]
        [InlineData("License")]
        public void OpenPeriod_WithdrawsUnexecutableDeskProposal(string cause)
        {
            WorldState s = NextPeriodBeforeOpen(1);
            GovernanceState g = s.Governance;
            ProposalState d = MakeUnexecutable(s, cause);
            // 設備を持たない机の稟議（敷設停止・発注上限の書き換えの影響を受けない）
            (int m, int sg, long price) = HvFixture.PricedCell(s, 1);
            ProposalState bystander = HvFixture.Add(s, ProposalKind.ValueUpgrade, ProposalStatus.Consulted, s.Tick.Value - 1, HvFixture.Price(m, sg, price * 101 / 100));
            Assert.False(ProposalDecisionService.ApprovalIsHardViolation(s, bystander), "前提: 傍らの稟議は実行できる（固定具の誤り）");
            int revisions = g.Revisions.Count(x => x.SeriesId == d.SeriesId && x.ReturnedCount > 0);

            GovernanceFlow.OpenPeriodJob job = GovernanceFlow.BeginOpenPeriod(s);
            job.RunToEnd();

            int reason = HvFixture.ReasonWithdrawn();
            Assert.Equal(ProposalStatus.Returned, d.Status);
            Assert.Equal(reason, d.ReturnReasonCardId);
            // 却下ではない・回数と抑止と不正の印を付けない（部署が自分で外す）
            Assert.DoesNotContain(g.RejectionSuppressions, x => x.SeriesId == d.SeriesId);
            Assert.Equal(revisions, g.Revisions.Count(x => x.SeriesId == d.SeriesId && x.ReturnedCount > 0));
            Assert.DoesNotContain(g.DecisionStates, x => x.ProposalId == d.Id && (x.Kind == ProposalDecisionKind.Rejected || x.HardViolationKey != 0));
            Assert.DoesNotContain(g.Reservations, x => x.ProposalId == d.Id);
            // 別の机の稟議には触らない
            Assert.Equal(ProposalStatus.Consulted, bystander.Status);
            Assert.Equal(0, bystander.ReturnReasonCardId);
            // 返す仕事に取り下げた稟議が載る（短信の元）
            List<int>? withdrawn = HvFixture.WithdrawnOf(job);
            if (withdrawn == null) Assert.Fail("直す前: OpenPeriodJob.Withdrawn が無い");
            Assert.Contains(d.Id, withdrawn!);
            Assert.DoesNotContain(bystander.Id, withdrawn!);
        }

        // 見張り（直す前から通る・直した後も通る）: 実行できる稟議・料金の競合の稟議（承認済みの相手がいても取り下げない・A で防ぐ）・訂正と事後（束なしの記録）は取り下げない
        [Fact]
        public void OpenPeriod_KeepsExecutableAndNoOpProposals()
        {
            WorldState s = NextPeriodBeforeOpen(1);
            GovernanceState g = s.Governance;
            (int m, int sg, long price) = HvFixture.PricedCell(s, 0);
            var kept = new List<ProposalState>();
            kept.AddRange(g.Proposals.Where(x => x.Status == ProposalStatus.Consulted && !HvFixture.HasDecision(g, x) && !ProposalDecisionService.ApprovalIsHardViolation(s, x)));
            Assert.True(kept.Count >= 3);
            // 訂正（束なし）: 機械検証の対象外で、実行できないのでなく記録
            ProposalState noOp = HvFixture.Add(s, ProposalKind.CoreRegionAcquisition, ProposalStatus.Consulted, s.Tick.Value - 1);
            noOp.Purpose = ProposalPurpose.Correction;
            // 料金の競合: 承認済みで実行待ちの稟議と同じ料金を変える机の稟議（機械的には実行できる）
            ProposalState waiting = HvFixture.Add(s, ProposalKind.ValueUpgrade, ProposalStatus.Approved, s.Tick.Value - 1, HvFixture.Price(m, sg, price * 98 / 100));
            g.DecisionStates.Add(new ProposalDecisionState { ProposalId = waiting.Id, Version = 1, Kind = ProposalDecisionKind.Approved, DecidedTick = s.Tick });
            ProposalState conflict = HvFixture.Add(s, ProposalKind.PriceRevision, ProposalStatus.Consulted, s.Tick.Value - 1, HvFixture.Price(m, sg, price * 105 / 100));
            Assert.False(ProposalDecisionService.ApprovalIsHardViolation(s, conflict));
            Assert.Equal(ProposalDecisionService.PriceConflictReason, ProposalDecisionService.NotExecutableReason(s, conflict));
            kept.Add(noOp);
            kept.Add(conflict);
            var before = kept.Select(x => (x.Id, x.Status, x.ReturnReasonCardId)).ToList();

            GovernanceFlow.OpenPeriodJob job = GovernanceFlow.BeginOpenPeriod(s);
            job.RunToEnd();

            Assert.Equal(before, kept.Select(x => (x.Id, x.Status, x.ReturnReasonCardId)).ToList());
            Assert.Equal(ProposalStatus.Approved, waiting.Status);
            List<int>? withdrawn = HvFixture.WithdrawnOf(job);
            if (withdrawn != null) Assert.Empty(withdrawn.Intersect(kept.Select(x => x.Id)));
        }

        // 取り下げた稟議（Returned＋ReasonWithdrawn）は保存して読み戻しても残る（保存の型は変えない・ReturnReasonCardId の値だけ）
        [Fact]
        public void WithdrawnProposal_RoundTripsSave()
        {
            int reason = HvFixture.ReasonWithdrawn();
            WorldState s = GovernanceScenario.Start(2);
            ProposalState p = s.Governance.Proposals.Find(x => x.Status == ProposalStatus.Consulted && !HvFixture.HasDecision(s.Governance, x))!;
            Assert.NotNull(p);
            p.Status = ProposalStatus.Returned;
            p.ReturnReasonCardId = reason;
            byte[] bytes = Serializer.ToCanonicalBytes(s);
            WorldState back = Serializer.FromCanonicalBytes(bytes);
            Assert.Equal(bytes, Serializer.ToCanonicalBytes(back));
            ProposalState q = back.Governance.Proposals.Find(x => x.Id == p.Id)!;
            Assert.Equal(ProposalStatus.Returned, q.Status);
            Assert.Equal(reason, q.ReturnReasonCardId);
            // 読み戻した世界で次の期へ進める（取り下げた稟議が期の進行を止めない・重複の決まりで同じ起案を塞がない）
            TickResult r = GovernanceFlow.RunQuarter(back, GovernanceScenario.NoCommands);
            Assert.Equal(back.Tick.Value + 1, r.Next.Tick.Value);
            Assert.Equal(reason, r.Next.Governance.Proposals.Find(x => x.Id == p.Id)!.ReturnReasonCardId);
        }
    }

    public class HardViolationDeskReasonTests
    {
        private static WorldState Full(out int licensedGen, out int unlicensedGen)
        {
            WorldState s = EstablishedStart.Create(950301, 4_921_000, new Money(560_346_696_127L));
            EntityId me = s.CompaniesArr[HvFixture.Player].Id;
            int i = s.Licenses.FindIndex(l => l.Holder == me && l.Status == LicenseStatus.Active);
            Assert.True(i >= 0);
            licensedGen = s.Licenses[i].Gen;
            unlicensedGen = Enumerable.Range(0, Dim.Gens).First(g => !s.Licenses.Exists(l => l.Holder == me && l.Status == LicenseStatus.Active && l.Gen == g));
            return s;
        }

        private static ProposalState Capex(int gen, long raw) => new ProposalState
        {
            Kind = ProposalKind.CoreRegionAcquisition, Actions = { HvFixture.Capex(0, gen, raw) },
        };

        // 敷設停止（制裁第 4 段）は「免許が無い」でなく Halt（機械的に不可の判定の検証 5 か所・License と Halt）。直す前は License で落ちる
        [Fact]
        public void NotExecutableReason_SplitsHaltFromLicense()
        {
            WorldState s = Full(out int licensed, out int unlicensed);
            Assert.NotNull(ProposalDecisionService.NotExecutableReason(s, Capex(unlicensed, 1)));
            Assert.Equal("License", ProposalDecisionService.NotExecutableReason(s, Capex(unlicensed, 1)));

            int i = s.Licenses.FindIndex(l => l.Holder == s.CompaniesArr[HvFixture.Player].Id && l.Status == LicenseStatus.Active && l.Gen == licensed);
            License lic = s.Licenses[i];
            lic.CurrentSanctionStep = DeploymentHalt.HaltedStep; lic.SanctionStep = DeploymentHalt.HaltedStep;
            lic.Violations = DeploymentHalt.HaltedStep; lic.ViolationsAtStep4Entry = DeploymentHalt.HaltedStep;
            lic.SanctionEnteredTick = s.Tick;
            s.Licenses[i] = lic;
            Assert.False(Licensing.CanDeployGeneration(s, new EntityId(1), licensed, 0, new Money(1_000_000_000L)), "前提: 敷設停止で発注できない（固定具の誤り）");
            Assert.True(Licensing.HasActiveLicenseForGeneration(s, new EntityId(1), licensed));
            Assert.Equal("Halt", ProposalDecisionService.NotExecutableReason(s, Capex(licensed, 1_000_000_000L)));
            // 免許の無い世代は停止中でも License のまま
            Assert.Equal("License", ProposalDecisionService.NotExecutableReason(s, Capex(unlicensed, 1)));
        }

        // 見張り（直す前から通る・直した後も通る）: 分けても免許の無い世代・発注上限・実行できる設備の判定は変わらない
        [Fact]
        public void NotExecutableReason_KeepsCapexCapAndExecutable()
        {
            WorldState s = Full(out int licensed, out _);
            Assert.Null(ProposalDecisionService.NotExecutableReason(s, Capex(licensed, 1)));
            long cap = Tick.CapexCap(s, new EntityId(1)).Raw;
            Assert.Equal("CapexCap", ProposalDecisionService.NotExecutableReason(s, Capex(licensed, cap * 2 + 1)));
            Assert.True(ProposalDecisionService.ApprovalIsHardViolation(s, Capex(licensed, cap * 2 + 1)));
        }
    }
}
