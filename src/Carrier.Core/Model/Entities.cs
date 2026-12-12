using System;

namespace Carrier.Core.Model
{
    // ── 列挙（値は明示的に固定・並べ替え禁止。data/types-ids §1.2）─────────────
    public enum Difficulty { Standard = 0, Challenge = 1, Harsh = 2 }
    public enum Regime { LIB = 0, SOC = 1, IND = 2 }
    public enum Stage { Founding = 0, Growth = 1, National = 2 }
    public enum CompanyKind { Player = 0, Ai = 1 }
    public enum Rating { AAA = 0, AA = 1, A = 2, BBB = 3, BB = 4, B = 5, CCC = 6, D = 7 }
    public enum LicenseStatus { Active = 0, Returned = 1, Revoked = 2, Expired = 3 }
    public enum PoolKind { Normal = 0, SetAside = 1 }
    public enum RulingKind { Tariff = 0, Access = 1, Spectrum = 2, Uso = 3, Conduct = 4 }
    public enum MergerState { Filed = 0, UnderReview = 1, Approved = 2, Rejected = 3, Withdrawn = 4, RemedyPending = 5 }
    public enum MinorEventKind { Failure = 0, LocalPriceCut = 1, Complaint = 2, Poaching = 3, RegulatoryInquiry = 4 }
    /// <summary>
    /// (A) ショートスイングの対象取引（32 §7.2 の完全列挙）。
    /// data/gamestate-catalog #49 は `kind(A1..A8)` と記すが、**32 §7.2 は A9 を明示的に列挙し**、
    /// 「**この脚を落とすと『高値で増資 → 自社株を大量保有する AI 競合を買収』で (A) を迂回できる**」
    /// と述べている（A10 は「該当なし」であり対象ではないため、対象は A1〜A9 の 9 件）。
    /// **上位（32）を正とし、カタログ側の食い違いは判定記録 67 §4 の欠陥 DF-3 として登録した。**
    /// </summary>
    public enum TradeKind { A1 = 1, A2 = 2, A3 = 3, A4 = 4, A5 = 5, A6 = 6, A7 = 7, A8 = 8, A9 = 9 }

    // ── 14 エンティティ型・内部フィールド計 84（data/gamestate-catalog §3.13）────

    /// <summary>Company: 6 フィールド。</summary>
    public struct Company
    {
        public EntityId Id;                 // 1
        public CompanyKind Kind;            // 2
        public bool Listed;                 // 3
        public bool Active;                 // 4
        public TickIndex EntryTick;         // 5
        /// <summary>生涯フラグ。単調（I-7f）。倒産・退出でも false に戻さない。</summary>
        public bool EverHeldLicense;        // 6
    }

    /// <summary>Milestone: 3 フィールド。</summary>
    public struct Milestone
    {
        public TickIndex Deadline;          // 1
        public Fx TargetCov;                // 2
        public bool Met;                    // 3
    }

    /// <summary>License: 16 フィールド。免許は帯域単位・全国 1 枚（裁定 1）。</summary>
    public struct License
    {
        public EntityId Id;                 // 1
        public EntityId Holder;             // 2
        public LicenseStatus Status;        // 3
        public int Band;                    // 4
        public int Gen;                     // 5
        public TickIndex Expiry;            // 6
        public int Tier;                    // 7
        public Milestone[] Milestones;      // 8
        public int Violations;              // 9
        /// <summary>更新回。PL-12 規律 2 の鍵要素（返上→再入札で前進させない）。</summary>
        public int RenewalCount;            // 10
        /// <summary>制裁ラダー。== 4 が敷設停止（LIC-10。deployment_halted は [Derived]）。</summary>
        public int SanctionStep;            // 11
        public Money VPubFrozen;            // 12
        public TickIndex GrantedTick;       // 13
        public TickIndex SanctionEnteredTick;      // 14
        public int ViolationsAtStep4Entry;         // 15

        public int CurrentSanctionStep;            // 16
        /// <summary>この免許の取得原価（落札代金・更新料。A-05 の内訳）。満了・剥奪・返上で 0 に戻す。</summary>
        public Money BookCost;                     // 17
        /// <summary>この免許の償却累計（正の値。A-06 の内訳）。残存ティックで定額に償却し、満了の前の期に原価に達する。</summary>
        public Money BookAmort;                    // 18
    }

    /// <summary>Lot: 8 フィールド。</summary>
    public struct Lot
    {
        public EntityId Id;                 // 1
        public int Band;                    // 2
        public int Gen;                     // 3
        public PoolKind PoolKind;           // 4
        public Money VPub;                  // 5
        public Money Reserve;               // 6
        public int Tier;                    // 7
        public Money KBuildout;             // 8
    }

    /// <summary>RulingCase: 6 フィールド。a・c・u は [NonDisclosure]。</summary>
    public struct RulingCase
    {
        public EntityId Id;                 // 1
        public TickIndex SlotTick;          // 2
        public RulingKind Kind;             // 3
        [NonDisclosure] public Fx A;        // 4
        [NonDisclosure] public Fx C;        // 5
        public bool Resolved;               // 6
    }

    public struct MergerCase
    {
        public EntityId Id;                 // 1
        public EntityId Target;             // 2
        public TickIndex ApplyTick;         // 3
        [NonDisclosure] public Fx A;        // 4
        [NonDisclosure] public Fx C;        // 5
        public MergerState State;           // 6
        /// <summary>マーケットごとの譲渡比率（bp。`RemedyPlanner.RemedyPlan.DivestBp` の写し）。</summary>
        public long[] DivestBp;             // 7
        /// <summary>マーケットごとの譲渡先（`EntityId.None` ＝ 譲渡不要）。</summary>
        public EntityId[] Buyer;            // 8
        /// <summary>AT-15: 追加で免許の返上を課すか。</summary>
        public bool RequiresLicenseSurrender;      // 9
        /// <summary>返上対象の免許（`RequiresLicenseSurrender` が真のときのみ有効）。</summary>
        public EntityId SurrenderedLicense;        // 10
    }

    /// <summary>LobbyCampaign: 9 フィールド。</summary>
    public struct LobbyCampaign
    {
        public EntityId Id;                 // 1
        /// <summary>種別コード 1＝重要規制裁定／2＝独禁審査／3＝免許更新審査（LOB-6b）。</summary>
        public int SubjectKind;             // 2
        public long SubjectKey0;            // 3
        public long SubjectKey1;            // 4
        public Money Budget;                // 5
        public int Duration;                // 6
        public Money Spent;                 // 7
        [NonDisclosure] public Fx PSuccess; // 8
        public bool Exposed;                // 9
    }

    public struct MinorEvent
    {
        public EntityId Id;                 // 1
        public MinorEventKind Kind;         // 2
        public EntityId Target;             // 3
        public TickIndex RaisedTick;        // 4
        public bool Resolved;               // 5
        public int Variant;                 // 6（新設。1〜3）
        public int Choice;                  // 7（新設。未解決は -1）
    }

    /// <summary>CapexOrder: 5 フィールド。</summary>
    public struct CapexOrder
    {
        public EntityId Company;            // 1
        public EntityId Market;             // 2
        public int Gen;                     // 3
        public Money Amount;                // 4
        public TickIndex OrderTick;         // 5
    }

    /// <summary>DelegationExec: 4 フィールド。Tick のいかなる規則の入力にもならない。</summary>
    public struct DelegationExec
    {
        public TickIndex Tick;              // 1
        public int Item;                    // 2
        public int CommandId;               // 3
        public Money Amount;                // 4
    }

    public struct LogEntry
    {
        public TickIndex Tick;              // 1
        public int Kind;                    // 2
        public int A0;                      // 3
        public int A1;                      // 4
        public long V;                      // 5
    }

    /// <summary>BondLot: 3 フィールド。満期 L_gb = 20 ティック。</summary>
    public struct BondLot
    {
        public Money Face;                  // 1
        public TickIndex IssueTick;         // 2
        public Money Accrued;               // 3
    }

    /// <summary>TradeRecord: 5 フィールド。(A) ショートスイングの判定に必須。</summary>
    public struct TradeRecord
    {
        public TickIndex Tick;              // 1
        public TradeKind Kind;              // 2
        public EntityId Issuer;             // 3
        public long Qty;                    // 4
        public Money UnitPrice;             // 5
    }

    /// <summary>ScoreAcc: 5 フィールド。全期間保持の例外 (b)。</summary>
    public struct ScoreAcc
    {
        public TickIndex AchievedTick;      // 1
        public int SanctionGe2Count;        // 2
        public int LicenseRevokedCount;     // 3
        public int LobbyExposedCount;       // 4
        public Fx RoicMa40;                 // 5
    }

    public struct AuctionLossRecovery
    {
        /// <summary>直近の喪失ティック。`null` ＝ まだ一度も発生していない。</summary>
        public TickIndex? LossTick;         // 1
        /// <summary>そのティック時点の全国品質指数（`QualityIndex.NationalPopWeightedQuality`）。</summary>
        public Fx QualityAtLoss;            // 2
    }

    /// <summary>
    /// AUC-17f（新しい世代の最初の競りで負けた自社への追加の 1 枚）の状態。既定値は「印なし・予告なし」。
    /// </summary>
    public struct SecondChanceState
    {
        /// <summary>bit g: 創業の後に世代 g の通常オークションを決済した（世代の最初の競りは 1 回だけ）。</summary>
        public int SeenGenMask;             // 1
        /// <summary>予告中の 17f の帯域（SettleTick &gt; 0 のときだけ意味を持つ）。</summary>
        public int Band;                    // 2
        /// <summary>予告中の 17f のロットの世代（告知の時点の current_gen ではなく A の世代に固定）。</summary>
        public int Gen;                     // 3
        /// <summary>予告中の 17f の決済のティック。0 は予告なし。</summary>
        public int SettleTick;              // 4
        /// <summary>最低価格の下限 κ × b（A での自社の有効入札の切り上げ）。</summary>
        public Money MinPrice;              // 5
    }

    /// <summary>
    /// EntityId の割当子。単調増加・再利用禁止（data/types-ids §2.2）。
    /// 「割当子を経由しない EntityId の生成」は C9 の禁止対象。
    /// </summary>
    public static class EntityIdAllocator
    {
        public static EntityId Next(ref int nextEntityId)
        {
            if (nextEntityId == int.MaxValue) throw new OverflowException("EntityId 枯渇");
            var id = new EntityId(nextEntityId);
            nextEntityId += 1;
            return id;
        }
    }
}
