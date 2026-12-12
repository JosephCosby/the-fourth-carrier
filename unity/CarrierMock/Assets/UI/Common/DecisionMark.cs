using UnityEngine;
using UnityEngine.UIElements;

// 判断の記号（承認 ◯・差し戻し ↪・却下 ×）。色は親から継いだ文字の色で描き、文字と記号の色をそろえる。
// ↪ は同梱の Noto Sans JP に字形が無いので、3 つとも線で描く
public sealed class DecisionMark : VisualElement
{
    public enum Kind { Approve, Return, Reject }

    private readonly Kind _kind;

    public DecisionMark(Kind kind)
    {
        _kind = kind;
        Parts.AttachTokens(this);
        AddToClassList("decision-mark");
        pickingMode = PickingMode.Ignore;
        generateVisualContent += Paint;
    }

    private void Paint(MeshGenerationContext context)
    {
        var rect = contentRect;
        var size = Mathf.Min(rect.width, rect.height);
        if (size <= 0f) return;
        var painter = context.painter2D;
        painter.strokeColor = resolvedStyle.color;
        painter.lineWidth = Mathf.Max(1.5f, size * 0.14f);
        painter.lineCap = LineCap.Round;
        painter.lineJoin = LineJoin.Round;
        var c = rect.center;
        var r = size * 0.38f;
        switch (_kind)
        {
            case Kind.Approve:
                painter.BeginPath();
                painter.Arc(c, r, 0f, 360f);
                painter.ClosePath();
                painter.Stroke();
                break;
            case Kind.Reject:
                painter.BeginPath();
                painter.MoveTo(c + new Vector2(-r, -r));
                painter.LineTo(c + new Vector2(r, r));
                painter.MoveTo(c + new Vector2(r, -r));
                painter.LineTo(c + new Vector2(-r, r));
                painter.Stroke();
                break;
            case Kind.Return:
                // 上から降りて右へ折れて返す鉤の矢印（↳ の形）
                var top = c.y - r;
                var turn = c.y + r * 0.35f;
                var left = c.x - r * 0.7f;
                var right = c.x + r;
                painter.BeginPath();
                painter.MoveTo(new Vector2(left, top));
                painter.LineTo(new Vector2(left, turn - r * 0.35f));
                painter.ArcTo(new Vector2(left, turn), new Vector2(left + r * 0.35f, turn), r * 0.35f);
                painter.LineTo(new Vector2(right, turn));
                painter.MoveTo(new Vector2(right - r * 0.55f, turn - r * 0.55f));
                painter.LineTo(new Vector2(right, turn));
                painter.LineTo(new Vector2(right - r * 0.55f, turn + r * 0.55f));
                painter.Stroke();
                break;
        }
    }
}
