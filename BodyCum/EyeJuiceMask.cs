using Studio;
using UnityEngine;
using UnityEngine.Rendering;
using static BodyCum.JuiceProjectionMaterial;

namespace BodyCum
{
    // Record this character's visible eye, eyebrow, and eyeliner pixels in a private mask.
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
            var eyebrows = character.rendEyebrow;
            var upperEyeline = character.rendEyelineUp;
            var lowerEyeline = character.rendEyelineDown;
            if (!Visible(camera, eyebrows) && !Visible(camera, upperEyeline) && !Visible(camera, lowerEyeline) &&
                !HasVisibleEye(camera, irises) && !HasVisibleEye(camera, whites))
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
            RecordRenderer(camera, buffer, eyebrows, maskShader, frame, requireTexture: true);
            // An eyeliner can draw its mesh with the shader's default white texture.
            RecordRenderer(camera, buffer, upperEyeline, maskShader, frame, requireTexture: false);
            RecordRenderer(camera, buffer, lowerEyeline, maskShader, frame, requireTexture: false);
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
                RecordRenderer(camera, buffer, eye, shader, frame, requireTexture: false);
        }

        private void RecordRenderer(Camera camera, CommandBuffer buffer, Renderer renderer, Shader shader, int frame,
            bool requireTexture)
        {
            if (!Visible(camera, renderer))
                return;
            var mesh = SlotRenderers.GetMesh(renderer);
            if (!mesh)
                return;

            var sources = renderer.sharedMaterials;
            for (var i = 0; i < Mathf.Min(mesh.subMeshCount, sources.Length); i++)
            {
                var source = sources[i];
                if (!source || !source.shader)
                    continue;
                var material = _materials.Get(shader, renderer, i, frame);
                if (SetEyeMaskWriter(material, source, requireTexture))
                    buffer.DrawRenderer(renderer, material, i, 0);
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
