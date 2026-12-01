using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace BodyCum
{
    internal sealed class JuiceCameraBuffers
    {
        private const CameraEvent DrawEvent = CameraEvent.AfterForwardAlpha;
        private readonly Dictionary<Camera, CommandBuffer> _buffers = new Dictionary<Camera, CommandBuffer>();
        private readonly List<Camera> _expiredCameras = new List<Camera>();

        internal CommandBuffer Begin(Camera camera)
        {
            _buffers.TryGetValue(camera, out var buffer);
            buffer?.Clear();
            return buffer;
        }

        internal CommandBuffer Create(Camera camera)
        {
            var buffer = new CommandBuffer { name = "SkinEffects Juices Projection" };
            _buffers.Add(camera, buffer);
            camera.AddCommandBuffer(DrawEvent, buffer);
            return buffer;
        }

        internal void Remove(Camera camera, CommandBuffer buffer)
        {
            if (camera)
                camera.RemoveCommandBuffer(DrawEvent, buffer);
            buffer.Release();
            _buffers.Remove(camera);
        }

        internal void ClearCommands()
        {
            foreach (var buffer in _buffers.Values)
                buffer.Clear();
        }

        internal void Trim()
        {
            foreach (var entry in _buffers)
                if (!entry.Key)
                    _expiredCameras.Add(entry.Key);
            foreach (var camera in _expiredCameras)
                Remove(camera, _buffers[camera]);
            _expiredCameras.Clear();
        }

        internal void Release()
        {
            foreach (var entry in _buffers)
            {
                if (entry.Key)
                    entry.Key.RemoveCommandBuffer(DrawEvent, entry.Value);
                entry.Value.Release();
            }
            _buffers.Clear();
        }
    }
}
