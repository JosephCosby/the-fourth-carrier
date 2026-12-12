using System;
using System.Collections.Generic;
using Mono.Cecil;
using Mono.Cecil.Cil;

namespace Carrier.Tests
{
    /// <summary>
    /// IL 走査による静的検査。C9（禁止 API）と drawIndex の位置由来性を機械的に検査する。
    /// contracts/rounding-determinism §1.8・contracts/rng-keys §1.5。
    /// リフレクションは Carrier.Core で禁止だが、テスト側の走査は対象外。
    /// </summary>
    public static class IlScanner
    {
        /// <summary>禁止された型・メンバの使用箇所を返す。</summary>
        public static List<string> FindForbiddenTypeUsages(string assemblyPath, string[] forbiddenTypePrefixes)
        {
            var hits = new List<string>();
            using var asm = AssemblyDefinition.ReadAssembly(assemblyPath);
            foreach (ModuleDefinition mod in asm.Modules)
            foreach (TypeDefinition type in AllTypes(mod))
            foreach (MethodDefinition m in type.Methods)
            {
                if (!m.HasBody) continue;
                foreach (Instruction ins in m.Body.Instructions)
                {
                    string? target = ins.Operand switch
                    {
                        MethodReference mr => mr.DeclaringType?.FullName,
                        FieldReference fr => fr.DeclaringType?.FullName,
                        TypeReference tr => tr.FullName,
                        _ => null,
                    };
                    if (target is null) continue;
                    for (int i = 0; i < forbiddenTypePrefixes.Length; i++)
                    {
                        if (target == forbiddenTypePrefixes[i] ||
                            target.StartsWith(forbiddenTypePrefixes[i] + "/", StringComparison.Ordinal))
                        {
                            hits.Add($"{type.FullName}.{m.Name} -> {target}");
                            break;
                        }
                    }
                }
            }
            return hits;
        }

        /// <summary>
        /// 禁止された<u>メンバ</u>（型 ＋ メソッド名）の呼び出し箇所を返す。
        /// `string.GetHashCode()`・`Dictionary`／`HashSet` の列挙・`Guid.NewGuid` のように
        /// 「型の使用は可・特定メンバの呼び出しのみ不可」という規律を検査するために用いる。
        /// declaringTypeContains は部分一致（ジェネリック型の `\`2` 表記に対応するため）。
        /// </summary>
        public static List<string> FindForbiddenMemberCalls(
            string assemblyPath, (string DeclaringTypeContains, string MemberName)[] banned)
        {
            var hits = new List<string>();
            using var asm = AssemblyDefinition.ReadAssembly(assemblyPath);
            foreach (ModuleDefinition mod in asm.Modules)
            foreach (TypeDefinition type in AllTypes(mod))
            foreach (MethodDefinition m in type.Methods)
            {
                if (!m.HasBody) continue;
                foreach (Instruction ins in m.Body.Instructions)
                {
                    if (ins.Operand is not MethodReference mr) continue;
                    string declaring = mr.DeclaringType?.FullName ?? "";
                    for (int i = 0; i < banned.Length; i++)
                    {
                        if (mr.Name == banned[i].MemberName &&
                            declaring.Contains(banned[i].DeclaringTypeContains, StringComparison.Ordinal))
                        {
                            hits.Add($"{type.FullName}.{m.Name} -> {declaring}::{mr.Name}");
                            break;
                        }
                    }
                }
            }
            return hits;
        }

        public static List<string> FindStringHashCalls(string assemblyPath)
        {
            var hits = new List<string>();
            using var asm = AssemblyDefinition.ReadAssembly(assemblyPath);
            foreach (ModuleDefinition mod in asm.Modules)
            foreach (TypeDefinition type in AllTypes(mod))
            foreach (MethodDefinition m in type.Methods)
            {
                if (!m.HasBody) continue;
                foreach (Instruction ins in m.Body.Instructions)
                {
                    if (ins.Operand is not MethodReference mr) continue;
                    if (mr.Name != "GetHashCode") continue;
                    string declaring = mr.DeclaringType?.FullName ?? "";

                    // 形 1: EqualityComparer`1<System.String>::GetHashCode（record 自動生成）
                    if (declaring.Contains("EqualityComparer`1<System.String>", StringComparison.Ordinal))
                    { hits.Add($"{type.FullName}.{m.Name} -> {declaring}::GetHashCode"); continue; }

                    // 形 2: System.String::GetHashCode（直接束縛された場合）
                    if (declaring == "System.String")
                    { hits.Add($"{type.FullName}.{m.Name} -> System.String::GetHashCode"); continue; }

                    // 形 3: System.Object::GetHashCode でレシーバが string
                    if (declaring != "System.Object") continue;
                    TypeReference? recv = ResolveReceiverType(m, ins.Previous);
                    if (recv != null && recv.FullName == "System.String")
                        hits.Add($"{type.FullName}.{m.Name} -> System.Object::GetHashCode(receiver: System.String)");
                }
            }
            return hits;
        }

        /// <summary>レシーバを push した命令から静的型を推定する（ldarg／ldloc／ldfld／ldsfld／ldstr）。</summary>
        private static TypeReference? ResolveReceiverType(MethodDefinition m, Instruction? push)
        {
            if (push is null) return null;
            switch (push.OpCode.Code)
            {
                case Code.Ldstr:
                    return m.Module.TypeSystem.String;
                case Code.Ldarg_0:
                    return m.HasThis ? m.DeclaringType : ParamType(m, 0);
                case Code.Ldarg_1: return ParamType(m, m.HasThis ? 0 : 1);
                case Code.Ldarg_2: return ParamType(m, m.HasThis ? 1 : 2);
                case Code.Ldarg_3: return ParamType(m, m.HasThis ? 2 : 3);
                case Code.Ldarg:
                case Code.Ldarg_S:
                    return (push.Operand as ParameterDefinition)?.ParameterType;
                case Code.Ldloc:
                case Code.Ldloc_S:
                    return (push.Operand as VariableDefinition)?.VariableType;
                case Code.Ldloc_0: return LocalType(m, 0);
                case Code.Ldloc_1: return LocalType(m, 1);
                case Code.Ldloc_2: return LocalType(m, 2);
                case Code.Ldloc_3: return LocalType(m, 3);
                case Code.Ldfld:
                case Code.Ldsfld:
                    return (push.Operand as FieldReference)?.FieldType;
                default:
                    return null;
            }
        }

        private static TypeReference? ParamType(MethodDefinition m, int i)
            => i >= 0 && i < m.Parameters.Count ? m.Parameters[i].ParameterType : null;

        private static TypeReference? LocalType(MethodDefinition m, int i)
            => m.HasBody && i < m.Body.Variables.Count ? m.Body.Variables[i].VariableType : null;

        /// <summary>禁止された型がシグネチャ・フィールド・ローカルに現れる箇所を返す（double/float/decimal 等）。</summary>
        public static List<string> FindForbiddenTypeInSignatures(string assemblyPath, string[] forbiddenTypeNames)
        {
            var hits = new List<string>();
            using var asm = AssemblyDefinition.ReadAssembly(assemblyPath);
            bool Bad(TypeReference? t) => t != null && Array.IndexOf(forbiddenTypeNames, t.FullName) >= 0;

            foreach (ModuleDefinition mod in asm.Modules)
            foreach (TypeDefinition type in AllTypes(mod))
            {
                foreach (FieldDefinition f in type.Fields)
                    if (Bad(f.FieldType)) hits.Add($"field {type.FullName}.{f.Name} : {f.FieldType.FullName}");

                foreach (MethodDefinition m in type.Methods)
                {
                    if (Bad(m.ReturnType)) hits.Add($"return {type.FullName}.{m.Name} : {m.ReturnType.FullName}");
                    foreach (ParameterDefinition p in m.Parameters)
                        if (Bad(p.ParameterType)) hits.Add($"param {type.FullName}.{m.Name}({p.Name}) : {p.ParameterType.FullName}");
                    if (m.HasBody)
                        foreach (VariableDefinition v in m.Body.Variables)
                            if (Bad(v.VariableType)) hits.Add($"local {type.FullName}.{m.Name} : {v.VariableType.FullName}");
                }
            }
            return hits;
        }

        /// <summary>
        /// Rng.Draw の drawIndex 引数（最終引数）が可変フィールドから供給されている箇所を返す。
        /// 呼び出し直前の命令が ldsfld／ldfld であれば違反とみなす
        /// （readonly static であっても「大域カウンタ」の実装形は ldsfld になるため検出対象とする）。
        /// </summary>
        public static List<string> FindDrawIndexFromMutableField(string assemblyPath)
        {
            var hits = new List<string>();
            using var asm = AssemblyDefinition.ReadAssembly(assemblyPath);
            foreach (ModuleDefinition mod in asm.Modules)
            foreach (TypeDefinition type in AllTypes(mod))
            foreach (MethodDefinition m in type.Methods)
            {
                if (!m.HasBody) continue;
                foreach (Instruction ins in m.Body.Instructions)
                {
                    if (ins.OpCode.Code != Code.Call && ins.OpCode.Code != Code.Callvirt) continue;
                    if (ins.Operand is not MethodReference mr) continue;
                    if (mr.Name != "Draw" || mr.DeclaringType?.FullName != "Carrier.Core.Rng.Rng") continue;
                    if (mr.Parameters.Count != 7) continue;   // drawIndex は第 7 引数

                    // 最後に push された値 = drawIndex。直前の命令を見る。
                    Instruction? prev = ins.Previous;
                    if (prev is null) continue;
                    if (prev.OpCode.Code == Code.Ldsfld || prev.OpCode.Code == Code.Ldfld)
                    {
                        var fr = prev.Operand as FieldReference;
                        var fd = fr?.Resolve();
                        // 定数（literal / initonly の静的）でなければ可変フィールド供給とみなす
                        bool immutable = fd != null && (fd.IsLiteral || (fd.IsInitOnly && fd.IsStatic));
                        if (!immutable)
                            hits.Add($"{type.FullName}.{m.Name} -> drawIndex from field {fr?.FullName}");
                    }
                }
            }
            return hits;
        }

        public static HashSet<string> ReferencedMembers(string assemblyPath, string typeFullName, string methodName)
        {
            var refs = new HashSet<string>(StringComparer.Ordinal);
            using var asm = AssemblyDefinition.ReadAssembly(assemblyPath);
            foreach (ModuleDefinition mod in asm.Modules)
            foreach (TypeDefinition type in AllTypes(mod))
            {
                if (type.FullName != typeFullName) continue;
                foreach (MethodDefinition m in type.Methods)
                {
                    if (m.Name != methodName || !m.HasBody) continue;
                    foreach (Instruction ins in m.Body.Instructions)
                    {
                        switch (ins.OpCode.Code)
                        {
                            case Code.Ldfld: case Code.Ldflda: case Code.Stfld:
                            case Code.Ldsfld: case Code.Ldsflda: case Code.Stsfld:
                                if (ins.Operand is FieldReference fr)
                                    refs.Add($"{fr.DeclaringType?.FullName}::{fr.Name}");
                                break;
                            case Code.Call: case Code.Callvirt: case Code.Newobj:
                                if (ins.Operand is MethodReference mr)
                                    refs.Add($"{mr.DeclaringType?.FullName}::{mr.Name}");
                                break;
                        }
                    }
                }
            }
            return refs;
        }

        /// <param name="opaque">中へ辿らないメソッド（フルシグネチャ）。呼び出しは結果に積むが、その先は見ない</param>
        public static HashSet<string> ReachableMethods(string assemblyPath, string typeFullName, string methodName, IEnumerable<string>? opaque = null)
        {
            var result = new HashSet<string>(StringComparer.Ordinal);
            using var asm = AssemblyDefinition.ReadAssembly(assemblyPath);

            string normalizedTypeFullName = typeFullName.Replace('+', '/');

            MethodDefinition? root = null;
            foreach (ModuleDefinition mod in asm.Modules)
            foreach (TypeDefinition type in AllTypes(mod))
            {
                if (type.FullName != normalizedTypeFullName) continue;
                foreach (MethodDefinition m in type.Methods)
                    if (m.Name == methodName && m.HasBody) { root = m; break; }
            }
            if (root is null) return result;

            var visited = new HashSet<string>(StringComparer.Ordinal);
            if (opaque != null) foreach (string o in opaque) visited.Add(o);
            string rootAssemblyName = root.Module.Assembly.Name.Name;
            WalkReachable(root, rootAssemblyName, visited, result);
            return result;
        }

        private static void WalkReachable(
            MethodDefinition m, string rootAssemblyName, HashSet<string> visited, HashSet<string> result)
        {
            // フルシグネチャ（引数型込み）で訪問済みを判定する——オーバーロード
            // （例: `PoliticsStep.T8(TickCtx)` と `T8(TickCtx, PoliticsParams)`）を
            // 取り違えて片方の訪問で他方を訪問済み扱いにしないため。
            if (!visited.Add(m.FullName)) return;
            if (!m.HasBody) return;

            foreach (Instruction ins in m.Body.Instructions)
            {
                switch (ins.OpCode.Code)
                {
                    case Code.Call: case Code.Callvirt: case Code.Newobj:
                    case Code.Ldftn: case Code.Ldvirtftn:
                        if (ins.Operand is MethodReference mr)
                        {
                            result.Add($"{mr.DeclaringType?.FullName}::{mr.Name}");
                            MethodDefinition? def = TryResolve(mr);
                            if (def != null && def.Module.Assembly.Name.Name == rootAssemblyName)
                                WalkReachable(def, rootAssemblyName, visited, result);
                        }
                        break;

                    case Code.Ldsfld:
                        if (ins.Operand is FieldReference fr)
                            WalkStaticFieldCctorIfDelegate(fr, rootAssemblyName, visited, result);
                        break;
                }
            }
        }

        /// <summary>
        /// `fr`（`Ldsfld` で読まれた静的フィールド）が**デリゲート型**であれば、
        /// その宣言型の `.cctor`（静的フィールド初期化子）を追加の根として辿る。
        /// `.cctor` 自体は「到達したメンバ」として `result` へは積まない
        /// （通常の呼び出しグラフに現れない合成エントリのため）——`.cctor` の中で行われる
        /// 実際の `Call`／`Ldftn` 等だけが `WalkReachable` の通常経路で `result` に積まれる。
        /// </summary>
        private static void WalkStaticFieldCctorIfDelegate(
            FieldReference fr, string rootAssemblyName, HashSet<string> visited, HashSet<string> result)
        {
            TypeDefinition? declaringType = TryResolveType(fr.DeclaringType);
            if (declaringType is null) return;
            if (declaringType.Module.Assembly.Name.Name != rootAssemblyName) return;

            TypeDefinition? fieldType = TryResolveType(fr.FieldType);
            bool isDelegate = fieldType != null && fieldType.BaseType?.FullName == "System.MulticastDelegate";
            if (!isDelegate) return;

            foreach (MethodDefinition m in declaringType.Methods)
            {
                if (m.Name != ".cctor" || !m.HasBody) continue;
                WalkReachable(m, rootAssemblyName, visited, result);
            }
        }

        private static MethodDefinition? TryResolve(MethodReference mr)
        {
            try { return mr.Resolve(); }
            catch { return null; }
        }

        private static TypeDefinition? TryResolveType(TypeReference tr)
        {
            try { return tr.Resolve(); }
            catch { return null; }
        }

        // ══════════════════════════════════════════════════════════════════════
        //  可変のグローバル（判定記録 74）——「テスト間の状態汚染」の唯一の材料
        // ══════════════════════════════════════════════════════════════════════

        /// <summary>
        /// **可変の静的フィールドを列挙する**（`static` かつ `readonly` でも `const` でもない）。
        ///
        /// テスト間の状態汚染は**可変のグローバルが無ければ起こりえない**。
        /// ∴ 汚染を「起きたら直す」のではなく、**材料の側を機械的に数える。**
        ///
        /// 除外するもの:
        /// * **コンパイラ生成型**（`&lt;&gt;c` のラムダキャッシュ・`&lt;&gt;9__0_0` など）——
        ///   これらは C# コンパイラがラムダの再割当を避けるために置く**書込一度きり**の
        ///   キャッシュであり、意味論上は不変。名前は `&lt;` で始まる（C# の識別子には現れない）。
        /// * **`[ThreadStatic]`／`AsyncLocal`** は対象外にしない（**あえて数える**）——
        ///   スレッド局所であっても「ティックごとの値をティックごとの器に置く」規律には反する。
        /// </summary>
        public static List<string> FindMutableStaticFields(string assemblyPath)
        {
            var hits = new List<string>();
            using var asm = AssemblyDefinition.ReadAssembly(assemblyPath);
            foreach (ModuleDefinition mod in asm.Modules)
            foreach (TypeDefinition type in AllTypes(mod))
            {
                if (IsCompilerGenerated(type)) continue;
                foreach (FieldDefinition f in type.Fields)
                {
                    if (!f.IsStatic) continue;
                    if (f.IsLiteral || f.IsInitOnly) continue;   // const / static readonly は不変
                    if (f.Name.StartsWith("<", StringComparison.Ordinal)) continue;
                    hits.Add($"{type.FullName}::{f.Name}");
                }
            }
            hits.Sort(StringComparer.Ordinal);
            return hits;
        }

        /// <summary>
        /// **静的フィールドへ書き込んでいるメソッドを列挙する**（`stsfld` の発行元）。
        /// 返す形は `宣言型::フィールド名 &lt;- 書いた型.メソッド名`。
        ///
        /// `declaringTypePrefixes` を与えると、**その接頭辞の型が持つフィールドへの書込だけ**を拾う。
        /// 「テストアセンブリが `Carrier.Core`／`Carrier.Verification` の静的状態を素手で書き換えていないか」
        /// を検査するときに使う（＝ 汚染を**構文の位置**で禁じる）。
        /// </summary>
        public static List<string> FindStaticFieldWrites(
            string assemblyPath, string[]? declaringTypePrefixes = null)
        {
            var hits = new List<string>();
            using var asm = AssemblyDefinition.ReadAssembly(assemblyPath);
            foreach (ModuleDefinition mod in asm.Modules)
            foreach (TypeDefinition type in AllTypes(mod))
            {
                if (IsCompilerGenerated(type)) continue;
                foreach (MethodDefinition m in type.Methods)
                {
                    if (!m.HasBody) continue;
                    foreach (Instruction ins in m.Body.Instructions)
                    {
                        if (ins.OpCode.Code != Code.Stsfld) continue;
                        if (ins.Operand is not FieldReference fr) continue;
                        string owner = fr.DeclaringType?.FullName ?? "";
                        if (owner.Contains('<', StringComparison.Ordinal)) continue;   // ラムダキャッシュ
                        if (declaringTypePrefixes is not null)
                        {
                            bool match = false;
                            for (int i = 0; i < declaringTypePrefixes.Length; i++)
                                if (owner.StartsWith(declaringTypePrefixes[i], StringComparison.Ordinal))
                                { match = true; break; }
                            if (!match) continue;
                        }
                        hits.Add($"{owner}::{fr.Name} <- {type.FullName}.{m.Name}");
                    }
                }
            }
            hits.Sort(StringComparer.Ordinal);
            return hits;
        }

        /// <summary>
        /// **指定した静的フィールドに触れている型**（読み書きの別を問わない）を列挙する。
        /// 「この共有状態を触る者は全員この `[Collection]` に居ること」を機械で担保するために使う。
        /// ラムダなどコンパイラ生成型で触っている場合は**外側の型**に寄せて返す。
        /// </summary>
        public static List<string> FindTypesTouchingStaticFields(string assemblyPath, string[] fieldFullNames)
        {
            var hits = new SortedSet<string>(StringComparer.Ordinal);
            using var asm = AssemblyDefinition.ReadAssembly(assemblyPath);
            foreach (ModuleDefinition mod in asm.Modules)
            foreach (TypeDefinition type in AllTypes(mod))
            foreach (MethodDefinition m in type.Methods)
            {
                if (!m.HasBody) continue;
                foreach (Instruction ins in m.Body.Instructions)
                {
                    if (ins.OpCode.Code != Code.Ldsfld && ins.OpCode.Code != Code.Ldsflda
                        && ins.OpCode.Code != Code.Stsfld) continue;
                    if (ins.Operand is not FieldReference fr) continue;
                    string full = (fr.DeclaringType?.FullName ?? "") + "::" + fr.Name;
                    for (int i = 0; i < fieldFullNames.Length; i++)
                        if (full == fieldFullNames[i]) { hits.Add(Outermost(type).FullName); break; }
                }
            }
            return new List<string>(hits);
        }

        private static TypeDefinition Outermost(TypeDefinition t)
        {
            while (t.DeclaringType is not null) t = t.DeclaringType;
            return t;
        }

        private static bool IsCompilerGenerated(TypeDefinition t)
        {
            if (t.Name.StartsWith("<", StringComparison.Ordinal)) return true;
            for (int i = 0; i < t.CustomAttributes.Count; i++)
                if (t.CustomAttributes[i].AttributeType.FullName
                    == "System.Runtime.CompilerServices.CompilerGeneratedAttribute") return true;
            TypeDefinition? d = t.DeclaringType;
            return d is not null && IsCompilerGenerated(d);
        }

        private static IEnumerable<TypeDefinition> AllTypes(ModuleDefinition mod)
        {
            foreach (TypeDefinition t in mod.Types)
            {
                yield return t;
                foreach (TypeDefinition n in Nested(t)) yield return n;
            }
        }

        private static IEnumerable<TypeDefinition> Nested(TypeDefinition t)
        {
            foreach (TypeDefinition n in t.NestedTypes)
            {
                yield return n;
                foreach (TypeDefinition d in Nested(n)) yield return d;
            }
        }
    }
}
