using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using Carrier.Core.Governance;
using Carrier.Core.Model;
using Carrier.Persistence;
using Xunit;
using Xunit.Abstractions;

namespace Carrier.Tests
{
    /// <summary>
    /// FR-932 の受入基準「無作為に選んだ 1,000 状態について、往復後の全状態フィールドが厳密一致すること」。
    /// 状態は WorldState から反射で辿った全インスタンスフィールド（[Field] の無い第 2 成分 #47・#121・#122・#125 も含む）をシード固定の乱数で埋め、
    /// SaveFile.Encode → Decode の後に、元の状態と全フィールドを順序どおり突き合わせる（食い違いはフィールドの経路とシードで出す）。
    ///
    /// 生成器の制限（＝「任意のゲーム状態」の定義域の仮定）は Fr932Gen.ApplyDomain の表と、Fill の 2 つ
    /// （列挙は定義済みの値だけ・既定で null の非 null 宣言の配列は常に非 null で作る）に置く。null の配列（License.Milestones・MergerCase.DivestBp／Buyer）は保存で空に戻るが書かれるバイトは同じで、読み手は null と空を同じに扱う（K34SaveAssumptionTests.K34_Null*）。
    /// 製品コードが値そのものを拒む物（Phase の 0..19・統治の ValidateFormat／ValidateRingiConfiguration）以外は、
    /// 保存の codec が黙って正規化する所であり、ゲームがその値を作らないという未検証の仮定である。
    /// </summary>
    public sealed class Fr932SaveRoundTripFuzzTests
    {
        /// <summary>
        /// 既定は 250 件（300 件で実測 20〜28 秒・同じ機械でも負荷で 1.5 倍ほど揺れる）。製品の SaveFile.Encode／Decode（圧縮と HMAC・Debug ビルド）だけで 1 件 32〜43ms かかり、
        /// 受入基準の 1,000 件では保存と読込だけで 30 秒の枠を超える（2026-12-10 の実測: 1,000 件で計 57〜96 秒、うち保存と読込 32〜43 秒）。
        /// 受入基準どおりの 1,000 件は環境変数 FR932_STATES=1000 で流す（シードは同じ並びの先頭から取るので、250 件はその部分集合）。
        /// </summary>
        private static int StateCount =>
            int.TryParse(Environment.GetEnvironmentVariable("FR932_STATES"), out int n) && n > 0 ? n : 250;
        private const long BaseSeed = 932_000_000L;

        /// <summary>
        /// 起点の統治（GovernanceFixture.ForCoverage）の行をまたぐ参照の組で固定され、検証の篩を通る変異がまれにしか出ない葉。
        /// 起点の値（1・true＝既定値以外）で往復は見ているが、同じ値の 2 欄を入れ違える codec は見逃しうる。
        /// ここに無い葉が 1 通りの値しか取らなければ落とす（この集合を広げて赤を緑にしない）。
        /// </summary>
        private static readonly HashSet<string> PinnedInFixture = new HashSet<string>(StringComparer.Ordinal)
        {
            "WorldState.Governance.CustomerSignals[].IsKnown",                        // false は Weakness == 0 と同時でないと通らない
            "WorldState.Governance.Proposals[].ConditionSelections[].ActionId",      // 持ち主の稟議の Actions[].Sequence と揃える
            "WorldState.Governance.Proposals[].ConditionSelections[].TargetId",      // 持ち主の稟議の Actions[].Target と揃える
            "WorldState.Governance.Proposals[].ConditionSelections[].ProposalId",    // 持ち主の稟議の Id と揃える
            "WorldState.Governance.Proposals[].VoiceIds[]",                          // 声の Id（起点は 1 件）を指す
            "WorldState.Governance.BoardApprovals[].AppliedRuleId",                  // 権限規程の Id（起点は 1 件）を指す
            "WorldState.Governance.HiddenChecks[].ProposalId",                       // (ProposalId, Version) が稟議の版に要る（起点は稟議 2 件）
            "WorldState.Governance.ReviewReceipts[].ProposalId",                     // 同上
        };

        private readonly ITestOutputHelper _out;
        public Fr932SaveRoundTripFuzzTests(ITestOutputHelper o) { _out = o; }

        [Fact]
        public void Fr932_RandomStates_SurviveSaveLoad_WithEveryFieldIdentical()
        {
            var sw = Stopwatch.StartNew();
            var findings = new SortedDictionary<string, Finding>(StringComparer.Ordinal);
            var cov = new Fr932Coverage();
            int legacy = 0, ringi = 0, govAccepted = 0, govAttempts = 0;
            long tGen = 0, tCov = 0, tSave = 0, tCmp = 0;
            Fr932Gen.GovernanceTicks = 0;

            for (int i = 0; i < StateCount; i++)
            {
                long seed = BaseSeed + i;
                long t0 = sw.ElapsedTicks;
                WorldState s = Fr932Gen.MakeState(seed, out int acc, out int att);
                tGen += sw.ElapsedTicks - t0;
                govAccepted += acc; govAttempts += att;
                if (s.GovernanceMode == GovernanceMode.Legacy) legacy++; else ringi++;
                t0 = sw.ElapsedTicks;
                cov.Observe(s);
                tCov += sw.ElapsedTicks - t0;
                t0 = sw.ElapsedTicks;

                byte[] file;
                try { file = SaveFile.Encode(s); }
                catch (Exception e) { Add(findings, "<Encode が投げた> " + e.GetType().Name + ": " + e.Message, seed, ""); continue; }

                SaveFile.DecodeResult res;
                try { res = SaveFile.Decode(file); }
                catch (Exception e) { Add(findings, "<Decode が投げた> " + e.GetType().Name + ": " + e.Message, seed, ""); continue; }
                if (res.State is null || !res.ChecksumOk || res.Error is not null)
                { Add(findings, "<Decode が失敗> " + res.Error, seed, ""); continue; }

                tSave += sw.ElapsedTicks - t0;

                // 全フィールドを順序どおり比べるので、正準バイト列の一致（Serializer は状態の関数）はこれに含まれる
                t0 = sw.ElapsedTicks;
                var diffs = new List<(string Path, string Detail)>();
                Fr932Diff.Compare(s, res.State, diffs);
                foreach (var d in diffs) Add(findings, Fr932Diff.Shape(d.Path), seed, d.Path + " : " + d.Detail);
                tCmp += sw.ElapsedTicks - t0;
            }
            sw.Stop();

            double Sec(long ticks) => (double)ticks / Stopwatch.Frequency;
            _out.WriteLine($"[FR-932] 状態 {StateCount} 件（Legacy {legacy}・Ringi {ringi}）・{sw.Elapsed.TotalSeconds:F1} 秒"
                + $"（生成 {Sec(tGen):F1}〔うち統治 {Sec(Fr932Gen.GovernanceTicks):F1}〕・網羅 {Sec(tCov):F1}・保存と読込 {Sec(tSave):F1}・突き合わせ {Sec(tCmp):F1}）・"
                + $"統治の変異の採用 {govAccepted}/{govAttempts}");
            _out.WriteLine(Describe(findings));

            Assert.True(legacy > 0 && ringi > 0, "Legacy と Ringi の両方を生成していない");
            Assert.True(findings.Count == 0, "保存→読み込みで戻らないフィールドがある:\n" + Describe(findings));

            // 0 件合格を防ぐ（Fr932Coverage）
            List<string> notVaried = cov.NotVaried();
            List<string> pinned = notVaried.FindAll(x => PinnedInFixture.Contains(x.Substring(0, x.IndexOf(" = ", StringComparison.Ordinal))));
            notVaried.RemoveAll(pinned.Contains);
            List<string> empty = cov.NeverNonEmpty();
            List<string> oneSided = cov.NullOneSided();
            _out.WriteLine($"[FR-932] 網羅: 葉 {cov.LeafCount}（1 通りの値だけ {notVaried.Count}・起点の値で固定 {pinned.Count}）・リストと配列 {cov.CollectionCount}（空のまま {empty.Count}）・null の片側だけの枠 {oneSided.Count}");
            if (pinned.Count > 0) _out.WriteLine("[FR-932] 起点の値で固定（入れ違いは見逃しうる）:\n  " + string.Join("\n  ", pinned));
            Assert.True(empty.Count == 0, $"{StateCount} 件のどれでも空のままだったリスト・配列（その下の葉を 1 度も往復させていない）:\n  " + string.Join("\n  ", empty));
            Assert.True(notVaried.Count == 0, $"{StateCount} 件で 1 通りの値しか取らなかった葉（入れ違えた codec を見逃す）:\n  " + string.Join("\n  ", notVaried));
            Assert.True(oneSided.Count == 0, "null か非 null の片方しか通らなかった枠:\n  " + string.Join("\n  ", oneSided));
        }

        /// <summary>突き合わせの識別力: 読み込んだ状態の葉を 1 つ変えると、その経路だけが食い違いとして名指しされる。</summary>
        [Fact]
        public void Fr932_Comparer_NamesExactlyTheMutatedLeaf()
        {
            var rnd = new Random(932);
            int checkedLeaves = 0;
            for (int k = 0; k < 4; k++)
            {
                long seed = BaseSeed + 7_000 + k;
                WorldState s = Fr932Gen.MakeState(seed, out _, out _);
                SaveFile.DecodeResult res = SaveFile.Decode(SaveFile.Encode(s));
                Assert.NotNull(res.State);
                WorldState back = res.State!;
                var leaves = Fr932Paths.Leaves(back);
                var gen = new Fr932Gen(seed);
                for (int j = 0; j < 40; j++)
                {
                    Fr932Path p = leaves[rnd.Next(leaves.Count)];
                    object? before = p.Get(back);
                    object? after = Fr932Gen.Different(gen, p.LeafType, before);
                    if (after is null && before is null) continue;
                    p.Set(back, after);
                    var diffs = new List<(string Path, string Detail)>();
                    Fr932Diff.Compare(s, back, diffs);
                    Assert.True(diffs.Count == 1 && diffs[0].Path == p.Text,
                        $"{p.Text} を変えたのに食い違いが {diffs.Count} 件: " + string.Join(" | ", diffs.ConvertAll(d => d.Path)));
                    p.Set(back, before);
                    checkedLeaves++;
                }
                var none = new List<(string Path, string Detail)>();
                Fr932Diff.Compare(s, back, none);
                Assert.Empty(none);
            }
            Assert.True(checkedLeaves >= 100, $"確かめた葉が {checkedLeaves} 個しかない");
        }

        private sealed class Finding { public int Count; public long FirstSeed; public string Example = ""; }

        private static void Add(SortedDictionary<string, Finding> f, string key, long seed, string example)
        {
            if (!f.TryGetValue(key, out Finding? x)) { x = new Finding { FirstSeed = seed, Example = example }; f[key] = x; }
            x.Count++;
        }

        private static string Describe(SortedDictionary<string, Finding> f)
        {
            if (f.Count == 0) return "食い違いなし";
            var sb = new StringBuilder();
            sb.Append("食い違い ").Append(f.Count).Append(" 種（経路・件数・再現シード・例）");
            int shown = 0;
            foreach (var kv in f)
            {
                if (shown++ >= 60) { sb.Append("\n  … 他 ").Append(f.Count - 60).Append(" 種"); break; }
                sb.Append("\n  ").Append(kv.Key).Append("  ×").Append(kv.Value.Count)
                  .Append("  seed=").Append(kv.Value.FirstSeed.ToString(CultureInfo.InvariantCulture));
                if (kv.Value.Example.Length > 0) sb.Append("  例 ").Append(kv.Value.Example);
            }
            return sb.ToString();
        }
    }

    /// <summary>シード固定の状態生成器。型の構造は反射で辿り、型ごとの分岐表を書かない（フィールドが増えても追いつく）。</summary>
    internal sealed class Fr932Gen
    {
        private readonly Random _r;
        /// <summary>統治の変異では小さい整数へ寄せる（Id の参照・0..100 の評点が検証を通る確率を上げる）。</summary>
        public bool SmallBias;
        /// <summary>統治の生成にかかった時間（Stopwatch の刻み・出力用）。</summary>
        public static long GovernanceTicks;

        public Fr932Gen(long seed) { _r = new Random(unchecked((int)(seed ^ (seed >> 32)))); }

        public int Next(int n) => _r.Next(n);
        public bool Chance(int oneIn) => _r.Next(oneIn) == 0;

        private static readonly long[] LongEdges = { 0, 1, -1, long.MinValue, long.MaxValue, int.MinValue, int.MaxValue };

        public long Long()
        {
            if (SmallBias)
            {
                int b = _r.Next(20);
                if (b < 8) return _r.Next(0, 4);
                if (b < 14) return _r.Next(0, 21);
                if (b < 17) return _r.Next(-5, 101);
            }
            switch (_r.Next(4))
            {
                case 0: return _r.Next(0, 101);
                case 1: return _r.Next(-100_000, 100_000);
                case 2: return _r.NextInt64(long.MinValue, long.MaxValue);
                default: return LongEdges[_r.Next(LongEdges.Length)];
            }
        }

        public int Int()
        {
            long v = Long();
            return v >= int.MinValue && v <= int.MaxValue ? (int)v : unchecked((int)v);
        }

        private object Primitive(Type t)
        {
            if (t == typeof(bool)) return _r.Next(2) == 1;
            if (t == typeof(long)) return Long();
            if (t == typeof(int)) return Int();
            if (t == typeof(short)) return unchecked((short)Int());
            if (t == typeof(byte)) return unchecked((byte)Int());
            if (t == typeof(uint)) return unchecked((uint)Int());
            if (t == typeof(ulong)) return unchecked((ulong)Long());
            if (t == typeof(char)) return (char)_r.Next(32, 0x3000);
            throw new NotSupportedException("FR-932 生成器: 未対応の基本型 " + t.FullName + "（Core は浮動小数を禁止している・C9）");
        }

        /// <summary>型の値を 1 つ作る。cur が非 null の配列は長さを保つ（codec が長さを Expect する固定長）。</summary>
        public object? Fill(Type t, object? cur, string path, int depth = 0)
        {
            if (depth > 40) throw new InvalidOperationException("FR-932 生成器: 深さ上限 " + path);
            // コンストラクタが 0..19 以外を投げる（表現できない値なので定義域の外）
            if (t == typeof(Phase)) return new Phase(_r.Next(20));
            if (t.IsEnum)
            {
                Array vs = Enum.GetValues(t);
                return vs.GetValue(_r.Next(vs.Length));
            }
            if (t.IsPrimitive) return Primitive(t);
            if (t == typeof(string)) throw new NotSupportedException("FR-932 生成器: string は未対応 " + path);
            Type? un = Nullable.GetUnderlyingType(t);
            if (un is not null) return _r.Next(3) == 0 ? null : Fill(un, null, path, depth + 1);
            if (t.IsValueType)
            {
                object box = cur ?? Activator.CreateInstance(t)!;
                FillFields(t, box, path, depth);
                return box;
            }
            if (t.IsArray)
            {
                Type et = t.GetElementType()!;
                // 既定で null の配列は可変長（License.Milestones・MergerCase.DivestBp/Buyer）
                Array a = cur as Array ?? Array.CreateInstance(et, _r.Next(0, 4));
                if (FillFast(a, et)) return a;
                for (int i = 0; i < a.Length; i++) a.SetValue(Fill(et, a.GetValue(i), path + "[" + i + "]", depth + 1), i);
                return a;
            }
            if (StateGraph.IsIndexedList(t, out Type le))
            {
                IList list = (IList?)cur ?? (IList)Activator.CreateInstance(t)!;
                list.Clear();
                int n = _r.Next(0, 4);
                for (int i = 0; i < n; i++) list.Add(Fill(le, NewDefault(le), path + "[" + i + "]", depth + 1));
                return list;
            }
            if (t.IsClass && !t.IsAbstract && !typeof(IEnumerable).IsAssignableFrom(t))
            {
                object o = cur ?? NewDefault(t)!;
                FillFields(o.GetType(), o, path, depth);
                return o;
            }
            throw new NotSupportedException("FR-932 生成器: 辿れない型 " + t.FullName + " at " + path);
        }

        /// <summary>
        /// 大きい固定長配列（#132 dep_sched は 8,400 要素）を反射で 1 要素ずつ埋めると 1,000 件で数十秒かかるので、
        /// long・int と「long か int の 1 フィールドだけの構造体」（Money・Fx・TickIndex・EntityId）の配列は中身を直接書く。
        /// </summary>
        private bool FillFast(Array a, Type et)
        {
            if (et == typeof(bool)) { var b = (bool[])a; for (int i = 0; i < b.Length; i++) b[i] = _r.Next(2) == 1; return true; }
            int w = Fr932Mem.WordWidth(et);
            if (w == 0) return false;
            ref byte r0 = ref MemoryMarshal.GetArrayDataReference(a);
            if (w == 8)
            {
                Span<long> sp = MemoryMarshal.CreateSpan(ref Unsafe.As<byte, long>(ref r0), a.Length);
                for (int i = 0; i < sp.Length; i++) sp[i] = Long();
            }
            else
            {
                Span<int> sp = MemoryMarshal.CreateSpan(ref Unsafe.As<byte, int>(ref r0), a.Length);
                for (int i = 0; i < sp.Length; i++) sp[i] = Int();
            }
            return true;
        }

        private void FillFields(Type t, object target, string path, int depth)
        {
            foreach (FieldInfo f in StateGraph.InstanceFields(t))
            {
                if (f.IsLiteral || f.IsStatic) continue;
                if (target is WorldState && f.Name == nameof(WorldState.Governance)) continue;   // 統治は MakeGovernance が作る
                object? cur = f.GetValue(target);
                Type ft = f.FieldType;
                // 既定で null の参照型（配列・リストを除く）は「無い」も状態のうち（ShowcaseTerm・Award・Misconduct）
                if (cur is null && !ft.IsValueType && !ft.IsArray && !StateGraph.IsIndexedList(ft, out _) && _r.Next(2) == 0) continue;
                f.SetValue(target, Fill(ft, cur, path + "." + f.Name, depth + 1));
            }
        }

        public static object? NewDefault(Type t)
        {
            if (t.IsValueType) return Activator.CreateInstance(t);
            if (t == typeof(string)) return "";
            return Activator.CreateInstance(t, nonPublic: true);
        }

        /// <summary>今の値と異なる値（識別力の検査用）。</summary>
        public static object? Different(Fr932Gen g, Type t, object? cur)
        {
            for (int k = 0; k < 64; k++)
            {
                object? v = g.Fill(t, null, "different");
                if (!Equals(v, cur)) return v;
            }
            throw new InvalidOperationException("FR-932: 異なる値を作れない " + t.FullName);
        }

        public static WorldState MakeState(long seed, out int govAccepted, out int govAttempts)
        {
            var g = new Fr932Gen(seed);
            var s = new WorldState();
            g.Fill(typeof(WorldState), s, "WorldState");
            ApplyDomain(s, g, out govAccepted, out govAttempts);
            return s;
        }

        /// <summary>
        /// **定義域の仮定の表**（ここ以外で生成器を絞らない。赤を緑にするために足さない）。
        /// (P) 製品コードが値を拒む／(A) codec が黙って正規化するので、ゲームがその値を作らないと仮定する所。
        /// </summary>
        private static void ApplyDomain(WorldState s, Fr932Gen g, out int govAccepted, out int govAttempts)
        {
            govAccepted = 0; govAttempts = 0;
            // (A) Legacy は #126〜128・#137・#139〜142 を書かない（Serializer.Omitted）。Legacy の世界は統治と年度計画を既定のまま持つと仮定（仕様どおり・遊びの入口は Ringi だけ: K34SaveAssumptionTests.K34_Legacy_*）
            if (s.GovernanceMode == GovernanceMode.Legacy)
            {
                s.Governance = new GovernanceState();
                s.FiscalPlan = new FiscalPlanState();
            }
            else
            {
                // (P) Ringi の統治は ValidateFormat／ValidateRingiConfiguration が書込でも読込でも投げる。検証を通る変異だけを残す
                long t0 = Stopwatch.GetTimestamp();
                s.Governance = MakeGovernance(g, out govAccepted, out govAttempts);
                GovernanceTicks += Stopwatch.GetTimestamp() - t0;
            }
            // (A) #148 は負なら書かず -1 で読む。IPO 直前の始まりは -1 だけと仮定（仕様どおり・読み手は 0 以上かだけ見る: K34_FoundedTick_*）
            if (s.FoundedTick < 0) s.FoundedTick = -1;
            // (A) #150 は負なら書かず -1 で読む。枠なしは -1 だけと仮定（AUC-27c・仕様どおり: K34_LateEntrantGen_*）
            if (s.LateEntrantGen < 0) s.LateEntrantGen = -1;
            // (A) #125 の件数は読込で max(0, n) になる。負の件数は無いと仮定（書き手は 0 からの加算だけ: K34_EndingSamplesCount_*）
            if (s.EndingSamplesCount < 0) s.EndingSamplesCount = ~s.EndingSamplesCount;
            // (A) #136 の柱は読込で 2 本を Expect する（2 本以外は読めない）。null か 2 本と仮定（中計の PillarCount は 2・書込側は検めない潜在: K34_ShowcasePillars_*）
            if (s.ShowcaseTerm is not null)
            {
                s.ShowcaseTerm.MidtermPillars = Pillars(g);
                s.ShowcaseTerm.LastMidtermPillars = Pillars(g);
            }
            // (A) SER-6: EntityId の Id を持つ集合は書込で Id 昇順に並べ替える。Id は一意で、状態は Id 昇順に持つと仮定（実流れで破れるのは CarriedLots #95 だけ・k34: K34_CarriedLots_*）
            CanonicalizeEntityLists(s, g);
            // (A) #88 は書込で（会社・市場・世代・発注ティック）順に並べ替える。製品の AddCapexOrder（同じ鍵を合算して順に差し込む）で持つと仮定（K34_RealFlow_CapexOrders_*）
            var orders = new List<CapexOrder>(s.CapexOrders);
            s.CapexOrders.Clear();
            foreach (CapexOrder o in orders) s.AddCapexOrder(o);
        }

        private static FiscalPillarView[]? Pillars(Fr932Gen g)
        {
            if (g.Chance(3)) return null;
            return (FiscalPillarView[])g.Fill(typeof(FiscalPillarView[]), new FiscalPillarView[2], "pillars")!;
        }

        private static void CanonicalizeEntityLists(WorldState s, Fr932Gen g)
        {
            foreach (FieldInfo f in StateGraph.InstanceFields(typeof(WorldState)))
            {
                if (!StateGraph.IsIndexedList(f.FieldType, out Type le)) continue;
                FieldInfo? id = Array.Find(StateGraph.InstanceFields(le), x => x.Name == "Id" && x.FieldType == typeof(EntityId));
                if (id is null) continue;
                var list = (IList)f.GetValue(s)!;
                int next = g.Next(1000) - 500;
                for (int i = 0; i < list.Count; i++)
                {
                    next += 1 + g.Next(50);
                    object box = list[i]!;
                    id.SetValue(box, new EntityId(next));
                    list[i] = box;
                }
            }
        }

        /// <summary>
        /// 製品が受け付ける統治（GovernanceFixture.ForCoverage・全リストが非空）を起点に、葉の書き換えと行の追加を繰り返し、
        /// 検証を通った変異だけを残す（検証の規則をここで書き直さない）。
        /// </summary>
        private static GovernanceState MakeGovernance(Fr932Gen g, out int accepted, out int attempts)
        {
            var w = WorldState.CreateMinimal(1);
            GovernanceFixture.ForCoverage(w);
            GovernanceState gov = w.Governance;
            if (!Valid(gov)) throw new InvalidOperationException("FR-932: 起点の統治が検証を通らない");
            accepted = 0; attempts = 0;
            g.SmallBias = true;
            try
            {
                // 経路はフィールドと添字の並びなので、行を足さない限り複製にもそのまま当たる
                var leaves = new Fr932LeafSet(Fr932Paths.Leaves(gov));
                List<Fr932Path> lists = Fr932Paths.Lists(gov);
                int rounds = 60 + g.Next(40);
                for (int k = 0; k < rounds; k++)
                {
                    attempts++;
                    GovernanceState cand = gov.Clone();
                    int move = g.Next(10);
                    bool append = move < 2;
                    if (append) AppendRow(cand, gov, lists, g);
                    else if (move < 4) Rename(cand, leaves, g, byName: move == 2);
                    else MutateLeaves(cand, leaves, g, 1);
                    if (!Valid(cand)) continue;
                    gov = cand; accepted++;
                    if (append) { leaves = new Fr932LeafSet(Fr932Paths.Leaves(gov)); lists = Fr932Paths.Lists(gov); }
                }
            }
            finally { g.SmallBias = false; }
            gov.Normalize();   // (A) 書込・読込とも Normalize する。状態は正規化済みで持つと仮定（GovernanceBootstrap.Apply も最後に呼ぶ）
            return gov;
        }

        private static void MutateLeaves(object root, Fr932LeafSet leaves, Fr932Gen g, int count)
        {
            if (leaves.All.Count == 0) return;
            for (int i = 0; i < count; i++)
            {
                Fr932Path p = leaves.Pick(g);
                p.Set(root, g.Fill(p.LeafType, null, p.Text));
            }
        }

        /// <summary>
        /// 一斉の付け替え: 整数の葉を 1 つ選び、その値 v を持つ葉を一斉に w へ変える（byName なら同じフィールド名の葉だけ）。
        /// (ProposalId, Version) の組や Id とその参照は 1 か所ずつ変えると検証をまず通らないので、参照を保ったまま動かす。
        /// </summary>
        private static void Rename(object root, Fr932LeafSet leaves, Fr932Gen g, bool byName)
        {
            if (leaves.All.Count == 0) return;
            Fr932Path p = leaves.Pick(g);
            for (int k = 0; k < 16 && p.LeafType != typeof(int); k++) p = leaves.Pick(g);
            if (p.LeafType != typeof(int)) return;
            object? v = p.Get(root);
            object w = g.Fill(typeof(int), null, p.Text)!;
            string name = p.FieldName;
            foreach (Fr932Path q in leaves.All)
            {
                if (q.LeafType != typeof(int) || (byName && q.FieldName != name)) continue;
                if (Equals(q.Get(root), v)) q.Set(root, w);
            }
        }

        private static void AppendRow(GovernanceState cand, GovernanceState source, List<Fr932Path> lists, Fr932Gen g)
        {
            if (lists.Count == 0) return;
            Fr932Path lp = lists[g.Next(lists.Count)];
            var list = (IList)lp.Get(cand)!;
            StateGraph.IsIndexedList(lp.LeafType, out Type le);
            object? row;
            if (list.Count > 0)
            {
                // 別の複製から同じ行を取る（参照を共有しない深い写し）
                var donor = (IList)lp.Get(source.Clone())!;
                row = donor[g.Next(donor.Count)];
            }
            else row = g.Fill(le, NewDefault(le), lp.Text + "[]");
            list.Add(row);
            var under = new Fr932LeafSet(Fr932Paths.LeavesUnder(lp, list.Count - 1, row, le));
            // 足した行の中だけで一斉に付け替える（稟議の Id とその条件の選択の ProposalId のように、行の中で揃っていないと通らない組がある）
            if (g.Chance(2)) Rename(cand, under, g, byName: false);
            MutateLeaves(cand, under, g, g.Next(3));
        }

        private static bool Valid(GovernanceState gov)
        {
            // 生成の篩なので、検証が投げる物はすべて「定義域の外」として捨てる（採用率は出力に出す）
            try { gov.ValidateFormat(); gov.ValidateRingiConfiguration(); return true; }
            catch (Exception) { return false; }
        }
    }

    /// <summary>
    /// 葉の集合。選ぶときは添字を落とした形ごとに等しく選ぶ（葉ごとに等しく選ぶと役員 8 人×24 欄が回数を食い、
    /// 1 か所しか無い参照の欄はほとんど動かない）。
    /// </summary>
    internal sealed class Fr932LeafSet
    {
        public readonly List<Fr932Path> All;
        private readonly List<List<Fr932Path>> _groups = new List<List<Fr932Path>>();

        public Fr932LeafSet(List<Fr932Path> all)
        {
            All = all;
            var byShape = new Dictionary<string, List<Fr932Path>>(StringComparer.Ordinal);
            foreach (Fr932Path p in all)
            {
                string k = Fr932Diff.Shape(p.Text);
                if (!byShape.TryGetValue(k, out List<Fr932Path>? xs)) { xs = new List<Fr932Path>(); byShape[k] = xs; _groups.Add(xs); }
                xs.Add(p);
            }
        }

        public Fr932Path Pick(Fr932Gen g)
        {
            List<Fr932Path> xs = _groups[g.Next(_groups.Count)];
            return xs[g.Next(xs.Count)];
        }
    }

    /// <summary>グラフの中の 1 か所（フィールドと添字の並び）。構造体は書き戻しながら辿る。</summary>
    internal sealed class Fr932Path
    {
        public readonly object[] Steps;   // FieldInfo か int（添字）
        public readonly Type LeafType;
        public readonly string Text;

        public Fr932Path(object[] steps, Type leafType, string text) { Steps = steps; LeafType = leafType; Text = text; }

        /// <summary>最後のフィールド名（List&lt;int&gt; の要素ならそのリストの名前）。</summary>
        public string FieldName
        {
            get
            {
                for (int i = Steps.Length - 1; i >= 0; i--) if (Steps[i] is FieldInfo f) return f.Name;
                return "";
            }
        }

        public object? Get(object root)
        {
            object? cur = root;
            foreach (object st in Steps) cur = st is FieldInfo f ? f.GetValue(cur) : ((IList)cur!)[(int)st];
            return cur;
        }

        public void Set(object root, object? value) => SetAt(root, 0, value);

        private object? SetAt(object? node, int i, object? value)
        {
            if (i == Steps.Length) return value;
            if (Steps[i] is FieldInfo f)
            {
                object? child = SetAt(f.GetValue(node), i + 1, value);
                f.SetValue(node, child);   // node は箱入りの構造体か参照型。箱は呼び手へ返して書き戻す
                return node;
            }
            var list = (IList)node!;
            int k = (int)Steps[i];
            list[k] = SetAt(list[k], i + 1, value);
            return node;
        }
    }

    internal static class Fr932Paths
    {
        /// <summary>
        /// 値として丸ごと比べ・書き換える葉の型: 基本型・列挙・1 フィールドだけの値型（Money・Fx・TickIndex・EntityId・Phase）と、その Nullable。
        /// 2 フィールド以上の構造体はフィールドへ降りる（丸ごと乱数にすると統治の参照の検証をまず通らず、食い違いの名指しも粗くなる）。
        /// </summary>
        public static bool IsLeaf(Type t)
        {
            Type? un = Nullable.GetUnderlyingType(t);
            if (un is not null) return IsLeaf(un);
            return t.IsPrimitive || t.IsEnum || t == typeof(string)
                || (t.IsValueType && !StateGraph.MayContainReference(t) && StateGraph.InstanceFields(t).Length <= 1);
        }

        public static List<Fr932Path> Leaves(object root) { var o = new List<Fr932Path>(); Walk(root.GetType(), root, new List<object>(), root.GetType().Name, o, null, 0); return o; }
        public static List<Fr932Path> Lists(object root) { var o = new List<Fr932Path>(); Walk(root.GetType(), root, new List<object>(), root.GetType().Name, null, o, 0); return o; }

        /// <summary>リスト list の index 行（値 row・要素型 elem）の下の葉。</summary>
        public static List<Fr932Path> LeavesUnder(Fr932Path list, int index, object? row, Type elem)
        {
            var o = new List<Fr932Path>();
            var steps = new List<object>(list.Steps) { index };
            Walk(elem, row, steps, list.Text + "[" + index + "]", o, null, 0);
            return o;
        }

        private static void Walk(Type t, object? v, List<object> steps, string text, List<Fr932Path>? leaves, List<Fr932Path>? lists, int depth)
        {
            if (depth > 40) throw new InvalidOperationException("FR-932: 深さ上限 " + text);
            if (IsLeaf(t)) { leaves?.Add(new Fr932Path(steps.ToArray(), t, text)); return; }
            if (v is null) return;
            if (t.IsArray || StateGraph.IsIndexedList(t, out _))
            {
                Type et = t.IsArray ? t.GetElementType()! : t.GetGenericArguments()[0];
                if (!t.IsArray) lists?.Add(new Fr932Path(steps.ToArray(), t, text));
                var xs = (IList)v;
                for (int i = 0; i < xs.Count; i++)
                {
                    steps.Add(i);
                    Walk(et, xs[i], steps, text + "[" + i + "]", leaves, lists, depth + 1);
                    steps.RemoveAt(steps.Count - 1);
                }
                return;
            }
            Type rt = t.IsValueType ? t : v.GetType();
            foreach (FieldInfo f in StateGraph.InstanceFields(rt))
            {
                if (f.IsLiteral || f.IsStatic) continue;
                steps.Add(f);
                Walk(f.FieldType, f.GetValue(v), steps, text + "." + f.Name, leaves, lists, depth + 1);
                steps.RemoveAt(steps.Count - 1);
            }
        }
    }

    /// <summary>参照を含まない配列の中身をバイト列として扱う（生成と突き合わせの速さのためだけ）。</summary>
    internal static class Fr932Mem
    {
        private static readonly Dictionary<Type, int> _size = new Dictionary<Type, int>();
        private static readonly Dictionary<Type, int> _word = new Dictionary<Type, int>();

        public static int SizeOf(Type t)
        {
            lock (_size)
            {
                if (_size.TryGetValue(t, out int n)) return n;
                n = (int)typeof(Unsafe).GetMethod(nameof(Unsafe.SizeOf))!.MakeGenericMethod(t).Invoke(null, null)!;
                _size[t] = n;
                return n;
            }
        }

        /// <summary>long／int か、それだけを 1 つ持つ構造体なら 8／4。ほかは 0（反射で埋める）。</summary>
        public static int WordWidth(Type t)
        {
            lock (_word)
            {
                if (_word.TryGetValue(t, out int w)) return w;
                Type inner = t;
                if (t.IsValueType && !t.IsPrimitive && !t.IsEnum && t != typeof(Phase) && Nullable.GetUnderlyingType(t) is null)
                {
                    FieldInfo[] fs = StateGraph.InstanceFields(t);
                    inner = fs.Length == 1 ? fs[0].FieldType : typeof(void);
                }
                w = inner == typeof(long) ? 8 : inner == typeof(int) ? 4 : 0;
                if (w != 0 && SizeOf(t) != w) w = 0;
                _word[t] = w;
                return w;
            }
        }

        /// <summary>バイト列が等しければ全フィールドが等しい（逆は詰め物の差があるので言えない ⇒ 呼び手は要素ごとに見直す）。</summary>
        public static bool BytesEqual(Array a, Array b, Type et)
        {
            if (a.Length != b.Length) return false;
            int len = a.Length * SizeOf(et);
            var sa = MemoryMarshal.CreateReadOnlySpan(ref MemoryMarshal.GetArrayDataReference(a), len);
            var sb = MemoryMarshal.CreateReadOnlySpan(ref MemoryMarshal.GetArrayDataReference(b), len);
            return sa.SequenceEqual(sb);
        }
    }

    /// <summary>元と読み込み後を同時に降り、順序どおりに全フィールドを突き合わせる。</summary>
    internal static class Fr932Diff
    {
        public static void Compare(WorldState a, WorldState b, List<(string, string)> outp) =>
            Walk(typeof(WorldState), a, b, "WorldState", outp, 0);

        /// <summary>添字を落とした経路（同じフィールドの食い違いを 1 種に数える）。</summary>
        public static string Shape(string path)
        {
            var sb = new StringBuilder(path.Length);
            bool skip = false;
            foreach (char c in path)
            {
                if (c == '[') { sb.Append("[]"); skip = true; continue; }
                if (c == ']') { skip = false; continue; }
                if (!skip) sb.Append(c);
            }
            return sb.ToString();
        }

        private static string Fmt(object? x) => x switch
        {
            null => "null",
            Phase p => "Phase(" + p.ToIntExplicit() + ")",
            Money m => m.Raw.ToString(CultureInfo.InvariantCulture),
            Fx f => "Fx(" + f.Raw.ToString(CultureInfo.InvariantCulture) + ")",
            TickIndex t => "Tick(" + t.Value.ToString(CultureInfo.InvariantCulture) + ")",
            EntityId e => "Eid(" + e.Value.ToString(CultureInfo.InvariantCulture) + ")",
            _ => Convert.ToString(x, CultureInfo.InvariantCulture) ?? "?",
        };

        private static void Walk(Type t, object? a, object? b, string path, List<(string, string)> outp, int depth)
        {
            if (depth > 40) { outp.Add((path, "深さ上限")); return; }
            Type? un = Nullable.GetUnderlyingType(t);
            if (Fr932Paths.IsLeaf(t) || (un is not null && Fr932Paths.IsLeaf(un)))
            {
                if (!Equals(a, b)) outp.Add((path, Fmt(a) + " → " + Fmt(b)));
                return;
            }
            if (a is null || b is null)
            {
                if (a is null != b is null) outp.Add((path, (a is null ? "null" : "非 null") + " → " + (b is null ? "null" : "非 null")));
                return;
            }
            if (un is not null) t = un;
            if (!t.IsValueType && a.GetType() != b.GetType()) { outp.Add((path, "型 " + a.GetType().Name + " → " + b.GetType().Name)); return; }
            if (t.IsArray || StateGraph.IsIndexedList(t, out _))
            {
                Type et = t.IsArray ? t.GetElementType()! : t.GetGenericArguments()[0];
                var xa = (IList)a; var xb = (IList)b;
                if (xa.Count != xb.Count) { outp.Add((path, "要素数 " + xa.Count + " → " + xb.Count)); return; }
                if (t.IsArray && et.IsValueType && !StateGraph.MayContainReference(et) && Fr932Mem.BytesEqual((Array)a, (Array)b, et)) return;
                for (int i = 0; i < xa.Count; i++) Walk(et, xa[i], xb[i], path + "[" + i + "]", outp, depth + 1);
                return;
            }
            Type rt = t.IsValueType ? t : a.GetType();
            foreach (FieldInfo f in StateGraph.InstanceFields(rt))
            {
                if (f.IsLiteral || f.IsStatic) continue;
                Walk(f.FieldType, f.GetValue(a), f.GetValue(b), path + "." + f.Name, outp, depth + 1);
            }
        }
    }

    /// <summary>
    /// 0 件合格を防ぐ網羅の数え: 葉ごとに 2 通り以上の値を取ったか（起点の統治の 1 だけでは足りない）・
    /// リストと配列ごとに 1 度でも要素を持ったか（空のままのリストの下の葉は数えにすら上がらない）・
    /// null を取りうる枠が null と非 null の両方を通ったか。
    /// </summary>
    internal sealed class Fr932Coverage
    {
        private readonly Dictionary<string, object?> _first = new Dictionary<string, object?>(StringComparer.Ordinal);
        private readonly HashSet<string> _varied = new HashSet<string>(StringComparer.Ordinal);
        private readonly Dictionary<string, bool> _nonEmpty = new Dictionary<string, bool>(StringComparer.Ordinal);
        private readonly Dictionary<string, int> _nullSides = new Dictionary<string, int>(StringComparer.Ordinal);   // 1=null 2=非 null
        private readonly NullabilityInfoContext _nic = new NullabilityInfoContext();
        private readonly Dictionary<FieldInfo, bool> _declNullable = new Dictionary<FieldInfo, bool>();

        public int LeafCount => _first.Count;
        public int CollectionCount => _nonEmpty.Count;

        public void Observe(WorldState s) => Walk(typeof(WorldState), s, "WorldState", 0, null);

        /// <summary>null を取りうる枠 ＝ Nullable&lt;T&gt; か、`?` で宣言した参照型のフィールド。</summary>
        private bool DeclaredNullable(FieldInfo? f, Type t)
        {
            if (Nullable.GetUnderlyingType(t) is not null) return true;
            if (f is null || t.IsValueType) return false;
            if (!_declNullable.TryGetValue(f, out bool n))
                _declNullable[f] = n = _nic.Create(f).WriteState == NullabilityState.Nullable;
            return n;
        }

        private void Value(string shape, object? v)
        {
            if (_varied.Contains(shape)) return;
            if (!_first.TryGetValue(shape, out object? f)) { _first[shape] = v; return; }
            if (!Equals(f, v)) _varied.Add(shape);
        }

        private void Walk(Type t, object? v, string shape, int depth, FieldInfo? slot)
        {
            Type? un = Nullable.GetUnderlyingType(t);
            if (DeclaredNullable(slot, t))
            {
                _nullSides.TryGetValue(shape, out int m);
                _nullSides[shape] = m | (v is null ? 1 : 2);
            }
            if (Fr932Paths.IsLeaf(t) || (un is not null && Fr932Paths.IsLeaf(un))) { Value(shape, v); return; }
            if (t.IsArray || StateGraph.IsIndexedList(t, out _))
            {
                _nonEmpty.TryGetValue(shape, out bool ne);
                _nonEmpty[shape] = ne || (v is IList l && l.Count > 0);
            }
            if (v is null) return;
            if (un is not null) t = un;
            if (t.IsArray || StateGraph.IsIndexedList(t, out _))
            {
                Type et = t.IsArray ? t.GetElementType()! : t.GetGenericArguments()[0];
                var xs = (IList)v;
                string k = shape + "[]";
                if (Fr932Paths.IsLeaf(et))
                {
                    // 大きい固定長配列（8,400 要素）は 2 通りの値が見つかった所で打ち切る
                    for (int i = 0; i < xs.Count && !_varied.Contains(k); i++) Value(k, xs[i]);
                    return;
                }
                // 要素は同じ型の並びなので、網羅の数えには先頭 32 要素で足りる（#121 event_log の 512 要素を毎回全部辿らない）
                for (int i = 0; i < xs.Count && i < 32; i++) Walk(et, xs[i], k, depth + 1, null);
                return;
            }
            Type rt = t.IsValueType ? t : v.GetType();
            foreach (FieldInfo f in StateGraph.InstanceFields(rt))
            {
                if (f.IsLiteral || f.IsStatic) continue;
                Walk(f.FieldType, f.GetValue(v), shape + "." + f.Name, depth + 1, f);
            }
        }

        public List<string> NotVaried()
        {
            var o = new List<string>();
            foreach (var kv in _first) if (!_varied.Contains(kv.Key)) o.Add(kv.Key + " = " + Convert.ToString(kv.Value, CultureInfo.InvariantCulture));
            o.Sort(StringComparer.Ordinal);
            return o;
        }

        public List<string> NeverNonEmpty()
        {
            var o = new List<string>();
            foreach (var kv in _nonEmpty) if (!kv.Value) o.Add(kv.Key);
            o.Sort(StringComparer.Ordinal);
            return o;
        }

        public List<string> NullOneSided()
        {
            var o = new List<string>();
            foreach (var kv in _nullSides) if (kv.Value != 3) o.Add(kv.Key + (kv.Value == 1 ? "（null だけ）" : "（非 null だけ）"));
            o.Sort(StringComparer.Ordinal);
            return o;
        }
    }
}
