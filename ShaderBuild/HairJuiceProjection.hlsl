// Frozen surface coordinates are carried independently of the animated vertex position.
struct HairVertex {
    float4 position : POSITION;
    float3 normal : NORMAL;
    float4 tangent : TANGENT;
    float2 uv : TEXCOORD0;
    float4 uv1 : TEXCOORD1;
    float2 uv2 : TEXCOORD2;
    float2 uv3 : TEXCOORD3;
    float4 color : COLOR0;
};

struct HairFragment {
    float4 position : SV_POSITION;
    float2 uv : TEXCOORD0;
    float3 worldPosition : TEXCOORD1;
    float3 worldNormal : TEXCOORD2;
    float4 surfacePosition : TEXCOORD3;
};

#ifdef HAIR_VERTEX
// Offsets match the Unity 5.6 built-in buffers taken from the local shader bundle.
cbuffer UnityPerDraw : register(b0) {
    column_major float4x4 unity_ObjectToWorld : packoffset(c0);
    column_major float4x4 unity_WorldToObject : packoffset(c4);
};
cbuffer UnityPerFrame : register(b1) {
    column_major float4x4 unity_MatrixVP : packoffset(c17);
};

HairFragment main(HairVertex input) {
    HairFragment output;
    float4 world = mul(unity_ObjectToWorld, float4(input.position.xyz, 1.0));
    output.position = mul(unity_MatrixVP, world);
    output.worldPosition = world.xyz;
    output.worldNormal = mul(input.normal, (float3x3)unity_WorldToObject);
    output.uv = input.uv;
    output.surfacePosition = input.uv1;
    return output;
}
#else
cbuffer HairProjectionParams : register(b0) {
    float4 _HairProjectionX : packoffset(c0);
    float4 _HairProjectionY : packoffset(c1);
    float4 _HairProjectionZ : packoffset(c2);
    float4 _HairJuiceColor : packoffset(c3);
    float4 _HairJuiceParams : packoffset(c4);
    float4 _HairSourceTex_ST : packoffset(c5);
    float4 _HairAlphaTex_ST : packoffset(c6);
    float4 _HairAlphaParams : packoffset(c7);
    float4 _HairPatternTex_ST : packoffset(c8);
    float4 _HairProjectionDimensions : packoffset(c9);
    float4 _HairProjectionOffsets : packoffset(c10);
};
Texture2D _HairSourceTex : register(t0);
Texture2D _HairAlphaTex : register(t1);
Texture2D _HairPatternTex : register(t2);
Texture2D _HairDirectionMask : register(t3);
SamplerState sampler_HairSourceTex : register(s0);
SamplerState sampler_HairAlphaTex : register(s1);
SamplerState sampler_HairPatternTex : register(s2);
SamplerState sampler_HairDirectionMask : register(s3);

// PNG row zero is the top of the authored 2048 atlas. Probe broad,
// complementary R/G features to distinguish this atlas from other live masks.
float2 atlasProbe(float2 topLeftTexel) {
    float2 uv = (topLeftTexel + .5) / 2048.0;
    return _HairPatternTex.SampleLevel(sampler_HairPatternTex, float2(uv.x, 1.0 - uv.y), 0).rg;
}

bool hasQuarterTurnedIslands() {
    float2 upperR = atlasProbe(float2(1554, 419));
    float2 upperG = atlasProbe(float2(1491, 334));
    float2 lowerR = atlasProbe(float2(1824, 689));
    float2 lowerG = atlasProbe(float2(1579, 689));
    float2 upright = atlasProbe(float2(49, 403));
    return min(min(upperR.r, lowerR.r), upright.r) > .35 && min(upperG.g, lowerG.g) > .55
        && max(max(upperR.g, lowerR.g), upright.g) < .09 && max(upperG.r, lowerG.r) < .09;
}

float2 correctPatternDirection(float2 mask, float2 uv, float2 dx, float2 dy) {
    float2 atlasUV = frac(uv);
    float region = _HairDirectionMask.SampleLevel(sampler_HairDirectionMask, atlasUV, 0).r;
    [branch] if (region > 0.0) {
        [branch] if (hasQuarterTurnedIslands()) {
            // Sample the upright copy of the tile with the original texture gradients.
            float2 uprightUV = frac(atlasUV * 4.0) * .25 + float2(0.0, .75);
            mask = lerp(mask, _HairPatternTex.SampleGrad(sampler_HairPatternTex, uprightUV, dx, dy).rg, region);
        }
    }
    return mask;
}

float2 surfacePattern(float2 uv, float2 dx, float2 dy, bool repeatInShader, bool correctDirection) {
    // Clamp textures otherwise extend a single row or column far beyond the mask.
    float2 lookup = repeatInShader ? frac(uv) : uv;
    float2 mask = _HairPatternTex.SampleGrad(sampler_HairPatternTex, lookup, dx, dy).rg;
    [branch] if (correctDirection)
        mask = correctPatternDirection(mask, uv, dx, dy);
    return mask;
}

float3 hairProjectionWeights(float3 projectedAreas, float headHeight) {
    float3 facing = projectedAreas * rsqrt(max(dot(projectedAreas, projectedAreas), 1e-30));
    // Keep the original crown transition. Elsewhere use the top only when
    // both vertical planes have almost no usable area.
    float crown = smoothstep(.55, .90, facing.y) * smoothstep(.025, .10, headHeight);
    float top = max(crown, smoothstep(.93, .995, facing.y));
    // Most oblique surfaces keep the frontal pattern. Switch horizontally
    // only when the front is compressed and the side can recover its width.
    float side = (1.0 - smoothstep(.22, .52, facing.z)) * smoothstep(.28, .47, facing.x);
    return float3((1.0 - top) * side, top, (1.0 - top) * (1.0 - side));
}

// Match the packed ProjectionFlags in JuiceProjectionMaterial.cs.
static const float ProjectionFlagSampleSourceAlpha = 1.0;
static const float ProjectionFlagFrozenCoordinates = 2.0;
static const float ProjectionFlagHairSurface = 4.0;
static const float ProjectionFlagCorrectPatternDirection = 8.0;
static const float ProjectionFlagAdaptiveProjection = 16.0;

float4 main(HairFragment input) : SV_Target {
    // z encodes source alpha, frozen coordinates, hair, direction correction, and surface projection.
    bool frozenCoordinates = fmod(_HairJuiceParams.z, 2.0 * ProjectionFlagFrozenCoordinates) >= ProjectionFlagFrozenCoordinates;
    float4 surface = float4(frozenCoordinates ? input.surfacePosition.xyz : input.worldPosition, 1.0);
    float3 projected = float3(dot(_HairProjectionX, surface), dot(_HairProjectionY, surface), dot(_HairProjectionZ, surface));
    float3 projectedDx = ddx(projected), projectedDy = ddy(projected);
    bool hair = fmod(_HairJuiceParams.z, 2.0 * ProjectionFlagHairSurface) >= ProjectionFlagHairSurface;
    float strand = hair && _HairProjectionOffsets.w > .5 ? input.surfacePosition.w : 0.0;
    float strandDx = ddx(strand), strandDy = ddy(strand);
    float3 distanceFromCenter = abs(projected);
    float boundary = 1.0 - smoothstep(.44, .5, max(distanceFromCenter.x, max(distanceFromCenter.y, distanceFromCenter.z)));
    clip(boundary - .0005);

    float sourceAlpha = 1.0;
    if (fmod(_HairJuiceParams.z, 2.0 * ProjectionFlagSampleSourceAlpha) > .5 * ProjectionFlagSampleSourceAlpha)
        sourceAlpha = _HairSourceTex.Sample(sampler_HairSourceTex, input.uv * _HairSourceTex_ST.xy + _HairSourceTex_ST.zw).a;
    if (_HairAlphaParams.w > .5) {
        // Match main_opaque in both the color and depth passes. Disabled
        // channels cannot cut the garment; surviving pixels are opaque fabric.
        float2 mask = _HairAlphaTex.Sample(sampler_HairAlphaTex, input.uv * _HairAlphaTex_ST.xy + _HairAlphaTex_ST.zw).rg;
        float2 enabledMask = max(mask, 1.0 - _HairAlphaParams.xy);
        clip(min(sourceAlpha, min(enabledMask.x, enabledMask.y)) - .5);
        sourceAlpha = 1.0;
    } else {
        if (any(_HairAlphaParams > 0.0)) {
            float4 sampleAlpha = _HairAlphaTex.Sample(sampler_HairAlphaTex, input.uv * _HairAlphaTex_ST.xy + _HairAlphaTex_ST.zw);
            sourceAlpha *= saturate(dot(sampleAlpha, _HairAlphaParams));
        }
        clip(sourceAlpha - max(.003, _HairJuiceParams.w));
    }

    float2 scale = _HairPatternTex_ST.xy;
    float2 offset = _HairPatternTex_ST.zw;
    float2 frontUV = (projected.xy + .5) * scale + offset + float2(strand, 0.0);
    float2 frontDx = projectedDx.xy * scale + float2(strandDx, 0.0);
    float2 frontDy = projectedDy.xy * scale + float2(strandDy, 0.0);
    bool correctDirection = fmod(_HairJuiceParams.z, 2.0 * ProjectionFlagCorrectPatternDirection) >= ProjectionFlagCorrectPatternDirection;
    float2 mask;
    [branch] if (_HairJuiceParams.z >= ProjectionFlagAdaptiveProjection) {
        float3 span = _HairProjectionDimensions.xyz;
        bool repeatInShader = _HairProjectionDimensions.w > .5;
        // Reference-space derivatives are independent of the view and stay
        // attached to the original surface as hair and clothes deform.
        float3 referenceDx = projectedDx * span, referenceDy = projectedDy * span;
        float3 projectedAreas = abs(cross(referenceDx, referenceDy));
        float3 weights;
        if (hair) {
            weights = hairProjectionWeights(projectedAreas, (projected.y - _HairProjectionOffsets.y) * span.y);
        } else {
            float largestArea = max(projectedAreas.x, max(projectedAreas.y, projectedAreas.z));
            weights = smoothstep(.82, .98, projectedAreas / max(largestArea, 1e-24));
        }
        float weightSum = weights.x + weights.y + weights.z;
        mask = 0.0;
        [branch] if (weights.z > 0.0 || weightSum == 0.0) {
            mask = surfacePattern(frontUV, frontDx, frontDy, repeatInShader, correctDirection)
                * (weightSum > 0.0 ? weights.z : 1.0);
        }
        [branch] if (weights.x > 0.0) {
            // The front and side share V so the drips point down on both.
            float sideDepth = hair ? projected.z - _HairProjectionOffsets.z : projected.z;
            // Keep part of the original frontal phase when adding depth.
            // Limiting the X term prevents it cancelling the depth on opposite folds.
            float keepFrontX = hair ? .5 : 0.0;
            float originX = lerp(_HairProjectionOffsets.x, projected.x, keepFrontX);
            float2 sideUV = (float2(originX + sideDepth * span.z / span.x, projected.y) + .5)
                * scale + offset + float2(strand, 0.0);
            float2 sideDx = float2(referenceDx.z / span.x + keepFrontX * projectedDx.x, projectedDx.y) * scale
                + float2(strandDx, 0.0);
            float2 sideDy = float2(referenceDy.z / span.x + keepFrontX * projectedDy.x, projectedDy.y) * scale
                + float2(strandDy, 0.0);
            mask += weights.x * surfacePattern(sideUV, sideDx, sideDy, repeatInShader, correctDirection);
        }
        [branch] if (weights.y > 0.0) {
            // Use the existing crown phase on hair and center the top sample on each garment.
            float topDepth = hair ? .10 - (projected.z - _HairProjectionOffsets.z) * span.z : -projected.z * span.z;
            float2 topUV = (float2(projected.x, _HairProjectionOffsets.y + topDepth / span.y) + .5)
                * scale + offset;
            float2 topDx = float2(projectedDx.x, -referenceDx.z / span.y) * scale;
            float2 topDy = float2(projectedDy.x, -referenceDy.z / span.y) * scale;
            mask += weights.y * surfacePattern(topUV, topDx, topDy, repeatInShader, correctDirection);
        }
        mask /= max(1.0, weightSum);
    } else {
        mask = surfacePattern(frontUV, frontDx, frontDy, false, correctDirection);
    }
    float pattern = _HairJuiceParams.x >= 1.5 ? max(mask.r, mask.g) : mask.r;
    float bias = 24.0 * saturate(_HairJuiceParams.y) * pattern;
    float coverage = pattern * (1.0 + bias) / (1.0 + bias * pattern);
    float visibleSurface = boundary * saturate(abs(_HairJuiceColor.w)) * saturate(sourceAlpha);
    // Preserve the old footprint and the surface alpha. Only strengthen the interior pigment.
    clip(coverage * visibleSurface - .001);
    float remainder = 1.0 - saturate(coverage);
    float solidCoverage = 1.0 - remainder * remainder * remainder;
    float opacity = lerp(coverage, solidCoverage, smoothstep(.20, .76, pattern)) * visibleSurface;

    float3 normal = normalize(input.worldNormal + float3(0.0, .0001, 0.0));
    float shapeLight = .96 + .04 * saturate(abs(normal.y));
    float3 color = saturate(_HairJuiceColor.rgb * shapeLight);
    if (_HairJuiceColor.w > 0.0)
        color = lerp(color, 1.0, .3 * smoothstep(.52, .84, pattern));
    return float4(color, opacity);
}
#endif
