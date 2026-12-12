using System.Collections.Generic;
using Carrier.Core.Model;

namespace Carrier.Core.People
{
    public enum Sex : byte { Male, Female }

    /// <summary>
    /// 人の元データ。能力・専門性・性格（項目 0〜16）に、性別・年齢・氏名・入社年度・経歴・絵の組み合わせを足した（docs/core/people-generation.md）。
    /// 役員席 1〜5 は能力 5 値だけが固定表（FixedLinks）の値で、氏名・経歴・絵は他の席と同じく生成する。
    /// <see cref="SeatArt"/> で席を固定した席（手描きの絵を残す席）は Look が空（−1 の組）で、性別・年齢が絵に合う。
    /// </summary>
    public struct PersonSpec
    {
        public int Key;
        public DepartmentKind Home;
        public OfficerRank Rank;
        public int Analysis, Execution, Coordination, Management, Listening;
        public int SalesExpertise, NetworkExpertise, CustomerCareExpertise, HumanResourcesExpertise, FinanceExpertise, StrategyLegalExpertise;
        public int Boldness, Optimism, Empathy, Caution, Loyalty, Ambition;
        public int Honesty, Diligence;
        public Sex Sex;
        public int Age;
        public string Surname, GivenName;
        public int JoinYear;
        public CareerSpec Career;
        public LookSpec Look;
        public OrgPost Post;
        public string SeatKey;
    }

    /// <summary>
    /// 人をシードから作る入口。人は「席」の鍵 <c>personKey</c> と <c>masterSeed</c> だけで決まる（席の表 = SeatTable）。
    /// 抽選は WorldGen の purposeId 3、key0 = personKey、key1 = 項目番号（0〜16 は能力・専門性・性格・17 以降は下の Item*）、
    /// key2 = 引き直しの試行番号（0 から。衝突した項目だけが進める）。docs/core/contracts/rng-keys.md・docs/core/people-generation.md。
    /// 同じ世界の中の重複（姓・氏名・(髪, 顔)・絵の組み合わせ・同じ名は 2 件まで）は <see cref="Roster(long)"/> が席の並びの順に解決する。
    /// </summary>
    public static class PeopleGen
    {
        public const int PurposeId = 3;
        public const int MaxTrials = 64;
        // 同じ名は世界の中で 2 件まで。名の表の点は上位 10 位だけから作った擬似点で上位の名に偏る（誠・大輔など）ため、上位が埋まった後に残る質量が小さい。
        public const int MaxGivenTrials = 1024;
        // 絵の組（髪, 顔）は性別・年代・幅の制約で候補が少ない席（高齢の女性など）があり、既に使われた組を引き直す回数が要る。
        public const int MaxLookTrials = 256;
        // 絵の候補が尽きた席は、年齢を OrgProfile の範囲内で引き直す（key2 = 年齢の試行）。顔・髪・眼鏡の規則は緩めない。
        public const int MaxAgeTrials = 64;
        public const int ItemSex = 17, ItemAge = 18, ItemSurname = 19, ItemGiven = 20, ItemTenure = 21, ItemTemplate = 22, ItemSchool = 23,
            ItemEntryAge = 24, ItemCompany1 = 25, ItemCompany2 = 26, ItemYears1 = 27, ItemDept1 = 28, ItemDept2 = 29, ItemRole1 = 30, ItemRole2 = 31,
            ItemFace = 32, ItemHair = 33, ItemBody = 34, ItemGlassesRoll = 35, ItemGlassesSource = 36,
            // 正直さ・几帳面さ（ringi-spec §1・§6）。性格 0..100 の一様抽選で、項目 0〜16 の値は変えない
            ItemHonesty = 37, ItemDiligence = 38;
        // 能力 40..90、専門性は自部署 60..90・他 40..70、性格 0..100（docs/core/established-start.md「役員・部署の初期化」）。
        private const int AbilityLow = 40, AbilitySpan = 51;
        private const int HomeExpertiseLow = 60, OtherExpertiseLow = 40, ExpertiseSpan = 31;
        private const int AgeDrawsPerTry = 12;

        /// <summary>席の表の席を、席が持つ部署・階級で作る（Roster の同じ席と全項目一致）。</summary>
        public static PersonSpec Person(long masterSeed, int personKey) => Person(masterSeed, personKey, false);

        /// <summary>founding は創業から始めた会社（入社年度 7・経歴は入社を遊びの始まりとして引き直す。ほかの抽選は同じ・founding-start.md）</summary>
        public static PersonSpec Person(long masterSeed, int personKey, bool founding)
        {
            int index = IndexOf(personKey);
            return Resolve(masterSeed, NameTables.Default, index + 1, MaxAgeTrials, null, founding)[index];
        }

        /// <summary>
        /// 部署・階級を呼び出し側が指定する形（GovernanceBootstrap の今の呼び方）。能力・専門性・性格（項目 0〜16）は指定の部署・階級で、
        /// 他の項目は席の表の席から。席の表に無い personKey は ArgumentException。
        /// </summary>
        public static PersonSpec Person(long masterSeed, int personKey, DepartmentKind home, OfficerRank rank, bool founding = false)
        {
            PersonSpec p = Person(masterSeed, personKey, founding);
            SetLegacy(ref p, masterSeed, personKey, home, rank);
            ApplyAbilityLink(ref p);
            return p;
        }

        /// <summary>全席（SeatTable.All の並び）。同じ世界の中の重複を解決した正規の結果。</summary>
        public static PersonSpec[] Roster(long masterSeed) => Resolve(masterSeed, NameTables.Default, SeatTable.All.Length, MaxAgeTrials, null);

        /// <summary>
        /// 席の鍵 → 絵に合わせる性別・年齢の帯。表にある席は性別・年齢をその値に固定し、絵の組み合わせは作らない（Look は −1 の組）。
        /// 表に無い席と氏名・経歴の抽選の手順は <see cref="Roster(long)"/> と同じ。
        /// </summary>
        public static PersonSpec[] Roster(long masterSeed, IReadOnlyDictionary<string, SeatArt> art) => Resolve(masterSeed, NameTables.Default, SeatTable.All.Length, MaxAgeTrials, art);

        /// <summary>founding は創業から始めた会社の名簿（<see cref="Person(long, int, bool)"/>）</summary>
        public static PersonSpec[] Roster(long masterSeed, IReadOnlyDictionary<string, SeatArt> art, bool founding) => Resolve(masterSeed, NameTables.Default, SeatTable.All.Length, MaxAgeTrials, art, founding);

        /// <summary>名前の表を差し替え、席の先頭 count 件だけ解決する（衝突を必ず起こす小さな表の試験用）。</summary>
        public static PersonSpec[] Roster(long masterSeed, NameSet names, int count) => Resolve(masterSeed, names, count, MaxAgeTrials, null);

        /// <summary>年齢の引き直しの上限を指定する（1 = 引き直し無効。回帰試験が引き直し無しで例外になることを確かめる用）。</summary>
        public static PersonSpec[] Roster(long masterSeed, int maxAgeTrials) => Resolve(masterSeed, NameTables.Default, SeatTable.All.Length, maxAgeTrials, null);

        /// <summary>役員 Id（= personKey 1〜7）から同じ人を引く（再読込の後も氏名・性別・年齢・絵の指定が同じ）。</summary>
        public static PersonSpec PersonOfOfficer(long masterSeed, int officerId)
        {
            if (officerId < 1 || officerId > SeatTable.OfficerSeatCount) throw new System.ArgumentException("役員席でない Id: " + officerId);
            return Person(masterSeed, officerId);
        }

        /// <summary>役員 Id → 人。席の表に無い役員（中途採用の課長）は統治の状態の表（OfficerPeople）から人物キーを引く。人が結ばれていない Id は ArgumentException</summary>
        public static PersonSpec PersonOfOfficer(long masterSeed, GovernanceState g, int officerId)
        {
            int key = Governance.GovernanceBootstrap.PersonKeyOfOfficer(g, officerId);
            if (key < 0) throw new System.ArgumentException("人の結ばれていない役員 Id: " + officerId);
            return Person(masterSeed, key);
        }

        /// <summary>Id・DepartmentId は呼び出し側（GovernanceBootstrap）が採番して入れる。</summary>
        public static OfficerState Officer(long masterSeed, int personKey, DepartmentKind kind, OfficerRank rank, bool founding = false)
        {
            PersonSpec p = Person(masterSeed, personKey, kind, rank, founding);
            return new OfficerState
            {
                Rank = p.Rank,
                Analysis = p.Analysis, Execution = p.Execution, Coordination = p.Coordination, Management = p.Management, Listening = p.Listening,
                SalesExpertise = p.SalesExpertise, NetworkExpertise = p.NetworkExpertise, CustomerCareExpertise = p.CustomerCareExpertise,
                HumanResourcesExpertise = p.HumanResourcesExpertise, FinanceExpertise = p.FinanceExpertise, StrategyLegalExpertise = p.StrategyLegalExpertise,
                Boldness = p.Boldness, Optimism = p.Optimism, Empathy = p.Empathy, Caution = p.Caution, Loyalty = p.Loyalty, Ambition = p.Ambition,
                TenureQuarters = (7 - p.JoinYear) * 4,
                Honesty = p.Honesty, Diligence = p.Diligence,
            };
        }

        /// <summary>固定表で上書きする前の能力（項目 0〜4）。項目 0〜16 が変わっていないことの試験が使う。</summary>
        public static int GeneratedAbility(long masterSeed, int personKey, int item) => Ability(masterSeed, personKey, item);

        /// <summary>引き直しの前の名（試行 0）。名の分布の試験用: 同じ名 2 件までの上限が分布を歪めるので、上限の前の抽選そのものを見る。</summary>
        public static string DraftGivenName(long masterSeed, int personKey, NameSet names, bool female, int age)
            => DrawGiven(masterSeed, personKey, names, female, age, 0);

        /// <summary>年齢の試行 0 の年齢（絵の候補が尽きて引き直す前）。引き直しが起きた席の割合の計測用。</summary>
        public static int DraftAge(long masterSeed, int personKey)
            => DrawAge(masterSeed, personKey, OrgProfile.Of(SeatTable.Of(personKey).Post), 0);

        private static int IndexOf(int personKey)
        {
            if (!SeatTable.TryByPersonKey(personKey, out int i)) throw new System.ArgumentException("席の表に無い personKey: " + personKey);
            return i;
        }

        private static PersonSpec[] Resolve(long seed, NameSet names, int count, int maxAgeTrials, IReadOnlyDictionary<string, SeatArt> art, bool founding = false)
        {
            if (count < 0 || count > SeatTable.All.Length) throw new System.ArgumentOutOfRangeException(nameof(count));
            var result = new PersonSpec[count];
            var surnames = new HashSet<string>();
            var givenCount = new Dictionary<string, int>();
            var pairs = new HashSet<int>();
            var looks = new HashSet<long>();
            for (int i = 0; i < FixedPeople.Count; i++) Bump(givenCount, FixedPeople.Names[i, 2]);
            for (int idx = 0; idx < count; idx++)
            {
                Seat seat = SeatTable.All[idx];
                int key = seat.PersonKey;
                OrgProfileRow row = OrgProfile.Of(seat.Post);
                var p = new PersonSpec { Key = key, Post = seat.Post, SeatKey = seat.Key, Look = new LookSpec(-1, -1, -1, -1) };
                SetLegacy(ref p, seed, key, seat.Home, RankOf(seat.Post));
                SeatArt pin = default;
                bool pinned = art != null && art.TryGetValue(seat.Key, out pin);
                bool female = pinned ? pin.Female : IsFemale(seed, key, row);
                p.Sex = female ? Sex.Female : Sex.Male;
                bool placed = false;
                for (int at = 0; at < maxAgeTrials && !placed; at++)
                {
                    p.Age = DrawAge(seed, key, row, at);
                    if (pinned)
                    {
                        // 帯に入る年齢が試行の中に無い席（課長の若い帯など）は、最後の試行の年齢を帯に寄せる。
                        if ((p.Age < pin.AgeLow || p.Age > pin.AgeHigh) && at < maxAgeTrials - 1) continue;
                        p.Age = p.Age < pin.AgeLow ? pin.AgeLow : p.Age > pin.AgeHigh ? pin.AgeHigh : p.Age;
                        placed = true;
                        break;
                    }
                    placed = TryMakeLook(seed, key, female, p.Age, pairs, looks, out p.Look);
                }
                if (!placed) throw new System.InvalidOperationException("絵の組み合わせの引き直しが年齢の引き直しを含めて上限を超えた: 席 " + seat.Key);
                int tenureMax = p.Age - 22 < 6 ? p.Age - 22 : 6;
                p.JoinYear = 7 - (int)DrawT(seed, key, ItemTenure, 0, tenureMax + 1);
                ApplyAbilityLink(ref p);
                // 創業の会社に、まだ来ていない年度に入社した人はいない（全員 1年度入社）。抽選は項目ごとの鍵なので、ほかの項目の値は変わらない
                if (founding) p.JoinYear = 7;

                p.Surname = DrawSurname(seed, key, names, surnames);
                surnames.Add(p.Surname);
                for (int t = 0; t < MaxGivenTrials && p.GivenName == null; t++)
                {
                    string g = DrawGiven(seed, key, names, female, p.Age, t);
                    if (!givenCount.TryGetValue(g, out int c) || c < 2) p.GivenName = g;
                }
                // 席が増えて同じ年代の同性の名の候補が尽きた世界（試験の seed 8903 の男 46 歳）は、隣の年代の名の表から引く（近い年代から・決定的）。
                for (int far = 1; far < 5 && p.GivenName == null; far++)
                    for (int dir = -1; dir <= 1 && p.GivenName == null; dir += 2)
                    {
                        int b = NameTables.BucketOfBirthYear(OrgProfile.ReferenceCalendarYear - p.Age) + dir * far;
                        if (b < 0 || b > 4) continue;
                        for (int t = 0; t < MaxTrials && p.GivenName == null; t++)
                        {
                            string g = names.GivenFromRoll(female, b, DrawT(seed, key, ItemGiven, MaxGivenTrials + far * 128 + (dir > 0 ? 64 : 0) + t, names.GivenTotal(female, b)));
                            if (!givenCount.TryGetValue(g, out int c) || c < 2) p.GivenName = g;
                        }
                    }
                if (p.GivenName == null) throw new System.InvalidOperationException("名の引き直しが上限を超えた: 席 " + seat.Key + " seed " + seed + " 女 " + female + " 年齢 " + p.Age);
                Bump(givenCount, p.GivenName);
                p.Career = MakeCareer(seed, key, seat, p.Age, p.JoinYear);
                result[idx] = p;
            }
            return result;
        }

        private static void Bump(Dictionary<string, int> d, string k)
        {
            d.TryGetValue(k, out int c);
            d[k] = c + 1;
        }

        private static string DrawSurname(long seed, int key, NameSet names, HashSet<string> used)
        {
            for (int t = 0; t < MaxTrials; t++)
            {
                string s = names.SurnameFromRoll(DrawT(seed, key, ItemSurname, t, names.SurnameTotal));
                if (!used.Contains(s) && !FixedPeople.IsFixedSurname(s)) return s;
            }
            throw new System.InvalidOperationException("姓の引き直しが上限を超えた: personKey " + key);
        }

        private static string DrawGiven(long seed, int key, NameSet names, bool female, int age, int trial)
        {
            int bucket = NameTables.BucketOfBirthYear(OrgProfile.ReferenceCalendarYear - age);
            return names.GivenFromRoll(female, bucket, DrawT(seed, key, ItemGiven, trial, names.GivenTotal(female, bucket)));
        }

        private static bool IsFemale(long seed, int key, OrgProfileRow row) => DrawT(seed, key, ItemSex, 0, 1000) < row.FemalePermille;

        // 下限〜上限に切った正規分布。12 個の一様乱数の和（平均 5994・標準偏差 1000）で近似し、範囲外は次の試行（drawIndex = 試行 * 12 + i）。
        private static int DrawAge(long seed, int key, OrgProfileRow row, int ageTrial)
        {
            int sd = row.AgeSd10;
            for (int a = 0; a < MaxTrials; a++)
            {
                long sum = 0;
                for (int i = 0; i < AgeDrawsPerTry; i++)
                    sum += (long)(Carrier.Core.Rng.Rng.Draw((ulong)seed, Carrier.Core.Rng.StreamId.WorldGen, key, ItemAge, ageTrial, PurposeId, a * AgeDrawsPerTry + i) % 1000UL);
                long x10 = row.AgeCenter10 + (sum - 6000) * sd / 1000;
                int age = (int)((x10 + 5) / 10);
                if (x10 >= 0 && age >= row.AgeLow && age <= row.AgeHigh) return age;
            }
            throw new System.InvalidOperationException("年齢の引き直しが上限を超えた: personKey " + key);
        }

        private static CareerSpec MakeCareer(long seed, int key, Seat seat, int age, int joinYear)
        {
            var c = new CareerSpec { Company1 = -1, Company2 = -1 };
            int[] allowed = CareerTemplates.AllowedTemplates(seat.Post);
            c.Template = allowed[(int)DrawT(seed, key, ItemTemplate, 0, allowed.Length)];
            c.School = (int)DrawT(seed, key, ItemSchool, 0, CareerTemplates.Schools.Length);
            c.EntryAge = 22 + (int)DrawT(seed, key, ItemEntryAge, 0, 4);
            int hire = CareerTemplates.HireAge(age, joinYear);
            if (hire <= c.EntryAge) return c;
            int prior = hire - c.EntryAge;
            int nc = CareerTemplates.Companies.Length;
            string[] depts = CareerTemplates.DeptLabels(seat.Home);
            int ladder = CareerTemplates.Ladder(seat.Post).Length;
            c.Company1 = (int)DrawT(seed, key, ItemCompany1, 0, nc);
            c.Dept1 = (int)DrawT(seed, key, ItemDept1, 0, depts.Length);
            c.Role2 = (int)DrawT(seed, key, ItemRole2, 0, ladder);
            if (prior >= 8)
            {
                c.Company2 = (c.Company1 + 1 + (int)DrawT(seed, key, ItemCompany2, 0, nc - 1)) % nc;
                c.Years1 = 3 + (int)DrawT(seed, key, ItemYears1, 0, prior - 5);
                c.Dept2 = (int)DrawT(seed, key, ItemDept2, 0, depts.Length);
                c.Role1 = (int)DrawT(seed, key, ItemRole1, 0, c.Role2 + 1);
            }
            return c;
        }

        private static bool TryMakeLook(long seed, int key, bool female, int age, HashSet<int> pairs, HashSet<long> looks, out LookSpec look)
        {
            bool wantGlasses = DrawT(seed, key, ItemGlassesRoll, 0, 1000) < GlassesTable.Permille(female, age);
            int[] faces = LookRules.FaceCandidates(female, age, wantGlasses);
            look = new LookSpec(-1, -1, -1, -1);
            if (faces.Length == 0) return false;
            for (int t = 0; t < MaxLookTrials; t++)
            {
                int face = faces[(int)DrawT(seed, key, ItemFace, t, faces.Length)];
                int[] hairs = LookRules.HairCandidates(face);
                int hair = hairs[(int)DrawT(seed, key, ItemHair, t, hairs.Length)];
                if (pairs.Contains(hair * 64 + face)) continue;
                int[] bodies = LookRules.BodyCandidates(face, hair);
                int body = bodies[(int)DrawT(seed, key, ItemBody, t, bodies.Length)];
                int glasses = -1;
                if (wantGlasses)
                {
                    int[] gl = LookRules.GlassesCandidates(face);
                    glasses = gl[(int)DrawT(seed, key, ItemGlassesSource, t, gl.Length)];
                }
                long lk = (((long)(hair * 64 + face) * 64) + body) * 64 + glasses + 1;
                if (looks.Contains(lk)) continue;
                pairs.Add(hair * 64 + face); looks.Add(lk);
                look = new LookSpec(hair, face, body, glasses);
                return true;
            }
            return false;
        }

        // 階級は権限の計算用の近似（課員・課長は SectionChief・社内取締役は ExecutiveOfficer）。
        private static OfficerRank RankOf(OrgPost post)
        {
            switch (post)
            {
                case OrgPost.Staff: case OrgPost.SectionChief: return OfficerRank.SectionChief;
                case OrgPost.Director: return OfficerRank.Director;
                default: return OfficerRank.ExecutiveOfficer;
            }
        }

        private static void SetLegacy(ref PersonSpec p, long seed, int key, DepartmentKind? home, OfficerRank rank)
        {
            if (home.HasValue) p.Home = home.Value;
            p.Rank = rank;
            p.Analysis = Ability(seed, key, 0);
            p.Execution = Ability(seed, key, 1);
            p.Coordination = Ability(seed, key, 2);
            p.Management = Ability(seed, key, 3);
            p.Listening = Ability(seed, key, 4);
            p.SalesExpertise = Expertise(seed, key, 5, home == DepartmentKind.Sales);
            p.NetworkExpertise = Expertise(seed, key, 6, home == DepartmentKind.Network);
            p.CustomerCareExpertise = Expertise(seed, key, 7, home == DepartmentKind.CustomerCare);
            p.HumanResourcesExpertise = Expertise(seed, key, 8, home == DepartmentKind.HumanResources);
            p.FinanceExpertise = Expertise(seed, key, 9, home == DepartmentKind.Finance);
            p.StrategyLegalExpertise = Expertise(seed, key, 10, home == DepartmentKind.StrategyLegal);
            p.Boldness = Trait(seed, key, 11);
            p.Optimism = Trait(seed, key, 12);
            p.Empathy = Trait(seed, key, 13);
            p.Caution = Trait(seed, key, 14);
            p.Loyalty = Trait(seed, key, 15);
            p.Ambition = Trait(seed, key, 16);
            p.Honesty = Trait(seed, key, ItemHonesty);
            p.Diligence = Trait(seed, key, ItemDiligence);
        }

        // 結んだ席は能力 5 値だけが固定表の値になる（役員の釣り合いの数字を変えない）。
        private static void ApplyAbilityLink(ref PersonSpec p)
        {
            if (!FixedLinks.TryGet(p.Key, out FixedLinkEntry l)) return;
            p.Analysis = l.Analysis; p.Execution = l.Execution; p.Coordination = l.Coordination; p.Management = l.Management; p.Listening = l.Listening;
        }

        private static int Ability(long seed, int key, int item) => AbilityLow + (int)Draw(seed, key, item, AbilitySpan);
        private static int Expertise(long seed, int key, int item, bool home) => (home ? HomeExpertiseLow : OtherExpertiseLow) + (int)Draw(seed, key, item, ExpertiseSpan);
        private static int Trait(long seed, int key, int item) => (int)Draw(seed, key, item, 101);

        private static long Draw(long seed, int key, int item, long bound) => DrawT(seed, key, item, 0, bound);

        private static long DrawT(long seed, int key, int item, int trial, long bound)
            => Carrier.Core.Rng.Rng.DrawBelow((ulong)seed, Carrier.Core.Rng.StreamId.WorldGen, key, item, trial, PurposeId, bound);
    }
}
