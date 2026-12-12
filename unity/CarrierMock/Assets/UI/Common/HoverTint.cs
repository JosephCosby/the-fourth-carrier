using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

// 全画面のボタンでマウスを載せたときの色の変化をそろえる（画面ごとに有ったり無かったりした・2026-10-12 ユーザー指摘）。
// USS は画面ごとに別で、明るさを一律に変える指定（filter 等）も無いので、根元でイベントを受けて色を変える。
public static class HoverTint
{
    private const float Darken = 0.86f;
    // 地の無いボタンに重ねる色。Tokens.uss の .paint-hover の役を UiRole で読む
    private static Color LightOverlay;
    private static Color DarkOverlay;
    private static readonly Dictionary<Button, Color> Original = new Dictionary<Button, Color>();

    public static void Attach(VisualElement root)
    {
        if (!root.ClassListContains("paint-hover"))
        {
            root.AddToClassList("paint-hover");
            UiRole.Watch(root, "--paint-hover-light", c => LightOverlay = c);
            UiRole.Watch(root, "--paint-hover-dark", c => DarkOverlay = c);
        }
        // 同じメソッドの登録は UI Toolkit が重ねないので、Build が何度呼ばれても 1 回分になる
        root.RegisterCallback<PointerOverEvent>(OnOver, TrickleDown.TrickleDown);
        root.RegisterCallback<PointerOutEvent>(OnOut, TrickleDown.TrickleDown);
    }

    private static Button ButtonOf(IEventHandler target)
    {
        var element = target as VisualElement;
        return element as Button ?? element?.GetFirstAncestorOfType<Button>();
    }

    private static void OnOver(PointerOverEvent e)
    {
        var button = ButtonOf(e.target);
        if (button == null || !button.enabledInHierarchy) return;
        if (button.ClassListContains("uss-hover")) return;
        // 自分で色を付けていない間だけ元の色を読み直す（付けた色を元として読むと暗くなり続ける）
        if (button.style.backgroundColor.keyword == StyleKeyword.Null || !Original.ContainsKey(button))
            Original[button] = button.resolvedStyle.backgroundColor;
        var bg = Original[button];
        Color hover;
        if (bg.a < 0.05f)
        {
            var text = button.resolvedStyle.color;
            hover = (text.r + text.g + text.b) / 3f > 0.6f ? LightOverlay : DarkOverlay;
        }
        else
        {
            hover = new Color(bg.r * Darken, bg.g * Darken, bg.b * Darken, bg.a);
        }
        button.style.backgroundColor = hover;
        button.style.unityBackgroundImageTintColor = new Color(Darken, Darken, Darken, 1f);
        if (button.ClassListContains(ClickablePortrait.RootClass))
            button.style.translate = new Translate(0f, -4f);
    }

    private static void OnOut(PointerOutEvent e)
    {
        var button = ButtonOf(e.target);
        if (button == null) return;
        button.style.backgroundColor = StyleKeyword.Null;
        button.style.unityBackgroundImageTintColor = StyleKeyword.Null;
        if (button.ClassListContains(ClickablePortrait.RootClass))
            button.style.translate = StyleKeyword.Null;
    }
}
