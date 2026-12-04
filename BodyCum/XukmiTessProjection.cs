using BepInEx.Logging;
using UnityEngine;

namespace BodyCum
{
    internal sealed class XukmiTessProjection
    {
        private static readonly int[] GeometryFloats =
        {
            Shader.PropertyToID("_TessMin"), Shader.PropertyToID("_TessMax"),
            Shader.PropertyToID("_TessBias"), Shader.PropertyToID("_TessSmooth"),
            Shader.PropertyToID("_Tolerance"), Shader.PropertyToID("_DisplaceMultiplier"),
            Shader.PropertyToID("_DisplaceNormalMultiplier"), Shader.PropertyToID("_DisplaceFull")
        };
        private static readonly int Clock = Shader.PropertyToID("_Clock");
        private static readonly int TessTexture = Shader.PropertyToID("_TessTex");
        private const string DisplaceTexture = "_DisplaceTex";
        private readonly ManualLogSource _log;
        private Shader _shader;
        private bool _tried;

        internal XukmiTessProjection(ManualLogSource log) => _log = log;

        private static bool IsTessellated(string shaderName) =>
            shaderName == "xukmi/SkinPlusTess" || shaderName == "xukmi/SkinPlusTessReflect";

        internal static bool IsSkinPlus(Material source)
        {
            var name = source.shader.name;
            return name == "xukmi/SkinPlus" || name == "xukmi/SkinPlusReflect" || IsTessellated(name);
        }

        internal Shader For(Material source)
        {
            if (!source || !source.shader || !IsTessellated(source.shader.name))
                return null;
            if (!_tried)
            {
                _tried = true;
                _shader = JuiceProjectionShader.Load(_log, "BodyCum.Resources.CustomJuiceColor.XukmiTess.bundle",
                    "assets/bodycum/xukmi_tess_projection.shader", "Hidden/BodyCum/XukmiTessProjection");
            }
            return _shader;
        }

        internal static void BindGeometry(Material target, Material source)
        {
            // The base pass and the projection must use the same live material geometry.
            foreach (var property in GeometryFloats)
                target.SetFloat(property, source.GetFloat(property));
            target.SetVector(Clock, source.GetVector(Clock));
            target.SetTexture(TessTexture, source.GetTexture(TessTexture));
            target.SetTexture(DisplaceTexture, source.GetTexture(DisplaceTexture));
            target.SetTextureScale(DisplaceTexture, source.GetTextureScale(DisplaceTexture));
            target.SetTextureOffset(DisplaceTexture, source.GetTextureOffset(DisplaceTexture));
        }
    }
}
