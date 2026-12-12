using System.Collections.Generic;
using Carrier.Core.Model;
using Carrier.Core.Rng;

namespace Carrier.Core.Governance
{
    /// <summary>
    /// 部署の期ごとの変化（ringi-spec §11.1 声の発生・§11.2 放置・離職）。期を回した後の世界に 1 回だけ当てる（GovernanceFlow.RunQuarter）。
    /// 負荷 W_d = 定員×70 + 120×担当の進行案件数。定員は会社の従業員数 E（加入者から決まる・economy.md LAB-0）× 部署の割合（仕様の 60×N初期 + c_d×契約数/1000 を、E が契約数に比例して伸びることで置き換えた）。実効の作業点は 員数×(70+0.3士気)/100×100。
    /// 声は部署・種別で 1 件。原因値 x≥40 で発生率 min(100, 2(x−30))%・初期強度 max(10, x−30)。既存の声は 強度 += floor((x−30)/5)、0 で解消。
    /// 士気 M = clip(0,100, M + 2 − floor(平均原因値/12) − floor(未対応の平均強度/25))。離職率 bp = clip(50,2000, 100+10(100−M)+5平均強度+5残業原因値)。
    /// 苦情件数は Core に無いので、苦情疲れは顧客対応部の全国品質から推定する（§11.1「未取得なら品質由来推定と区別」）。
    /// </summary>
    public static class OrganizationStep
    {
        private const int WorkPerHead = 100;
        private const int QuartersPerYear = 4;
        // 定員 1 人あたりの期の仕事（実効の作業点は 1 人 100×(70+0.3士気)/100＝士気 60 で 88。定員どおりで負荷 約 80%）
        private const int WorkPerTargetHead = 70;
        private const int WorkPerActiveCase = 120;
        private const int AgingPerQuarter = 5;
        private const int TrainingCapacityPercent = 80;
        private const int VoiceThreshold = 40;
        private const int PurposeVoice = 11;
        private const int PurposeAttrition = 12;
        private const int PurposeText = 13;
        private const int PurposePick = 14;

        // 人事部が声を拾うかの抽選（ProposalGenerator の候補・§11.1 の p_拾う）。乱数の系統は統治（Governance）
        public static ulong PickRoll(WorldState s, EmployeeVoice v) => Draw(s, v.Id, (int)v.Kind, PurposePick);
        // 声の文の種類の数（画面の文の表 VoiceText が種別ごとに持つ数と同じ）
        public const int TextVariants = 3;


        public static void Run(WorldState s)
        {
            GovernanceState g = s.Governance;
            int quality = (int)(Economy.QualityIndex.NationalPopWeightedQuality(s).Raw * 100 / Fx.OneRaw);
            int hiringRelief = Awards.HiringReliefBp(s);
            for (int i = 0; i < g.Departments.Count; i++)
            {
                DepartmentState d = g.Departments[i];
                long work = Work(s, d);
                d.RequiredWork = (int)GovernanceMath.Min(int.MaxValue, work);
                DepartmentStaffing st = StaffingOf(g, d.Id);
                long loadBp = work * 10000 / Capacity(d, st);
                d.WorkplaceAging = GovernanceMath.Min(100, d.WorkplaceAging + AgingPerQuarter);
                int need = GovernanceBootstrap.TargetHeadcount(s, d.Kind);

                int overwork = Clip((int)GovernanceMath.Min(int.MaxValue, (loadBp - 10000) / 100));
                int understaffed = Clip(100 * (need - d.EmployeeCount) / need);
                int aging = d.WorkplaceAging;
                int training = Clip(100 - d.TrainingCoverage);
                int complaint = d.Kind == DepartmentKind.CustomerCare ? Clip(100 - quality) : 0;
                int[] causes = { overwork, understaffed, aging, training, complaint };

                int strengthSum = 0, voiceCount = 0, unaddressedSum = 0, unaddressedCount = 0;
                for (int k = 0; k < causes.Length; k++)
                {
                    var kind = (VoiceKind)k;
                    int x = causes[k];
                    int at = g.Voices.FindIndex(v => v.DepartmentId == d.Id && v.Kind == kind);
                    if (at >= 0)
                    {
                        EmployeeVoice v = g.Voices[at];
                        v.Strength = Clip(v.Strength + FloorDiv(x - 30, 5));
                        if (v.Strength == 0) { g.Voices.RemoveAt(at); continue; }
                        v.DurationQuarters++;
                        if (!Addressed(g, v)) { v.UnaddressedQuarters++; unaddressedSum += v.Strength; unaddressedCount++; }
                        g.Voices[at] = v;
                        strengthSum += v.Strength;
                        voiceCount++;
                        continue;
                    }
                    if (x < VoiceThreshold) continue;
                    int rate = GovernanceMath.Min(100, 2 * (x - 30));
                    if ((int)(Draw(s, d.Id, k, PurposeVoice) % 100UL) >= rate) continue;
                    int strength = GovernanceMath.Max(10, x - 30);
                    g.NextVoiceId = GovernanceMath.Max(g.NextVoiceId, 1);
                    g.Voices.Add(new EmployeeVoice
                    {
                        Id = g.NextVoiceId++, DepartmentId = d.Id, RegionId = d.RegionId, Kind = kind, RaisedTick = s.Tick,
                        Strength = strength, TextTemplateId = 1 + (int)(Draw(s, d.Id, k, PurposeText) % (ulong)TextVariants),
                    });
                    strengthSum += strength;
                    voiceCount++;
                    unaddressedSum += strength;
                    unaddressedCount++;
                }

                int causeAvg = (overwork + understaffed + aging + training + complaint) / causes.Length;
                // §11.2: 未対応の声の平均強度を引き、前の期より平均原因値が下がった幅の 1/10（最大 3）を足す。最初の期（前の値なし＝-1）は改善 0
                int strengthAvg = voiceCount == 0 ? 0 : strengthSum / voiceCount;
                int unaddressedAvg = unaddressedCount == 0 ? 0 : unaddressedSum / unaddressedCount;
                int improvement = d.LastCauseAverage < 0 ? 0 : GovernanceMath.Max(0, d.LastCauseAverage - causeAvg);
                d.LastCauseAverage = causeAvg;
                d.Morale = Clip(d.Morale + 2 - causeAvg / 12 - unaddressedAvg / 25 + GovernanceMath.Min(3, improvement / 10));
                // 前の年度の受賞の採用の効果（goal-system §2.1）は基準から引き、下限 50 は保つ
                int attritionBp = GovernanceMath.Max(50, GovernanceMath.Min(2000, 100 + 10 * (100 - d.Morale) + 5 * strengthAvg + 5 * overwork) - hiringRelief);
                // 離職率 bp は年の率（clip 50〜2000＝年 0.5〜20%）。四半期に 1/4 を当てる（期ごとに当てると士気 60 で年 20% 減り、16 期で部署が 4 分の 1 になって起案が止まった）
                long leaveScaled = (long)d.EmployeeCount * attritionBp / QuartersPerYear;
                int leave = (int)(leaveScaled / 10000);
                if ((long)(Draw(s, d.Id, 0, PurposeAttrition) % 10000UL) < leaveScaled % 10000) leave++;
                d.EmployeeCount = GovernanceMath.Max(1, d.EmployeeCount - leave);
                // 着任（§12.1 次期着任）: 前の期に実行した採用がこの期の終わりに員数へ入り、次の期は半分の作業（NewHires）。新入社員は未研修なので充足率を人数の比で薄める（§11.1）
                if (st.PendingHires > 0)
                {
                    int total = d.EmployeeCount + st.PendingHires;
                    d.TrainingCoverage = (int)((long)d.TrainingCoverage * d.EmployeeCount / total);
                    d.EmployeeCount = total;
                }
                SetStaffing(g, new DepartmentStaffing { DepartmentId = d.Id, NewHires = st.PendingHires });
                g.Departments[i] = d;
            }
            for (int i = 0; i < g.Officers.Count; i++)
            {
                OfficerState officer = g.Officers[i];
                officer.TenureQuarters++;
                g.Officers[i] = officer;
            }
            // 消えた声の返事は持たない
            g.VoiceReplies.RemoveAll(x => !g.Voices.Exists(v => v.Id == x.VoiceId));
            CustomerSignalAdapter.Refresh(s);
            g.Normalize();
        }

        // 実効の作業点 = 員数×(70+0.3士気)/100×100（§11.1）。着任の期の新人は半分（§12.1 着任期 50%）、研修を実行した期は部署全体が 80%（§12.1 研修中）
        private static long Capacity(DepartmentState d, DepartmentStaffing st)
        {
            long work = HeadsWork(d.EmployeeCount, d.Morale) - HeadsWork(GovernanceMath.Min(d.EmployeeCount, st.NewHires), d.Morale) / 2;
            if (st.TrainingThisQuarter) work = work * TrainingCapacityPercent / 100;
            return GovernanceMath.Max(1L, work);
        }

        private static long HeadsWork(int heads, int morale) => (long)heads * (70 * 10 + 3 * morale) / 10 / 100 * WorkPerHead;

        /// <summary>部署の着任と研修中の行（無ければ全部 0）</summary>
        public static DepartmentStaffing StaffingOf(GovernanceState g, int departmentId)
        {
            int at = g.Staffing.FindIndex(x => x.DepartmentId == departmentId);
            return at < 0 ? new DepartmentStaffing { DepartmentId = departmentId } : g.Staffing[at];
        }

        // 全部 0 の行は持たない（保存と比較を短く保つ）
        private static void SetStaffing(GovernanceState g, DepartmentStaffing st)
        {
            g.Staffing.RemoveAll(x => x.DepartmentId == st.DepartmentId);
            if (st.PendingHires != 0 || st.NewHires != 0 || st.TrainingThisQuarter) g.Staffing.Add(st);
        }

        /// <summary>声への部長の返事（無ければ None の行）</summary>
        public static VoiceReplyRecord ReplyOf(GovernanceState g, int voiceId)
        {
            int at = g.VoiceReplies.FindIndex(x => x.VoiceId == voiceId);
            return at < 0 ? new VoiceReplyRecord { VoiceId = voiceId } : g.VoiceReplies[at];
        }

        // 負荷は定員（E×割合・E は加入者で決まる）の仕事に、進行中の案件を足す。定員どおりの人数・士気 60 で負荷 約 80%
        private static long Work(WorldState s, DepartmentState d)
        {
            int active = 0;
            foreach (ProposalState p in s.Governance.Proposals)
                if (p.LeadDepartmentId == d.Id && p.Status == ProposalStatus.Approved) active++;
            return (long)GovernanceBootstrap.TargetHeadcount(s, d.Kind) * WorkPerTargetHead + WorkPerActiveCase * active;
        }

        /// <summary>負荷を 100% に戻すのに足りない人数（士気で変わる 1 人の実効の作業点で必要作業量を割る・§11.1）。採用の稟議の人数が読む</summary>
        public static long StaffShortfall(WorldState s, DepartmentState d)
        {
            long perHead10 = 70 * 10 + 3 * d.Morale;
            long needed = (Work(s, d) * 10 + perHead10 - 1) / perHead10;
            return GovernanceMath.Max(0L, needed - d.EmployeeCount);
        }

        /// <summary>今の負荷（%）＝必要作業量 ÷ 実効の作業点。100 を超えた分が残業の原因値（§11.1）。画面の残業の段が読む</summary>
        public static int LoadPercent(WorldState s, DepartmentState d) => (int)GovernanceMath.Min(int.MaxValue, Work(s, d) * 100 / Capacity(d, StaffingOf(s.Governance, d.Id)));

        /// <summary>声が生まれる原因値の閾値（§11.1）</summary>
        public const int VoiceCauseThreshold = VoiceThreshold;

        // 人事の稟議（採用・研修・職場の更新）か。画面と試験が使う
        public static bool IsOrganizationKind(ProposalKind kind) => StarterTemplates.IsOrganization(kind);

        // 人事の稟議を起案したら、対象の部署の同じ種別の声に稟議を結ぶ（§11.1 拾った声）
        public static void LinkVoice(GovernanceState g, ProposalState p)
        {
            if (!StarterTemplates.IsOrganization(p.Kind) || p.Actions.Count == 0) return;
            int department = p.Actions[0].OrganizationTargetId;
            for (int i = 0; i < g.Voices.Count; i++)
            {
                EmployeeVoice v = g.Voices[i];
                if (v.DepartmentId != department || v.RelatedProposalId != 0) continue;
                bool matches = p.Kind == ProposalKind.Training ? v.Kind == VoiceKind.TrainingGap : p.Kind == ProposalKind.Renewal ? v.Kind == VoiceKind.WorkplaceAging : v.Kind == VoiceKind.Overwork || v.Kind == VoiceKind.Understaffed || v.Kind == VoiceKind.ComplaintFatigue;
                if (!matches) continue;
                v.RelatedProposalId = p.Id;
                g.Voices[i] = v;
            }
        }

        // 実行した人事の稟議の効きを部署に当てる（RunQuarter が Executed にした後）。採用は人数（新入社員は未研修なので充足率を人数の比で薄める・§11.1）、研修は充足 100、職場の更新は老朽を費用の割合だけ下げる（§11.1「更新費／標準全更新費に比例して低下」）
        public static void ApplyExecuted(GovernanceState g, ProposalState p)
        {
            if (p.Kind == ProposalKind.ExternalHire) return; // 課長を作るには種が要る。WorldState を渡す形で呼ぶ
            if (p.Kind == ProposalKind.Promotion) { OfficerPromotion.ApplyExecuted(g, p); return; }
            if (!StarterTemplates.IsOrganization(p.Kind)) return;
            foreach (ProposalAction a in p.Actions)
            {
                int at = g.Departments.FindIndex(d => d.Id == a.OrganizationTargetId);
                if (at < 0) continue;
                DepartmentState d = g.Departments[at];
                DepartmentStaffing st = StaffingOf(g, d.Id);
                if (a.OrganizationEffect == OrganizationEffectKind.Hire) st.PendingHires += (int)a.Quantity;
                else if (a.OrganizationEffect == OrganizationEffectKind.Train) { d.TrainingCoverage = 100; st.TrainingThisQuarter = true; }
                else if (a.OrganizationEffect == OrganizationEffectKind.Renew) d.WorkplaceAging = 0;
                g.Departments[at] = d;
                SetStaffing(g, st);
            }
        }

        /// <summary>実行した稟議の効きを当てる（中途の課長採用は種と着任の期が要るのでこちら・ほかは GovernanceState の形と同じ）</summary>
        public static void ApplyExecuted(WorldState s, ProposalState p)
        {
            if (p.Kind == ProposalKind.ExternalHire) ExternalHire.ApplyExecuted(s, p);
            else ApplyExecuted(s.Governance, p);
        }

        /// <summary>
        /// 会議に載せた声を人事総務部が拾うかを、起案の前の状態で決める（起案の候補 ProposalGenerator.Candidates と同じ式と抽選）。起案の後に <see cref="RecordReplies"/> へ渡す。
        /// 拾った声は調査中、拾う強度に届かない声は見送り（声がまだ弱い）、抽選に外れた・式が 0 の声は見送り（今期は他を優先）
        /// </summary>
        public static List<VoiceReplyRecord> AgendaPicks(WorldState s)
        {
            GovernanceState g = s.Governance;
            var picks = new List<VoiceReplyRecord>();
            foreach (EmployeeVoice v in g.Voices)
            {
                if (!g.Meeting.AgendaVoiceIds.Contains(v.Id)) continue;
                var r = new VoiceReplyRecord { VoiceId = v.Id, Reply = VoiceReplyKind.Declined, DeclineReason = VoiceDeclineReason.OtherPriority };
                int pick = ProposalGenerator.PickChance(g, v, true);
                if (v.RelatedProposalId != 0) r = new VoiceReplyRecord { VoiceId = v.Id, Reply = VoiceReplyKind.Drafted };
                else if (v.Strength < ProposalGenerator.VoicePickStrength) r.DeclineReason = VoiceDeclineReason.TooWeak;
                else if (pick > 0 && (int)(PickRoll(s, v) % 100UL) < pick) r = new VoiceReplyRecord { VoiceId = v.Id, Reply = VoiceReplyKind.Investigating };
                picks.Add(r);
            }
            return picks;
        }

        /// <summary>
        /// 会議に載せた声への人事総務部長の返事を書く（ringi-spec §11.1・97-ringi-design 309 行「起案／調査中／見送り理由」）。載せた次の期の起案の後に 1 回だけ呼ぶ（GovernanceFlow の起案の終わり）。
        /// 起案: 声に稟議が結ばれた。調査中: 拾ったが起案の余力・予算・抑止で稟議にならなかった（§11.1「拾ったが起案できない」）。見送り: 起案の前に決めた理由（<see cref="AgendaPicks"/>）。起案も士気の回復も強いない（同 309 行）
        /// </summary>
        public static void RecordReplies(WorldState s, List<VoiceReplyRecord> picks)
        {
            GovernanceState g = s.Governance;
            foreach (VoiceReplyRecord pick in picks)
            {
                int at = g.Voices.FindIndex(v => v.Id == pick.VoiceId);
                if (at < 0) continue;
                VoiceReplyRecord r = pick;
                r.ReplyTick = s.Tick;
                if (g.Voices[at].RelatedProposalId != 0) { r.Reply = VoiceReplyKind.Drafted; r.DeclineReason = VoiceDeclineReason.None; }
                g.VoiceReplies.RemoveAll(x => x.VoiceId == r.VoiceId);
                g.VoiceReplies.Add(r);
            }
            g.Normalize();
        }

        // 声に関連の稟議が付き、その稟議が承認・実行まで進んでいれば対応中（§11.2 の未対応は「実行未着手で原因未改善」を含む）
        private static bool Addressed(GovernanceState g, EmployeeVoice v)
        {
            if (v.RelatedProposalId == 0) return false;
            ProposalState? p = g.Proposals.Find(x => x.Id == v.RelatedProposalId);
            return p != null && p.Status == ProposalStatus.Executed;
        }

        private static int FloorDiv(int x, int y) => x >= 0 ? x / y : -((-x + y - 1) / y);

        private static int Clip(int x) => GovernanceMath.Max(0, GovernanceMath.Min(100, x));

        private static ulong Draw(WorldState s, int departmentId, int kind, int purpose)
            => Carrier.Core.Rng.Rng.Draw((ulong)s.MasterSeed, StreamId.Governance, departmentId, s.Tick.Value, kind, purpose, 0);
    }
}
