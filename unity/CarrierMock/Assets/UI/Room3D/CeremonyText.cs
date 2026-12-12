using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

// 上場の式典の場に貼る字と印の絵（チッカーの帯・記念スクリーンの面・背景幕の 1 タイル・台座の正面・床のブースの画面）を、実行中に UI Toolkit で RenderTexture へ描く。
// 字を絵に焼き込まない（社名は遊ぶたびに変えうる・AGENTS.md「ゲームの中身」）。形と色は unity/CarrierMock/ArtSource/ipo-ceremony の parts.md と各 SVG（Astra が描いた手本）。
// 画面の UIDocument の PanelSettings を複製し（書体の既定を持つ）、描き先だけを各 RT にする。描けるのは作ってから 2 コマ後（UI Toolkit が次のコマで描く）
public sealed class CeremonyText : IDisposable
{
    // 撮影（ShotRunner）と押しの監査（PressAudit）が、画面の UIDocument として拾わないための印
    private static readonly HashSet<UIDocument> Owned = new HashSet<UIDocument>();
    public static bool Owns(UIDocument document) => document != null && Owned.Contains(document);

    // 取引所の名は首都のある州（都心の市場＝MapRegions の 0 番）から作る（ユーザー 11/19「<首都のある州名>証券取引所」）。州の字は東京証券取引所の流儀で外す
    public static string Exchange => L.F("{0}証券取引所", MapRegions.Areas[0].Name.TrimEnd('州'));
    private static readonly Color Vermilion = Hex("#b9534f");
    private static readonly Color Cream = Hex("#f4efdc");
    private static readonly Color Ink = Hex("#394d4c");

    private readonly List<(GameObject Holder, UIDocument Document, PanelSettings Settings)> _panels = new List<(GameObject, UIDocument, PanelSettings)>();
    private readonly int _createdFrame;

    public RenderTexture Ticker { get; private set; }
    public RenderTexture Screen { get; private set; }
    public RenderTexture Backdrop { get; private set; }
    public RenderTexture Podium { get; private set; }
    public RenderTexture Booth { get; private set; }
    // チッカーの帯 1 枚に並べた「祝上場　社名」の数（円周の繰り返しは IpoCeremonyBuilder が決める）
    public int TickerRepeats { get; private set; }

    // 描けるか（元の PanelSettings が無い・RT を作れないときは偽。呼び手は式典を飛ばす）
    public bool Ok { get; private set; }

    // 作ってから 2 コマが過ぎて、RT に字が出ている見込み
    public bool Ready => Ok && Time.frameCount - _createdFrame >= 2;

    // stocks が null なら式典の帯（祝上場と社名）、あれば株価の帯（銘柄と騰落・準備の途中の終わり・タスク 20261119-e767ea10 の k17）
    public CeremonyText(string company, IReadOnlyList<string> stocks = null)
    {
        _createdFrame = Time.frameCount;
        var source = SourceSettings();
        if (source == null)
        {
            Debug.LogWarning("[ipo] 字の絵の元の PanelSettings が無い");
            return;
        }
        // 作りかけで例外が出ると呼び手は _text を受け取れず Dispose できないので、ここで作った分を片付けてから投げ直す
        try { Build(source, company, stocks); }
        catch
        {
            Dispose();
            throw;
        }
    }

    private CeremonyText() { _createdFrame = Time.frameCount; }

    // 会見の無地パネル。構成は press-conference-venue.md、社名は実行時に受け取る。
    public static CeremonyText PressBackdrop(string company, Color backdrop)
    {
        const int width = 1200, height = 560, fontSize = 64;
        const float titleTop = 0.14f;
        var text = new CeremonyText();
        var source = SourceSettings();
        if (source == null) return text;
        try
        {
            text.Screen = text.Panel(source, "press-backdrop", width, height, backdrop, false, root =>
            {
                var name = new Label(company) { pickingMode = PickingMode.Ignore };
                name.style.position = Position.Absolute;
                name.style.left = 0f;
                name.style.right = 0f;
                name.style.top = height * titleTop;
                name.style.fontSize = fontSize;
                name.style.color = Cream;
                name.style.unityFontStyleAndWeight = FontStyle.Bold;
                name.style.unityTextAlign = TextAnchor.MiddleCenter;
                root.Add(name);
            });
            text.Ok = text.Screen != null;
            return text;
        }
        catch { text.Dispose(); throw; }
    }

    // 取締役会の奥の画面（自社の印と社名・rationale.md「奥の画面にあけぼの通信のロゴだけ」）。BoardView が Ready の後に Screen を部屋の画面の絵へ写す
    public static CeremonyText BoardScreen(string company, int width, int height, Color ground)
    {
        var text = new CeremonyText();
        var source = SourceSettings();
        if (source == null) return text;
        try { text.Screen = text.Panel(source, "board-screen", width, height, ground, false, root => BuildBoardScreen(root, company, height)); }
        catch
        {
            text.Dispose();
            throw;
        }
        text.Ok = text.Screen != null;
        return text;
    }

    // 印と社名を横に並べ、縦 58% の高さに置く（上の帯と久世の吹き出しの印を避けた高さ・3d8b0311）。色は奥の画面の既存のロゴ色 #19313F
    private static void BuildBoardScreen(VisualElement root, string company, int height)
    {
        var row = new VisualElement { pickingMode = PickingMode.Ignore };
        row.style.position = Position.Absolute;
        row.style.left = 0;
        row.style.right = 0;
        row.style.top = height * 0.58f - 48f;
        row.style.height = 96;
        row.style.flexDirection = FlexDirection.Row;
        row.style.justifyContent = Justify.Center;
        row.style.alignItems = Align.Center;
        var emblem = new EmblemView(Emblem.Frame, Emblem.Mark, Emblem.Color);
        emblem.style.width = 96;
        emblem.style.height = 96;
        row.Add(emblem);
        var name = new Label(company);
        name.style.marginLeft = 24;
        name.style.fontSize = 56;
        name.style.color = Hex("#19313f");
        name.style.unityFontStyleAndWeight = FontStyle.Bold;
        row.Add(name);
        root.Add(row);
    }

    private void Build(PanelSettings source, string company, IReadOnlyList<string> stocks)
    {
        // 根拠: parts.md「目安 2048×128、上下 12 px の余白」。字の白は #fff4df
        Ticker = stocks == null
            ? Panel(source, "ticker", 2048, 128, Vermilion, true, root => BuildTicker(root, company))
            : Panel(source, "ticker", 2048, 128, Hex("#18242a"), true, root => BuildStockTicker(root, stocks));
        // 根拠: screen-face.svg（1600×900 を 1024×576 に縮めた）
        Screen = Panel(source, "screen", 1024, 576, Vermilion, false, root => BuildScreen(root, company));
        // 根拠: backdrop-tile.svg（400×400 の 2×2 の市松）
        Backdrop = Panel(source, "backdrop", 512, 512, Cream, true, BuildBackdrop);
        // 根拠: parts.md の台座「logo.svg を正面に。取引所名は別文字」
        Podium = Panel(source, "podium", 512, 192, Hex("#eee9d8"), false, BuildPodium);
        // 床のブースと机の画面（ユーザー 11/19「ブースのモニターは通常の画面」）。数字は出さない（遊びの数と食い違わせない）
        // ブースの丸い表示は帯で回すので繰り返す。描けなくても式典は飛ばさない（画面は白い面になる）
        Booth = Panel(source, "booth", 512, 320, Hex("#163a66"), true, BuildBooth);
        Ok = Ticker != null && Screen != null && Backdrop != null && Podium != null;
    }

    private static PanelSettings SourceSettings()
    {
        foreach (var document in UnityEngine.Object.FindObjectsByType<UIDocument>(FindObjectsSortMode.None))
            if (!Owns(document) && document.panelSettings != null) return document.panelSettings;
        return null;
    }

    private RenderTexture Panel(PanelSettings source, string name, int width, int height, Color clear, bool repeat, Action<VisualElement> build)
    {
        var rt = new RenderTexture(width, height, 0, RenderTextureFormat.ARGB32)
        {
            name = "ipo-" + name,
            useMipMap = true,
            autoGenerateMips = true,
            filterMode = FilterMode.Trilinear,
            wrapModeU = repeat ? TextureWrapMode.Repeat : TextureWrapMode.Clamp,
            wrapModeV = repeat ? TextureWrapMode.Repeat : TextureWrapMode.Clamp,
        };
        bool created;
        try { created = rt.Create(); }
        catch { created = false; }
        if (!created)
        {
            MeetingRoomBuilder.Kill(rt);
            Debug.LogWarning("[ipo] 字の絵の RT を作れない: " + name);
            return null;
        }
        PanelSettings settings = null;
        GameObject holder = null;
        try
        {
            settings = UnityEngine.Object.Instantiate(source);
            settings.name = "ipo-" + name;
            settings.targetTexture = rt;
            settings.scaleMode = PanelScaleMode.ConstantPixelSize;
            settings.scale = 1f;
            settings.clearColor = true;
            settings.colorClearValue = clear;
            // 画面の UIDocument より下に置く（入力を取らない）
            settings.sortingOrder = -1000;
            holder = new GameObject("ipo-text-" + name);
            // UIDocument を付けたらすぐ _panels に載せる（載った後に落ちたら Dispose が、載る前なら下の catch が holder と設定を消す）
            var document = holder.AddComponent<UIDocument>();
            _panels.Add((holder, document, settings));
            Owned.Add(document);
            document.panelSettings = settings;
            var root = document.rootVisualElement;
            Parts.AttachStyle(root);
            root.style.width = width;
            root.style.height = height;
            root.style.backgroundColor = clear;
            root.pickingMode = PickingMode.Ignore;
            build(root);
            // 日本語の長さで組んだ枠に訳が入りきらないとき、画面と同じ決まり（Terms.Fit）で字を縮める（英語で取引所名と「祝 上 場」が枠の外へ出た・20261208-e75ac1d7 の k9）
            if (!L.IsJapanese) root.RegisterCallback<GeometryChangedEvent>(_ => Terms.Apply(root));
        }
        catch
        {
            // 呼び手は RT を受け取らないので、ここで放す（UIDocument と設定は Dispose が _panels から消す。_panels に載る前なら holder と設定をここで消す）
            if (settings != null) settings.targetTexture = null;
            if (!_panels.Exists(p => p.Item3 == settings))
            {
                if (holder != null) MeetingRoomBuilder.Kill(holder);
                if (settings != null) MeetingRoomBuilder.Kill(settings);
            }
            rt.Release();
            MeetingRoomBuilder.Kill(rt);
            throw;
        }
        return rt;
    }

    // 「祝上場　社名　」を帯の幅に等分で並べる（左右の端が同じ地になり、繰り返しの継ぎ目が見えない）
    private void BuildTicker(VisualElement root, string company)
    {
        const float size = 84f;
        var text = L.F("祝上場　{0}", company);
        var cell = (text.Length + 2) * size;
        TickerRepeats = Mathf.Clamp(Mathf.FloorToInt(2048f / cell), 1, 4);
        root.style.flexDirection = FlexDirection.Row;
        for (var i = 0; i < TickerRepeats; i++)
        {
            var label = Label(text, size, Hex("#fff4df"), true);
            label.style.flexGrow = 1f;
            label.style.height = 128f;
            label.style.unityTextAlign = TextAnchor.MiddleCenter;
            // 帯は円周で繰り返すので、長い訳を縮めたときも継ぎ目に半字分の空きを残す
            label.style.paddingLeft = label.style.paddingRight = size * 0.5f;
            root.Add(label);
        }
    }

    // 株価の帯: 銘柄ごとに「名前　▲1.2%」を 1 枚に等分で並べる（円周には IpoCeremonyBuilder.TickerWraps 枚を並べる）。上げは赤・下げは緑（日本の相場の表示の慣例）
    private void BuildStockTicker(VisualElement root, IReadOnlyList<string> stocks)
    {
        root.style.flexDirection = FlexDirection.Row;
        var count = Mathf.Max(1, stocks.Count);
        // 1 項目の幅（2048 の等分）に一番長い項目が収まる字の大きさ（全角 1・半角 0.55 字分・色の印は数えない・上限 64）
        var widest = 0f;
        foreach (var item in stocks) widest = Mathf.Max(widest, Ems(item));
        var size = Mathf.Min(64f, 2048f / count * 0.85f / Mathf.Max(1f, widest));
        foreach (var item in stocks)
        {
            var label = Label(item, size, Hex("#f4efdc"), true);
            label.enableRichText = true;
            label.style.flexGrow = 1f;
            label.style.height = 128f;
            label.style.unityTextAlign = TextAnchor.MiddleCenter;
            root.Add(label);
        }
    }

    static float Ems(string text)
    {
        var plain = System.Text.RegularExpressions.Regex.Replace(text, "<[^>]*>", string.Empty);
        var ems = 0f;
        foreach (var ch in plain) ems += ch < 0x80 ? 0.55f : 1f;
        return ems;
    }

    // screen-face.svg の写し（座標は 1600×900 の 0.64 倍）。格子は字の上
    private static void BuildScreen(VisualElement root, string company)
    {
        const float k = 0.64f;
        var wash = new VisualElement { pickingMode = PickingMode.Ignore };
        Fill(wash, 1024f, 576f);
        wash.generateVisualContent += ctx =>
        {
            var p = ctx.painter2D;
            Shape(p, Hex("#c46a5e"), new Vector2(0, 0), new Vector2(1600, 0), new Vector2(1600, 175), new Vector2(1170, 430), new Vector2(740, 791), new Vector2(0, 900));
            Shape(p, Hex("#ce8470"), new Vector2(0, 785), new Vector2(700, 860), new Vector2(1295, 660), new Vector2(1600, 180), new Vector2(1600, 900), new Vector2(0, 900));
            Shape(p, new Color(0.663f, 0.275f, 0.278f, 0.65f), new Vector2(1600, 0), new Vector2(1360, 0), new Vector2(1190, 477), new Vector2(970, 631), new Vector2(1470, 300), new Vector2(1600, 228));
            Shape(p, Cream, new Vector2(465, 201), new Vector2(1180, 201), new Vector2(1125, 304), new Vector2(410, 304));
            void Shape(Painter2D painter, Color color, params Vector2[] points)
            {
                painter.fillColor = color;
                painter.BeginPath();
                painter.MoveTo(points[0] * k);
                for (var i = 1; i < points.Length; i++) painter.LineTo(points[i] * k);
                painter.ClosePath();
                painter.Fill();
            }
        };
        root.Add(wash);
        root.Add(Logo(55f * k, 40f * k, 120f * k, Cream));
        // 取引所名は印の右に置く（右上は記念撮影の構図で式典の「スキップ」の釦に隠れた・20261208-e75ac1d7 の k9）
        root.Add(At(Label(Exchange, 38f * k, Cream, false), 55f * k + 120f * k + 16f, 82f * k, 400f, TextAnchor.MiddleLeft));
        // 字の枠は斜めの帯の内側（上の辺 465〜1180・下の辺 410〜1125 の重なる 480〜1110）。外形いっぱいだと縮めた長い訳の両端が帯の外に出た
        root.Add(At(Label(L.T("祝 上 場"), 58f * k, Vermilion, true), 480f * k, 201f * k, 630f * k, TextAnchor.MiddleCenter, 103f * k));
        root.Add(At(Label(company, 92f * k, Cream, true), 0f, 400f * k, 1024f, TextAnchor.MiddleCenter, 120f * k));
        var rule = new VisualElement { pickingMode = PickingMode.Ignore };
        Place(rule, 550f * k, 556f * k, 500f * k, 2f);
        rule.style.backgroundColor = Hex("#e0a68d");
        root.Add(rule);
        // 期の字は出さない（上場は 16 期の後の結末の場面で、Core に上場の期が無い・判断の紙 fed6d009 の案 A）
        root.Add(At(Label(L.T("株式上場記念"), 42f * k, Cream, false), 0f, 600f * k, 1024f, TextAnchor.MiddleCenter, 70f * k));
        var grid = new VisualElement { pickingMode = PickingMode.Ignore };
        Fill(grid, 1024f, 576f);
        grid.generateVisualContent += ctx =>
        {
            var p = ctx.painter2D;
            p.strokeColor = new Color(0.333f, 0.235f, 0.224f, 0.65f);
            p.lineWidth = 2f;
            foreach (var x in new[] { 256f, 512f, 768f }) Line(p, new Vector2(x, 0), new Vector2(x, 576));
            foreach (var y in new[] { 144f, 288f, 432f }) Line(p, new Vector2(0, y), new Vector2(1024, y));
        };
        root.Add(grid);
    }

    // backdrop-tile.svg の写し（400×400 を 512×512 に）。2×2 の市松で、色の入れ替わる升に印と取引所名
    private static void BuildBackdrop(VisualElement root)
    {
        for (var row = 0; row < 2; row++)
        for (var col = 0; col < 2; col++)
        {
            var red = (row + col) % 2 == 1;
            var cell = new VisualElement { pickingMode = PickingMode.Ignore };
            Place(cell, col * 256f, row * 256f, 256f, 256f);
            cell.style.backgroundColor = red ? Vermilion : Cream;
            var ink = red ? Cream : Vermilion;
            cell.Add(Logo(82f, 35f, 92f, ink));
            // 升の左右に余白を残す（市松は繰り返すので、升いっぱいの字は隣の升の字と継ぎ目でつながる）。長い訳（ポーランド語など）は 2 行まで折り返す
            var name = Label(Exchange, 23f, ink, false);
            name.style.whiteSpace = WhiteSpace.Normal;
            cell.Add(At(name, 12f, 140f, 232f, TextAnchor.MiddleCenter, 60f));
            root.Add(cell);
        }
    }

    private static void BuildPodium(VisualElement root)
    {
        root.Add(Logo(206f, 16f, 100f, Ink));
        root.Add(At(Label(Exchange, 40f, Ink, true), 0f, 124f, 512f, TextAnchor.MiddleCenter, 52f));
    }

    // 取引所の端末の画面（NYSE のブースの写真 ref2/03〜05: 青地に折れ線と銘柄ごとの横棒）。上の帯に取引所名
    private static void BuildBooth(VisualElement root)
    {
        var band = new VisualElement { pickingMode = PickingMode.Ignore };
        Place(band, 0f, 0f, 512f, 44f);
        band.style.backgroundColor = Hex("#0e2848");
        root.Add(band);
        root.Add(At(Label(Exchange, 24f, Cream, true), 16f, 6f, 480f, TextAnchor.MiddleLeft, 32f));
        var chart = new VisualElement { pickingMode = PickingMode.Ignore };
        Fill(chart, 512f, 320f);
        chart.generateVisualContent += ctx =>
        {
            var p = ctx.painter2D;
            p.strokeColor = new Color(1f, 1f, 1f, 0.16f);
            p.lineWidth = 1.5f;
            foreach (var y in new[] { 104f, 164f, 224f, 284f }) Line(p, new Vector2(16f, y), new Vector2(300f, y));
            var line = new[] { 262f, 248f, 254f, 230f, 236f, 212f, 196f, 204f, 178f, 160f, 168f, 140f, 122f, 128f, 96f };
            p.strokeColor = Hex("#f2c14e");
            p.lineWidth = 4f;
            p.lineJoin = LineJoin.Round;
            p.BeginPath();
            for (var i = 0; i < line.Length; i++)
            {
                var at = new Vector2(16f + i * 284f / (line.Length - 1), line[i]);
                if (i == 0) p.MoveTo(at); else p.LineTo(at);
            }
            p.Stroke();
            var bars = new[] { 0.82f, 0.55f, 0.68f, 0.34f, 0.74f, 0.47f };
            for (var i = 0; i < bars.Length; i++)
            {
                var y = 70f + i * 40f;
                p.fillColor = new Color(1f, 1f, 1f, 0.12f);
                Rect(p, 324f, y, 172f, 22f);
                p.fillColor = i % 3 == 1 ? Hex("#e0685c") : Hex("#5cc48a");
                Rect(p, 324f, y, 172f * bars[i], 22f);
            }
        };
        root.Add(chart);
    }

    private static void Rect(Painter2D p, float x, float y, float w, float h)
    {
        p.BeginPath();
        p.MoveTo(new Vector2(x, y));
        p.LineTo(new Vector2(x + w, y));
        p.LineTo(new Vector2(x + w, y + h));
        p.LineTo(new Vector2(x, y + h));
        p.ClosePath();
        p.Fill();
    }

    // logo.svg（途切れた円・菱形・中心の小円）を size の正方形に描く。座標は 400 の枠から縮める
    private static VisualElement Logo(float left, float top, float size, Color color)
    {
        var mark = new VisualElement { pickingMode = PickingMode.Ignore };
        Place(mark, left, top, size, size);
        mark.generateVisualContent += ctx =>
        {
            var s = size / 400f;
            var p = ctx.painter2D;
            p.strokeColor = color;
            p.lineWidth = Mathf.Max(1.5f, 11f * s);
            p.lineJoin = LineJoin.Round;
            p.lineCap = LineCap.Butt;
            var c = new Vector2(200f, 200f) * s;
            p.BeginPath();
            p.Arc(c, 138f * s, -90f, 0f);
            p.Stroke();
            p.BeginPath();
            p.Arc(c, 138f * s, 90f, 180f);
            p.Stroke();
            p.BeginPath();
            p.MoveTo(new Vector2(200f, 106f) * s);
            p.LineTo(new Vector2(294f, 200f) * s);
            p.LineTo(new Vector2(200f, 294f) * s);
            p.LineTo(new Vector2(106f, 200f) * s);
            p.ClosePath();
            p.Stroke();
            p.BeginPath();
            p.Arc(c, 29f * s, 0f, 360f);
            p.Stroke();
        };
        return mark;
    }

    private static void Line(Painter2D p, Vector2 a, Vector2 b)
    {
        p.BeginPath();
        p.MoveTo(a);
        p.LineTo(b);
        p.Stroke();
    }

    private static Label Label(string text, float size, Color color, bool bold)
    {
        var label = new Label(text) { pickingMode = PickingMode.Ignore };
        label.style.fontSize = size;
        label.style.color = color;
        label.style.unityFontStyleAndWeight = bold ? FontStyle.Bold : FontStyle.Normal;
        label.style.marginLeft = label.style.marginRight = label.style.marginTop = label.style.marginBottom = 0f;
        label.style.paddingLeft = label.style.paddingRight = label.style.paddingTop = label.style.paddingBottom = 0f;
        label.style.whiteSpace = WhiteSpace.NoWrap;
        return label;
    }

    private static Label At(Label label, float left, float top, float width, TextAnchor anchor, float height = -1f)
    {
        Place(label, left, top, width, height > 0f ? height : label.style.fontSize.value.value * 1.4f);
        label.style.unityTextAlign = anchor;
        return label;
    }

    private static void Place(VisualElement element, float left, float top, float width, float height)
    {
        element.style.position = Position.Absolute;
        element.style.left = left;
        element.style.top = top;
        element.style.width = width;
        element.style.height = height;
    }

    private static void Fill(VisualElement element, float width, float height) => Place(element, 0f, 0f, width, height);

    private static Color Hex(string hex) => MeetingRoomBuilder.Hex(hex);

    public void Dispose()
    {
        foreach (var (holder, document, settings) in _panels)
        {
            Owned.Remove(document);
            if (settings != null) settings.targetTexture = null;
            MeetingRoomBuilder.Kill(holder);
            MeetingRoomBuilder.Kill(settings);
        }
        _panels.Clear();
        foreach (var rt in new[] { Ticker, Screen, Backdrop, Podium, Booth })
        {
            if (rt == null) continue;
            rt.Release();
            MeetingRoomBuilder.Kill(rt);
        }
        Ticker = Screen = Backdrop = Podium = Booth = null;
        Ok = false;
    }
}
