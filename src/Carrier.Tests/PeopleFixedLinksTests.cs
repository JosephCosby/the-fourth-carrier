using System.Linq;
using Carrier.Core.Economy;
using Carrier.Core.Governance;
using Carrier.Core.Model;
using Carrier.Core.People;
using Xunit;

namespace Carrier.Tests
{
    public class PeopleFixedLinksTests
    {
        private static readonly int[][] Abilities =
        {
            new[] { 72, 68, 80, 62, 70 }, new[] { 85, 60, 58, 72, 55 }, new[] { 66, 72, 74, 70, 84 }, new[] { 64, 70, 76, 68, 82 }, new[] { 88, 52, 60, 74, 58 },
        };

        [Fact]
        public void Officers1To5_AbilitiesFromTable_6And7Generated_200Seeds()
        {
            for (int seed = 1; seed <= 200; seed++)
            {
                WorldState s = EstablishedStart.CreateFromSeed(seed);
                for (int id = 1; id <= 7; id++)
                {
                    OfficerState o = s.Governance.Officers.Single(x => x.Id == id);
                    PersonSpec p = PeopleGen.PersonOfOfficer(seed, id);
                    if (id <= 5)
                    {
                        Assert.Equal(Abilities[id - 1], new[] { o.Analysis, o.Execution, o.Coordination, o.Management, o.Listening });
                        Assert.NotNull(p.Surname); Assert.NotNull(p.GivenName);
                        Assert.True(p.Look.Face >= 0);
                        Assert.NotEqual(string.Empty, CareerTemplates.Describe(p));
                    }
                    else
                    {
                        Assert.NotNull(p.Surname);
                        Assert.Equal(PeopleGen.GeneratedAbility(seed, id, 0), o.Analysis);
                    }
                }
                    // 再読込の後も役員 Id から同じ人が引ける（保存されるのは seed と Id だけ）
                byte[] bytes = Carrier.Persistence.Serializer.ToCanonicalBytes(s);
                WorldState back = Carrier.Persistence.Serializer.FromCanonicalBytes(bytes);
                for (int id = 1; id <= 7; id++) Assert.Equal(PeopleGen.PersonOfOfficer(seed, id).Surname, PeopleGen.PersonOfOfficer(back.MasterSeed, id).Surname);
                Assert.Equal(seed, back.MasterSeed);
            }
        }

        [Fact]
        public void FixedPeopleNamesAndSurnames_NeverGenerated()
        {
            var names = Enumerable.Range(0, FixedPeople.Count).Select(i => FixedPeople.Names[i, 1] + " " + FixedPeople.Names[i, 2]).ToHashSet();
            for (int seed = 1; seed <= 100; seed++)
                foreach (PersonSpec p in PeopleGen.Roster(seed).Where(x => x.Surname != null))
                {
                    Assert.DoesNotContain(p.Surname + " " + p.GivenName, names);
                    Assert.False(FixedPeople.IsFixedSurname(p.Surname));
                }
            Assert.Equal(5, FixedLinks.All.Length);
            Assert.All(FixedLinks.All, l => Assert.InRange(l.PersonKey, 1, 5));
        }

        // 手描きの絵が残る席（SeatArt）: 性別・年齢の帯が絵に合い、絵の組み合わせは作らず、例外にならない。帯の無い席は Roster(seed) と同じ手順。
        [Fact]
        public void PinnedSeats_SexAndAgeBand_NoLook_NoException_300Seeds()
        {
            var art = new System.Collections.Generic.Dictionary<string, SeatArt>
            {
                ["officer-1"] = new SeatArt(true, 35, 48), ["officer-2"] = new SeatArt(false, 56, 64), ["officer-6"] = new SeatArt(true, 45, 58),
                ["m-planning-staff-1"] = new SeatArt(true, 38, 52), ["m-network-ops-1"] = new SeatArt(true, 22, 34), ["aoki"] = new SeatArt(true, 30, 33),
                ["sakaki"] = new SeatArt(true, 56, 64), ["kuroda"] = new SeatArt(false, 56, 64),
            };
            for (int seed = 1; seed <= 300; seed++)
            {
                PersonSpec[] w = PeopleGen.Roster(seed, art);
                PersonSpec[] plain = PeopleGen.Roster(seed);
                foreach (PersonSpec p in w)
                {
                    if (art.TryGetValue(p.SeatKey, out SeatArt a))
                    {
                        Assert.Equal(a.Female, p.Sex == Sex.Female);
                        Assert.InRange(p.Age, a.AgeLow, a.AgeHigh);
                        Assert.Equal(-1, p.Look.Face);
                        Assert.False(string.IsNullOrEmpty(p.Surname) || string.IsNullOrEmpty(p.GivenName));
                        Assert.Empty(CareerTemplates.Check(p.Career, p.Age, p.JoinYear, p.Post, SeatTable.Of(p.Key).Home));
                    }
                }
                Assert.Equal(plain[0].Analysis, w[0].Analysis);
                Assert.Equal(plain[0].Boldness, w[0].Boldness);
                Assert.Equal(SeatTable.All.Length, w.Select(x => x.Surname + " " + x.GivenName).Distinct().Count());
            }
        }
    }
}
