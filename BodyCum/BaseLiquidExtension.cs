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
        internal const string MaskProperty = "_liquidmask";
        internal const string TilingProperty = "_LiquidTiling";

        internal readonly Texture2D Pattern;
        internal readonly Texture2D Mask;
        internal readonly Texture2D Normal;

        private BaseLiquidExtension(Texture2D pattern, Texture2D normal, Texture2D mask)
        {
            Pattern = pattern;
            Normal = normal;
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

        internal void Release()
        {
            Object.Destroy(Pattern);
            Object.Destroy(Normal);
            Object.Destroy(Mask);
        }
    }
}
