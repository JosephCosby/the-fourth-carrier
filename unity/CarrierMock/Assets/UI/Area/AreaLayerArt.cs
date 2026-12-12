using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

// サービスエリアの層の重ね絵（屋内・地下・混雑）を地形の配置（AreaLayout）から描く（人の答え 20261204-9627cef6 の項目 7: 街の芯も種で組む）。
// 色は Tokens.uss の .paint-area-layer の役を UiRole で読み、濃さと線の太さは旧の重ね絵（h5-layer-*.png）を測った値。旧の絵は 3D を組めないとき（AreaLayout.Legacy）だけ USS で出す
public sealed class AreaLayerArt : VisualElement
{
    private static readonly string[] Roles =
    {
        "--paint-layer-indoor-line", "--paint-layer-indoor-hatch", "--paint-layer-route-band", "--paint-layer-route-out",
        "--paint-layer-route-ok", "--paint-layer-route-node", "--paint-layer-busy-fill", "--paint-layer-busy-line"
    };
    // Roles の並びの濃さ（旧の絵の画素の不透明度）
    private static readonly float[] Alphas = { 0.94f, 0.38f, 0.75f, 1f, 1f, 1f, 0.31f, 0.75f };
    private readonly Color[] _colors = new Color[Roles.Length];
    private AreaLayout _layout;
    private int _layer;

    public AreaLayerArt()
    {
        pickingMode = PickingMode.Ignore;
        AddToClassList("paint-area-layer");
        for (var i = 0; i < Roles.Length; i++)
        {
            var index = i;
            UiRole.Watch(this, Roles[i], c => { c.a = Alphas[index]; _colors[index] = c; MarkDirtyRepaint(); });
        }
        generateVisualContent += Paint;
    }

    // layer は AreaView の層の番号（0 屋外・1 屋内・2 地下・3 混雑）
    public void Show(AreaLayout layout, int layer)
    {
        _layout = layout;
        _layer = layer;
        style.backgroundImage = layout == null || layout.IsLegacy ? StyleKeyword.Null : StyleKeyword.None;
        MarkDirtyRepaint();
    }

    // 地表の点を絵の上へ（高さの分だけ上に写る）
    private Vector2 Lift(Vector2 p) => new Vector2(p.x, p.y - _layout.Ground(p.x, p.y) * Mathf.Cos(AreaLayout.Pitch * Mathf.Deg2Rad));

    private void Paint(MeshGenerationContext context)
    {
        if (_layout == null || _layout.IsLegacy) return;
        var painter = context.painter2D;
        painter.lineJoin = LineJoin.Round;
        painter.lineCap = LineCap.Round;
        switch (_layer)
        {
            case 1:
                // モールは箱の高さ（16）、住宅地は家の高さ（6）の分だけ上へ広げて囲む
                Indoor(painter, _layout.MallArea, 16f);
                Indoor(painter, _layout.Homes, 6f);
                break;
            case 2:
                Route(painter);
                break;
            case 3:
                Busy(painter);
                break;
        }
    }

    private void Indoor(Painter2D painter, Rect area, float height)
    {
        var up = height * Mathf.Cos(AreaLayout.Pitch * Mathf.Deg2Rad);
        var top = Lift(new Vector2(area.center.x, area.yMin)).y - up;
        var r = Rect.MinMaxRect(area.xMin - 3f, top - 3f, area.xMax + 3f, Lift(new Vector2(area.center.x, area.yMax)).y + 3f);
        // 斜線（x − y が一定の線を枠で切る）
        painter.strokeColor = _colors[1];
        painter.lineWidth = 1.5f;
        painter.BeginPath();
        for (var c = r.xMin - r.yMax; c < r.xMax - r.yMin; c += 7f)
        {
            var a = new Vector2(Mathf.Max(r.xMin, c + r.yMin), 0f);
            a.y = a.x - c;
            var b = new Vector2(Mathf.Min(r.xMax, c + r.yMax), 0f);
            b.y = b.x - c;
            if (b.x - a.x < 1f) continue;
            painter.MoveTo(a);
            painter.LineTo(b);
        }
        painter.Stroke();
        var frame = new[] { new Vector2(r.xMin, r.yMin), new Vector2(r.xMax, r.yMin), new Vector2(r.xMax, r.yMax), new Vector2(r.xMin, r.yMax), new Vector2(r.xMin, r.yMin) };
        // 破線の下に淡い縁（大都市の建物の輪郭と地下の経路に紛れて枠を追えなかった・Sol の検収 20261204）
        Halo(painter, frame, 5f, false);
        painter.strokeColor = _colors[0];
        painter.lineWidth = 2f;
        Dashed(painter, frame, 6f, 4f);
    }

    private void Route(Painter2D painter)
    {
        var lifted = _layout.RouteDrawn;
        if (lifted.Length < 2) return;
        painter.strokeColor = _colors[2];
        painter.lineWidth = 12f;
        painter.BeginPath();
        painter.MoveTo(lifted[0]);
        for (var i = 1; i < lifted.Length; i++) painter.LineTo(lifted[i]);
        painter.Stroke();
        // 駅までが圏外の区間（赤茶）、駅から先はつながる区間（青灰）
        painter.lineWidth = 3f;
        painter.strokeColor = _colors[3];
        Dashed(painter, Slice(lifted, 0, _layout.RouteStation), 7f, 5f);
        painter.strokeColor = _colors[4];
        Dashed(painter, Slice(lifted, _layout.RouteStation, lifted.Length - 1), 7f, 5f);
        painter.fillColor = _colors[5];
        painter.strokeColor = _colors[3];
        painter.lineWidth = 2.5f;
        foreach (var p in lifted)
        {
            painter.BeginPath();
            painter.Arc(p, 6.5f, 0f, 360f);
            painter.ClosePath();
            painter.Fill();
            painter.Stroke();
        }
    }

    private void Busy(Painter2D painter)
    {
        var area = _layout.CongestionArea;
        if (area == null || area.Length < 3) return;
        // 角を丸めた輪（Chaikin を 2 回）
        var ring = new List<Vector2>();
        foreach (var p in area) ring.Add(Lift(p));
        for (var round = 0; round < 2; round++)
        {
            var next = new List<Vector2>();
            for (var i = 0; i < ring.Count; i++)
            {
                var a = ring[i];
                var b = ring[(i + 1) % ring.Count];
                next.Add(Vector2.Lerp(a, b, 0.25f));
                next.Add(Vector2.Lerp(a, b, 0.75f));
            }
            ring = next;
        }
        painter.fillColor = _colors[6];
        painter.strokeColor = _colors[7];
        painter.lineWidth = 2.5f;
        painter.BeginPath();
        painter.MoveTo(ring[0]);
        for (var i = 1; i < ring.Count; i++) painter.LineTo(ring[i]);
        painter.ClosePath();
        painter.Fill();
        // 輪の下に淡い縁（建物の上で輪を追えなかった・Sol の検収 20261204）
        Halo(painter, ring.ToArray(), 6f, true);
        painter.strokeColor = _colors[7];
        painter.lineWidth = 2.5f;
        painter.BeginPath();
        painter.MoveTo(ring[0]);
        for (var i = 1; i < ring.Count; i++) painter.LineTo(ring[i]);
        painter.ClosePath();
        painter.Stroke();
    }

    // 線の下に敷く淡い縁（色は地下の経路の点の塗りと同じ）
    private void Halo(Painter2D painter, Vector2[] points, float width, bool closed)
    {
        painter.strokeColor = _colors[5];
        painter.lineWidth = width;
        painter.BeginPath();
        painter.MoveTo(points[0]);
        for (var i = 1; i < points.Length; i++) painter.LineTo(points[i]);
        if (closed) painter.ClosePath();
        painter.Stroke();
    }

    private static Vector2[] Slice(Vector2[] points, int from, int to)
    {
        var count = Mathf.Max(0, to - from + 1);
        var slice = new Vector2[count];
        for (var i = 0; i < count; i++) slice[i] = points[from + i];
        return slice;
    }

    // 折れ線を dash の長さで描き gap だけ空ける（Painter2D に破線が無い）
    private static void Dashed(Painter2D painter, Vector2[] points, float dash, float gap)
    {
        if (points.Length < 2) return;
        painter.BeginPath();
        var on = true;
        var left = dash;
        for (var i = 0; i + 1 < points.Length; i++)
        {
            var a = points[i];
            var b = points[i + 1];
            var length = Vector2.Distance(a, b);
            var at = 0f;
            while (at < length)
            {
                var step = Mathf.Min(left, length - at);
                var p = Vector2.Lerp(a, b, at / length);
                var q = Vector2.Lerp(a, b, (at + step) / length);
                if (on)
                {
                    painter.MoveTo(p);
                    painter.LineTo(q);
                }
                at += step;
                left -= step;
                if (left <= 0f)
                {
                    on = !on;
                    left = on ? dash : gap;
                }
            }
        }
        painter.Stroke();
    }
}
