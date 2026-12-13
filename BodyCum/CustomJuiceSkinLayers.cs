using System;
using System.Collections.Generic;
using Studio;
using UnityEngine;
using UnityEngine.Rendering;
using KoikatsuStudio = Studio.Studio;
using SiruPart = ChaFileDefine.SiruParts;

namespace BodyCum
{
    internal sealed partial class CustomJuiceColor
    {
        private const string LiquidTexture = BaseLiquidExtension.PatternProperty;
        private const string LiquidMask = BaseLiquidExtension.MaskProperty;
        private const string LiquidTiling = BaseLiquidExtension.TilingProperty;
        private readonly List<SkinSlot> _skinSlots = new List<SkinSlot>();
        private readonly Dictionary<Material, OCIChar> _materialOwners = new Dictionary<Material, OCIChar>();
        private readonly HashSet<Material> _projectionOnlyMaterials = new HashSet<Material>();
        private readonly List<Renderer> _ownershipRenderers = new List<Renderer>();
        private readonly Dictionary<int, Material> _nativeMaterials = new Dictionary<int, Material>();
        private readonly SkinLimbMasks _limbMasks = new SkinLimbMasks();
        private BaseLiquidExtension _baseLiquid;
        private bool _baseLiquidLoadAttempted;
        internal readonly List<SkinJuiceLayer> SkinLayers = new List<SkinJuiceLayer>();
        internal readonly List<NativeSkinStage> NativeSkinStages = new List<NativeSkinStage>();

        private struct SkinSlot
        {
            internal OCIChar Actor;
            internal Renderer Renderer;
            internal Material Material;
            internal int Index;
            internal bool Face;
            internal bool MainBody;
        }

        private void UpdateSkinLayers(int frame, bool linear, bool includeClothes)
        {
            CollectSkinSlots(includeClothes);
            NativeSkinStages.Clear();
            OCIChar measured = null;
            var bustExtra = Vector4.zero;
            foreach (var slot in _skinSlots)
            {
                if (!BodyCumPlugin.IsCharacterEnabled(slot.Actor))
                    continue;
                var settings = GetSettings(slot.Actor);
                if (settings.Opacity == 0)
                    continue;
                var color = settings.ToShaderColor(linear);
                var density = settings.Density / 100f;
                var regions = slot.Face ? Vector4.zero : GetBodyTiers(slot.Actor);
                var female = slot.Actor.charInfo.sex == 1;
                var belly = slot.MainBody && female ? GetBellyLevel(slot.Actor) : (byte)0;
                var extra = Vector4.zero;
                if (regions.x > 0 && female)
                {
                    if (measured != slot.Actor)
                    {
                        measured = slot.Actor;
                        bustExtra = _bustGeometry.GetGain(measured.charInfo, frame);
                    }
                    extra = bustExtra;
                }
                if (!_projectionOnlyMaterials.Contains(slot.Material) &&
                    TryApplyBodyShader(slot.Material, frame, color, density, belly, extra, regions != Vector4.zero))
                {
                    var mask = ReadTexture(slot.Material, LiquidMask, out var maskTransform, out _);
                    var limbs = regions != Vector4.zero
                        ? _limbMasks.Get(slot.Renderer, slot.Index, mask, maskTransform, frame) : null;
                    var arms = female && IsStockBodyTile(slot.Material.GetTexture(LiquidTexture)) ? limbs?.ArmDirections : null;
                    var stage = new NativeSkinStage(slot.Renderer, slot.Material, slot.Index, regions,
                        limbs?.Coverage, arms, arms ? GetBaseLiquid() : null);
                    if (stage.NeedsOverride) NativeSkinStages.Add(stage);
                    continue;
                }
                QueueSkinLayer(slot, belly, color, density, extra, regions, frame);
            }
            _limbMasks.Trim(frame);
        }

        private BaseLiquidExtension GetBaseLiquid()
        {
            if (!_baseLiquidLoadAttempted)
            {
                _baseLiquidLoadAttempted = true;
                _baseLiquid = BaseLiquidExtension.Load(_log);
            }
            return _baseLiquid;
        }

        internal void ReleaseBaseLiquid()
        {
            _baseLiquid?.Release();
            _baseLiquid = null;
            _baseLiquidLoadAttempted = false;
        }

        private void CollectSkinSlots(bool includeClothes)
        {
            _skinSlots.Clear();
            _materialOwners.Clear();
            _projectionOnlyMaterials.Clear();
            foreach (var item in KoikatsuStudio.Instance.dicObjectCtrl.Values)
            {
                if (!(item is OCIChar actor) || !actor.charInfo || !actor.charInfo.hiPoly)
                    continue;
                var character = actor.charInfo;
                AddSkinRenderer(actor, character.rendFace, true);
                AddSkinRenderer(actor, character.rendBody, false);
                var body = GetMaterial(character.rendBody, character.customMatBody);
                foreach (var copy in _bodyClones.GetCopies(character, body))
                    AddSkinSlot(actor, copy.Renderer, copy.Material, copy.Slot, false, false);
                if (includeClothes)
                    IndexClothesOwners(actor);
            }
        }

        private void AddSkinRenderer(OCIChar actor, Renderer renderer, bool face)
        {
            if (!renderer)
                return;
            var materials = renderer.sharedMaterials;
            for (var i = 0; i < materials.Length; i++)
                AddSkinSlot(actor, renderer, materials[i], i, face, !face);
        }

        private void AddSkinSlot(OCIChar actor, Renderer renderer, Material material, int index, bool face, bool mainBody)
        {
            if (!material || !material.shader)
                return;
            IndexOwner(actor, material);
            // The face projection applies the camera's visible-eye mask. Guard material aliases on the body too.
            if (face)
                _projectionOnlyMaterials.Add(material);
            _skinSlots.Add(new SkinSlot { Actor = actor, Renderer = renderer, Material = material, Index = index, Face = face, MainBody = mainBody });
        }

        private void IndexClothesOwners(OCIChar actor)
        {
            var clothes = actor.charInfo.objClothes;
            if (clothes == null)
                return;
            foreach (var root in clothes)
            {
                if (!root)
                    continue;
                root.GetComponentsInChildren(false, _ownershipRenderers);
                foreach (var renderer in _ownershipRenderers)
                    foreach (var material in renderer.sharedMaterials)
                        if (material && material.shader && (_variants.ContainsKey(material.shader.name) || IsCustomMaterial(material)))
                            IndexOwner(actor, material);
                _ownershipRenderers.Clear();
            }
        }

        private void IndexOwner(OCIChar actor, Material material)
        {
            if (_materialOwners.TryGetValue(material, out var owner))
            {
                // A shared material can't carry different native overrides for different actors.
                if (!ReferenceEquals(owner, actor))
                    _projectionOnlyMaterials.Add(material);
            }
            else
                _materialOwners.Add(material, actor);
        }

        private static Vector4 GetBodyTiers(OCIChar actor) => new Vector4(
            actor.GetSiruFlags(SiruPart.SiruFrontUp), actor.GetSiruFlags(SiruPart.SiruFrontDown),
            actor.GetSiruFlags(SiruPart.SiruBackUp), actor.GetSiruFlags(SiruPart.SiruBackDown));

        private void QueueSkinLayer(SkinSlot slot, byte belly, Vector4 color, float density, Vector4 bustExtra,
            Vector4 regions, int frame)
        {
            var actor = slot.Actor;
            var face = slot.Face ? actor.GetSiruFlags(SiruPart.SiruKao) : 0;
            if (face == 0 && belly == 0 && regions == Vector4.zero)
                return;

            var character = actor.charInfo;
            var original = slot.Face ? character.customMatFace : character.customMatBody;
            var primary = GetMaterial(slot.Face ? character.rendFace : character.rendBody, original);
            var pattern = ReadJuicePattern(slot.Material, out var patternTransform, out var tiling) ??
                          ReadJuicePattern(primary, out patternTransform, out tiling) ??
                          ReadJuicePattern(original, out patternTransform, out tiling);
            var mask = ReadTexture(slot.Material, LiquidMask, out var maskTransform, out _) ??
                       ReadTexture(primary, LiquidMask, out maskTransform, out _) ??
                       ReadTexture(original, LiquidMask, out maskTransform, out _);
            if (!pattern || !mask)
            {
                var native = GetStockSkin(character, slot.Face);
                if (!pattern)
                    pattern = ReadJuicePattern(native, out patternTransform, out tiling);
                if (!mask)
                    mask = ReadTexture(native, LiquidMask, out maskTransform, out _);
            }
            if (!pattern || !mask)
                return;

            Texture2D armDirections = null;
            if (regions != Vector4.zero)
            {
                var limbs = _limbMasks.Get(slot.Renderer, slot.Index, mask, maskTransform, frame);
                if (limbs != null && limbs.Coverage)
                {
                    mask = limbs.Coverage;
                    maskTransform = SkinLimbMasks.DefaultTransform;
                    if (character.sex == 1 && IsStockBodyTile(pattern))
                        armDirections = limbs.ArmDirections;
                }
            }

            var textureSpace = new Vector4(patternTransform.x * tiling.z, patternTransform.y * tiling.w,
                patternTransform.z + patternTransform.x * tiling.x, patternTransform.w + patternTransform.y * tiling.y);
            SkinLayers.Add(new SkinJuiceLayer
            {
                Actor = actor, Renderer = slot.Renderer, Index = slot.Index, Source = slot.Material, Face = slot.Face,
                ArmDirections = armDirections, ArmLiquid = armDirections ? GetBaseLiquid() : null, Color = color,
                Density = density, BodyTiers = regions, FaceAndBelly = new Vector4(face, belly, bustExtra.x, bustExtra.y),
                InnerBustGain = new Vector2(bustExtra.z, bustExtra.w),
                Pattern = pattern, PatternTransform = textureSpace, Mask = mask, MaskTransform = maskTransform
            });
        }

        // A replacement body atlas already has its own layout.
        private static bool IsStockBodyTile(Texture pattern) => pattern && pattern.name == "liquid01_t";

        internal Material GetStockSkin(ChaControl character, bool face)
        {
            var female = character.sex == 1;
            // Stock male faces have no verified native Juices mask. Use live inputs if present.
            if (face && !female)
                return null;
            var key = face ? 2 : character.sex;
            if (_nativeMaterials.TryGetValue(key, out var material) && (material || ReferenceEquals(material, null)))
                return material;

            var bundle = face ? "chara/bo_head_00.unity3d" : "chara/mm_base.unity3d";
            var asset = face ? "cf_m_face_00" : female ? "cf_m_body" : "cm_m_body";
            try
            {
                material = CommonLib.LoadAsset<Material>(bundle, asset, false, string.Empty);
            }
            catch (Exception error)
            {
                _log.LogWarning("BodyCum could not read the default liquid textures from " + asset + ": " + error.Message);
            }
            _nativeMaterials[key] = material;
            return material;
        }

        internal static Texture ReadJuicePattern(Material material, out Vector4 transform, out Vector4 tiling)
        {
            // Some shader families use _Texture2 for skin details. A Juices material also declares the region mask.
            if (material && material.HasProperty(LiquidMask))
                return ReadTexture(material, LiquidTexture, out transform, out tiling);
            transform = tiling = Vector4.zero;
            return null;
        }

        private static Texture ReadTexture(Material material, string property, out Vector4 transform, out Vector4 tiling)
        {
            transform = Vector4.zero;
            tiling = Vector4.zero;
            if (!material || !material.HasProperty(property))
                return null;
            var texture = material.GetTexture(property);
            if (!texture || texture.dimension != TextureDimension.Tex2D)
                return null;

            var scale = material.GetTextureScale(property);
            var offset = material.GetTextureOffset(property);
            transform = new Vector4(scale.x, scale.y, offset.x, offset.y);
            tiling = property == LiquidTexture && material.HasProperty(LiquidTiling)
                ? material.GetVector(LiquidTiling) : new Vector4(0f, 0f, 1f, 1f);
            return texture;
        }
    }

    internal struct SkinJuiceLayer
    {
        internal OCIChar Actor;
        internal Renderer Renderer;
        internal int Index;
        internal Material Source;
        internal bool Face;
        internal Texture2D ArmDirections;
        internal RenderTexture OrientedPattern;
        internal BaseLiquidExtension ArmLiquid;
        internal Vector4 Color;
        internal float Density;
        internal Vector4 BodyTiers;
        internal Vector4 FaceAndBelly;
        internal Vector2 InnerBustGain;
        internal Texture Pattern;
        internal Vector4 PatternTransform;
        internal Texture Mask;
        internal Vector4 MaskTransform;
    }

    internal struct NativeSkinStage
    {
        private const string Breast = "_liquidftop";
        private const string Mask = BaseLiquidExtension.MaskProperty;
        internal readonly Renderer Renderer;
        internal readonly Material Source;
        internal readonly int Index;
        private readonly Vector4 _tiers;
        internal readonly Texture2D ArmDirections;
        internal readonly BaseLiquidExtension ArmLiquid;
        private readonly Texture2D _mask;

        internal NativeSkinStage(Renderer renderer, Material source, int index, Vector4 tiers, Texture2D mask,
            Texture2D armDirections, BaseLiquidExtension armLiquid)
        {
            Renderer = renderer;
            Source = source;
            Index = index;
            _tiers = tiers;
            _mask = mask;
            ArmDirections = armDirections;
            ArmLiquid = armLiquid;
        }

        private bool NeedsBreast => _tiers.x > 0 && Source.HasProperty(Breast) && Source.GetFloat(Breast) < _tiers.x;
        internal bool NeedsOverride => _mask || NeedsBreast;

        internal void Apply(Material target)
        {
            if (!_mask)
            {
                if (NeedsBreast) target.SetFloat(Breast, _tiers.x);
                return;
            }
            // The native pass can still hold the preceding frame's tiers during a Studio change.
            target.SetFloat(Breast, _tiers.x);
            target.SetFloat("_liquidfbot", _tiers.y);
            target.SetFloat("_liquidbtop", _tiers.z);
            target.SetFloat("_liquidbbot", _tiers.w);
            target.SetTexture(Mask, _mask);
            target.SetTextureScale(Mask, Vector2.one);
            target.SetTextureOffset(Mask, Vector2.zero);
        }
    }
}
