using System.Collections.Generic;
using UnityEngine;

namespace BodyCum
{
    internal sealed class JuiceDrawMaterials
    {
        private readonly Dictionary<Renderer, RendererMaterials> _layers = new Dictionary<Renderer, RendererMaterials>();
        private readonly List<Renderer> _expiredRenderers = new List<Renderer>();

        private sealed class RendererMaterials
        {
            internal readonly Dictionary<int, Material> Materials = new Dictionary<int, Material>();
            internal int LastFrame;
        }

        internal Material Get(Shader shader, Renderer renderer, int index, int frame)
        {
            if (!_layers.TryGetValue(renderer, out var layer))
            {
                layer = new RendererMaterials();
                _layers.Add(renderer, layer);
            }
            layer.LastFrame = frame;
            if (!layer.Materials.TryGetValue(index, out var material) || !material || material.shader != shader)
            {
                if (material)
                    UnityEngine.Object.Destroy(material);
                material = new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
                layer.Materials[index] = material;
            }
            return material;
        }

        internal void Trim(int frame)
        {
            foreach (var entry in _layers)
                if (!entry.Key || frame - entry.Value.LastFrame > 120)
                    _expiredRenderers.Add(entry.Key);
            foreach (var renderer in _expiredRenderers)
            {
                DestroyMaterials(_layers[renderer]);
                _layers.Remove(renderer);
            }
            _expiredRenderers.Clear();
        }

        internal void Release()
        {
            foreach (var entry in _layers)
                DestroyMaterials(entry.Value);
            _layers.Clear();
        }

        private static void DestroyMaterials(RendererMaterials layer)
        {
            foreach (var material in layer.Materials.Values)
                UnityEngine.Object.Destroy(material);
        }
    }
}
