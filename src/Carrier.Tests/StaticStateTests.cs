using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Carrier.Core.Commands;
using Carrier.Core.Model;
using Carrier.Core.TickPipeline;
using Carrier.Verification;
using Xunit;

namespace Carrier.Tests
{
    public class StaticStateTests
    {
        private static string CorePath => typeof(WorldState).Assembly.Location;
        private static string VerificationPath => typeof(Verify).Assembly.Location;
        private static string TestsPath => typeof(StaticStateTests).Assembly.Location;

        private static readonly string[] CoreAndVerificationPrefixes =
            { "Carrier.Core.", "Carrier.Verification." };

        // ══════════════════════════════════════════════════════════════════════
        //  S1 — 可変の静的フィールドの台帳（増えたら赤）
        // ══════════════════════════════════════════════════════════════════════

        /// <summary>
        /// **`Carrier.Core`／`Carrier.Verification` に許した可変の静的フィールドの全数。**
        ///
        /// **ここに載っていないものが 1 つでも現れたら赤にする。**
        /// 「後で直す」を許す代わりに、**残っているものが常に画面に出ている**状態にする
        /// （汚染が怖いのは、忘れられることそのものだから）。
        /// </summary>
        private static readonly (string Field, string Why)[] AllowedMutableStatics =
        {
            ("Carrier.Core.TickPipeline.Tick::_defaultVerificationHook",
             "合成ルートが起動時に一度だけ据える既定フック。private・下ろす口なし・"
             + "書込は InstallDefaultVerificationHook のみ（S2 が機械的に保証）。"
             + "∴ 実行の途中で観測値が変わりえず、順序依存を作らない"),
            ("Carrier.Core.Politics.AuctionCalendar::MeasureFixedCycle",
             "測定台だけが立てる [ThreadStatic] の旗（不定期化の前後の比べ・answer-v8 の K2）。本番のコードは書かない・スレッドごとなので試験の間で漏れない"),

        };

        /// <summary>S1: 可変の静的フィールドは台帳に載っているものだけ。</summary>
        [Fact]
        public void S1_CoreAndVerification_HaveNoUnregisteredMutableStatics()
        {
            var found = new List<string>();
            found.AddRange(IlScanner.FindMutableStaticFields(CorePath));
            found.AddRange(IlScanner.FindMutableStaticFields(VerificationPath));

            var allowed = AllowedMutableStatics.Select(a => a.Field).ToHashSet(StringComparer.Ordinal);
            string[] unregistered = found.Where(f => !allowed.Contains(f)).ToArray();

            Assert.True(unregistered.Length == 0,
                "台帳に無い可変の静的フィールドが増えている（テスト間の状態汚染の材料）:\n  "
                + string.Join("\n  ", unregistered)
                + "\n→ TickCtx か明示的な引数で運ぶこと。据え置くなら "
                + "StaticStateTests.AllowedMutableStatics に理由つきで載せること");

            // 台帳の側も腐らせない: 直ったものが載りっぱなしなら赤にする
            string[] stale = allowed.Where(a => !found.Contains(a)).ToArray();
            Assert.True(stale.Length == 0,
                "台帳に載っているが実在しない（是正済み。台帳から外すこと）:\n  " + string.Join("\n  ", stale));
        }

        // ══════════════════════════════════════════════════════════════════════
        //  S2 — 既定フックへ素手で代入する経路を禁じる
        // ══════════════════════════════════════════════════════════════════════

        /// <summary>
        /// S2: `Tick::_defaultVerificationHook` を書くのは
        /// `Tick.InstallDefaultVerificationHook` **ただ 1 つ**。
        ///
        /// **これが「据えたまま去る」を構文の位置で不可能にする。**
        /// `private` なので他アセンブリからは触れず、`Carrier.Core` 内の新しい代入だけが危険 ——
        /// そこを IL で押さえる。
        /// </summary>
        [Fact]
        public void S2_OnlyTheCompositionRootWritesTheDefaultHook()
        {
            List<string> writes = IlScanner.FindStaticFieldWrites(
                CorePath, new[] { "Carrier.Core.TickPipeline.Tick" });

            string[] hookWrites = writes
                .Where(w => w.StartsWith("Carrier.Core.TickPipeline.Tick::_defaultVerificationHook",
                                         StringComparison.Ordinal))
                .ToArray();

            Assert.Equal(
                new[] { "Carrier.Core.TickPipeline.Tick::_defaultVerificationHook "
                        + "<- Carrier.Core.TickPipeline.Tick.InstallDefaultVerificationHook" },
                hookWrites);
        }

        /// <summary>
        /// S2 の続き: **`Tick` に「外から書ける」検証フックの口が無い**こと。
        /// `public static` の可変フィールドや setter つきプロパティが復活したら赤。
        /// </summary>
        [Fact]
        public void S2_Tick_ExposesNoWritableStaticHook()
        {
            FieldInfo[] fields = typeof(Tick)
                .GetFields(BindingFlags.Public | BindingFlags.Static)
                .Where(f => !f.IsInitOnly && !f.IsLiteral).ToArray();
            Assert.True(fields.Length == 0,
                "Tick に public な可変静的フィールドがある: "
                + string.Join(", ", fields.Select(f => f.Name)));

            PropertyInfo[] setters = typeof(Tick)
                .GetProperties(BindingFlags.Public | BindingFlags.Static)
                .Where(p => p.SetMethod is not null).ToArray();
            Assert.True(setters.Length == 0,
                "Tick に public な静的 setter がある: " + string.Join(", ", setters.Select(p => p.Name)));

            // フックの実体は ctx 側にあり、書けるのはインスタンスだけ
            Assert.NotNull(typeof(TickCtx).GetField("VerificationHook",
                BindingFlags.Public | BindingFlags.Instance));
        }

        // ══════════════════════════════════════════════════════════════════════
        //  S3 — テストがコア側の静的状態を書き換えていない
        // ══════════════════════════════════════════════════════════════════════

        /// <summary>
        /// **テストアセンブリが `Core`／`Verification` の静的フィールドへ書いている箇所の全数。**
        /// 載っていない書込が現れたら赤。
        /// </summary>
        private static readonly string[] AllowedTestSideStaticWrites =
        {
        };

        /// <summary>
        /// S3: テストはコア側の静的状態を素手で書かない。
        ///
        /// **見本（`PoisonProbe`）の除外は置いていない。**
        /// 見本は自分のフィールドしか書かないため、そもそもこの判定集合に入らない
        /// （`PositiveControl_StaticWriteScannerActuallyFires` が陰性側で確認している）。
        /// ∴ 誰かが見本を Core／Verification のフィールドへ向け直したら、
        /// **S3 は正しく赤になる。**除外を残すとそれを見逃す。
        /// </summary>
        [Fact]
        public void S3_TestsDoNotMutateCoreOrVerificationStatics()
        {
            string[] writes = IlScanner
                .FindStaticFieldWrites(TestsPath, CoreAndVerificationPrefixes)
                .ToArray();

            string[] unregistered = writes
                .Where(w => !AllowedTestSideStaticWrites.Contains(w, StringComparer.Ordinal))
                .ToArray();

            Assert.True(unregistered.Length == 0,
                "テストが Core／Verification の静的状態を書き換えている（他テストを汚す）:\n  "
                + string.Join("\n  ", unregistered)
                + "\n→ TickCtx.VerificationHook か Tick.Run(s, cmds, hook) を使うこと");

            // **台帳を腐らせない**（＝ 走査が空を返しても緑になる状態を作らない）。
            // 許可した書込が実在しなくなったら台帳から外す。
            string[] stale = AllowedTestSideStaticWrites
                .Where(a => !writes.Contains(a, StringComparer.Ordinal)).ToArray();
            Assert.True(stale.Length == 0,
                "許可台帳に載っているが実在しない書込（是正済み。台帳から外すこと）:\n  "
                + string.Join("\n  ", stale));
        }

        // ══════════════════════════════════════════════════════════════════════
        //  S4 — 据え置いた共有状態（TI-2）に触れる者を非並列コレクションへ閉じる
        // ══════════════════════════════════════════════════════════════════════

        /// <summary>
        /// **意図的な違反の見本。実行されることは無い**（走査の対象になるためだけに存在する）。
        /// これが検出されなくなったら S1〜S3 は**空振りの検査**に成り下がっている。
        /// </summary>
        internal static class PoisonProbe
        {
            /// <summary>S1 の見本: 可変の静的フィールド。</summary>
            internal static int Poison;

            internal static void WritesAStaticField() => Poison = 1;
        }

        /// <summary>★陽性対照★ 可変静的フィールドの走査が実際に見つけること。</summary>
        [Fact]
        public void PositiveControl_MutableStaticScannerActuallyFires()
        {
            List<string> found = IlScanner.FindMutableStaticFields(TestsPath);
            Assert.Contains(found, f => f.EndsWith("PoisonProbe::Poison", StringComparison.Ordinal));

            // 陰性側: `static readonly`／`const` を可変と誤認しない（常に赤い検査ではない）
            Assert.DoesNotContain(found, f => f.EndsWith("::AllowedTestSideStaticWrites", StringComparison.Ordinal));
            Assert.DoesNotContain(IlScanner.FindMutableStaticFields(VerificationPath),
                                  f => f.EndsWith("Verify::Hook", StringComparison.Ordinal));
        }

        /// <summary>
        /// ★陽性対照★ 静的フィールドへの書込の走査が実際に見つけること。
        /// **見本は `Carrier.Tests` 内で閉じており、他担当のフィールドに依存しない。**
        /// </summary>
        [Fact]
        public void PositiveControl_StaticWriteScannerActuallyFires()
        {
            // 陽性: 見本の `stsfld` を確かに拾う
            List<string> own = IlScanner.FindStaticFieldWrites(
                TestsPath, new[] { "Carrier.Tests.StaticStateTests" });
            Assert.Contains(own, w => w ==
                "Carrier.Tests.StaticStateTests/PoisonProbe::Poison "
                + "<- Carrier.Tests.StaticStateTests/PoisonProbe.WritesAStaticField");

            // 陰性: 接頭辞での絞り込みが効いている（＝「何でも拾う」壊れた走査ではない）。
            //       見本は Core／Verification のフィールドを書いていないので、S3 の判定集合に現れない。
            List<string> foreign = IlScanner.FindStaticFieldWrites(TestsPath, CoreAndVerificationPrefixes);
            Assert.DoesNotContain(foreign, w => w.Contains(nameof(PoisonProbe), StringComparison.Ordinal));

            // 陰性: 絞り込み無しなら当然拾える（絞り込みが「たまたま空」なのではない）
            Assert.Contains(IlScanner.FindStaticFieldWrites(TestsPath),
                            w => w.Contains(nameof(PoisonProbe), StringComparison.Ordinal));
        }

        // ══════════════════════════════════════════════════════════════════════
        //  沈黙検出 —— 「常設検査が本当に効いている」ことを毎回確かめる
        // ══════════════════════════════════════════════════════════════════════

        private static WorldState DirtyWorld()
        {
            WorldState s = M3AuctionFixture.Create();
            License stale = s.Licenses[0];
            stale.Status = LicenseStatus.Expired;   // REG-LIC L1 の陽性対照（重複行は DEC-075 で合法）
            s.Licenses[0] = stale;
            return s;
        }

        /// <summary>
        /// ★陽性対照★ **`Tick.Run` は既定で本番の検査つきに回る。**
        ///
        /// **この 1 本が「全数緑」の意味を決める。**赤にならないなら、
        /// 584 本の緑は「検査が沈黙したまま通った」かもしれない、という状態に戻っている。
        /// </summary>
        [Fact]
        public void PositiveControl_TickRun_VerifiesByDefault_RegardlessOfTestOrder()
        {
            WorldState s = DirtyWorld();
            var ex = Assert.Throws<InvariantViolationException>(
                () => Tick.Run(s, Array.Empty<ICommand>()));
            Assert.Contains(ex.Result.Violations, v => v.Id == "REG-LIC");
        }

        /// <summary>
        /// ★陰性対照★ 検査を止めたいときの**唯一の正しい口**（明示的な引数）。
        /// 上の対照の赤が「検査が発報したから」であって
        /// 「世界が壊れていて別の理由で落ちたから」ではないことを示す。
        /// **グローバルは 1 バイトも動かない。**
        /// </summary>
        [Fact]
        public void NegativeControl_ExplicitNullHook_SkipsVerification_WithoutTouchingGlobals()
        {
            Action<TickCtx>? before = Tick.DefaultVerificationHook;

            WorldState s = DirtyWorld();
            TickResult r = Tick.Run(s, Array.Empty<ICommand>(), verificationHook: null);
            Assert.NotNull(r.Next);

            Assert.Same(before, Tick.DefaultVerificationHook);   // 既定は動いていない
        }

        [Fact]
        public void Isolation_TwoContexts_DoNotShareTheHook()
        {
            Action<TickCtx>? installed = Tick.DefaultVerificationHook;
            Assert.NotNull(installed);

            TickCtx quiet = NewCtx(DirtyWorld(), null);
            TickCtx loud = NewCtx(DirtyWorld(), installed);

            Tick.T0_ValidateCommands(quiet);
            Tick.T0_ValidateCommands(loud);

            Tick.T18_Verify(quiet);                                        // 沈黙する
            Assert.Throws<InvariantViolationException>(() => Tick.T18_Verify(loud));   // 落ちる
        }

        private static TickCtx NewCtx(WorldState s, Action<TickCtx>? hook) => new TickCtx
        {
            S = s,
            Buf = new Carrier.Core.Ledger.LedgerBuffer(),
            Ev = new EventBuffer(),
            Commands = Array.Empty<ICommand>(),
            VerificationHook = hook,
        };
    }
}
