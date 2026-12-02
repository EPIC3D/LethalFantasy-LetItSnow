// Writes the world height of what it draws (roof meshes seen from above) into a float map:
// r = height, a = -1e6 (no "rebuilt" time). The depth test keeps the highest surface.
Shader "LetItSnow/HeightWrite"
{
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" }
        Pass
        {
            ZTest LEqual ZWrite On Cull Off
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            struct V { float4 pos : SV_POSITION; float y : TEXCOORD0; };
            V Vert(float3 p : POSITION)
            {
                V o;
                float3 w = TransformObjectToWorld(p);
                o.pos = mul(UNITY_MATRIX_VP, float4(w, 1));
                o.y = w.y;
                return o;
            }
            float4 Frag(V i) : SV_Target { return float4(i.y, 0, 0, -1e6); }
            ENDHLSL
        }
    }
}
