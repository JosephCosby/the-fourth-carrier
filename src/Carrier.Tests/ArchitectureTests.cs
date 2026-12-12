using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Carrier.Core.Model;
using NetArchTest.Rules;
using Xunit;

namespace Carrier.Tests
{
    /// <summary>
    /// C10 アセンブリ境界 R-1〜R-4（34 §4.1）。P-1 測る③ に対応。
    /// NetArchTest ＋ 参照アセンブリの直接走査の二本立てで検査する。
    /// </summary>
    public class ArchitectureTests
    {
        private static Assembly Core => typeof(Carrier.Core.Model.WorldState).Assembly;
        private static Assembly Verification => typeof(Carrier.Verification.Verify).Assembly;
        private static Assembly Persistence => typeof(Carrier.Persistence.Serializer).Assembly;

        /// <summary>
        /// R-1: Carrier.Core は Godot／Avalonia／System.Windows／System.Drawing／
        /// ファイル I/O／ネットワークを参照しない。
        /// </summary>
        [Fact]
        public void R1_Core_DoesNotReferenceShellOrIo()
        {
            string[] forbiddenAsm = { "GodotSharp", "Godot", "Avalonia", "System.Windows.Forms",
                                      "System.Drawing", "PresentationCore", "WindowsBase" };
            var refs = Core.GetReferencedAssemblies().Select(a => a.Name!).ToArray();
            var hits = refs.Where(r => forbiddenAsm.Any(f =>
                r.Equals(f, StringComparison.OrdinalIgnoreCase) ||
                r.StartsWith(f + ".", StringComparison.OrdinalIgnoreCase))).ToArray();
            Assert.True(hits.Length == 0,
                "R-1 違反: Carrier.Core が " + string.Join(", ", hits) + " を参照している");

            // ファイル I/O・ネットワークの型使用（IL 走査）
            var violations = IlScanner.FindForbiddenTypeUsages(Core.Location, new[]
            {
                "System.IO.File", "System.IO.FileStream", "System.IO.Directory",
                "System.Net.Http.HttpClient", "System.Net.Sockets.Socket",
            });
            Assert.True(violations.Count == 0,
                "R-1 違反（I/O）: " + string.Join("; ", violations));
        }

        /// <summary>R-1: NetArchTest による同等の検査（docs/50 §2.1 が名指しする手段）。</summary>
        [Fact]
        public void R1_Core_NetArchTest_NoShellDependency()
        {
            var result = Types.InAssembly(Core)
                .Should()
                .NotHaveDependencyOnAny("Godot", "GodotSharp", "Avalonia",
                                        "System.Windows", "System.Drawing")
                .GetResult();
            Assert.True(result.IsSuccessful,
                "R-1 違反（NetArchTest）: " +
                string.Join(", ", result.FailingTypeNames ?? new List<string>()));
        }

        [Fact]
        public void R4_Verification_IsEnabledInRelease()
        {
            Action<Carrier.Core.TickPipeline.TickCtx>? installed =
                Carrier.Core.TickPipeline.Tick.DefaultVerificationHook;

            Assert.NotNull(installed);
            Assert.Same(Carrier.Verification.Verify.Hook, installed);

            // 冪等: 何度呼んでも同じ実体のままで、例外にもならない（構成に依存しない自己申告）
            Carrier.Verification.Verify.Install();
            Carrier.Verification.Verify.Install();
            Assert.Same(installed, Carrier.Core.TickPipeline.Tick.DefaultVerificationHook);
        }

        /// <summary>Carrier.Verification・Carrier.Persistence もシェルに依存しない。</summary>
        [Fact]
        public void R1_VerificationAndPersistence_DoNotReferenceShell()
        {
            foreach (Assembly a in new[] { Verification, Persistence })
            {
                var refs = a.GetReferencedAssemblies().Select(x => x.Name!).ToArray();
                Assert.DoesNotContain(refs, r =>
                    r.StartsWith("Godot", StringComparison.OrdinalIgnoreCase) ||
                    r.StartsWith("Avalonia", StringComparison.OrdinalIgnoreCase));
            }
        }

        /// <summary>I-7e: 個人資産・株主・労働組合のエンティティが型として存在しない。</summary>
        [Fact]
        public void I7e_NoForbiddenEntityTypes()
        {
            string[] forbidden = { "Shareholder", "LaborUnion", "Union", "PersonalWealth",
                                   "PersonalAsset", "Individual" };
            var hits = Core.GetTypes()
                .Where(t => forbidden.Any(f => t.Name.Equals(f, StringComparison.OrdinalIgnoreCase)))
                .Select(t => t.FullName!).ToArray();
            Assert.True(hits.Length == 0, "I-7e 違反: " + string.Join(", ", hits));
        }

        /// <summary>
        /// 40-01 §5.1: ICommand の実装は 29 種に限る（閉集合）。
        /// §7.4 が列挙する操作は型を作らない。
        /// </summary>
        [Fact]
        public void CommandSet_IsClosed_32()
        {
            var cmds = Core.GetTypes()
                .Where(t => typeof(Carrier.Core.Commands.ICommand).IsAssignableFrom(t)
                            && t != typeof(Carrier.Core.Commands.ICommand))
                .ToArray();
            // C-29 PayOrganizationCost（人事の稟議の費用・ringi-spec §12.1）・C-30 PostMisconductRevenue・C-31 PayMisconductPenalty・C-32 PostMisconductSaving（裏の手・misconduct.md §10）を足して 32
            Assert.Equal(32, cmds.Length);

            // 禁止操作の型が存在しないこと（FR-806 ほか）
            string[] forbiddenOps = { "ShortSell", "Subsidiary", "ResellTreasury", "Delist", "VoluntaryDelist" };
            var hits = cmds.Where(t => forbiddenOps.Any(f =>
                t.Name.Contains(f, StringComparison.OrdinalIgnoreCase))).ToArray();
            Assert.True(hits.Length == 0, "禁止操作の型が存在する: " + string.Join(", ", hits.Select(t => t.Name)));
        }

        /// <summary>
        /// C10 の一部: `[Derived]` は `[GameState]` の中に持てない
        /// （data/types-ids §2.1 の標識表・アーキテクチャテスト）。
        /// </summary>
        [Fact]
        public void C10_NoDerivedFieldInsideGameState()
        {
            var bad = typeof(WorldState).GetFields(BindingFlags.Public | BindingFlags.Instance)
                .Where(f => f.GetCustomAttribute<DerivedAttribute>() != null)
                .Select(f => f.Name).ToArray();
            Assert.True(bad.Length == 0, "[Derived] が [GameState] の中にある: " + string.Join(", ", bad));
        }

        /// <summary>C10 の一部: `[UiTransient]` は `Carrier.Core` に現れない。</summary>
        [Fact]
        public void C10_NoUiTransientInCore()
        {
            var bad = Core.GetTypes()
                .Where(t => t.GetCustomAttribute<UiTransientAttribute>() != null
                         || t.GetFields(BindingFlags.Public | BindingFlags.Instance)
                             .Any(f => f.GetCustomAttribute<UiTransientAttribute>() != null))
                .Select(t => t.FullName!).ToArray();
            Assert.True(bad.Length == 0, "[UiTransient] が Carrier.Core にある: " + string.Join(", ", bad));
        }

        /// <summary>
        /// C10 の一部（`[NonDisclosure]` 4 経路のうちコア側で判定できる 1 経路）:
        /// `GameEvent` に `[NonDisclosure]` の値を載せない（40-01 §5.4）。
        /// 実績の解除条件は `IWorldStateView`（非開示除外ビュー）のみを入力に取る。
        /// </summary>
        [Fact]
        public void C10_GameEvent_CarriesNoNonDisclosureValue()
        {
            var eventTypes = Core.GetTypes()
                .Where(t => typeof(Carrier.Core.Commands.GameEvent).IsAssignableFrom(t)).ToArray();
            Assert.NotEmpty(eventTypes);
            var bad = new List<string>();
            foreach (Type t in eventTypes)
            {
                foreach (var m in t.GetMembers(BindingFlags.Public | BindingFlags.Instance))
                    if (m.GetCustomAttribute<NonDisclosureAttribute>() != null)
                        bad.Add($"{t.Name}.{m.Name}");
                // 非開示標識の付いた型を値として持っていないこと
                foreach (var p in t.GetProperties(BindingFlags.Public | BindingFlags.Instance))
                    if (p.PropertyType.GetCustomAttribute<NonDisclosureAttribute>() != null)
                        bad.Add($"{t.Name}.{p.Name} : {p.PropertyType.Name}");
            }
            Assert.True(bad.Count == 0, "GameEvent に [NonDisclosure] の値が載っている: " + string.Join(", ", bad));
        }

        /// <summary>Phase は int への暗黙変換を持たない（[NotForDisplay] の型追跡②）。</summary>
        [Fact]
        public void Phase_HasNoImplicitIntConversion()
        {
            var ops = typeof(Phase).GetMethods(BindingFlags.Public | BindingFlags.Static)
                .Where(m => m.Name == "op_Implicit").ToArray();
            Assert.Empty(ops);
            Assert.NotNull(typeof(Phase).GetCustomAttribute<NotForDisplayAttribute>());
        }
    }
}
