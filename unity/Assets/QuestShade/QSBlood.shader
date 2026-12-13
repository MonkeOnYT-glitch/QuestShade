// Blood splashes and stains in any colour, with glow. Replaces the game's material, whose particles force everything red.
Shader "Hidden/QuestShade/Blood"
{
    Properties
    {
        _BaseMap ("Shape", 2D) = "white" {}
        _QS_BloodTint ("Colour", Vector) = (1, 0, 0, 1)
        _QS_BloodGlow ("Glow", Float) = 0
        _QS_BloodOwn ("1 = the picture has its own colours", Float) = 0
    }
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" "RenderType" = "TransparentCutout" "Queue" = "AlphaTest" }
        Pass
        {
            Tags { "LightMode" = "UniversalForward" }
            Cull Off ZWrite On Offset -1, -1
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            TEXTURE2D(_BaseMap); SAMPLER(sampler_BaseMap);
            CBUFFER_START(UnityPerMaterial)
            float4 _BaseMap_TexelSize;
            float4 _QS_BloodTint;
            float _QS_BloodGlow, _QS_BloodOwn;
            CBUFFER_END
            struct A { float4 positionOS : POSITION; float3 normalOS : NORMAL; half4 color : COLOR; float2 uv : TEXCOORD0; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct V { float4 positionCS : SV_POSITION; float2 uv : TEXCOORD0; float3 n : TEXCOORD1; float3 w : TEXCOORD2; half a : TEXCOORD3; UNITY_VERTEX_OUTPUT_STEREO };
            V Vert(A i)
            {
                V o = (V)0;
                UNITY_SETUP_INSTANCE_ID(i);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.w = TransformObjectToWorld(i.positionOS.xyz);
                o.positionCS = TransformWorldToHClip(o.w);
                o.uv = i.uv; o.n = TransformObjectToWorldNormal(i.normalOS); o.a = i.color.a;
                return o;
            }
            half Thick(float2 uv) { return SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, uv).a; }
            half4 Frag(V i) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                half4 s = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, i.uv);
                half a = s.a * i.a;
                clip(a - 0.25);
                // Thin edges let light through, thick middles are deeper. The surface bulges where it is thick, so it shines like liquid.
                half3 col = _QS_BloodOwn > 0.5 ? s.rgb : _QS_BloodTint.rgb * lerp(1.15, 0.6, saturate(a)) * (0.55 + 0.45 * s.g);
                float2 px = _BaseMap_TexelSize.xy * 2;
                half2 g = half2(Thick(i.uv + float2(px.x, 0)) - s.a, Thick(i.uv + float2(0, px.y)) - s.a);
                float3 v = normalize(GetCameraPositionWS() - i.w);
                float3 n = normalize(i.n + 1e-5); n = dot(n, v) < 0 ? -n : n;
                float3 t = normalize(cross(n, abs(n.y) < 0.9 ? float3(0, 1, 0) : float3(1, 0, 0))), b = cross(n, t);
                n = normalize(n - (t * g.x + b * g.y) * 1.6);
                Light l = GetMainLight();
                half3 amb = max(SampleSH(n), 0.04);
                half3 lit = amb + l.color * saturate(dot(n, l.direction));
                half spec = pow(saturate(dot(n, normalize(l.direction + v))), 60);
                half fres = pow(1 - saturate(dot(n, v)), 4);
                // The glow comes from inside: strongest where the liquid is thin or faces you, so ridges and drops stay readable.
                half3 base = _QS_BloodOwn > 0.5 ? s.rgb : _QS_BloodTint.rgb;
                half relief = saturate(0.5 + dot(g, half2(-1.0, 1.0)) * 3.0);
                half inner = lerp(0.95, 0.4, saturate(a) * (0.35 + 0.65 * s.g)) * lerp(0.45, 1.5, relief);
                half3 glow = base * _QS_BloodGlow * inner;
                glow += dot(glow, half3(0.2, 0.7, 0.1)) * 0.10 * relief; // the hottest parts lean towards white
                return half4(col * lit + glow + l.color * spec * 0.5 + amb * fres * 0.35, 1);
            }
            ENDHLSL
        }
    }
}
