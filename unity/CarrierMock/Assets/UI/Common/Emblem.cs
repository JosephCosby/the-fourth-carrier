using UnityEngine;
using UnityEngine.UIElements;

public enum EmblemFrame { Circle, Shield, RoundedSquare }
public enum EmblemMark { Tower, Waves, Sunrise }
public enum EmblemColor { Indigo, Blue, Purple, Gray }

public struct EmblemParts
{
    public EmblemFrame Frame;
    public EmblemMark Mark;
    public EmblemColor Color;
    public bool IncludeCompanyName;

    public EmblemParts(EmblemFrame frame, EmblemMark mark, EmblemColor color, bool includeCompanyName)
    {
        Frame = frame;
        Mark = mark;
        Color = color;
        IncludeCompanyName = includeCompanyName;
    }
}

public static class Emblem
{
    private static readonly EmblemParts Default = new EmblemParts(EmblemFrame.Circle, EmblemMark.Tower, EmblemColor.Indigo, false);
    public static EmblemFrame Frame = Default.Frame;
    public static EmblemMark Mark = Default.Mark;
    public static EmblemColor Color = Default.Color;
    public static bool IncludeCompanyName;

    public static void Reset() => Set(Default);

    public static EmblemParts Current => new EmblemParts(Frame, Mark, Color, IncludeCompanyName);

    public static void Set(EmblemParts parts)
    {
        Frame = parts.Frame;
        Mark = parts.Mark;
        Color = parts.Color;
        IncludeCompanyName = parts.IncludeCompanyName;
    }

}

// 色は Tokens.uss の .paint-emblem の役を UiRole で読む（紋章の 4 色・枠の地・選んだ札の上の色）
public sealed class EmblemView : VisualElement
{
    private static readonly string[] ColorProperties = { "--paint-emblem-indigo", "--paint-emblem-blue", "--paint-emblem-purple", "--paint-emblem-gray" };
    private readonly Color[] _colors = new Color[ColorProperties.Length];
    private Color _paper;
    private Color _inverse;
    private EmblemFrame _frame;
    private EmblemMark _mark;
    private EmblemColor _emblemColor;
    private bool _inverted;
    private bool _showFrame;
    private bool _showMark;

    public EmblemView(EmblemFrame frame, EmblemMark mark, EmblemColor color, bool showFrame = true, bool showMark = true)
    {
        _frame = frame;
        _mark = mark;
        _emblemColor = color;
        _showFrame = showFrame;
        _showMark = showMark;
        pickingMode = PickingMode.Ignore;
        AddToClassList("paint-emblem");
        foreach (EmblemColor key in System.Enum.GetValues(typeof(EmblemColor)))
        {
            var index = (int)key;
            UiRole.Watch(this, ColorProperties[index], c => { _colors[index] = c; MarkDirtyRepaint(); });
        }
        UiRole.Watch(this, "--paint-emblem-paper", c => { _paper = c; MarkDirtyRepaint(); });
        UiRole.Watch(this, "--paint-emblem-inverse", c => { _inverse = c; MarkDirtyRepaint(); });
        generateVisualContent += Paint;
    }

    private Color Ink => _inverted ? _inverse : _colors[(int)_emblemColor];

    public void SetParts(EmblemParts parts)
    {
        _frame = parts.Frame;
        _mark = parts.Mark;
        _emblemColor = parts.Color;
        _showFrame = true;
        _showMark = true;
        MarkDirtyRepaint();
    }

    // 選んだ札の上では地が濃いので、紋章の色でなく札の字の色で描く
    public void SetInverted(bool inverted)
    {
        _inverted = inverted;
        MarkDirtyRepaint();
    }

    private void Paint(MeshGenerationContext context)
    {
        var area = contentRect;
        if (area.width < 1f || area.height < 1f) return;

        var size = Mathf.Min(area.width, area.height);
        var center = area.center;
        var painter = context.painter2D;
        painter.lineJoin = LineJoin.Round;
        painter.lineCap = LineCap.Round;

        if (_showFrame) DrawFrame(painter, center, size);
        if (_showMark) DrawMark(painter, center, size);
    }

    private void DrawFrame(Painter2D painter, Vector2 center, float size)
    {
        // 余白を大きさに比例させる。固定の 8px だと 32px の見本で枠が縮み、印が枠の外へ出た
        var inset = size * 0.08f;
        var half = (size - inset * 2f) * 0.5f;
        var line = size * 0.07f;
        painter.fillColor = _paper;
        painter.strokeColor = Ink;
        painter.lineWidth = line;
        painter.BeginPath();
        switch (_frame)
        {
            case EmblemFrame.Shield:
                painter.MoveTo(new Vector2(center.x, center.y - half));
                painter.LineTo(new Vector2(center.x + half * 0.82f, center.y - half * 0.58f));
                painter.LineTo(new Vector2(center.x + half * 0.70f, center.y + half * 0.42f));
                painter.LineTo(new Vector2(center.x, center.y + half));
                painter.LineTo(new Vector2(center.x - half * 0.70f, center.y + half * 0.42f));
                painter.LineTo(new Vector2(center.x - half * 0.82f, center.y - half * 0.58f));
                painter.ClosePath();
                break;
            case EmblemFrame.RoundedSquare:
                TraceRoundedRect(painter, center.x - half, center.y - half, half * 2f, half * 2f, half * 0.22f);
                break;
            default:
                painter.Arc(center, half, Angle.Degrees(0f), Angle.Degrees(360f), ArcDirection.Clockwise);
                break;
        }
        painter.Fill();
        painter.Stroke();
    }

    private void DrawMark(Painter2D painter, Vector2 center, float size)
    {
        // 盾は下へ細くなるので、鉄塔の下の角が縁にかかる（32px で 0.67px 重なった）。盾の中では印を 8 割に描く
        var unit = size * 0.5f * (_showFrame && _frame == EmblemFrame.Shield ? 0.8f : 1f);
        painter.strokeColor = Ink;
        painter.fillColor = Ink;
        painter.lineWidth = Mathf.Max(1.5f, size * 0.055f);
        switch (_mark)
        {
            case EmblemMark.Waves:
                DrawWaves(painter, center, unit);
                break;
            case EmblemMark.Sunrise:
                DrawSunrise(painter, center, unit);
                break;
            default:
                DrawTower(painter, center, unit);
                break;
        }
    }

    private static void DrawTower(Painter2D painter, Vector2 center, float unit)
    {
        var top = center.y - unit * 0.48f;
        var bottom = center.y + unit * 0.50f;
        painter.BeginPath();
        painter.MoveTo(new Vector2(center.x, top));
        painter.LineTo(new Vector2(center.x - unit * 0.28f, bottom));
        painter.LineTo(new Vector2(center.x + unit * 0.28f, bottom));
        painter.ClosePath();
        painter.Stroke();
        DrawLine(painter, center.x - unit * 0.38f, center.y - unit * 0.10f, center.x + unit * 0.38f, center.y - unit * 0.10f);
        DrawLine(painter, center.x - unit * 0.48f, center.y + unit * 0.23f, center.x + unit * 0.48f, center.y + unit * 0.23f);
    }

    private static void DrawWaves(Painter2D painter, Vector2 center, float unit)
    {
        painter.BeginPath();
        painter.Arc(center, unit * 0.09f, Angle.Degrees(0f), Angle.Degrees(360f), ArcDirection.Clockwise);
        painter.Fill();
        for (var i = 1; i <= 3; i++)
        {
            painter.BeginPath();
            painter.Arc(center, unit * (0.18f + i * 0.16f), Angle.Degrees(220f), Angle.Degrees(320f), ArcDirection.Clockwise);
            painter.Stroke();
        }
    }

    private static void DrawSunrise(Painter2D painter, Vector2 center, float unit)
    {
        var sun = new Vector2(center.x, center.y + unit * 0.20f);
        painter.BeginPath();
        painter.Arc(sun, unit * 0.30f, Angle.Degrees(180f), Angle.Degrees(360f), ArcDirection.Clockwise);
        painter.Stroke();
        DrawLine(painter, center.x - unit * 0.48f, center.y + unit * 0.20f, center.x + unit * 0.48f, center.y + unit * 0.20f);
        for (var i = 0; i < 5; i++)
        {
            var angle = Mathf.Deg2Rad * (210f + i * 30f);
            var from = sun + new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * unit * 0.42f;
            var to = sun + new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * unit * 0.58f;
            DrawLine(painter, from.x, from.y, to.x, to.y);
        }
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
