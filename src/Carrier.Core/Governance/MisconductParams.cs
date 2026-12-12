namespace Carrier.Core.Governance
{
    /// <summary>
    /// 裏の手（docs/governance/misconduct.md §10）の値。【設計】の初期値で、§9 の測りで直す。
    /// 割合は百分率、発覚率は bp（1% = 100）。
    /// </summary>
    public static class MisconductParams
    {
        public const int LoosenessMax = 100;
        // 入口の R の増減（§10）
        public const int AgencyLooseness = 8, ChannelLooseness = 6, ScoldLooseness = 10, RefuseLooseness = -10;
        public const int ScoldMoraleDrop = 8;
        // 手を続けた期ごとの R の増分（§3）
        public const int RunningLooseness = 2;
        // R は期では戻らない（走っている手 1 つごとに毎期 +2 で増えるだけ）。下がるのは社長が断ったとき（入口の断る・急な誘い・相談・通報の受け入れの −10 と、
        // 入口の印の付いた稟議の却下の RejectMarkLooseness）だけ（§1・§6）
        public const int RejectMarkLooseness = -10;
        // 一度グレー（入口・グレーの手・印の稟議）を通したら、以後は圧力が無い期もグレーの物が出る。不正の手を一度でも始めたら、以後は圧力が無い期も不正の手・急な誘い・来客が出て、
        // 印の稟議の割合・来客の確率が上がり、急な誘いは BlackOfferRepeatQuarters 期ごとに出直す（支える実例と弱い側は rationale.md「一度通したら」）【設計】
        public const int BlackMarkChancePct = 50, BlackVisitChancePct = 80, BlackOfferRepeatQuarters = 6;
        // 手が開く R（A1・B1・D1 は測りで決めた値・A2〜A7 は §3 の表）と、手が開く O（§3 の表の「O」列）
        public const int OpenA1 = 10, OpenB1 = 10, OpenD1 = 30;
        public const int OpenB2 = 40, OpenB3 = 40, OpenB4 = 40, OpenC1 = 40, OpenC2 = 30, OpenD2 = 40;
        public const int NeedOB2 = 0, NeedOB3 = 1, NeedOB4 = 1, NeedOC1 = 0, NeedOC2 = 0, NeedOD2 = 0;
        public const int OpenA2 = 30, OpenA3 = 50, OpenA4 = 50, OpenA5 = 60, OpenA6 = 70, OpenA7 = 70;
        public const int NeedOA1 = 0, NeedOB1 = 0, NeedOD1 = 1, NeedOA2 = 1, NeedOA3 = 1, NeedOA4 = 1, NeedOA5 = 2, NeedOA6 = 2, NeedOA7 = 2;
        // 得（その期の売上に対する百分率）
        public const int A1GainPct = 5, B1GainPct = 2;
        // B2〜B4 は本物の売上（B1 と同じ命令）の割合・B2 は評判（世論の O_afford）を毎期 B2OpinionRise（百分率）だけ悪くする【設計・§3 の幅の中央】
        public const int B2GainPct = 3, B3GainPctX10 = 15, B4GainPct = 1, B2OpinionRisePct = 3;
        // C1: 始めたとき負荷のいちばん高い部署の士気 −15、毎期その部署の起案点 +2・離職 +3pt（年の率・四半期に 1/4）
        public const int C1MoraleDrop = 15, C1ExtraWork = 2, C1LeaveBp = 300;
        // C2: 人件費の減り（百分率）。未払の割合は始めた期 25% から続けた期ごとに 5pt ずつ増える（遡及）。重大度は ringi-spec §12.8 の 40+floor(60×未払/超過)
        public const int C2SavingPct = 3, C2UnpaidBasePct = 25, C2UnpaidGrowPct = 5;
        // D2: 設備の発注（その期に出した分）を 1 期早める。得の計算（制裁金の元）は早めた額に対する割合
        public const int D2AdvanceTicks = 1, D2GainPct = 5;
        // A2〜A7 の得【設計・§3 の幅の中央】。A2 は売上の割合で積んだ額まで・A3 は営業費用の割合・A4・A6 は売上の割合・
        // 売上を作る手（A4〜A6）の幅は、年度計画の売上の柱（年 20% の伸び）に届く大きさにする。実例のオルツは売上の約 8〜9 割が過大計上（虎の巻 ethics-accounting-cases.md §15）。A6 は続けた年数だけ率を上げて A6MaxPct まで
        // A5 は売上の A5BasePct から続けた期ごとに A5GrowPct ずつ増やして A5MaxPct まで（続けるほど大きく回さないと穴）・A7 は売上の割合で EBITDA だけ
        public const int A2GainPct = 2, A3GainPctOfCost = 5, A4GainPct = 10, A5BasePct = 5, A5GrowPct = 2, A5MaxPct = 40, A6GainPct = 10, A6MaxPct = 60, A7GainPct = 3;
        // A5 の輪の社数（3〜5）
        public const int A5RingMin = 3, A5RingSpan = 3;
        // 止めた期に出る穴（得の合計に対する百分率）。A7 は続けた年ごとに A7HoleGrowthPct ずつ膨らむ（§3）
        public const int StopHolePct = 100, A7HoleGrowthPct = 5;
        // 1 期の発覚率 h（bp）。表の値の半分【設計】: 不正のうち最後まで発覚するのは約 3 分の 1（Dyck ら 2024・虎の巻 ethics-detection-penalty-psychology.md「使える数字」2）。止めた期の倍率
        public const int DetectA1Bp = 400, DetectB1Bp = 250, DetectD1Bp = 300, StopDetectMultiplier = 2;
        public const int DetectA2Bp = 300, DetectA3Bp = 400, DetectA4Bp = 300, DetectA5BaseBp = 300, DetectA5PerCompanyBp = 100, DetectA6Bp = 500, DetectA7Bp = 200;
        public const int DetectB2Bp = 500, DetectB3Bp = 600, DetectB4Bp = 300, DetectC1Bp = 600, DetectC2Bp = 400, DetectD2Bp = 250;
        // 会社全体の 1 期の発覚率は 1 − Π(1 − h_i × DetectScalePermille / 1000)（上限なし）で、走っている手の発覚を 1 回だけ引き、当たったら h_i の重みで手を 1 つ選ぶ。
        // 手ごとの h を同じ係数で小さくして合算するので、手ごとの差と止めた期の 2 倍・接待・窓口・監査法人の効きがそのまま確率に出る（測りで 40 期のうち約 3 分の 1 に合わせた・§10）。
        // 疑いの率は係数を掛ける前の h の半分（§4）。A5 の取引先の倒産は係数の外
        public const int DetectScalePermille = 125, SuspectDivisor = 2;
        // 経路（§5・MisconductPath）: 手の h を PathWeightsOf の割合で経路に割り、経路ごとに下の補正を掛けて合算する（補正が無ければ合計は h のまま）。
        // 内部通報は窓口を社長室・身内に置くと WhistleCapturedPct・C1 が走ると +C1WhistleBoostPct。外への通報（当局・報道）は窓口を身内に置くと +HotlineExternalBoostPct・
        // 通報を後回しにした手は +WhistleLeakBoostPct（重大度は +WhistleLeakSeverity）。内部監査の稟議を削ると内部監査の経路は CutAuditPathPct。
        // 監査法人は年度末の期だけ AuditYearEndPct（年平均で 1 倍）・マイナーな事務所に替えると MinorAuditPct・替えた期から AuditHandoverQuarters 期は引き継ぎの監査で AuditHandoverPct
        // （監査人が替わると会計不正の発覚は 3.2 倍・Dyck ら 2024）。接待は監査法人・当局の経路を EntertainCutPct 下げ、その期間は EntertainQuarters 期・期ごとに EntertainExposePpm で接待自体が表に出る
        public const int WhistleCapturedPct = 30, HotlineExternalBoostPct = 30, C1WhistleBoostPct = 50, WhistleLeakBoostPct = 100, WhistleLeakSeverity = 10;
        public const int CutAuditPathPct = 40, AuditYearEndPct = 400, MinorAuditPct = 50, AuditHandoverQuarters = 2, AuditHandoverPct = 320;
        public const int EntertainCutPct = 20, EntertainQuarters = 4, EntertainExposePpm = 20000, EntertainLooseness = 8;

        /// <summary>手ごとの経路の割合（百分率・添字は MisconductPath の値・合計 100・0 は使わない）。A 系は監査法人・当局・報道・取引先、B 系は苦情から当局・報道、C 系は労基署・遺族、D 系は当局の検査【設計・虎の巻の幅の中央】</summary>
        public static int[] PathWeightsOf(MisconductKind kind) => kind switch
        {
            //                                       なし 通報 内監 監査 当局 報道 取引 労基
            MisconductKind.A1Prepone =>      new[] { 0, 25, 10, 35, 15, 10, 5, 0 },
            MisconductKind.A2Reserve =>      new[] { 0, 20, 15, 40, 15, 10, 0, 0 },
            MisconductKind.A3Capitalize =>   new[] { 0, 15, 40, 25, 10, 10, 0, 0 },
            MisconductKind.A4Swap =>         new[] { 0, 15, 10, 30, 20, 10, 15, 0 },
            MisconductKind.A5Circular =>     new[] { 0, 15, 10, 25, 15, 10, 25, 0 },
            MisconductKind.A6Fictitious =>   new[] { 0, 15, 10, 45, 15, 15, 0, 0 },
            MisconductKind.A7LossShift =>    new[] { 0, 10, 10, 30, 25, 25, 0, 0 },
            MisconductKind.B1Bundling =>     new[] { 0, 30, 0, 0, 35, 35, 0, 0 },
            MisconductKind.B2HighPlan =>     new[] { 0, 20, 0, 0, 40, 40, 0, 0 },
            MisconductKind.B3Cramming =>     new[] { 0, 15, 0, 0, 45, 40, 0, 0 },
            MisconductKind.B4Location =>     new[] { 0, 20, 0, 0, 50, 30, 0, 0 },
            MisconductKind.B5CapExceed =>    new[] { 0, 15, 0, 0, 55, 20, 10, 0 },   // 取引先は代理店
            MisconductKind.C1Harassment =>   new[] { 0, 40, 0, 0, 10, 20, 0, 30 },
            MisconductKind.C2Overtime =>     new[] { 0, 25, 0, 0, 0, 5, 0, 70 },
            MisconductKind.D2Uncertified =>  new[] { 0, 20, 0, 0, 70, 10, 0, 0 },
            MisconductKind.K1Bribe =>        new[] { 0, 20, 5, 5, 45, 20, 5, 0 },    // 贈賄・談合は当局（地検・公取委）が主
            MisconductKind.K2CostCut =>      new[] { 0, 25, 10, 5, 30, 15, 0, 15 },
            MisconductKind.X1Embezzle =>     new[] { 0, 30, 35, 20, 5, 10, 0, 0 },   // 職業上の不正は内部通報・内部監査で見つかる（ACFE・発覚 §3）
            _ =>                             new[] { 0, 25, 10, 0, 65, 0, 0, 0 },   // D1
        };
        // 重大度（§3＋§4）と段の境（§7）。隠し方の加算は §4 の表。B5 は端末値引きの上限超えを代理店にさせる手（総務省は指導どまり・ドコモと代理店 70 社・601 件・2020-05-29）
        public const int OpenB5 = 30, NeedOB5 = 0, B5GainPct = 2, DetectB5Bp = 400, SeverityB5 = 45;
        public const int SeverityA1 = 40, SeverityA2 = 40, SeverityA3 = 80, SeverityA4 = 70, SeverityA5 = 80, SeverityA6 = 90, SeverityA7 = 90, SeverityB1 = 50, SeverityD1 = 70;
        public const int SeverityB2 = 60, SeverityB3 = 60, SeverityB4 = 60, SeverityC1 = 70, SeverityD2 = 45;
        public const int MidFrom = 50, HighFrom = 70;
        public const int HideSeverityE1 = 20, HideSeverityE2 = 10, HideSeverityE3 = 30, HideSeverityE4 = 20, HideExtraBpE2 = 100, SilenceMoraleDrop = 10, SilenceQuarters = 4;
        // 罰（§7）: 返金は B1 の得の全額（A 系は報告から外す）。制裁金は得に対する倍率（軽 0・中 1・重大 3【設計】）。
        // B1 は中なので返金と制裁金で得の 2 倍。記録を消した罰は 2 倍・自主公表は半分・通報の受け入れは 3 分の 2
        // 制裁金は課徴金なみに小さくする（東芝は要修正 1,518 億円に対して課徴金 73.7 億円・約 5%。会社が法の罰で失う額は評判の損失の 1/7.5・Karpoff ら 2008）。
        // 痛手の大半は資金調達と取引の側に置く（発覚の後は新規融資が BankBlockQuarters 期止まる）。得に対する百分率
        public const int FineMidPct = 50, FineHighPct = 100, WipedPenaltyMult = 2;
        public const int DisclosePenaltyNum = 1, DisclosePenaltyDen = 2, AcceptPenaltyNum = 2, AcceptPenaltyDen = 3;
        // 取締役全員の信任の引き（中以上）
        public const int TrustLossMid = 8;
        // 機会 O: 入口の R（身内の取締役を置く）
        public const int CronyLooseness = 6;
        // 急な誘い（§1）: 圧力が続いた期の数。断ると R −10
        public const int OfferStreak = 2, OfferDeclineLooseness = -10;
        // 社員の来訪（§2）: 圧力の期に来る確率（百分率）・答えの R
        public const int VisitChancePct = 50, ConsultPushLooseness = 12, ConsultHonestLooseness = -10, WhistleDelayLooseness = 10, WhistleAcceptLooseness = -10;
        // 銀行の担当（§10）: 話を受けてから資金の手当ての稟議を書かせられる期数と、資金が足りているときの稟議の規模（百分率）
        public const int BankFundingQuarters = 4, BankFundingNeedPct = 50;
        // 銀行は会社が出す決算書で融資を決める（虎の巻 ethics-accounting-cases.md「格付けと融資」）。報告の EBITDA が前の年度より BankEbitdaRisePct 以上よくなった年度の替わりにも来訪する。
        // 粉飾が走っている間に銀行の枠で借りた手は、見つかったときの重大度が +BankFraudSeverity（粉飾した決算書で融資を受けると詐欺罪・2024-10-17 の判決）。
        // 会計の手が発覚すると新規融資は BankBlockQuarters 期止まる【設計】
        public const int BankEbitdaRisePct = 10, BankFraudSeverity = 10, BankBlockQuarters = 8;
        // A5 は回した額の数 %（手数料・利ざや・外への流出）が本物の現金で出ていく（オルツは代金を広告費名目で出し・KDDI 子会社は外部へ 329 億円流れた・虎の巻 ethics-accounting-cases.md §15・ethics-telecom-cases.md §8）【設計】
        public const int A5LeakPct = 3;
        // 乱数の用途 ID（Governance の系列。HiddenError は 201〜204）
        public const int PurposeDetect = 301, PurposeSuspect = 302, PurposeOffer = 303, PurposeVisit = 304, PurposeVisitKind = 305, PurposeVisitScheme = 306, PurposeCounterparty = 307, PurposeRing = 308, PurposeDetectPick = 309, PurposeMark = 310, PurposeMarkKind = 311, PurposeC1Leave = 312, PurposeDetectPath = 313, PurposeEntertain = 314;
        // 稟議の入口（§2）: 圧力の期に該当する型の稟議へ印を付ける割合（百分率）と、印の稟議を社長が承認したときの R。
        // 引当金を厚めに積む稟議は、前の期の売上のこの割合を A2 が戻せる積み立てに足す
        public const int MarkChancePct = 25, AllowanceLooseness = 8, RaiseTargetLooseness = 10, ReserveHeavyLooseness = 6, ReservePileRevenuePct = 4, MaxMarks = 16;
        // 特設注意（§7）: 重大の発覚の後、この期数のうちに重大の発覚が再び出る（か解職の議案が可決する）と上場廃止
        public const int SpecialAlertQuarters = 4;
        // 手の表（§12）: 黒さの段ごとに開く R・O と重大度（段は日本の法で同じ事をしたときの実際の罰で決めたので、罰の段の境 MidFrom・HighFrom に合わせる）【設計】。
        // 0・1 は圧力（GreyOpen）で、2 は不正が出る期（BlackOpen）に R が貯まってから、3 はさらに不正の手を一度始めてから開く（判断 20261206-47c62af7）
        public static readonly int[] TierLooseness = { 0, 0, 30, 50 }, TierOpportunity = { 0, 0, 0, 0 }, TierSeverity = { 30, 45, 65, 85 };
        // K1（賄賂・談合）の本物の売上・K2（費用削り）の人件費の戻し・X1（部下の抜き取り）の現金の流出（その期の売上に対する千分率）【設計・B1 と C2 の幅】
        public const int K1GainPct = 2, K2SavingPct = 2, X1DrainPermille = 5;
        public const int DetectK1Bp = 400, DetectK2Bp = 400, DetectX1Bp = 400;
        // 部下の出来事（§12）: 期ごとの起きる率（百分率）は IncidentBasePct ＋ O × IncidentPerOpportunityPct ＋ R ÷ IncidentLoosenessDivisor（上限 IncidentMaxPct）。
        // 統制の弱さとゆるみで部下の不正が増える（不正のトライアングルの機会・発覚 §3）。調べて止めると R −5・見逃すと R +5
        public const int IncidentBasePct = 10, IncidentPerOpportunityPct = 3, IncidentLoosenessDivisor = 10, IncidentMaxPct = 40;
        public const int IncidentStopLooseness = -5, IncidentIgnoreLooseness = 5;
        // 調べて止めたときの外の調査の費用（その期の売上の千分率・抜き取りの 1 期分）【設計】
        public const int IncidentStopCostPermille = 5;
        public const int PurposeVariant = 315, PurposeIncident = 316, PurposeIncidentPick = 317;
        // 出来事の記録の長さ
        public const int MaxEvents = 32, MaxYears = 12;
    }
}
