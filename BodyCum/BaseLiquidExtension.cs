using System.IO;
using BepInEx.Logging;
using UnityEngine;

namespace BodyCum
{
    internal sealed class BaseLiquidExtension
    {
        private const string Resource = "BodyCum.Resources.BaseLiquidExtension.bundle";
        private const string AssetRoot = "assets/bodycum/base_liquid/";
        internal const string PatternProperty = "_Texture2";
        internal const string NormalProperty = "_Texture3";
        internal const string MaskProperty = "_liquidmask";
        internal const string TilingProperty = "_LiquidTiling";

        // These are the original v1.1 cf_m_body texture transforms.
        internal static readonly Vector4 PatternTransform = new Vector4(.28f, .28f, 0f, 0f);
        internal static readonly Vector4 MaskTransform = new Vector4(1f, 1f, 0f, 0f);
        internal static readonly Vector4 Tiling = new Vector4(0f, 0f, 3.5f, 3.5f);

        internal readonly Texture2D Pattern;
        internal readonly Texture2D Mask;
        private readonly Texture2D _normal;

        private BaseLiquidExtension(Texture2D pattern, Texture2D normal, Texture2D mask)
        {
            Pattern = pattern;
            _normal = normal;
            Mask = mask;
        }

        internal static BaseLiquidExtension Load(ManualLogSource log)
        {
            AssetBundle bundle = null;
            var loaded = false;
            try
            {
                using (var stream = typeof(BaseLiquidExtension).Assembly.GetManifestResourceStream(Resource))
                {
                    if (stream == null)
                        throw new IOException("The Base Liquid Extension texture resource is missing.");
                    using (var reader = new BinaryReader(stream))
                        bundle = AssetBundle.LoadFromMemory(reader.ReadBytes(checked((int)stream.Length)));
                }
                if (!bundle)
                    throw new IOException("Unity could not load the Base Liquid Extension texture resource.");
                var pattern = bundle.LoadAsset<Texture2D>(AssetRoot + "liquid01_t_full.asset");
                var normal = bundle.LoadAsset<Texture2D>(AssetRoot + "liquid01_n_full.asset");
                var mask = bundle.LoadAsset<Texture2D>(AssetRoot + "cf_body_01_ml.asset");
                if (!pattern || !normal || !mask)
                    throw new IOException("A Base Liquid Extension texture is missing from the resource.");
                loaded = true;
                return new BaseLiquidExtension(pattern, normal, mask);
            }
            catch (System.Exception error)
            {
                log.LogWarning("Could not load Base Liquid Extension textures: " + error.Message);
                return null;
            }
            finally
            {
                if (bundle)
                    bundle.Unload(!loaded);
            }
        }

        internal static bool CanApply(Material material) =>
            material && material.HasProperty(PatternProperty) && material.HasProperty(MaskProperty);

        internal void Apply(Material material)
        {
            SetTexture(material, PatternProperty, Pattern, PatternTransform);
            SetTexture(material, MaskProperty, Mask, MaskTransform);
            if (material.HasProperty(NormalProperty))
                SetTexture(material, NormalProperty, _normal, PatternTransform);
            if (material.HasProperty(TilingProperty))
                material.SetVector(TilingProperty, Tiling);
        }

        private static void SetTexture(Material material, string property, Texture texture, Vector4 transform)
        {
            material.SetTexture(property, texture);
            material.SetTextureScale(property, new Vector2(transform.x, transform.y));
            material.SetTextureOffset(property, new Vector2(transform.z, transform.w));
        }

        internal void Release()
        {
            Object.Destroy(Pattern);
            Object.Destroy(_normal);
            Object.Destroy(Mask);
        }
    }
}
