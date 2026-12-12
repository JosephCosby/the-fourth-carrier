using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using Carrier.Core.Commands;
using Carrier.Core.Economy;
using Carrier.Core.Governance;
using Carrier.Core.Model;
using Carrier.Core.TickPipeline;

// 期の進行の正本（世界は 1 か所）。期は NotStarted → Open（決裁中）→ Closed（閉じた・結果は固定）→ Advancing → Open（次の期）。
public static partial class GameRun
{
    // Ended は終わった後（期は進まず、終わりの道へ進む・GS:41）。終わりは解職の可決・短縮モードの最後の期の取締役会を閉じたとき（CloseBoardAtTermEnd）
    public enum PhaseKind { NotStarted, Open, Closed, Advancing, Ended }

    // 期番号 1 は 7年度 第1四半期（画面の今の文字を保つ）。創業から始めた対局（Core の FoundedTick が 0 以上）は 1年度から。1 年は 4 期（EconParams.TicksPerYear）
    private const int EstablishedFirstYear = 7;
    private static int FirstYear => FirstYearOf(CurrentFounding);
    // StartNewStages の間（世界がまだ無いか前の対局が残っている間）の始め方。世界を置いたら空に戻す
    private static bool? _setupFounding;

    // 創業から始めた対局は 1年度から、IPO 直前の始まりは 7年度から（founding-start.md の年度の表示）
    public static int FirstYearOf(bool founding) => founding ? 1 : EstablishedFirstYear;

    // これから始める（または用意の途中の）対局が創業からか。始める前の文（「N年度を始めます」）と名簿は世界でなく始め方から決める
    public static bool StartingFounding => _setupFounding ?? Start.ForTitle(null).Founding;
    public static int StartingYear => FirstYearOf(StartingFounding);

    // 今の対局が創業からか。用意の途中は始め方、世界があれば世界、無ければこれから始める対局
    public static bool CurrentFounding => _setupFounding ?? (World != null ? World.FoundedTick >= 0 : StartingFounding);

    // 設立の画面で「創業から始める」を押したとき真。次の StartNew が FoundingStart で始める（20261208-0bdcbdf0）。始めたら戻す
    public static bool NextStartFounding;
    private const int QuartersPerYear = 4;
    // 始まりの状態から命令なしで回す助走（docs/core/established-start.md「期首」）
    private const int WarmupTicks = 4;
    // 短縮モードの目標期数（タイトルの「4年・16期」）。慣らしの年 1 年＋中期計画 3 年（scratch/dec097/unityroom/design-short-end.md §1）
    public const int ShortTermPeriods = ShortTerm.ShowcaseCheckpointPeriods;
    // unityroom 版の最長枠（期 16 で終えるか続けるかを選び、続けると期 40 まで）。16 は選択の関所（GatePeriod）
    public const int UnityroomMaxPeriods = ShortTerm.ShowcaseLimitPeriods;
    // 出荷物の関所の期。アーリーアクセス版は関所を置かず、期 40 まで通しで遊ぶ（20261202-aac35fd8）。中計への切り替えは期 17 の議長の場面が告げる
#if EARLYACCESS
    public const int ShowcaseGatePeriod = 0;
#else
    public const int ShowcaseGatePeriod = ShortTermPeriods;
#endif

    // 新しい対局の開き方。TermPeriods は終わりの期（0 は通常）。GatePeriod は終えるか続けるかを選ぶ期（0 は無し）。
    // Showcase は Core の ShortTerm.PrepareShowcase を呼ぶ（期 17 以降の中計の最終年度の評価を始め、競りを開かない）。上場が成立した閉期は最長枠の途中でも勝ちで終える
    public readonly struct Start
    {
        public Start(long? seed, int termPeriods, int gatePeriod = 0, bool showcase = false, bool founding = false)
        {
            Seed = seed;
            TermPeriods = termPeriods;
            GatePeriod = gatePeriod;
            Showcase = showcase;
            Founding = founding;
        }

        public long? Seed { get; }
        public int TermPeriods { get; }
        public int GatePeriod { get; }
        public bool Showcase { get; }

        // 今の unityroom 版の開始導線（タイトルの「この会社で始める」と続きから）。通常版の開き方は new Start(seed, 0)
        public static Start Unityroom(long? seed) => new Start(seed, UnityroomMaxPeriods, ShowcaseGatePeriod, true, NextStartFounding);

        // 通常版（docs/showcase/normal-edition.md）: 創業からだけ・短縮モードなし（期の上限なし・上場で終えない・競りと選挙と世代交代が動く）
        public static Start Normal(long? seed) => new Start(seed, 0, 0, false, true);

        // 通常版の出荷物か、エディタの起動の札 edition=normal か（タイトル・設立の画面の遊び方の文を分ける）
#if NORMAL
        public static bool IsNormalEdition => true;
#else
        public static bool IsNormalEdition => LaunchOptions.Value("edition") == "normal";
#endif

        // タイトルから始める対局。通常版の出荷物（NORMAL）と、エディタの起動の札 edition=normal は通常版、ほかは今の出荷物の始め方
        public static Start ForTitle(long? seed)
        {
#if NORMAL
            return Normal(seed);
#else
            return LaunchOptions.Value("edition") == "normal" ? Normal(seed) : Unityroom(seed);
#endif
        }

        // 創業から始める（FoundingStart）。終わり方は同じ（期 40 か上場）
        public bool Founding { get; }
    }

    // 次の期へ進んだあとに、旧い画面（新聞・取締役会・使い回しの部屋）を捨てて本社を開き直す（MeetingController が登録する）
    public static Action ScreensReset;

    // 終わったとき 1 回だけ呼ぶ（解職の可決・取締役会を閉じた短縮の終わり）。MeetingController が登録する。解職は敗北の三択（LeaveView）、短縮の終わりは最終業績録へ（GS §4.2）
    public static Action GameEnded;

    // 閉じた期の次の期へ進めるのは、閉じた状態で次の世界があり、解職の議案が採決済みで、短縮の最後の期でないときだけ（議案の採決は GS:41・§1.3。最後の期は取締役会を閉じると終わる）
    public static bool CanAdvance => Phase == PhaseKind.Closed && PendingWorld != null && !PendingWorld.FiscalPlan.MotionPending && !IsLastTermPeriod;

    // 終わった理由。TermWon・TermUnfinished は短縮モードの期 TermPeriods を閉じて取締役会を閉じたときの判定（Core の ShortTerm.Judge）
    // Listed は閉期で実際に上場が成立した勝ち（最長枠の途中でも・同じ期の解職の議案より先）
    // CampaignWon は通常版の勝ち（Core の FR-113 の達成を閉期で初めて見た期）。最終業績録の「会社を続ける」で同じ閉じた期に戻る（normal-edition.md「勝ち」）
    public enum EndKind { None, Dismissed, TermWon, TermUnfinished, Listed, CampaignWon, Bankrupt }

    // 短縮モードの目標期数（0 は通常・終わりの判定をしない）。StartNew で渡し、ResetAll で 0 に戻る。続きから（AutoSave・GameRun.Save.cs）が保存する
    public static int TermPeriods { get; private set; }

    // 終えるか続けるかを選ぶ期（0 は無し・選び終えたら 0）。選ぶまでは、この期を最後の期として扱う（IsTermEndPeriod）ので、画面は次の期があるとは言わない
    public static int GatePeriod { get; private set; }

    // 閉期で上場が成立したら勝ちで終える（Start.Showcase のとき）
    private static bool _listingEnds;

    // 期 GatePeriod の関所で「業績録へ」を押したとき 1 回呼ぶ（終えるか続けるかの窓を出す・MeetingController が登録する）
    public static Action GateChoice;

    // 終わった理由と、終わった後の最後の世界（採決の後の世界）・解職された期の番号・議案の理由（AnnualReview.Reason*）。終わりの道（LeaveView・EndingView）が読む
    public static EndKind EndedBy { get; private set; } = EndKind.None;
    public static WorldState EndWorld { get; private set; }
    public static int EndPeriodNumber { get; private set; }
    public static int EndReason { get; private set; }

    // 期の始まりの段階（0 平常・1 懸念・2 予告・3 最終通知・4 議案）。閉期後の段階と比べて、知らせを変わったときだけ出す（GS §4.1）
    public static int DismissalStagePrev { get; private set; }

    // 序章（PrologueView）で選んだ本社と最初の支社の都市と、序章を遊んだ印。続きから（AutoSave）が保存する。
    // ResetAll では戻さない（StartNewGame が ResetAll の後に社内の拠点の名前を組むため）。序章の始まり・終わり・飛ばしで書く
    public const string DefaultHqCity = "グラハモ";
    public const string DefaultBranchCity = "クレイガ";
    public static string PrologueHqCity { get; set; } = DefaultHqCity;
    public static string PrologueBranchCity { get; set; } = DefaultBranchCity;
    public static bool ProloguePlayed { get; set; }

    // 期首に決裁待ちとして並んだ稟議。画面の番号と Core の識別子（案件 ID・版）を分けて持つ
    public readonly struct TrayItem
    {
        public TrayItem(string number, int id, int version)
        {
            Number = number;
            Id = id;
            Version = version;
        }

        public string Number { get; }
        public int Id { get; }
        public int Version { get; }
    }

    // 閉じた期の末の値（万人・億ドル）。営業損益は閉じた 1 期分（OperatingIncomeCu の back = 1）。最終業績録の推移の図が読む
    public readonly struct PeriodFigures
    {
        public PeriodFigures(int period, float subscribersMan, float cashOku, float operatingOku)
        {
            Period = period;
            SubscribersMan = subscribersMan;
            CashOku = cashOku;
            OperatingOku = operatingOku;
        }

        public int Period { get; }
        public float SubscribersMan { get; }
        public float CashOku { get; }
        public float OperatingOku { get; }
    }

    // 閉期時に固定する稟議の結果。判断（決裁の記録）・実行（実行された／拒否の理由）・額（予測と実績）を別項目にする
    public sealed class ProposalResult
    {
        public ProposalResult(int periodNumber, string number, int id, int version, string judgment, string execution, float forecastOku, float executedOku, bool isIpo, string title, string proposer)
        {
            Proposer = proposer;
            PeriodNumber = periodNumber;
            Number = number;
            Id = id;
            Version = version;
            Judgment = judgment;
            Execution = execution;
            ForecastOku = forecastOku;
            ExecutedOku = executedOku;
            IsIpo = isIpo;
            Title = title;
        }

        // 題と申請者（稟議の見せ方と同じ・閉期時の値）
        public string Title { get; }

        public string Proposer { get; }

        // 上場（種類 17）の稟議か。新聞の「上場の申請」の行に使う
        public bool IsIpo { get; }

        // 実行された稟議か（RowOf が書く）。人事の発令・上場の申請の場面（RestSceneScript）が読む
        public bool Executed { get; set; }

        // 承認したのに実行されなかった理由の一言（ReasonText・RowOf が書く）。新聞の「残った課題」の行に括弧で付ける。無ければ空
        public string ReasonNote { get; set; } = string.Empty;

        // 実行された人事の稟議（部長の増員・課長の中途採用）の本人。席の鍵・名前・配属先（部長の増員は空）・中途採用か。人事でなければ null
        public string AppointeeKey { get; set; }
        public string AppointeeName { get; set; }
        public string AppointeeDepartment { get; set; }
        public bool AppointeeExternal { get; set; }

        public int PeriodNumber { get; }
        public string Number { get; }
        public int Id { get; }
        public int Version { get; }
        public string Judgment { get; }
        public string Execution { get; }
        public float ForecastOku { get; }
        public float ExecutedOku { get; }
    }

    private static readonly List<TrayItem> TrayRows = new List<TrayItem>();
    private static readonly List<ProposalResult> ResultRows = new List<ProposalResult>();
    private static readonly List<HqProposalView.ProposalOutcome> OutcomeRows = new List<HqProposalView.ProposalOutcome>();
    // 案件 ID → 表示の番号（閉期の結果で付けた番号。ゲーム通しで持つ）
    private static readonly Dictionary<int, string> NumberById = new Dictionary<int, string>();

    public static PhaseKind Phase { get; private set; } = PhaseKind.NotStarted;
    public static long MasterSeed { get; private set; }
    // 今の期の始まりの世界。決裁は、この世界の稟議に書かれる
    public static WorldState World { get; private set; }
    // 閉じた期の次の世界（次の期へ進むまで持つ）。取締役会の議事の解決はここに書く
    public static WorldState PendingWorld { get; private set; }
    // 取締役会・終わりの道が Core に渡す世界。期が開いているときは World、閉じた後と終わった後は PendingWorld（旧い世界を読まない）
    public static WorldState ReadWorld => Phase == PhaseKind.Open ? World : PendingWorld ?? World;

    // 開発用の強制議案（debugdismiss で CloseQuarter が ForceDismissalMotion を通した）。立つと議案と最終業績録は理由の数字を出さない（ResetAll・StartNew で戻る）
    public static bool ForcedMotion { get; private set; }
    // 年度末に閉じた年度の柱（Core の判定と同じ x・b・t から作った達成度）と、その期番号。理由 A の数字に使う。閉じた後の計画は次の年度のものなので読まない（ResetAll・StartNew で戻る）
    public static FiscalPillarView[] ClosedYearPillars { get; private set; }
    public static int ClosedYearPeriod { get; private set; }
    // その期で閉じた年度の柱。その期が年度末でなければ null（画面は理由 A の達成度を「—」にする）
    public static FiscalPillarView[] ClosedYearPillarsOf(int period) => period > 0 && period == ClosedYearPeriod ? ClosedYearPillars : null;
    public static int PeriodNumber { get; private set; }
    // 閉じた期の新聞に出す値（期番号つき）。期中はこの前期の値を前期の結果として読む
    public static CoreLoop.Result LastResult { get; private set; }
    public static int LastResultPeriod { get; private set; }
    // 閉じた期に選挙があればその結果（新聞の一面の記事・判断 f1186c6a の 231）。無い期は null
    public static ElectionNews LastElection { get; private set; }
    // 閉じた期の短信（NewsBriefs・自社に効く順）。無い期は空
    public static IReadOnlyList<NewsBrief> LastBriefs { get; private set; } = Array.Empty<NewsBrief>();
    public static IReadOnlyList<GameEvent> LastEvents { get; private set; } = Array.Empty<GameEvent>();

    public sealed class ElectionNews
    {
        public int Period;
        public Regime Before;
        public Regime After;
        public Difficulty Difficulty;
        // 得票率（%・添字は Regime）。Core が選挙の前に公開する値（PollPublished・elections-and-opinion.md PL-5）
        public decimal[] Shares = new decimal[3];
    }

    private static ElectionNews ElectionOf(TickResult result, WorldState opening, int period)
    {
        Carrier.Core.Politics.PollPublished poll = null;
        foreach (var e in result.Events)
            if (e is Carrier.Core.Politics.PollPublished p) poll = p;
        if (poll == null && DebugElection.Requested && period == 1)
        {
            var shares = new Fx[3];
            var weights = new Fx[3];
            Carrier.Core.Politics.ElectionEngine.VoteShares(opening.Opinion, opening.Regime, new int[3], Carrier.Core.Politics.PoliticsStep.Params, shares, weights);
            poll = new Carrier.Core.Politics.PollPublished(opening.Tick, shares[0], shares[1], shares[2]);
        }
        if (poll == null) return null;
        decimal Pct(Fx v) => Math.Round(v.Raw * 100m / Fx.OneRaw, 1, MidpointRounding.AwayFromZero);
        var news = new ElectionNews { Period = period, Before = opening.Regime, After = result.Next.Regime, Difficulty = result.Next.Difficulty };
        news.Shares[(int)Regime.LIB] = Pct(poll.VoteLib);
        news.Shares[(int)Regime.SOC] = Pct(poll.VoteSoc);
        news.Shares[(int)Regime.IND] = Pct(poll.VoteInd);
        return news;
    }
    // 財務諸表の記録（閉じた期・直近 8 期）と開始時点（助走の後）。作るのは FinancialStatements、ResetAll で捨てる
    private const int StatementKeep = 8;
    private static readonly List<StatementSnapshot> StatementRows = new List<StatementSnapshot>();
    public static IReadOnlyList<StatementSnapshot> StatementHistory => StatementRows;
    public static StatementSnapshot StartStatement { get; private set; }
    // 閉じた期ごとの値（1 期に 1 件）と、承認した稟議（閉じた期の結果の承認の行・期番号と題つき・同じ稟議は 1 件）。最終業績録が読む（ResetAll・StartNew で捨てる）
    private static readonly List<PeriodFigures> FigureRows = new List<PeriodFigures>();
    private static readonly List<ProposalResult> ApprovedRows = new List<ProposalResult>();
    public static IReadOnlyList<PeriodFigures> FigureHistory => FigureRows;
    public static IReadOnlyList<ProposalResult> ApprovedHistory => ApprovedRows;
    // 今の期の始まりの刻み。この刻み以降の決裁が今期の決裁（差し戻しの判定に使う）
    private static long PeriodStartTick;
    public static IReadOnlyList<TrayItem> Tray => TrayRows;
    public static IReadOnlyList<ProposalResult> ProposalResults => ResultRows;
    public static IReadOnlyList<HqProposalView.ProposalOutcome> Outcomes => OutcomeRows;
    public static string PeriodKey => PeriodNumber.ToString(CultureInfo.InvariantCulture);
    public static string PeriodLabel => LabelOf(Math.Max(PeriodNumber, 1));
    // 今の期の一番上の札の番号（期ごとに 001 から振る・BeginPeriod）。案内の間はこの札だけ開ける
    public static string FirstTrayNumber => Tray.Count > 0 ? Tray[0].Number : null;

    public static int YearOf(int period) => FirstYear + (Math.Max(period, 1) - 1) / QuartersPerYear;

    // 年度の位置（Core の PlanYearIndex・0 起点）から年度の番号。FirstYear と同じ起点
    public static int YearOfIndex(int yearIndex) => FirstYear + yearIndex;

    // Core のティック（1 ティック＝1 四半期・Primitives.cs）を期の番号に。期 1 より前（立ち上げ）は 0 以下
    public static int PeriodOfTick(long tick) => PeriodNumber + (int)(tick - PeriodStartTick);
    // PeriodOfTick の逆（その期を閉じるときに Core が回す tick）
    public static long PeriodStartTickOf(int period) => PeriodStartTick + (period - PeriodNumber);

    public static int QuarterOf(int period) => (Math.Max(period, 1) - 1) % QuartersPerYear + 1;

    // 「N年度」だけ。LabelOf を空白で切ると、訳した字（語順・空白が言語ごと）で年の数が落ちる
    public static string YearLabelOf(int period) => L.F("{0}年度", YearOf(period).ToString(CultureInfo.InvariantCulture));

    public static string LabelOf(int period) => L.F("{0}年度 第{1}四半期", YearOf(period).ToString(CultureInfo.InvariantCulture), QuarterOf(period).ToString(CultureInfo.InvariantCulture));

    // 新しいゲームの入口。World が無ければ、ResetAll → 種（URL の seed を一度だけ解く）→ StartNew の順で始める
    public static void EnsureStarted()
    {
        if (World != null) return;
        ResetAll();
        StartNew(Start.ForTitle(SeedFromLaunch()));
    }

    // URL の seed（WebGL）か -opts の seed（Editor）を整数として読む。不正・負・桁あふれは無視する。無ければ「同じ条件でもう一度」の種（RetrySeed）、それも無ければ null（乱数）
    public static long? SeedFromLaunch()
    {
        var text = LaunchOptions.Value("seed");
        return long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var seed) ? seed : RetrySeed.Peek();
    }

    // ゲーム通しの状態を戻す。「最初から遊ぶ」と Editor の LoadScene(0) の経路も通る
    // 終わらない遊び（通常版）で、この閉期に上場が成立した。取締役会から次の期へ進む前に式典を 1 回流す（BoardView.StartNextPeriod）
    public static bool ListedCeremonyPending { get; private set; }
    public static bool TakeListedCeremony()
    {
        var pending = ListedCeremonyPending;
        ListedCeremonyPending = false;
        return pending;
    }

    // 閉じる前に採決した取締役会の議事（この期の取締役会で記録として見せる）
    public static List<ProposalBridge.BoardWaitingItem> BoardRecords = new List<ProposalBridge.BoardWaitingItem>();

    public static void ResetAll()
    {
        _setupFounding = null;
        BoardRecords = new List<ProposalBridge.BoardWaitingItem>();
        ForcedMotion = false;
        ListedCeremonyPending = false;
        ClosedYearPillars = null;
        ClosedYearPeriod = 0;
        World = null;
        PendingWorld = null;
        PeriodNumber = 0;
        MasterSeed = 0;
        LastResult = null;
        LastResultPeriod = 0;
        LastElection = null;
        LastBriefs = Array.Empty<NewsBrief>();
        LastEvents = Array.Empty<GameEvent>();
        TrayRows.Clear();
        ResultRows.Clear();
        OutcomeRows.Clear();
        PeriodStartTick = 0;
        NumberById.Clear();
        StatementRows.Clear();
        FigureRows.Clear();
        ApprovedRows.Clear();
        StartStatement = null;
        EndedBy = EndKind.None;
        EndWorld = null;
        EndPeriodNumber = 0;
        EndReason = 0;
        DismissalStagePrev = 0;
        ChairSceneScript.ResetPlayed();
        RestSceneScript.ResetPlayed();
        TermPeriods = 0;
        GatePeriod = 0;
        _listingEnds = false;
        Phase = PhaseKind.NotStarted;
        HqProposalView.Script = null;
        HqProposalView.ResetMarks();
        RulesSession.ResetForNewGame();
        CirculationBridge.Reset();
        ChairWarning.ClearFirstPeriodSeen();
    }

    // シード → 始まりの状態 → 助走 → 期首の稟議。種を省けば PlannedSeed（対局の前の画面が名前を引いた種）。termPeriods は短縮モードの目標期数（0 は通常）
    public static void StartNew(long? seed, int termPeriods = 0) => StartNew(new Start(seed, termPeriods));

    public static void StartNew(Start options)
    {
        foreach (var _ in StartNewStages(options)) { }
    }

    // StartNew を段に分けたもの。各段の前にその段の文を返す（待ち画面が文を出して 1 度描いてから次へ進める）。段の数は StartStageCount
    public const int StartStageCount = WarmupTicks + 2;
    public const string StageCreate = "会社と市場、他社を用意しています";
    public const string StageWarmup = "これまでの市場の動きを計算しています";
    public const string StageOpen = "最初の四半期の稟議を集めています";

    public static IEnumerable<string> StartNewStages(long? seed, int termPeriods = 0) => StartNewStages(new Start(seed, termPeriods));

    public static IEnumerable<string> StartNewStages(Start options)
    {
        var seed = options.Seed;
        var termPeriods = options.TermPeriods;
        yield return StageCreate;
        ForcedMotion = false;
        ClosedYearPillars = null;
        ClosedYearPeriod = 0;
        ChairSceneScript.ResetPlayed();
        // 撮影の口（debugterm）は短縮の長さを 1 期にする。判定済みの年度の履歴は World に入れる（下）
        var debugTerm = termPeriods > 0 && DebugTerm.Requested;
        TermPeriods = debugTerm ? 1 : termPeriods;
        // debugterm は 1 期の短縮の撮影なので、関所も上場の勝ちも中計の評価も付けない
        GatePeriod = debugTerm ? 0 : options.GatePeriod;
        _listingEnds = options.Showcase && !debugTerm;
        var watch = Stopwatch.StartNew();
        MasterSeed = seed ?? PlannedSeed;
        _plannedSeed = 0;
        _setupFounding = options.Founding;
        PersonRoster.Rebuild(MasterSeed, options.Founding);
        WorldState s = options.Founding ? FoundingStart.Create(MasterSeed) : EstablishedStart.CreateFromSeed(MasterSeed);
        NextStartFounding = false;
        // 世代交代と選挙と競りを止め、期 17 以降の中計の最終年度の評価を始める（親の Core の契約。始まりの直後・助走の前）
        if (_listingEnds) ShortTerm.PrepareShowcase(s);
        WorldState beforeLastWarmup = s;
        for (var i = 0; i < WarmupTicks; i++)
        {
            yield return StageWarmup;
            beforeLastWarmup = s;
            s = Tick.Run(s, Array.Empty<ICommand>()).Next;
        }
        yield return StageOpen;
        World = s;
        _setupFounding = null;
        if (debugTerm) InjectDebugTermHistory(World);
        if (DebugDelegation.Requested)
        {
            World.Governance.DelegationChiefPct = 100;
            World.Governance.DelegationDirectorPct = 100;
            World.Governance.DelegationExecutivePct = 100;
        }
        if (DebugQualityKeep.Requested)
        {
            Carrier.Core.Governance.AnnualReview.EnsureInitialized(World);
            World.FiscalPlan.PlanB[1] = Carrier.Core.Model.Fx.OneRaw * 83 / 100;
            World.FiscalPlan.PlanT[1] = Carrier.Core.Model.Fx.OneRaw * 80 / 100;
        }
        StatementRows.Clear();
        FigureRows.Clear();
        ApprovedRows.Clear();
        StartStatement = FinancialStatements.Capture(StatementSnapshot.StartPeriod, FinancialStatements.CaptureOpening(beforeLastWarmup), s);
        PendingWorld = null;
        _pendingJob = null;
        AppliedByPeriod.Clear();
        LastResult = null;
        LastResultPeriod = 0;
        LastElection = null;
        LastBriefs = Array.Empty<NewsBrief>();
        LastEvents = Array.Empty<GameEvent>();
        ResultRows.Clear();
        OutcomeRows.Clear();
        PeriodNumber = 1;
        if (DebugPromotion.Requested) DebugPromotion.Prepare(World);
        if (DebugPressure.Requested) DebugPressure.Prepare(World);
        GovernanceFlow.OpenPeriod(World);
        Phase = PhaseKind.Open;
        BeginPeriod();
        SceneEntry.Prepare(World);
        if (DebugCashShort.Requested && !DebugCashShort.Prepare(World, out var cashNote)) UnityEngine.Debug.LogWarning("debugcashshort: " + cashNote);
        AutoSave.Write();
        Log("open", watch);
    }

    // 期を閉じる（会議を開く）。Open のときだけ 1 回走らせ、結果と次の期の世界を固定する。命令は稟議の決裁から Core が作る
    public static void CloseQuarter()
    {
        if (Phase != PhaseKind.Open || World == null || GovernanceFlow.IsQuarterBlocked(World)) return;
        var watch = Stopwatch.StartNew();
        WorldState opening = World;
        // 期首の現金と利益剰余金は、期を回す前の世界から取る（財務諸表の期首の値）
        OpeningCut openingCut = FinancialStatements.CaptureOpening(opening);
        // 閉じる前の柱。年度末に閉じると Core が次の年度の計画に替えるので、閉じた年度の達成度は替わる前の基準・目標で作る
        FiscalPlanView planBefore = CoreLoop.PlanOf(opening);
        // 次の期の起案はここでしない。経営会議が方針の札を書いた後（OpenPendingPeriod）に起案し、札がその次の期の起案に効くようにする（policy.md §5）
        // 取締役会の議事は社長が承認した期に実行する（期の後の取締役会で解くと実行が 1 期遅れた・判断 20261205-9e72ba8d の 1）。
        // 採決は閉じる前に Core の BoardVote で取り、取締役会では可決の記録として見せる（ProposalBridge.BoardWaitingItems）
        BoardRecords = ProposalBridge.ResolveBoardBeforeClose(opening);
        TickResult result = GovernanceFlow.RunQuarter(opening, Array.Empty<ICommand>(), openPeriod: false);
        WorldState next = result.Next;
        PendingOpened = false;
        // 前の会議の札は、この期の起案（前の OpenPendingPeriod）で使い終えている
        next.Governance.Meeting.ConfirmedPolicies.Clear();
        next.Governance.Meeting.IsConfirmed = false;
        WorldState baseline = Tick.Run(opening, Array.Empty<ICommand>()).Next;
        LastResult = CoreLoop.Summarize(opening, next, baseline, result.Rejected.Count, "period" + PeriodNumber);
        LastResultPeriod = PeriodNumber;
        LastElection = ElectionOf(result, opening, PeriodNumber);
        LastBriefs = NewsBriefs.Of(result, next, opening);
        LastEvents = SceneEntry.AfterClose(result.Events, PeriodNumber, opening.Tick.Value);
        ResultRows.Clear();
        OutcomeRows.Clear();
        foreach (TrayItem item in TrayRows) AddResult(ResultOf(opening, next, item));
        // 机に無い承認（取締役会の可決・執行役員の専決）。専決は机で番号が付かないので回覧と同じ番号を引く（d7fb2358 で専決が 20% になり新聞の行の番号が空だった）
        foreach (ProposalState p in BoardApprovedOf(opening))
        {
            var number = NumberOf(p);
            AddResult(RowOf(opening, next, p, number.Length > 0 ? number : ProposalBridge.LabelOf(opening.Governance, p), ProposalDecisionKind.Approved));
        }
        IpoRejectReason = IpoReasonOf(result.Rejected);
        PendingWorld = next;
        _pendingJob = null;
        CaptureClosedYear(planBefore, next, PeriodNumber);
        // 年度の第 4 四半期を閉じたら、途中でやめた人も載るようシェアを送る（判断 20261205-dfae4021 の 3）
        if (planBefore != null && planBefore.NextQuarter == 3) UnityroomRanking.ReportYearEnd(next);
        AddStatement(FinancialStatements.Capture(PeriodNumber, openingCut, next));
        FigureRows.Add(FiguresOf(PeriodNumber, next));
        // 承認した稟議（判断の記録が「承認」または「条件付き承認」の行）。同じ稟議（ID・版）は 1 件だけ
        foreach (ProposalResult row in ResultRows)
            if ((row.Judgment == JudgmentText(ProposalDecisionKind.Approved) || row.Judgment == JudgmentText(ProposalDecisionKind.ConditionallyApproved)) && !ApprovedRows.Exists(a => a.Id == row.Id && a.Version == row.Version)) ApprovedRows.Add(row);
        // 保留した稟議を次の期の机へ戻す。Core の OpenPeriod は呼ばない（core #5）ので、次の世界ができたここで呼ぶ。起案（RunQuarter の OpenPeriod）は保留の系列を生きているとみて重ねて起案しない。新聞・取締役会の次期の件数（NextPeriodDecidableCount）も戻した後の世界を読む（fix2-desk #1）
        // 期限の過ぎた保留は Core が閉じる。同じ閉期の保留の行に知らせる（黙って消えていた・design-gap P2-2）
        var expired = new List<int>();
        ProposalDecisionService.ResumeHeldProposals(next, expired);
        for (var i = 0; i < ResultRows.Count; i++)
        {
            var row = ResultRows[i];
            if (!expired.Contains(row.Id)) continue;
            var note = ReasonText(GovernanceFlow.ReasonExpired);
            ResultRows[i] = new ProposalResult(row.PeriodNumber, row.Number, row.Id, row.Version, row.Judgment, note, row.ForecastOku, row.ExecutedOku, row.IsIpo, row.Title, row.Proposer)
            {
                Executed = row.Executed, AppointeeKey = row.AppointeeKey, AppointeeName = row.AppointeeName, AppointeeDepartment = row.AppointeeDepartment, AppointeeExternal = row.AppointeeExternal,
            };
            // 新聞の「残った課題」は OutcomeRows を読む（AddResult の時点の写しなので、ここで一言を足した写しに替える）
            var version = L.F("第{0}版", row.Version);
            var at = OutcomeRows.FindIndex(o => o.Number == row.Number && o.Version == version);
            if (at >= 0) { var o = OutcomeRows[at]; OutcomeRows[at] = new HqProposalView.ProposalOutcome(o.Number, o.Judgment, o.Version, o.RequestedAmount, o.ExecutedAmount, o.NotExecuted, note); }
        }
        Phase = PhaseKind.Closed;
        // 撮影と検査の口: 最初の閉期の取締役会に議案を出す（UNITYROOM では無効・LaunchOptions.cs の DebugDismissal）
        if (PeriodNumber == 1 && DebugDismissal.Requested && CoreLoop.ForceDismissalMotion(PendingWorld)) ForcedMotion = true;
        Log("close", watch);
        // 実際に上場が成立したら、同じ期の解職の議案より先に勝ちで終える（閉期の結果の世界で見る）
        var listedNow = !opening.CompaniesArr[MapRegions.Player].Listed && PendingWorld.CompaniesArr[MapRegions.Player].Listed;
        if (listedNow && !_listingEnds) ListedCeremonyPending = true;
        if (_listingEnds && listedNow) EndNow(EndKind.Listed);
        // 倒産は解職の議案より先に見る（economy.md §6.1「自社の倒産」・fullgame-flow.md の倒産）
        // 通常版だけ（短縮モードは判定しない）。上場が成立した期は上場の現金（T13）が数えの後に入るので倒産で終えない
        if (Phase != PhaseKind.Ended && !PendingWorld.ShowcaseTermEnabled && !listedNow && Carrier.Core.Economy.BusinessEconomy.PlayerBankrupt(PendingWorld)) EndNow(EndKind.Bankrupt);
        // 撮影と検査の口（debugwin・UNITYROOM では無効）: 最初の閉期を FR-113 の達成として扱う
        if (DebugWin.Requested && PeriodNumber == 1 && !PendingWorld.CampaignAchievedTick.HasValue) PendingWorld.CampaignAchievedTick = PendingWorld.Tick;
        // 通常版の勝ち: 達成の印は世界に一度だけ立つので、閉期の前後で比べれば続けた後に二度は終わらない
        if (Phase != PhaseKind.Ended && !PendingWorld.ShowcaseTermEnabled && !opening.CampaignAchievedTick.HasValue && PendingWorld.CampaignAchievedTick.HasValue) EndNow(EndKind.CampaignWon);
    }

    // 勝ち（CampaignWon）の最終業績録の「会社を続ける」。終わりを取り消し、勝った期を閉じた状態（取締役会の前）に戻す。勝ち以外では何もせず false
    public static bool ContinueAfterWin()
    {
        if (Phase != PhaseKind.Ended || EndedBy != EndKind.CampaignWon) return false;
        EndedBy = EndKind.None;
        EndWorld = null;
        EndPeriodNumber = 0;
        Phase = PhaseKind.Closed;
        return true;
    }

    // 終わりを 1 回だけ立てる（EndedBy・最後の世界と期・Ended）。通知は MeetingController の終わりの道
    private static void EndNow(EndKind kind)
    {
        EndedBy = kind;
        EndWorld = PendingWorld;
        EndPeriodNumber = PeriodNumber;
        Phase = PhaseKind.Ended;
        // 勝ちの後も会社は続けられるので、続きからは消さない
        if (kind != EndKind.CampaignWon) AutoSave.Clear();
        UnityroomRanking.Report(kind, EndPeriodNumber, EndWorld);
        GameEnded?.Invoke();
    }

    // 閉じた期の末の値。見るのは閉じた後の世界の既存の読み口だけ（新聞と最終業績録と同じ）
    private static PeriodFigures FiguresOf(int period, WorldState closed) =>
        new PeriodFigures(period, CoreLoop.SubscribersManOf(closed), CoreLoop.CashOkuOf(closed), CoreLoop.OkuOf(CoreLoop.ReportedOperatingIncomeCu(closed, 1)));

    // 年度末の四半期を閉じたときの、閉じた年度の柱。Core の AnnualReview.Step と同じ指標（閉じた後の世界の 4 期の実績・閉じる前の基準 b と目標 t）で作る。判定が走らなかった期（解職の議案が残っている）は控えない
    private static void CaptureClosedYear(FiscalPlanView before, WorldState next, int period)
    {
        // 判定が走った年度末だけ柱を替え、ほかの期（年度末でない期・判定が走らなかった年度末）は前に判定した年度の柱を残す。
        // 経営会議の結果の塊は最後に判定した年度（plan.LastVerdict）を見出しに出すので、柱も同じ年度にそろえる（消すと期 9〜11 の会議が「—」になった）
        if (before == null || before.NextQuarter != 3) return;
        FiscalPlanView after = CoreLoop.PlanOf(next);
        if (!after.LastClosedValid || after.LastClosedYearIndex != before.NextYearIndex || after.LastClosedQuarter != 3) return;
        if (after.LastVerdict < 0) return;
        if (before.IsMidterm)
        {
            ClosedYearPillars = after.LastMidtermPillars;
            ClosedYearPeriod = period;
            return;
        }
        var x = new long[FiscalPlanState.PillarSlots];
        var valid = new bool[FiscalPlanState.PillarSlots];
        AnnualReview.Measure(next, 4, x, valid);
        var pillars = new FiscalPillarView[before.PillarCount];
        for (var i = 0; i < pillars.Length; i++)
        {
            FiscalPillarView pillar = before.Pillars[i];
            pillars[i] = new FiscalPillarView
            {
                Id = pillar.Id,
                B = pillar.B,
                T = pillar.T,
                X = valid[i] ? x[i] : pillar.B,
                Achievement = valid[i] ? AnnualReview.Achievement(pillar.Id, x[i], pillar.B, pillar.T) : Fx.Zero,
                ForecastValid = valid[i],
            };
        }

        ClosedYearPillars = pillars;
        ClosedYearPeriod = period;
    }

    // 閉じた期の記録を積む。直近 StatementKeep 期だけ持つ（古い方から捨てる）
    private static void AddStatement(StatementSnapshot snapshot)
    {
        StatementRows.Add(snapshot);
        if (StatementRows.Count > StatementKeep) StatementRows.RemoveAt(0);
    }

    // 閉じた期の上場の拒否の理由（Ipo* の理由コード）。無ければ空。ExecuteIpo は期に 1 本なので 1 件を読む
    public static string IpoRejectReason { get; private set; } = string.Empty;

    private static string IpoReasonOf(IReadOnlyList<Rejection> rejected)
    {
        foreach (Rejection r in rejected)
        {
            var name = r.Reason.ToString();
            if (name.StartsWith("Ipo", StringComparison.Ordinal)) return IpoReasonText(name);
        }

        return string.Empty;
    }

    // 上場の理由の文（ReasonCode の Ipo* 名から）。根拠は rationale.md「稟議が通らなかった理由の文」
    private static string IpoReasonText(string name)
    {
        switch (name)
        {
            case "IpoNotPlayerCompany": return L.T("自社の申請ではない");
            case "IpoAlreadyListed": return L.T("すでに上場している");
            case "IpoAlreadyPending": return L.T("申請が残っている");
            case "IpoNonPositiveShares": return L.T("公開する株が足りない");
            case "IpoBlackout": return L.T("決算の前後で申請できない");
            case "IpoPoolTooThin": return L.T("公開できる株が少ない");
            default: return L.T("上場を申請できない");
        }
    }

    // 閉じた期の次の世界（PendingWorld）で次の期の稟議を起案する（1 回だけ）。札（会議の方針）を読んでから起案し、使った札は失効させる（core-state.md の PolicyCard「次回生成後は失効」）。
    // 使った札の名前は、その期の新聞の「今期の適用方針」に出す（AppliedPolicyNamesOf）
    public static bool PendingOpened { get; private set; }
    // 期の番号 → その期の起案に使った札の名前。会議（期 N の閉じた後）が期 N+1 の分を書き、期 N+1 の新聞は閉じた後の会議より後に読むので、期ごとに残す
    private static readonly Dictionary<int, List<string>> AppliedByPeriod = new Dictionary<int, List<string>>();
    private static List<string> ConfirmedNames = new List<string>();

    public static void OpenPendingPeriod()
    {
        BeginPendingOpen();
        if (_pendingJob == null) return;
        _pendingJob.RunToEnd();
        FinishPendingOpen();
    }

    // 次の期の起案を始め、残りは毎フレーム少しずつ進める（GameRunJobRunner・1 フレーム約 4ms・PL 裁定 answer-v2 の D）。会議の確定から新聞を開くまでの間に進み、
    // 起案の結果を読む所（OpenPendingPeriod）で残りを一度に済ませる。始めた後は札・議題を書き換えない（PendingOpened）
    private static GovernanceFlow.OpenPeriodJob _pendingJob;

    public static void BeginPendingOpen()
    {
        if (Phase != PhaseKind.Closed || PendingWorld == null || PendingOpened) return;
        PendingOpened = true;
        var applied = new List<string>();
        if (PendingWorld.Governance.Meeting.ConfirmedPolicies.Count > 0) applied.AddRange(ConfirmedNames);
        AppliedByPeriod[PeriodNumber + 1] = applied;
        _pendingJob = GovernanceFlow.BeginOpenPeriod(PendingWorld);
        GameRunJobRunner.Ensure();
    }

    // 起案の残りをこのフレームの持ち時間（ミリ秒）だけ進める。終われば札を失効させる
    public static void StepPendingOpen(double budgetMs)
    {
        if (_pendingJob == null) return;
        var watch = Stopwatch.StartNew();
        do
        {
            if (_pendingJob.Step()) { FinishPendingOpen(); return; }
        } while (watch.Elapsed.TotalMilliseconds < budgetMs);
    }

    public static bool PendingOpenRunning => _pendingJob != null;

    // 札は起案が読み終えてから失効させる（起案の得点と方針圧が札を読む）
    private static void FinishPendingOpen()
    {
        var withdrawn = _pendingJob?.Withdrawn;
        _pendingJob = null;
        // 期の初めに部署が取り下げた稟議（承認しても実行できなくなった物・ringi-spec §4.4）を短信で知らせる（黙って机から消えないように）
        if (withdrawn != null && withdrawn.Count > 0) LastBriefs = new List<NewsBrief>(LastBriefs) { WithdrawnBrief(withdrawn.Count) };
        PendingWorld.Governance.Meeting.ConfirmedPolicies.Clear();
        PendingWorld.Governance.Meeting.IsConfirmed = false;
        ConfirmedNames = new List<string>();
    }

    private static NewsBrief WithdrawnBrief(int count) => new NewsBrief
    {
        Rank = 2,
        Title = L.T("部署が稟議を取り下げ"),
        Line = L.F("実行できなくなった{0}件・書き直して出す", count.ToString(CultureInfo.InvariantCulture)),
        Paragraphs = new[]
        {
            L.F("承認しても実行できなくなった稟議{0}件を、起案した部署が取り下げた。", count.ToString(CultureInfo.InvariantCulture)),
            L.T("同じ場所の案は、条件が整えば部署が書き直して出す。"),
        },
    };

    // その期の起案に使った方針（会議の札の名前と強さ）。無ければ空
    public static IReadOnlyList<string> AppliedPolicyNamesOf(int period) => AppliedByPeriod.TryGetValue(period, out var names) ? names : (IReadOnlyList<string>)Array.Empty<string>();

    // 経営会議の確定が書く方針の札。閉じた期の世界（PendingWorld）に書き、Advance の後の閉期（RunQuarter の OpenPeriod）の起案が読む。
    // 起案に使った後は CloseQuarter が消す（docs/governance/core-state.md の PolicyCard「次回生成後は失効」）。閉じていないときは書かない
    public static bool SetConfirmedPolicies(List<PolicyCard> cards, List<string> names = null)
    {
        if (Phase != PhaseKind.Closed || PendingWorld == null || PendingOpened) return false;
        ConfirmedNames = names ?? new List<string>();
        MeetingState meeting = PendingWorld.Governance.Meeting;
        meeting.ConfirmedPolicies.Clear();
        meeting.ConfirmedPolicies.AddRange(cards);
        meeting.IsConfirmed = cards.Count > 0;
        return true;
    }

    // 会議で重みを回した声を議題の声にする（次の期の起案で人事総務部が拾う確率 +25・ringi-spec §11.1）。札と同じく閉じた期の世界に書き、OpenPendingPeriod の起案に効く
    public static bool PutVoiceOnAgenda(int voiceId)
    {
        if (Phase != PhaseKind.Closed || PendingWorld == null || PendingOpened) return false;
        var agenda = PendingWorld.Governance.Meeting.AgendaVoiceIds;
        if (!agenda.Contains(voiceId)) agenda.Add(voiceId);
        return true;
    }

    // 閉じた期の次の期へ進む（取締役会の後）。閉じた状態で PendingWorld があるときだけ・1 回だけ進む
    public static void Advance()
    {
        if (!CanAdvance) return;
        // 会議を経ずに進む経路（検査の短縮の通し・最後の期）でも、次の期の稟議を起案してから進む
        OpenPendingPeriod();
        var watch = Stopwatch.StartNew();
        Phase = PhaseKind.Advancing;
        World = PendingWorld;
        PendingWorld = null;
        PeriodNumber++;
        // 取締役会で可決した規程を期の初めに効かせ、この期の起案で社長の机に残る稟議を新しい割合で専決にかけ直す（fullgame-flow ①・起案は前の期の会議で済んでいる）。期の一方向の印を戻す前に切り替える
        ProposalDelegation.StartPeriod(World);
        RulesSession.StartNextQuarter();
        BeginPeriod();
        Phase = PhaseKind.Open;
        AutoSave.Write();
        Log("advance", watch);
    }

    // 閉じた期の取締役会で、解職の議案を採決する（閉じた期の世界に 1 回だけ）。否決なら議案は閉じ、可決なら終わり（Ended）へ移して終了の通知を出す（GS:41）。
    public static DismissalResult ResolveDismissal()
    {
        if (Phase != PhaseKind.Closed || PendingWorld == null) return new DismissalResult { Outcome = DecisionOutcome.InvalidStatus };
        DismissalResult result = CoreLoop.ResolveDismissal(PendingWorld);
        if (result.Outcome != DecisionOutcome.Ok || !result.Passed) return result;
        EndedBy = EndKind.Dismissed;
        EndWorld = result.World;
        EndPeriodNumber = PeriodNumber;
        EndReason = result.Reason;
        Phase = PhaseKind.Ended;
        AutoSave.Clear();
        UnityroomRanking.Report(EndedBy, EndPeriodNumber, EndWorld);
        GameEnded?.Invoke();
        return result;
    }

    // 短縮モードの最後の期を閉じていて、取締役会を閉じるとき（「業績録へ」）。議案が無いか採決の後に、関所の期（GatePeriod）は終えるか続けるかの窓（GateChoice）を出し、
    // それ以外の最後の期は判定（FinishTerm）で終わる（GameEnded は 1 回）。ほかのときは何もせず false（窓を出した・終えたときは true）
    public static bool CloseBoardAtTermEnd()
    {
        if (!IsLastTermPeriod || PendingWorld == null || PendingWorld.FiscalPlan.MotionPending) return false;
        if (GatePeriod > 0 && PeriodNumber == GatePeriod)
        {
            if (GateChoice == null) return false;
            GateChoice();
            return true;
        }
        return FinishTerm();
    }

    // 関所の期を閉じ、採決まで済んでいて、終えるか続けるかを選べるとき（上場が成立していれば閉期で終わっているので、ここは未上場）
    public static bool AtGate => Phase == PhaseKind.Closed && GatePeriod > 0 && PeriodNumber == GatePeriod && PendingWorld != null && !PendingWorld.FiscalPlan.MotionPending;

    // 続けられる（関所にいる）。エディタの検査はこれを見て Continue を呼ぶ
    public static bool CanContinue => AtGate;

    // 関所で終える側も選べるか。年度判定が勝ちか準備未了と決まっているとき（決まらない想定外は続ける側だけ）
    public static TermOutcome GateOutcome => AtGate ? ShortTerm.Judge(PendingWorld, GatePeriod) : TermOutcome.InProgress;
    public static bool GateCanEnd => IsDecisive(GateOutcome);

    // 関所で終えたときの結果の語（終えられないときは null）。窓（MeetingController.OpenGateChoice）と議長の場面（ChairSceneScript.Gate）が同じ語を使う
    public static string GateOutcomeWord => !GateCanEnd ? null : GateOutcome == TermOutcome.Won ? L.T("申請準備完了") : L.T("準備の途中");

    // 関所で続ける。関所を外して次の期（GatePeriod + 1）へ進む（在任の記録・解職の予告・世界の状態は PendingWorld のまま引き継ぐ）。画面の切り替えは呼ぶ側（ScreensReset）
    public static bool Continue()
    {
        if (!CanContinue) return false;
        GatePeriod = 0;
        Advance();
        return Phase == PhaseKind.Open;
    }

    // 関所で終える。既存の判定（ShortTerm.Judge）の勝ちは「申請準備完了」、準備未了は「準備の途中」の終わり
    public static bool EndAtGate() => AtGate && FinishTerm();

    private static bool IsDecisive(TermOutcome outcome) => outcome == TermOutcome.Won || outcome == TermOutcome.Unfinished;

    private static bool FinishTerm()
    {
        TermOutcome outcome;
        if (_listingEnds && GatePeriod == 0 && PeriodNumber == TermPeriods)
        {
            // 最長枠の最後の期。上場が成立していれば閉期で終わっているので、ここへ来るのは未上場。有効な申請があっても準備未了
            outcome = TermOutcome.Unfinished;
        }
        else
        {
            outcome = ShortTerm.Judge(PendingWorld, GatePeriod > 0 ? GatePeriod : TermPeriods);
            if (!IsDecisive(outcome))
            {
                // 期 TermPeriods を閉じた後の判定が決まらないのは想定外（年度判定は 4 期目までに揃う）。終わらせず、警告を残す
                UnityEngine.Debug.LogWarning("[term] 期 " + PeriodNumber + " の判定が " + outcome + "（終わりを決められない）");
                return false;
            }
        }
        EndNow(outcome == TermOutcome.Won ? EndKind.TermWon : EndKind.TermUnfinished);
        return true;
    }

    // 期番号 period が最後の期か（Phase は見ない。新聞は前期の結果の期で読む）。関所の期は、続けると選ぶまで最後の期として扱う（次の期があるとは言わない）。通常（TermPeriods 0・関所なし）は false
    public static bool IsTermEndPeriod(int period) => (TermPeriods > 0 && period == TermPeriods) || (GatePeriod > 0 && period == GatePeriod);

    // 本当の最後の期か（関所は含まない）。取締役会待ち・方針の議題・声の議題・段階の印のように次の期で効く仕組みは、この期だけで塞ぐ。
    // 関所の期で塞ぐと、続けると選んだ後に期 16 で止めた物が期 17 に戻らない（Opus のレビュー P2-A・20261123-3950a636）。語（次の期・次期）は IsTermEndPeriod のまま
    public static bool IsFinalPeriod(int period) => TermPeriods > 0 && period == TermPeriods;

    public static bool IsFinalPeriodClosed => Phase == PhaseKind.Closed && IsFinalPeriod(PeriodNumber);

    // 出荷物の始め方（Start.Showcase）の対局か。期 1 から真で、上場の勝ちが効き、世代交代と選挙は止まる
    public static bool Extended => _listingEnds;

    // 短縮モードの最後の期を閉じた後（取締役会を閉じると終わる期）。通常・期の途中・次の期は false
    public static bool IsLastTermPeriod => Phase == PhaseKind.Closed && IsTermEndPeriod(PeriodNumber);

    // 撮影の口（debugterm）: 判定済みの年度 4（慣らしの年を含む・勝ち負けに数える年度は 3）と、未達の年度（won は 0・unfinished は 1）を入れる（GameRunCheck (x) と同じ手段）
    private static void InjectDebugTermHistory(WorldState world)
    {
        world.FiscalPlan.JudgedYears = 4;
        world.FiscalPlan.MissedYears = DebugTerm.Outcome == "unfinished" ? 1 : 0;
    }

    // 期ごとの状態を戻し、今の期の決裁待ちの稟議を並べ直す。期首の作り直しはこの 1 か所から行う
    public static void BeginPeriod()
    {
        PeriodStartTick = World.Tick.Value;
        DismissalStagePrev = CoreLoop.PlanOf(World)?.Stage ?? 0;
        TrayRows.Clear();
        var number = 0;
        var decidable = World.Governance.Proposals.FindAll(p => IsDecidable(p.Status));
        // 創業から始めた最初の期は、網を建てる案（圏外の解消）を先頭に置いて開く。網の無い会社が顧客の獲得から決めると結果が 0 のまま返った（桜井さんレビュー #104・#233・20261208-e75ac1d7 の s5）
        if (World.FoundedTick >= 0 && PeriodNumber <= 1)
        {
            var first = decidable.FindAll(p => p.Kind == ProposalKind.OutOfCoverageExpansion);
            first.AddRange(decidable.FindAll(p => p.Kind != ProposalKind.OutOfCoverageExpansion));
            decidable = first;
        }
        foreach (ProposalState p in decidable)
        {
            number++;
            TrayRows.Add(new TrayItem(number.ToString("000", CultureInfo.InvariantCulture), p.Id, p.Version));
        }
        HqProposalView.ResetForPeriod();
        MeetingController.ResetForPeriod();
    }

    // 期中に起案した稟議（秘書に頼んだ社長指示）を未決箱の末尾に足す。番号は今の期の続き。決裁できない状態・もう並んでいる稟議は足さない
    public static bool AppendTray(int proposalId, out TrayItem item)
    {
        item = default;
        ProposalState p = World?.Governance?.Proposals.Find(x => x.Id == proposalId);
        if (p == null || !IsDecidable(p.Status) || TrayRows.Exists(x => x.Id == proposalId)) return false;
        item = new TrayItem((TrayRows.Count + 1).ToString("000", CultureInfo.InvariantCulture), p.Id, p.Version);
        TrayRows.Add(item);
        return true;
    }

    // 社長が決裁できる状態（Core の DecideByPresident が受ける状態と同じ）
    public static bool IsDecidable(ProposalStatus status) =>
        status == ProposalStatus.Drafted || status == ProposalStatus.Consulted
        || status == ProposalStatus.WaitingPresident || status == ProposalStatus.WaitingReDecision;

    private static void AddResult(ProposalResult row)
    {
        ResultRows.Add(row);
        if (row.Number.Length > 0) NumberById[row.Id] = row.Number;
        OutcomeRows.Add(new HqProposalView.ProposalOutcome(row.Number, row.Judgment, L.F("第{0}版", row.Version), row.ForecastOku, row.ExecutedOku, row.Execution.Length > 0 && !row.Executed, row.ReasonNote));
    }

    // 一覧の行の結果。差し戻しで新しい版ができていれば、同じ系列の最も新しい版の決裁と実行を読む
    private static ProposalResult ResultOf(WorldState opening, WorldState next, TrayItem item)
    {
        GovernanceState g = opening.Governance;
        ProposalState p = g.Proposals.Find(x => x.Id == item.Id);
        if (p == null) return new ProposalResult(PeriodNumber, item.Number, item.Id, item.Version, JudgmentText(ProposalDecisionKind.None), string.Empty, 0f, 0f, false, string.Empty, string.Empty);
        ProposalState latest = LatestOf(g, p);
        return RowOf(opening, next, latest, item.Number, KindOf(g, latest));
    }

    // 取締役会で可決された稟議（承認済みで、今期の一覧の系列に無い物）。実行は閉じた期の決まりで、この期の閉期で行われる
    private static List<ProposalState> BoardApprovedOf(WorldState opening)
    {
        var rows = new List<ProposalState>();
        GovernanceState g = opening.Governance;
        foreach (ProposalState p in g.Proposals)
        {
            if (p.Status != ProposalStatus.Approved) continue;
            int ds = g.DecisionStates.FindIndex(x => x.ProposalId == p.Id && x.Version == p.Version);
            if (ds < 0 || g.DecisionStates[ds].Kind != ProposalDecisionKind.Approved) continue;
            if (TrayRows.Exists(item => SeriesIdOf(g, item.Id) == p.SeriesId)) continue;
            rows.Add(p);
        }

        return rows;
    }

    private static int SeriesIdOf(GovernanceState g, int id)
    {
        ProposalState p = g.Proposals.Find(x => x.Id == id);
        return p == null ? -1 : p.SeriesId;
    }

    // 取締役会の可決の行の番号。継続審議で持ち越した稟議は、番号を付けた期より後に可決されることもあるため、ID ごとに覚える
    private static string NumberOf(ProposalState p) => NumberById.TryGetValue(p.Id, out var number) ? number : string.Empty;

    private static ProposalState LatestOf(GovernanceState g, ProposalState p)
    {
        ProposalState latest = p;
        foreach (ProposalState x in g.Proposals)
            if (x.SeriesId == p.SeriesId && x.Version > latest.Version) latest = x;
        return latest;
    }

    // 版の決裁。まだ決めていない版でも、この期に同じ系列の版が差し戻されていれば「差し戻し」（差し戻しの記録を新聞から落とさない）
    private static ProposalDecisionKind KindOf(GovernanceState g, ProposalState p)
    {
        int ds = g.DecisionStates.FindIndex(x => x.ProposalId == p.Id && x.Version == p.Version);
        // 条件付き承認は、条件を付けた旧版に ConditionallyApproved、続けて承認した新版に Approved が残る。今期の系列に条件付き承認があれば、承認の行は条件付き承認と書く
        if (ds >= 0 && g.DecisionStates[ds].Kind == ProposalDecisionKind.Approved && g.DecisionStates.Exists(d => d.Kind == ProposalDecisionKind.ConditionallyApproved && d.DecidedTick.Value >= PeriodStartTick && SeriesIdOf(g, d.ProposalId) == p.SeriesId))
            return ProposalDecisionKind.ConditionallyApproved;
        if (ds >= 0) return g.DecisionStates[ds].Kind;
        foreach (ProposalDecisionState d in g.DecisionStates)
        {
            if (d.Kind != ProposalDecisionKind.Returned || d.DecidedTick.Value < PeriodStartTick) continue;
            if (SeriesIdOf(g, d.ProposalId) == p.SeriesId) return ProposalDecisionKind.Returned;
        }

        return ProposalDecisionKind.None;
    }

    private static ProposalResult RowOf(WorldState opening, WorldState next, ProposalState p, string number, ProposalDecisionKind kind)
    {
        var forecast = Money.OkuLegacy(p.Forecast.CurrentQuarterSpend.Raw);
        var execution = string.Empty;
        var reasonNote = string.Empty;
        var executed = false;
        // 条件付き承認の行も p は続けて承認した新版なので、承認と同じく実行を読む（KindOf が承認を条件付き承認と書き替える）
        if (kind == ProposalDecisionKind.Approved || kind == ProposalDecisionKind.ConditionallyApproved)
        {
            ProposalState after = next.Governance.Proposals.Find(x => x.Id == p.Id);
            if (after != null)
            {
                executed = after.Status == ProposalStatus.Executed;
                reasonNote = executed ? string.Empty : ReasonText(after.ReturnReasonCardId);
                execution = executed ? L.T("実行された") : L.F("実行されなかった{0}", reasonNote.Length > 0 ? L.F("（{0}）", reasonNote) : string.Empty);
            }
        }
        var result = new ProposalResult(PeriodNumber, number, p.Id, p.Version, JudgmentText(kind), execution, forecast, executed ? forecast : 0f, p.Kind == ProposalKind.CapitalRaise, ProposalBridge.TitleOfState(p), ProposalBridge.ProposerOf(opening.Governance, p));
        result.Executed = executed;
        result.ReasonNote = reasonNote;
        if (!executed) return result;
        var appointee = ProposalBridge.AppointeeOf(p);
        if (appointee == null) return result;
        result.AppointeeKey = appointee.Value.Key;
        result.AppointeeName = appointee.Value.Name;
        result.AppointeeDepartment = appointee.Value.Department;
        result.AppointeeExternal = appointee.Value.External;
        return result;
    }

    // 判断の語の日本語の原文（JudgmentText が訳す前）。訳した Judgment を日本語の字面で比べる所（新聞・票）は JudgmentKey を通す
    private const string JudgmentWordList = "承認|条件付き承認|差し戻し|却下|保留|取締役会待ち|未決";

    public static string JudgmentKey(string shown)
    {
        foreach (var word in JudgmentWordList.Split('|')) if (shown == L.T(word)) return word;
        return shown;
    }

    private static string JudgmentText(ProposalDecisionKind kind)
    {
        switch (kind)
        {
            case ProposalDecisionKind.Approved: return L.T("承認");
            case ProposalDecisionKind.ConditionallyApproved: return L.T("条件付き承認");
            case ProposalDecisionKind.Returned: return L.T("差し戻し");
            case ProposalDecisionKind.Rejected: return L.T("却下");
            case ProposalDecisionKind.Held: return L.T("保留");
            case ProposalDecisionKind.WaitingBoard: return L.T("取締役会待ち");
            default: return L.T("未決");
        }
    }

    // 理由コードの文（GovernanceFlow.Reason* に対応）。根拠は rationale.md「稟議が通らなかった理由の文」
    private static string ReasonText(int code)
    {
        switch (code)
        {
            case GovernanceFlow.ReasonBudgetExceeded: return L.T("設備の上限を超えた");
            case GovernanceFlow.ReasonConflict: return L.T("同じ価格の変更と重なった");
            case GovernanceFlow.ReasonRejectedByTick: return L.T("規則に合わず実行されなかった");
            case GovernanceFlow.ReasonNotExecutable: return L.T("状況が変わった");
            case GovernanceFlow.ReasonBoardRejected: return L.T("取締役会で否決された");
            case GovernanceFlow.ReasonReplaced: return L.T("変更の稟議に置き換えた");
            case GovernanceFlow.ReasonExpired: return L.T("保留の間に期限が切れた");
            case GovernanceFlow.ReasonKeptCashForBid: return L.T("入札の資金を残し見送った");
            case GovernanceFlow.ReasonBidUnfunded: return L.T("入札額に現金が足りなかった");
            case GovernanceFlow.ReasonWithdrawn: return L.T("実行できず部署が取り下げた");
            default: return string.Empty;
        }
    }

    // 対局の前の画面（タイトル・開始の確認）が名前を引く種。StartNew が種を省かれたときにこれを使い、使ったら捨てる。
    // 対局の前と本編で同じ人の名前を出すため（20261111-78788eb9）。ResetAll では消さない（StartNewGame が ResetAll→StartNew の順に呼ぶ）
    private static long _plannedSeed;
    public static long PlannedSeed => _plannedSeed != 0 ? _plannedSeed : (_plannedSeed = SeedFromLaunch() ?? RandomSeed());
    // 今の種を、まだ決まっていなければ決めずに覗く（決まっていなければ 0）。PlannedSeed を読むと種が決まる（序章が種を決めてはいけない・PrologueCheck）
    public static long PeekSeed => MasterSeed != 0 ? MasterSeed : _plannedSeed;

    private static long RandomSeed()
    {
        var random = new System.Random();
        var seed = ((long)random.Next() << 32) ^ (long)random.Next();
        return seed == 0 ? 1 : seed;
    }

    private static void Log(string phase, Stopwatch watch)
    {
        if (!ScreenTag.Enabled) return;
        UnityEngine.Debug.Log("[gamerun] " + phase + "=" + watch.Elapsed.TotalMilliseconds.ToString("0.0", CultureInfo.InvariantCulture) + "ms");
    }
}
