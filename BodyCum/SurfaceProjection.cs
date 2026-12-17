using System;
using System.Collections.Generic;
using System.Text;
using Studio;
using UnityEngine;

namespace BodyCum
{
    internal sealed partial class JuiceSurfaceEffects
    {
        private const int PlacementWarmupFrames = 30;
        private readonly Dictionary<OCIChar, SurfaceProjectionState> _surfaceStates = new Dictionary<OCIChar, SurfaceProjectionState>();
        private readonly Dictionary<Renderer, SurfaceMesh> _surfaceMeshes = new Dictionary<Renderer, SurfaceMesh>();
        private readonly Dictionary<Renderer, SurfaceFailure> _surfaceFailures = new Dictionary<Renderer, SurfaceFailure>();
        private readonly List<Renderer> _expiredRenderers = new List<Renderer>();

        private sealed class SurfaceFailure
        {
            internal OCIChar Actor;
            internal Mesh Source;
            internal int RetryFrame;
        }

        private sealed class SurfaceMesh
        {
            internal OCIChar Actor;
            internal Mesh Source;
            internal Renderer Renderer;
            internal Transform SlotRoot;
            internal Shader[] StrandShaders;
            internal Material[] StrandMaterials;
            internal Mesh Snapshot;
            internal Matrix4x4 DrawMatrix;
            internal string Key;
            internal string SlotKey;
            internal SurfaceProjectionReference Reference;
            internal List<Vector3> Coordinates;
            internal List<Vector4> StrandCoordinates;
            internal Mesh StrandRigidCopy;
            internal SurfaceMesh[] StrandGroup;
            internal int LastFrame;
            internal int LastPlacementSample = -1;
            internal int StableSamples;
            internal int BakeFrame = -1;
            internal int BakeCount;
            internal SurfacePoseStamp Pose;
        }

        internal SurfaceProjectionState GetSurfaceState(OCIChar actor) =>
            actor != null && _surfaceStates.TryGetValue(actor, out var state) ? state : null;

        private static List<string> EquippedAccessories(ChaControl character)
        {
            var slots = new List<string>();
            var count = character.objAccessory?.Length ?? 0;
            for (var slot = 0; slot < count; slot++)
                if (TryGetAccessory(character, slot, out _, out var identity))
                    slots.Add(SurfaceSlotKey(false, slot, identity));
            return slots;
        }

        internal SurfaceProjectionState GetSurfaceStateForSave(OCIChar actor) => EquippedState(actor, saving: true);

        private SurfaceProjectionState EquippedState(OCIChar actor, bool saving)
        {
            var state = GetSurfaceState(actor);
            var character = actor?.charInfo;
            if (state == null || !character)
                return state;
            var valid = EquippedAccessories(character);
            if (character.objHair != null)
                for (var slot = 0; slot < character.objHair.Length; slot++)
                    if (RegularHairJuiceParts.TryGet(character, slot, out _, out var identity))
                        valid.Add(RegularHairSurfaceSlotKey(slot, identity));
            for (var slot = 0; slot < ClothesJuiceParts.SlotCount; slot++)
                if (ClothesJuiceParts.TryGet(character, slot, out _, out var identity))
                    valid.Add(SurfaceSlotKey(true, slot, identity));
            // Saving the current card must not delete another card's runtime placement
            // or freeze an accessory that is still loading.
            var saved = new SurfaceProjectionState();
            foreach (var entry in state.References)
            {
                if (!SurfaceProjectionState.MatchesSlot(valid, entry.Key))
                    continue;
                if (entry.Key.StartsWith("accessory/", StringComparison.Ordinal))
                {
                    // An OFF slot can still own a committed placement from a previous card.
                    if (entry.Value.CaptureUntil >= 0)
                        continue;
                }
                else if (saving)
                    entry.Value.CaptureUntil = -1;
                saved.References.Add(entry.Key, entry.Value);
            }
            return saved;
        }

        internal void SetSurfaceState(OCIChar actor, SurfaceProjectionState state)
        {
            ReleaseSurfaceMeshes(actor);
            if (state == null)
                _surfaceStates.Remove(actor);
            else
                _surfaceStates[actor] = state;
        }

        internal void CopySurfaceState(OCIChar original, OCIChar copy)
        {
            var state = EquippedState(original, saving: false);
            SetSurfaceState(copy, state?.Copy());
        }

        private static string SurfaceSlotKey(bool clothes, int slot, string identity) =>
            (clothes ? "clothes/" : "accessory/") + slot + "/" + identity + "\n";

        private static string RegularHairSurfaceSlotKey(int slot, string identity) =>
            "hair/" + slot + "/" + identity + "\n";

        private static string SurfaceRendererKey(string slotKey, Transform root, Renderer renderer, Mesh mesh)
        {
            var path = new StringBuilder();
            for (var current = renderer.transform; current && current != root; current = current.parent)
                path.Insert(0, current.name + "[" + current.GetSiblingIndex() + "]/");
            var siblings = renderer.GetComponents<Renderer>();
            return slotKey + path + renderer.GetType().Name + "/" + Array.IndexOf(siblings, renderer) + "/" +
                mesh.name + "/" + mesh.vertexCount + "/" + mesh.subMeshCount;
        }

        private bool TryGetSurfaceMesh(OCIChar actor, Renderer renderer, Transform root, Transform anchor,
            string slotKey, int frame, bool updateSnapshot, out SurfaceMesh surface)
        {
            surface = null;
            var source = SlotRenderers.GetMesh(renderer);
            var scale = renderer.transform.lossyScale;
            if (!source || source.vertexCount == 0 || Mathf.Abs(scale.x) < .000001f || Mathf.Abs(scale.y) < .000001f || Mathf.Abs(scale.z) < .000001f ||
                (_surfaceFailures.TryGetValue(renderer, out var failure) &&
                failure.Source == source && frame < failure.RetryFrame))
                return false;
            // Studio BakeMesh already applies scale and parent shear to its output vertices.
            // Its coordinate frame contains translation and rotation only; applying localToWorld again double-scales them.
            var drawMatrix = renderer is SkinnedMeshRenderer
                ? Matrix4x4.TRS(renderer.transform.position, renderer.transform.rotation, Vector3.one)
                : renderer.localToWorldMatrix;
            if (_surfaceMeshes.TryGetValue(renderer, out surface) &&
                (surface.Source != source || surface.Actor != actor || surface.SlotKey != slotKey ||
                    surface.Reference.VertexCount != source.vertexCount || surface.Reference.InactiveSince >= 0))
            {
                DestroySurfaceMesh(surface);
                _surfaceMeshes.Remove(renderer);
                surface = null;
            }

            try
            {
                if (surface == null)
                {
                    var key = SurfaceRendererKey(slotKey, root, renderer, source);
                    surface = new SurfaceMesh { Actor = actor, Source = source, Key = key, SlotKey = slotKey, Renderer = renderer, SlotRoot = root };
                    var skinned = renderer as SkinnedMeshRenderer;
                    if (skinned)
                    {
                        surface.Snapshot = new Mesh { name = "BodyCum surface snapshot", hideFlags = HideFlags.HideAndDontSave };
                        surface.Snapshot.MarkDynamic();
                        skinned.BakeMesh(surface.Snapshot);
                        if (surface.Snapshot.vertexCount != source.vertexCount)
                            throw new InvalidOperationException("The skinned surface geometry is not ready.");
                        surface.BakeFrame = frame;
                        surface.BakeCount++;
                        surface.DrawMatrix = drawMatrix;
                        surface.Pose = SurfacePoseStamp.Capture(skinned);
                    }
                    var state = GetSurfaceState(actor);
                    if (state == null)
                        _surfaceStates.Add(actor, state = new SurfaceProjectionState());
                    var isAccessory = slotKey.StartsWith("accessory/", StringComparison.Ordinal);
                    if (!isAccessory)
                        PruneChangedSurfaceSlot(state, slotKey);
                    else if (state.LastAccessoryScan != frame)
                        state.TrimAccessories(EquippedAccessories(actor.charInfo), frame);
                    var topology = SurfaceTopology(surface.Snapshot ? surface.Snapshot : source);
                    state.References.TryGetValue(key, out var reference);
                    if (reference == null || (isAccessory && reference.CaptureUntil >= 0) ||
                        reference.VertexCount != source.vertexCount || reference.TopologyHash != topology ||
                        reference.MeshName != source.name || (skinned && (reference.Coordinates == null || reference.Coordinates.Count != source.vertexCount)))
                    {
                        reference = new SurfaceProjectionReference
                        {
                            VertexCount = source.vertexCount, TopologyHash = topology, MeshName = source.name,
                            // Only new accessories and clothes need time to settle.
                            // KKS regular hair and validated saved coordinates remain immediate.
                            CaptureUntil = slotKey.StartsWith("hair/", StringComparison.Ordinal)
                                ? -1 : frame + PlacementWarmupFrames,
                            MeshToAnchor = anchor.worldToLocalMatrix * drawMatrix,
                            Minimum = new Vector3(float.PositiveInfinity, float.PositiveInfinity, float.PositiveInfinity),
                            Maximum = new Vector3(float.NegativeInfinity, float.NegativeInfinity, float.NegativeInfinity)
                        };
                        var minimum = reference.Minimum;
                        var maximum = reference.Maximum;
                        IncludeBounds(renderer.bounds, anchor.worldToLocalMatrix, ref minimum, ref maximum);
                        reference.Minimum = minimum;
                        reference.Maximum = maximum;
                        if (skinned)
                        {
                            var vertices = surface.Snapshot.vertices;
                            reference.Coordinates = new List<Vector3>(vertices.Length);
                            foreach (var vertex in vertices)
                                reference.Coordinates.Add(reference.MeshToAnchor.MultiplyPoint3x4(vertex));
                        }
                        state.References[key] = reference;
                    }
                    // Rebind by matching slot, asset and topology. An intervening empty
                    // slot has no renderer, so it cannot be used as the return signal.
                    if (isAccessory) reference.ResumeLayout();
                    surface.Reference = reference;
                    surface.DrawMatrix = drawMatrix;
                    surface.Coordinates = reference.Coordinates;
                    if (surface.Snapshot)
                        surface.Snapshot.SetUVs(1, surface.Coordinates);
                    _surfaceMeshes.Add(renderer, surface);
                }
                else if (surface.Reference.HasLayout && frame - surface.LastFrame > 1)
                {
                    // A pooled renderer can disappear for a slot change without being destroyed.
                    surface.Reference.ResumeLayout();
                }
                var settling = surface.Reference.CaptureUntil >= frame;
                if ((updateSnapshot || settling) && surface.Snapshot &&
                    (surface.BakeFrame != frame || surface.Pose == null || !surface.Pose.Matches((SkinnedMeshRenderer)renderer)))
                {
                    ((SkinnedMeshRenderer)renderer).BakeMesh(surface.Snapshot);
                    if (surface.Snapshot.vertexCount != source.vertexCount)
                        throw new InvalidOperationException("The skinned surface geometry is not ready.");
                    // BakeMesh also copies the source UV channels. Restore only our private snapshot channel.
                    if (surface.StrandCoordinates != null)
                        surface.Snapshot.SetUVs(1, surface.StrandCoordinates);
                    else
                        surface.Snapshot.SetUVs(1, surface.Coordinates);
                    surface.BakeFrame = frame;
                    surface.BakeCount++;
                    surface.DrawMatrix = drawMatrix;
                    if (surface.Pose == null)
                        surface.Pose = SurfacePoseStamp.Capture((SkinnedMeshRenderer)renderer);
                    else
                        surface.Pose.Refresh((SkinnedMeshRenderer)renderer);
                }
                if (settling)
                {
                    var reference = surface.Reference;
                    var accessory = slotKey.StartsWith("accessory/", StringComparison.Ordinal);
                    var previousMatrix = reference.MeshToAnchor;
                    reference.MeshToAnchor = anchor.worldToLocalMatrix * (surface.Snapshot ? surface.DrawMatrix : drawMatrix);
                    bool stable = accessory;
                    var minimum = new Vector3(float.PositiveInfinity, float.PositiveInfinity, float.PositiveInfinity);
                    var maximum = new Vector3(float.NegativeInfinity, float.NegativeInfinity, float.NegativeInfinity);
                    IncludeBounds(renderer.bounds, anchor.worldToLocalMatrix, ref minimum, ref maximum);
                    reference.Minimum = minimum;
                    reference.Maximum = maximum;
                    if (surface.Snapshot)
                    {
                        var vertices = surface.Snapshot.vertices;
                        for (int v = 0; v < vertices.Length; ++v)
                        {
                            var point = reference.MeshToAnchor.MultiplyPoint3x4(vertices[v]);
                            if (stable && (point - surface.Coordinates[v]).sqrMagnitude > PlacementToleranceSquared)
                                stable = false;
                            surface.Coordinates[v] = point;
                        }
                        surface.Snapshot.SetUVs(1, surface.Coordinates);
                    }
                    else if (accessory)
                    {
                        for (int row = 0; row < 3; ++row)
                            if ((previousMatrix.GetRow(row) - reference.MeshToAnchor.GetRow(row)).sqrMagnitude > PlacementToleranceSquared)
                                stable = false;
                    }
                    if (accessory)
                        ObserveAccessory(surface, frame, stable);
                }
                surface.LastFrame = frame;
                _surfaceFailures.Remove(renderer);
                return true;
            }
            catch (Exception error)
            {
                if (!_surfaceFailures.TryGetValue(renderer, out var previous) || previous.Source != source)
                    _log.LogWarning("Could not attach the surface effect to " + renderer.name + ": " + error.Message);
                _surfaceFailures[renderer] = new SurfaceFailure { Actor = actor, Source = source, RetryFrame = frame + 120 };
                if (surface != null)
                    DestroySurfaceMesh(surface);
                _surfaceMeshes.Remove(renderer);
                surface = null;
                return false;
            }
        }

        // Controller reload precedes delayed bone edits. Require an uninterrupted
        // quiet interval in head space, counting a frame only once across cameras.
        // Continuously animated meshes retain the original warmup as an upper bound.
        private const float PlacementToleranceSquared = .0001f * .0001f;
        private const int QuietFrames = 6;

        private void OnAccessoryReload(object sender, KKAPI.Chara.CharaReloadEventArgs args)
        {
            foreach (var part in _surfaceMeshes.Values)
                if (part.Reference.CaptureUntil >= 0 && part.Actor.charInfo == args.ReloadedCharacter)
                    part.StableSamples = 0;
        }

        private static void ObserveAccessory(SurfaceMesh part, int frame, bool stable)
        {
            var materials = part.Renderer.sharedMaterials;
            if (!SameStrandShaders(part, materials))
            {
                RememberStrandMaterials(part, materials);
                stable = false;
            }
            if (!stable || frame - part.LastPlacementSample > 1)
                part.StableSamples = 0;
            else if (part.LastPlacementSample != frame)
                part.StableSamples++;
            part.LastPlacementSample = frame;
        }

        private static void PruneChangedSurfaceSlot(SurfaceProjectionState state, string slotKey)
        {
            var slash = slotKey.IndexOf('/', slotKey.IndexOf('/') + 1);
            var prefix = slotKey.Substring(0, slash + 1);
            var obsolete = new List<string>();
            foreach (var key in state.References.Keys)
                if (key.StartsWith(prefix, StringComparison.Ordinal) && !key.StartsWith(slotKey, StringComparison.Ordinal))
                    obsolete.Add(key);
            foreach (var key in obsolete)
                state.References.Remove(key);
        }

        private bool PrepareHairSlot(OCIChar actor, GameObject root, Transform anchor, string slotKey, int frame)
        {
            // Capture all parts together. A later camera angle or hidden hair card must not choose a new pose.
            var ready = true;
            var accessory = slotKey.StartsWith("accessory/", StringComparison.Ordinal);
            root.GetComponentsInChildren(true, _renderers);
            foreach (var renderer in _renderers)
                if (renderer && _slotRenderers.Contains(renderer.transform, root.transform) && SlotRenderers.GetMesh(renderer) &&
                    TryGetSurfaceMesh(actor, renderer, root.transform, anchor, slotKey, frame, false, out var surface))
                {
                    if (surface.Reference.CaptureUntil >= frame && (!accessory || surface.StableSamples < QuietFrames))
                        ready = false;
                    else
                        _strandParts.Add(surface);
                }
            _renderers.Clear();
            return ready;
        }

        // Visibility must not repaint the other hair slots. Keep only placements that have already
        // settled while this slot was visible. Never bake or initialize a hidden skinned mesh here.
        private void CollectHiddenStrandParts(OCIChar actor, GameObject root, string slotKey, int frame)
        {
            root.GetComponentsInChildren(true, _renderers);
            foreach (var renderer in _renderers)
            {
                if (!renderer || !_surfaceMeshes.TryGetValue(renderer, out var surface) ||
                    surface.Actor != actor || surface.SlotKey != slotKey || surface.Source != SlotRenderers.GetMesh(renderer) ||
                    surface.StrandGroup == null || surface.Reference.CaptureUntil >= frame)
                    continue;
                surface.LastFrame = frame;
                _strandParts.Add(surface);
            }
            _renderers.Clear();
        }

        private static int SurfaceTopology(Mesh mesh)
        {
            unchecked
            {
                var hash = (mesh.vertexCount * 397) ^ mesh.subMeshCount;
                if (mesh.isReadable)
                    for (var submesh = 0; submesh < mesh.subMeshCount; submesh++)
                        foreach (var index in mesh.GetIndices(submesh))
                            hash = (hash ^ index) * 16777619;
                return hash;
            }
        }

        private static Matrix4x4 SurfaceDrawProjection(SurfaceMesh surface, Renderer renderer, Matrix4x4 anchorProjection) =>
            surface.Snapshot ? anchorProjection : anchorProjection * surface.Reference.MeshToAnchor * renderer.worldToLocalMatrix;

        private static void DestroySurfaceMesh(SurfaceMesh surface)
        {
            if (surface.Snapshot)
                UnityEngine.Object.Destroy(surface.Snapshot);
            if (surface.StrandRigidCopy)
                UnityEngine.Object.Destroy(surface.StrandRigidCopy);
            surface.StrandGroup = null;
        }

        private void ReleaseSurfaceMeshes(OCIChar actor = null)
        {
            // Camera buffers can outlive the last render of a camera. Remove their mesh references
            // before scene replacement or global OFF retires the snapshots.
            _faceBuffers.ClearCommands();
            _cameraBuffers.ClearCommands();
            _expiredRenderers.Clear();
            foreach (var entry in _surfaceMeshes)
                if (actor == null || entry.Value.Actor == actor)
                {
                    DestroySurfaceMesh(entry.Value);
                    _expiredRenderers.Add(entry.Key);
                }
            foreach (var renderer in _expiredRenderers)
            {
                _surfaceMeshes.Remove(renderer);
                _surfaceFailures.Remove(renderer);
            }
            _expiredRenderers.Clear();
            if (actor == null)
                _surfaceFailures.Clear();
            else
            {
                foreach (var entry in _surfaceFailures)
                    if (entry.Value.Actor == actor)
                        _expiredRenderers.Add(entry.Key);
                foreach (var renderer in _expiredRenderers)
                    _surfaceFailures.Remove(renderer);
                _expiredRenderers.Clear();
            }
        }

        private void CleanupSurfaceMeshes(int frame)
        {
            _expiredRenderers.Clear();
            foreach (var entry in _surfaceFailures)
                if (!entry.Key)
                    _expiredRenderers.Add(entry.Key);
            foreach (var renderer in _expiredRenderers)
                _surfaceFailures.Remove(renderer);
            _expiredRenderers.Clear();
            foreach (var entry in _surfaceMeshes)
                if (!entry.Key || frame - entry.Value.LastFrame > 120)
                {
                    DestroySurfaceMesh(entry.Value);
                    _expiredRenderers.Add(entry.Key);
                }
            foreach (var renderer in _expiredRenderers)
            {
                _surfaceMeshes.Remove(renderer);
                _surfaceFailures.Remove(renderer);
            }
            _expiredRenderers.Clear();
            // Reference coordinates outlive transient draw meshes, so OFF/ON cannot re-project in a new pose.
        }
    }
}
