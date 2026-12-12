using System;
using System.Collections.Generic;
using System.Linq;
using Carrier.Core.Model;
using Carrier.Core.People;
using Xunit;

namespace Carrier.Tests
{
    /// <summary>人のシード生成（決定性・規則・重複・分布・経歴）。300 シード（1〜300）× 全席（SeatTable.All）。</summary>
    public class PeopleGenTests
    {
        private const int Seeds = 300;
        private static readonly PersonSpec[][] Worlds = Enumerable.Range(1, Seeds).Select(s => PeopleGen.Roster(s)).ToArray();

        private static bool Same(in PersonSpec a, in PersonSpec b)
            => a.Key == b.Key && a.Home == b.Home && a.Rank == b.Rank && a.Post == b.Post && a.SeatKey == b.SeatKey
            && a.Analysis == b.Analysis && a.Execution == b.Execution && a.Coordination == b.Coordination && a.Management == b.Management && a.Listening == b.Listening
            && a.SalesExpertise == b.SalesExpertise && a.NetworkExpertise == b.NetworkExpertise && a.CustomerCareExpertise == b.CustomerCareExpertise
            && a.HumanResourcesExpertise == b.HumanResourcesExpertise && a.FinanceExpertise == b.FinanceExpertise && a.StrategyLegalExpertise == b.StrategyLegalExpertise
            && a.Boldness == b.Boldness && a.Optimism == b.Optimism && a.Empathy == b.Empathy && a.Caution == b.Caution && a.Loyalty == b.Loyalty && a.Ambition == b.Ambition
            && a.Sex == b.Sex && a.Age == b.Age && a.Surname == b.Surname && a.GivenName == b.GivenName && a.JoinYear == b.JoinYear
            && a.Career.Equals(b.Career) && a.Look.Equals(b.Look);

        // ---- 試験 1 ----
        [Fact]
        public void Person_EqualsRoster_300Seeds_AllSeats_AnyOrder()
        {
            int n = 0, bad = 0;
            for (int s = 1; s <= Seeds; s++)
                for (int i = 0; i < 78; i++)
                {
                    n++;
                    if (!Same(PeopleGen.Person(s, SeatTable.All[i].PersonKey), Worlds[s - 1][i])) bad++;
                }
            Assert.Equal(23400, n);
            Assert.Equal(0, bad);
            // 逆順・部分取得でも同じ、同じ呼び出しは何度でも同じ
            for (int i = 77; i >= 0; i -= 7) Assert.True(Same(PeopleGen.Person(77, SeatTable.All[i].PersonKey), PeopleGen.Roster(77)[i]));
            Assert.True(Same(PeopleGen.PersonOfOfficer(5, 3), PeopleGen.Roster(5)[2]));
        }

        [Fact]
        public void Person_UnknownKey_Throws()
        {
            Assert.Throws<ArgumentException>(() => PeopleGen.Person(1, 8));
            Assert.Throws<ArgumentException>(() => PeopleGen.Person(1, 0));
            Assert.Throws<ArgumentException>(() => PeopleGen.Person(1, 9999));
            Assert.Throws<ArgumentException>(() => PeopleGen.Person(1, 8, DepartmentKind.Sales, OfficerRank.Director));
            Assert.Throws<ArgumentException>(() => PeopleGen.PersonOfOfficer(1, 101));
        }

        [Fact]
        public void SmallNameTable_CollisionsRedrawDeterministically_SurnameRetryLeavesOtherItems()
        {
            NameSet big = NameTables.Default;
            var small = new NameSet(new[] { "佐藤", "鈴木", "高橋", "田中", "伊藤", "渡辺", "山本", "中村" }, new[] { 5, 5, 5, 5, 5, 5, 5, 5 }, big.Given, big.GivenWeights);
            int redrawn = 0;
            for (int s = 1; s <= 50; s++)
            {
                PersonSpec[] a = PeopleGen.Roster(s, small, 8), b = PeopleGen.Roster(s, small, 8), c = PeopleGen.Roster(s, big, 8);
                Assert.Equal(8, a.Where(p => p.Surname != null).Select(p => p.Surname).Distinct().Count());
                for (int i = 0; i < 8; i++)
                {
                    Assert.True(Same(a[i], b[i]));
                    // 姓の試行番号 key2 は名・経歴・絵の乱数領域を使わない: 姓以外の項目は大きい表の結果と一致する
                    PersonSpec x = a[i], y = c[i];
                    x.Surname = null; y.Surname = null;
                    Assert.True(Same(x, y));
                }
                // 8 件が 8 通りに割れる確率はほぼ 0 なので、引き直しは多くのシードで起きる
                for (int i = 0; i < 8; i++) if (a[i].Surname != DraftSurname(s, SeatTable.All[i].PersonKey, small)) redrawn++;
            }
            Assert.True(redrawn > 0, "小さい表で引き直しが一度も起きなかった");
            Assert.Throws<InvalidOperationException>(() => PeopleGen.Roster(1, small, 9));
        }

        private static string DraftSurname(int seed, int key, NameSet n)
            => n.SurnameFromRoll(Carrier.Core.Rng.Rng.DrawBelow((ulong)seed, Carrier.Core.Rng.StreamId.WorldGen, key, PeopleGen.ItemSurname, 0, PeopleGen.PurposeId, n.SurnameTotal));

        // ---- 試験 2 ----
        [Fact]
        public void LookRules_300Seeds_AllSeats_ZeroViolations()
        {
            int n = 0, bad = 0, glasses = 0;
            var why = new List<string>();
            foreach (PersonSpec[] w in Worlds)
                foreach (PersonSpec p in w)
                {
                    n++;
                    List<string> v = LookRules.Violations(p.Look, p.Sex == Sex.Female, p.Age);
                    if (v.Count > 0) { bad++; if (why.Count < 5) why.Add(p.SeatKey + ":" + string.Join(",", v)); }
                    if (p.Look.Glasses >= 0) glasses++;
                    Assert.True(p.Look.Hair != p.Look.Face || p.Look.Face != p.Look.Body);
                }
            Assert.Equal(300 * SeatTable.All.Length, n);
            Assert.True(bad == 0, bad + " / " + n + " " + string.Join(" | ", why));
            Assert.True(glasses > 0);
        }

        [Fact]
        public void LookRules_ViolationsDetectsBrokenLooks_PositiveControl()
        {
            // 男の顔 + 女の髪・性別の食い違い・年代差・使えない元・眼鏡の無い元
            int mFace = Array.FindIndex(PartSources.All, p => p.Usable && !p.Female && p.Decade == 40);
            int fFace = Array.FindIndex(PartSources.All, p => p.Usable && p.Female && p.Decade == 40);
            int fHair = Array.FindIndex(PartSources.All, p => p.Usable && p.Female && p.Decade == 20);
            int unusable = Array.FindIndex(PartSources.All, p => !p.Usable);
            Assert.NotEmpty(LookRules.Violations(new LookSpec(fFace, mFace, mFace, -1), false, 40));
            Assert.NotEmpty(LookRules.Violations(new LookSpec(fHair, fFace, fFace, -1), true, 40));
            Assert.NotEmpty(LookRules.Violations(new LookSpec(unusable, mFace, mFace, -1), false, 40));
            Assert.NotEmpty(LookRules.Violations(new LookSpec(mFace, mFace, mFace, -1), false, 40));
            Assert.NotEmpty(LookRules.Violations(new LookSpec(mFace, mFace, 99, -1), false, 40));
            Assert.NotEmpty(LookRules.Violations(new LookSpec(mFace, mFace, Array.FindIndex(PartSources.All, p => p.Usable && !p.Female && p.Decade == 50), -1), false, 65));
        }

        // ---- 絵の候補が尽きた席の年齢の引き直し（回帰）----
        [Fact]
        public void AgeRedraw_Regression_Seed2313_Sakaki_ThrowsWithoutRedrawAndSucceedsWith()
        {
            // 引き直しを無効にした版（上限 1 回）では絵の候補が尽きて例外になる
            Assert.Throws<InvalidOperationException>(() => PeopleGen.Roster(2313, 1));
            PersonSpec[] w = PeopleGen.Roster(2313);
            PersonSpec sakaki = w.Single(x => x.SeatKey == "sakaki");
            Assert.NotEqual(PeopleGen.DraftAge(2313, sakaki.Key), sakaki.Age);
            Assert.InRange(sakaki.Age, OrgProfile.Of(OrgPost.ExecutiveOfficer).AgeLow, OrgProfile.Of(OrgPost.ExecutiveOfficer).AgeHigh);
            Assert.Empty(LookRules.Violations(sakaki.Look, sakaki.Sex == Sex.Female, sakaki.Age));
            Assert.Equal(string.Empty, CareerTemplates.Check(sakaki.Career, sakaki.Age, sakaki.JoinYear, sakaki.Post, SeatTable.Of(sakaki.Key).Home));
            Assert.True(Same(PeopleGen.Person(2313, sakaki.Key), sakaki));
        }

        [Fact]
        public void TenThousandWorlds_AllSeats_NoException_RulesHold_RedrawRate()
        {
            int seats = 0, coreSeats = 0, redrawn = 0, worldsRedrawn = 0, bad = 0;
            for (int seed = 1; seed <= 10000; seed++)
            {
                PersonSpec[] w = PeopleGen.Roster(seed);   // 例外なら赤
                int r = 0;
                foreach (PersonSpec p in w)
                {
                    seats++;
                    // 市場の席（末尾 30 席）は絵の組の残りが少ない所で引くので年齢の引き直しが多い。在籍の席の引き直しの稀さを見る
                    if (p.Key < SeatTable.FirstMarketKey) coreSeats++;
                    if (p.Key < SeatTable.FirstMarketKey && p.Age != PeopleGen.DraftAge(seed, p.Key)) r++;
                    OrgProfileRow row = OrgProfile.Of(p.Post);
                    if (p.Age < row.AgeLow || p.Age > row.AgeHigh || LookRules.Violations(p.Look, p.Sex == Sex.Female, p.Age).Count > 0
                        || CareerTemplates.Check(p.Career, p.Age, p.JoinYear, p.Post, SeatTable.Of(p.Key).Home).Length > 0) bad++;
                }
                redrawn += r; if (r > 0) worldsRedrawn++;
            }
            Assert.Equal(10000 * SeatTable.All.Length, seats);
            Assert.Equal(0, bad);
            // 引き直しは稀（試験の出力用に件数を残す）
            Assert.True(redrawn >= 1, "引き直し " + redrawn + "/" + seats + " 世界 " + worldsRedrawn);   // 役員席 1〜5 も同じ手順を通るため席は SeatTable.All の全席
            Assert.True(redrawn * 1000L < coreSeats, "引き直しが多すぎる " + redrawn + "/" + coreSeats);
        }

        // ---- 試験 3 ----
        [Fact]
        public void Uniqueness_300Seeds_Names_Surnames_Pairs_Looks_FixedPeople()
        {
            var fixedGiven = Enumerable.Range(0, FixedPeople.Count).Select(i => FixedPeople.Names[i, 2]).ToList();
            int worlds = 0, dupFull = 0, dupSurname = 0, dupPair = 0, dupLook = 0, fixedHit = 0, givenOver = 0;
            foreach (PersonSpec[] w in Worlds)
            {
                worlds++;
                PersonSpec[] g = w.Where(p => p.Surname != null).ToArray();
                dupFull += g.Length - g.Select(p => p.Surname + " " + p.GivenName).Distinct().Count();
                dupSurname += g.Length - g.Select(p => p.Surname).Distinct().Count();
                dupPair += g.Length - g.Select(p => p.Look.Hair * 64 + p.Look.Face).Distinct().Count();
                dupLook += g.Length - g.Select(p => p.Look.Hair * 10000 + p.Look.Face * 100 + p.Look.Body * 1000000 + p.Look.Glasses + 1).Distinct().Count();
                fixedHit += g.Count(p => FixedPeople.IsFixedSurname(p.Surname));
                givenOver += g.Select(p => p.GivenName).Concat(fixedGiven).GroupBy(x => x).Count(x => x.Count() > 2);
            }
            Assert.Equal(300, worlds);
            Assert.Equal(0, dupFull); Assert.Equal(0, dupSurname); Assert.Equal(0, dupPair); Assert.Equal(0, dupLook);
            Assert.Equal(0, fixedHit); Assert.Equal(0, givenOver);
        }

        // ---- 試験 4: 分布 ----
        private sealed class Obs { public OrgPost Post; public bool Female; public int Age; public int Seed; public int Key; public bool Glasses; }

        private static readonly Obs[] All = Worlds.SelectMany((w, si) => w.Select(p => new Obs
        { Post = p.Post, Female = p.Sex == Sex.Female, Age = p.Age, Seed = si + 1, Key = p.Key, Glasses = p.Look.Glasses >= 0 })).ToArray();

        private static (double mean, int p10, int p90) Expected(OrgProfileRow r)
        {
            double c = r.AgeCenter10 / 10.0, sd = r.AgeSd10 / 10.0;
            var w = new double[r.AgeHigh + 1]; double tot = 0;
            for (int a = r.AgeLow; a <= r.AgeHigh; a++) { w[a] = Math.Exp(-0.5 * (a - c) * (a - c) / (sd * sd)); tot += w[a]; }
            double mean = 0, cum = 0; int p10 = -1, p90 = -1;
            for (int a = r.AgeLow; a <= r.AgeHigh; a++)
            {
                mean += a * w[a] / tot; cum += w[a] / tot;
                if (p10 < 0 && cum >= 0.10) p10 = a;
                if (p90 < 0 && cum >= 0.90) p90 = a;
            }
            return (mean, p10, p90);
        }

        // 年齢の検査: 範囲違反数・平均の差・10%点と 90%点の差を返す
        private static List<string> AgeProblems(IEnumerable<(OrgPost post, int age)> data)
        {
            var bad = new List<string>();
            foreach (var g in data.GroupBy(d => d.post))
            {
                OrgProfileRow r = OrgProfile.Of(g.Key);
                int[] a = g.Select(d => d.age).OrderBy(x => x).ToArray();
                int outside = a.Count(x => x < r.AgeLow || x > r.AgeHigh);
                if (outside > 0) bad.Add(g.Key + " 範囲外 " + outside);
                var e = Expected(r);
                double mean = a.Average();
                if (Math.Abs(mean - e.mean) > 1.0) bad.Add(g.Key + " 平均 " + mean + " 期待 " + e.mean);
                if (Math.Abs(a[a.Length / 10] - e.p10) > 2) bad.Add(g.Key + " 10%点 " + a[a.Length / 10] + " 期待 " + e.p10);
                if (Math.Abs(a[a.Length * 9 / 10] - e.p90) > 2) bad.Add(g.Key + " 90%点 " + a[a.Length * 9 / 10] + " 期待 " + e.p90);
            }
            return bad;
        }

        private static List<string> RatioProblems(IEnumerable<(OrgPost post, bool female)> data)
        {
            var bad = new List<string>();
            foreach (var g in data.GroupBy(d => d.post))
            {
                double p = OrgProfile.Of(g.Key).FemalePermille / 1000.0; int n = g.Count(), k = g.Count(d => d.female);
                double sigma = Math.Sqrt(n * p * (1 - p));
                if (Math.Abs(k - n * p) > 3 * sigma) bad.Add(g.Key + " 女 " + k + "/" + n + " 期待 " + (n * p));
            }
            return bad;
        }

        private static List<string> GlassesProblems(IEnumerable<(bool female, int age, bool glasses)> data)
        {
            var bad = new List<string>();
            foreach (var g in data.GroupBy(d => (d.female, GlassesTable.DecadeIndex(d.age))))
            {
                double p = GlassesTable.Permille(g.Key.female, 20 + g.Key.Item2 * 10) / 1000.0; int n = g.Count(), k = g.Count(d => d.glasses);
                double sigma = Math.Sqrt(n * p * (1 - p));
                if (Math.Abs(k - n * p) > 3 * sigma) bad.Add((g.Key.female ? "女" : "男") + g.Key.Item2 + " " + k + "/" + n + " 期待 " + (n * p));
            }
            return bad;
        }

        private static List<string> NameProblems(IEnumerable<(bool female, int bucket, string name)> data, NameSet ns)
        {
            var bad = new List<string>();
            foreach (var g in data.GroupBy(d => (d.female, d.bucket)))
            {
                int n = g.Count(); long total = ns.GivenTotal(g.Key.female, g.Key.bucket);
                string[] names = ns.Given[(g.Key.female ? 5 : 0) + g.Key.bucket]; int[] w = ns.GivenWeights[(g.Key.female ? 5 : 0) + g.Key.bucket];
                var obs = g.GroupBy(d => d.name).ToDictionary(x => x.Key, x => x.Count());
                foreach (int i in Enumerable.Range(0, names.Length).OrderByDescending(i => w[i]).Take(20))
                {
                    double p = (double)w[i] / total; obs.TryGetValue(names[i], out int k);
                    // 名は 10 区分 × 上位 20 件 = 約 200 の比較を同時に行う。3σ（片側 0.13%）を 200 回なら正しい生成でも約 4 割は赤になるので、族全体で約 1% になる 4σ にする
                    // 壊れた版は 4σ でも赤になる。
                    if (Math.Abs(k - n * p) > 4 * Math.Sqrt(n * p * (1 - p))) bad.Add((g.Key.female ? "女" : "男") + g.Key.bucket + " " + names[i] + " " + k + " 期待 " + (n * p));
                }
            }
            return bad;
        }

        private static List<(bool female, int bucket, string name)> DraftNames()
        {
            var l = new List<(bool, int, string)>();
            for (int si = 0; si < Seeds; si++)
                foreach (PersonSpec p in Worlds[si])
                    l.Add((p.Sex == Sex.Female, NameTables.BucketOfBirthYear(OrgProfile.ReferenceCalendarYear - p.Age), PeopleGen.DraftGivenName(si + 1, p.Key, NameTables.Default, p.Sex == Sex.Female, p.Age)));
            return l;
        }

        [Fact]
        public void Distribution_Age_PerPost_RangeMeanPercentiles()
        {
            Assert.Equal(300 * SeatTable.All.Length, All.Length);
            // 市場の席（中途の課長採用の候補・SeatTable.FirstMarketKey から）は在籍の人ではないので、役職ごとの在籍の年齢分布から外す
            Assert.Empty(AgeProblems(All.Where(o => o.Key < SeatTable.FirstMarketKey).Select(o => (o.Post, o.Age))));
        }

        [Fact]
        public void Distribution_FemaleRatio_PerPost_Within3Sigma()
            => Assert.Empty(RatioProblems(All.Select(o => (o.Post, o.Female))));

        [Fact]
        public void Distribution_Glasses_SexByDecade_Within3Sigma()
            => Assert.Empty(GlassesProblems(All.Select(o => (o.Female, o.Age, o.Glasses))));

        [Fact]
        public void Distribution_GivenNames_Top20_SexByBirthDecade_Within3Sigma()
            => Assert.Empty(NameProblems(DraftNames(), NameTables.Default));

        [Fact]
        public void Distribution_BrokenGenerators_TurnRed()
        {
            // 年齢を常に下限にした
            Assert.NotEmpty(AgeProblems(All.Select(o => (o.Post, OrgProfile.Of(o.Post).AgeLow))));
            // 男女を逆にした
            Assert.NotEmpty(RatioProblems(All.Select(o => (o.Post, !o.Female))));
            // 眼鏡率を一律 30% にした（旧 GLASSES_CHANCE）
            Assert.NotEmpty(GlassesProblems(All.Select(o => (o.Female, o.Age, (o.Seed * 31 + o.Key * 17) % 10 < 3))));
            // 名を性別に関係なく引いた（反対の性の表から引く）
            NameSet ns = NameTables.Default;
            var wrong = DraftNames().Select((d, i) => (d.female, d.bucket, ns.GivenFromRoll(!d.female, d.bucket, i % ns.GivenTotal(!d.female, d.bucket)))).ToList();
            Assert.NotEmpty(NameProblems(wrong, ns));
        }

        // ---- 試験 5: 経歴 ----
        [Fact]
        public void Career_300Seeds_Conditions_Boundaries_Describe()
        {
            int n = 0, bad = 0, j1 = 0, j7 = 0, hire22 = 0, empty = 0, newGrad = 0, two = 0;
            var templates = new HashSet<int>();
            foreach (PersonSpec[] w in Worlds)
                foreach (PersonSpec p in w)
                {
                    n++;
                    if (CareerTemplates.Check(p.Career, p.Age, p.JoinYear, p.Post, SeatTable.Of(p.Key).Home).Length > 0) bad++;
                    if (p.JoinYear < 1 || p.JoinYear > 7 || 7 - p.JoinYear > 6) bad++;
                    if (p.JoinYear == 1) j1++;
                    if (p.JoinYear == 7) j7++;
                    if (CareerTemplates.HireAge(p.Age, p.JoinYear) == 22) hire22++;
                    if (p.Career.Company1 < 0) newGrad++;
                    if (p.Career.Company2 >= 0) two++;
                    templates.Add(p.Career.Template);
                    string text = CareerTemplates.Describe(p);
                    if (string.IsNullOrWhiteSpace(text) || text.Contains("null")) empty++;
                    // 組織名は完成名の表からだけ
                    if (p.Career.Company1 >= 0) Assert.Contains(CareerTemplates.Companies[p.Career.Company1], text);
                    Assert.Contains(p.Surname, text.Length > 0 ? text : p.Surname);
                }
            Assert.Equal(300 * SeatTable.All.Length, n);
            Assert.Equal(0, bad);
            Assert.Equal(0, empty);
            Assert.True(j1 > 0 && j7 > 0 && hire22 > 0 && newGrad > 0 && two > 0, $"境界 j1={j1} j7={j7} hire22={hire22} 新卒={newGrad} 2社={two}");
            Assert.Equal(4, templates.Count);
        }

        [Fact]
        public void Career_Check_DetectsBrokenCareers_PositiveControl()
        {
            var ok = new CareerSpec { Template = 2, School = 0, EntryAge = 22, Company1 = -1, Company2 = -1 };
            Assert.Equal(string.Empty, CareerTemplates.Check(ok, 22, 7, OrgPost.Staff, DepartmentKind.Sales));
            Assert.NotEmpty(CareerTemplates.Check(ok, 22, 6, OrgPost.Staff, DepartmentKind.Sales));   // 入社時 21 歳
            Assert.NotEmpty(CareerTemplates.Check(ok, 30, 0, OrgPost.Staff, DepartmentKind.Sales));   // 入社年度 0
            Assert.NotEmpty(CareerTemplates.Check(ok, 40, 5, OrgPost.Staff, DepartmentKind.Sales));   // 前職が要るのに無い
            var wrongT = ok; wrongT.Template = 0;
            Assert.NotEmpty(CareerTemplates.Check(wrongT, 22, 7, OrgPost.Staff, DepartmentKind.Sales));
        }
    }
}
