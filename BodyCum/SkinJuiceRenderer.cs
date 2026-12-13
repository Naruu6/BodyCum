using BepInEx.Logging;
using static BodyCum.JuiceProjectionMaterial;
using UnityEngine;
using UnityEngine.Rendering;

namespace BodyCum
{
    internal sealed class SkinJuiceRenderer
    {
        private const string SkinShaderResource = "BodyCum.Resources.CustomJuiceColor.Skin.bundle";
        private const string SkinShaderAsset = "assets/skineffects/bodycum_skin.shader";
        private const string SkinShaderName = "SkinEffects/BodyCum Skin Projection";
        private const string SkinMaskTexture = "_SkinMask";
        private static readonly int InnerBustGain = Shader.PropertyToID("_InnerBustGain");
        private readonly CustomJuiceColor _colors;
        private readonly ManualLogSource _log;
        private readonly XukmiTessProjection _xukmi;
        private readonly JuiceDrawMaterials _materials = new JuiceDrawMaterials();
        private readonly EyeJuiceMask _eyes = new EyeJuiceMask();
        private Shader _skinShader;
        private bool _attemptedSkinShader;

        internal SkinJuiceRenderer(CustomJuiceColor colors, ManualLogSource log)
        {
            _colors = colors;
            _log = log;
            _xukmi = new XukmiTessProjection(log);
        }

        internal void Trim(int frame)
        {
            _materials.Trim(frame);
            _eyes.Trim(frame);
        }

        internal void Release()
        {
            _materials.Release();
            _eyes.Release();
        }

        internal bool Record(Camera camera, JuiceCameraBuffers buffers, ref CommandBuffer buffer, int frame)
        {
            if (_colors.SkinLayers.Count == 0 || !EnsureSkinShader())
                return false;

            var drawn = false;
            Studio.OCIChar eyeOwner = null;
            var eyeTarget = false;
            var excludeEyes = false;
            foreach (var layer in _colors.SkinLayers)
            {
                var renderer = layer.Renderer;
                if (!renderer || !renderer.enabled || !renderer.gameObject.activeInHierarchy ||
                    (camera.cullingMask & (1 << renderer.gameObject.layer)) == 0 ||
                    !BodyCumPlugin.IsCharacterEnabled(layer.Actor))
                    continue;

                var mesh = SlotRenderers.GetMesh(renderer);
                if (!mesh || layer.Index >= mesh.subMeshCount)
                    continue;
                var tess = _xukmi.For(layer.Source);
                var material = _materials.Get(tess ? tess : _skinShader, renderer, layer.Index, frame);
                material.SetVector(ProjectionX, layer.BodyTiers);
                material.SetVector(ProjectionY, layer.FaceAndBelly);
                material.SetVector(InnerBustGain, new Vector4(layer.InnerBustGain.x, layer.InnerBustGain.y, 0f, 0f));
                SetSkinTexture(material, PatternTexture, layer.Pattern, layer.PatternTransform);
                SetSkinTexture(material, SkinMaskTexture, layer.Mask, layer.MaskTransform);
                if (XukmiTessProjection.IsSkinPlus(layer.Source))
                {
                    SetXukmiSkinSource(material, layer.Source, layer.Color, layer.Density);
                    if (tess)
                        XukmiTessProjection.BindGeometry(material, layer.Source);
                }
                else
                {
                    SetSource(material, layer.Source, layer.Color, 0, layer.Density);
                    // Opaque materials can store alpha data without using it for visibility.
                    if (layer.Source.GetTag("RenderType", false, "") == "Opaque" &&
                        layer.Source.renderQueue < (int)RenderQueue.AlphaTest)
                        material.SetVector(JuiceParameters, new Vector4(0f, layer.Density, 0f, 0f));
                }

                buffer = buffer ?? buffers.Create(camera);
                if (layer.Face)
                {
                    if (eyeOwner != layer.Actor)
                    {
                        eyeOwner = layer.Actor;
                        excludeEyes = _eyes.Record(camera, buffer, eyeOwner, _skinShader, frame, ref eyeTarget);
                    }
                    if (excludeEyes)
                    {
                        var parameters = material.GetVector(JuiceParameters);
                        parameters.x = 1f;
                        material.SetVector(JuiceParameters, parameters);
                    }
                }
                buffer.DrawRenderer(renderer, material, layer.Index, 0);
                drawn = true;
            }
            if (eyeTarget)
            {
                buffer.SetGlobalTexture(EyeJuiceMask.Texture, Texture2D.blackTexture);
                buffer.ReleaseTemporaryRT(EyeJuiceMask.Texture);
            }
            return drawn;
        }

        private static void SetSkinTexture(Material material, string name, Texture texture, Vector4 transform)
        {
            material.SetTexture(name, texture);
            material.SetTextureScale(name, new Vector2(transform.x, transform.y));
            material.SetTextureOffset(name, new Vector2(transform.z, transform.w));
        }

        private bool EnsureSkinShader()
        {
            if (_attemptedSkinShader)
                return _skinShader;
            _attemptedSkinShader = true;
            _skinShader = JuiceProjectionShader.Load(_log, SkinShaderResource, SkinShaderAsset, SkinShaderName);
            return _skinShader;
        }
    }
}
