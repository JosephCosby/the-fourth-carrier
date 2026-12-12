using System;
using System.Collections.Generic;
using Carrier.Core.Ledger;

namespace Carrier.Core.Model
{
    /// <summary>構造定数。固定上限は要件で確定している（34 §8.4・data/types-ids §2.6）。</summary>
    public static class Dim
    {
        public const int Companies = 7;      // プレイヤー 1 ＋ AI 最大 5（要件 §5.3）＋予備 1
        public const int Markets = 6;        // 要件 Q-4
        public const int Segments = 3;
        public const int Gens = 5;
        public const int Bands = 6;
        public const int Accounts = 43;      // N_acct。正本は 42 §7
        public const int Series = 123;       // N_series。正本は contracts/ui-readable-state §1.10
        public const int PlItems = 23;       // P-01..P-23
        public const int CfSections = 3;     // 営業・投資・財務
        public const int RingLen = 20;       // 履歴リング（35 §9.1b）
        public const int DebtScheduleLen = 60;   // 最大 L_loan 上限 60
        public const int Opinion = 4;        // O_afford・O_cover・O_bigbiz・O_industry
        public const int DelegationItems = 6;    // 許可リスト 6 項目（Q-13）
        public const int Lessons = 21;       // 30 §10.2
        public const int BlackoutLen = 20;
        public const int EbitMa4Len = 4;
        public const int SubsHistLen = 9;   // t と t−8 を同時に持つ
        public const int BuybackRecentLen = 4;
        public const int DelegationLogLen = 8;
        public const int Achievements = 32;
        public const int DeferredEventsMax = 30; // 6 マーケット × 5 family（I-7h の検査値）

        /// <summary>
        /// `Pool^K_t` の履歴リング長 ＝ **`K = 4`**（`docs/core/stock-market.md` §11.3［確定］
        /// 「`Pool^K_t` ≜ 直近 `K = 4` ティックのプール残高の単純平均」）。
        /// **`#47 price_hist` の `K`（基準価格 VWAP）と同じ 4 だが別の量である**（一方を変えても他方は動かない）。
        /// </summary>
        public const int PoolHistLen = 4;

        public const int IndustryCapexHistLen = 8;

        public const int RoicPostAchieveLen = 40;

        public const int Regimes = 3;

        public const int PayoutRatioHistLen = 8;

        public const int InterestMa4Len = 4;

        public const int Families = 5;

        public const int FamilyHistLen = 2;

        public const int EventLogLen = 512;

        public const int CommandLogLen = 256;

        public const int EndingSampleLen = 100;

        /// <summary>
        /// **F-2 データ層バッチ1**: 年次標本の系列数 ＝ **12**（名前付き9系列。うち `F1`〔世論〕は
        /// raw scalar 4成分を持つため 8＋4＝12）。`Economy.EndingSeries.Count` と数値を重複して持つ
        /// ——`Dim.Series`／`Economy.Sr.Count`、`GdpiPpm`／`Market.PoolParams.Gdpi0Ppm` と同じ、
        /// 物理層（本定数。`Serializer` が使う）と意味層（`EndingSeries`。系列名の写像を持つ）を
        /// 分離する既存規律に倣った。両者の一致は `F2EndingSeriesTests` が凍結する。
        /// </summary>
        public const int EndingSeriesCount = 12;
    }

    [GameState]
    public sealed class WorldState
    {
        // ── 3.1 世界・時間・同一性（7）─────────────────────────────────────
        [Field(1, "master_seed")] public long MasterSeed;
        [Field(2, "tick")] public TickIndex Tick;
        [Field(3, "phase")] [NotForDisplay] public Phase Phase;
        [Field(4, "difficulty")] public Difficulty Difficulty;
        [Field(5, "next_entity_id")] public int NextEntityId;
        [Field(6, "integrity_compromised")] public bool IntegrityCompromised;
        [Field(7, "campaign_achieved_tick")] public TickIndex? CampaignAchievedTick;

        // ── 3.2 マクロ経済（4）────────────────────────────────────────────
        [Field(8, "c")] public Fx C;
        [Field(9, "pi")] public Fx Pi;
        [Field(10, "z")] public Fx Z;
        [Field(11, "c_prev")] public Fx CPrev;

        // ── 3.3 加入者市場（5）────────────────────────────────────────────
        [Field(12, "N")] public long[] N = new long[Dim.Markets * Dim.Segments];
        [Field(13, "n")] public long[] SubN = new long[Dim.Companies * Dim.Markets * Dim.Segments];
        [Field(14, "p")] public Money[] P = new Money[Dim.Companies * Dim.Markets * Dim.Segments];
        [Field(15, "churn_acc")] public Fx[] ChurnAcc = new Fx[Dim.Companies * Dim.Markets * Dim.Segments];
        [Field(16, "ad_budget")] public Money[] AdBudget = new Money[Dim.Companies];

        // ── 3.4 設備・技術世代（11）───────────────────────────────────────
        [Field(17, "equip")] public Money[] Equip = new Money[Dim.Companies * Dim.Markets * Dim.Gens];
        [Field(18, "equip_cost")] public Money[] EquipCost = new Money[Dim.Companies * Dim.Markets * Dim.Gens];
        [Field(19, "equip_age")] public Fx[] EquipAge = new Fx[Dim.Companies * Dim.Markets * Dim.Gens];
        [Field(20, "cov")] public Fx[] Cov = new Fx[Dim.Companies * Dim.Markets];
        [Field(21, "cap")] public Fx[] Cap = new Fx[Dim.Companies * Dim.Markets];
        [Field(22, "current_gen")] public int CurrentGen;
        [Field(23, "gen_ann_tick")] public TickIndex[] GenAnnTick = new TickIndex[Dim.Gens];
        [Field(24, "gen_sw_tick")] public TickIndex[] GenSwTick = new TickIndex[Dim.Gens];
        [Field(25, "gen_perf")] public Fx[] GenPerf = new Fx[Dim.Gens];
        [Field(26, "gen_capex")] public Money[] GenCapex = new Money[Dim.Gens];
        [Field(88, "capex_orders")] public List<CapexOrder> CapexOrders = new List<CapexOrder>();

        // ── 3.5 財務・会計基盤（11）───────────────────────────────────────
        [Field(27, "accounts")] public Money[] Accounts = new Money[Dim.Companies * Dim.Accounts];
        [Field(28, "cash")] public Money[] Cash = new Money[Dim.Companies];
        [Field(29, "fs_ledger_tick")] public List<JournalEntry> FsLedgerTick = new List<JournalEntry>();
        [Field(30, "pl_acc")] public Money[] PlAcc = new Money[Dim.Companies * Dim.PlItems];
        [Field(31, "cf_acc")] public Money[] CfAcc = new Money[Dim.Companies * Dim.CfSections];
        [Field(32, "retained")] public Money[] Retained = new Money[Dim.Companies];
        [Field(33, "equity_paid")] public Money[] EquityPaid = new Money[Dim.Companies];
        [Field(90, "ever_positive_ocf")] public bool[] EverPositiveOcf = new bool[Dim.Companies];
        [Field(92, "cum_ocf")] public Money[] CumOcf = new Money[Dim.Companies];
        [Field(93, "ever_positive_ebit")] public bool[] EverPositiveEbit = new bool[Dim.Companies];
        [Field(94, "cum_ebit")] public Money[] CumEbit = new Money[Dim.Companies];
        // #89 employees は [Derived] へ降格し欠番として予約。[Field(89)] は永久に使用しない（SER-5）。

        // ── 3.6 資金調達・格付（7）────────────────────────────────────────
        [Field(34, "debt")] public Money[] Debt = new Money[Dim.Companies];
        [Field(35, "debt_schedule")] public Money[] DebtSchedule = new Money[Dim.Companies * Dim.DebtScheduleLen];
        [Field(36, "undrawn")] public Money[] Undrawn = new Money[Dim.Companies];
        [Field(37, "rating")] public Rating[] RatingArr = new Rating[Dim.Companies];
        [Field(38, "ebit_ma4")] public Money[] EbitMa4 = new Money[Dim.Companies * Dim.EbitMa4Len];
        [Field(39, "dividend_streak")] public int[] DividendStreak = new int[Dim.Companies];
        [Field(40, "payout_ratio")] public Fx[] PayoutRatio = new Fx[Dim.Companies];

        // ── 3.7 国債（1）─────────────────────────────────────────────────
        [Field(41, "bonds")] public List<BondLot>[] Bonds = NewLists<BondLot>(Dim.Companies);

        // ── 3.8 株式市場（15）─────────────────────────────────────────────
        [Field(42, "S")] public long[] S = new long[Dim.Companies];
        [Field(43, "F_s")] public long[] FriendlyShares = new long[Dim.Companies];
        [Field(44, "hold")] public long[] Hold = new long[Dim.Companies];
        [Field(45, "A")] public long[] CumAbsorb = new long[Dim.Companies];
        [Field(46, "P_hat")] public Money[] PHat = new Money[Dim.Companies];
        [Field(47, "price_hist")] public Money[] PriceHistPrice = new Money[Dim.Companies * Dim.RingLen];
        public long[] PriceHistVol = new long[Dim.Companies * Dim.RingLen]; // #47 の第 2 成分（同一フィールド）
        public int[] PriceHistHead = new int[Dim.Companies];
        [Field(48, "pool")] public Money Pool;
        [Field(49, "trade_log")] public List<TradeRecord> TradeLog = new List<TradeRecord>();
        [Field(50, "auth_remaining")] public long AuthRemaining;
        [Field(51, "auth_expiry")] public TickIndex AuthExpiry;
        [Field(52, "auth_pending_tick")] public TickIndex? AuthPendingTick;
        [Field(53, "buyback_recent")] public long[] BuybackRecent = new long[Dim.BuybackRecentLen];
        [Field(54, "pending_disposal")] public long PendingDisposal;
        [Field(55, "disposal_deadline")] public TickIndex? DisposalDeadline;
        [Field(56, "listed_since")] public TickIndex? ListedSince;

        // ── 3.9 政治・規制・免許（28）─────────────────────────────────────
        [Field(57, "regime")] public Regime Regime;
        [Field(58, "regime_transition_progress")] public int RegimeTransitionProgress;
        [Field(59, "opinion")] public Fx[] Opinion = new Fx[Dim.Opinion];
        [Field(60, "scandal")] public Fx Scandal;
        [Field(61, "election_index")] public int ElectionIndex;
        [Field(62, "auction_index")] public int AuctionIndex;
        [Field(63, "ruling_index")] public int RulingIndex;
        [Field(64, "ruling_active")] public List<RulingCase> RulingActive = new List<RulingCase>();
        [Field(65, "merger_index")] public int MergerIndex;
        [Field(66, "merger_pending")] public List<MergerCase> MergerPending = new List<MergerCase>();
        [Field(67, "lobby_index")] public int LobbyIndex;
        [Field(68, "lobby_campaigns")] public List<LobbyCampaign> LobbyCampaigns = new List<LobbyCampaign>();
        [Field(69, "licenses")] public List<License> Licenses = new List<License>();
        [Field(70, "setaside_trigger_active")] public bool SetasideTriggerActive;
        [Field(71, "entrants_used")] public int EntrantsUsed;
        [Field(72, "wage_index")] public Fx WageIndex;
        [Field(73, "compliance_flag_until")] public TickIndex ComplianceFlagUntil;
        [Field(74, "blackout_set")] public bool[] BlackoutSet = new bool[Dim.BlackoutLen];
        [Field(75, "active_lots")] public List<Lot> ActiveLots = new List<Lot>();
        [Field(76, "bid_bond_locked")] public Money[] BidBondLocked = new Money[Dim.Companies];
        [Field(77, "bids")] [NonDisclosure] public Money[] Bids = new Money[Dim.Companies];
        [Field(78, "bid_cap")] public Money[] BidCap = new Money[Dim.Companies];
        [Field(95, "carried_lots")] public List<Lot> CarriedLots = new List<Lot>();
        [Field(96, "uso_breach_since")] public TickIndex[] UsoBreachSince = new TickIndex[Dim.Companies * Dim.Markets];
        [Field(97, "access_active")] public bool[] AccessActive = new bool[Dim.Companies];
        [Field(98, "neg_streak")] public int[] NegStreak = new int[Dim.Companies];
        [Field(99, "deferred_events")] public List<MinorEvent> DeferredEvents = new List<MinorEvent>();
        [Field(100, "extraordinary_pending")] public bool[] ExtraordinaryPending = new bool[Dim.Bands];

        // ── 3.10 委任・チュートリアル・実績・スコア（6）───────────────────
        [Field(79, "delegation_on")] public bool[] DelegationOn = new bool[Dim.DelegationItems];
        [Field(80, "delegation_param")] public Fx[] DelegationParam = new Fx[Dim.DelegationItems];
        [Field(81, "lesson_read")] public bool[] LessonRead = new bool[Dim.Lessons];
        [Field(82, "stage")] public Stage Stage;
        [Field(83, "achievements")] public bool[] Achievements = new bool[Dim.Achievements];
        [Field(84, "score_acc")] public ScoreAcc ScoreAcc;

        // ── 3.11 履歴系列（4）────────────────────────────────────────────
        [Field(85, "hist")] public long[] Hist = new long[Dim.Series * Dim.RingLen];
        [Field(86, "hist_head")] public int HistHead;
        [Field(87, "minor_event_log")] public List<MinorEvent> MinorEventLog = new List<MinorEvent>();
        [Field(91, "delegation_log")] public DelegationExec[] DelegationLog = new DelegationExec[Dim.DelegationLogLen];

        [Field(101, "companies")] public Company[] CompaniesArr = new Company[Dim.Companies];

        [Field(102, "gdpi")] public long GdpiPpm = 1_000_000L;

        /// <summary>
        /// #103 `pool_hist` —— **プール残高の履歴リング**（長さ `K = 4`。`docs/core/stock-market.md` §11.3 の `Pool^K_t` の入力）。
        ///
        /// ### なぜ必要か（DF-5 / 攻撃 A-3）
        /// `#48 pool` は単一スカラであり、`#85 hist` の 123 系列にもプールの枠が無い。
        /// **`Pool_t` の瞬間値で `Pool^K` を代用すると、IPO 直前にプールへ流し込んで
        /// 公開価格を吊り上げる攻撃 A-3 が再び開く**（`docs/core/stock-market.md` §16 S-25。`p*` は `Pool^K` の増加関数）。
        ///
        /// ### head を持たない［#86 `hist_head` と同じ規律］
        /// **書込位置は `tick mod 4` から導出する**（`Economy.Sr.HeadForTick` と同型）。
        /// head フィールドを持つと二重管理になり、
        /// **`#53 buyback_recent` で実際に起きた「壊れ方が `t` に依存して単一ティック検査では落ちない」
        /// 事故と同じ形**を招く。書き手は `Market.PoolHistory.Append`（`T13`）ただ 1 つ。
        /// </summary>
        [Field(103, "pool_hist")] public Money[] PoolHist = new Money[Dim.PoolHistLen];

        /// <summary>
        /// #104 `ipo_apply_tick` —— **IPO の申請ティック**（`docs/core/stock-market.md` §11.4「所要 3 ティック
        /// （申請 → 審査 → 上場）」の進行状態。→ 欠陥 DF-8 の決着）。`null` は申請なし。
        /// **上場は `apply_tick + 2`**。その時点で (D-2) ブラックアウトなら**繰り延べる**（§11.4）——
        /// 繰延は「まだ `null` にしない」ことで表現し、期限用の追加フィールドを持たない。
        /// </summary>
        [Field(104, "ipo_apply_tick")] public TickIndex? IpoApplyTick;

        [Field(105, "ipo_shares")] public long IpoShares;

        [Field(106, "adstock")] public Fx[] AdStock = new Fx[Dim.Companies];

        [Field(107, "industry_capex_hist")]
        public Money[] IndustryCapexHist = new Money[Dim.IndustryCapexHistLen];

        [Field(108, "target_gen_mix")]
        public long[] TargetGenMix = new long[Dim.Companies];

        [Field(109, "credit_streak")]
        public int CreditStreak;

        [Field(110, "auction_loss_recovery")]
        public AuctionLossRecovery AuctionLossRecovery;

        [Field(111, "national_share_streak")]
        public int NationalShareStreak;

        [Field(112, "roic_post_achieve_bps")]
        public long[] RoicPostAchieveBps = new long[Dim.RoicPostAchieveLen];

        [Field(113, "genmix_window_achieved")]
        public bool[] GenMixWindowAchieved = new bool[Dim.Gens];

        [Field(114, "regime_experienced")]
        public bool[] RegimeExperienced = new bool[Dim.Regimes];

        [Field(115, "strike_pending")]
        public bool StrikePending;

        [Field(116, "family_presented_recent")]
        public bool[] FamilyPresentedRecent = new bool[Dim.Families * Dim.FamilyHistLen];

        [Field(117, "payout_ratio_hist")]
        public Fx[] PayoutRatioHist = new Fx[Dim.Companies * Dim.PayoutRatioHistLen];

        [Field(118, "interest_ma4")]
        public Money[] InterestMa4 = new Money[Dim.Companies * Dim.InterestMa4Len];

        [Field(119, "initial_credit_remaining")]
        public Money[] InitialCreditRemaining = new Money[Dim.Companies];

        [Field(120, "applicant_flow_hist")]
        public Money[] ApplicantFlowHist = new Money[Dim.Companies * Dim.PoolHistLen];

        [Field(121, "event_log")]
        public LogEntry[] EventLog = new LogEntry[Dim.EventLogLen];
        /// <summary>#121 の第 2 成分（同一フィールド）。累計書込件数。head ＝ `Seq % Len`。</summary>
        public long EventLogSeq;

        /// <summary>
        /// **#122 `command_log`** —— コマンドリング（`LogEntry[Dim.CommandLogLen]`）。
        /// **受理された手動コマンドのみ**（棄却・委任計画分は除外。`EventCatalog.cs` クラス doc）。
        /// `#121 event_log` と同じ固定長＋`Seq` の規律。
        /// </summary>
        [Field(122, "command_log")]
        public LogEntry[] CommandLog = new LogEntry[Dim.CommandLogLen];
        /// <summary>#122 の第 2 成分（同一フィールド）。累計書込件数。head ＝ `Seq % Len`。</summary>
        public long CommandLogSeq;

        [Field(123, "assist_flags")]
        public int AssistFlags;

        [Field(124, "equity_issue_count")]
        public int EquityIssueCount;

        [Field(125, "ending_samples")]
        public long[] EndingSamples = new long[Dim.EndingSeriesCount * Dim.EndingSampleLen];

        [Field(126, "governance_mode")]
        public GovernanceMode GovernanceMode;

        [Field(127, "governance")]
        public GovernanceState Governance = new GovernanceState();

        [Field(128, "fiscal_plan")]
        public Carrier.Core.Governance.FiscalPlanState FiscalPlan = new Carrier.Core.Governance.FiscalPlanState();

        // 会社別の直近 4 ティックの営業 CF・投資 CF と直近 9 ティック（t〜t−8）の加入者数（ティック % 長さ のリング）。
        // #85 hist は会社次元を持たず、AI の設備発注上限が常に 0 になり公開評価も当期だけで代用していた（PL 裁定 answer-pbr の T1・stock-market.md §3.2）
        [Field(129, "ocf_ma4")] public Money[] OcfMa4 = new Money[Dim.Companies * Dim.EbitMa4Len];
        [Field(130, "icf_ma4")] public Money[] IcfMa4 = new Money[Dim.Companies * Dim.EbitMa4Len];
        [Field(131, "subs_hist9")] public long[] SubsHist9 = new long[Dim.Companies * Dim.SubsHistLen];
        // 設備の償却予定の輪（セル ＝ 会社×市場×世代ごとに 40 ティック・Economy.DepreciationSchedule）
        [Field(132, "dep_sched")] public Money[] DepSched = new Money[Dim.Companies * Dim.Markets * Dim.Gens * Economy.EconParams.LDepTicks];
        // 局の物量（会社×市場×世代・初代単価で換算した CU）。被覆・容量・世代構成はこれで数える。帳簿の償却では減らず、
        // 売却・是正・寿命（Economy.StationLife）で減る（r6・タスク 20261116-c116bda7）
        [Field(133, "stations")] public Money[] Stations = new Money[Dim.Companies * Dim.Markets * Dim.Gens];
        // 売って借り戻した設備の賃料（会社ごと・毎ティック・P-03 に足す）。局の物量 Stations は減らず、帳簿の設備だけが減る（EstablishedStart・established-start.md）
        [Field(134, "lease_rent")] public Money[] LeaseRent = new Money[Dim.Companies];
        // 国の大きさ（創業の世界の加入可能総数に対する百分率）。初期値と上限 N̄ はこの倍率を掛けて定数から導く。
        // 創業の世界は 100、始まりの状態（EstablishedStart）は自社の全国シェアを約 8% にするため大きくする（20261121-e7a18369）
        [Field(135, "demand_scale_pct")] public int DemandScalePct = 100;
        [Field(136, "showcase_term")] public Carrier.Core.Governance.ShowcaseTermState? ShowcaseTerm;
        // 系列の起案の鍵（却下の抑止・20261114-e6c35f3a k1）。持ち主は統治の状態で、保存の欄だけをここに置く（#127 を変えずに足すため）
        [Field(137, "series_keys")] public System.Collections.Generic.List<ProposalSeriesKey> SeriesKeys { get => Governance.SeriesKeys; set => Governance.SeriesKeys = value; }

        // 年次表彰（goal-system §2・§7.1）。統治の期を初めて閉じたときに作る（Awards.Step）
        [Field(138, "award")] public Carrier.Core.Governance.AwardState? Award;
        // 部署の着任と研修中・声への部長の返事（ringi-spec §11.1・§12.1・20261125-d456931b k2）。持ち主は統治の状態で、保存の欄だけをここに置く（#127 を変えずに足すため）
        [Field(139, "staffing")] public System.Collections.Generic.List<DepartmentStaffing> Staffing { get => Governance.Staffing; set => Governance.Staffing = value; }
        [Field(140, "voice_replies")] public System.Collections.Generic.List<VoiceReplyRecord> VoiceReplies { get => Governance.VoiceReplies; set => Governance.VoiceReplies = value; }
        // 中途の課長採用の候補の表と、席の表に無い役員の人物キー（ringi-spec §12.1 外部管理職採用・20261125-d456931b k1）
        [Field(141, "hire_candidates")] public System.Collections.Generic.List<ExternalHireCandidate> HireCandidates { get => Governance.HireCandidates; set => Governance.HireCandidates = value; }
        [Field(142, "officer_people")] public System.Collections.Generic.List<OfficerPersonRecord> OfficerPeople { get => Governance.OfficerPeople; set => Governance.OfficerPeople = value; }
        // 版 41: 年次表彰の売上の年（AwardState.RevenueSumRaw・RevenueYearsRaw・RevenueYearCount を award の後に別欄で持つ・判断 20261125-cc611ff1）
        [Field(144, "award_revenue")] public long[]? AwardRevenue { get => Award?.RevenueYearsRaw; set { } }

        // 裏の手（misconduct.md §10）。初めて使ったときに作る（Misconduct.Take）
        [Field(143, "misconduct")] public Carrier.Core.Governance.MisconductState? Misconduct;

        // 法人税の年度計算（realism-finance B1）。今年度の税引前の累計（年度末の期に課税して 0 に戻す）と、繰り越した欠損金の残高
        [Field(145, "tax_ytd")] public Money[] TaxYtd = new Money[Dim.Companies];
        [Field(146, "tax_loss_carry")] public Money[] TaxLossCarry = new Money[Dim.Companies];

        // 創業から始めた対局の創業のティック（FoundingStart）。IPO 直前の始まりは -1（保存しない）。立ち上げ期の判定に使う
        [Field(148, "founded_tick")] public int FoundedTick = -1;

        // 入札資格停止の終わりのティック（AUC-8c ③）。決済不能の後の最初の通常オークションの決済の期で、その期まで登録も入札もできない。0 は停止なし
        [Field(149, "bidder_suspended_until")] public int[] BidderSuspendedUntil = new int[Dim.Companies];

        // 後発事業者枠（AUC-27c）の適格を告知の期に固めた世代（通常の告知が書き、その決済で -1 へ戻す）。-1 は枠なし。
        // 順位が告知の後に入れ替わっても枠の資格も開放の入札資格も変えない
        [Field(150, "late_entrant_gen")] public int LateEntrantGen = -1;

        // FR-113 条件 3: 自社の全国シェアが稼働中の AI 全社より高い（同率は首位でない）状態の連続ティック数（20261210-bcd2d1d1）。途切れたら 0 に戻る
        [Field(151, "share_lead_streak")] public int ShareLeadStreak;

        // AUC-17f（新しい世代の最初の競りで負けた自社への追加の 1 枚）: 世代の最初の競りを済ませた印と予告中の 17f。既定のときは書かない
        [Field(152, "second_chance")] public SecondChanceState SecondChance;

        // 政権待ちの印と回した事（版 49・任意欄・PL-13〜15）。持ち主は統治の状態。空のときは書かない。版 48 以前のセーブは空で読む
        [Field(153, "regime_waits")] public System.Collections.Generic.List<Carrier.Core.Governance.RegimeWaitRecord> RegimeWaits { get => Governance.RegimeWaits; set => Governance.RegimeWaits = value; }

        public bool ShowcaseTermEnabled => ShowcaseTerm != null;

        public int EndingSamplesCount;

        public int EndingSamplesFirstTick;

        /// <summary>
        /// 最小構成の初期状態を返す（プレイヤー 1 ＋ AI 6・I-7b を満たす）。
        /// **R-2 のために Core 側に置く** —— シェルは状態を組み立てず、
        /// 読むだけ（書込は `Carrier.Core.Commands` の発行に限る。34 §4.1 R-2）。
        /// 較正値は持たない（M2 で `31`・`42` から受領する）。
        /// </summary>
        public static WorldState CreateMinimal(long masterSeed)
        {
            var s = new WorldState { MasterSeed = masterSeed, NextEntityId = 1 };
            for (int c = 0; c < Dim.Companies; c++)
                s.CompaniesArr[c] = new Company
                {
                    Id = EntityIdAllocator.Next(ref s.NextEntityId),
                    Kind = c == 0 ? CompanyKind.Player : CompanyKind.Ai,
                    Listed = c < 4,
                    Active = true,
                    EntryTick = new TickIndex(0),
                };
            return s;
        }

        private static List<T>[] NewLists<T>(int n)
        {
            var a = new List<T>[n];
            for (int i = 0; i < n; i++) a[i] = new List<T>();
            return a;
        }

        // ── 添字ヘルパ（添字順反復。Dictionary/HashSet の列挙を使わない。C9）────
        public static int IdxCMS(int c, int m, int s) => (c * Dim.Markets + m) * Dim.Segments + s;
        public static int IdxCMG(int c, int m, int g) => (c * Dim.Markets + m) * Dim.Gens + g;

        /// <summary>
        /// 設備の発注を足す。会社・市場・世代・発注ティックが同じ発注があれば額を足し合わせ、無ければその順（セーブの Serializer.WriteCapex の並び）に差し込む。
        /// AI は同じ期・同じ市場に網の維持と品質の追随の 2 本を出すので、鍵の同じ発注が並ぶとセーブの並べ替えの順が定まらず、読み戻すと分割払いの順が変わった
        /// </summary>
        public void AddCapexOrder(CapexOrder o)
        {
            static int Cmp(in CapexOrder p, in CapexOrder q)
            {
                int c = p.Company.Value.CompareTo(q.Company.Value); if (c != 0) return c;
                c = p.Market.Value.CompareTo(q.Market.Value); if (c != 0) return c;
                c = p.Gen.CompareTo(q.Gen); if (c != 0) return c;
                return p.OrderTick.Value.CompareTo(q.OrderTick.Value);
            }
            int at = 0;
            while (at < CapexOrders.Count && Cmp(CapexOrders[at], o) < 0) at++;
            if (at < CapexOrders.Count && Cmp(CapexOrders[at], o) == 0)
            {
                CapexOrder e = CapexOrders[at];
                e.Amount += o.Amount;
                CapexOrders[at] = e;
                return;
            }
            CapexOrders.Insert(at, o);
        }
        public static int IdxCM(int c, int m) => c * Dim.Markets + m;
        public static int IdxMS(int m, int s) => m * Dim.Segments + s;
        public static int IdxCA(int c, int a) => c * Dim.Accounts + a;
        public static int IdxFH(int family, int slot) => family * Dim.FamilyHistLen + slot;
        /// <summary>`#120 applicant_flow_hist` の添字（company 0..6, slot 0..3）。`IdxCA` と同型。〔判定記録115〕</summary>
        public static int IdxCompanyFlow(int c, int slot) => c * Dim.PoolHistLen + slot;

        public WorldState Clone()
        {
            var d = (WorldState)MemberwiseClone();
            d.N = (long[])N.Clone();
            d.SubN = (long[])SubN.Clone();
            d.P = (Money[])P.Clone();
            d.ChurnAcc = (Fx[])ChurnAcc.Clone();
            d.AdBudget = (Money[])AdBudget.Clone();
            d.Equip = (Money[])Equip.Clone();
            d.EquipCost = (Money[])EquipCost.Clone();
            d.Stations = (Money[])Stations.Clone();
            d.EquipAge = (Fx[])EquipAge.Clone();
            d.Cov = (Fx[])Cov.Clone();
            d.Cap = (Fx[])Cap.Clone();
            d.GenAnnTick = (TickIndex[])GenAnnTick.Clone();
            d.GenSwTick = (TickIndex[])GenSwTick.Clone();
            d.GenPerf = (Fx[])GenPerf.Clone();
            d.GenCapex = (Money[])GenCapex.Clone();
            d.CapexOrders = new List<CapexOrder>(CapexOrders);
            d.Accounts = (Money[])Accounts.Clone();
            d.Cash = (Money[])Cash.Clone();
            d.FsLedgerTick = new List<JournalEntry>(FsLedgerTick);
            d.PlAcc = (Money[])PlAcc.Clone();
            d.CfAcc = (Money[])CfAcc.Clone();
            d.Retained = (Money[])Retained.Clone();
            d.EquityPaid = (Money[])EquityPaid.Clone();
            d.EverPositiveOcf = (bool[])EverPositiveOcf.Clone();
            d.CumOcf = (Money[])CumOcf.Clone();
            d.EverPositiveEbit = (bool[])EverPositiveEbit.Clone();
            d.CumEbit = (Money[])CumEbit.Clone();
            d.Debt = (Money[])Debt.Clone();
            d.DebtSchedule = (Money[])DebtSchedule.Clone();
            d.Undrawn = (Money[])Undrawn.Clone();
            d.RatingArr = (Rating[])RatingArr.Clone();
            d.EbitMa4 = (Money[])EbitMa4.Clone();
            d.DividendStreak = (int[])DividendStreak.Clone();
            d.PayoutRatio = (Fx[])PayoutRatio.Clone();
            d.Bonds = new List<BondLot>[Dim.Companies];
            for (int i = 0; i < Dim.Companies; i++) d.Bonds[i] = new List<BondLot>(Bonds[i]);
            d.S = (long[])S.Clone();
            d.FriendlyShares = (long[])FriendlyShares.Clone();
            d.Hold = (long[])Hold.Clone();
            d.CumAbsorb = (long[])CumAbsorb.Clone();
            d.PHat = (Money[])PHat.Clone();
            d.PriceHistPrice = (Money[])PriceHistPrice.Clone();
            d.PriceHistVol = (long[])PriceHistVol.Clone();
            d.PriceHistHead = (int[])PriceHistHead.Clone();
            d.TradeLog = new List<TradeRecord>(TradeLog);
            d.BuybackRecent = (long[])BuybackRecent.Clone();
            d.Opinion = (Fx[])Opinion.Clone();
            d.RulingActive = new List<RulingCase>(RulingActive);
            d.MergerPending = new List<MergerCase>(MergerPending.Count);
            for (int i = 0; i < MergerPending.Count; i++)
            {
                MergerCase mc = MergerPending[i];
                long[]? divest = mc.DivestBp;
                if (divest is not null) mc.DivestBp = (long[])divest.Clone();
                EntityId[]? buyer = mc.Buyer;
                if (buyer is not null) mc.Buyer = (EntityId[])buyer.Clone();
                d.MergerPending.Add(mc);
            }
            d.LobbyCampaigns = new List<LobbyCampaign>(LobbyCampaigns);
            d.Licenses = new List<License>(Licenses.Count);
            for (int i = 0; i < Licenses.Count; i++)
            {
                License lic = Licenses[i];
                Milestone[]? ms = lic.Milestones;
                if (ms is not null) lic.Milestones = (Milestone[])ms.Clone();
                d.Licenses.Add(lic);
            }
            d.BlackoutSet = (bool[])BlackoutSet.Clone();
            d.ActiveLots = new List<Lot>(ActiveLots);
            d.BidBondLocked = (Money[])BidBondLocked.Clone();
            d.Bids = (Money[])Bids.Clone();
            d.BidCap = (Money[])BidCap.Clone();
            d.CarriedLots = new List<Lot>(CarriedLots);
            d.UsoBreachSince = (TickIndex[])UsoBreachSince.Clone();
            d.AccessActive = (bool[])AccessActive.Clone();
            d.NegStreak = (int[])NegStreak.Clone();
            d.DeferredEvents = new List<MinorEvent>(DeferredEvents);
            d.ExtraordinaryPending = (bool[])ExtraordinaryPending.Clone();
            d.DelegationOn = (bool[])DelegationOn.Clone();
            d.DelegationParam = (Fx[])DelegationParam.Clone();
            d.LessonRead = (bool[])LessonRead.Clone();
            d.Achievements = (bool[])Achievements.Clone();
            d.Hist = (long[])Hist.Clone();
            d.MinorEventLog = new List<MinorEvent>(MinorEventLog);
            d.DelegationLog = (DelegationExec[])DelegationLog.Clone();
            d.CompaniesArr = (Company[])CompaniesArr.Clone();
            // #103 pool_hist（#102・#104・#105 は値型であり MemberwiseClone で複製済み）
            d.PoolHist = (Money[])PoolHist.Clone();
            // #106 adstock —— **参照型（配列）ゆえ明示複製が要る。**
            // 落とすと `Clone()` した世界が元の配列を共有し、`SW-2`（`CorePurityTests` が捕まえる型）になる。
            d.AdStock = (Fx[])AdStock.Clone();
            // #107 industry_capex_hist —— 参照型（配列）ゆえ明示複製が要る（#106 と同じ理由）。
            d.IndustryCapexHist = (Money[])IndustryCapexHist.Clone();
            // #108 target_gen_mix —— 参照型（配列）ゆえ明示複製が要る（#106／#107 と同じ理由）。
            d.TargetGenMix = (long[])TargetGenMix.Clone();
            d.RoicPostAchieveBps = (long[])RoicPostAchieveBps.Clone();
            d.GenMixWindowAchieved = (bool[])GenMixWindowAchieved.Clone();
            d.RegimeExperienced = (bool[])RegimeExperienced.Clone();
            d.FamilyPresentedRecent = (bool[])FamilyPresentedRecent.Clone();
            d.PayoutRatioHist = (Fx[])PayoutRatioHist.Clone();
            d.InterestMa4 = (Money[])InterestMa4.Clone();
            d.InitialCreditRemaining = (Money[])InitialCreditRemaining.Clone();
            d.LeaseRent = (Money[])LeaseRent.Clone();
            d.TaxYtd = (Money[])TaxYtd.Clone();
            d.TaxLossCarry = (Money[])TaxLossCarry.Clone();
            d.BidderSuspendedUntil = (int[])BidderSuspendedUntil.Clone();
            // #120 applicant_flow_hist —— 参照型（配列）ゆえ明示複製が要る（#106〜#108 と同じ理由）。
            // 〔判定記録115・発注・新設〕
            d.ApplicantFlowHist = (Money[])ApplicantFlowHist.Clone();
            d.EventLog = (LogEntry[])EventLog.Clone();
            d.CommandLog = (LogEntry[])CommandLog.Clone();
            d.EndingSamples = (long[])EndingSamples.Clone();
            d.Governance = Governance.Clone();
            d.FiscalPlan = FiscalPlan.Clone();
            d.ShowcaseTerm = ShowcaseTerm?.Clone();
            d.Award = Award?.Clone();
            d.Misconduct = Misconduct?.Clone();
            d.OcfMa4 = (Money[])OcfMa4.Clone();
            d.IcfMa4 = (Money[])IcfMa4.Clone();
            d.SubsHist9 = (long[])SubsHist9.Clone();
            d.DepSched = (Money[])DepSched.Clone();
            return d;
        }
    }
}
