using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using UnityEngine;
using UnityEngine.UIElements;

public sealed class PressAudit : MonoBehaviour
{
    private const float IntervalSeconds = 0.5f;
    private readonly HashSet<string> _reported = new HashSet<string>();
    private float _nextScanAt;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void StartWhenRequested()
    {
        if (!Requested()) return;

        var host = new GameObject("PressAudit");
        DontDestroyOnLoad(host);
        host.AddComponent<PressAudit>();
    }

    private static bool Requested() => LaunchOptions.Has("audit=press");

    private void Update()
    {
        if (Time.unscaledTime < _nextScanAt) return;
        _nextScanAt = Time.unscaledTime + IntervalSeconds;

        foreach (var document in FindObjectsByType<UIDocument>(FindObjectsSortMode.None))
        {
            var root = document.rootVisualElement;
            if (root?.panel == null) continue;
            Scan(document, root, root.panel.visualTree.worldBound);
        }
    }

    private void Scan(UIDocument document, VisualElement element, Rect screen)
    {
        if (element is Button button && IsVisible(button, screen)) Log(document, button);

        for (var index = 0; index < element.hierarchy.childCount; index++)
        {
            Scan(document, element.hierarchy[index], screen);
        }
    }

    private static bool IsVisible(VisualElement element, Rect screen)
    {
        for (var current = element; current != null; current = current.parent)
        {
            var style = current.resolvedStyle;
            if (style.display == DisplayStyle.None || style.visibility != Visibility.Visible || style.opacity <= 0f)
                return false;
        }

        var rect = element.worldBound;
        return rect.width > 0f && rect.height > 0f && rect.Overlaps(screen);
    }

    private void Log(UIDocument document, Button button)
    {
        var rect = button.worldBound;
        var rectText = RectText(rect);
        var screen = ScreenName(document, button);
        var key = screen + "\n" + button.name + "\n" + rectText;
        if (!_reported.Add(key)) return;

        var style = button.resolvedStyle;
        Debug.Log(
            "PRESSAUDIT" +
            " screen64=" + Encode(screen) +
            " name64=" + Encode(button.name) +
            " class64=" + Encode(string.Join(" ", button.GetClasses())) +
            " text64=" + Encode(ButtonText(button)) +
            " rect=" + rectText +
            " top=" + Edge(style.borderTopWidth, style.borderTopColor) +
            " left=" + Edge(style.borderLeftWidth, style.borderLeftColor) +
            " right=" + Edge(style.borderRightWidth, style.borderRightColor) +
            " bottom=" + Edge(style.borderBottomWidth, style.borderBottomColor) +
            " bg=" + ColorText(style.backgroundColor));
    }

    private static string ScreenName(UIDocument document, VisualElement element)
    {
        var ancestors = new List<VisualElement>();
        for (var current = element; current != null; current = current.parent)
            ancestors.Add(current);

        for (var index = ancestors.Count - 1; index >= 0; index--)
        {
            foreach (var className in ancestors[index].GetClasses())
            {
                if (className.StartsWith("unity-", StringComparison.Ordinal)) continue;
                var separator = className.IndexOf("__", StringComparison.Ordinal);
                if (separator > 0) return className.Substring(0, separator + 2);
            }
        }

        return document.gameObject.name;
    }

    private static string Encode(string value)
    {
        return Convert.ToBase64String(Encoding.UTF8.GetBytes(value ?? string.Empty));
    }

    private static string ButtonText(Button button)
    {
        if (!string.IsNullOrEmpty(button.text)) return button.text;

        var text = new StringBuilder();
        AppendChildText(button, text);
        return text.ToString();
    }

    private static void AppendChildText(VisualElement element, StringBuilder text)
    {
        for (var index = 0; index < element.hierarchy.childCount; index++)
        {
            var child = element.hierarchy[index];
            if (child is TextElement textElement && !string.IsNullOrEmpty(textElement.text))
            {
                if (text.Length > 0) text.Append(' ');
                text.Append(textElement.text);
            }
            AppendChildText(child, text);
        }
    }

    private static string RectText(Rect rect)
    {
        return Number(rect.x) + "," + Number(rect.y) + "," + Number(rect.width) + "," + Number(rect.height);
    }

    private static string Edge(float width, Color color)
    {
        return Number(width) + ":" + ColorText(color);
    }

    private static string Number(float value)
    {
        return value.ToString("0.###", CultureInfo.InvariantCulture);
    }

    private static string ColorText(Color color)
    {
        return "#" + Channel(color.r) + Channel(color.g) + Channel(color.b);
    }

    private static string Channel(float value)
    {
        return Mathf.Clamp(Mathf.RoundToInt(value * 255f), 0, 255).ToString("X2", CultureInfo.InvariantCulture);
    }
}
