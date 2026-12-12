using UnityEngine;
using UnityEngine.UIElements;

// 色は会社ごとの役（Tokens.uss の --rival-*。地図の占有の帯と同じ）を .paint-rival の規則から UiRole で読む
public sealed class RivalMark : VisualElement
{
    private readonly string _companyKey;
    private Color _color;

    public RivalMark(string companyKey)
    {
        _companyKey = companyKey;
        pickingMode = PickingMode.Ignore;
        AddToClassList("paint-rival");
        var known = companyKey == "meridian" || companyKey == "kestrel" || companyKey == "northwind" || companyKey == "petrel" || companyKey == "heron";
        UiRole.Watch(this, "--paint-rival-" + (known ? companyKey : "halcyon"), c => { _color = c; MarkDirtyRepaint(); });
        generateVisualContent += Paint;
    }

    private void Paint(MeshGenerationContext context)
    {
        var area = contentRect;
        if (area.width < 1f || area.height < 1f) return;

        var size = Mathf.Min(area.width, area.height);
        var center = area.center;
        var painter = context.painter2D;
        painter.strokeColor = _color;
        painter.fillColor = painter.strokeColor;
        painter.lineCap = LineCap.Round;
        painter.lineJoin = LineJoin.Round;

        switch (_companyKey)
        {
            case "meridian": DrawMeridian(painter, center, size); break;
            case "kestrel": DrawKestrel(painter, center, size); break;
            case "northwind": DrawNorthwind(painter, center, size); break;
            case "halcyon": DrawHalcyon(painter, center, size); break;
            case "petrel": DrawPetrel(painter, center, size); break;
            case "heron": DrawHeron(painter, center, size); break;
        }
    }

    // 下向きの三角の線（ほかの 4 社の丸・斜線・渦・角丸と形で分ける）
    private static void DrawPetrel(Painter2D painter, Vector2 center, float size)
    {
        var half = size * 0.38f;
        painter.lineWidth = Mathf.Max(1.5f, size * 0.13f);
        painter.BeginPath();
        painter.MoveTo(new Vector2(center.x - half, center.y - half * 0.7f));
        painter.LineTo(new Vector2(center.x + half, center.y - half * 0.7f));
        painter.LineTo(new Vector2(center.x, center.y + half * 0.9f));
        painter.ClosePath();
        painter.Stroke();
    }

    // 縦の線と、その上の塗った菱形
    private static void DrawHeron(Painter2D painter, Vector2 center, float size)
    {
        var half = size * 0.38f;
        painter.lineWidth = Mathf.Max(1.5f, size * 0.13f);
        DrawLine(painter, center.x, center.y - half * 0.1f, center.x, center.y + half);
        painter.BeginPath();
        painter.MoveTo(new Vector2(center.x, center.y - half));
        painter.LineTo(new Vector2(center.x + half * 0.45f, center.y - half * 0.45f));
        painter.LineTo(new Vector2(center.x, center.y + half * 0.1f));
        painter.LineTo(new Vector2(center.x - half * 0.45f, center.y - half * 0.45f));
        painter.ClosePath();
        painter.Fill();
    }

    private static void DrawMeridian(Painter2D painter, Vector2 center, float size)
    {
        var radius = size * 0.40f;
        painter.lineWidth = Mathf.Max(1.5f, size * 0.13f);
        painter.BeginPath();
        painter.Arc(center, radius, Angle.Degrees(0f), Angle.Degrees(360f), ArcDirection.Clockwise);
        painter.Stroke();
        painter.BeginPath();
        painter.MoveTo(new Vector2(center.x - radius * 0.72f, center.y + radius * 0.54f));
        painter.BezierCurveTo(
            new Vector2(center.x - radius * 0.24f, center.y - radius * 0.62f),
            new Vector2(center.x + radius * 0.28f, center.y - radius * 0.74f),
            new Vector2(center.x + radius * 0.72f, center.y - radius * 0.42f));
        painter.Stroke();
    }

    private static void DrawKestrel(Painter2D painter, Vector2 center, float size)
    {
        var half = size * 0.34f;
        painter.lineWidth = Mathf.Max(2f, size * 0.20f);
        // 2 本を中心の上下に振り分ける（下の 1 本が描画範囲の下へはみ出していた）
        DrawLine(painter, center.x - half, center.y + half * 0.105f, center.x + half, center.y - half * 0.935f);
        DrawLine(painter, center.x - half, center.y + half * 0.935f, center.x + half, center.y - half * 0.105f);
    }

    private static void DrawNorthwind(Painter2D painter, Vector2 center, float size)
    {
        painter.lineWidth = Mathf.Max(1.5f, size * 0.13f);
        const int steps = 30;
        for (var i = 0; i < steps; i++)
        {
            var from = SpiralPoint(center, size, i / (float)steps);
            var to = SpiralPoint(center, size, (i + 1) / (float)steps);
            if (i == 0) painter.BeginPath();
            if (i == 0) painter.MoveTo(from);
            painter.LineTo(to);
        }
        painter.Stroke();
    }

    private static Vector2 SpiralPoint(Vector2 center, float size, float t)
    {
        var angle = -Mathf.PI * 0.5f + t * Mathf.PI * 3f;
        var radius = size * 0.035f + size * 0.36f * t;
        return center + new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * radius;
    }

    private static void DrawHalcyon(Painter2D painter, Vector2 center, float size)
    {
        var half = size * 0.38f;
        painter.lineWidth = Mathf.Max(1.5f, size * 0.12f);
        painter.BeginPath();
        TraceRoundedRect(painter, center.x - half, center.y - half, half * 2f, half * 2f, half * 0.32f);
        painter.Stroke();

        painter.BeginPath();
        painter.MoveTo(new Vector2(center.x - half * 0.50f, center.y));
        painter.BezierCurveTo(
            new Vector2(center.x - half * 0.03f, center.y - half * 0.54f),
            new Vector2(center.x + half * 0.54f, center.y - half * 0.20f),
            new Vector2(center.x + half * 0.54f, center.y));
        painter.BezierCurveTo(
            new Vector2(center.x + half * 0.54f, center.y + half * 0.20f),
            new Vector2(center.x - half * 0.03f, center.y + half * 0.54f),
            new Vector2(center.x - half * 0.50f, center.y));
        painter.Fill();
    }

    private static void DrawLine(Painter2D painter, float x1, float y1, float x2, float y2)
    {
        painter.BeginPath();
        painter.MoveTo(new Vector2(x1, y1));
        painter.LineTo(new Vector2(x2, y2));
        painter.Stroke();
    }

    private static void TraceRoundedRect(Painter2D painter, float x, float y, float width, float height, float radius)
    {
        painter.MoveTo(new Vector2(x + radius, y));
        painter.LineTo(new Vector2(x + width - radius, y));
        painter.ArcTo(new Vector2(x + width, y), new Vector2(x + width, y + radius), radius);
        painter.LineTo(new Vector2(x + width, y + height - radius));
        painter.ArcTo(new Vector2(x + width, y + height), new Vector2(x + width - radius, y + height), radius);
        painter.LineTo(new Vector2(x + radius, y + height));
        painter.ArcTo(new Vector2(x, y + height), new Vector2(x, y + height - radius), radius);
        painter.LineTo(new Vector2(x, y + radius));
        painter.ArcTo(new Vector2(x, y), new Vector2(x + radius, y), radius);
        painter.ClosePath();
    }
}
