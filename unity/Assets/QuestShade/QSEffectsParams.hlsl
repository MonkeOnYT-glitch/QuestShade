#ifndef QS_EFFECT_PARAMS_INCLUDED
#define QS_EFFECT_PARAMS_INCLUDED
TEXTURE2D(_QS_Lut);          SAMPLER(sampler_QS_Lut);
float4 _QS_LutParams;
float4 _QS_Tone;
float4 _QS_Vignette;
float4 _QS_VignetteColor;
float4 _QS_VignetteCenter;
float4 _QS_Sharpen;
float4 _QS_CA;
float4 _QS_Distort;
float4 _QS_Grain;
float4 _QS_Scan;
float4 _QS_Glitch;
float4 _QS_Noise;
float4 _QS_Posterize;
float4 _QS_Time;
float4 _QS_Curve;
float4 _QS_Hurt;
float4 _QS_SrcTexel;
float4 _QS_Overlay; // x: which (1 war, 2 concussed, 3 night vision, 4 frost, 5 underwater, 6 old film, 7 blood), y: strength, z: 1 = in the headset
TEXTURE2D(_QS_OvTex);        SAMPLER(sampler_QS_OvTex);  // this overlay's detail map
TEXTURE2D(_QS_OvTile);       SAMPLER(sampler_QS_OvTile); // repeating: r water light, g film dirt, b film grain, a floating specks

#endif
