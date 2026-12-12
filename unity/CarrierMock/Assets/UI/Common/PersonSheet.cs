using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

// 根拠: docs/ui/screens/S19-hr-info.md「3 段目」「ほかの画面からの入口」（人の紙はどの画面からも同じ見た目で開く）
public static class PersonSheet
{
    private const float PaperX = 150f;
    private const float PaperY = 96f;
    private const float PaperWidth = 660f;
    private const float PaperHeight = 380f;
    private const float FrameWidth = 220f;
    private const float FrameHeight = 348f;
    // 頭から胸までを枠に収めるための大きさ（枠の 1.3 倍・2026-10-28 の指示）
    private const float SketchWidth = FrameWidth * 1.3f;
    private const float SketchAspect = 672f / 488f;
    // 絵の頭の上端の位置（絵の高さに対する割合）の平均。絵ごとの差は約 ±7px
    private const float SketchHeadRatio = 0.172f;
    private const float SheetRowStep = 24f;
    private const float BarWidth = 240f;

    public static void AttachStyle(VisualElement element)
    {
        var sheet = Resources.Load<StyleSheet>("Common/PersonSheet");
        if (sheet == null)
            Debug.LogWarning("PersonSheet: PersonSheet.uss could not be loaded from Resources.");
        else
            element.styleSheets.Add(sheet);
        var art = Resources.Load<StyleSheet>("Common/PersonArt.g");
        if (art == null)
            Debug.LogWarning("PersonSheet: PersonArt.g.uss could not be loaded from Resources.");
        else
            element.styleSheets.Add(art);
    }

    // sceneNotes は鍵 → 「この場面で」の行（先頭の 2 行まで）。1 行は 23 字以内（12px の字 × 1.15 が欄の幅 320 に入る字数）
    // 幕は上下の帯の間だけ（ui-policy 層 2）。帯の位置は画面ごとに違う（人事情報は下の帯なしで 540・取締役会と社内と会議は 492・会議は上の帯なしで 0）
    public static void Open(VisualElement host, IReadOnlyList<string> keys, int index, Action onClosed = null, IReadOnlyDictionary<string, string[]> sceneNotes = null, float scrimTop = 80f, float scrimBottom = 540f)
    {
        Present(host, keys.Count, i => RosterEntry(keys[i], sceneNotes), index, onClosed, scrimTop, scrimBottom);
    }

    public static void AddFace(VisualElement parent, string key, float x, float y, float size)
    {
        var framed = PersonRoster.IsFramedFace(key) ? " hi__face-framed--" + FrameSize(size) : string.Empty;
        var frame = Box("hi__face" + framed);
        AddAt(parent, frame, x, y, size, size);
        // S19 の絵の決まり（docs/ui/screens/S19-hr-info.md「絵」）
        var image = Box("hi__face-img hi__face--" + key);
        image.pickingMode = PickingMode.Ignore;
        // 合成の絵（Face の切り出しは頭から胸まで）は上半分に拡大せず、証明写真のように肩まで見せる（最終確認 20261117-08de1504 の k48）。上半分の拡大は全身の焼き込みの絵だけ。
        // 焼き込みの枠を持つ h1 の顔（Desk）は、合成の絵には枠が無いので枠を USS で描く（OFF の絵には枠があるのでクラスを付けない）
        var use = FaceArt.FaceUseOf(key);
        if (FaceArt.TryPaint(image, key, use))
        {
            if (use == FaceArt.Use.Desk) frame.AddToClassList("face-frame--composed");
            else image.AddToClassList("hi__face-img--bust");
        }
        else if (PersonRoster.IsUpperFace(key)) image.AddToClassList("hi__face-img--upper");
        frame.Add(image);
    }

    public static void AddSketch(VisualElement parent, string key, float left, float headTop, float width)
    {
        var height = width * SketchAspect;
        var sketch = Box("hi__sketch hi__sketch--" + key);
        sketch.pickingMode = PickingMode.Ignore;
        FaceArt.Paint(sketch, key, FaceArt.Use.Sketch);
        Place(sketch, left, headTop - SketchHeadRatio * height, width, height);
        parent.Add(sketch);
    }

    private static (PersonRoster.Person Person, bool Sketch, string Face, string[] Note) RosterEntry(string key, IReadOnlyDictionary<string, string[]> sceneNotes)
    {
        string[] note = null;
        if (sceneNotes != null) sceneNotes.TryGetValue(key, out note);
        return (PersonRoster.Find(key), PersonRoster.HasSketch(key), key, note);
    }

    private static void Present(VisualElement host, int count, Func<int, (PersonRoster.Person Person, bool Sketch, string Face, string[] Note)> entryAt, int index, Action onClosed, float scrimTop, float scrimBottom)
    {
        var scrim = Box("hi__scrim");
        scrim.style.top = scrimTop;
        scrim.style.height = scrimBottom - scrimTop;
        AttachStyle(scrim);
        host.Add(scrim);
        VisualElement sheet = null;

        void Close()
        {
            sheet?.RemoveFromHierarchy();
            scrim.RemoveFromHierarchy();
            onClosed?.Invoke();
        }

        void Show(int i)
        {
            sheet?.RemoveFromHierarchy();
            var entry = entryAt(i);
            Action previous = null;
            if (i > 0) previous = () => Show(i - 1);
            Action next = null;
            if (i < count - 1) next = () => Show(i + 1);
            sheet = BuildSheet(entry.Person, entry.Sketch, entry.Face, entry.Note, Close, previous, next);
            host.Add(sheet);
        }

        Scrim.Apply(scrim, Close);
        Show(index);
    }

    private static VisualElement BuildSheet(PersonRoster.Person person, bool sketch, string face, string[] sceneNote, Action close, Action previous, Action next)
    {
        var sheet = Box("hi__person-sheet");
        // 紙は scrim の兄弟に置かれるため、scrim に付けた USS は紙に届かない（ほかの画面の host から開いても紙の書式を出す）
        AttachStyle(sheet);
        Place(sheet, PaperX, PaperY, PaperWidth, PaperHeight);
        sheet.name = "hrPersonSheet";
        sheet.Add(PaperClose.Create(close));

        var frame = Box("hi__portrait-frame");
        SheetAt(sheet, frame, 166, 112, FrameWidth, FrameHeight);
        if (sketch)
            AddSketch(frame, person.Key, (FrameWidth - SketchWidth) / 2f, 12f, SketchWidth);
        else if (face != null)
            AddFace(frame, face, 16f, 80f, 188f);

        SheetAt(sheet, Text(person.Name, "hi__text--big-name"), 404, 112, 356, 36);
        SheetAt(sheet, Text(person.Post, "hi__text--role"), 404, 152, 356, 18);
        if (!string.IsNullOrEmpty(person.Joined))
            SheetAt(sheet, Text(L.F("入社の年　{0}", person.Joined), string.Empty), 404, 174, 356, 17);

        var y = 204f;
        // 人物評（ringi-spec §12.4 個人詳細「性格は 5 段階＋人物評」のうち人物評だけ・性格の生値は出さない）
        var traits = PersonTraits.LabelsOfKey(person.Key);
        if (traits.Count > 0)
        {
            SheetAt(sheet, Text(L.F("人物評：{0}", string.Join(L.Sep, traits)), string.Empty), 404, y, 356, 17);
            y += SheetRowStep;
        }
        var abilities = CoreAbilities(person.Key);
        if (abilities.Length > 0)
        {
            SheetAt(sheet, Text(L.T("能力（100が最高）"), "hi__text--name"), 404, y, 356, 20);
            y += SheetRowStep;
            foreach (var row in abilities)
            {
                AddAbilityRow(sheet, row.Label, row.Value, y);
                y += SheetRowStep;
            }
        }

        // 給与は年収（1 期の給与 ×4・本人が受け取る額）で出す。課長・部長は Core の倍率、課員は基準給与。取締役・社長・議長は行ごと省く（S19 3 段目）
        var pay = AnnualPayText(person);
        if (pay != null)
        {
            SheetAt(sheet, Text(L.F("年収　{0}", pay), string.Empty), 404, y, 356, 17);
            y += SheetRowStep;
        }

        if (person.NetworkSpecialty.HasValue)
        {
            SheetAt(sheet, Text(L.F("ネットワーク専門性　{0}", person.NetworkSpecialty.Value), string.Empty), 404, y, 356, 17);
            y += SheetRowStep;
        }

        if (person.Achievement != null)
        {
            SheetAt(sheet, Text(L.T("これまでの実績"), "hi__text--name"), 404, y, 356, 20);
            SheetAt(sheet, Text(person.Achievement, "hi__text--wrap"), 404, y + SheetRowStep, 356, 34);
            y += SheetRowStep + 34f;
        }

        if (sceneNote != null)
        {
            SheetAt(sheet, Text(L.T("この場面で"), "hi__text--name"), 440, y, 320, 20);
            for (var i = 0; i < Math.Min(sceneNote.Length, 2); i++)
                SheetAt(sheet, Text(sceneNote[i], string.Empty), 440, y + SheetRowStep + 17f * i, 320, 17);
        }

        if (previous != null)
            Put(sheet, TextButton("‹", previous, "hi__card--arrow"), 404 - PaperX, 440 - PaperY, 28, 28);
        if (next != null)
            Put(sheet, TextButton("›", next, "hi__card--arrow"), 762 - PaperX, 440 - PaperY, 28, 28);
        return sheet;
    }

    // 能力は Core の役員（部長以上・課長）の状態から読む。取締役・社長・課員の能力は Core に無く計算に効かないので出さない（表示だけの値を置かない）
    private static (string Label, int Value)[] CoreAbilities(string key)
    {
        var world = GameRun.World;
        if (world == null || key == null) return Array.Empty<(string Label, int Value)>();
        foreach (var o in world.Governance.Officers)
            if (PersonRoster.KeyOfOfficer(o.Id) == key)
                return new[] { (L.T("分析"), o.Analysis), (L.T("実行"), o.Execution), (L.T("調整"), o.Coordination), (L.T("管理"), o.Management), (L.T("傾聴"), o.Listening) };
        return Array.Empty<(string Label, int Value)>();
    }

    private static string AnnualPayText(PersonRoster.Person person)
    {
        var world = GameRun.World;
        if (world == null) return null;
        foreach (var officer in world.Governance.Officers)
        {
            if (PersonRoster.KeyOfOfficer(officer.Id) != person.Key) continue;
            var raw = Carrier.Core.Governance.OfficerPromotion.PayPerQuarter(world, officer);
            return raw < 0 ? null : RulesPresentation.DollarText(TakeHome(raw * 4) / Money.CuPerDollar);
        }
        var role = person.Role ?? string.Empty;
        if (role.Contains("取締役") || role.Contains("社長") || role.Contains("議長") || string.IsNullOrEmpty(person.Department)) return null;
        // 課員: 1 人 1 期の基準給与の 4 期分
        var wage = Carrier.Core.Governance.OfficerPromotion.StaffPayPerQuarter(world);
        return RulesPresentation.DollarText(TakeHome(wage * 4) / Money.CuPerDollar);
    }

    // 年収は本人が受け取る額（額面）で出す。Core の人件費は会社負担の社会保険を含むので外す（20261120-396545ca）。
    // Core の 1 人の費用 w_base は平均年間給与 × 1.2（法定福利・docs/core/balance-sheet.md の w_base）なので、同じ 1.2 で割って給与に戻す。
    // 実在の法定福利費は現金給与総額の 15.4%（経団連 福利厚生費調査 2019 年度・https://www.keidanren.or.jp/policy/2020/116.pdf）で、Core の 1.2 はその近似
    private const long EmployerInsurancePermille = 200;

    private static long TakeHome(long cost) => cost * 1000 / (1000 + EmployerInsurancePermille);

    private static void AddAbilityRow(VisualElement sheet, string label, int value, float y)
    {
        SheetAt(sheet, Text(label, string.Empty), 404, y, 40, 17);
        var track = Box("hi__bar-track");
        SheetAt(sheet, track, 448, y + 4f, BarWidth, 10);
        var fill = Box("hi__bar-fill");
        fill.style.width = new Length(value, LengthUnit.Percent);
        track.Add(fill);
        SheetAt(sheet, Text(value.ToString(), "hi__text--value"), 696, y, 40, 17);
    }

    private static string FrameSize(float size)
    {
        if (size >= 150f) return "xl";
        if (size >= 48f) return "l";
        if (size >= 40f) return "m40";
        return "m32";
    }

    private static void SheetAt(VisualElement sheet, VisualElement child, float x, float y, float width, float height)
    {
        AddAt(sheet, child, x - PaperX, y - PaperY, width, height);
    }

    private static Button TextButton(string label, Action action, string classNames)
    {
        var button = new Button(action) { text = label };
        AddClasses(button, "hi__card " + classNames);
        button.AddToClassList("uss-hover");
        return button;
    }

    private static VisualElement Box(string classNames)
    {
        var element = new VisualElement();
        AddClasses(element, classNames);
        return element;
    }

    private static Label Text(string value, string classNames)
    {
        var label = new Label(value);
        AddClasses(label, "hi__label " + classNames);
        return label;
    }

    private static void AddClasses(VisualElement element, string classNames)
    {
        foreach (var className in classNames.Split(' '))
            if (!string.IsNullOrEmpty(className)) element.AddToClassList(className);
    }

    private static void Place(VisualElement element, float x, float y, float width, float height)
    {
        element.style.left = x;
        element.style.top = y;
        element.style.width = width;
        element.style.height = height;
    }

    private static void AddAt(VisualElement parent, VisualElement child, float x, float y, float width, float height)
    {
        Place(child, x, y, width, height);
        child.pickingMode = PickingMode.Ignore;
        parent.Add(child);
    }

    private static void Put(VisualElement parent, VisualElement child, float x, float y, float width, float height)
    {
        Place(child, x, y, width, height);
        parent.Add(child);
    }
}
