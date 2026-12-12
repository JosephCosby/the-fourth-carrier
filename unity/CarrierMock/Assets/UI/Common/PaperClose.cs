using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

public static class PaperClose
{
    // null は Esc を受けない紙（一番上なら Esc は何もせず、下の紙にも届かせない）
    private static readonly Dictionary<VisualElement, Action> Attached = new();

    public static Button Create(Action onClose, bool shiftLeft = false, bool escape = true)
    {
        var button = Track(c => new HitButton(c) { text = "×" }, onClose, escape);
        button.AddToClassList("paper-close");
        if (shiftLeft) button.AddToClassList("paper-close--left-24");
        var sheet = Resources.Load<StyleSheet>("Common/PaperClose");
        if (sheet == null) Debug.LogWarning("PaperClose: PaperClose.uss could not be loaded from Resources.");
        else button.styleSheets.Add(sheet);
        return button;
    }

    // 押せる範囲の最小の辺（px）。見た目の丸（24〜28px）と配置は変えず、当たり判定だけを中心から広げる（ur87 の指摘 hq 15・タスク 20261114-3850078c の k6）
    public const float MinHitSize = 44f;

    // 見た目の大きさのまま、ContainsPoint（UI Toolkit が押した点の判定に使う）だけを MinHitSize 四方に広げた ×
    public sealed class HitButton : Button
    {
        public HitButton(Action clickEvent) : base(clickEvent) { }

        public override bool ContainsPoint(Vector2 localPoint)
        {
            var size = layout.size;
            if (float.IsNaN(size.x) || float.IsNaN(size.y)) return base.ContainsPoint(localPoint);
            return HitContains(size, localPoint);
        }
    }

    // 大きさ size の × の局所座標 p が、中心を揃えて MinHitSize 四方（size の方が大きければ size）に入るか
    public static bool HitContains(Vector2 size, Vector2 p)
    {
        var padX = Mathf.Max(0f, (MinHitSize - size.x) / 2f);
        var padY = Mathf.Max(0f, (MinHitSize - size.y) / 2f);
        return p.x >= -padX && p.x <= size.x + padX && p.y >= -padY && p.y <= size.y + padY;
    }

    // Esc を × と同じ動きにするため、ボタンに渡すのと同じ onClose を登録する
    public static Button Track(Func<Action, Button> make, Action onClose, bool escape = true)
    {
        // 子孫の × が DetachFromPanelEvent を受けなくても登録が残らないように、外れた登録を捨てる
        var stale = new List<VisualElement>();
        foreach (var key in Attached.Keys) if (key.panel == null) stale.Add(key);
        foreach (var key in stale) Attached.Remove(key);

        var button = make(onClose);
        // 閉じる音は汎用の閉じる音（Sfx の sfx-close）。紙をめくる画面の × は MarkSheet で紙の束の音にする
        button.AddToClassList(Sfx.CloseClass);
        var action = escape ? onClose : null;
        button.RegisterCallback<AttachToPanelEvent>(_ => Attached[button] = action);
        button.RegisterCallback<DetachFromPanelEvent>(_ => Attached.Remove(button));
        return button;
    }

    // 紙をめくる画面（稟議・回覧・取締役会の資料）の ×。閉じる音を紙の束を置く音にする（タスク 20261118-25889b09）
    public static Button MarkSheet(Button button)
    {
        button.AddToClassList(Sfx.SheetCloseClass);
        return button;
    }

    // 一番上は描画の順（前順）で最後に見えている ×。登録の順だと、作り直された × が下の紙を先に閉じうる
    // 上に重なる場所の下の紙は見えないので閉じない（ui-policy.md「全画面の型」1・層 1〜2）。前提: root の直下は場所か幕だけ（× の無い物を直下に足すと、Esc は何もしなくなる）
    public static void CloseTop(VisualElement root)
    {
        VisualElement place = null;
        for (var index = root.childCount - 1; index >= 0 && place == null; index--)
            if (Shown(root[index])) place = root[index];
        if (place == null) return;
        var found = false;
        Action top = null;
        Visit(place, element =>
        {
            if (!Attached.TryGetValue(element, out var action) || !Shown(element)) return;
            found = true;
            top = action;
        });
        if (found) top?.Invoke();
    }

    private static void Visit(VisualElement element, Action<VisualElement> visit)
    {
        visit(element);
        foreach (var child in element.Children()) Visit(child, visit);
    }

    private static bool Shown(VisualElement element)
    {
        if (element.panel == null || !element.visible || !element.enabledInHierarchy) return false;
        for (var e = element; e != null; e = e.parent)
            if (e.resolvedStyle.display == DisplayStyle.None) return false;
        return true;
    }
}
