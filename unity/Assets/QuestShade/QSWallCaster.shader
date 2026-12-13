// Draws the level's own walls, floors and fixed objects into QuestShade's wall shadow map (distance along the sun's direction, metres).
// It brings its own matrix, so it can be drawn at any moment, outside of any camera.
Shader "Hidden/QuestShade/WallCaster"
{
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" "RenderType" = "Opaque" "Queue" = "Geometry" }
        Pass
        {
            ZWrite On
            ZTest LEqual
            Cull Off
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            float4x4 _QS_SWVP;
            float4 _QS_SWDraw;  // xyz: map origin (light-side end of the box), w: nothing above this height casts (the ceiling over you)
            float4 _QS_SWDir;   // xyz: light direction
            struct Attributes { float4 positionOS : POSITION; };
            struct Varyings { float4 positionCS : SV_POSITION; float2 d : TEXCOORD0; };
            Varyings Vert(Attributes i)
            {
                Varyings o;
                float3 w = TransformObjectToWorld(i.positionOS.xyz);
                o.positionCS = mul(_QS_SWVP, float4(w, 1));
                o.d = float2(dot(w - _QS_SWDraw.xyz, _QS_SWDir.xyz), _QS_SWDraw.w - w.y);
                return o;
            }
            float4 Frag(Varyings i) : SV_Target
            {
                clip(i.d.y);
                return float4(i.d.x, 0, 0, 1);
            }
            ENDHLSL
        }
    }
}
