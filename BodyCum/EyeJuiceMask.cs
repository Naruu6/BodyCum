using Studio;
using UnityEngine;
using UnityEngine.Rendering;
using static BodyCum.JuiceProjectionMaterial;

namespace BodyCum
{
    // Render just this character's visible eyes into a private target. The game's own eye shaders and depth stay intact.
    internal sealed class EyeJuiceMask
    {
        internal static readonly int Texture = Shader.PropertyToID("_BodyCumEyeMask");
        private readonly JuiceDrawMaterials _materials = new JuiceDrawMaterials();
        private Material _faceDepth;

        internal bool Record(Camera camera, CommandBuffer buffer, OCIChar actor, Shader maskShader, int frame,
            ref bool allocated)
        {
            var character = actor.charInfo;
            var irises = character.rendEye;
            var whites = character.rendEyeW;
            if (!HasVisibleEye(camera, irises) && !HasVisibleEye(camera, whites))
                return false;

            if (!allocated)
            {
                var format = SystemInfo.SupportsRenderTextureFormat(RenderTextureFormat.R8)
                    ? RenderTextureFormat.R8 : RenderTextureFormat.ARGB32;
                buffer.GetTemporaryRT(Texture, -1, -1, 24, FilterMode.Point, format, RenderTextureReadWrite.Linear);
                allocated = true;
            }
            buffer.SetRenderTarget(Texture);
            buffer.ClearRenderTarget(true, true, Color.clear);
            RecordFaceDepth(buffer, character.rendFace);
            RecordEyes(camera, buffer, whites, maskShader, frame);
            RecordEyes(camera, buffer, irises, maskShader, frame);
            buffer.SetRenderTarget(BuiltinRenderTextureType.CameraTarget);
            buffer.SetGlobalTexture(Texture, new RenderTargetIdentifier(Texture));
            return true;
        }

        private void RecordFaceDepth(CommandBuffer buffer, Renderer face)
        {
            if (!_faceDepth)
            {
                var shader = Shader.Find("Hidden/Internal-Colored");
                if (!shader)
                    return;
                _faceDepth = new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
                _faceDepth.SetColor("_Color", Color.black);
                _faceDepth.SetInt("_SrcBlend", (int)BlendMode.One);
                _faceDepth.SetInt("_DstBlend", (int)BlendMode.Zero);
                _faceDepth.SetInt("_ColorMask", 0);
                _faceDepth.SetInt("_Cull", (int)CullMode.Back);
                _faceDepth.SetInt("_ZWrite", 1);
                _faceDepth.SetInt("_ZTest", (int)CompareFunction.LessEqual);
            }
            var mesh = SlotRenderers.GetMesh(face);
            if (!mesh)
                return;
            for (var i = 0; i < mesh.subMeshCount; i++)
                buffer.DrawRenderer(face, _faceDepth, i, 0);
        }

        private void RecordEyes(Camera camera, CommandBuffer buffer, Renderer[] eyes, Shader shader, int frame)
        {
            if (eyes == null)
                return;
            foreach (var eye in eyes)
            {
                if (!Visible(camera, eye))
                    continue;
                var mesh = SlotRenderers.GetMesh(eye);
                if (!mesh)
                    continue;
                var sources = eye.sharedMaterials;
                for (var i = 0; i < Mathf.Min(mesh.subMeshCount, sources.Length); i++)
                {
                    var source = sources[i];
                    if (!source || !source.shader)
                        continue;
                    var material = _materials.Get(shader, eye, i, frame);
                    SetEyeMaskWriter(material, source);
                    buffer.DrawRenderer(eye, material, i, 0);
                }
            }
        }

        private static bool HasVisibleEye(Camera camera, Renderer[] eyes)
        {
            if (eyes == null)
                return false;
            foreach (var eye in eyes)
                if (Visible(camera, eye))
                    return true;
            return false;
        }

        private static bool Visible(Camera camera, Renderer eye) => eye && eye.enabled && eye.gameObject.activeInHierarchy &&
            (camera.cullingMask & (1 << eye.gameObject.layer)) != 0;

        internal void Trim(int frame) => _materials.Trim(frame);

        internal void Release()
        {
            _materials.Release();
            if (_faceDepth) Object.Destroy(_faceDepth);
            _faceDepth = null;
        }
    }
}
