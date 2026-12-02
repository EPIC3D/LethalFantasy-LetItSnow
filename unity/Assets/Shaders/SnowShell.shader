// 3D snow on roofs: the roof's own mesh drawn again, its sky-facing faces lifted by the snow depth,
// everything else clipped. Follows the real tiles (the sky map's roof colliders are too blocky).
Shader "LetItSnow/SnowShell"
{
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" "RenderType" = "Opaque" "Queue" = "Geometry+10" }

        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

        TEXTURE2D(_SnowOcc); SAMPLER(sampler_SnowOcc);
        float4 _SnowOccRect;
        float _RoofLift;
        float _SnowDepth, _Coverage, _SunMelt, _Snowfall, _SnowNow;
        float4 _SnowColor;

        struct A { float4 pos : POSITION; float3 n : NORMAL; };
        struct V { float4 pos : SV_POSITION; float3 n : TEXCOORD0; float3 wp : TEXCOORD1; float k : TEXCOORD2; float below : TEXCOORD3; };

        V Vert(A i)
        {
            V o;
            float3 wp = TransformObjectToWorld(i.pos.xyz);
            float3 n = normalize(TransformObjectToWorldNormal(i.n));
            float k = _Coverage;
            // how far from the sky's top surface this point is: gable walls, posts and beams under the roof are
            // deep below it, gable beams past the roof's collider stick up far above the ground there - both cut away;
            // the tiles and their edges are at the top surface
            float2 ouv = (wp.xz - _SnowOccRect.xy) / _SnowOccRect.z;
            float topY = SAMPLE_TEXTURE2D_LOD(_SnowOcc, sampler_SnowOcc, ouv, 0).r;
            o.below = (_SnowOccRect.w > 0.5 && all(ouv > 0) && all(ouv < 1)) ? topY - wp.y : 0;
            // rebuilt houses stay bare until fresh snow falls (time stored in the sky map)
            float2 uv = (wp.xz - _SnowOccRect.xy) / _SnowOccRect.z;
            if (_SnowOccRect.w > 0.5 && all(uv > 0) && all(uv < 1))
            {
                float t = SAMPLE_TEXTURE2D_LOD(_SnowOcc, sampler_SnowOcc, uv, 0).a;
                if (t > -1e5) k *= saturate((_SnowNow - t) * _Snowfall);
            }
            // the whole tile copy rises evenly (like risen dough), so its sides stay closed; a little puffed out
            wp += float3(0, 1, 0) * _RoofLift * step(0.05, k) + n * (0.02 + 0.03 * saturate(n.y));
            o.pos = TransformWorldToHClip(wp);
            o.n = n; o.wp = wp; o.k = k;
            return o;
        }
        ENDHLSL

        Pass
        {
            Name "SnowShell"
            Tags { "LightMode" = "UniversalForward" }
            ZWrite On Cull Back
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile_fragment _ _SHADOWS_SOFT
            float Hash(float2 p) { return frac(sin(dot(p, float2(127.1, 311.7))) * 43758.5453); }
            half4 Frag(V i) : SV_Target
            {
                clip(i.k - 0.05); clip(0.5 - abs(i.below));
                clip(i.n.y + 0.3);   // undersides stay roof
                float3 n = normalize(float3(0, 1, 0) * 0.6 + normalize(i.n) * 0.4);   // a softer, more level top
                Light L = GetMainLight(TransformWorldToShadowCoord(i.wp));
                float sh = L.shadowAttenuation;
                half3 lit = SampleSH(n) * 0.9 + L.color * saturate(dot(n, L.direction)) * sh;
                lit = max(lit, 0.3 * Luminance(L.color) + 0.15);
                float g = step(0.995, Hash(floor(i.wp.xz * 40))) * sh;
                return half4(_SnowColor.rgb * lit + g * 0.6, 1);
            }
            ENDHLSL
        }

        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode" = "DepthOnly" }
            ZWrite On ColorMask R Cull Back
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment FragD
            half FragD(V i) : SV_Target { clip(i.k - 0.05); clip(0.5 - abs(i.below)); return 0; }
            ENDHLSL
        }

        Pass
        {
            Name "DepthNormals"
            Tags { "LightMode" = "DepthNormals" }
            ZWrite On Cull Back
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment FragDN
            half4 FragDN(V i) : SV_Target { clip(i.k - 0.05); clip(0.5 - abs(i.below)); return half4(normalize(i.n), 0); }
            ENDHLSL
        }
    }
}
