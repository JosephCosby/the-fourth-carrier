using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using UnityEngine;
using UnityEngine.UIElements;

public static partial class GameRunCheck
{
    private const BindingFlags OfficeNonPublic = BindingFlags.NonPublic | BindingFlags.Instance;

    // (z35) 承認のルールは情報・統計の上へ重ねる紙。batch は panel が無いので、紙の外を押す経路は Scrim の登録した onClose を呼んで確かめる。
    private static bool CheckRulesOverlay()
    {
        RulesView rules = null;
        var closed = 0;
        var info = new InfoView(() => rules = new RulesView(() => closed++, false), 3);
        var pageBefore = typeof(InfoView).GetField("_page", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(info);
        var enter = info.Root.Query<Button>(className: "info__btn").ToList();
        if (enter.Count != 1 || enter[0].text != "決裁規程を開く") return Fail("情報・統計の入口が 1 個でない");
        InvokeClick(enter[0]);
        if (rules == null) return Fail("情報・統計の入口を押しても紙が開かない");
        var overlay = rules.Root.Q<VisualElement>(className: "rules__overlay");
        var close = rules.Root.Q<Button>(className: "paper-close");
        if (overlay == null || close == null || overlay.userData is not Action closeOutside) return Fail("重ねる土台・×・紙の外を閉じる処理がない");
        if (ViewTexts(rules.Root).Any(text => text.Contains("← 情報・統計"))) return Fail("重ねる紙に「← 情報・統計」が残っている");
        if (!ViewTexts(rules.Root).Any(text => text == RulesView.LockNoteLine)) return Fail("重ねる紙に鍵の欄の意味の 1 行が無い（スレッド 801e8c49）");
        InvokeClick(close);
        if (closed != 1) return Fail("× の閉じる経路が " + closed + " 回");
        rules = new RulesView(() => closed++, false);
        overlay = rules.Root.Q<VisualElement>(className: "rules__overlay");
        closeOutside = (Action)overlay.userData;
        closeOutside();
        if (closed != 2) return Fail("紙の外の閉じる経路が " + closed + " 回");
        var pageAfter = typeof(InfoView).GetField("_page", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(info);
        if (!Equals(pageBefore, pageAfter)) return Fail("閉じた後に情報・統計の節が変わった（" + pageBefore + "→" + pageAfter + "）");
        var board = new RulesView(() => { }, true);
        if (board.Root.Q<VisualElement>(className: "rules__overlay") != null
            || !ViewTexts(board.Root).Any(text => text.Contains("← 取締役会"))) return Fail("取締役会の経路が重ねる紙になった");
        _note = "情報・統計の入口 1 個・重ねる土台と × があり、× と紙の外の各経路で閉じる。情報・統計の _page は同じ。取締役会の経路は従来の「← 取締役会」";
        return true;
    }

    private static void InvokeClick(Button button) => typeof(Clickable)
        .GetMethod("Invoke", BindingFlags.NonPublic | BindingFlags.Instance)
        .Invoke(button.clickable, new object[] { null });

    // (z36) 段の記号は文字名と同居し、4 段（課長・部長・執行役員・社長・Core の OfficerRank と社長）の順を数値や色だけに委ねない。
    private static bool CheckRulesRoleMarks()
    {
        var expected = new Dictionary<string, string>
        {
            ["課長"] = "■□□□", ["部長"] = "■■□□",
            ["執行役員"] = "■■■□", ["社長"] = "■■■■"
        };
        var view = new RulesView(() => { }, false);
        var stamps = view.Root.Query<VisualElement>(className: "rules__stamp").ToList();
        if (stamps.Count == 0) return Fail("決裁表の役職札がない");
        foreach (var stamp in stamps)
        {
            var mark = stamp.Q<Label>(className: "rules__stamp-mark")?.text;
            var role = stamp.Q<Label>(className: "rules__stamp-role")?.text;
            if (string.IsNullOrEmpty(role) || !expected.TryGetValue(role, out var want) || mark != want)
                return Fail("役職札が段の記号と役職名の組になっていない: 「" + mark + "」「" + role + "」");
        }
        foreach (var pair in expected)
            if (!stamps.Any(stamp => stamp.Q<Label>(className: "rules__stamp-mark")?.text == pair.Value
                && stamp.Q<Label>(className: "rules__stamp-role")?.text == pair.Key)) return Fail(pair.Key + " の段の記号がない");
        _note = "役職札 " + stamps.Count + " 個すべてに役職名と段の記号があり、課長〜社長の 4 段が 1〜4 で一致";
        return true;
    }

    private static T OfficeField<T>(OfficeView view, string name) => (T)typeof(OfficeView).GetField(name, OfficeNonPublic).GetValue(view);

    private static void OfficeSet(OfficeView view, string name, object value) => typeof(OfficeView).GetField(name, OfficeNonPublic).SetValue(view, value);

    private static void OfficeCall(OfficeView view, string name, params object[] args) => typeof(OfficeView).GetMethod(name, OfficeNonPublic).Invoke(view, args);

    private static bool HasPortraitClass(VisualElement root) =>
        root.Query<VisualElement>().Where(element => element.GetClasses().Any(c => c.StartsWith("office__portrait--", StringComparison.Ordinal))).ToList().Count > 0;

    // (z29) 社内の部署の表（G5 段 1・コメント 17）。部署タブは見出し（階／部署／人数）＋階数ぶんの行で、行を押すと同じ行の直下に士気の行が開き（office__paper は増えない）、もう一度押すと閉じる。部署・声・人物タブ（一覧と 1 人の紙）の字に「｜」が無い（残した物は無い）。上の帯（AppHeader の使える額）の区切りは社内の字でないので office__detail の中だけを見る。押すのは PickDepartmentRow を反射で呼ぶ（batch は panel が無く ClickEvent が届かない）
    private static bool CheckInsideDepartmentTable()
    {
        if (!StartWithVoices()) return false;
        var view = new OfficeView(() => { });
        var voices = OfficeField<Array>(view, "_voices");
        var location = typeof(OfficeView).GetProperty("ActiveLocation", OfficeNonPublic).GetValue(view);
        var floors = ((Array)location.GetType().GetField("Floors").GetValue(location)).Length;
        OfficeCall(view, "OpenDetail", 0);
        var papers = view.Root.Query<VisualElement>(className: "office__paper").ToList().Count;
        var texts = ViewTexts(view.Root);
        foreach (var head in new[] { "階", "部署", "人数" })
            if (!texts.Contains(head)) return Fail("部署タブの見出しに「" + head + "」が無い");
        var rows = view.Root.Query<Button>(className: "office__dept-row").ToList();
        if (floors < 2 || rows.Count != floors) return Fail("部署の行が " + rows.Count + " 行（階数 " + floors + "）");
        if (view.Root.Query<VisualElement>(className: "office__dept-more").ToList().Count != 0) return Fail("押す前から士気の行が開いている");

        var number = int.Parse(rows[1].Query<Label>().ToList()[0].text.Replace("階", string.Empty));
        OfficeCall(view, "PickDepartmentRow", number);
        rows = view.Root.Query<Button>(className: "office__dept-row").ToList();
        var opened = view.Root.Query<VisualElement>(className: "office__dept-more").ToList();
        if (opened.Count != 1) return Fail("行を押した後に開いた士気の行が " + opened.Count + " 個");
        if (rows[1].parent.IndexOf(opened[0]) != rows[1].parent.IndexOf(rows[1]) + 1) return Fail("士気の行が押した行の直下にない");
        if (!opened[0].Query<Label>().ToList().Any(label => label.text.StartsWith("士気 ", StringComparison.Ordinal))) return Fail("開いた行に「士気 N」が無い");
        if (view.Root.Query<VisualElement>(className: "office__paper").ToList().Count != papers) return Fail("行を開くと別の office__paper が増えた");
        OfficeCall(view, "PickDepartmentRow", number);
        if (view.Root.Query<VisualElement>(className: "office__dept-more").ToList().Count != 0) return Fail("もう一度押しても士気の行が閉じない");

        // 行を押すと階で絞り込まれる。声は Core の声で、絞った階に声が無いことがあるので全階に戻してから声タブを見る
        OfficeSet(view, "_floorFilter", 0);
        var pipes = 0;
        for (var tab = 0; tab < 3; tab++)
        {
            OfficeCall(view, "SwitchTab", tab);
            var tabTexts = ViewTexts(view.Root.Q<VisualElement>(className: "office__detail"));
            pipes += tabTexts.Count(text => text.Contains('｜'));
            if (tab == 1 && !tabTexts.Any(text => text.Contains("放置"))) return Fail("声タブに声の札が出ていない（空の画面で通らないように）");
            if (tab == 2)
            {
                OfficeCall(view, "PickVoiceInDetail", voices.GetValue(0));
                var person = ViewTexts(view.Root.Q<VisualElement>(className: "office__detail"));
                if (!person.Any(text => text.Contains("放置"))) return Fail("人物タブの 1 人の紙に属性の行が出ていない");
                pipes += person.Count(text => text.Contains('｜'));
            }
        }

        if (pipes != 0) return Fail("部署・声・人物タブに「｜」が " + pipes + " 個残っている");
        GameRun.ResetAll();
        _note = "部署の行 " + rows.Count + " 行（階数と一致）・見出し 階／部署／人数・行を開くと直下に士気の行が 1 つ（office__paper は " + papers + " のまま）・閉じる・部署・声・人物（一覧と 1 人の紙）の字の「｜」は 0 個";
        return true;
    }

    // 社員の声（Core の Voices）は期を回して原因が溜まってから出る。声が 1 件以上になるまで期を進める（8 期まで）
    private static bool StartWithVoices()
    {
        GameRun.ResetAll();
        GameRun.StartNew(1L);
        for (var i = 0; i < 8 && CompanyOrg.Current.Voices.Count == 0; i++)
            if (!PlayPeriod() || !CloseAndAdvance()) return false;
        return CompanyOrg.Current.Voices.Count > 0 || Fail("8 期回しても社員の声が出ない");
    }

    // (z30) 社内の顔（G5 段 1・コメント 36）。声すべてで、吹き出しの顔と人物タブの顔が hi__face--<話し手の鍵> を 1 個ずつ持ち、旧い office__portrait-- が 0
    private static bool CheckInsideFaces()
    {
        if (!StartWithVoices()) return false;
        var view = new OfficeView(() => { });
        var voices = OfficeField<Array>(view, "_voices");
        OfficeCall(view, "OpenDetail", 2);
        var voiceType = typeof(OfficeView).GetNestedType("Voice", BindingFlags.NonPublic);
        var idOf = voiceType.GetField("Id");
        var speakerOf = voiceType.GetField("SpeakerKey");
        var checkedFaces = 0;
        foreach (var voice in voices)
        {
            var id = (string)idOf.GetValue(voice);
            var key = (string)speakerOf.GetValue(voice);
            OfficeSet(view, "_speaking", voice);
            OfficeCall(view, "RenderSpeech");
            var speech = OfficeField<VisualElement>(view, "_speech");
            if (speech.Query<VisualElement>(className: "hi__face--" + key).ToList().Count != 1) return Fail("声 " + id + " の吹き出しに hi__face--" + key + " が 1 個でない");
            if (HasPortraitClass(speech)) return Fail("声 " + id + " の吹き出しに office__portrait-- が残っている");
            OfficeSet(view, "_speaking", null);
            OfficeCall(view, "PickVoiceInDetail", voice);
            var body = view.Root.Q<VisualElement>(className: "office__body");
            if (body.Query<VisualElement>(className: "hi__face--" + key).ToList().Count != 1) return Fail("声 " + id + " の人物タブに hi__face--" + key + " が 1 個でない");
            if (HasPortraitClass(view.Root)) return Fail("声 " + id + " の人物タブに office__portrait-- が残っている");
            checkedFaces += 2;
        }

        GameRun.ResetAll();
        _note = "声 " + voices.Length + " 件すべてで吹き出しと人物タブの顔（計 " + checkedFaces + " 個）が hi__face--<話し手の鍵> を 1 個ずつ持ち、office__portrait-- は 0";
        return true;
    }

    private static Rect HrBox(VisualElement element) =>
        new Rect(element.style.left.value.value, element.style.top.value.value, element.style.width.value.value, element.style.height.value.value);

    // (z31) 人事の部署切替（G5 段 2・コメント 20）。batch は panel が無く worldBound が決まらないので、絶対配置の style の rect で見る（部署紙の中身は親が 0,0 の絶対配置）。10 単位すべてで、矢印と「n / 10」の札が紙（y 88〜484）の内・右上に矢印が無い・先頭に ‹・末尾に › が無い・札の n が単位の番号・hi__card と重ならない。人の紙を開くと切替の行が隠れる
    private static bool CheckHrUnitPager()
    {
        const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Instance;
        var type = typeof(HrInfoView);
        var units = ((string[])type.GetField("UnitKeys", BindingFlags.NonPublic | BindingFlags.Static).GetValue(null)).Length;
        var sheet = new Rect(16f, 88f, 928f, 396f);
        for (var index = 0; index < units; index++)
        {
            var view = new HrInfoView();
            type.GetMethod("ShowUnit", flags).Invoke(view, new object[] { index });
            var where = "単位 " + index;
            var row = (VisualElement)type.GetField("_unitTopRow", flags).GetValue(view);
            var content = (VisualElement)type.GetField("_content", flags).GetValue(view);
            var arrows = row.Query<Button>(className: "hi__card--arrow").ToList();
            var labels = row.Query<Label>().ToList().Where(label => Regex.IsMatch(label.text ?? string.Empty, @"^\d+ / \d+$")).ToList();
            if (labels.Count != 1 || labels[0].text != (index + 1) + " / " + units) return Fail(where + " の位置札が「" + (index + 1) + " / " + units + "」でない");
            if (arrows.Any(a => a.text == "‹") != (index > 0)) return Fail(where + " の ‹ の有無が違う");
            if (arrows.Any(a => a.text == "›") != (index < units - 1)) return Fail(where + " の › の有無が違う");
            if (arrows.Count != (index > 0 ? 1 : 0) + (index < units - 1 ? 1 : 0)) return Fail(where + " の矢印の数が違う");
            var mine = arrows.Select(HrBox).ToList();
            mine.Add(HrBox(labels[0]));
            foreach (var box in mine)
            {
                if (box.yMin < sheet.yMin || box.yMax > sheet.yMax || box.xMin < sheet.xMin || box.xMax > sheet.xMax) return Fail(where + " の切替が紙の外 " + box);
                if (box.yMin < 120f && box.xMin > 800f) return Fail(where + " の右上に矢印が残っている");
                foreach (var card in content.Children().OfType<Button>().Where(b => b.ClassListContains("hi__card")))
                    if (box.Overlaps(HrBox(card))) return Fail(where + " の切替が札 " + card.name + " と重なる " + box + " " + HrBox(card));
            }
            type.GetMethod("OpenPerson", flags).Invoke(view, new object[] { new List<string> { "kuze" }, 0 });
            if (row.style.display.value != DisplayStyle.None) return Fail(where + " 人の紙を開いても切替が隠れない");
        }
        _note = units + " 単位すべてで矢印と「n / " + units + "」が紙の内・札と重ならず・先頭に ‹ と末尾に › が無く・人の紙で隠れる";
        return true;
    }

    private static Rect MapUssRect(string uss, string selector, float panelWidth)
    {
        var block = Regex.Match(uss, Regex.Escape(selector) + @"\s*\{([^}]*)\}").Groups[1].Value;
        float Px(string key)
        {
            var m = Regex.Match(block, @"(?<![-\w])" + key + @":\s*(-?[\d.]+)px");
            return m.Success ? float.Parse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture) : float.NaN;
        }
        var left = Px("left");
        if (float.IsNaN(left)) left = panelWidth - Px("right") - Px("width");
        return new Rect(left, Px("top"), Px("width"), Px("height"));
    }

    // (z32) 地図の面の切替（G5 段 3・コメント 19）。MapView の位置は USS 由来で batch では resolvedStyle が決まらないため、Map.uss と PaperClose.uss の rect を読む（幅 444 の広い紙・親は紙の 0,0）。タブ 2 つが同じ top・大きさ、全国集計は別の段（左下 344 でない）・紙の内・× と州の名とタブと担当の字に交わらず、National 面でも字は「全国集計」のまま選択の class だけ付く。字「概況」「全体の様子」が出ない
    private static bool CheckMapFaceSwitch()
    {
        GameRun.ResetAll();
        GameRun.StartNew(1L);
        var view = new MapView();
        const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Instance;
        var type = typeof(MapView);
        var overview = (Button)type.GetField("_overviewTab", flags).GetValue(view);
        var report = (Button)type.GetField("_reportTab", flags).GetValue(view);
        var title = (Label)type.GetField("_name", flags).GetValue(view);
        var branch = (Label)type.GetField("_branch", flags).GetValue(view);
        var stateName = title.text;
        if (overview.text != "州の詳細" || report.text != "州の報告") return Fail("タブの字が「" + overview.text + "」「" + report.text + "」");
        var enter = view.Root.Query<Button>(className: "map__detail-btn").ToList();
        if (enter.Count != 1 || enter[0].text == overview.text || enter[0].text == report.text) return Fail("縮めた紙の広げるボタンが " + enter.Count + " 個・字「" + (enter.Count > 0 ? enter[0].text : "") + "」（タブ「" + overview.text + "」「" + report.text + "」と同じ・または 1 個でない）");
        var shareHeads = ViewTexts(view.Root).Where(t => t.Contains("シェア")).ToList();
        if (shareHeads.Count != 2 || shareHeads.Any(t => !t.StartsWith("会社別シェア", StringComparison.Ordinal))) return Fail("シェアの見出しが " + string.Join("/", shareHeads) + "（縮めた紙（順位を添える）と大きい紙で「会社別シェア」で始まる 2 つでない）");
        var faceType = type.GetNestedType("Face", BindingFlags.NonPublic);
        foreach (var name in new[] { "Overview", "Report", "National" })
        {
            type.GetField("_face", flags).SetValue(view, Enum.Parse(faceType, name));
            type.GetMethod("RefreshTabs", flags).Invoke(view, null);
            if (overview.ClassListContains("map__tab--active") != (name == "Overview") || report.ClassListContains("map__tab--active") != (name == "Report")) return Fail(name + " 面のタブの選択が合わない");
            if ((title.text == "全国") != (name == "National") || (name != "National" && title.text != stateName)) return Fail(name + " 面の見出しが「" + title.text + "」（National は「全国」・他は州名）");
            if (branch.ClassListContains("map__p-branch--off") != (name == "National")) return Fail(name + " 面で担当の字の隠れ方が合わない");
            if (ViewTexts(view.Root).Any(t => t.Contains("概況") || t.Contains("全体の様子"))) return Fail(name + " 面に「概況」「全体の様子」の字が出る");
        }
        // 全国集計の札は廃止した（地図の海を押すと全国の面・タスク 20261118-73e1fe2c）。札の位置の確かめは無い
        if (view.Root.Q(className: "map__national-btn") != null) return Fail("全国集計の札が残っている");
        _note = "広げるボタン「" + enter[0].text + "」はタブと別の字・シェアの見出しは縮めた紙・大きい紙とも「会社別シェア」で始まる・3 面のタブと見出しの切り替え・全国集計の札は無い";
        return true;
    }

    // (z33) 社内と人事情報の人数の出どころ（CompanyOrg＝Core の部署の人数）。人事情報の 8 部署の人数＝Core の EmployeeCount、本社の階の合計＝本社の合計＝8 部署の合計＝Core の合計、各階の人数＝その階の部署の Core の人数の和、社内の部署タブの行の人数の字＝その値、人事情報の課員の和＝部署の人数から部長・部長代理・課長を除いた数
    private static bool CheckOrgHeadcount()
    {
        GameRun.ResetAll();
        GameRun.StartNew(1L);
        var g = GameRun.ReadWorld.Governance;
        int CoreCount(Carrier.Core.Model.DepartmentKind kind) => g.Departments.Find(d => d.Kind == kind).EmployeeCount;
        var coreSum = g.Departments.Sum(d => d.EmployeeCount);
        const BindingFlags all = BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance | BindingFlags.Public;
        var locations = (Array)typeof(OfficeView).GetField("Locations", all).GetValue(null);
        var view = new OfficeView(() => { });
        locations = (Array)typeof(OfficeView).GetField("Locations", all).GetValue(null);
        var hq = locations.GetValue(0);
        var hqType = hq.GetType();
        var floors = ((Array)hqType.GetField("Floors").GetValue(hq)).Cast<object>().ToList();
        var floorType = floors[0].GetType();
        var staffOf = floors.Select(f => (Number: (int)floorType.GetField("Number").GetValue(f), Staff: (int)floorType.GetField("Staff").GetValue(f))).ToList();
        var floorSum = staffOf.Sum(f => f.Staff);
        var hqTotal = (int)hqType.GetField("Staff").GetValue(hq);
        var hrDepartments = ((Array)typeof(HrInfoView).GetField("Departments", all).GetValue(null)).Cast<object>().ToList();
        var hrType = hrDepartments[0].GetType();
        if (hrDepartments.Count != 8) return Fail("人事情報の部署が " + hrDepartments.Count + " 個（8 でない）");
        var hrSum = 0;
        foreach (var d in hrDepartments)
        {
            var kind = (Carrier.Core.Model.DepartmentKind)hrType.GetField("Kind").GetValue(d);
            var count = (int)hrType.GetProperty("Headcount").GetValue(d);
            if (count != CoreCount(kind)) return Fail(kind + " の人事情報の人数 " + count + "・Core " + CoreCount(kind));
            hrSum += count;
            var sections = (Array)hrType.GetField("Sections").GetValue(d);
            if (sections.Length == 0) continue;
            var staff = 0;
            for (var i = 0; i < sections.Length; i++) staff += (int)hrType.GetMethod("SectionStaff").Invoke(d, new object[] { i });
            var deputy = hrType.GetField("Deputy").GetValue(d) != null ? 1 : 0;
            if (staff != count - 1 - deputy - sections.Length) return Fail(kind + " の課員の和 " + staff + "（部署 " + count + " から長 1・代理 " + deputy + "・課長 " + sections.Length + " を除いた数と違う）");
        }
        if (floorSum != coreSum || hqTotal != coreSum || hrSum != coreSum) return Fail("合計が Core の " + coreSum + " でない: 階の合計 " + floorSum + "・本社の合計 " + hqTotal + "・人事情報の合計 " + hrSum);
        foreach (var floor in CompanyOrg.HqFloors)
        {
            var expected = floor.Parts.Sum(CoreCount);
            if (staffOf.First(f => f.Number == floor.Floor).Staff != expected) return Fail(floor.Floor + " 階の人数が Core の和 " + expected + " と違う");
        }

        OfficeCall(view, "OpenDetail", 0);
        var rows = view.Root.Query<Button>(className: "office__dept-row").ToList();
        if (rows.Count != staffOf.Count) return Fail("部署の行が " + rows.Count + " 行（階 " + staffOf.Count + "）");
        foreach (var row in rows)
        {
            var cells = row.Query<Label>().ToList().Select(l => l.text).ToList();
            var number = int.Parse(cells[0].Replace("階", string.Empty));
            var expected = CompanyOrg.FloorStaff(number) + "人";
            if (!cells.Contains(expected)) return Fail(number + " 階の行の人数の字が " + string.Join("/", cells) + "（Core は " + expected + "）");
        }

        GameRun.ResetAll();
        _note = "Core の合計 " + coreSum + "＝階の合計＝本社＝人事情報 8 部署の合計・各階＝Core の部署の和・部署タブの " + rows.Count + " 行の人数の字が Core と一致・課員の和＝部署から長と課長を除いた数";
        return true;
    }

    // (z34) サービスエリアの「記号の意味」（G5 段 4・コメント 21）。紙の行が 7 つで、各行に記号（地図と同じ area__sw の部品か、地図の絵の切り出しのクラス）と意味の字があり、字に「斜線」「点模様」「破線」が出ない。切り出しのクラスは Area.uss に h5-*.png を持つ。見本データ・Core 未接続
    private static bool CheckAreaLegendPage()
    {
        GameRun.ResetAll();
        GameRun.StartNew(1L);
        var view = new AreaView();
        const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Instance;
        var type = typeof(AreaView);
        type.GetField("_tab", flags).SetValue(view, 2);
        type.GetField("_page", flags).SetValue(view, 0);
        type.GetMethod("RenderPanel", flags).Invoke(view, null);
        var rows = view.Root.Query<VisualElement>(className: "area__legend-row").ToList();
        if (rows.Count != 7) return Fail("記号の意味の行が " + rows.Count + " 行（7 でない）");
        var uss = System.IO.File.ReadAllText(System.IO.Path.Combine(Application.dataPath, "UI", "Area", "Resources", "Area", "Area.uss"));
        var swatchRows = 0;
        foreach (var row in rows)
        {
            var symbol = row.Q<VisualElement>(className: "area__legend-symbol");
            var meaning = row.Q<Label>(className: "area__legend-meaning");
            if (symbol == null || meaning == null || string.IsNullOrEmpty(meaning.text)) return Fail("行に記号か意味の字が無い: " + (meaning?.text ?? "(意味なし)"));
            foreach (var banned in new[] { "斜線", "点模様", "破線" })
                if (meaning.text.Contains(banned)) return Fail("意味の字に「" + banned + "」が出る: " + meaning.text);
            var crop = symbol.GetClasses().FirstOrDefault(c => c.StartsWith("area__legend-symbol--", StringComparison.Ordinal));
            if (symbol.Query<VisualElement>(className: "area__sw").ToList().Count > 0) { swatchRows++; continue; }
            var at = crop == null ? -1 : uss.LastIndexOf("." + crop + " {", StringComparison.Ordinal);
            var end = at < 0 ? -1 : uss.IndexOf('}', at);
            if (at < 0 || !uss.Substring(at, end - at).Contains("Textures/h5-")) return Fail("記号が部品でも切り出しでもない（画像を持たない）: " + meaning.text);
        }
        if (swatchRows != 3) return Fail("既存の area__sw の部品を使う行が " + swatchRows + " 行（電波の強さ・鉄道・地下圏外の 3 でない）");
        GameRun.ResetAll();
        _note = "記号の意味 7 行・area__sw の部品 " + swatchRows + " 行＋地図の絵の切り出し 4 行・意味の字に斜線・点模様・破線なし";
        return true;
    }
}
