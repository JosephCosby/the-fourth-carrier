using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using UnityEngine;
using UnityEngine.UIElements;

// 3D の部屋の札（札の地と字）と進行の札を検査する。経営会議（6 人）・経営会議の序章（名前を渡さない）・取締役会（4 席・本編と序章の形）・Resources の絵。
// 字と札の地の矩形は実行中のパネルで読む（batch は panel.Pick で layout を解く・PrologueCheck と同じ書き方）。
// 負の確かめ（札の地を外す・札を字の幅に広げない・進行の札を別の席に付ける）が NG になることも数える。
// 出力: scratch/dec097/people/name-cards-check.txt（-executeMethod NameCardCheck.Run）。
public static class NameCardCheck
{
    private static readonly string[] BoardKeys = { "enomoto", "mizuno", "aihara", "kuze" };
    private static readonly string[] FixedKeys = { "asakura", "enomoto", "mizuno", "kuze" };
    private static readonly SeatLayout BoardLayout = new SeatLayout(2, 1, true, SeatAnchor.Front);
    private static readonly List<string> Lines = new List<string>();
    private static readonly List<GameObject> Holders = new List<GameObject>();
    private static int _passed;
    private static int _total;

    public static void Run()
    {
        var root = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", ".."));
        var resources = Path.Combine(Application.dataPath, "Resources", "Room3D");
        Lines.Clear();
        _passed = 0;
        _total = 0;
        try
        {
            GameRun.StartNew(1);
            var meetingA = MeetingCheck("種 1");
            BoardCheck("種 1");
            GameRun.StartNew(2);
            var meetingB = MeetingCheck("種 2");
            BoardCheck("種 2");
            Ok("種 1 と種 2 で経営会議の名前が違う（6 人のうち 1 人以上）", meetingA.Zip(meetingB, (a, b) => a != b).Any(d => d), string.Join(" / ", meetingA) + "　⇄　" + string.Join(" / ", meetingB));
            LearningCheck();
            CardFilesCheck(resources);
            NegativeChecks();
        }
        finally
        {
            foreach (var holder in Holders) if (holder != null) UnityEngine.Object.DestroyImmediate(holder);
            Holders.Clear();
        }

        var dir = Path.Combine(root, "scratch", "dec097", "people");
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, "name-cards-check.txt"), string.Join("\n", Lines) + "\n", new UTF8Encoding(false));
        Debug.Log("NameCardCheck: " + _passed + " / " + _total + " OK");
    }

    // 経営会議（6 人・既定の席・名前が全部ある）。字は PersonRoster の名前と同じで、固定の 4 人は含まない。字の列を返す
    private static List<string> MeetingCheck(string seed)
    {
        var keys = MeetingRoomBuilder.PersonNames;
        var labels = keys.Select(key => PersonRoster.NameOf(key)).ToArray();
        var room = MeetingRoomBuilder.Build(MeetingRoomView.LoadRuntimeTexture, MeetingRoomView.RoomLayer, SeatLayout.Default, keys, labels: labels);
        try
        {
            var rects = MeetingRoomBuilder.SeatCardRects(room);
            var tags = Parts.RoomNameTags(rects, key => PersonRoster.NameOf(key));
            var texts = tags.Select(tag => tag.Q<Label>().text).ToList();
            var expected = rects.Select(rect => PersonRoster.NameOf(rect.Name)).ToList();
            Ok(seed + " 経営会議: 字は PersonRoster の名前と一致（固定の 4 人は含まない）", texts.SequenceEqual(expected) && rects.All(rect => !FixedKeys.Contains(rect.Name)), string.Join(" / ", texts));
            Ok(seed + " 経営会議: 全席で札の地が出ている（札の地と字の組が席の数と同じ）", tags.Count(HasPaper) == rects.Length, tags.Count(HasPaper) + " / " + rects.Length + " 席");
            CardParts(seed + " 経営会議", keys, labels, room);
            Rects(seed + " 経営会議", rects);
            LiveFit(seed + " 経営会議", tags);
            BadgeCheck(seed, rects);
            return texts;
        }
        finally
        {
            MeetingRoomBuilder.Release(room);
        }
    }

    // 経営会議の序章（名前を渡さない）: 字が出ず、札の部品も無い
    private static void LearningCheck()
    {
        var keys = MeetingRoomBuilder.PersonNames;
        var labels = keys.Select(key => string.Empty).ToArray();
        var room = MeetingRoomBuilder.Build(MeetingRoomView.LoadRuntimeTexture, MeetingRoomView.RoomLayer, SeatLayout.Default, keys, labels: labels);
        try
        {
            var learning = Parts.RoomNameTags(MeetingRoomBuilder.SeatCardRects(room), key => null).Count;
            Ok("経営会議の序章（名前を渡さない）: 字が出ない", learning == 0, "字 " + learning);
            CardParts("経営会議の序章", keys, labels, room);
        }
        finally
        {
            MeetingRoomBuilder.Release(room);
        }
    }

    // 取締役会（4 席・左 2・右 1・端 1）。本編は PersonRoster の名前。序章の形は固定の 3 席だけ字が出て、相原の席は札も字も無い
    private static void BoardCheck(string seed)
    {
        BoardRoom(seed + " 取締役会（本編）", BoardKeys.Select(key => PersonRoster.NameOf(key)).ToArray(), key => PersonRoster.NameOf(key));
        BoardRoom(seed + " 取締役会（序章の形）", BoardKeys.Select(key => FixedKeys.Contains(key) ? PersonRoster.FixedNameOf(key) : string.Empty).ToArray(), key => FixedKeys.Contains(key) ? PersonRoster.FixedNameOf(key) : string.Empty);
    }

    private static void BoardRoom(string name, string[] labels, Func<string, string> expectedOf)
    {
        var room = MeetingRoomBuilder.Build(MeetingRoomView.LoadRuntimeTexture, MeetingRoomView.RoomLayer, BoardLayout, BoardKeys, labels: labels);
        try
        {
            var rects = MeetingRoomBuilder.SeatCardRects(room);
            var tags = Parts.RoomNameTags(rects, key => labels[Array.IndexOf(BoardKeys, key)]);
            var texts = tags.Select(tag => tag.Q<Label>().text).ToList();
            var expected = BoardKeys.Select(expectedOf).Where(text => !string.IsNullOrEmpty(text)).ToList();
            Ok(name + ": 字は名前と一致（名前の無い席は字が無い）", texts.SequenceEqual(expected), string.Join(" / ", texts));
            CardParts(name, BoardKeys, labels, room);
            Rects(name, rects);
            LiveFit(name, tags);
        }
        finally
        {
            MeetingRoomBuilder.Release(room);
        }
    }

    // 進行の札は進行役（FacilitatorKey）の席の札の上に付く。真下の席が進行役で、その席の名前が進行役の名前と同じ
    private static void BadgeCheck(string seed, (string Name, Rect Spot)[] rects)
    {
        var seat = rects.FirstOrDefault(rect => rect.Name == MeetingController.FacilitatorKey);
        if (seat.Name == null)
        {
            Ok(seed + " 経営会議: 進行役の席に札が有る", false, "進行役の席の札が無い");
            return;
        }
        var under = BadgeSeat(seat.Spot, rects);
        var name = under == null ? "無い" : PersonRoster.NameOf(under);
        Ok(seed + " 経営会議: 進行の札の真下の席が進行役で、名前も進行役の名と同じ", under == MeetingController.FacilitatorKey && name == PersonRoster.NameOf(MeetingController.FacilitatorKey), "進行の札の真下の席 " + (under ?? "無い") + "・名 " + name);
    }

    // 進行の札を、その札の矩形の上に置いたときの真下の席（札の中心の横の位置にあり、進行の札より下にある席のうち、いちばん上の席）
    private static string BadgeSeat(Rect card, (string Name, Rect Spot)[] seats)
    {
        var badge = MeetingController.FacilitatorBadgeSpot(card);
        return seats
            .Where(seat => seat.Spot.xMin <= badge.center.x && badge.center.x <= seat.Spot.xMax && seat.Spot.yMin >= badge.yMax)
            .OrderBy(seat => seat.Spot.yMin)
            .Select(seat => seat.Name)
            .FirstOrDefault();
    }

    // 字が札の中に収まる（左右・上下とも札の地の内側）。実行中のパネルの矩形で判定する
    private static void LiveFit(string name, List<VisualElement> tags)
    {
        var root = LivePanel(name, tags);
        foreach (var tag in tags) Lines.Add("  " + name + " 字と札 " + Describe(tag));
        var problems = tags.Select(Outside).Where(text => text != null).ToList();
        Ok(name + ": 字が札の内側に収まる（左右・上下とも札の地の内側・実行中のパネルの矩形）", root != null && tags.Count > 0 && problems.Count == 0, root == null ? "パネルが無い" : tags.Count + " 席・外れ " + problems.Count + (problems.Count == 0 ? string.Empty : "：" + string.Join(" / ", problems)));
    }

    // 字が札の地の内側にあるか。字の大きさは字の箱（縮められうる）でなく、字そのものの寸法（折り返さない）で測る。外れたら理由の文、入っていれば null
    private static string Outside(VisualElement tag)
    {
        var label = tag.Q<Label>();
        if (label == null) return "字が無い";
        var p = tag.worldBound;
        var text = TextSize(label);
        if (!(p.width > 0f && p.height > 0f) || !(text.x > 0f)) return label.text + "（レイアウトが解けていない）";
        var center = p.center.x;
        var inside = center - text.x / 2f >= p.xMin + 1f && center + text.x / 2f <= p.xMax - 1f && text.y <= p.height;
        return inside ? null : label.text + "（字 " + Num(text.x) + "×" + Num(text.y) + "・札 " + Show(p) + "）";
    }

    private static Vector2 TextSize(Label label) =>
        label.MeasureTextSize(label.text, 0f, VisualElement.MeasureMode.Undefined, 0f, VisualElement.MeasureMode.Undefined);

    private static string Describe(VisualElement tag)
    {
        var label = tag.Q<Label>();
        if (label == null) return "字が無い";
        var text = TextSize(label);
        return label.text + "・札 " + Show(tag.worldBound) + "・字の大きさ " + Num(text.x) + "×" + Num(text.y);
    }

    // 実行中のパネル（960×540・札と同じ USS）に札を置き、layout を解く。パネルが無ければ null
    private static VisualElement LivePanel(string name, IEnumerable<VisualElement> tags)
    {
        var holder = new GameObject(name, typeof(UIDocument));
        Holders.Add(holder);
        var document = holder.GetComponent<UIDocument>();
        document.panelSettings = UnityEditor.AssetDatabase.LoadAssetAtPath<PanelSettings>("Assets/UI/Meeting/MeetingPanelSettings.asset");
        var root = document.rootVisualElement;
        if (root == null) return null;
        root.style.width = 960f;
        root.style.height = 540f;
        foreach (var tag in tags) root.Add(tag);
        root.panel?.Pick(Vector2.zero);
        return root;
    }

    private static int LivePanelBadCount(string name, List<VisualElement> tags)
    {
        var root = LivePanel(name, tags);
        return root == null ? tags.Count : tags.Count(tag => Outside(tag) != null);
    }

    // 札の地の幅を 3D の札の矩形の幅に固定し、字を 12px に戻す（字を下げず・札も広げない）。負の確かめに使う
    private static void Narrow(List<VisualElement> tags, Rect[] spots)
    {
        for (var i = 0; i < tags.Count; i++)
        {
            tags[i].style.width = spots[i].width;
            tags[i].Q<Label>().style.fontSize = 12f;
        }
    }

    // 負の確かめ: 足した検査が壊れた入力で NG になること（NG になれば、その行は通る）
    private static void NegativeChecks()
    {
        var keys = MeetingRoomBuilder.PersonNames;
        var labels = keys.Select(key => PersonRoster.NameOf(key)).ToArray();
        var room = MeetingRoomBuilder.Build(MeetingRoomView.LoadRuntimeTexture, MeetingRoomView.RoomLayer, SeatLayout.Default, keys, labels: labels);
        try
        {
            var rects = MeetingRoomBuilder.SeatCardRects(room);
            var bare = Parts.RoomNameTags(rects, key => PersonRoster.NameOf(key), withPaper: false);
            Ok("負の確かめ（経営会議）: 札の地を外すと「全席で札の地が出ている」が NG", bare.Count(HasPaper) != rects.Length, "札の地 " + bare.Count(HasPaper) + " / " + rects.Length);
            var narrow = Parts.RoomNameTags(rects, key => PersonRoster.NameOf(key));
            Narrow(narrow, rects.Select(rect => rect.Spot).ToArray());
            var outside = LivePanelBadCount("NameCardCheck narrow meeting", narrow);
            Ok("負の確かめ（経営会議）: 札を字の幅に広げないと「字が札の内側」が NG", outside > 0, "外れ " + outside + " 席");
            var hara = rects.First(rect => rect.Name == "hara");
            var under = BadgeSeat(hara.Spot, rects);
            Ok("負の確かめ（経営会議）: 進行の札を別の席（hara）の札に付けると「真下が進行役」が NG", under != MeetingController.FacilitatorKey, "真下の席 " + (under ?? "無い"));
        }
        finally
        {
            MeetingRoomBuilder.Release(room);
        }

        var boardNames = BoardKeys.Select(key => PersonRoster.NameOf(key)).ToArray();
        var board = MeetingRoomBuilder.Build(MeetingRoomView.LoadRuntimeTexture, MeetingRoomView.RoomLayer, BoardLayout, BoardKeys, labels: boardNames);
        try
        {
            var rects = MeetingRoomBuilder.SeatCardRects(board);
            var tags = Parts.RoomNameTags(rects, key => boardNames[Array.IndexOf(BoardKeys, key)]);
            Narrow(tags, rects.Select(rect => rect.Spot).ToArray());
            var outside = LivePanelBadCount("NameCardCheck narrow board", tags);
            Ok("負の確かめ（取締役会）: 札を字の幅に広げないと「字が札の内側」が NG", outside > 0, "外れ " + outside + " 席");
        }
        finally
        {
            MeetingRoomBuilder.Release(board);
        }
    }

    private static bool HasPaper(VisualElement tag)
    {
        return tag.style.backgroundImage.value.texture != null;
    }

    // 組んだ部屋の名札が名前のある席だけに有り、3D の机の札の部品（紙・足・立て）が残っていないこと（判定は JudgeCardParts・名札は 2D で本人の板の真下・20261208-a2443c5c の k1）
    private static void CardParts(string name, string[] keys, string[] labels, MeetingRoom room)
    {
        var reason = JudgeCardParts(keys, labels, room.Cards.ToArray(), CountNamed(room, "name-card"), CountNamed(room, "name-card-foot"), CountNamed(room, "name-card-post"));
        Ok(name + ": 名札は名前のある席だけ・3D の札の部品は無い", reason == null, reason ?? room.Cards.Count + " 席");
    }

    private static int CountNamed(MeetingRoom room, string name)
    {
        return room.Root.GetComponentsInChildren<Transform>(true).Count(transform => transform.name == name);
    }

    // 札の部品の判定。Unity の物を数えた値を受け取る純粋な関数（Unity 無しでも判定の正しさを確かめられるよう、引数は文字列と数だけ）。
    // 名前のある席（keys が null でなく labels が空でない席）だけに名札があり、3D の札の部品（紙・足・立て）が 1 つも無いこと。合えば null、違えば理由を返す
    public static string JudgeCardParts(string[] keys, string[] labels, string[] cardKeys, int quads, int feet, int posts)
    {
        var want = new List<string>();
        for (var i = 0; i < keys.Length; i++)
            if (keys[i] != null && !string.IsNullOrEmpty(labels[i])) want.Add(keys[i]);
        var expect = string.Join(",", want);
        var have = string.Join(",", cardKeys);
        if (have != expect) return "札の席が違う（名前のある席 " + expect + "・札のある席 " + have + "）";
        if (quads != 0 || feet != 0 || posts != 0)
            return "3D の札の部品が残っている（紙 " + quads + "・足 " + feet + "・立て " + posts + "）";
        return null;
    }

    // Resources の札の絵: 字の入った card-*.png.bytes が無いこと、札の地 name-card に濃い画素（字）が無いこと
    private static void CardFilesCheck(string resources)
    {
        var stray = Directory.GetFiles(resources, "card-*.png.bytes");
        Ok("Resources/Room3D に card-*.png.bytes（字の入った札の絵）が無い", stray.Length == 0, stray.Length + " 件" + (stray.Length == 0 ? string.Empty : "：" + string.Join(", ", stray.Select(f => Path.GetFileName(f)))));
        var path = Path.Combine(resources, MeetingRoomBuilder.CardName + ".png.bytes");
        if (!File.Exists(path))
        {
            Ok("札の地 " + MeetingRoomBuilder.CardName + ".png.bytes がある", false, "無い");
            return;
        }
        var tex = new Texture2D(2, 2, TextureFormat.RGBA32, false);
        try
        {
            var loaded = tex.LoadImage(File.ReadAllBytes(path));
            var dark = tex.GetPixels32().Count(p => p.a > 0 && p.r < 90 && p.g < 90 && p.b < 90);
            Ok("札の地 " + MeetingRoomBuilder.CardName + " に字（濃い画素）が無い", loaded && dark == 0, "大きさ " + tex.width + "×" + tex.height + "・濃い画素 " + dark);
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(tex);
        }
    }

    private static void Rects(string name, (string Name, Rect Spot)[] rects)
    {
        foreach (var rect in rects)
            Lines.Add("  " + name + " 札 " + rect.Name + "：x " + Num(rect.Spot.xMin) + " y " + Num(rect.Spot.yMin) + " 幅 " + Num(rect.Spot.width) + " 高さ " + Num(rect.Spot.height));
    }

    private static string Show(Rect r)
    {
        return "x " + Num(r.xMin) + "〜" + Num(r.xMax) + " y " + Num(r.yMin) + "〜" + Num(r.yMax);
    }

    private static string Num(float value)
    {
        return value.ToString("F1", CultureInfo.InvariantCulture);
    }

    private static void Ok(string name, bool ok, string detail)
    {
        _total++;
        if (ok) _passed++;
        Lines.Add((ok ? "OK " : "NG ") + name + "｜" + detail);
    }
}
