using System;
using System.Reflection;
using Carrier.Core.Law;
using Carrier.Core.Model;
using Carrier.Persistence;
using Xunit;
using Xunit.Abstractions;

namespace Carrier.Tests
{
    public class Ki353SaveFileV18NormalizationTests
    {
        private readonly ITestOutputHelper _o;
        public Ki353SaveFileV18NormalizationTests(ITestOutputHelper o) => _o = o;

        private const int SchemaVersionOffset = 6;    // magic(4) + formatVersion(2)
        private const int ChecksumOffset = 38;         // magic(4)+formatVersion(2)+schemaVersion(4)+buildId(16)+displayFlags(4)+payloadLength(8)

        /// <summary>
        /// `SaveFile.ComputeMac` はテスト対象では private——リフレクションで直接呼ぶ
        /// （`FixedKey` を複製せず、実装と同じ MAC を再計算するため）。
        /// </summary>
        private static byte[] ComputeMac(byte[] file)
        {
            MethodInfo mi = typeof(SaveFile).GetMethod("ComputeMac", BindingFlags.NonPublic | BindingFlags.Static)!;
            return (byte[])mi.Invoke(null, new object[] { file })!;
        }

        /// <summary>ヘッダの `schemaVersion` を書き換えて checksum を再計算する（ペイロードは不変）。</summary>
        private static byte[] RewriteSchemaVersion(byte[] encoded, int version)
        {
            byte[] copy = (byte[])encoded.Clone();
            BitConverter.GetBytes(version).CopyTo(copy, SchemaVersionOffset);
            byte[] mac = ComputeMac(copy);
            Buffer.BlockCopy(mac, 0, copy, ChecksumOffset, 32);
            return copy;
        }

        /// <summary>会社 0（プレイヤー）・マーケット 0 に presence の無い幻の `since` を立てた最小世界。</summary>
        private static WorldState WorldWithPhantomSince()
        {
            WorldState s = WorldState.CreateMinimal(masterSeed: 1);
            s.UsoBreachSince[WorldState.IdxCM(0, 0)] = new TickIndex(5);
            Assert.False(Concentration.IsPresent(s, 0, 0, in PresenceRule.Default), "前提: presence が無い");
            return s;
        }

        [Fact]
        public void SchemaVersionOffset_MatchesHeaderLayout()
        {
            // ヘッダ層の前提（`SaveFile.cs` のヘッダ doc: magic(4)|formatVersion(2)|schemaVersion(4)|...）
            // が崩れていないことを機械で確認する——`EquityIssueCountTests` も同じオフセット 6 に依存する。
            byte[] encoded = SaveFile.Encode(WorldState.CreateMinimal(masterSeed: 1));
            Assert.Equal(SaveFile.SchemaVersion, BitConverter.ToInt32(encoded, SchemaVersionOffset));
        }

        /// <summary>★spawn 条件 (d) 後段★ v18 として保存された正当な粘着はロードしても消えない。</summary>
        [Fact]
        public void CurrentV18Save_StickySinceWithoutPresence_SurvivesReload()
        {
            WorldState s = WorldWithPhantomSince();   // 同じ「presence 無し・since≠0」局面
            byte[] v18 = SaveFile.Encode(s);           // ★書き換えない——現行版のまま保存

            SaveFile.DecodeResult r = SaveFile.Decode(v18);
            Assert.True(r.ChecksumOk);
            Assert.False(r.SchemaMismatch);
            Assert.NotNull(r.State);

            _o.WriteLine($"[KI-353 (d) 実測] v18ロード後 since={r.State!.UsoBreachSince[WorldState.IdxCM(0, 0)].Value}"
                       + "（正規化されずに残るはず——版18は自版なのでfixupが発火しない）");
            Assert.Equal(5, r.State!.UsoBreachSince[WorldState.IdxCM(0, 0)].Value);
        }

        /// <summary>現行版より古い版（18）のファイルは読まずに SchemaMismatch で拒否する（KI-585xw）。</summary>
        [Fact]
        public void SaveBelowMinReadable_IsRejectedAsSchemaMismatch()
        {
            byte[] v18 = RewriteSchemaVersion(SaveFile.Encode(WorldState.CreateMinimal(masterSeed: 1)), SaveFile.MinReadableSchemaVersion - 1);

            SaveFile.DecodeResult r = SaveFile.Decode(v18);

            Assert.True(r.ChecksumOk, "自前で再署名したフィクスチャが改変扱いされた");
            Assert.True(r.SchemaMismatch);
            Assert.Equal(SaveFile.MinReadableSchemaVersion - 1, r.FileSchemaVersion);
            Assert.Null(r.State);
        }
    }
}
