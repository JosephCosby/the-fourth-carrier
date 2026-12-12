using System;
using System.Collections.Generic;
using Carrier.Core.Economy;
using Carrier.Core.Ledger;
using Carrier.Core.Model;

namespace Carrier.Core.Market
{
    /// <summary>
    /// (A) ショートスイング条項（32 §7。FR-827〜FR-831・FR-853）。
    ///
    /// ### 本機構が塞いでいる裏技
    /// **`W` 以内の反対売買から実現した差益は全額没収される**（32 §7.3 が保証する性質）。
    /// これが無ければ「高値で増資 → 安値で自社株買い」「IPO → `W` 以内に自社株買い」
    /// 「AI 競合株の短期往復」がそのまま利益になる。
    /// **(A) は保有目的・意図を問わない**（FR-830。宣言の入力そのものが存在しないため回避経路が構成できない）。
    ///
    /// ### 照合方式（32 §7.3）［拘束的］
    /// **最高売却単価と最安購入単価から順に突き合わせる**（Rule 16(b) 実務の
    /// "lowest purchase price against highest sale price"）。**毎ティック実行し突合済みを即時確定する。**
    ///
    /// > **40-02 §3.4 は「FIFO で突合」「基準価格は `R_t` の不利側」と記すが、これは 32 §7.3 と食い違う。**
    /// > 32 §7.3 は (i) 価格順（FIFO ではない）(ii) 突合の単価は**取引の正味単価 `u_i`**
    /// > （手数料・スプレッド・ディスカウント控除後の実効単価）であって `R_t` ではない、と定める。
    /// > **上位（32）を正とする。**`R_t` の不利側は §8.2 の**基準価格の決定**に効くのであって、
    /// > 没収額の計算に再度効かせると同じ規律を二重に適用することになる。→ 判定記録 67 §4 の欠陥 DF-2。
    ///
    /// ### 二重没収の防止
    /// **確定した突合は再突合しない。各取引の数量は高々 1 回だけ没収計算に使われる。**
    /// 実装は `TradeRecord.Qty` を**その場で減算**し、0 になった記録を除去する。
    /// **`Settled` フラグを新設しない** —— `TradeRecord` は 5 フィールド固定であり
    /// （data/gamestate-catalog §3.13・`ManifestTests.EntityTypes_Are14_With84Fields`）、
    /// フィールドを増やすと目録が動く。
    /// </summary>
    public static class TradingShortSwing
    {
        /// <summary>
        /// 32 §7.2 の対象取引表における方向。**売り** ＝ A1・A3・A4・A5・A6。
        /// </summary>
        public static bool IsSell(TradeKind k) => k switch
        {
            TradeKind.A1 => true,   // 上場 AI 競合株の市場売却
            TradeKind.A3 => true,   // 増資（公募）
            TradeKind.A4 => true,   // 増資（第三者割当）
            TradeKind.A5 => true,   // IPO
            TradeKind.A6 => true,   // §9.6 の段階的売出し（§7.4 により対象に含める）
            TradeKind.A2 => false,  // 上場 AI 競合株の市場購入
            TradeKind.A7 => false,  // 自社株買い
            TradeKind.A8 => false,  // M&A による上場 AI 競合株の取得
            TradeKind.A9 => false,  // M&A に伴う自社株の取得（§9.6 加入時処理）
            _ => throw new ArgumentOutOfRangeException(nameof(k), k, "未知の TradeKind（32 §7.2 の列挙外）"),
        };

        public static bool IsBuy(TradeKind k) => !IsSell(k);

        /// <summary>32 §7.2 の対象取引の件数（A1〜A9。A10 は「該当なし」であり対象ではない）。</summary>
        public const int CoveredTradeKindCount = 9;

        public static Money NetUnitPrice(Money grossAmount, long quantity, bool isSell)
        {
            if (quantity <= 0) throw new ArgumentOutOfRangeException(nameof(quantity), quantity, "数量 > 0");
            Rounding r = isSell ? Rounding.Ceiling : Rounding.Floor;
            return new Money(DivRound.NarrowToInt64(
                DivRound.Div((Int128)grossAmount.Raw, (Int128)quantity, r), "TradingShortSwing.NetUnitPrice"));
        }

        /// <summary>取引を `#49 trade_log` に記録する（32 §7.2 の対象取引のみ）。</summary>
        public static void Record(WorldState s, TickIndex t, TradeKind kind, EntityId issuer, long qty, Money unitPrice)
        {
            if (s is null) throw new ArgumentNullException(nameof(s));
            if (qty <= 0) return;
            s.TradeLog.Add(new TradeRecord { Tick = t, Kind = kind, Issuer = issuer, Qty = qty, UnitPrice = unitPrice });
        }

        /// <summary>
        /// `#49 trade_log` を直近 `W+1` ティック分に保つ（40-02 検査点 V-C9）。
        /// **突合が済んだ後に呼ぶ** —— 先に切ると `W` 以内の対を取りこぼす。
        /// </summary>
        public static void Trim(WorldState s, TickIndex now, in TradingParams p)
        {
            if (s is null) throw new ArgumentNullException(nameof(s));
            int oldest = now.Value - p.W;
            for (int i = s.TradeLog.Count - 1; i >= 0; i--)
                if (s.TradeLog[i].Tick.Value < oldest || s.TradeLog[i].Qty <= 0)
                    s.TradeLog.RemoveAt(i);
        }

        /// <summary>
        /// 32 §5.6.1 ⑤: 上場 AI 競合が倒産・退出したとき、当該銘柄の未確定レッグを**全件破棄**する
        /// （差益が実現しないため没収対象が存在しない）。
        /// </summary>
        public static void DiscardIssuer(WorldState s, EntityId issuer)
        {
            if (s is null) throw new ArgumentNullException(nameof(s));
            for (int i = s.TradeLog.Count - 1; i >= 0; i--)
                if (s.TradeLog[i].Issuer == issuer) s.TradeLog.RemoveAt(i);
        }

        /// <summary>
        /// 32 §7.3 の `MATCH`。**銘柄ごとに**突合し、没収額の合計を返す。
        /// `apply = true` のとき `#49 trade_log` の残数量を減算し確定させる（＝ 二重没収の防止）。
        /// `apply = false` は FR-823 の「発注前に正確な見積りを表示する」用の**純粋な見積り**である。
        /// </summary>
        public static Money Match(WorldState s, TickIndex now, in TradingParams p, bool apply)
        {
            if (s is null) throw new ArgumentNullException(nameof(s));
            // 銘柄ごとに独立に突合する（32 §7.3「銘柄 c ごとの取引記録」）。
            // 発行体の集合は trade_log の出現順ではなく **EntityId 昇順**で走査する（決定性。C9）。
            Money total = Money.Zero;
            var issuers = CollectIssuersAscending(s.TradeLog);
            for (int i = 0; i < issuers.Count; i++)
                total += MatchIssuer(s, issuers[i], now, in p, apply);
            return total;
        }

        /// <summary>単一銘柄の突合。<see cref="Match"/> の内側。</summary>
        public static Money MatchIssuer(WorldState s, EntityId issuer, TickIndex now, in TradingParams p, bool apply)
        {
            // 作業用の索引配列（trade_log 本体は apply のときだけ書き換える）
            var sells = new List<int>();
            var buys = new List<int>();
            for (int i = 0; i < s.TradeLog.Count; i++)
            {
                TradeRecord tr = s.TradeLog[i];
                if (tr.Issuer != issuer || tr.Qty <= 0) continue;
                if (IsSell(tr.Kind)) sells.Add(i); else buys.Add(i);
            }
            if (sells.Count == 0 || buys.Count == 0) return Money.Zero;

            // 1. 売りを u 降順、買いを u 昇順。**同値は tick 昇順 → 添字昇順**で決定的に固定する。
            SortByUnitPrice(s.TradeLog, sells, descending: true);
            SortByUnitPrice(s.TradeLog, buys, descending: false);

            // 残数量の作業コピー（apply = false のときは trade_log を汚さない）
            var sellQty = new long[sells.Count];
            var buyQty = new long[buys.Count];
            for (int i = 0; i < sells.Count; i++) sellQty[i] = s.TradeLog[sells[i]].Qty;
            for (int i = 0; i < buys.Count; i++) buyQty[i] = s.TradeLog[buys[i]].Qty;

            Money forfeit = Money.Zero;
            for (int si = 0; si < sells.Count; si++)
            {
                TradeRecord srec = s.TradeLog[sells[si]];
                for (int bi = 0; bi < buys.Count && sellQty[si] > 0; bi++)
                {
                    if (buyQty[bi] <= 0) continue;
                    TradeRecord brec = s.TradeLog[buys[bi]];

                    // |t_s − t_b| > W → 次の候補へ進める（32 §7.3 の 2 行目）
                    int dt = srec.Tick.Value - brec.Tick.Value;
                    if (dt < 0) dt = -dt;
                    if (dt > p.W) continue;

                    // u_s ≤ u_b → この売りに対しては以降の買い（u 昇順）も同様に非正。打ち切る。
                    // **32 §7.3 は「打ち切り」を大域的に書いているが、窓の制約があるため
                    //   売りごとの打ち切りに留める。** 突き合わせる対の集合は
                    //   「`W` 以内かつ `u_s > u_b`」で同一であり、条文の保証（実現差益の全額没収）を弱めない。
                    if (srec.UnitPrice <= brec.UnitPrice) break;

                    long m = sellQty[si] < buyQty[bi] ? sellQty[si] : buyQty[bi];
                    // 没収額 += m × (u_s − u_b)。整数 CU の厳密演算（丸め無し）。
                    forfeit += new Money(checked((srec.UnitPrice.Raw - brec.UnitPrice.Raw) * m));
                    sellQty[si] -= m;
                    buyQty[bi] -= m;
                }
            }

            if (apply && forfeit.Raw != 0)
            {
                // 残数量を書き戻し、0 になった記録を除去する（＝「確定」。再突合しない）
                for (int i = 0; i < sells.Count; i++)
                {
                    TradeRecord tr = s.TradeLog[sells[i]];
                    tr.Qty = sellQty[i];
                    s.TradeLog[sells[i]] = tr;
                }
                for (int i = 0; i < buys.Count; i++)
                {
                    TradeRecord tr = s.TradeLog[buys[i]];
                    tr.Qty = buyQty[i];
                    s.TradeLog[buys[i]] = tr;
                }
                for (int i = s.TradeLog.Count - 1; i >= 0; i--)
                    if (s.TradeLog[i].Qty <= 0) s.TradeLog.RemoveAt(i);
            }
            return forfeit;
        }

        public static void PostForfeit(LedgerBuffer buf, EntityId company, Money forfeit)
        {
            if (forfeit.Raw <= 0) return;
            int section = CashPaths.Section(FsCode.S7, Account.P17_ShortSwingDisgorgement);
            Ledger.Ledger.Post(buf, new JournalEntry(
                company, Account.P17_ShortSwingDisgorgement, forfeit, FsCode.S7), section);
            Ledger.Ledger.Post(buf, new JournalEntry(
                company, Account.A01_Cash, -forfeit, FsCode.S7), section);
        }

        /// <summary>
        /// 当ティック末尾の確定（32 §7.3 の 3 行目）。突合 → 記帳 → ログの切り詰めを 1 本にまとめる。
        /// **記帳は `LedgerBuffer` へ積むのみ**（残高反映は T15。40-01 §2.1.1）。
        /// </summary>
        public static Money SettleTick(WorldState s, LedgerBuffer buf, EntityId company, TickIndex now, in TradingParams p)
        {
            Money forfeit = Match(s, now, in p, apply: true);
            PostForfeit(buf, company, forfeit);
            Trim(s, now, in p);
            return forfeit;
        }

        // ── 補助（決定的な順序づけ。Dictionary/HashSet の列挙を使わない。C9）──────────
        private static List<EntityId> CollectIssuersAscending(List<TradeRecord> log)
        {
            var ids = new List<EntityId>();
            for (int i = 0; i < log.Count; i++)
            {
                EntityId id = log[i].Issuer;
                bool found = false;
                for (int j = 0; j < ids.Count; j++) if (ids[j] == id) { found = true; break; }
                if (!found) ids.Add(id);
            }
            // 挿入ソート（EntityId 昇順）。件数は高々 7 銘柄。
            for (int i = 1; i < ids.Count; i++)
            {
                EntityId key = ids[i];
                int j = i - 1;
                while (j >= 0 && ids[j].Value > key.Value) { ids[j + 1] = ids[j]; j--; }
                ids[j + 1] = key;
            }
            return ids;
        }

        /// <summary>
        /// 単価で並べる。**同値は tick 昇順 → 添字昇順**（決定性のため全順序を与える）。
        /// 挿入ソート（安定・要素数は 1 ティックの注文数に有界）。
        /// </summary>
        private static void SortByUnitPrice(List<TradeRecord> log, List<int> idx, bool descending)
        {
            for (int i = 1; i < idx.Count; i++)
            {
                int key = idx[i];
                int j = i - 1;
                while (j >= 0 && Precedes(log, key, idx[j], descending)) { idx[j + 1] = idx[j]; j--; }
                idx[j + 1] = key;
            }
        }

        private static bool Precedes(List<TradeRecord> log, int a, int b, bool descending)
        {
            TradeRecord ra = log[a], rb = log[b];
            if (ra.UnitPrice.Raw != rb.UnitPrice.Raw)
                return descending ? ra.UnitPrice.Raw > rb.UnitPrice.Raw : ra.UnitPrice.Raw < rb.UnitPrice.Raw;
            if (ra.Tick.Value != rb.Tick.Value) return ra.Tick.Value < rb.Tick.Value;
            return a < b;
        }
    }
}
