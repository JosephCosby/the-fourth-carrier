using System;
using System.IO;
using Carrier.Core.Economy;
using Carrier.Core.Model;
using Carrier.Persistence;
using Xunit;

namespace Carrier.Tests
{
    /// <summary>
    /// FR-937（セーブ書込中の強制終了に対するアトミック性。100 試行で破損ゼロ）の常設検査。
    ///
    /// **経緯**: `docs/60-test-plan.md`§2.9 は本要件を❌（専用テスト未発見）としていたが、
    /// `SaveFile.WriteAtomic` には元々テスト用フック `crashAfterTmpWrite` が存在した
    /// （`.tmp` 書込直後に例外を投げ、本番プロセスの強制終了をプロセス内で模擬する）。
    /// このフックを使った検査は `src/Carrier.Harness`（`ProbeP6.Run`。`p6` コマンド）に
    /// 実装済みだったが、xUnit の悉皆走査（grep）では発見できない場所に置かれていたうえ、
    /// 状態生成に Phase 4 以前の M1 骨格検証専用ダミー（`Carrier.Harness.WorldInit.Create`。
    /// 正規のオークション開催手続きを経ずロットを直接注入する）を使っており、本番の正規初期化
    /// （`Carrier.Core.Economy.NewGameWorld.Create`）とは異なる状態で `CHK-01` 恒等式違反に
    /// より実行できなかった。本テストは検査ロジック（P-6②）のみを移植し、状態生成は本番相当の
    /// `NewGameWorld.Create` に置き換える。
    /// </summary>
    public sealed class FR937SaveAtomicityTests
    {
        [Fact]
        public void WriteAtomic_InterruptedAfterTmpWrite_100Times_ExistingSaveNeverCorrupted()
        {
            WorldState good = NewGameWorld.Create(20260829L, Difficulty.Standard);
            byte[] goodBytes = SaveFile.Encode(good);
            byte[] goodCanonical = Serializer.ToCanonicalBytes(good);

            string dir = Path.Combine(Path.GetTempPath(), "carrier-fr937-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            string path = Path.Combine(dir, "slot1.sav");
            try
            {
                SaveFile.WriteAtomic(path, goodBytes);

                int corrupted = 0;
                for (int i = 0; i < 100; i++)
                {
                    WorldState other = NewGameWorld.Create(90000L + i, Difficulty.Standard);
                    try
                    {
                        SaveFile.WriteAtomic(path, SaveFile.Encode(other), crashAfterTmpWrite: true);
                    }
                    catch (IOException)
                    {
                        // 書込中断の模擬（.tmp 書込直後の強制終了）。期待される例外。
                    }

                    byte[] onDisk = File.ReadAllBytes(path);
                    SaveFile.DecodeResult d = SaveFile.Decode(onDisk);
                    bool healthy = d.State is not null && d.ChecksumOk
                        && ByteEquals(goodCanonical, Serializer.ToCanonicalBytes(d.State));
                    if (!healthy) corrupted++;
                }

                Assert.Equal(0, corrupted);
            }
            finally
            {
                try { Directory.Delete(dir, recursive: true); } catch { /* ベストエフォート */ }
            }
        }

        private static bool ByteEquals(byte[] a, byte[] b)
        {
            if (a.Length != b.Length) return false;
            for (int i = 0; i < a.Length; i++) if (a[i] != b[i]) return false;
            return true;
        }
    }
}
