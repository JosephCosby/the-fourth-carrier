using System.Collections.Generic;
using System.Linq;
using Carrier.Core.Economy;
using Carrier.Core.Model;
using Carrier.Core.Politics;

namespace Carrier.Core.Governance
{
    // 残して処分対象資産（国債保有分）は TargetId が action の対象と一致する制約（GovernanceState.ValidateFormat）のため動詞側で区別する。
    public enum ConditionVerb { Keep = 0, Cut = 1, Postpone = 2, Advance = 3, Narrow = 4, KeepHoldings = 5, Raise = 6 }
    public enum RewriteError { None, TargetMissing, InvalidTenths, UnsupportedVerb, NoChange, EmptyBundle, BelowMinimumUnit, RegionOnCompanyWide, Unsafe, ShortFunding, OverSafety, OverAuthority }

    public sealed class ProposalRewriteResult
    {
        public DecisionOutcome Outcome;
        public RewriteError Error;
        public List<ProposalAction> Actions = new List<ProposalAction>();
        public List<ProposalAction> FollowUps = new List<ProposalAction>();
        public ProposalForecast Forecast;
        public long Base;
        public long After;
        public int ConditionDigest;
        public int NewProposalId;
    }

    // 条件付き承認の 1 札による束の作り直し（97-ringi-spec §4.3）。プレビューと TryRewrite は状態を変えない。
    public static class ProposalRewrite
    {
        private const int Player = 0;
        private const int RevisionWorkPoints = 1800;

        // 常に原案（Baseline）から変換する。失敗時の Actions・Forecast は原案のまま。
        public static ProposalRewriteResult TryRewrite(WorldState s, ProposalState baseline, ConditionSelection c)
        {
            var r = new ProposalRewriteResult { Actions = new List<ProposalAction>(baseline.Actions), Forecast = baseline.Forecast };
            r.Error = Apply(s, baseline, c, r);
            if (r.Error != RewriteError.None) return r;
            r.Forecast = Spend(baseline, r.Actions);
            if (c.Verb == (int)ConditionVerb.Raise) r.Forecast.FourQuarterSpend = new Money(r.Forecast.FourQuarterSpend.Raw + AdFourQuarterChange(s, baseline, r.Actions));
            if (ProposalEstimator.Default.CanEstimate(s)) r.Forecast = ProposalEstimator.Reforecast(s, baseline, r.Actions, r.Forecast);
            r.ConditionDigest = Digest(c, r.Actions);
            return r;
        }

        public static ProposalRewriteResult PreviewCondition(WorldState s, ProposalDecisionRequest req, ConditionSelection c) => Prepare(s, req, c, out _);

        // 画面に出す条件の候補（97-ringi-spec §4.3 の 1 札）。束の各行に「2 割削る」「半分を次期へ」「国債を半分残す」を当て、Preview が通る物だけ返す。状態を変えない。
        // 割合（1〜9 割）は画面が選んだ 1 組だけ PreviewCondition で変える（ProposalBridge.StepCondition）。総当たりしないのは、Preview が見込みの再計算（4 期の試算）を伴い重いため
        public static readonly int[] CutTenths = { 2 };
        public const int SplitTenths = 5;

        public static List<(ConditionSelection Selection, ProposalRewriteResult Preview)> ListConditions(WorldState s, ProposalDecisionRequest req)
        {
            var list = new List<(ConditionSelection, ProposalRewriteResult)>();
            ProposalState? p = s.Governance.Proposals.Find(x => x.Id == req.ProposalId && x.Version == req.ExpectedVersion);
            if (p == null) return list;
            ProposalState baseline = Baseline(s.Governance, p);
            foreach (ProposalAction a in baseline.Actions)
            {
                int target = a.Target0;
                var tries = new List<(ConditionVerb, int)>();
                foreach (int t in CutTenths) tries.Add((ConditionVerb.Cut, t));
                tries.Add((ConditionVerb.Postpone, SplitTenths));
                tries.Add((ConditionVerb.KeepHoldings, SplitTenths));
                // 規模を上げる札は 1 段目だけ候補に出す（2 段目は画面が割合の操作で段を変える・Cut の 2 割と同じ。見込みの再計算が重い）
                if (CanRaise(a.CommandId)) tries.Add((ConditionVerb.Raise, 1));
                foreach (var (verb, tenths) in tries)
                {
                    var c = new ConditionSelection { ProposalId = p.Id, Version = p.Version, ActionId = a.Sequence, TargetId = target, Tenths = tenths, Verb = (int)verb };
                    ProposalRewriteResult r = Prepare(s, req, c, out _);
                    if (r.Outcome == DecisionOutcome.Ok && r.Error == RewriteError.None) list.Add((c, r));
                }
            }
            return list;
        }

        public struct RaiseOption
        {
            public ConditionSelection Selection;
            public RewriteError Error;
            public bool Available => Error == RewriteError.None;
        }

        // 規模を上げる札（増やして）の全段を、選べない段は理由つきで返す（画面が押せない札を理由つきで出す・ReturnCardOption と同じ作り）。要求が決裁できる形でないときは空。
        // 見込みの再計算（重い）はせず、束の変換と安全・権限の判定だけをする。状態を変えない
        public static List<RaiseOption> ListRaiseOptions(WorldState s, ProposalDecisionRequest req)
        {
            var list = new List<RaiseOption>();
            int index;
            if (ProposalPresidentDecision.Validate(s, req, out index) != DecisionOutcome.Ok) return list;
            ProposalState p = s.Governance.Proposals[index];
            if (ProposalPresidentDecision.ReturnedCount(s.Governance, p, s.Tick) >= ProposalPresidentDecision.ReturnLimit) return list;
            ProposalState baseline = Baseline(s.Governance, p);
            foreach (ProposalAction a in baseline.Actions)
            {
                if (!CanRaise(a.CommandId)) continue;
                for (int step = 1; step <= GovernanceConstants.ScaleUpStepBp.Length; step++)
                {
                    var c = new ConditionSelection { ProposalId = p.Id, Version = p.Version, ActionId = a.Sequence, TargetId = a.Target0, Tenths = step, Verb = (int)ConditionVerb.Raise };
                    var r = new ProposalRewriteResult { Actions = new List<ProposalAction>(baseline.Actions) };
                    RewriteError error = Apply(s, baseline, c, r);
                    if (error == RewriteError.UnsupportedVerb || error == RewriteError.TargetMissing) continue;
                    if (error == RewriteError.None && r.Actions.SequenceEqual(p.Actions)) error = RewriteError.NoChange;
                    list.Add(new RaiseOption { Selection = c, Error = error });
                }
            }
            return list;
        }

        private static bool CanRaise(int commandId) => commandId == GovernanceConstants.CommandIdPlaceCapex || commandId == GovernanceConstants.CommandIdSetAdBudget;

        // 確定時に現在 State で再検証し、通ったときだけ新版を作る。束が現在版と同じ（原案換算でも）なら Prepare が無変更として拒否するので 1,800 点を課金し再合議へ送る。
        public static ProposalRewriteResult CommitCondition(WorldState s, ProposalDecisionRequest req, ConditionSelection c)
        {
            int index;
            ProposalRewriteResult r = Prepare(s, req, c, out index);
            if (r.Outcome != DecisionOutcome.Ok || r.Error != RewriteError.None) return r;
            GovernanceState g = s.Governance;
            ProposalState p = g.Proposals[index];
            ProposalState np = Derive(g, p, r.Actions, r.Forecast);
            np.Status = ProposalStatus.ReviseAfterCondition;
            np.BaselineVersion = Baseline(g, p).Version;
            np.ConditionSelections.Add(new ConditionSelection { ProposalId = np.Id, Version = np.Version, ActionId = c.ActionId, TargetId = c.TargetId, Tenths = c.Tenths, Verb = c.Verb });
            ProposalPresidentDecision.Record(g, p, ProposalDecisionKind.ConditionallyApproved, req.ExpectedOfficerId, s.Tick, !StarterTemplates.IsMechanicallyValid(s, p), np.BaselineVersion);
            p.Status = ProposalStatus.Returned;
            ChargeWork(g, p.LeadDepartmentId);
            g.Proposals.Add(np);
            g.Normalize();
            r.NewProposalId = np.Id;
            return r;
        }

        private static ProposalRewriteResult Prepare(WorldState s, ProposalDecisionRequest req, ConditionSelection c, out int index)
        {
            var r = new ProposalRewriteResult { Outcome = ProposalPresidentDecision.Validate(s, req, out index) };
            if (r.Outcome != DecisionOutcome.Ok) return r;
            ProposalState p = s.Governance.Proposals[index];
            if (c.ProposalId != p.Id || c.Version != p.Version) r.Outcome = DecisionOutcome.VersionMismatch;
            else if (ProposalPresidentDecision.ReturnedCount(s.Governance, p, s.Tick) >= ProposalPresidentDecision.ReturnLimit) r.Outcome = DecisionOutcome.ReturnLimit;
            if (r.Outcome != DecisionOutcome.Ok) return r;
            r = TryRewrite(s, Baseline(s.Governance, p), c);
            if (r.Error == RewriteError.None && r.Actions.SequenceEqual(p.Actions)) r.Error = RewriteError.NoChange;
            return r;
        }

        // 差し戻し・再開と共用。新版は系列・起因・誤差・方針 snapshot を継承し、作り直した束に依存する印だけ失効させる（§4.2。費用・資金が変われば財務の印も）。
        internal static ProposalState Derive(GovernanceState g, ProposalState p, List<ProposalAction> actions, ProposalForecast forecast)
        {
            ProposalState np = g.Clone().Proposals[g.Proposals.IndexOf(p)];
            np.Id = g.NextProposalId++;
            np.Version = p.Version + 1;
            np.OriginalProposalId = p.OriginalProposalId != 0 ? p.OriginalProposalId : p.Id;
            np.DeciderOfficerId = 0;
            np.DecisionReasonTemplateId = 0;
            np.DecidedTick = new TickIndex(0);
            np.ConditionSelections.Clear();
            np.Actions = new List<ProposalAction>(actions);
            np.Forecast = forecast;
            var changed = new ProposalState();
            for (int i = 0; i < actions.Count && i < p.Actions.Count; i++)
                if (actions[i].Amount.Raw != p.Actions[i].Amount.Raw || actions[i].RateBp != p.Actions[i].RateBp || actions[i].Target0 != p.Actions[i].Target0 || actions[i].Target1 != p.Actions[i].Target1) changed.Actions.Add(actions[i]);
            int mask = ProposalDecisionService.InitialConsultationMask(g, changed);
            if (forecast.AuthorityAmount.Raw != p.Forecast.AuthorityAmount.Raw) mask |= 1 << (int)DepartmentKind.Finance;
            for (int i = np.Consultations.Count - 1; i >= 0; i--)
            {
                int d = ProposalDecisionService.DepartmentIndex(g, np.Consultations[i].DepartmentId);
                if (d >= 0 && (mask >> (int)g.Departments[d].Kind & 1) != 0) np.Consultations.RemoveAt(i);
            }
            return np;
        }

        // 改訂の起案点が足りなければ不足分を借越にして当期に完成させる（ringi-spec §4「不足」）。返すのは次の期の付与から（ProposalGenerator.AddWork）
        internal static void ChargeWork(GovernanceState g, int departmentId)
        {
            int d = ProposalDecisionService.DepartmentIndex(g, departmentId);
            if (d < 0) return;
            DepartmentState x = g.Departments[d];
            x.ProposalWorkOverdraft += GovernanceMath.Max(0, RevisionWorkPoints - x.ProposalWorkPoints);
            x.ProposalWorkPoints = GovernanceMath.Max(0, x.ProposalWorkPoints - RevisionWorkPoints);
            x.ProposalWorkConsumed += RevisionWorkPoints;
            g.Departments[d] = x;
        }

        internal static ProposalState Baseline(GovernanceState g, ProposalState p)
        {
            if (p.BaselineVersion > 0 && p.BaselineVersion != p.Version)
                for (int i = 0; i < g.Proposals.Count; i++) if (g.Proposals[i].SeriesId == p.SeriesId && g.Proposals[i].Version == p.BaselineVersion) return g.Proposals[i];
            return p;
        }

        // 費用・権限判定額だけを束から再計算する。KPI の見込みは予測器が未接続のため原案のまま。
        internal static ProposalForecast Spend(ProposalState src, List<ProposalAction> actions)
        {
            ProposalForecast f = StarterTemplates.BaseForecast(new ProposalCandidate { Kind = src.Kind }, actions);
            ProposalForecast r = src.Forecast;
            r.CurrentQuarterSpend = f.CurrentQuarterSpend;
            // 広告の分（前期売上が要る）は束から作り直せないので、原案の 4 期支出から原案の束の広告以外の分を引いた残りを足す
            long adPart = src.Forecast.FourQuarterSpend.Raw - StarterTemplates.BaseForecast(new ProposalCandidate { Kind = src.Kind }, src.Actions).FourQuarterSpend.Raw;
            r.FourQuarterSpend = new Money(f.FourQuarterSpend.Raw + GovernanceMath.Max(0L, adPart));
            r.CapitalLocked = f.CapitalLocked;
            // 判定額は 4 期の支出で数えるので、広告の分も足す（値下げの減収は Reforecast・CreateChange が足す）
            r.AuthorityAmount = new Money(f.AuthorityAmount.Raw + GovernanceMath.Max(0L, adPart));
            return r;
        }

        private static RewriteError Apply(WorldState s, ProposalState src, ConditionSelection c, ProposalRewriteResult r)
        {
            if (c.Tenths < 1 || c.Tenths > 9) return RewriteError.InvalidTenths;
            if (src.Actions.Count == 0) return RewriteError.EmptyBundle;
            int at = src.Actions.FindLastIndex(x => x.Sequence == c.ActionId && (x.Target0 == c.TargetId || x.Target1 == c.TargetId));
            if (at < 0) return RewriteError.TargetMissing;
            if (c.Verb < 0 || c.Verb > (int)ConditionVerb.Raise) return RewriteError.UnsupportedVerb;
            ProposalAction a = src.Actions[at];
            var verb = (ConditionVerb)c.Verb;
            if (verb == ConditionVerb.Raise && c.Tenths > GovernanceConstants.ScaleUpStepBp.Length) return RewriteError.InvalidTenths;
            int cmd = a.CommandId;
            bool regional = cmd == GovernanceConstants.CommandIdPlaceCapex || cmd == GovernanceConstants.CommandIdSetPlanPrice;
            // 束の 1 行は 1 地域を指すので、絞る対象（地域群・プラン群）が無い DEFER(D-99)
            if (verb == ConditionVerb.Narrow) return regional ? RewriteError.NoChange : RewriteError.RegionOnCompanyWide;
            bool split = verb == ConditionVerb.Postpone || verb == ConditionVerb.Advance;
            bool known = regional || cmd == GovernanceConstants.CommandIdSetAdBudget || cmd == GovernanceConstants.CommandIdDrawOrRepayLoan || cmd == GovernanceConstants.CommandIdTradeGovBond || cmd == GovernanceConstants.CommandIdDeclareDividend;
            if (!known || (split && cmd != GovernanceConstants.CommandIdPlaceCapex) || (verb == ConditionVerb.KeepHoldings && cmd != GovernanceConstants.CommandIdTradeGovBond) || (verb == ConditionVerb.Raise && !CanRaise(cmd))) return RewriteError.UnsupportedVerb;
            // 基数は対象ごとの変更量。料金は値下げ幅、広告は現在の設定からの増減額で、設定値自体は割合倍しない。
            long q = a.Amount.Raw;
            long price = 0;
            long current = 0;
            int dir = 1;
            if (cmd == GovernanceConstants.CommandIdSetPlanPrice)
            {
                if (a.Target0 < 0 || a.Target0 >= Dim.Markets || a.Target1 < 0 || a.Target1 >= Dim.Segments) return RewriteError.TargetMissing;
                price = s.P[WorldState.IdxCMS(Player, a.Target0, a.Target1)].Raw;
                q = price - a.Amount.Raw;
            }
            else if (cmd == GovernanceConstants.CommandIdSetAdBudget)
            {
                current = s.AdBudget[Player].Raw;
                dir = a.RateBp < current ? -1 : 1;
                // 広告を下げる案（減額）の「上げる」は設けない（ringi-spec §4.3「増やして」は増額分だけ）
                if (verb == ConditionVerb.Raise && dir < 0) return RewriteError.UnsupportedVerb;
                q = dir * (a.RateBp - current);
            }
            if (q <= 0) return RewriteError.TargetMissing;
            long t = c.Tenths;
            long now;
            long follow = 0;
            switch (verb)
            {
                case ConditionVerb.Keep: now = Floor(q * t / 10); break;
                case ConditionVerb.Cut: now = Floor(q * (10 - t) / 10); break;
                case ConditionVerb.Postpone: follow = Floor(q * t / 10); now = q - follow; break;
                case ConditionVerb.Advance: now = Floor(q * t / 10); follow = q - now; break;
                case ConditionVerb.Raise: now = Floor(q * GovernanceConstants.ScaleUpStepBp[c.Tenths - 1] / 10000); break;
                default: now = GovernanceMath.Min(q, Floor(BusinessEconomy.GovBondBookValue(s, Player).Raw * (10 - t) / 10)); break;
            }
            if (now == q) return RewriteError.NoChange;
            if (now < GovernanceConstants.MinimumQuantityRaw) return RewriteError.BelowMinimumUnit;
            if (follow > 0 && src.DueTick.Value != 0 && s.Tick.Value + 1 > src.DueTick.Value) return RewriteError.Unsafe;
            var acts = new List<ProposalAction>(src.Actions);
            ProposalAction changed = a;
            if (cmd == GovernanceConstants.CommandIdSetPlanPrice) changed.Amount = new Money(price - now);
            else if (cmd == GovernanceConstants.CommandIdSetAdBudget) { changed.RateBp = (int)(current + dir * now); changed.Quantity = current; }
            else changed.Amount = new Money(now);
            acts[at] = changed;
            if (verb == ConditionVerb.KeepHoldings)
                for (int i = 0; i < acts.Count; i++)
                    if (acts[i].CommandId == GovernanceConstants.CommandIdDrawOrRepayLoan)
                    {
                        ProposalAction loan = acts[i];
                        loan.Amount = new Money(loan.Amount.Raw + q - now);
                        acts[i] = loan;
                    }
            if (!StarterTemplates.IsMechanicallyValid(s, new ProposalState { Kind = src.Kind, Actions = acts })) return RewriteError.Unsafe;
            if (verb == ConditionVerb.Raise)
            {
                RewriteError guard = RaiseGuard(s, src, acts);
                if (guard != RewriteError.None) return guard;
            }
            if (src.Kind == ProposalKind.LiquidityDefense && Proceeds(acts) < StarterTemplates.SafeCashLevel(s) - StarterTemplates.UsableCash(s)) return RewriteError.ShortFunding;
            if (follow > 0)
            {
                a.Amount = new Money(follow);
                r.FollowUps.Add(a);
            }
            r.Actions = acts;
            r.Base = q;
            r.After = now;
            return RewriteError.None;
        }

        // 広告の増額幅 bp を、前期売上で当期の支出額にする（前期売上が無い始まりの期は単位費用の見込み）。差し戻しの札「品質」の広告→設備の換算と同じ式
        internal static long AdSpend(long revenue, long bp) => revenue > 0 ? bp * revenue / 10000 : bp * 1000000 / 3000;

        // 規模を上げた束の安全の判定（ringi-spec §4.3「増やして」）。① 使える現金から上げた束の当期の支出（設備の発注額＋広告の増額分の換算額）を引いて資金の安全の線以上、
        // ② 原案が取締役会事項でないのに上げた束が取締役会事項になるなら権限を超える（もとから取締役会事項なら上げられる）
        private static RewriteError RaiseGuard(WorldState s, ProposalState src, List<ProposalAction> acts)
        {
            long revenue = StarterTemplates.PreviousRevenue(s);
            long spend = 0;
            foreach (ProposalAction a in acts)
            {
                if (a.CommandId == GovernanceConstants.CommandIdPlaceCapex) spend += a.Amount.Raw;
                else if (a.CommandId == GovernanceConstants.CommandIdSetAdBudget && a.RateBp > a.Quantity) spend += AdSpend(revenue, a.RateBp - a.Quantity);
            }
            if (StarterTemplates.UsableCash(s) - spend < StarterTemplates.SafeCashLevel(s)) return RewriteError.OverSafety;
            var before = new ProposalState { Kind = src.Kind, Actions = src.Actions, Forecast = src.Forecast };
            var after = new ProposalState { Kind = src.Kind, Actions = acts, Forecast = src.Forecast };
            if (!ProposalPresidentDecision.IsBoardMatter(s, before) && ProposalPresidentDecision.IsBoardMatter(s, after)) return RewriteError.OverAuthority;
            return RewriteError.None;
        }

        // 広告の増額分の 4 期支出の変化（Spend は広告の分を原案のまま持つので、上げた分だけ足す）
        private static long AdFourQuarterChange(WorldState s, ProposalState src, List<ProposalAction> acts)
        {
            long revenue = StarterTemplates.PreviousRevenue(s);
            var candidate = new ProposalCandidate { Kind = src.Kind };
            long after = StarterTemplates.BaseForecast(candidate, acts, revenue).FourQuarterSpend.Raw - StarterTemplates.BaseForecast(candidate, acts).FourQuarterSpend.Raw;
            long before = StarterTemplates.BaseForecast(candidate, src.Actions, revenue).FourQuarterSpend.Raw - StarterTemplates.BaseForecast(candidate, src.Actions).FourQuarterSpend.Raw;
            return after - before;
        }

        private static long Proceeds(List<ProposalAction> actions) { return actions.Where(a => a.CommandId == GovernanceConstants.CommandIdDrawOrRepayLoan || a.CommandId == GovernanceConstants.CommandIdTradeGovBond).Sum(a => a.Amount.Raw); }
        private static long Floor(long value) { return value / GovernanceConstants.TradeUnitRaw * GovernanceConstants.TradeUnitRaw; }
        // 取締役会決議の固定値照合（BoardApprovalState.ConditionDigest）用。標準ライブラリのハッシュ関数に頼らない決定的な畳み込み。
        private static int Digest(ConditionSelection c, List<ProposalAction> actions)
        {
            int h = unchecked(((c.ActionId * 31 + c.TargetId) * 31 + c.Tenths) * 31 + c.Verb);
            for (int i = 0; i < actions.Count; i++) h = unchecked((((h * 31 + actions[i].Sequence) * 31 + actions[i].CommandId) * 31 + (int)actions[i].Amount.Raw) * 31 + actions[i].RateBp);
            return h;
        }
    }
}
