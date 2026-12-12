using System;
using Carrier.Core.Commands;
using Carrier.Core.Economy;
using Carrier.Core.Ledger;
using Carrier.Core.Model;

namespace Carrier.Core.Politics
{
    public static class AuctionSettlement
    {
        /// <summary>
        /// `Settle`（`40-03` §3.6）。**phase 19（臨時は phase 6）。**
        /// 区画は **`band`** で切る —— INV-BAND（1 オークションのロットは全て同一帯域）と
        /// AUC-17（同一帯域の次回に合流）・§3.9（1 回の phase 6 で開催する臨時は 1 帯域に限る）により、
        /// **同時に走る 2 つのオークションは必ず別帯域である。**
        /// （`40-03` §3.1 は「オークション識別子で区画化」と書くが、`Lot` に識別子フィールドが無い。→ 欠陥 F-13）
        /// </summary>
        public static void Settle(WorldState s, AuctionParams P, int band,
                                  LedgerBuffer ledger, EventBuffer events, bool dropUnsold = false)
        {
            Span<bool> defaulted = stackalloc bool[Dim.Companies];
            for (int i = 0; i < Dim.Companies; i++) defaulted[i] = false;

            // 開放を先に決済する（AUC-27c の枠のロットが残っているうちに、枠のある自社を開放の有効入札から外す・IsEligibleOpen）
            for (int pool = 0; pool < 2; pool++)
            {
                PoolKind pk = pool == 0 ? PoolKind.Normal : PoolKind.SetAside;
                SettlePool(s, P, band, pk, ledger, events, defaulted, dropUnsold);
            }

            for (int c = 0; c < Dim.Companies; c++)
            {
                if (s.Bids[c].Raw == 0) continue;
                if (defaulted[c]) continue;                       // ★F-4: 没収済みは二重解放しない
                Money bond = AuctionBidding.Bond(P, s.Bids[c]);
                var co = new EntityId(c + 1);
                Ledger.Ledger.Post(ledger, new JournalEntry(co, Account.A01_Cash, bond, FsCode.XFER));
                Ledger.Ledger.Post(ledger, new JournalEntry(co, Account.A02_RestrictedCashBidBond, -bond, FsCode.XFER));
            }

            // ── #110 auction_loss_recovery（A-20「敗者復活」用。Phase C⑦・判定記録 101）─────
            // **`s.Bids` を消す直前**に判定する——消した後では「入札した」事実が失われる
            // （本ファイル冒頭のコメントが `#77 bids` の消去タイミングを本メソッド終端に置く
            //  理由と同型：一時的な事実は消える前に捕まえるほかない）。
            // 「敗北」＝ プレイヤーが本ラウンドで入札したが、本ティックに免許を得られなかったこと
            // （決済不能によるデフォルトも含む——「落札できなかった」という結果は同じ。判定記録 101 §2）。
            if (s.Bids[AuctionValuation.PlayerSlot].Raw != 0)
            {
                // ★KI-023: `License.GrantedTick` は更新（`LicenseFees.Renew`）でも書き換わるため、
                //   免許一覧の走査では「更新」と「本ティックの落札」を混同する。
                //   `LawEvent.LicenseGranted` は落札経路（`LicenseGrant.Grant`）だけが出す事象であり、
                //   `events` は本ティック分のみを保持する（buf 同様 Tick.Run で毎回新規生成）ため、
                //   これで判定すれば更新との混同が起きない。
                bool playerWonThisTick = false;
                var playerCo = new EntityId(AuctionValuation.PlayerSlot + 1);
                for (int i = 0; i < events.Items.Count; i++)
                {
                    if (events.Items[i] is Law.LawEvent.LicenseGranted g && g.Holder == playerCo)
                    {
                        playerWonThisTick = true;
                        break;
                    }
                }
                if (!playerWonThisTick)
                {
                    s.AuctionLossRecovery = new AuctionLossRecovery
                    {
                        LossTick = s.Tick,
                        QualityAtLoss = QualityIndex.NationalPopWeightedQuality(s),
                    };
                }
            }

            ClearBids(s);

        }

        /// <summary>
        /// 通常オークション 1 回の完了。**`BandOf(auction_index)` は Announce〜Settle で不変**でなければ
        /// ならないため、前進は決済の**後**に置く（`40-03` §3.3 が `BandOf(s.auction_index)` で帯域を決める）。
        /// **臨時オークションでは呼ばない**（上記 F-23）。
        /// </summary>
        public static void AdvanceAuctionIndex(WorldState s)
            => s.AuctionIndex = checked(s.AuctionIndex + 1);

        public static void ClearBids(WorldState s)
        {
            for (int c = 0; c < Dim.Companies; c++) s.Bids[c] = Money.Zero;
        }

        private static void SettlePool(WorldState s, AuctionParams P, int band, PoolKind pk,
                                       LedgerBuffer ledger, EventBuffer events, Span<bool> defaulted, bool dropUnsold)
        {
            // ★N-m3: プール内のロットは `id` 以外すべて同一（§3.3 が同一値を与え CHK-02 が検査する）
            Span<int> lotIdx = stackalloc int[16];
            int nLots = 0;
            for (int i = 0; i < s.ActiveLots.Count && nLots < 16; i++)
                if (s.ActiveLots[i].Band == band && s.ActiveLots[i].PoolKind == pk) lotIdx[nLots++] = i;
            if (nLots == 0) return;                                    // ★N-m3: 当該プールは不成立

            Money reserve = s.ActiveLots[lotIdx[0]].Reserve;           // プール内で同値
            Money cap = AuctionValuation.Cap(P, s.ActiveLots[lotIdx[0]].VPub);

            // 有効入札 = 当該プールに適格 かつ b ≥ reserve
            Span<int> valid = stackalloc int[Dim.Companies];
            int nValid = 0;
            for (int c = 0; c < Dim.Companies; c++)
            {
                if (s.Bids[c].Raw == 0) continue;
                if (!AuctionBidding.IsEligibleForLot(s, c, s.ActiveLots[lotIdx[0]])) continue;   // KI-1491・AUC-7b（同じ帯域・世代を持つ社は落札枠を占めない）・AUC-27c
                if (s.Bids[c] < reserve) continue;
                valid[nValid++] = c;
            }

            // AUC-5: INV-LOT は告知と供出で成立させ、決済では有効入札の数で削らない（有効入札が N_open 以下なら全員が R で落札）
            int nEff = nLots;

            SortDescByBid(s, valid, nValid);                           // AUC-9 ＋ AUC-10 タイブレーク

            int nWinners = nValid < nEff ? nValid : nEff;

            // AUC-9: P ＝ max( R , min( 第 (N_open+1) 位の価格算入額 , cap ) )。有効入札が N_open 以下なら P ＝ R
            Money priced = reserve;
            if (nValid > nEff)
            {
                Money next = s.Bids[valid[nEff]];
                priced = Money.Min(next, cap);
                // ★C-BETA: cap が拘束したら**較正不足の警報**（§3.6.1・CHK-05）。通常発生してはならない
                if (priced == cap && cap < next)
                    events.Add(new AuctionEvent.CapBoundDiagnostic(s.Tick, band, cap, next));
            }
            Money pClear = Money.Max(reserve, priced);

            Span<bool> lotConsumed = stackalloc bool[16];
            for (int i = 0; i < 16; i++) lotConsumed[i] = false;

            for (int i = 0; i < nWinners; i++)
            {
                int w = valid[i];
                Lot lot = s.ActiveLots[lotIdx[i]];                     // ★N-m3: 添字順の割り当て
                var co = new EntityId(w + 1);

                // ★KI-025: 自身の入札保証金は本メソッド内で（デフォルトしなければ）同ティック解放される
                //   （下の解放ループ）ため、決済可否の判定に加算する（AuctionInvariants の拘束区間注記どおり）。
                Money selfBond = AuctionBidding.Bond(P, s.Bids[w]);
                // 入札余力 C は未使用の借入枠を含む（AUC-31）ので、現金が足りなければ既存の枠の内で実際に借りてから決済する
                // （F2 記帳・負債・返済予定を ApplyLoan が持つ。PL 裁定 answer-cash の V1）。枠でも足りなければ従来どおり決済不能
                Money funds = s.Cash[w] + selfBond;
                // AI に限る（プレイヤーの決済の不足分の払い方は入札の稟議を作るときに決める・answer-cash2 の W2。AUC-38 の自動発注と同じ線）
                if (funds < pClear && w != AuctionValuation.PlayerSlot)
                {
                    Money shortfall = pClear - funds;
                    if (Economy.BusinessEconomy.AvailableBorrowing(s, w, Economy.MacroRates.Compute(s)) >= shortfall)
                    {
                        Economy.BusinessEconomy.ApplyLoan(s, ledger, w, shortfall, isRepay: false);
                        funds += shortfall;
                    }
                }
                if (funds < pClear)                                    // ★C-7: 決済不能
                {
                    OnSettlementFailure(s, P, w, in lot, ledger, events);
                    defaulted[w] = true;                               // ロットは消費せず繰り越す（AUC-8c ②・AUC-5b）
                    continue;
                }

                // 落札代金: 免許を無形固定資産に計上（`42` §8.1・`40-03` §8.1）
                Ledger.Ledger.Post(ledger, new JournalEntry(co, Account.A05_LicenseIntangible, pClear, FsCode.S6));
                Ledger.Ledger.Post(ledger, new JournalEntry(co, Account.A01_Cash, -pClear, FsCode.S6));

                EntityId granted = GrantLicense(s, in lot, co, events);   // §4.3（★この経路のみ）
                int gi = Law.LicenseRules.IndexOf(s, granted);
                if (gi >= 0) { License gl = s.Licenses[gi]; gl.BookCost = pClear; s.Licenses[gi] = gl; }   // 免許ごとの取得原価（answer-redo の S3）

                if (w != AuctionValuation.PlayerSlot)                  // ★24 裁定 1: AUC-38 は AI 落札者に限る
                    RegisterBuildoutCommitment(s, co, in lot, events);
                // プレイヤーの規律は AUC-36（入札時）＋LIC-3（期限）＋REG-16/LIC-10（制裁）＋FR-887（非転売）が持つ。
                // 自動発注は FR-201 に反し 40-01 T0 の CapexCap 検査を素通りする。

                lotConsumed[i] = true;
                events.Add(new AuctionEvent.AuctionResult(s.Tick, band, pk, co, lot.Id, pClear));
            }

            // 供出しなかった／売れ残ったロットは繰越（AUC-5b。次回告知で再凍結される）
            int carried = 0, dropped = 0;
            for (int i = nLots - 1; i >= 0; i--)
            {
                if (i < 16 && lotConsumed[i]) continue;
                if (dropUnsold) { dropped++; continue; }   // AUC-17f: 売れ残りは繰り越さず捨てる
                AuctionAnnounce.AddCarried(s, s.ActiveLots[lotIdx[i]]);
                carried++;
            }
            if (carried > 0 || dropped > 0)
                events.Add(new AuctionEvent.AuctionUnsold(s.Tick, band, pk, carried));

            // 当該帯域・当該プールの active_lots を落とす（降順に削除して添字を壊さない）
            for (int i = nLots - 1; i >= 0; i--) s.ActiveLots.RemoveAt(lotIdx[i]);
        }

        /// <summary>
        /// AUC-9 の降順整列 ＋ AUC-10 のタイブレーク（**決定的。抽選を用いない**）:
        /// `(a) 全国シェア昇順 → (b) 直近 1 回のオークションで開放ロットを落札していない者 → (c) EntityId 昇順`。
        ///
        /// **［欠陥 F-12］**(b) の判定に要る「**そのロットが開放プール由来か**」は `License` に保持されていない
        /// （`41` §2.5 の 15 フィールドに `pool_kind` が無い）。本実装は
        /// **「直近 20 ティック以内に付与された Active 免許を持つか」**で代用する。
        /// 挿入ソート（`Array.Sort` の比較子は非決定的な順序を持ちうるため用いない）。
        /// </summary>
        public static void SortDescByBid(WorldState s, Span<int> idx, int n)
        {
            for (int i = 1; i < n; i++)
            {
                int key = idx[i];
                int j = i - 1;
                while (j >= 0 && Precedes(s, key, idx[j]))
                {
                    idx[j + 1] = idx[j];
                    j--;
                }
                idx[j + 1] = key;
            }
        }

        /// <summary>a が b より先（上位）に来るか。</summary>
        private static bool Precedes(WorldState s, int a, int b)
        {
            if (s.Bids[a] != s.Bids[b]) return s.Bids[a] > s.Bids[b];        // 降順
            Fx sa = AuctionValuation.NationalShare(s, a);
            Fx sb = AuctionValuation.NationalShare(s, b);
            if (sa != sb) return sa < sb;                                     // (a) シェア昇順
            bool wa = WonRecently(s, a), wb = WonRecently(s, b);
            if (wa != wb) return !wa;                                         // (b) 直近落札していない者
            return a < b;                                                     // (c) EntityId 昇順
        }

        /// <summary>AUC-10 (b): 直近 20 ティック（1 周期）以内に免許を付与（落札・更新）されたか。</summary>
        public static bool WonRecently(WorldState s, int c)
        {
            var co = new EntityId(c + 1);
            for (int i = 0; i < s.Licenses.Count; i++)
            {
                License lic = s.Licenses[i];
                if (lic.Holder != co || lic.Status != LicenseStatus.Active) continue;
                if (lic.GrantedTick.Value > s.Tick.Value - AuctionCalendar.CycleTicks) return true;
            }
            return false;
        }

        // ── §3.7 デフォルト処理（AUC-8c）───────────────────────────────────────

        /// <summary>
        /// `OnSettlementFailure`（`40-03` §3.7・AUC-8c）。
        /// ①保証金の没収（S7・**どの主体の現金も増やさない**）②当該ロットは繰り越す（呼び出し元）③次の通常オークションの決済の期まで資格停止。
        /// **★繰り上げ落札を行わない**（AUC-8c-2。次順位者にとって第一価格になり優越性が壊れる）。
        /// </summary>
        public static void OnSettlementFailure(WorldState s, AuctionParams P, int c, in Lot lot,
                                               LedgerBuffer ledger, EventBuffer events)
        {
            Money bond = AuctionBidding.Bond(P, s.Bids[c]);
            var co = new EntityId(c + 1);
            Ledger.Ledger.Post(ledger, new JournalEntry(co, Account.P15_FinesAndFees, bond, FsCode.S7));
            Ledger.Ledger.Post(ledger, new JournalEntry(co, Account.A02_RestrictedCashBidBond, -bond, FsCode.S7));
            events.Add(new AuctionEvent.LotReturnedToRegulator(s.Tick, lot.Id, lot.Band));
            // AUC-8c ③: 暦は 20 期か 40 期なので期の数でなく競りの回で数える。通常の決済の期なら次の回、臨時なら今の番号の回の決済まで
            int idx = s.AuctionIndex;
            TickIndex until = AuctionCalendar.NormalSettleTick(s.MasterSeed, idx);
            while (until.Value <= s.Tick.Value) until = AuctionCalendar.NormalSettleTick(s.MasterSeed, ++idx);
            s.BidderSuspendedUntil[c] = until.Value;
            events.Add(new AuctionEvent.BidderSuspended(co, until));
        }

        // ── §4.3 GrantLicense（**この経路のみ**）───────────────────────────────

        public static EntityId GrantLicense(WorldState s, in Lot lot, EntityId winner, EventBuffer events)
            => Law.LicenseGrant.Grant(s, lot.Band, lot.Gen, lot.Tier, lot.VPub, winner, events);

        // ── AUC-38 ＋ `31` §8.1.1 規則 BC-1 ────────────────────────────────────

        /// <summary>
        /// `RegisterBuildoutCommitment`（`40-03` §3.6。**AI 落札者のみ**）。
        /// 按分は `31` §8.1.1 規則 BC-1（未カバー人口比の比例配分 ＋ 最大剰余法）。
        /// **乱数を 1 個も引かない**（裁定 1 要件 (ii)）。**Σ amount ＝ lot.k_buildout**（要件 (i)・CHK-20）。
        /// </summary>
        public static void RegisterBuildoutCommitment(WorldState s, EntityId w, in Lot lot, EventBuffer events)
        {
            int c = w.Value - 1;
            Money K = lot.KBuildout;
            if (K.Raw <= 0) return;                                   // K = 0 は 0 件発行で要件 (i) を満たす

            Span<long> wt = stackalloc long[Dim.Markets];
            long sum = 0;
            for (int m = 0; m < Dim.Markets; m++)
            {
                long pop = AuctionValuation.Pop(s, m);                // ★ComputeVpub の POP_m と同一の束縛（裁定 2）
                Fx uncovered = Fx.One - s.Cov[WorldState.IdxCM(c, m)];
                if (uncovered.Raw < 0) uncovered = Fx.Zero;
                // Fx × Count → Count・切り捨て明示（`41` §1.2）
                Int128 u = DivRound.Div((Int128)pop * uncovered.Raw, (Int128)Fx.OneRaw, Rounding.Floor);
                wt[m] = DivRound.NarrowToInt64(u, "RegisterBuildoutCommitment.u");
                sum += wt[m];
            }
            if (sum <= 0)                                             // BC-1 の場合分け（満被覆時の退避）
                for (int m = 0; m < Dim.Markets; m++) wt[m] = AuctionValuation.Pop(s, m);

            Span<Money> q = stackalloc Money[Dim.Markets];
            Round.LargestRemainder(K, wt, q);                          // 最大剰余法（E-R2・E-R3 総和保存を事後表明）

            for (int m = 0; m < Dim.Markets; m++)                      // マーケット ID 昇順・0 額は発行しない
            {
                if (q[m].Raw <= 0) continue;
                s.AddCapexOrder(new CapexOrder
                {
                    Company = w, Market = new EntityId(m), Gen = lot.Gen,
                    Amount = q[m], OrderTick = s.Tick,
                });
                events.Add(new AuctionEvent.CapexOrderPlaced(w, m, lot.Gen, q[m], s.Tick));
            }
        }
    }
}
