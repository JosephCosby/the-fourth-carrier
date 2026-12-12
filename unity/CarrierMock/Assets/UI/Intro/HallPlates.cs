using System.Collections.Generic;
using System.Globalization;
using UnityEngine;
using UnityEngine.UIElements;

// 廊下の動画（hall.mp4）の上に、秘書の立ち絵の板を撮影と同じ位置に重ねる（20261207-d0ff0b64）。
// 動画は秘書を抜いて撮り、コマごとの板の四隅は IntroMovieShot が Resources/Intro/hall-plates.txt に書く。秘書の顔は対局の種で変わるので動画に焼き込めない（AGENTS「ゲームの中身はシードから作る」）。
// 朝倉の板の四隅も表にあるが、2 人の板の箱の重なりは最大 17px（絵の外の透明な所）で、人の絵どうしは重ならないので描き直さない
public sealed class HallPlates : VisualElement
{
    const int Fps = 24;
    // 灯りの色は掛けない。動画の朝倉の板も RoomRough が元の色のまま重ねるので、掛けると秘書の紙の縁だけクリーム色に染まって朝倉の白い縁とそろわなかった（20261208-e42b0eae）
    // 動画の絵は圧縮で少しぼけるので、重ねる板も 1 段粗い mip へ寄せて輪郭の硬さをそろえる
    const float SoftBias = 0.6f;
    readonly List<(float Reveal, Vector2[] Secretary)> _rows = new List<(float, Vector2[])>();
    readonly Texture2D _secretary;
    int _frame = -1;

    public HallPlates(string data, Texture2D secretary)
    {
        pickingMode = PickingMode.Ignore;
        style.position = Position.Absolute;
        style.left = 0f;
        style.top = 0f;
        style.right = 0f;
        style.bottom = 0f;
        _secretary = secretary;
        foreach (var line in data.Split('\n'))
        {
            var cells = line.Trim().Split(' ');
            if (cells.Length < 3) continue;
            var at = 1;
            var reveal = float.Parse(cells[0], CultureInfo.InvariantCulture);
            _rows.Add((reveal, Corners(cells, ref at)));
        }
        generateVisualContent += Draw;
    }

    static Vector2[] Corners(string[] cells, ref int at)
    {
        if (at >= cells.Length || cells[at] == "-") { at++; return null; }
        var corners = new Vector2[4];
        for (var i = 0; i < 4; i++)
            corners[i] = new Vector2(float.Parse(cells[at + 2 * i], CultureInfo.InvariantCulture), float.Parse(cells[at + 2 * i + 1], CultureInfo.InvariantCulture));
        at += 8;
        return corners;
    }

    // 動画の時刻のコマを描く（動画が進んでいなければ描き直さない）
    public void Show(double videoTime)
    {
        if (_rows.Count == 0) return;
        var frame = Mathf.Clamp((int)(videoTime * Fps), 0, _rows.Count - 1);
        if (frame == _frame) return;
        _frame = frame;
        MarkDirtyRepaint();
    }

    void Draw(MeshGenerationContext mgc)
    {
        if (_frame < 0 || _secretary == null) return;
        var row = _rows[_frame];
        if (row.Secretary == null || row.Reveal <= 0f) return;
        var scale = new Vector2(contentRect.width / IntroCinema.Width, contentRect.height / IntroCinema.Height);
        // 頂点の掛け算は 1 倍（絵の色のまま）で、透明度だけ現れ方に合わせる
        Color tint = Vector4.one;
        tint.a = row.Reveal;
        Quad(mgc, _secretary, row.Secretary, tint, scale);
    }

    // 四隅は左下・右下・右上・左上（板の絵の左下が uv の 0,0）。UI Toolkit の三角は画面で時計回り
    static void Quad(MeshGenerationContext mgc, Texture2D texture, Vector2[] corners, Color tint, Vector2 scale)
    {
        var mesh = mgc.Allocate(4, 6, texture);
        var region = mesh.uvRegion;
        Vector2[] uv = { new(0f, 0f), new(1f, 0f), new(1f, 1f), new(0f, 1f) };
        for (var i = 0; i < 4; i++)
            mesh.SetNextVertex(new Vertex
            {
                position = new Vector3(corners[i].x * scale.x, corners[i].y * scale.y, Vertex.nearZ),
                tint = tint,
                uv = new Vector2(region.x + uv[i].x * region.width, region.y + uv[i].y * region.height),
            });
        mesh.SetNextIndex(0);
        mesh.SetNextIndex(3);
        mesh.SetNextIndex(2);
        mesh.SetNextIndex(0);
        mesh.SetNextIndex(2);
        mesh.SetNextIndex(1);
    }

    // 透明な画素の色を白にする（縁の画素を補間で混ぜたとき黒く滲まない・IntroHallBuilder.Plate と同じ扱い）。読める絵だけ
    public static Texture2D Whitened(Texture2D source)
    {
        if (source == null) return null;
        var pixels = source.GetPixels32();
        for (var i = 0; i < pixels.Length; i++)
            if (pixels[i].a == 0) pixels[i].r = pixels[i].g = pixels[i].b = byte.MaxValue;
        source.SetPixels32(pixels);
        source.Apply(true);
        source.wrapMode = TextureWrapMode.Clamp;
        source.filterMode = FilterMode.Trilinear;
        source.mipMapBias = SoftBias;
        return source;
    }
}
