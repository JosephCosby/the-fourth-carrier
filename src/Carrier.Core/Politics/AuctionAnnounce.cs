using System;
using Carrier.Core.Commands;
using Carrier.Core.Economy;
using Carrier.Core.Ledger;
using Carrier.Core.Model;

namespace Carrier.Core.Politics
{
    /// <summary>
    /// 告知（`40-03` §3.3・AUC-1／AUC-4／AUC-19b／AUC-21／AUC-26b）、
    /// 繰越ロットの再凍結（§3.3.2・AUC-5b）、
    /// 登録締切と AUC-6 の再凍結（§3.4・AUC-2／AUC-6b）。
    /// </summary>
    public static class AuctionAnnounce
    {
        /// <summary>AUC-26b: 参入枠の生涯上限（`33` EXT-8・`40-03` §3.3 の同値変形）。</summary>
        public const int EntrantSlotsLifetime = 2;

        /// <summary>
        /// `Announce`（`40-03` §3.3）。**phase 11（臨時は phase 18）に 1 度だけ走る。**
        /// AUC-19b の凍結（`V_pub`・`R`・義務ティア・`K_buildout`）はここで行い、以後変更しない。
        /// </summary>
        public static void Announce(WorldState s, AuctionParams P, EventBuffer events)
        {
            int band = AuctionCalendar.BandOf(s.AuctionIndex);   // ［欠陥 F-2］
            int gen = AuctionCalendar.GenOf(s);   // 世代は告知時の current_gen（auction.md の公開の表）

            Money vPub = AuctionValuation.ComputeVpub(s, P, gen);            // 凍結時点で整数化
            Fx rhoOpen = P.RhoOpen(s.Regime, s.SetasideTriggerActive);       // AUC-20・AUC-25（phase 11 で凍結）
            Money resOpen = Fx.MulToMoney(vPub, rhoOpen, Rounding.Ceiling);  // ceil（支出側）
            Money resSa = Round.Ceil(resOpen, P.ReserveSetAsideNum, P.ReserveSetAsideDen);   // ★AUC-21
            Money cap = AuctionValuation.Cap(P, vPub);                       // AUC-9b（不活性な安全弁）
            int tier = TierCovFor(s, P);                                     // ★KI-022: 難易度シフト込み
            Money kBuild = AuctionValuation.ComputeKBuildout(s, P, vPub, tier);

            int nOp = AuctionValuation.CountActiveLicensedOperators(s);      // ★status == Active のみ（m-6b）
            int nNew = nOp - 1;                                              // AUC-4（INV-LOT の上限まで出す・4C）
            if (nNew < 1) nNew = 1;
            if (nNew > P.NLotsMax) nNew = P.NLotsMax;

            s.LateEntrantGen = -1;   // 前の競りの固定値を持ち越さない（AUC-27c の判定は下で今のシェアから出し直す）
            int nSa = 0;
            // AUC-26b の同値変形（`40-03` §3.3。根拠は `33` EXT-8: 参入社は参入時に set-aside を 1 枚落札する）
            if (s.SetasideTriggerActive && s.EntrantsUsed < EntrantSlotsLifetime)
            {
                long num = checked(nNew * P.LambdaSaNum[(int)s.Regime]);
                long den = P.LambdaSaDen[(int)s.Regime];
                long v = CeilDivLong(num, den);
                nSa = v < 1 ? 1 : (int)v;
                if (nSa > nNew) nSa = nNew;
            }

            // AUC-27c 後発事業者枠: 自社がこの世代の免許を持たず全国シェアが最も低いとき、開放のロットとは別に set-aside を 1 枚足す（AUC-26 の枠があれば足さない）。
            // 売れ残って繰り越した set-aside が帯域にあるときは、それが再凍結されるので足さない（足すと売れ残るたびに積み上がり「1 枚」でなくなる）
            if (nSa == 0 && nNew < MaxLotsPerAuction && !HasCarriedSetAside(s, band) && AuctionBidding.IsEligible(s, AuctionValuation.PlayerSlot, PoolKind.SetAside, gen, band)) { nSa = 1; nNew++; }   // 資格停止中は足さない（AUC-8c ③）

            for (int i = 0; i < nNew; i++)
            {
                PoolKind pk = i < nSa ? PoolKind.SetAside : PoolKind.Normal;
                s.ActiveLots.Add(new Lot
                {
                    Id = EntityIdAllocator.Next(ref s.NextEntityId),
                    Band = band,
                    Gen = gen,
                    PoolKind = pk,
                    VPub = vPub,
                    Reserve = pk == PoolKind.SetAside ? resSa : resOpen,   // ★AUC-21
                    Tier = tier,
                    KBuildout = kBuild,
                });
            }

            SupplyReturnedLicenses(s, band, gen, vPub, resOpen, tier, kBuild);
            RefreezeCarried(s, band, gen, vPub, resOpen, resSa, tier, kBuild);  // AUC-5b（gen は再凍結。DC-16）
            // AUC-27c: 枠（足した枠・繰越の枠・AUC-26 の枠）への自社の適格を告知の期の値で固め、この競りの決済まで変えない
            if (CountSetAsideLots(s, band) > 0 && AuctionBidding.IsEligible(s, AuctionValuation.PlayerSlot, PoolKind.SetAside, gen, band)) s.LateEntrantGen = gen;
            EnforceInvLotOnSupply(s, band, gen);

            events.Add(new AuctionEvent.AuctionAnnounced(
                s.Tick, band, gen, CountLots(s, band), CountSetAsideLots(s, band),
                resOpen, resSa, tier, kBuild, cap));
        }

        public static void MaybeSpawnEntrant(WorldState s, AuctionParams P, int band,
                                             LedgerBuffer ledger, EventBuffer events)
        {
            if (s.EntrantsUsed >= EntrantSlotsLifetime) return;

            // 当該帯域に set-aside ロットが存在するか（新規供出・繰越のどちらでもよい。上記コメント）。
            Money vPub = Money.Zero;
            bool hasSaLot = false;
            int saGen = AuctionBidding.NoGenExclusion;
            for (int i = 0; i < s.ActiveLots.Count; i++)
            {
                Lot lot = s.ActiveLots[i];
                if (lot.Band != band || lot.PoolKind != PoolKind.SetAside) continue;
                vPub = lot.VPub;
                saGen = lot.Gen;
                hasSaLot = true;
                break;   // 同一告知の set-aside ロットは全て同一の VPub（Announce・RefreezeCarried が凍結）
            }
            if (!hasSaLot) return;

            // AUC-27／AUC-28: 適格入札者（新規参入者と AUC-27c の後発事業者）が既に 1 者でも存在するなら参入は起きない。
            for (int c = 0; c < Dim.Companies; c++)
                if (AuctionBidding.IsEligible(s, c, PoolKind.SetAside, saGen, band)) return;

            int slot = -1;
            for (int c = 0; c < Dim.Companies; c++)
            {
                if (s.CompaniesArr[c].Active) continue;
                if (s.CompaniesArr[c].EverHeldLicense) continue;
                slot = c;
                break;
            }
            if (slot < 0) return;   // 空き枠なし（構造的余裕〔本番 c=5,6〕が尽きた防御分岐）

            ResetCompanySlotArrays(s, slot);
            // KI-1313: 基準 ARPU から始める（NewGameWorld.cs:298 の不変条件）
            for (int m = 0; m < Dim.Markets; m++)
                for (int seg = 0; seg < Dim.Segments; seg++)
                    s.P[WorldState.IdxCMS(slot, m, seg)] = new Money(EconParams.ArpuBase);

            // AUC-29: 初期払込資本 ＝ 1.5 × V_pub(set-aside ロット) ＋ K_buildout(最低ティア)。
            // K_buildout は最低ティアで<u>再計算</u>する（凍結されたロットの `KBuildout` は
            // 告知時の義務ティア〔レジーム依存〕で計算済みであり、最低ティアと同じとは限らない）。
            // 丸めは切り捨て（cash-paths §1.4／rounding-determinism §1.5.3 #10・#16）。
            // K_buildout は入札と同じ会社別の値（局ゼロから最低ティアの被覆まで・AiBidPolicy.BuildoutCost）。ロット共通の K だけだと
            // 落札の前に局を建てられない参入社（FR-205）は b ＝ min(V, C − K_i) が負になり、set-aside が誰にも落ちなかった（4C）
            Money kBuildLowTier = Money.Max(AuctionValuation.ComputeKBuildout(s, P, vPub, AuctionParams.TierLow),
                                            AuctionValuation.NetworkBuildout(s, slot, AuctionParams.TierLow));
            Money capital = Round.Floor(vPub, 3, 2) + kBuildLowTier;

            // `Company.Id` はスロット添字ベース（上記 doc の `(a)` 案）。`EntityIdAllocator.Next`
            // は呼ばない——`NextEntityId` はこの参入社の Id 発番には使われないが、`Announce` が
            // 同一ティックで既にロット Id を発番済み（本メソッド呼び出し前提の `hasSaLot`）であるため、
            // `NextEntityId` は常にスロット添字（高々 `Dim.Companies`）を上回っており I-7d は破れない
            // （`NextEntityId` への依存調査。判定記録 117§9 参照）。
            var slotId = new EntityId(slot + 1);                          // 記帳・添字復元用（既存規約）
            s.CompaniesArr[slot] = new Company
            {
                Id = slotId,
                Kind = CompanyKind.Ai,
                Listed = false,
                Active = true,
                EntryTick = s.Tick,
                EverHeldLicense = false,
            };
            s.EntrantsUsed++;

            // AUC-29／F7: 借方 A-01 現金・貸方 E-01 資本（cash-paths §1.11。IpoExecution.cs の F3 と同型）。
            int sec = Economy.CashPaths.Section(FsCode.F7, Account.E01_PaidInCapital);
            Ledger.Ledger.PostPair(ledger, slotId, Account.A01_Cash, Account.E01_PaidInCapital,
                                   capital, FsCode.F7, sec);

            events.Add(new AuctionEvent.EntrantAdmitted(s.Tick, band, slotId, s.EntrantsUsed, capital));
        }

        /// <summary>
        /// スロット再利用時の既定値リセット（KI-005／KI-019）。
        /// **元帳経路の残高（Cash・BidBondLocked・Accounts・PlAcc・CfAcc）と勘定の鏡像（Debt・DebtSchedule・Bonds＝L01／A07。REV-043）には触れない**
        /// —— ここで直接ゼロ化すると I-2／I-5 の全社保存則が破れる（退出側での清算漏れは別欠陥。KI-1310）。
        /// 対象は会社添字の**補助状態**（元帳の保存則に参加しない per-company トラッカー）全件。
        /// </summary>
        public static void ResetCompanySlotArrays(WorldState s, int slot)
        {
            s.NegStreak[slot] = 0;
            s.Undrawn[slot] = Money.Zero;
            s.AdStock[slot] = Fx.Zero;
            s.AdBudget[slot] = Money.Zero;
            s.TargetGenMix[slot] = 0;
            s.DividendStreak[slot] = 0;
            s.PayoutRatio[slot] = Fx.Zero;
            s.InitialCreditRemaining[slot] = Money.Zero;
            s.LeaseRent[slot] = Money.Zero;
            s.TaxYtd[slot] = Money.Zero;
            s.TaxLossCarry[slot] = Money.Zero;
            s.CumOcf[slot] = Money.Zero;
            s.CumEbit[slot] = Money.Zero;
            s.EverPositiveOcf[slot] = false;
            s.EverPositiveEbit[slot] = false;
            s.RatingArr[slot] = default;
            s.S[slot] = 0;
            s.FriendlyShares[slot] = 0;
            s.Hold[slot] = 0;
            s.CumAbsorb[slot] = 0;
            s.PHat[slot] = Money.Zero;
            s.PriceHistHead[slot] = 0;
            s.AccessActive[slot] = false;
            s.Bids[slot] = Money.Zero;
            s.BidCap[slot] = Money.Zero;
            s.BidderSuspendedUntil[slot] = 0;

            for (int m = 0; m < Dim.Markets; m++)
            {
                s.Cov[WorldState.IdxCM(slot, m)] = Fx.Zero;
                s.Cap[WorldState.IdxCM(slot, m)] = Fx.Zero;
                s.UsoBreachSince[WorldState.IdxCM(slot, m)] = default;
                for (int seg = 0; seg < Dim.Segments; seg++)
                {
                    int ims = WorldState.IdxCMS(slot, m, seg);
                    s.SubN[ims] = 0;
                    s.P[ims] = Money.Zero;
                    s.ChurnAcc[ims] = Fx.Zero;
                }
                for (int g = 0; g < Dim.Gens; g++)
                {
                    int img = WorldState.IdxCMG(slot, m, g);
                    s.Equip[img] = Money.Zero;
                    s.EquipCost[img] = Money.Zero;
                    s.Stations[img] = Money.Zero;
                    s.EquipAge[img] = Fx.Zero;
                }
            }
            for (int k = 0; k < Dim.EbitMa4Len; k++)
            {
                s.EbitMa4[slot * Dim.EbitMa4Len + k] = Money.Zero;
                s.OcfMa4[slot * Dim.EbitMa4Len + k] = Money.Zero;   // 退出した会社の CF を新しい会社へ持ち越さない
                s.IcfMa4[slot * Dim.EbitMa4Len + k] = Money.Zero;
            }
            for (int k = 0; k < Dim.SubsHistLen; k++) s.SubsHist9[slot * Dim.SubsHistLen + k] = 0;
            Economy.DepreciationSchedule.Reset(s, slot);
            for (int k = 0; k < Dim.InterestMa4Len; k++) s.InterestMa4[slot * Dim.InterestMa4Len + k] = Money.Zero;
            for (int k = 0; k < Dim.PayoutRatioHistLen; k++) s.PayoutRatioHist[slot * Dim.PayoutRatioHistLen + k] = Fx.Zero;
            for (int k = 0; k < Dim.PoolHistLen; k++) s.ApplicantFlowHist[WorldState.IdxCompanyFlow(slot, k)] = Money.Zero;
            for (int k = 0; k < Dim.RingLen; k++)
            {
                s.PriceHistPrice[slot * Dim.RingLen + k] = Money.Zero;
                s.PriceHistVol[slot * Dim.RingLen + k] = 0;
            }
        }

        public static void RefreezeCarried(WorldState s, int band, int gen, Money vPub,
                                           Money resOpen, Money resSa, int tier, Money kBuild)
        {
            for (int i = s.CarriedLots.Count - 1; i >= 0; i--)
            {
                Lot old = s.CarriedLots[i];
                if (old.Band != band) continue;
                // 繰り越した set-aside に入札できる者が誰もいない（後発事業者枠の自社が最も小さくなくなった・参入枠も尽きた）ときは捨てる。
                // 残すと入札者のいないロットが繰越に居座り、返還免許の供給（滞留 − 繰越）と臨時の競りの起動を妨げる
                if (old.PoolKind == PoolKind.SetAside && s.EntrantsUsed >= EntrantSlotsLifetime && !AnySetAsideBidderEligible(s, gen, band))
                {
                    s.CarriedLots.RemoveAt(i);
                    continue;
                }
                s.ActiveLots.Add(new Lot
                {
                    Id = EntityIdAllocator.Next(ref s.NextEntityId),   // 新規発番
                    Band = old.Band,
                    Gen = gen,
                    PoolKind = old.PoolKind,                           // ★引き継ぐ
                    VPub = vPub,
                    Reserve = old.PoolKind == PoolKind.SetAside ? resSa : resOpen,
                    Tier = tier,
                    KBuildout = kBuild,
                });
                s.CarriedLots.RemoveAt(i);                             // 旧ロットは破棄
            }
        }

        /// <summary>繰越ロットは Id 昇順で持つ（SER-6。書込は Id 昇順に並べるので、持つ順もそろえて保存の前後で RefreezeCarried の「末尾から」の順を変えない）。</summary>
        public static void AddCarried(WorldState s, Lot lot)
        {
            int at = s.CarriedLots.Count;
            while (at > 0 && s.CarriedLots[at - 1].Id.Value > lot.Id.Value) at--;
            s.CarriedLots.Insert(at, lot);
        }

        private static bool HasCarriedSetAside(WorldState s, int band)
        {
            for (int i = 0; i < s.CarriedLots.Count; i++)
                if (s.CarriedLots[i].Band == band && s.CarriedLots[i].PoolKind == PoolKind.SetAside) return true;
            return false;
        }

        private static bool AnySetAsideBidderEligible(WorldState s, int gen, int band)
        {
            for (int c = 0; c < Dim.Companies; c++)
                if (AuctionBidding.IsEligible(s, c, PoolKind.SetAside, gen, band)) return true;
            return false;
        }

        /// <summary>AUC-17d「`N_lots` は最大 5 まで拡張されうる」（`33` L672-675）の上限。</summary>
        public const int MaxLotsPerAuction = 5;

        public static void SupplyReturnedLicenses(WorldState s, int band, int gen,
                                                  Money vPub, Money resOpen, int tier, Money kBuild)
        {
            int stagnant = AuctionLotSupply.Stagnant(s, band);
            if (stagnant <= 0) return;

            int carried = AuctionLotSupply.CountCarried(s, band);

            int nRet = stagnant - carried;                      // 二重供出の禁止（上記）
            if (nRet <= 0) return;

            int room = MaxLotsPerAuction - CountLots(s, band);   // AUC-17d「最大 5 まで」
            if (nRet > room) nRet = room;
            if (nRet <= 0) return;

            for (int i = 0; i < nRet; i++)
                s.ActiveLots.Add(new Lot
                {
                    Id = EntityIdAllocator.Next(ref s.NextEntityId),
                    Band = band, Gen = gen, PoolKind = PoolKind.Normal,   // ★AUC-5b (iii) より Open
                    VPub = vPub, Reserve = resOpen, Tier = tier, KBuildout = kBuild,
                });
        }

        /// <summary>gen を見ない呼び出し面向けの明示オーバーロード（KI-1491）。</summary>
        public static void EnforceInvLotOnSupply(WorldState s, int band)
            => EnforceInvLotOnSupply(s, band, AuctionBidding.NoGenExclusion);

        public static void EnforceInvLotOnSupply(WorldState s, int band, int gen)
        {
            int eligible = 0;
            for (int c = 0; c < Dim.Companies; c++)
                if (AuctionBidding.IsEligibleOpen(s, c, band, gen)) eligible++;   // AUC-5・7b・27c
            int lim = eligible - 1; if (lim < 1) lim = 1;   // max(1, 適格 − 1)

            int open = 0;
            for (int i = 0; i < s.ActiveLots.Count; i++)
                if (s.ActiveLots[i].Band == band && s.ActiveLots[i].PoolKind == PoolKind.Normal) open++;
            if (open <= lim) return;

            int excess = open - lim;
            for (int i = s.ActiveLots.Count - 1; i >= 0 && excess > 0; i--)
            {
                Lot lot = s.ActiveLots[i];
                if (lot.Band != band || lot.PoolKind != PoolKind.Normal) continue;
                AddCarried(s, lot);              // 当該回では供出せず、次回へ繰り越す
                s.ActiveLots.RemoveAt(i);
                excess--;
            }
        }

        /// <summary>
        /// `CloseRegistry`（`40-03` §3.4・AUC-2／AUC-6b）。**phase 15（臨時は phase 2）。**
        /// 名簿を公開し（入札額は非公開）、開放プールの適格者が 1 者のみでその全国シェアが T_share 以上なら AUC-6 の再凍結を行う。
        /// </summary>
        public static void CloseRegistry(WorldState s, AuctionParams P, int band, EventBuffer events)
        {
            int openCount = 0, sole = -1;
            // 添字順反復（Dictionary/HashSet を列挙しない。C9）
            for (int pool = 0; pool < 2; pool++)
            {
                PoolKind pk = pool == 0 ? PoolKind.Normal : PoolKind.SetAside;
                if (!HasLot(s, band, pk)) continue;
                int li = -1;
                for (int i = 0; i < s.ActiveLots.Count; i++) if (s.ActiveLots[i].Band == band && s.ActiveLots[i].PoolKind == pk) { li = i; break; }
                Lot first = s.ActiveLots[li];
                // 世代はそのプールのロットの世代で見る（帯域が set-aside だけの回でも、後発事業者枠の自社を名簿に載せる・AUC-27c）
                int genArg = first.Gen;
                for (int c = 0; c < Dim.Companies; c++)
                {
                    // 名簿は入札できる社（AUC-2）。自社は資格だけ（AUC-7b の同じ帯域・世代を含む）、AI は締切の b_i と受理条件で（AuctionBidding.IsRegistered）
                    if (!AuctionBidding.IsEligible(s, c, pk, genArg, band)) continue;
                    if (!AuctionBidding.IsRegistered(s, P, c, in first)) continue;
                    if (pk == PoolKind.Normal) { openCount++; sole = c; }
                    // AUC-2: 名簿のみ公開（社名だけ。入札額は載せない）
                    events.Add(new AuctionEvent.BidderRosterEntry(s.Tick, band, pk, new EntityId(c + 1)));
                }
            }

            // ★★ AUC-6／AUC-6b（単独入札者局面）★★
            // 「0 者」は該当しない（「1 者のみ」ではないため）。当該ロットは AUC-5b で繰り越す。
            if (openCount != 1) return;
            // 支配的でない単独入札者（その世代を持たない最後の 1 社）には告知の R と義務ティアのまま売る（AUC-6・T_share は AUC-23 の支配の閾値）
            if (AuctionValuation.NationalShare(s, sole) < P.TShare[(int)s.Regime]) return;

            Fx rhoHi = P.RhoSoleBidder(s.Regime);
            bool any = false;
            Money newReserve = Money.Zero, newK = Money.Zero;
            for (int i = 0; i < s.ActiveLots.Count; i++)
            {
                Lot lot = s.ActiveLots[i];
                if (lot.Band != band || lot.PoolKind != PoolKind.Normal) continue;   // 再凍結は開放プールに限る
                long oldMultNum = P.TierMultNum[lot.Tier];
                lot.Reserve = Fx.MulToMoney(lot.VPub, rhoHi, Rounding.Ceiling);      // V_pub は再評価しない
                lot.Tier = AuctionParams.TierHigh;                                   // 最上位へ
                // 係数比のみ適用（AUC-6b）: K ← K × (係数_最上位 ÷ 係数_告知時)
                lot.KBuildout = Round.Ceil(lot.KBuildout, P.TierMultNum[AuctionParams.TierHigh], oldMultNum);
                s.ActiveLots[i] = lot;
                newReserve = lot.Reserve; newK = lot.KBuildout; any = true;
            }
            if (any)
                events.Add(new AuctionEvent.SoleBidderRepricing(
                    s.Tick, band, newReserve, AuctionParams.TierHigh, newK));   // UI に明示（黙って値を変えない）
        }

        // ── 補助 ────────────────────────────────────────────────────────────────

        public static bool HasLot(WorldState s, int band, PoolKind pool)
        {
            for (int i = 0; i < s.ActiveLots.Count; i++)
                if (s.ActiveLots[i].Band == band && s.ActiveLots[i].PoolKind == pool) return true;
            return false;
        }

        public static int CountLots(WorldState s, int band)
        {
            int n = 0;
            for (int i = 0; i < s.ActiveLots.Count; i++) if (s.ActiveLots[i].Band == band) n++;
            return n;
        }

        public static int CountSetAsideLots(WorldState s, int band)
        {
            int n = 0;
            for (int i = 0; i < s.ActiveLots.Count; i++)
                if (s.ActiveLots[i].Band == band && s.ActiveLots[i].PoolKind == PoolKind.SetAside) n++;
            return n;
        }

        /// <summary>
        /// ★KI-022: 義務ティア（レジーム由来）に難易度シフトを適用する（`PoliticsParams.
        /// DifficultyTierCovShift`。「過酷」で全レジーム +1・上限「高」）。`Law.LawParams.
        /// ForDifficulty` が更新経路で行うのと同一の式をオークション付与経路にも通す。
        /// </summary>
        public static int TierCovFor(WorldState s, AuctionParams P)
        {
            int tier = P.TierCov[(int)s.Regime] + PoliticsParams.DifficultyTierCovShift(s.Difficulty);
            if (tier > AuctionParams.TierHigh) tier = AuctionParams.TierHigh;
            if (tier < AuctionParams.TierLow) tier = AuctionParams.TierLow;
            return tier;
        }

        /// <summary>⌈a / b⌉（b &gt; 0。負の a も扱う）。System.Math は Carrier.Core で禁止（C9）。</summary>
        public static int CeilDiv(int a, int b)
            => (int)DivRound.Div((Int128)a, (Int128)b, Rounding.Ceiling);

        public static long CeilDivLong(long a, long b)
            => DivRound.NarrowToInt64(DivRound.Div((Int128)a, (Int128)b, Rounding.Ceiling), "CeilDivLong");
    }
}
