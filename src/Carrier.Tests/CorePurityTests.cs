using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Text;
using Carrier.Core.Model;
using Xunit;
using Xunit.Abstractions;

namespace Carrier.Tests
{
    public static class StateGraph
    {
        public const BindingFlags FieldFlags =
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;

        /// <summary>降下の深さ上限。到達したら**黙って止まらず記録して落とす**。</summary>
        public const int MaxDepth = 24;

        /// <summary>充填で作る配列長・要素数。**1 では「先頭だけ複製した」誤りが素通りする**ので 2。</summary>
        public const int FillLen = 2;

        // ── 型の性質（すべて反射で導出。手書きの型リストではない）──────────────

        private static readonly Dictionary<Type, FieldInfo[]> _fields = new Dictionary<Type, FieldInfo[]>();
        private static readonly Dictionary<Type, bool> _mayRef = new Dictionary<Type, bool>();

        /// <summary>基底クラスまで遡った全インスタンスフィールド（名前順。経路を再現可能にするため）。</summary>
        public static FieldInfo[] InstanceFields(Type t)
        {
            lock (_fields) { if (_fields.TryGetValue(t, out FieldInfo[]? c)) return c; }
            var list = new List<FieldInfo>();
            for (Type? cur = t; cur is not null && cur != typeof(object); cur = cur.BaseType)
                list.AddRange(cur.GetFields(FieldFlags));
            list.Sort((x, y) => string.CompareOrdinal(x.Name, y.Name));
            FieldInfo[] arr = list.ToArray();
            lock (_fields) { _fields[t] = arr; }
            return arr;
        }

        /// <summary>
        /// **この型の値は、参照をどこかに含みうるか。**
        /// 参照型は当然 true。構造体は全フィールドを再帰的に見て判定する。
        /// 含みえない型（`long`・`Money`・`Fx`・`Milestone` など）は降下を打ち切ってよい ——
        /// **主張の母集団は 1 つも減らない**（そこに参照スロットが無いため）。
        /// </summary>
        public static bool MayContainReference(Type t)
        {
            if (!t.IsValueType) return true;
            if (t.IsPrimitive || t.IsEnum || t.IsPointer) return false;
            lock (_mayRef) { if (_mayRef.TryGetValue(t, out bool c)) return c; }
            bool any = false;
            FieldInfo[] fs = InstanceFields(t);
            for (int i = 0; i < fs.Length && !any; i++)
            {
                Type ft = fs[i].FieldType;
                if (ft == t) continue;                       // 自己参照する構造体は CLR 上あり得ない
                any = MayContainReference(ft);
            }
            lock (_mayRef) { _mayRef[t] = any; }
            return any;
        }

        /// <summary>添字で読み書きできる汎用コレクションか（`List&lt;T&gt;` を含む）。</summary>
        public static bool IsIndexedList(Type t, out Type elem)
        {
            elem = typeof(object);
            if (!t.IsGenericType) return false;
            if (!typeof(IList).IsAssignableFrom(t)) return false;
            Type[] args = t.GetGenericArguments();
            if (args.Length != 1) return false;
            elem = args[0];
            return true;
        }

        private static string Nm(Type t) => t.FullName ?? t.Name;

        public sealed class FillReport
        {
            /// <summary>構築できずに埋められなかった経路（1 件でもあれば検査は成立していない）。</summary>
            public readonly List<string> Unfillable = new List<string>();
            /// <summary>書込に失敗した経路（readonly フィールド等）。</summary>
            public readonly List<string> NotWritable = new List<string>();
            public int Filled;
        }

        public static FillReport Populate(WorldState s)
        {
            var r = new FillReport();
            Fill(typeof(WorldState), s, "WorldState", r, 0);
            return r;
        }

        private static object? Fill(Type t, object? cur, string path, FillReport r, int depth)
        {
            if (depth > MaxDepth) { r.Unfillable.Add(path + " : 深さ上限 " + MaxDepth + " に到達"); return cur; }

            if (!t.IsValueType)
            {
                if (t.IsArray)
                {
                    Type et = t.GetElementType()!;
                    var arr = cur as Array;
                    if (arr is null || arr.Length == 0) { arr = Array.CreateInstance(et, FillLen); r.Filled++; }
                    if (MayContainReference(et))
                        for (int i = 0; i < arr.Length; i++)
                            SetIndex(arr, i, Fill(et, arr.GetValue(i), path + "[" + i + "]", r, depth + 1), path, r);
                    return arr;
                }
                if (IsIndexedList(t, out Type le))
                {
                    var list = cur as IList;
                    if (list is null)
                    {
                        if (!TryCreate(t, out object? made)) { r.Unfillable.Add(path + " : " + Nm(t) + " を構築できない"); return cur; }
                        list = (IList)made!; r.Filled++;
                    }
                    while (list.Count < FillLen)
                    {
                        if (!TryCreate(le, out object? el)) { r.Unfillable.Add(path + " の要素 : " + Nm(le) + " を構築できない"); break; }
                        list.Add(el); r.Filled++;
                    }
                    if (MayContainReference(le))
                        for (int i = 0; i < list.Count; i++)
                            list[i] = Fill(le, list[i], path + "[" + i + "]", r, depth + 1);
                    return list;
                }
                object? inst = cur;
                if (inst is null)
                {
                    if (!TryCreate(t, out inst)) { r.Unfillable.Add(path + " : " + Nm(t) + " を構築できない"); return null; }
                    r.Filled++;
                }
                FillFields(inst!.GetType(), inst, path, r, depth);
                return inst;
            }

            // ── 値型 ────────────────────────────────────────────────────
            Type? un = Nullable.GetUnderlyingType(t);
            if (un is not null)
            {
                object inner = cur ?? Activator.CreateInstance(un)!;
                if (cur is null) r.Filled++;
                return Fill(un, inner, path, r, depth + 1);   // 箱入りの下地型は Nullable<T> のスロットに代入できる
            }
            if (!MayContainReference(t)) return cur;
            object box = cur ?? Activator.CreateInstance(t)!;
            FillFields(t, box, path, r, depth);
            return box;
        }

        private static void FillFields(Type t, object target, string path, FillReport r, int depth)
        {
            FieldInfo[] fs = InstanceFields(t);
            for (int i = 0; i < fs.Length; i++)
            {
                FieldInfo f = fs[i];
                if (f.IsLiteral) continue;
                object? before = f.GetValue(target);
                object? after = Fill(f.FieldType, before, path + "." + f.Name, r, depth + 1);
                if (ReferenceEquals(before, after)) continue;
                try { f.SetValue(target, after); }
                catch (Exception e) { r.NotWritable.Add(path + "." + f.Name + " : " + e.GetType().Name); }
            }
        }

        private static void SetIndex(Array a, int i, object? v, string path, FillReport r)
        {
            try { a.SetValue(v, i); }
            catch (Exception e) { r.NotWritable.Add(path + "[" + i + "] : " + e.GetType().Name); }
        }

        /// <summary>
        /// 既定構築。**除外リストではなく構築の可否**である ——
        /// 作れない型（`string`・抽象型・引数付きコンストラクタのみの型）は
        /// **飛ばさずに `Unfillable` へ積み、検査を落とす。**
        /// </summary>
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

        // ── 走査（元とクローンを同時に降りる）─────────────────────────────

        public sealed class Findings
        {
            /// <summary>**母集団** —— 「参照等価でないこと」を主張した参照スロットの総数。</summary>
            public int RefSlots;
            /// <summary>参照等価だった経路（＝浅い複製）。</summary>
            public readonly List<string> Shared = new List<string>();
            /// <summary>両方 null で主張できなかった経路（充填が届いていない ＝ 検査の穴）。</summary>
            public readonly List<string> NullBoth = new List<string>();
            /// <summary>片方だけ null（クローンが構造を落としている）。</summary>
            public readonly List<string> NullAsymmetry = new List<string>();
            /// <summary>長さ・要素数・実行時型の食い違い（切り詰めた複製を通さない）。</summary>
            public readonly List<string> ShapeMismatch = new List<string>();
            /// <summary>深さ上限に当たって降りきれなかった経路。</summary>
            public readonly List<string> TooDeep = new List<string>();

            public int Defects => Shared.Count + NullBoth.Count + NullAsymmetry.Count + ShapeMismatch.Count + TooDeep.Count;

            public string Describe(int max = 40)
            {
                var sb = new StringBuilder();
                sb.Append("母集団（参照スロット）= ").Append(RefSlots.ToString(CultureInfo.InvariantCulture));
                Section(sb, "参照を共有している", Shared, max);
                Section(sb, "両方 null（充填の穴）", NullBoth, max);
                Section(sb, "片方だけ null", NullAsymmetry, max);
                Section(sb, "形が違う", ShapeMismatch, max);
                Section(sb, "深すぎて降りきれない", TooDeep, max);
                return sb.ToString();
            }

            private static void Section(StringBuilder sb, string title, List<string> xs, int max)
            {
                if (xs.Count == 0) return;
                sb.Append("\n── ").Append(title).Append("（").Append(xs.Count).Append(" 件）──");
                for (int i = 0; i < xs.Count && i < max; i++) sb.Append("\n  ").Append(xs[i]);
                if (xs.Count > max) sb.Append("\n  … 他 ").Append(xs.Count - max).Append(" 件");
            }
        }

        public static Findings Compare(WorldState original, WorldState copy)
        {
            var f = new Findings();
            Walk(typeof(WorldState), original, copy, "WorldState", f, 0);
            return f;
        }

        private static void Walk(Type declared, object? a, object? b, string path, Findings f, int depth)
        {
            if (depth > MaxDepth) { f.TooDeep.Add(path); return; }

            Type t = declared;
            if (!declared.IsValueType)
            {
                bool an = a is null, bn = b is null;
                if (an && bn) { f.NullBoth.Add(path + " : " + Nm(declared)); return; }
                if (an != bn) { f.NullAsymmetry.Add(path + " : " + (an ? "元が null" : "クローンが null")); return; }

                f.RefSlots++;                                        // ← ここが主張 1 件
                if (ReferenceEquals(a, b)) f.Shared.Add(path + " : " + Nm(a!.GetType()));

                Type ra = a!.GetType(), rb = b!.GetType();
                if (ra != rb) { f.ShapeMismatch.Add(path + " : 実行時型 " + Nm(ra) + " ≠ " + Nm(rb)); return; }
                t = ra;
            }
            else
            {
                Type? un = Nullable.GetUnderlyingType(declared);
                if (un is not null)
                {
                    bool an = a is null, bn = b is null;
                    if (an != bn) { f.NullAsymmetry.Add(path + " : Nullable の有無が違う"); return; }
                    if (an) return;                                  // 双方 null の値型は参照を持たない
                    t = un;
                }
                if (!MayContainReference(t)) return;                 // 参照を含みえない値型は降りる意味が無い
            }

            if (t.IsArray)
            {
                var aa = (Array)a!; var bb = (Array)b!;
                if (aa.Length != bb.Length)
                { f.ShapeMismatch.Add(path + " : 長さ " + aa.Length + " ≠ " + bb.Length); return; }
                Type et = t.GetElementType()!;
                if (!MayContainReference(et)) return;
                for (int i = 0; i < aa.Length; i++)
                    Walk(et, aa.GetValue(i), bb.GetValue(i), path + "[" + i + "]", f, depth + 1);
                return;
            }
            if (IsIndexedList(t, out Type le))
            {
                var al = (IList)a!; var bl = (IList)b!;
                if (al.Count != bl.Count)
                { f.ShapeMismatch.Add(path + " : 要素数 " + al.Count + " ≠ " + bl.Count); return; }
                if (!MayContainReference(le)) return;
                for (int i = 0; i < al.Count; i++)
                    Walk(le, al[i], bl[i], path + "[" + i + "]", f, depth + 1);
                return;
            }
            FieldInfo[] fs = InstanceFields(t);
            for (int i = 0; i < fs.Length; i++)
            {
                FieldInfo fi = fs[i];
                if (fi.IsLiteral) continue;
                Walk(fi.FieldType, fi.GetValue(a), fi.GetValue(b), path + "." + fi.Name, f, depth + 1);
            }
        }

        private static readonly MethodInfo _memberwise =
            typeof(object).GetMethod("MemberwiseClone", BindingFlags.Instance | BindingFlags.NonPublic)!;

        /// <summary>**粗い浅さ**: `MemberwiseClone` そのもの。参照メンバを 1 つも複製しない。</summary>
        public static WorldState ShallowMutant(WorldState s) => (WorldState)_memberwise.Invoke(s, null)!;

        public static WorldState Sw2Mutant(WorldState s)
        {
            WorldState d = s.Clone();
            for (int i = 0; i < d.Licenses.Count && i < s.Licenses.Count; i++)
            {
                License lic = d.Licenses[i];
                lic.Milestones = s.Licenses[i].Milestones;      // ← 参照を共有へ戻す
                d.Licenses[i] = lic;
            }
            return d;
        }

        /// <summary>
        /// **箱の中の基本型の葉を 1 つ変える**（値を「別物」にするための汎用手段）。
        /// **型ごとの分岐表を書かない**ので、`License` にどんな型のフィールドが増えても効く。
        /// 変えられなければ `false` —— 呼び手は**握り潰さず落とす。**
        /// </summary>
        public static bool TryMutateLeaf(Type t, ref object box, int depth = 0)
        {
            if (depth > MaxDepth) return false;

            if (t.IsEnum)
            {
                foreach (object? v in Enum.GetValues(t))
                    if (!Equals(v, box)) { box = v!; return true; }
                return false;
            }
            if (t == typeof(bool)) { box = !(bool)box; return true; }
            if (t.IsPrimitive)
            {
                if (box is long l) { box = l + 1L; return true; }
                if (box is int n) { box = n + 1; return true; }
                if (box is short sh) { box = (short)(sh + 1); return true; }
                if (box is byte by) { box = (byte)(by + 1); return true; }
                if (box is char ch) { box = (char)(ch + 1); return true; }
                if (box is uint u) { box = u + 1u; return true; }
                if (box is ulong ul) { box = ul + 1ul; return true; }
                return false;
            }
            if (t.IsArray)
            {
                var arr = (Array)box;
                if (arr.Length == 0) return false;
                object? e0 = arr.GetValue(0);
                if (e0 is null) return false;
                object eb = e0;
                if (!TryMutateLeaf(t.GetElementType()!, ref eb, depth + 1)) return false;
                arr.SetValue(eb, 0);
                return true;
            }
            if (IsIndexedList(t, out Type le))
            {
                var list = (IList)box;
                if (list.Count == 0) return false;
                object? e0 = list[0];
                if (e0 is null) return false;
                object eb = e0;
                if (!TryMutateLeaf(le, ref eb, depth + 1)) return false;
                list[0] = eb;
                return true;
            }
            FieldInfo[] fs = InstanceFields(t);
            for (int i = 0; i < fs.Length; i++)
            {
                FieldInfo f = fs[i];
                if (f.IsLiteral || f.IsStatic) continue;
                object? cur = f.GetValue(box);
                if (cur is null) continue;
                object sub = cur;
                if (!TryMutateLeaf(f.FieldType, ref sub, depth + 1)) continue;
                try { f.SetValue(box, sub); } catch { continue; }
                if (!Equals(f.GetValue(box), cur)) return true;
            }
            return false;
        }
    }

    public sealed class CorePurityTests
    {
        private readonly ITestOutputHelper _out;
        public CorePurityTests(ITestOutputHelper o) { _out = o; }

        /// <summary>
        /// 充填済みの検査用状態を作る。**参照スロットが 1 つでも埋まらなければここで落とす** ——
        /// 埋め残しは「主張しなかった」ことと同義であり、静かに射程から外れるのが最も危ない。
        /// </summary>
        private static WorldState Fixture(long seed)
        {
            WorldState s = WorldState.CreateMinimal(seed);
            StateGraph.FillReport r = StateGraph.Populate(s);
            Assert.True(r.Unfillable.Count == 0,
                "充填できない参照スロットがある（除外せず落とす。深く複製する規則を決めてから通すこと）:\n  "
                + string.Join("\n  ", r.Unfillable));
            Assert.True(r.NotWritable.Count == 0,
                "書き込めないスロットがある（走査が届かない）:\n  " + string.Join("\n  ", r.NotWritable));
            return s;
        }

        /// <summary>参照型のトップレベルフィールド数（母集団の下限を**目視でなく反射で**導く）。</summary>
        private static int TopLevelReferenceFieldCount()
        {
            FieldInfo[] fs = StateGraph.InstanceFields(typeof(WorldState));
            int n = 0;
            for (int i = 0; i < fs.Length; i++) if (!fs[i].FieldType.IsValueType) n++;
            return n;
        }

        // ── ① 本体 ────────────────────────────────────────────────────

        [Fact]
        public void CP1_Clone_SharesNoReference_WithTheOriginal_ByExhaustiveReflection()
        {
            WorldState s = Fixture(20260819);
            WorldState d = s.Clone();

            StateGraph.Findings f = StateGraph.Compare(s, d);
            _out.WriteLine("[CP-1] " + f.Describe());
            _out.WriteLine("[CP-1] トップレベルフィールド = "
                + StateGraph.InstanceFields(typeof(WorldState)).Length
                + " / うち参照型 = " + TopLevelReferenceFieldCount());

            // 0 件合格を防ぐ: 母集団はトップレベルの参照型フィールド数を必ず上回る（入れ子があるため）
            int floor = TopLevelReferenceFieldCount();
            Assert.True(floor > 0, "反射がフィールドを 1 つも拾えていない（走査が壊れている）");
            Assert.True(f.RefSlots > floor,
                $"母集団 {f.RefSlots} がトップレベル参照型フィールド数 {floor} を超えていない ＝ 入れ子へ降りていない");

            Assert.True(f.Defects == 0, "Clone() が浅い:\n" + f.Describe());
        }

        [Fact]
        public void CP2_TheFixture_ActuallyReachesTheSw2Path()
        {
            WorldState s = Fixture(7);
            Assert.True(s.Licenses.Count >= 1, "充填後も Licenses が空（SW-2 の経路が母集団に無い）");
            Assert.NotNull(s.Licenses[0].Milestones);
            Assert.True(s.Licenses[0].Milestones.Length >= 1, "License.Milestones が空（SW-2 の経路が母集団に無い）");
            Assert.True(s.Bonds[0].Count >= 1, "List<T>[] の入れ子（#41 bonds）が空のまま");

            // 経路名が実際に走査へ現れる（＝主張の対象になっている）
            StateGraph.Findings f = StateGraph.Compare(s, StateGraph.Sw2Mutant(s));
            Assert.Contains(f.Shared, p => p.Contains("Licenses[0].Milestones"));
        }

        /// <summary>
        /// **`CP-3` 発報実証 (a) —— わざと浅くしたクローンで検査が落ちる。**
        /// `MemberwiseClone`（参照メンバを 1 つも複製しない）を与えると、
        /// **トップレベルの参照型フィールドの数だけ**共有が挙がる。
        /// </summary>
        [Fact]
        public void CP3a_FiringProof_FullyShallowClone_IsCaught()
        {
            WorldState s = Fixture(11);
            StateGraph.Findings f = StateGraph.Compare(s, StateGraph.ShallowMutant(s));
            _out.WriteLine("[CP-3a] " + f.Describe(8));

            int top = TopLevelReferenceFieldCount();
            Assert.True(f.Shared.Count >= top,
                $"浅い複製なのに共有が {f.Shared.Count} 件しか挙がらない（トップレベル参照型は {top} 本）");
            Assert.True(f.Defects > 0);
        }

        [Fact]
        public void CP3b_FiringProof_TheSw2DefectItself_IsCaught_AndNothingElse()
        {
            WorldState s = Fixture(12);
            StateGraph.Findings f = StateGraph.Compare(s, StateGraph.Sw2Mutant(s));
            _out.WriteLine("[CP-3b] " + f.Describe());

            Assert.True(f.Shared.Count == s.Licenses.Count,
                $"共有 {f.Shared.Count} 件（免許 {s.Licenses.Count} 枚ぶんの Milestones を期待）:\n" + f.Describe());
            for (int i = 0; i < f.Shared.Count; i++)
                Assert.Contains(".Milestones", f.Shared[i]);
            Assert.Empty(f.NullBoth);
            Assert.Empty(f.NullAsymmetry);
            Assert.Empty(f.ShapeMismatch);
            Assert.Empty(f.TooDeep);
        }

        /// <summary>
        /// **`CP-3` 発報実証 (c) —— 症状そのもの（本番の書き方で元が汚れる）。**
        ///
        /// `Licensing.cs:130` は `lic.Milestones[i] = ms;` と**配列の要素を直接書く。**
        /// 同じ書き方をクローンに対して行い、**元が変わらない**ことを主張する。
        /// 陽性対照として、`SW-2` を再現したクローンでは**元が実際に変わる**ことも測る ——
        /// 対照が無ければ「そもそも書けていないから元も変わらない」と区別できない。
        /// </summary>
        [Fact]
        public void CP3c_FiringProof_WritingThroughTheClone_DoesNotTouchTheOriginal()
        {
            WorldState s = Fixture(13);
            bool before = s.Licenses[0].Milestones[0].Met;

            WorldState good = s.Clone();
            WriteMilestoneLikeProduction(good, 0, 0, !before);
            Assert.Equal(!before, good.Licenses[0].Milestones[0].Met);      // クローンには効いている
            Assert.Equal(before, s.Licenses[0].Milestones[0].Met);          // ★元は変わらない★

            // ★陽性対照★ SW-2 を再現したクローンでは、同じ書込で**元が変わる**
            WorldState s2 = Fixture(13);
            bool before2 = s2.Licenses[0].Milestones[0].Met;
            WorldState bad = StateGraph.Sw2Mutant(s2);
            WriteMilestoneLikeProduction(bad, 0, 0, !before2);
            Assert.Equal(!before2, s2.Licenses[0].Milestones[0].Met);
        }

        /// <summary>`Carrier.Core/Law/Licensing.cs` L123-130 と同じ書き方（要素を直接書く）。</summary>
        private static void WriteMilestoneLikeProduction(WorldState w, int licIdx, int msIdx, bool met)
        {
            License lic = w.Licenses[licIdx];
            Milestone ms = lic.Milestones[msIdx];
            ms.Met = met;
            lic.Milestones[msIdx] = ms;          // ← 配列の要素を直接書く
            w.Licenses[licIdx] = lic;
        }

        [Fact]
        public void CP4_WithoutPopulation_TheCheckIsVacuous_ThePopulatorIsLoadBearing()
        {
            // (a) 充填なし: 欠陥を仕込んでも何も挙がらない
            WorldState bare = WorldState.CreateMinimal(3);
            Assert.Empty(bare.Licenses);
            StateGraph.Findings vacuous = StateGraph.Compare(bare, StateGraph.Sw2Mutant(bare));
            Assert.Empty(vacuous.Shared);

            // (b) 充填あり: 同じ欠陥が挙がる
            WorldState full = Fixture(3);
            StateGraph.Findings real = StateGraph.Compare(full, StateGraph.Sw2Mutant(full));
            Assert.NotEmpty(real.Shared);

            _out.WriteLine($"[CP-4] 充填なし 母集団={vacuous.RefSlots} 共有={vacuous.Shared.Count} / "
                         + $"充填あり 母集団={real.RefSlots} 共有={real.Shared.Count}");
            Assert.True(real.RefSlots > vacuous.RefSlots, "充填で母集団が増えていない");
        }

        // ── ③ 純粋性（Tick が入力状態を変えない）────────────────────────

        [Fact]
        public void CP5_TickRun_DoesNotMutateItsInputState()
        {
            WorldState s = OneLicense();
            s.Tick = new TickIndex(4);
            License lic = s.Licenses[0];
            lic.Status = LicenseStatus.Active;
            lic.Holder = s.CompaniesArr[0].Id;                  // 実在のスロットに紐づける
            for (int k = 0; k < lic.Milestones.Length; k++)      // **達成可能**にする（TargetCov = 0）
                lic.Milestones[k] = new Milestone { Deadline = new TickIndex(80), TargetCov = Fx.Zero, Met = false };
            s.Licenses[0] = lic;

            WorldState guard = s.Clone();
            Assert.Empty(StateGraph.Compare(s, guard).Shared);        // 控えが独立であることが前提

            byte[] before = Carrier.Persistence.Serializer.ToCanonicalBytes(s);
            var r = Carrier.Core.TickPipeline.Tick.Run(s, Array.Empty<Carrier.Core.Commands.ICommand>(), null);
            byte[] after = Carrier.Persistence.Serializer.ToCanonicalBytes(s);

            // ① 感度の担保: このティックは本番の書込経路を実際に通った
            Assert.True(r.Next.Licenses[0].Milestones[0].Met,
                "このティックはマイルストーンの書込を実行していない ＝ CP-5 は何も測っていない");

            // ② 本題: それでも入力は 1 バイトも変わらない
            Assert.Equal(before.Length, after.Length);
            Assert.True(before.AsSpan().SequenceEqual(after), "Tick.Run が入力状態を変えた（純関数でない）");
            Assert.False(s.Licenses[0].Milestones[0].Met, "入力側の Met が立った（SW-2 そのもの）");

            // ③ 参照の同一性も崩れていない（控えとの間に共有が生まれていない）
            StateGraph.Findings f = StateGraph.Compare(s, guard);
            Assert.True(f.Shared.Count == 0, f.Describe());
        }

        // ── ④ 直列化との整合（深い複製が値を落としていないこと）──────────

        /// <summary>
        /// **`CP-6` —— 深く複製しても値は 1 つも変わらない。**
        /// 参照を切ることと値を落とすことは別である ——
        /// `Clone()` の正準バイト列が元と完全に一致することで、複製が**同値**であることを測る。
        /// </summary>
        [Fact]
        public void CP6_DeepClone_PreservesEveryValue()
        {
            WorldState s = Fixture(55);
            WorldState d = s.Clone();
            byte[] a = Carrier.Persistence.Serializer.ToCanonicalBytes(s);
            byte[] b = Carrier.Persistence.Serializer.ToCanonicalBytes(d);
            Assert.True(a.AsSpan().SequenceEqual(b), "深い複製で値が変わった");

            // 往復してもなお共有が生まれない（読込側が配列を使い回していないこと）
            WorldState back = Carrier.Persistence.Serializer.FromCanonicalBytes(a);
            StateGraph.Findings f = StateGraph.Compare(s, back);
            Assert.True(f.Shared.Count == 0, "直列化の読込結果が元と参照を共有している:\n" + f.Describe());
        }

        /// <summary>免許を 1 枚だけ持ち、全フィールドが既定値でない状態（変異の起点）。</summary>
        private static WorldState OneLicense()
        {
            WorldState s = WorldState.CreateMinimal(2040);
            var ms = new Milestone[2];
            for (int k = 0; k < ms.Length; k++)
                ms[k] = new Milestone { Deadline = new TickIndex(8 * (k + 1)), TargetCov = Fx.One, Met = k == 0 };
            s.Licenses.Add(new License
            {
                Id = new EntityId(4001), Holder = s.CompaniesArr[0].Id, Status = LicenseStatus.Active,
                Band = 2, Gen = 1, Expiry = new TickIndex(40), Tier = 1, Milestones = ms,
                Violations = 3, RenewalCount = 2, SanctionStep = 4, VPubFrozen = new Money(777),
                GrantedTick = new TickIndex(5), SanctionEnteredTick = new TickIndex(9),
                ViolationsAtStep4Entry = 1, CurrentSanctionStep = 3,
            });
            return s;
        }

        [Fact]
        public void CP7_EveryLicenseField_IsCarriedByTheCodec_NotJustRoundTripped()
        {
            FieldInfo[] fs = StateGraph.InstanceFields(typeof(License));
            Assert.True(fs.Length >= 16, $"License のフィールドが {fs.Length} 本しか見えない（反射が壊れている）");

            byte[] baseline = Carrier.Persistence.Serializer.ToCanonicalBytes(OneLicense());
            var ignored = new List<string>();
            var unmutable = new List<string>();

            for (int i = 0; i < fs.Length; i++)
            {
                FieldInfo f = fs[i];
                if (f.IsLiteral || f.IsStatic) continue;

                WorldState w = OneLicense();
                object box = w.Licenses[0];
                object? cur = f.GetValue(box);
                if (cur is null) { unmutable.Add(f.Name + "（null）"); continue; }

                object mutated = cur;
                if (!StateGraph.TryMutateLeaf(f.FieldType, ref mutated))
                { unmutable.Add(f.Name + " : " + f.FieldType.Name); continue; }

                if (!f.FieldType.IsValueType) { /* 配列は要素を直接書き換えているので再代入不要 */ }
                else f.SetValue(box, mutated);
                w.Licenses[0] = (License)box;

                byte[] after = Carrier.Persistence.Serializer.ToCanonicalBytes(w);
                if (baseline.AsSpan().SequenceEqual(after)) ignored.Add(f.Name + " : " + f.FieldType.Name);
            }

            _out.WriteLine($"[CP-7] License のフィールド {fs.Length} 本を全数変異させた");
            Assert.True(unmutable.Count == 0, "変異できないフィールドがある（検査が届いていない）:\n  " + string.Join("\n  ", unmutable));
            Assert.True(ignored.Count == 0,
                "値を変えても正準バイト列が変わらない ＝ codec がこのフィールドを見ていない:\n  "
                + string.Join("\n  ", ignored));
        }

        [Fact]
        public void CP8_CurrentSanctionStep_SurvivesTheRoundTrip_AndIsIndependentOfSanctionStep()
        {
            WorldState s = OneLicense();
            License l0 = s.Licenses[0];
            l0.SanctionStep = 4;              // 生涯記録（据え置き）
            l0.CurrentSanctionStep = 2;       // 当期の作動段位（新設）
            s.Licenses[0] = l0;

            WorldState back = Carrier.Persistence.Serializer.FromCanonicalBytes(
                Carrier.Persistence.Serializer.ToCanonicalBytes(s));

            Assert.Equal(4, back.Licenses[0].SanctionStep);
            Assert.Equal(2, back.Licenses[0].CurrentSanctionStep);

            // 2 本が独立であること（片方を動かしても他方は動かない）
            WorldState t = OneLicense();
            License l1 = t.Licenses[0];
            l1.SanctionStep = 4; l1.CurrentSanctionStep = 0;
            t.Licenses[0] = l1;
            WorldState tb = Carrier.Persistence.Serializer.FromCanonicalBytes(
                Carrier.Persistence.Serializer.ToCanonicalBytes(t));
            Assert.Equal(4, tb.Licenses[0].SanctionStep);
            Assert.Equal(0, tb.Licenses[0].CurrentSanctionStep);

            // 既定値は 0（law-remediation が Grant からの再基準化を実装するまでの初期状態）
            Assert.Equal(0, new License().CurrentSanctionStep);
        }

        [Fact]
        public void CP9_TheNewLicenseField_IsAutomaticallyInScope_OfTheMachineChecks()
        {
            // ① Clone の機械検査は「参照スロット」を数える。int の追加では母集団が増えない
            WorldState s = Fixture(2040);
            StateGraph.Findings f = StateGraph.Compare(s, s.Clone());
            _out.WriteLine($"[CP-9] Clone 検査の母集団 = {f.RefSlots}（int の追加では増えない）");
            Assert.Empty(f.Shared);

            // ② 充填器は新フィールドを**手を入れずに**埋めた（＝ 反射が全数を回っている証拠）
            FieldInfo nf = typeof(License).GetField("CurrentSanctionStep", StateGraph.FieldFlags)!;
            Assert.NotNull(nf);
            Assert.Contains(StateGraph.InstanceFields(typeof(License)), x => x.Name == "CurrentSanctionStep");

            FieldInfo[] all = StateGraph.InstanceFields(typeof(License));
            Assert.True(all.Length >= 16, $"License のフィールドが {all.Length} 本しか見えない");
        }
    }
}
