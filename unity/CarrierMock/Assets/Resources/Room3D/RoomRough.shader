// Reason: order scratch/dec097/soft-room/order-rough-runtime.md (runtime rough pass). The algorithm and its values are
// ArtSource/make-room-rough.py (stylize, plates_over); pixel coordinates follow that script (x from the left, y from the top).
// Passes (Graphics.Blit with a pass index, no keywords: build 359 lost runtime-enabled keywords in WebGL):
//   0 prep:   R = clip(lum / part median lum * 128) / 255, G = part edge (lab[y] != lab[y+1] or lab[x] != lab[x+1])
//   1 blur x, 2 blur y: Gaussian, sigma 6 on R (shade_blur) and 5 on G (pool_r), edges clamped like PIL
//   3 final:  stylize + plates_over + paper grain
//   4 check:  R = mean |plate magenta - plate green| (RoomRough.CheckOccluders reads it shrunk to 96x54)
// The script's random fields (noise(h, w, cell)) are bicubic-upscaled N(0,1) grids; here a smoothstep-bilinear read of a
// 256x256 N(0,1) grid (_Noise), scaled by 1.094 = 0.815 / 0.745 (measured std of the two at cells 22..80).
Shader "Hidden/Carrier/RoomRough"
{
    Properties
    {
        _MainTex ("Lit", 2D) = "white" {}
    }
    CGINCLUDE
    #include "UnityCG.cginc"
    sampler2D _MainTex;
    sampler2D _Id;
    sampler2D _Lut;
    sampler2D _Noise;
    sampler2D _Edge;
    sampler2D _Smooth;
    sampler2D _PlateM;
    sampler2D _PlateG;
    float4 _Size;
    // how much to calm the one-shot pencil finish (0 = the script's look; 1 = little wobble, no doubled line, lighter hatching and strokes). RoomRoughStyle.Soft
    float _Soft;
    // ink line width in output pixels (0 = the pencil line). RoomRoughStyle.Ink
    float _Ink;
    // per-frame passes (5-8): 1920 / width and the camera rotation in 1920 pixels. Declared here because the ink line reads them
    float _Scale;
    float4 _Offset;

    static const float3 LINE_COLOR = float3(88, 66, 50);
    static const float3 INK_COLOR = float3(34, 30, 27);
    // the lighter end of the ink colour (a warm grey-brown). _InkLight 0 is INK_COLOR; the line keeps its opacity, only the colour lightens
    static const float3 INK_LIGHT = float3(150, 132, 116);
    float _InkLight;
    static const float NOISE_SCALE = 1.094;

    float2 PxOf(float2 uv)
    {
        return float2(floor(uv.x * _Size.x), _Size.y - 1 - floor(uv.y * _Size.y));
    }

    float2 UvOf(float2 px)
    {
        return float2((px.x + 0.5) * _Size.z, 1.0 - (px.y + 0.5) * _Size.w);
    }

    float4 At(sampler2D s, float2 px)
    {
        return tex2Dlod(s, float4(UvOf(px), 0, 0));
    }

    float Byte(float v)
    {
        return floor(v * 255 + 0.5);
    }

    // Same code as RoomPartsExport / RoomRough.Tag: 8 levels of 32 per channel
    float IdAt(float2 px)
    {
        float3 q = floor(At(_Id, px).rgb * 255 / 32 + 0.5);
        return q.r * 64 + q.g * 8 + q.b;
    }

    float4 Lut(float id, float row)
    {
        return tex2Dlod(_Lut, float4((id + 0.5) / 512, (row + 0.5) / 3, 0, 0));
    }

    float MedLum(float id)
    {
        float4 c = Lut(id, 2);
        return max((Byte(c.r) * 256 + Byte(c.g)) / 256, 1.0);
    }

    float Mod(float u, float g)
    {
        return u - g * floor(u / g);
    }

    // noise(h, w, cell): grid (h // cell + 3) x (w // cell + 3) stretched over the picture (PIL maps pixel centres).
    // ch picks the channel, off the 128x128 block of the grid texture, so every field is independent
    float Noise(float2 px, float cell, float4 ch, float2 off)
    {
        float2 grid = floor(_Size.xy / cell) + 3;
        float2 g = (px + 0.5) * grid / _Size.xy - 0.5;
        float2 i = floor(g);
        float2 f = g - i;
        f = f * f * (3 - 2 * f);
        float v = dot(tex2Dlod(_Noise, float4((i + f + off + 0.5) / 256, 0, 0)), ch);
        return (v - 0.5) * 6 * NOISE_SCALE;
    }

    float Grain(float2 px)
    {
        float2 t = px - 256 * floor(px / 256);
        return (tex2Dlod(_Noise, float4((t + 0.5) / 256, 0, 0)).a - 0.5) * 6;
    }

    // Edges drawn with the pencil line: all of them without the ink line, otherwise the edges whose parts chose the pencil
    // (weight 0 in LUT row 2 blue, kept per edge pixel by fragPrep)
    float PencilEdge(float4 edge)
    {
        return edge.g * (_Ink <= 0 || edge.b < 0.005 ? 1 : 0);
    }

    // MaxFilter(line_w = 3) of the edge picture at a warped pixel (warp clamps to the picture)
    float Thick(float2 px)
    {
        float2 q = clamp(floor(px + 0.5), 0, _Size.xy - 1);
        float m = 0;
        for (int y = -1; y <= 1; y++)
        {
            for (int x = -1; x <= 1; x++)
            {
                m = max(m, PencilEdge(At(_Edge, clamp(q + float2(x, y), 0, _Size.xy - 1))));
            }
        }
        return m;
    }

    // How crowded the edges are around px (0 = one line, 1 = a grid such as window frames, shelves, houses, trees):
    // the blurred edge picture (_Smooth.g, mass kept by the blur) summed over a 10-pixel disc on a 4-pixel lattice is the edge
    // length inside the disc; one straight line through it is about 20
    float InkCrowd(float2 px)
    {
        float len = 0;
        for (int y = -2; y <= 2; y++)
        {
            for (int x = -2; x <= 2; x++)
            {
                float2 o = float2(x, y) * 4;
                if (dot(o, o) <= 100) len += At(_Smooth, clamp(floor(px + o + 0.5), 0, _Size.xy - 1)).g * 16;
            }
        }
        return saturate((len - 28) / 30);
    }

    // Noise for the ink line. The per-frame rooms read it in 1920 pixels moved with the camera (as NoiseHq), so the swell stays on the room
    float InkNoise(float2 px, float cell, float4 ch, float2 off, bool hq)
    {
        if (!hq) return Noise(px, cell, ch, off);
        float2 size = _Size.xy * _Scale;
        float2 pv = (px + 0.5) * _Scale - 0.5 + _Offset.xy;
        float2 grid = floor(size / (cell * _Scale)) + 3;
        float2 g = (pv + 0.5) * grid / size - 0.5;
        float2 i = floor(g);
        float2 f = g - i;
        f = f * f * (3 - 2 * f);
        float v = dot(tex2Dlod(_Noise, float4((i + f + off + 0.5) / 256, 0, 0)), ch);
        return (v - 0.5) * 6 * NOISE_SCALE;
    }

    // Marker ink line (20261203-220bae91): the width swells and thins along the line, a finely rough rim and a path that only
    // drifts slowly (the shape does not warp). The base width is the part's weight (LUT row 2 blue, kept per edge pixel by fragPrep).
    // Coverage of the line at px
    float InkLine(float2 px, bool hq, out float crowd)
    {
        const float4 G = float4(0, 1, 0, 0);
        const float4 B = float4(0, 0, 1, 0);
        float2 p = px + float2(InkNoise(px, 140, G, float2(0, 128), hq), InkNoise(px, 140, G, float2(128, 128), hq)) * 0.25 * _Ink;
        float2 c = floor(p + 0.5);
        float dmin = 99;
        float weight = 1;
        float n = 0;
        float2 s1 = 0;
        float3 s2 = 0;
        for (int y = -5; y <= 5; y++)
        {
            for (int x = -5; x <= 5; x++)
            {
                float2 o = float2(x, y);
                if (dot(o, o) <= 25)
                {
                    float2 q = clamp(c + o, 0, _Size.xy - 1);
                    float4 edge = At(_Edge, q);
                    if (edge.g > 0.5 && edge.b >= 0.005)
                    {
                        // the edge lies between q and its +1 neighbour
                        float dq = length(q + 0.5 - p);
                        if (dq < dmin)
                        {
                            dmin = dq;
                            weight = edge.b;
                        }
                        n += 1;
                        s1 += o;
                        s2 += float3(o.x * o.x, o.y * o.y, o.x * o.y);
                    }
                }
            }
        }
        // corner: the nearby edge pixels spread in two directions (small / large eigenvalue of their spread)
        float corner = 0;
        // distance to the straight line fitted through the nearby edge pixels: on a slanted border the edge pixels form a staircase
        // and the distance to the nearest one follows the steps (jagged coast and roofs)
        float dfit = dmin;
        if (n > 3)
        {
            float2 m = s1 / n;
            float a = s2.x / n - m.x * m.x;
            float b = s2.y / n - m.y * m.y;
            float cxy = s2.z / n - m.x * m.y;
            float disc = sqrt(max((a - b) * (a - b) / 4 + cxy * cxy, 0));
            float big = (a + b) / 2 + disc;
            float small = (a + b) / 2 - disc;
            corner = saturate(small / max(big, 1e-3) * 6);
            float2 dir = abs(cxy) > 1e-4 ? normalize(float2(cxy, big - a)) : (a >= b ? float2(1, 0) : float2(0, 1));
            dfit = abs(dot(p - (c + m + 0.5), float2(-dir.y, dir.x)));
        }
        // crowded edges (houses, trees, desks, window frames) get a thinner, lighter line so the black does not swallow the small part
        crowd = InkCrowd(px);
        // corners, crowds and line ends keep the nearest-pixel distance (the fitted line would overshoot there)
        float d = lerp(dfit, dmin, saturate(max(corner, crowd) * 2));
        d = max(d, dmin - 1.0);
        float rim = max(2, 0.8 * _Ink);
        // the width swells and thins along the line over a few line widths: the reference lines measured on their core
        // (scratch/map3d/ink/width/widths.md) run 0.6 to 1.7 times their median, 90th / 10th percentile 1.4 to 2.0
        float swell = clamp(exp(0.28 * InkNoise(px, max(16, 8 * _Ink), B, float2(0, 128), hq)), 0.55, 1.8);
        float w = 0.5 * _Ink * weight * (1 - 0.5 * crowd) * swell * (1 + 0.2 * corner)
            + 0.04 * _Ink * InkNoise(px, rim, B, float2(128, 128), hq);
        // the search above reaches 5 pixels: keep the edge of the line inside it (Map and Area swell past it at _Ink 4.8)
        w = min(w, 4.4);
        return (1 - smoothstep(w - 0.6, w + 0.6, d)) * 0.95;
    }

    float4 fragPrep(v2f_img i) : SV_Target
    {
        float2 px = PxOf(i.uv);
        float id = IdAt(px);
        float3 lit = At(_MainTex, px).rgb * 255;
        float r = clamp((lit.r + lit.g + lit.b) / 3 / MedLum(id) * 128, 0, 255);
        float e = 0;
        // the ink line's weight of this edge: the thinner of the two parts (LUT row 2 blue, 100 = 1)
        float weight = Byte(Lut(id, 2).b) / 100;
        if (px.y < _Size.y - 1)
        {
            float below = IdAt(px + float2(0, 1));
            if (below != id)
            {
                e = 1;
                weight = min(weight, Byte(Lut(below, 2).b) / 100);
            }
        }
        if (px.x < _Size.x - 1)
        {
            float right = IdAt(px + float2(1, 0));
            if (right != id)
            {
                e = 1;
                weight = min(weight, Byte(Lut(right, 2).b) / 100);
            }
        }
        return float4(floor(r) / 255, e, saturate(weight), 1);
    }

    float4 Blur(float2 uv, float2 stepV)
    {
        float2 px = PxOf(uv);
        float2 sum = 0;
        float2 weight = 0;
        for (int t = -18; t <= 18; t++)
        {
            float2 q = clamp(px + stepV * t, 0, _Size.xy - 1);
            float2 w = exp(-(t * t) / (2 * float2(36, 25)));
            sum += At(_MainTex, q).rg * w;
            weight += w;
        }
        return float4(sum / weight, 0, 1);
    }

    float4 fragBlurX(v2f_img i) : SV_Target
    {
        return Blur(i.uv, float2(1, 0));
    }

    float4 fragBlurY(v2f_img i) : SV_Target
    {
        return Blur(i.uv, float2(0, 1));
    }

    float4 fragFinal(v2f_img i) : SV_Target
    {
        const float4 R = float4(1, 0, 0, 0);
        const float4 G = float4(0, 1, 0, 0);
        const float4 B = float4(0, 0, 1, 0);
        float2 px = PxOf(i.uv);
        float id = IdAt(px);
        float4 stroke = Lut(id, 1);
        float keep = stroke.a > 0.5 ? 1 : 0;
        float3 lit = At(_MainTex, px).rgb * 255;
        float3 fill = keep > 0 ? lit : Lut(id, 0).rgb * 255;

        // shade: part-relative brightness, blurred, split into shadow / middle / light
        float2 sm = At(_Smooth, px).rg;
        float smoothV = Byte(sm.r) / 128;
        float shadow = (1 - keep) * (smoothV < 0.90 ? 1 : 0);
        float light = (1 - keep) * (smoothV > 1.10 ? 1 : 0);
        fill = lerp(fill, fill + (255 - fill) * 0.16, light);
        fill = lerp(fill, fill * float3(0.86, 0.85, 0.92), shadow);
        float gray = (fill.r + fill.g + fill.b) / 3;
        fill = gray + (fill - gray) * 0.95;
        fill = fill * 0.94 + 255 * (1 - 0.94);

        // watercolour wash and pigment pooling at part edges
        fill *= 1 + 0.014 * Noise(px, 80, R, float2(0, 0)) + 0.014 * 0.5 * Noise(px, 22, R, float2(128, 0));
        fill *= 1 - 0.09 * saturate(sm.g * 2.5);

        // hatching in the shadow side
        float u = px.x * 0.82 + px.y * 0.57 + Noise(px, 40, R, float2(0, 128)) * 2.5;
        float hatch = (Mod(u, 12) < 1.5 ? 1 : 0) * (Noise(px, 36, R, float2(128, 128)) > -0.35 ? 1 : 0) * shadow;
        hatch *= 1 - 0.6 * _Soft;
        fill = fill * (1 - 0.90 * hatch) + LINE_COLOR * (0.90 * hatch) * 0.55;

        // short strokes inside the part (one prefix per part)
        float op = Byte(stroke.b) / 100;
        if (op > 0)
        {
            float a = radians(Byte(stroke.r));
            float gap = Byte(stroke.g);
            float us = px.x * sin(a) + px.y * cos(a) + Noise(px, 50, G, float2(0, 0)) * 3.0;
            float s = (Mod(us, gap) < 1.5 ? 1 : 0) * (Noise(px, 28, G, float2(128, 0)) > 0.05 ? 1 : 0) * op * 0.30 * (1 - 0.5 * _Soft);
            fill = fill * (1 - s) + LINE_COLOR * s;
        }

        // pencil line on part borders: wobbled, doubled, uneven
        float calm = 1 - 0.85 * _Soft;
        float2 d1 = float2(Noise(px, 48, G, float2(0, 128)), Noise(px, 48, G, float2(128, 128))) * 2.0 * calm;
        float2 d2 = float2(Noise(px, 70, B, float2(0, 0)), Noise(px, 70, B, float2(128, 0))) * 2.0 * 1.4 * calm + float2(2, -2) * (1 - _Soft);
        float l1 = Thick(px + d1);
        float l2 = Thick(px + d2) * 0.45 * (1 - _Soft);
        float ln = saturate(l1 + l2) * clamp(0.7 + 0.45 * Noise(px, 90, B, float2(0, 128)), 0.2, 1.0) * 0.80 * (1 - 0.2 * _Soft);
        // the pencil line on the pencil edges, then the ink line on the ink edges
        float3 room = fill * (1 - ln) + LINE_COLOR * ln;
        if (_Ink > 0)
        {
            float crowd;
            float ink = InkLine(px, false, crowd);
            room = room * (1 - ink) + lerp(lerp(INK_COLOR, INK_LIGHT, _InkLight), LINE_COLOR * 1.25, crowd) * ink;
        }
        room = clamp(room, 0, 255);

        // person plates over the room: alpha and colour from the magenta / green pair
        float3 m = At(_PlateM, px).rgb * 255;
        float3 g = At(_PlateG, px).rgb * 255;
        float alpha = saturate(1 - (abs(m.r - g.r) + abs(m.g - g.g) + abs(m.b - g.b)) / 3 / 255);
        float3 fg = clamp((m - (1 - alpha) * float3(255, 0, 255)) / max(alpha, 1e-3), 0, 255);
        float3 result = room * (1 - alpha) + fg * alpha + Grain(px) * 2.0;
        return float4(floor(clamp(result, 0, 255)) / 255, 1);
    }
    float4 fragCheck(v2f_img i) : SV_Target
    {
        float3 d = abs(tex2Dlod(_MainTex, float4(i.uv, 0, 0)).rgb - tex2Dlod(_PlateG, float4(i.uv, 0, 0)).rgb);
        return float4((d.r + d.g + d.b) / 3, 0, 0, 1);
    }

    // ---- Per-frame passes for the head-office room (order scratch/dec097/soft-room/order-hq2-runtime.md, design rt-rooms-design.md 2-3, 2-6, 2-7).
    // Passes 0-4 above stay as they are (board / meeting output must not change by a single byte).
    //   5 blur x, 6 blur y: as 1 / 2 with sigma and reach divided by _Scale
    //   7 final: as 3 with the patterns read in 1920-pixel units (pv = pixel centre * _Scale + _Offset) and one premultiplied plate (_Plate)
    //   8 plate: the person plate drawn once over the id depth, premultiplied (RoomRough.DrawPlates)
    // _Scale = 1920 / width (the script's values are 1920 pixels). _Offset = camera rotation in 1920 pixels, so the wobble and the hatching
    // move with the room instead of sticking to the screen. The paper grain stays on the screen (it is the paper).
    sampler2D _Plate;
    sampler2D _PlateTex;
    float4 _PlateTex_ST;
    float _Alpha;
    // 線のゆがみの強さ（WOB1・1 が今の絵）。段 7 の揺らぎの項だけに掛ける（RoomRough.cs が渡す）
    float _Wobble;

    float2 PvOf(float2 px)
    {
        return (px + 0.5) * _Scale - 0.5 + _Offset.xy;
    }

    float NoiseHq(float2 pv, float cell, float4 ch, float2 off)
    {
        float2 size = _Size.xy * _Scale;
        float2 grid = floor(size / cell) + 3;
        float2 g = (pv + 0.5) * grid / size - 0.5;
        float2 i = floor(g);
        float2 f = g - i;
        f = f * f * (3 - 2 * f);
        float v = dot(tex2Dlod(_Noise, float4((i + f + off + 0.5) / 256, 0, 0)), ch);
        return (v - 0.5) * 6 * NOISE_SCALE;
    }

    // MaxFilter(3) at 1920 is 1.5 pixels at 960: 2x2 when _Scale > 1.5
    float ThickHq(float2 px)
    {
        float2 q = clamp(floor(px + 0.5), 0, _Size.xy - 1);
        float lo = _Scale > 1.5 ? 0 : -1;
        float m = 0;
        for (int y = -1; y <= 1; y++)
        {
            for (int x = -1; x <= 1; x++)
            {
                if (x >= lo && y >= lo) m = max(m, PencilEdge(At(_Edge, clamp(q + float2(x, y), 0, _Size.xy - 1))));
            }
        }
        return m;
    }

    float4 BlurHq(float2 uv, float2 stepV)
    {
        float2 px = PxOf(uv);
        float2 sigma2 = float2(36, 25) / (_Scale * _Scale);
        float reach = 18 / _Scale;
        float2 sum = 0;
        float2 weight = 0;
        for (int t = -18; t <= 18; t++)
        {
            if (abs(t) <= reach)
            {
                float2 q = clamp(px + stepV * t, 0, _Size.xy - 1);
                float2 w = exp(-(t * t) / (2 * sigma2));
                sum += At(_MainTex, q).rg * w;
                weight += w;
            }
        }
        return float4(sum / weight, 0, 1);
    }

    float4 fragBlurXHq(v2f_img i) : SV_Target
    {
        return BlurHq(i.uv, float2(1, 0));
    }

    float4 fragBlurYHq(v2f_img i) : SV_Target
    {
        return BlurHq(i.uv, float2(0, 1));
    }

    float4 fragFinalHq(v2f_img i) : SV_Target
    {
        const float4 R = float4(1, 0, 0, 0);
        const float4 G = float4(0, 1, 0, 0);
        const float4 B = float4(0, 0, 1, 0);
        float2 px = PxOf(i.uv);
        float2 pv = PvOf(px);
        // a line 1.5 pixels wide at 1920 breaks into dots at 960; keep it one screen pixel wide
        float lineW = max(1.5, _Scale);
        float id = IdAt(px);
        float4 stroke = Lut(id, 1);
        float keep = stroke.a > 0.5 ? 1 : 0;
        float3 lit = At(_MainTex, px).rgb * 255;
        float3 fill = keep > 0 ? lit : Lut(id, 0).rgb * 255;

        float2 sm = At(_Smooth, px).rg;
        float smoothV = Byte(sm.r) / 128;
        float shadow = (1 - keep) * (smoothV < 0.90 ? 1 : 0);
        float light = (1 - keep) * (smoothV > 1.10 ? 1 : 0);
        fill = lerp(fill, fill + (255 - fill) * 0.16, light);
        fill = lerp(fill, fill * float3(0.86, 0.85, 0.92), shadow);
        float gray = (fill.r + fill.g + fill.b) / 3;
        fill = gray + (fill - gray) * 0.95;
        fill = fill * 0.94 + 255 * (1 - 0.94);

        fill *= 1 + 0.014 * NoiseHq(pv, 80, R, float2(0, 0)) + 0.014 * 0.5 * NoiseHq(pv, 22, R, float2(128, 0));
        fill *= 1 - 0.09 * saturate(sm.g * 2.5);

        float u = pv.x * 0.82 + pv.y * 0.57 + NoiseHq(pv, 40, R, float2(0, 128)) * 2.5;
        float hatch = (Mod(u, 12) < lineW ? 1 : 0) * (NoiseHq(pv, 36, R, float2(128, 128)) > -0.35 ? 1 : 0) * shadow;
        fill = fill * (1 - 0.90 * hatch) + LINE_COLOR * (0.90 * hatch) * 0.55;

        float op = Byte(stroke.b) / 100;
        if (op > 0)
        {
            float a = radians(Byte(stroke.r));
            float gap = Byte(stroke.g);
            float us = pv.x * sin(a) + pv.y * cos(a) + NoiseHq(pv, 50, G, float2(0, 0)) * 3.0;
            float s = (Mod(us, gap) < lineW ? 1 : 0) * (NoiseHq(pv, 28, G, float2(128, 0)) > 0.05 ? 1 : 0) * op * 0.30;
            fill = fill * (1 - s) + LINE_COLOR * s;
        }

        // the wobble is in 1920 pixels; the edge picture is in screen pixels
        // _Wobble leads the product: at 1.0 the arithmetic is the same as before (byte-identical picture); the (2, -2) double-line offset is not scaled
        float2 d1 = float2(NoiseHq(pv, 48, G, float2(0, 128)), NoiseHq(pv, 48, G, float2(128, 128))) * _Wobble * 2.0 / _Scale;
        float2 d2 = (float2(NoiseHq(pv, 70, B, float2(0, 0)), NoiseHq(pv, 70, B, float2(128, 0))) * _Wobble * 2.0 * 1.4 + float2(2, -2)) / _Scale;
        float l1 = ThickHq(px + d1);
        float l2 = ThickHq(px + d2) * 0.45;
        float ln = saturate(l1 + l2) * clamp(0.7 + 0.45 * NoiseHq(pv, 90, B, float2(0, 128)), 0.2, 1.0) * 0.80;
        // the pencil line on the pencil edges, then the ink line on the ink edges
        float3 room = fill * (1 - ln) + LINE_COLOR * ln;
        if (_Ink > 0)
        {
            float crowd;
            float ink = InkLine(px, true, crowd);
            room = room * (1 - ink) + lerp(lerp(INK_COLOR, INK_LIGHT, _InkLight), LINE_COLOR * 1.25, crowd) * ink;
        }
        room = clamp(room, 0, 255);

        // plates_over with a premultiplied plate: room * (1 - a) + colour * a
        float4 plate = At(_Plate, px);
        float3 result = room * (1 - plate.a) + plate.rgb * 255 + Grain(px) * 2.0;
        return float4(floor(clamp(result, 0, 255)) / 255, 1);
    }

    struct appdataPlate
    {
        float4 vertex : POSITION;
        float2 uv : TEXCOORD0;
    };

    struct v2fPlate
    {
        float4 pos : SV_POSITION;
        float2 uv : TEXCOORD0;
    };

    v2fPlate vertPlate(appdataPlate v)
    {
        v2fPlate o;
        o.pos = UnityObjectToClipPos(v.vertex);
        o.uv = TRANSFORM_TEX(v.uv, _PlateTex);
        return o;
    }

    // Same picture and alpha as RoomFade (_MainTex * _Alpha), written premultiplied
    float4 fragPlate(v2fPlate i) : SV_Target
    {
        float4 c = tex2D(_PlateTex, i.uv);
        float a = c.a * _Alpha;
        return float4(c.rgb * a, a);
    }
    ENDCG

    SubShader
    {
        Cull Off ZWrite Off ZTest Always
        Pass
        {
            CGPROGRAM
            #pragma vertex vert_img
            #pragma fragment fragPrep
            #pragma target 3.0
            ENDCG
        }
        Pass
        {
            CGPROGRAM
            #pragma vertex vert_img
            #pragma fragment fragBlurX
            #pragma target 3.0
            ENDCG
        }
        Pass
        {
            CGPROGRAM
            #pragma vertex vert_img
            #pragma fragment fragBlurY
            #pragma target 3.0
            ENDCG
        }
        Pass
        {
            CGPROGRAM
            #pragma vertex vert_img
            #pragma fragment fragFinal
            #pragma target 3.0
            ENDCG
        }
        Pass
        {
            CGPROGRAM
            #pragma vertex vert_img
            #pragma fragment fragCheck
            #pragma target 3.0
            ENDCG
        }
        Pass
        {
            CGPROGRAM
            #pragma vertex vert_img
            #pragma fragment fragBlurXHq
            #pragma target 3.0
            ENDCG
        }
        Pass
        {
            CGPROGRAM
            #pragma vertex vert_img
            #pragma fragment fragBlurYHq
            #pragma target 3.0
            ENDCG
        }
        Pass
        {
            CGPROGRAM
            #pragma vertex vert_img
            #pragma fragment fragFinalHq
            #pragma target 3.0
            ENDCG
        }
        Pass
        {
            ZTest LEqual
            ZWrite Off
            Cull Off
            Blend One OneMinusSrcAlpha
            CGPROGRAM
            #pragma vertex vertPlate
            #pragma fragment fragPlate
            #pragma target 3.0
            ENDCG
        }
    }
}
