using System.Collections.Generic;
using UnityEngine;

namespace BodyCum
{
    internal sealed class SlotRenderers
    {
        private readonly HashSet<Transform> _roots = new HashSet<Transform>();

        internal void Clear() => _roots.Clear();

        internal void Add(GameObject[] roots)
        {
            if (roots == null)
                return;
            foreach (var root in roots)
                if (root)
                    _roots.Add(root.transform);
        }

        internal bool Contains(Transform renderer, Transform root)
        {
            for (var current = renderer; current && current != root; current = current.parent)
                if (_roots.Contains(current))
                    return false;
            return true;
        }

        internal static Mesh GetMesh(Renderer renderer)
        {
            var skinned = renderer as SkinnedMeshRenderer;
            if (skinned)
                return skinned.sharedMesh;
            return renderer is MeshRenderer ? renderer.GetComponent<MeshFilter>()?.sharedMesh : null;
        }
    }
}
