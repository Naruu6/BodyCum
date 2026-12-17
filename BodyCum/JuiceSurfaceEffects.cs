using System;
using System.Collections.Generic;
using System.Globalization;
using static BodyCum.JuiceProjectionMaterial;
using BepInEx.Logging;
using Studio;
using UnityEngine;
using UnityEngine.Rendering;

namespace BodyCum
{
    internal sealed partial class JuiceSurfaceEffects
    {
        private const string ShaderResource = "BodyCum.Resources.CustomJuiceColor.Hair.bundle";
        private const string ShaderAsset = "assets/skineffects/hair_juice.shader";
        private const string ShaderName = "SkinEffects/Hair Juice Projection";
        private const float HairCoverageHeightMultiplier = 2f;
        private const float AccessoryCoverageScale = 2.82842712474f;
        private const float ProjectionOffsetX = .0018f;
        private const float ProjectionOffsetY = .0025f;
        private readonly CustomJuiceColor _colors;
        private readonly ManualLogSource _log;
        private readonly Dictionary<OCIChar, HairJuiceProfile> _profiles = new Dictionary<OCIChar, HairJuiceProfile>();
        private readonly Dictionary<OCIChar, HairJuiceProfile> _regularHairProfiles = new Dictionary<OCIChar, HairJuiceProfile>();
        private readonly JuiceCameraBuffers _cameraBuffers = new JuiceCameraBuffers();
        private readonly JuiceDrawMaterials _materials = new JuiceDrawMaterials();
        private readonly SkinJuiceRenderer _skin;
        private readonly NativeJuiceMaterials _native;
        private readonly SlotRenderers _slotRenderers = new SlotRenderers();
        private readonly List<AccessorySelection> _selectedAccessories = new List<AccessorySelection>();
        private readonly List<Renderer> _renderers = new List<Renderer>();
        private Shader _shader;
        private bool _attemptedLoad;
        private bool _subscribed;
        private int _nextCleanup;
        private Plane[] _surfaceFrustum;

        private struct AccessorySelection
        {
            internal GameObject Root;
            internal string SlotKey;
        }

        internal JuiceSurfaceEffects(CustomJuiceColor colors, ManualLogSource log)
        {
            _colors = colors;
            _log = log;
            _skin = new SkinJuiceRenderer(colors, log);
            _native = new NativeJuiceMaterials(colors, log);
        }

        internal HairJuiceProfile Get(OCIChar character) => GetHairProfile(character, false);
        internal HairJuiceProfile Edit(OCIChar character) => EditHairProfile(character, false);
        internal void Set(OCIChar character, HairJuiceProfile profile) => _profiles[character] = profile;
        internal void SetRegularHair(OCIChar character, HairJuiceProfile profile) => _regularHairProfiles[character] = profile;

        internal void RestoreAccessoryProfile(OCIChar actor, HairJuiceProfile profile)
        {
            var character = actor.charInfo;
            var count = character ? character.objAccessory?.Length ?? 0 : 0;
            foreach (var slot in profile.SlotsToCheck(count))
            {
                if (!profile.IsSlotSelected(slot, null, false) || !TryGetAccessory(character, slot, out var root, out _))
                    continue;
                if (profile.RestoredAccessoryRoots == null)
                    profile.RestoredAccessoryRoots = new HashSet<Transform>();
                profile.RestoredAccessoryRoots.Add(root.transform);
            }
            Set(actor, profile);
        }

        internal HairJuiceProfile GetHairProfile(OCIChar character, bool regularHair)
        {
            var profiles = regularHair ? _regularHairProfiles : _profiles;
            return character != null && profiles.TryGetValue(character, out var profile) ? profile : null;
        }

        internal HairJuiceProfile EditHairProfile(OCIChar character, bool regularHair)
        {
            var existing = GetHairProfile(character, regularHair);
            if (existing != null) return existing;
            var profile = new HairJuiceProfile();
            (regularHair ? _regularHairProfiles : _profiles).Add(character, profile);
            return profile;
        }

        internal static bool TryGetHairSlot(ChaControl character, int slot, bool regularHair, out GameObject root, out string identity) =>
            regularHair ? RegularHairJuiceParts.TryGet(character, slot, out root, out identity) :
                TryGetAccessory(character, slot, out root, out identity);

        internal void Remove(OCIChar character)
        {
            _profiles.Remove(character);
            _regularHairProfiles.Remove(character);
            _clothesProfiles.Remove(character);
            ReleaseSurfaceMeshes(character);
            _surfaceStates.Remove(character);
        }

        internal void Clear()
        {
            _profiles.Clear();
            _regularHairProfiles.Clear();
            _clothesProfiles.Clear();
            _surfaceStates.Clear();
            ReleaseDrawResources();
        }

        internal void PrepareNativeLayers() => _native.PrepareNativeLayers();

        internal void Enable()
        {
            if (_subscribed)
                return;
            // Prime native skinned geometry before visibility/culling, then verify the final pose
            // again immediately before drawing. The pose stamp reuses identical work between hooks.
            KKAPI.Chara.CharacterApi.CharacterReloaded += OnAccessoryReload;
            Camera.onPreCull += OnCamera;
            Camera.onPreRender += OnCamera;
            Camera.onPreRender += _native.BeginMaterialOverrides;
            Camera.onPostRender += _native.EndMaterialOverrides;
            _subscribed = true;
        }

        internal void Disable()
        {
            if (_subscribed)
            {
                KKAPI.Chara.CharacterApi.CharacterReloaded -= OnAccessoryReload;
                Camera.onPreCull -= OnCamera;
                Camera.onPreRender -= OnCamera;
                Camera.onPreRender -= _native.BeginMaterialOverrides;
                Camera.onPostRender -= _native.EndMaterialOverrides;
            }
            _native.ReleaseNativeLayerResources();
            _subscribed = false;
            ReleaseDrawResources();
            ReleaseDirectionMask();
        }

        internal static bool TryGetAccessory(ChaControl character, int slot, out GameObject root, out string identity)
        {
            root = null;
            identity = null;
            var objects = character ? character.objAccessory : null;
            if (objects == null || slot < 0 || slot >= objects.Length || !objects[slot])
                return false;

            root = objects[slot];
            var info = GetAccessoryInfo(character, slot, root);
            var bundle = info?.GetInfo(ChaListDefine.KeyType.MainAB);
            var asset = info?.GetInfo(ChaListDefine.KeyType.MainData);
            if (!string.IsNullOrEmpty(bundle) && !string.IsNullOrEmpty(asset))
            {
                identity = bundle + "\n" + asset;
                return true;
            }

            var parts = character.nowCoordinate?.accessory?.parts;
            if (parts == null || slot >= parts.Length || parts[slot] == null)
                return false;
            identity = parts[slot].type.ToString(CultureInfo.InvariantCulture) + "/" +
                parts[slot].id.ToString(CultureInfo.InvariantCulture);
            return true;
        }

        internal static string GetAccessoryLabel(ChaControl character, int slot, GameObject root)
        {
            var name = GetAccessoryInfo(character, slot, root)?.GetInfo(ChaListDefine.KeyType.Name);
            return (slot + 1).ToString(CultureInfo.InvariantCulture) + "  " + (string.IsNullOrEmpty(name) ? root.name : name);
        }

        private static ListInfoBase GetAccessoryInfo(ChaControl character, int slot, GameObject root)
        {
            var info = character.infoAccessory;
            return info != null && slot < info.Length && info[slot] != null ? info[slot] : root.GetComponent<ListInfoComponent>()?.data;
        }

        private void OnCamera(Camera camera)
        {
            if (!camera || camera.cameraType != CameraType.Game)
                return;

            var frame = Time.frameCount;
            if (frame >= _nextCleanup)
                Cleanup(frame);

            var buffer = _cameraBuffers.Begin(camera);
            _surfaceFrustum = GeometryUtility.CalculateFrustumPlanes(camera);
            var hasDraw = _skin.Record(camera, _cameraBuffers, ref buffer, frame);
            hasDraw |= RecordHairSlots(camera, ref buffer, frame, _profiles, false);
            hasDraw |= RecordHairSlots(camera, ref buffer, frame, _regularHairProfiles, true);
            hasDraw |= RecordClothes(camera, ref buffer, frame);
            if (buffer != null && !hasDraw)
                _cameraBuffers.Remove(camera, buffer);
        }

        private bool RecordHairSlots(Camera camera, ref CommandBuffer buffer, int frame,
            Dictionary<OCIChar, HairJuiceProfile> profiles, bool regularHair)
        {
            var hasDraw = false;
            foreach (var entry in profiles)
            {
                var character = entry.Key.charInfo;
                var profile = entry.Value;
                if (!character || !character.isActiveAndEnabled || !BodyCumPlugin.IsCharacterEnabled(entry.Key) ||
                    profile.Level == 0 || !profile.HasSelectedSlots)
                    continue;
                var settings = _colors.GetSettings(entry.Key);
                if (settings.Opacity == 0)
                    continue;

                var head = character.GetReferenceInfo(ChaReference.RefObjKey.a_n_head);
                if (!head)
                    continue;

                if (!TryGetBodyPattern(character, out var pattern))
                    continue;

                // Extend the original texture coordinates downwards without stretching the drops.
                pattern.Offset.y -= pattern.Scale.y * (HairCoverageHeightMultiplier - 1f);
                pattern.Scale.y *= HairCoverageHeightMultiplier;
                // Expand around the existing projection center while keeping texture units per metre.
                var originalScale = pattern.Scale;
                pattern.Scale *= AccessoryCoverageScale;
                pattern.Offset += (originalScale - pattern.Scale) * .5f;
                var projection = GetLocalProjection(profile);
                var color = settings.ToShaderColor(QualitySettings.activeColorSpace == ColorSpace.Linear);
                _slotRenderers.Clear();
                _slotRenderers.Add(character.objAccessory);
                if (regularHair)
                    _slotRenderers.Add(character.objHair);
                _strandParts.Clear();
                _selectedAccessories.Clear();
                var placementReady = true;
                var slotCount = (regularHair ? character.objHair : character.objAccessory)?.Length ?? 0;
                foreach (var slot in profile.SlotsToCheck(slotCount))
                {
                    if (!TryGetHairSlot(character, slot, regularHair, out var root, out var identity) ||
                        !profile.IsSlotSelected(slot, identity, regularHair))
                        continue;
                    var slotKey = regularHair ? RegularHairSurfaceSlotKey(slot, identity) : SurfaceSlotKey(false, slot, identity);
                    if (!root.activeInHierarchy)
                    {
                        CollectHiddenStrandParts(entry.Key, root, slotKey, frame);
                        continue;
                    }
                    if (!EnsureShader())
                        break;
                    placementReady &= PrepareSurfaceSlot(entry.Key, root, head.transform, slotKey, frame);
                    _selectedAccessories.Add(new AccessorySelection { Root = root, SlotKey = slotKey });
                }
                // Build overlapping strand offsets together once the new surfaces settle.
                // Existing surfaces keep drawing their last completed layout while they wait.
                if (placementReady)
                    PrepareStrandLayout(regularHair);
                foreach (var selection in _selectedAccessories)
                {
                    buffer = buffer ?? _cameraBuffers.Create(camera);
                    hasDraw |= RecordSlot(buffer, camera, entry.Key, selection.Root, head.transform,
                        selection.SlotKey, projection, pattern, color, profile.Level, settings.Density / 100f, frame);
                }
                _strandParts.Clear();
                _selectedAccessories.Clear();
            }
            return hasDraw;
        }

        private bool TryGetBodyPattern(ChaControl character, out BodyPattern pattern)
        {
            var body = character.rendBody;
            return TryGetBodyPattern(body ? body.sharedMaterial : null, out pattern) ||
                   TryGetBodyPattern(character.customMatBody, out pattern) ||
                   TryGetBodyPattern(_colors.GetStockSkin(character, false), out pattern);
        }

        private static bool TryGetBodyPattern(Material source, out BodyPattern pattern)
        {
            pattern = default;
            if (!source || !source.HasProperty(BodyLiquidTexture))
                return false;

            var texture = source.GetTexture(BodyLiquidTexture);
            if (!texture || texture.dimension != TextureDimension.Tex2D)
                return false;

            pattern = new BodyPattern
            {
                Texture = texture,
                Scale = source.GetTextureScale(BodyLiquidTexture),
                Offset = source.GetTextureOffset(BodyLiquidTexture)
            };
            return true;
        }

        internal static Matrix4x4 GetProjection(Transform head, HairJuiceProfile profile)
        {
            return GetLocalProjection(profile) * head.worldToLocalMatrix;
        }

        private static Matrix4x4 GetLocalProjection(HairJuiceProfile profile)
        {
            var worldToHead = Matrix4x4.identity;
            var size = profile.Size / 100f;
            var originalHeight = .32f * size;
            var height = originalHeight * HairCoverageHeightMultiplier;
            var center = new Vector3(profile.Horizontal * ProjectionOffsetX, .015f + profile.Vertical * ProjectionOffsetY, -.10f);
            center.y -= (height - originalHeight) * .5f;
            var x = worldToHead.GetRow(0);
            var y = worldToHead.GetRow(1);
            var z = worldToHead.GetRow(2);
            x.w -= center.x;
            y.w -= center.y;
            z.w -= center.z;
            worldToHead.SetRow(0, x / (originalHeight * AccessoryCoverageScale));
            worldToHead.SetRow(1, y / (height * AccessoryCoverageScale));
            worldToHead.SetRow(2, z / (.42f * size * AccessoryCoverageScale));
            return worldToHead;
        }

        private bool RecordSlot(CommandBuffer buffer, Camera camera, OCIChar actor, GameObject root, Transform anchor,
            string slotKey, Matrix4x4 projection,
            BodyPattern pattern, Vector4 color, int level, float density, int frame,
            Func<Material, bool> includeMaterial = null, bool underwear = false)
        {
            root.GetComponentsInChildren(false, _renderers);
            var drawn = false;
            var hairSurface = slotKey.StartsWith("accessory/", StringComparison.Ordinal) ||
                slotKey.StartsWith("hair/", StringComparison.Ordinal);
            var dimensions = Vector4.one;
            var x = Mathf.Abs(projection.m00);
            var y = Mathf.Abs(projection.m11);
            var z = Mathf.Abs(projection.m22);
            var adaptiveSurface = x > .000001f && y > .000001f && z > .000001f &&
                !float.IsInfinity(x) && !float.IsInfinity(y) && !float.IsInfinity(z);
            var repeats = pattern.Texture.wrapMode == TextureWrapMode.Repeat;
            if (adaptiveSurface)
                dimensions = new Vector4(1f / x, 1f / y, 1f / z, repeats ? 0f : 1f);
            var adaptiveHair = hairSurface && adaptiveSurface;
            var directionMask = adaptiveHair && pattern.Texture.width == 2048 && pattern.Texture.height == 2048
                && repeats ? GetDirectionMask() : null;
            foreach (var renderer in _renderers)
            {
                if (!renderer || !renderer.enabled || (camera.cullingMask & (1 << renderer.gameObject.layer)) == 0 ||
                    !_slotRenderers.Contains(renderer.transform, root.transform) ||
                    !GeometryUtility.TestPlanesAABB(_surfaceFrustum, renderer.bounds))
                    continue;
                var mesh = SlotRenderers.GetMesh(renderer);
                if (!mesh)
                    continue;
                var sources = renderer.sharedMaterials;
                if (!Array.Exists(sources, source => source && source.shader && (includeMaterial == null || includeMaterial(source))) ||
                    !TryGetSurfaceMesh(actor, renderer, root.transform, anchor, slotKey, frame, true, out var surface))
                    continue;
                var pendingPlacement = surface.Reference.CaptureUntil >= frame;
                if (hairSurface && (pendingPlacement || surface.StrandGroup == null))
                    continue;
                if (adaptiveHair && surface.StrandGroup != null && !SameStrandShaders(surface, sources))
                    surface.StrandGroup = null;
                var hasStrandOffsets = adaptiveHair && !pendingPlacement && surface.StrandCoordinates != null && repeats;
                var drawProjection = pendingPlacement
                    ? projection * anchor.worldToLocalMatrix
                    : SurfaceDrawProjection(surface, renderer, projection);
                var flags = ProjectionFlags.None;
                if (adaptiveSurface)
                    flags |= ProjectionFlags.AdaptiveProjection;
                if (adaptiveHair)
                {
                    flags |= ProjectionFlags.HairSurface;
                    if (directionMask)
                        flags |= ProjectionFlags.CorrectPatternDirection;
                }
                if (surface.Snapshot && !pendingPlacement)
                    flags |= ProjectionFlags.FrozenCoordinates;
                var offsets = new Vector4(projection.m03, projection.m13, projection.m23, hasStrandOffsets ? 1f : 0f);

                for (var index = 0; index < Math.Min(mesh.subMeshCount, sources.Length); index++)
                {
                    var source = sources[index];
                    if (!source || !source.shader || (includeMaterial != null && !includeMaterial(source)))
                        continue;
                    var material = _materials.Get(_shader, renderer, index, frame);
                    SetProjection(material, drawProjection, pattern, flags, dimensions, offsets, directionMask);
                    SetSource(material, source, color, level, density, flags, underwear);
                    if (surface.Snapshot)
                    {
                        buffer.DrawMesh(surface.Snapshot, surface.DrawMatrix, material, index, 0);
                    }
                    else if (hasStrandOffsets && surface.StrandRigidCopy)
                        buffer.DrawMesh(surface.StrandRigidCopy, renderer.localToWorldMatrix, material, index, 0);
                    else
                        buffer.DrawRenderer(renderer, material, index, 0);
                    drawn = true;
                }
            }
            _renderers.Clear();
            return drawn;
        }

        private bool EnsureShader()
        {
            if (_attemptedLoad)
                return _shader;
            _attemptedLoad = true;
            _shader = JuiceProjectionShader.Load(_log, ShaderResource, ShaderAsset, ShaderName);
            return _shader;
        }

        private void Cleanup(int frame)
        {
            _nextCleanup = frame + 120;
            _materials.Trim(frame);
            _skin.Trim(frame);
            CleanupSurfaceMeshes(frame);
            _cameraBuffers.Trim();
        }

        private void ReleaseDrawResources()
        {
            ReleaseSurfaceMeshes();
            _cameraBuffers.Release();
            _materials.Release();
            _skin.Release();
            _slotRenderers.Clear();
        }
    }
}
