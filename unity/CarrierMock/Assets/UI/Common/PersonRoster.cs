using System;
using System.Collections.Generic;

// 根拠: docs/ui/screens/S19-hr-info.md「人のデータ」「ほかの画面からの入口」（人事情報と人の紙が同じ表を引く）
public static partial class PersonRoster
{
    // 人の絵がそろうまでの暫定（タスク 20261028-984c18cc）
    private static readonly HashSet<string> SketchKeys = new HashSet<string>
    {
        "asakura", "kuze", "mizuno", "enomoto", "aihara", "takase", "nishimura", "miyamoto", "kobayashi", "tanabe", "hara",
    };

    // 絵に枠の無い顔だけを枠の中に入れる（h1-face は絵の中に枠がある）
    private static readonly HashSet<string> FramedFaceKeys = new HashSet<string>
    {
        "miyamoto", "tanabe", "onishi", "yuzuki", "manabe", "seo", "miura",
        "kuroda", "mori", "aoki", "sato", "ishii", "endo",
    };

    // 固定は asakura・kuze・mizuno・enomoto の 4 人だけ。残りは席から生成する（SketchSeats の 20 人・m- の課員 56 人・役員 7）ので、下の氏名・入社年度・能力は空で、Rebuild が席の値を入れる。
    // 席は SeatTable の席の鍵。役員席 1〜6 は Core の役職そのもの（企画法務の部長＝seo）。社外取締役（aihara）と営業部の執行役員（miyamoto）は Core の役員席に無い役どころなので、SeatTable の末尾に足した席に結ぶ。
    // 性別・年齢の帯は絵に合わせる（役員席の 6 人と aihara・miyamoto は Assets/Art/Textures/person-sketch-<鍵>.png を見て決めた・named は ArtSource/people.json の sex・age の帯 young=22〜34・mid=38〜52・senior=56〜64）。
    private static readonly (string Key, string Seat, bool Female, int AgeLow, int AgeHigh)[] SketchSeats =
    {
        ("takase", "officer-1", true, 35, 48),
        ("nishimura", "officer-2", false, 56, 64),
        ("hara", "officer-3", true, 52, 64),
        ("tanabe", "officer-4", true, 45, 58),
        ("kobayashi", "officer-5", false, 35, 46),
        ("seo", "officer-6", false, 56, 64),
        ("aihara", "outside-director-1", true, 45, 58),
        ("miyamoto", "executive-sales", false, 45, 58),
        ("kuroda", "kuroda", false, 56, 64),
        ("mori", "mori", false, 38, 52),
        ("aoki", "aoki", true, 22, 34),
        ("sato", "sato", false, 38, 52),
        ("ishii", "ishii", false, 38, 52),
        ("endo", "endo", false, 38, 52),
        ("miura", "miura", true, 38, 52),
        ("onishi", "onishi", true, 38, 52),
        ("yuzuki", "yuzuki", false, 56, 64),
        ("manabe", "manabe", true, 22, 34),
        ("ono", "ono", false, 38, 52),
        ("sakaki", "sakaki", true, 56, 64),
    };

    // 来客の場面に立つ社外の人（銀行の担当・取引先の人）。名簿の外で、席の鍵がそのまま人の鍵。名前と絵はシードから作る（固定の 4 人以外は焼き込まない）。
    // 性別・年齢は課長の席の帯（30〜64）の中で決めた物で、帯に合う顔の部品の組を FaceCore の extras（市場の席の後ろ）が配る。絵が足りない世界は HasPlate が偽になり、場面は 2D の前置きのまま
    private static readonly (string Key, string Role, bool Female, int AgeLow, int AgeHigh)[] OutsideSeats =
    {
        ("visit-bank", L.T("取引銀行の担当"), true, 35, 48),
        ("visit-client", L.T("取引先の担当"), false, 45, 58),
    };

    public static bool IsOutsideKey(string key)
    {
        foreach (var outside in OutsideSeats) if (outside.Key == key) return true;
        return false;
    }

    // 絵を先に組まない席（出る年が限られる中途採用の候補と来客）
    public static bool IsOccasionalKey(string key) => IsMarketKey(key) || IsOutsideKey(key);

    private static long _builtSeed;
    private static bool _builtFounding;
    private const string KuzeKey = "kuze";
    private static Dictionary<string, Person> _built;
    private static Dictionary<string, Carrier.Core.People.PersonSpec> _specs;

    // GameRun.StartNew が MasterSeed を決めた直後に 1 回呼ぶ。名簿は席から作るので、前の対局の名前は残らない。
    // founding は創業から始めた対局（席から作る人は全員 1年度入社・久世も 1年度・founding-start.md）
    public static void Rebuild(long seed, bool founding)
    {
        var art = new Dictionary<string, Carrier.Core.People.SeatArt>();
        foreach (var sketch in SketchSeats) art[sketch.Seat] = new Carrier.Core.People.SeatArt(sketch.Female, sketch.AgeLow, sketch.AgeHigh);
        foreach (var member in MemberArt) art[member.Key] = new Carrier.Core.People.SeatArt(member.Female, member.AgeLow, member.AgeHigh);
        foreach (var outside in OutsideSeats) art[outside.Key] = new Carrier.Core.People.SeatArt(outside.Female, outside.AgeLow, outside.AgeHigh);
        var bySeat = new Dictionary<string, Carrier.Core.People.PersonSpec>();
        foreach (var spec in Carrier.Core.People.PeopleGen.Roster(seed, art, founding)) bySeat[spec.SeatKey] = spec;
        var specs = new Dictionary<string, Carrier.Core.People.PersonSpec>();
        foreach (var sketch in SketchSeats) specs[sketch.Key] = bySeat[sketch.Seat];
        foreach (var member in MemberArt) specs[member.Key] = bySeat[member.Key];
        specs[OfficerSevenKey] = bySeat[OfficerSevenKey];
        foreach (var key in MarketKeys()) specs[key] = bySeat[key];
        foreach (var outside in OutsideSeats) specs[outside.Key] = bySeat[outside.Key];
        var built = new Dictionary<string, Person>();
        var firstYear = GameRun.FirstYearOf(founding);
        foreach (var pair in specs) if (TryTemplate(pair.Key, out var template)) built[pair.Key] = template.Seeded(pair.Value, firstYear);
        // 議長の久世は固定の人で、上場の準備の年に就く。創業の会社では始まりの年度（1年度）に就く
        if (founding && TryTemplate(KuzeKey, out var kuze)) built[KuzeKey] = kuze.WithJoined(L.F("{0}年度", firstYear.ToString()));
        // 中途の課長採用の候補（市場の席・ringi-spec §12.1 外部管理職採用）。型紙が無いので席の人から作る。入社年度は自社の物でないので出さない
        foreach (var key in MarketKeys())
        {
            var spec = specs[key];
            built[key] = new Person(key, spec.Surname + " " + spec.GivenName, string.Empty, MarketRole, string.Empty,
                Ability(spec.Analysis, spec.Execution, spec.Coordination, spec.Management, spec.Listening), null, null);
        }
        // 来客の席の人。会社の人ではないので入社年度は出さない
        foreach (var outside in OutsideSeats)
        {
            var spec = specs[outside.Key];
            built[outside.Key] = new Person(outside.Key, spec.Surname + " " + spec.GivenName, string.Empty, outside.Role, string.Empty, NoAbility, null, null);
        }
        _specs = specs;
        _built = built;
        _builtSeed = seed;
        _builtFounding = founding;
    }

    private static Dictionary<string, Person> Seeded()
    {
        // 対局の前（MasterSeed が 0）は、これから始める対局の種で引く（開始の確認と本編で同じ名前にする）
        var seed = GameRun.MasterSeed == 0 ? GameRun.PlannedSeed : GameRun.MasterSeed;
        var founding = GameRun.MasterSeed == 0 ? GameRun.StartingFounding : GameRun.CurrentFounding;
        if (_built == null || _builtSeed != seed || _builtFounding != founding) Rebuild(seed, founding);
        return _built;
    }

    private static bool TryTemplate(string key, out Person template)
    {
        foreach (var candidate in Roster) if (candidate.Key == key) { template = candidate; return true; }
        foreach (var candidate in Members) if (candidate.Key == key) { template = candidate; return true; }
        template = null;
        return false;
    }

    private static Person Resolve(Person template) => Seeded().TryGetValue(template.Key, out var seeded) ? seeded : template;

    public static string NameOf(string key) => Find(key).Name;

    // 固定の 4 人（序章の取締役の名前）だけを、定義（Roster の固定の行）から読む。Seeded を通さないので予定の種を引かない
    private static readonly HashSet<string> FixedKeys = new HashSet<string> { "asakura", "kuze", "mizuno", "enomoto" };

    public static string FixedNameOf(string key)
    {
        if (!FixedKeys.Contains(key)) throw new InvalidOperationException("PersonRoster: 固定の人ではない: " + key);
        foreach (var candidate in Roster) if (candidate.Key == key) return candidate.Name;
        throw new InvalidOperationException("PersonRoster: 固定の人の定義が無い: " + key);
    }

    // 「〜課長」のように姓だけで呼ぶ画面用（Person の無い ono・sakaki は席の人から引く）
    public static string SurnameOf(string key)
    {
        if (TryFind(key, out var person)) return person.Name.Substring(0, person.Name.IndexOf(' '));
        Seeded();
        if (!_specs.TryGetValue(key, out var spec)) throw new InvalidOperationException("PersonRoster: 人の鍵が無い: " + key);
        return spec.Surname;
    }

    // 役員 7（企画法務の執行役員）は絵の席の固定を持たない。性別・年齢は名前と同じ PeopleGen の値を FaceSeats が読む
    private const string OfficerSevenKey = "officer-7";

    // Core の役員 Id → 人の鍵（1〜7 は役員席・8 は営業部の執行役員・9 からは課長の席）
    public static string KeyOfOfficer(int officerId)
    {
        if (officerId == 7) return OfficerSevenKey;
        if (officerId == Carrier.Core.Governance.GovernanceBootstrap.SalesDirectorOfficerId) return "miyamoto";
        // 中途の課長採用で着任した課長は Core の役員 Id→人の鍵の表から（市場の席）
        var governance = GameRun.World?.Governance;
        if (governance != null)
        {
            var seat = Carrier.Core.Governance.GovernanceBootstrap.SectionChiefSeatOf(governance, officerId);
            if (IsMarketKey(seat)) return seat;
        }
        var chief = Carrier.Core.Governance.GovernanceBootstrap.SectionChiefSeatOf(officerId);
        if (chief != null) foreach (var sketch in SketchSeats) if (sketch.Seat == chief) return sketch.Key;
        foreach (var sketch in SketchSeats) if (sketch.Seat == "officer-" + officerId) return sketch.Key;
        return null;
    }

    private static readonly (string Label, int Value)[] NoAbility = Array.Empty<(string Label, int Value)>();

    private static readonly Person[] Roster =
    {
        new Person("asakura", "朝倉 透", string.Empty, L.T("代表取締役社長"), L.T("1年度"), Ability(75, 70, 55, 50, 60), null, L.T("最初の地域の免許を取る")),
        new Person("kuze", "久世 修", string.Empty, L.T("社外取締役・議長"), L.T("4年度"), Ability(90, 40, 55, 70, 65), null, L.T("上場の準備で取締役会の議長に就く")),
        new Person("mizuno", "水野 圭", string.Empty, L.T("取締役（財務）"), L.T("1年度"), Ability(80, 55, 70, 65, 60), null, L.T("上場の準備で資金計画をまとめる")),
        new Person("enomoto", "榎本 茜", string.Empty, L.T("取締役（事業）"), L.T("創業前"), Ability(60, 80, 75, 60, 70), null, L.T("地元の商店を販売店にする販売網を作る")),
        new Person("aihara", string.Empty, string.Empty, L.T("社外取締役"), string.Empty, NoAbility, null, L.T("消費者団体の代表を務めた")),
        new Person("takase", string.Empty, L.T("営業企画部"), L.T("部長"), string.Empty, NoAbility, null, L.T("料金の見直しで解約を減らした")),
        new Person("nishimura", string.Empty, L.T("ネットワーク部"), L.T("部長"), string.Empty, NoAbility, null, L.T("混雑地域の基地局の増設を進めた")),
        new Person("miyamoto", string.Empty, L.T("営業部"), L.T("執行役員"), string.Empty, NoAbility, null, L.T("販売店の研修を立ち上げた"), L.T("執行役員（営業部長を兼ねる）")),
        new Person("kobayashi", string.Empty, L.T("財務部"), L.T("部長"), string.Empty, NoAbility, null, L.T("回収の遅れを月次で追う仕組みを作った")),
        new Person("tanabe", string.Empty, L.T("人事総務部"), L.T("執行役員"), string.Empty, NoAbility, null, L.T("稼働と研修の実情を毎四半期まとめる"), L.T("執行役員（人事総務部長を兼ねる）")),
        new Person("hara", string.Empty, L.T("顧客対応部"), L.T("執行役員"), string.Empty, NoAbility, null, L.T("人事稟議を起案"), L.T("執行役員（顧客対応部長を兼ねる）")),
        new Person("miura", string.Empty, L.T("秘書室"), string.Empty, string.Empty, NoAbility, null, L.T("社長の予定と稟議の流れを預かる")),
        new Person("onishi", string.Empty, L.T("ネットワーク部"), L.T("工事課 課長"), string.Empty, NoAbility, 74, L.T("工事完了 2件")),
        new Person("yuzuki", string.Empty, L.T("ネットワーク部"), L.T("運用課 課長"), string.Empty, NoAbility, 77, L.T("部門横断案件 2件")),
        new Person("manabe", string.Empty, L.T("ネットワーク部"), L.T("運用課 主任専門員"), string.Empty, NoAbility, null, L.T("障害改善 1件")),
        new Person("kuroda", string.Empty, L.T("ネットワーク部"), L.T("部長代理"), string.Empty, NoAbility, null, null),
        new Person("mori", string.Empty, L.T("営業部"), L.T("商品課 課長"), string.Empty, NoAbility, null, null),
        new Person("aoki", string.Empty, L.T("ネットワーク部"), L.T("地域課 課長"), string.Empty, NoAbility, null, null),
        new Person("sato", string.Empty, L.T("営業部"), L.T("販売促進課 課長"), string.Empty, NoAbility, null, null),
        new Person("ishii", string.Empty, L.T("顧客対応部"), L.T("地域課 課長"), string.Empty, NoAbility, null, null),
        new Person("endo", string.Empty, L.T("ネットワーク部"), L.T("設備課 課長"), string.Empty, NoAbility, null, null),
        new Person("seo", string.Empty, L.T("経営企画法務室"), L.T("室長"), string.Empty, NoAbility, null, null),
        new Person(OfficerSevenKey, string.Empty, L.T("経営企画法務室"), L.T("執行役員"), string.Empty, NoAbility, null, null),
    };

    // 中途の課長採用の候補の席（Core の SeatTable の market-）
    private const string MarketPrefix = "market-";
    private const string MarketRole = "中途採用の課長";

    public static bool IsMarketKey(string key) => key != null && key.StartsWith(MarketPrefix, StringComparison.Ordinal);

    private static IEnumerable<string> MarketKeys()
    {
        foreach (var seat in Carrier.Core.People.SeatTable.All) if (IsMarketKey(seat.Key)) yield return seat.Key;
    }

    public static bool TryFind(string key, out Person person)
    {
        if (IsMarketKey(key) || IsOutsideKey(key)) return Seeded().TryGetValue(key, out person);
        foreach (var candidate in Roster)
        {
            if (candidate.Key == key)
            {
                person = Resolve(candidate);
                return true;
            }
        }
        foreach (var candidate in Members)
        {
            if (candidate.Key == key)
            {
                person = Resolve(candidate);
                return true;
            }
        }
        person = null;
        return false;
    }

    public static Person Find(string key)
    {
        if (TryFind(key, out var person)) return person;
        throw new InvalidOperationException("PersonRoster: 人の鍵が無い: " + key);
    }

    public static bool HasSketch(string key)
    {
        return SketchKeys.Contains(key) || ArtSketchKeys.Contains(key);
    }

    // 根拠: docs/ui/screens/S19-hr-info.md「絵」（課員の顔は胴まである絵なので上半分を出す）
    public static bool IsUpperFace(string key)
    {
        return key == "miyamoto" || key == "tanabe" || ArtFaceKeys.Contains(key);
    }

    public static bool IsFramedFace(string key)
    {
        return FramedFaceKeys.Contains(key);
    }

    public sealed class Person
    {
        public readonly string Key;
        // 名前は日本語の原文で持ち、読むときに他言語ではローマ字にする（PersonNames）
        public readonly string JaName;
        public string Name => PersonNames.Show(JaName);
        public readonly string Department;
        public readonly string Role;
        public readonly string Post;
        public readonly string Joined;
        public readonly (string Label, int Value)[] Abilities;
        public readonly int? NetworkSpecialty;
        public readonly string Achievement;

        public Person(string key, string name, string department, string role, string joined, (string Label, int Value)[] abilities, int? networkSpecialty, string achievement, string post = null)
        {
            Key = key;
            JaName = name;
            Department = department;
            Role = role;
            Post = post ?? JoinPost(department, role);
            Joined = joined;
            Abilities = abilities;
            NetworkSpecialty = networkSpecialty;
            Achievement = achievement;
        }

        private Person(Person template, string name, string joined, (string Label, int Value)[] abilities)
        {
            Key = template.Key;
            JaName = name;
            Department = template.Department;
            Role = template.Role;
            Post = template.Post;
            Joined = joined;
            Abilities = abilities;
            NetworkSpecialty = template.NetworkSpecialty;
            Achievement = template.Achievement;
        }

        // 能力 5 値は席の人の値。役員席は Core の役員の値（FixedLinks・生成）なので、稟議を決める数字と紙の数字が同じになる
        // 入社年度の表示は 入社年度 − 7 + 始まりの年度（IPO 直前の始まりは 7 なのでそのまま・創業は全員 1年度）
        public Person Seeded(Carrier.Core.People.PersonSpec spec, int firstYear) =>
            new Person(this, spec.Surname + " " + spec.GivenName, L.F("{0}年度", (spec.JoinYear - 7 + firstYear).ToString()),
                Ability(spec.Analysis, spec.Execution, spec.Coordination, spec.Management, spec.Listening));

        public Person WithJoined(string joined) => new Person(this, JaName, joined, Abilities);

        private static string JoinPost(string department, string role)
        {
            if (department.Length == 0) return role;
            if (role.Length == 0) return department;
            return L.F("{0}・{1}", department, role);
        }
    }

    private static (string Label, int Value)[] Ability(int? analysis, int? execution, int? coordination, int? management, int? listening)
    {
        var rows = new List<(string Label, int Value)>();
        if (analysis.HasValue) rows.Add((L.T("分析"), analysis.Value));
        if (execution.HasValue) rows.Add((L.T("実行"), execution.Value));
        if (coordination.HasValue) rows.Add((L.T("調整"), coordination.Value));
        if (management.HasValue) rows.Add((L.T("管理"), management.Value));
        if (listening.HasValue) rows.Add((L.T("傾聴"), listening.Value));
        return rows.ToArray();
    }
}
