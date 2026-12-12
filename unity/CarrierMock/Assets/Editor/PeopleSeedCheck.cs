using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using Carrier.Core.People;
using UnityEngine;
using UnityEngine.UIElements;

// 出力: scratch/dec097/people-seed/roster-seed-check.txt（タスク 20261110-1e9e3366）
// 遊ぶたびに人が変わる: 固定は asakura・enomoto・mizuno・kuze の 4 人だけ。席のある 20 人（役員席・社外取締役・営業の執行役員・名前のある 13 人）と課員 56 人と役員 7 の氏名は GameRun.MasterSeed の名簿から引く。
public static class PeopleSeedCheck
{
    private static readonly string[] Seven = { "aihara", "takase", "nishimura", "miyamoto", "kobayashi", "tanabe", "hara" };
    private static readonly string[] Sketched = ((IEnumerable)Field("SketchSeats")).Cast<object>().Select(item => (string)item.GetType().GetField("Item1").GetValue(item)).ToArray();
    private static readonly string[] FixedFour = { "asakura", "enomoto", "mizuno", "kuze" };

    // 旧い固定名（画面に直書きされていた）。名簿の生成はこの姓・氏名を作らない（FixedPeople）ので、画面に出たら直書きの残り
    private static readonly string[] OldNames = { "相原 直子", "高瀬 茜", "西村 悟", "宮本 真", "小林 澄", "田辺 梓", "原 直子" };

    // 絵の性別（Assets/Art/Textures/person-sketch-<鍵>.png を見て決めた・people.json に無い 7 人）
    private static readonly Dictionary<string, bool> SevenFemale = new Dictionary<string, bool>
    {
        { "takase", true }, { "nishimura", false }, { "hara", true }, { "tanabe", true }, { "kobayashi", false }, { "aihara", true }, { "miyamoto", false },
    };

    private static int _total;
    private static int _passed;
    private static readonly List<string> Lines = new List<string>();

    public static void Run()
    {
        Lines.Add("# 人のシード（固定は 4 人だけ） " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
        var members = SeatTable.All.Where(s => s.Key.StartsWith("m-")).Select(s => s.Key).ToArray();
        var keys = Sketched.Concat(members).ToArray();

        GameRun.ResetAll();
        GameRun.StartNew(1);
        var a1 = Names(keys);
        var f1 = Names(FixedFour);
        var circ1 = CirculationRoutes();
        GameRun.ResetAll();
        GameRun.StartNew(2);
        var a2 = Names(keys);
        var f2 = Names(FixedFour);
        var circ2 = CirculationRoutes();
        GameRun.ResetAll();
        GameRun.StartNew(1);
        var a1Again = Names(keys);

        var sketchDiff = Sketched.Count(k => a1[k] != a2[k]);
        var memberDiff = members.Count(k => a1[k] != a2[k]);
        Ok("席のある 20 人（7 人と名前のある 13 人）の氏名がシードで変わる（シード 1 と 2 で違う人数）", sketchDiff == Sketched.Length, sketchDiff + " / " + Sketched.Length);
        Ok("課員 56 人の氏名がシードで変わる（シード 1 と 2 で違う人数）", memberDiff == 56, memberDiff + " / 56");
        var same = keys.Count(k => a1[k] == a1Again[k]);
        Ok("同じシードで 2 回始めると同じ名簿", same == keys.Length, same + " / " + keys.Length);
        var fixedSame = FixedFour.Count(k => f1[k] == f2[k] && f1[k] == FixedNames[k]);
        Ok("固定の 4 人は変わらない", fixedSame == 4, fixedSame + " / 4");
        var oldLeft = keys.Count(k => OldNames.Contains(a1[k]) || OldNames.Contains(a2[k]));
        Ok("旧い固定名が名簿に残らない", oldLeft == 0, oldLeft + " 人");

        CheckSeatSexAndAge(keys, members);
        CheckRestart(keys);
        CheckLinks();
        CheckCirculation(circ1, circ2);
        CheckScreens();

        Lines.Add("合計 " + _total + " 件中 " + _passed + " 件 OK");
        var dir = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", "..", "scratch", "dec097", "people-seed"));
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, "roster-seed-check.txt"), string.Join("\n", Lines) + "\n", new UTF8Encoding(false));
        Debug.Log("PeopleSeedCheck: " + _passed + " / " + _total + " OK");
    }

    private static readonly Dictionary<string, string> FixedNames = new Dictionary<string, string>
    {
        { "asakura", "朝倉 透" }, { "kuze", "久世 修" }, { "mizuno", "水野 圭" }, { "enomoto", "榎本 茜" },
    };

    // 席の性別・年齢の帯が絵（people.json の sex・age と 7 人の絵）に合う。名簿の氏名は生成した人そのもの
    private static void CheckSeatSexAndAge(string[] keys, string[] members)
    {
        var art = ReadArt();
        var jsonPath = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "ArtSource", "people.json"));
        var json = File.ReadAllText(jsonPath, Encoding.UTF8);
        var truth = new Dictionary<string, (bool Female, int Low, int High)>();
        foreach (Match m in Regex.Matches(json, "\"key\":\\s*\"(m-[^\"]+|[a-z]+)\"(?:,\\s*\"sex\"|.*?\"sex\")\\s*:\\s*\"(\\w)\",\\s*\"age\":\\s*\"(\\w+)\"", RegexOptions.Singleline))
        {
            var band = m.Groups[3].Value == "young" ? (22, 34) : m.Groups[3].Value == "mid" ? (38, 52) : (56, 64);
            truth[m.Groups[1].Value] = (m.Groups[2].Value == "f", band.Item1, band.Item2);
        }

        var failures = new List<string>();
        var checkedCount = 0;
        foreach (var seed in new long[] { 1, 2, 3, 4, 5 })
        {
            GameRun.ResetAll();
            GameRun.StartNew(seed);
            var specs = PeopleGen.Roster(seed, art).ToDictionary(s => s.SeatKey);
            foreach (var key in keys)
            {
                checkedCount++;
                var seat = SeatOf(key);
                var spec = specs[seat];
                var female = SevenFemale.TryGetValue(key, out var sevenFemale) ? sevenFemale : truth[key].Female;
                var low = SevenFemale.ContainsKey(key) ? art[seat].AgeLow : truth[key].Low;
                var high = SevenFemale.ContainsKey(key) ? art[seat].AgeHigh : truth[key].High;
                var ok = (spec.Sex == Sex.Female) == female && spec.Age >= low && spec.Age <= high
                    && NameOrSurname(key) == (PersonRoster.TryFind(key, out _) ? spec.Surname + " " + spec.GivenName : spec.Surname);
                if (!ok) failures.Add("シード " + seed + " " + key + " 性別 " + spec.Sex + " 年齢 " + spec.Age);
            }
        }

        Ok("席のある 20 人と課員 56 人の席の性別・年齢の帯が絵に合い、名簿の氏名が生成した人と同じ（5 シード × 76 人）",
            failures.Count == 0 && truth.Count >= 56 + 12, (checkedCount - failures.Count) + " / " + checkedCount + (failures.Count > 0 ? " 例: " + failures[0] : ""));
    }

    private static string SeatOf(string key)
    {
        foreach (var item in (IEnumerable)Field("SketchSeats"))
            if ((string)item.GetType().GetField("Item1").GetValue(item) == key) return (string)item.GetType().GetField("Item2").GetValue(item);
        return key;
    }

    // PersonRoster の席の表（非公開）を読む。画面と同じ表で Core を呼ぶため
    private static Dictionary<string, SeatArt> ReadArt()
    {
        var art = new Dictionary<string, SeatArt>();
        foreach (var item in (IEnumerable)Field("SketchSeats"))
        {
            var seat = (string)item.GetType().GetField("Item2").GetValue(item);
            art[seat] = new SeatArt((bool)item.GetType().GetField("Item3").GetValue(item), (int)item.GetType().GetField("Item4").GetValue(item), (int)item.GetType().GetField("Item5").GetValue(item));
        }
        foreach (var item in (IEnumerable)Field("MemberArt"))
            art[(string)item.GetType().GetField("Item1").GetValue(item)] = new SeatArt((bool)item.GetType().GetField("Item2").GetValue(item), (int)item.GetType().GetField("Item3").GetValue(item), (int)item.GetType().GetField("Item4").GetValue(item));
        return art;
    }

    private static object Field(string name) => typeof(PersonRoster).GetField(name, BindingFlags.NonPublic | BindingFlags.Static).GetValue(null);

    // 同じ遊びの中でタイトルへ戻って 2 回目を始めると名簿が作り直される。ResetAll の後の対局の前の名簿は、始める対局の種（GameRun.PlannedSeed）の名簿で、始めた対局と同じ名前になる
    private static void CheckRestart(string[] keys)
    {
        GameRun.ResetAll();
        GameRun.StartNew(11);
        var first = Names(keys);
        GameRun.ResetAll();
        var beforeStart = Names(Sketched);
        var planned = GameRun.PlannedSeed;
        var builtBeforeStart = (long)typeof(PersonRoster).GetField("_builtSeed", BindingFlags.NonPublic | BindingFlags.Static).GetValue(null);
        GameRun.ResetAll();
        GameRun.StartNew(GameRun.SeedFromLaunch(), GameRun.ShortTermPeriods);
        var started = Names(Sketched);
        var resetOk = builtBeforeStart == planned && planned != 11 && Sketched.All(k => beforeStart[k] == started[k]);
        Ok("GameRun.ResetAll の後の対局の前の名簿は、始める対局の種（GameRun.PlannedSeed）の名簿で、始めた対局と同じ名前になり、前の対局の種 11 を持ち越さない", resetOk,
            "対局の前の種 " + planned + "・始めた対局と名前が違う人 " + Sketched.Count(k => beforeStart[k] != started[k]) + " / " + Sketched.Length);

        GameRun.StartNew(12);
        var second = Names(keys);
        var changed = keys.Count(k => first[k] != second[k]);
        Ok("ResetAll を挟まず 2 回目を始めても名簿が作り直される（シード 11 → 12）", changed == keys.Length, changed + " / " + keys.Length);

        GameRun.ResetAll();
        GameRun.StartNew(11);
        var third = Names(keys);
        var back = keys.Count(k => first[k] == third[k]);
        Ok("ResetAll → 同じシードで始め直すと最初の対局の名簿に戻る", back == keys.Length, back + " / " + keys.Length);

        GameRun.ResetAll();
        GameRun.StartNew(31);
        var built = (long)typeof(PersonRoster).GetField("_builtSeed", BindingFlags.NonPublic | BindingFlags.Static).GetValue(null);
        var cache = typeof(PersonRoster).GetField("_built", BindingFlags.NonPublic | BindingFlags.Static).GetValue(null);
        Ok("StartNew の直後（名前を引く前）に名簿が出来ている（作ったシード = MasterSeed）", cache != null && built == 31 && GameRun.MasterSeed == 31, "作ったシード " + built);
    }

    // 役員 Id・机の申請者・名簿が同じ人を指す・紙の能力値が Core と一致・姓が全件で重複しない
    private static void CheckLinks()
    {
        var surnameFailures = new List<string>();
        var abilityFailures = new List<string>();
        var deskFailures = new List<string>();
        var seatCount = 0;
        foreach (var seed in new long[] { 1, 2, 3, 4, 5 })
        {
            GameRun.ResetAll();
            GameRun.StartNew(seed);
            var all = Sketched.Concat(SeatTable.All.Where(x => x.Key.StartsWith("m-")).Select(x => x.Key)).Concat(FixedFour).ToArray();
            var surnames = all.Select(PersonRoster.SurnameOf).ToArray();
            if (surnames.Distinct().Count() != surnames.Length) surnameFailures.Add("シード " + seed + " " + string.Join("、", surnames.GroupBy(x => x).Where(g => g.Count() > 1).Select(g => g.Key)));
            seatCount += all.Length;
            var governance = GameRun.World.Governance;
            for (var id = 1; id <= 6; id++)
            {
                var key = PersonRoster.KeyOfOfficer(id);
                var officer = governance.Officers.First(o => o.Id == id);
                var rows = PersonRoster.Find(key).Abilities.Select(r => r.Value).ToArray();
                var core = new[] { officer.Analysis, officer.Execution, officer.Coordination, officer.Management, officer.Listening };
                if (!rows.SequenceEqual(core)) abilityFailures.Add("シード " + seed + " 役員 " + id + " " + key + " 紙 " + string.Join(",", rows) + " Core " + string.Join(",", core));
                var desk = ProposalBridge.ProposerOf(governance, new Carrier.Core.Model.ProposalState { DrafterOfficerId = id });
                if (!desk.StartsWith(PersonRoster.NameOf(key) + " "))
                    deskFailures.Add("シード " + seed + " 役員 " + id + " 机 " + desk + " 名簿 " + PersonRoster.NameOf(key));
            }
            // 役員 7（企画法務の執行役員）は鍵 officer-7 を持ち、机の申請者の名が名簿と同じ。顔の合成が ON のとき顔が組める（null でない）
            var seven = PersonRoster.KeyOfOfficer(7);
            if (seven != "officer-7") deskFailures.Add("シード " + seed + " 役員 7 の鍵 " + (seven ?? "null"));
            var desk7 = ProposalBridge.ProposerOf(governance, new Carrier.Core.Model.ProposalState { DrafterOfficerId = 7 });
            if (seven != null && !desk7.StartsWith(PersonRoster.NameOf(seven) + " ")) deskFailures.Add("シード " + seed + " 役員 7 の机 " + desk7);
            if (FaceArt.Enabled && (seven == null || FaceArt.TextureOf(seven, FaceArt.Use.Face) == null)) deskFailures.Add("シード " + seed + " 役員 7 の顔が組めない");
        }
        Ok("姓が全件で重複しない（固定 4 人・席のある 20 人・課員 56 人・5 シード）", surnameFailures.Count == 0, (seatCount - surnameFailures.Count) + " / " + seatCount + (surnameFailures.Count > 0 ? " 例: " + surnameFailures[0] : string.Empty));
        Ok("役員席 1〜6 の紙の能力 5 値が Core の役員（StartNew の世界）と同じ（5 シード）", abilityFailures.Count == 0, abilityFailures.Count == 0 ? "30 / 30" : abilityFailures[0]);
        Ok("役員 Id・机の申請者・名簿の氏名が同じ人を指す（役員 6 は机でも名簿でも瀬尾の席の人・役員 7 は鍵 officer-7 で机の名と名簿が同じ・顔が組める）", deskFailures.Count == 0, deskFailures.Count == 0 ? "35 / 35" : deskFailures[0]);
    }

    // その対局で専決を起こし（割合 100%）、社長に届いた回覧の承認者の字と、Core の役員 Id から名簿で引いた名の組を返す
    private static (string shown, string roster)[] CirculationRoutes()
    {
        GameRunCheck.GrowCirculations(1, 3);
        return CirculationBridge.Documents.Select(d =>
        {
            var key = PersonRoster.KeyOfOfficer(d.OfficerId);
            return (d.Approver, key == null ? null : PersonRoster.NameOf(key));
        }).ToArray();
    }

    // 回覧の承認者はその対局の名簿の人（Core の役員 Id から引く）で、前の対局の名前を持ち越さない
    private static void CheckCirculation((string shown, string roster)[] circ1, (string shown, string roster)[] circ2)
    {
        bool Matches((string shown, string roster)[] rows) => rows.Length > 0 && rows.All(r => r.roster != null && r.shown.StartsWith(r.roster + " "));
        var ok = Matches(circ1) && Matches(circ2) && !circ1.Select(r => r.roster).SequenceEqual(circ2.Select(r => r.roster));
        Ok("回覧の承認者がその対局の名簿の名前（Core の役員 Id から引く・シード 1 と 2 で違う）", ok, "シード 1 " + string.Join(" / ", circ1.Select(r => r.shown)) + " ・ シード 2 " + string.Join(" / ", circ2.Select(r => r.shown)));
    }

    // 画面（机・会議・取締役会・人事情報・社内）の文にその対局の名簿の名前が出て、旧い固定名が出ない
    private static void CheckScreens()
    {
        foreach (var seed in new long[] { 21, 22 })
        {
            GameRun.ResetAll();
            GameRun.StartNew(seed);
            var tag = "シード " + seed + " ";
            var heads = new[] { "takase", "miyamoto", "nishimura", "hara", "kobayashi", "tanabe" };
            Screen(tag + "人事情報（部長の欄）", Texts(new HrInfoView().Root), heads);
            Screen(tag + "取締役会（取締役の発言の欄）", BoardRemarkTexts(), new[] { "aihara", "mizuno", "enomoto" });
            Screen(tag + "社内（5 階の部長の欄）", OfficeBossTexts(5), new[] { "takase" });
            Screen(tag + "社内（4 階の部長の欄）", OfficeBossTexts(4), new[] { "kobayashi" });
            Screen(tag + "社内（3 階の部長の欄）", OfficeBossTexts(3), new[] { "nishimura" });
            Screen(tag + "机（起案机）", Texts(new DraftView(() => { }, () => { }).Root), new[] { "aihara" });
            Screen(tag + "人事稟議の比較", Texts(new CompareView(() => { }, () => { }).Root), new[] { "nishimura", "hara" });
            Screen(tag + "会議（議題の紙）", MeetingTexts(), new[] { "takase" });
            // 社内の声は Core の社員の声で、話し手は声の部署の課員（OfficeView.Voice.SpeakerKey）。始まりの期は声が 0 件のことがあるので、声が出るまで期を進めてから見る（最後に見るのは期を進めるため）
            for (var step = 0; step < 4 && OfficeVoiceSpeakers().Count == 0; step++)
            {
                GameRunCheck.TermDecide();
                if (!HqProposalView.TryClosePeriod() || !GameRun.CanAdvance) break;
                GameRun.Advance();
            }
            Screen(tag + "社内（声の欄）", OfficeVoiceTexts(), OfficeVoiceSpeakers());
        }
    }

    private static List<string> BoardRemarkTexts()
    {
        var board = new BoardView(() => { });
        var body = new VisualElement();
        typeof(BoardView).GetMethod("BuildRemarks", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(board, new object[] { body });
        return Texts(body);
    }

    private static List<string> OfficeBossTexts(int floor)
    {
        var office = new OfficeView(() => { });
        typeof(OfficeView).GetField("_floorNumber", BindingFlags.NonPublic | BindingFlags.Instance).SetValue(office, floor);
        typeof(OfficeView).GetMethod("RenderBoard", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(office, null);
        return Texts(office.Root);
    }

    private static List<string> OfficeVoiceTexts()
    {
        var office = new OfficeView(() => { });
        var voices = (IEnumerable)typeof(OfficeView).GetField("_voices", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(office);
        return voices.Cast<object>().Select(v => (string)v.GetType().GetProperty("Name").GetValue(v)).ToList();
    }

    private static List<string> OfficeVoiceSpeakers()
    {
        var office = new OfficeView(() => { });
        var voices = (IEnumerable)typeof(OfficeView).GetField("_voices", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(office);
        return voices.Cast<object>().Select(v => (string)v.GetType().GetField("SpeakerKey").GetValue(v)).ToList();
    }

    private static List<string> MeetingTexts()
    {
        var meeting = System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(MeetingController));
        // 初期化子を通さない生成なので方針の行は空にする（進行役の名前の行だけ見る）
        var policies = typeof(MeetingController).GetField("_policies", BindingFlags.NonPublic | BindingFlags.Instance);
        policies.SetValue(meeting, Array.CreateInstance(policies.FieldType.GetElementType(), 0));
        var method = typeof(MeetingController).GetMethod("BuildPolicyAgenda", BindingFlags.NonPublic | BindingFlags.Instance);
        return Texts((VisualElement)method.Invoke(meeting, null));
    }

    private static void Screen(string label, List<string> texts, IEnumerable<string> keys)
    {
        var all = string.Join("\n", texts);
        var expected = keys.Select(PersonRoster.NameOf).ToList();
        var missing = expected.Where(n => !all.Contains(n)).ToList();
        var old = OldNames.Where(n => all.Contains(n)).ToList();
        // 話し手が 0 人・字が 0 件の画面は空振りなので落とす（下限）
        Ok(label + "の文に名簿の名前が出て旧い固定名が出ない", expected.Count > 0 && texts.Count > 0 && missing.Count == 0 && old.Count == 0,
            (expected.Count - missing.Count) + " / " + expected.Count + " 人が出た" + (missing.Count > 0 ? "・出ない: " + string.Join("、", missing) : string.Empty) + (old.Count > 0 ? "・旧い名前: " + string.Join("、", old) : string.Empty));
    }

    private static List<string> Texts(VisualElement root)
    {
        var texts = root.Query<Label>().ToList().Select(label => (label.text ?? string.Empty).Replace("\n", string.Empty)).ToList();
        texts.AddRange(root.Query<Button>().ToList().Select(button => button.text ?? string.Empty));
        return texts;
    }

    private static Dictionary<string, string> Names(IEnumerable<string> keys) => keys.ToDictionary(k => k, NameOrSurname);

    // ono・sakaki は人の紙（Person）が無く、席の姓だけ引ける
    private static string NameOrSurname(string key) => PersonRoster.TryFind(key, out var person) ? person.Name : PersonRoster.SurnameOf(key);

    private static void Ok(string label, bool ok, string detail)
    {
        _total++;
        if (ok) _passed++;
        Lines.Add((ok ? "OK " : "NG ") + label + "（" + detail + "）");
    }
}
