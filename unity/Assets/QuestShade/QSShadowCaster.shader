// Draws shadow casters (copies of the player body, held items, nearby NPCs/props) into QuestShade's own shadow map.
// Brings its own matrix, so it needs no camera. Writes the distance along the light direction in metres; the closest caster wins.
Shader "Hidden/QuestShade/ShadowCaster"
{
    Properties
    {
        _MainTex ("Cutout texture", 2D) = "white" {}
        _QS_Clip ("Cutout", Float) = 0
    }
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" "RenderType" = "Opaque" "Queue" = "Geometry" }
        HLSLINCLUDE
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            CBUFFER_START(UnityPerMaterial)
            float4 _MainTex_ST;
            half _QS_Clip;
            CBUFFER_END
            TEXTURE2D(_MainTex); SAMPLER(sampler_MainTex);
            float4 _QS_SMOrigin;   // xyz: shadow map origin (light-side end of the box)
            float4 _QS_SMDir;      // xyz: light direction (normalized)
            float4x4 _QS_SWVP;
            float _QS_SMZoom;       // 1: drawing the close-up half of the map now
            float4 _QS_SMZoomAt;    // xy: its middle, z: how much closer
            float4 _QS_SMPlace;     // where in the packed map this part goes: xy: size - 1, zw: shift. All 0: not packed
            float _QS_SMMode;       // 0: distance along the light direction (sun), 1: distance from the light (flashlight)
            struct Attributes { float4 positionOS : POSITION; float2 uv : TEXCOORD0; };
            struct Varyings { float4 positionCS : SV_POSITION; float2 uv : TEXCOORD0; float dist : TEXCOORD1; };
            Varyings VertWorld(float3 w, float2 uv)
            {
                Varyings o;
                o.positionCS = mul(_QS_SWVP, float4(w, 1));
                if (_QS_SMZoom > 0.5) o.positionCS.xy = (o.positionCS.xy - _QS_SMZoomAt.xy) * _QS_SMZoomAt.z;
                o.positionCS.xy = o.positionCS.xy * (1 + _QS_SMPlace.xy) + _QS_SMPlace.zw * o.positionCS.w;
                o.uv = uv * _MainTex_ST.xy + _MainTex_ST.zw;
                o.dist = _QS_SMMode > 0.5 ? length(w - _QS_SMOrigin.xyz) : dot(w - _QS_SMOrigin.xyz, _QS_SMDir.xyz);
                return o;
            }
            Varyings Vert(Attributes i)
            {
                return VertWorld(TransformObjectToWorld(i.positionOS.xyz), i.uv);
            }
            float4 Frag(Varyings i) : SV_Target
            {
            #if defined(QS_CLIP)
                clip(SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, i.uv).a - _QS_Clip);
            #endif
                return float4(i.dist, 0, 0, 1);
            }
            // 8 mm bigger all around: at the very edge of an arm or leg the map would otherwise only hold the part in front of it, a hair-thin dark line.
            struct FarAttributes { float4 positionOS : POSITION; float2 uv : TEXCOORD0; float3 normalOS : NORMAL; };
            Varyings VertFar(FarAttributes i)
            {
                float3 n = TransformObjectToWorldDir(i.normalOS, false);
                float3 w = TransformObjectToWorld(i.positionOS.xyz) + n * (0.008 / max(length(n), 1e-4));
                return VertWorld(w, i.uv);
            }
            float4 FragFar(Varyings i) : SV_Target { return Frag(i) + float4(0.02, 0, 0, 0); }
        ENDHLSL
        // Keeps the nearest, also next to the NPCs that are in the map already (those aren't in the depth buffer any more).
        Pass
        {
            ZWrite On
            ZTest LEqual
            Cull Off
            BlendOp Min
            Blend One One
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_local_fragment _ QS_CLIP
            ENDHLSL
        }
        // NPCs: their far side instead of the near one. Everything behind them gets their shadow, and nothing of themselves does.
        // Drawn first, into a depth buffer that was cleared to "right in front".
        Pass
        {
            ZWrite On
            ZTest GEqual
            Cull Off
            HLSLPROGRAM
            #pragma vertex VertFar
            #pragma fragment FragFar
            #pragma multi_compile_local_fragment _ QS_CLIP
            ENDHLSL
        }
    }
}
