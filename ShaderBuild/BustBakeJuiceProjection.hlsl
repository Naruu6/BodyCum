#include "BustPatternWarp.hlsl"

struct BakeFragment { float4 position : SV_POSITION; float2 uv : TEXCOORD0; };
#ifdef HAIR_VERTEX
BakeFragment main(float2 uv : TEXCOORD0) {
    BakeFragment output;
    // D3D texture row zero is at the top. Derive clip position from the blit UV so
    // both directions use exactly the same atlas axes as sampling the source texture.
    output.position = float4(2.0 * uv.x - 1.0, 1.0 - 2.0 * uv.y, 0.0, 1.0);
    output.uv = uv;
    return output;
}
#else
cbuffer Params : register(b0) {
    float4 _BustBakeScale : packoffset(c0);
    float4 _BustBakeTransform : packoffset(c1);
    float4 _BustBakeLayout : packoffset(c2);
};
Texture2D _BustBakeSource : register(t0);
Texture2D _BustBakeArms : register(t1);
Texture2D _BustBakeArmSource : register(t2);
SamplerState bakeSampler : register(s0);
SamplerState armsSampler : register(s1);
SamplerState armSourceSampler : register(s2);

float4 SampleRepeated(float2 uv) {
    uv = uv * _BustBakeTransform.xy + _BustBakeTransform.zw;
    return _BustBakeSource.SampleGrad(bakeSampler, frac(uv), ddx(uv), ddy(uv));
}

float4 SampleBasePattern(float2 uv) {
    if (_BustBakeLayout.x <= 0)
        return _BustBakeSource.Sample(bakeSampler, uv * _BustBakeTransform.xy + _BustBakeTransform.zw);

    float2 arms = _BustBakeArms.Sample(armsSampler, uv).rg;
    float2 repeated = uv * _BustBakeLayout.x;
    float4 body = SampleRepeated(repeated);
    float4 left = SampleRepeated(float2(repeated.y, -repeated.x));
    float4 right = SampleRepeated(float2(-repeated.y, repeated.x));
    if (_BustBakeLayout.y > 0.0)
        return lerp(body, uv.y > .73 ? left : right, arms.x);
    return lerp(lerp(body, left, arms.x), right, arms.y);
}

float4 SamplePattern(float2 uv) {
    float4 original = SampleBasePattern(uv);
    if (_BustBakeLayout.z <= 0.0)
        return original;

    // The blue channel identifies arms and ankles on the skinned mesh. Use the authored
    // KK atlas only here, retaining the Sunshine inputs on the rest of the body.
    float armCoverage = _BustBakeArms.Sample(armsSampler, uv).b;
    float2 armUv = uv * (_BustBakeLayout.w > 0.0 ? 1.0 : .98);
    float2 armDx = ddx(armUv);
    float2 armDy = ddy(armUv);
    if (armCoverage <= 0.0)
        return original;
    return lerp(original, _BustBakeArmSource.SampleGrad(armSourceSampler, armUv, armDx, armDy), armCoverage);
}

float4 main(BakeFragment input) : SV_Target {
    float4 original = SamplePattern(input.uv);
    if (any(_BustBakeScale)) {
        float weight = BustWarpWeight(input.uv);
        float2 uv = WarpBustUv(input.uv, _BustBakeScale.xy, _BustBakeScale.zw);
        original = lerp(original, SamplePattern(uv), weight);
    }
    return original;
}
#endif
