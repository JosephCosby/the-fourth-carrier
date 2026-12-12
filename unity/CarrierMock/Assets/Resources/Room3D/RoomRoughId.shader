// Reason: order scratch/dec097/soft-room/order-rough-runtime.md (runtime rough pass, part-id picture).
// Replacement shader for Camera.RenderWithShader(.., "RenderType"). The part id is in the vertex colour (RoomRough.Tag, set before
// StaticBatchingUtility.Combine). Vertex alpha 0 marks the person plates and name cards, which stay out of the id picture.
// No keywords (build 359: runtime-enabled keywords are stripped from the WebGL build).
Shader "Hidden/Carrier/RoomRoughId"
{
    Properties
    {
        _MainTex ("Texture", 2D) = "white" {}
        _Color ("Color", Color) = (1, 1, 1, 1)
        _Cutoff ("Alpha Cutoff", Range(0, 1)) = 0.5
    }
    CGINCLUDE
    #include "UnityCG.cginc"
    sampler2D _MainTex;
    float4 _MainTex_ST;
    float4 _Color;
    float _Cutoff;

    struct appdata
    {
        float4 vertex : POSITION;
        float4 color : COLOR;
        float2 uv : TEXCOORD0;
    };

    struct v2f
    {
        float4 pos : SV_POSITION;
        float4 color : TEXCOORD1;
        float2 uv : TEXCOORD0;
    };

    v2f vert(appdata v)
    {
        v2f o;
        o.pos = UnityObjectToClipPos(v.vertex);
        o.color = v.color;
        o.uv = TRANSFORM_TEX(v.uv, _MainTex);
        return o;
    }

    float4 fragOpaque(v2f i) : SV_Target
    {
        clip(i.color.a - 0.5);
        return float4(i.color.rgb, 1);
    }

    float4 fragCutout(v2f i) : SV_Target
    {
        clip(i.color.a - 0.5);
        clip(tex2D(_MainTex, i.uv).a * _Color.a - _Cutoff);
        return float4(i.color.rgb, 1);
    }

    float4 fragTransparent(v2f i) : SV_Target
    {
        clip(i.color.a - 0.5);
        clip(tex2D(_MainTex, i.uv).a * _Color.a - 0.5);
        return float4(i.color.rgb, 1);
    }
    ENDCG

    SubShader
    {
        Tags { "RenderType" = "Opaque" }
        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment fragOpaque
            #pragma target 3.0
            ENDCG
        }
    }
    SubShader
    {
        Tags { "RenderType" = "TransparentCutout" }
        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment fragCutout
            #pragma target 3.0
            ENDCG
        }
    }
    SubShader
    {
        Tags { "RenderType" = "Transparent" }
        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment fragTransparent
            #pragma target 3.0
            ENDCG
        }
    }
}
