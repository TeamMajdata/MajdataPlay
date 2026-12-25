#nullable enable
using Godot;
using MajdataPlay.FFmpeg.Internal;
using System;
using System.Threading.Tasks;

namespace MajdataPlay.GodotPlayer
{
    /// <summary>Owns the GPU copies and asynchronous readbacks that fill reserved encoder frames.</summary>
    /// <remarks>
    /// Mirrors the capture resources of FFmpegCameraCapturer. All members and completions run on the
    /// main thread, which is also the rendering thread of the project's thread model.
    /// </remarks>
    internal sealed class ViewportReadback
    {
        /// <summary>Invocation size declared by ViewportReadback.glsl.</summary>
        private const uint GroupSize = 8;

        /// <summary>Global device that also renders the viewport.</summary>
        private readonly RenderingDevice _device;

        /// <summary>Viewport render target, stable for the lifetime of the player.</summary>
        private readonly Viewport _viewport;

        /// <summary>Encoder receiving pixels and errors.</summary>
        private readonly VideoEncodeSession _session;

        /// <summary>One copy target per encoder buffer.</summary>
        private readonly ViewportReadbackSlot[] _slots;

        /// <summary>Completes after the last outstanding request released the GPU objects.</summary>
        private readonly TaskCompletionSource _released = new();

        /// <summary>Encoded width in pixels.</summary>
        private readonly int _width;

        /// <summary>Encoded height in pixels.</summary>
        private readonly int _height;

        /// <summary>Compute shader that scales the viewport.</summary>
        private Rid _shader;

        /// <summary>Pipeline of the scaling shader.</summary>
        private Rid _pipeline;

        /// <summary>Bilinear sampler of the original blit.</summary>
        private Rid _sampler;

        /// <summary>Requests whose completion has not run.</summary>
        private int _pending;

        /// <summary>Whether the owner asked to release the GPU objects.</summary>
        private bool _closing;

        /// <summary>Allocates every GPU object before the first frame.</summary>
        /// <param name="device">Device that renders the viewport.</param>
        /// <param name="viewport">Source of the recorded picture.</param>
        /// <param name="session">Encoder owning the CPU buffers.</param>
        /// <param name="width">Encoded width in pixels.</param>
        /// <param name="height">Encoded height in pixels.</param>
        /// <param name="capacity">Number of encoder buffers.</param>
        /// <exception cref="InvalidOperationException">The device rejected a capture resource.</exception>
        private ViewportReadback(RenderingDevice device, Viewport viewport, VideoEncodeSession session,
            int width, int height, int capacity)
        {
            _device = device;
            _viewport = viewport;
            _session = session;
            _width = width;
            _height = height;
            _slots = new ViewportReadbackSlot[capacity];
            try
            {
                using var file = GD.Load<RDShaderFile>("res://Runtime/ViewportReadback.glsl");
                using var code = file.GetSpirV();
                _shader = device.ShaderCreateFromSpirV(code);
                _pipeline = device.ComputePipelineCreate(_shader);
                using var filter = new RDSamplerState
                {
                    MinFilter = RenderingDevice.SamplerFilter.Linear,
                    MagFilter = RenderingDevice.SamplerFilter.Linear
                };
                _sampler = device.SamplerCreate(filter);
                using var format = new RDTextureFormat
                {
                    Width = (uint)width,
                    Height = (uint)height,
                    Format = RenderingDevice.DataFormat.R8G8B8A8Unorm,
                    UsageBits = RenderingDevice.TextureUsageBits.StorageBit | RenderingDevice.TextureUsageBits.CanCopyFromBit
                };
                using var view = new RDTextureView();
                for (var i = 0; i < capacity; i++)
                {
                    var texture = device.TextureCreate(format, view);
                    _slots[i] = new ViewportReadbackSlot(this, texture);
                    if (!texture.IsValid)
                    {
                        throw new InvalidOperationException("The capture texture could not be created.");
                    }
                }
                if (!_pipeline.IsValid || !_sampler.IsValid)
                {
                    throw new InvalidOperationException("The capture pipeline could not be created.");
                }
            }
            catch
            {
                Release();
                throw;
            }
        }

        /// <summary>Opens asynchronous capture on renderers that expose a rendering device.</summary>
        /// <param name="viewport">Source of the recorded picture.</param>
        /// <param name="session">Encoder owning the CPU buffers.</param>
        /// <param name="width">Encoded width in pixels.</param>
        /// <param name="height">Encoded height in pixels.</param>
        /// <param name="capacity">Number of encoder buffers.</param>
        /// <returns>The capture resources, or null on the Compatibility renderer.</returns>
        /// <exception cref="InvalidOperationException">The device rejected a capture resource.</exception>
        internal static ViewportReadback? TryCreate(Viewport viewport, VideoEncodeSession session,
            int width, int height, int capacity)
        {
            var device = RenderingServer.GetRenderingDevice();
            if (device == null)
            {
                return null;
            }
            return new ViewportReadback(device, viewport, session, width, height, capacity);
        }

        /// <summary>Copies the finished viewport and requests its pixels for one reserved frame.</summary>
        /// <param name="frame">Session reservation, always returned by this object.</param>
        internal void Request(VideoEncodeSession.CaptureFrame frame)
        {
            var slot = _slots[frame.Slot];
            _pending++;
            try
            {
                var target = RenderingServer.ViewportGetTexture(_viewport.GetViewportRid());
                var source = RenderingServer.TextureGetRdTexture(target);
                var uniforms = slot.Bind(_device, _shader, _sampler, source);
                var list = _device.ComputeListBegin();
                _device.ComputeListBindComputePipeline(list, _pipeline);
                _device.ComputeListBindUniformSet(list, uniforms, 0);
                _device.ComputeListDispatch(list, GetGroups(_width), GetGroups(_height), 1);
                _device.ComputeListEnd();
                slot.Request(_device, frame);
            }
            catch (Exception error)
            {
                Finish(frame, error);
            }
        }

        /// <summary>Returns a reservation to the encoder after its request has finished.</summary>
        /// <param name="frame">Reservation passed to <see cref="Request"/>.</param>
        /// <param name="error">Failure that left the buffer without pixels, or null.</param>
        internal void Finish(VideoEncodeSession.CaptureFrame frame, Exception? error)
        {
            if (error != null)
            {
                _session.Fail(error);
            }
            _session.CompleteReadback(frame, error == null);
            _pending--;
            if (_closing && _pending == 0)
            {
                Release();
            }
        }

        /// <summary>Releases the GPU objects once no request refers to them.</summary>
        /// <returns>A task that completes with the last request. The renderer must keep drawing until then.</returns>
        internal Task CloseAsync()
        {
            if (!_closing)
            {
                _closing = true;
                if (_pending == 0)
                {
                    Release();
                }
            }
            return _released.Task;
        }

        /// <summary>Rounds a dimension up to whole shader groups.</summary>
        /// <param name="pixels">Encoded dimension.</param>
        /// <returns>The number of groups to dispatch.</returns>
        private static uint GetGroups(int pixels)
        {
            return ((uint)pixels + GroupSize - 1) / GroupSize;
        }

        /// <summary>Frees all objects created by the constructor, including a partial set.</summary>
        private void Release()
        {
            foreach (var slot in _slots)
            {
                slot?.Release(_device);
            }
            foreach (var resource in new[] { _pipeline, _shader, _sampler })
            {
                if (resource.IsValid)
                {
                    _device.FreeRid(resource);
                }
            }
            _released.TrySetResult();
        }
    }
}
