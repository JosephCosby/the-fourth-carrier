using System;
using Carrier.Core.Commands;
using Carrier.Core.Economy;
using Carrier.Core.Ledger;
using Carrier.Core.Model;

namespace Carrier.Core.Politics
{
    public static class AuctionBidding
    {
        // ── AUC-31／AUC-31b 入札余力 C_i ────────────────────────────────────────

        /// <summary>
        /// `CommitFrom(orders, c, t)` ＝ `Σ (order_tick == t−1 ? 0.20×amount : 0) ＋ (order_tick == t ? 0.50×amount : 0)`
        /// （`40-03` §3.5。**当ティック T2 の支払後に残る未払 installment**）。
        /// `UnpaidInstallments` は同一式（同 §3.5 の m-3）。
        /// </summary>
        public static Money CommitFrom(WorldState s, int c, TickIndex t)
        {
            var co = new EntityId(c + 1);
            Money sum = Money.Zero;
            for (int i = 0; i < s.CapexOrders.Count; i++)
            {
                CapexOrder o = s.CapexOrders[i];
                if (o.Company != co) continue;
                int k = t.Value - o.OrderTick.Value;
                if (k == 1) sum += Round.Ceil(o.Amount, 20, 100);       // t−1 発注の残り 20%
                else if (k == 0) sum += Round.Ceil(o.Amount, 50, 100);  // t 発注の残り 50%
            }
            return sum;
        }

        /// <summary>
        /// T1（当ティックの T2 の支払より前）から見た、発注済みの設備の未払い（t−1 発注の 30%＋20%・t−2 発注の 20%）。
        /// CommitFrom は T2 の支払後の残りなので、T1 の予算にそのまま使わない（PL 裁定 answer-cash の V1）
        /// </summary>
        public static Money CommitBeforePayment(WorldState s, int c, TickIndex t)
        {
            var co = new EntityId(c + 1);
            Money sum = Money.Zero;
            for (int i = 0; i < s.CapexOrders.Count; i++)
            {
                CapexOrder o = s.CapexOrders[i];
                if (o.Company != co) continue;
                int k = t.Value - o.OrderTick.Value;
                if (k == 1) sum += Round.Ceil(o.Amount, 50, 100);
                else if (k == 2) sum += Round.Ceil(o.Amount, 20, 100);
            }
            return sum;
        }

        /// <summary>`UnpaidInstallments` ＝ `CommitFrom` と同一式（`40-03` §3.5 m-3）。</summary>
        public static Money UnpaidInstallments(WorldState s, int c, TickIndex t) => CommitFrom(s, c, t);

        public static Money FreeCash(WorldState s, int c)
            => s.Cash[c] - UnpaidInstallments(s, c, s.Tick);

        /// <summary>
        /// **［欠陥 F-8］**`WC_min` の基数 —— AUC-31 は「**直近 4 ティック**の営業費用合計 × 0.5」、
        /// AUC-31b は「**現金支出を伴う営業費用に限る**」（`42` §7.7 ＝ P-02＋P-03＋P-04＋P-05＋P-18＋P-23）と定める。
        /// **しかし会社別・4 ティックの現金営業費用の履歴が状態に無い** ——
        /// `#85 hist` は**会社次元を持たず**（既知欠陥 D-8）、`#30 pl_acc` は**キャンペーン累計**で per-tick ではない。
        ///
        /// 本実装は **当ティックの現金営業費用を状態から決定的に再構成し、それを 4 ティック分として扱う。**
        /// 科目集合は `42` §7.7 のとおりで、**非現金（P-06／P-07／P-22）を含めない**（AUC-31b）。
        /// **全社に同一の式を当てるため、プレイヤー／AI 間の非対称は生じない**（ここが exploit 面で重要）。
        /// </summary>
        public static Money CashOpexPerTick(WorldState s, int c)
        {
            if (!s.CompaniesArr[c].Active) return Money.Zero;

            // P-02 人件費 ＋ P-05 その他営業費用 ＝ 単位運用コスト総額（31 §8.1 裁定 1: 人件費は内数）
            Money opex = BusinessEconomy.UnitOperatingCostTotal(s, c) + Law.ForcedRoaming.Fee(s, c);   // LIC-10c のローミング料も P-05

            // 創業から始めた自社は人件費に下限がある（在籍 × 単価・LaborModel.PayrollPlayer）。下限が単位運用コストの内数の人件費を超える分を足す
            if (c == AuctionValuation.PlayerSlot)
            {
                Money extra = LaborModel.PayrollPlayer(s) - LaborModel.PersonnelForPlayer(s);
                if (extra.Raw > 0) opex += extra;
            }

            // P-03 維持費 ＝ 設備簿価 × m_maint（切り上げ・費用）
            Money bv = BusinessEconomy.EquipmentBookValue(s, c);
            if (bv.Raw > 0) opex += Round.Ceil(bv, EconParams.MaintNum, EconParams.MaintDen);

            // 当ティックの売上高（P-01 の基数）を状態から再構成する
            Money revenue = Money.Zero;
            for (int m = 0; m < Dim.Markets; m++)
                for (int g = 0; g < Dim.Segments; g++)
                {
                    int i = WorldState.IdxCMS(c, m, g);
                    long n = s.SubN[i];
                    if (n > 0) revenue += s.P[i] * n;
                }

            // P-04 広告費 ＝ 売上高 × ad_budget[bps]（切り上げ・費用）
            long adBps = s.AdBudget[c].Raw;
            if (adBps > 0 && revenue.Raw > 0) opex += Round.Ceil(revenue, adBps, 10_000);

            // P-23 USO 基金拠出 ＝ 売上高 × τ_USO（切り上げ）
            if (revenue.Raw > 0) opex += BusinessEconomy.UsoContribution(s, revenue);

            // P-18 年次免許料 ＝ 0.02 × V_pub_frozen（LIC-2。保有中の Active 免許の合計）
            var co = new EntityId(c + 1);
            for (int i = 0; i < s.Licenses.Count; i++)
            {
                License lic = s.Licenses[i];
                if (lic.Status != LicenseStatus.Active || lic.Holder != co) continue;
                opex += Round.Ceil(lic.VPubFrozen, 2, 100);
            }
            return opex;
        }

        /// <summary>`WC_min ＝ 0.5 × Σ_{k=t−3..t} CashOpex` ＝ 2 × （1 ティック分）。［欠陥 F-8］</summary>
        public static Money WcMin(WorldState s, int c) => CashOpexPerTick(s, c) * 2;   // AUC-31: 当ティック × 2（4 ティック × 0.5 の代わり）

        /// <summary>
        /// `C_i ＝ CASH ＋ UNDRAWN − WC_min − COMMIT`（AUC-31）。
        /// **AUC-32: 金融資産（国債）は算入しない。**`s.Undrawn`（#36）が UNDRAWN。
        /// </summary>
        public static Money ComputeBidCapacity(WorldState s, int c)
            => s.Cash[c] + s.Undrawn[c] - WcMin(s, c) - CommitFrom(s, c, s.Tick);   // ★ FreeCash の出力を入力にしない

        /// <summary>AUC-14・KI-1481。`AiBidPolicy.Submit` と同じ式（不変）。負のままでよい。</summary>
        public static Money RecommendedCap(WorldState s, int c, in Lot lot, Money vHat)
            => Money.Min(vHat, ComputeBidCapacity(s, c) - DutyBuildout(s, c, in lot));

        /// <summary>AUC-36: 入札の切り詰めに引く K_duty,i ＝ 会社 c の世代 lot.Gen 以上の今の局から各市場で最初の段（取得 +8・開局）の率に届くまでの不足額（auction.md §2.7.4・RA-5 の発動）</summary>
        public static Money DutyBuildout(WorldState s, int c, in Lot lot)
            => AuctionValuation.NetworkBuildoutTo(s, c, AuctionLicenseTerms.FirstTargetCov(lot.Tier), lot.Gen, skipUsoBlocked: true);

        // ── AUC-8b 保証金 ──────────────────────────────────────────────────────

        /// <summary>`bond ＝ ceil(γ_bond × b)`（AUC-8b。支出側の切り上げ）。</summary>
        public static Money Bond(AuctionParams P, Money bid)
            => Round.Ceil(bid, P.GammaBondNum, P.GammaBondDen);

        // ── §3.4 適格判定（AUC-7 プール排他・AUC-27／INV-SA）────────────────────

        /// <summary>AUC-7b (1)。保有者が gen の Active 免許を帯域問わず 1 枚でも持つか。</summary>
        public static bool HoldsGeneration(WorldState s, int c, int gen)
        {
            var co = new EntityId(c + 1);
            for (int i = 0; i < s.Licenses.Count; i++)
            {
                License lic = s.Licenses[i];
                if (lic.Holder != co || lic.Status != LicenseStatus.Active || lic.Gen != gen) continue;
                return true;
            }
            return false;
        }

        /// <summary>AUC-7b (3)・DEC-074: 同じ帯域・世代の有効な免許を持つか（`LicenseGrant.Grant` の（保有者, 帯域, 世代）の一意と同じ判定）</summary>
        public static bool HoldsBandGeneration(WorldState s, int c, int band, int gen)
        {
            var co = new EntityId(c + 1);
            for (int i = 0; i < s.Licenses.Count; i++)
            {
                License l = s.Licenses[i];
                if (l.Band == band && l.Gen == gen && l.Holder == co && Law.LicenseRules.IsActive(l.Status)) return true;
            }
            return false;
        }

        /// <summary>ロットへの入札資格（AUC-7・7b・27・27c）。受理・名簿・決済の有効入札・稟議の起案が同じ判定を使う</summary>
        public static bool IsEligibleForLot(WorldState s, int c, in Lot lot)
            => AuctionSecondChance.IsLot(s, in lot)
                // AUC-17f: 自社だけ（INV-SA の例外。AI は入札も名簿にも載らない）。世代 g の免許を帯域を問わず持つ社は入札できない
                ? c == AuctionValuation.PlayerSlot && IsEligible(s, c, PoolKind.Normal, lot.Gen, lot.Band) && !HoldsGeneration(s, c, lot.Gen)
                : lot.PoolKind == PoolKind.Normal
                ? IsEligibleOpen(s, c, lot.Band, lot.Gen)
                : IsEligible(s, c, lot.PoolKind, lot.Gen, lot.Band) && !HoldsBandGeneration(s, c, lot.Band, lot.Gen);

        /// <summary>
        /// 帯域 band・世代 gen の開放のロットへの入札資格。INV-LOT の資格者の数（AUC-5）もこれで数える。
        /// 後発事業者枠がある競りの自社は開放に入札できないので数えない（数えると開放の AI が全員 R で落札する・AUC-27c）
        /// </summary>
        public static bool IsEligibleOpen(WorldState s, int c, int band, int gen)
            => IsEligible(s, c, PoolKind.Normal, gen, band) && !HoldsBandGeneration(s, c, band, gen)
               && !(c == AuctionValuation.PlayerSlot && PlayerBidsOnlySetAside(s, band));

        /// <summary>KI-1491: `gen` 引数の「除外なし」の明示値（set-aside 判定は gen を見ないため無害）。</summary>
        public const int NoGenExclusion = -1;

        /// <summary>AUC-8c ③: 決済不能の後、次の通常オークションの決済の期まで（その間の臨時を含む）登録も入札もできない</summary>
        public static bool IsSuspended(WorldState s, int c)
            => s.BidderSuspendedUntil[c] > 0 && s.Tick.Value <= s.BidderSuspendedUntil[c];

        /// <summary>gen を見ない呼び出し面向けの明示オーバーロード（KI-1491）。set-aside 判定はこれで足りる。</summary>
        public static bool IsEligible(WorldState s, int c, PoolKind pool) => IsEligible(s, c, pool, NoGenExclusion);

        /// <summary>
        /// `IsEligible`（`40-03` §3.4）:
        ///   set-aside → `ever_held_license == false`（AUC-27・INV-SA）
        ///   open      → `ever_held_license == true`（プール排他・AUC-7）
        ///   どちらも資格停止中（AUC-8c ③）でないこと
        ///
        /// `gen == NoGenExclusion` は AUC-7b (1) の保有排除を適用しない（KI-1491: 3 引数の明示オーバーロード経由のみ）。
        /// AUC-7b (2): PlayerSlot は世代の除外の対象外。同じ帯域・世代の除外（AUC-7b (3)）は <see cref="IsEligibleForLot"/>。
        /// </summary>
        public static bool IsEligible(WorldState s, int c, PoolKind pool, int gen) => IsEligible(s, c, pool, gen, NoBand);

        /// <summary>帯域 band のロットへの資格。band は告知で固めた後発事業者枠の値（<see cref="WorldState.LateEntrantGen"/>）を効かせる範囲を決める（<see cref="IsLateEntrant(WorldState,int,int)"/>）</summary>
        public static bool IsEligible(WorldState s, int c, PoolKind pool, int gen, int band)
        {
            if (c < 0 || c >= Dim.Companies) return false;
            if (!s.CompaniesArr[c].Active) return false;
            if (IsSuspended(s, c)) return false;   // AUC-8c ③（名簿・INV-LOT の数・受理・決済・27c の枠・稟議がここを通る）

            // INV-SA: 自社は set-aside の適格者にならない。例外は世代の決まった競りの後発事業者枠だけ（AUC-27c）
            if (pool == PoolKind.SetAside && c == AuctionValuation.PlayerSlot) return gen != NoGenExclusion && IsLateEntrant(s, gen, band);

            bool ever = s.CompaniesArr[c].EverHeldLicense;
            if (pool == PoolKind.SetAside) return !ever;
            if (!ever) return false;
            if (gen != NoGenExclusion && c != AuctionValuation.PlayerSlot && HoldsGeneration(s, c, gen)) return false;   // AUC-7b (1)(2)
            return true;
        }

        /// <summary>
        /// 後発事業者枠（AUC-27c）の適格: 自社が有効な免許を持ち、世代 gen の有効な免許を持たず、全国シェアが免許事業者の中で最も低い（同じなら低い側に数える）。
        /// 保有歴でなく全国シェアと世代の免許で決めるので、免許を自ら失って枠を取る A-17 は効かない。
        /// 告知で固めた世代（<see cref="WorldState.LateEntrantGen"/>）は、告知の後にシェアの順位が入れ替わっても決済まで適格のまま
        /// （毎期の今のシェアで判定すると、告知の時に自社を数えずに決めた開放に入って負け、枠が売れ残った・AUC-27c）
        /// </summary>
        public static bool IsLateEntrant(WorldState s, int gen) => IsLateEntrant(s, gen, NoBand);

        /// <summary>帯域の指定なし（固めた値を帯域によらず効かせる・試験と帯域を持たない呼び手向け）。ロットを持つ呼び手は帯域を渡す</summary>
        public const int NoBand = -1;

        /// <summary>
        /// 固めた値は通常の競りの帯域（<see cref="AuctionCalendar.BandOf"/> の AuctionIndex）のロットだけに効く。臨時の告知は枠を足さず固めもしないので、
        /// 臨時の繰越の枠（別の帯域・同じ世代でありうる）は今のシェアで判定する（AUC-27c・k70）
        /// </summary>
        public static bool IsLateEntrant(WorldState s, int gen, int band)
            => IsLateEntrant(s, gen, honorFrozen: band == NoBand || band == AuctionCalendar.BandOf(s.AuctionIndex));

        /// <summary>honorFrozen = false は今のシェアだけで見る（試験の確かめ用）。告知は先に LateEntrantGen を -1 に戻してから（AuctionAnnounce.Announce の頭）既定の形で呼ぶので、前の競りの値は告知の判定に入らない</summary>
        public static bool IsLateEntrant(WorldState s, int gen, bool honorFrozen)
        {
            int me = AuctionValuation.PlayerSlot;
            // 創業から始めた自社（通常版の第 4 の事業者）だけ（IPO 直前の始まりは競りを開かない）
            if (s.FoundedTick < 0 || gen < 0 || gen >= Dim.Gens || !s.CompaniesArr[me].Active) return false;
            EntityId id = new EntityId(me + 1);
            bool licensed = false;
            for (int i = 0; i < s.Licenses.Count; i++)
            {
                License l = s.Licenses[i];
                if (l.Holder != id || l.Status != LicenseStatus.Active) continue;
                if (l.Gen == gen) return false;
                licensed = true;
            }
            if (!licensed) return false;
            if (honorFrozen && s.LateEntrantGen == gen) return true;
            Fx mine = AuctionValuation.NationalShare(s, me);
            for (int c = 0; c < Dim.Companies; c++)
            {
                if (c == me || !s.CompaniesArr[c].Active || !Law.Concentration.HoldsActiveLicense(s, new EntityId(c + 1))) continue;
                if (AuctionValuation.NationalShare(s, c).Raw < mine.Raw) return false;
            }
            return true;
        }

        /// <summary>
        /// AUC-7／27c: 帯域 band に後発事業者枠のロットがあり自社がそれに適格なら true。このとき自社の入札は枠のプールだけに効き、
        /// 開放のプールには入らない（1 入札 1 プール。両方に効くと開放で決済不能になった同じ入札が枠でも拾われ保証金を二重に没収する）。
        /// 保存の型を持たず、告知・入札・決済が同じ ActiveLots と IsLateEntrant を見ることで入札の行き先を決める
        /// </summary>
        public static bool PlayerBidsOnlySetAside(WorldState s, int band)
        {
            for (int i = 0; i < s.ActiveLots.Count; i++)
            {
                Lot l = s.ActiveLots[i];
                if (l.Band == band && l.PoolKind == PoolKind.SetAside
                    && IsEligible(s, AuctionValuation.PlayerSlot, PoolKind.SetAside, l.Gen, l.Band)) return true;
            }
            return false;
        }

        // ── §3.5 受理判定 ──────────────────────────────────────────────────────

        /// <summary>
        /// `CanSubmitBid`（`40-03` §3.5）。**受理<u>判定</u>のみを行い、状態を書かない**
        /// （`40-01` §5.2 規約 1「`Validate` は副作用を持たない」）。
        /// 受理なら <see cref="ReasonCode.None"/>、否なら理由コードを返す。**6 条件の順序は正本のとおり。**
        /// </summary>
        public static ReasonCode CanSubmitBid(WorldState s, AuctionParams P, int c, in Lot lot, Money b)
        {
            if (c < 0 || c >= Dim.Companies) return ReasonCode.UnknownCompany;

            if (!IsBidPhaseFor(s, in lot)) return ReasonCode.NotBidPhase;

            // ① AUC-7 単位需要: 1 事業者は 1 オークションにつき最大 1 入札
            if (s.Bids[c].Raw != 0) return ReasonCode.AlreadyBid;

            return CheckBidTerms(s, P, c, in lot, b);
        }

        /// <summary>入札の受理条件のうち時期に依らない物（② 資格〜⑥ 保証金）。名簿の判定（IsRegistered）と CanSubmitBid が共に使う</summary>
        public static ReasonCode CheckBidTerms(WorldState s, AuctionParams P, int c, in Lot lot, Money b)
        {
            // ② AUC-27／AUC-7 プール排他・AUC-7b 世代と同じ帯域・世代の保有・AUC-27c 枠がある競りの自社は枠だけ
            if (!IsEligibleForLot(s, c, in lot)) return ReasonCode.NotEligible;

            if (!Law.DeploymentHalt.PermitsDiscretionaryExpansion(s, Law.Concentration.IdOf(s, c)))
                return ReasonCode.BidDeploymentHalted;

            // ③ AUC-8: b < R は無効
            if (b < lot.Reserve) return ReasonCode.BelowReserve;

            // ④ FR-408: **c == player に限る**（★裁定 2 (a)。限定を欠くと全 AI 入札が棄却される）
            if (c == AuctionValuation.PlayerSlot && b > s.BidCap[c]) return ReasonCode.AboveSelfCap;

            // ⑤ AUC-36: b ≤ C_i − K_duty,i（§2.7.4）
            if (b > ComputeBidCapacity(s, c) - DutyBuildout(s, c, in lot)) return ReasonCode.NoCapacity;

            // ⑥ AUC-8b／AUC-8b-2: ceil(γ_bond × b) ≤ FreeCash
            if (Bond(P, b) > FreeCash(s, c)) return ReasonCode.NoBondCash;

            return ReasonCode.None;
        }

        /// <summary>
        /// 名簿に載るか（auction.md AUC-2）。自社は入札資格だけ（締切後に資本政策で資金を用意できる）、AI は締切のときに
        /// 入札額 b_i（AUC-35）が最低価格以上で受理条件（AUC-8b・AUC-36）を満たすか。入れない AI を数えると AUC-6 が発動しなかった
        /// </summary>
        public static bool IsRegistered(WorldState s, AuctionParams P, int c, in Lot lot)
        {
            if (c < 0 || c >= Dim.Companies || !s.CompaniesArr[c].Active) return false;
            if (c == AuctionValuation.PlayerSlot) return IsEligibleForLot(s, c, in lot);
            Money b = Ai.AiBidPolicy.BidAmount(s, P, c, in lot);
            return b.Raw > 0 && CheckBidTerms(s, P, c, in lot, b) == ReasonCode.None;
        }

        /// <summary>
        /// **AUC-3 の受理窓**: 当ティックが、当該ロットが属するオークションの**入札受付フェーズ**か。
        /// 通常は **phase 18**（`BandOf(auction_index)` の帯域）、臨時は **phase 5**（予告中の帯域）。
        /// 区画キーが `band` であることの根拠は §3.6 の注記と同じ（INV-BAND ＋ AUC-17 ＋ §3.9）。
        /// </summary>
        public static bool IsBidPhaseFor(WorldState s, in Lot lot)
        {
            int phase = AuctionCalendar.PhaseOf(s.Tick);
            if (AuctionCalendar.NormalStage(s) == AuctionStage.AcceptBids
                && lot.Band == AuctionCalendar.BandOf(s.AuctionIndex)) return true;
            if (AuctionCalendar.ExtraordinaryStageAt(phase) == AuctionStage.AcceptBids
                && lot.Band >= 0 && lot.Band < Dim.Bands && s.ExtraordinaryPending[lot.Band]) return true;
            if (AuctionSecondChance.StageAt(s) == AuctionStage.AcceptBids && AuctionSecondChance.IsLot(s, in lot)) return true;   // AUC-17f の入札の期（phase 8）
            return false;
        }

        /// <summary>
        /// KI-1492: 名簿が見るべき世代。<see cref="IsBidPhaseFor"/>（`CanSubmitBid` と同一判定）で
        /// 選ぶため、臨時受付窓では滞留帯域、通常受付窓では暦帯域に自動的に一致する。受付窓外は
        /// 暦帯域の開放ロット世代へ後退（無ければ null）。
        /// </summary>
        public static int? CurrentNormalBidGen(WorldState s)
        {
            for (int i = 0; i < s.ActiveLots.Count; i++)
            {
                Lot lot = s.ActiveLots[i];
                if (lot.PoolKind == PoolKind.Normal && IsBidPhaseFor(s, in lot)) return lot.Gen;
            }
            return AuctionCalendar.NormalLotGenOf(s, AuctionCalendar.BandOf(s.AuctionIndex));
        }

        /// <summary>`active_lots` から `EntityId` でロットを引く（コマンド経路の束縛。`40-01` §5.2 規約 6）。</summary>
        public static int FindLotIndex(WorldState s, EntityId lotId)
        {
            for (int i = 0; i < s.ActiveLots.Count; i++) if (s.ActiveLots[i].Id == lotId) return i;
            return -1;
        }

        // ── §3.5 受理副作用（**唯一の書き手**）──────────────────────────────────

        public static void AcceptBids(WorldState s, AuctionParams P, int c, in Lot lot, Money b,
                                      LedgerBuffer ledger, EventBuffer events)
        {
            Money bond = Bond(P, b);                                   // AUC-8b
            var co = new EntityId(c + 1);

            s.Bids[c] = b;                                             // ★#77 の唯一の書き手

            // 拘束現金 ＋ / 現金 −（XFER。42 v1.2 裁定 C-3。40-03 §8.1 の写像表）
            Ledger.Ledger.Post(ledger, new JournalEntry(co, Account.A02_RestrictedCashBidBond, bond, FsCode.XFER));
            Ledger.Ledger.Post(ledger, new JournalEntry(co, Account.A01_Cash, -bond, FsCode.XFER));

            // ★AI 経路もここで発行する（§3.8 は自前で発行しない）。**入札額は載せない**（CHK-15。欠陥 F-1）
            events.Add(new AuctionEvent.BidAccepted(co, lot.Id));
        }
    }
}
