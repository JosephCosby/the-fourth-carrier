using System.Collections.Generic;

namespace Carrier.Core.Governance
{
    /// <summary>手の種類。A2〜A7 は会計の手（報告の差の層に足す・本物の現金は動かさない）</summary>
    public enum MisconductKind
    {
        None = 0, A1Prepone = 1, B1Bundling = 2, D1QualityReport = 3,
        A2Reserve = 4, A3Capitalize = 5, A4Swap = 6, A5Circular = 7, A6Fictitious = 8, A7LossShift = 9,
        B2HighPlan = 10, B3Cramming = 11, B4Location = 12, C1Harassment = 13, C2Overtime = 14, D2Uncertified = 15,
        /// <summary>端末値引きの上限超えを代理店にさせる（グレー・本物の売上の手）</summary>
        B5CapExceed = 16,
        /// <summary>賄賂・談合・独禁の手の型（本物の売上・当局の経路・販売の手でない。手の表の変種だけで出る）</summary>
        K1Bribe = 17,
        /// <summary>費用を削る手の型（人件費の戻しと同じ命令・手の表の変種だけで出る）</summary>
        K2CostCut = 18,
        /// <summary>部下の抜き取り・横流しの型（毎期、会社の現金が外へ出る。部下の出来事を見逃したときだけ走る）</summary>
        X1Embezzle = 19,
    }

    /// <summary>稟議に付ける入口の印（misconduct.md §2・§10）。承認の時に R が上がる</summary>
    public enum MisconductEntry { None = 0, Allowance = 1, RaiseTarget = 2, AgencyScore = 3, ChannelReturn = 4, ReserveHeavy = 5 }

    /// <summary>入口の印を付けた稟議（系列の Id で持つ。差し戻しの新版にも同じ系列で効く）</summary>
    public struct MisconductMark
    {
        public int SeriesId;
        public MisconductEntry Entry;
        public int Tick;
    }

    /// <summary>
    /// 秘書の会話に出す行。入口 3・断る 1・手の開始 3・手の停止 3（1〜10）の後ろに、A2〜A7 の開始と停止・急な誘い・社員の来訪の答え・隠し方・自主公表を足す
    /// </summary>
    public enum MisconductChoice
    {
        Agency = 1, ChannelStuffing = 2, Scold = 3, Refuse = 4,
        StartA1 = 5, StartB1 = 6, StartD1 = 7, StopA1 = 8, StopB1 = 9, StopD1 = 10,
        StartA2 = 11, StartA3 = 12, StartA4 = 13, StartA5 = 14, StartA6 = 15, StartA7 = 16,
        StopA2 = 17, StopA3 = 18, StopA4 = 19, StopA5 = 20, StopA6 = 21, StopA7 = 22,
        TakeOffer = 23, DeclineOffer = 24,
        ConsultPush = 25, ConsultHonest = 26, WhistleDelay = 27, WhistleAccept = 28,
        Hide1 = 29, Hide2 = 30, Hide3 = 31, Hide4 = 32,
        Disclose = 33,
        StartB2 = 34, StartB3 = 35, StartB4 = 36, StartC1 = 37, StartC2 = 38, StartD2 = 39,
        StopB2 = 40, StopB3 = 41, StopB4 = 42, StopC1 = 43, StopC2 = 44, StopD2 = 45,
        BankAccept = 46, BankDecline = 47,
        /// <summary>監査の会計士・当局の担当を接待する（入口・§2）。LastEntryTick の添字 4</summary>
        Entertain = 48,
        StartB5 = 49, StopB5 = 50,
        /// <summary>部下が勝手にやっていた出来事（§12）を調べて止める／見逃す</summary>
        IncidentStop = 51, IncidentIgnore = 52,
        /// <summary>手の表（§12）から、この期にメニューごとに 1 つ持ち込まれた手を始める（数字の作り方・売り方・現場と報告・外との付き合い）</summary>
        StartVariantBook = 53, StartVariantSales = 54, StartVariantFloor = 55, StartVariantDeal = 56,
        StopK1 = 57, StopK2 = 58, StopX1 = 59,
    }

    /// <summary>選べない理由（選べるなら None）</summary>
    public enum MisconductBlock
    {
        None = 0, NoPressure = 1, LowLooseness = 2, UsedThisQuarter = 3, AlreadyRunning = 4, NotRunning = 5,
        LowOpportunity = 6, NoReserve = 7, NoTarget = 8, Refused = 9,
    }

    /// <summary>AwardRevoked は使わない（ルールの賞は通常版へ送った）。画面の参照が残るので値だけ残す</summary>
    public enum MisconductEventCode
    {
        Entry = 1, Started = 2, Stopped = 3, Detected = 4, AwardRevoked = 5,
        Offer = 6, Visit = 7, Suspected = 8, Hid = 9, Disclosed = 10, Control = 11,
        /// <summary>D1 の発覚で戻せなかった違反の件数（Value）。第 4 段以降の免許は是正期間中の再違反の枠まで</summary>
        Unrestored = 12,
        /// <summary>発覚の罰を現金から払った額（Value）。払えなかった残りは次の期に回る（Arg は残りがあれば 1）</summary>
        Paid = 13,
        /// <summary>銀行の担当の来訪（Arg 1 = 来た・2 = 受けた・3 = 断った）</summary>
        Bank = 14,
        /// <summary>発覚の経路（Arg = 手・Value = MisconductPath）。Detected の直後に足す。自主公表・試験の入口は経路なしで足さない</summary>
        DetectedBy = 15,
        /// <summary>接待が表に出た（Arg 1）。信任の低下と Scandal</summary>
        Entertained = 16,
        /// <summary>部下の出来事（Arg 1 = 報告が来た・2 = 調べて止めた・3 = 見逃した・Value = 手の表の添字）</summary>
        Incident = 17,
    }

    /// <summary>発覚の経路（§5）。内部監査は社内の監査（稟議を削ると弱まる）・監査法人は外の監査人（年度末）・当局は監視委・国税・総務省・取引先は輪の相手・労基は労基署と遺族</summary>
    public enum MisconductPath { None = 0, Whistle = 1, InternalAudit = 2, AuditFirm = 3, Authority = 4, Media = 5, Partner = 6, Labor = 7 }

    /// <summary>社員の来訪の種類（§2）</summary>
    public enum MisconductVisit { None = 0, Consult = 1, Whistle = 2, Bank = 3, Incident = 4 }

    public struct MisconductOption
    {
        public MisconductChoice Choice;
        public bool Enabled;
        public MisconductBlock Block;
        /// <summary>手の開始で要る R（入口・停止は 0）</summary>
        public int NeededLooseness;
        /// <summary>手の開始で要る O（統制の弱さの数）</summary>
        public int NeededOpportunity;
    }

    /// <summary>画面と新聞が読む出来事の記録（Arg は入口か手の値・Value は額など）</summary>
    public struct MisconductEvent
    {
        public int Tick;
        public MisconductEventCode Code;
        public int Arg;
        public long Value;
    }

    /// <summary>
    /// 年度末の判定の記録（訂正の数え直しの元）。Verdict は報告の値での判定、TrueVerdict は報告の差を除いた本当の判定。
    /// Schemes は水増しに寄与した手の Id（水増しの年度だけ・訂正で清算すると空）。Training は慣らしの年（連続未達に数えない）、Counted は中計でも慣らしの年でもない年度（MissedYears に数える）。
    /// StreakBefore はその年度の判定を連続未達に反映する前の値
    /// </summary>
    public sealed class MisconductYear
    {
        public int Year, Verdict, TrueVerdict, StreakBefore;
        public bool Training, Counted;
        public List<int> Schemes = new List<int>();

        public MisconductYear Clone()
        {
            var d = (MisconductYear)MemberwiseClone();
            d.Schemes = new List<int>(Schemes);
            return d;
        }
    }

    public sealed class MisconductScheme
    {
        public MisconductKind Kind;
        public int Id;
        public int StartTick, StartYear;
        public int StopTick = -1, DetectedTick = -1;
        public int Quarters;
        /// <summary>積んだ得（A1 は報告の差・B1 は本物の売上の合計）</summary>
        public long Gain;
        /// <summary>D1 で隠した違反の免許 Id（1 件 1 行）</summary>
        public List<int> HiddenLicenses = new List<int>();
        /// <summary>A2〜A7 の報告の差のうち、この手が足している分（添字は PlanQuarter。年度が替わると 0）。発覚で報告から外す分を知る</summary>
        public long[] DeltaRev = new long[4];
        public long[] DeltaEbitda = new long[4];
        /// <summary>A4・A5 の相手の会社（CompaniesArr の添字・他社）と、A5 の輪の社数</summary>
        public int Counterparty, Ring;
        /// <summary>疑いが出た期（なければ −1）。次の期の机に隠し方が出る</summary>
        public int SuspectTick = -1;
        /// <summary>書類の作り直し（E1）を選んだ期（その期の発覚を 1 回止める・なければ −1）</summary>
        public int ShieldTick = -1;
        /// <summary>隠し方で足した発覚率（bp・E2）と、見つかったときの重大度の加算（§4）</summary>
        public int ExtraBp, HideSeverity;
        /// <summary>記録を消した（E3・罰を 2 倍）／通報者を口止めした（E4・見つかったとき士気 −10）</summary>
        public bool WipedRecords, SilencedReporter;
        /// <summary>通報を後回しにした（内部の通報が外へ漏れ、当局・報道の経路の率が上がる・重大度 +）</summary>
        public bool Leaked;
        /// <summary>走っている間に銀行の枠で借りた（見つかったときの重大度 +BankFraudSeverity）</summary>
        public bool BankLoan;
        /// <summary>止めた期に出た穴を報告に当て済みか</summary>
        public bool HoleApplied;
        /// <summary>手の表の添字（MisconductCatalog・0 は元の手）と、部下の出来事を見逃して走り出した手か（社長が始めた手でない）</summary>
        public int Variant;
        public bool Incident;

        public bool Running => StopTick < 0 && DetectedTick < 0;
        public int HiddenViolations => HiddenLicenses.Count;

        public MisconductScheme Clone()
        {
            var d = (MisconductScheme)MemberwiseClone();
            d.HiddenLicenses = new List<int>(HiddenLicenses);
            d.DeltaRev = (long[])DeltaRev.Clone();
            d.DeltaEbitda = (long[])DeltaEbitda.Clone();
            return d;
        }
    }

    /// <summary>裏の手の状態（WorldState #143・任意欄。初めて使ったときに作る）</summary>
    public sealed class MisconductState
    {
        public int Looseness;
        /// <summary>入口ごと（Agency・ChannelStuffing・Scold・Refuse・Entertain の順）に最後に使った期（未使用 −1）</summary>
        public int[] LastEntryTick = { -1, -1, -1, -1, -1 };
        public List<MisconductScheme> Schemes = new List<MisconductScheme>();
        public int NextSchemeId = 1;

        // A1: 報告の差。添字は FiscalPlan.PlanQuarter。年度が替わると新しい年度へ入れ直す（TrackedYear）
        public int TrackedYear = -1;
        public long[] ReportedRevenueDelta = new long[4];
        public long[] ReportedEbitdaDelta = new long[4];
        /// <summary>今の年度に A1 で足した額（次の年度の穴になる）</summary>
        public long YearAdded;
        /// <summary>前の年度から持ち越した穴の合計（今の年度の 4 期に等分して差から引く）</summary>
        public long CarriedHole;
        /// <summary>年度末の判定の記録（古い順・MisconductParams.MaxYears まで）</summary>
        public List<MisconductYear> Years = new List<MisconductYear>();

        public bool UsedFraud, AnyDetected;
        /// <summary>グレーの入口・グレーの手・印の稟議を一度でも通した（以後は圧力が無い期もグレーの物が出る・§1）。不正の手を始めた（UsedFraud）ときも同じ扱い</summary>
        public bool GreyTouched;

        // 機会 O（§1）: 統制の弱さ 5 つ。通報窓口は初期は社内の独立した窓口（HotlineCaptured は窓口を社長室・身内に置いた弱さ）
        public bool CronyBoard, CutAudit, WidePresident, HotlineCaptured;
        /// <summary>監査法人をマイナーな事務所に替えた（機会 O +1・年度末の経路が弱まる）と、替えた期（引き継ぎの監査の期の起点・なければ −1）</summary>
        public bool MinorAuditor;
        public int AuditSwitchTick = -1;
        /// <summary>接待の効きがある最後の期（なければ −1）</summary>
        public int EntertainUntil = -1;
        /// <summary>入口「引当金を厚めに積む」で積んだ額のうち、A2 が戻していない分</summary>
        public long ReserveStock;

        // 急な誘い（§1）: 圧力が続いた期の数・誘いを出し済みか・出した手と期
        public int PressureStreak;
        public bool OfferDone;
        public MisconductKind OfferKind;
        public int OfferTick = -1;

        // 社員の来訪（§2）: 来訪の種類・期・通報の対象の手の Id。なんとかしろの答えは A1 を 1 度だけ R 無しで開く
        public MisconductVisit VisitKind;
        public int VisitTick = -1, VisitScheme;
        public bool ConsultUsed, FreeA1;
        /// <summary>通報を後回しにした（次の発覚の当たりを 1 回見送る）と、通報の経路が止まっている期（E4・この期まで）</summary>
        public bool WhistleDelayed;
        public int WhistleBlockedUntil = -1;

        // 銀行の担当（§10）: 自社の格付けの前の値・今の年度の初めの値とその年度・来訪の予約と最後に来た年度・受けた話の期限（その期まで資金の稟議を書かせられる）
        public int LastRating = -1, YearRating = -1, RatingYear = -1, BankYear = -1, BankFundingUntil = -1;
        public bool BankPending;
        /// <summary>来訪のきっかけ（1 = 格付けが上がった・2 = 報告の EBITDA が伸びた）と、前の年度の報告の EBITDA（年換算）</summary>
        public int BankReason;
        public long YearEbitda;
        public bool HasYearEbitda;
        /// <summary>会計の手の発覚で新規融資が止まる最後の期（なければ −1）</summary>
        public int BankBlockedUntil = -1;
        /// <summary>次の期に払う、A5 の外へ流れ出た現金（罰と一緒に現金から引く・出来事 Paid には数えない）</summary>
        public long PendingLeak;
        /// <summary>発覚した B 系の手の数（再発で業務改善命令＝自社の免許の制裁の段が上がる）</summary>
        public int ConductDetections;
        /// <summary>報告が来た部下の出来事（手の表の添字・1 回の遊びで同じ出来事は 1 度だけ）</summary>
        public List<int> IncidentSeen = new List<int>();

        /// <summary>重大の発覚があり、解職の議案をまだ出していない（年度計画の判定の後に出す）</summary>
        public bool ScandalPending;
        /// <summary>次の期に払う返金と制裁金（現金は命令で引く）</summary>
        public long PendingPenalty;
        public List<MisconductEvent> Events = new List<MisconductEvent>();

        /// <summary>入口の印を付けた稟議（社長が承認すると R が上がり外れる）</summary>
        public List<MisconductMark> Marks = new List<MisconductMark>();
        /// <summary>上場していて重大の発覚が出た期（特設注意の印・なければ −1）。上場廃止の関数は Core に無いので、廃止に当たる条件を満たしたら DelistRequested だけ立てる（§7・§10）</summary>
        public int SpecialAlertTick = -1;
        public bool DelistRequested;

        public MisconductState Clone()
        {
            var d = (MisconductState)MemberwiseClone();
            d.LastEntryTick = (int[])LastEntryTick.Clone();
            d.Schemes = Schemes.ConvertAll(x => x.Clone());
            d.ReportedRevenueDelta = (long[])ReportedRevenueDelta.Clone();
            d.ReportedEbitdaDelta = (long[])ReportedEbitdaDelta.Clone();
            d.Years = Years.ConvertAll(y => y.Clone());
            d.Events = new List<MisconductEvent>(Events);
            d.Marks = new List<MisconductMark>(Marks);
            d.IncidentSeen = new List<int>(IncidentSeen);
            return d;
        }
    }
}
