Shader "CozyOffice/RoundedPaper"
{
    Properties
    {
        [HDR] _OutlineColor("Outline", Color) = (0, 8, 6, 1)
        _WidthPixels("Width", Float) = 6
        _Softness("Edge softness", Float) = 1.25
        _Sheet("Local center XZ and half size XZ", Vector) = (0,0,0.5,0.5)
    }
    SubShader
    {
        Tags { "DisableBatching"="True" "RenderPipeline"="UniversalPipeline" "Queue"="Transparent+5" "RenderType"="Transparent" }
        Pass
        {
            Tags { "LightMode"="SRPDefaultUnlit" }
            Cull Off
            ZWrite Off
            ZTest LEqual
            Blend SrcAlpha OneMinusSrcAlpha
            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            CBUFFER_START(UnityPerMaterial)
                float4 _OutlineColor;
                float4 _Sheet;
                float _WidthPixels;
                float _Softness;
            CBUFFER_END
            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float4 ab : TEXCOORD0;
                float4 cd : TEXCOORD1;
                float4 projected : TEXCOORD2;
                float2 local : TEXCOORD3;
            };

            float2 Corner(float2 signXZ, float height)
            {
                float2 xz = _Sheet.xy + signXZ * _Sheet.zw;
                float4 c = TransformObjectToHClip(float3(xz.x, height, xz.y));
                return c.xy * (0.5 * _ScaledScreenParams.xy) / max(c.w, 0.00001);
            }

            Varyings Vert(float3 positionOS : POSITION)
            {
                Varyings o;
                o.positionCS = TransformObjectToHClip(positionOS);
                o.projected = o.positionCS;
                o.local = (positionOS.xz - _Sheet.xy) / _Sheet.zw;
                float y = positionOS.y;
                o.ab = float4(Corner(float2(-1,-1), y), Corner(float2(1,-1), y));
                o.cd = float4(Corner(float2(1,1), y), Corner(float2(-1,1), y));
                return o;
            }

            // Clamping to the endpoints gives the outside corners circular arcs.
            float SegmentSquared(float2 p, float2 a, float2 b)
            {
                float2 edge = b - a;
                float t = saturate(dot(p-a, edge) / max(dot(edge,edge), 0.00001));
                float2 v = p - a - t * edge;
                return dot(v,v);
            }

            float4 Frag(Varyings i) : SV_Target
            {
                float2 p = i.projected.xy * (0.5 * _ScaledScreenParams.xy) / max(i.projected.w, 0.00001);
                float d = sqrt(min(
                    min(SegmentSquared(p,i.ab.xy,i.ab.zw), SegmentSquared(p,i.ab.zw,i.cd.xy)),
                    min(SegmentSquared(p,i.cd.xy,i.cd.zw), SegmentSquared(p,i.cd.zw,i.ab.xy))));
                if (max(abs(i.local.x),abs(i.local.y)) < 1.0) d = -d;
                float band = smoothstep(-0.6, 0.4, d) *
                    (1.0 - smoothstep(_WidthPixels - 0.5 * _Softness, _WidthPixels + 0.5 * _Softness, d));
                return float4(_OutlineColor.rgb, band);
            }
            ENDHLSL
        }
    }
}
