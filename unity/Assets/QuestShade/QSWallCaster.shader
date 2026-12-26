// Draws the level's own walls, floors and fixed objects into QuestShade's wall shadow map (distance along the sun's direction, metres).
// It brings its own matrix, so it can be drawn at any moment, outside of any camera.
Shader "Hidden/QuestShade/WallCaster"
{
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" "RenderType" = "Opaque" "Queue" = "Geometry" }
        // The map is drawn in portions, a few objects a frame, each on top of the ones before: the nearest is kept, no depth buffer needed.
        Pass
        {
            ZWrite Off
            ZTest Always
            Cull Off
            BlendOp Min
            Blend One One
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
        // Flashlight: distance from the light, added to a map that already holds your hands and props. Keeps the nearest of the two.
        Pass
        {
            ZWrite Off
            ZTest Always
            BlendOp Min
            Blend One One
            Cull Off
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            float4x4 _QS_SWVP;
            float4 _QS_SWDraw;  // xyz: map origin (light-side end of the box), w: nothing above this height casts (the ceiling over you)
            float4 _QS_SWDir;   // xyz: light direction
            struct Attributes { float4 positionOS : POSITION; };
            struct Varyings { float4 positionCS : SV_POSITION; float3 d : TEXCOORD0; };
            Varyings Vert(Attributes i)
            {
                Varyings o;
                float3 w = TransformObjectToWorld(i.positionOS.xyz);
                o.positionCS = mul(_QS_SWVP, float4(w, 1));
                o.d = w - _QS_SWDraw.xyz;
                return o;
            }
            float4 Frag(Varyings i) : SV_Target
            {
                // A little further away where the surface runs steeply along the beam, so it doesn't put stripes on itself.
                float d = length(i.d);
                return float4(d + min((abs(ddx(d)) + abs(ddy(d))) * 1.5, 0.6), 0, 0, 1);
            }
            ENDHLSL
        }
    }
}
