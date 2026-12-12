using System;
using System.Collections.Generic;
using System.Reflection;
using Carrier.Core.Model;
using Carrier.Core.Rng;
using Xunit;

namespace Carrier.Tests
{
    /// <summary>
    /// C9 禁止 API 検査（contracts/rounding-determinism §1.8・34 §5.6）。
    /// Carrier.Core および Carrier.Verification が対象。
    /// </summary>
    public class ForbiddenApiTests
    {
        private static string CoreDll => typeof(WorldState).Assembly.Location;
        private static string VerificationDll => typeof(Carrier.Verification.Verify).Assembly.Location;

        [Fact]
        public void C9_NoFloatingPointTypes_InCore()
        {
            string[] banned = { "System.Double", "System.Single", "System.Decimal" };
            var hits = IlScanner.FindForbiddenTypeInSignatures(CoreDll, banned);
            Assert.True(hits.Count == 0, "C9 違反（浮動小数点）: " + string.Join("; ", hits));
        }

        [Fact]
        public void C9_NoFloatingPointTypes_InVerification()
        {
            string[] banned = { "System.Double", "System.Single", "System.Decimal" };
            var hits = IlScanner.FindForbiddenTypeInSignatures(VerificationDll, banned);
            Assert.True(hits.Count == 0, "C9 違反（浮動小数点）: " + string.Join("; ", hits));
        }

        /// <summary>
        /// System.Math／DateTime.Now／Stopwatch／System.Random／Guid.NewGuid／
        /// リフレクション／Parallel・Task が Carrier.Core に現れない。
        /// </summary>
        [Fact]
        public void C9_NoNonDeterministicApis_InCore()
        {
            string[] banned =
            {
                "System.Math",
                "System.Random",
                "System.Diagnostics.Stopwatch",
                "System.Threading.Tasks.Parallel",
                "System.Threading.Tasks.Task",
                "System.Threading.Thread",
                "System.Reflection.MethodInfo",
                "System.Reflection.PropertyInfo",
                "System.Globalization.CultureInfo",
                "System.Net.Http.HttpClient",
            };
            var hits = IlScanner.FindForbiddenTypeUsages(CoreDll, banned);
            Assert.True(hits.Count == 0, "C9 違反: " + string.Join("; ", hits));
        }

        /// <summary>DateTime.Now／UtcNow・Environment.TickCount が現れない（実時間がロジックに入らない）。</summary>
        [Fact]
        public void C9_NoWallClock_InCore()
        {
            var hits = new List<string>();
            hits.AddRange(IlScanner.FindForbiddenTypeUsages(CoreDll, new[] { "System.DateTime", "System.DateTimeOffset" }));
            hits.AddRange(EnvironmentUsesExceptIteratorThreadId(CoreDll));
            Assert.True(hits.Count == 0, "C9 違反（実時間）: " + string.Join("; ", hits));
        }

        // System.Environment の使用。ただし C# の iterator（yield）の状態機械が列挙子の使い回しの判定に読む
        // CurrentManagedThreadId はコンパイラが足す物で、値はロジックに入らないので除く
        private static List<string> EnvironmentUsesExceptIteratorThreadId(string dll)
        {
            var hits = new List<string>();
            using var asm = Mono.Cecil.AssemblyDefinition.ReadAssembly(dll);
            foreach (Mono.Cecil.TypeDefinition type in asm.MainModule.GetTypes())
            foreach (Mono.Cecil.MethodDefinition m in type.Methods)
            {
                if (!m.HasBody) continue;
                bool compilerIterator = type.Name.StartsWith("<", StringComparison.Ordinal) && type.Name.Contains(">d__");
                foreach (Mono.Cecil.Cil.Instruction ins in m.Body.Instructions)
                {
                    if (ins.Operand is not Mono.Cecil.MemberReference mr || mr.DeclaringType?.FullName != "System.Environment") continue;
                    if (compilerIterator && mr.Name == "get_CurrentManagedThreadId") continue;
                    hits.Add($"{type.FullName}.{m.Name} -> System.Environment::{mr.Name}");
                }
            }
            return hits;
        }

        /// <summary>
        /// `string.GetHashCode()` が現れない（.NET では既定でプロセスごとにランダム化される）。
        /// **型としての System.String の使用は許容し、当該メンバの呼び出しのみを禁じる**（規則 A-12）。
        /// </summary>
        [Fact]
        public void C9_NoStringGetHashCode_InCore()
        {
            var hits = IlScanner.FindStringHashCalls(CoreDll);
            Assert.True(hits.Count == 0, "C9 違反（文字列ハッシュ）: " + string.Join("; ", hits));
        }

        /// <summary>
        /// `Dictionary`／`HashSet` の**列挙**が現れない（格納は可・`foreach` による順序依存の集計は不可）。
        /// 列挙順序が保証されないため。集計は配列またはソート済みキーで行う。
        /// `List&lt;T&gt;` の列挙は順序が保証されるため対象外。
        /// </summary>
        [Fact]
        public void C9_NoDictionaryOrHashSetEnumeration_InCore()
        {
            var hits = IlScanner.FindForbiddenMemberCalls(CoreDll, new[]
            {
                ("System.Collections.Generic.Dictionary`2", "GetEnumerator"),
                ("System.Collections.Generic.HashSet`1", "GetEnumerator"),
                ("System.Collections.Generic.SortedDictionary`2", "GetEnumerator"),
            });
            Assert.True(hits.Count == 0, "C9 違反（Dictionary/HashSet 列挙）: " + string.Join("; ", hits));
        }

        /// <summary>`Guid.NewGuid` が現れない（contracts/rng-keys の RNG 以外の乱数源）。</summary>
        [Fact]
        public void C9_NoGuidNewGuid_InCore()
        {
            var hits = IlScanner.FindForbiddenMemberCalls(CoreDll, new[] { ("System.Guid", "NewGuid") });
            Assert.True(hits.Count == 0, "C9 違反（Guid.NewGuid）: " + string.Join("; ", hits));
        }

        /// <summary>★陽性対照★ `string.GetHashCode()` 検査が機能していることの証明。</summary>
        [Fact]
        public void C9_StringHashCheck_DetectsDeliberateViolation()
        {
            var hits = IlScanner.FindStringHashCalls(typeof(ForbiddenApiTests).Assembly.Location);
            Assert.True(hits.Count >= 1, "陽性対照が検出されなかった —— 文字列ハッシュ検査が機能していない");
            Assert.Contains(hits, h => h.Contains(nameof(ViolationFixture)));
        }

        /// <summary>★陽性対照★ `Dictionary` 列挙検査が機能していることの証明。</summary>
        [Fact]
        public void C9_DictionaryEnumCheck_DetectsDeliberateViolation()
        {
            var hits = IlScanner.FindForbiddenMemberCalls(typeof(ForbiddenApiTests).Assembly.Location,
                new[] { ("System.Collections.Generic.Dictionary`2", "GetEnumerator") });
            Assert.True(hits.Count >= 1, "陽性対照が検出されなかった —— Dictionary 列挙検査が機能していない");
            Assert.Contains(hits, h => h.Contains(nameof(ViolationFixture)));
        }

        /// <summary>★陽性対照★ `Guid.NewGuid` 検査が機能していることの証明。</summary>
        [Fact]
        public void C9_GuidCheck_DetectsDeliberateViolation()
        {
            var hits = IlScanner.FindForbiddenMemberCalls(typeof(ForbiddenApiTests).Assembly.Location,
                new[] { ("System.Guid", "NewGuid") });
            Assert.True(hits.Count >= 1, "陽性対照が検出されなかった —— Guid.NewGuid 検査が機能していない");
        }

        /// <summary>
        /// drawIndex が可変フィールド・大域カウンタから供給されていない
        /// （contracts/rng-keys §1.5。「呼び出し順序への感受性が消える」という利点の担保）。
        /// </summary>
        [Fact]
        public void C9_DrawIndex_IsPositionDerived_InCore()
        {
            var hits = IlScanner.FindDrawIndexFromMutableField(CoreDll);
            Assert.True(hits.Count == 0, "drawIndex の大域カウンタ供給: " + string.Join("; ", hits));
        }

        /// <summary>
        /// ★陽性対照★ —— 検査そのものが機能していることの証明。
        /// 意図的に違反した実装（可変静的フィールドから drawIndex を供給）を本テストアセンブリに置き、
        /// 走査がそれを検出することを確かめる。
        /// これが無いと「違反 0 件」が「検査が壊れている」と区別できない。
        /// </summary>
        [Fact]
        public void C9_DrawIndexCheck_DetectsDeliberateViolation()
        {
            string testDll = typeof(ForbiddenApiTests).Assembly.Location;
            var hits = IlScanner.FindDrawIndexFromMutableField(testDll);
            Assert.True(hits.Count >= 1,
                "陽性対照が検出されなかった —— drawIndex 検査が機能していない");
            Assert.Contains(hits, h => h.Contains(nameof(ViolationFixture)));
        }

        /// <summary>★陽性対照★ 浮動小数点検査が機能していることの証明。</summary>
        [Fact]
        public void C9_FloatCheck_DetectsDeliberateViolation()
        {
            string testDll = typeof(ForbiddenApiTests).Assembly.Location;
            var hits = IlScanner.FindForbiddenTypeInSignatures(testDll, new[] { "System.Double" });
            Assert.True(hits.Count >= 1, "陽性対照が検出されなかった —— 浮動小数点検査が機能していない");
        }
    }

    /// <summary>
    /// 検査の陽性対照。**これは意図的な違反であり Carrier.Core には存在しない。**
    /// テストアセンブリ内に隔離されており、製品コードから参照されない。
    /// </summary>
    public static class ViolationFixture
    {
        /// <summary>禁止形: 大域カウンタから drawIndex を供給する。</summary>
        private static int _globalDrawCounter;

        public static ulong BadDraw(ulong seed)
        {
            _globalDrawCounter++;
            return Rng.Draw(seed, StreamId.Macro, 0, 0, 0, 0, _globalDrawCounter);
        }

        /// <summary>禁止形: double を用いる。</summary>
        public static double BadFloat(double a, double b) => a * b;

        /// <summary>禁止形: 文字列ハッシュ（プロセスごとにランダム化される）。</summary>
        public static int BadStringHash(string s) => s.GetHashCode();

        /// <summary>禁止形: Dictionary の列挙（列挙順序が保証されない）。</summary>
        public static long BadDictionaryEnumeration(System.Collections.Generic.Dictionary<int, long> d)
        {
            long sum = 0;
            foreach (var kv in d) sum += kv.Value;   // callvirt Dictionary`2::GetEnumerator
            return sum;
        }

        /// <summary>禁止形: RNG 以外の乱数源。</summary>
        public static Guid BadGuid() => Guid.NewGuid();
    }
}
