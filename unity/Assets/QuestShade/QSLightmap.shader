// Lightens the shadows painted into a level's own light textures (lightmaps). Run once per texture when a level loads.
Shader "Hidden/QuestShade/Lightmap"
{
    Properties { _MainTex ("", 2D) = "black" {} }
    SubShader
    {
        ZTest Always ZWrite Off Cull Off
        HLSLINCLUDE
        #pragma target 3.0
        #include "UnityCG.cginc"
        sampler2D _MainTex, _QS_LmMean;
        float _QS_LmK; // how much: 0..1
        struct V { float4 p : SV_POSITION; float2 uv : TEXCOORD0; };
        V vert(appdata_img i) { V o; o.p = UnityObjectToClipPos(i.vertex); o.uv = i.texcoord; return o; }
        float L(float3 c) { return dot(c, float3(0.3, 0.6, 0.1)); }
        ENDHLSL
        // 0: one square of the texture: sum of the light, how much of it is used at all, sum of alpha
        Pass
        {
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            float4 frag(V i) : SV_Target
            {
                float3 s = 0;
                for (int y = 0; y < 8; y++) for (int x = 0; x < 8; x++)
                {
                    float4 c = tex2Dlod(_MainTex, float4(i.uv + (float2(x, y) - 3.5) / 8 / 16, 0, 0));
                    float l = L(c.rgb); float on = l > 0.002 ? 1 : 0;
                    s += float3(min(l, 8) * on, on, c.a * on);
                }
                return float4(s / 64, 1);
            }
            ENDHLSL
        }
        // 1: the whole texture: its normal brightness
        Pass
        {
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            float4 frag(V i) : SV_Target
            {
                float3 s = 0;
                for (int y = 0; y < 16; y++) for (int x = 0; x < 16; x++) s += tex2Dlod(_MainTex, float4((x + 0.5) / 16, (y + 0.5) / 16, 0, 0)).rgb;
                return s.y < 0.01 ? float4(0, 0, 1, 1) : float4(s.x / s.y, s.y / 256, s.z / s.y, 1);
            }
            ENDHLSL
        }
        // 2: everything darker than normal moves towards it; what is already lit stays exactly the same
        Pass
        {
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            float4 frag(V i) : SV_Target
            {
                float4 c = tex2D(_MainTex, i.uv);
                float3 m = tex2Dlod(_QS_LmMean, float4(0.5, 0.5, 0, 0)).rgb;
                float l = L(c.rgb);
                if (m.x <= 0 || l >= m.x || l < 1e-5) return c;
                float gain = min(pow(m.x / l, _QS_LmK * 0.7), 5);
                c.rgb *= gain;
                return c;
            }
            ENDHLSL
        }
        // 3: the shadow mask: where the sun's painted shadows are in levels with a real sun. 1 = in the sun, which stays 1.
        Pass
        {
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            float4 frag(V i) : SV_Target { return lerp(tex2D(_MainTex, i.uv), 1, _QS_LmK * 0.35); }
            ENDHLSL
        }
    }
}
