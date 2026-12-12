using System;
using System.Collections.Generic;
using Carrier.Core.Governance;

// 取締役会（BoardView）が値を読む口。読むたびに今の値を返す（期の間に変わる値を構築時に固めない）。
// 本編の値は BoardMainInput が写す。序章の入力元はこの口を別に実装する。
public abstract class BoardInput
{
    // 期
    public abstract string PeriodText { get; }
    public abstract string PeriodLabel { get; }
    public abstract int PeriodNumber { get; }
    public abstract bool IsLastTerm { get; }
    // 次の期で効く仕組みを止める最後の期か（関所の期は含まない）。序章は IsLastTerm と同じ
    public virtual bool IsFinalTerm => IsLastTerm;
    // 閉じた年度末の号で自社が年次表彰を受けた（議長が冒頭で触れる・goal-system §3.2 の 4）。序章は false
    public virtual bool SelfAwarded => false;
    public abstract string LabelOf(int period);
    public abstract int YearOfIndex(int yearIndex);
    public abstract bool CanAdvance { get; }
    public abstract bool CloseBoardAtTermEnd();
    // 期を進めてから画面を切り替える（この順）
    public abstract void AdvancePeriod();
    public abstract bool IsGameEnded { get; }
    public abstract void ResolveDismissal();
    public abstract string PersonName(string portrait);

    // 議事
    public abstract bool RevisionRequired { get; }
    public abstract bool WaitingAgendaShown { get; }
    public abstract List<ProposalBridge.BoardWaitingItem> WaitingItems();
    // 取締役会待ちの稟議を採決する（票は Core の BoardVote）。成功のとき passed・yes・no を返す
    public abstract bool ResolveWaiting(int id, out bool passed, out int yes, out int no, out string reason);
    public abstract int CarriedOverCount();
    public abstract int NextPeriodDecidableCount();

    // 年度計画・議案
    public abstract FiscalPlanView Plan { get; }
    public abstract IReadOnlyList<AppHeader.PlanPillar> PlanPillars { get; }
    public abstract bool PillarLate(int id);
    public abstract bool ForcedMotion { get; }
    public abstract string MotionFigures(int reason);
    public abstract int DismissalStagePrev { get; }
    public abstract int ReasonDistrust { get; }
    public abstract int ReasonLoss { get; }
    public abstract int ReasonCash { get; }
    public abstract int ReasonScandal { get; }
    public abstract int MotionDirectors { get; }
    // 解職の議案の各取締役の票（添字は Core の DirectorTrust・true が賛成）と可決か。採決の演出が採決の前に読む。null なら演出を流さない
    public virtual bool[] MotionVotes(out bool passed)
    {
        passed = false;
        return null;
    }

    // 議長の場面（ChairSceneScript）。取締役会を開いた直後の場面（最終通知・年度計画の判定の講評）と、最終業績録へ進む前の場面（16 期の分かれ道）。
    // 流すなら台本を返し（その期に流した印も付ける）、無ければ null。seated は取締役会の部屋にその人の席があるか。序章は流さない
    public virtual ChairSceneScript.Scene OpeningScene(Func<string, string> nameOf, Func<string, bool> seated) => null;
    public virtual ChairSceneScript.Scene ClosingScene(Func<string, string> nameOf, Func<string, bool> seated) => null;

    // 報告・添付・稟議の数字
    public abstract int CountOutcomes(string judgment);
    public abstract int CountExecutedOutcomes();
    public abstract int OutcomesCount { get; }

    // 承認の件数の字。条件付き承認も承認に数え、あるときは内訳を添える（新聞の表の行の合計と合わせる・版 23 の通しプレイ A）
    public string ApprovedText()
    {
        var conditional = CountOutcomes(L.T("条件付き承認"));
        return L.F("承認{0}件{1}", (CountOutcomes(L.T("承認")) + conditional), (conditional > 0 ? L.F("（うち条件付き{0}件）", conditional) : string.Empty));
    }

    // 稟議の扱いの件数（報告の紙の要点と要約の頁）。取締役会待ちも数えて和を添付の一覧と合わせる（表示 9 件・実数 10 件・20261205-dd90216c）
    public string OutcomeText()
    {
        var board = CountOutcomes(L.T("取締役会待ち"));
        // 件数は期末の扱い。差し戻した稟議は作り直した版の扱いで数えるので、差し戻しの件は新版を作れず残ったときだけ出す（期中に差し戻しても「差し戻し0件」と出た・20261208-a2443c5c k6）
        var returned = CountOutcomes(L.T("差し戻し"));
        return L.F("{0}・却下{1}件・保留{2}件・{3}{4}{5}{6}件", ApprovedText(), CountOutcomes(L.T("却下")), CountOutcomes(L.T("保留")), (returned > 0 ? L.F("差し戻し{0}件・", returned) : string.Empty), (board > 0 ? L.F("取締役会待ち{0}件・", board) : string.Empty), (IsLastTerm ? L.T("未決") : L.T("持ち越し")), CountOutcomes(L.T("未決")));
    }
    public abstract float TotalSpend();
    // 今期の払い（過去に承認した分の分割も含む今期の総額・新聞 1 頁と同じ式）
    public abstract float ProposalPaid();
    public abstract float Cash();
    public abstract float Subscribers();
    public abstract float ReservedOku();
    // 添付の資料。頁の並びで、各頁は（字, 字の class）の行の並び
    public abstract (string Text, string Class)[][] Attachments { get; }

    // 規程（議題 02）
    // 施行中の規程の版（Core の RuleVersion）
    public abstract int RuleVersion { get; }
    public abstract IEnumerable<string> RuleBoardRows();
    // 社長の説明で読み上げる行（割合が変わった役職ごと）
    public abstract IEnumerable<string> RuleRemarkRows();
    // 採決（提出していなければ提出してから）と持越しの受け口。断られた理由を返す（通ったら null）。採決の票は Core の取締役の信任で決まる
    public abstract string VoteRevisionRules(out int yes, out int no, out bool passed);
    public abstract string DeferRevisionRules();

    // 序章の取締役会だけが変える口（本編は既定値のまま）
    // 見出しの期の行。既定は期の名と「期末」
    public virtual string HeadingText => L.F("{0}末", PeriodText);
    // 板の帯の右の字（本編は保存済み。序章は何も保存しないので出さない）
    public virtual string HeaderStatus => L.T("✓ 保存済み");
    // 年度計画の札と、その下の「閲覧資料」の見出しを出すか
    public virtual bool PlanShown => true;
    // 期を進めるとき幕（PeriodTransition）を出すか。出さないときは AdvancePeriod をそのまま呼ぶ
    public virtual bool PeriodCurtain => true;
    // 次の期へ進む前に上場の式典を流すか（流すなら式典を始め、終わりに onDone を呼んで真を返す）。本編の入力だけが流す
    public virtual bool PlayListedCeremony(UnityEngine.UIElements.VisualElement host, System.Action onDone) => false;
    // 職務報告を記録する前の断り（通ったら null）
    public virtual string RecordRefusal() => null;
    // 添付の資料の頁を組んだ（0 から数える）
    public virtual void MaterialPageShown(int page) { }
    // 画面を組み直した後（職務報告を記録したかを渡す）
    public virtual void Refreshed(bool reportRecorded) { }
    // 報告の詳細（件数・現金・加入者・資金・決算の語・次期と第 2 号の行）を出すか。偽のときは記録の行に ReportRecordTexts だけを出す
    public virtual bool ReportDetailShown => true;
    public virtual string[] ReportRecordTexts => null;
    // 取締役の発言（発言の頁と人の紙の発言）を出すか
    public virtual bool RemarksShown => true;
    // 序章の取締役会の報告の紙（見出しと 3 項目）。本編は出さない（null と空の並び）
    public virtual string PracticeReportHeading => null;
    public virtual (string Label, string Text)[] PracticeReportRows => System.Array.Empty<(string Label, string Text)>();
}
