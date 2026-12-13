// Draw a surface layer from the native liquid UVs while keeping the source material active.
struct SkinVertex {
    float4 position : POSITION;
    float3 normal : NORMAL;
    float2 uv : TEXCOORD0;
};

#if defined(KKUTS_TESS)
// Match the KKUTS Tess forward domain program's packed outputs up to the world normal.
struct SkinFragment {
    float4 position : SV_POSITION;
    float2 uv : TEXCOORD0;
    float2 uv1 : TEXCOORD1;
    float2 uv2 : TEXCOORD2;
    float2 uv3 : TEXCOORD3;
    float4 worldPosition : TEXCOORD4;
    float3 worldNormal : TEXCOORD5;
};
#elif defined(XUKMI_TESS)
// Match the installed forward domain program's register packing.
struct SkinFragment {
    float4 position : SV_POSITION;
    float4 vertexColor : COLOR;
    float2 uv : TEXCOORD0;
    float2 uv1 : TEXCOORD1;
    float2 uv2 : TEXCOORD2;
    float2 uv3 : TEXCOORD3;
#ifdef SHADOWS_SCREEN
    float4 shadow : TEXCOORD4;
#endif
    float4 worldPosition : TEXCOORD5;
    float3 worldNormal : TEXCOORD6;
    float4 worldTangent : TEXCOORD7;
    float3 worldBitangent : TEXCOORD8;
};
#else
struct SkinFragment {
    float4 position : SV_POSITION;
    float2 uv : TEXCOORD0;
    float3 worldNormal : TEXCOORD1;
};
#endif

#ifdef HAIR_VERTEX
cbuffer UnityPerDraw : register(b0) {
    column_major float4x4 unity_ObjectToWorld : packoffset(c0);
    column_major float4x4 unity_WorldToObject : packoffset(c4);
};
cbuffer UnityPerFrame : register(b1) {
    column_major float4x4 unity_MatrixVP : packoffset(c17);
};

SkinFragment main(SkinVertex input) {
    SkinFragment output;
    float4 world = mul(unity_ObjectToWorld, float4(input.position.xyz, 1.0));
    output.position = mul(unity_MatrixVP, world);
    output.uv = input.uv;
    output.worldNormal = mul(input.normal, (float3x3)unity_WorldToObject);
    return output;
}
#else
cbuffer SkinProjectionParams : register(b0) {
    // These two slots retain the overlay packer's common property names.
    float4 _HairProjectionX : packoffset(c0);  // Front upper/lower, back upper/lower.
    float4 _HairProjectionY : packoffset(c1);  // Face, Belly, bust U and V scale gains.
    float4 _HairJuiceColor : packoffset(c3);
    float4 _HairJuiceParams : packoffset(c4);
    float4 _HairSourceTex_ST : packoffset(c5);
    float4 _HairAlphaTex_ST : packoffset(c6);
    float4 _HairAlphaParams : packoffset(c7);
    float4 _HairPatternTex_ST : packoffset(c8);
    float4 _SkinMask_ST : packoffset(c9);
    float4 _InnerBustGain : packoffset(c10);
};
Texture2D _HairSourceTex : register(t0);
Texture2D _HairAlphaTex : register(t1);
Texture2D _HairPatternTex : register(t2);
Texture2D _SkinMask : register(t3);
Texture2D _BodyCumEyeMask : register(t4);
SamplerState sampler_HairSourceTex : register(s0);
SamplerState sampler_HairAlphaTex : register(s1);
SamplerState sampler_HairPatternTex : register(s2);
SamplerState sampler_SkinMask : register(s3);
SamplerState sampler_BodyCumEyeMask : register(s4);

#include "BustPatternWarp.hlsl"

#include "SkinJuiceCoverage.hlsl"

static const float ProjectionFlagSampleSourceAlpha = 1.0;
static const float ProjectionFlagSkinChannelCutout = 32.0;
static const float ProjectionFlagEyeMaskWriter = 64.0;

float4 main(SkinFragment input) : SV_Target {
    if (_HairJuiceParams.z == ProjectionFlagEyeMaskWriter) {
        float2 eyeUv = input.uv * _HairSourceTex_ST.xy + _HairSourceTex_ST.zw;
        clip(_HairSourceTex.Sample(sampler_HairSourceTex, eyeUv).a - .025);
        return 1.0;
    }
    if (_HairJuiceParams.x > .5) {
        uint width, height;
        _BodyCumEyeMask.GetDimensions(width, height);
        float2 eyeUv = input.position.xy / float2(width, height);
        clip(.5 - _BodyCumEyeMask.SampleLevel(sampler_BodyCumEyeMask, eyeUv, 0).r);
    }
    // The skin pass receives either cutout mode by itself.
    bool channelCutout = _HairJuiceParams.z == ProjectionFlagSkinChannelCutout;
    float sourceAlpha = 1.0;
    float2 cutoutUv = input.uv * _HairAlphaTex_ST.xy + _HairAlphaTex_ST.zw;
    if (channelCutout) {
        // The skin shader ignores diffuse alpha. Its mask channels cut the skin only when enabled.
        float2 channels = _HairAlphaTex.Sample(sampler_HairAlphaTex, cutoutUv).rg;
        float2 cutout = max(channels, 1.0 - _HairAlphaParams.xy);
        clip(min(cutout.x, cutout.y) - .5);
    } else {
        if (_HairJuiceParams.z == ProjectionFlagSampleSourceAlpha)
            sourceAlpha = _HairSourceTex.Sample(sampler_HairSourceTex, input.uv * _HairSourceTex_ST.xy + _HairSourceTex_ST.zw).a;
        if (any(_HairAlphaParams > 0.0)) {
            float4 alpha = _HairAlphaTex.Sample(sampler_HairAlphaTex, cutoutUv);
            sourceAlpha *= saturate(dot(alpha, _HairAlphaParams));
        }
    }
    clip(sourceAlpha - max(.003, _HairJuiceParams.w));

    float coverage = SkinJuiceCoverage(input.uv);
    float bias = 24.0 * saturate(_HairJuiceParams.y) * coverage;
    float opacity = coverage * (1.0 + bias) / (1.0 + bias * coverage);
    if (channelCutout) {
        // Strengthen the pigment inside each mark with the same curve used for other surfaces.
        float remainder = 1.0 - opacity;
        float solidCoverage = 1.0 - remainder * remainder * remainder;
        bool face = _HairProjectionY.x > 0.0;
        float2 range = face ? float2(.12, .60) : float2(.20, .76);
        opacity = lerp(opacity, solidCoverage, smoothstep(range.x, range.y, coverage));
        // Match the reference face's midtone contrast while keeping zero coverage transparent.
        if (face) opacity += (_HairProjectionY.x > 1.5 ? .50 : .95) * opacity * (1.0 - opacity);
    }
    opacity *= saturate(abs(_HairJuiceColor.w)) * saturate(sourceAlpha);
    clip(opacity - .001);

    float3 normal = normalize(input.worldNormal + float3(0.0, .0001, 0.0));
    // Apply the chosen pigment directly on bright skin using native channel cutouts.
    float shade = channelCutout ? 1.0 : .78 + .22 * saturate(abs(normal.y));
    float3 color = saturate(_HairJuiceColor.rgb * shade);
    if (_HairJuiceColor.w > 0.0)
        color = lerp(color, 1.0, .3 * smoothstep(.52, .84, coverage));
    return float4(color, opacity);
}
#endif
