using System;
using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using Carrier.Core.Model;

namespace Carrier.Persistence
{
    /// <summary>
    /// セーブファイルの実装形。40-01 §6。
    ///   [ヘッダ] magic(4) | formatVersion(2) | schemaVersion(4) | buildId(16)
    ///            | displayFlags(4) | payloadLength(8) | checksum(32)
    ///   [ペイロード] 圧縮されたゲーム状態（integrity_compromised の正本を含む）
    ///   checksum = KeyedHash(固定鍵, ヘッダの checksum 欄を除く全バイト ‖ ペイロード)
    /// </summary>
    public static class SaveFile
    {
        public static readonly byte[] Magic = new byte[] { (byte)'C', (byte)'R', (byte)'R', (byte)'S' };
        public const ushort FormatVersion = 1;

        public const int SchemaVersion = 49;

        public const int MinReadableSchemaVersion = 35;

        /// <summary>
        /// **版ごとの読込後処理**（FR-936 軽量版）。
        ///
        /// ### 規律〔`CP-17` が強制〕
        /// **キー ＝ そのフィールドを導入した版。**`Decode` は `FileSchemaVersion &lt; v &lt;= SchemaVersion`
        /// を満たす版のアクションを昇順に適用する（複数回 soft 追記された場合、間の全版を適用する）。
        /// `[MinReadableSchemaVersion, SchemaVersion]` の**全版に対しキーが存在すること**を
        /// `CP17_PostLoadFixups_CoverExactlyTheReadableVersionRange` が強制する ——
        /// **`RecordedFingerprints`（`CP-14`）と同じ規律**: 版を上げたら、
        /// 中身が no-op でもここへエントリを足すこと。`MinReadableSchemaVersion` に対応する
        /// エントリだけは**据え置きの番人**であり実際に発火しない（`Decode` は
        /// `(FileSchemaVersion, SchemaVersion]` の範囲だけを適用する一方、読める全ファイルは
        /// `FileSchemaVersion >= MinReadableSchemaVersion` を満たすため、この範囲に
        /// `MinReadableSchemaVersion` 自身が入ることは無い）。**それ以外の全キー
        /// （`SchemaVersion` を含む）は、より若い版のファイルを読んだときに実際に発火する。**
        /// </summary>
        public static readonly System.Collections.Generic.Dictionary<int, Action<WorldState>> PostLoadFixups =
            new System.Collections.Generic.Dictionary<int, Action<WorldState>>
            {
                [35] = s => { },
                [36] = s => { },
                [37] = s => { },
                // #138 award が無いセーブは、次に閉じる期から積み上げを始める（その年度は年の途中からの値で判定する）
                [38] = s => { },
                // 着任・研修中・声の返事の行が無いセーブは、どれも無い状態で読む
                [39] = s => { },
                // 中途の課長採用（型 21）の規程が無い旧版のセーブへ、初期規程の行を足す（無いと経路が解決できず起案が止まる）。候補の表・役員 Id の表は行なしで読む
                [40] = s => { if (s.GovernanceMode == GovernanceMode.Ringi && s.Governance != null) Carrier.Core.Governance.GovernanceBootstrap.EnsureAuthorityRules(s.Governance); },
                // 年次表彰の売上の年（#144）が無いセーブは、年の無い状態で読む（年内の期の数が 0 なので、読んだ年度は比べる元にしない）。
                // 判定の記録は、廃止した賞と、意味の変わった AW-02（加入者→売上）・AW-03（閾値→1 位）を落とす（三面に古い値を新しい文で出さない）
                [41] = s =>
                {
                    s.Award?.Records.RemoveAll(r => r.AwardId == Carrier.Core.Governance.Awards.Growth || r.AwardId == Carrier.Core.Governance.Awards.Quality
                        || System.Array.IndexOf(Carrier.Core.Governance.Awards.Judged, r.AwardId) < 0);
                },
                // 版 42: #143 misconduct が無いセーブは null（裏の手を使っていない世界）で読む
                [42] = s => { },
                // 版 43: #147 misconduct_hands（手の表の変種・部下の出来事）が無いセーブは、手を全部元の手として読む
                [43] = s => { },
                // 版 44: #148 founded_tick（創業から始めた対局の創業のティック）が無いセーブは IPO 直前の始まり（-1）として読む
                [44] = s => { },
                // 版 45: #149 bidder_suspended_until（入札資格停止）が無いセーブは、どの社も停止なし（0）で読む
                [45] = s => { },
                // 版 46: #150 late_entrant_gen（後発事業者枠の適格を告知で固めた世代）が無いセーブは、枠なし（-1）で読む
                [46] = s => { },
                // 版 47: #151 share_lead_streak（FR-113 の首位の連続）が無いセーブは 0 で読む
                [47] = s => { },
                // 版 48: #152 second_chance（AUC-17f の世代の印と予告中）が無いセーブは、今の世代以下の全世代を最初の競りを済ませたものとして読む（読み込みで 17f が突然開かない）。予告なし。免許の開局の段（段 0）の未達の目標は開局の率で読む（開局の段を足す前は全国の率 25/35/45%）
                [48] = s => { Carrier.Core.Law.LicenseRules.RebaseOpeningTargets(s); if (s.FoundedTick >= 0) s.SecondChance.SeenGenMask = Carrier.Core.Politics.AuctionSecondChance.SeenThrough(s.CurrentGen); },
                // 版 49: #153 regime_waits（政権待ちの印と回した事）が無いセーブは、印なしの空のリストで読む
                [49] = s => { },
            };

        private const int SchemaVersionOffset = 4 + 2;
        public const int HeaderSize = 4 + 2 + 4 + 16 + 4 + 8 + 32;   // 70
        private const int ChecksumOffset = 4 + 2 + 4 + 16 + 4 + 8;   // 38

        /// <summary>固定鍵。改変検知（FR-934）用であり秘匿目的ではない。</summary>
        private static readonly byte[] FixedKey = new byte[]
        {
            0x43,0x61,0x72,0x72,0x69,0x65,0x72,0x49, 0x6E,0x63,0x53,0x61,0x76,0x65,0x4B,0x31,
            0x51,0x33,0x32,0x2E,0x33,0x32,0x2D,0x48, 0x4D,0x41,0x43,0x2D,0x32,0x30,0x32,0x36,
        };

        private static readonly byte[] BuildId = new byte[16]
        { 0x4D,0x31,0x2D,0x50,0x52,0x4F,0x42,0x45, 0x2D,0x30,0x30,0x30,0x30,0x30,0x30,0x31 };

        public static byte[] Encode(WorldState s)
        {
            byte[] canonical = Serializer.ToCanonicalBytes(s);
            byte[] payload = Compress(canonical);

            var buf = new byte[HeaderSize + payload.Length];
            int o = 0;
            Buffer.BlockCopy(Magic, 0, buf, o, 4); o += 4;
            BitConverter.GetBytes(FormatVersion).CopyTo(buf, o); o += 2;
            BitConverter.GetBytes(SchemaVersion).CopyTo(buf, o); o += 4;
            Buffer.BlockCopy(BuildId, 0, buf, o, 16); o += 16;
            // displayFlags はヘッダの非権威的複製。正本はペイロード内（40-01 §6）
            BitConverter.GetBytes(s.IntegrityCompromised ? 1 : 0).CopyTo(buf, o); o += 4;
            BitConverter.GetBytes((long)payload.Length).CopyTo(buf, o); o += 8;
            // checksum 欄（32）は後で埋める
            o += 32;
            Buffer.BlockCopy(payload, 0, buf, o, payload.Length);

            byte[] mac = ComputeMac(buf);
            Buffer.BlockCopy(mac, 0, buf, ChecksumOffset, 32);
            return buf;
        }

        /// <summary>checksum 欄を除く全バイト ‖ ペイロード に対するキー付きハッシュ。</summary>
        private static byte[] ComputeMac(byte[] file)
        {
            using var h = new HMACSHA256(FixedKey);
            h.TransformBlock(file, 0, ChecksumOffset, null, 0);                       // ヘッダ前半
            int tail = HeaderSize;                                                    // checksum 欄を飛ばす
            h.TransformFinalBlock(file, tail, file.Length - tail);                    // ペイロード
            return h.Hash!;
        }

        public sealed class DecodeResult
        {
            public WorldState? State;
            public bool ChecksumOk;
            public bool IntegrityCompromisedHeader;
            public string? Error;

            public bool SchemaMismatch;
            public int FileSchemaVersion;
            public int ExpectedSchemaVersion = SchemaVersion;
            /// <summary>診断用。この値を下回る版は hard な変更を跨いでいるため拒否される。</summary>
            public int MinReadableSchemaVersion = SaveFile.MinReadableSchemaVersion;
        }

        /// <summary>1 バイト改変を検知する（FR-934）。検知率 100% を目標とする。</summary>
        public static DecodeResult Decode(byte[] file)
        {
            var res = new DecodeResult();
            if (file.Length < HeaderSize) { res.Error = "ヘッダ長不足"; return res; }
            for (int i = 0; i < 4; i++)
                if (file[i] != Magic[i]) { res.Error = "magic 不一致"; return res; }

            long payloadLen = BitConverter.ToInt64(file, 4 + 2 + 4 + 16 + 4);
            if (payloadLen < 0 || HeaderSize + payloadLen != file.Length)
            { res.Error = "payloadLength 不整合"; res.ChecksumOk = false; return res; }

            byte[] expected = new byte[32];
            Buffer.BlockCopy(file, ChecksumOffset, expected, 0, 32);
            byte[] actual = ComputeMac(file);
            res.ChecksumOk = CryptographicOperations.FixedTimeEquals(expected, actual);
            res.IntegrityCompromisedHeader = BitConverter.ToInt32(file, 4 + 2 + 4 + 16) != 0;
            if (!res.ChecksumOk) { res.Error = "checksum 不一致（改変検知）"; return res; }

            res.FileSchemaVersion = BitConverter.ToInt32(file, SchemaVersionOffset);
            if (res.FileSchemaVersion < MinReadableSchemaVersion || res.FileSchemaVersion > SchemaVersion)
            {
                res.SchemaMismatch = true;
                string readableRange = MinReadableSchemaVersion == SchemaVersion
                    ? $"{SchemaVersion}"
                    : $"{MinReadableSchemaVersion}〜{SchemaVersion}";
                res.Error = $"セーブの版が一致しません（ファイル schemaVersion={res.FileSchemaVersion} ／ "
                          + $"このゲームが読める版={readableRange}）。"
                          + (res.FileSchemaVersion > SchemaVersion
                              ? "より新しい版のゲームで作られたセーブです。"
                              : res.FileSchemaVersion < MinReadableSchemaVersion
                                  ? "より古い版のゲームで作られたセーブです。要素レイアウトが変わった hard 版を跨いでいるため読めません。"
                                  : "より古い版のゲームで作られたセーブです。")
                          + "状態の並びが変わっているため、途中まで読み込むと壊れた値になります。"
                          + "∴ 読み込みを行いません（セーブファイルは変更していません）。"
                          + "旧版セーブの移行は未実装です（Phase 6 の課題・裁定 D2-45 第 3 項）。";
                return res;
            }

            byte[] payload = new byte[payloadLen];
            Buffer.BlockCopy(file, HeaderSize, payload, 0, (int)payloadLen);
            try
            {
                byte[] canonical = Decompress(payload);
                res.State = Serializer.FromCanonicalBytes(canonical);
                // ヘッダとペイロードの不一致時は厳しい側（フラグ立ち）を採る
                if (res.IntegrityCompromisedHeader) res.State.IntegrityCompromised = true;
            }
            catch (Exception e) { res.Error = "ペイロード復号失敗: " + e.Message; return res; }

            if (res.FileSchemaVersion < SchemaVersion)
            {
                for (int v = res.FileSchemaVersion + 1; v <= SchemaVersion; v++)
                {
                    if (PostLoadFixups.TryGetValue(v, out Action<WorldState>? fixup))
                        fixup(res.State!);
                }
            }
            return res;
        }

        private static byte[] Compress(byte[] raw)
        {
            using var ms = new MemoryStream();
            using (var ds = new DeflateStream(ms, CompressionLevel.Optimal, leaveOpen: true))
                ds.Write(raw, 0, raw.Length);
            return ms.ToArray();
        }

        private static byte[] Decompress(byte[] packed)
        {
            using var input = new MemoryStream(packed, writable: false);
            using var ds = new DeflateStream(input, CompressionMode.Decompress);
            using var outMs = new MemoryStream();
            ds.CopyTo(outMs);
            return outMs.ToArray();
        }

        // ── 原子的書込（.tmp → フラッシュ → 置換・.bak 退避）─────────────────
        /// <summary>
        /// 書込中の強制終了でも既存セーブを破損させない（FR-937）。
        /// crashAfterTmpWrite が真なら .tmp 書込直後に中断を模擬して例外を投げる。
        /// </summary>
        public static void WriteAtomic(string path, byte[] content, bool crashAfterTmpWrite = false)
        {
            string tmp = path + ".tmp";
            string bak = path + ".bak";

            using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                fs.Write(content, 0, content.Length);
                fs.Flush(flushToDisk: true);
            }

            if (crashAfterTmpWrite)
                throw new IOException("書込中断の模擬（.tmp 書込直後）");

            if (File.Exists(path))
            {
                // 既存を .bak へ退避してから置換する
                File.Copy(path, bak, overwrite: true);
                File.Replace(tmp, path, null, ignoreMetadataErrors: true);
            }
            else
            {
                File.Move(tmp, path);
            }
        }

        /// <summary>開発ビルドのみの JSON ダンプ（SER-7）。往復不一致時の差分特定に用いる。</summary>
        public static string JsonDump(WorldState s)
        {
            var sb = new System.Text.StringBuilder();
            sb.Append("{\n");
            var fields = Serializer.HandledFields;
            byte[] canonical = Serializer.ToCanonicalBytes(s);
            sb.Append("  \"canonicalLength\": ").Append(canonical.Length).Append(",\n");
            sb.Append("  \"fields\": [\n");
            for (int i = 0; i < fields.Count; i++)
            {
                sb.Append("    { \"id\": ").Append(fields[i].Id)
                  .Append(", \"name\": \"").Append(fields[i].Name).Append("\" }");
                if (i < fields.Count - 1) sb.Append(',');
                sb.Append('\n');
            }
            sb.Append("  ],\n");
            sb.Append("  \"tick\": ").Append(s.Tick.Value).Append(",\n");
            sb.Append("  \"masterSeed\": ").Append(s.MasterSeed).Append('\n');
            sb.Append("}\n");
            return sb.ToString();
        }
    }
}
