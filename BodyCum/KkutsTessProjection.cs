using BepInEx.Logging;
using UnityEngine;

namespace BodyCum
{
    internal sealed class KkutsTessProjection
    {
        private static readonly int[] GeometryFloats =
        {
            Shader.PropertyToID("_TessEdgeLength"), Shader.PropertyToID("_TessPhongStrength"),
            Shader.PropertyToID("_TessExtrusionAmount"), Shader.PropertyToID("_HeightMapScale"),
            Shader.PropertyToID("_CullMode")
        };
        private const string HeightTexture = "_HeightTex";
        private readonly ManualLogSource _log;
        private Shader _shader;
        private bool _tried;

        internal KkutsTessProjection(ManualLogSource log) => _log = log;

        internal Shader For(Material source)
        {
            if (!source || !source.shader || source.shader.name != "KKUTS_Tess")
                return null;
            if (!_tried)
            {
                _tried = true;
                _shader = JuiceProjectionShader.Load(_log, "BodyCum.Resources.CustomJuiceColor.KkutsTessProjection.bundle",
                    "assets/bodycum/kkuts_tess_projection.shader", "Hidden/BodyCum/KkutsTessProjection");
            }
            return _shader;
        }

        internal static void BindGeometry(Material target, Material source)
        {
            foreach (var property in GeometryFloats)
                target.SetFloat(property, source.GetFloat(property));
            target.SetTexture(HeightTexture, source.GetTexture(HeightTexture));
            target.SetTextureScale(HeightTexture, source.GetTextureScale(HeightTexture));
            target.SetTextureOffset(HeightTexture, source.GetTextureOffset(HeightTexture));
        }
    }
}
