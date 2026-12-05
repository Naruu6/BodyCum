using System;
using UnityEngine;
using UnityEngine.Rendering;

namespace BodyCum
{
    // Packed into _HairJuiceParams.z. Keep the shader flag values in sync.
    [Flags]
    internal enum ProjectionFlags
    {
        None = 0,
        SampleSourceAlpha = 1 << 0,
        FrozenCoordinates = 1 << 1,
        HairSurface = 1 << 2,
        CorrectPatternDirection = 1 << 3,
        AdaptiveProjection = 1 << 4,
        SkinChannelCutout = 1 << 5,
        EyeMaskWriter = 1 << 6
    }

    internal struct BodyPattern
    {
        internal Texture Texture;
        internal Vector2 Scale;
        internal Vector2 Offset;
    }

    internal static class JuiceProjectionMaterial
    {
        private const string MainTexture = "_HairSourceTex";
        private const string AlphaTexture = "_HairAlphaTex";
        internal const string PatternTexture = "_HairPatternTex";
        internal const string BodyLiquidTexture = "_Texture2";
        private static readonly int HairDirectionMask = Shader.PropertyToID("_HairDirectionMask");
        internal static readonly int ProjectionX = Shader.PropertyToID("_HairProjectionX");
        internal static readonly int ProjectionY = Shader.PropertyToID("_HairProjectionY");
        private static readonly int ProjectionZ = Shader.PropertyToID("_HairProjectionZ");
        private static readonly int ProjectionDimensions = Shader.PropertyToID("_HairProjectionDimensions");
        private static readonly int ProjectionOffsets = Shader.PropertyToID("_HairProjectionOffsets");
        private static readonly int JuiceColor = Shader.PropertyToID("_HairJuiceColor");
        internal static readonly int JuiceParameters = Shader.PropertyToID("_HairJuiceParams");
        private static readonly int AlphaParameters = Shader.PropertyToID("_HairAlphaParams");

        internal static void SetProjection(Material material, Matrix4x4 projection, BodyPattern pattern,
            ProjectionFlags flags, Vector4 dimensions, Vector4 offsets, Texture directionMask)
        {
            material.SetVector(ProjectionX, projection.GetRow(0));
            material.SetVector(ProjectionY, projection.GetRow(1));
            material.SetVector(ProjectionZ, projection.GetRow(2));
            material.SetTexture(PatternTexture, pattern.Texture);
            material.SetTextureScale(PatternTexture, pattern.Scale);
            material.SetTextureOffset(PatternTexture, pattern.Offset);

            if ((flags & ProjectionFlags.AdaptiveProjection) != 0)
            {
                material.SetVector(ProjectionDimensions, dimensions);
                material.SetVector(ProjectionOffsets, offsets);
            }
            if ((flags & ProjectionFlags.CorrectPatternDirection) != 0)
                material.SetTexture(HairDirectionMask, directionMask);
        }

        internal static void SetSource(Material material, Material source, Vector4 color, int level, float density,
            ProjectionFlags flags = ProjectionFlags.None, bool underwear = false)
        {
            var baseName = source.HasProperty("_MainTex") ? "_MainTex" : "_BaseMap";
            var baseTexture = CopyTexture(material, MainTexture, source, baseName);
            var alphaTexture = CopyTexture(material, AlphaTexture, source, "_AlphaMask");
            var tag = source.GetTag("RenderType", false, "");
            var cutout = tag == "TransparentCutout" || source.renderQueue < (int)RenderQueue.Transparent;
            var cutoff = cutout && source.HasProperty("_Cutoff") ? Mathf.Clamp01(source.GetFloat("_Cutoff")) : 0f;
            // The native front-hair shader draws from texture alpha. _Color.a is not its opacity.
            if (!cutout && source.shader.name != "Shader Forge/main_hair_front" && source.shader.name != "Koikano/hair_main_sun_front" && source.HasProperty("_Color"))
                color.w *= Mathf.Clamp01(source.GetColor("_Color").a);
            material.SetVector(JuiceColor, color);
            if (baseTexture)
                flags |= ProjectionFlags.SampleSourceAlpha;
            material.SetVector(JuiceParameters, new Vector4(level, density, (float)flags, cutoff));
            if (underwear && (source.shader.name == "Shader Forge/main_opaque" || source.shader.name == "Koikano/main_clothes_opaque") &&
                source.HasProperty("_alpha_a") && source.HasProperty("_alpha_b"))
            {
                // Native main_opaque uses independently enabled R/G cutout channels.
                material.SetVector(AlphaParameters, new Vector4(source.GetFloat("_alpha_a"), source.GetFloat("_alpha_b"), 0f, 1f));
            }
            else
                material.SetVector(AlphaParameters, alphaTexture ? new Vector4(1f, 0f, 0f, 0f) : Vector4.zero);
        }

        internal static void SetChannelCutoutSkinSource(Material material, Material source, Vector4 color, float density,
            bool depthTested)
        {
            CopyTexture(material, AlphaTexture, source, "_AlphaMask");
            material.SetVector(JuiceColor, color);
            material.SetVector(JuiceParameters, new Vector4(0f, density, (float)ProjectionFlags.SkinChannelCutout, 0f));
            material.SetVector(AlphaParameters, depthTested
                ? Vector4.zero
                : new Vector4(source.GetFloat("_alpha_a"), source.GetFloat("_alpha_b"), 0f, 0f));
        }

        internal static void SetEyeMaskWriter(Material material, Material source)
        {
            CopyTexture(material, MainTexture, source, source.HasProperty("_MainTex") ? "_MainTex" : "_BaseMap");
            material.SetVector(JuiceParameters, new Vector4(0, 0, (float)ProjectionFlags.EyeMaskWriter, 0));
        }

        private static Texture CopyTexture(Material destination, string target, Material source, string property)
        {
            var texture = source.HasProperty(property) ? source.GetTexture(property) : null;
            destination.SetTexture(target, texture ? texture : Texture2D.whiteTexture);
            destination.SetTextureScale(target, texture ? source.GetTextureScale(property) : Vector2.one);
            destination.SetTextureOffset(target, texture ? source.GetTextureOffset(property) : Vector2.zero);
            return texture;
        }
    }
}
