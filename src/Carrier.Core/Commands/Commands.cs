using System;
using System.Collections.Generic;
using Carrier.Core.Model;

namespace Carrier.Core.Commands
{
    /// <summary>
    /// コマンドの閉集合。contracts/commands-events §1.1（C-01〜C-28）。
    /// §7.4 が列挙する操作（空売り・子会社・非上場社への資本取引・自己株式の再売却・
    /// 自発的上場廃止ほか）は型を作らない —— 「画面に出していない」ではなく
    /// 「型が存在しない」ことで FR-806 等を満たす（40-01 §5.1）。
    /// </summary>
    public interface ICommand { int CommandId { get; } }

    // C-01〜C-28。引数の単位は contracts/commands-events §1.1 の「引数」列に従う。C-29 は人事の稟議の費用（ringi-spec §12.1）。

    /// <summary>C-29 組織施策の費用（採用・研修・職場の更新）。その期の現金からその他営業費用（P-05・S2）で払う。額は正。</summary>
    public readonly struct PayOrganizationCost : System.IEquatable<PayOrganizationCost>, ICommand
    {
        public EntityId Company { get; }
        public Money Amount { get; }
        public PayOrganizationCost(EntityId Company, Money Amount)
        {
            this.Company = Company;
            this.Amount = Amount;
        }
        public bool Equals(PayOrganizationCost other) => Company.Equals(other.Company) && Amount.Equals(other.Amount);
        public override bool Equals(object? obj) => obj is PayOrganizationCost other && Equals(other);
        public override int GetHashCode() { unchecked { return Company.GetHashCode() * -1521134295 + Amount.GetHashCode(); } }
        public static bool operator ==(PayOrganizationCost left, PayOrganizationCost right) => left.Equals(right);
        public static bool operator !=(PayOrganizationCost left, PayOrganizationCost right) => !left.Equals(right);
        public override string ToString() => $"PayOrganizationCost {{ Company = {Company}, Amount = {Amount} }}";
        public int CommandId => 29;
    }
    /// <summary>C-30 裏の手 B1 の本物の売上（misconduct.md §10）。その期の現金へ売上（P-01・F1）で足す。額は正。</summary>
    public readonly struct PostMisconductRevenue : System.IEquatable<PostMisconductRevenue>, ICommand
    {
        public EntityId Company { get; }
        public Money Amount { get; }
        public PostMisconductRevenue(EntityId Company, Money Amount)
        {
            this.Company = Company;
            this.Amount = Amount;
        }
        public bool Equals(PostMisconductRevenue other) => Company.Equals(other.Company) && Amount.Equals(other.Amount);
        public override bool Equals(object? obj) => obj is PostMisconductRevenue other && Equals(other);
        public override int GetHashCode() { unchecked { return Company.GetHashCode() * -1521134295 + Amount.GetHashCode(); } }
        public static bool operator ==(PostMisconductRevenue left, PostMisconductRevenue right) => left.Equals(right);
        public static bool operator !=(PostMisconductRevenue left, PostMisconductRevenue right) => !left.Equals(right);
        public override string ToString() => $"PostMisconductRevenue {{ Company = {Company}, Amount = {Amount} }}";
        public int CommandId => 30;
    }

    /// <summary>C-31 発覚した裏の手の返金と制裁金。現金から罰金（P-15・S7）で払う。現金が足りなければ払える分だけ。額は正。</summary>
    public readonly struct PayMisconductPenalty : System.IEquatable<PayMisconductPenalty>, ICommand
    {
        public EntityId Company { get; }
        public Money Amount { get; }
        public PayMisconductPenalty(EntityId Company, Money Amount)
        {
            this.Company = Company;
            this.Amount = Amount;
        }
        public bool Equals(PayMisconductPenalty other) => Company.Equals(other.Company) && Amount.Equals(other.Amount);
        public override bool Equals(object? obj) => obj is PayMisconductPenalty other && Equals(other);
        public override int GetHashCode() { unchecked { return Company.GetHashCode() * -1521134295 + Amount.GetHashCode(); } }
        public static bool operator ==(PayMisconductPenalty left, PayMisconductPenalty right) => left.Equals(right);
        public static bool operator !=(PayMisconductPenalty left, PayMisconductPenalty right) => !left.Equals(right);
        public override string ToString() => $"PayMisconductPenalty {{ Company = {Company}, Amount = {Amount} }}";
        public int CommandId => 31;
    }

    /// <summary>C-32 裏の手 C2（残業の過少申告）の人件費の減り（misconduct.md §3・§10）。その期の現金へ人件費（P-02・S2）の戻しとして足す。額は正。</summary>
    public readonly struct PostMisconductSaving : System.IEquatable<PostMisconductSaving>, ICommand
    {
        public EntityId Company { get; }
        public Money Amount { get; }
        public PostMisconductSaving(EntityId Company, Money Amount)
        {
            this.Company = Company;
            this.Amount = Amount;
        }
        public bool Equals(PostMisconductSaving other) => Company.Equals(other.Company) && Amount.Equals(other.Amount);
        public override bool Equals(object? obj) => obj is PostMisconductSaving other && Equals(other);
        public override int GetHashCode() { unchecked { return Company.GetHashCode() * -1521134295 + Amount.GetHashCode(); } }
        public static bool operator ==(PostMisconductSaving left, PostMisconductSaving right) => left.Equals(right);
        public static bool operator !=(PostMisconductSaving left, PostMisconductSaving right) => !left.Equals(right);
        public override string ToString() => $"PostMisconductSaving {{ Company = {Company}, Amount = {Amount} }}";
        public int CommandId => 32;
    }
    public readonly struct PlaceCapex : System.IEquatable<PlaceCapex>, ICommand
    {
        public EntityId Company { get; }
        public int Market { get; }
        public int Gen { get; }
        public Money Amount { get; }
        public PlaceCapex(EntityId Company, int Market, int Gen, Money Amount)
        {
            this.Company = Company;
            this.Market = Market;
            this.Gen = Gen;
            this.Amount = Amount;
        }
        public void Deconstruct(out EntityId Company, out int Market, out int Gen, out Money Amount)
        {
            Company = this.Company;
            Market = this.Market;
            Gen = this.Gen;
            Amount = this.Amount;
        }
        public bool Equals(PlaceCapex other) => System.Collections.Generic.EqualityComparer<EntityId>.Default.Equals(Company, other.Company) && System.Collections.Generic.EqualityComparer<int>.Default.Equals(Market, other.Market) && System.Collections.Generic.EqualityComparer<int>.Default.Equals(Gen, other.Gen) && System.Collections.Generic.EqualityComparer<Money>.Default.Equals(Amount, other.Amount);
        public override bool Equals(object? obj) => obj is PlaceCapex other && Equals(other);
        public override int GetHashCode() { unchecked { return (((System.Collections.Generic.EqualityComparer<EntityId>.Default.GetHashCode(Company!)) * -1521134295 + System.Collections.Generic.EqualityComparer<int>.Default.GetHashCode(Market!)) * -1521134295 + System.Collections.Generic.EqualityComparer<int>.Default.GetHashCode(Gen!)) * -1521134295 + System.Collections.Generic.EqualityComparer<Money>.Default.GetHashCode(Amount!); } }
        public static bool operator ==(PlaceCapex left, PlaceCapex right) => left.Equals(right);
        public static bool operator !=(PlaceCapex left, PlaceCapex right) => !left.Equals(right);
        public override string ToString() => $"PlaceCapex {{ Company = {Company}, Market = {Market}, Gen = {Gen}, Amount = {Amount} }}";
        public int CommandId => 1;
    }
    public readonly struct SellEquipment : System.IEquatable<SellEquipment>, ICommand
    {
        public EntityId Company { get; }
        public int Market { get; }
        public int Gen { get; }
        public Money BookValue { get; }
        public SellEquipment(EntityId Company, int Market, int Gen, Money BookValue)
        {
            this.Company = Company;
            this.Market = Market;
            this.Gen = Gen;
            this.BookValue = BookValue;
        }
        public void Deconstruct(out EntityId Company, out int Market, out int Gen, out Money BookValue)
        {
            Company = this.Company;
            Market = this.Market;
            Gen = this.Gen;
            BookValue = this.BookValue;
        }
        public bool Equals(SellEquipment other) => System.Collections.Generic.EqualityComparer<EntityId>.Default.Equals(Company, other.Company) && System.Collections.Generic.EqualityComparer<int>.Default.Equals(Market, other.Market) && System.Collections.Generic.EqualityComparer<int>.Default.Equals(Gen, other.Gen) && System.Collections.Generic.EqualityComparer<Money>.Default.Equals(BookValue, other.BookValue);
        public override bool Equals(object? obj) => obj is SellEquipment other && Equals(other);
        public override int GetHashCode() { unchecked { return (((System.Collections.Generic.EqualityComparer<EntityId>.Default.GetHashCode(Company!)) * -1521134295 + System.Collections.Generic.EqualityComparer<int>.Default.GetHashCode(Market!)) * -1521134295 + System.Collections.Generic.EqualityComparer<int>.Default.GetHashCode(Gen!)) * -1521134295 + System.Collections.Generic.EqualityComparer<Money>.Default.GetHashCode(BookValue!); } }
        public static bool operator ==(SellEquipment left, SellEquipment right) => left.Equals(right);
        public static bool operator !=(SellEquipment left, SellEquipment right) => !left.Equals(right);
        public override string ToString() => $"SellEquipment {{ Company = {Company}, Market = {Market}, Gen = {Gen}, BookValue = {BookValue} }}";
        public int CommandId => 2;
    }
    public readonly struct SetPlanPrice : System.IEquatable<SetPlanPrice>, ICommand
    {
        public EntityId Company { get; }
        public int Market { get; }
        public int Segment { get; }
        public Money Price { get; }
        public SetPlanPrice(EntityId Company, int Market, int Segment, Money Price)
        {
            this.Company = Company;
            this.Market = Market;
            this.Segment = Segment;
            this.Price = Price;
        }
        public void Deconstruct(out EntityId Company, out int Market, out int Segment, out Money Price)
        {
            Company = this.Company;
            Market = this.Market;
            Segment = this.Segment;
            Price = this.Price;
        }
        public bool Equals(SetPlanPrice other) => System.Collections.Generic.EqualityComparer<EntityId>.Default.Equals(Company, other.Company) && System.Collections.Generic.EqualityComparer<int>.Default.Equals(Market, other.Market) && System.Collections.Generic.EqualityComparer<int>.Default.Equals(Segment, other.Segment) && System.Collections.Generic.EqualityComparer<Money>.Default.Equals(Price, other.Price);
        public override bool Equals(object? obj) => obj is SetPlanPrice other && Equals(other);
        public override int GetHashCode() { unchecked { return (((System.Collections.Generic.EqualityComparer<EntityId>.Default.GetHashCode(Company!)) * -1521134295 + System.Collections.Generic.EqualityComparer<int>.Default.GetHashCode(Market!)) * -1521134295 + System.Collections.Generic.EqualityComparer<int>.Default.GetHashCode(Segment!)) * -1521134295 + System.Collections.Generic.EqualityComparer<Money>.Default.GetHashCode(Price!); } }
        public static bool operator ==(SetPlanPrice left, SetPlanPrice right) => left.Equals(right);
        public static bool operator !=(SetPlanPrice left, SetPlanPrice right) => !left.Equals(right);
        public override string ToString() => $"SetPlanPrice {{ Company = {Company}, Market = {Market}, Segment = {Segment}, Price = {Price} }}";
        public int CommandId => 3;
    }
    public readonly struct SetAdBudget : System.IEquatable<SetAdBudget>, ICommand
    {
        public EntityId Company { get; }
        public long RevenueBps { get; }
        public SetAdBudget(EntityId Company, long RevenueBps)
        {
            this.Company = Company;
            this.RevenueBps = RevenueBps;
        }
        public void Deconstruct(out EntityId Company, out long RevenueBps)
        {
            Company = this.Company;
            RevenueBps = this.RevenueBps;
        }
        public bool Equals(SetAdBudget other) => System.Collections.Generic.EqualityComparer<EntityId>.Default.Equals(Company, other.Company) && System.Collections.Generic.EqualityComparer<long>.Default.Equals(RevenueBps, other.RevenueBps);
        public override bool Equals(object? obj) => obj is SetAdBudget other && Equals(other);
        public override int GetHashCode() { unchecked { return (System.Collections.Generic.EqualityComparer<EntityId>.Default.GetHashCode(Company!)) * -1521134295 + System.Collections.Generic.EqualityComparer<long>.Default.GetHashCode(RevenueBps!); } }
        public static bool operator ==(SetAdBudget left, SetAdBudget right) => left.Equals(right);
        public static bool operator !=(SetAdBudget left, SetAdBudget right) => !left.Equals(right);
        public override string ToString() => $"SetAdBudget {{ Company = {Company}, RevenueBps = {RevenueBps} }}";
        public int CommandId => 4;
    }
    public readonly struct SetWageIndex : System.IEquatable<SetWageIndex>, ICommand
    {
        public EntityId Company { get; }
        public Fx Index { get; }
        public SetWageIndex(EntityId Company, Fx Index)
        {
            this.Company = Company;
            this.Index = Index;
        }
        public void Deconstruct(out EntityId Company, out Fx Index)
        {
            Company = this.Company;
            Index = this.Index;
        }
        public bool Equals(SetWageIndex other) => System.Collections.Generic.EqualityComparer<EntityId>.Default.Equals(Company, other.Company) && System.Collections.Generic.EqualityComparer<Fx>.Default.Equals(Index, other.Index);
        public override bool Equals(object? obj) => obj is SetWageIndex other && Equals(other);
        public override int GetHashCode() { unchecked { return (System.Collections.Generic.EqualityComparer<EntityId>.Default.GetHashCode(Company!)) * -1521134295 + System.Collections.Generic.EqualityComparer<Fx>.Default.GetHashCode(Index!); } }
        public static bool operator ==(SetWageIndex left, SetWageIndex right) => left.Equals(right);
        public static bool operator !=(SetWageIndex left, SetWageIndex right) => !left.Equals(right);
        public override string ToString() => $"SetWageIndex {{ Company = {Company}, Index = {Index} }}";
        public int CommandId => 5;
    }
    public readonly struct DeclareDividend : System.IEquatable<DeclareDividend>, ICommand
    {
        public EntityId Company { get; }
        public Money Amount { get; }
        public DeclareDividend(EntityId Company, Money Amount)
        {
            this.Company = Company;
            this.Amount = Amount;
        }
        public void Deconstruct(out EntityId Company, out Money Amount)
        {
            Company = this.Company;
            Amount = this.Amount;
        }
        public bool Equals(DeclareDividend other) => System.Collections.Generic.EqualityComparer<EntityId>.Default.Equals(Company, other.Company) && System.Collections.Generic.EqualityComparer<Money>.Default.Equals(Amount, other.Amount);
        public override bool Equals(object? obj) => obj is DeclareDividend other && Equals(other);
        public override int GetHashCode() { unchecked { return (System.Collections.Generic.EqualityComparer<EntityId>.Default.GetHashCode(Company!)) * -1521134295 + System.Collections.Generic.EqualityComparer<Money>.Default.GetHashCode(Amount!); } }
        public static bool operator ==(DeclareDividend left, DeclareDividend right) => left.Equals(right);
        public static bool operator !=(DeclareDividend left, DeclareDividend right) => !left.Equals(right);
        public override string ToString() => $"DeclareDividend {{ Company = {Company}, Amount = {Amount} }}";
        public int CommandId => 6;
    }
    public readonly struct SwitchGeneration : System.IEquatable<SwitchGeneration>, ICommand
    {
        public EntityId Company { get; }
        public int TargetGenMix { get; }
        public SwitchGeneration(EntityId Company, int TargetGenMix)
        {
            this.Company = Company;
            this.TargetGenMix = TargetGenMix;
        }
        public void Deconstruct(out EntityId Company, out int TargetGenMix)
        {
            Company = this.Company;
            TargetGenMix = this.TargetGenMix;
        }
        public bool Equals(SwitchGeneration other) => System.Collections.Generic.EqualityComparer<EntityId>.Default.Equals(Company, other.Company) && System.Collections.Generic.EqualityComparer<int>.Default.Equals(TargetGenMix, other.TargetGenMix);
        public override bool Equals(object? obj) => obj is SwitchGeneration other && Equals(other);
        public override int GetHashCode() { unchecked { return (System.Collections.Generic.EqualityComparer<EntityId>.Default.GetHashCode(Company!)) * -1521134295 + System.Collections.Generic.EqualityComparer<int>.Default.GetHashCode(TargetGenMix!); } }
        public static bool operator ==(SwitchGeneration left, SwitchGeneration right) => left.Equals(right);
        public static bool operator !=(SwitchGeneration left, SwitchGeneration right) => !left.Equals(right);
        public override string ToString() => $"SwitchGeneration {{ Company = {Company}, TargetGenMix = {TargetGenMix} }}";
        public int CommandId => 7;
    }
    public readonly struct DrawOrRepayLoan : System.IEquatable<DrawOrRepayLoan>, ICommand
    {
        public EntityId Company { get; }
        public Money Amount { get; }
        public bool IsRepay { get; }
        public DrawOrRepayLoan(EntityId Company, Money Amount, bool IsRepay)
        {
            this.Company = Company;
            this.Amount = Amount;
            this.IsRepay = IsRepay;
        }
        public void Deconstruct(out EntityId Company, out Money Amount, out bool IsRepay)
        {
            Company = this.Company;
            Amount = this.Amount;
            IsRepay = this.IsRepay;
        }
        public bool Equals(DrawOrRepayLoan other) => System.Collections.Generic.EqualityComparer<EntityId>.Default.Equals(Company, other.Company) && System.Collections.Generic.EqualityComparer<Money>.Default.Equals(Amount, other.Amount) && System.Collections.Generic.EqualityComparer<bool>.Default.Equals(IsRepay, other.IsRepay);
        public override bool Equals(object? obj) => obj is DrawOrRepayLoan other && Equals(other);
        public override int GetHashCode() { unchecked { return ((System.Collections.Generic.EqualityComparer<EntityId>.Default.GetHashCode(Company!)) * -1521134295 + System.Collections.Generic.EqualityComparer<Money>.Default.GetHashCode(Amount!)) * -1521134295 + System.Collections.Generic.EqualityComparer<bool>.Default.GetHashCode(IsRepay!); } }
        public static bool operator ==(DrawOrRepayLoan left, DrawOrRepayLoan right) => left.Equals(right);
        public static bool operator !=(DrawOrRepayLoan left, DrawOrRepayLoan right) => !left.Equals(right);
        public override string ToString() => $"DrawOrRepayLoan {{ Company = {Company}, Amount = {Amount}, IsRepay = {IsRepay} }}";
        public int CommandId => 8;
    }
    public readonly struct IssueEquity : System.IEquatable<IssueEquity>, ICommand
    {
        public EntityId Company { get; }
        public long Shares { get; }
        public IssueEquity(EntityId Company, long Shares)
        {
            this.Company = Company;
            this.Shares = Shares;
        }
        public void Deconstruct(out EntityId Company, out long Shares)
        {
            Company = this.Company;
            Shares = this.Shares;
        }
        public bool Equals(IssueEquity other) => System.Collections.Generic.EqualityComparer<EntityId>.Default.Equals(Company, other.Company) && System.Collections.Generic.EqualityComparer<long>.Default.Equals(Shares, other.Shares);
        public override bool Equals(object? obj) => obj is IssueEquity other && Equals(other);
        public override int GetHashCode() { unchecked { return (System.Collections.Generic.EqualityComparer<EntityId>.Default.GetHashCode(Company!)) * -1521134295 + System.Collections.Generic.EqualityComparer<long>.Default.GetHashCode(Shares!); } }
        public static bool operator ==(IssueEquity left, IssueEquity right) => left.Equals(right);
        public static bool operator !=(IssueEquity left, IssueEquity right) => !left.Equals(right);
        public override string ToString() => $"IssueEquity {{ Company = {Company}, Shares = {Shares} }}";
        public int CommandId => 9;
    }
    public readonly struct BuybackShares : System.IEquatable<BuybackShares>, ICommand
    {
        public EntityId Company { get; }
        public long Shares { get; }
        public BuybackShares(EntityId Company, long Shares)
        {
            this.Company = Company;
            this.Shares = Shares;
        }
        public void Deconstruct(out EntityId Company, out long Shares)
        {
            Company = this.Company;
            Shares = this.Shares;
        }
        public bool Equals(BuybackShares other) => System.Collections.Generic.EqualityComparer<EntityId>.Default.Equals(Company, other.Company) && System.Collections.Generic.EqualityComparer<long>.Default.Equals(Shares, other.Shares);
        public override bool Equals(object? obj) => obj is BuybackShares other && Equals(other);
        public override int GetHashCode() { unchecked { return (System.Collections.Generic.EqualityComparer<EntityId>.Default.GetHashCode(Company!)) * -1521134295 + System.Collections.Generic.EqualityComparer<long>.Default.GetHashCode(Shares!); } }
        public static bool operator ==(BuybackShares left, BuybackShares right) => left.Equals(right);
        public static bool operator !=(BuybackShares left, BuybackShares right) => !left.Equals(right);
        public override string ToString() => $"BuybackShares {{ Company = {Company}, Shares = {Shares} }}";
        public int CommandId => 10;
    }
    public readonly struct TradeAiShares : System.IEquatable<TradeAiShares>, ICommand
    {
        public EntityId Company { get; }
        public EntityId Issuer { get; }
        public bool IsBuy { get; }
        public long Shares { get; }
        public TradeAiShares(EntityId Company, EntityId Issuer, bool IsBuy, long Shares)
        {
            this.Company = Company;
            this.Issuer = Issuer;
            this.IsBuy = IsBuy;
            this.Shares = Shares;
        }
        public void Deconstruct(out EntityId Company, out EntityId Issuer, out bool IsBuy, out long Shares)
        {
            Company = this.Company;
            Issuer = this.Issuer;
            IsBuy = this.IsBuy;
            Shares = this.Shares;
        }
        public bool Equals(TradeAiShares other) => System.Collections.Generic.EqualityComparer<EntityId>.Default.Equals(Company, other.Company) && System.Collections.Generic.EqualityComparer<EntityId>.Default.Equals(Issuer, other.Issuer) && System.Collections.Generic.EqualityComparer<bool>.Default.Equals(IsBuy, other.IsBuy) && System.Collections.Generic.EqualityComparer<long>.Default.Equals(Shares, other.Shares);
        public override bool Equals(object? obj) => obj is TradeAiShares other && Equals(other);
        public override int GetHashCode() { unchecked { return (((System.Collections.Generic.EqualityComparer<EntityId>.Default.GetHashCode(Company!)) * -1521134295 + System.Collections.Generic.EqualityComparer<EntityId>.Default.GetHashCode(Issuer!)) * -1521134295 + System.Collections.Generic.EqualityComparer<bool>.Default.GetHashCode(IsBuy!)) * -1521134295 + System.Collections.Generic.EqualityComparer<long>.Default.GetHashCode(Shares!); } }
        public static bool operator ==(TradeAiShares left, TradeAiShares right) => left.Equals(right);
        public static bool operator !=(TradeAiShares left, TradeAiShares right) => !left.Equals(right);
        public override string ToString() => $"TradeAiShares {{ Company = {Company}, Issuer = {Issuer}, IsBuy = {IsBuy}, Shares = {Shares} }}";
        public int CommandId => 11;
    }
    public readonly struct TradeGovBond : System.IEquatable<TradeGovBond>, ICommand
    {
        public EntityId Company { get; }
        public bool IsBuy { get; }
        public Money Amount { get; }
        public TradeGovBond(EntityId Company, bool IsBuy, Money Amount)
        {
            this.Company = Company;
            this.IsBuy = IsBuy;
            this.Amount = Amount;
        }
        public void Deconstruct(out EntityId Company, out bool IsBuy, out Money Amount)
        {
            Company = this.Company;
            IsBuy = this.IsBuy;
            Amount = this.Amount;
        }
        public bool Equals(TradeGovBond other) => System.Collections.Generic.EqualityComparer<EntityId>.Default.Equals(Company, other.Company) && System.Collections.Generic.EqualityComparer<bool>.Default.Equals(IsBuy, other.IsBuy) && System.Collections.Generic.EqualityComparer<Money>.Default.Equals(Amount, other.Amount);
        public override bool Equals(object? obj) => obj is TradeGovBond other && Equals(other);
        public override int GetHashCode() { unchecked { return ((System.Collections.Generic.EqualityComparer<EntityId>.Default.GetHashCode(Company!)) * -1521134295 + System.Collections.Generic.EqualityComparer<bool>.Default.GetHashCode(IsBuy!)) * -1521134295 + System.Collections.Generic.EqualityComparer<Money>.Default.GetHashCode(Amount!); } }
        public static bool operator ==(TradeGovBond left, TradeGovBond right) => left.Equals(right);
        public static bool operator !=(TradeGovBond left, TradeGovBond right) => !left.Equals(right);
        public override string ToString() => $"TradeGovBond {{ Company = {Company}, IsBuy = {IsBuy}, Amount = {Amount} }}";
        public int CommandId => 12;
    }
    public readonly struct ProposeAuthorizedCapital : System.IEquatable<ProposeAuthorizedCapital>, ICommand
    {
        public EntityId Company { get; }
        public long Shares { get; }
        public ProposeAuthorizedCapital(EntityId Company, long Shares)
        {
            this.Company = Company;
            this.Shares = Shares;
        }
        public void Deconstruct(out EntityId Company, out long Shares)
        {
            Company = this.Company;
            Shares = this.Shares;
        }
        public bool Equals(ProposeAuthorizedCapital other) => System.Collections.Generic.EqualityComparer<EntityId>.Default.Equals(Company, other.Company) && System.Collections.Generic.EqualityComparer<long>.Default.Equals(Shares, other.Shares);
        public override bool Equals(object? obj) => obj is ProposeAuthorizedCapital other && Equals(other);
        public override int GetHashCode() { unchecked { return (System.Collections.Generic.EqualityComparer<EntityId>.Default.GetHashCode(Company!)) * -1521134295 + System.Collections.Generic.EqualityComparer<long>.Default.GetHashCode(Shares!); } }
        public static bool operator ==(ProposeAuthorizedCapital left, ProposeAuthorizedCapital right) => left.Equals(right);
        public static bool operator !=(ProposeAuthorizedCapital left, ProposeAuthorizedCapital right) => !left.Equals(right);
        public override string ToString() => $"ProposeAuthorizedCapital {{ Company = {Company}, Shares = {Shares} }}";
        public int CommandId => 13;
    }
    public readonly struct RegisterForAuction : System.IEquatable<RegisterForAuction>, ICommand
    {
        public EntityId Company { get; }
        public RegisterForAuction(EntityId Company)
        {
            this.Company = Company;
        }
        public void Deconstruct(out EntityId Company)
        {
            Company = this.Company;
        }
        public bool Equals(RegisterForAuction other) => System.Collections.Generic.EqualityComparer<EntityId>.Default.Equals(Company, other.Company);
        public override bool Equals(object? obj) => obj is RegisterForAuction other && Equals(other);
        public override int GetHashCode() { unchecked { return System.Collections.Generic.EqualityComparer<EntityId>.Default.GetHashCode(Company!); } }
        public static bool operator ==(RegisterForAuction left, RegisterForAuction right) => left.Equals(right);
        public static bool operator !=(RegisterForAuction left, RegisterForAuction right) => !left.Equals(right);
        public override string ToString() => $"RegisterForAuction {{ Company = {Company} }}";
        public int CommandId => 14;
    }
    public readonly struct SetBidCap : System.IEquatable<SetBidCap>, ICommand
    {
        public EntityId Company { get; }
        public Money Cap { get; }
        public SetBidCap(EntityId Company, Money Cap)
        {
            this.Company = Company;
            this.Cap = Cap;
        }
        public void Deconstruct(out EntityId Company, out Money Cap)
        {
            Company = this.Company;
            Cap = this.Cap;
        }
        public bool Equals(SetBidCap other) => System.Collections.Generic.EqualityComparer<EntityId>.Default.Equals(Company, other.Company) && System.Collections.Generic.EqualityComparer<Money>.Default.Equals(Cap, other.Cap);
        public override bool Equals(object? obj) => obj is SetBidCap other && Equals(other);
        public override int GetHashCode() { unchecked { return (System.Collections.Generic.EqualityComparer<EntityId>.Default.GetHashCode(Company!)) * -1521134295 + System.Collections.Generic.EqualityComparer<Money>.Default.GetHashCode(Cap!); } }
        public static bool operator ==(SetBidCap left, SetBidCap right) => left.Equals(right);
        public static bool operator !=(SetBidCap left, SetBidCap right) => !left.Equals(right);
        public override string ToString() => $"SetBidCap {{ Company = {Company}, Cap = {Cap} }}";
        public int CommandId => 15;
    }
    public readonly struct SubmitBid : System.IEquatable<SubmitBid>, ICommand
    {
        public EntityId Company { get; }
        public EntityId Lot { get; }
        public Money Bid { get; }
        public SubmitBid(EntityId Company, EntityId Lot, Money Bid)
        {
            this.Company = Company;
            this.Lot = Lot;
            this.Bid = Bid;
        }
        public void Deconstruct(out EntityId Company, out EntityId Lot, out Money Bid)
        {
            Company = this.Company;
            Lot = this.Lot;
            Bid = this.Bid;
        }
        public bool Equals(SubmitBid other) => System.Collections.Generic.EqualityComparer<EntityId>.Default.Equals(Company, other.Company) && System.Collections.Generic.EqualityComparer<EntityId>.Default.Equals(Lot, other.Lot) && System.Collections.Generic.EqualityComparer<Money>.Default.Equals(Bid, other.Bid);
        public override bool Equals(object? obj) => obj is SubmitBid other && Equals(other);
        public override int GetHashCode() { unchecked { return ((System.Collections.Generic.EqualityComparer<EntityId>.Default.GetHashCode(Company!)) * -1521134295 + System.Collections.Generic.EqualityComparer<EntityId>.Default.GetHashCode(Lot!)) * -1521134295 + System.Collections.Generic.EqualityComparer<Money>.Default.GetHashCode(Bid!); } }
        public static bool operator ==(SubmitBid left, SubmitBid right) => left.Equals(right);
        public static bool operator !=(SubmitBid left, SubmitBid right) => !left.Equals(right);
        public override string ToString() => $"SubmitBid {{ Company = {Company}, Lot = {Lot}, Bid = {Bid} }}";
        public int CommandId => 16;
    }
    public readonly struct ApplyMergerReview : System.IEquatable<ApplyMergerReview>, ICommand
    {
        public EntityId Company { get; }
        public EntityId Target { get; }
        public ApplyMergerReview(EntityId Company, EntityId Target)
        {
            this.Company = Company;
            this.Target = Target;
        }
        public void Deconstruct(out EntityId Company, out EntityId Target)
        {
            Company = this.Company;
            Target = this.Target;
        }
        public bool Equals(ApplyMergerReview other) => System.Collections.Generic.EqualityComparer<EntityId>.Default.Equals(Company, other.Company) && System.Collections.Generic.EqualityComparer<EntityId>.Default.Equals(Target, other.Target);
        public override bool Equals(object? obj) => obj is ApplyMergerReview other && Equals(other);
        public override int GetHashCode() { unchecked { return (System.Collections.Generic.EqualityComparer<EntityId>.Default.GetHashCode(Company!)) * -1521134295 + System.Collections.Generic.EqualityComparer<EntityId>.Default.GetHashCode(Target!); } }
        public static bool operator ==(ApplyMergerReview left, ApplyMergerReview right) => left.Equals(right);
        public static bool operator !=(ApplyMergerReview left, ApplyMergerReview right) => !left.Equals(right);
        public override string ToString() => $"ApplyMergerReview {{ Company = {Company}, Target = {Target} }}";
        public int CommandId => 17;
    }
    public readonly struct AcceptRemedyOrWithdraw : System.IEquatable<AcceptRemedyOrWithdraw>, ICommand
    {
        public EntityId Company { get; }
        public EntityId Case { get; }
        public bool IsWithdraw { get; }
        public AcceptRemedyOrWithdraw(EntityId Company, EntityId Case, bool IsWithdraw)
        {
            this.Company = Company;
            this.Case = Case;
            this.IsWithdraw = IsWithdraw;
        }
        public void Deconstruct(out EntityId Company, out EntityId Case, out bool IsWithdraw)
        {
            Company = this.Company;
            Case = this.Case;
            IsWithdraw = this.IsWithdraw;
        }
        public bool Equals(AcceptRemedyOrWithdraw other) => System.Collections.Generic.EqualityComparer<EntityId>.Default.Equals(Company, other.Company) && System.Collections.Generic.EqualityComparer<EntityId>.Default.Equals(Case, other.Case) && System.Collections.Generic.EqualityComparer<bool>.Default.Equals(IsWithdraw, other.IsWithdraw);
        public override bool Equals(object? obj) => obj is AcceptRemedyOrWithdraw other && Equals(other);
        public override int GetHashCode() { unchecked { return ((System.Collections.Generic.EqualityComparer<EntityId>.Default.GetHashCode(Company!)) * -1521134295 + System.Collections.Generic.EqualityComparer<EntityId>.Default.GetHashCode(Case!)) * -1521134295 + System.Collections.Generic.EqualityComparer<bool>.Default.GetHashCode(IsWithdraw!); } }
        public static bool operator ==(AcceptRemedyOrWithdraw left, AcceptRemedyOrWithdraw right) => left.Equals(right);
        public static bool operator !=(AcceptRemedyOrWithdraw left, AcceptRemedyOrWithdraw right) => !left.Equals(right);
        public override string ToString() => $"AcceptRemedyOrWithdraw {{ Company = {Company}, Case = {Case}, IsWithdraw = {IsWithdraw} }}";
        public int CommandId => 18;
    }
    public readonly struct StartComplianceAction : System.IEquatable<StartComplianceAction>, ICommand
    {
        public EntityId Company { get; }
        public EntityId Case { get; }
        public StartComplianceAction(EntityId Company, EntityId Case)
        {
            this.Company = Company;
            this.Case = Case;
        }
        public void Deconstruct(out EntityId Company, out EntityId Case)
        {
            Company = this.Company;
            Case = this.Case;
        }
        public bool Equals(StartComplianceAction other) => System.Collections.Generic.EqualityComparer<EntityId>.Default.Equals(Company, other.Company) && System.Collections.Generic.EqualityComparer<EntityId>.Default.Equals(Case, other.Case);
        public override bool Equals(object? obj) => obj is StartComplianceAction other && Equals(other);
        public override int GetHashCode() { unchecked { return (System.Collections.Generic.EqualityComparer<EntityId>.Default.GetHashCode(Company!)) * -1521134295 + System.Collections.Generic.EqualityComparer<EntityId>.Default.GetHashCode(Case!); } }
        public static bool operator ==(StartComplianceAction left, StartComplianceAction right) => left.Equals(right);
        public static bool operator !=(StartComplianceAction left, StartComplianceAction right) => !left.Equals(right);
        public override string ToString() => $"StartComplianceAction {{ Company = {Company}, Case = {Case} }}";
        public int CommandId => 19;
    }
    public readonly struct FileLobbyCampaign : System.IEquatable<FileLobbyCampaign>, ICommand
    {
        public EntityId Company { get; }
        public int SubjectKind { get; }
        public long Key0 { get; }
        public long Key1 { get; }
        public Money Budget { get; }
        public int Duration { get; }
        public FileLobbyCampaign(EntityId Company, int SubjectKind, long Key0, long Key1, Money Budget, int Duration)
        {
            this.Company = Company;
            this.SubjectKind = SubjectKind;
            this.Key0 = Key0;
            this.Key1 = Key1;
            this.Budget = Budget;
            this.Duration = Duration;
        }
        public void Deconstruct(out EntityId Company, out int SubjectKind, out long Key0, out long Key1, out Money Budget, out int Duration)
        {
            Company = this.Company;
            SubjectKind = this.SubjectKind;
            Key0 = this.Key0;
            Key1 = this.Key1;
            Budget = this.Budget;
            Duration = this.Duration;
        }
        public bool Equals(FileLobbyCampaign other) => System.Collections.Generic.EqualityComparer<EntityId>.Default.Equals(Company, other.Company) && System.Collections.Generic.EqualityComparer<int>.Default.Equals(SubjectKind, other.SubjectKind) && System.Collections.Generic.EqualityComparer<long>.Default.Equals(Key0, other.Key0) && System.Collections.Generic.EqualityComparer<long>.Default.Equals(Key1, other.Key1) && System.Collections.Generic.EqualityComparer<Money>.Default.Equals(Budget, other.Budget) && System.Collections.Generic.EqualityComparer<int>.Default.Equals(Duration, other.Duration);
        public override bool Equals(object? obj) => obj is FileLobbyCampaign other && Equals(other);
        public override int GetHashCode() { unchecked { return (((((System.Collections.Generic.EqualityComparer<EntityId>.Default.GetHashCode(Company!)) * -1521134295 + System.Collections.Generic.EqualityComparer<int>.Default.GetHashCode(SubjectKind!)) * -1521134295 + System.Collections.Generic.EqualityComparer<long>.Default.GetHashCode(Key0!)) * -1521134295 + System.Collections.Generic.EqualityComparer<long>.Default.GetHashCode(Key1!)) * -1521134295 + System.Collections.Generic.EqualityComparer<Money>.Default.GetHashCode(Budget!)) * -1521134295 + System.Collections.Generic.EqualityComparer<int>.Default.GetHashCode(Duration!); } }
        public static bool operator ==(FileLobbyCampaign left, FileLobbyCampaign right) => left.Equals(right);
        public static bool operator !=(FileLobbyCampaign left, FileLobbyCampaign right) => !left.Equals(right);
        public override string ToString() => $"FileLobbyCampaign {{ Company = {Company}, SubjectKind = {SubjectKind}, Key0 = {Key0}, Key1 = {Key1}, Budget = {Budget}, Duration = {Duration} }}";
        public int CommandId => 20;
    }
    public readonly struct CancelLobbyCampaign : System.IEquatable<CancelLobbyCampaign>, ICommand
    {
        public EntityId Company { get; }
        public EntityId Campaign { get; }
        public CancelLobbyCampaign(EntityId Company, EntityId Campaign)
        {
            this.Company = Company;
            this.Campaign = Campaign;
        }
        public void Deconstruct(out EntityId Company, out EntityId Campaign)
        {
            Company = this.Company;
            Campaign = this.Campaign;
        }
        public bool Equals(CancelLobbyCampaign other) => System.Collections.Generic.EqualityComparer<EntityId>.Default.Equals(Company, other.Company) && System.Collections.Generic.EqualityComparer<EntityId>.Default.Equals(Campaign, other.Campaign);
        public override bool Equals(object? obj) => obj is CancelLobbyCampaign other && Equals(other);
        public override int GetHashCode() { unchecked { return (System.Collections.Generic.EqualityComparer<EntityId>.Default.GetHashCode(Company!)) * -1521134295 + System.Collections.Generic.EqualityComparer<EntityId>.Default.GetHashCode(Campaign!); } }
        public static bool operator ==(CancelLobbyCampaign left, CancelLobbyCampaign right) => left.Equals(right);
        public static bool operator !=(CancelLobbyCampaign left, CancelLobbyCampaign right) => !left.Equals(right);
        public override string ToString() => $"CancelLobbyCampaign {{ Company = {Company}, Campaign = {Campaign} }}";
        public int CommandId => 21;
    }
    public readonly struct ApplyLicenseRenewal : System.IEquatable<ApplyLicenseRenewal>, ICommand
    {
        public EntityId Company { get; }
        public EntityId License { get; }
        public ApplyLicenseRenewal(EntityId Company, EntityId License)
        {
            this.Company = Company;
            this.License = License;
        }
        public void Deconstruct(out EntityId Company, out EntityId License)
        {
            Company = this.Company;
            License = this.License;
        }
        public bool Equals(ApplyLicenseRenewal other) => System.Collections.Generic.EqualityComparer<EntityId>.Default.Equals(Company, other.Company) && System.Collections.Generic.EqualityComparer<EntityId>.Default.Equals(License, other.License);
        public override bool Equals(object? obj) => obj is ApplyLicenseRenewal other && Equals(other);
        public override int GetHashCode() { unchecked { return (System.Collections.Generic.EqualityComparer<EntityId>.Default.GetHashCode(Company!)) * -1521134295 + System.Collections.Generic.EqualityComparer<EntityId>.Default.GetHashCode(License!); } }
        public static bool operator ==(ApplyLicenseRenewal left, ApplyLicenseRenewal right) => left.Equals(right);
        public static bool operator !=(ApplyLicenseRenewal left, ApplyLicenseRenewal right) => !left.Equals(right);
        public override string ToString() => $"ApplyLicenseRenewal {{ Company = {Company}, License = {License} }}";
        public int CommandId => 22;
    }
    public readonly struct RespondToMinorEvent : System.IEquatable<RespondToMinorEvent>, ICommand
    {
        public EntityId Company { get; }
        public EntityId Event { get; }
        public int Choice { get; }
        public RespondToMinorEvent(EntityId Company, EntityId Event, int Choice)
        {
            this.Company = Company;
            this.Event = Event;
            this.Choice = Choice;
        }
        public void Deconstruct(out EntityId Company, out EntityId Event, out int Choice)
        {
            Company = this.Company;
            Event = this.Event;
            Choice = this.Choice;
        }
        public bool Equals(RespondToMinorEvent other) => System.Collections.Generic.EqualityComparer<EntityId>.Default.Equals(Company, other.Company) && System.Collections.Generic.EqualityComparer<EntityId>.Default.Equals(Event, other.Event) && System.Collections.Generic.EqualityComparer<int>.Default.Equals(Choice, other.Choice);
        public override bool Equals(object? obj) => obj is RespondToMinorEvent other && Equals(other);
        public override int GetHashCode() { unchecked { return ((System.Collections.Generic.EqualityComparer<EntityId>.Default.GetHashCode(Company!)) * -1521134295 + System.Collections.Generic.EqualityComparer<EntityId>.Default.GetHashCode(Event!)) * -1521134295 + System.Collections.Generic.EqualityComparer<int>.Default.GetHashCode(Choice!); } }
        public static bool operator ==(RespondToMinorEvent left, RespondToMinorEvent right) => left.Equals(right);
        public static bool operator !=(RespondToMinorEvent left, RespondToMinorEvent right) => !left.Equals(right);
        public override string ToString() => $"RespondToMinorEvent {{ Company = {Company}, Event = {Event}, Choice = {Choice} }}";
        public int CommandId => 23;
    }
    public readonly struct SetDelegation : System.IEquatable<SetDelegation>, ICommand
    {
        public EntityId Company { get; }
        public int Index { get; }
        public bool On { get; }
        public Fx Param { get; }
        public SetDelegation(EntityId Company, int Index, bool On, Fx Param)
        {
            this.Company = Company;
            this.Index = Index;
            this.On = On;
            this.Param = Param;
        }
        public void Deconstruct(out EntityId Company, out int Index, out bool On, out Fx Param)
        {
            Company = this.Company;
            Index = this.Index;
            On = this.On;
            Param = this.Param;
        }
        public bool Equals(SetDelegation other) => System.Collections.Generic.EqualityComparer<EntityId>.Default.Equals(Company, other.Company) && System.Collections.Generic.EqualityComparer<int>.Default.Equals(Index, other.Index) && System.Collections.Generic.EqualityComparer<bool>.Default.Equals(On, other.On) && System.Collections.Generic.EqualityComparer<Fx>.Default.Equals(Param, other.Param);
        public override bool Equals(object? obj) => obj is SetDelegation other && Equals(other);
        public override int GetHashCode() { unchecked { return (((System.Collections.Generic.EqualityComparer<EntityId>.Default.GetHashCode(Company!)) * -1521134295 + System.Collections.Generic.EqualityComparer<int>.Default.GetHashCode(Index!)) * -1521134295 + System.Collections.Generic.EqualityComparer<bool>.Default.GetHashCode(On!)) * -1521134295 + System.Collections.Generic.EqualityComparer<Fx>.Default.GetHashCode(Param!); } }
        public static bool operator ==(SetDelegation left, SetDelegation right) => left.Equals(right);
        public static bool operator !=(SetDelegation left, SetDelegation right) => !left.Equals(right);
        public override string ToString() => $"SetDelegation {{ Company = {Company}, Index = {Index}, On = {On}, Param = {Param} }}";
        public int CommandId => 24;
    }
    public readonly struct ExecuteIpo : System.IEquatable<ExecuteIpo>, ICommand
    {
        public EntityId Company { get; }
        public long PublicShares { get; }
        public ExecuteIpo(EntityId Company, long PublicShares)
        {
            this.Company = Company;
            this.PublicShares = PublicShares;
        }
        public void Deconstruct(out EntityId Company, out long PublicShares)
        {
            Company = this.Company;
            PublicShares = this.PublicShares;
        }
        public bool Equals(ExecuteIpo other) => System.Collections.Generic.EqualityComparer<EntityId>.Default.Equals(Company, other.Company) && System.Collections.Generic.EqualityComparer<long>.Default.Equals(PublicShares, other.PublicShares);
        public override bool Equals(object? obj) => obj is ExecuteIpo other && Equals(other);
        public override int GetHashCode() { unchecked { return (System.Collections.Generic.EqualityComparer<EntityId>.Default.GetHashCode(Company!)) * -1521134295 + System.Collections.Generic.EqualityComparer<long>.Default.GetHashCode(PublicShares!); } }
        public static bool operator ==(ExecuteIpo left, ExecuteIpo right) => left.Equals(right);
        public static bool operator !=(ExecuteIpo left, ExecuteIpo right) => !left.Equals(right);
        public override string ToString() => $"ExecuteIpo {{ Company = {Company}, PublicShares = {PublicShares} }}";
        public int CommandId => 25;
    }
    public readonly struct AdvanceTick : System.IEquatable<AdvanceTick>, ICommand
    {
        public bool Equals(AdvanceTick other) => true;
        public override bool Equals(object? obj) => obj is AdvanceTick other && Equals(other);
        public override int GetHashCode() => 0;
        public static bool operator ==(AdvanceTick left, AdvanceTick right) => left.Equals(right);
        public static bool operator !=(AdvanceTick left, AdvanceTick right) => !left.Equals(right);
        public override string ToString() => $"AdvanceTick {{ }}";
        public int CommandId => 26;
    }
    public readonly struct RespondToUsoDesignation : System.IEquatable<RespondToUsoDesignation>, ICommand
    {
        public EntityId Company { get; }
        public int Market { get; }
        public RespondToUsoDesignation(EntityId Company, int Market)
        {
            this.Company = Company;
            this.Market = Market;
        }
        public void Deconstruct(out EntityId Company, out int Market)
        {
            Company = this.Company;
            Market = this.Market;
        }
        public bool Equals(RespondToUsoDesignation other) => System.Collections.Generic.EqualityComparer<EntityId>.Default.Equals(Company, other.Company) && System.Collections.Generic.EqualityComparer<int>.Default.Equals(Market, other.Market);
        public override bool Equals(object? obj) => obj is RespondToUsoDesignation other && Equals(other);
        public override int GetHashCode() { unchecked { return (System.Collections.Generic.EqualityComparer<EntityId>.Default.GetHashCode(Company!)) * -1521134295 + System.Collections.Generic.EqualityComparer<int>.Default.GetHashCode(Market!); } }
        public static bool operator ==(RespondToUsoDesignation left, RespondToUsoDesignation right) => left.Equals(right);
        public static bool operator !=(RespondToUsoDesignation left, RespondToUsoDesignation right) => !left.Equals(right);
        public override string ToString() => $"RespondToUsoDesignation {{ Company = {Company}, Market = {Market} }}";
        public int CommandId => 27;
    }
    public readonly struct SaveOrLoadGame : System.IEquatable<SaveOrLoadGame>, ICommand
    {
        public int Slot { get; }
        public bool IsLoad { get; }
        public SaveOrLoadGame(int Slot, bool IsLoad)
        {
            this.Slot = Slot;
            this.IsLoad = IsLoad;
        }
        public void Deconstruct(out int Slot, out bool IsLoad)
        {
            Slot = this.Slot;
            IsLoad = this.IsLoad;
        }
        public bool Equals(SaveOrLoadGame other) => System.Collections.Generic.EqualityComparer<int>.Default.Equals(Slot, other.Slot) && System.Collections.Generic.EqualityComparer<bool>.Default.Equals(IsLoad, other.IsLoad);
        public override bool Equals(object? obj) => obj is SaveOrLoadGame other && Equals(other);
        public override int GetHashCode() { unchecked { return (System.Collections.Generic.EqualityComparer<int>.Default.GetHashCode(Slot!)) * -1521134295 + System.Collections.Generic.EqualityComparer<bool>.Default.GetHashCode(IsLoad!); } }
        public static bool operator ==(SaveOrLoadGame left, SaveOrLoadGame right) => left.Equals(right);
        public static bool operator !=(SaveOrLoadGame left, SaveOrLoadGame right) => !left.Equals(right);
        public override string ToString() => $"SaveOrLoadGame {{ Slot = {Slot}, IsLoad = {IsLoad} }}";
        public int CommandId => 28;
    }

    /// <summary>拒否理由コード。例外にしない（40-01 §5.2 規約 3）。</summary>
    public enum ReasonCode
    {
        None = 0,
        NoLicenseForGeneration = 1,   // AUC-16 / FR-205
        CapexCapExceeded = 2,         // 40-01 §3.3
        AlreadyBid = 3,               // AUC-7
        PositionLimitExceeded = 4,    // 32 §5.1（全量拒否）
        AuthorizedCapitalExceeded = 5,
        BlackoutWindow = 6,
        InsufficientCash = 7,
        NotListed = 8,
        UnknownCompany = 9,

        NotEligible = 10,
        /// <summary>AUC-8: b &lt; R（リザーブプライス未満）。</summary>
        BelowReserve = 11,
        /// <summary>FR-408: b &gt; B̄。**プレイヤーにのみ適用する**（41 #78 はプレイヤーの事前内部決定）。</summary>
        AboveSelfCap = 12,
        /// <summary>AUC-36: b &gt; C_i − K_duty,i（入札余力から最初の段の義務の不足を引いた額）。</summary>
        NoCapacity = 13,
        /// <summary>AUC-8b／AUC-8b-2: ceil(γ_bond × b) &gt; FreeCash。</summary>
        NoBondCash = 14,
        /// <summary>
        /// **AUC-3**: 入札は `t ≡ 18 (mod 20)` の 1 回のみ受け付ける（臨時は phase 5）。
        /// **`40-03` §3.5 の 6 条件はこの受理条件を落としていた**（→ 判定記録 F-22）。
        /// </summary>
        NotBidPhase = 15,
        BidCapNegative = 16,
        /// <summary>KI-1578: 適格性（NotEligible）とは別原因。</summary>
        BidLotNotFound = 17,
        /// <summary>KI-1691: 敷設停止処分（`DeploymentHalt`）はプール排他（NotEligible）とは別原因。</summary>
        BidDeploymentHalted = 18,

        AdBudgetOutOfRange = 20,

        /// <summary>
        /// **Phase C① `SwitchGeneration`**: `TargetGenMix` が定義域の外（本担当の判断で
        /// `contracts/commands-events` C-04 と同じ「bp（0〜10,000）」を採用。単位の根拠は
        /// `Commands.cs` の `SwitchGeneration` 型 doc・判定記録 92 §2）。**`0 ≤ bp ≤ 10,000`。**
        /// `#22 current_gen` の genmix（`QualityIndex.GenMix`）と同じ `[0,1]` の定義域を bp で表す。
        /// **20 番台（経済）の続番**（`docs/core/economy.md` §4.5 の genmix・§5 の設備・世代は
        /// `40-01`／`Economy` が扱う経済量であり、`AdBudgetOutOfRange` と同じ範疇に属する）。
        /// </summary>
        GenMixOutOfRange = 21,

        // ── C-24 SetDelegation（`G-1`／`G-2`。判定記録 98）。20 番台（経済）の続番 ─────
        /// <summary>`Index` が許可 6 項目の範囲外（`contracts/commands-events` §1.1.6。0..5）。</summary>
        DelegationIndexOutOfRange = 22,
        /// <summary>委任は自社（プレイヤー）にのみ許可される（`docs/core/game-design.md` §8 の文脈。AI 会社への委任設定は無い）。</summary>
        DelegationNotPlayerCompany = 23,

        WageIndexOutOfRange = 24,

        GovBondCapExceeded = 25,
        LoanCovenantCapExceeded = 26,

        NotPlayerCompany = 27,
        /// <summary>`Verdict.SelfIssuer`: 自社株は建玉に入らない（`32` §4.5・`FR-869`）。</summary>
        SelfIssuer = 28,
        /// <summary>`Verdict.NonPositiveQuantity`: 数量が非正、または約定代金が 0（インパクト式の丸めで実質 0 になる場合を含む）。</summary>
        NonPositiveQuantity = 29,
        /// <summary>`Verdict.ShortSaleNotAllowed`: 保有株数を超える売り（空売り不採用。`FR-806`）。</summary>
        ShortSaleNotAllowed = 30,
        /// <summary>`Verdict.PoolBudgetInsufficient`: 売りの代金がプールの受入枠 `ω_liq·Pool_t` の残余を超える（`32` §5.3。全量拒否）。</summary>
        PoolBudgetInsufficient = 31,
        /// <summary>`Verdict.OutOfImpactDomain`: 価格インパクトの定義域外（`|λ·A/S| ≤ 8.0`。`32` §4.2.1 (2)）。</summary>
        OutOfImpactDomain = 32,

        PlanPriceNegative = 33,
        /// <summary>**C-06 `DeclareDividend`**: `Amount` が非正（`amount &le; 0`）。</summary>
        DividendAmountNotPositive = 34,
        /// <summary>**C-06 `DeclareDividend`**: INV-E1 上限（直近ティック純利益基準）でゼロまで減額（KI-1324）。</summary>
        DividendCapZero = 35,
        /// <summary>**C-06 `DeclareDividend`**: 分配可能額（会社法 461 条・`BusinessEconomy.DistributableAmount`）でゼロまで減額。</summary>
        DividendNoDistributable = 38,
        /// <summary>KI-1692: REG-1 料金上限（NotEligibleとは別原因）。</summary>
        PriceAboveRegulatedCap = 36,
        /// <summary>KI-1692: REG-8 USO撤退制限（NotEligibleとは別原因）。</summary>
        UsoWithdrawalBlocked = 37,

        LobbyCampaignInvalid = 40,
        /// <summary>C-S9-i: L &lt; L_min のキャンペーンは開始できない（33 §5.5）。</summary>
        LobbyBudgetBelowMin = 41,
        /// <summary>LOB-12: 周期あたり 2 本・同時並行 1 本の上限。</summary>
        LobbyCampaignLimit = 42,
        /// <summary>LOB-3: 中止対象のキャンペーンが存在しない。</summary>
        LobbyCampaignNotFound = 43,

        MergerOnePerEpoch = 44,
        /// <summary>AT-5: 審査の対象は上場 AI 競合 3 社の買収のみ。</summary>
        MergerTargetNotListedAi = 45,
        /// <summary>AT-6b: 審査申請手数料（想定対価の 0.5%）を支払えない。</summary>
        MergerCannotPayFilingFee = 46,
        /// <summary>買収社が不正（非プレイヤー）。§6.5 により AI どうしの M&amp;A は実装しない。</summary>
        MergerAcquirerNotEligible = 47,
        /// <summary>C-18: `Case` が存在しない、または当該会社の案件ではない。</summary>
        MergerCaseNotFound = 48,
        /// <summary>C-18: 案件が意思決定を受け付ける状態にない（受諾は `RemedyPending` のみ可）。</summary>
        MergerCaseNotPending = 49,
        MergerReviewPending = 50,

        MinorEventNotFound = 60,
        /// <summary>C-23: 対象イベントは既に解決済み（二重応答）。</summary>
        MinorEventAlreadyResolved = 61,
        /// <summary>C-23: `Choice` がカタログ行の選択肢数の範囲外。</summary>
        MinorEventChoiceOutOfRange = 62,
        /// <summary>小粒事象はプレイヤーにのみ発生する（`docs/core/game-design.md` §11.1）。AI 会社への応答は拒否する。</summary>
        MinorEventNotPlayerCompany = 63,

        CapitalSharesNotPositive = 70,
        /// <summary>`CapitalRejectReason.NoAuthorizedCapital`（`32` §9.3）: 発行承認枠が無い状態での増資申請。</summary>
        CapitalNoAuthorizedCapital = 71,
        /// <summary>`CapitalRejectReason.BuybackRateCap`（`32` §9.4）: 期間あたり取得量上限により買付余地が無い。</summary>
        CapitalBuybackRateCap = 72,
        /// <summary>`CapitalRejectReason.FloatRatioGuard`（`32` §14.1）: 最低流通株式比率を割り込む自社株買い。</summary>
        CapitalFloatRatioGuard = 73,
        /// <summary>`AuthRejectReason.ExceedsGMax`（`32` §9.3）: 付議株数が `g_max = 0.07·S` を超過。</summary>
        CapitalAuthExceedsGMax = 74,
        /// <summary>`AuthRejectReason.AlreadyOutstanding`（`32` §9.3・FR-849①）: 既に付議済み・発効中の発行承認枠がある間の重複付議。</summary>
        CapitalAuthAlreadyOutstanding = 75,
        /// <summary>`CapitalRejectReason.PoolCapacity`（`32` §5.5）: 増資の払込額がプールの受入枠 ω_liq·Pool_t の残余を超過。</summary>
        CapitalPoolCapacity = 76,

        // KI-1578: IpoWiring.ProposeResultの6原因を個別コードにする。
        IpoNotPlayerCompany = 80,
        IpoAlreadyListed = 81,
        IpoAlreadyPending = 82,
        IpoNonPositiveShares = 83,
        IpoBlackout = 84,
        IpoPoolTooThin = 85,

        NotImplemented = 90,

        /// <summary>**C-02 `PlaceCapex`**: 該当世代の有効な免許はあるが、制裁第 4 段（新規敷設停止）でその敷設が許されない。免許が無い拒否（<see cref="NoLicenseForGeneration"/>）とは別原因。`BidDeploymentHalted` の対。</summary>
        CapexDeploymentHalted = 91,
    }

    public readonly struct Rejection : System.IEquatable<Rejection>
    {
        public int CommandIndex { get; }
        public ReasonCode Reason { get; }
        public string Detail { get; }
        public Rejection(int CommandIndex, ReasonCode Reason, string Detail)
        {
            this.CommandIndex = CommandIndex;
            this.Reason = Reason;
            this.Detail = Detail;
        }
        public void Deconstruct(out int CommandIndex, out ReasonCode Reason, out string Detail)
        {
            CommandIndex = this.CommandIndex;
            Reason = this.Reason;
            Detail = this.Detail;
        }
        public bool Equals(Rejection other) => System.Collections.Generic.EqualityComparer<int>.Default.Equals(CommandIndex, other.CommandIndex) && System.Collections.Generic.EqualityComparer<ReasonCode>.Default.Equals(Reason, other.Reason) && System.Collections.Generic.EqualityComparer<string>.Default.Equals(Detail, other.Detail);
        public override bool Equals(object? obj) => obj is Rejection other && Equals(other);
        public static bool operator ==(Rejection left, Rejection right) => left.Equals(right);
        public static bool operator !=(Rejection left, Rejection right) => !left.Equals(right);
        public override string ToString() => $"Rejection {{ CommandIndex = {CommandIndex}, Reason = {Reason}, Detail = {Detail} }}";
        /// <summary>
        /// C9: record の自動生成 GetHashCode は `EqualityComparer&lt;string&gt;::GetHashCode` を呼ぶ。
        /// .NET の文字列ハッシュはプロセスごとにランダム化されるため、自動生成のままだと
        /// Carrier.Core に非決定的ハッシュの経路が残る（禁止 API 検査が実際に検出した）。
        /// `Detail` は診断用の文字列であり状態の導出に用いないため、ハッシュから除外する。
        /// </summary>
        public override int GetHashCode() => (CommandIndex * 397) ^ (int)Reason;
    
    }

    /// <summary>UI・チュートリアル・実績が購読する。[NonDisclosure] の値を載せない（40-01 §5.4）。</summary>
    public abstract record GameEvent
    {
        public sealed record TickAdvanced(TickIndex Tick) : GameEvent;
        public sealed record CommandRejected(int Index, ReasonCode Reason) : GameEvent;
        public sealed record CapexPlaced(EntityId Company, Money Amount) : GameEvent;
    }

    public sealed class EventBuffer
    {
        private readonly List<GameEvent> _events = new List<GameEvent>();
        public void Add(GameEvent e) => _events.Add(e);
        public IReadOnlyList<GameEvent> Items => _events;
        public void Clear() => _events.Clear();
    }
}
