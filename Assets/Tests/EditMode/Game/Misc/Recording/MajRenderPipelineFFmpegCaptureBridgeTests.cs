using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using MajdataPlay.FFmpeg;
using MajdataPlay.Recording;
using MajdataPlay.Rendering;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

#nullable enable
namespace MajdataPlay.Tests.Game.Misc.Recording
{
    /// <summary>Verifies that <see cref="MajRenderPipelineFFmpegCaptureBridge"/> connects the FFmpeg capturer to MRP.</summary>
    public class MajRenderPipelineFFmpegCaptureBridgeTests
    {
        /// <summary>Creates a pipeline asset without running its native constructor; the bridge only tests its type.</summary>
        /// <typeparam name="T">The pipeline asset type.</typeparam>
        /// <returns>A managed shell of the asset.</returns>
        private static T Shell<T>() where T : RenderPipelineAsset
        {
            return (T)RuntimeHelpers.GetUninitializedObject(typeof(T));
        }

        /// <summary>Checks that the Editor registers the bridge when it loads, before any recording can start.</summary>
        [Test]
        public void EditorLoad_RegistersBridge()
        {
            Assert.That(FFmpegCaptureBridges.Resolve(Shell<MajRenderPipelineAsset>()), Is.SameAs(MajRenderPipelineFFmpegCaptureBridge.Instance));
        }

        /// <summary>Checks that installing registers the bridge for MRP only, and that installing again keeps one registration.</summary>
        [Test]
        public void Install_RegistersBridgeForMrpOnly()
        {
            MajRenderPipelineFFmpegCaptureBridge.Install();
            MajRenderPipelineFFmpegCaptureBridge.Install();

            Assert.That(FFmpegCaptureBridges.Resolve(Shell<MajRenderPipelineAsset>()), Is.SameAs(MajRenderPipelineFFmpegCaptureBridge.Instance));
            Assert.That(FFmpegCaptureBridges.Resolve(Shell<OtherPipelineAsset>()), Is.Not.SameAs(MajRenderPipelineFFmpegCaptureBridge.Instance));
            Assert.That(MajRenderPipelineFFmpegCaptureBridge.Instance.Supports(Shell<MajRenderPipelineAsset>()), Is.True);
            Assert.That(MajRenderPipelineFFmpegCaptureBridge.Instance.Supports(Shell<OtherPipelineAsset>()), Is.False);
        }

        /// <summary>Checks that actions are forwarded to MRP's bridge and that removal reaches it after the camera is destroyed.</summary>
        [Test]
        public void Actions_AreForwardedToMrpAndRemovableAfterDestroy()
        {
            var actions = PrivateMember.GetStaticField<Dictionary<Camera, Action<RenderTargetIdentifier, CommandBuffer>[]>>(
                typeof(MajCameraCaptureBridge), "s_actions");
            var camera = new GameObject("FFmpeg MRP bridge test").AddComponent<Camera>();
            Action<RenderTargetIdentifier, CommandBuffer> action = (_, _) => { };
            try
            {
                MajRenderPipelineFFmpegCaptureBridge.Instance.AddCaptureAction(camera, action);
                Assert.That(MajCameraCaptureBridge.GetCaptureActions(camera), Is.EqualTo(new[] { action }));
            }
            finally
            {
                Object.DestroyImmediate(camera.gameObject);
            }

            Assert.That(actions.ContainsKey(camera), Is.True, "a destroyed camera keeps its entry until it is removed");
            MajRenderPipelineFFmpegCaptureBridge.Instance.RemoveCaptureAction(camera, action);
            Assert.That(actions.ContainsKey(camera), Is.False);
        }

        /// <summary>Checks that native capture receives the resolved MRP texture without a duplicate identifier action.</summary>
        [Test]
        public void TextureActions_RegisterOnceAndDetachAfterDestruction()
        {
            var camera = new GameObject("FFmpeg Metal bridge test").AddComponent<Camera>();
            IFFmpegTextureCaptureBridge bridge = MajRenderPipelineFFmpegCaptureBridge.Instance;
            Action<RenderTexture, CommandBuffer> callback = (_, _) => { };
            try
            {
                bridge.AddTextureCaptureAction(camera, callback);
                bridge.AddTextureCaptureAction(camera, callback);
                Assert.That(MajCameraCaptureBridge.GetCaptureActions(camera), Is.Empty);
                Assert.That(MajCameraCaptureBridge.GetTextureCaptureActions(camera), Is.EqualTo(new[] { callback }));
            }
            finally
            {
                Object.DestroyImmediate(camera.gameObject);
                bridge.RemoveTextureCaptureAction(camera, callback);
            }

            var entries = PrivateMember.GetStaticField<Dictionary<Camera, Action<RenderTexture, CommandBuffer>[]>>(
                typeof(MajCameraCaptureBridge), "s_textures");
            Assert.That(entries.ContainsKey(camera), Is.False);
        }

        /// <summary>A pipeline asset type that MRP does not render with.</summary>
        private sealed class OtherPipelineAsset : RenderPipelineAsset
        {
            /// <summary>Never called; the tests only pass the asset by reference.</summary>
            /// <returns>Never returns.</returns>
            /// <exception cref="NotSupportedException">Always.</exception>
            protected override RenderPipeline CreatePipeline()
            {
                throw new NotSupportedException();
            }
        }
    }
}
