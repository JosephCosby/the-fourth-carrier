using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using Carrier.Core.Economy;
using Carrier.Core.Explain;
using Carrier.Core.Model;
using Mono.Cecil;
using Mono.Cecil.Cil;
using Xunit;

namespace Carrier.Tests
{
    public class CausalGraphTests
    {
        private static string CoreDll => typeof(WorldState).Assembly.Location;

        // ══════════════════════════════════════════════════════════════════
        //  下ごしらえ: 型名解決・同型 public 呼出し元探索（Mono.Cecil。テスト側は許可）
        // ══════════════════════════════════════════════════════════════════

        private static readonly Dictionary<string, string> TypeFullNameCache = new(StringComparer.Ordinal);

        /// <summary>`nameof` の単純型名 → `Carrier.Core` 内の完全修飾名（一意でなければ例外）。</summary>
        private static string ResolveFullName(string simpleName)
        {
            if (TypeFullNameCache.TryGetValue(simpleName, out var cached)) return cached;
            using var asm = AssemblyDefinition.ReadAssembly(CoreDll);
            TypeDefinition? found = null;
            foreach (ModuleDefinition mod in asm.Modules)
            foreach (TypeDefinition t in AllTypesFlat(mod))
            {
                if (t.Name != simpleName) continue;
                if (found != null)
                    throw new InvalidOperationException(
                        $"型名 '{simpleName}' が複数一致した: {found.FullName} と {t.FullName}（CoreType は完全修飾を要する）");
                found = t;
            }
            if (found == null)
                throw new InvalidOperationException($"型 '{simpleName}' が {CoreDll} に見つからない");
            TypeFullNameCache[simpleName] = found.FullName;
            return found.FullName;
        }

        private static IEnumerable<TypeDefinition> AllTypesFlat(ModuleDefinition mod)
        {
            foreach (TypeDefinition t in mod.Types)
            {
                yield return t;
                foreach (TypeDefinition n in AllNested(t)) yield return n;
            }
        }

        private static IEnumerable<TypeDefinition> AllNested(TypeDefinition t)
        {
            foreach (TypeDefinition n in t.NestedTypes)
            {
                yield return n;
                foreach (TypeDefinition d in AllNested(n)) yield return d;
            }
        }

        /// <summary>
        /// `typeFullName` 型が持つ **public**（static／instance 問わず）メソッドのうち、
        /// `calleeName` という名前のメンバを呼んでいるものの名前を返す（呼び出し元自身は除く）。
        /// 「同じ宣言型の public 呼出し元」ループスニングの材料。
        /// </summary>
        private static List<string> PublicCallersInType(string typeFullName, string calleeName)
        {
            var result = new List<string>();
            using var asm = AssemblyDefinition.ReadAssembly(CoreDll);
            foreach (ModuleDefinition mod in asm.Modules)
            foreach (TypeDefinition t in AllTypesFlat(mod))
            {
                if (t.FullName != typeFullName) continue;
                foreach (MethodDefinition m in t.Methods)
                {
                    if (!m.IsPublic || !m.HasBody || m.Name == calleeName) continue;
                    foreach (Instruction ins in m.Body.Instructions)
                    {
                        if ((ins.OpCode.Code == Code.Call || ins.OpCode.Code == Code.Callvirt) &&
                            ins.Operand is MethodReference mr && mr.Name == calleeName)
                        { result.Add(m.Name); break; }
                    }
                }
            }
            return result;
        }

        /// <summary>源ノードが <paramref name="refs"/>（<see cref="IlScanner.ReferencedMembers"/> の戻り値）に現れるか。</summary>
        private static bool ReferencesSource(HashSet<string> refs, CausalNode src)
        {
            if (src.StateField != null)
                return refs.Contains($"Carrier.Core.Model.WorldState::{src.StateField}");
            if (src.CoreType != null && src.Member != null)
                return refs.Contains($"{ResolveFullName(src.CoreType)}::{src.Member}");
            return false;
        }

        private static bool ResolvesToPublicMethod(PublicFunction fn)
        {
            Type? type = Type.GetType($"{ResolveFullName(fn.CoreType)}, {typeof(WorldState).Assembly.FullName}");
            return type != null && type
                .GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly)
                .Any(m => m.Name == fn.Member);
        }

        private static bool HasNonDisclosure(CausalNode n)
        {
            if (n.StateField == null) return false;
            FieldInfo? f = typeof(WorldState).GetField(n.StateField, BindingFlags.Public | BindingFlags.Instance);
            return f?.GetCustomAttribute<NonDisclosureAttribute>() != null;
        }

        /// <summary>ゲート 3 本体。<paramref name="fn"/> 自身の IL、無ければ同じ宣言型の public 呼出し元の IL で判定する。</summary>
        private static bool EdgeReferencesSource(PublicFunction fn, CausalNode src)
        {
            string typeFullName = ResolveFullName(fn.CoreType);
            var direct = IlScanner.ReferencedMembers(CoreDll, typeFullName, fn.Member);
            if (ReferencesSource(direct, src)) return true;

            foreach (string caller in PublicCallersInType(typeFullName, fn.Member))
            {
                var callerRefs = IlScanner.ReferencedMembers(CoreDll, typeFullName, caller);
                if (ReferencesSource(callerRefs, src)) return true;
            }
            return false;
        }

        // ══════════════════════════════════════════════════════════════════
        //  ゲート 1（コンパイル時）—— 表の内部整合性の最小限のサニティのみ
        // ══════════════════════════════════════════════════════════════════

        [Fact]
        public void G1_Tables_HaveSequentialIds_AndAreNonEmpty()
        {
            Assert.True(CausalGraph.Functions.Count > 0);
            Assert.True(CausalGraph.Nodes.Count > 0);
            Assert.True(CausalGraph.Edges.Count > 0);
            for (int i = 0; i < CausalGraph.Functions.Count; i++) Assert.Equal(i, CausalGraph.Functions[i].Id);
            for (int i = 0; i < CausalGraph.Nodes.Count; i++) Assert.Equal(i, CausalGraph.Nodes[i].Id);
            for (int i = 0; i < CausalGraph.Edges.Count; i++) Assert.Equal(i, CausalGraph.Edges[i].Id);
        }

        [Fact]
        public void G1_EveryEdge_ReferencesInRangeSrcDstFunction()
        {
            foreach (CausalEdge e in CausalGraph.Edges)
            {
                Assert.InRange(e.Src, 0, CausalGraph.Nodes.Count - 1);
                Assert.InRange(e.Dst, 0, CausalGraph.Nodes.Count - 1);
                Assert.InRange(e.FunctionId, 0, CausalGraph.Functions.Count - 1);
            }
        }

        // ══════════════════════════════════════════════════════════════════
        //  ゲート 2（解決性）
        // ══════════════════════════════════════════════════════════════════

        [Fact]
        public void G2_AllStateFieldNodes_ResolveToPublicInstanceFieldsOfWorldState()
        {
            var fields = typeof(WorldState).GetFields(BindingFlags.Public | BindingFlags.Instance)
                .Select(f => f.Name).ToHashSet(StringComparer.Ordinal);
            var bad = new List<string>();
            foreach (CausalNode n in CausalGraph.Nodes)
                if (n.StateField != null && !fields.Contains(n.StateField))
                    bad.Add($"{n.NameKey} -> WorldState.{n.StateField}");
            Assert.True(bad.Count == 0, "解決不能な StateField: " + string.Join("; ", bad));
        }

        [Fact]
        public void G2_AllPublicFunctionMembers_ResolveToPublicMethodsOfCoreType()
        {
            var bad = new List<string>();
            foreach (PublicFunction fn in CausalGraph.Functions)
                if (!ResolvesToPublicMethod(fn)) bad.Add($"{fn.NameKey}: {fn.CoreType}.{fn.Member} は public メソッドに解決できない");
            Assert.True(bad.Count == 0, string.Join("; ", bad));
        }

        /// <summary>
        /// FR-889 境界①（裁定 §5）: ノード表を許可リスト（閉集合）にする。
        /// 計算ノード（`CoreType`/`Member` を持つ）は必ず <see cref="CausalGraph.Functions"/> の
        /// 行と一致していなければならない——ノード表単独で任意のメンバを新設的に指させない。
        /// </summary>
        [Fact]
        public void G2_FR889_EveryComputedNode_MatchesAPublicFunctionTableRow()
        {
            var bad = new List<string>();
            foreach (CausalNode n in CausalGraph.Nodes)
            {
                if (n.StateField != null) continue;
                bool found = CausalGraph.Functions.Any(f => f.CoreType == n.CoreType && f.Member == n.Member);
                if (!found) bad.Add($"{n.NameKey}: {n.CoreType}.{n.Member} は PublicFunction 表の行と一致しない");
            }
            Assert.True(bad.Count == 0, string.Join("; ", bad));
        }

        /// <summary>
        /// FR-889 境界②（裁定 §5）: 両端メンバに `[NonDisclosure]` が無いことを反射で主張する。
        /// 実体は 4 系のみ（`WorldState.Bids`・`RulingCase.A/.C`・`MergerCase.A/.C`・`LobbyCampaign.PSuccess`）。
        /// </summary>
        [Fact]
        public void G2_FR889_NoStateFieldNode_HasNonDisclosureAttribute()
        {
            var bad = new List<string>();
            foreach (CausalNode n in CausalGraph.Nodes)
                if (HasNonDisclosure(n)) bad.Add($"{n.NameKey}: WorldState.{n.StateField} は [NonDisclosure]");
            Assert.True(bad.Count == 0, "FR-889 違反（非開示フィールドがノード表に混入）: " + string.Join("; ", bad));
        }

        // ══════════════════════════════════════════════════════════════════
        //  ゲート 3（IL 参照包含）
        // ══════════════════════════════════════════════════════════════════

        [Fact]
        public void G3_EveryEdge_DefiningFunctionReferencesSourceNode()
        {
            var bad = new List<string>();
            foreach (CausalEdge e in CausalGraph.Edges)
            {
                PublicFunction fn = CausalGraph.Functions[e.FunctionId];
                CausalNode src = CausalGraph.Nodes[e.Src];
                CausalNode dst = CausalGraph.Nodes[e.Dst];
                if (!EdgeReferencesSource(fn, src))
                    bad.Add($"edge#{e.Id} {src.NameKey}->{dst.NameKey} via {fn.CoreType}.{fn.Member}");
            }
            Assert.True(bad.Count == 0, "IL 参照包含に失敗したエッジ（無理に通さず削除・報告する対象）: " +
                                         string.Join("; ", bad));
        }

        // ══════════════════════════════════════════════════════════════════
        //  ゲート 4（DocRef の形。符号そのものは人が読む）
        // ══════════════════════════════════════════════════════════════════

        private static readonly Regex DocRefHasSource =
            new(@"(docs?/[\w\-./]+|regulation\.md|labor-and-ai-exit\.md|判定記録\s?\d+)", RegexOptions.Compiled);
        private static readonly Regex DocRefHasCodeLine = new(@"\.cs:\d", RegexOptions.Compiled);

        [Fact]
        public void G4_EveryEdge_HasDocRefWithSourceAndCodeLineCitation()
        {
            var bad = new List<string>();
            foreach (CausalEdge e in CausalGraph.Edges)
            {
                if (string.IsNullOrWhiteSpace(e.DocRef)) { bad.Add($"edge#{e.Id}: DocRef が空"); continue; }
                if (!DocRefHasSource.IsMatch(e.DocRef))
                    bad.Add($"edge#{e.Id}: DocRef に出所文書の引用が無い: {e.DocRef}");
                if (!DocRefHasCodeLine.IsMatch(e.DocRef))
                    bad.Add($"edge#{e.Id}: DocRef にコード行の引用(.cs:数字)が無い: {e.DocRef}");
            }
            Assert.True(bad.Count == 0, string.Join("; ", bad));
        }

        [Fact]
        public void G4_EveryPublicFunction_HasNonEmptyDocRef()
        {
            var bad = CausalGraph.Functions.Where(f => string.IsNullOrWhiteSpace(f.DocRef))
                .Select(f => f.NameKey).ToList();
            Assert.True(bad.Count == 0, "DocRef が空の PublicFunction: " + string.Join("; ", bad));
        }

        /// <summary>
        /// ★陽性対照★ ゲート 2（FR-889 境界②）—— `WorldState.Bids`（`[NonDisclosure]`。AUC-39）を
        /// 端点にした偽ノードは、非開示属性検査で赤くなる根拠（属性そのものの実在）を確認する。
        /// </summary>
        [Fact]
        public void D2_22_Gate2_FakeNode_OnNonDisclosureBidsField_CarriesTheAttribute()
        {
            var fakeNode = new CausalNode(-1, "fake.bids", nameof(WorldState.Bids), null, null);
            Assert.True(HasNonDisclosure(fakeNode), "陽性対照が誤って非開示と判定されなかった — HasNonDisclosure が機能していない");
            // 実際のグラフには本フィールドを指すノードが無いことも合わせて主張する（構造的排除の確認）。
            Assert.DoesNotContain(CausalGraph.Nodes, n => n.StateField == nameof(WorldState.Bids));
        }

        /// <summary>
        /// ★陽性対照★ ゲート 2（解決性）—— 存在しない `VHat`（`PriceFormation` は `VHatPub` のみを公開し、
        /// 理論値そのものには public メンバが無い。FR-825／FR-889 の境界）を指す偽ノードは解決できない。
        /// </summary>
        [Fact]
        public void D2_22_Gate2_FakeNode_PointingAtNonexistentVHatMember_FailsResolution()
        {
            var fake = new PublicFunction(-1, "fake.vhat", nameof(Carrier.Core.Market.PriceFormation), "VHat", "none");
            Assert.False(ResolvesToPublicMethod(fake), "陽性対照が誤って解決できてしまった — ゲート2の解決性検査が機能していない");
        }

        [Fact]
        public void D2_22_Gate3_FakeEdge_ChurnWithUnrelatedDebtSource_FailsIlInclusion()
        {
            PublicFunction churnFn = CausalGraph.Functions[CausalGraph.FnChurn];
            var fakeSrc = new CausalNode(-1, "fake.debt_via_churn", nameof(WorldState.Debt), null, null);
            bool included = EdgeReferencesSource(churnFn, fakeSrc);
            Assert.False(included, "陽性対照が誤って包含されてしまった —— ゲート3のIL参照包含検査が機能していない");
        }

        /// <summary>★陽性対照★ ゲート 3 —— 上と対称に、実在する解約率エッジ（品質→解約率）は包含される。</summary>
        [Fact]
        public void D2_22_Gate3_RealChurnEdge_FromQuality_IsIncluded()
        {
            CausalEdge real = CausalGraph.Edges.Single(e => e.Src == CausalGraph.NQuality && e.Dst == CausalGraph.NChurn);
            PublicFunction fn = CausalGraph.Functions[real.FunctionId];
            CausalNode src = CausalGraph.Nodes[real.Src];
            Assert.True(EdgeReferencesSource(fn, src), "実在エッジが包含されない —— ゲート3が過検出側に壊れている");
        }
    }
}
