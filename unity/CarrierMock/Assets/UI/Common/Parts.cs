using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;
using UnityEngine.UIElements.Experimental;

// 画面の部品の共通の作り手。見た目（角丸・枠・色・余白）は Resources/Common/Parts.uss にだけ書き、値の正本は docs/ui/tokens.md。
// 幕は Scrim・× と Esc は PaperClose をそのまま使う（作り直さない）。根拠: ui-policy.md 原則 1・3 と「全画面の型」1
public static class Parts
{
    public enum Kind { Primary, Secondary, Other }
    public enum State { Normal, Hover, Pressed, Selected, Disabled, Attention }
    public enum TagTone { Plain, Gold, Vermilion, Green }

    private static readonly string[] StateClasses = { "is-hover", "is-pressed", "is-selected", "is-disabled", "is-attention" };

    public enum WindowWidth { Standard, Narrow }
    public enum ScrimSpan { BetweenBands, Full }

    public static void AttachStyle(VisualElement element)
    {
        AttachTokens(element);
        element.AddToClassList("parts");
    }

    // 変数（色・角丸など）だけを使う画面用。要素に parts の字の既定（書体・色・大きさ）までは入れない
    public static void AttachTokens(VisualElement element)
    {
        var sheet = Resources.Load<StyleSheet>("Common/Parts");
        if (sheet == null) Debug.LogWarning("Parts: Parts.uss could not be loaded from Resources.");
        else if (!element.styleSheets.Contains(sheet)) element.styleSheets.Add(sheet);
    }

    // 窓（層 2）。overlay は Scrim の土台で、span が BetweenBands なら上下の帯の間だけ・Full なら画面全体を覆う。幕を押す・× を押す・Esc は onClose。body に中身を足す。寸法は USS のクラスだけで決める
    public sealed class Window
    {
        public VisualElement Overlay;
        public VisualElement Panel;
        public VisualElement Body;
    }

    public static Window MakeWindow(string title, Action onClose, WindowWidth width = WindowWidth.Standard, ScrimSpan span = ScrimSpan.BetweenBands)
    {
        var overlay = new VisualElement();
        AttachStyle(overlay);
        overlay.AddToClassList("parts-window__overlay");
        overlay.AddToClassList(span == ScrimSpan.Full ? "parts-window__overlay--full" : "parts-window__overlay--bands");
        Scrim.Apply(overlay, onClose);

        var panel = new VisualElement();
        panel.AddToClassList("parts-window");
        panel.AddToClassList(width == WindowWidth.Narrow ? "parts-window--narrow" : "parts-window--standard");
        overlay.Add(panel);

        panel.Add(Text(title, "parts-window__heading"));
        var body = new VisualElement();
        body.AddToClassList("parts-window__body");
        panel.Add(body);
        panel.Add(PaperClose.Create(onClose));
        return new Window { Overlay = overlay, Panel = panel, Body = body };
    }

    public static VisualElement MakePaper(bool onDesk = false)
    {
        var paper = Box("parts-paper");
        if (onDesk) paper.AddToClassList("parts-paper--desk");
        return paper;
    }

    public static Label MakeTag(string text, TagTone tone = TagTone.Plain)
    {
        var tag = new Label(text);
        tag.pickingMode = PickingMode.Ignore;
        tag.AddToClassList("parts-tag");
        if (tone != TagTone.Plain) tag.AddToClassList("parts-tag--" + tone.ToString().ToLowerInvariant());
        return tag;
    }

    // 知らせの印（丸の中の数字・Parts.uss の .parts-count-badge）。count が 0 以下なら印を作らず null を返す。位置は呼び手が置く（字の札にしない・ui-policy 型 9）
    public static Label MakeCountBadge(int count)
    {
        if (count <= 0) return null;
        var badge = new Label(count.ToString());
        badge.pickingMode = PickingMode.Ignore;
        AttachTokens(badge);
        badge.AddToClassList("parts-count-badge");
        return badge;
    }

    // 3D の部屋の札の字（太字の Noto Sans JP・12px）の寸法。字の幅は字の数から求める。
    // 全角は実測（「藤田 由美子」65.6px・「望月 祐介」54.0px・12px）に余裕を足した 1.15em。行の高さは実測の字の高さ（12px で 18px・10px で 15.4px）が収まる 1.7em。
    // ずれたら NameCardCheck の「字が札の内側」が NG になる。
    private const float NameFontSize = 12f;
    // 全画面の字の最小は 12px（349209c1）。長い名は縮めず、札の幅を広げる（NameFit が幅を返す）
    private const float NameMinFontSize = 12f;
    private const float NameKanjiEm = 1.15f;
    private const float NameSpaceEm = 0.33f;
    // 0.6 ではトルコ語の大文字の多い名（Harbinaz Alemdar）が札から 5px はみ出した（87635e2d の撮影 ov6）
    private const float NameOtherEm = 0.66f;
    private const float NameLineEm = 1.7f;
    private const float NamePadding = 4f;

    // 字の幅（px）。全角（漢字・仮名）は 1.15em、半角の空白は 0.33em、それ以外の半角は 0.6em
    public static float NameTextWidth(string text, float size)
    {
        var em = 0f;
        foreach (var ch in text) em += ch == ' ' ? NameSpaceEm : ch < 0x80 ? NameOtherEm : NameKanjiEm;
        return em * size;
    }

    // 字の大きさと札の地の幅。字が札の幅に入るまで字を 1px ずつ下げ（10px まで）、それでも入らなければ札の地を字の幅に広げる
    public static (float Size, float Width) NameFit(string text, float cardWidth)
    {
        var size = NameFontSize;
        while (size > NameMinFontSize && NameTextWidth(text, size) + 2f * NamePadding > cardWidth) size -= 1f;
        return (size, Math.Max(cardWidth, NameTextWidth(text, size) + 2f * NamePadding));
    }

    // 3D の部屋の札の上の名前（SeatCardRects の矩形の中央）と札の地。札の地は字と同じ組で 2D に出す（3D の札の板は WebGL の実行版で奥の席が出ない）。
    // 札の地は矩形より小さくならず、字が入らないときは両側に広がる（字の大きさは変えない）。名前は遊ぶたびに変わるので絵に焼かず、ここで重ねる（AGENTS.md「ゲームの中身はシードで作る」）。空の名前は出さない。
    // withPaper が偽なら札の地を置かない（検査の負の確かめ）
    // 判子を押す動き（回覧の既読と本社の承認で同じ・ユーザー「既読はさ、はんこ押印の演出だよね。承認もそうしてほしい。」20261113-3e7049ee）。
    // 少し上から傾いて落ち（StampFall）、押した後に小さく揺れる（StampShake）。終わったら ClearStampMotion で常の姿に戻す
    public const int StampFallMilliseconds = 110;
    public const int StampShakeMilliseconds = 90;

    public static ValueAnimation<float> StampFall(VisualElement stamp)
    {
        stamp.style.opacity = 0f;
        stamp.style.translate = new Translate(0f, -8f);
        stamp.style.rotate = new Rotate(-7f);
        return stamp.experimental.animation.Start(0f, 1f, StampFallMilliseconds, (element, t) =>
        {
            element.style.opacity = t;
            element.style.translate = new Translate(0f, -8f * (1f - t));
            element.style.rotate = new Rotate(-7f * (1f - t));
        });
    }

    // 揺れは判が紙に当たった瞬間なので、判の音もここで鳴らす（回覧の既読・決裁の印で同じ）
    public static ValueAnimation<float> StampShake(VisualElement stamp)
    {
        Sfx.Play(Sfx.Cue.Stamp);
        return stamp.experimental.animation.Start(0f, 1f, StampShakeMilliseconds, (element, t) =>
            element.style.translate = new Translate(Mathf.Sin(t * Mathf.PI * 4f) * 2f, 0f));
    }

    // 決裁の押印の手応え（桜井さんの動画 #003・#103: ヒットストップと、受けた側を大きく揺らして大→小に収める）。落ちた瞬間に音を鳴らして StampHoldMilliseconds 止め、
    // そのあと判子と紙を揺らす（紙は StampPaperShakePx から 0 へ）。判子だけ 2px 揺れて手応えが弱かった（20261208-e75ac1d7 の s4）
    public const int StampHoldMilliseconds = 90;
    public const float StampPaperShakePx = 4f;

    public static ValueAnimation<float> StampImpact(VisualElement stamp, VisualElement paper)
    {
        Sfx.Play(Sfx.Cue.Stamp);
        stamp.style.scale = new Scale(new Vector3(1.06f, 1.06f, 1f));
        return stamp.experimental.animation.Start(0f, 1f, StampHoldMilliseconds + StampShakeMilliseconds * 2, (element, t) =>
        {
            var ms = t * (StampHoldMilliseconds + StampShakeMilliseconds * 2);
            if (ms < StampHoldMilliseconds) return;
            var u = (ms - StampHoldMilliseconds) / (StampShakeMilliseconds * 2f);
            var decay = 1f - u;
            element.style.scale = new Scale(new Vector3(1f + 0.06f * decay, 1f + 0.06f * decay, 1f));
            element.style.translate = new Translate(Mathf.Sin(u * Mathf.PI * 6f) * 2f * decay, 0f);
            if (paper != null) paper.style.translate = new Translate(Mathf.Sin(u * Mathf.PI * 6f) * StampPaperShakePx * decay, Mathf.Cos(u * Mathf.PI * 5f) * StampPaperShakePx * 0.5f * decay);
        });
    }

    public static void ClearPaperMotion(VisualElement paper)
    {
        if (paper != null) paper.style.translate = StyleKeyword.Null;
    }

    public static void ClearStampMotion(VisualElement stamp)
    {
        if (stamp == null) return;
        stamp.style.opacity = StyleKeyword.Null;
        stamp.style.translate = StyleKeyword.Null;
        stamp.style.rotate = StyleKeyword.Null;
        stamp.style.scale = StyleKeyword.Null;
    }

    public static List<VisualElement> RoomNameTags(IEnumerable<(string Name, Rect Spot)> cards, Func<string, string> nameOf, bool withPaper = true)
    {
        var tags = new List<VisualElement>();
        var placed = new List<Rect>();
        foreach (var (key, spot) in cards)
        {
            var text = nameOf(key);
            if (string.IsNullOrEmpty(text)) continue;
            var (size, width) = NameFit(text, spot.width);
            var textWidth = NameTextWidth(text, size);
            var height = Math.Max(spot.height, size * NameLineEm);
            // 広がった札が隣の札に重なるときは、上下の近い側へ 1px 空けてずらす（ur77 の会議で奥の 2 枚の縁が重なった・8d0cd91d k4）
            var rect = new Rect(spot.center.x - width / 2f, spot.center.y - height / 2f, width, height);
            // ずらした先がほかの札に重なり直すことがあるので、重ならなくなるまで見直す（札は 6 枚まで・回数は札の数で打ち切る）
            for (var pass = 0; pass <= placed.Count; pass++)
            {
                var moved = false;
                foreach (var other in placed)
                    if (rect.Overlaps(other))
                    {
                        rect.y = rect.center.y >= other.center.y ? other.yMax + 1f : other.y - height - 1f;
                        moved = true;
                    }
                if (!moved) break;
            }
            placed.Add(rect);
            var tag = new VisualElement();
            AttachTokens(tag);
            tag.pickingMode = PickingMode.Ignore;
            tag.AddToClassList("parts-room-name-box");
            tag.AddToClassList("parts-room-name-paper");
            tag.style.left = rect.x;
            tag.style.top = rect.y;
            tag.style.width = width;
            tag.style.height = height;
            // 札の地は絵（字の無い 1 枚）。名前は実行中に重ねるので、絵そのものは Resources から読む
            if (withPaper) tag.style.backgroundImage = new StyleBackground(RoomPaper());
            var label = new Label(text);
            label.pickingMode = PickingMode.Ignore;
            label.AddToClassList("parts-room-name");
            if (size != NameFontSize) label.style.fontSize = size;
            label.style.width = textWidth;
            label.style.height = height;
            tag.Add(label);
            tags.Add(tag);
        }
        return tags;
    }

    private static Texture2D _roomPaper;

    // 札の地の絵（Resources/Room3D/name-card.png.bytes）。実行中に 1 回だけ読む
    private static Texture2D RoomPaper()
    {
        if (_roomPaper != null) return _roomPaper;
        var asset = Resources.Load<TextAsset>("Room3D/name-card.png");
        if (asset == null) throw new InvalidOperationException("Resources に無い: Room3D/name-card.png");
        _roomPaper = new Texture2D(2, 2, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
        _roomPaper.LoadImage(asset.bytes);
        return _roomPaper;
    }

    public static Button MakeButton(string text, Action onClick, Kind kind = Kind.Secondary)
    {
        var button = new Button(onClick) { text = text };
        button.AddToClassList("parts-button");
        if (kind == Kind.Primary) button.AddToClassList("parts-button--primary");
        else if (kind == Kind.Other) button.AddToClassList("parts-button--other");
        return button;
    }

    // 選ぶ札の 1 行（稟議の紙の候補など）。1 つの選択肢を head（名前の行）と detail（内訳の行）の 2 行で 1 枚の枠に見せ、どちらの行を押しても選べる。
    // 選んでいる行は selected（塗った札・押しても何もしない）。根拠: 人の報告 20261202-d3037c8f（小さな丸と字だけの行では選べると気づかない）
    // trailing は行の右端にそろえて置く字（候補ごとの点など。縦に並べて比べられるように）
    public static Button MakeCandidateRow(string text, Action onClick, bool head, bool selected, string trailing = null)
    {
        var button = new Button(selected ? null : onClick) { text = text };
        button.AddToClassList("parts-candidate");
        button.AddToClassList(head ? "parts-candidate--head" : "parts-candidate--detail");
        if (selected) button.AddToClassList("parts-candidate--selected");
        if (!string.IsNullOrEmpty(trailing))
        {
            var right = new Label(trailing) { pickingMode = PickingMode.Ignore };
            right.AddToClassList("parts-candidate__trailing");
            button.Add(right);
        }
        return button;
    }

    // 会話の答えのボタン。back が false は話を先へ進める答え（▶・白地に深緑の縁）、true は前の一覧へ戻るだけの物（◀・生成りの地に濃い罫線の縁。案の ↩ は同梱の書体に無く □ になった）。
    // 戻る系を答えの列と見た目・置き場で分ける（秘書を呼ぶ・20261120-ab4411fc の版 10・11。根拠 docs/showcase/rationale.md「秘書を呼ぶ」）
    public static Button MakeChoice(string text, Action onClick, bool back = false)
    {
        var button = new Button(onClick) { text = (back ? "◀ " : "▶ ") + text };
        button.AddToClassList("parts-choice");
        button.AddToClassList(back ? "parts-choice--back" : "parts-choice--answer");
        return button;
    }

    // 話し手の向き: rightSide が false なら左の話し手（しっぽは左）
    public static VisualElement MakeBubble(string speaker, string text, bool rightSide = false)
    {
        var bubble = Box("parts-bubble " + (rightSide ? "parts-bubble--right" : "parts-bubble--left"));
        if (!string.IsNullOrEmpty(speaker))
            bubble.Add(Text(speaker, "parts__text parts__text--muted parts-bubble__speaker"));
        var body = Box("parts-bubble__body");
        body.Add(Box("parts-bubble__tail"));
        body.Add(Text(text, "parts__text"));
        bubble.Add(body);
        return bubble;
    }

    // タブ。選んだタブは is-selected。押すと選びを移して onSelect(番号) を呼ぶ
    public static VisualElement MakeTabs(IReadOnlyList<string> labels, int selected, Action<int> onSelect)
    {
        var tabs = Box("parts-tabs");
        var buttons = new List<Button>();
        for (var i = 0; i < labels.Count; i++)
        {
            var index = i;
            var tab = new Button { text = labels[i] };
            tab.AddToClassList("parts-tab");
            tab.clicked += () =>
            {
                for (var k = 0; k < buttons.Count; k++) SetState(buttons[k], k == index ? State.Selected : State.Normal);
                onSelect?.Invoke(index);
            };
            buttons.Add(tab);
            tabs.Add(tab);
        }
        if (selected >= 0 && selected < buttons.Count) SetState(buttons[selected], State.Selected);
        return tabs;
    }

    // 語と説明の組。row が false なら語の下に説明の行を縦に並べ、true なら語と説明を横に並べる。説明は lines の 1 つが 1 行（自動で折らない）。寸法は呼び手の USS で決める（根拠: docs/showcase/rationale.md の財務の説明の行）
    public static VisualElement MakeDefinition(string term, bool row, params string[] lines)
    {
        var definition = Box("parts-definition" + (row ? " parts-definition--row" : string.Empty));
        definition.Add(Text(term, "parts-definition__term"));
        var body = Box("parts-definition__body");
        foreach (var line in lines) body.Add(Text(line, "parts-definition__text"));
        definition.Add(body);
        return definition;
    }

    // 表の行。header は見出し行。unit が null なら単位の欄を出さない
    public static VisualElement MakeRow(string label, string value, string unit = null, bool header = false)
    {
        var row = Box("parts-row" + (header ? " parts-row--header" : string.Empty));
        row.Add(Text(label, "parts-row__label"));
        row.Add(Text(value, "parts-row__value"));
        if (unit != null) row.Add(Text(unit, "parts-row__unit"));
        return row;
    }

    // 状態の見た目を切り替える（Normal は全部外す）。Disabled のボタン・タブは押せなくもする。Hover・Pressed は見本の撮影用（実機は :hover・:active が効く）
    public static void SetState(VisualElement element, State state)
    {
        foreach (var name in StateClasses) element.RemoveFromClassList(name);
        element.SetEnabled(true);
        switch (state)
        {
            case State.Hover: element.AddToClassList("is-hover"); break;
            case State.Pressed: element.AddToClassList("is-pressed"); break;
            case State.Selected: element.AddToClassList("is-selected"); break;
            case State.Attention: element.AddToClassList("is-attention"); break;
            case State.Disabled:
                element.AddToClassList("is-disabled");
                if (element is Button) element.SetEnabled(false);
                break;
        }
    }

    private static Label Text(string value, string classNames)
    {
        var label = new Label(value);
        label.pickingMode = PickingMode.Ignore;
        AddClasses(label, classNames.Contains("parts__text") ? classNames : "parts__text " + classNames);
        return label;
    }

    private static VisualElement Box(string classNames)
    {
        var element = new VisualElement();
        AddClasses(element, classNames);
        return element;
    }

    private static void AddClasses(VisualElement element, string classNames)
    {
        foreach (var name in classNames.Split(' '))
            if (!string.IsNullOrEmpty(name)) element.AddToClassList(name);
    }
}
