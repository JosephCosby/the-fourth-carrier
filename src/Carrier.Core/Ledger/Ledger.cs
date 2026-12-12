using System;
using Carrier.Core.Model;

namespace Carrier.Core.Ledger
{
    /// <summary>
    /// faucet/sink 経路。18 経路 ＋ XFER ＝ 19 値。
    /// data/gamestate-catalog §3.5・40-01 §4.1。XFER は faucet でも sink でもなく I-5 の集計から除外する。
    /// F7 は部長裁定 D-33-1 で追加された暫定 ID（企画書 §5.9 への追記が完了するまで暫定である旨を残す。疑義 DM-7）。
    /// </summary>
    public enum FsCode
    {
        F1 = 1, F2 = 2, F3 = 3, F4 = 4, F5 = 5, F6 = 6,
        /// <summary>暫定 ID（D-33-1。10 §5.9 への追記待ち。疑義 DM-7）。</summary>
        F7 = 7,
        S1 = 11, S2 = 12, S3 = 13, S4 = 14, S5 = 15, S6 = 16,
        S7 = 17, S8 = 18, S9 = 19, S10 = 20, S11 = 21,
        /// <summary>内部振替。faucet でも sink でもない（42 v1.2 裁定 C-3）。</summary>
        XFER = 99,
    }

    /// <summary>
    /// 勘定科目 43 件。正本は 42 §7（本実装は列挙のみで、内訳・金額を定義しない）。
    /// 値は明示的に固定（並べ替え禁止。data/types-ids §1.2 の列挙型規律）。
    /// </summary>
    public enum Account
    {
        // 資産 13
        A01_Cash = 1, A02_RestrictedCashBidBond = 2, A03_EquipmentCost = 3,
        A04_EquipmentAccumDep = 4, A05_LicenseIntangible = 5, A06_LicenseAccumAmort = 6,
        A07_GovBond = 7, A08_AccruedBondInterest = 8, A09_AiPeerShares = 9,
        A10_InvestmentValuationLoss = 10, A11_AiInvestorPoolCash = 11,
        A12_Goodwill = 12, A13_GoodwillAccumAmort = 13,
        // 負債 4
        L01_InterestBearingDebt = 21, L02_AccruedInterest = 22,
        L03_AccruedIncomeTax = 23, L04_NegativeGoodwill = 24,
        // 純資産 3
        E01_PaidInCapital = 31, E02_RetainedEarnings = 32, E03_TreasuryStockPendingDisposal = 33,
        // 損益 23
        P01_Revenue = 41, P02_Personnel = 42, P03_EquipmentMaintenance = 43,
        P04_SellingAdvertising = 44, P05_OtherOperating = 45, P06_DepreciationEquipment = 46,
        P07_AmortizationLicense = 47, P08_OperatingIncome = 48, P09_InterestIncomeBond = 49,
        P10_DividendIncome = 50, P11_InterestExpense = 51, P12_EquipmentDisposalPl = 52,
        P13_LicenseWriteOff = 53, P14_InvestmentValuationLossPl = 54, P15_FinesAndFees = 55,
        P16_LobbyingExpense = 56, P17_ShortSwingDisgorgement = 57, P18_LicenseAnnualFee = 58,
        P19_IncomeTax = 59, P20_NetIncome = 60, P21_ShareIssuanceCost = 61,
        P22_GoodwillAmortization = 62, P23_UsoFundContribution = 63,
    }

    public static class AccountInfo
    {
        /// <summary>現金系勘定（A-01／A-02／A-11）。42 v1.2.8 裁定 C-3／C-4。</summary>
        public static bool IsCashAccount(Account a)
            => a == Account.A01_Cash || a == Account.A02_RestrictedCashBidBond || a == Account.A11_AiInvestorPoolCash;

        /// <summary>全 43 科目を添字順（列挙値昇順）で返す。Dictionary/HashSet の列挙は用いない（C9）。</summary>
        public static readonly Account[] All = new Account[]
        {
            Account.A01_Cash, Account.A02_RestrictedCashBidBond, Account.A03_EquipmentCost,
            Account.A04_EquipmentAccumDep, Account.A05_LicenseIntangible, Account.A06_LicenseAccumAmort,
            Account.A07_GovBond, Account.A08_AccruedBondInterest, Account.A09_AiPeerShares,
            Account.A10_InvestmentValuationLoss, Account.A11_AiInvestorPoolCash,
            Account.A12_Goodwill, Account.A13_GoodwillAccumAmort,
            Account.L01_InterestBearingDebt, Account.L02_AccruedInterest,
            Account.L03_AccruedIncomeTax, Account.L04_NegativeGoodwill,
            Account.E01_PaidInCapital, Account.E02_RetainedEarnings, Account.E03_TreasuryStockPendingDisposal,
            Account.P01_Revenue, Account.P02_Personnel, Account.P03_EquipmentMaintenance,
            Account.P04_SellingAdvertising, Account.P05_OtherOperating, Account.P06_DepreciationEquipment,
            Account.P07_AmortizationLicense, Account.P08_OperatingIncome, Account.P09_InterestIncomeBond,
            Account.P10_DividendIncome, Account.P11_InterestExpense, Account.P12_EquipmentDisposalPl,
            Account.P13_LicenseWriteOff, Account.P14_InvestmentValuationLossPl, Account.P15_FinesAndFees,
            Account.P16_LobbyingExpense, Account.P17_ShortSwingDisgorgement, Account.P18_LicenseAnnualFee,
            Account.P19_IncomeTax, Account.P20_NetIncome, Account.P21_ShareIssuanceCost,
            Account.P22_GoodwillAmortization, Account.P23_UsoFundContribution,
        };

        /// <summary>勘定科目 → accounts[company, account] の第 2 添字（0..42）。</summary>
        public static int Index(Account a)
        {
            for (int i = 0; i < All.Length; i++) if (All[i] == a) return i;
            throw new ArgumentOutOfRangeException(nameof(a), a, "未知の Account");
        }

        public const int Count = 43;
    }

    /// <summary>
    /// 仕訳。data/gamestate-catalog §3.5 #29 の要素型（4 フィールド）。
    /// 現金勘定に触れる仕訳は fs_id を必須とする（34 §4.3）。
    /// </summary>
    public readonly struct JournalEntry : System.IEquatable<JournalEntry>
    {
        public EntityId Company { get; }
        public Account Account { get; }
        public Money Amount { get; }
        public FsCode? Fs { get; }
        public JournalEntry(EntityId Company, Account Account, Money Amount, FsCode? Fs)
        {
            this.Company = Company;
            this.Account = Account;
            this.Amount = Amount;
            this.Fs = Fs;
        }
        public void Deconstruct(out EntityId Company, out Account Account, out Money Amount, out FsCode? Fs)
        {
            Company = this.Company;
            Account = this.Account;
            Amount = this.Amount;
            Fs = this.Fs;
        }
        public bool Equals(JournalEntry other) => System.Collections.Generic.EqualityComparer<EntityId>.Default.Equals(Company, other.Company) && System.Collections.Generic.EqualityComparer<Account>.Default.Equals(Account, other.Account) && System.Collections.Generic.EqualityComparer<Money>.Default.Equals(Amount, other.Amount) && System.Collections.Generic.EqualityComparer<FsCode?>.Default.Equals(Fs, other.Fs);
        public override bool Equals(object? obj) => obj is JournalEntry other && Equals(other);
        public override int GetHashCode() { unchecked { return (((System.Collections.Generic.EqualityComparer<EntityId>.Default.GetHashCode(Company!)) * -1521134295 + System.Collections.Generic.EqualityComparer<Account>.Default.GetHashCode(Account!)) * -1521134295 + System.Collections.Generic.EqualityComparer<Money>.Default.GetHashCode(Amount!)) * -1521134295 + System.Collections.Generic.EqualityComparer<FsCode?>.Default.GetHashCode(Fs!); } }
        public static bool operator ==(JournalEntry left, JournalEntry right) => left.Equals(right);
        public static bool operator !=(JournalEntry left, JournalEntry right) => !left.Equals(right);
        public override string ToString() => $"JournalEntry {{ Company = {Company}, Account = {Account}, Amount = {Amount}, Fs = {Fs} }}";
    }

    public sealed class LedgerBuffer
    {
        private readonly JournalEntry[] _entries;
        /// <summary>
        /// 各仕訳の CF 三区分（M2 で追加）。−1 ＝ 未指定（現金に触れない仕訳・XFER）。
        ///
        /// **31 §8.3 の `entry` は `cf_section ∈ {営業, 投資, 財務}` を必須属性とするが、
        /// 41 §3.5 #29／40-01 §4.1 の `JournalEntry` は 4 フィールドで `cf_section` を持たない。**
        /// #29 は [GameState] の要素型であり、フィールドを増やすと直列化目録（84 フィールド）が動く。
        /// ∴ 区分は**当ティック限りの併走配列**として LedgerBuffer 側に持ち、T15 が #31 cf_acc へ集計する。
        /// （設計書間の食い違いは 61-m2-results の欠陥 D-4 として起票済み。）
        /// </summary>
        private readonly int[] _sections;

        public int Count { get; private set; }
        public int Capacity => _entries.Length;

        public LedgerBuffer(int capacity = 4096)
        {
            _entries = new JournalEntry[capacity];
            _sections = new int[capacity];
        }

        public void Add(in JournalEntry e) => Add(in e, -1);

        public void Add(in JournalEntry e, int cfSection)
        {
            if (Count >= _entries.Length)
                throw new InvalidOperationException("LedgerBuffer 満杯（事前確保量の見直しが要る）");
            _sections[Count] = cfSection;
            _entries[Count++] = e;
        }

        public ref readonly JournalEntry At(int i) => ref _entries[i];

        /// <summary>i 番目の仕訳の CF 三区分。−1 ＝ 未指定。</summary>
        public int SectionAt(int i) => _sections[i];

        public void Clear() { Count = 0; }
    }

    /// <summary>
    /// 元帳。40-01 §4.1。唯一の記帳経路。
    /// </summary>
    public static class Ledger
    {
        /// <summary>
        /// 仕訳を追加する。勘定残高は動かさない（残高が動くのは T15 の 1 段のみ。§2.1.1）。
        /// 現金系勘定（A-01／A-02／A-11）に触れる仕訳で Fs == null なら実行時に拒否する。
        /// </summary>
        public static void Post(LedgerBuffer buf, in JournalEntry e) => Post(buf, in e, -1);

        /// <summary>CF 三区分を明示して記帳する（M2 で追加。31 §8.3 の `cf_section` 必須属性に対応）。</summary>
        public static void Post(LedgerBuffer buf, in JournalEntry e, int cfSection)
        {
            if (AccountInfo.IsCashAccount(e.Account) && e.Fs is null)
                throw new InvalidOperationException(
                    $"現金系勘定 {e.Account} への仕訳に FsCode が付いていない（34 §4.3・41 §3.5）");
            buf.Add(in e, cfSection);
        }

        /// <summary>借方・貸方の対仕訳を 1 度に積む補助（総額が一致することを表明する）。</summary>
        public static void PostPair(LedgerBuffer buf, EntityId co,
                                    Account debit, Account credit, Money amount, FsCode? fs)
            => PostPair(buf, co, debit, credit, amount, fs, -1);

        /// <summary>CF 三区分を明示する版（M2 で追加）。</summary>
        public static void PostPair(LedgerBuffer buf, EntityId co,
                                    Account debit, Account credit, Money amount, FsCode? fs, int cfSection)
        {
            Post(buf, new JournalEntry(co, debit, amount, fs), cfSection);
            Post(buf, new JournalEntry(co, credit, -amount, fs), cfSection);
        }
    }
}
