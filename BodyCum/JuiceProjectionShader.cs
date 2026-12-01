using System;
using System.IO;
using BepInEx.Logging;
using UnityEngine;
using UnityEngine.Rendering;

namespace BodyCum
{
    internal static class JuiceProjectionShader
    {
        internal static Shader Load(ManualLogSource log, string resource, string address, string expectedName)
        {
            if (SystemInfo.graphicsDeviceType != GraphicsDeviceType.Direct3D11)
            {
                log.LogWarning("BodyCum projection requires Direct3D 11.");
                return null;
            }

            AssetBundle bundle = null;
            try
            {
                using (var stream = typeof(JuiceProjectionShader).Assembly.GetManifestResourceStream(resource))
                {
                    if (stream == null)
                        throw new IOException("The embedded projection shader is missing.");
                    using (var reader = new BinaryReader(stream))
                        bundle = AssetBundle.LoadFromMemory(reader.ReadBytes(checked((int)stream.Length)));
                }
                var shader = bundle ? bundle.LoadAsset<Shader>(address) : null;
                if (!shader || !shader.isSupported || shader.name != expectedName)
                    throw new IOException("Unity could not load the compatible projection shader.");
                return shader;
            }
            catch (Exception error)
            {
                log.LogWarning(expectedName + " could not load: " + error.Message);
                return null;
            }
            finally
            {
                if (bundle)
                    bundle.Unload(false);
            }
        }
    }
}
