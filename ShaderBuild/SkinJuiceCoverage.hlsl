float NativeCoverage(float2 pattern, float3 mask) {
    // RGB encode front upper/lower and back upper, yellow encodes back lower, cyan the face.
    float4 region = float4(mask.r - max(mask.g, mask.b), mask.g - max(mask.r, mask.b),
        mask.b - max(mask.r, mask.g), (min(mask.r, mask.g) - .1) / .9);
    float4 tier = _HairProjectionX;
    float4 body = min(region, max(pattern.r * saturate(tier), pattern.g * saturate(tier - 1.0)));
    float faceTier = _HairProjectionY.x;
    float face = min((min(mask.g, mask.b) - .1) / .9,
        max(pattern.r * saturate(faceTier), pattern.g * saturate(faceTier - 1.0)));
    return saturate(max(face, max(max(body.x, body.y), max(body.z, body.w))));
}

// The stock Belly/side regions use the original torso UV, before texture tiling.
// Keep the boundaries and fades aligned with AbdomenJuiceMask.cs.
float FeatheredWindow(float2 uv, float2 lower, float2 upper, float4 feather) {
    float2 enter = (uv - lower) / feather.xy;
    float2 exit = (upper - uv) / feather.zw;
    return smoothstep(0.0, 1.0, min(min(enter.x, enter.y), min(exit.x, exit.y)));
}

float BellyWindow(float2 uv, bool secondTier) {
    float edge = secondTier ? .019 : .009;
    float gate = FeatheredWindow(uv, float2(.101 - edge, .700), float2(.212 + edge, .813),
        float4(edge, .014, edge, .014));
    float front = min(uv.x, .3132 - uv.x);
    if (secondTier) {
        float pinch = smoothstep(0.0, 1.0, min((uv.y - .815) / .018, (.878 - uv.y) / .017));
        float underarm = FeatheredWindow(float2(front, uv.y), float2(.090, .790),
            float2(lerp(.124, .1045, pinch), .899), float4(.006, .020, .006, .024));
        gate = max(gate, .85 * underarm);
    }

    float bend = saturate((uv.y - .785) / .067);
    float2 frontEdges = lerp(float2(.050, .111), float2(.039, .104), bend);
    float frontFlank = FeatheredWindow(float2(front, uv.y), float2(frontEdges.x, .696),
        float2(frontEdges.y, .904), float4(.009, .016, .009, .016));
    float rear = max(uv.x, .8948 - uv.x);
    float2 rearEdges = lerp(float2(.491, .552), float2(.486, .548), bend);
    float rearFlank = FeatheredWindow(float2(rear, uv.y), float2(rearEdges.x, .696),
        float2(rearEdges.y, .904), float4(.022, .016, .009, .016));
    return max(gate, max(frontFlank, rearFlank) * (secondTier ? .96 : .64));
}

float SkinJuiceCoverage(float2 uv) {
    float2 patternUv = uv * _HairPatternTex_ST.xy + _HairPatternTex_ST.zw;
    float2 bustGain = _HairProjectionY.zw;
    float2 pattern = _HairPatternTex.Sample(sampler_HairPatternTex, patternUv).rg;
    float2 nativePattern = pattern;
    if (any(bustGain > 0.0)) {
        float2 bustUv = WarpBustUv(uv, bustGain, _InnerBustGain.xy) * _HairPatternTex_ST.xy + _HairPatternTex_ST.zw;
        float2 corrected = _HairPatternTex.Sample(sampler_HairPatternTex, bustUv).rg;
        nativePattern = lerp(pattern, corrected, BustWarpWeight(uv));
    }
    float3 mask = _SkinMask.Sample(sampler_SkinMask, uv * _SkinMask_ST.xy + _SkinMask_ST.zw).rgb;
    float coverage = NativeCoverage(nativePattern, mask);
    float bellyTier = _HairProjectionY.y;
    if (bellyTier > 0.0) {
        float2 shifted = _HairPatternTex.Sample(sampler_HairPatternTex, patternUv - float2(.084, .096)).rg;
        float2 merged = max(pattern, .91 * shifted);
        bool secondTier = bellyTier > 1.5;
        float belly = secondTier ? max(merged.r, merged.g) : merged.r;
        coverage = max(coverage, belly * (1.38 - .38 * belly) * BellyWindow(uv, secondTier));
    }
    return coverage;
}
