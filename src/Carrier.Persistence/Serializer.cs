using System;
using System.Collections.Generic;
using System.IO;
using Carrier.Core.Governance;
using Carrier.Core.Ledger;
using Carrier.Core.Model;

namespace Carrier.Persistence
{
    /// <summary>
    /// 正準バイト列の直列化。data/serialization の SER-1〜SER-7・40-01 §6。
    /// SER-2: 型・フィールドとも ID 昇順に出力。同一状態から常に同一バイト列。
    /// SER-6: 配列・リストは [長さ][要素…]。要素順を EntityId 昇順に正規化。
    /// </summary>
    public static class Serializer
    {
        /// <summary>フィールド ID → 書込／読込。SER-2 のため ID 昇順に反復する。</summary>
        private sealed record FieldCodec(int Id, string Name,
            Action<BinaryWriter, WorldState> Write, Action<BinaryReader, WorldState> Read);

        private static readonly FieldCodec[] Codecs = BuildCodecs();

        /// <summary>本直列化器が扱うフィールド ID の一覧（マニフェスト照合 C1・SER-3 の CI 強制に用いる）。</summary>
        public static IReadOnlyList<int> HandledFieldIds
        {
            get { var a = new int[Codecs.Length]; for (int i = 0; i < Codecs.Length; i++) a[i] = Codecs[i].Id; return a; }
        }

        public static IReadOnlyList<(int Id, string Name)> HandledFields
        {
            get
            {
                var a = new (int, string)[Codecs.Length];
                for (int i = 0; i < Codecs.Length; i++) a[i] = (Codecs[i].Id, Codecs[i].Name);
                return a;
            }
        }

        /// <summary>正準バイト列を返す。往復一致（FR-932）の比較対象。</summary>
        public static byte[] ToCanonicalBytes(WorldState s)
        {
            using var ms = new MemoryStream();
            using (var w = new BinaryWriter(ms, System.Text.Encoding.UTF8, leaveOpen: true))
            {
                for (int i = 0; i < Codecs.Length; i++)
                {
                    if (Omitted(s, Codecs[i].Id)) continue;
                    w.Write(Codecs[i].Id);      // フィールド ID を明示（SER-1）
                    Codecs[i].Write(w, s);
                }
            }
            return ms.ToArray();
        }

        /// <summary>
        /// フィールドごとのバイト断片を返す（診断用）。
        /// P-4 の「比較の識別力」——どのフィールドが実際に変化しているか——の測定に用いる。
        /// </summary>
        public static (int Id, string Name, byte[] Bytes)[] ToFieldSegments(WorldState s)
        {
            var outp = new System.Collections.Generic.List<(int, string, byte[])>(Codecs.Length);
            for (int i = 0; i < Codecs.Length; i++)
            {
                if (Omitted(s, Codecs[i].Id)) continue;
                using var ms = new MemoryStream();
                using (var w = new BinaryWriter(ms, System.Text.Encoding.UTF8, leaveOpen: true))
                    Codecs[i].Write(w, s);
                outp.Add((Codecs[i].Id, Codecs[i].Name, ms.ToArray()));
            }
            return outp.ToArray();
        }

        /// <summary>
        /// Legacy の世界（GovernanceMode.Legacy）で書かない統治の欄（#126〜128）。#129 以降はモードを問わず読むので Legacy でも書く
        /// （保存・再開で発注上限と評価が変わらないことを、版 19 の Legacy のバイト一致より優先する・PL 裁定 answer-pbr2 の U2）
        /// </summary>
        private static bool IsLegacyOmitted(int id) => id >= 126 && id <= 128;

        private const int ShowcaseTermField = 136;
        // 書き出しで省くことがある欄（Omitted と同じ欄）。読み込みはこれで飛ばす（末尾でない欄を足しても読めるように・Opus のレビュー P3-C）
        private const int SeriesKeysField = 137;
        // 版 39: 年次表彰（goal-system §7.1・20261125-d456931b）。統治の期を 1 度も閉じていない世界は書かない
        private const int AwardField = 138;
        // 版 39: 部署の着任と研修中・声への部長の返事（ringi-spec §11.1・§12.1・20261125-d456931b k2）。Legacy は書かない。版 35〜38 のセーブは行なしで読む
        private const int StaffingField = 139, VoiceRepliesField = 140;
        // 版 40: 中途の課長採用の候補の表と、席の表に無い役員の人物キー（ringi-spec §12.1・20261125-d456931b k1）。版 35〜39 のセーブは行なしで読む
        private const int HireCandidatesField = 141, OfficerPeopleField = 142;
        // 版 41: 年次表彰の売上の年（AW-02 の 3 年の伸び・判断 20261125-cc611ff1）。#138 の後に読むので s.Award は読み込み済み。版 35〜40 のセーブは年の無い状態で読む（3 年の伸びは閉じた年度から積む）
        private const int AwardRevenueField = 144;
        private static bool IsOptional(int id) => IsLegacyOmitted(id) || id == ShowcaseTermField || id == SeriesKeysField || id == AwardField || id == StaffingField || id == VoiceRepliesField || id == HireCandidatesField || id == OfficerPeopleField || id == AwardRevenueField || id == MisconductField || id == MisconductHandsField || id == FoundedTickField || id == BidderSuspendedField || id == LateEntrantGenField || id == ShareLeadStreakField || id == SecondChanceField || id == RegimeWaitsField;
        // 版 42: 裏の手（misconduct.md §10）。使っていない世界は書かない。版 35〜41 のセーブは null で読む
        private const int MisconductField = 143;
        // 版 43: 裏の手の手の表（misconduct.md §12）。手ごとの変種と部下の出来事の印・報告が来た出来事。#143 の並びは変えない（版 42 のセーブをそのまま読む）。版 42 以前のセーブは変種なしで読む
        private const int MisconductHandsField = 147;
        // 版 44: 創業から始めた対局の創業のティック（FoundingStart・20261208-0bdcbdf0）。IPO 直前の始まり（-1）は書かない。版 43 以前のセーブは -1 で読む
        private const int FoundedTickField = 148;
        // 版 45: 入札資格停止の終わりのティック（AUC-8c ③）。どの社も停止していないときは書かない。版 44 以前のセーブは停止なしで読む
        private const int BidderSuspendedField = 149;
        // 版 46: 後発事業者枠の適格を告知の期に固めた世代（AUC-27c）。枠が無い（-1）ときは書かない。版 45 以前のセーブは枠なしで読む
        private const int LateEntrantGenField = 150;
        // 版 47: FR-113 の首位の連続ティック数（20261210-bcd2d1d1）。0 のときは書かない。版 46 以前のセーブは 0 で読む
        private const int ShareLeadStreakField = 151;
        // 版 48: AUC-17f の世代の印と予告中（k86）。印 0 かつ予告なしのときは書かない。版 47 以下のセーブは PostLoadFixups[48] が今の世代以下を済みにして読む
        private const int SecondChanceField = 152;
        // 版 49: 政権待ちの印と回した事（#153・PL-13〜15）。空のときは書かない。版 48 以前のセーブは空で読む
        private const int RegimeWaitsField = 153;

        private static bool Omitted(WorldState s, int id) =>
            (s.GovernanceMode == GovernanceMode.Legacy && IsLegacyOmitted(id)) ||
            (id == ShowcaseTermField && s.ShowcaseTerm == null) ||
            (id == SeriesKeysField && s.GovernanceMode == GovernanceMode.Legacy) ||
            ((id == AwardField || id == AwardRevenueField) && s.Award == null) ||
            ((id == MisconductField || id == MisconductHandsField) && s.Misconduct == null) ||
            (id == FoundedTickField && s.FoundedTick < 0) ||
            (id == BidderSuspendedField && Array.TrueForAll(s.BidderSuspendedUntil, t => t == 0)) ||
            (id == LateEntrantGenField && s.LateEntrantGen < 0) ||
            (id == ShareLeadStreakField && s.ShareLeadStreak == 0) ||
            (id == SecondChanceField && s.SecondChance.SeenGenMask == 0 && s.SecondChance.SettleTick == 0) ||
            (id == RegimeWaitsField && (s.Governance == null || s.Governance.RegimeWaits.Count == 0)) ||
            ((id == StaffingField || id == VoiceRepliesField || id == HireCandidatesField || id == OfficerPeopleField) && s.GovernanceMode == GovernanceMode.Legacy);

        public static WorldState FromCanonicalBytes(byte[] bytes)
        {
            var s = new WorldState();
            using var ms = new MemoryStream(bytes, writable: false);
            using var r = new BinaryReader(ms, System.Text.Encoding.UTF8, leaveOpen: true);
            for (int i = 0; i < Codecs.Length; i++)
            {
                if (ms.Position >= ms.Length) break;

                int id = r.ReadInt32();
                while (id != Codecs[i].Id && IsOptional(Codecs[i].Id) && i + 1 < Codecs.Length) i++;   // 省ける欄（Legacy の統治の 3 欄・続けない遊びの 136）は書かれていないことがある
                if (id != Codecs[i].Id)
                    throw new InvalidDataException($"SER-2 違反: 期待 ID {Codecs[i].Id}、実際 {id}");
                Codecs[i].Read(r, s);
            }
            return s;
        }

        // ── 基本型の書込・読込 ────────────────────────────────────────────
        private static void WMoney(BinaryWriter w, Money m) => w.Write(m.Raw);
        private static Money RMoney(BinaryReader r) => new Money(r.ReadInt64());
        private static void WFx(BinaryWriter w, Fx f) => w.Write(f.Raw);
        private static Fx RFx(BinaryReader r) => new Fx(r.ReadInt64());
        private static void WTick(BinaryWriter w, TickIndex t) => w.Write(t.Value);
        private static TickIndex RTick(BinaryReader r) => new TickIndex(r.ReadInt32());
        private static void WTickN(BinaryWriter w, TickIndex? t)
        { w.Write(t.HasValue); w.Write(t?.Value ?? 0); }
        private static TickIndex? RTickN(BinaryReader r)
        { bool has = r.ReadBoolean(); int v = r.ReadInt32(); return has ? new TickIndex(v) : (TickIndex?)null; }
        private static void WEid(BinaryWriter w, EntityId e) => w.Write(e.Value);
        private static EntityId REid(BinaryReader r) => new EntityId(r.ReadInt32());

        private static void WLongs(BinaryWriter w, long[] a)
        { w.Write(a.Length); for (int i = 0; i < a.Length; i++) w.Write(a[i]); }
        private static void RLongs(BinaryReader r, long[] a)
        { int n = r.ReadInt32(); Expect(n, a.Length); for (int i = 0; i < n; i++) a[i] = r.ReadInt64(); }

        private static void WInts(BinaryWriter w, int[] a)
        { w.Write(a.Length); for (int i = 0; i < a.Length; i++) w.Write(a[i]); }
        private static void RInts(BinaryReader r, int[] a)
        { int n = r.ReadInt32(); Expect(n, a.Length); for (int i = 0; i < n; i++) a[i] = r.ReadInt32(); }

        private static void WBools(BinaryWriter w, bool[] a)
        { w.Write(a.Length); for (int i = 0; i < a.Length; i++) w.Write(a[i]); }
        private static void RBools(BinaryReader r, bool[] a)
        { int n = r.ReadInt32(); Expect(n, a.Length); for (int i = 0; i < n; i++) a[i] = r.ReadBoolean(); }

        private static void WMoneys(BinaryWriter w, Money[] a)
        { w.Write(a.Length); for (int i = 0; i < a.Length; i++) w.Write(a[i].Raw); }
        private static void RMoneys(BinaryReader r, Money[] a)
        { int n = r.ReadInt32(); Expect(n, a.Length); for (int i = 0; i < n; i++) a[i] = new Money(r.ReadInt64()); }

        private static void WFxs(BinaryWriter w, Fx[] a)
        { w.Write(a.Length); for (int i = 0; i < a.Length; i++) w.Write(a[i].Raw); }
        private static void RFxs(BinaryReader r, Fx[] a)
        { int n = r.ReadInt32(); Expect(n, a.Length); for (int i = 0; i < n; i++) a[i] = new Fx(r.ReadInt64()); }

        private static void WTicks(BinaryWriter w, TickIndex[] a)
        { w.Write(a.Length); for (int i = 0; i < a.Length; i++) w.Write(a[i].Value); }
        private static void RTicks(BinaryReader r, TickIndex[] a)
        { int n = r.ReadInt32(); Expect(n, a.Length); for (int i = 0; i < n; i++) a[i] = new TickIndex(r.ReadInt32()); }

        private static void Expect(int got, int want)
        { if (got != want) throw new InvalidDataException($"配列長の不一致: 期待 {want}、実際 {got}"); }

        /// <summary>1件24B。変えたら ReadLogRing の entryBytes も合わせる。</summary>
        private static void WriteLogRing(BinaryWriter w, LogEntry[] a, long seq)
        {
            w.Write(a.Length);
            for (int i = 0; i < a.Length; i++)
            {
                LogEntry e = a[i];
                WTick(w, e.Tick); w.Write(e.Kind); w.Write(e.A0); w.Write(e.A1); w.Write(e.V);
            }
            w.Write(seq);
        }

        /// <summary>
        /// **`target.Length`（ファイルの `len` ではなく現在のビルドの `Dim`）を基準に分岐する。**
        /// - `len == target.Length`: **逐語コピー**（CP-10 が要求する完全再現。添字そのまま）。
        /// - 異なる: `Seq` から**新しい順** `min(seq, len, target.Length)` 件だけを
        ///   `(seq−k) % len → (seq−k) % target.Length`（`k = 1..件数`）で再配置する。
        ///   `target` は呼出前にゼロクリアする（縮小時に古い添字の残骸を残さない）。
        /// **`Serializer` の他 codec と同じ「診断・テスト用に public」の先例**
        /// （`ToFieldSegments`／`HandledFields` 同様）——陽性対照（`Dim` を変えずに `target` の
        /// 長さだけ変えて再配置を確かめる単体テスト）がこの口を直接呼ぶ。
        /// </summary>
        public static void ReadLogRing(BinaryReader r, LogEntry[] target, out long seq)
        {
            int len = r.ReadInt32();

            if (len < 0)
                throw new InvalidDataException($"#121/#122 log_ring: 要素数 {len} が負です。");
            const int entryBytes =
                sizeof(int) /* Tick */ + sizeof(int) /* Kind */ + sizeof(int) /* A0 */ + sizeof(int) /* A1 */ + sizeof(long) /* V */;
            long remaining = r.BaseStream.Length - r.BaseStream.Position;
            // KI-295: 負を0に丸めない上限判定。
            long spaceForEntries = remaining - sizeof(long) /* 末尾 seq */;
            long maxLen = spaceForEntries < 0 ? -1 : spaceForEntries / entryBytes;
            if (maxLen < 0 || len > maxLen)
                throw new InvalidDataException(
                    $"#121/#122 log_ring: 要素数 {len} が残りストリーム長（{remaining}B）に収まりません。");

            var src = new LogEntry[len];
            for (int i = 0; i < len; i++)
            {
                src[i] = new LogEntry
                {
                    Tick = RTick(r), Kind = r.ReadInt32(), A0 = r.ReadInt32(), A1 = r.ReadInt32(),
                    V = r.ReadInt64(),
                };
            }
            long fileSeq = r.ReadInt64();
            seq = fileSeq;

            if (len == target.Length)
            {
                Array.Copy(src, target, len);
                return;
            }

            Array.Clear(target, 0, target.Length);
            if (len == 0) return;
            // KI-295: 上限飽和（seq・旧len・新lenの最小）。
            long n = Math.Min(fileSeq, Math.Min(len, target.Length));
            for (long k = 1; k <= n; k++)
            {
                int srcIdx = (int)((fileSeq - k) % len);
                int dstIdx = (int)((fileSeq - k) % target.Length);
                target[dstIdx] = src[srcIdx];
            }
        }

        private static void WriteAnnualSamples(BinaryWriter w, long[] a, int seriesCount, int firstTick, int count)
        {
            w.Write(a.Length);
            w.Write(seriesCount);
            w.Write(firstTick);
            for (int i = 0; i < a.Length; i++) w.Write(a[i]);
            w.Write(count);
        }

        public static void ReadAnnualSamples(BinaryReader r, long[] target, int seriesCount, out int count, out int firstTick)
        {
            int len = r.ReadInt32();
            int fileSeriesCount = r.ReadInt32();
            firstTick = r.ReadInt32();

            if (len < 0)
                throw new InvalidDataException($"#125 ending_samples: 要素数 {len} が負です。");
            if (fileSeriesCount != seriesCount)
                throw new InvalidDataException(
                    $"#125 ending_samples: 系列数が一致しません（ファイル={fileSeriesCount}、期待={seriesCount}）。"
                    + "系列の追加・削除は許容型 codec の対象外の hard 変更です。");
            if (seriesCount > 0 && len % seriesCount != 0)
                throw new InvalidDataException(
                    $"#125 ending_samples: 要素数 {len} が系列数 {seriesCount} で割り切れません。");

            long remaining = r.BaseStream.Length - r.BaseStream.Position;
            // KI-295: 負を0に丸めない上限判定。
            long spaceForEntries = remaining - 4 /* 末尾 count */;
            long maxLen = spaceForEntries < 0 ? -1 : spaceForEntries / 8;
            if (maxLen < 0 || len > maxLen)
                throw new InvalidDataException(
                    $"#125 ending_samples: 要素数 {len} が残りストリーム長（{remaining}B）に収まりません。");

            var src = new long[len];
            for (int i = 0; i < len; i++) src[i] = r.ReadInt64();
            int fileCount = r.ReadInt32();

            if (len == target.Length)
            {
                Array.Copy(src, target, len);
                count = Math.Max(fileCount, 0);
                return;
            }

            Array.Clear(target, 0, target.Length);
            int oldCap = seriesCount > 0 ? len / seriesCount : 0;
            int newCap = seriesCount > 0 ? target.Length / seriesCount : 0;
            // KI-295: 上限飽和（旧容量・新容量の小さい方でクランプ）。
            int n = Math.Clamp(fileCount, 0, Math.Min(oldCap, newCap));
            for (int sIdx = 0; sIdx < seriesCount; sIdx++)
                for (int i = 0; i < n; i++)
                    target[sIdx * newCap + i] = src[sIdx * oldCap + i];
            count = n;
        }

        private static FieldCodec[] BuildCodecs()
        {
            var list = new List<FieldCodec>
            {
                new(1, "master_seed", (w, s) => w.Write(s.MasterSeed), (r, s) => s.MasterSeed = r.ReadInt64()),
                new(2, "tick", (w, s) => WTick(w, s.Tick), (r, s) => s.Tick = RTick(r)),
                new(3, "phase", (w, s) => w.Write(s.Phase.ToIntExplicit()), (r, s) => s.Phase = new Phase(r.ReadInt32())),
                new(4, "difficulty", (w, s) => w.Write((int)s.Difficulty), (r, s) => s.Difficulty = (Difficulty)r.ReadInt32()),
                new(5, "next_entity_id", (w, s) => w.Write(s.NextEntityId), (r, s) => s.NextEntityId = r.ReadInt32()),
                new(6, "integrity_compromised", (w, s) => w.Write(s.IntegrityCompromised), (r, s) => s.IntegrityCompromised = r.ReadBoolean()),
                new(7, "campaign_achieved_tick", (w, s) => WTickN(w, s.CampaignAchievedTick), (r, s) => s.CampaignAchievedTick = RTickN(r)),
                new(8, "c", (w, s) => WFx(w, s.C), (r, s) => s.C = RFx(r)),
                new(9, "pi", (w, s) => WFx(w, s.Pi), (r, s) => s.Pi = RFx(r)),
                new(10, "z", (w, s) => WFx(w, s.Z), (r, s) => s.Z = RFx(r)),
                new(11, "c_prev", (w, s) => WFx(w, s.CPrev), (r, s) => s.CPrev = RFx(r)),
                new(12, "N", (w, s) => WLongs(w, s.N), (r, s) => RLongs(r, s.N)),
                new(13, "n", (w, s) => WLongs(w, s.SubN), (r, s) => RLongs(r, s.SubN)),
                new(14, "p", (w, s) => WMoneys(w, s.P), (r, s) => RMoneys(r, s.P)),
                new(15, "churn_acc", (w, s) => WFxs(w, s.ChurnAcc), (r, s) => RFxs(r, s.ChurnAcc)),
                new(16, "ad_budget", (w, s) => WMoneys(w, s.AdBudget), (r, s) => RMoneys(r, s.AdBudget)),
                new(17, "equip", (w, s) => WMoneys(w, s.Equip), (r, s) => RMoneys(r, s.Equip)),
                new(18, "equip_cost", (w, s) => WMoneys(w, s.EquipCost), (r, s) => RMoneys(r, s.EquipCost)),
                new(19, "equip_age", (w, s) => WFxs(w, s.EquipAge), (r, s) => RFxs(r, s.EquipAge)),
                new(20, "cov", (w, s) => WFxs(w, s.Cov), (r, s) => RFxs(r, s.Cov)),
                new(21, "cap", (w, s) => WFxs(w, s.Cap), (r, s) => RFxs(r, s.Cap)),
                new(22, "current_gen", (w, s) => w.Write(s.CurrentGen), (r, s) => s.CurrentGen = r.ReadInt32()),
                new(23, "gen_ann_tick", (w, s) => WTicks(w, s.GenAnnTick), (r, s) => RTicks(r, s.GenAnnTick)),
                new(24, "gen_sw_tick", (w, s) => WTicks(w, s.GenSwTick), (r, s) => RTicks(r, s.GenSwTick)),
                new(25, "gen_perf", (w, s) => WFxs(w, s.GenPerf), (r, s) => RFxs(r, s.GenPerf)),
                new(26, "gen_capex", (w, s) => WMoneys(w, s.GenCapex), (r, s) => RMoneys(r, s.GenCapex)),
                new(27, "accounts", (w, s) => WMoneys(w, s.Accounts), (r, s) => RMoneys(r, s.Accounts)),
                new(28, "cash", (w, s) => WMoneys(w, s.Cash), (r, s) => RMoneys(r, s.Cash)),
                new(29, "fs_ledger_tick", WriteJournal, ReadJournal),
                new(30, "pl_acc", (w, s) => WMoneys(w, s.PlAcc), (r, s) => RMoneys(r, s.PlAcc)),
                new(31, "cf_acc", (w, s) => WMoneys(w, s.CfAcc), (r, s) => RMoneys(r, s.CfAcc)),
                new(32, "retained", (w, s) => WMoneys(w, s.Retained), (r, s) => RMoneys(r, s.Retained)),
                new(33, "equity_paid", (w, s) => WMoneys(w, s.EquityPaid), (r, s) => RMoneys(r, s.EquityPaid)),
                new(34, "debt", (w, s) => WMoneys(w, s.Debt), (r, s) => RMoneys(r, s.Debt)),
                new(35, "debt_schedule", (w, s) => WMoneys(w, s.DebtSchedule), (r, s) => RMoneys(r, s.DebtSchedule)),
                new(36, "undrawn", (w, s) => WMoneys(w, s.Undrawn), (r, s) => RMoneys(r, s.Undrawn)),
                new(37, "rating", (w, s) => { w.Write(s.RatingArr.Length); for (int i = 0; i < s.RatingArr.Length; i++) w.Write((int)s.RatingArr[i]); },
                                   (r, s) => { int n = r.ReadInt32(); Expect(n, s.RatingArr.Length); for (int i = 0; i < n; i++) s.RatingArr[i] = (Rating)r.ReadInt32(); }),
                new(38, "ebit_ma4", (w, s) => WMoneys(w, s.EbitMa4), (r, s) => RMoneys(r, s.EbitMa4)),
                new(39, "dividend_streak", (w, s) => WInts(w, s.DividendStreak), (r, s) => RInts(r, s.DividendStreak)),
                new(40, "payout_ratio", (w, s) => WFxs(w, s.PayoutRatio), (r, s) => RFxs(r, s.PayoutRatio)),
                new(41, "bonds", WriteBonds, ReadBonds),
                new(42, "S", (w, s) => WLongs(w, s.S), (r, s) => RLongs(r, s.S)),
                new(43, "F_s", (w, s) => WLongs(w, s.FriendlyShares), (r, s) => RLongs(r, s.FriendlyShares)),
                new(44, "hold", (w, s) => WLongs(w, s.Hold), (r, s) => RLongs(r, s.Hold)),
                new(45, "A", (w, s) => WLongs(w, s.CumAbsorb), (r, s) => RLongs(r, s.CumAbsorb)),
                new(46, "P_hat", (w, s) => WMoneys(w, s.PHat), (r, s) => RMoneys(r, s.PHat)),
                new(47, "price_hist", (w, s) => { WMoneys(w, s.PriceHistPrice); WLongs(w, s.PriceHistVol); WInts(w, s.PriceHistHead); },
                                      (r, s) => { RMoneys(r, s.PriceHistPrice); RLongs(r, s.PriceHistVol); RInts(r, s.PriceHistHead); }),
                new(48, "pool", (w, s) => WMoney(w, s.Pool), (r, s) => s.Pool = RMoney(r)),
                new(49, "trade_log", WriteTradeLog, ReadTradeLog),
                new(50, "auth_remaining", (w, s) => w.Write(s.AuthRemaining), (r, s) => s.AuthRemaining = r.ReadInt64()),
                new(51, "auth_expiry", (w, s) => WTick(w, s.AuthExpiry), (r, s) => s.AuthExpiry = RTick(r)),
                new(52, "auth_pending_tick", (w, s) => WTickN(w, s.AuthPendingTick), (r, s) => s.AuthPendingTick = RTickN(r)),
                new(53, "buyback_recent", (w, s) => WLongs(w, s.BuybackRecent), (r, s) => RLongs(r, s.BuybackRecent)),
                new(54, "pending_disposal", (w, s) => w.Write(s.PendingDisposal), (r, s) => s.PendingDisposal = r.ReadInt64()),
                new(55, "disposal_deadline", (w, s) => WTickN(w, s.DisposalDeadline), (r, s) => s.DisposalDeadline = RTickN(r)),
                new(56, "listed_since", (w, s) => WTickN(w, s.ListedSince), (r, s) => s.ListedSince = RTickN(r)),
                new(57, "regime", (w, s) => w.Write((int)s.Regime), (r, s) => s.Regime = (Regime)r.ReadInt32()),
                new(58, "regime_transition_progress", (w, s) => w.Write(s.RegimeTransitionProgress), (r, s) => s.RegimeTransitionProgress = r.ReadInt32()),
                new(59, "opinion", (w, s) => WFxs(w, s.Opinion), (r, s) => RFxs(r, s.Opinion)),
                new(60, "scandal", (w, s) => WFx(w, s.Scandal), (r, s) => s.Scandal = RFx(r)),
                new(61, "election_index", (w, s) => w.Write(s.ElectionIndex), (r, s) => s.ElectionIndex = r.ReadInt32()),
                new(62, "auction_index", (w, s) => w.Write(s.AuctionIndex), (r, s) => s.AuctionIndex = r.ReadInt32()),
                new(63, "ruling_index", (w, s) => w.Write(s.RulingIndex), (r, s) => s.RulingIndex = r.ReadInt32()),
                new(64, "ruling_active", WriteRulings, ReadRulings),
                new(65, "merger_index", (w, s) => w.Write(s.MergerIndex), (r, s) => s.MergerIndex = r.ReadInt32()),
                new(66, "merger_pending", WriteMergers, ReadMergers),
                new(67, "lobby_index", (w, s) => w.Write(s.LobbyIndex), (r, s) => s.LobbyIndex = r.ReadInt32()),
                new(68, "lobby_campaigns", WriteLobby, ReadLobby),
                new(69, "licenses", WriteLicenses, ReadLicenses),
                new(70, "setaside_trigger_active", (w, s) => w.Write(s.SetasideTriggerActive), (r, s) => s.SetasideTriggerActive = r.ReadBoolean()),
                new(71, "entrants_used", (w, s) => w.Write(s.EntrantsUsed), (r, s) => s.EntrantsUsed = r.ReadInt32()),
                new(72, "wage_index", (w, s) => WFx(w, s.WageIndex), (r, s) => s.WageIndex = RFx(r)),
                new(73, "compliance_flag_until", (w, s) => WTick(w, s.ComplianceFlagUntil), (r, s) => s.ComplianceFlagUntil = RTick(r)),
                new(74, "blackout_set", (w, s) => WBools(w, s.BlackoutSet), (r, s) => RBools(r, s.BlackoutSet)),
                new(75, "active_lots", (w, s) => WriteLots(w, s.ActiveLots), (r, s) => ReadLots(r, s.ActiveLots)),
                new(76, "bid_bond_locked", (w, s) => WMoneys(w, s.BidBondLocked), (r, s) => RMoneys(r, s.BidBondLocked)),
                new(77, "bids", (w, s) => WMoneys(w, s.Bids), (r, s) => RMoneys(r, s.Bids)),
                new(78, "bid_cap", (w, s) => WMoneys(w, s.BidCap), (r, s) => RMoneys(r, s.BidCap)),
                new(79, "delegation_on", (w, s) => WBools(w, s.DelegationOn), (r, s) => RBools(r, s.DelegationOn)),
                new(80, "delegation_param", (w, s) => WFxs(w, s.DelegationParam), (r, s) => RFxs(r, s.DelegationParam)),
                new(81, "lesson_read", (w, s) => WBools(w, s.LessonRead), (r, s) => RBools(r, s.LessonRead)),
                new(82, "stage", (w, s) => w.Write((int)s.Stage), (r, s) => s.Stage = (Stage)r.ReadInt32()),
                new(83, "achievements", (w, s) => WBools(w, s.Achievements), (r, s) => RBools(r, s.Achievements)),
                new(84, "score_acc", (w, s) => { WTick(w, s.ScoreAcc.AchievedTick); w.Write(s.ScoreAcc.SanctionGe2Count);
                        w.Write(s.ScoreAcc.LicenseRevokedCount); w.Write(s.ScoreAcc.LobbyExposedCount); WFx(w, s.ScoreAcc.RoicMa40); },
                    (r, s) => { s.ScoreAcc = new ScoreAcc { AchievedTick = RTick(r), SanctionGe2Count = r.ReadInt32(),
                        LicenseRevokedCount = r.ReadInt32(), LobbyExposedCount = r.ReadInt32(), RoicMa40 = RFx(r) }; }),
                new(85, "hist", (w, s) => WLongs(w, s.Hist), (r, s) => RLongs(r, s.Hist)),
                new(86, "hist_head", (w, s) => w.Write(s.HistHead), (r, s) => s.HistHead = r.ReadInt32()),
                new(87, "minor_event_log", (w, s) => WriteEvents(w, s.MinorEventLog), (r, s) => ReadEvents(r, s.MinorEventLog)),
                new(88, "capex_orders", WriteCapex, ReadCapex),
                // #89 は永久欠番（SER-5）。[Field(89)] は存在しない。
                new(90, "ever_positive_ocf", (w, s) => WBools(w, s.EverPositiveOcf), (r, s) => RBools(r, s.EverPositiveOcf)),
                new(91, "delegation_log", WriteDelegLog, ReadDelegLog),
                new(92, "cum_ocf", (w, s) => WMoneys(w, s.CumOcf), (r, s) => RMoneys(r, s.CumOcf)),
                new(93, "ever_positive_ebit", (w, s) => WBools(w, s.EverPositiveEbit), (r, s) => RBools(r, s.EverPositiveEbit)),
                new(94, "cum_ebit", (w, s) => WMoneys(w, s.CumEbit), (r, s) => RMoneys(r, s.CumEbit)),
                new(95, "carried_lots", (w, s) => WriteLots(w, s.CarriedLots), (r, s) => ReadLots(r, s.CarriedLots)),
                new(96, "uso_breach_since", (w, s) => WTicks(w, s.UsoBreachSince), (r, s) => RTicks(r, s.UsoBreachSince)),
                new(97, "access_active", (w, s) => WBools(w, s.AccessActive), (r, s) => RBools(r, s.AccessActive)),
                new(98, "neg_streak", (w, s) => WInts(w, s.NegStreak), (r, s) => RInts(r, s.NegStreak)),
                new(99, "deferred_events", (w, s) => WriteEvents(w, s.DeferredEvents), (r, s) => ReadEvents(r, s.DeferredEvents)),
                new(100, "extraordinary_pending", (w, s) => WBools(w, s.ExtraordinaryPending), (r, s) => RBools(r, s.ExtraordinaryPending)),
                new(101, "companies", WriteCompanies, ReadCompanies),
                new(102, "gdpi", (w, s) => w.Write(s.GdpiPpm), (r, s) => s.GdpiPpm = r.ReadInt64()),
                // #103 pool_hist: Pool^K_t（32 §11.3）の入力リング。**head は tick mod 4 の導出**であり
                //      直列化しない（#86 hist_head と同じ規律。二重管理を作らない）。
                new(103, "pool_hist", (w, s) => WMoneys(w, s.PoolHist), (r, s) => RMoneys(r, s.PoolHist)),
                // #104 ipo_apply_tick / #105 ipo_shares: IPO の 3 ティック進行（32 §11.4）。
                new(104, "ipo_apply_tick", (w, s) => WTickN(w, s.IpoApplyTick), (r, s) => s.IpoApplyTick = RTickN(r)),
                new(105, "ipo_shares", (w, s) => w.Write(s.IpoShares), (r, s) => s.IpoShares = r.ReadInt64()),
                new(106, "adstock", (w, s) => WFxs(w, s.AdStock), (r, s) => RFxs(r, s.AdStock)),
                new(107, "industry_capex_hist",
                    (w, s) => WMoneys(w, s.IndustryCapexHist), (r, s) => RMoneys(r, s.IndustryCapexHist)),
                // #108 target_gen_mix（C-07 SwitchGeneration が書く目標 genmix・bp。Phase C①・判定記録 92）
                new(108, "target_gen_mix",
                    (w, s) => WLongs(w, s.TargetGenMix), (r, s) => RLongs(r, s.TargetGenMix)),
                // #109 credit_streak（A-07 用の連続維持ティック数。Phase C⑦・判定記録 101）
                new(109, "credit_streak", (w, s) => w.Write(s.CreditStreak), (r, s) => s.CreditStreak = r.ReadInt32()),
                // #110 auction_loss_recovery（A-20 用の複合スナップショット。#84 score_acc と同型。判定記録 101）
                new(110, "auction_loss_recovery",
                    (w, s) => { WTickN(w, s.AuctionLossRecovery.LossTick); WFx(w, s.AuctionLossRecovery.QualityAtLoss); },
                    (r, s) => { s.AuctionLossRecovery = new AuctionLossRecovery
                        { LossTick = RTickN(r), QualityAtLoss = RFx(r) }; }),
                new(111, "national_share_streak",
                    (w, s) => w.Write(s.NationalShareStreak), (r, s) => s.NationalShareStreak = r.ReadInt32()),
                new(112, "roic_post_achieve_bps",
                    (w, s) => WLongs(w, s.RoicPostAchieveBps), (r, s) => RLongs(r, s.RoicPostAchieveBps)),
                new(113, "genmix_window_achieved",
                    (w, s) => WBools(w, s.GenMixWindowAchieved), (r, s) => RBools(r, s.GenMixWindowAchieved)),
                new(114, "regime_experienced",
                    (w, s) => WBools(w, s.RegimeExperienced), (r, s) => RBools(r, s.RegimeExperienced)),
                new(115, "strike_pending",
                    (w, s) => w.Write(s.StrikePending), (r, s) => s.StrikePending = r.ReadBoolean()),
                new(116, "family_presented_recent",
                    (w, s) => WBools(w, s.FamilyPresentedRecent), (r, s) => RBools(r, s.FamilyPresentedRecent)),
                new(117, "payout_ratio_hist",
                    (w, s) => WFxs(w, s.PayoutRatioHist), (r, s) => RFxs(r, s.PayoutRatioHist)),
                new(118, "interest_ma4",
                    (w, s) => WMoneys(w, s.InterestMa4), (r, s) => RMoneys(r, s.InterestMa4)),
                new(119, "initial_credit_remaining",
                    (w, s) => WMoneys(w, s.InitialCreditRemaining), (r, s) => RMoneys(r, s.InitialCreditRemaining)),
                new(120, "applicant_flow_hist",
                    (w, s) => WMoneys(w, s.ApplicantFlowHist), (r, s) => RMoneys(r, s.ApplicantFlowHist)),
                new(121, "event_log",
                    (w, s) => WriteLogRing(w, s.EventLog, s.EventLogSeq),
                    (r, s) => ReadLogRing(r, s.EventLog, out s.EventLogSeq)),
                // #122 command_log（コマンドリング。#121 と同じ許容型 codec）。
                new(122, "command_log",
                    (w, s) => WriteLogRing(w, s.CommandLog, s.CommandLogSeq),
                    (r, s) => ReadLogRing(r, s.CommandLog, out s.CommandLogSeq)),
                // #123 assist_flags（開始時オプションのビットマスク。E-4/E-6 第1段。版15）。
                new(123, "assist_flags", (w, s) => w.Write(s.AssistFlags), (r, s) => s.AssistFlags = r.ReadInt32()),
                // #124 equity_issue_count（Challenge C-3 用の永続カウンタ。版16。バッチ batch-c3c4-unblock）。
                new(124, "equity_issue_count",
                    (w, s) => w.Write(s.EquityIssueCount), (r, s) => s.EquityIssueCount = r.ReadInt32()),
                new(125, "ending_samples",
                    (w, s) => WriteAnnualSamples(w, s.EndingSamples, Dim.EndingSeriesCount, s.EndingSamplesFirstTick, s.EndingSamplesCount),
                    (r, s) => ReadAnnualSamples(r, s.EndingSamples, Dim.EndingSeriesCount, out s.EndingSamplesCount, out s.EndingSamplesFirstTick)),
                new(126, "governance_mode", (w, s) => w.Write((int)s.GovernanceMode), (r, s) => s.GovernanceMode = (GovernanceMode)r.ReadInt32()),
                new(127, "governance", WriteGovernance, ReadGovernance),
                new(128, "fiscal_plan", WriteFiscalPlan, ReadFiscalPlan),
                new(129, "ocf_ma4", (w, s) => WMoneys(w, s.OcfMa4), (r, s) => RMoneys(r, s.OcfMa4)),
                new(130, "icf_ma4", (w, s) => WMoneys(w, s.IcfMa4), (r, s) => RMoneys(r, s.IcfMa4)),
                new(131, "subs_hist9", (w, s) => WLongs(w, s.SubsHist9), (r, s) => RLongs(r, s.SubsHist9)),
                new(132, "dep_sched", (w, s) => WMoneys(w, s.DepSched), (r, s) => RMoneys(r, s.DepSched)),
                new(133, "stations", (w, s) => WMoneys(w, s.Stations), (r, s) => RMoneys(r, s.Stations)),
                new(134, "lease_rent", (w, s) => WMoneys(w, s.LeaseRent), (r, s) => RMoneys(r, s.LeaseRent)),
                new(135, "demand_scale_pct", (w, s) => w.Write(s.DemandScalePct), (r, s) => s.DemandScalePct = r.ReadInt32()),
                new(ShowcaseTermField, "showcase_term",
                    (w, s) =>
                    {
                        WriteMidtermPillars(w, s.ShowcaseTerm!.MidtermPillars);
                        WriteMidtermPillars(w, s.ShowcaseTerm.LastMidtermPillars);
                    },
                    (r, s) => s.ShowcaseTerm = new ShowcaseTermState
                    {
                        MidtermPillars = ReadMidtermPillars(r),
                        LastMidtermPillars = ReadMidtermPillars(r),
                    }),
                // 版 37: 系列の起案の鍵（却下の抑止・20261114-e6c35f3a k1）。governance（#127）の後に読むので s.Governance は読み込み済み
                new(SeriesKeysField, "series_keys",
                    (w, s) => { GovernanceState g = s.Governance.Clone(); g.Normalize(); WGList(w, g.SeriesKeys, WSK); },
                    (r, s) => { s.Governance.SeriesKeys = RGList(r, RSK); s.Governance.ValidateFormat(); }),
                new(AwardField, "award", WriteAward, ReadAward),
                new(MisconductField, "misconduct", WriteMisconduct, ReadMisconduct),
                new(145, "tax_ytd", (w, s) => WMoneys(w, s.TaxYtd), (r, s) => RMoneys(r, s.TaxYtd)),
                new(146, "tax_loss_carry", (w, s) => WMoneys(w, s.TaxLossCarry), (r, s) => RMoneys(r, s.TaxLossCarry)),
                new(StaffingField, "staffing",
                    (w, s) => { GovernanceState g = s.Governance.Clone(); g.Normalize(); WGList(w, g.Staffing, WSF); },
                    (r, s) => { s.Governance.Staffing = RGList(r, RSF); s.Governance.ValidateFormat(); }),
                new(VoiceRepliesField, "voice_replies",
                    (w, s) => { GovernanceState g = s.Governance.Clone(); g.Normalize(); WGList(w, g.VoiceReplies, WVR); },
                    (r, s) => { s.Governance.VoiceReplies = RGList(r, RVR); s.Governance.ValidateFormat(); }),
                new(HireCandidatesField, "hire_candidates",
                    (w, s) => { GovernanceState g = s.Governance.Clone(); g.Normalize(); WGList(w, g.HireCandidates, WXC); },
                    (r, s) => { s.Governance.HireCandidates = RGList(r, RXC); s.Governance.ValidateFormat(); }),
                new(OfficerPeopleField, "officer_people",
                    (w, s) => { GovernanceState g = s.Governance.Clone(); g.Normalize(); WGList(w, g.OfficerPeople, WOQ); },
                    (r, s) => { s.Governance.OfficerPeople = RGList(r, ROQ); s.Governance.ValidateFormat(); }),
                new(MisconductHandsField, "misconduct_hands",
                    (w, s) =>
                    {
                        var m = s.Misconduct!;
                        WGList(w, m.Schemes, (bw, x) => { bw.Write(x.Variant); bw.Write(x.Incident); });
                        WGList(w, m.IncidentSeen, (bw, i) => bw.Write(i));
                    },
                    (r, s) =>
                    {
                        var m = s.Misconduct ?? throw new InvalidDataException("misconduct_hands が misconduct より前か misconduct なしで現れた");
                        var hands = RGList(r, br => (Variant: br.ReadInt32(), Incident: br.ReadBoolean()));
                        if (hands.Count != m.Schemes.Count) throw new InvalidDataException("misconduct_hands の手の数が misconduct と合わない");
                        for (int i = 0; i < hands.Count; i++) { m.Schemes[i].Variant = hands[i].Variant; m.Schemes[i].Incident = hands[i].Incident; }
                        m.IncidentSeen = RGList(r, br => br.ReadInt32());
                    }),
                new(RegimeWaitsField, "regime_waits",
                    (w, s) => { GovernanceState g = s.Governance.Clone(); g.Normalize(); WGList(w, g.RegimeWaits, WRW); },
                    (r, s) => { s.Governance.RegimeWaits = RGList(r, RRW); s.Governance.ValidateFormat(); }),
                new(FoundedTickField, "founded_tick", (w, s) => w.Write(s.FoundedTick), (r, s) => s.FoundedTick = r.ReadInt32()),
                new(ShareLeadStreakField, "share_lead_streak", (w, s) => w.Write(s.ShareLeadStreak), (r, s) => s.ShareLeadStreak = r.ReadInt32()),
                new(SecondChanceField, "second_chance",
                    (w, s) => { w.Write(s.SecondChance.SeenGenMask); w.Write(s.SecondChance.Band); w.Write(s.SecondChance.Gen); w.Write(s.SecondChance.SettleTick); WMoney(w, s.SecondChance.MinPrice); },
                    (r, s) => { s.SecondChance = new SecondChanceState { SeenGenMask = r.ReadInt32(), Band = r.ReadInt32(), Gen = r.ReadInt32(), SettleTick = r.ReadInt32(), MinPrice = RMoney(r) }; }),
                new(BidderSuspendedField, "bidder_suspended_until", (w, s) => WInts(w, s.BidderSuspendedUntil), (r, s) => RInts(r, s.BidderSuspendedUntil)),
                new(LateEntrantGenField, "late_entrant_gen", (w, s) => w.Write(s.LateEntrantGen), (r, s) => s.LateEntrantGen = r.ReadInt32()),
                new(AwardRevenueField, "award_revenue",
                    (w, s) => { var a = s.Award!; WLongs(w, a.RevenueSumRaw); WInts(w, a.RevenueQuarters); WLongs(w, a.RevenueYearsRaw); w.Write(a.RevenueYearCount); },
                    (r, s) =>
                    {
                        var a = s.Award ?? throw new InvalidDataException("award_revenue が award より前か award なしで現れた");
                        RLongs(r, a.RevenueSumRaw); RInts(r, a.RevenueQuarters); RLongs(r, a.RevenueYearsRaw); a.RevenueYearCount = r.ReadInt32();
                    }),
            };
            list.Sort((a, b) => a.Id.CompareTo(b.Id));   // SER-2: ID 昇順
            return list.ToArray();
        }

        private static void WriteGovernance(BinaryWriter w, WorldState s)
        {
            GovernanceState g = s.Governance.Clone();
            g.ValidateFormat();
            if (s.GovernanceMode == GovernanceMode.Ringi) g.ValidateRingiConfiguration();
            g.Normalize();
            WGList(w, g.Departments, WD); WGList(w, g.Officers, WO); WGList(w, g.Voices, WV); WGList(w, g.CustomerSignals, WS); WGList(w, g.Proposals, WP); WGList(w, g.AuthorityRules, WR); WGList(w, g.Policies, WY); WGList(w, g.Decisions, WH); WGList(w, g.DecisionStates, WDS); WGList(w, g.ReviewCapacities, WRC); WGList(w, g.ReviewReceipts, WRR); WGList(w, g.Revisions, WRV); WGList(w, g.BoardApprovals, WBA); WGList(w, g.Circulations, WCI); WGList(w, g.Opinions, WOP); WGList(w, g.CirculationIdles, WID); WGList(w, g.RejectionSuppressions, WRJ); WGList(w, g.Reservations, WB); WGList(w, g.ControlRatings, WCR); WGList(w, g.RatingApplications, WRA); WGList(w, g.HiddenChecks, WHC); WGList(w, g.EmergencyRules, WER); WGList(w, g.PendingRequests, WPQ);
            WTick(w, g.GeneratedThroughTick); WM(w, g.Meeting); w.Write(g.NextDepartmentId); w.Write(g.NextOfficerId); w.Write(g.NextVoiceId); w.Write(g.NextProposalId); w.Write(g.NextProposalSeriesId); w.Write(g.RuleVersion); w.Write(g.DelegationChiefPct); w.Write(g.DelegationDirectorPct); w.Write(g.DelegationExecutivePct); w.Write(g.PendingChiefPct); w.Write(g.PendingDirectorPct); w.Write(g.PendingExecutivePct);
        }

        private static void ReadGovernance(BinaryReader r, WorldState s)
        {
            var g = new GovernanceState();
            g.Departments = RGList(r, RD); g.Officers = RGList(r, RO); g.Voices = RGList(r, RV); g.CustomerSignals = RGList(r, RS); g.Proposals = RGList(r, RP); g.AuthorityRules = RGList(r, RR); g.Policies = RGList(r, RY); g.Decisions = RGList(r, RH); g.DecisionStates = RGList(r, RDS); g.ReviewCapacities = RGList(r, RRC); g.ReviewReceipts = RGList(r, RRR); g.Revisions = RGList(r, RRV); g.BoardApprovals = RGList(r, RBA); g.Circulations = RGList(r, RCI); g.Opinions = RGList(r, ROP); g.CirculationIdles = RGList(r, RID); g.RejectionSuppressions = RGList(r, RRJ); g.Reservations = RGList(r, RB); g.ControlRatings = RGList(r, RCR); g.RatingApplications = RGList(r, RRA); g.HiddenChecks = RGList(r, RHC); g.EmergencyRules = RGList(r, RER); g.PendingRequests = RGList(r, RPQ);
            g.GeneratedThroughTick = RTick(r); g.Meeting = RM(r); g.NextDepartmentId = r.ReadInt32(); g.NextOfficerId = r.ReadInt32(); g.NextVoiceId = r.ReadInt32(); g.NextProposalId = r.ReadInt32(); g.NextProposalSeriesId = r.ReadInt32(); g.RuleVersion = r.ReadInt32(); g.DelegationChiefPct = r.ReadInt32(); g.DelegationDirectorPct = r.ReadInt32(); g.DelegationExecutivePct = r.ReadInt32(); g.PendingChiefPct = r.ReadInt32(); g.PendingDirectorPct = r.ReadInt32(); g.PendingExecutivePct = r.ReadInt32();
            g.ValidateFormat();
            if (s.GovernanceMode == GovernanceMode.Ringi) g.ValidateRingiConfiguration();
            g.Normalize();
            s.Governance = g;
        }

        private static void WriteFiscalPlan(BinaryWriter w, WorldState s)
        {
            Carrier.Core.Governance.FiscalPlanState f = s.FiscalPlan;
            w.Write(f.PlanInitialized); w.Write(f.PlanYearIndex); w.Write(f.PlanQuarter); w.Write(f.LastClosedPlanYearIndex); w.Write(f.LastClosedPlanQuarter);
            w.Write(f.PillarCount); WInts(w, f.PlanPillarId); WLongs(w, f.PlanB); WLongs(w, f.PlanT);
            w.Write(f.MissStreak); w.Write(f.DismissalStage); w.Write(f.NoticeLevel); w.Write(f.NoticeYearIndex); w.Write(f.ConcernForecast); w.Write(f.FundWarnActive);
            w.Write(f.CooldownB); w.Write(f.CooldownC); w.Write(f.LastVerdict); WFxs(w, f.DirectorTrust);
            w.Write(f.MotionPending); w.Write(f.MotionReason); w.Write(f.MotionYes); w.Write(f.MotionNo); w.Write(f.MotionIssuedCount); w.Write(f.MotionRejectedCount);
            w.Write(f.LastMotionValid); w.Write(f.LastMotionPassed); w.Write(f.LastMotionYes); w.Write(f.LastMotionNo); w.Write(f.LastMotionReason);
            w.Write(f.Dismissed); w.Write(f.ListedBonusGiven);
            WLongs(w, f.PlanFixedBase); w.Write(f.PlanCycleYear);
            w.Write(f.JudgedYears); w.Write(f.MissedYears); w.Write(f.LossConcern);
            WLongs(w, f.DaQuarter);
        }

        private static void WriteMisconduct(BinaryWriter w, WorldState s)
        {
            Carrier.Core.Governance.MisconductState m = s.Misconduct!;
            w.Write(m.Looseness); WInts(w, m.LastEntryTick); w.Write(m.NextSchemeId);
            WGList(w, m.Schemes, (bw, x) =>
            {
                bw.Write((int)x.Kind); bw.Write(x.Id); bw.Write(x.StartTick); bw.Write(x.StartYear); bw.Write(x.StopTick); bw.Write(x.DetectedTick);
                bw.Write(x.Quarters); bw.Write(x.Gain);
                WGList(bw, x.HiddenLicenses, (b2, id) => b2.Write(id));
                WLongs(bw, x.DeltaRev); WLongs(bw, x.DeltaEbitda);
                bw.Write(x.Counterparty); bw.Write(x.Ring); bw.Write(x.SuspectTick); bw.Write(x.ShieldTick); bw.Write(x.ExtraBp); bw.Write(x.HideSeverity);
                bw.Write(x.WipedRecords); bw.Write(x.SilencedReporter); bw.Write(x.HoleApplied); bw.Write(x.Leaked); bw.Write(x.BankLoan);
            });
            w.Write(m.TrackedYear); WLongs(w, m.ReportedRevenueDelta); WLongs(w, m.ReportedEbitdaDelta); w.Write(m.YearAdded); w.Write(m.CarriedHole);
            WGList(w, m.Years, (bw, y) =>
            {
                bw.Write(y.Year); bw.Write(y.Verdict); bw.Write(y.TrueVerdict); bw.Write(y.StreakBefore); bw.Write(y.Training); bw.Write(y.Counted);
                WGList(bw, y.Schemes, (b2, id) => b2.Write(id));
            });
            w.Write(m.UsedFraud); w.Write(m.AnyDetected);
            w.Write(m.CronyBoard); w.Write(m.CutAudit); w.Write(m.WidePresident); w.Write(m.HotlineCaptured); w.Write(m.ReserveStock);
            w.Write(m.PressureStreak); w.Write(m.OfferDone); w.Write((int)m.OfferKind); w.Write(m.OfferTick);
            w.Write((int)m.VisitKind); w.Write(m.VisitTick); w.Write(m.VisitScheme); w.Write(m.ConsultUsed); w.Write(m.FreeA1);
            w.Write(m.WhistleDelayed); w.Write(m.WhistleBlockedUntil); w.Write(m.ScandalPending);
            w.Write(m.PendingPenalty);
            WGList(w, m.Events, (bw, e) => { bw.Write(e.Tick); bw.Write((int)e.Code); bw.Write(e.Arg); bw.Write(e.Value); });
            WGList(w, m.Marks, (bw, k) => { bw.Write(k.SeriesId); bw.Write((int)k.Entry); bw.Write(k.Tick); });
            w.Write(m.SpecialAlertTick); w.Write(m.DelistRequested);
            w.Write(m.LastRating); w.Write(m.YearRating); w.Write(m.RatingYear); w.Write(m.BankYear); w.Write(m.BankFundingUntil); w.Write(m.BankPending);
            w.Write(m.GreyTouched); w.Write(m.MinorAuditor); w.Write(m.AuditSwitchTick); w.Write(m.EntertainUntil);
            w.Write(m.BankReason); w.Write(m.YearEbitda); w.Write(m.HasYearEbitda); w.Write(m.BankBlockedUntil); w.Write(m.PendingLeak); w.Write(m.ConductDetections);
        }

        private static void ReadMisconduct(BinaryReader r, WorldState s)
        {
            var m = new Carrier.Core.Governance.MisconductState();
            m.Looseness = r.ReadInt32(); RInts(r, m.LastEntryTick); m.NextSchemeId = r.ReadInt32();
            m.Schemes = RGList(r, br =>
            {
                var x = new Carrier.Core.Governance.MisconductScheme
                {
                    Kind = (Carrier.Core.Governance.MisconductKind)br.ReadInt32(), Id = br.ReadInt32(), StartTick = br.ReadInt32(), StartYear = br.ReadInt32(),
                    StopTick = br.ReadInt32(), DetectedTick = br.ReadInt32(), Quarters = br.ReadInt32(), Gain = br.ReadInt64(),
                    HiddenLicenses = RGList(br, b2 => b2.ReadInt32()),
                };
                RLongs(br, x.DeltaRev); RLongs(br, x.DeltaEbitda);
                x.Counterparty = br.ReadInt32(); x.Ring = br.ReadInt32(); x.SuspectTick = br.ReadInt32(); x.ShieldTick = br.ReadInt32();
                x.ExtraBp = br.ReadInt32(); x.HideSeverity = br.ReadInt32();
                x.WipedRecords = br.ReadBoolean(); x.SilencedReporter = br.ReadBoolean(); x.HoleApplied = br.ReadBoolean(); x.Leaked = br.ReadBoolean(); x.BankLoan = br.ReadBoolean();
                return x;
            });
            m.TrackedYear = r.ReadInt32(); RLongs(r, m.ReportedRevenueDelta); RLongs(r, m.ReportedEbitdaDelta); m.YearAdded = r.ReadInt64(); m.CarriedHole = r.ReadInt64();
            m.Years = RGList(r, br => new Carrier.Core.Governance.MisconductYear
            {
                Year = br.ReadInt32(), Verdict = br.ReadInt32(), TrueVerdict = br.ReadInt32(), StreakBefore = br.ReadInt32(),
                Training = br.ReadBoolean(), Counted = br.ReadBoolean(), Schemes = RGList(br, b2 => b2.ReadInt32()),
            });
            m.UsedFraud = r.ReadBoolean(); m.AnyDetected = r.ReadBoolean();
            m.CronyBoard = r.ReadBoolean(); m.CutAudit = r.ReadBoolean(); m.WidePresident = r.ReadBoolean(); m.HotlineCaptured = r.ReadBoolean(); m.ReserveStock = r.ReadInt64();
            m.PressureStreak = r.ReadInt32(); m.OfferDone = r.ReadBoolean(); m.OfferKind = (Carrier.Core.Governance.MisconductKind)r.ReadInt32(); m.OfferTick = r.ReadInt32();
            m.VisitKind = (Carrier.Core.Governance.MisconductVisit)r.ReadInt32(); m.VisitTick = r.ReadInt32(); m.VisitScheme = r.ReadInt32(); m.ConsultUsed = r.ReadBoolean(); m.FreeA1 = r.ReadBoolean();
            m.WhistleDelayed = r.ReadBoolean(); m.WhistleBlockedUntil = r.ReadInt32(); m.ScandalPending = r.ReadBoolean();
            m.PendingPenalty = r.ReadInt64();
            m.Events = RGList(r, br => new Carrier.Core.Governance.MisconductEvent
            {
                Tick = br.ReadInt32(), Code = (Carrier.Core.Governance.MisconductEventCode)br.ReadInt32(), Arg = br.ReadInt32(), Value = br.ReadInt64(),
            });
            m.Marks = RGList(r, br => new Carrier.Core.Governance.MisconductMark
            {
                SeriesId = br.ReadInt32(), Entry = (Carrier.Core.Governance.MisconductEntry)br.ReadInt32(), Tick = br.ReadInt32(),
            });
            m.SpecialAlertTick = r.ReadInt32(); m.DelistRequested = r.ReadBoolean();
            m.LastRating = r.ReadInt32(); m.YearRating = r.ReadInt32(); m.RatingYear = r.ReadInt32(); m.BankYear = r.ReadInt32(); m.BankFundingUntil = r.ReadInt32(); m.BankPending = r.ReadBoolean();
            m.GreyTouched = r.ReadBoolean(); m.MinorAuditor = r.ReadBoolean(); m.AuditSwitchTick = r.ReadInt32(); m.EntertainUntil = r.ReadInt32();
            m.BankReason = r.ReadInt32(); m.YearEbitda = r.ReadInt64(); m.HasYearEbitda = r.ReadBoolean(); m.BankBlockedUntil = r.ReadInt32(); m.PendingLeak = r.ReadInt64(); m.ConductDetections = r.ReadInt32();
            s.Misconduct = m;
        }

        private static void WriteAward(BinaryWriter w, WorldState s)
        {
            Carrier.Core.Governance.AwardState a = s.Award!;
            w.Write(a.YearIndex); w.Write(a.Quarters); w.Write(a.StartReady);
            WLongs(w, a.SubsStart); WMoneys(w, a.IcStart); WLongs(w, a.CovStartRaw); WInts(w, a.ViolationsStart);
            WLongs(w, a.QualitySumRaw); WLongs(w, a.ChurnSumRaw); WLongs(w, a.ArpuSumRaw); WInts(w, a.ActiveQuarters);
            w.Write(a.MoraleSum); w.Write(a.OverworkVoiceSum); w.Write(a.LeaveSum); w.Write(a.HeadcountSum); w.Write(a.ScandalSumRaw);
            w.Write(a.ExpiredCount); w.Write(a.LastExpiredId); w.Write(a.PrevTurnoverBp);
            WGList(w, a.Records, (bw, x) =>
            {
                bw.Write(x.AwardId); bw.Write(x.YearIndex); bw.Write(x.WinnersMask); bw.Write(x.PlayerEligible);
                bw.Write(x.PlayerValue); bw.Write(x.Threshold); bw.Write(x.FailedCondition);
            });
        }

        private static void ReadAward(BinaryReader r, WorldState s)
        {
            var a = new Carrier.Core.Governance.AwardState();
            a.YearIndex = r.ReadInt32(); a.Quarters = r.ReadInt32(); a.StartReady = r.ReadBoolean();
            RLongs(r, a.SubsStart); RMoneys(r, a.IcStart); RLongs(r, a.CovStartRaw); RInts(r, a.ViolationsStart);
            RLongs(r, a.QualitySumRaw); RLongs(r, a.ChurnSumRaw); RLongs(r, a.ArpuSumRaw); RInts(r, a.ActiveQuarters);
            a.MoraleSum = r.ReadInt64(); a.OverworkVoiceSum = r.ReadInt64(); a.LeaveSum = r.ReadInt64(); a.HeadcountSum = r.ReadInt64(); a.ScandalSumRaw = r.ReadInt64();
            a.ExpiredCount = r.ReadInt32(); a.LastExpiredId = r.ReadInt32(); a.PrevTurnoverBp = r.ReadInt64();
            a.Records = RGList(r, br => new Carrier.Core.Governance.AwardRecord
            {
                AwardId = br.ReadInt32(), YearIndex = br.ReadInt32(), WinnersMask = br.ReadInt32(), PlayerEligible = br.ReadBoolean(),
                PlayerValue = br.ReadInt64(), Threshold = br.ReadInt64(), FailedCondition = br.ReadInt32(),
            });
            s.Award = a;
        }

        private static void WriteMidtermPillars(BinaryWriter w, FiscalPillarView[]? pillars)
        {
            w.Write(pillars != null);
            if (pillars == null) return;
            Expect(pillars.Length, 2);   // 読込と同じ規則。書けて読めないセーブを作らない
            w.Write(pillars.Length);
            foreach (FiscalPillarView p in pillars)
            {
                w.Write(p.Id); w.Write(p.B); w.Write(p.T); w.Write(p.X);
                WFx(w, p.Achievement); w.Write(p.ForecastValid);
            }
        }

        private static FiscalPillarView[]? ReadMidtermPillars(BinaryReader r)
        {
            if (!r.ReadBoolean()) return null;
            int count = r.ReadInt32();
            Expect(count, 2);
            var pillars = new FiscalPillarView[count];
            for (int i = 0; i < count; i++)
                pillars[i] = new FiscalPillarView
                {
                    Id = r.ReadInt32(), B = r.ReadInt64(), T = r.ReadInt64(), X = r.ReadInt64(),
                    Achievement = RFx(r), ForecastValid = r.ReadBoolean(),
                };
            return pillars;
        }

        private static void ReadFiscalPlan(BinaryReader r, WorldState s)
        {
            var f = new Carrier.Core.Governance.FiscalPlanState();
            f.PlanInitialized = r.ReadBoolean(); f.PlanYearIndex = r.ReadInt32(); f.PlanQuarter = r.ReadInt32(); f.LastClosedPlanYearIndex = r.ReadInt32(); f.LastClosedPlanQuarter = r.ReadInt32();
            f.PillarCount = r.ReadInt32(); RInts(r, f.PlanPillarId); RLongs(r, f.PlanB); RLongs(r, f.PlanT);
            f.MissStreak = r.ReadInt32(); f.DismissalStage = r.ReadInt32(); f.NoticeLevel = r.ReadInt32(); f.NoticeYearIndex = r.ReadInt32(); f.ConcernForecast = r.ReadBoolean(); f.FundWarnActive = r.ReadBoolean();
            f.CooldownB = r.ReadInt32(); f.CooldownC = r.ReadInt32(); f.LastVerdict = r.ReadInt32(); RFxs(r, f.DirectorTrust);
            f.MotionPending = r.ReadBoolean(); f.MotionReason = r.ReadInt32(); f.MotionYes = r.ReadInt32(); f.MotionNo = r.ReadInt32(); f.MotionIssuedCount = r.ReadInt32(); f.MotionRejectedCount = r.ReadInt32();
            f.LastMotionValid = r.ReadBoolean(); f.LastMotionPassed = r.ReadBoolean(); f.LastMotionYes = r.ReadInt32(); f.LastMotionNo = r.ReadInt32(); f.LastMotionReason = r.ReadInt32();
            f.Dismissed = r.ReadBoolean(); f.ListedBonusGiven = r.ReadBoolean();
            RLongs(r, f.PlanFixedBase); f.PlanCycleYear = r.ReadInt32();
            f.JudgedYears = r.ReadInt32(); f.MissedYears = r.ReadInt32(); f.LossConcern = r.ReadBoolean();
            RLongs(r, f.DaQuarter);
            s.FiscalPlan = f;
        }

        private static void WGList<T>(BinaryWriter w, List<T> xs, Action<BinaryWriter, T> write) { w.Write(xs.Count); for (int i = 0; i < xs.Count; i++) write(w, xs[i]); }
        private static List<T> RGList<T>(BinaryReader r, Func<BinaryReader, T> read) { int n = r.ReadInt32(); if (n < 0 || n > 100000) throw new InvalidDataException("governance list length"); var xs = new List<T>(n); for (int i = 0; i < n; i++) xs.Add(read(r)); return xs; }
        private static void WI(BinaryWriter w, List<int> xs) { w.Write(xs.Count); for (int i = 0; i < xs.Count; i++) w.Write(xs[i]); }
        private static List<int> RI(BinaryReader r) { int n = r.ReadInt32(); if (n < 0 || n > 100000) throw new InvalidDataException("governance int list length"); var xs = new List<int>(n); for (int i = 0; i < n; i++) xs.Add(r.ReadInt32()); return xs; }
        private static void WD(BinaryWriter w, DepartmentState x) { w.Write(x.Id); w.Write((int)x.Kind); w.Write(x.RegionId); w.Write(x.ParentDepartmentId); w.Write(x.LeaderOfficerId); w.Write(x.EmployeeCount); w.Write(x.Morale); w.Write(x.RequiredWork); w.Write(x.TrainingCoverage); w.Write(x.WorkplaceAging); w.Write(x.ProposalWorkPoints); WMoney(w, x.BudgetGuide); w.Write(x.ProposalWorkAvailable); w.Write(x.ProposalWorkConsumed); w.Write(x.ProposalWorkOverdraft); w.Write(x.LastCauseAverage); }
        private static DepartmentState RD(BinaryReader r) { return new DepartmentState { Id = r.ReadInt32(), Kind = (DepartmentKind)r.ReadInt32(), RegionId = r.ReadInt32(), ParentDepartmentId = r.ReadInt32(), LeaderOfficerId = r.ReadInt32(), EmployeeCount = r.ReadInt32(), Morale = r.ReadInt32(), RequiredWork = r.ReadInt32(), TrainingCoverage = r.ReadInt32(), WorkplaceAging = r.ReadInt32(), ProposalWorkPoints = r.ReadInt32(), BudgetGuide = RMoney(r), ProposalWorkAvailable = r.ReadInt32(), ProposalWorkConsumed = r.ReadInt32(), ProposalWorkOverdraft = r.ReadInt32(), LastCauseAverage = r.ReadInt32() }; }
        private static void WO(BinaryWriter w, OfficerState x) { w.Write(x.Id); w.Write(x.DepartmentId); w.Write((int)x.Rank); w.Write(x.Analysis); w.Write(x.Execution); w.Write(x.Coordination); w.Write(x.Management); w.Write(x.Listening); w.Write(x.SalesExpertise); w.Write(x.NetworkExpertise); w.Write(x.CustomerCareExpertise); w.Write(x.HumanResourcesExpertise); w.Write(x.FinanceExpertise); w.Write(x.StrategyLegalExpertise); w.Write(x.Boldness); w.Write(x.Optimism); w.Write(x.Empathy); w.Write(x.Caution); w.Write(x.Loyalty); w.Write(x.Ambition); w.Write(x.TenureQuarters); w.Write(x.Specialist); w.Write(x.Honesty); w.Write(x.Diligence); }
        private static OfficerState RO(BinaryReader r) { return new OfficerState { Id = r.ReadInt32(), DepartmentId = r.ReadInt32(), Rank = (OfficerRank)r.ReadInt32(), Analysis = r.ReadInt32(), Execution = r.ReadInt32(), Coordination = r.ReadInt32(), Management = r.ReadInt32(), Listening = r.ReadInt32(), SalesExpertise = r.ReadInt32(), NetworkExpertise = r.ReadInt32(), CustomerCareExpertise = r.ReadInt32(), HumanResourcesExpertise = r.ReadInt32(), FinanceExpertise = r.ReadInt32(), StrategyLegalExpertise = r.ReadInt32(), Boldness = r.ReadInt32(), Optimism = r.ReadInt32(), Empathy = r.ReadInt32(), Caution = r.ReadInt32(), Loyalty = r.ReadInt32(), Ambition = r.ReadInt32(), TenureQuarters = r.ReadInt32(), Specialist = r.ReadBoolean(), Honesty = r.ReadInt32(), Diligence = r.ReadInt32() }; }
        private static void WV(BinaryWriter w, EmployeeVoice x) { w.Write(x.Id); w.Write(x.DepartmentId); w.Write(x.RegionId); w.Write((int)x.Kind); WTick(w, x.RaisedTick); w.Write(x.Strength); w.Write(x.DurationQuarters); w.Write(x.UnaddressedQuarters); WTick(w, x.AgendaUntilTick); w.Write(x.RelatedProposalId); w.Write(x.TextTemplateId); }
        private static EmployeeVoice RV(BinaryReader r) { return new EmployeeVoice { Id = r.ReadInt32(), DepartmentId = r.ReadInt32(), RegionId = r.ReadInt32(), Kind = (VoiceKind)r.ReadInt32(), RaisedTick = RTick(r), Strength = r.ReadInt32(), DurationQuarters = r.ReadInt32(), UnaddressedQuarters = r.ReadInt32(), AgendaUntilTick = RTick(r), RelatedProposalId = r.ReadInt32(), TextTemplateId = r.ReadInt32() }; }
        private static void WS(BinaryWriter w, CustomerSignal x) { w.Write(x.RegionId); w.Write((int)x.Kind); w.Write(x.Weakness); w.Write(x.PreviousDelta); w.Write(x.EvidenceKind); w.Write(x.IsEstimated); w.Write(x.IsKnown); }
        private static CustomerSignal RS(BinaryReader r) { return new CustomerSignal { RegionId = r.ReadInt32(), Kind = (SignalKind)r.ReadInt32(), Weakness = r.ReadInt32(), PreviousDelta = r.ReadInt32(), EvidenceKind = r.ReadInt32(), IsEstimated = r.ReadBoolean(), IsKnown = r.ReadBoolean() }; }
        private static void WA(BinaryWriter w, ProposalAction x) { w.Write(x.Sequence); w.Write(x.CommandId); w.Write(x.Target0); w.Write(x.Target1); w.Write(x.Quantity); WMoney(w, x.Amount); w.Write(x.RateBp); w.Write((int)x.OrganizationEffect); w.Write(x.OrganizationTargetId); }
        private static ProposalAction RA(BinaryReader r) { return new ProposalAction { Sequence = r.ReadInt32(), CommandId = r.ReadInt32(), Target0 = r.ReadInt32(), Target1 = r.ReadInt32(), Quantity = r.ReadInt64(), Amount = RMoney(r), RateBp = r.ReadInt32(), OrganizationEffect = (OrganizationEffectKind)r.ReadInt32(), OrganizationTargetId = r.ReadInt32() }; }
        private static void WF(BinaryWriter w, ProposalForecast x) { WMoney(w, x.CurrentQuarterSpend); WMoney(w, x.FourQuarterSpend); WMoney(w, x.FixedCostDelta); WMoney(w, x.RevenueLoss); WMoney(w, x.CapitalLocked); WMoney(w, x.AuthorityAmount); w.Write(x.ProfitMarginDeltaBp); w.Write(x.ShareDeltaBp); w.Write(x.QualityDelta); WMoney(w, x.CostDelta); WMoney(w, x.CashFlowDelta); w.Write(x.MoraleDelta); w.Write(x.Width); w.Write(x.AssumptionTemplateId); }
        private static ProposalForecast RF(BinaryReader r) { return new ProposalForecast { CurrentQuarterSpend = RMoney(r), FourQuarterSpend = RMoney(r), FixedCostDelta = RMoney(r), RevenueLoss = RMoney(r), CapitalLocked = RMoney(r), AuthorityAmount = RMoney(r), ProfitMarginDeltaBp = r.ReadInt32(), ShareDeltaBp = r.ReadInt32(), QualityDelta = r.ReadInt32(), CostDelta = RMoney(r), CashFlowDelta = RMoney(r), MoraleDelta = r.ReadInt32(), Width = r.ReadInt32(), AssumptionTemplateId = r.ReadInt32() }; }
        private static void WC(BinaryWriter w, ConsultationState x) { w.Write(x.DepartmentId); w.Write(x.OfficerId); w.Write(x.Score); w.Write(x.Verdict); w.Write(x.ConcernTemplateId); w.Write(x.EvidenceKey); }
        private static ConsultationState RC(BinaryReader r) { return new ConsultationState { DepartmentId = r.ReadInt32(), OfficerId = r.ReadInt32(), Score = r.ReadInt32(), Verdict = r.ReadInt32(), ConcernTemplateId = r.ReadInt32(), EvidenceKey = r.ReadInt32() }; }
        private static void WP(BinaryWriter w, ProposalState x) { w.Write(x.Id); w.Write(x.SeriesId); w.Write(x.Version); WTick(w, x.DraftedTick); w.Write(x.DrafterOfficerId); w.Write(x.LeadDepartmentId); WI(w, x.RelatedDepartmentIds); w.Write((int)x.Kind); w.Write(x.TitleTemplateId); w.Write(x.ReasonTemplateId); WI(w, x.VoiceIds); WI(w, x.ReputationIds); w.Write(x.RegionId); w.Write(x.SegmentId); WTick(w, x.DueTick); WGList(w, x.Actions, WA); WF(w, x.Forecast); WGList(w, x.Consultations, WC); WI(w, x.ApprovalRouteOfficerIds); w.Write((int)x.Status); w.Write(x.ConditionCardId); w.Write(x.ReturnReasonCardId); w.Write(x.DeciderOfficerId); w.Write(x.DecisionReasonTemplateId); WTick(w, x.DecidedTick); WGList(w, x.ConsultationSnapshots, WCS); WI(w, x.ActionKinds); w.Write(x.BaselineVersion); w.Write(x.SubjectiveCompanyScore); w.Write(x.OriginalProposalId); w.Write(x.RevisionStateId); WGList(w, x.ConditionSelections, WCN); w.Write((int)x.Purpose); w.Write(x.ParentProposalId); w.Write(x.ParentVersion); w.Write(x.HasHiddenError); w.Write(x.HiddenErrorKinds); w.Write((int)x.HiddenRevealKind); w.Write(x.HiddenRevealDelay); w.Write(x.HiddenPhase); WTick(w, x.HiddenRevealQuarter); w.Write(x.HiddenDiscovererId); WTick(w, x.HiddenDiscoveredQuarter); w.Write(x.HiddenLossKnown); WMoney(w, x.HiddenLoss); WTick(w, x.CorrectionDueQuarter); w.Write(x.CorrectionDone); w.Write((int)x.ExPostCause); w.Write(x.ExPostAvoidable); w.Write(x.ReturnCardId); w.Write(x.PresidentRequested); }
        private static ProposalState RP(BinaryReader r) { return new ProposalState { Id = r.ReadInt32(), SeriesId = r.ReadInt32(), Version = r.ReadInt32(), DraftedTick = RTick(r), DrafterOfficerId = r.ReadInt32(), LeadDepartmentId = r.ReadInt32(), RelatedDepartmentIds = RI(r), Kind = (ProposalKind)r.ReadInt32(), TitleTemplateId = r.ReadInt32(), ReasonTemplateId = r.ReadInt32(), VoiceIds = RI(r), ReputationIds = RI(r), RegionId = r.ReadInt32(), SegmentId = r.ReadInt32(), DueTick = RTick(r), Actions = RGList(r, RA), Forecast = RF(r), Consultations = RGList(r, RC), ApprovalRouteOfficerIds = RI(r), Status = (ProposalStatus)r.ReadInt32(), ConditionCardId = r.ReadInt32(), ReturnReasonCardId = r.ReadInt32(), DeciderOfficerId = r.ReadInt32(), DecisionReasonTemplateId = r.ReadInt32(), DecidedTick = RTick(r), ConsultationSnapshots = RGList(r, RCS), ActionKinds = RI(r), BaselineVersion = r.ReadInt32(), SubjectiveCompanyScore = r.ReadInt32(), OriginalProposalId = r.ReadInt32(), RevisionStateId = r.ReadInt32(), ConditionSelections = RGList(r, RCN), Purpose = (ProposalPurpose)r.ReadInt32(), ParentProposalId = r.ReadInt32(), ParentVersion = r.ReadInt32(), HasHiddenError = r.ReadBoolean(), HiddenErrorKinds = r.ReadInt32(), HiddenRevealKind = (HiddenRevealKind)r.ReadInt32(), HiddenRevealDelay = r.ReadInt32(), HiddenPhase = r.ReadInt32(), HiddenRevealQuarter = RTick(r), HiddenDiscovererId = r.ReadInt32(), HiddenDiscoveredQuarter = RTick(r), HiddenLossKnown = r.ReadBoolean(), HiddenLoss = RMoney(r), CorrectionDueQuarter = RTick(r), CorrectionDone = r.ReadBoolean(), ExPostCause = (ExPostCause)r.ReadInt32(), ExPostAvoidable = r.ReadBoolean(), ReturnCardId = r.ReadInt32(), PresidentRequested = r.ReadBoolean() }; }
        private static void WR(BinaryWriter w, AuthorityRule x) { w.Write(x.Id); w.Write((int)x.Kind); w.Write((int)x.Rank); WMoney(w, x.Limit); w.Write((int)x.Jurisdiction); w.Write(x.RequiredConsultationMask); w.Write(x.PresidentReserved); WTick(w, x.EffectiveFrom); WTick(w, x.EffectiveUntil); }
        private static AuthorityRule RR(BinaryReader r) { return new AuthorityRule { Id = r.ReadInt32(), Kind = (ProposalKind)r.ReadInt32(), Rank = (OfficerRank)r.ReadInt32(), Limit = RMoney(r), Jurisdiction = (DepartmentKind)r.ReadInt32(), RequiredConsultationMask = r.ReadInt32(), PresidentReserved = r.ReadBoolean(), EffectiveFrom = RTick(r), EffectiveUntil = RTick(r) }; }
        private static void WY(BinaryWriter w, PolicyCard x) { w.Write(x.Id); w.Write(x.PolicyKind); w.Write(x.RegionId); w.Write(x.Strength); WTick(w, x.EffectiveTick); WTick(w, x.ExpiresTick); }
        private static PolicyCard RY(BinaryReader r) { return new PolicyCard { Id = r.ReadInt32(), PolicyKind = r.ReadInt32(), RegionId = r.ReadInt32(), Strength = r.ReadInt32(), EffectiveTick = RTick(r), ExpiresTick = RTick(r) }; }
        private static void WB(BinaryWriter w, BudgetReservation x) { w.Write(x.ProposalId); WMoney(w, x.Cash); WMoney(w, x.Procurement); WMoney(w, x.DisposalBookValue); w.Write(x.ShareAuthorization); }
        private static BudgetReservation RB(BinaryReader r) { return new BudgetReservation { ProposalId = r.ReadInt32(), Cash = RMoney(r), Procurement = RMoney(r), DisposalBookValue = RMoney(r), ShareAuthorization = r.ReadInt64() }; }
        private static void WH(BinaryWriter w, DecisionHistory x) { w.Write(x.ProposalId); w.Write(x.Version); w.Write((int)x.FinalStatus); w.Write(x.DeciderOfficerId); WMoney(w, x.AuthorityAmount); w.Write(x.AuthorityRuleId); w.Write(x.ReasonTemplateId); WTick(w, x.Tick); w.Write(x.ExecutionResult); }
        private static DecisionHistory RH(BinaryReader r) { return new DecisionHistory { ProposalId = r.ReadInt32(), Version = r.ReadInt32(), FinalStatus = (ProposalStatus)r.ReadInt32(), DeciderOfficerId = r.ReadInt32(), AuthorityAmount = RMoney(r), AuthorityRuleId = r.ReadInt32(), ReasonTemplateId = r.ReadInt32(), Tick = RTick(r), ExecutionResult = r.ReadInt32() }; }
        private static void WDS(BinaryWriter w, ProposalDecisionState x) { w.Write(x.ProposalId); w.Write(x.Version); w.Write((int)x.Kind); w.Write(x.DeciderOfficerId); WMoney(w, x.AuthorityAmount); w.Write(x.AppliedRuleId); WTick(w, x.DecidedTick); w.Write(x.ReviewPointsSpent); w.Write(x.ReasonTemplateId); w.Write(x.HardViolationKey); w.Write(x.ConditionBaseVersion); w.Write(x.BoardApprovalId); }
        private static ProposalDecisionState RDS(BinaryReader r) { return new ProposalDecisionState { ProposalId = r.ReadInt32(), Version = r.ReadInt32(), Kind = (ProposalDecisionKind)r.ReadInt32(), DeciderOfficerId = r.ReadInt32(), AuthorityAmount = RMoney(r), AppliedRuleId = r.ReadInt32(), DecidedTick = RTick(r), ReviewPointsSpent = r.ReadInt32(), ReasonTemplateId = r.ReadInt32(), HardViolationKey = r.ReadInt32(), ConditionBaseVersion = r.ReadInt32(), BoardApprovalId = r.ReadInt32() }; }
        private static void WCS(BinaryWriter w, ProposalConsultationSnapshot x) { w.Write(x.OfficerId); w.Write(x.Error); w.Write(x.EffectiveAnalysis); w.Write(x.PolicyAlignment); w.Write(x.Risk); w.Write(x.EmpathyOtherMorale); w.Write(x.Score); }
        private static ProposalConsultationSnapshot RCS(BinaryReader r) { return new ProposalConsultationSnapshot { OfficerId = r.ReadInt32(), Error = r.ReadInt32(), EffectiveAnalysis = r.ReadInt32(), PolicyAlignment = r.ReadInt32(), Risk = r.ReadInt32(), EmpathyOtherMorale = r.ReadInt32(), Score = r.ReadInt32() }; }
        private static void WRC(BinaryWriter w, OfficerReviewCapacity x) { w.Write(x.OfficerId); WTick(w, x.Quarter); w.Write(x.UsedPoints); w.Write(x.MandatoryDebt); w.Write(x.UsedFraction); }
        private static OfficerReviewCapacity RRC(BinaryReader r) { return new OfficerReviewCapacity { OfficerId = r.ReadInt32(), Quarter = RTick(r), UsedPoints = r.ReadInt32(), MandatoryDebt = r.ReadInt32(), UsedFraction = r.ReadInt32() }; }
        private static void WRR(BinaryWriter w, ProposalReviewReceipt x) { w.Write(x.ProposalId); w.Write(x.Version); w.Write(x.OfficerId); w.Write((int)x.ReviewStage); w.Write(x.Points); w.Write(x.IsMandatory); }
        private static ProposalReviewReceipt RRR(BinaryReader r) { return new ProposalReviewReceipt { ProposalId = r.ReadInt32(), Version = r.ReadInt32(), OfficerId = r.ReadInt32(), ReviewStage = (ProposalReviewStage)r.ReadInt32(), Points = r.ReadInt32(), IsMandatory = r.ReadBoolean() }; }
        private static void WRV(BinaryWriter w, ProposalRevisionState x) { w.Write(x.SeriesId); WTick(w, x.Quarter); w.Write(x.ReturnedCount); WTick(w, x.HeldSinceQuarter); w.Write(x.HoldReasonId); WTick(w, x.HoldMoraleAppliedQuarter); w.Write(x.OriginalProposalId); }
        private static ProposalRevisionState RRV(BinaryReader r) { return new ProposalRevisionState { SeriesId = r.ReadInt32(), Quarter = RTick(r), ReturnedCount = r.ReadInt32(), HeldSinceQuarter = RTick(r), HoldReasonId = r.ReadInt32(), HoldMoraleAppliedQuarter = RTick(r), OriginalProposalId = r.ReadInt32() }; }
        private static void WCR(BinaryWriter w, ControlRating x) { w.Write(x.OfficerId); w.Write(x.Value); }
        private static ControlRating RCR(BinaryReader r) { return new ControlRating { OfficerId = r.ReadInt32(), Value = r.ReadInt32() }; }
        private static void WRA(BinaryWriter w, ControlRatingApplication x) { w.Write(x.OfficerId); w.Write(x.ProposalId); w.Write(x.Version); w.Write(x.Reason); w.Write(x.Delta); }
        private static ControlRatingApplication RRA(BinaryReader r) { return new ControlRatingApplication { OfficerId = r.ReadInt32(), ProposalId = r.ReadInt32(), Version = r.ReadInt32(), Reason = r.ReadInt32(), Delta = r.ReadInt32() }; }
        private static void WHC(BinaryWriter w, HiddenCheckState x) { w.Write(x.ProposalId); w.Write(x.Version); w.Write(x.OfficerId); w.Write((int)x.Stage); w.Write(x.Confirmers); w.Write(x.PriorApprovals); w.Write(x.Final); w.Write(x.ChanceBp); w.Write(x.Found); }
        private static HiddenCheckState RHC(BinaryReader r) { return new HiddenCheckState { ProposalId = r.ReadInt32(), Version = r.ReadInt32(), OfficerId = r.ReadInt32(), Stage = (ProposalReviewStage)r.ReadInt32(), Confirmers = r.ReadInt32(), PriorApprovals = r.ReadInt32(), Final = r.ReadBoolean(), ChanceBp = r.ReadInt32(), Found = r.ReadBoolean() }; }
        private static void WER(BinaryWriter w, EmergencyRule x) { w.Write(x.Id); w.Write(x.EventKind); WMoney(w, x.Limit); WTick(w, x.EffectiveFrom); WTick(w, x.EffectiveUntil); }
        private static EmergencyRule RER(BinaryReader r) { return new EmergencyRule { Id = r.ReadInt32(), EventKind = r.ReadInt32(), Limit = RMoney(r), EffectiveFrom = RTick(r), EffectiveUntil = RTick(r) }; }
        private static void WPQ(BinaryWriter w, PresidentRequest x) { w.Write((int)x.Kind); w.Write(x.RegionId); w.Write(x.DepartmentId); w.Write(x.ScalePct); }
        private static PresidentRequest RPQ(BinaryReader r) { return new PresidentRequest { Kind = (PresidentRequestKind)r.ReadInt32(), RegionId = r.ReadInt32(), DepartmentId = r.ReadInt32(), ScalePct = r.ReadInt32() }; }
        private static void WCN(BinaryWriter w, ConditionSelection x) { w.Write(x.ProposalId); w.Write(x.Version); w.Write(x.ActionId); w.Write(x.TargetId); w.Write(x.Tenths); w.Write(x.Verb); }
        private static ConditionSelection RCN(BinaryReader r) { return new ConditionSelection { ProposalId = r.ReadInt32(), Version = r.ReadInt32(), ActionId = r.ReadInt32(), TargetId = r.ReadInt32(), Tenths = r.ReadInt32(), Verb = r.ReadInt32() }; }
        private static void WBA(BinaryWriter w, BoardApprovalState x) { w.Write(x.ProposalId); w.Write(x.Version); WMoney(w, x.AuthorityAmount); w.Write(x.ConditionDigest); w.Write(x.AppliedRuleId); w.Write(x.Status); }
        private static BoardApprovalState RBA(BinaryReader r) { return new BoardApprovalState { ProposalId = r.ReadInt32(), Version = r.ReadInt32(), AuthorityAmount = RMoney(r), ConditionDigest = r.ReadInt32(), AppliedRuleId = r.ReadInt32(), Status = r.ReadInt32() }; }
        private static void WCI(BinaryWriter w, CirculationState x) { w.Write(x.ProposalId); w.Write(x.Version); w.Write(x.OfficerId); WTick(w, x.CirculatedQuarter); WTick(w, x.ViewedQuarter); WTick(w, x.ObjectionDueQuarter); WTick(w, x.UnreadClosedQuarter); }
        private static CirculationState RCI(BinaryReader r) { return new CirculationState { ProposalId = r.ReadInt32(), Version = r.ReadInt32(), OfficerId = r.ReadInt32(), CirculatedQuarter = RTick(r), ViewedQuarter = RTick(r), ObjectionDueQuarter = RTick(r), UnreadClosedQuarter = RTick(r) }; }
        private static void WOP(BinaryWriter w, OpinionState x) { w.Write(x.ProposalId); w.Write(x.OfficerId); w.Write((int)x.Kind); WTick(w, x.SubmittedQuarter); w.Write(x.Adjustment); }
        private static OpinionState ROP(BinaryReader r) { return new OpinionState { ProposalId = r.ReadInt32(), OfficerId = r.ReadInt32(), Kind = (ProposalKind)r.ReadInt32(), SubmittedQuarter = RTick(r), Adjustment = r.ReadInt32() }; }
        private static void WID(BinaryWriter w, OfficerCirculationIdle x) { w.Write(x.OfficerId); w.Write(x.IdleQuarters); WTick(w, x.LastEvaluatedQuarter); }
        private static OfficerCirculationIdle RID(BinaryReader r) { return new OfficerCirculationIdle { OfficerId = r.ReadInt32(), IdleQuarters = r.ReadInt32(), LastEvaluatedQuarter = RTick(r) }; }
        private static void WRJ(BinaryWriter w, RejectionSuppression x) { w.Write(x.SeriesId); WTick(w, x.RejectedQuarter); w.Write(x.NeedAtRejection); WTick(w, x.DueTickAtRejection); }
        private static void WSF(BinaryWriter w, DepartmentStaffing x) { w.Write(x.DepartmentId); w.Write(x.PendingHires); w.Write(x.NewHires); w.Write(x.TrainingThisQuarter); }
        private static DepartmentStaffing RSF(BinaryReader r) { return new DepartmentStaffing { DepartmentId = r.ReadInt32(), PendingHires = r.ReadInt32(), NewHires = r.ReadInt32(), TrainingThisQuarter = r.ReadBoolean() }; }
        private static void WXC(BinaryWriter w, ExternalHireCandidate x) { w.Write(x.PersonKey); w.Write(x.YearIndex); w.Write(x.DepartmentId); w.Write(x.Slot); w.Write(x.Score10); }
        private static ExternalHireCandidate RXC(BinaryReader r) { return new ExternalHireCandidate { PersonKey = r.ReadInt32(), YearIndex = r.ReadInt32(), DepartmentId = r.ReadInt32(), Slot = r.ReadInt32(), Score10 = r.ReadInt32() }; }
        private static void WRW(BinaryWriter w, Carrier.Core.Governance.RegimeWaitRecord x) { w.Write(x.SeriesId); w.Write(x.ProposalId); w.Write(x.MarkTick); w.Write(x.ElectionTick); w.Write(x.Regime0); w.Write(x.E0); w.Write(x.E1); w.Write(x.E2); w.Write(x.Phase); w.Write(x.HoldTick); w.Write(x.ResultRegime); w.Write(x.DelayPeriods); w.Write(x.Verdict); w.Write(x.Resumed); w.Write(x.Expired); }
        private static Carrier.Core.Governance.RegimeWaitRecord RRW(BinaryReader r) { return new Carrier.Core.Governance.RegimeWaitRecord { SeriesId = r.ReadInt32(), ProposalId = r.ReadInt32(), MarkTick = r.ReadInt32(), ElectionTick = r.ReadInt32(), Regime0 = r.ReadInt32(), E0 = r.ReadInt64(), E1 = r.ReadInt64(), E2 = r.ReadInt64(), Phase = r.ReadInt32(), HoldTick = r.ReadInt32(), ResultRegime = r.ReadInt32(), DelayPeriods = r.ReadInt32(), Verdict = r.ReadInt32(), Resumed = r.ReadInt32(), Expired = r.ReadInt32() }; }
        private static void WOQ(BinaryWriter w, OfficerPersonRecord x) { w.Write(x.OfficerId); w.Write(x.PersonKey); WTick(w, x.ArrivalTick); }
        private static OfficerPersonRecord ROQ(BinaryReader r) { return new OfficerPersonRecord { OfficerId = r.ReadInt32(), PersonKey = r.ReadInt32(), ArrivalTick = RTick(r) }; }
        private static void WVR(BinaryWriter w, VoiceReplyRecord x) { w.Write(x.VoiceId); w.Write((int)x.Reply); WTick(w, x.ReplyTick); w.Write((int)x.DeclineReason); }
        private static VoiceReplyRecord RVR(BinaryReader r) { return new VoiceReplyRecord { VoiceId = r.ReadInt32(), Reply = (VoiceReplyKind)r.ReadInt32(), ReplyTick = RTick(r), DeclineReason = (VoiceDeclineReason)r.ReadInt32() }; }
        private static void WSK(BinaryWriter w, ProposalSeriesKey x) { w.Write(x.SeriesId); w.Write(x.DepartmentId); w.Write((int)x.Kind); w.Write(x.RegionId); w.Write(x.SegmentId); w.Write(x.CauseId); w.Write(x.Need); }
        private static ProposalSeriesKey RSK(BinaryReader r) { return new ProposalSeriesKey { SeriesId = r.ReadInt32(), DepartmentId = r.ReadInt32(), Kind = (ProposalKind)r.ReadInt32(), RegionId = r.ReadInt32(), SegmentId = r.ReadInt32(), CauseId = r.ReadInt32(), Need = r.ReadInt32() }; }
        private static RejectionSuppression RRJ(BinaryReader r) { return new RejectionSuppression { SeriesId = r.ReadInt32(), RejectedQuarter = RTick(r), NeedAtRejection = r.ReadInt32(), DueTickAtRejection = RTick(r) }; }
        private static void WM(BinaryWriter w, MeetingState x) { w.Write(x.IsConfirmed); WTick(w, x.MeetingTick); WI(w, x.AgendaVoiceIds); WGList(w, x.ConfirmedPolicies, WY); }
        private static MeetingState RM(BinaryReader r) { return new MeetingState { IsConfirmed = r.ReadBoolean(), MeetingTick = RTick(r), AgendaVoiceIds = RI(r), ConfirmedPolicies = RGList(r, RY) }; }

        // ── 複合型（SER-6: [長さ][要素…]・EntityId 昇順に正規化）────────────
        private static void WriteCapex(BinaryWriter w, WorldState s)
        {
            var a = new List<CapexOrder>(s.CapexOrders);
            a.Sort((p, q) => { int c = p.Company.Value.CompareTo(q.Company.Value); if (c != 0) return c;
                c = p.Market.Value.CompareTo(q.Market.Value); if (c != 0) return c;
                c = p.Gen.CompareTo(q.Gen); if (c != 0) return c;
                return p.OrderTick.Value.CompareTo(q.OrderTick.Value); });
            w.Write(a.Count);
            for (int i = 0; i < a.Count; i++)
            { WEid(w, a[i].Company); WEid(w, a[i].Market); w.Write(a[i].Gen); WMoney(w, a[i].Amount); WTick(w, a[i].OrderTick); }
        }
        private static void ReadCapex(BinaryReader r, WorldState s)
        {
            int n = r.ReadInt32(); s.CapexOrders.Clear();
            for (int i = 0; i < n; i++)
                s.CapexOrders.Add(new CapexOrder { Company = REid(r), Market = REid(r), Gen = r.ReadInt32(),
                    Amount = RMoney(r), OrderTick = RTick(r) });
        }

        private static void WriteJournal(BinaryWriter w, WorldState s)
        {
            w.Write(s.FsLedgerTick.Count);
            for (int i = 0; i < s.FsLedgerTick.Count; i++)
            {
                JournalEntry e = s.FsLedgerTick[i];
                WEid(w, e.Company); w.Write((int)e.Account); WMoney(w, e.Amount);
                w.Write(e.Fs.HasValue); w.Write(e.Fs.HasValue ? (int)e.Fs.Value : 0);
            }
        }
        private static void ReadJournal(BinaryReader r, WorldState s)
        {
            int n = r.ReadInt32(); s.FsLedgerTick.Clear();
            for (int i = 0; i < n; i++)
            {
                EntityId co = REid(r); var acct = (Account)r.ReadInt32(); Money m = RMoney(r);
                bool has = r.ReadBoolean(); int fs = r.ReadInt32();
                s.FsLedgerTick.Add(new JournalEntry(co, acct, m, has ? (FsCode)fs : (FsCode?)null));
            }
        }

        private static void WriteBonds(BinaryWriter w, WorldState s)
        {
            for (int c = 0; c < Dim.Companies; c++)
            {
                w.Write(s.Bonds[c].Count);
                for (int i = 0; i < s.Bonds[c].Count; i++)
                { WMoney(w, s.Bonds[c][i].Face); WTick(w, s.Bonds[c][i].IssueTick); WMoney(w, s.Bonds[c][i].Accrued); }
            }
        }
        private static void ReadBonds(BinaryReader r, WorldState s)
        {
            for (int c = 0; c < Dim.Companies; c++)
            {
                int n = r.ReadInt32(); s.Bonds[c].Clear();
                for (int i = 0; i < n; i++)
                    s.Bonds[c].Add(new BondLot { Face = RMoney(r), IssueTick = RTick(r), Accrued = RMoney(r) });
            }
        }

        private static void WriteTradeLog(BinaryWriter w, WorldState s)
        {
            w.Write(s.TradeLog.Count);
            for (int i = 0; i < s.TradeLog.Count; i++)
            { var t = s.TradeLog[i]; WTick(w, t.Tick); w.Write((int)t.Kind); WEid(w, t.Issuer); w.Write(t.Qty); WMoney(w, t.UnitPrice); }
        }
        private static void ReadTradeLog(BinaryReader r, WorldState s)
        {
            int n = r.ReadInt32(); s.TradeLog.Clear();
            for (int i = 0; i < n; i++)
                s.TradeLog.Add(new TradeRecord { Tick = RTick(r), Kind = (TradeKind)r.ReadInt32(),
                    Issuer = REid(r), Qty = r.ReadInt64(), UnitPrice = RMoney(r) });
        }

        private static void WriteRulings(BinaryWriter w, WorldState s)
        {
            var a = new List<RulingCase>(s.RulingActive); a.Sort((p, q) => p.Id.Value.CompareTo(q.Id.Value));
            w.Write(a.Count);
            for (int i = 0; i < a.Count; i++)
            { WEid(w, a[i].Id); WTick(w, a[i].SlotTick); w.Write((int)a[i].Kind); WFx(w, a[i].A); WFx(w, a[i].C); w.Write(a[i].Resolved); }
        }
        private static void ReadRulings(BinaryReader r, WorldState s)
        {
            int n = r.ReadInt32(); s.RulingActive.Clear();
            for (int i = 0; i < n; i++)
                s.RulingActive.Add(new RulingCase { Id = REid(r), SlotTick = RTick(r), Kind = (RulingKind)r.ReadInt32(),
                    A = RFx(r), C = RFx(r), Resolved = r.ReadBoolean() });
        }

        /// <summary>
        /// #66 `merger_pending`。**Phase C①-2（判定記録 93）で 7〜10（`DivestBp`／`Buyer`／
        /// `RequiresLicenseSurrender`／`SurrenderedLicense`）を末尾追記。**
        /// `License.Milestones` と同じ規約: 配列は可変長で長さを先頭に書く。`null` は空扱い
        /// （`RemedyPending` 以外の案件では通常どちらも空）。
        /// </summary>
        private static void WriteMergers(BinaryWriter w, WorldState s)
        {
            var a = new List<MergerCase>(s.MergerPending); a.Sort((p, q) => p.Id.Value.CompareTo(q.Id.Value));
            w.Write(a.Count);
            for (int i = 0; i < a.Count; i++)
            {
                MergerCase mc = a[i];
                WEid(w, mc.Id); WEid(w, mc.Target); WTick(w, mc.ApplyTick); WFx(w, mc.A); WFx(w, mc.C);
                w.Write((int)mc.State);
                long[] divest = mc.DivestBp ?? Array.Empty<long>();
                w.Write(divest.Length);
                for (int k = 0; k < divest.Length; k++) w.Write(divest[k]);
                EntityId[] buyer = mc.Buyer ?? Array.Empty<EntityId>();
                w.Write(buyer.Length);
                for (int k = 0; k < buyer.Length; k++) WEid(w, buyer[k]);
                w.Write(mc.RequiresLicenseSurrender);
                WEid(w, mc.SurrenderedLicense);
            }
        }
        private static void ReadMergers(BinaryReader r, WorldState s)
        {
            int n = r.ReadInt32(); s.MergerPending.Clear();
            for (int i = 0; i < n; i++)
            {
                var mc = new MergerCase { Id = REid(r), Target = REid(r), ApplyTick = RTick(r),
                    A = RFx(r), C = RFx(r), State = (MergerState)r.ReadInt32() };
                int dn = r.ReadInt32(); var divest = new long[dn];
                for (int k = 0; k < dn; k++) divest[k] = r.ReadInt64();
                mc.DivestBp = divest;
                int bn = r.ReadInt32(); var buyer = new EntityId[bn];
                for (int k = 0; k < bn; k++) buyer[k] = REid(r);
                mc.Buyer = buyer;
                mc.RequiresLicenseSurrender = r.ReadBoolean();
                mc.SurrenderedLicense = REid(r);
                s.MergerPending.Add(mc);
            }
        }

        private static void WriteLobby(BinaryWriter w, WorldState s)
        {
            var a = new List<LobbyCampaign>(s.LobbyCampaigns); a.Sort((p, q) => p.Id.Value.CompareTo(q.Id.Value));
            w.Write(a.Count);
            for (int i = 0; i < a.Count; i++)
            { WEid(w, a[i].Id); w.Write(a[i].SubjectKind); w.Write(a[i].SubjectKey0); w.Write(a[i].SubjectKey1);
              WMoney(w, a[i].Budget); w.Write(a[i].Duration); WMoney(w, a[i].Spent); WFx(w, a[i].PSuccess); w.Write(a[i].Exposed); }
        }
        private static void ReadLobby(BinaryReader r, WorldState s)
        {
            int n = r.ReadInt32(); s.LobbyCampaigns.Clear();
            for (int i = 0; i < n; i++)
                s.LobbyCampaigns.Add(new LobbyCampaign { Id = REid(r), SubjectKind = r.ReadInt32(),
                    SubjectKey0 = r.ReadInt64(), SubjectKey1 = r.ReadInt64(), Budget = RMoney(r),
                    Duration = r.ReadInt32(), Spent = RMoney(r), PSuccess = RFx(r), Exposed = r.ReadBoolean() });
        }

        private static void WriteLicenses(BinaryWriter w, WorldState s)
        {
            var a = new List<License>(s.Licenses); a.Sort((p, q) => p.Id.Value.CompareTo(q.Id.Value));
            w.Write(a.Count);
            for (int i = 0; i < a.Count; i++)
            {
                License l = a[i];
                WEid(w, l.Id); WEid(w, l.Holder); w.Write((int)l.Status); w.Write(l.Band); w.Write(l.Gen);
                WTick(w, l.Expiry); w.Write(l.Tier);
                var ms = l.Milestones ?? Array.Empty<Milestone>();
                w.Write(ms.Length);
                for (int k = 0; k < ms.Length; k++) { WTick(w, ms[k].Deadline); WFx(w, ms[k].TargetCov); w.Write(ms[k].Met); }
                w.Write(l.Violations); w.Write(l.RenewalCount); w.Write(l.SanctionStep);
                WMoney(w, l.VPubFrozen); WTick(w, l.GrantedTick); WTick(w, l.SanctionEnteredTick); w.Write(l.ViolationsAtStep4Entry);
                w.Write(l.CurrentSanctionStep);
                WMoney(w, l.BookCost); WMoney(w, l.BookAmort);
            }
        }
        private static void ReadLicenses(BinaryReader r, WorldState s)
        {
            int n = r.ReadInt32(); s.Licenses.Clear();
            for (int i = 0; i < n; i++)
            {
                var l = new License { Id = REid(r), Holder = REid(r), Status = (LicenseStatus)r.ReadInt32(),
                    Band = r.ReadInt32(), Gen = r.ReadInt32(), Expiry = RTick(r), Tier = r.ReadInt32() };
                int mn = r.ReadInt32(); var ms = new Milestone[mn];
                for (int k = 0; k < mn; k++) ms[k] = new Milestone { Deadline = RTick(r), TargetCov = RFx(r), Met = r.ReadBoolean() };
                l.Milestones = ms;
                l.Violations = r.ReadInt32(); l.RenewalCount = r.ReadInt32(); l.SanctionStep = r.ReadInt32();
                l.VPubFrozen = RMoney(r); l.GrantedTick = RTick(r); l.SanctionEnteredTick = RTick(r);
                l.ViolationsAtStep4Entry = r.ReadInt32();
                l.CurrentSanctionStep = r.ReadInt32();
                l.BookCost = RMoney(r); l.BookAmort = RMoney(r);
                s.Licenses.Add(l);
            }
        }

        private static void WriteLots(BinaryWriter w, List<Lot> lots)
        {
            var a = new List<Lot>(lots); a.Sort((p, q) => p.Id.Value.CompareTo(q.Id.Value));
            w.Write(a.Count);
            for (int i = 0; i < a.Count; i++)
            { WEid(w, a[i].Id); w.Write(a[i].Band); w.Write(a[i].Gen); w.Write((int)a[i].PoolKind);
              WMoney(w, a[i].VPub); WMoney(w, a[i].Reserve); w.Write(a[i].Tier); WMoney(w, a[i].KBuildout); }
        }
        private static void ReadLots(BinaryReader r, List<Lot> lots)
        {
            int n = r.ReadInt32(); lots.Clear();
            for (int i = 0; i < n; i++)
                lots.Add(new Lot { Id = REid(r), Band = r.ReadInt32(), Gen = r.ReadInt32(),
                    PoolKind = (PoolKind)r.ReadInt32(), VPub = RMoney(r), Reserve = RMoney(r),
                    Tier = r.ReadInt32(), KBuildout = RMoney(r) });
        }

        private static void WriteEvents(BinaryWriter w, List<MinorEvent> evs)
        {
            var a = new List<MinorEvent>(evs); a.Sort((p, q) => p.Id.Value.CompareTo(q.Id.Value));
            w.Write(a.Count);
            for (int i = 0; i < a.Count; i++)
            {
                WEid(w, a[i].Id); w.Write((int)a[i].Kind); WEid(w, a[i].Target); WTick(w, a[i].RaisedTick);
                w.Write(a[i].Resolved); w.Write(a[i].Variant); w.Write(a[i].Choice);
            }
        }
        private static void ReadEvents(BinaryReader r, List<MinorEvent> evs)
        {
            int n = r.ReadInt32(); evs.Clear();
            for (int i = 0; i < n; i++)
                evs.Add(new MinorEvent { Id = REid(r), Kind = (MinorEventKind)r.ReadInt32(),
                    Target = REid(r), RaisedTick = RTick(r), Resolved = r.ReadBoolean(),
                    Variant = r.ReadInt32(), Choice = r.ReadInt32() });
        }

        private static void WriteDelegLog(BinaryWriter w, WorldState s)
        {
            w.Write(s.DelegationLog.Length);
            for (int i = 0; i < s.DelegationLog.Length; i++)
            { var d = s.DelegationLog[i]; WTick(w, d.Tick); w.Write(d.Item); w.Write(d.CommandId); WMoney(w, d.Amount); }
        }
        private static void ReadDelegLog(BinaryReader r, WorldState s)
        {
            int n = r.ReadInt32(); Expect(n, s.DelegationLog.Length);
            for (int i = 0; i < n; i++)
                s.DelegationLog[i] = new DelegationExec { Tick = RTick(r), Item = r.ReadInt32(),
                    CommandId = r.ReadInt32(), Amount = RMoney(r) };
        }

        /// <summary>
        /// #101 `companies`。**スロット順のまま書く（並べ替えない）。**
        /// SER-6 の正規化は「順序に意味が無い集合」のためのものであり、
        /// **添字が他の `[company]` 配列と対応する本フィールドには適用してはならない**（DM-20）。
        /// </summary>
        private static void WriteCompanies(BinaryWriter w, WorldState s)
        {
            w.Write(s.CompaniesArr.Length);
            for (int i = 0; i < s.CompaniesArr.Length; i++)
            { var c = s.CompaniesArr[i]; WEid(w, c.Id); w.Write((int)c.Kind); w.Write(c.Listed);
              w.Write(c.Active); WTick(w, c.EntryTick); w.Write(c.EverHeldLicense); }
        }
        private static void ReadCompanies(BinaryReader r, WorldState s)
        {
            int n = r.ReadInt32(); Expect(n, s.CompaniesArr.Length);
            for (int i = 0; i < n; i++)
                s.CompaniesArr[i] = new Company { Id = REid(r), Kind = (CompanyKind)r.ReadInt32(),
                    Listed = r.ReadBoolean(), Active = r.ReadBoolean(), EntryTick = RTick(r),
                    EverHeldLicense = r.ReadBoolean() };
        }
    }
}
