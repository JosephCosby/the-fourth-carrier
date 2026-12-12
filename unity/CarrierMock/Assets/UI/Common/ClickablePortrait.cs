using System;
using UnityEngine.UIElements;

public static class ClickablePortrait
{
    public const string RootClass = "clickable-portrait";

    public static Button Create(string name, Action action, string classNames, VisualElement face)
    {
        var portrait = new Button(action);
        portrait.AddToClassList(RootClass);
        AddClasses(portrait, classNames);

        if (face != null)
        {
            face.pickingMode = PickingMode.Ignore;
            portrait.Add(face);
        }

        var nameplate = new Label(name);
        nameplate.AddToClassList("clickable-portrait__nameplate");
        nameplate.pickingMode = PickingMode.Ignore;
        portrait.Add(nameplate);

        var bubble = new VisualElement();
        bubble.AddToClassList("clickable-portrait__bubble");
        bubble.pickingMode = PickingMode.Ignore;
        var tail = new VisualElement();
        tail.AddToClassList("clickable-portrait__bubble-tail");
        tail.pickingMode = PickingMode.Ignore;
        bubble.Add(tail);
        portrait.Add(bubble);
        return portrait;
    }

    private static void AddClasses(VisualElement element, string classNames)
    {
        foreach (var className in classNames.Split(' '))
            if (!string.IsNullOrEmpty(className)) element.AddToClassList(className);
    }
}
