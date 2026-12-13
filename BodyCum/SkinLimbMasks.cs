using System;
using System.Collections.Generic;
using UnityEngine;

namespace BodyCum
{
    internal sealed class SkinLimbMasks
    {
        private const int RetryInterval = 15;
        private const float AnkleFullRadius = .14f;
        private const float AnkleFadeRadius = .27f;
        private const float AnkleLowerFullHeight = -.045f;
        private const float AnkleLowerFadeHeight = -.10f;
        internal static readonly Vector4 DefaultTransform = new Vector4(1, 1, 0, 0);
        private readonly Dictionary<MaskKey, CacheEntry> _cache = new Dictionary<MaskKey, CacheEntry>();
        private readonly List<MaskKey> _expired = new List<MaskKey>();

        private struct MaskKey : IEquatable<MaskKey>
        {
            internal Mesh Mesh;
            internal int Slot;
            internal Texture Source;
            internal Vector4 Transform;

            public bool Equals(MaskKey other) =>
                Mesh == other.Mesh && Slot == other.Slot && Source == other.Source && Transform.Equals(other.Transform);

            public override bool Equals(object other) => other is MaskKey key && Equals(key);

            public override int GetHashCode()
            {
                unchecked { return ((Mesh.GetHashCode() * 397 ^ Slot) * 397 ^ Source.GetHashCode()) * 397 ^ Transform.GetHashCode(); }
            }
        }

        internal sealed class Layout
        {
            internal Texture2D Coverage;
            internal Texture2D ArmDirections;
        }

        private sealed class CacheEntry
        {
            internal Layout Mask;
            internal int LastUsed;
            internal int RetryAt;
            internal bool ReportedFailure;
        }

        private readonly struct AnkleRegion
        {
            private readonly Vector3 _center;
            private readonly Vector3 _shinDirection;
            private readonly float _inverseShinLength;

            internal AnkleRegion(Vector3 center, Vector3 shinDirection, float shinLength)
            {
                _center = center;
                _shinDirection = shinDirection;
                _inverseShinLength = shinLength > .01f ? 1f / shinLength : 0f;
            }

            internal float Weight(Vector3 position)
            {
                if (_inverseShinLength == 0f)
                    return 0f;
                var offset = (position - _center) * _inverseShinLength;
                var distanceSquared = offset.sqrMagnitude;
                var fade = Mathf.InverseLerp(AnkleFullRadius * AnkleFullRadius, AnkleFadeRadius * AnkleFadeRadius, distanceSquared);
                var height = Vector3.Dot(offset, _shinDirection);
                var lowerEdge = Mathf.InverseLerp(AnkleLowerFadeHeight, AnkleLowerFullHeight, height);
                return Mathf.SmoothStep(1f, 0f, fade) * Mathf.SmoothStep(0f, 1f, lowerEdge);
            }
        }

        internal Layout Get(Renderer renderer, int slot, Texture source, Vector4 transform, int frame)
        {
            if (!(renderer is SkinnedMeshRenderer skin) || !source ||
                !skin.sharedMesh || !skin.sharedMesh.isReadable || slot < 0 || slot >= skin.sharedMesh.subMeshCount)
                return null;

            var key = new MaskKey { Mesh = skin.sharedMesh, Slot = slot, Source = source, Transform = transform };
            if (!_cache.TryGetValue(key, out var entry))
            {
                entry = new CacheEntry();
                _cache.Add(key, entry);
            }
            entry.LastUsed = frame;
            if (entry.Mask == null && frame >= entry.RetryAt)
            {
                entry.RetryAt = frame + RetryInterval;
                try { entry.Mask = Bake(skin, key); }
                catch (Exception error)
                {
                    if (!entry.ReportedFailure)
                    {
                        entry.ReportedFailure = true;
                        BodyCumPlugin.Log.LogWarning("Could not extend the skin mask for " + key.Mesh.name + ": " + error.Message);
                    }
                }
            }
            return entry.Mask;
        }

        internal void Trim(int frame)
        {
            foreach (var item in _cache)
                if (frame < 0 || !item.Key.Mesh || !item.Key.Source || frame - item.Value.LastUsed > 120)
                {
                    var mask = item.Value.Mask;
                    if (mask?.Coverage) UnityEngine.Object.Destroy(mask.Coverage);
                    if (mask?.ArmDirections) UnityEngine.Object.Destroy(mask.ArmDirections);
                    _expired.Add(item.Key);
                }
            foreach (var key in _expired) _cache.Remove(key);
            _expired.Clear();
        }

        private static Layout Bake(SkinnedMeshRenderer skin, MaskKey key)
        {
            var mesh = key.Mesh;
            var uv = mesh.uv;
            var vertices = mesh.vertices;
            var normals = mesh.normals;
            var weights = mesh.boneWeights;
            if (uv.Length != mesh.vertexCount || normals.Length != uv.Length || weights.Length != uv.Length)
                return null;

            var bones = skin.bones;
            var bindPoses = mesh.bindposes;
            var leftAnkle = GetAnkleRegion(bones, bindPoses, mesh.bounds.size.y, "_L");
            var rightAnkle = GetAnkleRegion(bones, bindPoses, mesh.bounds.size.y, "_R");
            var boneGroups = Array.ConvertAll(bones, bone => bone ? LimbGroup(bone.name) : Vector3.zero);
            var groups = new Vector3[uv.Length];
            var hasLimbs = false;
            for (var i = 0; i < weights.Length; i++)
            {
                var w = weights[i];
                // A partially bound rig can otherwise leave a plausible but incomplete atlas in the cache.
                if (MissingBone(bones, w.boneIndex0, w.weight0) || MissingBone(bones, w.boneIndex1, w.weight1) ||
                    MissingBone(bones, w.boneIndex2, w.weight2) || MissingBone(bones, w.boneIndex3, w.weight3))
                    return null;
                groups[i] = WeightedGroup(boneGroups, w.boneIndex0, w.weight0) +
                    WeightedGroup(boneGroups, w.boneIndex1, w.weight1) +
                    WeightedGroup(boneGroups, w.boneIndex2, w.weight2) +
                    WeightedGroup(boneGroups, w.boneIndex3, w.weight3);
                hasLimbs |= groups[i].sqrMagnitude > .12f;
            }
            if (!hasLimbs) return null;

            var source = key.Source;
            var mask = new Texture2D(source.width, source.height, TextureFormat.RGBA32, true, true)
            {
                name = "KKS BodyCum limb coverage", hideFlags = HideFlags.HideAndDontSave,
                wrapModeU = source.wrapModeU, wrapModeV = source.wrapModeV, filterMode = source.filterMode,
                anisoLevel = source.anisoLevel
            };
            Texture2D directions = null;
            try
            {
                ReadMask(mask, source, key.Transform);
                var original = mask.GetPixels32();
                var combined = (Color32[])original.Clone();
                var arms = new Color32[combined.Length];
                var dim = new Vector2(mask.width, mask.height);
                var triangles = mesh.GetTriangles(key.Slot);
                for (var i = 0; i < triangles.Length; i += 3)
                {
                    var a = triangles[i];
                    var b = triangles[i + 1];
                    var c = triangles[i + 2];
                    if (groups[a].sqrMagnitude <= .12f && groups[b].sqrMagnitude <= .12f && groups[c].sqrMagnitude <= .12f)
                        continue;
                    Rasterize(Vector2.Scale(uv[a], dim), Vector2.Scale(uv[b], dim), Vector2.Scale(uv[c], dim),
                        groups[a], groups[b], groups[c], new Vector3(normals[a].z, normals[b].z, normals[c].z),
                        vertices[a], vertices[b], vertices[c], leftAnkle, rightAnkle,
                        original, combined, arms, mask.width, mask.height);
                }
                mask.SetPixels32(combined);
                mask.Apply(true, true);
                directions = new Texture2D(mask.width, mask.height, TextureFormat.RGBA32, false, true)
                {
                    name = "BodyCum arm UV directions", hideFlags = HideFlags.HideAndDontSave,
                    filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp
                };
                directions.SetPixels32(arms);
                directions.Apply(false, true);
                return new Layout { Coverage = mask, ArmDirections = directions };
            }
            catch
            {
                UnityEngine.Object.Destroy(mask);
                if (directions) UnityEngine.Object.Destroy(directions);
                throw;
            }
        }

        private static AnkleRegion GetAnkleRegion(Transform[] bones, Matrix4x4[] bindPoses, float bodyHeight, string side)
        {
            if (!TryGetBindPosition(bones, bindPoses, "cf_j_foot" + side, out var foot) &&
                !TryGetBindPosition(bones, bindPoses, "cf_s_leg03" + side, out foot))
                return default;

            // Some replacement meshes omit the dedicated knee joint from their skin bindings.
            var referenceShin = .23f * bodyHeight;
            if (TryGetBindPosition(bones, bindPoses, "cf_j_leg02" + side, out var knee) ||
                TryGetBindPosition(bones, bindPoses, "cf_s_leg02" + side, out knee))
            {
                var shin = knee - foot;
                var length = shin.magnitude;
                if (length >= referenceShin * .5f && length > .01f)
                    return new AnkleRegion(foot, shin / length, length);
            }
            return new AnkleRegion(foot, Vector3.up, referenceShin);
        }

        private static bool TryGetBindPosition(Transform[] bones, Matrix4x4[] bindPoses, string name, out Vector3 position)
        {
            for (var i = 0; i < Mathf.Min(bones.Length, bindPoses.Length); i++)
                if (bones[i] && string.Equals(bones[i].name, name, StringComparison.OrdinalIgnoreCase))
                {
                    // Convert the joint origin to mesh-local bind space. FK must not move the mask.
                    position = bindPoses[i].inverse.MultiplyPoint3x4(Vector3.zero);
                    return true;
                }
            position = Vector3.zero;
            return false;
        }

        private static bool MissingBone(Transform[] bones, int index, float weight) =>
            weight > 0 && (index < 0 || index >= bones.Length || !bones[index]);

        private static Vector3 WeightedGroup(Vector3[] groups, int index, float weight) =>
            weight > 0 ? groups[index] * weight : Vector3.zero;

        private static Vector3 LimbGroup(string name)
        {
            // Both Sunshine skeletons put the joint family after the two rig prefixes.
            var left = name.EndsWith("_L", StringComparison.Ordinal);
            if (!left && !name.EndsWith("_R", StringComparison.Ordinal))
                return Vector3.zero;
            var start = name.IndexOf('_', name.IndexOf('_') + 1) + 1;
            var joint = name.Substring(start);
            if (joint.StartsWith("arm", StringComparison.Ordinal) || joint.StartsWith("forearm", StringComparison.Ordinal) ||
                joint.StartsWith("elbo", StringComparison.Ordinal) || joint.StartsWith("wrist", StringComparison.Ordinal))
                return left ? Vector3.right : Vector3.up;
            if (joint.StartsWith("hand", StringComparison.Ordinal))
                return (left ? Vector3.right : Vector3.up) * .65f;
            if (joint.StartsWith("thumb", StringComparison.Ordinal) || joint.StartsWith("index", StringComparison.Ordinal) ||
                joint.StartsWith("middle", StringComparison.Ordinal) || joint.StartsWith("ring", StringComparison.Ordinal) ||
                joint.StartsWith("little", StringComparison.Ordinal))
                return (left ? Vector3.right : Vector3.up) * .65f;
            if (joint.StartsWith("leg", StringComparison.Ordinal) || joint.StartsWith("foot", StringComparison.Ordinal) ||
                joint.StartsWith("toes", StringComparison.Ordinal))
                return Vector3.forward;
            return Vector3.zero;
        }

        private static void ReadMask(Texture2D result, Texture source, Vector4 transform)
        {
            var target = RenderTexture.GetTemporary(result.width, result.height, 0,
                RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear);
            var previous = RenderTexture.active;
            var srgb = GL.sRGBWrite;
            try
            {
                GL.sRGBWrite = false;
                Graphics.Blit(source, target, new Vector2(transform.x, transform.y), new Vector2(transform.z, transform.w));
                RenderTexture.active = target;
                result.ReadPixels(new Rect(0, 0, result.width, result.height), 0, 0, false);
            }
            finally
            {
                GL.sRGBWrite = srgb;
                RenderTexture.active = previous;
                RenderTexture.ReleaseTemporary(target);
            }
        }

        private static void Rasterize(Vector2 a, Vector2 b, Vector2 c, Vector3 groupA, Vector3 groupB, Vector3 groupC,
            Vector3 front, Vector3 pointA, Vector3 pointB, Vector3 pointC, AnkleRegion leftAnkle, AnkleRegion rightAnkle,
            Color32[] original, Color32[] combined, Color32[] arms, int width, int height)
        {
            var det = Cross(b - a, c - a);
            if (Mathf.Abs(det) < .00001f) return;
            var lo = Vector2.Min(a, Vector2.Min(b, c));
            var hi = Vector2.Max(a, Vector2.Max(b, c));
            var left = Mathf.Max(0, Mathf.FloorToInt(lo.x));
            var right = Mathf.Min(width, Mathf.CeilToInt(hi.x));
            var bottom = Mathf.Max(0, Mathf.FloorToInt(lo.y));
            var top = Mathf.Min(height, Mathf.CeilToInt(hi.y));
            for (var y = bottom; y < top; y++)
                for (var x = left; x < right; x++)
                {
                    var offset = new Vector2(x + .5f, y + .5f) - a;
                    var wb = Cross(offset, c - a) / det;
                    var wc = Cross(b - a, offset) / det;
                    var wa = 1f - wb - wc;
                    if (wa < 0 || wb < 0 || wc < 0) continue;

                    var index = y * width + x;
                    var group = groupA * wa + groupB * wb + groupC * wc;
                    // Enter the rotated tile before the painted region begins, so the shoulder
                    // transition stays within the existing coverage fade.
                    if (group.x > .25f) arms[index].r = 255;
                    if (group.y > .25f) arms[index].g = 255;
                    // An arm or hand must dominate the skin weights before the authored KK
                    // atlas is used. Fade across the shoulder without touching the torso UVs.
                    var armsWeight = group.x + group.y;
                    var atlasWeight = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(.50f, .62f, armsWeight));
                    if (group.z > .5f)
                    {
                        var position = pointA * wa + pointB * wb + pointC * wc;
                        var ankleWeight = Mathf.Max(leftAnkle.Weight(position), rightAnkle.Weight(position));
                        atlasWeight = Mathf.Max(atlasWeight, ankleWeight * Mathf.InverseLerp(.5f, .7f, group.z));
                    }
                    arms[index].b = (byte)Mathf.Max(arms[index].b, Mathf.RoundToInt(atlasWeight * 255f));
                    var originalColor = original[index];
                    if (originalColor.r > 3 || originalColor.g > 3 || originalColor.b > 3)
                        continue;
                    var upper = armsWeight > group.z;
                    var amount = Mathf.InverseLerp(.35f, .8f, upper ? armsWeight : group.z);
                    var intensity = (byte)Mathf.RoundToInt(Mathf.SmoothStep(0, 1, amount) * 255);
                    var current = combined[index];
                    if (intensity <= Mathf.Max(current.r, Mathf.Max(current.g, current.b)))
                        continue;
                    var facingFront = front.x * wa + front.y * wb + front.z * wc >= 0;
                    // Preserve the stock region controls: red/blue are upper, green/yellow are lower.
                    combined[index] = upper
                        ? (facingFront ? new Color32(intensity, 0, 0, originalColor.a) : new Color32(0, 0, intensity, originalColor.a))
                        : new Color32(facingFront ? (byte)0 : intensity, intensity, 0, originalColor.a);
                }
        }

        private static float Cross(Vector2 a, Vector2 b) => a.x * b.y - a.y * b.x;
    }
}
