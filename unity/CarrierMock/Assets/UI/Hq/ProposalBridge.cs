using System;
using System.Collections.Generic;
using System.Globalization;
using Carrier.Core.Governance;
using Carrier.Core.Model;

// 稟議の変換（Core の稟議 → 画面の稟議）。画面の稟議を作る処理と決裁の窓口は、このクラスの 1 か所に置く。
public static class ProposalBridge
{
    // 今の期の決裁待ちの稟議を、画面の稟議にする（番号は期首の並び・題・部署・申請者・額は Core の状態から作る）
    public static List<HqProposalView.Proposal> Build()
    {
        var rows = new List<HqProposalView.Proposal>();
        WorldState world = GameRun.World;
        if (world == null) return rows;
        GovernanceState g = world.Governance;
        foreach (GameRun.TrayItem item in GameRun.Tray)
        {
            var proposal = BuildOne(item);
            if (proposal != null) rows.Add(proposal);
        }
        return rows;
    }

    // 未決箱の 1 行を画面の稟議にする。期首の Build と、期中に秘書に頼んで届いた稟議（HqProposalView.AddRequestedProposal）が同じ手順を通る
    public static HqProposalView.Proposal BuildOne(GameRun.TrayItem item)
    {
        WorldState world = GameRun.World;
        GovernanceState g = world?.Governance;
        ProposalState p = g?.Proposals.Find(x => x.Id == item.Id && x.Version == item.Version);
        if (p == null) return null;
        {
            var proposal = new HqProposalView.Proposal(
                item.Number,
                p.Version,
                TitleOf(p),
                DepartmentName(g, p),
                ProposerOf(g, p),
                FaceOf(p),
                CostTextOf(p.Forecast.CurrentQuarterSpend.Raw),
                string.Empty,
                CoreReturnCount(world, p),
                forecast: ForecastSummary(p));
            Fill(world, proposal, p);
            return proposal;
        }
    }

    // 版ごとに変わる欄（識別子・額・見込み・内容・要点）を Core の版から写す。期首の Build と差し戻しの後（SyncAfterReturn）が同じ手順を通る
    private static void Fill(WorldState world, HqProposalView.Proposal proposal, ProposalState p)
    {
        GovernanceState g = world.Governance;
        proposal.CoreId = p.Id;
        proposal.Label = LabelOf(g, p);
        proposal.CoreVersion = p.Version;
        proposal.Version = p.Version;
        proposal.ReturnCount = CoreReturnCount(world, p);
        proposal.ForgetCanReturn();
        proposal.Cost = CostTextOf(p.Forecast.CurrentQuarterSpend.Raw);
        proposal.Forecast = ForecastSummary(p);
        proposal.CostTiny = OkuIsTiny(p.Forecast.CurrentQuarterSpend.Raw);
        proposal.CostCu = p.Forecast.CurrentQuarterSpend.Raw;
        proposal.WaitsBoard = WaitsBoardIfApproved(world, p);
        proposal.ReservesOnApproval = !proposal.WaitsBoard || !GovernanceFlow.IsInflow(p);
        proposal.ContentLines = ContentLinesOf(p);
        // 見込みの行の列を 1 つの元（ForecastRowsOf）から作り、文字列の行はそこから導く（一言と (z4) が読む形）
        proposal.ForecastRows = ForecastRowsOf(p);
        proposal.ForecastLines = Array.ConvertAll(proposal.ForecastRows, row => ForecastLineText(row));
        proposal.ListTitle = ListTitleOf(p);
        proposal.KeyPoints = KeyPointsOf(p);
        proposal.ConsultationLines = ConsultationLinesOf(g, p);
        proposal.StatusLines = StatusLinesOf(proposal, p, world);
        proposal.ProposerKey = PersonRoster.KeyOfOfficer(p.DrafterOfficerId);
        proposal.Requested = p.PresidentRequested;
        proposal.MarkTag = MarkTagOf(Misconduct.MarkOf(world, p));
        // 政権待ちの印（PL-13・PL-14）。選挙の確定までは「選挙後に回す」を選べる（札の付箋は HqProposalView.ElectionMark）
        proposal.CanWaitElection = RegimeWait.CanWait(world, p);
    }

    // 紙の状態欄（S01 C04「番号・版・起案時点」「状態欄」「起案者欄」）。期限は Core が持つときだけ（DueTick 0 は期限なし）
    private static string[] StatusLinesOf(HqProposalView.Proposal proposal, ProposalState p, WorldState world)
    {
        // 差し戻しで作り直した版は、起案時期（作り直した今の期）の行の代わりに社長が選んだ理由の札を出す。行を足すと要点の負担の行が 1 頁目から押し出された
        // （20261111-c0fc7f49 の P1: 理由は場面の台詞にしか出ず、戻ってきた版でどう直したかが分からなかった・20261208-bdcc8a6a の撮影）
        var card = ReturnCardLabelOf(p.Kind, (ReturnCardKind)p.ReturnCardId);
        var lines = new List<string>
        {
            L.F("第{0}版・今四半期の差し戻し {1}/3回", p.Version, proposal.ReturnCount),
            L.F("起案 {0}　{1}", proposal.Department, proposal.Proposer),
            card != null ? L.F("差し戻し　{0}", card) : L.F("起案時期 {0}", GameRun.LabelOf(Math.Max(1, GameRun.PeriodOfTick(p.DraftedTick.Value)))),
        };
        if (p.DueTick.Value != 0) lines.Add(L.F("期限 {0}末", GameRun.LabelOf(Math.Max(1, GameRun.PeriodOfTick(p.DueTick.Value)))));
        // 起案者欄の人物評（ringi-spec §12.4・最大 3 つ。性格の生値は出さない）
        var traits = PersonTraits.LabelsOfKey(PersonRoster.KeyOfOfficer(p.DrafterOfficerId));
        if (traits.Count > 0) lines.Add(L.F("人物評　{0}", string.Join(L.Sep, traits)));
        // 裏の手の入口の印（misconduct.md §2・§10）。付いた稟議にだけ、印の中身を 1 行で出す
        var markLine = MarkLineOf(Misconduct.MarkOf(world, p));
        if (markLine != null) lines.Add(L.F("印　{0}", markLine));
        return lines.ToArray();
    }

    // 入口の印の中身（紙の 1 行）と札の付箋の短い名。ゆるみの値・発覚の率は出さない（§8）
    private static string MarkLineOf(MisconductEntry e) => e switch
    {
        MisconductEntry.Allowance => L.T("達成度に連動する特別手当を入れる案"),
        MisconductEntry.RaiseTarget => L.T("営業目標を上げ、未達の管理職を降格する案"),
        MisconductEntry.AgencyScore => L.T("代理店の評価を付属の数で決める案"),
        MisconductEntry.ChannelReturn => L.T("期末に返品可で端末を多めに卸す案"),
        MisconductEntry.ReserveHeavy => L.T("引当金を厚めに積む案"),
        _ => null,
    };

    private static string MarkTagOf(MisconductEntry e) => e switch
    {
        MisconductEntry.Allowance => L.T("手当連動"),
        MisconductEntry.RaiseTarget => L.T("目標引上"),
        MisconductEntry.AgencyScore => L.T("評価連動"),
        MisconductEntry.ChannelReturn => L.T("返品可"),
        MisconductEntry.ReserveHeavy => L.T("引当厚め"),
        _ => null,
    };

    // 決裁の窓口（Core の入口）。承認・差し戻し・却下は DecideByPresident、保留は HoldAfterReturnLimit（差し戻し上限の後だけ）。
    // 失敗のときは世界を変えず、Core の結果を reason に返す。
    // forElection: 保留を「選挙後に回す」（PL-14）にする。政権待ちの印が無ければ Core が断る
    public static bool Decide(HqProposalView.Proposal proposal, HqProposalView.Decision decision, out string reason, ConditionSelection condition = default, ReturnCardKind returnCard = ReturnCardKind.None, bool forElection = false)
    {
        reason = string.Empty;
        // 決裁は他の稟議の前提（資金・予約）を変えるので、古い候補を捨てる（H-01）
        ForgetConditionOptions();
        WorldState world = GameRun.World;
        if (world == null || GameRun.Phase != GameRun.PhaseKind.Open)
        {
            reason = "NoOpenPeriod";
            return false;
        }

        GovernanceState g = world.Governance;
        ProposalState p = g.Proposals.Find(x => x.Id == proposal.CoreId && x.Version == proposal.CoreVersion);
        if (p == null)
        {
            reason = "ProposalNotFound";
            return false;
        }

        // 起案の直後に Core が合議を済ませる（GovernanceFlow.ConsultDrafted）。差し戻しの後の新版など合議の前の稟議は、決裁の前にここで合議に回す（初期規程の合議は必須・§3）
        if (p.Status == ProposalStatus.Drafted)
        {
            ConsultationOutcome consulted = ProposalDecisionService.CompleteConsultations(world, p.Id, PreviousRevenue(world), true);
            if (consulted != ConsultationOutcome.Completed)
            {
                reason = consulted.ToString();
                return false;
            }
        }

        var officerId = DeciderOfficerId(world, p);
        var officerIndex = g.Officers.FindIndex(x => x.Id == officerId);
        if (officerIndex < 0)
        {
            reason = "DeciderNotFound";
            return false;
        }

        var request = new ProposalDecisionRequest
        {
            ProposalId = p.Id,
            ExpectedVersion = p.Version,
            ActorEmployeeId = officerId,
            ExpectedOfficerId = officerId,
            ExpectedRole = g.Officers[officerIndex].Rank,
            ExpectedRuleVersion = g.RuleVersion,
        };
        DecisionOutcome outcome;
        switch (decision)
        {
            case HqProposalView.Decision.Approve:
                request.Requested = ProposalDecisionKind.Approved;
                outcome = ProposalDecisionService.DecideByPresident(world, request);
                break;
            case HqProposalView.Decision.Return:
                request.Requested = ProposalDecisionKind.Returned;
                request.ReturnCard = returnCard;
                outcome = ProposalDecisionService.DecideByPresident(world, request);
                break;
            case HqProposalView.Decision.Reject:
                request.Requested = ProposalDecisionKind.Rejected;
                outcome = ProposalDecisionService.DecideByPresident(world, request);
                break;
            case HqProposalView.Decision.Conditional:
                // 条件を付けた新版を作り（旧版は条件付き承認の記録）、新版の相談を済ませて続けて承認する（S01 C10「条件反映と最終承認」）
                ProposalRewriteResult rewrite = ProposalDecisionService.CommitCondition(world, request, condition);
                if (rewrite.Outcome != DecisionOutcome.Ok || rewrite.Error != RewriteError.None)
                {
                    reason = rewrite.Outcome != DecisionOutcome.Ok ? rewrite.Outcome.ToString() : rewrite.Error.ToString();
                    return false;
                }
                ProposalState revised = g.Proposals.Find(x => x.Id == rewrite.NewProposalId);
                Fill(world, proposal, revised);
                ConsultationOutcome reconsulted = ProposalDecisionService.CompleteConsultations(world, revised.Id, PreviousRevenue(world), true);
                if (reconsulted != ConsultationOutcome.Completed)
                {
                    reason = reconsulted.ToString();
                    return false;
                }
                request.ProposalId = revised.Id;
                request.ExpectedVersion = revised.Version;
                request.Requested = ProposalDecisionKind.Approved;
                outcome = ProposalDecisionService.DecideByPresident(world, request);
                break;
            case HqProposalView.Decision.Hold when forElection:
                // 政権待ちの印のある稟議の保留は「選挙後に回す」（PL-14・外部待ちで士気を下げない・差し戻しの回数を問わない）
                outcome = ProposalDecisionService.HoldForRegimeWait(world, request);
                break;
            case HqProposalView.Decision.Hold:
                // externalWait は false。机の保留は差し戻し 3 回の後に社長が選ぶ本人の保留で、ringi-spec §4.2 の士気の例外（取締役会日程・災害など本人にも社長にも解けない外部待ち）は保留でなく取締役会待ち（WaitingBoard）で扱い、災害の待ちは unityroom 版に無い
                outcome = ProposalDecisionService.HoldAfterReturnLimit(world, request, false);
                break;
            default:
                outcome = DecisionOutcome.InvalidRequest;
                break;
        }

        if (outcome == DecisionOutcome.Ok) return true;
        reason = outcome.ToString();
        // 実行できない中身で断ったときは、何が足りないかの札を付ける（理由なしの断りで止まった・20261112-1b9094fd）
        if (outcome == DecisionOutcome.HardViolation)
        {
            var why = ProposalDecisionService.NotExecutableReason(world, g.Proposals.Find(x => x.Id == request.ProposalId) ?? p);
            if (why != null) reason += ":" + why;
        }
        return false;
    }

    // 稟議の題（Core の状態から）。新聞と稟議の見せ方で同じ題を使う
    public static string TitleOfState(ProposalState p) => TitleOf(p);

    // 回覧の紙（CirculationBridge）が稟議と同じ字を出すための入口
    public static string ListTitleOfState(ProposalState p) => ListTitleOf(p);

    public static string[] ContentLinesOfState(ProposalState p) => ContentLinesOf(p);

    // 回覧の欄は「効果」「負担」の 2 行だけなので、要点の頭に足した年度計画の行は外す（外さないと負担の行が欄から消える）
    public static string[] KeyPointsOfState(ProposalState p) => Array.FindAll(KeyPointsOf(p), line => !line.StartsWith(PlanLinePrefix, StringComparison.Ordinal));

    // 頭の字で要点の 1 行目を見分ける（KeyPointsOfState）ので、訳でも頭に置く
    private static string PlanLinePrefix => L.T("年度計画：");

    public static string DepartmentNameOf(GovernanceState g, ProposalState p) => DepartmentName(g, p);

    // 部長の増員（R-041）の候補の 1 行。値は Core の OfficerPromotion.View（起案時に固定した 3 人・推薦点・審査の処理能力・人件費の増分）
    public readonly struct PromotionRow
    {
        public readonly int OfficerId;
        public readonly string PersonKey;
        public readonly string Head;
        // 推薦点は名前の字から分け、行の右端にそろえて出す（名前の長さで横にずれて比べにくかった・20261202-5c23c528 の B8）
        public readonly string Score;
        public readonly string Detail;
        public readonly bool Selected;

        public PromotionRow(int officerId, string personKey, string head, string score, string detail, bool selected)
        {
            OfficerId = officerId;
            PersonKey = personKey;
            Head = head;
            Score = score;
            Detail = detail;
            Selected = selected;
        }
    }

    public static PromotionRow[] PromotionRowsOf(HqProposalView.Proposal proposal)
    {
        var g = GameRun.World?.Governance;
        var p = g?.Proposals.Find(x => x.Id == proposal.CoreId && x.Version == proposal.CoreVersion);
        if (p == null || !AppointBundle.IsAppointKind(p.Kind)) return Array.Empty<PromotionRow>();
        // 課長の中途採用（ringi-spec §12.1 外部管理職採用）の候補は Core が期首に固定した 3 人（ExternalHire.View）。行の Id は候補の人の鍵で、審査の処理能力は 0 から
        var external = p.Kind == ProposalKind.ExternalHire;
        var views = external ? ExternalViews(p) : OfficerPromotion.View(g, p);
        var rows = new List<PromotionRow>();
        foreach (var v in views)
        {
            var key = external ? Carrier.Core.People.SeatTable.Of(v.OfficerId).Key : PersonRoster.KeyOfOfficer(v.OfficerId);
            var name = external ? (PersonRoster.TryFind(key, out var person) ? person.Name : string.Empty) : OfficerName(v.OfficerId);
            var dept = g.Departments.FindIndex(x => x.Id == v.DepartmentId);
            var where = (dept < 0 ? string.Empty : DepartmentKindName(g.Departments[dept].Kind)) + (external ? L.T("の課長へ") : v.IsSpecialist ? L.T("・主任専門員") : L.T("・課長"));
            var score = (v.Score10 / 10.0).ToString("0.0", CultureInfo.InvariantCulture);
            var pay = Math.Round(Money.OkuLegacy(v.SalaryDeltaPerQuarter.Raw) * 10000.0).ToString("0", CultureInfo.InvariantCulture);
            rows.Add(new PromotionRow(v.OfficerId, key,
                L.F("{0}（{1}）", (v.Selected ? "◉ " : "○ ") + name, where),
                L.F("推薦点 {0}", score),
                L.F("　審査 {0}→{1}点・横断の審査 {2}%・人件費 +{3}ドル／四半期", v.CapacityBefore.ToString(CultureInfo.InvariantCulture), v.CapacityAfter.ToString(CultureInfo.InvariantCulture), v.CrossReviewPercent.ToString(CultureInfo.InvariantCulture), Units.Man(pay)),
                v.Selected));
        }
        return rows.ToArray();
    }

    // 中途採用の候補を部長の増員の候補の行と同じ形に写す（人件費は給与そのもの・前の審査の処理能力は 0）
    private static List<PromotionCandidateView> ExternalViews(ProposalState p)
    {
        var views = new List<PromotionCandidateView>();
        foreach (var v in ExternalHire.View(GameRun.World, p))
            views.Add(new PromotionCandidateView
            {
                OfficerId = v.PersonKey, DepartmentId = v.DepartmentId, Selected = v.Selected, Score10 = v.Score10,
                CapacityBefore = 0, CapacityAfter = v.CapacityAfter, CrossReviewPercent = v.CrossReviewPercent, SalaryDeltaPerQuarter = v.SalaryPerQuarter,
            });
        return views;
    }

    // 中途採用の候補（市場の席）の名前。候補の人物キーから席の鍵を引く
    private static string MarketCandidateName(int personKey)
        => PersonRoster.TryFind(Carrier.Core.People.SeatTable.Of(personKey).Key, out var person) ? person.Name : string.Empty;

    private static string DepartmentNameById(int departmentId)
    {
        var g = GameRun.World?.Governance ?? GameRun.PendingWorld?.Governance;
        var index = g == null ? -1 : g.Departments.FindIndex(x => x.Id == departmentId);
        return index < 0 ? string.Empty : DepartmentKindName(g.Departments[index].Kind);
    }

    // 実行された人事の稟議（部長の増員・課長の中途採用）で選んだ本人。発令の場面（RestSceneScript）が読む。選択中は RateBp=1 の行（PromotionRowsOf と同じ）。人事でなければ・席の鍵が無ければ null
    public static (string Key, string Name, string Department, bool External)? AppointeeOf(ProposalState p)
    {
        if (p == null || !AppointBundle.IsAppointKind(p.Kind)) return null;
        var external = p.Kind == ProposalKind.ExternalHire;
        foreach (var a in p.Actions)
        {
            if (a.OrganizationEffect != OrganizationEffectKind.Appoint || a.RateBp != 1) continue;
            var key = external ? Carrier.Core.People.SeatTable.Of(a.OrganizationTargetId).Key : PersonRoster.KeyOfOfficer(a.OrganizationTargetId);
            if (key == null || !PersonRoster.TryFind(key, out var person)) return null;
            return (key, person.Name, external ? DepartmentNameById(a.Target0) : string.Empty, external);
        }
        return null;
    }

    private static string OfficerName(int officerId)
    {
        var key = PersonRoster.KeyOfOfficer(officerId);
        return key != null && PersonRoster.TryFind(key, out var person) ? person.Name : L.F("役員 {0}", officerId.ToString(CultureInfo.InvariantCulture));
    }

    // 候補を選び直す（未決のあいだだけ・Core が見込みの費用も選んだ人の人件費の増分に合わせる）。選べたら紙の欄を写し直す
    public static bool ChoosePromotion(HqProposalView.Proposal proposal, int officerId)
    {
        WorldState world = GameRun.World;
        // 期が開いているあいだだけ（Decide と同じ・閉期後の世界を書かない・H-02）
        if (world == null || GameRun.Phase != GameRun.PhaseKind.Open) return false;
        var current = world.Governance.Proposals.Find(x => x.Id == proposal.CoreId && x.Version == proposal.CoreVersion);
        var chosen = current != null && current.Kind == ProposalKind.ExternalHire
            ? ExternalHire.Choose(world.Governance, proposal.CoreId, officerId)
            : OfficerPromotion.Choose(world.Governance, proposal.CoreId, officerId);
        if (!chosen) return false;
        ForgetConditionOptions();
        var p = world.Governance.Proposals.Find(x => x.Id == proposal.CoreId && x.Version == proposal.CoreVersion);
        if (p != null) Fill(world, proposal, p);
        return true;
    }

    // 現金の欄（旧い億）: 期首の現金・確保済み・使える額を Core の世界から作る。決裁で増えた予約は Core の予約から読む
    public static void CashOfPeriod(out float beginningOku, out float reservedOku, out float usableOku)
    {
        beginningOku = 0f;
        reservedOku = 0f;
        usableOku = 0f;
        WorldState world = GameRun.World;
        if (world == null) return;
        var cash = world.Cash[0].Raw;
        var reserved = ReservedCuOf(world);
        beginningOku = Money.OkuLegacy(cash);
        reservedOku = Money.OkuLegacy(reserved);
        usableOku = Money.OkuLegacy(Math.Max(0L, cash - reserved));
    }

    // 閉じた後に出す確保済み（旧い億）。次の期の帯（CashOfPeriod）と同じ読み方で、閉期後の世界（GameRun.PendingWorld）を渡す
    // 根拠: タスク 20261109-9a41cd41（閉期後の確保済みは閉期後の世界の予約にそろえる）
    public static float ReservedOkuOf(WorldState world) => Money.OkuLegacy(ReservedCuOf(world));

    // 直前に閉じた期の閉期後の確保済み（旧い億）。期中は PendingWorld が無い（次の期へ進むと消える）ので、期の始めに控えた期首の値（HqProposalView.ResetForPeriod が閉じた後の世界から取る）を読む
    public static float ClosedReservedOku() => GameRun.Phase == GameRun.PhaseKind.Open ? HqProposalView.OpeningReserved : ReservedOkuOf(GameRun.PendingWorld);

    // 一件の稟議の予約（旧い億）。支出の窓の「確保済みの残り」に使う。閉期後の世界の予約から読む
    // 根拠: タスク 20261109-9a41cd41（支出の窓の確保済みの残りは閉期後の予約から作る）
    public static float ReservedOkuOfProposal(WorldState world, int proposalId)
    {
        if (world == null) return 0f;
        long reserved = 0;
        foreach (BudgetReservation r in world.Governance.Reservations)
            if (r.ProposalId == proposalId) reserved += r.Cash.Raw;
        return Money.OkuLegacy(reserved);
    }

    // 世界の予約の合計（CU）。次の期の帯と閉期後の確保済みが同じ読み方をする
    private static long ReservedCuOf(WorldState world)
    {
        if (world == null) return 0L;
        long reserved = 0;
        foreach (BudgetReservation r in world.Governance.Reservations) reserved += r.Cash.Raw;
        return reserved;
    }

    // 次期へ持ち越す稟議の件数（閉じた期の世界で、決裁待ちのまま残った稟議）
    public static int CarriedOverCount() => DecidableCountOf(GameRun.World);

    // 次の期の判断待ちの件数（閉じた後の次の世界で決裁待ちの稟議。持ち越しを含む）。机の「未決 N 件」（HqProposalView.PendingProposalCount）と同じ数え方。
    // GameRunCheck の (z8) が机の件数と突き合わせる
    // 次の期の稟議は会議の確定で起案する（GameRun.OpenPendingPeriod）。会議を経ずに数える経路でも、数える前に起案を済ませる（1 回だけ）
    public static int NextPeriodDecidableCount()
    {
        if (GameRun.PendingWorld == null) return 0;
        GameRun.OpenPendingPeriod();
        var world = GameRun.PendingWorld;
        // 取締役会で可決した規程は次の期の初めに効き、社長の机に残る稟議を専決にかけ直す（GameRun.Advance・ProposalDelegation.StartPeriod）。写しで同じことをして、進んだ後の机と同じ数にする
        if (world.Governance.PendingChiefPct >= 0)
        {
            world = world.Clone();
            ProposalDelegation.StartPeriod(world);
        }
        return DecidableCountOf(world);
    }

    private static int DecidableCountOf(WorldState world)
    {
        if (world == null) return 0;
        var count = 0;
        foreach (ProposalState p in world.Governance.Proposals)
            if (GameRun.IsDecidable(p.Status)) count++;
        return count;
    }

    // 取締役会待ちの議事（閉じた期の次の世界の稟議）。GovernanceFlow.ResolveBoard と同じ条件（Approved かつ DecisionStates が WaitingBoard）
    public struct BoardWaitingItem
    {
        public int Id;
        public string Title;
        public string Detail;
        // 期を閉じる前に採決済み（Resolved）なら、その票と結果
        public bool Resolved;
        public bool Passed;
        public int Yes;
        public int No;
    }

    // 期を閉じる前に取締役会待ちの議事を Core の BoardVote で採決する（可決ならこの期の閉じで実行される）。結果は取締役会の記録に出す
    public static List<BoardWaitingItem> ResolveBoardBeforeClose(WorldState opening)
    {
        var rows = new List<BoardWaitingItem>();
        GovernanceState g = opening.Governance;
        foreach (ProposalState p in g.Proposals.ToArray())
        {
            if (p.Status != ProposalStatus.Approved) continue;
            if (g.DecisionStates.FindIndex(x => x.ProposalId == p.Id && x.Version == p.Version && x.Kind == ProposalDecisionKind.WaitingBoard) < 0) continue;
            var title = TitleOf(p);
            var detail = L.F("申請額 {0}", OkuLabel(p.Forecast.CurrentQuarterSpend.Raw));
            BoardVoteResult vote = BoardVote.Resolve(opening, p.Id);
            if (vote.Outcome != DecisionOutcome.Ok) continue;
            rows.Add(new BoardWaitingItem { Id = p.Id, Title = title, Detail = detail, Resolved = true, Passed = vote.Passed, Yes = vote.Yes, No = vote.No });
        }
        return rows;
    }

    public static List<BoardWaitingItem> BoardWaitingItems()
    {
        var rows = new List<BoardWaitingItem>(GameRun.BoardRecords);
        WorldState world = GameRun.PendingWorld;
        if (world == null) return rows;
        GovernanceState g = world.Governance;
        foreach (ProposalState p in g.Proposals)
        {
            if (p.Status != ProposalStatus.Approved) continue;
            if (rows.Exists(r => r.Id == p.Id)) continue;
            if (g.DecisionStates.FindIndex(x => x.ProposalId == p.Id && x.Version == p.Version && x.Kind == ProposalDecisionKind.WaitingBoard) < 0) continue;
            rows.Add(new BoardWaitingItem
            {
                Id = p.Id,
                Title = TitleOf(p),
                Detail = L.F("申請額 {0}", OkuLabel(p.Forecast.CurrentQuarterSpend.Raw)),
            });
        }

        return rows;
    }

    // 取締役会の採決。票は Core の BoardVote（社長と取締役 4 人・3 票で可決）で、結果どおり GovernanceFlow.ResolveBoard で解く（閉じた期の次の世界に書く）。失敗のときは世界を変えず理由を返す
    public static bool ResolveBoardItem(int id, out bool passed, out int yes, out int no, out string reason)
    {
        reason = string.Empty;
        passed = false;
        yes = 0;
        no = 0;
        var recorded = GameRun.BoardRecords.FindIndex(x => x.Id == id);
        if (recorded >= 0)
        {
            passed = GameRun.BoardRecords[recorded].Passed;
            yes = GameRun.BoardRecords[recorded].Yes;
            no = GameRun.BoardRecords[recorded].No;
            return true;
        }
        if (GameRun.PendingWorld == null || GameRun.Phase != GameRun.PhaseKind.Closed)
        {
            reason = "NoClosedPeriod";
            return false;
        }

        BoardVoteResult vote = BoardVote.Resolve(GameRun.PendingWorld, id);
        if (vote.Outcome != DecisionOutcome.Ok)
        {
            reason = vote.Outcome.ToString();
            return false;
        }
        passed = vote.Passed;
        yes = vote.Yes;
        no = vote.No;
        return true;
    }

    // 条件付き承認の候補（Core の ProposalRewrite.ListConditions）。見込みの再計算を伴い重いので、稟議の版ごとに 1 回だけ作る
    public sealed class ConditionOption
    {
        public ConditionSelection Selection;
        public string Label;
        // 札の括弧の中: 料金は 1 加入者・1 四半期の原案→条件の後（今期の額は変わらず、何が変わるか読めなかった・ringi-spec §4.3「プレビューに設定値も出す」）、ほかは今四半期の申請額
        public string Effect;
        public string[] KeyPoints;
        // 選べない段（規模を上げる札が資金の安全の線・決裁の権限を超える・ProposalRewrite.ListRaiseOptions）は押せない札にして理由を出す
        public bool Available = true;
        public string Why = string.Empty;
    }

    private static readonly Dictionary<(int id, int version), List<ConditionOption>> ConditionCache = new Dictionary<(int, int), List<ConditionOption>>();

    // 候補の字と条件は、期が変わる・決裁で他の稟議の前提が変わる・対局を捨てる（ID が 1 から振り直る）ときに古くなる。そのとき捨てて、次に開いたとき Core から作り直す
    public static void ForgetConditionOptions()
    {
        ConditionCache.Clear();
        BlockedCache.Clear();
    }

    // 束に条件を付けられる命令（設備・料金・広告・借入・国債＝ProposalRewrite.Apply の known）があるか。候補を作らずに判断の釦を出すかを決める
    public static bool MayCondition(HqProposalView.Proposal proposal)
    {
        WorldState world = GameRun.World;
        ProposalState p = world?.Governance.Proposals.Find(x => x.Id == proposal.CoreId && x.Version == proposal.CoreVersion);
        return p != null && p.Actions.Exists(a => a.CommandId == GovernanceConstants.CommandIdPlaceCapex || a.CommandId == GovernanceConstants.CommandIdSetPlanPrice
            || a.CommandId == GovernanceConstants.CommandIdSetAdBudget || a.CommandId == GovernanceConstants.CommandIdDrawOrRepayLoan || a.CommandId == GovernanceConstants.CommandIdTradeGovBond);
    }

    // 差し戻しの理由の札（ringi-spec §4.1・基本設計 97-ringi-design.md 228 行: 費用／根拠／品質／対象を 1 枚選ぶ）。可否は Core（ProposalReturnCards）が決める
    public sealed class ReturnCardChoice
    {
        public ReturnCardKind Kind;
        public string Label;
        public string Effect;
        public bool Available;
        public string Why;
    }

    // 札は数で言える 4 つだけ。rev2 §2 の数で言えない理由（施策構成・時期・調達方法・需要抑制・撤退・労務保護・共同主管）は書き直しの規則が仕様に無い（ringi-spec §318・1349）DEFER(D-59)
    private static readonly (ReturnCardKind kind, string label, string effect)[] ReturnCardTexts =
    {
        (ReturnCardKind.Cost, L.T("費用を絞る"), L.T("案の規模を8割にして出し直す")),
        (ReturnCardKind.Evidence, L.T("見込みを見直す"), L.T("見込みの甘さを半分にして出し直す")),
        (ReturnCardKind.Quality, L.T("設備に回す"), L.T("広告の増額の2割を設備へ移して出し直す")),
        (ReturnCardKind.Target, L.T("対象を変える"), L.T("いちばん必要な地域・客層へ向け直す")),
    };

    // 人事の稟議の札の言い換え（rev1 §5: 採用は配属先の付け替えだけ・部長の増員は固定の候補から推し直す）。採用の人物の固定と初任役職の変更は Core に持ち物が無い DEFER(D-60)、人事束の一括内示・発令は DEFER(D-61)
    private static readonly (ProposalKind proposal, ReturnCardKind kind, string label, string effect)[] PersonnelCardTexts =
    {
        (ProposalKind.Hire, ReturnCardKind.Target, L.T("配属先を変える"), L.T("人手がいちばん足りない部署へ配属を付け替えて出し直す")),
        (ProposalKind.Promotion, ReturnCardKind.Cost, L.T("人件費の低い候補にする"), L.T("人件費の上がり幅がいちばん小さい課長を推し直す")),
        (ProposalKind.Promotion, ReturnCardKind.Evidence, L.T("推薦点の高い候補にする"), L.T("推薦点がいちばん高いほかの課長を推し直す")),
        (ProposalKind.ExternalHire, ReturnCardKind.Cost, L.T("給与の低い候補にする"), L.T("給与がいちばん低いほかの候補を推し直す")),
        (ProposalKind.ExternalHire, ReturnCardKind.Evidence, L.T("推薦点の高い候補にする"), L.T("推薦点がいちばん高いほかの候補を推し直す")),
    };

    // 札の名（人事の言い換えが先）。札なし・初版は null
    private static string ReturnCardLabelOf(ProposalKind proposal, ReturnCardKind kind)
    {
        if (kind == ReturnCardKind.None) return null;
        foreach (var text in PersonnelCardTexts) if (text.proposal == proposal && text.kind == kind) return text.label;
        foreach (var text in ReturnCardTexts) if (text.kind == kind) return text.label;
        return null;
    }

    public static ReturnCardKind ReturnCardOf(string label)
    {
        foreach (var text in ReturnCardTexts) if (text.label == label) return text.kind;
        foreach (var text in PersonnelCardTexts) if (text.label == label) return text.kind;
        return ReturnCardKind.None;
    }

    // Core の札ごとの可否（決裁の段の担当者として問う）。担当が居なければ空
    private static List<ReturnCardOption> CardOptions(WorldState world, ProposalState p)
    {
        GovernanceState g = world.Governance;
        var officerId = DeciderOfficerId(world, p);
        var officerIndex = g.Officers.FindIndex(x => x.Id == officerId);
        if (officerIndex < 0) return new List<ReturnCardOption>();
        return ProposalDecisionService.ReturnCardOptions(world, new ProposalDecisionRequest
        {
            ProposalId = p.Id, ExpectedVersion = p.Version, ActorEmployeeId = officerId, ExpectedOfficerId = officerId,
            ExpectedRole = g.Officers[officerIndex].Rank, ExpectedRuleVersion = g.RuleVersion, Requested = ProposalDecisionKind.Returned,
        });
    }

    public static List<ReturnCardChoice> ReturnCards(HqProposalView.Proposal proposal)
    {
        var options = new List<ReturnCardOption>();
        ProposalKind? kind = null;
        WorldState world = GameRun.World;
        if (world != null && GameRun.Phase == GameRun.PhaseKind.Open && proposal.CoreId != 0)
        {
            ProposalState p = world.Governance.Proposals.Find(x => x.Id == proposal.CoreId && x.Version == proposal.CoreVersion);
            if (p != null)
            {
                kind = p.Kind;
                options = CardOptions(world, p);
            }
        }
        var list = new List<ReturnCardChoice>();
        foreach (var text in ReturnCardTexts)
        {
            var found = options.FindIndex(o => o.Card == text.kind);
            var error = found < 0 ? ReturnCardError.Request : options[found].Error;
            var label = text.label;
            var effect = text.effect;
            foreach (var personnel in PersonnelCardTexts)
                if (kind == personnel.proposal && personnel.kind == text.kind) { label = personnel.label; effect = personnel.effect; }
            list.Add(new ReturnCardChoice { Kind = text.kind, Label = label, Effect = effect, Available = found >= 0 && options[found].Available, Why = ReturnCardWhy(error) });
        }
        return list;
    }

    // 押せない札の理由（1 行）。Core の ReturnCardError を言い換える
    private static string ReturnCardWhy(ReturnCardError error)
    {
        switch (error)
        {
            case ReturnCardError.None: return string.Empty;
            case ReturnCardError.LimitReached: return L.T("今四半期はもう差し戻せない");
            case ReturnCardError.Personnel: return L.T("人事の稟議には使えない");
            case ReturnCardError.NoForecaster:
            case ReturnCardError.NoBias: return L.T("見込みに偏りがありません");
            case ReturnCardError.NoAdIncrease: return L.T("広告を増やす案ではありません");
            case ReturnCardError.NoCapex: return L.T("設備の行がありません");
            case ReturnCardError.TooSmall: return L.T("動かせる額が小さすぎます");
            case ReturnCardError.NoTarget:
            case ReturnCardError.AlreadyBest: return L.T("既に一番必要な所に向いています");
            case ReturnCardError.Unsafe: return L.T("変えると実行できなくなります");
            case ReturnCardError.NoOtherCandidate: return L.T("ほかに推せる候補がいません");
            default: return L.T("この案には使えません");
        }
    }

    public static List<ConditionOption> ConditionOptions(HqProposalView.Proposal proposal)
    {
        var key = (proposal.CoreId, proposal.CoreVersion);
        if (ConditionCache.TryGetValue(key, out var cached)) return cached;
        var list = new List<ConditionOption>();
        ConditionCache[key] = list;
        if (!TryConditionRequest(proposal, out var world, out var p, out var request)) return list;
        var raised = new Dictionary<(int action, int step), ProposalRewriteResult>();
        foreach (var (selection, preview) in ProposalRewrite.ListConditions(world, request))
        {
            // 「次期へ回す」「今期にする」は残りを後続候補（ProposalRewriteResult.FollowUps）に送るが、次の期に起案する作りが無いので札に出さない（出すと残りが黙って消える）DEFER(D-63)
            if (selection.Verb == (int)ConditionVerb.Postpone || selection.Verb == (int)ConditionVerb.Advance) continue;
            // 規模を上げる札は段ごとに下で並べる（1 段目の見込みはここで作った物を使う）
            if (selection.Verb == (int)ConditionVerb.Raise) { raised[(selection.ActionId, selection.Tenths)] = preview; continue; }
            var option = new ConditionOption();
            Describe(p, option, selection, preview);
            list.Add(option);
        }
        // 規模を上げる札（増やして・ringi-spec §4.3）は 2 段とも札にし、選べない段は押せない札に理由を添える（差し戻しの札と同じ見せ方・ui-policy 原則 7）
        foreach (var raise in ProposalRewrite.ListRaiseOptions(world, request))
        {
            var error = raise.Error;
            if (error == RewriteError.None)
            {
                if (!raised.TryGetValue((raise.Selection.ActionId, raise.Selection.Tenths), out var preview))
                    preview = ProposalDecisionService.PreviewCondition(world, request, raise.Selection);
                if (preview.Outcome == DecisionOutcome.Ok && preview.Error == RewriteError.None)
                {
                    var option = new ConditionOption();
                    Describe(p, option, raise.Selection, preview);
                    list.Add(option);
                    continue;
                }
                error = preview.Outcome == DecisionOutcome.Ok ? preview.Error : RewriteError.Unsafe;
            }
            // 変わらない段（端数で原案と同じ額）は札にしない
            if (error == RewriteError.NoChange) continue;
            list.Add(new ConditionOption { Selection = raise.Selection, Label = ConditionLabelOf(p, raise.Selection), Effect = string.Empty, KeyPoints = Array.Empty<string>(), Available = false, Why = RewriteRefusal(error) });
        }
        return list;
    }

    // 条件の割合を 1 割ずつ変える（ringi-spec §4.3「［対象］を［1～9割］［動詞］」・design-gap P2-1）。選んだ 1 組だけ Preview する（全部の割合を先に計算すると見込みの試算が重い・ProposalRewrite.ListConditions）。
    // 変えられないとき（最小の単位を割る・変わらない・範囲外）は札を変えず、断りの一言を返す。変えられたら null
    public static string StepCondition(HqProposalView.Proposal proposal, int index, int delta)
    {
        var options = ConditionOptions(proposal);
        if (index < 0 || index >= options.Count) return L.T("この案には使えません");
        var option = options[index];
        var tenths = option.Selection.Tenths + delta;
        // 規模を上げる札の割数は段の番号（GovernanceConstants.ScaleUpStepBp の 2 段まで）
        if (option.Selection.Verb == (int)ConditionVerb.Raise)
        {
            if (tenths < 1 || tenths > GovernanceConstants.ScaleUpStepBp.Length) return L.T("これ以上は変わりません");
        }
        else if (tenths < 1 || tenths > 9) return L.T("1割から9割までです");
        if (!TryConditionRequest(proposal, out _, out var p, out var request)) return L.T("この案には使えません");
        var selection = option.Selection;
        selection.Tenths = tenths;
        var preview = ProposalDecisionService.PreviewCondition(GameRun.World, request, selection);
        if (preview.Outcome != DecisionOutcome.Ok || preview.Error != RewriteError.None) return RewriteRefusal(preview.Error);
        Describe(p, option, selection, preview);
        return null;
    }

    private static string RewriteRefusal(RewriteError error) => error switch
    {
        RewriteError.BelowMinimumUnit => L.T("これ以上は削れません"),
        RewriteError.NoChange => L.T("これ以上は変わりません"),
        RewriteError.ShortFunding => L.T("資金繰りが足りなくなります"),
        RewriteError.Unsafe => L.T("この割合では実行できません"),
        RewriteError.OverSafety => L.T("資金の安全の線を割ります"),
        RewriteError.OverAuthority => L.T("取締役会の決議が要る額になります"),
        _ => L.T("この割合にはできません"),
    };

    private static bool TryConditionRequest(HqProposalView.Proposal proposal, out WorldState world, out ProposalState p, out ProposalDecisionRequest request)
    {
        world = GameRun.World;
        p = null;
        request = default;
        if (world == null || GameRun.Phase != GameRun.PhaseKind.Open || proposal.CoreId == 0) return false;
        GovernanceState g = world.Governance;
        p = g.Proposals.Find(x => x.Id == proposal.CoreId && x.Version == proposal.CoreVersion);
        if (p == null) return false;
        var officerId = DeciderOfficerId(world, p);
        var officerIndex = g.Officers.FindIndex(x => x.Id == officerId);
        if (officerIndex < 0) return false;
        request = new ProposalDecisionRequest
        {
            ProposalId = p.Id, ExpectedVersion = p.Version, ActorEmployeeId = officerId, ExpectedOfficerId = officerId,
            ExpectedRole = g.Officers[officerIndex].Rank, ExpectedRuleVersion = g.RuleVersion,
        };
        return true;
    }

    private static void Describe(ProposalState p, ConditionOption option, ConditionSelection selection, ProposalRewriteResult preview)
    {
        // 条件は原案（Core の ProposalRewrite.Baseline）から書き換えるので、左の額も原案から取る。条件付きの版に再び条件を付けると付けた後の額が出ていた（review-v38 P3）
        ProposalAction action = BaselineOf(p).Actions.Find(a => a.Sequence == selection.ActionId);
        var probe = new ProposalState { Kind = p.Kind, RegionId = p.RegionId, Actions = preview.Actions, Forecast = preview.Forecast };
        option.Selection = selection;
        option.Label = ConditionLabelOf(p, selection);
        var after = preview.Actions.Find(a => a.Sequence == selection.ActionId);
        option.Effect = action.CommandId == CmdSetPlanPrice
            ? L.F("1四半期 {0}→{1}ドル", global::Money.PriceCu(action.Amount.Raw), global::Money.PriceCu(after.Amount.Raw))
            // 広告は全社の率を来期から変えるので、今四半期の額は変わらない（「→ 同じ額」と出た）。変わる率の前後を書く（20261209-dcd364c5 の画面 8）
            : action.CommandId == CmdSetAdBudget
            ? L.F("来期以降の広告費 {0}", PointText(action.RateBp - action.Quantity) + " → " + PointText(after.RateBp - after.Quantity))
            // 条件なし（原案）の額と並べる。後の額だけでは何が減るかが分からなかった（桜井さんレビュー 20261209-dcd364c5 の画面 8・#006）
            : L.F("今四半期 {0}", OkuLabel(BaselineOf(p).Forecast.CurrentQuarterSpend.Raw) + " → " + OkuLabel(preview.Forecast.CurrentQuarterSpend.Raw));
        option.KeyPoints = KeyPointsOf(probe);
    }

    private static string ConditionLabelOf(ProposalState p, ConditionSelection selection)
    {
        ProposalAction action = BaselineOf(p).Actions.Find(a => a.Sequence == selection.ActionId);
        // 地域に向く命令（設備・料金）が束に 2 行以上あるときは地域（料金は区分も・内容の行と同じ書き方）を頭に付ける。付けないと同じ文の札が 2 組並ぶ（版 20 の通しプレイ B 321・20261119-b983b924）
        var sameCommand = (action.CommandId == CmdPlaceCapex || action.CommandId == CmdSetPlanPrice) && p.Actions.FindAll(a => a.CommandId == action.CommandId).Count > 1;
        return (sameCommand ? L.F("{0}の", RegionText(action.Target0) + (action.CommandId == CmdSetPlanPrice ? L.F("・区分{0}", (action.Target1 + 1).ToString(CultureInfo.InvariantCulture)) : string.Empty)) : string.Empty) + ConditionLabel(action.CommandId, (ConditionVerb)selection.Verb, selection.Tenths);
    }

    private static ProposalState BaselineOf(ProposalState p)
    {
        var g = GameRun.World?.Governance;
        return g == null ? p : ProposalDecisionService.ConditionBaseline(g, p);
    }

    // 条件の言い方（ringi-spec §4.3 の例「設備を2割削って」）。命令の名は ContentLinesOf と同じ語
    private static string ConditionLabel(int commandId, ConditionVerb verb, int tenths)
    {
        var noun = commandId switch
        {
            GovernanceConstants.CommandIdPlaceCapex => L.T("設備"),
            GovernanceConstants.CommandIdSetPlanPrice => L.T("値下げ"),
            GovernanceConstants.CommandIdSetAdBudget => L.T("広告"),
            GovernanceConstants.CommandIdDrawOrRepayLoan => L.T("借入"),
            GovernanceConstants.CommandIdTradeGovBond => L.T("国債の売却"),
            GovernanceConstants.CommandIdDeclareDividend => L.T("配当"),
            _ => L.T("施策")
        };
        return verb switch
        {
            ConditionVerb.Cut => L.F("{0}を{1}割削る", noun, tenths),
            ConditionVerb.Keep => L.F("{0}を{1}割にする", noun, tenths),
            ConditionVerb.Postpone => L.F("{0}の{1}割を翌四半期へ回す", noun, tenths),
            ConditionVerb.Advance => L.F("{0}の{1}割を今四半期にする", noun, tenths),
            ConditionVerb.KeepHoldings => L.F("国債を{0}割残す", (10 - tenths)),
            // 規模を上げる札（ringi-spec §4.3「増やして」）。割数は段の番号で、倍率は GovernanceConstants.ScaleUpStepBp。広告は増額分だけを上げる（札の括弧の「来期以降の広告費 前→後」が増額幅を出す）。
            // 「にする」まで書くと札の 1 行（406px・12px）を地域つき・広告で超えた（text_width）
            ConditionVerb.Raise => L.F("{0}を{1}倍に", noun, RaiseRatio(tenths)),
            _ => L.F("{0}を見直す", noun)
        };
    }

    // 段の倍率（1.25・1.5）。段の範囲外は空
    private static string RaiseRatio(int step) => step >= 1 && step <= GovernanceConstants.ScaleUpStepBp.Length
        ? (GovernanceConstants.ScaleUpStepBp[step - 1] / 10000m).ToString(CultureInfo.InvariantCulture)
        : string.Empty;

    // 差し戻しの後は、同じ系列の新しい版を画面の稟議に写す（額・見込み・内容も新しい版の値・Core は差し戻しで支出を書き換える＝ProposalRewrite）
    public static void SyncAfterReturn(HqProposalView.Proposal proposal)
    {
        WorldState world = GameRun.World;
        if (world == null) return;
        GovernanceState g = world.Governance;
        ProposalState old = g.Proposals.Find(x => x.Id == proposal.CoreId);
        if (old == null) return;
        ProposalState next = g.Proposals.Find(x => x.SeriesId == old.SeriesId && x.Version == old.Version + 1);
        if (next == null) return;
        // 差し戻しの新版は Core で起案中（Drafted）から始まる。起案の直後の稟議と同じく、ここで合議を済ませて決裁待ちにする。
        // 起案中のままだと差し戻しの札と条件の札が Core から 1 枚も返らず、全部「この案には使えない」になった（タスク 20261118-11f110f2・DeskDecisionCheck D18）
        if (next.Status == ProposalStatus.Drafted) ProposalDecisionService.CompleteConsultations(world, next.Id, PreviousRevenue(world), true);
        Fill(world, proposal, next);
    }

    // 決裁の段（Decision）の担当は Core の経路が決める。無ければ -1
    private static int DeciderOfficerId(WorldState world, ProposalState p)
    {
        ResolvedRoute route = ProposalDecisionService.ResolveRoute(world.Governance, p, world.Tick);
        if (route.Error != RouteError.None) return -1;
        RouteStage stage = route.Stages.Find(s => s.Kind == ProposalReviewStage.Decision);
        if (stage == null || stage.Slots.Count == 0) return -1;
        return stage.Slots[0].OfficerId;
    }

    // 差し戻しの回数は Core の「当期の Revisions 行」（ProposalPresidentDecision.Row・ReturnedCount と同じ式。期をまたいで 0 から数え直す）。版の番号からは数えない（fix2-desk #4）
    public static int CoreReturnCount(WorldState world, ProposalState p)
    {
        int i = world.Governance.Revisions.FindIndex(x => x.SeriesId == p.SeriesId && x.Quarter.Value == world.Tick.Value);
        return i < 0 ? 0 : world.Governance.Revisions[i].ReturnedCount;
    }

    // 差し戻して新版ができるか。ProposalPresidentDecision.Return の試し書き換え（費用 8 割・CostScaleTenths=8 は Core の private 定数）を同じ手順で行い、1 つも通らなければ新版が作れず Returned のまま残る（fix2-desk #2・core #4）
    // 差し戻せない理由の 1 行（机の帯・幅 298px）。人事の稟議は §12 の札が効かないとき、ほかは新版を作れない資金の案
    public static string NoReturnLine(HqProposalView.Proposal proposal)
    {
        var p = GameRun.World?.Governance.Proposals.Find(x => x.Id == proposal.CoreId && x.Version == proposal.CoreVersion);
        var personnel = p != null && (OrganizationStep.IsOrganizationKind(p.Kind) || AppointBundle.IsAppointKind(p.Kind));
        return personnel ? L.T("この人事の案は作り直せず、差し戻せません。") : L.T("資金の案は作り直せず、差し戻せません。");
    }

    public static bool CanReturn(HqProposalView.Proposal proposal)
    {
        WorldState world = GameRun.World;
        ProposalState p = world?.Governance.Proposals.Find(x => x.Id == proposal.CoreId && x.Version == proposal.CoreVersion);
        return p == null || CanReturn(world, p);
    }

    public static bool CanReturn(WorldState world, ProposalState p)
    {
        // 人事の稟議（採用・研修・職場の更新・部長の増員）は費用の 8 割に変えず、§12 の札だけで出し直す（rev1 §5）。札が 1 枚でも押せれば差し戻せる
        if (OrganizationStep.IsOrganizationKind(p.Kind) || AppointBundle.IsAppointKind(p.Kind))
            return world.Governance.Proposals.Exists(x => x.Id == p.Id && x.Version == p.Version) && CardOptions(world, p).Exists(o => o.Available);
        var probe = new ProposalState { Kind = p.Kind, DueTick = p.DueTick, Actions = p.Actions, Forecast = p.Forecast };
        foreach (ProposalAction a in p.Actions)
        {
            var card = new ConditionSelection { ActionId = a.Sequence, TargetId = a.Target0, Tenths = 8, Verb = (int)ConditionVerb.Keep };
            ProposalRewriteResult r = ProposalRewrite.TryRewrite(world, probe, card);
            if (r.Error != RewriteError.None) continue;
            probe.Actions = r.Actions;
            probe.Forecast = r.Forecast;
        }
        return !ReferenceEquals(probe.Actions, p.Actions);
    }

    // 承認すると Core が予約せず取締役会待ちにする稟議か（ProposalPresidentDecision.IsBoardMatter。資金繰りの防衛の借入・国債と、総資産の 1% 超の設備投資・借入・国債処分）
    public static bool WaitsBoardIfApproved(WorldState world, ProposalState p) => ProposalPresidentDecision.IsBoardMatter(world, p);

    // 最後の期（期 16）に、承認すると取締役会待ちになる稟議の「承認」を押せなくするか（取締役会の審議の板が残りの期に無く、待ちのまま実行されない・根拠: タスク 20261113-5516ce8f）
    public static bool ApprovalBlockedAtTermEnd(HqProposalView.Proposal proposal) =>
        GameRun.IsFinalPeriod(GameRun.PeriodNumber) && proposal.WaitsBoard;

    // 押す前に出す承認の断り（Core の承認の HardViolation と同じ判定。押して断られて学ぶ形をやめる・design-gap P2-4・P2-7）。無ければ null
    public static string ApprovalBlockedText(HqProposalView.Proposal proposal)
    {
        // 上場の稟議の判定は世界を複製するので、版ごとに覚える（机の組み直しのたびに呼ばれる）。決裁・期の変わり目に ForgetConditionOptions と一緒に捨てる
        var key = (proposal.CoreId, proposal.CoreVersion);
        if (BlockedCache.TryGetValue(key, out var cached)) return cached;
        var text = BlockedTextOf(proposal);
        if (GameRun.World != null && GameRun.Phase == GameRun.PhaseKind.Open) BlockedCache[key] = text;
        return text;
    }

    private static readonly Dictionary<(int id, int version), string> BlockedCache = new Dictionary<(int, int), string>();

    private static string BlockedTextOf(HqProposalView.Proposal proposal)
    {
        var p = CurrentState(proposal, out var world);
        if (p == null) return null;
        var rival = PriceRivalText(world, p, true);
        if (rival != null) return rival;
        // Core の Decide の hard と同じ判定（中身の無い訂正・事後は断らない）。理由の札があればそれを、無ければ（額が 0 以下・借入の枠超え・広告の範囲・昇進の対象の失効）一般の断りを、押す前に出す（review-v38 P3）
        if (!ProposalDecisionService.ApprovalIsHardViolation(world, p)) return null;
        var why = ProposalDecisionService.NotExecutableReason(world, p);
        return RefusalText(why == null ? "HardViolation" : "HardViolation:" + why);
    }

    // 保留の前に失う物の一言（ringi-spec §4.2「保留前に失うものを表示」・design-gap P3-5・押印の一言の枠 210px・13px）。無ければ null
    public static string HoldLossText(HqProposalView.Proposal proposal)
    {
        var p = CurrentState(proposal, out var world);
        if (p == null) return null;
        var (cut, expires) = ProposalPresidentDecision.HoldLoss(world, p);
        var morale = cut > 0 ? L.F("士気{0}{1}", Delta.Minus, cut.ToString(CultureInfo.InvariantCulture)) : string.Empty;
        if (expires) return L.F("期限が切れて閉じます{0}", (morale.Length > 0 ? L.F("・{0}", morale) : string.Empty));
        return morale.Length > 0 ? L.F("翌期に回り、起案部署の{0}", morale) : L.T("翌期に回ります");
    }

    // 「選挙後に回す」を選んだときの一言（PL-14・PL-15）: 再開する期と、待つ費用 D＝E_r0 × 遅れる期数 ÷ 4（RegimeWait.WaitCost・DelayIfHeldNow）。読む画面の理由の箱（268px・13px・2 行）
    public static string RegimeWaitText(HqProposalView.Proposal proposal)
    {
        var p = CurrentState(proposal, out var world);
        if (p == null || !RegimeWait.TryGet(world, p, out var record)) return null;
        var delay = RegimeWait.DelayIfHeldNow(world, record);
        return L.F("{0}に再開・遅れの費用 {1}ドル", GameRun.LabelOf(GameRun.PeriodOfTick(record.ElectionTick + 1)), Money.ShowCu(RegimeWait.WaitCost(record, delay)));
    }

    // 未決の同じ料金の競合の一言（無ければ null。基本設計 97-ringi-design 389-395「異値は互いを競合稟議として表示」・先に承認した方だけが通る）。承認は押せるので「承認できません」とは言わず、相手の番号と先着で決まることを出す（muse が却下するまで進めないと読んだ・20261205-dd90216c）
    public static string OpenPriceRivalText(HqProposalView.Proposal proposal)
    {
        var p = CurrentState(proposal, out var world);
        return p == null ? null : PriceRivalText(world, p, false);
    }

    // 押印の一言の枠 210px・13px に入る形（番号は長い「企画-10-004」で測って 206px）。相手が複数なら先の 1 件
    private static string PriceRivalText(WorldState world, ProposalState p, bool approved)
    {
        var rivals = GovernanceFlow.PriceRivals(world, p, approved);
        return rivals.Count == 0 ? null : L.F("同じ料金は{0}{1}", LabelOf(world.Governance, rivals[0]), (approved ? L.T("で承認済み") : L.T("と先着順")));
    }

    // 同じ料金の承認済みがあるか。条件で額を変えても料金の枠は同じ。Core は条件付き承認そのものは断らないが、続く承認（版を上げた案の決裁）で PriceConflict として断るので、押す前に止める
    public static bool HasApprovedPriceRival(HqProposalView.Proposal proposal) => HasPriceRival(proposal, true);

    private static bool HasPriceRival(HqProposalView.Proposal proposal, bool approved)
    {
        var p = CurrentState(proposal, out var world);
        return p != null && GovernanceFlow.PriceRivals(world, p, approved).Count > 0;
    }

    private static ProposalState CurrentState(HqProposalView.Proposal proposal, out WorldState world)
    {
        world = GameRun.World;
        if (world == null || GameRun.Phase != GameRun.PhaseKind.Open || proposal.CoreId == 0) return null;
        return world.Governance.Proposals.Find(x => x.Id == proposal.CoreId && x.Version == proposal.CoreVersion);
    }

    // 決裁の後の実際の状態（Core の DecisionStates）が取締役会待ちか
    public static bool IsWaitingBoard(HqProposalView.Proposal proposal)
    {
        WorldState world = GameRun.World;
        return world != null && world.Governance.DecisionStates.Exists(x => x.ProposalId == proposal.CoreId && x.Version == proposal.CoreVersion && x.Kind == ProposalDecisionKind.WaitingBoard);
    }

    // Core が決裁を断った理由（Decide の reason）を、机の一言（13px・210px＝16 字まで）にする（fix2-desk #3・ui-policy 画面の文 2「足りないまま押されたら何が足りないかを一言で返す」）
    public static string RefusalText(string reason)
    {
        switch (reason)
        {
            // HardViolation は額だけでなく、今の世界で実行できない中身（StarterTemplates.IsExecutable）でも出る
            case "HardViolation": return L.T("今の状態では実行できません");
            case "HardViolation:CapexCap": return L.T("設備投資の枠を超えています");
            case "HardViolation:License": return L.T("免許の条件では建てられません");
            case "HardViolation:Halt": return L.T("当局の敷設停止で建てられません");
            case "HardViolation:PriceCap": return L.T("料金の上限を超えています");
            case "HardViolation:PriceStep": return L.T("対抗の値下げ幅を超えています");
            case "HardViolation:Covenant": return L.T("借入の制限を超えています");
            case "HardViolation:GovBond": return L.T("国債の残高が足りません");
            case "HardViolation:Ipo": return L.T("今は上場を申請できません");
            case "HardViolation:" + ProposalDecisionService.PriceConflictReason: return L.T("同じ料金の案を承認済みです");
            case "ReturnCardInvalid": return L.T("この理由では出し直せません");
            case "ReturnLimit":
            case "BelowReturnLimit": return L.T("差し戻しの回数が合いません");
            default: return L.T("この稟議は今は決められません");
        }
    }

    // 題（種類ごとの名詞）。短い名詞句にするのは虎の巻 ringi-title.md（件名は内容が一目で分かる端的な表現）。語順は根拠なし（rationale.md の未決箱の題の行）
    // 市場の名前は WorldNames（市場の型を言う語）
    private static readonly string[] RegionNames = WorldNames.Markets;

    // 人事の稟議（採用・研修・職場の更新）は対象の部署で言う（「営業部の採用（5 人）」）。ほかは市場で言う
    private static string TitleOf(ProposalState p) => PurposePrefix(p) + (OrganizationKind(p.Kind) ? OrganizationTitle(p) : IsDividendRaise(p) ? L.T("株主還元（増配）") : WithBundleScope(p, TitleOf(p.Kind, p.RegionId)));

    private static string ListTitleOf(ProposalState p) => PurposePrefix(p) + (OrganizationKind(p.Kind) ? L.F("{0}｜{1}", OrganizationNoun(p), TargetDepartmentName(p)) : IsDividendRaise(p) ? L.T("株主還元｜増配") : WithBundleScope(p, ListTitleOf(p.Kind, p.RegionId)));

    // 18 型（株主還元）の増配の案: 配当の行の RateBp の目印（Core の StarterTemplates.BuildShareholderReturn・起案が稟議の中身から作り直されるので理由の番号には持てない）
    private static bool IsDividendRaise(ProposalState p) =>
        p.Kind == ProposalKind.ShareholderReturn && p.Actions.Exists(a => a.CommandId == GovernanceConstants.CommandIdDeclareDividend && a.RateBp == GovernanceConstants.DividendRaiseMark);

    // 変更・訂正・事後の稟議（ringi-spec §6）は元と同じ種類で起案されるので、題の頭で区別する
    private static string PurposePrefix(ProposalState p) => p.Purpose switch
    {
        ProposalPurpose.Change => L.T("【変更】"),
        ProposalPurpose.Correction => L.T("【訂正】"),
        ProposalPurpose.ExPost => L.T("【事後】"),
        _ => string.Empty
    };

    // 束の稟議（地域だけ違う似た案をまとめた 1 件・32 点の 8）は、題の地域名を「先頭の地域ほか N 地域」にする
    private static string WithBundleScope(ProposalState p, string title)
    {
        var scope = BundleScope(p);
        if (scope == null || p.RegionId < 0 || p.RegionId >= RegionNames.Length) return title;
        var at = title.IndexOf(RegionNames[p.RegionId], StringComparison.Ordinal);
        return at < 0 ? title : title.Substring(0, at) + scope + title.Substring(at + RegionNames[p.RegionId].Length);
    }

    // 束の範囲の言い方。1 地域の案は null
    private static string BundleScope(ProposalState p)
    {
        var regions = ProposalGenerator.BundleRegions(p);
        if (regions.Count < 2) return null;
        return L.F("{0}ほか{1}地域", RegionText(regions[0]), (regions.Count - 1).ToString(CultureInfo.InvariantCulture));
    }

    private static bool OrganizationKind(ProposalKind kind) => OrganizationStep.IsOrganizationKind(kind);

    private static string OrganizationTitle(ProposalState p) => L.F("{0}の{1}", TargetDepartmentName(p), OrganizationNoun(p));

    private static string OrganizationNoun(ProposalState p)
    {
        p = ActionSource(p);
        var heads = p.Actions.Count > 0 ? p.Actions[0].Quantity : 0;
        return p.Kind switch
        {
            ProposalKind.Hire => L.F("採用（{0}人）", heads.ToString(CultureInfo.InvariantCulture)),
            ProposalKind.Training => L.T("研修"),
            _ => L.T("職場の更新")
        };
    }

    // 訂正の稟議は空束（AmendmentProposals.StartCorrection）なので、部署と人数は元の稟議の束から読む
    private static ProposalState ActionSource(ProposalState p)
    {
        if (p.Actions.Count > 0 || p.ParentProposalId == 0) return p;
        var g = GameRun.World?.Governance ?? GameRun.PendingWorld?.Governance;
        var parent = g?.Proposals.Find(x => x.Id == p.ParentProposalId && x.Version == p.ParentVersion) ?? g?.Proposals.Find(x => x.Id == p.ParentProposalId);
        return parent ?? p;
    }

    // 人事の稟議の対象の部署（束の OrganizationTargetId）
    private static string TargetDepartmentName(ProposalState p)
    {
        p = ActionSource(p);
        var g = GameRun.World?.Governance ?? GameRun.PendingWorld?.Governance;
        if (g == null || p.Actions.Count == 0) return string.Empty;
        var index = g.Departments.FindIndex(x => x.Id == p.Actions[0].OrganizationTargetId);
        return index < 0 ? string.Empty : DepartmentKindName(g.Departments[index].Kind);
    }

    private static string TitleOf(ProposalKind kind, int regionId)
    {
        var noun = NounOf(kind);
        if (regionId < 0 || regionId >= RegionNames.Length || noun.Length == 0) return noun;
        var region = RegionNames[regionId];
        // 名詞の頭が「市場の」で地域名が「市場」で終わるとき（市場の獲得）だけ、頭の「市場の」を落とす（第1市場の市場の獲得 の二重を防ぐ・20261111-4ee4bccd）
        if (noun.StartsWith("市場の", StringComparison.Ordinal) && region.EndsWith("市場", StringComparison.Ordinal))
            return L.F("{0}の{1}", region, noun.Substring("市場の".Length));
        return L.FC("{0}の{1}", "地域の題", region, RegionTitleNounOf(kind) ?? noun);
    }

    // 地域つきの題の名詞。「都心の混雑の解消」と「の」が重なる題は「都心の混雑解消」にし、英語は「Reduce network congestion in City Center」の動詞の形にする（予告の検収 shots-v6・v7）
    private static string RegionTitleNounOf(ProposalKind kind)
    {
        switch (kind)
        {
            case ProposalKind.CoreRegionAcquisition: return L.T("顧客獲得");
            case ProposalKind.LowPriceService: return L.T("低廉サービス料金改定");
            case ProposalKind.ValueUpgrade: return L.T("品質向上");
            case ProposalKind.CompetitorCounter: return L.T("競合への対抗", "地域の題");
            case ProposalKind.CongestionRelief: return L.T("混雑解消");
            case ProposalKind.OutOfCoverageExpansion: return L.T("圏外地域への拡大", "地域の題");
            case ProposalKind.ChurnPrevention: return L.T("解約防止");
            case ProposalKind.PriceRevision: return L.T("料金見直し");
            default: return null;
        }
    }

    // 一覧の題（行為｜対象）。行為を先に、対象（市場・サービス）を後に書く。種類ごとに 1 行ずつ決める（機械的な一括変換はしない・rationale.md の一覧の行）
    private static string ListTitleOf(ProposalKind kind, int regionId)
    {
        var region = regionId >= 0 && regionId < RegionNames.Length ? RegionNames[regionId] : string.Empty;
        switch (kind)
        {
            case ProposalKind.LowPriceService:
                return region.Length == 0 ? L.T("料金改定｜低廉サービス") : L.F("料金改定｜{0}・低廉サービス", region);
            case ProposalKind.CoreRegionAcquisition: return WithRegion(L.T("顧客の獲得"), region);
            case ProposalKind.ValueUpgrade: return WithRegion(L.T("品質の向上"), region);
            case ProposalKind.CompetitorCounter: return WithRegion(L.T("競合への対抗"), region);
            case ProposalKind.CongestionRelief: return WithRegion(L.T("混雑の解消"), region);
            case ProposalKind.OutOfCoverageExpansion: return WithRegion(L.T("圏外地域への拡大"), region);
            case ProposalKind.ChurnPrevention: return WithRegion(L.T("解約の防止"), region);
            case ProposalKind.LiquidityDefense: return L.T("資金繰りの防衛");
            case ProposalKind.CapitalRaise: return L.T("上場の申請");
            case ProposalKind.Promotion: return L.T("部長の増員｜課長から昇進");
            case ProposalKind.ExternalHire: return L.T("課長の中途採用｜3人から");
            case ProposalKind.RegulatoryCompliance: return L.T("制度対応｜免許の義務の網");
            case ProposalKind.SpectrumAcquisition: return L.T("周波数確保｜競りへの入札");
            case ProposalKind.CapitalIncrease: return L.T("増資｜競りの入札余力");
            case ProposalKind.PriceRevision: return WithRegion(L.T("料金の見直し"), region);
            case ProposalKind.CostReview: return L.T("費用の見直し｜広告");
            case ProposalKind.ShareholderReturn: return L.T("株主還元｜配当");
            default: return string.Empty;
        }
    }

    private static string WithRegion(string action, string region) => region.Length == 0 ? action : L.F("{0}｜{1}", action, region);

    private static string NounOf(ProposalKind kind)
    {
        switch (kind)
        {
            case ProposalKind.CoreRegionAcquisition: return L.T("顧客の獲得");
            case ProposalKind.LowPriceService: return L.T("低廉サービスの料金改定");
            case ProposalKind.ValueUpgrade: return L.T("品質の向上");
            case ProposalKind.CompetitorCounter: return L.T("競合への対抗");
            case ProposalKind.CongestionRelief: return L.T("混雑の解消");
            case ProposalKind.OutOfCoverageExpansion: return L.T("圏外地域への拡大");
            case ProposalKind.ChurnPrevention: return L.T("解約の防止");
            case ProposalKind.LiquidityDefense: return L.T("資金繰りの防衛");
            case ProposalKind.CapitalRaise: return L.T("上場の申請");
            case ProposalKind.Promotion: return L.T("部長の増員");
            case ProposalKind.ExternalHire: return L.T("課長の中途採用");
            case ProposalKind.RegulatoryCompliance: return L.T("制度対応（免許の義務の網）");
            case ProposalKind.SpectrumAcquisition: return L.T("周波数の確保");
            case ProposalKind.CapitalIncrease: return L.T("増資");
            case ProposalKind.PriceRevision: return L.T("料金の見直し");
            case ProposalKind.CostReview: return L.T("費用の見直し（広告）");
            case ProposalKind.ShareholderReturn: return L.T("株主還元（配当）");
            default: return string.Empty;
        }
    }

    // 稟議の番号「<部署>-<年度>-<年度内の連番>」（ur87 の最終確認のユーザーの指定）。連番は同じ年度に起案された系列を、最初の起案の早い順（同じなら系列の番号順）に数える。
    // 差し戻しの新しい版は同じ系列なので同じ番号。期 1 より前に起案された系列は年度の初めの期に入れる
    public static string LabelOf(GovernanceState g, ProposalState p)
    {
        var first = new Dictionary<int, long>();
        foreach (var other in g.Proposals)
            if (!first.TryGetValue(other.SeriesId, out var tick) || other.DraftedTick.Value < tick) first[other.SeriesId] = other.DraftedTick.Value;
        var year = YearOfTick(first[p.SeriesId]);
        var serial = 1;
        foreach (var pair in first)
            if (pair.Key != p.SeriesId && YearOfTick(pair.Value) == year && (pair.Value < first[p.SeriesId] || (pair.Value == first[p.SeriesId] && pair.Key < p.SeriesId))) serial++;
        return DepartmentCode(g, p) + "-" + year.ToString(CultureInfo.InvariantCulture) + "-" + serial.ToString("000", CultureInfo.InvariantCulture);
    }

    // 新聞の経緯の行など、Core の稟議 ID から番号を引く。見つからなければ null
    public static string LabelOfId(int proposalId)
    {
        var g = GameRun.ReadWorld?.Governance;
        var p = g?.Proposals.Find(x => x.Id == proposalId);
        return p == null ? null : LabelOf(g, p);
    }

    private static int YearOfTick(long tick) => GameRun.YearOf(Math.Max(1, GameRun.PeriodOfTick(tick)));

    // 番号に入れる部署の略（札の幅に入る 2 字・ネットワークは通信の現場の略の NW）
    private static string DepartmentCode(GovernanceState g, ProposalState p)
    {
        // 部署名（訳した字）の字面ではなく種類で選ぶ
        var index = g.Departments.FindIndex(x => x.Id == p.LeadDepartmentId);
        var kind = index < 0 ? (DepartmentKind?)null : g.Departments[index].Kind;
        return kind switch
        {
            DepartmentKind.Sales => L.T("営業"),
            DepartmentKind.Network => "NW",
            DepartmentKind.CustomerCare => L.T("顧客"),
            DepartmentKind.HumanResources => L.T("人事"),
            DepartmentKind.Finance => L.T("財務"),
            DepartmentKind.StrategyLegal => L.T("法務"),
            DepartmentKind.SalesPlanning => L.T("企画"),
            _ => L.T("本社")
        };
    }

    // 合議の印（S01 C06 合議者欄: 部署・人物・賛否）。起案者本人の印は数えない。Core に公開の意見の文は無いので発言は補わない（S01 C06「公開意見がない場合は発言を補わない」）
    public static string[] ConsultationLinesOf(GovernanceState g, ProposalState p)
    {
        var rows = new List<string>();
        foreach (var c in p.Consultations)
        {
            if (c.OfficerId == p.DrafterOfficerId) continue;
            var dept = g.Departments.FindIndex(x => x.Id == c.DepartmentId);
            var key = PersonRoster.KeyOfOfficer(c.OfficerId);
            var who = key != null && PersonRoster.TryFind(key, out var person) ? person.Name + " " + person.Role : L.T("役職者");
            rows.Add(L.F("{0}：{1}{2}", (dept < 0 ? string.Empty : DepartmentKindName(g.Departments[dept].Kind) + " ") + who, VerdictWord(c.Verdict), ConcernBasis(c)));
        }
        return rows.ToArray();
    }

    // 懸念の印に根拠の KPI を添える（反対の印だけにしない・97-ringi-design 基:214）。番号は Core の EvidenceKey（ProposalConsultationScoring.WriteMark）
    private static readonly string[] ConcernKpiNames = { L.T("利益率"), L.T("シェア"), L.T("品質"), L.T("コスト"), L.T("資金"), L.T("士気") };

    private static string ConcernBasis(ConsultationState c) =>
        c.Verdict == GovernanceConstants.VerdictConcern && c.EvidenceKey >= 1 && c.EvidenceKey <= ConcernKpiNames.Length
            ? L.F("（根拠：{0}の見込み）", ConcernKpiNames[c.EvidenceKey - 1])
            : string.Empty;

    public static string VerdictWord(int verdict) =>
        verdict == GovernanceConstants.VerdictSupport ? L.T("賛成") : verdict == GovernanceConstants.VerdictConcern ? L.T("懸念") : L.T("留保");

    private static string DepartmentName(GovernanceState g, ProposalState p)
    {
        var index = g.Departments.FindIndex(x => x.Id == p.LeadDepartmentId);
        return index < 0 ? string.Empty : DepartmentKindName(g.Departments[index].Kind);
    }

    // 合議の点（コスト・資金の KPI 換算）に使う前期の売上（P/L の売上・1 期前）
    private static Carrier.Core.Model.Money PreviousRevenue(WorldState world) => new Carrier.Core.Model.Money(Carrier.Core.Economy.Sr.Read(world, Carrier.Core.Economy.Sr.C7_Revenue, 1));

    public static string DepartmentKindName(DepartmentKind kind)
    {
        switch (kind)
        {
            case DepartmentKind.Sales: return L.T("営業部");
            case DepartmentKind.Network: return L.T("ネットワーク部");
            case DepartmentKind.CustomerCare: return L.T("顧客対応部");
            // 名前は人事情報の組織図（docs/ui/screens/S19-hr-info.md）と同じ
            case DepartmentKind.HumanResources: return L.T("人事総務部");
            case DepartmentKind.Finance: return L.T("財務部");
            case DepartmentKind.StrategyLegal: return L.T("経営企画法務室");
            case DepartmentKind.SalesPlanning: return L.T("営業企画部");
            case DepartmentKind.Secretariat: return L.T("秘書室");
            default: return string.Empty;
        }
    }

    // 申請者: 名前と肩書は PersonRoster から。表に無い役員は役職名だけ
    public static string ProposerOf(GovernanceState g, ProposalState p)
    {
        var key = PersonRoster.KeyOfOfficer(p.DrafterOfficerId);
        if (key == null || !PersonRoster.TryFind(key, out var person)) return ProposerName(g, p);
        return person.Name + " " + person.Role;
    }

    // 顔（肖像の鍵）は PersonRoster の鍵をそのまま使う。表に無い役員は空
    private static string FaceOf(ProposalState p)
    {
        var key = PersonRoster.KeyOfOfficer(p.DrafterOfficerId);
        if (key == null || !PersonRoster.TryFind(key, out var person)) return string.Empty;
        return person.Key;
    }

    // 内容の欄: 束の命令を 1 行ずつ（設備・料金・広告・借入・国債・上場）。番号に結んだ文は持たない
    private static string[] ContentLinesOf(ProposalState p)
    {
        if (BundleScope(p) != null) return BundleContentLinesOf(p);
        var rows = new List<string>();
        // 訂正の稟議は空の束（ringi-spec §6.2）。実行する物は無く、承認は誤りを正したことの記録になる
        if (p.Purpose == ProposalPurpose.Correction)
        {
            var g = GameRun.World?.Governance ?? GameRun.PendingWorld?.Governance;
            var parent = g?.Proposals.Find(x => x.Id == p.ParentProposalId && x.Version == p.ParentVersion);
            rows.Add(L.F("訂正：{0} の書面の誤り（{1}に見つかった）を正す", (parent == null ? L.T("前に実行した稟議") : LabelOf(g, parent)), GameRun.LabelOf(Math.Max(1, GameRun.PeriodOfTick(parent?.HiddenDiscoveredQuarter.Value ?? p.DraftedTick.Value)))));
            rows.Add(L.T("実行する物はありません（費用 0）"));
            return rows.ToArray();
        }
        foreach (var a in p.Actions)
        {
            if (a.OrganizationEffect == OrganizationEffectKind.Appoint)
            {
                // 部長の増員の束は候補 1 人 1 行（RateBp=1 が選択中）。内容の欄は選んだ人だけを書く（OfficerPromotion の束の約束）
                if (a.RateBp != 1) continue;
                // 中途採用の束の OrganizationTargetId は候補の人物キー（OfficerId ではない）・Target0 は配属先の部署
                rows.Add(p.Kind == ProposalKind.ExternalHire
                    ? L.F("採用：{0}を{1}の課長に（承認した四半期の末に着任）", MarketCandidateName(a.OrganizationTargetId), DepartmentNameById(a.Target0))
                    : L.F("昇進：{0}を部長に（承認した四半期の末に着任）", OfficerName(a.OrganizationTargetId)));
                rows.Add(L.F("人件費：1四半期 +{0}ドル（翌四半期から固定費）", Units.Man(Units.Count((long)Math.Round(Money.OkuLegacy(a.Amount.Raw) * 10000.0)))));
                continue;
            }
            switch (a.CommandId)
            {
                case CmdPlaceCapex: rows.Add(L.F("設備：{0}に {1}", RegionText(a.Target0), OkuLabel(a.Amount.Raw))); break;
                case CmdSetPlanPrice: rows.Add(L.F("料金：{0}・区分{1}を{2}", RegionText(a.Target0), (a.Target1 + 1).ToString(CultureInfo.InvariantCulture), PriceChangeText(a))); break;
                // 率を変えない広告の操作は行にしない（中身の無い行で見込みの表が頁からあふれた）
                case CmdSetAdBudget: if (a.RateBp != a.Quantity) rows.Add(L.F("広告：全社の広告費率を {0}変える", PointText(a.RateBp - a.Quantity))); break;
                case CmdDrawOrRepayLoan: rows.Add(L.F("借入：{0}", OkuLabel(a.Amount.Raw))); break;
                case CmdTradeGovBond: rows.Add(L.F("国債：{0}を売却", OkuLabel(a.Amount.Raw))); break;
                // 18 型（株主還元）の配当 1 本。払う額は Core が受ける上限（INV-E1・分配可能額）の内
                case GovernanceConstants.CommandIdDeclareDividend:
                    rows.Add(a.RateBp == GovernanceConstants.DividendRaiseMark ? L.F("増配：{0}を株主へ払う（払える上限まで）", OkuLabel(a.Amount.Raw)) : L.F("配当：{0}を株主へ払う（現金から出ていく）", OkuLabel(a.Amount.Raw)));
                    break;
                case CmdExecuteIpo:
                    rows.Add(L.F("上場：公開株式 {0}株", a.Quantity.ToString(CultureInfo.InvariantCulture)));
                    var ipo = IpoQuoteText(a.Quantity);
                    if (ipo != null) rows.Add(ipo);
                    break;
                // 20 型（周波数確保）の 2 段（core-proposal-generator.md「足した種類」の 23）
                case GovernanceConstants.CommandIdSetBidCap: rows.Add(L.F("入札の上限：{0}（入札の期に、この額まで入れる）", OkuLabel(a.Amount.Raw))); break;
                case GovernanceConstants.CommandIdSubmitBid: rows.Add(L.F("入札：{0}（落札したときに払うのは次の順位の額）", OkuLabel(a.Amount.Raw))); break;
                // 24 型（増資）の 2 段（stock-market.md §9.2・§9.3）
                case GovernanceConstants.CommandIdProposeAuthorizedCapital: rows.Add(L.F("発行承認枠：{0}株を株主総会に諮る（2四半期後から1年有効）", a.Quantity.ToString(CultureInfo.InvariantCulture))); break;
                case GovernanceConstants.CommandIdIssueEquity:
                    rows.Add(L.F("増資：{0}株を発行する（株価より安く売り、持ち株の比率は薄まる）", a.Quantity.ToString(CultureInfo.InvariantCulture)));
                    var issue = IssueQuoteText(a.Quantity);
                    if (issue != null) rows.Add(issue);
                    break;
                case GovernanceConstants.CommandIdPayOrganizationCost:
                    var target = TargetDepartmentName(p);
                    rows.Add(a.OrganizationEffect switch
                    {
                        OrganizationEffectKind.Hire => L.F("採用：{0}に{1}人（翌四半期に着任）", target, a.Quantity.ToString(CultureInfo.InvariantCulture)),
                        OrganizationEffectKind.Train => L.F("研修：{0}の全員（研修の充足を100に）", target),
                        _ => L.F("職場の更新：{0}（設備の古さを0に）", target)
                    });
                    rows.Add(L.F("費用：{0}（その四半期のその他営業費用）", OkuLabel(a.Amount.Raw)));
                    break;
            }
        }
        // 22 型（制度対応）は設備の行だけでは何のための網かが読めないので、義務の行を足す（core-proposal-generator.md「足した種類」の 22）
        if (p.Kind == ProposalKind.RegulatoryCompliance) rows.Add(L.T("義務：免許の被覆の期限か、地方の最低被覆（60%）に届かせる。落とすと是正命令から制裁が進む"));
        // 23 型が AUC-17f の追加の 1 枚（新しい世代の最初の競りで負けた自社だけ・最低価格）のときは、通常の競りと違う理由を言う
        var secondWorld = GameRun.World ?? GameRun.PendingWorld;
        if (p.Kind == ProposalKind.SpectrumAcquisition && secondWorld != null && Carrier.Core.Politics.AuctionSecondChance.IsAnnounced(secondWorld))
            rows.Add(L.F("世代{0}の最初の競りで負けたため、予告の{1}期後の追加の1枚が最低価格で買える（自社だけ・1世代に1回）", secondWorld.SecondChance.Gen + 1, Carrier.Core.Politics.AuctionSecondChance.NoticeToSettle));
        return rows.ToArray();
    }

    // 上場の見込み（FR-890 ③・FR-958・stock-market.md §11.4）: 今の公表情報で同じ式を当てた公開価格と手取り。
    // 公開価格は上場の期の初めの公表値で決まるので、それまでの業績で動く（実在の仮条件と同じ）
    private static string IpoQuoteText(long shares)
    {
        var world = GameRun.World;
        if (world == null || shares <= 0) return null;
        int slot = Carrier.Core.Market.IpoWiring.PlayerSlotOf(world);
        if (slot < 0 || world.S[slot] <= 0 || world.ListedSince.HasValue) return null;
        var d = Carrier.Core.Market.IpoWiring.Quote(world, slot, shares, Carrier.Core.Market.PoolHistory.PoolK(world),
            Carrier.Core.Market.CapitalParams.Default, Carrier.Core.Market.IpoParams.Default).Decision;
        // 今の数字で条件（プールの枠・株価の係留・引受・ブラックアウト）を満たさない値は、実行されない手取りになるので出さない
        if (!d.Ok) return null;
        return L.F("見込み：1株{0}ドル・手取り {1}（上場の期の初めに決まる）", Money.PriceCu(d.Price.PIpo.Raw), OkuLabel(d.Rcv.Raw));
    }

    // 増資の見込み（FR-958）: 今の株価で当てた受け取り（Core の CapitalActions.QuoteIssue・発行の期の株価と枠で動く）
    private static string IssueQuoteText(long shares)
    {
        var world = GameRun.World;
        if (world == null || shares <= 0) return null;
        int slot = Carrier.Core.Market.IpoWiring.PlayerSlotOf(world);
        if (slot < 0) return null;
        var q = Carrier.Core.Market.CapitalActions.QuoteIssue(world, slot, shares, world.Tick, world.PHat[slot],
            Carrier.Core.Market.TradingParams.Default, Carrier.Core.Market.CapitalParams.Default, Carrier.Core.Market.CapitalActions.ConvexWalk);
        if (q.Reason != Carrier.Core.Market.CapitalRejectReason.None) return null;
        return L.F("見込み：手取り {0}（{1}株・発行の期の株価で決まる）", OkuLabel(q.Rcv.Raw), q.Shares.ToString(CultureInfo.InvariantCulture));
    }

    // 料金の命令の字「1四半期 75→77ドル（値上げ）」。SetPlanPrice の Amount は変えた後の 1 加入者・1 四半期の料金、今の料金は世界の P。
    // 向きと額が無いと、獲得の案が値下げ・価値向上の案が値上げだと読めなかった（muse の 2 回目の報告・20261205-7bbd5621）。字の形は条件の候補の「1四半期 X→Yドル」に合わせる
    private static string PriceChangeText(ProposalAction a)
    {
        var after = a.Amount.Raw;
        var world = GameRun.World;
        if (world == null) return L.F("1四半期 {0}ドルに", global::Money.PriceCu(after));
        var now = world.P[WorldState.IdxCMS(CoreLoop.Player, a.Target0, a.Target1)].Raw;
        var word = after > now ? L.T("値上げ") : after < now ? L.T("値下げ") : L.T("据え置き");
        return L.F("1四半期 {0}→{1}ドル（{2}）", global::Money.PriceCu(now), global::Money.PriceCu(after), word);
    }

    // 束の稟議の内容の欄: 地域ごとに 1 行（設備の額・料金を変える区分）、全社の広告、合計の行。承認・却下は束ごと（PL 案 4fa283bc の 3）
    // 地域の額を 0.1 億で丸めると和が合計と食い違う（1.87×3＝5.6 が 1.9×3＝5.7 に見える）ので、そのときは全部を 0.01 億で出す（数字の嘘を出さない）
    private static string[] BundleContentLinesOf(ProposalState p)
    {
        var regions = ProposalGenerator.BundleRegions(p);
        long capexTotal = 0;
        foreach (var a in p.Actions)
            if (a.CommandId == CmdPlaceCapex && regions.Contains(a.Target0)) capexTotal += a.Amount.Raw;
        string Oku(long cu) => Money.ShowCu(cu);

        var rows = new List<string>();
        foreach (var region in regions)
        {
            var parts = new List<string>();
            foreach (var a in p.Actions)
            {
                if (a.Target0 != region) continue;
                if (a.CommandId == CmdPlaceCapex) parts.Add(L.F("設備 {0}ドル", Oku(a.Amount.Raw)));
                if (a.CommandId == CmdSetPlanPrice) parts.Add(L.F("区分{0} {1}", (a.Target1 + 1).ToString(CultureInfo.InvariantCulture), PriceChangeText(a)));
            }
            rows.Add(L.F("{0}：{1}", RegionText(region), string.Join(L.Sep, parts)));
        }
        foreach (var a in p.Actions)
            if (a.CommandId == CmdSetAdBudget && a.RateBp != a.Quantity) rows.Add(L.F("広告：全社の広告費率を {0}変える", PointText(a.RateBp - a.Quantity)));
        rows.Add(L.F("合計：{0}地域{1}（見込みは全地域の合計。承認・却下も一括）", regions.Count.ToString(CultureInfo.InvariantCulture), (capexTotal > 0 ? L.F("・設備 {0}ドル", Oku(capexTotal)) : string.Empty)));
        return rows.ToArray();
    }

    // 見込みの表（ringi-spec §2.4 の末尾・Core の ForecastReading）: 得る物・払う物・危うさに有利・不利・中立を付け、ほかの欄は内訳として評価なしで出す。
    // 同じお金を 2 行以上で評価しない（支出・営業 CF・現金余力・減収・費用が別々の不利の行になり、1 つの支出が 4〜6 票に見えた・design-forecast-table）。値 0 の行は出さない（資金の安全と見込みの幅は常に出す）
    private static ForecastRow[] ForecastRowsOf(ProposalState p)
    {
        var world = GameRun.World;
        var read = world != null ? ForecastReading.Rows(world, p) : ForecastReading.Rows(p, Carrier.Core.Model.Money.Zero, new Carrier.Core.Model.Money(long.MaxValue / 4), Carrier.Core.Model.Money.Zero);
        var rows = new List<ForecastRow>();
        var scope = BundleScope(p) ?? (p.RegionId >= 0 && p.RegionId < RegionNames.Length ? RegionNames[p.RegionId] : L.T("全社"));
        foreach (var r in read)
        {
            // 世界の無い所（GameRun.World が null）は使える額が分からないので資金繰りの行を出さない
            if (world == null && r.Kind == ForecastRowKind.CashSafety) continue;
            var row = RowOf(p, r, scope);
            if (row.HasValue) rows.Add(row.Value);
        }
        if (world != null) AddRegimeRows(world, p, rows);
        return rows.ToArray();
    }

    // 政権待ちの印のある稟議の見込みの内訳（PL-13・PL-14）: 回す前は 3 政権の 1 年の効き E_r（営業 CF の束あり−なし）と今の得票率の見込みを並べ、結果が出た後は結果の政権の E_r だけ。
    // 勝者の抽選は出さない。行の種類は Range（表に出ない種類）を借りる。OperatingCf を使うと年度計画の印（Helps）がこの行を読む
    private static void AddRegimeRows(WorldState world, ProposalState p, List<ForecastRow> rows)
    {
        if (!RegimeWait.TryGet(world, p, out var record)) return;
        // 印のまま選挙の確定を過ぎた（回さなかった）稟議には、もう選べない見込みを出さない
        if (record.Phase == RegimeWait.PhaseMarked && !RegimeWait.CanWait(world, p)) return;
        if (record.Phase == RegimeWait.PhaseSettled)
        {
            var effect = RegimeWait.DisplayedEffect(record, out var result);
            rows.Add(RegimeRow(RegimeShortNames[(int)result], L.F("1年の効き {0}", SignedCu(effect)), L.T("（当選）")));
            return;
        }
        var shares = RegimeWait.Shares(world);
        for (var r = 0; r < shares.Length && r < RegimeShortNames.Length; r++)
        {
            var pct = Math.Round(shares[r].Raw * 100m / Fx.OneRaw, 1, MidpointRounding.AwayFromZero);
            // 得票率は情報の頁の書き方（CoreLoop.RegimeSharesText の「短い名 xx.x%」）。名前の欄は 186px で「なら」「得票」を足すと超えた（text_width）
            rows.Add(RegimeRow(RegimeShortNames[r], L.F("1年の効き {0}", SignedCu(record.EffectOf(r))), " " + Units.Fixed(pct, 1, 1) + "%"));
        }
    }

    private static ForecastRow RegimeRow(string name, string value, string note) =>
        new ForecastRow(name, string.Empty, value, new ForecastReadingRow(ForecastSection.Detail, ForecastRowKind.Range, ForecastRating.None, 0, 0), note);

    // 政権の短い名（添字は Regime。CoreLoop の情報の頁の短い名と同じ語）
    private static readonly string[] RegimeShortNames = { L.T("市場自由化"), L.T("社会民主"), L.T("産業政策") };

    private static ForecastRow? RowOf(ProposalState p, ForecastReadingRow r, string scope)
    {
        var rating = RatingWord(r.Rating);
        // 読みの幅の内の差は中立（幅の値は行にせず、表の塊の終わりの注で言う・HqProposalView.AddForecastRows・ringi-spec §2.4 の末尾）
        string neutral = null;
        switch (r.Kind)
        {
            case ForecastRowKind.Share:
                return r.Value == 0 ? (ForecastRow?)null : new ForecastRow(L.F("{0}のシェア", scope), rating, PointText(r.Value), r, neutral);
            case ForecastRowKind.Quality:
                return r.Value == 0 ? (ForecastRow?)null : new ForecastRow(L.F("{0}の品質", scope), rating, SignedInt(r.Value) + L.T("点"), r, neutral);
            case ForecastRowKind.Morale:
                // 士気は会社得点の成分（ringi-spec §2.4）。人事の稟議は対象部署の 4 期の士気の差（Core の予測器・54 点の 102）
                return r.Value == 0 ? (ForecastRow?)null : new ForecastRow(L.T("士気"), rating, SignedInt(r.Value) + L.T("点"), r, neutral);
            case ForecastRowKind.PeopleGain:
                if (r.Value <= 0) return null;
                if (p.Kind == ProposalKind.Hire) return new ForecastRow(L.T("採用"), rating, L.F("+{0}人", r.Value.ToString(CultureInfo.InvariantCulture)), r);
                return new ForecastRow(p.Kind == ProposalKind.Training ? L.T("研修") : L.T("職場の更新"), rating, p.Kind == ProposalKind.Training ? L.T("部署の全員") : L.T("部署の職場"), r);
            case ForecastRowKind.NetCash:
                return r.Value == 0 ? (ForecastRow?)null : new ForecastRow(L.T("現金の増減"), rating, SignedCu(r.Value), r, L.T("（1年後の差）"));
            case ForecastRowKind.CashSafety:
                // 足りても有利にはしないので「中立」でなく「足りる」と言う（危うさの段で「中立」は良し悪しが逆に読めた）。値は営業費用 2 期分を残した後の余裕か不足
                return new ForecastRow(L.T("資金繰り"), r.Rating == ForecastRating.Unfavorable ? ShortWord : EnoughWord, r.Value >= 0 ? L.F("余裕 {0}", OkuLabel(r.Value)) : L.F("不足 {0}", OkuLabel(-r.Value)), r);
            case ForecastRowKind.Range:
                return null;
            case ForecastRowKind.CurrentSpend:
                if (r.Value == 0 || p.Kind == ProposalKind.CapitalRaise) return null;
                // 資金繰りの防衛の額は借入・国債売却で入る現金（Core の CurrentQuarterSpend の転用）なので「入金」（fix2-desk #6・core #9）
                if (p.Kind == ProposalKind.LiquidityDefense) return new ForecastRow(L.T("入金"), rating, OkuIsTiny(r.Value) ? OkuLabel(r.Value) : L.F("{0}ドル", Delta.Plus + OkuText(r.Value)), r);
                if (p.Kind == ProposalKind.ShareholderReturn) return new ForecastRow(L.T("配当の支払い"), rating, OkuLabel(r.Value), r);
                return new ForecastRow(L.T("今四半期の支出"), rating, OkuLabel(r.Value), r);
            case ForecastRowKind.FourQuarterSpend:
                // 次の 3 期を含む 4 期の支出（ringi-spec §1「当期／4期支出」）。今期の支出と同じ額なら重ねて出さない
                if (r.Value <= 0 || p.Kind == ProposalKind.LiquidityDefense || p.Kind == ProposalKind.CapitalRaise || r.Value == p.Forecast.CurrentQuarterSpend.Raw) return null;
                return new ForecastRow(L.T("1年の支出"), rating, OkuLabel(r.Value), r);
            case ForecastRowKind.RevenueLoss:
                // RevenueLoss は承認しない場合の売上 − 承認した場合の売上なので、負は増収（「減収：−0.3億ドル」と出た・20261205-dd90216c）
                return r.Value == 0 ? (ForecastRow?)null : new ForecastRow(r.Value > 0 ? L.T("減収") : L.T("増収"), rating, UnsignedCu(r.Value), r);
            case ForecastRowKind.Cost:
                // 費用は 1 年後の差だと名前の横に書き、減る向きは「削減できる費用」（20261202-5c23c528 の B9・人の答え）
                return r.Value == 0 ? (ForecastRow?)null : new ForecastRow(r.Value > 0 ? L.T("費用") : L.T("削減できる費用"), rating, UnsignedCu(r.Value), r, L.T("（1年後の差）"));
            case ForecastRowKind.OperatingCf:
                return r.Value == 0 ? (ForecastRow?)null : new ForecastRow(L.T("営業キャッシュフロー"), rating, SignedCu(r.Value), r);
            case ForecastRowKind.ProfitMargin:
                return r.Value == 0 ? (ForecastRow?)null : new ForecastRow(L.T("利益率"), rating, PointText(r.Value), r);
            // 配当の稟議（18 型）: 払った後の ROE の差（得る物）と、内訳の株価の動き（配当落ち）・配当後の現金
            case ForecastRowKind.Roe:
                return r.Value == 0 ? (ForecastRow?)null : new ForecastRow("ROE", rating, PointText(r.Value), r, neutral);
            case ForecastRowKind.PriceEffect:
                return r.Value == 0 ? (ForecastRow?)null : new ForecastRow(L.T("株価（配当落ち）"), rating, PointText(r.Value), r);
            case ForecastRowKind.CashAfter:
                return new ForecastRow(L.T("配当後の現金"), rating, OkuLabel(r.Value), r);
            default:
                return null;
        }
    }

    private static string RatingWord(ForecastRating rating) =>
        rating == ForecastRating.Favorable ? FavorableWord : rating == ForecastRating.Unfavorable ? UnfavorableWord : rating == ForecastRating.Neutral ? NeutralWord : string.Empty;

    private static string SignedInt(long value) => Delta.Signed(Math.Abs(value).ToString(CultureInfo.InvariantCulture), value);

    // 1 桁で 0.0 になる正の額は符号を付けず「1万ドル未満」と出す（「+0.0億ドル」では向きが読めない・F10）
    private static string SignedCu(long cu) => OkuIsTiny(cu) ? OkuLabel(cu) : L.F("{0}ドル", (cu > 0 ? Delta.Plus : string.Empty) + OkuText(cu));

    private static string UnsignedCu(long cu) => OkuLabel(Math.Abs(cu));

    // 見込みの段の見出し（S01・ringi-spec §2.4 の末尾）
    public static string SectionTitle(ForecastSection section) =>
        section == ForecastSection.Gain ? L.T("得る物") : section == ForecastSection.Pay ? L.T("払う物") : section == ForecastSection.Risk ? L.T("危うさ") : L.T("見込みの内訳");

    // 見込みの行の文字列（一言の判定・(z4) が読む形）。評価の無い内訳の行は「名前：値」
    private static string ForecastLineText(ForecastRow row) => row.Rating.Length == 0
        ? L.F("{0}：{1}", row.Name, row.Value)
        : L.F("{0}：{1}（{2}）", row.Name, row.Rating, row.Value);

    private static string[] ForecastLinesOf(ProposalState p) => Array.ConvertAll(ForecastRowsOf(p), row => ForecastLineText(row));

    // 見込みの 1 行（画面の 4 列: 名前・「：」・評価・値）。値は括弧の中の字（符号と単位つき）。段と欄の種類と元の値は Core の ForecastReading の行
    public readonly struct ForecastRow
    {
        public readonly string Name;
        public readonly string Rating;
        public readonly string Value;
        // 見込みの頁で名前の横に添える字（一言の判定・要点には出さない）
        public readonly string Note;
        public readonly ForecastSection Section;
        public readonly ForecastRowKind Kind;
        public readonly ForecastRating Grade;
        public readonly long Raw;

        public ForecastRow(string name, string rating, string value, ForecastReadingRow source, string note = null)
        {
            Name = name;
            Rating = rating;
            Value = value;
            Note = note;
            Section = source.Section;
            Kind = source.Kind;
            Grade = source.Rating;
            Raw = source.Value;
        }
    }

    // 見込みの一言（稟議の紙・表紙・実施状況の見込みの欄）: 有利な欄と不利な欄の名前を両方出す。どちらも無いときは「なし」。データの意味は変えない。語数の上限は下（紙の 1 行に入るように）。全部の行は見込みの頁に出る（8 行まで）
    private static string ForecastSummary(ProposalState p)
    {
        var favorable = new List<string>();
        var unfavorable = new List<string>();
        // 組み立てた行の字（訳した字）を切らずに、行の組（名前・向き）から選ぶ（他言語で「：」が無く落ちた・20261201-d623f9db）
        foreach (var row in ForecastRowsOf(p))
        {
            if (row.Grade == ForecastRating.Favorable) favorable.Add(row.Name);
            else if (row.Grade == ForecastRating.Unfavorable) unfavorable.Add(row.Name);
        }
        return L.F("有利な見込み：{0}／不利：{1}", NamesShort(favorable, FavorableNamesShown), NamesShort(unfavorable, UnfavorableNamesShown));
    }

    // 見込みの行の向きの語。行の組み立て（ForecastRowsOf・AddInt・AddCu）と一言の判定（IsFavorableLine・IsUnfavorableLine）が同じ語を使う（H1）
    private const string FavorableWord = "有利";
    private const string UnfavorableWord = "不利";
    // 読みの幅の内の差（ringi-spec §2.4 の末尾）
    private const string NeutralWord = "中立";
    // 資金繰りの行の評価の語（足りても有利にはしない）
    public const string EnoughWord = "足りる";
    public const string ShortWord = "足りない";

    private static bool IsFavorableLine(string line) => line.Contains("：" + FavorableWord + "（") || line.EndsWith("（" + FavorableWord + "）", StringComparison.Ordinal);

    private static bool IsUnfavorableLine(string line) => line.Contains("：" + UnfavorableWord + "（") || line.EndsWith("（" + UnfavorableWord + "）", StringComparison.Ordinal);

    // 稟議が効く年度計画の目標の印（「目標① ↑」）。見込みの有利な行が柱に効くときだけ出す（売上＝シェアが有利で減収が無い・EBITDA＝営業 CF が有利）。ROE は配当の稟議（18 型）の ROE の行が有利のときだけ出す
    public static string[] GoalMarksOf(ForecastRow[] rows)
    {
        var plan = AppHeader.Plan;
        if (plan == null || rows == null || rows.Length == 0) return Array.Empty<string>();
        var marks = new List<string>();
        for (var i = 0; i < plan.PillarCount; i++)
        {
            if (Helps(rows, plan.Pillars[i].Id)) marks.Add(L.F("目標{0} ↑", GoalNumbers[i]));
        }
        return marks.ToArray();
    }

    private static bool Helps(ForecastRow[] rows, int pillarId)
    {
        long Raw(ForecastRowKind kind) { foreach (var row in rows) if (row.Kind == kind) return row.Raw; return 0; }
        if (pillarId == 1) return Raw(ForecastRowKind.Share) > 0 && Raw(ForecastRowKind.RevenueLoss) <= 0;
        if (pillarId == 3) return Raw(ForecastRowKind.Roe) > ForecastReading.RoeBandBp;
        return pillarId == 2 && Raw(ForecastRowKind.OperatingCf) > 0;
    }

    private static readonly string[] GoalNumbers = { "①", "②", "③" };

    // 語数の上限は寸法の計算（紙の見込みの 1 行は幅 406・12px の字）。有利 2 語・不利 1 語・残りは「ほか N項目」。最大の組（有利 3 語以上・不利 2 語以上）は 84+103+55+48+24+55=369px（有利な見込み：・現金余力・営業 CF・ほか N項目・／不利：・支出・ほか N項目）で、紙 406px・表紙 442px に収まる。根拠なし（計算で決めた）
    private const int FavorableNamesShown = 2;
    private const int UnfavorableNamesShown = 1;

    private static string NamesShort(List<string> names, int shown)
    {
        if (names.Count == 0) return L.T("なし");
        if (names.Count <= shown) return string.Join(L.Sep, names);
        return L.F("{0}ほか{1}項目", string.Join(L.Sep, names.GetRange(0, shown)), (names.Count - shown).ToString(CultureInfo.InvariantCulture));
    }

    // bp（1 万分の 1）は初見の遊び手に大きさが伝わらないので、ポイント（百分率の差）で出す（初見役「材料なし」・20261113-c185c4dd）。0.05 ポイントに満たない差は符号だけ残して「0.1 ポイント未満」
    public static string PointText(long bp)
    {
        if (bp == 0) return L.T("0ポイント");
        var sign = bp > 0 ? Delta.Plus : Delta.Minus;
        var abs = Math.Abs(bp);
        if (abs < 5) return L.F("{0}0.1ポイント未満", sign);
        var tenths = (abs + 5) / 10;
        return L.F("{0}.{1}ポイント", sign + (tenths / 10).ToString(CultureInfo.InvariantCulture), (tenths % 10).ToString(CultureInfo.InvariantCulture));
    }


    // 要点（札を開いた頁と押印の前の頁の頭に出す 2 行）。見込みの表の有利の行を「効果」、不利の行を「負担」に並べる（表と同じ数え方・ringi-spec §2.4 の末尾）。
    // シェア・品質は範囲（地域・セグメント）を頭に付ける。資金繰りの防衛は入金を効果に出す
    private static string[] KeyPointsOf(ProposalState p)
    {
        var gains = new List<string>();
        var costs = new List<string>();
        if (p.Kind == ProposalKind.LiquidityDefense) gains.Add(L.F("今四半期の入金 {0}", OkuLabel(p.Forecast.CurrentQuarterSpend.Raw)));
        foreach (var row in ForecastRowsOf(p))
        {
            if (row.Grade != ForecastRating.Favorable && row.Grade != ForecastRating.Unfavorable) continue;
            (row.Grade == ForecastRating.Favorable ? gains : costs).Add(L.F("{0} {1}", row.Name, row.Value));
        }
        if (gains.Count == 0 && costs.Count == 0) return Array.Empty<string>();
        return new[]
        {
            PlanLineOf(p),
            L.F("効果：{0}", (gains.Count == 0 ? L.T("なし") : string.Join(L.Sep, gains))),
            L.F("負担：{0}", (costs.Count == 0 ? L.T("なし") : string.Join(L.Sep, costs)))
        };
    }

    // 要点の 1 行目: 年度計画のどの目標に効くか（印と同じ条件・GoalMarksOf）。見込みの表は費用の行が 4 つ重なり、行の数で比べると設備の案が損に見える。
    // 印に従う遊び方は 8 シード中 6 勝、表の有利・不利の行の数で決める遊び方は 0 勝だった（carrier-play gate・20261206-13f2194c）ので、勝ち負けに直結する印を要点の頭に置く。
    // 根拠: 桜井政博 #023 目の前に吊られたごほうび（目標を常に見せる）・#093 文字強調
    private static string PlanLineOf(ProposalState p)
    {
        var plan = AppHeader.Plan;
        if (plan == null) return PlanLinePrefix + "—";
        var rows = ForecastRowsOf(p);
        var hits = new List<string>();
        for (var i = 0; i < plan.PillarCount && i < GoalNumbers.Length; i++)
            if (Helps(rows, plan.Pillars[i].Id)) hits.Add(L.F("目標{0}{1}", GoalNumbers[i], PillarWord(plan.Pillars[i].Id)));
        return PlanLinePrefix + (hits.Count == 0 ? L.T("目標に効く見込みは無い") : L.F("{0}に効く", string.Join(L.Sep, hits)));
    }

    private static string PillarWord(int pillarId) => pillarId == 1 ? L.T("（売上）") : pillarId == 2 ? L.T("（EBITDA）") : string.Empty;




    // 申請額の字（HqProposalView が float に戻して表示する）は「G9」で往復させる。「0.0」で丸めてから表示の Money.Show でもう一度丸めると、旧い億の 0.1 刻みと CU の換算がずれ、机が新聞より 0.1 大きく出る（rv-numbers）
    public static string CostTextOf(long cu) => Money.OkuLegacy(cu).ToString("G9", CultureInfo.InvariantCulture);

    // 紙と会話で同じ申請額を出す。Cost は計算にも使う生の旧い億なので、この入口以外で表示しない。
    public static string DisplayCost(HqProposalView.Proposal proposal)
    {
        if (proposal == null) return string.Empty;
        if (proposal.CostTiny) return Money.TinyText;
        return proposal.CostCu is long cu ? OkuLabel(cu) : L.F("{0}ドル", Money.Show(float.Parse(proposal.Cost, CultureInfo.InvariantCulture)));
    }

    private static string OkuText(long cu) => Money.ShowCu(cu);

    // 1 万ドルの丸めで 0 になる正の額は「1万ドル未満」と出す（0 と出すと真のゼロに見える）。単位を含む
    private static string OkuLabel(long cu) => OkuIsTiny(cu) ? Money.TinyText : L.F("{0}ドル", OkuText(cu));

    // 1 桁の丸めで 0.0 になる正の額（真のゼロではない）
    private static bool OkuIsTiny(long cu) => cu > 0 && OkuText(cu) == "0";

    private static string RegionText(int market) => market >= 0 && market < RegionNames.Length ? RegionNames[market] : L.T("全国");

    // ICommand.CommandId（Commands.cs の C-01・C-03・C-04・C-08・C-12・C-25）
    private const int CmdPlaceCapex = 1;
    private const int CmdSetPlanPrice = 3;
    private const int CmdSetAdBudget = 4;
    private const int CmdDrawOrRepayLoan = 8;
    private const int CmdTradeGovBond = 12;
    private const int CmdExecuteIpo = 25;

    // 申請者の名前は未決（PeopleGen の名前の形が決まるまで）。役職名だけを出す
    private static string ProposerName(GovernanceState g, ProposalState p)
    {
        var index = g.Officers.FindIndex(x => x.Id == p.DrafterOfficerId);
        if (index < 0) return string.Empty;
        switch (g.Officers[index].Rank)
        {
            case OfficerRank.SectionChief: return L.T("課長");
            case OfficerRank.Director: return L.T("部長");
            case OfficerRank.ExecutiveOfficer: return L.T("執行役員");
            default: return string.Empty;
        }
    }
}
