using System.Collections.Generic;
using System.Linq;
using Carrier.Core.Model;
using Carrier.Core.People;
using Xunit;

namespace Carrier.Tests
{
    /// <summary>人のシード生成の部品の表（席・素材・名前・役職・眼鏡・経歴の表）の形と照合。</summary>
    public class PeopleTablesTests
    {
        [Fact]
        public void SeatTable_78Seats_OfficersMembersNamed_KeysUniqueAndStable()
        {
            Seat[] all = SeatTable.All;
            Assert.Equal(110, all.Length); // 78 席＋市場の席 30（中途の課長採用の候補）＋来客の席 2
            Assert.Equal(110, all.Select(s => s.Key).Distinct().Count());
            Assert.Equal(110, all.Select(s => s.PersonKey).Distinct().Count());
            for (int i = 0; i < 7; i++) { Assert.Equal(i + 1, all[i].PersonKey); Assert.Equal("officer-" + (i + 1), all[i].Key); }
            for (int i = 7; i < 76; i++) Assert.Equal(101 + (i - 7), all[i].PersonKey);
            // 末尾に足した 2 席（取締役会の独立社外取締役・営業部の執行役員）
            Assert.Equal("outside-director-1", all[76].Key); Assert.Equal(170, all[76].PersonKey);
            Assert.Equal("executive-sales", all[77].Key); Assert.Equal(171, all[77].PersonKey);
            Assert.Equal(56, all.Count(s => s.Key.StartsWith("m-")));
            Assert.Equal(OrgPost.ExecutiveOfficer, all[6].Post);
            for (int i = 0; i < 6; i++) Assert.Equal(OrgPost.Director, all[i].Post);
            // named 13 は並びの 64〜76 番目
            string[] named = { "kuroda", "mori", "aoki", "sato", "ishii", "endo", "seo", "miura", "onishi", "yuzuki", "manabe", "ono", "sakaki" };
            for (int i = 0; i < 13; i++) Assert.Equal(named[i], all[63 + i].Key);
            // 固定 11 人・circ-a/b/c は席にしない
            for (int i = 0; i < FixedPeople.Count; i++) Assert.False(SeatTable.TryByKey(FixedPeople.Names[i, 0], out _));
            Assert.False(SeatTable.TryByKey("circ-a", out _));
            Assert.Equal(58, all.Count(s => s.Post == OrgPost.Staff));
            Assert.Equal(40, all.Count(s => s.Post == OrgPost.SectionChief)); // 課長 8＋市場の席 30＋来客の席 2
            Assert.Equal("visit-bank", all[108].Key); Assert.Equal(202, all[108].PersonKey);
            Assert.Equal("visit-client", all[109].Key); Assert.Equal(203, all[109].PersonKey);
            Assert.Equal(8, all.Count(s => s.Post == OrgPost.Director));
            Assert.Equal(3, all.Count(s => s.Post == OrgPost.ExecutiveOfficer));   // officer-7・sakaki・miyamoto
            Assert.Equal(1, all.Count(s => s.Post == OrgPost.InternalDirector));   // outside-director-1
        }

        [Fact]
        public void SeatTable_Resolvers_KeyToPersonKey_SectionOf_VoiceAliases_UnknownThrows()
        {
            Assert.Equal(101, SeatTable.PersonKeyOf("m-planning-staff-1"));
            Assert.Equal(165, SeatTable.PersonKeyOf("onishi"));
            Assert.Equal(("network", "工事課"), SeatTable.SectionOf(SeatTable.PersonKeyOf("onishi")));
            Assert.Equal(("legal", null), SeatTable.SectionOf(7));
            Assert.Equal("m-secretary-staff-1", SeatTable.SeatOfVoice("01").Key);
            Assert.Equal("m-network-ops-1", SeatTable.SeatOfVoice("05").Key);
            for (int v = 1; v <= 7; v++) Assert.True(SeatTable.TryByKey(SeatTable.SeatOfVoice("0" + v).Key, out _));
            Assert.Equal(7, SeatTable.VoiceAliases.GetLength(0));
            Assert.Throws<System.ArgumentException>(() => SeatTable.PersonKeyOf("asakura"));
            Assert.Throws<System.ArgumentException>(() => SeatTable.Of(8));
            Assert.Throws<System.ArgumentException>(() => SeatTable.Of(100));
            Assert.Throws<System.ArgumentException>(() => SeatTable.SeatOfVoice("08"));
        }

        [Fact]
        public void PartSources_60Entries_48Usable_IndexByFileOrder()
        {
            PartSource[] a = PartSources.All;
            Assert.Equal(60, a.Length);
            for (int i = 0; i < 60; i++) Assert.Equal(i, a[i].Index);
            Assert.True(a.Select(x => x.File).SequenceEqual(a.Select(x => x.File).OrderBy(x => x, System.StringComparer.Ordinal)));
            Assert.Equal(60, a.Select(x => x.Sha256).Distinct().Count());
            Assert.All(a, x => Assert.Equal(64, x.Sha256.Length));
            Assert.Equal(48, a.Count(x => x.Usable));
            string[] unusable = { "03-4", "03-5", "05-1", "05-3", "09-2", "09-3", "10-2", "11-1", "11-2", "12-2", "12-3", "12-5" };
            Assert.True(a.Where(x => !x.Usable).Select(x => x.File.Substring(6, 4)).SequenceEqual(unusable));
            Assert.Equal(30, a.Count(x => !x.Female));
            Assert.Equal(14, a.Count(x => x.HasGlasses));
        }

        [Fact]
        public void NameTables_Sizes_AndFixedNamesInTheTable()
        {
            NameSet n = NameTables.Default;
            Assert.Equal(300, n.Surnames.Length);
            Assert.Equal(300, n.Surnames.Distinct().Count());
            Assert.Equal(new[] { 22, 23, 27, 31, 16, 16, 23, 27, 33, 15 }.OrderBy(x => x), n.Given.Select(g => g.Length).OrderBy(x => x));
            // 重みは全て 1・姓は字順の表（人数・順位の転載を外したため）
            Assert.Equal("三宅", n.Surnames[0]);
            Assert.Equal("齋藤", n.Surnames[299]);
            Assert.Equal(1, n.SurnameWeights[0]);
            Assert.Equal("三宅", n.SurnameFromRoll(0));
            Assert.Equal("三宅", n.SurnameFromRoll(0));
            Assert.Equal("三浦", n.SurnameFromRoll(1));
            Assert.Equal("齋藤", n.SurnameFromRoll(n.SurnameTotal - 1));
            Assert.Throws<System.ArgumentOutOfRangeException>(() => n.SurnameFromRoll(n.SurnameTotal));
            Assert.Equal(22, n.GivenTotal(false, 0));
            Assert.Equal(31, n.GivenTotal(false, 3));
            Assert.Equal(33, n.GivenTotal(true, 3));
            Assert.Equal("修", n.GivenFromRoll(false, 0, 0));
            Assert.Equal("ゆかり", n.GivenFromRoll(true, 0, 0));
            for (int s = 0; s < 2; s++)
                for (int b = 0; b < 5; b++)
                {
                    string[] names = n.Given[s * 5 + b];
                    Assert.Equal(names.Length, names.Distinct().Count());
                    Assert.All(n.GivenWeights[s * 5 + b], w => Assert.True(w > 0));
                }
            Assert.Equal(0, NameTables.BucketOfBirthYear(1962));
            Assert.Equal(2, NameTables.BucketOfBirthYear(1989));
            Assert.Equal(4, NameTables.BucketOfBirthYear(2000));
            Assert.Equal(4, NameTables.BucketOfBirthYear(2004));
            Assert.Equal(11, FixedPeople.Count);
            Assert.True(FixedPeople.IsFixedSurname("小林"));
            Assert.False(FixedPeople.IsFixedSurname("佐藤"));
        }

        [Fact]
        public void OrgProfile_FiveRows_FourProvisional_GlassesTableValues()
        {
            Assert.Equal(5, OrgProfile.Rows.Length);
            Assert.Equal(4, OrgProfile.Rows.Count(r => r.Provisional));
            Assert.False(OrgProfile.Of(OrgPost.InternalDirector).Provisional);
            foreach (OrgProfileRow r in OrgProfile.Rows)
            {
                Assert.True(r.AgeLow * 10 < r.AgeCenter10 && r.AgeCenter10 < r.AgeHigh * 10);
                Assert.True(r.FemalePermille > 0 && r.Basis.Length > 0);
            }
            Assert.Equal(105, OrgProfile.Of(OrgPost.Staff).AgeSd10);
            Assert.Equal(2026, OrgProfile.ReferenceCalendarYear);
            Assert.Equal(347, GlassesTable.Permille(false, 22));
            Assert.Equal(461, GlassesTable.Permille(false, 64));
            Assert.Equal(127, GlassesTable.Permille(true, 29));
            Assert.Equal(186, GlassesTable.Permille(true, 30));
            Assert.Equal(280, GlassesTable.Permille(true, 60));
            Assert.Equal(382, GlassesTable.Permille(false, 59));
        }

        [Fact]
        public void CareerTables_40Companies_20Schools_Distinct_LadderAndDeptsNonEmpty()
        {
            Assert.Equal(40, CareerTemplates.Companies.Length);
            Assert.Equal(40, CareerTemplates.Companies.Distinct().Count());
            Assert.Equal(20, CareerTemplates.Schools.Length);
            Assert.Equal(20, CareerTemplates.Schools.Distinct().Count());
            Assert.Equal(4, CareerTemplates.TemplateNames.Length);
            foreach (OrgPost p in new[] { OrgPost.Staff, OrgPost.SectionChief, OrgPost.Director, OrgPost.ExecutiveOfficer, OrgPost.InternalDirector })
            {
                Assert.True(CareerTemplates.Ladder(p).Length > 0);
                Assert.True(CareerTemplates.AllowedTemplates(p).Length > 0);
            }
            foreach (DepartmentKind? h in new DepartmentKind?[] { null, DepartmentKind.Sales, DepartmentKind.Network, DepartmentKind.CustomerCare, DepartmentKind.HumanResources, DepartmentKind.Finance, DepartmentKind.StrategyLegal })
                Assert.True(CareerTemplates.DeptLabels(h).Length > 0);
        }
    }
}
