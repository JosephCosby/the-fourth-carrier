using System;
using UnityEngine;
using UnityEngine.UIElements;

// C# で塗る色（Painter2D・幕など）を役の名前で USS から引く。
// :root の --役 は要素の customStyle に入らないので、要素の規則で `--名: var(--役)` と宣言して読む（20261123-9700ab78）。
public static class UiRole
{
    public static void Watch(VisualElement element, string property, Action<Color> set)
    {
        var prop = new CustomStyleProperty<Color>(property);
        element.RegisterCallback<CustomStyleResolvedEvent>(e =>
        {
            if (e.customStyle.TryGetValue(prop, out var color)) set(color);
        });
    }
}
