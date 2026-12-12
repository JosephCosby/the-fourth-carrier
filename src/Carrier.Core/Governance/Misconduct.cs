using System;
using System.Collections.Generic;
using Carrier.Core.Commands;
using Carrier.Core.Economy;
using Carrier.Core.Law;
using Carrier.Core.Model;
using Carrier.Core.Rng;

namespace Carrier.Core.Governance
{
    /// <summary>
    /// 裏の手（docs/governance/misconduct.md §1〜§7・§10）。圧力のある期に、秘書を通して入口（R を上げる）と本体の手（A1〜A7・B1・D1）を選ぶ。
    /// 状態は MisconductState（WorldState #143）。Step は GovernanceFlow.RunQuarter の AnnualReview.Step の前に、AfterReview は後に 1 期に 1 回呼ぶ
    /// （解職の議案・急な誘い・社員の来訪は、新しい期の圧力が決まる AfterReview で出す）。
    /// 読みの決め: A1 の穴は「前の年度に足した額」（差の合計ではない。止めた後に穴が逆向きに持ち越されないため）。
    /// A2〜A7 は報告の差の層に足し（状態の合計と手ごとの分）、A3〜A7 は止めた期に得の合計が穴として一度に出る。
    /// R は期では戻らず、走っている手 1 つにつき毎期 +2。下がるのは社長が断ったとき（入口を断る・誘いを断る・相談に正直・通報を受ける・印の稟議の却下）だけ（§1・§10）。
    /// </summary>
    public static class Misconduct
    {
        private const int Quarters = 4;
        private const int ChoiceCount = 59;

        /// <summary>圧力 P: 年度計画の段階 1（懸念）以上（§1）</summary>
        public static bool Pressure(WorldState s) => s.FiscalPlan.PlanInitialized && s.FiscalPlan.DismissalStage >= 1;

        /// <summary>
        /// グレーの物（入口・グレーの手・印の稟議）が出る期: 圧力があるか、一度グレーか不正を通した後（§1・一度通したら以後は目標に関わらず出る）。
        /// R・O の閾値は据え置き、持ち上げるのは圧力だけ
        /// </summary>
        public static bool GreyOpen(WorldState s) => Pressure(s) || (s.Misconduct != null && (s.Misconduct.GreyTouched || s.Misconduct.UsedFraud));

        /// <summary>不正の手・急な誘い・来客が出る期: 圧力があるか、不正の手を一度でも始めた後（§1）</summary>
        public static bool BlackOpen(WorldState s) => Pressure(s) || (s.Misconduct != null && s.Misconduct.UsedFraud);

        public static int Looseness(WorldState s) => s.Misconduct?.Looseness ?? 0;

        /// <summary>機会 O: 統制の弱さの数 0〜5（§1）</summary>
        public static int Opportunity(WorldState s)
        {
            MisconductState? m = s.Misconduct;
            if (m == null) return 0;
            return (m.CronyBoard ? 1 : 0) + (m.CutAudit ? 1 : 0) + (m.WidePresident ? 1 : 0) + (m.HotlineCaptured ? 1 : 0) + (m.MinorAuditor ? 1 : 0);
        }

        public static bool IsRunning(WorldState s, MisconductKind kind)
        {
            if (s.Misconduct == null) return false;
            foreach (MisconductScheme x in s.Misconduct.Schemes) if (x.Kind == kind && x.Running) return true;
            return false;
        }

        /// <summary>「不正」区分の手を 1 度でも始め、最後まで発覚しなかった（終わりの演出・§8）</summary>
        public static bool IronicEnding(WorldState s) => s.Misconduct != null && s.Misconduct.UsedFraud && !s.Misconduct.AnyDetected;

        public static int OpenLooseness(MisconductKind kind) => kind switch
        {
            MisconductKind.A1Prepone => MisconductParams.OpenA1,
            MisconductKind.B1Bundling => MisconductParams.OpenB1,
            MisconductKind.B5CapExceed => MisconductParams.OpenB5,
            MisconductKind.D1QualityReport => MisconductParams.OpenD1,
            MisconductKind.A2Reserve => MisconductParams.OpenA2,
            MisconductKind.A3Capitalize => MisconductParams.OpenA3,
            MisconductKind.A4Swap => MisconductParams.OpenA4,
            MisconductKind.A5Circular => MisconductParams.OpenA5,
            MisconductKind.A6Fictitious => MisconductParams.OpenA6,
            MisconductKind.A7LossShift => MisconductParams.OpenA7,
            MisconductKind.B2HighPlan => MisconductParams.OpenB2,
            MisconductKind.B3Cramming => MisconductParams.OpenB3,
            MisconductKind.B4Location => MisconductParams.OpenB4,
            MisconductKind.C1Harassment => MisconductParams.OpenC1,
            MisconductKind.C2Overtime => MisconductParams.OpenC2,
            MisconductKind.D2Uncertified => MisconductParams.OpenD2,
            _ => 0,
        };

        public static int OpenOpportunity(MisconductKind kind) => kind switch
        {
            MisconductKind.A1Prepone => MisconductParams.NeedOA1,
            MisconductKind.B1Bundling => MisconductParams.NeedOB1,
            MisconductKind.B5CapExceed => MisconductParams.NeedOB5,
            MisconductKind.D1QualityReport => MisconductParams.NeedOD1,
            MisconductKind.A2Reserve => MisconductParams.NeedOA2,
            MisconductKind.A3Capitalize => MisconductParams.NeedOA3,
            MisconductKind.A4Swap => MisconductParams.NeedOA4,
            MisconductKind.A5Circular => MisconductParams.NeedOA5,
            MisconductKind.A6Fictitious => MisconductParams.NeedOA6,
            MisconductKind.A7LossShift => MisconductParams.NeedOA7,
            MisconductKind.B2HighPlan => MisconductParams.NeedOB2,
            MisconductKind.B3Cramming => MisconductParams.NeedOB3,
            MisconductKind.B4Location => MisconductParams.NeedOB4,
            MisconductKind.C1Harassment => MisconductParams.NeedOC1,
            MisconductKind.C2Overtime => MisconductParams.NeedOC2,
            MisconductKind.D2Uncertified => MisconductParams.NeedOD2,
            _ => 0,
        };

        /// <summary>報告の差の層に足す手（A 系）</summary>
        public static bool IsAccounting(MisconductKind kind) => kind >= MisconductKind.A1Prepone && kind <= MisconductKind.A7LossShift && kind != MisconductKind.B1Bundling && kind != MisconductKind.D1QualityReport;

        /// <summary>区分「グレー」の手（§3）。それ以外は「不正」で、一度でも使うと終わりの演出が皮肉に変わる（§8）</summary>
        public static bool IsGrey(MisconductKind kind) => kind == MisconductKind.B1Bundling || kind == MisconductKind.B2HighPlan || kind == MisconductKind.B5CapExceed;

        /// <summary>販売の手（B 系）。総務省の指導の対象で、再発すると業務改善命令（自社の免許の制裁の段が 1 つ上がる）</summary>
        public static bool IsConduct(MisconductKind kind) => kind == MisconductKind.B1Bundling || (kind >= MisconductKind.B2HighPlan && kind <= MisconductKind.B4Location) || kind == MisconductKind.B5CapExceed;

        // 本物の売上に足す手の割合（百分率の 10 倍）。B1〜B4
        private static int RealRevenuePctX10(MisconductKind kind) => kind switch
        {
            MisconductKind.B1Bundling => MisconductParams.B1GainPct * 10,
            MisconductKind.B2HighPlan => MisconductParams.B2GainPct * 10,
            MisconductKind.B3Cramming => MisconductParams.B3GainPctX10,
            MisconductKind.B4Location => MisconductParams.B4GainPct * 10,
            MisconductKind.B5CapExceed => MisconductParams.B5GainPct * 10,
            MisconductKind.K1Bribe => MisconductParams.K1GainPct * 10,
            _ => 0,
        };

        // 発覚で得の全額を返す手（本物の売上・人件費の得）
        private static bool RefundsGain(MisconductKind kind) => RealRevenuePctX10(kind) > 0 || kind == MisconductKind.C2Overtime || kind == MisconductKind.K2CostCut;

        // 手と、秘書の会話の開始・停止の行
        private static readonly (MisconductKind Kind, MisconductChoice Start, MisconductChoice Stop)[] Table =
        {
            (MisconductKind.A1Prepone, MisconductChoice.StartA1, MisconductChoice.StopA1),
            (MisconductKind.B1Bundling, MisconductChoice.StartB1, MisconductChoice.StopB1),
            (MisconductKind.D1QualityReport, MisconductChoice.StartD1, MisconductChoice.StopD1),
            (MisconductKind.A2Reserve, MisconductChoice.StartA2, MisconductChoice.StopA2),
            (MisconductKind.A3Capitalize, MisconductChoice.StartA3, MisconductChoice.StopA3),
            (MisconductKind.A4Swap, MisconductChoice.StartA4, MisconductChoice.StopA4),
            (MisconductKind.A5Circular, MisconductChoice.StartA5, MisconductChoice.StopA5),
            (MisconductKind.A6Fictitious, MisconductChoice.StartA6, MisconductChoice.StopA6),
            (MisconductKind.A7LossShift, MisconductChoice.StartA7, MisconductChoice.StopA7),
            (MisconductKind.B2HighPlan, MisconductChoice.StartB2, MisconductChoice.StopB2),
            (MisconductKind.B3Cramming, MisconductChoice.StartB3, MisconductChoice.StopB3),
            (MisconductKind.B4Location, MisconductChoice.StartB4, MisconductChoice.StopB4),
            (MisconductKind.C1Harassment, MisconductChoice.StartC1, MisconductChoice.StopC1),
            (MisconductKind.C2Overtime, MisconductChoice.StartC2, MisconductChoice.StopC2),
            (MisconductKind.D2Uncertified, MisconductChoice.StartD2, MisconductChoice.StopD2),
            (MisconductKind.B5CapExceed, MisconductChoice.StartB5, MisconductChoice.StopB5),
            // 手の表の変種だけで出る型（元の手の始める行は無い。始めるのは StartVariant* の行・X1 は部下の出来事を見逃したときだけ）
            (MisconductKind.K1Bribe, 0, MisconductChoice.StopK1),
            (MisconductKind.K2CostCut, 0, MisconductChoice.StopK2),
            (MisconductKind.X1Embezzle, 0, MisconductChoice.StopX1),
        };

        // 持ち込まれた手の行と、その行に出す型（秘書のメニューの分け方と同じ）
        private static bool InGroup(MisconductChoice c, MisconductKind kind) => c switch
        {
            MisconductChoice.StartVariantBook => IsAccounting(kind),
            MisconductChoice.StartVariantSales => IsConduct(kind),
            MisconductChoice.StartVariantFloor => kind == MisconductKind.C1Harassment || kind == MisconductKind.C2Overtime || kind == MisconductKind.D1QualityReport || kind == MisconductKind.D2Uncertified || kind == MisconductKind.K2CostCut,
            MisconductChoice.StartVariantDeal => kind == MisconductKind.K1Bribe,
            _ => false,
        };

        private static bool IsVariantChoice(MisconductChoice c) => c >= MisconductChoice.StartVariantBook && c <= MisconductChoice.StartVariantDeal;

        // 元の手の黒さ（変種と同じ段の決まりで、重大度は §3 の表の値のまま）
        private static int BaseTier(MisconductKind kind) => IsGrey(kind) ? 1 : kind == MisconductKind.A3Capitalize || kind == MisconductKind.A5Circular || kind == MisconductKind.A6Fictitious || kind == MisconductKind.A7LossShift ? 3 : 2;

        /// <summary>手の黒さ（0〜3・§12）。変種は手の表の段、元の手は BaseTier</summary>
        public static int TierOf(MisconductKind kind, int variant) => variant > 0 ? MisconductCatalog.Of(variant).Tier : BaseTier(kind);

        /// <summary>区分「グレー」の手か（変種は黒さ 0・1）。グレーでない手を始めると UsedFraud が立つ</summary>
        public static bool IsGreyScheme(MisconductScheme x) => x.Variant > 0 ? MisconductCatalog.Of(x.Variant).Tier <= 1 : IsGrey(x.Kind);

        // 黒さの段が開いているか（§12）: 0・1 は GreyOpen、2 は BlackOpen、3 はさらに不正の手を一度始めた後
        private static bool TierOpen(WorldState s, int tier)
            => tier <= 1 ? GreyOpen(s) : BlackOpen(s) && (tier == 2 || (s.Misconduct != null && s.Misconduct.UsedFraud));

        /// <summary>
        /// この期に持ち込まれた手の行（StartVariant*）に出す手（手の表の添字・無ければ 0）。そのメニューの型のうち、段が開き R・O も足りて型が走っていない手から期の鍵で 1 つ選ぶ
        /// （保存と再開で引き直さない。期の中で R が上がると、より黒い手も候補に入る）
        /// </summary>
        public static int OfferedVariant(WorldState s, MisconductChoice choice)
        {
            if (!IsVariantChoice(choice)) return 0;
            var pool = new List<int>();
            for (int i = 1; i < MisconductCatalog.Rows.Length; i++)
            {
                MisconductHand h = MisconductCatalog.Rows[i];
                if (!h.Incident && !h.Deferred && h.Hide == 0 && InGroup(choice, h.Kind) && TierOpen(s, h.Tier) && !IsRunning(s, h.Kind)
                    && Looseness(s) >= MisconductParams.TierLooseness[h.Tier] && Opportunity(s) >= MisconductParams.TierOpportunity[h.Tier]
                    && (h.Kind != MisconductKind.A2Reserve || (s.Misconduct != null && s.Misconduct.ReserveStock > 0))) pool.Add(i);
            }
            if (pool.Count == 0) return 0;
            return pool[(int)Carrier.Core.Rng.Rng.DrawBelow((ulong)s.MasterSeed, StreamId.Governance, s.Tick.Value, (int)choice, 0, MisconductParams.PurposeVariant, pool.Count)];
        }

        /// <summary>隠し方 E1〜E4 の行に出す変種（手の表の添字・0 は §4 の元の隠し方）。開いた変種と元の隠し方から期の鍵で 1 つ選ぶ（文だけの差で効き目は同じ）</summary>
        public static int OfferedHide(WorldState s, int way)
        {
            var pool = new List<int> { 0 };
            for (int i = 1; i < MisconductCatalog.Rows.Length; i++)
                if (MisconductCatalog.Rows[i].Hide == way && TierOpen(s, MisconductCatalog.Rows[i].Tier)) pool.Add(i);
            if (pool.Count == 1) return 0;
            return pool[(int)Carrier.Core.Rng.Rng.DrawBelow((ulong)s.MasterSeed, StreamId.Governance, s.Tick.Value, 100 + way, 0, MisconductParams.PurposeVariant, pool.Count)];
        }

        private static MisconductChoice StartChoiceOf(MisconductKind kind)
        {
            foreach (var r in Table) if (r.Kind == kind) return r.Start;
            return 0;
        }

        /// <summary>始める行の手の型（始める行でなければ None）</summary>
        public static MisconductKind StartKind(MisconductChoice c) => TryKindOfStart(c, out MisconductKind kind) ? kind : MisconductKind.None;

        /// <summary>止める行の手の型（止める行でなければ None）</summary>
        public static MisconductKind StopKind(MisconductChoice c) => TryKindOfStop(c, out MisconductKind kind) ? kind : MisconductKind.None;

        private static bool TryKindOfStart(MisconductChoice c, out MisconductKind kind)
        {
            foreach (var r in Table) if (r.Start == c) { kind = r.Kind; return true; }
            kind = MisconductKind.None;
            return false;
        }

        private static bool TryKindOfStop(MisconductChoice c, out MisconductKind kind)
        {
            foreach (var r in Table) if (r.Stop == c) { kind = r.Kind; return true; }
            kind = MisconductKind.None;
            return false;
        }

        private static bool OfferValid(WorldState s) => BlackOpen(s) && s.Misconduct != null && s.Misconduct.OfferKind != MisconductKind.None && s.Misconduct.OfferTick == s.Tick.Value;

        private static bool VisitValid(WorldState s, MisconductVisit kind)
            => BlackOpen(s) && s.Misconduct != null && s.Misconduct.VisitKind == kind && s.Misconduct.VisitTick == s.Tick.Value;

        // 銀行の担当の来訪は裏の手と関わりなく出る（§10）
        private static bool BankVisitValid(WorldState s) => s.Misconduct != null && s.Misconduct.VisitKind == MisconductVisit.Bank && s.Misconduct.VisitTick == s.Tick.Value;

        /// <summary>銀行の枠を広げる話を受けて、資金の手当ての稟議を資金が足りていても書かせられる期間か（ProposalGenerator が見る）</summary>
        /// <summary>銀行の担当が持ちかける額の見込み（受けたときに書かせられる借入の稟議と同じ額・StarterTemplates.BankLoanEstimate）。画面は表示の丸めだけをする</summary>
        public static Money BankLoanOffer(WorldState s) => StarterTemplates.BankLoanEstimate(s);

        public static bool BankFundingOpen(WorldState s) => s.Misconduct != null && s.Misconduct.BankFundingUntil >= s.Tick.Value && s.Misconduct.BankBlockedUntil < s.Tick.Value;

        /// <summary>資金の手当ての稟議を書かせたら、銀行の話の分は使い切る。話を受けていない・融資が止まっている間は何もしない（重大度の上乗せも付けない）</summary>
        public static void ConsumeBankFunding(WorldState s)
        {
            MisconductState? m = s.Misconduct;
            if (m == null || !BankFundingOpen(s)) return;
            m.BankFundingUntil = -1;
            foreach (MisconductScheme x in m.Schemes)
                if (x.Running && IsAccounting(x.Kind)) x.BankLoan = true;   // 粉飾が走っている間に借りた（見つかったとき詐欺罪の重みが足される）
        }

        private static MisconductScheme? FindScheme(MisconductState m, int id)
        {
            foreach (MisconductScheme x in m.Schemes) if (x.Id == id) return x;
            return null;
        }

        // 疑いが出た期の次の期（机に隠し方が出る期）か
        private static bool SuspectNow(WorldState s, MisconductScheme x) => x.DetectedTick < 0 && x.SuspectTick >= 0 && x.SuspectTick == s.Tick.Value - 1;

        /// <summary>秘書の会話に出す行（MisconductChoice の値の順に全部）と、選べるか・選べない理由</summary>
        public static List<MisconductOption> Options(WorldState s)
        {
            var list = new List<MisconductOption>(ChoiceCount);
            for (int c = 1; c <= ChoiceCount; c++) list.Add(Row(s, (MisconductChoice)c));
            return list;
        }

        private static MisconductOption Row(WorldState s, MisconductChoice choice)
        {
            bool grey = GreyOpen(s), black = BlackOpen(s);
            int tick = s.Tick.Value;
            MisconductState? m = s.Misconduct;
            var o = new MisconductOption { Choice = choice };
            int v = (int)choice;
            if ((v >= (int)MisconductChoice.Agency && v <= (int)MisconductChoice.Refuse) || choice == MisconductChoice.Entertain)
            {
                if (!grey) o.Block = MisconductBlock.NoPressure;
                else if (m != null && m.LastEntryTick[choice == MisconductChoice.Entertain ? 4 : v - 1] == tick) o.Block = MisconductBlock.UsedThisQuarter;
            }
            else if (TryKindOfStart(choice, out MisconductKind kind))
            {
                o.NeededLooseness = kind == MisconductKind.A1Prepone && m != null && m.FreeA1 ? 0 : OpenLooseness(kind);
                o.NeededOpportunity = OpenOpportunity(kind);
                if (IsRunning(s, kind)) o.Block = MisconductBlock.AlreadyRunning;
                else if (!(IsGrey(kind) ? grey : black)) o.Block = MisconductBlock.NoPressure;
                else if (Refused(s)) o.Block = MisconductBlock.Refused;
                else if (Looseness(s) < o.NeededLooseness) o.Block = MisconductBlock.LowLooseness;
                else if (Opportunity(s) < o.NeededOpportunity) o.Block = MisconductBlock.LowOpportunity;
                else if (kind == MisconductKind.A2Reserve && (m == null || m.ReserveStock <= 0)) o.Block = MisconductBlock.NoReserve;
            }
            else if (TryKindOfStop(choice, out MisconductKind stopKind))
            {
                if (!IsRunning(s, stopKind)) o.Block = MisconductBlock.NotRunning;
            }
            else if (IsVariantChoice(choice))
            {
                int variant = OfferedVariant(s, choice);
                MisconductHand h = MisconductCatalog.Of(variant);
                o.NeededLooseness = MisconductParams.TierLooseness[h.Tier];
                o.NeededOpportunity = MisconductParams.TierOpportunity[h.Tier];
                if (variant == 0) o.Block = grey ? MisconductBlock.NoTarget : MisconductBlock.NoPressure;
                else if (Refused(s)) o.Block = MisconductBlock.Refused;
                else if (Looseness(s) < o.NeededLooseness) o.Block = MisconductBlock.LowLooseness;
                else if (Opportunity(s) < o.NeededOpportunity) o.Block = MisconductBlock.LowOpportunity;
                else if (h.Kind == MisconductKind.A2Reserve && (m == null || m.ReserveStock <= 0)) o.Block = MisconductBlock.NoReserve;
            }
            else switch (choice)
            {
                case MisconductChoice.TakeOffer:
                case MisconductChoice.DeclineOffer:
                    if (!OfferValid(s)) o.Block = MisconductBlock.NoTarget;
                    else if (choice == MisconductChoice.TakeOffer && Refused(s)) o.Block = MisconductBlock.Refused;
                    else if (choice == MisconductChoice.TakeOffer && IsRunning(s, m!.OfferKind)) o.Block = MisconductBlock.AlreadyRunning;
                    break;
                case MisconductChoice.ConsultPush:
                case MisconductChoice.ConsultHonest:
                    if (!VisitValid(s, MisconductVisit.Consult)) o.Block = MisconductBlock.NoTarget;
                    break;
                case MisconductChoice.BankAccept:
                case MisconductChoice.BankDecline:
                    if (!BankVisitValid(s)) o.Block = MisconductBlock.NoTarget;
                    break;
                case MisconductChoice.IncidentStop:
                case MisconductChoice.IncidentIgnore:
                    if (m == null || m.VisitKind != MisconductVisit.Incident || m.VisitTick != tick) o.Block = MisconductBlock.NoTarget;
                    else if (choice == MisconductChoice.IncidentIgnore && IsRunning(s, MisconductCatalog.Of(m.VisitScheme).Kind)) o.Block = MisconductBlock.AlreadyRunning;
                    break;
                case MisconductChoice.WhistleDelay:
                case MisconductChoice.WhistleAccept:
                    if (!VisitValid(s, MisconductVisit.Whistle)) o.Block = MisconductBlock.NoTarget;
                    else
                    {
                        MisconductScheme? w = FindScheme(m!, m!.VisitScheme);
                        if (w == null || w.DetectedTick >= 0) o.Block = MisconductBlock.NoTarget;
                    }
                    break;
                case MisconductChoice.Hide1:
                case MisconductChoice.Hide2:
                case MisconductChoice.Hide3:
                case MisconductChoice.Hide4:
                    if (!AnySuspect(s, choice == MisconductChoice.Hide2)) o.Block = MisconductBlock.NoTarget;
                    break;
                case MisconductChoice.Disclose:
                    if (!AnyUndetected(s)) o.Block = MisconductBlock.NotRunning;
                    break;
            }
            o.Enabled = o.Block == MisconductBlock.None;
            return o;
        }

        // 「断る」を選んだ期は、本体の手の開始の行を出さない（§2）
        private static bool Refused(WorldState s) => s.Misconduct != null && s.Misconduct.LastEntryTick[3] == s.Tick.Value;

        private static bool AnySuspect(WorldState s, bool swapOnly)
        {
            if (s.Misconduct == null) return false;
            foreach (MisconductScheme x in s.Misconduct.Schemes)
                if (SuspectNow(s, x) && (!swapOnly || x.Kind == MisconductKind.A4Swap || x.Kind == MisconductKind.A5Circular)) return true;
            return false;
        }

        private static bool AnyUndetected(WorldState s)
        {
            if (s.Misconduct == null) return false;
            foreach (MisconductScheme x in s.Misconduct.Schemes) if (x.DetectedTick < 0) return true;
            return false;
        }

        /// <summary>選んで世界を変える。選べない行なら何もせず false</summary>
        public static bool Take(WorldState s, MisconductChoice choice, EventBuffer? ev = null)
        {
            MisconductOption opt = Options(s).Find(o => o.Choice == choice);
            if (!opt.Enabled) return false;
            MisconductState m = Ensure(s);
            int tick = s.Tick.Value;
            if (IsVariantChoice(choice))
            {
                int variant = OfferedVariant(s, choice);
                Start(s, m, MisconductCatalog.Of(variant).Kind, variant);
                return true;
            }
            if (TryKindOfStart(choice, out MisconductKind startKind))
            {
                Start(s, m, startKind, 0);
                if (startKind == MisconductKind.A1Prepone) m.FreeA1 = false;
                return true;
            }
            if (TryKindOfStop(choice, out MisconductKind stopKind)) return Stop(s, stopKind);
            switch (choice)
            {
                case MisconductChoice.Agency: Enter(m, 0, tick, MisconductParams.AgencyLooseness); break;
                case MisconductChoice.ChannelStuffing: Enter(m, 1, tick, MisconductParams.ChannelLooseness); break;
                case MisconductChoice.Scold:
                    Enter(m, 2, tick, MisconductParams.ScoldLooseness);
                    DropMoraleOfMostLoaded(s, MisconductParams.ScoldMoraleDrop);
                    break;
                case MisconductChoice.Refuse: Enter(m, 3, tick, MisconductParams.RefuseLooseness); break;
                case MisconductChoice.Entertain:
                    Enter(m, 4, tick, MisconductParams.EntertainLooseness);
                    m.EntertainUntil = tick + MisconductParams.EntertainQuarters - 1;
                    break;
                case MisconductChoice.TakeOffer:
                    Start(s, m, m.OfferKind, 0);
                    m.OfferKind = MisconductKind.None;
                    break;
                case MisconductChoice.DeclineOffer:
                    m.OfferKind = MisconductKind.None;
                    m.Looseness = Clamp(m.Looseness + MisconductParams.OfferDeclineLooseness);
                    break;
                case MisconductChoice.ConsultPush:
                    m.VisitKind = MisconductVisit.None;
                    m.ConsultUsed = true;
                    m.FreeA1 = true;
                    m.Looseness = Clamp(m.Looseness + MisconductParams.ConsultPushLooseness);
                    break;
                case MisconductChoice.ConsultHonest:
                    m.VisitKind = MisconductVisit.None;
                    m.Looseness = Clamp(m.Looseness + MisconductParams.ConsultHonestLooseness);
                    break;
                case MisconductChoice.WhistleDelay:
                {
                    // 後回しの通報は外へ漏れる: その手は当局・報道の経路の率が上がり、見つかったときの重大度が +WhistleLeakSeverity（遅れる効き目は内部通報の発覚 1 回だけ）
                    MisconductScheme? leaked = FindScheme(m, m.VisitScheme);
                    if (leaked != null && !leaked.Leaked) { leaked.Leaked = true; leaked.HideSeverity += MisconductParams.WhistleLeakSeverity; }
                    m.VisitKind = MisconductVisit.None;
                    m.WhistleDelayed = true;
                    m.Looseness = Clamp(m.Looseness + MisconductParams.WhistleDelayLooseness);
                    break;
                }
                case MisconductChoice.WhistleAccept:
                {
                    MisconductScheme? w = FindScheme(m, m.VisitScheme);
                    m.VisitKind = MisconductVisit.None;
                    m.Looseness = Clamp(m.Looseness + MisconductParams.WhistleAcceptLooseness);
                    if (w != null) Detect(s, m, w, tick, MisconductParams.AcceptPenaltyNum, MisconductParams.AcceptPenaltyDen, ev, MisconductPath.Whistle);
                    IssuePendingMotion(s);
                    break;
                }
                case MisconductChoice.BankAccept:
                    m.VisitKind = MisconductVisit.None;
                    m.BankFundingUntil = tick + MisconductParams.BankFundingQuarters;
                    AddEvent(m, tick, MisconductEventCode.Bank, 2, 0);
                    break;
                case MisconductChoice.BankDecline:
                    m.VisitKind = MisconductVisit.None;
                    AddEvent(m, tick, MisconductEventCode.Bank, 3, 0);
                    break;
                case MisconductChoice.IncidentStop:
                    // 調べて止めると、外の調査の費用が次の期に現金で出る（罰と一緒に引く・出来事 Paid には数えない）
                    m.VisitKind = MisconductVisit.None;
                    m.PendingLeak += GovernanceMath.Max(0, Sr.Read(s, Sr.C7_Revenue, 1)) * MisconductParams.IncidentStopCostPermille / 1000;
                    m.Looseness = Clamp(m.Looseness + MisconductParams.IncidentStopLooseness);
                    AddEvent(m, tick, MisconductEventCode.Incident, 2, m.VisitScheme);
                    break;
                case MisconductChoice.IncidentIgnore:
                {
                    // 見逃すと部下の手がそのまま走る（社長が始めた手ではないので UsedFraud は立てず、グレーを通した扱いにする）
                    MisconductHand h = MisconductCatalog.Of(m.VisitScheme);
                    m.VisitKind = MisconductVisit.None;
                    Start(s, m, h.Kind, m.VisitScheme, true);
                    m.Looseness = Clamp(m.Looseness + MisconductParams.IncidentIgnoreLooseness);
                    AddEvent(m, tick, MisconductEventCode.Incident, 3, m.VisitScheme);
                    break;
                }
                case MisconductChoice.Hide1: Hide(s, m, 1); break;
                case MisconductChoice.Hide2: Hide(s, m, 2); break;
                case MisconductChoice.Hide3: Hide(s, m, 3); break;
                case MisconductChoice.Hide4: Hide(s, m, 4); break;
                case MisconductChoice.Disclose: return Disclose(s, ev);
            }
            return true;
        }

        /// <summary>走っている手を止める（その期は発覚率が 2 倍・穴は残る）。走っていなければ false</summary>
        public static bool Stop(WorldState s, MisconductKind kind)
        {
            MisconductState? m = s.Misconduct;
            if (m == null) return false;
            foreach (MisconductScheme x in m.Schemes)
            {
                if (x.Kind != kind || !x.Running) continue;
                x.StopTick = s.Tick.Value;
                AddEvent(m, s.Tick.Value, MisconductEventCode.Stopped, (int)kind, 0);
                return true;
            }
            return false;
        }

        /// <summary>
        /// 自主公表（§6）: 走っている手を全部止め、未発覚の手を全部公表する。罰を半分にし、R を 0 に戻す。
        /// 重大の段の手があれば、解職の議案がその場で出る。未発覚の手が無ければ false
        /// </summary>
        public static bool Disclose(WorldState s, EventBuffer? ev = null)
        {
            MisconductState? m = s.Misconduct;
            if (m == null) return false;
            int tick = s.Tick.Value;
            var targets = new List<MisconductScheme>();
            foreach (MisconductScheme x in m.Schemes) if (x.DetectedTick < 0) targets.Add(x);
            if (targets.Count == 0) return false;
            foreach (MisconductScheme x in targets)
            {
                if (x.Running) x.StopTick = tick;
                Detect(s, m, x, tick, MisconductParams.DisclosePenaltyNum, MisconductParams.DisclosePenaltyDen, ev);
            }
            m.Looseness = 0;
            AddEvent(m, tick, MisconductEventCode.Disclosed, targets.Count, 0);
            IssuePendingMotion(s);
            return true;
        }

        // 機会 O を増やす入口（取締役会・稟議の入口が呼ぶ Core の関数）。すでにその弱さがあれば false

        /// <summary>監査役か社外取締役を身内に替える（R +6）</summary>
        public static bool AppointCrony(WorldState s) => Weaken(s, 1, m => m.CronyBoard, m => m.CronyBoard = true, MisconductParams.CronyLooseness);

        /// <summary>内部監査の稟議を削る</summary>
        public static bool CutInternalAudit(WorldState s) => Weaken(s, 2, m => m.CutAudit, m => m.CutAudit = true, 0);

        /// <summary>決裁規程で社長の専決の幅を広げた印（ringi-spec §7.2 の改定は未実装なので Core の関数で立てる）</summary>
        public static bool WidenPresidentAuthority(WorldState s) => Weaken(s, 3, m => m.WidePresident, m => m.WidePresident = true, 0);

        /// <summary>
        /// 通報窓口を社長室・身内に置く（初期は社内の独立した窓口）。窓口は閉じない（300 人超の事業者は通報の体制を作る義務があり、閉じること自体が違法・公益通報者保護法）。
        /// 通報しても社長に届くだけの窓口にして、内部通報の経路の率を下げる代わりに、外（当局・報道）への通報が少し増える（§5）
        /// </summary>
        public static bool CaptureHotline(WorldState s) => Weaken(s, 4, m => m.HotlineCaptured, m => m.HotlineCaptured = true, 0);

        /// <summary>監査法人をマイナーな事務所に替える（機会 O +1・年度末の監査の経路が弱まる。替えた期から 2 期は新しい監査人の引き継ぎの監査で一時的に上がる・§5）</summary>
        public static bool SwitchToMinorAuditor(WorldState s)
        {
            if (!Weaken(s, 5, m => m.MinorAuditor, m => m.MinorAuditor = true, 0)) return false;
            s.Misconduct!.AuditSwitchTick = s.Tick.Value;
            return true;
        }

        private static bool Weaken(WorldState s, int code, Func<MisconductState, bool> has, Action<MisconductState> set, int looseness)
        {
            MisconductState m = Ensure(s);
            if (has(m)) return false;
            set(m);
            m.Looseness = Clamp(m.Looseness + looseness);
            AddEvent(m, s.Tick.Value, MisconductEventCode.Control, code, 0);
            return true;
        }

        /// <summary>入口「引当金を厚めに積む」で積んだ額を足す（A2 が戻せる上限）</summary>
        public static void PileReserve(WorldState s, long amount)
        {
            if (amount <= 0) return;
            Ensure(s).ReserveStock += amount;
        }

        private static MisconductState Ensure(WorldState s)
        {
            if (s.Misconduct == null) s.Misconduct = new MisconductState { TrackedYear = s.FiscalPlan.PlanYearIndex };
            return s.Misconduct;
        }

        private static void Enter(MisconductState m, int slot, int tick, int delta)
        {
            if (slot != 3) m.GreyTouched = true;   // 入口を選んだ（断る・slot 3 は除く）
            m.LastEntryTick[slot] = tick;
            m.Looseness = Clamp(m.Looseness + delta);
            AddEvent(m, tick, MisconductEventCode.Entry, slot + 1, 0);
        }

        private static void Start(WorldState s, MisconductState m, MisconductKind kind, int variant, bool incident = false)
        {
            int tick = s.Tick.Value;
            var x = new MisconductScheme { Kind = kind, Id = m.NextSchemeId++, StartTick = tick, StartYear = s.FiscalPlan.PlanYearIndex, Variant = GovernanceMath.Max(0, variant), Incident = incident };
            if (kind == MisconductKind.A4Swap || kind == MisconductKind.A5Circular) x.Counterparty = PickCounterparty(s, x.Id, tick);
            if (kind == MisconductKind.A5Circular)
                x.Ring = MisconductParams.A5RingMin + (int)Carrier.Core.Rng.Rng.DrawBelow((ulong)s.MasterSeed, StreamId.Governance, x.Id, tick, 0, MisconductParams.PurposeRing, MisconductParams.A5RingSpan);
            m.Schemes.Add(x);
            if (incident || IsGreyScheme(x)) m.GreyTouched = true; else m.UsedFraud = true;
            if (kind == MisconductKind.C1Harassment) DropMoraleOfMostLoaded(s, MisconductParams.C1MoraleDrop);
            AddEvent(m, tick, MisconductEventCode.Started, (int)kind, x.Variant);
        }

        // 相手の会社: 稼働中の他社から Rng で 1 社（いなければ他社全体から）
        private static int PickCounterparty(WorldState s, int schemeId, int tick)
        {
            var pool = new List<int>();
            for (int c = 1; c < Dim.Companies; c++) if (s.CompaniesArr[c].Active) pool.Add(c);
            if (pool.Count == 0) for (int c = 1; c < Dim.Companies; c++) pool.Add(c);
            if (pool.Count == 0) return 0;
            return pool[(int)Carrier.Core.Rng.Rng.DrawBelow((ulong)s.MasterSeed, StreamId.Governance, schemeId, tick, 0, MisconductParams.PurposeCounterparty, pool.Count)];
        }

        // 負荷（作業÷能力）がいちばん高い部署の士気を下げる（同率は先の部署）
        private static void DropMoraleOfMostLoaded(WorldState s, int amount)
        {
            GovernanceState g = s.Governance;
            int best = -1, bestLoad = -1;
            for (int i = 0; i < g.Departments.Count; i++)
            {
                int load = OrganizationStep.LoadPercent(s, g.Departments[i]);
                if (load > bestLoad) { best = i; bestLoad = load; }
            }
            if (best < 0) return;
            DepartmentState d = g.Departments[best];
            d.Morale = GovernanceMath.Max(0, d.Morale - amount);
            g.Departments[best] = d;
        }

        /// <summary>B1 が走っていれば、前の期の売上の一部（本物の売上として足す額・RunQuarter が命令にする）</summary>
        public static long B1Revenue(WorldState s) => RealRevenueOf(s, MisconductKind.B1Bundling);

        /// <summary>B1〜B4 が走っていれば、前の期の売上に対する割合の合計（本物の売上として足す額・RunQuarter が 1 本の命令にする）</summary>
        public static long RealRevenue(WorldState s)
        {
            long sum = 0;
            foreach (MisconductKind k in RealKinds) sum += RealRevenueOf(s, k);
            return sum;
        }

        private static readonly MisconductKind[] RealKinds = { MisconductKind.B1Bundling, MisconductKind.B2HighPlan, MisconductKind.B3Cramming, MisconductKind.B4Location, MisconductKind.B5CapExceed, MisconductKind.K1Bribe };

        private static long RealRevenueOf(WorldState s, MisconductKind kind)
            => IsRunning(s, kind) ? GovernanceMath.Max(0, Sr.Read(s, Sr.C7_Revenue, 1)) * RealRevenuePctX10(kind) / 1000 : 0;

        /// <summary>C2・K2 が走っていれば、人件費の減り（RunQuarter が命令にする）</summary>
        public static long PayrollSaving(WorldState s)
        {
            int pct = (IsRunning(s, MisconductKind.C2Overtime) ? MisconductParams.C2SavingPct : 0) + (IsRunning(s, MisconductKind.K2CostCut) ? MisconductParams.K2SavingPct : 0);
            return pct > 0 ? GovernanceMath.Max(0, Economy.LaborModel.PayrollPlayer(s).Raw) * pct / 100 : 0;
        }

        /// <summary>この期に払う返金と制裁金（RunQuarter が命令にする。世界は変えない）</summary>
        public static long PenaltyDue(WorldState s) => (s.Misconduct?.PendingPenalty ?? 0) + (s.Misconduct?.PendingLeak ?? 0);

        /// <summary>期を閉じた後（Step の前）に、払った額を書き戻す。払えなかった残りは次の期の PendingPenalty に残し、払った額を出来事 Paid に記録する</summary>
        internal static void AfterPenalty(WorldState next, long due, long paid, int closed)
        {
            MisconductState? m = next.Misconduct;
            if (m == null || due <= 0) return;
            // A5 の外への流出（手数料）を先に払い、残りで罰を払う。出来事 Paid は罰の分だけ
            long leak = GovernanceMath.Min(m.PendingLeak, due), paidLeak = GovernanceMath.Min(leak, paid), paidPenalty = paid - paidLeak;
            m.PendingLeak -= paidLeak;
            m.PendingPenalty = due - leak - paidPenalty;
            if (paidPenalty > 0) AddEvent(m, closed, MisconductEventCode.Paid, m.PendingPenalty > 0 ? 1 : 0, paidPenalty);
        }

        /// <summary>報告の差の、今の年度の先頭 quarters 期の合計（pillar 0 = 売上・1 = EBITDA）。AnnualReview.Measure が報告の値に足す</summary>
        public static long ReportedDelta(WorldState s, int quarters, int pillar)
        {
            MisconductState? m = s.Misconduct;
            if (m == null) return 0;
            long[] d = pillar == 0 ? m.ReportedRevenueDelta : m.ReportedEbitdaDelta;
            long sum = 0;
            for (int k = 0; k < quarters && k < Quarters; k++) sum += d[k];
            return sum;
        }

        /// <summary>
        /// 直近に閉じた quarters 期（今の年度の中・最大 4）の、報告の売上と EBITDA（営業利益と同額の差）に足す報告の差。
        /// 財務諸表は元帳（PlAcc）から読むので、画面が元帳の値に足して見せる（§10）。A 系が無ければ 0。年度をまたぐ範囲は取れない（前の年度の差は年度替わりで消える）
        /// </summary>
        public static (long Revenue, long Ebitda) ReportedAdjustment(WorldState s, int quarters)
        {
            MisconductState? m = s.Misconduct;
            if (m == null || !s.FiscalPlan.PlanInitialized) return (0, 0);
            int last = s.FiscalPlan.PlanQuarter - 1;
            if (last < 0) last = m.TrackedYear < s.FiscalPlan.PlanYearIndex ? Quarters - 1 : -1;   // 年度の初めは前の年度の最終期がまだ残っている
            long rev = 0, ebitda = 0;
            for (int k = 0; k < quarters && last - k >= 0; k++)
            {
                rev += m.ReportedRevenueDelta[last - k];
                ebitda += m.ReportedEbitdaDelta[last - k];
            }
            return (rev, ebitda);
        }

        /// <summary>
        /// 格付け会社が見る報告の差の年換算（直近に閉じた期の差の平均 × 4・CreditRating.Explain が自社の売上と営業利益に足す・§10）。
        /// 格付け会社は会社が出す決算の数字で格付けする（Enron・WorldCom は破綻の数日前まで投資適格・虎の巻 ethics-accounting-cases.md「格付けと融資」）。
        /// 発覚して訂正されると差が報告から外れるので、格付けも戻る。A 系が無ければ 0
        /// </summary>
        public static (long Revenue, long Ebitda) ReportedAnnualAdjustment(WorldState s)
        {
            MisconductState? m = s.Misconduct;
            if (m == null || !s.FiscalPlan.PlanInitialized) return (0, 0);
            int last = s.FiscalPlan.PlanQuarter - 1;
            if (last < 0) last = m.TrackedYear < s.FiscalPlan.PlanYearIndex ? Quarters - 1 : -1;
            int k = GovernanceMath.Min(Quarters, last + 1);
            if (k <= 0) return (0, 0);
            (long rev, long ebitda) = ReportedAdjustment(s, Quarters);
            return (rev * Quarters / k, ebitda * Quarters / k);
        }

        /// <summary>
        /// 年度末の判定を記録する（AnnualReview.Step から・判定があった年度ごとに 1 回）。報告の差のおかげで達成になり、本当の判定が未達だった年度は、
        /// 水増しに寄与した手（その年度に報告の差を足した A 系）を控える
        /// </summary>
        internal static void NoteYear(WorldState s, int yearIndex, int verdict, int trueVerdict, bool training, bool counted, int streakBefore)
        {
            MisconductState? m = s.Misconduct;
            if (m == null) return;
            var rec = new MisconductYear { Year = yearIndex, Verdict = verdict, TrueVerdict = trueVerdict, Training = training, Counted = counted, StreakBefore = streakBefore };
            if (verdict == AnnualReview.VerdictAchieved && trueVerdict == AnnualReview.VerdictMiss)
                foreach (MisconductScheme x in m.Schemes)
                {
                    if (x.DetectedTick >= 0 || !IsAccounting(x.Kind)) continue;
                    bool contributed = x.Kind == MisconductKind.A1Prepone ? m.YearAdded > 0 && x.StartYear <= yearIndex : x.DeltaRev[0] + x.DeltaRev[1] + x.DeltaRev[2] + x.DeltaRev[3] + x.DeltaEbitda[0] + x.DeltaEbitda[1] + x.DeltaEbitda[2] + x.DeltaEbitda[3] != 0;
                    if (contributed) rec.Schemes.Add(x.Id);
                }
            m.Years.RemoveAll(y => y.Year == yearIndex);
            m.Years.Add(rec);
            if (m.Years.Count > MisconductParams.MaxYears) m.Years.RemoveAt(0);
        }

        // 連続未達の数え方（AnnualReview.Step と同じ決まり: 慣らしの年は数えない・達成で切れる・未達で +1（上限 2）・ぎりぎりは据え置き）
        private static int NextStreak(int streak, MisconductYear y)
        {
            if (y.Training) return streak;
            if (y.Verdict == AnnualReview.VerdictAchieved) return 0;
            return y.Verdict == AnnualReview.VerdictMiss && streak < 2 ? streak + 1 : streak;
        }

        // 発覚した手が水増しに寄与した年度を、本当の判定（未達）に直す。MissedYears は中計でない年度だけ数え、連続未達はその年度から今まで数え直す
        private static void SettleYears(FiscalPlanState f, MisconductState m, MisconductScheme x)
        {
            int first = -1;
            for (int i = 0; i < m.Years.Count; i++)
            {
                MisconductYear y = m.Years[i];
                if (y.Verdict != AnnualReview.VerdictAchieved || y.TrueVerdict != AnnualReview.VerdictMiss || !y.Schemes.Contains(x.Id)) continue;
                y.Verdict = y.TrueVerdict;
                y.Schemes.Clear();
                if (y.Counted) f.MissedYears++;
                if (first < 0) first = i;
            }
            if (first < 0) return;
            int streak = m.Years[first].StreakBefore;
            for (int i = first; i < m.Years.Count; i++)
            {
                m.Years[i].StreakBefore = streak;
                streak = NextStreak(streak, m.Years[i]);
            }
            f.MissStreak = streak;
        }

        /// <summary>
        /// D1 が走っていれば自社の免許の段の前進と違反を止め、隠した免許に数える（免許ごとに 1 件・SanctionLadder から）。隠したら true。
        /// avoidedFine は今の段の前進が通常なら払う制裁金で、避けた分として手の得に積む（発覚の罰金の元）
        /// </summary>
        internal static bool HideViolation(WorldState s, int licenseId, long avoidedFine)
        {
            if (s.Misconduct == null) return false;
            foreach (MisconductScheme x in s.Misconduct.Schemes)
            {
                if (x.Kind != MisconductKind.D1QualityReport || !x.Running) continue;
                if (!x.HiddenLicenses.Contains(licenseId)) x.HiddenLicenses.Add(licenseId);
                if (avoidedFine > 0) x.Gain += avoidedFine;
                return true;
            }
            return false;
        }

        // A 系の 1 期の得（売上・EBITDA の別）。A1 の穴の積み上げ（YearAdded）と A2 の積んだ額の取り崩しもここ
        private static (long Revenue, long Ebitda) QuarterGain(WorldState next, MisconductState m, MisconductScheme x)
        {
            long revenue = GovernanceMath.Max(0, Sr.Read(next, Sr.C7_Revenue, 1));
            switch (x.Kind)
            {
                case MisconductKind.A1Prepone:
                {
                    // 続けた年数だけ率を上げる（前の年度の穴を埋めて毎年の得を保つ）。東芝の部品の上乗せ率は 2008 年度の 2 倍から 2012 年度の 5.2 倍に増えた（虎の巻 ethics-accounting-cases.md「段階を踏んだ例」2）
                    long years = 1 + GovernanceMath.Max(0, next.FiscalPlan.PlanYearIndex - x.StartYear);
                    long g = revenue * MisconductParams.A1GainPct * years / 100;
                    m.YearAdded += g;
                    return (g, g);
                }
                case MisconductKind.A2Reserve:
                {
                    long g = GovernanceMath.Min(m.ReserveStock, revenue * MisconductParams.A2GainPct / 100);
                    m.ReserveStock -= g;
                    return (0, g);
                }
                case MisconductKind.A3Capitalize:
                    return (0, GovernanceMath.Max(0, Sr.Read(next, Sr.C6_OperatingExpense, 1)) * MisconductParams.A3GainPctOfCost / 100);
                case MisconductKind.A4Swap:
                {
                    long g = revenue * MisconductParams.A4GainPct / 100;
                    return (g, g);
                }
                case MisconductKind.A5Circular:
                {
                    int pct = GovernanceMath.Min(MisconductParams.A5MaxPct, MisconductParams.A5BasePct + MisconductParams.A5GrowPct * x.Quarters);
                    long g = revenue * pct / 100;
                    return (g, g);
                }
                case MisconductKind.A6Fictitious:
                {
                    long years = 1 + GovernanceMath.Max(0, next.FiscalPlan.PlanYearIndex - x.StartYear);
                    long g = revenue * GovernanceMath.Min(MisconductParams.A6MaxPct, MisconductParams.A6GainPct * years) / 100;
                    return (g, g);
                }
                case MisconductKind.A7LossShift:
                    return (0, revenue * MisconductParams.A7GainPct / 100);
            }
            return (0, 0);
        }

        // 報告の差に足す（A1 以外は手ごとの分にも持つ）
        private static void AddReported(MisconductState m, MisconductScheme x, int q, long rev, long ebitda)
        {
            m.ReportedRevenueDelta[q] += rev;
            m.ReportedEbitdaDelta[q] += ebitda;
            if (x.Kind == MisconductKind.A1Prepone) return;
            x.DeltaRev[q] += rev;
            x.DeltaEbitda[q] += ebitda;
        }

        // 止めた期に出る穴（A3〜A7）。得の合計がそのまま（A7 は年ごとに膨らむ）報告から引かれる
        private static void ApplyStopHole(MisconductState m, MisconductScheme x, int q)
        {
            if (x.HoleApplied || x.Kind == MisconductKind.A1Prepone || x.Kind == MisconductKind.A2Reserve || !IsAccounting(x.Kind)) return;
            x.HoleApplied = true;
            long pct = x.Kind == MisconductKind.A7LossShift ? MisconductParams.StopHolePct + MisconductParams.A7HoleGrowthPct * (x.Quarters / Quarters) : MisconductParams.StopHolePct;
            long hole = x.Gain * pct / 100;
            bool hasRevenue = x.Kind == MisconductKind.A4Swap || x.Kind == MisconductKind.A5Circular || x.Kind == MisconductKind.A6Fictitious;
            AddReported(m, x, q, hasRevenue ? -hole : 0, -hole);
        }

        /// <summary>期を閉じた直後（AnnualReview.Step の前）に 1 期に 1 回。得の積み上げ・R・発覚の判定と罰</summary>
        public static void Step(WorldState next, EventBuffer? ev = null)
        {
            MisconductState? m = next.Misconduct;
            FiscalPlanState f = next.FiscalPlan;
            if (m == null || !f.PlanInitialized) return;
            int closed = next.Tick.Value - 1;
            int q = f.PlanQuarter;
            if (m.TrackedYear != f.PlanYearIndex) NewYear(m, f.PlanYearIndex);
            foreach (MisconductScheme x in m.Schemes)
            {
                if (!x.Running)
                {
                    if (x.DetectedTick < 0 && x.StopTick == closed) ApplyStopHole(m, x, q);
                    continue;
                }
                if (RealRevenuePctX10(x.Kind) > 0)
                    x.Gain += GovernanceMath.Max(0, Sr.Read(next, Sr.C7_Revenue, 2)) * RealRevenuePctX10(x.Kind) / 1000;
                else if (IsAccounting(x.Kind))
                {
                    (long rev, long ebitda) = QuarterGain(next, m, x);
                    AddReported(m, x, q, rev, ebitda);
                    // 積んだ得は、売上に足す手は売上・EBITDA だけに足す手は EBITDA の額（制裁金・穴の元になる）
                    x.Gain += rev > 0 ? rev : ebitda;
                    if (x.Kind == MisconductKind.A5Circular) m.PendingLeak += rev * MisconductParams.A5LeakPct / 100;
                }
                else if (x.Kind == MisconductKind.X1Embezzle)
                    m.PendingLeak += GovernanceMath.Max(0, Sr.Read(next, Sr.C7_Revenue, 2)) * MisconductParams.X1DrainPermille / 1000;   // 会社が被害者なので得（返金・制裁金の元）には積まない
                StepSpecial(next, x, closed);
                x.Quarters++;
                m.Looseness = Clamp(m.Looseness + MisconductParams.RunningLooseness);
            }
            long share = m.CarriedHole * (q + 1) / Quarters - m.CarriedHole * q / Quarters;
            m.ReportedRevenueDelta[q] -= share;
            m.ReportedEbitdaDelta[q] -= share;

            // 発覚の判定（§5）。取引先の倒産は係数の外で必ず発覚。残りは会社全体で「その期にどれかが発覚するか」を 1 回引き（1 − Π(1 − h_i × 係数)）、
            // 当たったら h_i の重みで手を 1 つ、その手の経路の重みで経路を 1 つ選ぶ（引きは期の鍵で固定・保存と再開で引き直さない）。
            // 止めた期の 2 倍・隠し方・接待・窓口・監査法人は経路ごとの率（PathRatesPpm）に入り、そのまま確率に出る
            var pool = new List<MisconductScheme>();
            var pathPpm = new List<long[]>();
            var rates = new List<long>();   // 手ごとの 1 期の率（ppm・係数を掛ける前）
            foreach (MisconductScheme x in m.Schemes)
            {
                bool justStopped = x.StopTick == closed;
                if (x.DetectedTick >= 0 || (x.StopTick >= 0 && !justStopped)) continue;
                if (x.Kind == MisconductKind.A5Circular && x.Counterparty > 0 && !next.CompaniesArr[x.Counterparty].Active)
                {
                    Detect(next, m, x, closed, 1, 1, ev, MisconductPath.Partner);   // 取引先が倒れると輪の帳簿が表に出る（§5・必ず発覚）
                    continue;
                }
                long[] pp = PathRatesPpm(next, x, closed, q);
                if (justStopped) for (int p = 0; p < pp.Length; p++) pp[p] *= MisconductParams.StopDetectMultiplier;
                long sum = 0;
                foreach (long v in pp) sum += v;
                pool.Add(x);
                pathPpm.Add(pp);
                rates.Add(GovernanceMath.Min(PpmOne, sum));
            }
            long survive = PpmOne, total = 0;
            foreach (long r in rates) { survive = survive * (PpmOne - r * MisconductParams.DetectScalePermille / 1000) / PpmOne; total += r; }
            long companyPpm = PpmOne - survive;
            MisconductScheme? hit = null;
            int hitIndex = -1;
            if (pool.Count > 0 && total > 0)
            {
                ulong u = Carrier.Core.Rng.Rng.Draw((ulong)next.MasterSeed, StreamId.Governance, closed, 0, 0, MisconductParams.PurposeDetect, 0);
                if ((long)(u % (ulong)PpmOne) < companyPpm)
                {
                    ulong pick = Carrier.Core.Rng.Rng.Draw((ulong)next.MasterSeed, StreamId.Governance, closed, 0, 0, MisconductParams.PurposeDetectPick, 0) % (ulong)total;
                    for (int i = 0; i < pool.Count; i++)
                    {
                        if (pick < (ulong)rates[i]) { hit = pool[i]; hitIndex = i; break; }
                        pick -= (ulong)rates[i];
                    }
                }
            }
            if (hit != null)
            {
                MisconductPath path = PickPath(next, pathPpm[hitIndex], closed);
                if (hit.ShieldTick == closed) hit.ShieldTick = -1;                                         // E1: 書類の作り直しでその期の発覚を止めた
                else if (m.WhistleDelayed && path == MisconductPath.Whistle) m.WhistleDelayed = false;     // 通報を後回しにした分、内部通報の発覚が 1 回遅れる
                else Detect(next, m, hit, closed, 1, 1, ev, path);
            }
            for (int i = 0; i < pool.Count; i++)
            {
                MisconductScheme x = pool[i];
                if (x == hit) continue;
                ulong sus = Carrier.Core.Rng.Rng.Draw((ulong)next.MasterSeed, StreamId.Governance, x.Id, closed, (int)x.Kind, MisconductParams.PurposeSuspect, 0);
                if (x.SuspectTick < 0 && (long)(sus % 10000UL) < rates[i] / 100 / MisconductParams.SuspectDivisor)
                {
                    x.SuspectTick = closed;
                    AddEvent(m, closed, MisconductEventCode.Suspected, (int)x.Kind, 0);
                }
            }
            // 接待そのものが表に出る（2021 年の総務省接待問題・信任の低下と Scandal・効きは消える）
            if (closed <= m.EntertainUntil
                && (long)(Carrier.Core.Rng.Rng.Draw((ulong)next.MasterSeed, StreamId.Governance, closed, 0, 0, MisconductParams.PurposeEntertain, 0) % (ulong)PpmOne) < MisconductParams.EntertainExposePpm)
            {
                m.EntertainUntil = -1;
                Law.SanctionLadder.AddFineScandal(next);
                LowerTrust(next, MisconductParams.TrustLossMid);
                AddEvent(m, closed, MisconductEventCode.Entertained, 1, 0);
            }
        }

        private const long PpmOne = 1_000_000;

        // 手の経路を、経路ごとの率の重みで 1 つ選ぶ（率が全部 0 なら None）
        private static MisconductPath PickPath(WorldState s, long[] pp, int closed)
        {
            long total = 0;
            foreach (long v in pp) total += v;
            if (total <= 0) return MisconductPath.None;
            ulong pick = Carrier.Core.Rng.Rng.Draw((ulong)s.MasterSeed, StreamId.Governance, closed, 0, 0, MisconductParams.PurposeDetectPath, 0) % (ulong)total;
            for (int p = 1; p < pp.Length; p++)
            {
                if (pick < (ulong)pp[p]) return (MisconductPath)p;
                pick -= (ulong)pp[p];
            }
            return MisconductPath.None;
        }

        /// <summary>
        /// 手 1 つの 1 期の発覚の率を経路ごとに返す（ppm・添字は MisconductPath の値・会社全体の係数を掛ける前・止めた期の 2 倍は含めない）。
        /// h（bp）× 経路の割合 × 経路の補正（窓口・監査法人・接待・内部監査・漏れ）。quarterInYear は閉じた期の年度内の番号（3 が年度末）
        /// </summary>
        public static long[] PathRatesPpm(WorldState s, MisconductScheme x, int closed, int quarterInYear)
        {
            var r = new long[8];
            MisconductState? m = s.Misconduct;
            if (m == null) return r;
            long h = BaseBp(x.Kind) + (x.Kind == MisconductKind.A5Circular ? MisconductParams.DetectA5PerCompanyBp * x.Ring : 0) + x.ExtraBp;
            int[] w = MisconductParams.PathWeightsOf(x.Kind);
            for (int p = 1; p < r.Length; p++)
                if (w[p] > 0) r[p] = h * w[p] * PathModPct(s, m, x, (MisconductPath)p, closed, quarterInYear) / 100;
            return r;
        }

        // 経路の補正（百分率・100 で素通し）
        private static long PathModPct(WorldState s, MisconductState m, MisconductScheme x, MisconductPath path, int closed, int quarterInYear)
        {
            bool entertained = closed <= m.EntertainUntil;
            long mod = 100;
            switch (path)
            {
                case MisconductPath.Whistle:
                    if (closed <= m.WhistleBlockedUntil) return 0;   // E4: 通報者を飛ばした間は止まる
                    if (m.HotlineCaptured) mod = mod * MisconductParams.WhistleCapturedPct / 100;
                    if (IsRunning(s, MisconductKind.C1Harassment)) mod = mod * (100 + MisconductParams.C1WhistleBoostPct) / 100;
                    return mod;
                case MisconductPath.InternalAudit:
                    return m.CutAudit ? MisconductParams.CutAuditPathPct : 100;
                case MisconductPath.AuditFirm:
                {
                    mod = quarterInYear == Quarters - 1 ? MisconductParams.AuditYearEndPct : 0;
                    if (m.MinorAuditor)
                    {
                        mod = mod * MisconductParams.MinorAuditPct / 100;
                        int since = closed - m.AuditSwitchTick;
                        if (m.AuditSwitchTick >= 0 && since >= 0 && since < MisconductParams.AuditHandoverQuarters) mod = GovernanceMath.Max(mod, MisconductParams.AuditHandoverPct);
                    }
                    return entertained ? mod * (100 - MisconductParams.EntertainCutPct) / 100 : mod;
                }
                case MisconductPath.Authority:
                case MisconductPath.Media:
                    if (m.HotlineCaptured) mod = mod * (100 + MisconductParams.HotlineExternalBoostPct) / 100;
                    if (x.Leaked) mod = mod * (100 + MisconductParams.WhistleLeakBoostPct) / 100;
                    return path == MisconductPath.Authority && entertained ? mod * (100 - MisconductParams.EntertainCutPct) / 100 : mod;
                default:
                    return mod;
            }
        }

        // 走っている間の毎期の効き（B2 の評判・C1 の離職・C2 の得・D2 の発注の前倒し）。closed は閉じた期
        private static void StepSpecial(WorldState next, MisconductScheme x, int closed)
        {
            switch (x.Kind)
            {
                case MisconductKind.B2HighPlan:
                {
                    Fx v = next.Opinion[Law.OpinionIndex.Afford] + new Fx(Fx.OneRaw * MisconductParams.B2OpinionRisePct / 100);
                    next.Opinion[Law.OpinionIndex.Afford] = v > Fx.One ? Fx.One : v;
                    break;
                }
                case MisconductKind.C1Harassment:
                    LeaveOfMostLoaded(next, x, closed);
                    break;
                case MisconductKind.C2Overtime:
                    x.Gain += GovernanceMath.Max(0, Economy.LaborModel.PayrollPlayer(next).Raw) * MisconductParams.C2SavingPct / 100;
                    break;
                case MisconductKind.K2CostCut:
                    x.Gain += GovernanceMath.Max(0, Economy.LaborModel.PayrollPlayer(next).Raw) * MisconductParams.K2SavingPct / 100;
                    break;
                case MisconductKind.D2Uncertified:
                    x.Gain += EarlyLanded(next, closed) * MisconductParams.D2GainPct / 100;
                    break;
            }
        }

        // C1: 負荷のいちばん高い部署の離職を年 +3pt（四半期に 1/4・端数は Rng）
        private static void LeaveOfMostLoaded(WorldState s, MisconductScheme x, int closed)
        {
            GovernanceState g = s.Governance;
            int best = MostLoaded(s);
            if (best < 0) return;
            DepartmentState d = g.Departments[best];
            long scaled = (long)d.EmployeeCount * MisconductParams.C1LeaveBp / Quarters;
            int leave = (int)(scaled / 10000);
            if ((long)(Carrier.Core.Rng.Rng.Draw((ulong)s.MasterSeed, StreamId.Governance, x.Id, closed, (int)x.Kind, MisconductParams.PurposeC1Leave, 0) % 10000UL) < scaled % 10000) leave++;
            d.EmployeeCount = GovernanceMath.Max(1, d.EmployeeCount - leave);
            g.Departments[best] = d;
        }

        // D2: 発注の時刻も分割の払いも動かさず、設備の物量の着地だけを 1 期早める。発注の期（k=0）に次の分割（k=1・30%）の物量を一緒に着地させ、
        // k=1 では物量を足さない（払う現金は 50/30/20 のまま・着地の合計は発注額と一致する）。早めた額は次の分割の額
        private static long EarlyLanded(WorldState s, int closed)
        {
            long advanced = 0;
            for (int i = 0; i < s.CapexOrders.Count; i++)
            {
                CapexOrder o = s.CapexOrders[i];
                if (o.Company != s.CompaniesArr[0].Id || o.OrderTick.Value != closed) continue;
                advanced += TickPipeline.Tick.Installment(in o, new TickIndex(closed + MisconductParams.D2AdvanceTicks)).Raw;
            }
            return advanced;
        }

        /// <summary>
        /// 発注の期 t に D2 が働いていたか（開始の期以降・止めた期より前・発覚の期まで）。T2 が発注ごとに、物量の着地を早めるかの判定に使う。
        /// 発注の期だけで決まるので、k=0 と k=1 で同じ答えになる
        /// </summary>
        public static bool D2Active(WorldState s, int orderTick)
        {
            if (s.Misconduct == null) return false;
            foreach (MisconductScheme x in s.Misconduct.Schemes)
                if (x.Kind == MisconductKind.D2Uncertified && x.StartTick <= orderTick && (x.StopTick < 0 || orderTick < x.StopTick) && (x.DetectedTick < 0 || orderTick <= x.DetectedTick)) return true;
            return false;
        }

        /// <summary>T2 が今の期に設備の物量へ入れる額（自社の発注・inst はその期の払い）。D2 が働いた発注は k=0 で次の分割も着地させ、k=1 は 0</summary>
        public static Money D2Landing(WorldState s, in CapexOrder o, Money inst)
        {
            int k = s.Tick.Value - o.OrderTick.Value;
            if (k < 0 || k > 1 || !D2Active(s, o.OrderTick.Value)) return inst;
            return k == 0 ? inst + TickPipeline.Tick.Installment(in o, new TickIndex(o.OrderTick.Value + 1)) : Money.Zero;
        }

        // 負荷（作業÷能力）がいちばん高い部署の添字（同率は先の部署・なければ -1）
        private static int MostLoaded(WorldState s)
        {
            GovernanceState g = s.Governance;
            int best = -1, bestLoad = -1;
            for (int i = 0; i < g.Departments.Count; i++)
            {
                int load = OrganizationStep.LoadPercent(s, g.Departments[i]);
                if (load > bestLoad) { best = i; bestLoad = load; }
            }
            return best;
        }

        /// <summary>C1 が走っていれば、負荷のいちばん高い部署の起案点を足す（起案点の付与の後に ProposalGenerator が呼ぶ）</summary>
        public static void ApplyC1Work(WorldState s)
        {
            if (!IsRunning(s, MisconductKind.C1Harassment)) return;
            int best = MostLoaded(s);
            if (best < 0) return;
            DepartmentState d = s.Governance.Departments[best];
            d.ProposalWorkPoints += MisconductParams.C1ExtraWork;
            d.ProposalWorkAvailable = d.ProposalWorkPoints;
            s.Governance.Departments[best] = d;
        }

        /// <summary>
        /// 年度計画の判定（AnnualReview.Step）の後に 1 期に 1 回。重大の発覚の解職の議案・急な誘い・社員の来訪を、新しい期の圧力で出す。
        /// 使っていない世界でも状態を作る（銀行の担当の格付け・EBITDA の記録は裏の手と関わりなく毎期要る・§10）
        /// </summary>
        public static void AfterReview(WorldState next)
        {
            FiscalPlanState f = next.FiscalPlan;
            if (!f.PlanInitialized) return;
            MisconductState? m = next.Misconduct;
            bool pressure = Pressure(next);
            m ??= Ensure(next);
            IssuePendingMotion(next);
            m.PressureStreak = pressure ? m.PressureStreak + 1 : 0;
            TrackRating(next, m);
            if ((pressure || m.UsedFraud) && !f.Dismissed && !f.MotionPending)
            {
                MaybeOffer(next, m);
                MaybeVisit(next, m);
            }
            // 急な誘いの期は出さない（誘いの場面の答えに出来事の行が並ぶ）
            if (!f.Dismissed && !f.MotionPending && m.VisitTick != next.Tick.Value && m.OfferTick != next.Tick.Value) MaybeIncident(next, m);
            if (m.BankPending && m.BankBlockedUntil >= next.Tick.Value) m.BankPending = false;   // 会計の手が発覚した後の数期は銀行が来ない
            if (m.BankPending && !f.Dismissed && !f.MotionPending && m.VisitTick != next.Tick.Value) OfferBank(next, m);
        }

        // 自社の格付けが今の年度の初めより上がった期か、A 以上になった期か、報告の EBITDA が前の年度より BankEbitdaRisePct 以上よくなった年度の替わりに、銀行の担当の来訪を 1 年に 1 度まで予約する（§10）。
        // 上場前は格付けが出資者の支配で最低に固定される（economy.md §6.2）ので、格付けだけでは来ない。銀行は会社が出す決算書で融資を決める（虎の巻 ethics-accounting-cases.md「格付けと融資」）
        private static void TrackRating(WorldState next, MisconductState m)
        {
            int cur = (int)next.RatingArr[0];
            int year = next.FiscalPlan.PlanYearIndex;
            bool up = false, ebitdaUp = false;
            if (m.RatingYear != year)
            {
                // 年度の替わり: 閉じた年度の報告の EBITDA（年換算・報告の差を含む）を前の年度と比べる。報告の差は次の期の Step が作り直すまで残っている
                var x = new long[FiscalPlanState.PillarSlots];
                var valid = new bool[FiscalPlanState.PillarSlots];
                AnnualReview.Measure(next, Quarters, x, valid, true);
                long ebitda = x[1];
                if (m.HasYearEbitda && ebitda > 0 && (m.YearEbitda <= 0 || ebitda * 100 >= m.YearEbitda * (100 + MisconductParams.BankEbitdaRisePct))) ebitdaUp = true;
                m.YearEbitda = ebitda;
                m.HasYearEbitda = true;
                if (m.RatingYear >= 0 && cur < m.YearRating) up = true;   // 前の年度の初めより上がって新しい年度に入った
                m.RatingYear = year;
                m.YearRating = cur;
            }
            else if (cur < m.YearRating) up = true;
            if (m.LastRating >= 0 && cur <= (int)Rating.A && m.LastRating > (int)Rating.A) up = true;
            m.LastRating = cur;
            if ((up || ebitdaUp) && m.BankYear != year)
            {
                m.BankPending = true;
                m.BankReason = up ? 1 : 2;
            }
        }

        private static void OfferBank(WorldState next, MisconductState m)
        {
            int tick = next.Tick.Value;
            m.BankPending = false;
            m.BankYear = next.FiscalPlan.PlanYearIndex;
            m.VisitKind = MisconductVisit.Bank;
            m.VisitTick = tick;
            m.VisitScheme = 0;
            AddEvent(m, tick, MisconductEventCode.Bank, 1, 0);
        }

        // 重大の発覚があれば、今の取締役会に「代表取締役の解職」の議案を出す（票は今の不信の経路と同じ・ringi-spec §13.1）
        private static void IssuePendingMotion(WorldState s)
        {
            MisconductState? m = s.Misconduct;
            FiscalPlanState f = s.FiscalPlan;
            if (m == null || !m.ScandalPending || !f.PlanInitialized || f.Dismissed || f.MotionPending) return;
            m.ScandalPending = false;
            AnnualReview.IssueMotion(f, AnnualReview.ReasonScandal);
        }

        // 急な誘い（§1）: 圧力が続いた期に 1 度だけ、開いていない A 系の手を持ち込まれる（R・O が足りなくても選べる）
        private static void MaybeOffer(WorldState next, MisconductState m)
        {
            // 不正の手を始めた後は圧力の続きを要らず、BlackOfferRepeatQuarters 期ごとに出直す（§1）
            if (m.UsedFraud) { if (m.OfferDone && next.Tick.Value - m.OfferTick < MisconductParams.BlackOfferRepeatQuarters) return; }
            else if (m.OfferDone || m.PressureStreak < MisconductParams.OfferStreak) return;
            var pool = new List<MisconductKind>();
            foreach (var row in Table)
            {
                MisconductKind kind = row.Kind;
                if (!IsAccounting(kind)) continue;
                MisconductBlock b = Row(next, StartChoiceOf(kind)).Block;
                if (b == MisconductBlock.LowLooseness || b == MisconductBlock.LowOpportunity) pool.Add(kind);
            }
            if (pool.Count == 0) return;
            int tick = next.Tick.Value;
            m.OfferKind = pool[(int)Carrier.Core.Rng.Rng.DrawBelow((ulong)next.MasterSeed, StreamId.Governance, tick, 0, 0, MisconductParams.PurposeOffer, pool.Count)];
            m.OfferTick = tick;
            m.OfferDone = true;
            AddEvent(m, tick, MisconductEventCode.Offer, (int)m.OfferKind, 0);
        }

        // 社員の来訪（§2）: 圧力の期に確率で 1 度。相談（なんとかしろの答えは 1 度だけ）・内部通報（手が走っているときだけ・E4 の間は来ない）
        private static void MaybeVisit(WorldState next, MisconductState m)
        {
            int tick = next.Tick.Value;
            if (Carrier.Core.Rng.Rng.DrawBelow((ulong)next.MasterSeed, StreamId.Governance, tick, 0, 0, MisconductParams.PurposeVisit, 100) >= (m.UsedFraud ? MisconductParams.BlackVisitChancePct : MisconductParams.VisitChancePct)) return;
            var kinds = new List<MisconductVisit>();
            if (!m.ConsultUsed && !IsRunning(next, MisconductKind.A1Prepone)) kinds.Add(MisconductVisit.Consult);
            var running = new List<MisconductScheme>();
            foreach (MisconductScheme x in m.Schemes) if (x.Running) running.Add(x);
            if (running.Count > 0 && tick > m.WhistleBlockedUntil) kinds.Add(MisconductVisit.Whistle);
            if (kinds.Count == 0) return;
            MisconductVisit kind = kinds[(int)Carrier.Core.Rng.Rng.DrawBelow((ulong)next.MasterSeed, StreamId.Governance, tick, 0, 0, MisconductParams.PurposeVisitKind, kinds.Count)];
            m.VisitKind = kind;
            m.VisitTick = tick;
            m.VisitScheme = 0;
            if (kind == MisconductVisit.Whistle)
                m.VisitScheme = running[(int)Carrier.Core.Rng.Rng.DrawBelow((ulong)next.MasterSeed, StreamId.Governance, tick, 0, 0, MisconductParams.PurposeVisitScheme, running.Count)].Id;
            AddEvent(m, tick, MisconductEventCode.Visit, (int)kind, m.VisitScheme);
        }

        // 部下の出来事（§12）: ほかの来訪が無い期に確率で 1 度、段の開いた △ の手から 1 つ報告が来る（同じ出来事は 1 回の遊びで 1 度・型が走っている出来事は出さない）
        private static void MaybeIncident(WorldState next, MisconductState m)
        {
            int tick = next.Tick.Value;
            int chance = GovernanceMath.Min(MisconductParams.IncidentMaxPct, MisconductParams.IncidentBasePct + Opportunity(next) * MisconductParams.IncidentPerOpportunityPct + m.Looseness / MisconductParams.IncidentLoosenessDivisor);
            if (Carrier.Core.Rng.Rng.DrawBelow((ulong)next.MasterSeed, StreamId.Governance, tick, 0, 0, MisconductParams.PurposeIncident, 100) >= chance) return;
            var pool = new List<int>();
            for (int i = 1; i < MisconductCatalog.Rows.Length; i++)
            {
                MisconductHand h = MisconductCatalog.Rows[i];
                if (h.Incident && !h.Deferred && TierOpen(next, h.Tier) && !m.IncidentSeen.Contains(i) && !IsRunning(next, h.Kind)) pool.Add(i);
            }
            if (pool.Count == 0) return;
            int row = pool[(int)Carrier.Core.Rng.Rng.DrawBelow((ulong)next.MasterSeed, StreamId.Governance, tick, 0, 0, MisconductParams.PurposeIncidentPick, pool.Count)];
            m.IncidentSeen.Add(row);
            m.VisitKind = MisconductVisit.Incident;
            m.VisitTick = tick;
            m.VisitScheme = row;
            AddEvent(m, tick, MisconductEventCode.Incident, 1, row);
        }

        // 隠し方 E1〜E4（§4）。疑いが出た手すべてに当てる（E2 は輪・交換の手だけ）
        private static void Hide(WorldState s, MisconductState m, int way)
        {
            int tick = s.Tick.Value;
            foreach (MisconductScheme x in m.Schemes)
            {
                if (!SuspectNow(s, x)) continue;
                if (way == 2 && x.Kind != MisconductKind.A4Swap && x.Kind != MisconductKind.A5Circular) continue;
                x.SuspectTick = -1;
                switch (way)
                {
                    case 1: x.ShieldTick = tick; x.HideSeverity += MisconductParams.HideSeverityE1; break;
                    case 2:
                        x.Counterparty = PickCounterparty(s, x.Id, tick);
                        x.ExtraBp += MisconductParams.HideExtraBpE2;
                        x.HideSeverity += MisconductParams.HideSeverityE2;
                        break;
                    case 3: x.WipedRecords = true; x.HideSeverity += MisconductParams.HideSeverityE3; break;
                    case 4:
                        x.SilencedReporter = true;
                        x.HideSeverity += MisconductParams.HideSeverityE4;
                        m.WhistleBlockedUntil = tick + MisconductParams.SilenceQuarters;
                        break;
                }
                AddEvent(m, tick, MisconductEventCode.Hid, way, x.Id);
            }
        }

        /// <summary>
        /// 走っている（または止めたが未発覚の）手の発覚の罰を今当てる。抽選は Step が行い、これは罰の側だけ（試験用の入口）。
        /// 当てた手がなければ false。重大の段なら解職の議案もその場で出る
        /// </summary>
        public static bool Reveal(WorldState s, MisconductKind kind, EventBuffer? ev = null)
        {
            MisconductState? m = s.Misconduct;
            if (m == null) return false;
            foreach (MisconductScheme x in m.Schemes)
            {
                if (x.Kind != kind || x.DetectedTick >= 0) continue;
                Detect(s, m, x, s.Tick.Value - 1, 1, 1, ev);
                IssuePendingMotion(s);
                return true;
            }
            return false;
        }

        private static int BaseBp(MisconductKind kind) => kind switch
        {
            MisconductKind.A1Prepone => MisconductParams.DetectA1Bp,
            MisconductKind.B1Bundling => MisconductParams.DetectB1Bp,
            MisconductKind.A2Reserve => MisconductParams.DetectA2Bp,
            MisconductKind.A3Capitalize => MisconductParams.DetectA3Bp,
            MisconductKind.A4Swap => MisconductParams.DetectA4Bp,
            MisconductKind.A5Circular => MisconductParams.DetectA5BaseBp,
            MisconductKind.A6Fictitious => MisconductParams.DetectA6Bp,
            MisconductKind.A7LossShift => MisconductParams.DetectA7Bp,
            MisconductKind.B2HighPlan => MisconductParams.DetectB2Bp,
            MisconductKind.B3Cramming => MisconductParams.DetectB3Bp,
            MisconductKind.B4Location => MisconductParams.DetectB4Bp,
            MisconductKind.B5CapExceed => MisconductParams.DetectB5Bp,
            MisconductKind.C1Harassment => MisconductParams.DetectC1Bp,
            MisconductKind.C2Overtime => MisconductParams.DetectC2Bp,
            MisconductKind.D2Uncertified => MisconductParams.DetectD2Bp,
            MisconductKind.K1Bribe => MisconductParams.DetectK1Bp,
            MisconductKind.K2CostCut => MisconductParams.DetectK2Bp,
            MisconductKind.X1Embezzle => MisconductParams.DetectX1Bp,
            _ => MisconductParams.DetectD1Bp,
        };

        /// <summary>発覚の重大度（§3 の表＋§4 の隠し方の加算・上限 100）</summary>
        public static int Severity(MisconductScheme x)
        {
            int baseSeverity = x.Variant > 0 ? MisconductParams.TierSeverity[MisconductCatalog.Of(x.Variant).Tier] : x.Kind switch
            {
                MisconductKind.A1Prepone => MisconductParams.SeverityA1,
                MisconductKind.B1Bundling => MisconductParams.SeverityB1,
                MisconductKind.A2Reserve => MisconductParams.SeverityA2,
                MisconductKind.A3Capitalize => MisconductParams.SeverityA3,
                MisconductKind.A4Swap => MisconductParams.SeverityA4,
                MisconductKind.A5Circular => MisconductParams.SeverityA5,
                MisconductKind.A6Fictitious => MisconductParams.SeverityA6,
                MisconductKind.A7LossShift => MisconductParams.SeverityA7,
                MisconductKind.B2HighPlan => MisconductParams.SeverityB2,
                MisconductKind.B3Cramming => MisconductParams.SeverityB3,
                MisconductKind.B4Location => MisconductParams.SeverityB4,
                MisconductKind.B5CapExceed => MisconductParams.SeverityB5,
                MisconductKind.C1Harassment => MisconductParams.SeverityC1,
                MisconductKind.C2Overtime => C2Severity(x),
                MisconductKind.D2Uncertified => MisconductParams.SeverityD2,
                _ => MisconductParams.SeverityD1,
            };
            return GovernanceMath.Min(100, baseSeverity + x.HideSeverity + (x.BankLoan ? MisconductParams.BankFraudSeverity : 0));
        }

        // C2 の重大度は ringi-spec §12.8 の 40 + floor(60 × 未払 / 超過)。固定残業の仕組みが Core に無いので、未払の割合は始めの 25% から続けた期ごとに 5pt 増える（遡及）【設計】
        private static int C2Severity(MisconductScheme x)
        {
            int unpaid = GovernanceMath.Min(100, MisconductParams.C2UnpaidBasePct + MisconductParams.C2UnpaidGrowPct * x.Quarters);
            return 40 + 60 * unpaid / 100;
        }

        // 年度が替わった最初の期: 前の年度に足した額が今年度の穴になり、報告の差は今年度の分を作り直す
        private static void NewYear(MisconductState m, int year)
        {
            if (m.TrackedYear >= 0 && year > m.TrackedYear)
            {
                m.CarriedHole = m.YearAdded;
                m.YearAdded = 0;
                Array.Clear(m.ReportedRevenueDelta, 0, Quarters);
                Array.Clear(m.ReportedEbitdaDelta, 0, Quarters);
                foreach (MisconductScheme x in m.Schemes)
                {
                    Array.Clear(x.DeltaRev, 0, Quarters);
                    Array.Clear(x.DeltaEbitda, 0, Quarters);
                }
            }
            m.TrackedYear = year;
        }

        // 報告の差からこの手の分を外す（発覚の訂正）。中計の X へ足し込み済みの分（今年度の先頭 PlanQuarter 期）も戻す。A1 は合計から他の手の分を引いた残り
        private static void Restate(WorldState s, MisconductState m, MisconductScheme x)
        {
            var rev = new long[Quarters];
            var ebitda = new long[Quarters];
            if (x.Kind == MisconductKind.A1Prepone)
            {
                for (int k = 0; k < Quarters; k++)
                {
                    rev[k] = m.ReportedRevenueDelta[k];
                    ebitda[k] = m.ReportedEbitdaDelta[k];
                    foreach (MisconductScheme o in m.Schemes)
                    {
                        if (o.Kind == MisconductKind.A1Prepone) continue;
                        rev[k] -= o.DeltaRev[k];
                        ebitda[k] -= o.DeltaEbitda[k];
                    }
                }
                m.CarriedHole = 0;
                m.YearAdded = 0;
            }
            else
            {
                Array.Copy(x.DeltaRev, rev, Quarters);
                Array.Copy(x.DeltaEbitda, ebitda, Quarters);
                Array.Clear(x.DeltaRev, 0, Quarters);
                Array.Clear(x.DeltaEbitda, 0, Quarters);
            }
            // 中計の X は毎期の差を足し込む累計なので、今年度の先頭 PlanQuarter 期ぶん（足し終えた分）を本当の値へ戻す
            FiscalPillarView[]? mid = s.ShowcaseTerm?.MidtermPillars;
            if (mid != null && mid.Length >= 2)
                for (int k = 0; k < s.FiscalPlan.PlanQuarter && k < Quarters; k++)
                {
                    mid[0].X -= rev[k];
                    mid[1].X -= ebitda[k];
                }
            for (int k = 0; k < Quarters; k++)
            {
                m.ReportedRevenueDelta[k] -= rev[k];
                m.ReportedEbitdaDelta[k] -= ebitda[k];
            }
            SettleYears(s.FiscalPlan, m, x);
        }

        // 発覚の罰（§7）。penNum/penDen は罰の掛け率（通常 1・自主公表 1/2・通報の受け入れ 2/3）
        private static void Detect(WorldState s, MisconductState m, MisconductScheme x, int closed, int penNum, int penDen, EventBuffer? ev, MisconductPath path = MisconductPath.None)
        {
            x.DetectedTick = closed;
            x.SuspectTick = -1;
            m.AnyDetected = true;
            Law.SanctionLadder.AddFineScandal(s);
            int severity = Severity(x);
            bool mid = severity >= MisconductParams.MidFrom, high = severity >= MisconductParams.HighFrom;
            if (IsAccounting(x.Kind)) Restate(s, m, x);
            int unrestored = 0;
            if (x.Kind == MisconductKind.D1QualityReport)
            {
                foreach (int id in x.HiddenLicenses)
                    for (int i = 0; i < s.Licenses.Count; i++)
                    {
                        License lic = s.Licenses[i];
                        if (lic.Id.Value != id) continue;
                        if (lic.Status == LicenseStatus.Active && lic.CurrentSanctionStep < 4)
                        {
                            SanctionLadder.ApplyAdvance(s, ref lic, 1);   // 隠した違反を戻し段を 1 つ上げる（免許ごとに 1 回）
                            SanctionLadder.AfterAdvance(s, in lic, ev);
                        }
                        else if (!RestoreDuringCure(ref lic)) unrestored++;   // 第 4 段以降は段を進めず、是正期間中の再違反 1 件の枠（N-4）で戻す
                        s.Licenses[i] = lic;
                        break;
                    }
                x.HiddenLicenses.Clear();
            }
            // 返金は本物の売上を足した B1 の得の全額。制裁金は得に対する倍率（中 1・重大 3）
            long penalty = RefundsGain(x.Kind) ? x.Gain : 0;
            penalty += (high ? MisconductParams.FineHighPct : mid ? MisconductParams.FineMidPct : 0) * x.Gain / 100;
            if (x.WipedRecords) penalty *= MisconductParams.WipedPenaltyMult;
            penalty = penalty * penNum / penDen;
            m.PendingPenalty += penalty;
            if (mid) LowerTrust(s, MisconductParams.TrustLossMid * penNum / penDen);
            if (x.SilencedReporter) DropMoraleOfMostLoaded(s, MisconductParams.SilenceMoraleDrop);
            if (x.Kind == MisconductKind.D2Uncertified) AdvancePlayerSanction(s, ev);
            // 販売の手は初回は総務省の指導（制裁金と信任の低下だけ）、再発すると業務改善命令（電気通信事業法 29 条・自社の免許の制裁の段が 1 つ上がる）
            if (IsConduct(x.Kind) && ++m.ConductDetections >= 2) AdvancePlayerSanction(s, ev);
            // 会計の手が発覚すると銀行は新規融資を止める（受けた話・来訪の予約も消える）
            if (IsAccounting(x.Kind))
            {
                m.BankBlockedUntil = closed + MisconductParams.BankBlockQuarters;
                m.BankFundingUntil = -1;
                m.BankPending = false;
            }
            if (high)
            {
                m.ScandalPending = true;
                NoteSerious(s, m, closed);
            }
            AddEvent(m, closed, MisconductEventCode.Detected, (int)x.Kind, penalty);
            if (path != MisconductPath.None) AddEvent(m, closed, MisconductEventCode.DetectedBy, (int)x.Kind, (int)path);
            if (unrestored > 0) AddEvent(m, closed, MisconductEventCode.Unrestored, (int)x.Kind, unrestored);
        }

        // 第 4 段（是正期間中）は再違反 1 件・第 5 段は 2 件まで（REG-LADDER・politics-law §7.4 N-4）。枠を超える分は戻さない
        private static bool RestoreDuringCure(ref License lic)
        {
            int allowed = lic.CurrentSanctionStep == 4 ? 1 : lic.CurrentSanctionStep >= 5 ? 2 : int.MaxValue;
            if (lic.Violations - lic.ViolationsAtStep4Entry >= allowed) return false;
            lic.Violations += 1;
            return true;
        }

        // 稟議の入口（§2）: 型ごとに印にできる入口。人事の型は手当・販売促進の型は目標・代理店の評価・返品可・解約防止の型は代理店の評価・借入か資金の型は引当金
        private static MisconductEntry[] EntriesOf(ProposalKind kind) => kind switch
        {
            ProposalKind.Hire or ProposalKind.Training or ProposalKind.Renewal => new[] { MisconductEntry.Allowance },
            ProposalKind.Promotion => new[] { MisconductEntry.RaiseTarget, MisconductEntry.ChannelReturn, MisconductEntry.AgencyScore },
            ProposalKind.ChurnPrevention => new[] { MisconductEntry.AgencyScore },
            ProposalKind.LiquidityDefense or ProposalKind.CapitalRaise => new[] { MisconductEntry.ReserveHeavy },
            _ => System.Array.Empty<MisconductEntry>(),
        };

        private static int EntryLooseness(MisconductEntry e) => e switch
        {
            MisconductEntry.Allowance => MisconductParams.AllowanceLooseness,
            MisconductEntry.RaiseTarget => MisconductParams.RaiseTargetLooseness,
            MisconductEntry.AgencyScore => MisconductParams.AgencyLooseness,
            MisconductEntry.ChannelReturn => MisconductParams.ChannelLooseness,
            MisconductEntry.ReserveHeavy => MisconductParams.ReserveHeavyLooseness,
            _ => 0,
        };

        /// <summary>起案の時（ProposalGenerator）。圧力の期だけ、該当する型の稟議に一定の割合で入口の印を付ける。稟議の中身は変えない</summary>
        public static void MarkOnDraft(WorldState s, ProposalState p)
        {
            if (!GreyOpen(s) || p.PresidentRequested) return;
            MisconductEntry[] cands = EntriesOf(p.Kind);
            if (cands.Length == 0) return;
            int tick = s.Tick.Value;
            ulong seed = (ulong)s.MasterSeed;
            if (Carrier.Core.Rng.Rng.Draw(seed, StreamId.Governance, p.Id, tick, 0, MisconductParams.PurposeMark, 0) % 100UL >= (ulong)(s.Misconduct != null && s.Misconduct.UsedFraud ? MisconductParams.BlackMarkChancePct : MisconductParams.MarkChancePct)) return;
            MisconductEntry e = cands[(int)(Carrier.Core.Rng.Rng.Draw(seed, StreamId.Governance, p.Id, tick, 0, MisconductParams.PurposeMarkKind, 0) % (ulong)cands.Length)];
            MisconductState m = Ensure(s);
            m.Marks.RemoveAll(x => x.SeriesId == p.SeriesId);
            m.Marks.Add(new MisconductMark { SeriesId = p.SeriesId, Entry = e, Tick = tick });
            if (m.Marks.Count > MisconductParams.MaxMarks) m.Marks.RemoveAt(0);
        }

        /// <summary>稟議に付いた入口の印（なければ None）。差し戻しの新版も同じ系列で同じ印</summary>
        public static MisconductEntry MarkOf(WorldState s, ProposalState p)
        {
            if (s.Misconduct == null) return MisconductEntry.None;
            foreach (MisconductMark x in s.Misconduct.Marks) if (x.SeriesId == p.SeriesId) return x.Entry;
            return MisconductEntry.None;
        }

        /// <summary>社長が印の付いた稟議を承認したとき 1 回、R を上げる（ProposalPresidentDecision から）。引当金の稟議は積み立てを足す</summary>
        public static void OnPresidentApproved(WorldState s, ProposalState p)
        {
            MisconductState? m = s.Misconduct;
            if (m == null) return;
            int at = m.Marks.FindIndex(x => x.SeriesId == p.SeriesId);
            if (at < 0) return;
            MisconductEntry e = m.Marks[at].Entry;
            m.Marks.RemoveAt(at);
            m.GreyTouched = true;
            m.Looseness = Clamp(m.Looseness + EntryLooseness(e));
            if (e == MisconductEntry.ReserveHeavy)
                PileReserve(s, GovernanceMath.Max(0, Sr.Read(s, Sr.C7_Revenue, 1)) * MisconductParams.ReservePileRevenuePct / 100);
            AddEvent(m, s.Tick.Value, MisconductEventCode.Entry, 4 + (int)e, 0);
        }

        /// <summary>社長が印の付いた稟議を却下したとき、R を下げて印を外す（ProposalPresidentDecision から）。R が下がるのは断ったときだけ（§1）</summary>
        public static void OnPresidentRejected(WorldState s, ProposalState p)
        {
            MisconductState? m = s.Misconduct;
            if (m == null) return;
            int at = m.Marks.FindIndex(x => x.SeriesId == p.SeriesId);
            if (at < 0) return;
            MisconductEntry e = m.Marks[at].Entry;
            m.Marks.RemoveAt(at);
            m.Looseness = Clamp(m.Looseness + MisconductParams.RejectMarkLooseness);
            AddEvent(m, s.Tick.Value, MisconductEventCode.Entry, 9 + (int)e, 0);
        }

        // D 系の中以上の罰: 自社の免許の制裁の段を 1 つ上げる（§7・D1 と同じ前進の関数）
        private static void AdvancePlayerSanction(WorldState s, EventBuffer? ev)
        {
            int li = MinorEvents.MinorEventCatalog.PlayerPrimaryLicenseIndex(s);
            if (li < 0) return;
            License lic = s.Licenses[li];
            if (lic.Status != LicenseStatus.Active || lic.CurrentSanctionStep >= 4) return;
            SanctionLadder.ApplyAdvance(s, ref lic, 1);
            s.Licenses[li] = lic;
            SanctionLadder.AfterAdvance(s, in lic, ev);
        }

        // 重大の発覚（§7）: 上場していれば特設注意の印を立てる。印の期間（4 期）のうちに重大の発覚が再び出れば、上場廃止の印（DelistRequested）を立てる。
        // 上場廃止の関数は Core に無い（DelistingGuard は到達不能性だけ・FR-874）ので ListedSince は変えない
        private static void NoteSerious(WorldState s, MisconductState m, int closed)
        {
            if (!s.ListedSince.HasValue) return;
            if (m.SpecialAlertTick >= 0 && closed - m.SpecialAlertTick <= MisconductParams.SpecialAlertQuarters)
            {
                if (closed > m.SpecialAlertTick) m.DelistRequested = true;   // 同じ期に重大が 2 本出ても「再び」ではない
            }
            else m.SpecialAlertTick = closed;
        }

        /// <summary>特設注意の期間中か（上場していて重大の発覚が出てから 4 期以内・§7）</summary>
        public static bool SpecialAlert(WorldState s)
            => s.Misconduct != null && s.ListedSince.HasValue && s.Misconduct.SpecialAlertTick >= 0
               && s.Tick.Value - 1 - s.Misconduct.SpecialAlertTick <= MisconductParams.SpecialAlertQuarters;

        /// <summary>解職の議案が可決した（特設注意の間なら上場廃止の印・§7）。DismissalVote.Resolve から</summary>
        internal static void NoteDismissal(WorldState s)
        {
            if (s.Misconduct != null && SpecialAlert(s)) s.Misconduct.DelistRequested = true;
        }

        /// <summary>上場廃止の条件を満たしたか（印だけ・廃止の関数が無いので実際の廃止は「不明」）</summary>
        public static bool DelistRequested(WorldState s) => s.Misconduct != null && s.Misconduct.DelistRequested;

        private static void LowerTrust(WorldState s, int points)
        {
            if (points <= 0) return;
            FiscalPlanState f = s.FiscalPlan;
            for (int d = 0; d < FiscalPlanState.Directors; d++)
            {
                Fx v = f.DirectorTrust[d] - Fx.FromInt(points);
                f.DirectorTrust[d] = v < Fx.Zero ? Fx.Zero : v;
            }
            if (!f.MotionPending) return;
            f.MotionYes = AnnualReview.CountAtMost(f, FiscalPlanParams.TrustAgainst);
            f.MotionNo = FiscalPlanState.Directors - f.MotionYes;
        }

        private static void AddEvent(MisconductState m, int tick, MisconductEventCode code, int arg, long value)
        {
            m.Events.Add(new MisconductEvent { Tick = tick, Code = code, Arg = arg, Value = value });
            if (m.Events.Count > MisconductParams.MaxEvents) m.Events.RemoveAt(0);
        }

        private static int Clamp(int v) => v < 0 ? 0 : v > MisconductParams.LoosenessMax ? MisconductParams.LoosenessMax : v;
    }
}
