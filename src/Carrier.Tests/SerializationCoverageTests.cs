using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Text;
using Carrier.Core.Model;
using Xunit;
using Xunit.Abstractions;

namespace Carrier.Tests
{
    public static class StateFill
    {
        /// <summary>降下の深さ上限。到達したら黙って止まらず記録して落とす。</summary>
        public const int MaxDepth = 24;
        /// <summary>充填で作る配列長・要素数。**1 では「先頭だけ運んだ」誤りが素通りする**ので 2。</summary>
        public const int FillLen = 2;

        // ── 充填（既定値でない相異なる値で全数を埋める）─────────────────────

        public sealed class FillReport
        {
            /// <summary>**埋められなかった経路。1 件でもあれば検査は成立していない。**</summary>
            public readonly List<string> Unfillable = new List<string>();
            /// <summary>書き込めなかった経路。</summary>
            public readonly List<string> NotWritable = new List<string>();
            /// <summary>実際に値を書いた葉の数。</summary>
            public int Leaves;
            internal long Counter;
        }

        public static FillReport Fill(WorldState s)
        {
            var r = new FillReport();
            FillObject(typeof(WorldState), s, "WorldState", r, 0);
            return r;
        }

        /// <summary>
        /// **次の値**。1 から単調増加する ——
        /// **モジュロを取らないのは、`EntityId` を昇順に保つため**である。
        /// 直列化は `Licenses`・`ActiveLots` 等を **`Id` 昇順に正規化する**（SER-2／SER-6）ので、
        /// 要素を走査順に増加させておけば**並べ替えが起きず、順序差が偽陽性にならない。**
        /// </summary>
        private static long Next(FillReport r) => ++r.Counter;

        private static object? FillValue(Type t, object? cur, string path, FillReport r, int depth)
        {
            if (depth > MaxDepth) { r.Unfillable.Add(path + " : 深さ上限 " + MaxDepth); return cur; }

            if (t == typeof(string)) { r.Leaves++; return "s" + Next(r).ToString(CultureInfo.InvariantCulture); }
            if (t.IsEnum) { r.Leaves++; return NonDefaultEnum(t, r); }
            if (t.IsPrimitive) { r.Leaves++; return NonDefaultPrimitive(t, Next(r)); }

            Type? un = Nullable.GetUnderlyingType(t);
            if (un is not null) return FillValue(un, cur is null ? null : cur, path, r, depth + 1);   // 箱入り下地型を返す

            if (t.IsArray)
            {
                Type et = t.GetElementType()!;
                var arr = cur as Array;
                if (arr is null || arr.Length == 0) arr = Array.CreateInstance(et, FillLen);
                for (int i = 0; i < arr.Length; i++)
                {
                    object? v = FillValue(et, arr.GetValue(i), path + "[" + i + "]", r, depth + 1);
                    try { arr.SetValue(v, i); } catch (Exception e) { r.NotWritable.Add(path + "[" + i + "] : " + e.GetType().Name); }
                }
                return arr;
            }
            if (StateGraph.IsIndexedList(t, out Type le))
            {
                var list = cur as IList;
                if (list is null)
                {
                    if (!TryCreate(t, out object? made)) { r.Unfillable.Add(path + " : " + Nm(t) + " を構築できない"); return cur; }
                    list = (IList)made!;
                }
                while (list.Count < FillLen)
                {
                    if (!TryCreate(le, out object? el)) { r.Unfillable.Add(path + " の要素 : " + Nm(le) + " を構築できない"); break; }
                    list.Add(el);
                }
                for (int i = 0; i < list.Count; i++)
                    list[i] = FillValue(le, list[i], path + "[" + i + "]", r, depth + 1);
                return list;
            }
            if (t.IsValueType)
            {
                // **型が値域を主張しているなら、それに従う**（例: `Phase` は 0..19 でしか構築できない）。
                // 型名を書かずに「その型が受け付ける値」を選ぶ —— 除外リストではなく**構築の可否**である。
                if (TryConstructNumeric(t, r, out object? made)) { return made; }
                object box = cur ?? Activator.CreateInstance(t)!;
                FillFields(t, box, path, r, depth);
                return box;
            }
            // その他の参照型
            object? inst = cur;
            if (inst is null && !TryCreate(t, out inst)) { r.Unfillable.Add(path + " : " + Nm(t) + " を構築できない"); return null; }
            FillFields(inst!.GetType(), inst, path, r, depth);
            return inst;
        }

        private static void FillObject(Type t, object target, string path, FillReport r, int depth)
            => FillFields(t, target, path, r, depth);

        private static void FillFields(Type t, object target, string path, FillReport r, int depth)
        {
            FieldInfo[] fs = StateGraph.InstanceFields(t);
            for (int i = 0; i < fs.Length; i++)
            {
                FieldInfo f = fs[i];
                if (f.IsLiteral || f.IsStatic) continue;
                string p = path + "." + Pretty(f.Name);
                object? v = FillValue(f.FieldType, f.GetValue(target), p, r, depth + 1);
                try { f.SetValue(target, v); }
                catch (Exception e) { r.NotWritable.Add(p + " : " + e.GetType().Name); }
            }
        }

        /// <summary>
        /// 単一の数値引数を取る公開コンストラクタがあれば、**その型が受け付ける値**を選んで構築する。
        /// 受け付けなければ（例外を投げれば）候補を半分にして再試行する ——
        /// `Phase`（0..19 でしか構築できない）を**型名を書かずに**扱うための一般手段。
        /// </summary>
        private static bool TryConstructNumeric(Type t, FillReport r, out object? made)
        {
            made = null;
            ConstructorInfo[] cs = t.GetConstructors(BindingFlags.Instance | BindingFlags.Public);
            ConstructorInfo? pick = null;
            for (int i = 0; i < cs.Length; i++)
            {
                ParameterInfo[] ps = cs[i].GetParameters();
                if (ps.Length == 1 && (ps[0].ParameterType.IsPrimitive && ps[0].ParameterType != typeof(bool)
                                       && ps[0].ParameterType != typeof(char))) { pick = cs[i]; break; }
            }
            if (pick is null) return false;
            Type pt = pick.GetParameters()[0].ParameterType;
            long cand = Next(r);
            for (int attempt = 0; attempt < 40; attempt++)
            {
                try { made = pick.Invoke(new[] { NonDefaultPrimitive(pt, cand) }); r.Leaves++; return true; }
                catch (TargetInvocationException) { cand = cand > 1 ? cand / 2 : 0; if (cand == 0) break; }
                catch { break; }
            }
            return false;
        }

        private static object NonDefaultPrimitive(Type t, long n)
        {
            if (t == typeof(bool)) return true;
            if (t == typeof(byte)) return (byte)(n % 250 + 1);
            if (t == typeof(sbyte)) return (sbyte)(n % 120 + 1);
            if (t == typeof(short)) return (short)(n % 30000 + 1);
            if (t == typeof(ushort)) return (ushort)(n % 60000 + 1);
            if (t == typeof(int)) return (int)(n % 2_000_000 + 1);
            if (t == typeof(uint)) return (uint)(n % 2_000_000 + 1);
            if (t == typeof(long)) return n + 1;
            if (t == typeof(ulong)) return (ulong)(n + 1);
            if (t == typeof(char)) return (char)('A' + (int)(n % 26));
            if (t == typeof(float)) return (float)(n + 1);
            if (t == typeof(double)) return (double)(n + 1);
            return Convert.ChangeType(1, t, CultureInfo.InvariantCulture);
        }

        private static object NonDefaultEnum(Type t, FillReport r)
        {
            Array vs = Enum.GetValues(t);
            object zero = Activator.CreateInstance(t)!;
            var nz = new List<object>();
            foreach (object? v in vs) if (!Equals(v, zero)) nz.Add(v!);
            if (nz.Count == 0) return zero;                       // 非既定値が存在しない型（現状 0 件）
            return nz[(int)(Next(r) % nz.Count)];
        }

        private static bool TryCreate(Type t, out object? o)
        {
            o = null;
            if (t.IsValueType) { o = Activator.CreateInstance(t); return true; }
            if (t.IsArray) { o = Array.CreateInstance(t.GetElementType()!, FillLen); return true; }
            if (t.IsAbstract || t.IsInterface) return false;
            ConstructorInfo? c = t.GetConstructor(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
                                                  null, Type.EmptyTypes, null);
            if (c is null) return false;
            try { o = c.Invoke(null); return true; } catch { return false; }
        }

        // ── 値の全数比較 ──────────────────────────────────────────────────

        public sealed class DiffReport
        {
            /// <summary>**母集団** —— 値を突き合わせた葉スロットの総数。</summary>
            public int Slots;
            /// <summary>値が食い違った経路（＝ codec が運んでいない／壊している）。</summary>
            public readonly List<string> Differs = new List<string>();
            /// <summary>長さ・要素数・null の非対称（構造が落ちている）。</summary>
            public readonly List<string> Shape = new List<string>();
            /// <summary>深さ上限で降りきれなかった経路。</summary>
            public readonly List<string> TooDeep = new List<string>();

            public int Defects => Differs.Count + Shape.Count + TooDeep.Count;

            public string Describe(int max = 40)
            {
                var sb = new StringBuilder();
                sb.Append("母集団（比較した葉）= ").Append(Slots.ToString(CultureInfo.InvariantCulture));
                Sec(sb, "値が違う", Differs, max); Sec(sb, "構造が違う", Shape, max); Sec(sb, "降りきれない", TooDeep, max);
                return sb.ToString();
            }
            private static void Sec(StringBuilder sb, string t, List<string> xs, int max)
            {
                if (xs.Count == 0) return;
                sb.Append("\n── ").Append(t).Append("（").Append(xs.Count).Append(" 件）──");
                for (int i = 0; i < xs.Count && i < max; i++) sb.Append("\n  ").Append(xs[i]);
                if (xs.Count > max) sb.Append("\n  … 他 ").Append(xs.Count - max).Append(" 件");
            }
        }

        public static DiffReport Compare(WorldState a, WorldState b)
        {
            var r = new DiffReport();
            CompareFields(typeof(WorldState), a, b, "WorldState", r, 0);
            return r;
        }

        private static void CompareValue(Type t, object? a, object? b, string path, DiffReport r, int depth)
        {
            if (depth > MaxDepth) { r.TooDeep.Add(path); return; }

            Type? un = Nullable.GetUnderlyingType(t);
            if (un is not null)
            {
                bool an = a is null, bn = b is null;
                if (an != bn) { r.Shape.Add(path + " : Nullable の有無が違う（" + (an ? "元 null" : "往復後 null") + "）"); return; }
                if (an) { r.Slots++; return; }
                CompareValue(un, a, b, path, r, depth + 1); return;
            }

            if (t.IsPrimitive || t.IsEnum || t == typeof(string))
            {
                r.Slots++;
                if (!Equals(a, b)) r.Differs.Add($"{path} : 元 {Show(a)} ≠ 往復後 {Show(b)}");
                return;
            }

            if (!t.IsValueType)
            {
                bool an = a is null, bn = b is null;
                if (an != bn) { r.Shape.Add(path + " : " + (an ? "元が null" : "往復後が null")); return; }
                if (an) { r.Slots++; return; }
                Type ra = a!.GetType();
                if (ra != b!.GetType()) { r.Shape.Add(path + " : 実行時型が違う"); return; }
                if (ra.IsArray)
                {
                    var aa = (Array)a; var bb = (Array)b;
                    if (aa.Length != bb.Length) { r.Shape.Add($"{path} : 長さ {aa.Length} ≠ {bb.Length}"); return; }
                    Type et = ra.GetElementType()!;
                    for (int i = 0; i < aa.Length; i++)
                        CompareValue(et, aa.GetValue(i), bb.GetValue(i), path + "[" + i + "]", r, depth + 1);
                    return;
                }
                if (StateGraph.IsIndexedList(ra, out Type le))
                {
                    var al = (IList)a; var bl = (IList)b;
                    if (al.Count != bl.Count) { r.Shape.Add($"{path} : 要素数 {al.Count} ≠ {bl.Count}"); return; }
                    for (int i = 0; i < al.Count; i++)
                        CompareValue(le, al[i], bl[i], path + "[" + i + "]", r, depth + 1);
                    return;
                }
                CompareFields(ra, a, b, path, r, depth);
                return;
            }

            CompareFields(t, a, b, path, r, depth);   // 構造体
        }

        private static void CompareFields(Type t, object? a, object? b, string path, DiffReport r, int depth)
        {
            FieldInfo[] fs = StateGraph.InstanceFields(t);
            for (int i = 0; i < fs.Length; i++)
            {
                FieldInfo f = fs[i];
                if (f.IsLiteral || f.IsStatic) continue;
                CompareValue(f.FieldType, f.GetValue(a), f.GetValue(b), path + "." + Pretty(f.Name), r, depth + 1);
            }
        }

        public static int NullifyOptionals(object? o, int depth = 0)
        {
            if (o is null || depth > MaxDepth) return 0;
            Type rt = o.GetType();
            if (rt.IsPrimitive || rt.IsEnum || rt == typeof(string)) return 0;
            if (rt.IsArray) return NullifyCollection((Array)o, rt.GetElementType()!, depth);
            if (StateGraph.IsIndexedList(rt, out Type le)) return NullifyCollection((IList)o, le, depth);

            int n = 0;
            FieldInfo[] fs = StateGraph.InstanceFields(rt);
            for (int i = 0; i < fs.Length; i++)
            {
                FieldInfo f = fs[i];
                if (f.IsLiteral || f.IsStatic) continue;
                if (Nullable.GetUnderlyingType(f.FieldType) is not null)
                {
                    if (f.GetValue(o) is not null) { try { f.SetValue(o, null); n++; } catch { } }
                    continue;
                }
                object? v = f.GetValue(o);
                if (v is null) continue;
                if (f.FieldType.IsValueType)
                {
                    object box = v;
                    int k = NullifyOptionals(box, depth + 1);
                    if (k > 0) { try { f.SetValue(o, box); n += k; } catch { } }
                }
                else n += NullifyOptionals(v, depth + 1);
            }
            return n;
        }

        private static int NullifyCollection(object coll, Type elem, int depth)
        {
            int n = 0;
            if (coll is Array arr)
            {
                for (int i = 0; i < arr.Length; i++)
                {
                    object? e = arr.GetValue(i);
                    if (e is null) continue;
                    int k = NullifyOptionals(e, depth + 1);
                    if (k > 0) { arr.SetValue(e, i); n += k; }     // 箱を書き戻す（値型要素）
                }
                return n;
            }
            var l = (IList)coll;
            for (int i = 0; i < l.Count; i++)
            {
                object? e = l[i];
                if (e is null) continue;
                int k = NullifyOptionals(e, depth + 1);
                if (k > 0) { l[i] = e; n += k; }
            }
            return n;
        }

        /// <summary>グラフに現れる (宣言型, フィールド) の全数。**母集団の導出そのもの。**</summary>
        public static List<(Type Owner, FieldInfo Field)> MemberCensus(WorldState s)
        {
            var seen = new HashSet<string>(StringComparer.Ordinal);
            var outp = new List<(Type, FieldInfo)>();
            CensusWalk(typeof(WorldState), s, seen, outp, 0);
            return outp;
        }

        private static void CensusWalk(Type t, object? o, HashSet<string> seen, List<(Type, FieldInfo)> outp, int depth)
        {
            if (depth > MaxDepth || o is null) return;
            Type rt = t.IsValueType ? t : o.GetType();
            if (Nullable.GetUnderlyingType(rt) is Type un) { CensusWalk(un, o, seen, outp, depth + 1); return; }
            if (rt.IsPrimitive || rt.IsEnum || rt == typeof(string)) return;
            if (rt.IsArray)
            {
                var arr = (Array)o;
                if (arr.Length > 0) CensusWalk(rt.GetElementType()!, arr.GetValue(0), seen, outp, depth + 1);
                return;
            }
            if (StateGraph.IsIndexedList(rt, out Type le))
            {
                var l = (IList)o;
                if (l.Count > 0) CensusWalk(le, l[0], seen, outp, depth + 1);
                return;
            }
            FieldInfo[] fs = StateGraph.InstanceFields(rt);
            for (int i = 0; i < fs.Length; i++)
            {
                FieldInfo f = fs[i];
                if (f.IsLiteral || f.IsStatic) continue;
                if (seen.Add(rt.FullName + "::" + f.Name)) outp.Add((rt, f));
                CensusWalk(f.FieldType, f.GetValue(o), seen, outp, depth + 1);
            }
        }

        /// <summary>
        /// **「codec がこのフィールドを運んでいない」状態を再現する。**
        /// 読込は `new WorldState()` から始まるので、載っていないフィールドは
        /// **コンストラクタの初期値**のまま残る。∴ 変異体は「その初期値へ戻す」ことで作る。
        /// 最初に見つかった 1 箇所だけを戻す（戻せたら `true`）。
        /// </summary>
        public static bool ResetFirst(object? o, Type owner, FieldInfo field, object? initial, int depth = 0)
        {
            if (depth > MaxDepth || o is null) return false;
            Type rt = o.GetType();
            if (rt.IsArray)
            {
                var arr = (Array)o;
                for (int i = 0; i < arr.Length; i++)
                {
                    object? e = arr.GetValue(i);
                    if (e is null) continue;
                    if (ResetIn(e, owner, field, initial, depth, out object? repl)) { arr.SetValue(repl, i); return true; }
                }
                return false;
            }
            if (StateGraph.IsIndexedList(rt, out _))
            {
                var l = (IList)o;
                for (int i = 0; i < l.Count; i++)
                {
                    object? e = l[i];
                    if (e is null) continue;
                    if (ResetIn(e, owner, field, initial, depth, out object? repl)) { l[i] = repl; return true; }
                }
                return false;
            }
            return ResetIn(o, owner, field, initial, depth, out _);
        }

        private static bool ResetIn(object o, Type owner, FieldInfo field, object? initial, int depth, out object? box)
        {
            box = o;
            Type rt = o.GetType();
            if (rt == owner)
            {
                try { field.SetValue(box, initial); return true; } catch { return false; }
            }
            if (rt.IsPrimitive || rt.IsEnum || rt == typeof(string)) return false;
            if (rt.IsArray || StateGraph.IsIndexedList(rt, out _)) return ResetFirst(o, owner, field, initial, depth + 1);
            FieldInfo[] fs = StateGraph.InstanceFields(rt);
            for (int i = 0; i < fs.Length; i++)
            {
                FieldInfo f = fs[i];
                if (f.IsLiteral || f.IsStatic) continue;
                object? v = f.GetValue(box);
                if (v is null) continue;
                if (v.GetType().IsValueType)
                {
                    if (ResetIn(v, owner, field, initial, depth + 1, out object? nb))
                    { try { f.SetValue(box, nb); } catch { return false; } return true; }
                }
                else if (ResetFirst(v, owner, field, initial, depth + 1)) return true;
            }
            return false;
        }

        public static string LayoutFingerprint(WorldState fixture, out string canonical, out int lines)
        {
            var sb = new StringBuilder();
            int n = 0;

            FieldInfo[] top = StateGraph.InstanceFields(typeof(WorldState));
            for (int i = 0; i < top.Length; i++)
            {
                if (top[i].IsLiteral || top[i].IsStatic) continue;
                sb.Append("T|").Append(Pretty(top[i].Name)).Append('|')
                  .Append(top[i].FieldType.FullName).Append('\n');
                n++;
            }

            List<(Type Owner, FieldInfo Field)> census = MemberCensus(fixture);
            for (int i = 0; i < census.Count; i++)
            {
                if (census[i].Owner == typeof(WorldState)) continue;
                sb.Append("E|").Append(census[i].Owner.FullName).Append("::")
                  .Append(Pretty(census[i].Field.Name)).Append('|')
                  .Append(census[i].Field.FieldType.FullName).Append('\n');
                n++;
            }

            (int Id, string Name, byte[] Bytes)[] segs = Carrier.Persistence.Serializer.ToFieldSegments(fixture);
            for (int i = 0; i < segs.Length; i++)
            {
                sb.Append("S|").Append(segs[i].Id.ToString(CultureInfo.InvariantCulture)).Append('|')
                  .Append(segs[i].Name).Append('|')
                  .Append(segs[i].Bytes.Length.ToString(CultureInfo.InvariantCulture)).Append('\n');
                n++;
            }

            canonical = sb.ToString();
            lines = n;
            using var sha = System.Security.Cryptography.SHA256.Create();
            byte[] h = sha.ComputeHash(Encoding.UTF8.GetBytes(canonical));
            var hex = new StringBuilder(h.Length * 2);
            for (int i = 0; i < h.Length; i++) hex.Append(h[i].ToString("x2", CultureInfo.InvariantCulture));
            return hex.ToString();
        }

        internal static string Pretty(string n)
        {
            int lt = n.IndexOf('<'), gt = n.IndexOf('>');
            return (lt == 0 && gt > 1) ? n.Substring(1, gt - 1) : n;
        }
        private static string Nm(Type t) => t.FullName ?? t.Name;
        private static string Show(object? v) => v is null ? "null" : v.ToString() ?? "?";
    }

    public sealed class SerializationCoverageTests
    {
        private readonly ITestOutputHelper _out;
        public SerializationCoverageTests(ITestOutputHelper o) { _out = o; }

        private WorldState Filled()
        {
            WorldState s = WorldState.CreateMinimal(4242);
            StateFill.FillReport r = StateFill.Fill(s);
            Assert.True(r.Unfillable.Count == 0,
                "埋められない状態がある（除外せず落とす。直列化の規則を決めてから通すこと）:\n  "
                + string.Join("\n  ", r.Unfillable));
            Assert.True(r.NotWritable.Count == 0,
                "書き込めない状態がある（充填が届いていない）:\n  " + string.Join("\n  ", r.NotWritable));
            Assert.True(r.Leaves > 1000, $"充填した葉が {r.Leaves} 件しかない（充填器が全数を回っていない）");
            GovernanceFixture.ForCoverage(s);
            return s;
        }

        [Fact]
        public void CP10_EveryGameStateField_SurvivesTheRoundTrip_MeasuredByCoverageNotByPath()
        {
            WorldState s = Filled();
            byte[] bytes = Carrier.Persistence.Serializer.ToCanonicalBytes(s);
            WorldState back = Carrier.Persistence.Serializer.FromCanonicalBytes(bytes);

            StateFill.DiffReport d = StateFill.Compare(s, back);
            _out.WriteLine("[CP-10] " + d.Describe());

            // 0 件合格の防止: 母集団は反射で導出した下限を必ず上回る
            int topLevel = StateGraph.InstanceFields(typeof(WorldState)).Length;
            Assert.True(topLevel > 0, "反射がフィールドを 1 つも拾えていない");
            Assert.True(d.Slots > topLevel,
                $"母集団 {d.Slots} がトップレベル {topLevel} を超えていない ＝ 入れ子へ降りていない");

            Assert.True(d.Defects == 0, "往復で失われた状態がある:\n" + d.Describe());
        }

        [Fact]
        public void CP11_FiringProof_DroppingAnyOneFieldFromTheCodec_IsAlwaysCaught()
        {
            WorldState s = Filled();
            byte[] bytes = Carrier.Persistence.Serializer.ToCanonicalBytes(s);
            var fresh = new WorldState();

            List<(Type Owner, FieldInfo Field)> census = StateFill.MemberCensus(s);
            Assert.True(census.Count > 100, $"母集団が {census.Count} 件しかない（census が回っていない）");

            var undetected = new List<string>();
            int detected = 0;
            for (int i = 0; i < census.Count; i++)
            {
                (Type owner, FieldInfo f) = census[i];
                WorldState mutant = Carrier.Persistence.Serializer.FromCanonicalBytes(bytes);

                // 「載っていない」＝ 読込開始時の値のまま
                object? initial = owner == typeof(WorldState)
                    ? f.GetValue(fresh)
                    : (f.FieldType.IsValueType ? Activator.CreateInstance(f.FieldType) : null);

                if (!StateFill.ResetFirst(mutant, owner, f, initial))
                { undetected.Add($"{owner.Name}.{StateFill.Pretty(f.Name)} : 変異を適用できない"); continue; }

                StateFill.DiffReport d = StateFill.Compare(s, mutant);
                if (d.Defects > 0) detected++;
                else undetected.Add($"{owner.Name}.{StateFill.Pretty(f.Name)} : 落とせない");
            }

            _out.WriteLine($"[CP-11] 母集団 {census.Count} メンバ / 検出 {detected} / 未検出 {undetected.Count}");
            Assert.True(undetected.Count == 0,
                "codec から外しても検査が落ちないメンバがある（充填器か比較器の穴）:\n  "
                + string.Join("\n  ", undetected));
            Assert.Equal(census.Count, detected);
        }

        [Fact]
        public void CP12_TheMachineCensus_CoversTheHandMaintainedCount_WithoutTrustingIt()
        {
            WorldState s = Filled();
            List<(Type Owner, FieldInfo Field)> census = StateFill.MemberCensus(s);

            int topLevel = 0, entity = 0;
            var types = new HashSet<Type>();
            for (int i = 0; i < census.Count; i++)
            {
                if (census[i].Owner == typeof(WorldState)) topLevel++;
                else { entity++; types.Add(census[i].Owner); }
            }
            _out.WriteLine($"[CP-12] 反射の母集団: トップレベル {topLevel} ／ エンティティ側 {entity}"
                         + $"（{types.Count} 型）／ 合計 {census.Count}");

            // 人が保守している表（ManifestTests）の主張: トップレベル 104〜106・エンティティ 14 型 85
            Assert.True(topLevel >= 104, $"トップレベルの母集団が {topLevel}（員数表の 104 を下回る）");
            Assert.True(entity >= 85, $"エンティティ側の母集団が {entity}（員数表の 85 を下回る）");
        }

        [Fact]
        public void CP13_TheNullSideOfEveryOptional_AlsoSurvivesTheRoundTrip()
        {
            WorldState s = Filled();
            int nulled = StateFill.NullifyOptionals(s);
            _out.WriteLine($"[CP-13] null にした Nullable スロット = {nulled}");
            Assert.True(nulled > 0, "Nullable のスロットが 1 つも見つからない（走査が届いていない ＝ 0 件合格）");

            WorldState back = Carrier.Persistence.Serializer.FromCanonicalBytes(
                Carrier.Persistence.Serializer.ToCanonicalBytes(s));

            StateFill.DiffReport d = StateFill.Compare(s, back);
            _out.WriteLine("[CP-13] " + d.Describe());
            Assert.True(d.Defects == 0, "任意項目の null 側が往復で失われた:\n" + d.Describe());
        }

        private static readonly Dictionary<int, string> RecordedFingerprints = new Dictionary<int, string>
        {
            [2] = "de064be96c187c66266bdf68401e0666910f3d2a1c65a2b813c70f0664897323",
            [3] = "4f08f8114d31659d354dcdf33b6e4bb5e3f7a27868bdc2ffa11d7b87a46e35dc",
            [4] = "3c16cacceb73c965662a17a9ed0013c8bf76e64fb7fa11cfe14b681a644887ff",
            // 版 5: Phase C① `C-07 SwitchGeneration` の実装として `#108 target_gen_mix` を
            // 末尾追記した後のレイアウト（判定記録 92）。入力 306 行 ＝ 版 4 の 304 行 ＋ 2。
            // **機械が出した値を貼っただけである**（人が計算していない）。
            [5] = "fcb46ae17bd020260ce2858b813ce7f1edcfced0e92aa9add141c97803dbc594",
            // 版 6: Phase C①-2 `C-18 AcceptRemedyOrWithdraw` の実装として `MergerCase`
            // （#66 merger_pending の要素）へ 7〜10（`DivestBp`／`Buyer`／`RequiresLicenseSurrender`／
            // `SurrenderedLicense`）を末尾追記した後のレイアウト（判定記録 93）。
            // トップレベルの `[Field]` 番号は増えていない（既存 #66 の要素構造が変わっただけ）が、
            // `MergerCase` はエンティティ側の反射母集団に含まれるため指紋は動く。
            // 入力 310 行 ＝ 版 5 の 306 行 ＋ 4（`E|` 側 4 フィールド分。`S|` 側は断片長のみ変化し行数は増えない）。
            // **機械が出した値を貼っただけである**（人が計算していない）。
            [6] = "d84284cd7dbe08cbe7f778f41fbda1b58f6d12bc390b94d455d31b503a51f0ef",
            // 版 7: Phase C⑦ 実績（A-07／A-20）の実装として `#109 credit_streak`・
            // `#110 auction_loss_recovery` を末尾追記した後のレイアウト（判定記録 101）。
            // 入力 316 行 ＝ 版 6 の 310 行 ＋ 6（トップレベル 2 フィールド分 ＋ `AuctionLossRecovery`
            // 複合型の内訳 2 メンバ分 ＋ codec 断片長の変化分）。
            // **機械が出した値を貼っただけである**（人が計算していない）。
            [7] = "52a80405814f9eeaf0d2c43cb95e4e7f5825e36fded7aa08f980c763b2fc3671",
            [8] = "0cee34317b7112d99b251a5e7b51b6d299cfa6e8727d94b66c78ace56936ffcd",
            [9] = "43c569d41672ee1637a94f901a44e9122549f7a516f2e655cfcc848a5c6c2c0f",
            [10] = "b9e0783e90d5aba48b43ef148fbc5dc32edb74b74d07a0213f2182eee911063b",
            [11] = "ec41b93c3280377f769215add09050b694e0e6940ecd692f396a06013af97df3",
            [12] = "cfe1053f2c641a953f7517b672504303500150ef57b4e36e4a5011af19535577",
            [13] = "d2a411317fdef90bb516792664482c980193fbf6cd721ae1045c77f04baea7de",
            [14] = "acc63af9e805cd81543d97da522970a1bdd996b9ccf214c2dc51b9c5ddca85a7",
            [15] = "c52b50a4eedb246e18ff38b6ffc4cfbfab15ab7e97a628b4544018b6907bfe18",
            // 版 16: `#124 equity_issue_count`（Challenge C-3。バッチ `batch-c3c4-unblock`）を
            // 末尾追記した後のレイアウト。トップレベルに `int` 1本が加わるのみ
            // （新設エンティティ型は無い。版15と同型の変化）。
            // **機械が出した値を貼っただけである**（人が計算していない）。
            [16] = "0c276a5139a57703b27ee45fe22d762ae74467e87cde2390f9f9be438a9a96c9",
            [17] = "e5f032aaedec0b46db0ddf6ad6c22424ce7702a05f514437dd28442c81285daf",
            [18] = "e5f032aaedec0b46db0ddf6ad6c22424ce7702a05f514437dd28442c81285daf",
            [19] = "6f11dc437fba7d35ec1091396ffaa942bb057afdb46ce03ff0a1eb6156607e09",
            [20] = "08637da1083e3003c3766730610ad66a3961d8fe0623540d29ad5d079c01ad94",
            // 版 21: `#128 fiscal_plan`（年度計画・取締役の信任・解職議案）を末尾追記した後のレイアウト。機械が出した値を貼っただけである。
            [21] = "b61a181b50fb3d148a8bc9da2658fc6a58c837f7fcf1a60ce251341dc201913e",
            // 版 22: FiscalPlanState に PlanFixedBase・PlanCycleYear（基準 b の 3 年固定）を末尾追記。機械が出した値を貼っただけである。
            [22] = "ea06c66765013f45fa03f29fe1e2e479a65c616b5e8406240717e92da0481b71",
            // 版 23: FiscalPlanState に JudgedYears・MissedYears・LossConcern（短縮モードの終わりの年度判定の履歴・経路 B の予告）を末尾追記。機械が出した値を貼っただけである。
            [23] = "bab1c83036991e6d7db47770587d4e70078fd3f2141b99386d660540ef2f0b88",
            // 版 24: OfficerState に TenureQuarters・Specialist・Honesty・Diligence、OfficerReviewCapacity に UsedFraction、DepartmentState に ProposalWorkAvailable・Consumed、ProposalState に §6 の変更・訂正・事後・隠れた誤りの欄、GovernanceState に ControlRatings・RatingApplications・HiddenChecks・EmergencyRules を末尾追記（R-041 部長の増員と稟議 §6 の統合）、ProposalState に ReturnCardId（差し戻しの理由の札）を末尾追記。機械が出した値を貼っただけである。
            [24] = "0c03e1485fd011b7914bccc2cf011e3efc63efd6ba772db5540d7741bfde6a8e",
            // 版 25: DepartmentState に ProposalWorkOverdraft（改訂の起案点の借越・54 点の 105）を末尾追記。機械が出した値を貼っただけである。
            [25] = "1fef68d3b30c010dcd6d126541e3edc12fe37ca6afc7ca69981e9f6a413b9d83",
            // 版 26: License に BookCost・BookAmort（免許ごとの取得原価と償却累計・answer-redo の S3）を末尾追記。機械が出した値を貼っただけである。
            [26] = "667add06da4ebd2552e5f3b339cd8ee6151ebb684143ebb8e9feff80f0f8da2f",
            // 版 27: #129 ocf_ma4・#130 icf_ma4・#131 subs_hist9（会社別の CF と加入者の履歴・answer-pbr の T1）を末尾追記。機械が出した値を貼っただけである。
            [27] = "5073779a300f5b316c7db9fc0b9012b87d6654e1944a52204caf65bfdaec3c0d",
            // 版 28: #132 dep_sched（設備の償却予定の輪・answer-genmix の A）を末尾追記。機械が出した値を貼っただけである。
            [28] = "b72b9fbde20a8414c80405d202a9be117f69d1965d14875dd0250756c84479e7",
            // 版 29: #132 dep_sched を会社×40 からセル（会社×市場×世代）×40 へ（answer-w3 の W2）。機械が出した値を貼っただけである。
            [29] = "8d10f74da4f908f9389ca5243cad3bb9bf4527a41d083f52ee032b0faf4dbb53",
            // 版 30: DepartmentState に LastCauseAverage（前の期の平均原因値・ringi-spec §11.2 の原因改善幅）を末尾追記。機械が出した値を貼っただけである。
            [30] = "03ab7ed0c59fdf3862c8054b143164aae65a1c7d5df3e8fa07868432898cb645",
            // 版 31: #133 stations（局の物量・r6）を末尾追記。機械が出した値を貼っただけである。
            [31] = "34853b4cdc3e943182051d207c9da9a28d4c123683d227ec9814ec6d07cc625e",
            // 版 32: #134 lease_rent（売って借り戻した設備の賃料・c65f9ee3 k6）を末尾追記。機械が出した値を貼っただけである。
            [32] = "d6c6c63deea9af2430b8bc63df4dc2e4383d6a28101f1ecfce0f626876bfc5df",
            // 版 33: ProposalState に PresidentRequested（社長指示）、GovernanceState に PendingRequests（持ち越した頼み）を末尾追記（20261121-e9d2ddff）。機械が出した値を貼っただけである。
            [33] = "5df3ad746e9a890a48a214a15e007f5603944a8e026b3e3f0eb690b30627cf93",
            // 版 34: #135 demand_scale_pct（国の大きさ・20261121-e7a18369）を末尾追記。機械が出した値を貼っただけである。
            [34] = "41f1f9a976755ed3442e9a62269c028bec4598752cd691874537357402cfe4c7",
            // 版 35: FiscalPlanState に DaQuarter（今年度の四半期ごとの償却・EBITDA の柱・20261122-70a69eed）を末尾追記。機械が出した値を貼っただけである。
            [35] = "6e9eca1dac79e1c3d0a176090a02683ac793bebc41b993d87690123983843c4a",
            [36] = "24e412aa4aabb218f14ff00fcd107b91a76e584f46614f4027dda565fa6e07ef",
            // 版 37: #137 series_keys（系列の起案の鍵・却下の抑止・20261114-e6c35f3a k1）を末尾追記。機械が出した値を貼っただけである。
            [37] = "11f183dbaa1558867dfc920f4fc887f473c5f0ac76b9f996abe8533f9f4633da",
            // 版 38: #138 award（年次表彰の年の積み上げと記録・20261125-d456931b）を末尾追記。任意欄なので版 37 のセーブは表彰の記録なしで読める。機械が出した値を貼っただけである。
            [38] = "1f008887aaa11d20c00ad498298a1151f25e2242c28f9fa1e36f89095e0aac5a",
            // 版 39: #139 staffing（部署の着任と研修中）・#140 voice_replies（声への部長の返事）を末尾追記（20261125-d456931b k2）。任意欄なので版 35〜38 のセーブは行なしで読める。機械が出した値を貼っただけである。
            [39] = "ca6d4020afe3343ab1f10bf15bd012b3153f90fe99cfdde2e9102ab9c2cd8960",
            // 版 40: #141 hire_candidates（中途の課長採用の候補の表）・#142 officer_people（席の表に無い役員の人物キー）を末尾追記（20261125-d456931b k1）。任意欄なので版 35〜39 のセーブは行なしで読める。旧セーブには型 21 の初期規程を PostLoadFixups[40] で足す。機械が出した値を貼っただけである。
            [40] = "1ad03d8c984f40105520f8d7ceda643a98ff6dcf9afb99ee50bd123da5a1a31a",
            // 版 41: 年次表彰の売上の年（任意欄 #144・判断 20261125-cc611ff1）
            [41] = "a731b5f018951a89707efa4a04bb97ac365582d414ab9f2f70794882adbf5e59",
            // 版 42: #143 misconduct（裏の手の状態・misconduct.md §10）。任意欄なので版 41 のセーブは null で読める。さらに #145 tax_ytd・#146 tax_loss_carry（法人税の年度計算と欠損金の繰越）を末尾追記。未出荷なので版は据え置いた。機械が出した値を貼っただけである。
            [42] = "d84f9cef8670c7e62bbb3b1db342af2a080766482c938f4033e9371ca4f93ebf",
            [43] = "a6ed44b6218d51b19ac7490a65ec08f2439bcb838b647aefa25eff2a0fabd283",
            [44] = "ab60613d4735df34c808587eb1371e87a0acf044f7115cedff065e7d160c02c8",
            // 版 45: #149 bidder_suspended_until（入札資格停止・AUC-8c ③）を任意欄で追記。版 44 のセーブは停止なしで読める。機械が出した値を貼っただけである。
            [45] = "c1887a13e6946542d4e578d25ca80b3e62a3ea078c691f723c59accc44265c06",
            // 版 46: #150 late_entrant_gen（後発事業者枠の適格を告知で固めた世代・AUC-27c）を任意欄で追記。版 45 のセーブは枠なしで読める。機械が出した値を貼っただけである。
            [46] = "2d767d1263f2a02f33bacc84afe801de1d4e1635a613837c640def6d2484a8e0",
            // 版 47: #151 share_lead_streak（FR-113 の首位の連続・20261210-bcd2d1d1）を任意欄で追記。版 46 のセーブは 0 で読める。機械が出した値を貼っただけである。
            [47] = "e7ace92b9a5c334db587134b3a7b44e2c7e3a7824e4b405e8e6cd217c25e44f6",
            // 版 48: #152 second_chance（AUC-17f の世代の印と予告中・k86）を任意欄で追記。版 47 のセーブは今の世代以下を済みにして読める（PostLoadFixups[48]）。機械が出した値を貼っただけである。
            [48] = "3a04fcde0fca2cc11e6ff1d315315dded9dff7f1f63d30e1c70e88e42b1b07a1",
            // 版 49: #153 regime_waits（政権待ちの印と回した事・PL-13〜15・k77）を任意欄で追記。版 48 のセーブは空のリストで読める。機械が出した値を貼っただけである。
            [49] = "3dc1455b1fef8c8ff1f878b54bd7b710047b7e0c91186dc9d2752641f72b8da6",
        };

        [Fact]
        public void CP14_ChangingTheLayout_WithoutBumpingSchemaVersion_Fails()
        {
            WorldState s = Filled();
            string fp = StateFill.LayoutFingerprint(s, out string canonical, out int lines);
            _out.WriteLine($"[CP-14] schemaVersion={Carrier.Persistence.SaveFile.SchemaVersion} "
                         + $"fingerprint={fp} (入力 {lines} 行 / {canonical.Length} 文字)");

            // 0 件合格の防止: 指紋の入力が空でも SHA256 は値を返す
            Assert.True(lines > 200, $"指紋の入力が {lines} 行しかない（導出が壊れている）");

            int v = Carrier.Persistence.SaveFile.SchemaVersion;
            Assert.True(RecordedFingerprints.ContainsKey(v),
                $"schemaVersion={v} の指紋が記録されていない。\n"
                + $"版を上げたら、機械が出したこの指紋を RecordedFingerprints[{v}] に貼ること:\n  {fp}");

            Assert.True(RecordedFingerprints[v] == fp,
                "**セーブのレイアウトが変わったのに schemaVersion が据え置きである。**\n"
                + $"  記録（版 {v}）: {RecordedFingerprints[v]}\n"
                + $"  現物         : {fp}\n"
                + "手順: (1) `SaveFile.SchemaVersion` を " + (v + 1) + " に上げる  "
                + "(2) `RecordedFingerprints` に [" + (v + 1) + "] = 上の現物 を追加する  "
                + "(3) 旧版セーブの移行が要るかを判定記録に書く（→ D2-45 第 3 項・Phase 6）。\n"
                + "**版を上げずに指紋だけ書き換えてはならない** —— それは旧セーブを黙って壊す。");
        }

        /// <summary>
        /// **`CP-15` —— 指紋の入力が、全 codec と全メンバを覆っている。**
        ///
        /// 指紋そのものは SHA256 なので「値が変われば違う」のは自明である。
        /// **本当の危険は入力の取りこぼし** —— codec を 1 本数え落とした導出は、
        /// **その codec が変わっても指紋が動かない。**∴ 入力の被覆を数で固定する。
        /// </summary>
        [Fact]
        public void CP15_TheFingerprintInput_CoversEveryCodecAndEveryMember()
        {
            WorldState s = Filled();
            StateFill.LayoutFingerprint(s, out string canonical, out int lines);

            int topLevel = 0, entity = 0;
            List<(Type Owner, FieldInfo Field)> census = StateFill.MemberCensus(s);
            for (int i = 0; i < census.Count; i++)
                if (census[i].Owner == typeof(WorldState)) topLevel++; else entity++;
            int segs = Carrier.Persistence.Serializer.ToFieldSegments(s).Length;

            // 指紋の入力行数 ＝ トップレベル ＋ エンティティ側 ＋ 断片数（過不足なく）
            int expected = StateGraph.InstanceFields(typeof(WorldState)).Length + entity + segs;
            _out.WriteLine($"[CP-15] 指紋の入力 {lines} 行 = トップレベル {topLevel} + エンティティ {entity} + 断片 {segs}");
            Assert.Equal(expected, lines);

            // 各層が実際に 1 行以上入っていること（層ごと丸ごと落ちていないか）
            Assert.Contains("\nT|", "\n" + canonical);
            Assert.Contains("\nE|", "\n" + canonical);
            Assert.Contains("\nS|", "\n" + canonical);
            Assert.True(segs > 100, $"断片が {segs} 本しかない（codec の列挙が壊れている）");
        }

        [Fact]
        public void CP16_AGenuineOldSave_IsRejected_WithADiagnosableMessage()
        {
            byte[] v1 = Convert.FromBase64String(OldSaveV1B64);
            Assert.Equal(1, BitConverter.ToInt32(v1, 6));          // 現物が版 1 であることの確認
            Assert.True(Carrier.Persistence.SaveFile.SchemaVersion > 1, "本体の版が上がっていない");

            Carrier.Persistence.SaveFile.DecodeResult r = Carrier.Persistence.SaveFile.Decode(v1);
            _out.WriteLine($"[CP-16] ChecksumOk={r.ChecksumOk} SchemaMismatch={r.SchemaMismatch} "
                         + $"File={r.FileSchemaVersion} Expected={r.ExpectedSchemaVersion}");
            _out.WriteLine("[CP-16] Error: " + r.Error);

            Assert.True(r.ChecksumOk, "現物のセーブが改変扱いされた（checksum が通っていない）");
            Assert.True(r.SchemaMismatch, "版の不一致が機械で判定できていない");
            Assert.Equal(1, r.FileSchemaVersion);
            Assert.Equal(Carrier.Persistence.SaveFile.SchemaVersion, r.ExpectedSchemaVersion);

            // **黙って部分的に読み込ませない**
            Assert.Null(r.State);

            // 診断可能であること: どの版か・何が違うか・どうなるかが文言に出ている
            Assert.NotNull(r.Error);
            Assert.Contains("schemaVersion=1", r.Error!);
            Assert.Contains(Carrier.Persistence.SaveFile.SchemaVersion.ToString(), r.Error!);
            Assert.Contains("古い版", r.Error!);
        }

        private const string OldSaveV1B64 =
              "Q1JSUwEAAQAAAE0xLVBST0JFLTAwMDAwMDEAAAAAVwIAAAAAAADUpDTB6CjknLre9CJOgIcklv2QOgatJs1N48Rh6zdDFe3dV3LT"
            + "UBTGcQlCCS2h994DofdqQu81gaGXhLIJVsASeGGGFbEEXtgAvHMkfzc5nvFIcq4hTvL/zZyceyUfjeIZ27KkOU6TJOmeaX/MjHpK"
            + "NE26lGdZzLWYnU3maGG+JOh243luPN+NF1gscfNOsdDi80TvBID/apEFr3tgeumx4HUPTC+9/svLOCy2+NGmfQEAIFZ2To3PJQBA"
            + "p1hqwecSAKBTLLPom+idmIKWW/C8tt8K5ZW6E6eZVQXrVhesa2ZNi49fa9GftlAAAACAlqzTfQy1n+M76FqvvMHiG889ACQbdQ5j"
            + "stgUeT/b5sj6LZH1Wy2+c94AAAAAAEZti/yetb1C/Q6dV5zqdlZ4LnZVeEyR3SXr+yK3vyeyfm9kfX9k/b7I+v0WXyLqAaAM7zEA"
            + "/qWy46ADbnxQ+ZBbdlj5SFhw1LVtK3LMjY+HwYkwOKl8Svl0xa2eceOzyueUzyvXlC8oDyhfVL6kfFkN6X7bJSJ/lSjVIXqq9aEN"
            + "XTZPe90kX5uqnd0v9bTrUhu7bPmfdKzlXdrWLV/JFlxVxTW389eVb+g+9GZuKt+KPE6+HVl/J7L+bugYmLvXMKvuftFV2QfKD3U5"
            + "tMyjgnWDFl99H0MAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAiDSk/Fj5ifLTxnZvz1wDvE72PLJL3YvG+peRm3ul/HqS/Rj6"
            + "Gwv3f79tnDb1TnnYYqyz34gqQ8vGtD4IHRM1zXomumnWO9FNs18fz0f1aeiqqOno1uvT9xa1gZ58/EHbKvMxDD65hX8B";

        // ── FR-936 軽量版 —— soft 追記された旧セーブが読める ────────────────

        /// <summary>
        /// **`CP-17`（FR-936 軽量版）—— `SaveFile.PostLoadFixups` は読める全版を過不足なく覆う。**
        ///
        /// `RecordedFingerprints`（`CP-14`）と同じ規律 —— **人が「上げた」と思っても、
        /// エントリを足し忘れれば機械が止める。** `[MinReadableSchemaVersion, SchemaVersion]` の
        /// 集合と `PostLoadFixups.Keys` の集合が**完全に一致すること**を検査する
        /// （片方向だけでは足りない —— 不足は soft 追記の足し忘れ、余剰は
        /// `MinReadableSchemaVersion` を hard 変更で引き上げたときに死んだエントリを
        /// 刈り忘れたことを意味する）。
        /// </summary>
        [Fact]
        public void CP17_PostLoadFixups_CoverExactlyTheReadableVersionRange()
        {
            int min = Carrier.Persistence.SaveFile.MinReadableSchemaVersion;
            int cur = Carrier.Persistence.SaveFile.SchemaVersion;
            Assert.True(min <= cur, "MinReadableSchemaVersion が SchemaVersion を超えている");

            var expected = new HashSet<int>();
            for (int v = min; v <= cur; v++) expected.Add(v);
            var actual = new HashSet<int>(Carrier.Persistence.SaveFile.PostLoadFixups.Keys);

            var missing = expected.Except(actual).OrderBy(x => x).ToArray();
            var extra = actual.Except(expected).OrderBy(x => x).ToArray();
            _out.WriteLine($"[CP-17] 読める範囲=[{min},{cur}] 不足={string.Join(",", missing)} 余剰={string.Join(",", extra)}");

            Assert.True(missing.Length == 0,
                "PostLoadFixups に読める版のエントリが無い（no-op でもここへ足すこと）: " + string.Join(", ", missing));
            Assert.True(extra.Length == 0,
                "PostLoadFixups に読めない版の死んだエントリがある（MinReadableSchemaVersion を上げたら刈ること）: "
                + string.Join(", ", extra));
        }

    }
}
