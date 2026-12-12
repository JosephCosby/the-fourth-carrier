using System;
using Carrier.Core.Ledger;
using Carrier.Core.Model;

namespace Carrier.Core.Economy
{
    /// <summary>CF 三区分（#31 cf_acc の第 2 添字）。</summary>
    public static class CfSectionId
    {
        public const int Operating = 0;
        public const int Investing = 1;
        public const int Financing = 2;
        public const int Count = 3;
    }

    /// <summary>経路の所管（contracts/cash-paths §1.9 ＝ 31 §8.2）。</summary>
    public enum PathDomain
    {
        /// <summary>domains/economy/*（本業）。**M2 の担当範囲**。</summary>
        Economy = 0,
        /// <summary>domains/capital-market/*（M4）。</summary>
        CapitalMarket = 1,
        /// <summary>domains/politics-law/*（M3）。</summary>
        PoliticsLaw = 2,
        Unassigned = 3,
    }

    public static class CashPaths
    {
        /// <summary>18 経路 ＋ XFER の宣言順（表の順序＝検査の順序。列挙型の反復は行わない）。</summary>
        public static readonly FsCode[] All = new FsCode[]
        {
            FsCode.F1, FsCode.F2, FsCode.F3, FsCode.F4, FsCode.F5, FsCode.F6, FsCode.F7,
            FsCode.S1, FsCode.S2, FsCode.S3, FsCode.S4, FsCode.S5, FsCode.S6,
            FsCode.S7, FsCode.S8, FsCode.S9, FsCode.S10, FsCode.S11,
            FsCode.XFER,
        };

        /// <summary>F1..F7・S1..S11・XFER → 0..18。</summary>
        public static int Index(FsCode fs)
        {
            for (int i = 0; i < All.Length; i++) if (All[i] == fs) return i;
            throw new ArgumentOutOfRangeException(nameof(fs), fs, "未知の FsCode");
        }

        /// <summary>faucet（F1〜F7）。</summary>
        public static bool IsFaucet(FsCode fs) => (int)fs >= 1 && (int)fs <= 7;
        /// <summary>sink（S1〜S11）。</summary>
        public static bool IsSink(FsCode fs) => (int)fs >= 11 && (int)fs <= 21;
        /// <summary>内部振替（A-01 ↔ A-02）。faucet でも sink でもなく I-5 の集計から除外する。</summary>
        public static bool IsTransfer(FsCode fs) => fs == FsCode.XFER;

        public static bool MovesAggregateCash(FsCode fs) => fs switch
        {
            FsCode.F1 or FsCode.F2 or FsCode.F6 or FsCode.F7 => true,
            FsCode.S1 or FsCode.S2 or FsCode.S3 or FsCode.S4 => true,
            FsCode.S6 or FsCode.S7 or FsCode.S8 or FsCode.S9 => true,
            _ => false,
        };

        /// <summary>
        /// 当該の非現金脚が「**非モデル化の外部**（国庫・銀行・設備供給者・加入者・社外株主・創業出資者）」
        /// との取引であるか。31 §8.3 の中立性の判定はコードではなく**この性質**で決まる。
        /// 外部脚を 1 本も持たない仕訳群は、モデル内の主体間の移転であり現金合計に中立でなければならない。
        /// </summary>
        public static bool IsExternalCounterpartyLeg(FsCode fs, Account a)
        {
            if (a == Account.A11_AiInvestorPoolCash) return false;   // プールはモデル内
            switch (fs)
            {
                case FsCode.F1: return a == Account.P01_Revenue;                     // 加入者
                case FsCode.F2: return a == Account.L01_InterestBearingDebt;         // 銀行
                case FsCode.F6: return true;                                          // 国庫（A-07・A-08・P-09）
                case FsCode.F7: return a == Account.E01_PaidInCapital;               // 創業出資者
                case FsCode.S1: return a == Account.A03_EquipmentCost;               // 設備供給者
                case FsCode.S2: return true;                                          // 供給者（P-02〜P-05）
                case FsCode.S3: return true;                                          // 銀行（L-01・P-11）
                case FsCode.S4: return a == Account.E02_RetainedEarnings;            // 純粋 sink（FR-714）
                case FsCode.S6: return true;                                          // 国庫（A-05・P-18）
                case FsCode.S7: return true;                                          // 国庫（P-15・P-17・P-23・A-02）
                case FsCode.S8: return true;                                          // 国庫（P-19）
                case FsCode.S9: return true;                                          // 国庫（P-16）
                case FsCode.S11: return a == Account.A07_GovBond;
                // F3・F4・F5・S5・S10 はモデル内（プールまたは AI 競合）が相手
                default: return false;
            }
        }

        /// <summary>所管（contracts/cash-paths §1.9）。**Economy 行が M2 の担当**である。</summary>
        public static PathDomain Domain(FsCode fs) => fs switch
        {
            FsCode.F1 or FsCode.F2 or FsCode.F4 or FsCode.F6 => PathDomain.Economy,
            FsCode.S1 or FsCode.S2 or FsCode.S3 or FsCode.S4 or FsCode.S8 => PathDomain.Economy,
            // S7 と S11 は分掌が脚で割れる（S7: USO 判定 ＝ economy／制裁金水準 ＝ politics-law、
            // S11: 国債分 ＝ economy／株式分 ＝ capital-market）。代表値は脚単位の判定 IsBusinessLeg に委ねる。
            FsCode.S7 or FsCode.S11 => PathDomain.Economy,
            FsCode.F3 or FsCode.F5 or FsCode.S5 or FsCode.S10 => PathDomain.CapitalMarket,
            FsCode.S6 or FsCode.S9 or FsCode.F7 => PathDomain.PoliticsLaw,
            _ => PathDomain.Unassigned,           // XFER のみ
        };

        // ── 経路 → 勘定科目の写像（42 §7.6。A-01 は全経路で許される）────────────
        private static readonly Account[] LegsF1 = { Account.P01_Revenue };
        private static readonly Account[] LegsF2 = { Account.L01_InterestBearingDebt };
        private static readonly Account[] LegsF3 = { Account.E01_PaidInCapital, Account.A11_AiInvestorPoolCash };
        private static readonly Account[] LegsF4 = { Account.P12_EquipmentDisposalPl, Account.A03_EquipmentCost,
                                                     Account.A04_EquipmentAccumDep, Account.A11_AiInvestorPoolCash };
        private static readonly Account[] LegsF5 = { Account.A09_AiPeerShares, Account.P10_DividendIncome,
                                                     Account.A11_AiInvestorPoolCash };
        private static readonly Account[] LegsF6 = { Account.A07_GovBond, Account.A08_AccruedBondInterest,
                                                     Account.P09_InterestIncomeBond };
        private static readonly Account[] LegsF7 = { Account.E01_PaidInCapital };
        private static readonly Account[] LegsS1 = { Account.A03_EquipmentCost };
        private static readonly Account[] LegsS2 = { Account.P02_Personnel, Account.P03_EquipmentMaintenance,
                                                     Account.P04_SellingAdvertising, Account.P05_OtherOperating };
        private static readonly Account[] LegsS3 = { Account.L01_InterestBearingDebt, Account.P11_InterestExpense };
        private static readonly Account[] LegsS4 = { Account.E02_RetainedEarnings };
        private static readonly Account[] LegsS5 = { Account.E01_PaidInCapital, Account.A11_AiInvestorPoolCash };
        private static readonly Account[] LegsS6 = { Account.A05_LicenseIntangible, Account.P18_LicenseAnnualFee };
        private static readonly Account[] LegsS7 = { Account.P15_FinesAndFees, Account.P17_ShortSwingDisgorgement,
                                                     Account.P23_UsoFundContribution, Account.A02_RestrictedCashBidBond };
        private static readonly Account[] LegsS8 = { Account.P19_IncomeTax };
        private static readonly Account[] LegsS9 = { Account.P16_LobbyingExpense };
        private static readonly Account[] LegsS10 = { Account.A11_AiInvestorPoolCash };
        private static readonly Account[] LegsS11 = { Account.A07_GovBond, Account.A09_AiPeerShares,
                                                      Account.A11_AiInvestorPoolCash };
        private static readonly Account[] LegsXfer = { Account.A02_RestrictedCashBidBond };
        private static readonly Account[] LegsNone = Array.Empty<Account>();

        /// <summary>
        /// 当該経路が触れてよい**現金以外の脚**（42 §7.6）。A-01 は全経路で許されるため含めない。
        /// A-02・A-11 は現金系だが特定の経路にしか現れないため本表に載せる。
        /// </summary>
        public static Account[] Legs(FsCode fs) => fs switch
        {
            FsCode.F1 => LegsF1, FsCode.F2 => LegsF2, FsCode.F3 => LegsF3, FsCode.F4 => LegsF4,
            FsCode.F5 => LegsF5, FsCode.F6 => LegsF6, FsCode.F7 => LegsF7,
            FsCode.S1 => LegsS1, FsCode.S2 => LegsS2, FsCode.S3 => LegsS3, FsCode.S4 => LegsS4,
            FsCode.S5 => LegsS5, FsCode.S6 => LegsS6, FsCode.S7 => LegsS7, FsCode.S8 => LegsS8,
            FsCode.S9 => LegsS9, FsCode.S10 => LegsS10, FsCode.S11 => LegsS11,
            FsCode.XFER => LegsXfer,
            _ => LegsNone,
        };

        /// <summary>写像表に照らして (経路, 科目) の組が許されるか。A-01 は全経路で可。</summary>
        public static bool IsLegAllowed(FsCode fs, Account a)
        {
            if (a == Account.A01_Cash) return true;
            Account[] legs = Legs(fs);
            for (int i = 0; i < legs.Length; i++) if (legs[i] == a) return true;
            return false;
        }

        public static Money[] SumByCode(WorldState s, EntityId player)
        {
            var sums = new Money[All.Length];
            for (int i = 0; i < s.FsLedgerTick.Count; i++)
            {
                JournalEntry e = s.FsLedgerTick[i];
                if (e.Company != player) continue;
                if (!AccountInfo.IsCashAccount(e.Account)) continue;
                if (e.Fs is null || IsTransfer(e.Fs.Value)) continue;
                sums[Index(e.Fs.Value)] += e.Amount;
            }
            return sums;
        }

        /// <summary>
        /// 当該 (経路, 脚) が**本業（M2）の担当**か。contracts/cash-paths §1.9 の Economy 行。
        /// S7 は USO 拠出（P-23）だけが本業、S11 は国債（A-07）だけが本業である。
        /// </summary>
        public static bool IsBusinessLeg(FsCode fs, Account a)
        {
            if (fs == FsCode.S7)
                return a == Account.P23_UsoFundContribution || a == Account.A01_Cash;
            if (fs == FsCode.S11)
                return a == Account.A07_GovBond || a == Account.A01_Cash;
            return Domain(fs) == PathDomain.Economy;
        }

        /// <summary>M2 で実装する本業経路の一覧（cash-paths §1.9 の Economy 行。11 経路）。</summary>
        public static readonly FsCode[] BusinessPaths = new FsCode[]
        {
            FsCode.F1, FsCode.F2, FsCode.F4, FsCode.F6,
            FsCode.S1, FsCode.S2, FsCode.S3, FsCode.S4, FsCode.S7, FsCode.S8, FsCode.S11,
        };

        public static int Section(FsCode fs, Account definingLeg)
        {
            switch (fs)
            {
                case FsCode.F1: return CfSectionId.Operating;   // P-01 料金収入
                case FsCode.F2: return CfSectionId.Financing;   // L-01 借入実行
                case FsCode.F3: return CfSectionId.Financing;   // E-01 増資・IPO
                case FsCode.F4: return CfSectionId.Investing;   // A-03／P-12 資産売却（31 §5.3）
                case FsCode.F5: return CfSectionId.Investing;   // A-09 株の売却／P-10 受取配当
                case FsCode.F6:                                  // 償還 ＝ 投資／受取利息 ＝ 営業
                    return definingLeg == Account.P09_InterestIncomeBond
                        ? CfSectionId.Operating : CfSectionId.Investing;
                case FsCode.F7: return CfSectionId.Financing;   // E-01 創業出資
                case FsCode.S1: return CfSectionId.Investing;   // A-03 capex（31 §5.1）
                case FsCode.S2: return CfSectionId.Operating;   // P-02..P-05
                case FsCode.S3:                                  // 元本返済 ＝ 財務／利払い ＝ 営業
                    return definingLeg == Account.P11_InterestExpense
                        ? CfSectionId.Operating : CfSectionId.Financing;
                case FsCode.S4: return CfSectionId.Financing;   // E-02 配当
                case FsCode.S5: return CfSectionId.Financing;   // E-01 自社株買い
                case FsCode.S6:
                    return definingLeg == Account.P18_LicenseAnnualFee
                        ? CfSectionId.Operating : CfSectionId.Investing;
                case FsCode.S7: return CfSectionId.Operating;   // P-15／P-17／P-23
                case FsCode.S8: return CfSectionId.Operating;   // P-19 法人税
                case FsCode.S9: return CfSectionId.Operating;   // P-16 ロビイング
                case FsCode.S10: return CfSectionId.Investing;  // M&A 対価
                case FsCode.S11: return CfSectionId.Investing;  // A-07／A-09 の取得
                default:
                    throw new ArgumentOutOfRangeException(nameof(fs), fs, "XFER は CF 三区分に算入しない");
            }
        }
    }
}
