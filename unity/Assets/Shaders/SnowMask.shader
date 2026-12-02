// Writes _MaskValue (1 = no snow, 0.5 = no roof blanket) where the object is visible (depth-tested against the scene), so the snow skips them.
Shader "LetItSnow/SnowMask"
{
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" }
        Pass
        {
            Name "SnowMask"
            ZTest LEqual ZWrite Off Cull Off
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            float4 Vert(float3 pos : POSITION) : SV_POSITION { return TransformObjectToHClip(pos); }
            float _MaskValue;
            half4 Frag() : SV_Target { return _MaskValue; }
            ENDHLSL
        }
    }
}
