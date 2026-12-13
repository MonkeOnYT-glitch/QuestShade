// Prepares blood pictures: lays your own one out, or takes the metal out of the game's wound ramp.
Shader "Hidden/QuestShade/BloodPaint"
{
    Properties
    {
        _MainTex ("Source", 2D) = "white" {}
        _QS_BloodMode ("1 = own picture, 2 = wound ramp", Float) = 1
        _QS_BloodTile ("Copies per side", Float) = 1
    }
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" }
        Pass
        {
            ZTest Always ZWrite Off Cull Off
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            TEXTURE2D(_MainTex); SAMPLER(sampler_MainTex);
            float _QS_BloodMode, _QS_BloodTile;
            struct A { float4 positionOS : POSITION; float2 uv : TEXCOORD0; };
            struct V { float4 positionCS : SV_POSITION; float2 uv : TEXCOORD0; };
            V Vert(A i) { V o; o.positionCS = TransformObjectToHClip(i.positionOS.xyz); o.uv = i.uv; return o; }
            half4 Frag(V i) : SV_Target
            {
                half4 s = SAMPLE_TEXTURE2D_LOD(_MainTex, sampler_MainTex, frac(i.uv * max(_QS_BloodTile, 1)), 0);
                if (_QS_BloodMode > 1.5) return half4(0, 1, 0.55, s.a); // metal, light, smoothness, shape
                return s;
            }
            ENDHLSL
        }
    }
}
