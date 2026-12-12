using System;
using System.Collections.Generic;
using Mono.Cecil;
using Mono.Cecil.Cil;

namespace Carrier.Tests
{
    public static class M4Il
    {
        /// <summary>指定メソッドの IL が参照する型の完全名（重複なし・出現順）。</summary>
        public static List<string> ReferencedTypes(string assemblyPath, string typeFullName, string methodName)
        {
            var found = new List<string>();
            using var asm = AssemblyDefinition.ReadAssembly(assemblyPath);
            foreach (ModuleDefinition mod in asm.Modules)
            foreach (TypeDefinition type in All(mod))
            {
                if (type.FullName != typeFullName) continue;
                foreach (MethodDefinition m in type.Methods)
                {
                    if (m.Name != methodName || !m.HasBody) continue;
                    foreach (Instruction ins in m.Body.Instructions)
                    {
                        string? t = ins.Operand switch
                        {
                            MethodReference mr => mr.DeclaringType?.FullName,
                            FieldReference fr => fr.DeclaringType?.FullName,
                            TypeReference tr => tr.FullName,
                            _ => null,
                        };
                        if (t != null && !found.Contains(t)) found.Add(t);
                    }
                    foreach (ParameterDefinition p in m.Parameters)
                        if (p.ParameterType?.FullName is string pt && !found.Contains(pt)) found.Add(pt);
                }
            }
            return found;
        }

        /// <summary>指定型のすべてのメソッドが呼び出すメソッド名（`Type::Method` 形式・重複なし）。</summary>
        public static List<string> CalledMembers(string assemblyPath, string typeFullName)
        {
            var found = new List<string>();
            using var asm = AssemblyDefinition.ReadAssembly(assemblyPath);
            foreach (ModuleDefinition mod in asm.Modules)
            foreach (TypeDefinition type in All(mod))
            {
                if (type.FullName != typeFullName) continue;
                foreach (MethodDefinition m in type.Methods)
                {
                    if (!m.HasBody) continue;
                    foreach (Instruction ins in m.Body.Instructions)
                        if (ins.Operand is MethodReference mr)
                        {
                            string key = (mr.DeclaringType?.FullName ?? "") + "::" + mr.Name;
                            if (!found.Contains(key)) found.Add(key);
                        }
                }
            }
            return found;
        }

        public static List<string> MethodsWritingArrayField(string assemblyPath, string declaringType, string fieldName)
        {
            var hits = new List<string>();
            using var asm = AssemblyDefinition.ReadAssembly(assemblyPath);
            foreach (ModuleDefinition mod in asm.Modules)
            foreach (TypeDefinition type in All(mod))
            foreach (MethodDefinition m in type.Methods)
            {
                if (!m.HasBody) continue;
                bool loadsField = false, storesElem = false, storesField = false;
                foreach (Instruction ins in m.Body.Instructions)
                {
                    if (ins.Operand is FieldReference fr &&
                        fr.Name == fieldName && (fr.DeclaringType?.FullName ?? "") == declaringType)
                    {
                        if (ins.OpCode.Code == Code.Stfld || ins.OpCode.Code == Code.Stsfld) storesField = true;
                        else loadsField = true;
                    }
                    // 対象は `long[]`（#42 S・#43 F_s）。`stelem.i8` に限定して偽陽性を減らす。
                    if (ins.OpCode.Code == Code.Stelem_I8) storesElem = true;
                }
                if ((loadsField && storesElem) || storesField)
                {
                    string key = $"{type.FullName}.{m.Name}";
                    if (!hits.Contains(key)) hits.Add(key);
                }
            }
            return hits;
        }

        private static IEnumerable<TypeDefinition> All(ModuleDefinition mod)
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
