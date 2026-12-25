#nullable enable
using Godot;
using Godot.NativeInterop;
using MajdataPlay.FFmpeg.Internal;
using System;
using System.IO;

namespace MajdataPlay.GodotPlayer
{
    /// <summary>Holds the copy target and the single cached completion callback of one encoder buffer.</summary>
    internal sealed class ViewportReadbackSlot
    {
        /// <summary>Receives native arguments without converting the pixels to a managed array.</summary>
        /// <param name="args">Borrowed callback arguments.</param>
        private delegate void PixelsReceived(NativeVariantPtrArgs args);

        /// <summary>Owner that counts outstanding requests.</summary>
        private readonly ViewportReadback _owner;

        /// <summary>Encoder-sized copy target.</summary>
        private readonly Rid _texture;

        /// <summary>Cached callback, avoiding an allocation per frame.</summary>
        private readonly Callable _callback;

        /// <summary>Uniform set for the current viewport texture.</summary>
        private Rid _uniforms;

        /// <summary>Viewport texture referenced by the uniform set.</summary>
        private Rid _source;

        /// <summary>Reservation of the request in flight.</summary>
        private VideoEncodeSession.CaptureFrame? _frame;

        /// <summary>Takes ownership of a copy target.</summary>
        /// <param name="owner">Lifetime and request owner.</param>
        /// <param name="texture">Texture freed by <see cref="Release"/>.</param>
        internal unsafe ViewportReadbackSlot(ViewportReadback owner, Rid texture)
        {
            _owner = owner;
            _texture = texture;
            _callback = Callable.CreateWithUnsafeTrampoline((PixelsReceived)Complete, &Invoke);
        }

        /// <summary>Gets the shader inputs, rebuilding them after the viewport texture was replaced.</summary>
        /// <param name="device">Device owning the resources.</param>
        /// <param name="shader">Scaling shader.</param>
        /// <param name="sampler">Bilinear sampler.</param>
        /// <param name="source">Current viewport texture.</param>
        /// <returns>The uniform set for this slot.</returns>
        internal Rid Bind(RenderingDevice device, Rid shader, Rid sampler, Rid source)
        {
            // The device frees a uniform set together with a texture that it references.
            var valid = _uniforms.IsValid && device.UniformSetIsValid(_uniforms);
            if (valid && _source == source)
            {
                return _uniforms;
            }
            if (valid)
            {
                device.FreeRid(_uniforms);
            }
            using var input = new RDUniform
            {
                UniformType = RenderingDevice.UniformType.SamplerWithTexture,
                Binding = 0
            };
            input.AddId(sampler);
            input.AddId(source);
            using var output = new RDUniform
            {
                UniformType = RenderingDevice.UniformType.Image,
                Binding = 1
            };
            output.AddId(_texture);
            _source = source;
            _uniforms = device.UniformSetCreate([input, output], shader, 0);
            return _uniforms;
        }

        /// <summary>Queues the readback of the copy target.</summary>
        /// <param name="device">Device owning the texture.</param>
        /// <param name="frame">Reservation that receives the pixels.</param>
        /// <exception cref="IOException">The device rejected the request, so no completion will run.</exception>
        internal void Request(RenderingDevice device, VideoEncodeSession.CaptureFrame frame)
        {
            _frame = frame;
            var result = device.TextureGetDataAsync(_texture, 0, _callback);
            if (result != Error.Ok)
            {
                _frame = null;
                throw new IOException($"Asynchronous viewport readback failed: {result}.");
            }
        }

        /// <summary>Frees the GPU objects of an idle slot.</summary>
        /// <param name="device">Device owning the resources.</param>
        internal void Release(RenderingDevice device)
        {
            if (_uniforms.IsValid && device.UniformSetIsValid(_uniforms))
            {
                device.FreeRid(_uniforms);
            }
            if (_texture.IsValid)
            {
                device.FreeRid(_texture);
            }
        }

        /// <summary>Forwards a native call to the cached delegate.</summary>
        /// <param name="target">The delegate passed to the callable.</param>
        /// <param name="args">Borrowed callback arguments.</param>
        /// <param name="result">Always nil.</param>
        private static void Invoke(object target, NativeVariantPtrArgs args, out godot_variant result)
        {
            result = default;
            ((PixelsReceived)target)(args);
        }

        /// <summary>Copies the pixels into the reserved buffer and returns it to the encoder.</summary>
        /// <param name="args">One packed byte array with tightly packed RGBA rows.</param>
        private unsafe void Complete(NativeVariantPtrArgs args)
        {
            if (_frame is not { } frame)
            {
                return;
            }
            _frame = null;
            Exception? failure = null;
            try
            {
                using var data = NativeFuncs.godotsharp_variant_as_packed_byte_array(args[0]);
                if (data.Size != frame.Pixels.Length)
                {
                    throw new IOException($"Viewport readback returned {data.Size} of {frame.Pixels.Length} bytes.");
                }
                new ReadOnlySpan<byte>(data.Buffer, data.Size).CopyTo(frame.Pixels);
            }
            catch (Exception error)
            {
                failure = error;
            }
            _owner.Finish(frame, failure);
        }
    }
}
