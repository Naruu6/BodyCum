using BepInEx.Logging;
using static BodyCum.JuiceProjectionMaterial;
using System;
using System.Collections.Generic;
using UnityEngine;

namespace BodyCum
{
    // Overlay-based skins (including ordinary KKUTS) still draw the game's liquid relief
    // beneath our color. Give that pass the same pattern and normal as the overlaid pigment.
    internal sealed partial class NativeJuiceMaterials
    {
        private const string BakeResource = "BodyCum.Resources.CustomJuiceColor.BustBake.bundle";
        private const string NormalTexture = "_Texture3";
        private const string NativeTiling = "_LiquidTiling";
        private const string LiquidMask = "_liquidmask";
        // Four repeats in a body atlas sampled at 0.28 of the game's liquid tiling.
        private const float BodyTileScale = 4f * 0.28f;
        private Material _bustBake;
        private bool _bustBakeTried;
        private Camera _materialOverrideCamera;
        private readonly Dictionary<BustTextureKey, BustAtlas> _bustAtlases = new Dictionary<BustTextureKey, BustAtlas>();
        private readonly List<BustTextureKey> _oldBustAtlases = new List<BustTextureKey>();
        private readonly Dictionary<Renderer, List<RenderMaterialSlot>> _renderMaterialCopies = new Dictionary<Renderer, List<RenderMaterialSlot>>();
        private readonly List<Renderer> _oldMaterialRenderers = new List<Renderer>();
        private readonly List<Renderer> _overriddenRenderers = new List<Renderer>();

        private readonly CustomJuiceColor _colors;
        private readonly ManualLogSource _log;

        internal NativeJuiceMaterials(CustomJuiceColor colors, ManualLogSource log)
        {
            _colors = colors;
            _log = log;
        }

        private struct BustTextureKey : IEquatable<BustTextureKey>
        {
            internal Texture Source;
            internal Texture2D ArmDirections;
            internal Texture2D ArmSource;
            internal bool ArmMask;
            internal bool Surface;
            internal Vector4 Transform;
            internal Vector4 Extra;

            public bool Equals(BustTextureKey other) =>
                ReferenceEquals(Source, other.Source) && ReferenceEquals(ArmDirections, other.ArmDirections) &&
                ReferenceEquals(ArmSource, other.ArmSource) && ArmMask == other.ArmMask &&
                Surface == other.Surface &&
                Transform.Equals(other.Transform) && Extra.Equals(other.Extra);
            public override bool Equals(object other) => other is BustTextureKey && Equals((BustTextureKey)other);
            public override int GetHashCode()
            {
                unchecked
                {
                    var textureHash = Source.GetHashCode() * 397 ^
                        (ReferenceEquals(ArmDirections, null) ? 0 : ArmDirections.GetHashCode());
                    textureHash = textureHash * 397 ^ (ReferenceEquals(ArmSource, null) ? 0 : ArmSource.GetHashCode());
                    textureHash = textureHash * 397 ^ ArmMask.GetHashCode();
                    return ((textureHash * 397 ^ Transform.GetHashCode()) * 397 ^ Extra.GetHashCode()) * 397 ^ Surface.GetHashCode();
                }
            }
        }

        private sealed class BustAtlas
        {
            internal RenderTexture Texture;
            internal int LastFrame;
        }

        private sealed class RenderMaterialSlot
        {
            internal int Index, LastFrame;
            internal Material Original, Copy;
        }

        internal void PrepareNativeLayers()
        {
            RestoreRenderMaterials();
            var frame = Time.frameCount;
            SuppressNativeClothes(frame);
            foreach (var stage in _colors.NativeSkinStages)
            {
                var copy = PrepareRenderMaterial(stage.Renderer, stage.Index, stage.Source, frame);
                stage.Apply(copy);
                if (stage.ArmDirections && copy.HasProperty(BodyLiquidTexture))
                    BindPatternAtlas(copy, copy.GetTexture(BodyLiquidTexture), GetLiquidTransform(copy, BodyLiquidTexture),
                        Vector4.zero, stage.ArmDirections, frame, stage.ArmLiquid);
                if (stage.ArmLiquid != null && copy.HasProperty(LiquidMask))
                {
                    var scale = copy.GetTextureScale(LiquidMask);
                    var offset = copy.GetTextureOffset(LiquidMask);
                    var mask = GetArmMaskAtlas(copy.GetTexture(LiquidMask),
                        new Vector4(scale.x, scale.y, offset.x, offset.y), stage.ArmDirections, stage.ArmLiquid, frame);
                    if (mask) SetRawAtlas(copy, LiquidMask, mask);
                }
            }
            for (var i = 0; i < _colors.SkinLayers.Count; i++)
            {
                var layer = _colors.SkinLayers[i];
                if (layer.ArmDirections)
                {
                    layer.OrientedPattern = GetBustAtlas(layer.Pattern, layer.PatternTransform, Vector4.zero, layer.ArmDirections,
                        frame, armSource: layer.ArmLiquid == null ? null : layer.ArmLiquid.Pattern);
                    var mask = GetArmMaskAtlas(layer.Mask, layer.MaskTransform, layer.ArmDirections, layer.ArmLiquid, frame);
                    if (mask)
                    {
                        layer.Mask = mask;
                        layer.MaskTransform = SkinLimbMasks.DefaultTransform;
                    }
                    _colors.SkinLayers[i] = layer;
                }
                var p = layer.FaceAndBelly;
                var source = layer.Source;
                var extra = layer.BodyTiers.x > 0f ? new Vector4(p.z, p.w, layer.InnerBustGain.x, layer.InnerBustGain.y) : Vector4.zero;
                if ((!layer.OrientedPattern && extra == Vector4.zero) ||
                    !source || !source.HasProperty("_liquidftop") || !source.HasProperty(BodyLiquidTexture) ||
                    !source.GetTexture(BodyLiquidTexture) || !source.HasProperty(LiquidMask)) continue;
                var copy = PrepareRenderMaterial(layer.Renderer, layer.Index, source, frame);
                BindPatternAtlas(copy, layer.Pattern, layer.PatternTransform, extra, layer.ArmDirections, frame, layer.ArmLiquid);
                if (layer.OrientedPattern)
                {
                    copy.SetTexture(LiquidMask, layer.Mask);
                    copy.SetTextureScale(LiquidMask, new Vector2(layer.MaskTransform.x, layer.MaskTransform.y));
                    copy.SetTextureOffset(LiquidMask, new Vector2(layer.MaskTransform.z, layer.MaskTransform.w));
                }
            }
            TrimNativeLayerResources(frame);
        }

        private void BindPatternAtlas(Material target, Texture source, Vector4 transform, Vector4 extra,
            Texture2D arms, int frame, BaseLiquidExtension armLiquid = null)
        {
            var pattern = GetBustAtlas(source, transform, extra, arms, frame,
                armSource: armLiquid == null ? null : armLiquid.Pattern);
            if (!pattern) return;
            var normal = target.HasProperty(NormalTexture) ? target.GetTexture(NormalTexture) : null;
            var bakedNormal = normal ? GetBustAtlas(normal, GetLiquidTransform(target, NormalTexture), extra, arms, frame,
                armSource: armLiquid == null ? null : armLiquid.Normal) : null;
            if (normal && !bakedNormal) return;
            if (target.HasProperty(NativeTiling)) target.SetVector(NativeTiling, new Vector4(0, 0, 1, 1));
            SetRawAtlas(target, BodyLiquidTexture, pattern);
            if (bakedNormal) SetRawAtlas(target, NormalTexture, bakedNormal);
        }

        private RenderTexture GetArmMaskAtlas(Texture source, Vector4 transform, Texture2D arms,
            BaseLiquidExtension armLiquid, int frame)
        {
            if (!source || !arms || armLiquid == null || !armLiquid.Mask) return null;
            return GetBustAtlas(source, transform, Vector4.zero, arms, frame,
                armSource: armLiquid.Mask, armMask: true);
        }

        private Material PrepareRenderMaterial(Renderer renderer, int index, Material source, int frame)
        {
            if (!_renderMaterialCopies.TryGetValue(renderer, out var slots))
                _renderMaterialCopies.Add(renderer, slots = new List<RenderMaterialSlot>());
            var slot = slots.Find(existing => existing.Index == index);
            if (slot == null)
            {
                slot = new RenderMaterialSlot { Index = index };
                slots.Add(slot);
            }
            if (!slot.Copy || slot.Original != source || slot.Copy.shader != source.shader)
            {
                if (slot.Copy) UnityEngine.Object.Destroy(slot.Copy);
                slot.Copy = new Material(source) { name = source.name, hideFlags = HideFlags.HideAndDontSave };
                slot.Original = source;
            }
            else slot.Copy.CopyPropertiesFromMaterial(source);
            slot.LastFrame = frame;
            return slot.Copy;
        }

        private static void SetRawAtlas(Material material, string property, Texture texture)
        {
            material.SetTexture(property, texture);
            material.SetTextureScale(property, Vector2.one);
            material.SetTextureOffset(property, Vector2.zero);
        }

        private static Vector4 GetLiquidTransform(Material material, string property)
        {
            var scale = material.GetTextureScale(property);
            var offset = material.GetTextureOffset(property);
            var tiling = material.HasProperty(NativeTiling) ? material.GetVector(NativeTiling) : new Vector4(0, 0, 1, 1);
            return new Vector4(scale.x * tiling.z, scale.y * tiling.w,
                offset.x + scale.x * tiling.x, offset.y + scale.y * tiling.y);
        }

        internal RenderTexture GetSurfacePatternAtlas(Texture source, Texture2D directions, int frame) =>
            GetBustAtlas(source, SkinLimbMasks.DefaultTransform, Vector4.zero, directions, frame, surface: true);

        private RenderTexture GetBustAtlas(Texture source, Vector4 transform, Vector4 extra, Texture2D arms, int frame,
            bool surface = false, Texture2D armSource = null, bool armMask = false)
        {
            if (!source || source.dimension != UnityEngine.Rendering.TextureDimension.Tex2D) return null;
            if (surface || !arms) armSource = null;
            if (!armSource) armMask = false;
            if (!_bustBakeTried)
            {
                _bustBakeTried = true;
                var shader = JuiceProjectionShader.Load(_log, BakeResource, "assets/bodycum/bust_pattern_bake.shader", "Hidden/BodyCum/BustPatternBake");
                if (shader) _bustBake = new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
            }
            if (!_bustBake) return null;
            var key = new BustTextureKey
            {
                Source = source, Transform = transform, Extra = extra, ArmDirections = arms,
                ArmSource = armSource, ArmMask = armMask, Surface = surface
            };
            if (_bustAtlases.TryGetValue(key, out var cached) && cached.Texture && cached.Texture.IsCreated())
            {
                cached.LastFrame = frame;
                return cached.Texture;
            }
            if (cached != null) ReleaseBustAtlas(cached.Texture);
            // Retain the native texel density when a source atlas uses tiling. Both native
            // inputs get their own ST. This avoids changing marks on a different body part
            // that originally happened to sample the same source texel.
            var cap = Mathf.Min(SystemInfo.maxTextureSize, 4096);
            float widthScale = Mathf.Abs(transform.x);
            float heightScale = Mathf.Abs(transform.y);
            float tileScale = armMask ? 0f : surface ? 4f : arms ? BodyTileScale : 0f;
            if (tileScale > 0f)
            {
                widthScale = Mathf.Ceil(widthScale * tileScale);
                heightScale = Mathf.Ceil(heightScale * tileScale);
            }
            int width = Mathf.Clamp(Mathf.CeilToInt(source.width * widthScale), 1, cap);
            int height = Mathf.Clamp(Mathf.CeilToInt(source.height * heightScale), 1, cap);
            var texture = new RenderTexture(width, height, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear)
            {
                name = "BodyCum body-space liquid", hideFlags = HideFlags.HideAndDontSave,
                filterMode = source.filterMode, wrapMode = surface ? TextureWrapMode.Repeat : TextureWrapMode.Clamp,
                anisoLevel = source.anisoLevel,
                useMipMap = true, autoGenerateMips = true
            };
            if (armMask)
            {
                texture.wrapModeU = source.wrapModeU;
                texture.wrapModeV = source.wrapModeV;
                texture.wrapModeW = source.wrapModeW;
                texture.mipMapBias = source.mipMapBias;
            }
            var active = RenderTexture.active;
            var srgb = GL.sRGBWrite;
            try
            {
                if (!texture.Create()) { ReleaseBustAtlas(texture); return null; }
                GL.sRGBWrite = false;
                _bustBake.SetVector("_BustBakeScale", extra);
                _bustBake.SetVector("_BustBakeTransform", transform);
                _bustBake.SetVector("_BustBakeLayout", new Vector4(tileScale, surface ? 1f : 0f,
                    armSource ? 1f : 0f, armMask ? 1f : 0f));
                _bustBake.SetTexture("_BustBakeSource", source);
                _bustBake.SetTexture("_BustBakeArms", arms ? arms : Texture2D.blackTexture);
                _bustBake.SetTexture("_BustBakeArmSource", armSource ? armSource : Texture2D.blackTexture);
                Graphics.Blit(null, texture, _bustBake, 0);
            }
            catch
            {
                ReleaseBustAtlas(texture);
                throw;
            }
            finally { RenderTexture.active = active; GL.sRGBWrite = srgb; }
            _bustAtlases[key] = new BustAtlas { Texture = texture, LastFrame = frame };
            return texture;
        }

        internal void BeginMaterialOverrides(Camera camera)
        {
            if (_materialOverrideCamera || !camera || camera.cameraType != CameraType.Game || _renderMaterialCopies.Count == 0) return;
            _materialOverrideCamera = camera;
            foreach (var pair in _renderMaterialCopies)
            {
                var renderer = pair.Key;
                if (!renderer || !renderer.enabled || !renderer.gameObject.activeInHierarchy ||
                    (camera.cullingMask & (1 << renderer.gameObject.layer)) == 0) continue;
                var materials = renderer.sharedMaterials;
                var changed = false;
                foreach (var slot in pair.Value)
                    if (slot.Copy && slot.Index < materials.Length && materials[slot.Index] == slot.Original)
                    { materials[slot.Index] = slot.Copy; changed = true; }
                if (!changed) continue;
                renderer.sharedMaterials = materials;
                _overriddenRenderers.Add(renderer);
            }
        }

        internal void EndMaterialOverrides(Camera camera)
        {
            if (_materialOverrideCamera == camera) RestoreRenderMaterials();
        }

        private void RestoreRenderMaterials()
        {
            foreach (var renderer in _overriddenRenderers)
            {
                if (!renderer) continue;
                var materials = renderer.sharedMaterials;
                var changed = false;
                foreach (var slot in _renderMaterialCopies[renderer])
                    if (slot.Index < materials.Length && materials[slot.Index] == slot.Copy)
                    { materials[slot.Index] = slot.Original; changed = true; }
                if (changed) renderer.sharedMaterials = materials;
            }
            _overriddenRenderers.Clear();
            _materialOverrideCamera = null;
        }

        private static void ReleaseBustAtlas(RenderTexture texture)
        {
            if (!texture) return;
            texture.Release();
            UnityEngine.Object.Destroy(texture);
        }

        private void TrimNativeLayerResources(int frame)
        {
            foreach (var pair in _renderMaterialCopies)
            {
                var slots = pair.Value;
                for (int i = slots.Count - 1; i >= 0; i--)
                    if (!pair.Key || slots[i].LastFrame != frame)
                    {
                        if (slots[i].Copy) UnityEngine.Object.Destroy(slots[i].Copy);
                        slots.RemoveAt(i);
                    }
                if (slots.Count == 0) _oldMaterialRenderers.Add(pair.Key);
            }
            foreach (var renderer in _oldMaterialRenderers) _renderMaterialCopies.Remove(renderer);
            _oldMaterialRenderers.Clear();
            foreach (var pair in _bustAtlases)
                // Hair draws in camera callbacks, after this frame's native layers are prepared.
                if (frame < 0 || !pair.Key.Source || frame - pair.Value.LastFrame > (pair.Key.Surface ? 120 : 0))
                {
                    ReleaseBustAtlas(pair.Value.Texture);
                    _oldBustAtlases.Add(pair.Key);
                }
            foreach (var key in _oldBustAtlases) _bustAtlases.Remove(key);
            _oldBustAtlases.Clear();
        }

        internal void ReleaseNativeLayerResources()
        {
            RestoreRenderMaterials();
            TrimNativeLayerResources(-1);
            if (_bustBake) UnityEngine.Object.Destroy(_bustBake);
            _bustBake = null;
            _bustBakeTried = false;
        }
    }
}
