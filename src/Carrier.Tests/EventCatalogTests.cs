using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using Carrier.Core.Commands;
using Carrier.Core.Log;
using Carrier.Core.Model;
using Xunit;
using Xunit.Abstractions;

namespace Carrier.Tests
{
    public class EventCatalogTests
    {
        private readonly ITestOutputHelper _out;
        public EventCatalogTests(ITestOutputHelper output) => _out = output;

        /// <summary>入れ子は `"親.子"`、直下型は `"型名"` のみ（`EventCatalog.EventKind.TypeName` と同じ規約）。</summary>
        private static string TypeNameOf(Type t) =>
            t.IsNested ? t.DeclaringType!.Name + "." + t.Name : t.Name;

        /// <summary>
        /// **凍結表（本バッチで新設した現物からそのまま採取）。** `ManifestTests.D2_21_ExistingFields_1To101_AreUnchanged`
        /// と同型 —— 追記前の対応表をこの場に凍結し、差分で検査する。以後 `Kinds` を触る人が
        /// 既存行の `Id`／`TypeName` を動かすとここが機械的に落ちる。
        /// </summary>
        private static readonly string[] Frozen =
        {
            "1:LawEvent.LicenseGranted", "2:LawEvent.CompanyFlagSet", "3:LawEvent.LicenseTransferred",
            "4:LawEvent.LicenseRenewed", "5:LawEvent.LicenseRenewalDenied", "6:LawEvent.LicenseExpired",
            "7:LawEvent.LicenseAnnualFeeCharged", "8:LawEvent.LicenseSurrendered", "9:LawEvent.LicenseRevoked",
            "10:LawEvent.LotReturnedToRegulator", "11:LawEvent.MilestoneMet", "12:LawEvent.MilestoneMissed",
            "13:LawEvent.UsoDesignated", "14:LawEvent.UsoBreach", "15:LawEvent.AccessObligationChanged",
            "16:LawEvent.QualityTransfer", "17:LawEvent.OpexMultiplier", "18:LawEvent.CorrectionOrder",
            "19:LawEvent.FineImposed", "20:LawEvent.DeploymentHalted", "21:LawEvent.SanctionStepAdvanced",
            "22:LawEvent.PlayerSanctionStepAdvanced", "23:LawEvent.SanctionStepRegressed", "24:LawEvent.ViolationRecorded",
            "25:LawEvent.ScandalRaised", "26:LawEvent.RulingOpened", "27:LawEvent.RulingResolved",
            "28:LawEvent.ObligationTierRaised", "29:LawEvent.MergerFiled", "30:LawEvent.MergerResolved",
            "31:LawEvent.RemedyOrdered", "32:LawEvent.RemedyAssetsFrozen", "33:LawEvent.RemedyTranche",
            "34:LawEvent.RemedyInfeasible", "35:LawEvent.MergerSettled", "36:LawEvent.MergerSettlementRejected",
            "37:LawEvent.MergerWithdrawn",
            "38:AuctionEvent.AuctionAnnounced", "39:AuctionEvent.BidderRosterEntry", "40:AuctionEvent.SoleBidderRepricing",
            "41:AuctionEvent.BidAccepted", "42:AuctionEvent.AuctionResult", "43:AuctionEvent.AuctionUnsold",
            "44:AuctionEvent.CapBoundDiagnostic", "45:AuctionEvent.LotReturnedToRegulator", "46:AuctionEvent.BidderSuspended",
            "47:AuctionEvent.CapexOrderPlaced", "48:AuctionEvent.ExtraordinaryAuctionNoticed", "49:AuctionEvent.EntrantAdmitted",
            "50:OpinionUpdated", "51:PollPublished", "52:RegimeChanged", "53:RegimeRetained",
            "54:LobbyCampaignStarted", "55:LobbyCampaignCancelled", "56:LobbyCampaignDiscardedUncalibrated",
            "57:LobbySignalDisclosed", "58:LobbyExposed", "59:ComplianceFlagged", "60:ScandalRaised",
            "61:CampaignAchieved", "62:StageAdvancedToGrowth", "63:StageAdvancedToNational",
            "64:MinorEventRaised", "65:MinorEventDeferred", "66:MinorEventResolved", "67:MinorEventEscalated",
            "68:EquipmentGenerationAdvanced", "69:EquipmentGenerationAnnounced",
            "70:QualityPenalty", "71:StrikeOccurred",
            "72:IpoApplicationExpired", "73:IpoListed",
            "74:AiDividendDeclared",
            "75:AiPriceAdjusted",
            "76:AiEquipmentInvestmentOrdered",
            "77:GameEvent.TickAdvanced", "78:GameEvent.CommandRejected", "79:GameEvent.CapexPlaced",
            "80:LawEvent.RulingCorrectionCured",
        };

        /// <summary>①既存部分の一致（凍結表との厳密一致）。</summary>
        [Fact]
        public void C1_Kinds_MatchTheFrozenTable()
        {
            string[] actual = EventCatalog.Kinds.Select(k => k.Id + ":" + k.TypeName).ToArray();
            Assert.Equal(Frozen, actual);
        }

        /// <summary>②連番（1 始まり・欠番なし。`Retired` を導入したときはここへ「欠番の許可リスト」を足すこと）。</summary>
        [Fact]
        public void C1_KindIds_AreSequentialFrom1_NoGaps()
        {
            int[] ids = EventCatalog.Kinds.Select(k => k.Id).ToArray();
            Assert.Equal(ids.Length, ids.Distinct().Count());
            Assert.Equal(1, ids.Min());
            Assert.Equal(ids.Length, ids.Max());   // 欠番なし ⟺ 最大 ID ＝ 件数
        }

        /// <summary>
        /// **閉集合検査（CP-11 census と同型）**——`Carrier.Core` の非抽象 `GameEvent` 派生が
        /// `Kinds`（`Recorded` の真偽を問わない全件）に**ちょうど 1 回**現れる。
        /// 新しい事象型を分類せずに足すと本テストが赤くなる。
        /// </summary>
        [Fact]
        public void ClosedSet_EveryConcreteGameEventType_AppearsExactlyOnceInKinds()
        {
            Type[] discovered = typeof(GameEvent).Assembly.GetTypes()
                .Where(t => typeof(GameEvent).IsAssignableFrom(t) && !t.IsAbstract)
                .ToArray();
            Assert.True(discovered.Length > 50, $"母集団が {discovered.Length} 件しかない（走査が壊れている）");

            var discoveredNames = discovered.Select(TypeNameOf).ToArray();
            var catalogNames = EventCatalog.Kinds.Select(k => k.TypeName).ToArray();

            var missing = discoveredNames.Except(catalogNames).OrderBy(x => x).ToArray();
            var extra = catalogNames.Except(discoveredNames).OrderBy(x => x).ToArray();
            var dupDiscovered = discoveredNames.GroupBy(x => x).Where(g => g.Count() > 1).Select(g => g.Key).ToArray();
            var dupCatalog = catalogNames.GroupBy(x => x).Where(g => g.Count() > 1).Select(g => g.Key).ToArray();

            _out.WriteLine($"discovered={discovered.Length} catalog={EventCatalog.Kinds.Length} "
                + $"missing={missing.Length} extra={extra.Length}");

            Assert.True(dupDiscovered.Length == 0, "反射側で型名が重複: " + string.Join(", ", dupDiscovered));
            Assert.True(dupCatalog.Length == 0, "Kinds 側で TypeName が重複: " + string.Join(", ", dupCatalog));
            Assert.True(missing.Length == 0, "GameEvent 派生が Kinds に無い（分類し忘れ）: " + string.Join(", ", missing));
            Assert.True(extra.Length == 0, "Kinds にあるが実在しない GameEvent 派生（退役なら Retired へ）: " + string.Join(", ", extra));
        }

        /// <summary>`Recorded == true` の件数（食い違えば分類の見直しが要る合図。人が数えた数を
        /// 被覆の担保として引用しない —— `CP-12` と同じ理由で、これは変化検出であり母集団の正本
        /// ではない）。**48 件**（毎ティック無条件・または会社×市場で爆発しうる型を除外する基準に
        /// 従い、`UsoDesignated`〔13〕・`UsoBreach`〔14〕・`AiDividendDeclared`〔74〕・
        /// `AiEquipmentInvestmentOrdered`〔76〕の4型を Excluded とした結果。`Kinds` 定義の
        /// 各注記参照）。</summary>
        [Fact]
        public void RecordedCount_Is49()
        {
            int recorded = EventCatalog.Kinds.Count(k => k.Recorded);
            int excluded = EventCatalog.Kinds.Count(k => !k.Recorded);
            _out.WriteLine($"recorded={recorded} excluded={excluded} total={EventCatalog.Kinds.Length}");
            Assert.Equal(49, recorded);  // k94: 80 RulingCorrectionCured を足した
            Assert.Equal(31, excluded);
        }

        // ── 非開示ガード（GameSessionEventArgsNonDisclosureTests.cs:42-80 と同型）─────

        private static string SrcRoot
        {
            get
            {
                var d = new DirectoryInfo(AppContext.BaseDirectory);
                while (d is not null && d.Name != "src") d = d.Parent;
                Assert.NotNull(d);
                return d!.FullName;
            }
        }

        private static string EventCatalogPath => Path.Combine(SrcRoot, "Carrier.Core", "Log", "EventCatalog.cs");

        private static string CodeOnly(string text)
        {
            var sb = new System.Text.StringBuilder();
            foreach (string line in text.Split('\n'))
            {
                string t = line.TrimStart();
                if (t.StartsWith("//") || t.StartsWith("///") || t.StartsWith("*") || t.StartsWith("/*")) continue;
                int c = line.IndexOf("//", StringComparison.Ordinal);
                sb.AppendLine(c >= 0 ? line[..c] : line);
            }
            return sb.ToString();
        }

        private static string ExtractMethodBody(string code, string signature, string label)
        {
            int start = code.IndexOf(signature, StringComparison.Ordinal);
            Assert.True(start >= 0, label + " が見つからない —— EventCatalog.cs の構造が変わった");
            int braceOpen = code.IndexOf('{', start);
            Assert.True(braceOpen >= 0, label + " の開き括弧が見つからない");
            int depth = 0;
            int i = braceOpen;
            for (; i < code.Length; i++)
            {
                if (code[i] == '{') depth++;
                else if (code[i] == '}') { depth--; if (depth == 0) break; }
            }
            Assert.True(depth == 0 && i < code.Length, label + " の閉じ括弧が見つからない");
            return code.Substring(braceOpen, i - braceOpen + 1);
        }

        /// <summary>`Encode` が読んでよい `WorldState` 直接メンバー。`EventCatalog.cs` クラス doc 参照
        /// ——`Licenses`（免許 ID → 保有者の解決）のみ。`s.Tick` すら読まない（呼び手が後から重ねる）。</summary>
        private static readonly HashSet<string> AllowedMembers = new() { "Licenses" };

        [Fact]
        public void Encode_OnlyReadsAllowedWorldStateMembers()
        {
            string code = CodeOnly(File.ReadAllText(EventCatalogPath));
            // `Encode`・`EncodeCommand`・`CoOfLicense` の 3 メソウォークすべてに適用する
            // （`CoOfLicense` は `Encode` から呼ばれる private ヘルパーであり、実際に `s.` を
            // 読む箇所そのものはここにある）。
            string[] signatures =
            {
                "public static bool Encode(WorldState s, GameEvent e, out LogEntry entry)",
                "public static LogEntry EncodeCommand(WorldState s, ICommand cmd)",
                "private static int CoOfLicense(WorldState s, EntityId licenseId)",
            };
            var offenders = new List<string>();
            int totalHits = 0;
            foreach (string sig in signatures)
            {
                string body = ExtractMethodBody(code, sig, sig);
                MatchCollection hits = Regex.Matches(body, @"(?<![\w.])(s)\.(\w+)");
                totalHits += hits.Count;
                foreach (Match m in hits)
                {
                    string member = m.Groups[2].Value;
                    if (!AllowedMembers.Contains(member)) offenders.Add(sig + " : s." + member);
                }
            }
            // 自己検査: 走査対象が空振りしていないこと（`CoOfLicense` の `s.Licenses` で必ず拾える）。
            Assert.True(totalHits > 0, "s. への直接アクセスが 1 件も見つからない（走査が壊れている）");
            Assert.True(offenders.Count == 0,
                "EventCatalog が許可リスト外の WorldState メンバーを読んでいる: " + string.Join(" / ", offenders));
        }

        [Fact]
        public void Encode_CaseKindLiterals_ExactlyMatchRecordedIds()
        {
            string code = CodeOnly(File.ReadAllText(EventCatalogPath));
            // `EncodeCommand` にも `Kind = N` リテラルがあるため、必ず `Encode` の本体だけを切り出す
            // （`ExtractMethodBody` は最初に見つかった開き括弧から対応する閉じ括弧まで。`Encode` は
            // ファイル中で `EncodeCommand` より先に現れるため取り違えない）。
            string body = ExtractMethodBody(code,
                "public static bool Encode(WorldState s, GameEvent e, out LogEntry entry)", "Encode");

            MatchCollection hits = Regex.Matches(body, @"\bKind\s*=\s*(\d+)\b");
            Assert.True(hits.Count > 40, $"Encode 中の `Kind = N` リテラルが {hits.Count} 件しかない（走査が壊れている）");

            var caseKindIds = hits.Select(m => int.Parse(m.Groups[1].Value)).ToHashSet();
            var recordedIds = EventCatalog.Kinds.Where(k => k.Recorded).Select(k => k.Id).ToHashSet();

            var caseButNotRecorded = caseKindIds.Except(recordedIds).OrderBy(x => x).ToArray();
            var recordedButNoCase = recordedIds.Except(caseKindIds).OrderBy(x => x).ToArray();

            Assert.True(caseButNotRecorded.Length == 0,
                "Encode に case があるが Recorded=false（Kinds 側を true へ、または case を削る）: "
                + string.Join(", ", caseButNotRecorded));
            Assert.True(recordedButNoCase.Length == 0,
                "Recorded=true だが Encode に case が無い（黙って記録されない。Kinds 側を false へ、または case を足す）: "
                + string.Join(", ", recordedButNoCase));
        }

        // ── 陽性対照（許容型 codec）───────────────────────────────────────

        /// <summary>手書きで `[len][len 要素][seq]` を組み立てる（`Serializer.WriteLogRing` と
        /// 同一書式。`Dim` を変えずに `target` の長さだけ変える陽性対照のため、`Serializer` の
        /// 公開 API 経由ではなく直接バイト列を作る）。</summary>
        private static byte[] BuildRawRing(LogEntry[] entries, long seq)
        {
            using var ms = new MemoryStream();
            using (var w = new BinaryWriter(ms))
            {
                w.Write(entries.Length);
                foreach (LogEntry e in entries)
                {
                    w.Write(e.Tick.Value); w.Write(e.Kind); w.Write(e.A0); w.Write(e.A1); w.Write(e.V);
                }
                w.Write(seq);
            }
            return ms.ToArray();
        }

        private static LogEntry Mk(int tick, int kind) => new LogEntry { Tick = new TickIndex(tick), Kind = kind, A0 = 0, A1 = 0, V = 0 };

        /// <summary>陽性対照①: `len == target.Length` は逐語コピー（CP-10 の完全再現）。</summary>
        [Fact]
        public void ReadLogRing_SameLength_IsVerbatimCopy()
        {
            var written = new LogEntry[4];
            for (int i = 0; i < 4; i++) written[i] = Mk(100 + i, i + 1);
            byte[] raw = BuildRawRing(written, seq: 4);

            var target = new LogEntry[4];
            using var ms = new MemoryStream(raw);
            using var r = new BinaryReader(ms);
            Carrier.Persistence.Serializer.ReadLogRing(r, target, out long seq);

            Assert.Equal(4, seq);
            for (int i = 0; i < 4; i++)
            {
                Assert.Equal(written[i].Tick.Value, target[i].Tick.Value);
                Assert.Equal(written[i].Kind, target[i].Kind);
            }
        }

        /// <summary>陽性対照②: Len=8 で書いたバイト列を Len=4 で読み、新しい順（最新4件）が保たれる。</summary>
        [Fact]
        public void ReadLogRing_Shrink_8To4_KeepsNewestInOrder()
        {
            var written = new LogEntry[8];
            for (int i = 0; i < 8; i++) written[i] = Mk(i, i + 1);   // Kind i+1 (1..8)。書込順 = Kind 昇順
            // Seq=8（8 件書込済み）。head は次書込位置 = 8 % 8 = 0（満杯なので先頭を上書きする直前の状態）。
            byte[] raw = BuildRawRing(written, seq: 8);

            var target = new LogEntry[4];
            using var ms = new MemoryStream(raw);
            using var r = new BinaryReader(ms);
            Carrier.Persistence.Serializer.ReadLogRing(r, target, out long seq);

            Assert.Equal(8, seq);
            // 新しい順（最新が Seq-1 の Kind=8）を書込順に読める添字へ戻すと Kind 5,6,7,8 が残るはず。
            // target の書込規約（本番コーデックと同じ head=Seq%Len）に合わせて、
            // 「新しい順 k=1..4 が (seq-k) % 4 に入っている」ことだけを検査する（実装非依存の主張）。
            var byNewness = new int[4];
            for (int k = 1; k <= 4; k++) byNewness[k - 1] = target[(int)((seq - k) % target.Length)].Kind;
            Assert.Equal(new[] { 8, 7, 6, 5 }, byNewness);
        }

        /// <summary>陽性対照③: Len=8 で書いたバイト列を Len=16 で読み、8 件全部が新しい順で保たれ、
        /// 残りは番兵（既定値 `LogEntry{}`。`Kind=0`）のまま。</summary>
        [Fact]
        public void ReadLogRing_Grow_8To16_KeepsAllEntriesInOrder()
        {
            var written = new LogEntry[8];
            for (int i = 0; i < 8; i++) written[i] = Mk(i, i + 1);
            byte[] raw = BuildRawRing(written, seq: 8);

            var target = new LogEntry[16];
            for (int i = 0; i < 16; i++) target[i] = Mk(999, 999);   // 番兵と区別するためのダミー初期値
            using var ms = new MemoryStream(raw);
            using var r = new BinaryReader(ms);
            Carrier.Persistence.Serializer.ReadLogRing(r, target, out long seq);

            Assert.Equal(8, seq);
            var byNewness = new int[8];
            for (int k = 1; k <= 8; k++) byNewness[k - 1] = target[(int)((seq - k) % target.Length)].Kind;
            Assert.Equal(new[] { 8, 7, 6, 5, 4, 3, 2, 1 }, byNewness);

            // 8 件を配置した残り 8 スロットは（衝突しない限り）ゼロクリアされている
            int zeroed = target.Count(e => e.Kind == 0 && e.Tick.Value == 0);
            Assert.Equal(8, zeroed);
        }

        [Fact]
        public void ReadLogRing_NotYetWrapped_SeqLessThanLen_KeepsNewestInOrder()
        {
            var written = new LogEntry[8];
            for (int i = 0; i < 6; i++) written[i] = Mk(i, i + 1);   // entry i+1 (Kind 1..6) がスロット i。7・8番スロットは未書込
            byte[] raw = BuildRawRing(written, seq: 6);

            var target = new LogEntry[4];
            using var ms = new MemoryStream(raw);
            using var r = new BinaryReader(ms);
            Carrier.Persistence.Serializer.ReadLogRing(r, target, out long seq);

            Assert.Equal(6, seq);
            var byNewness = new int[4];
            for (int k = 1; k <= 4; k++) byNewness[k - 1] = target[(int)((seq - k) % target.Length)].Kind;
            Assert.Equal(new[] { 6, 5, 4, 3 }, byNewness);
        }

        [Fact]
        public void ReadLogRing_WrappedOnce_SeqGreaterThanLen_KeepsNewestInOrder()
        {
            // entry 番号（1..13・1 始まり書込順）はスロット (entry-1) % 8 に入る。
            var written = new LogEntry[8];
            written[0] = Mk(100, 9);    // slot0: entry9   （2周目。(9-1)%8=0）
            written[1] = Mk(101, 10);   // slot1: entry10
            written[2] = Mk(102, 11);   // slot2: entry11
            written[3] = Mk(103, 12);   // slot3: entry12
            written[4] = Mk(104, 13);   // slot4: entry13（最新。(13-1)%8=4）
            written[5] = Mk(95, 6);     // slot5: entry6  （1周目の残存。まだ上書きされていない）
            written[6] = Mk(96, 7);     // slot6: entry7
            written[7] = Mk(97, 8);     // slot7: entry8
            byte[] raw = BuildRawRing(written, seq: 13);

            var target = new LogEntry[4];
            using var ms = new MemoryStream(raw);
            using var r = new BinaryReader(ms);
            Carrier.Persistence.Serializer.ReadLogRing(r, target, out long seq);

            Assert.Equal(13, seq);
            var byNewness = new int[4];
            for (int k = 1; k <= 4; k++) byNewness[k - 1] = target[(int)((seq - k) % target.Length)].Kind;
            Assert.Equal(new[] { 13, 12, 11, 10 }, byNewness);
        }

        [Fact]
        public void ReadLogRing_LenIsNegative_Throws()
        {
            using var header = new MemoryStream();
            using (var w = new BinaryWriter(header)) { w.Write(-1); }   // len
            byte[] raw = header.ToArray();

            var target = new LogEntry[4];
            using var ms = new MemoryStream(raw);
            using var r = new BinaryReader(ms);
            Assert.Throws<InvalidDataException>(
                () => Carrier.Persistence.Serializer.ReadLogRing(r, target, out _));
        }

        [Fact]
        public void ReadLogRing_LenExceedsRemainingStreamLength_ThrowsBeforeAllocating()
        {
            using var header = new MemoryStream();
            using (var w = new BinaryWriter(header)) { w.Write(200_000_000); }   // len（巨大・非負）
            byte[] raw = header.ToArray();

            var target = new LogEntry[4];
            using var ms = new MemoryStream(raw);
            using var r = new BinaryReader(ms);
            Assert.Throws<InvalidDataException>(
                () => Carrier.Persistence.Serializer.ReadLogRing(r, target, out _));
        }

        /// <summary>
        /// **1 ティック回して、`TickResult.Events` の記録対象（`EventCatalog.Encode` が真を返す型）が
        /// 全部リング差分に現れること。** 出荷経路の初期世界（`NewGameWorld.Create`）を回し、
        /// 記録対象イベントが 1 件以上出た最初のティックで、そのティックが `EventLog` に足した件数・
        /// 順序・`Kind` を検査する。
        /// </summary>
        [Fact]
        public void OneTick_EncodableEvents_AllAppearInTheEventLogRingDelta()
        {
            WorldState s = Carrier.Core.Economy.NewGameWorld.Create(20260905L, Difficulty.Standard);
            var noCmds = System.Array.Empty<ICommand>();

            int found = 0;
            for (int t = 0; t < 400 && found == 0; t++)
            {
                long seqBefore = s.EventLogSeq;
                Carrier.Core.TickPipeline.TickResult r = Carrier.Core.TickPipeline.Tick.Run(s, noCmds);

                // このティックの `Events` のうち Encode が真を返す型（＝リングへ入るべき型）を、
                // 発行順に取り出す（`WriteEventLog` と同じ順・同じホワイトリスト）。
                var expected = new List<int>();
                foreach (GameEvent e in r.Events)
                    if (EventCatalog.Encode(r.Next, e, out LogEntry le)) expected.Add(le.Kind);

                long added = r.Next.EventLogSeq - seqBefore;
                Assert.Equal(expected.Count, (int)added);   // 記録対象の件数＝リング差分の件数（取りこぼし無し）

                if (expected.Count > 0)
                {
                    found = expected.Count;
                    // 足された k 件が `(seqBefore + k) % Len`（＝書込順）に、発行順の `Kind` で並ぶ。
                    for (int k = 0; k < expected.Count; k++)
                    {
                        int idx = (int)((seqBefore + k) % r.Next.EventLog.Length);
                        Assert.Equal(expected[k], r.Next.EventLog[idx].Kind);
                    }
                    // 記録された各エントリの Tick は当ティック（`T18` の +1 前）である。
                    for (int k = 0; k < expected.Count; k++)
                    {
                        int idx = (int)((seqBefore + k) % r.Next.EventLog.Length);
                        Assert.Equal(s.Tick.Value, r.Next.EventLog[idx].Tick.Value);
                    }
                }
                s = r.Next;
            }
            Assert.True(found > 0, "400 ティック回しても記録対象イベントが 1 件も出なかった（結線が効いていない疑い）");
        }

        /// <summary>
        /// **リング巻き戻し（wraparound）**——コマンドリングを `Dim.CommandLogLen` を超えて埋め、
        /// `Seq > Len`・全スロット非番兵・新しい順が保たれることを検査する。
        /// コマンドは毎ティック `SetAdBudget`（`RevenueBps=150`。範囲内で必ず受理される）を 1 本送る。
        /// </summary>
        [Fact]
        public void CommandLogRing_WrapsAround_KeepsNewestAndSeqCountsTotal()
        {
            WorldState s = Carrier.Core.Economy.NewGameWorld.Create(20260905L, Difficulty.Standard);
            var player = new EntityId(1);
            int ticks = Dim.CommandLogLen + 8;
            for (int t = 0; t < ticks; t++)
            {
                var cmds = new ICommand[] { new SetAdBudget(player, 150) };
                s = Carrier.Core.TickPipeline.Tick.Run(s, cmds).Next;
            }

            // `Seq` は累計件数（リング長を超えて伸びる）。
            Assert.True(s.CommandLogSeq > Dim.CommandLogLen,
                $"CommandLogSeq={s.CommandLogSeq} がリング長 {Dim.CommandLogLen} を超えていない（巻回していない）");
            // 一周したので全スロットが非番兵（`Kind != 0`）。送ったのは `SetAdBudget`（CommandId 4）のみ。
            Assert.All(s.CommandLog, e => Assert.Equal(4, e.Kind));
            // 新しい順が保たれる: 最新（`(Seq-1) % Len`）の Tick ≥ 最古（`Seq % Len`）の Tick。
            int newest = (int)((s.CommandLogSeq - 1) % Dim.CommandLogLen);
            int oldest = (int)(s.CommandLogSeq % Dim.CommandLogLen);
            Assert.True(s.CommandLog[newest].Tick.Value >= s.CommandLog[oldest].Tick.Value,
                $"最新スロット Tick={s.CommandLog[newest].Tick.Value} が最古スロット Tick={s.CommandLog[oldest].Tick.Value} を下回る（順序が壊れている）");
            // 隣接（新しい順）で Tick が単調非増加であること（リングを新しい順に一周たどる）。
            for (int k = 1; k < Dim.CommandLogLen; k++)
            {
                int a = (int)((s.CommandLogSeq - k) % Dim.CommandLogLen);
                int b = (int)((s.CommandLogSeq - k - 1) % Dim.CommandLogLen);
                Assert.True(s.CommandLog[a].Tick.Value >= s.CommandLog[b].Tick.Value,
                    $"新しい順 k={k} で Tick が増加した（{s.CommandLog[a].Tick.Value} < {s.CommandLog[b].Tick.Value}）");
            }
        }

        [Theory]
        [InlineData(0, EventCatalog.VUnit.Money)]   // PlaceCapex: Amount
        [InlineData(1, EventCatalog.VUnit.Money)]   // SetPlanPrice: Price
        [InlineData(2, EventCatalog.VUnit.Bp)]      // SetAdBudget: RevenueBps
        [InlineData(3, EventCatalog.VUnit.Money)]   // DeclareDividend: Amount
        [InlineData(4, EventCatalog.VUnit.Money)]   // TradeGovBond: Amount
        [InlineData(5, EventCatalog.VUnit.Fx)]      // SetWageIndex: Index
        public void DelegationVUnitOf_MatchesTickResolveDelegationExec(int item, EventCatalog.VUnit expected)
        {
            Assert.Equal(expected, EventCatalog.DelegationVUnitOf(item));
        }

        /// <summary>`DelegationVLabelKeyOf`版——`Money`／`None`は空文字列、それ以外は
        /// `CommandVLabelKeyOf`（`4 SetAdBudget`/`5 SetWageIndex`）と同じ語を項目番号から引く。</summary>
        [Theory]
        [InlineData(0, "")]
        [InlineData(1, "")]
        [InlineData(2, "v.rate")]
        [InlineData(3, "")]
        [InlineData(4, "")]
        [InlineData(5, "v.wageindex")]
        public void DelegationVLabelKeyOf_MatchesCommandVLabelKeyOfForNonMoneyItems(int item, string expected)
        {
            Assert.Equal(expected, EventCatalog.DelegationVLabelKeyOf(item));
        }
    }
}
