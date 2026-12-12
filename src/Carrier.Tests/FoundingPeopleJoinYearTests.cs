using System.Collections.Generic;
using System.Reflection;
using Carrier.Core.Economy;
using Carrier.Core.Governance;
using Carrier.Core.Model;
using Carrier.Core.People;
using Xunit;

namespace Carrier.Tests
{
    // 創業から始めた会社の人は全員 1年度入社（JoinYear=7・在籍 0・役員の在任 0 期）。姓名・性別・年齢・絵は IPO 直前の名簿と同じ（C3）。
    // founding の引数はリフレクションで引く（無い間もビルドを通し、試験だけが落ちる）。
    public sealed class FoundingPeopleJoinYearTests
    {
        private const int Seeds = 300, PersonAllSeatsSeeds = 10;
        private static readonly long[] StartSeeds = { 1L, 7L, 42L, 950301L, 8903L };

        private static readonly MethodInfo RosterFounding = typeof(PeopleGen).GetMethod("Roster",
            BindingFlags.Public | BindingFlags.Static, null, new[] { typeof(long), typeof(IReadOnlyDictionary<string, SeatArt>), typeof(bool) }, null);
        private static readonly MethodInfo PersonFounding = typeof(PeopleGen).GetMethod("Person",
            BindingFlags.Public | BindingFlags.Static, null, new[] { typeof(long), typeof(int), typeof(bool) }, null);

        private static void RequireApi()
        {
            Assert.True(RosterFounding != null, "PeopleGen.Roster(long, IReadOnlyDictionary<string, SeatArt>, bool founding) が無い（直す前）");
            Assert.True(PersonFounding != null, "PeopleGen.Person(long, int, bool founding) が無い（直す前）");
        }

        private static PersonSpec[] Roster(long seed, IReadOnlyDictionary<string, SeatArt> art, bool founding)
            => (PersonSpec[])RosterFounding.Invoke(null, new object[] { seed, art, founding });

        private static PersonSpec Person(long seed, int key, bool founding)
            => (PersonSpec)PersonFounding.Invoke(null, new object[] { seed, key, founding });

        private static bool Same(in PersonSpec a, in PersonSpec b)
            => a.Key == b.Key && a.Home == b.Home && a.Rank == b.Rank && a.Post == b.Post && a.SeatKey == b.SeatKey
            && a.Analysis == b.Analysis && a.Execution == b.Execution && a.Coordination == b.Coordination && a.Management == b.Management && a.Listening == b.Listening
            && a.SalesExpertise == b.SalesExpertise && a.NetworkExpertise == b.NetworkExpertise && a.CustomerCareExpertise == b.CustomerCareExpertise
            && a.HumanResourcesExpertise == b.HumanResourcesExpertise && a.FinanceExpertise == b.FinanceExpertise && a.StrategyLegalExpertise == b.StrategyLegalExpertise
            && a.Boldness == b.Boldness && a.Optimism == b.Optimism && a.Empathy == b.Empathy && a.Caution == b.Caution && a.Loyalty == b.Loyalty && a.Ambition == b.Ambition
            && a.Honesty == b.Honesty && a.Diligence == b.Diligence
            && a.Sex == b.Sex && a.Age == b.Age && a.Surname == b.Surname && a.GivenName == b.GivenName && a.JoinYear == b.JoinYear
            && a.Career.Equals(b.Career) && a.Look.Equals(b.Look);

        // 創業の名簿は入社年度と経歴だけが変わり、ほかの抽選（姓名・性別・年齢・絵・能力）は IPO 直前の名簿と一致する
        private static void AssertFoundingMatches(in PersonSpec f, in PersonSpec e, long seed)
        {
            string at = " seed " + seed + " 席 " + e.SeatKey;
            Assert.True(f.Key == e.Key && f.SeatKey == e.SeatKey && f.Post == e.Post && f.Home == e.Home && f.Rank == e.Rank, "席が違う" + at);
            Assert.True(f.Surname == e.Surname && f.GivenName == e.GivenName, "姓名が違う" + at);
            Assert.True(f.Sex == e.Sex && f.Age == e.Age, "性別・年齢が違う" + at);
            Assert.True(f.Look.Equals(e.Look), "絵が違う" + at);
            Assert.True(f.Analysis == e.Analysis && f.Execution == e.Execution && f.Coordination == e.Coordination && f.Management == e.Management && f.Listening == e.Listening
                && f.Boldness == e.Boldness && f.Optimism == e.Optimism && f.Empathy == e.Empathy && f.Caution == e.Caution && f.Loyalty == e.Loyalty && f.Ambition == e.Ambition
                && f.Honesty == e.Honesty && f.Diligence == e.Diligence, "能力・性格が違う" + at);
            Assert.True(f.JoinYear == 7, "入社年度が 7 でない（" + f.JoinYear + "）" + at);
            string check = CareerTemplates.Check(f.Career, f.Age, f.JoinYear, f.Post, SeatTable.Of(f.Key).Home);
            Assert.True(check.Length == 0, "経歴が条件違反: " + check + at);
        }

        [Fact]
        public void Founding_Roster_JoinAtStart_SameNamesAgesLooks_CareersValid()
        {
            RequireApi();
            int changed = 0;
            for (long seed = 1; seed <= Seeds; seed++)
            {
                PersonSpec[] established = PeopleGen.Roster(seed);
                PersonSpec[] founding = Roster(seed, null, true);
                Assert.Equal(established.Length, founding.Length);
                // founding=false は今の名簿のまま
                PersonSpec[] plain = Roster(seed, null, false);
                for (int i = 0; i < established.Length; i++) Assert.True(Same(plain[i], established[i]), "founding=false が Roster(seed) と違う seed " + seed + " 席 " + established[i].SeatKey);
                for (int i = 0; i < founding.Length; i++)
                {
                    AssertFoundingMatches(founding[i], established[i], seed);
                    if (established[i].JoinYear != 7) changed++;
                    // Person は席ごとに名簿を先頭から解く（席の数の 2 乗）ので、全席は先頭 10 シード・ほかのシードは最後の席だけ
                    if (seed > PersonAllSeatsSeeds && i != founding.Length - 1) continue;
                    Assert.True(Same(Person(seed, founding[i].Key, true), founding[i]), "Person(seed, key, true) が名簿の同じ席と違う seed " + seed + " 席 " + founding[i].SeatKey);
                    Assert.True(Same(Person(seed, founding[i].Key, false), established[i]), "Person(seed, key, false) が Person(seed, key) と違う seed " + seed + " 席 " + founding[i].SeatKey);
                }
            }
            // IPO 直前の名簿には 7 以外の入社年度があり、この試験は入社年度の固定を見分けている
            Assert.True(changed > 0);

            // 手描きの絵の席（SeatArt）がある名簿でも同じ
            var art = new Dictionary<string, SeatArt>
            {
                ["officer-1"] = new SeatArt(true, 35, 48), ["officer-2"] = new SeatArt(false, 56, 64), ["officer-6"] = new SeatArt(true, 45, 58),
                ["aoki"] = new SeatArt(true, 30, 33), ["sakaki"] = new SeatArt(true, 56, 64),
            };
            for (long seed = 1; seed <= 50; seed++)
            {
                PersonSpec[] established = PeopleGen.Roster(seed, art);
                PersonSpec[] founding = Roster(seed, art, true);
                for (int i = 0; i < founding.Length; i++) AssertFoundingMatches(founding[i], established[i], seed);
            }
        }

        [Fact]
        public void Start_OfficersHaveZeroTenure_EstablishedUnchanged()
        {
            int nonZero = 0;
            foreach (long seed in StartSeeds)
            {
                WorldState est = EstablishedStart.CreateFromSeed(seed);
                foreach (OfficerState o in est.Governance.Officers)
                {
                    int key = GovernanceBootstrap.PersonKeyOfOfficer(est.Governance, o.Id);
                    Assert.Equal((7 - PeopleGen.Person(seed, key).JoinYear) * 4, o.TenureQuarters);
                    if (o.TenureQuarters != 0) nonZero++;
                }

                WorldState fs = FoundingStart.Create(seed);
                Assert.Equal(est.Governance.Officers.Count, fs.Governance.Officers.Count);
                for (int i = 0; i < fs.Governance.Officers.Count; i++)
                {
                    OfficerState f = fs.Governance.Officers[i], e = est.Governance.Officers[i];
                    Assert.True(f.TenureQuarters == 0, "創業の役員の在任が 0 でない seed " + seed + " 役員 " + f.Id + " 在任 " + f.TenureQuarters);
                    // 在任のほかは IPO 直前と同じ人
                    Assert.True(f.Id == e.Id && f.Rank == e.Rank && f.DepartmentId == e.DepartmentId && f.Specialist == e.Specialist
                        && f.Analysis == e.Analysis && f.Execution == e.Execution && f.Coordination == e.Coordination && f.Management == e.Management && f.Listening == e.Listening
                        && f.Boldness == e.Boldness && f.Optimism == e.Optimism && f.Empathy == e.Empathy && f.Caution == e.Caution && f.Loyalty == e.Loyalty && f.Ambition == e.Ambition
                        && f.Honesty == e.Honesty && f.Diligence == e.Diligence, "創業の役員が IPO 直前の同じ役員と違う seed " + seed + " 役員 " + f.Id);
                }
            }
            Assert.True(nonZero > 0);
        }
    }
}
