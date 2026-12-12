using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

// 社長（あなた）が下の帯の左で、いまの状況と次にやることを一言で話す（bd KI-ufaik の A）。
// 押した直後に、印と「何が変わったか」の札を出す（同 B）。どちらも 960×540 基準の固定座標。
public static class President
{
    public const string Name = "社長 朝倉 透（あなた）";

    // 下の帯（高さ 48）の中に置く。幅 470・左上の位置は呼ぶ側が style.left/top で決める。顔は帯の上へ少しはみ出す
    public static VisualElement Line(string text)
    {
        var root = Abs(new VisualElement(), "pres");
        AddSheet(root);
        root.Add(Abs(new VisualElement(), "pres__face"));
        // 名前と一言は本社の秘書の箱（hq__table-secretary）と同じ組み方の、押せない紙の箱に入れる（rationale.md の秘書の箱の行・#37 スレッド 62aa2bc1 の A-07）
        root.Add(Abs(new VisualElement(), "pres__box"));
        root.Add(Abs(new Label(Name), "pres__name"));
        var line = Abs(new Label(text), "pres__line");
        line.name = "pres-line";
        root.Add(line);
        return root;
    }

    public static void SetLine(VisualElement line, string text)
    {
        var label = line.Q<Label>("pres-line");
        if (label == null) return;
        line.userData = text;
        label.text = text;
    }

    private const int SlipWidth = 556;

    // 書類の上に乗る札（中心 centerX, centerY）。外側は後ろを薄く暗くして残す。どこを押しても閉じる（マウスだけで遊ぶため・閉じるボタンも置く）。
    // next は「次に起きること」の 1 行。stamp が空なら判子を置かない（言葉の説明札）。
    public static void ShowResult(VisualElement host, string stamp, string title, IReadOnlyList<string> lines, Action onClose = null,
        string next = null, float centerX = 480f, float centerY = 270f, bool fitAboveFooter = false, bool escape = true,
        int maxLines = 4, float slipWidth = SlipWidth)
    {
        var veil = Abs(new VisualElement(), "slip-veil");
        AddSheet(veil);
        var hasStamp = !string.IsNullOrEmpty(stamp);
        var textX = hasStamp ? 164 : 24;
        var textW = slipWidth - (hasStamp ? 176 : 48);
        var titleW = slipWidth - (hasStamp ? 212 : 72);
        var count = Math.Min(lines.Count, maxLines);
        // 判子（下端 y166）の下から次の行を始める。字の下端がそれより上のときは字に合わせる
        var y = Math.Max(64 + 26 * count, hasStamp ? 172 : 0);
        var nextTop = y + 6;
        var nextHeight = fitAboveFooter ? 26 : 28;
        var closeGap = fitAboveFooter ? 6 : 12;
        var bottomPadding = fitAboveFooter ? 10 : 12;
        if (!string.IsNullOrEmpty(next)) y = nextTop + nextHeight;
        var closeTop = y + closeGap;
        var height = closeTop + 30 + bottomPadding;
        var left = centerX - slipWidth / 2f;
        var top = centerY - height / 2f;

        // 札の縁の外に紙色の板を 8px 張り、後ろの字が札の縁で半端に切れて見えないようにする
        // （呼ぶ側は板の縁が後ろの字の行の間に来るよう centerY を決める）
        var mat = Abs(new VisualElement(), "slip__mat");
        mat.style.left = left - 8;
        mat.style.top = top - 8;
        mat.style.width = slipWidth + 16;
        mat.style.height = height + 16;
        veil.Add(mat);
        var card = Abs(new VisualElement(), "slip");
        card.style.left = left;
        card.style.top = top;
        card.style.width = slipWidth;
        card.style.height = height;
        if (fitAboveFooter) card.AddToClassList("slip--footer-safe");
        veil.Add(card);
        if (hasStamp)
        {
            var seal = Abs(new Label(stamp), "slip__stamp");
            seal.style.rotate = new Rotate(-12);
            card.Add(seal);
        }
        var heading = Abs(new Label(title), "slip__title");
        heading.style.left = textX;
        heading.style.width = titleW;
        card.Add(heading);
        for (var i = 0; i < count; i++)
        {
            var row = Abs(new Label(lines[i]), "slip__line");
            row.style.left = textX;
            row.style.width = textW;
            row.style.top = 64 + 26 * i;
            card.Add(row);
        }
        if (!string.IsNullOrEmpty(next))
        {
            var band = Abs(new Label(next), "slip__next");
            band.style.top = nextTop;
            card.Add(band);
        }
        Action dismiss = () =>
        {
            veil.RemoveFromHierarchy();
            onClose?.Invoke();
        };
        var close = PaperClose.Create(dismiss, escape: escape);
        close.RegisterCallback<PointerDownEvent>(e => e.StopPropagation());
        card.Add(close);
        veil.RegisterCallback<PointerDownEvent>(_ => dismiss());
        veil.userData = dismiss;
        host.Add(veil);
    }

    // 印の札（会議の確定・職務報告の記録）。milliseconds の後に閉じ、押さなくても次へ進む。押して閉じた場合も close は 1 回だけ（根拠 docs/showcase/ui-policy.md 原則 5・設計 A-5）
    private const long StampWindowMilliseconds = 1200;
    public static void ShowStampWindow(VisualElement host, string stamp, string title, IReadOnlyList<string> lines, Action close, bool escape = true, long milliseconds = StampWindowMilliseconds)
    {
        ShowResult(host, stamp, title, lines, close, escape: escape);
        // 判子の絵が出る札は判子の音も出す（本社の決裁の判子は StampShake が鳴らす）
        if (!string.IsNullOrEmpty(stamp)) Sfx.Play(Sfx.Cue.Stamp);
        var veil = host[host.childCount - 1];
        veil.schedule.Execute(() =>
        {
            if (veil.parent == null) return;
            veil.RemoveFromHierarchy();
            close?.Invoke();
        }).StartingIn(milliseconds);
    }

    // 言葉の説明札。key は正式な業務の言葉（Terms.Explain の表の鍵）。見出しは表示の直前に Terms が置き換える
    public static void ShowTerm(VisualElement host, string key)
    {
        var lines = Terms.Explain(key);
        if (lines == null)
        {
            Debug.LogWarning("President: no explanation for term " + key);
            return;
        }
        ShowResult(host, null, L.F("{0}とは", L.T(key)), lines);
    }

    // 言葉の横に置く「？」。24px 以上の押せる大きさ。host は押した時点の札の置き場（画面の根）を返す
    public static Button HelpButton(string key, Func<VisualElement> host, int x, int y)
    {
        var button = Abs(new Button(() =>
        {
            var root = host();
            if (root != null) ShowTerm(root, key);
        }) { text = L.T("？") }, "help");
        button.AddToClassList("uss-hover");
        AddSheet(button);
        button.style.left = x;
        button.style.top = y;
        button.name = "help-" + key;
        // 押下が下の覆い（年度計画の読み物など）まで届いて閉じさせない
        button.RegisterCallback<PointerDownEvent>(e => e.StopPropagation());
        return button;
    }

    private static void AddSheet(VisualElement element)
    {
        var sheet = Resources.Load<StyleSheet>("Common/President");
        if (sheet == null) Debug.LogWarning("President: President.uss could not be loaded from Resources.");
        else element.styleSheets.Add(sheet);
    }

    private static T Abs<T>(T element, string className) where T : VisualElement
    {
        element.AddToClassList(className);
        return element;
    }
}
