using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using MajdataPlay.FFmpeg;
using MajdataPlay.FFmpeg.Internal;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Rendering;

#nullable enable
namespace MajdataPlay.Tests.Plugins.FFmpeg
{
    /// <summary>Verifies how capture bridges are registered, selected for a pipeline and tracked by a recording's route.</summary>
    /// <remarks>
    /// The registry and the route only compare references and call the bridges, so managed shells stand in for the camera and the
    /// pipeline assets, and the tests also run outside Unity.
    /// </remarks>
    public class FFmpegCaptureBridgesTests
    {
        /// <summary>The bridges that a test registered, unregistered again after it.</summary>
        private readonly List<IFFmpegCaptureBridge> _registered = new List<IFFmpegCaptureBridge>();

        /// <summary>Unregisters the bridges that the test registered, leaving those of the host.</summary>
        [TearDown]
        public void TearDown()
        {
            foreach (var bridge in _registered)
            {
                FFmpegCaptureBridges.Unregister(bridge);
            }

            _registered.Clear();
        }

        /// <summary>Creates an engine object without running its native constructor.</summary>
        /// <typeparam name="T">The engine object type.</typeparam>
        /// <returns>A managed shell that only serves as a reference.</returns>
        internal static T Shell<T>() where T : UnityEngine.Object
        {
            return (T)RuntimeHelpers.GetUninitializedObject(typeof(T));
        }

        /// <summary>Registers a bridge for the duration of the test.</summary>
        /// <param name="bridge">The bridge to register.</param>
        /// <returns>The same bridge.</returns>
        private RecordingBridge Register(RecordingBridge bridge)
        {
            FFmpegCaptureBridges.Register(bridge);
            _registered.Add(bridge);
            return bridge;
        }

        /// <summary>Checks that the Built-in pipeline uses no bridge.</summary>
        [Test]
        public void Resolve_BuiltInPipeline_ReturnsNull()
        {
            Register(new RecordingBridge("any", _ => true));

            Assert.That(FFmpegCaptureBridges.Resolve(null), Is.Null);
        }

        /// <summary>Checks that a pipeline no registered bridge supports uses Core RP's bridge.</summary>
        [Test]
        public void Resolve_UnsupportedPipeline_FallsBackToCore()
        {
            Register(new RecordingBridge("other", pipeline => pipeline is OtherPipelineAsset));

            Assert.That(FFmpegCaptureBridges.Resolve(Shell<TestPipelineAsset>()), Is.SameAs(FFmpegCaptureBridges.Core));
        }

        /// <summary>Checks that the first registered bridge that supports the pipeline is selected, and that unregistering it falls back.</summary>
        [Test]
        public void Resolve_PrefersFirstSupportingRegisteredBridge()
        {
            var pipeline = Shell<TestPipelineAsset>();
            var first = Register(new RecordingBridge("first", asset => asset is TestPipelineAsset));
            var second = Register(new RecordingBridge("second", asset => asset is TestPipelineAsset));

            Assert.That(FFmpegCaptureBridges.Resolve(pipeline), Is.SameAs(first));

            FFmpegCaptureBridges.Unregister(first);
            Assert.That(FFmpegCaptureBridges.Resolve(pipeline), Is.SameAs(second));

            FFmpegCaptureBridges.Unregister(second);
            Assert.That(FFmpegCaptureBridges.Resolve(pipeline), Is.SameAs(FFmpegCaptureBridges.Core));
        }

        /// <summary>Checks that registering a bridge twice keeps one registration, and that null bridges are rejected.</summary>
        [Test]
        public void Register_IsIdempotentAndRejectsNull()
        {
            var pipeline = Shell<TestPipelineAsset>();
            var bridge = Register(new RecordingBridge("bridge", asset => asset is TestPipelineAsset));
            FFmpegCaptureBridges.Register(bridge);

            FFmpegCaptureBridges.Unregister(bridge);

            Assert.That(FFmpegCaptureBridges.Resolve(pipeline), Is.SameAs(FFmpegCaptureBridges.Core));
            Assert.DoesNotThrow(() => FFmpegCaptureBridges.Unregister(bridge));
            Assert.Throws<ArgumentNullException>(() => FFmpegCaptureBridges.Register(null!));
            Assert.Throws<ArgumentNullException>(() => FFmpegCaptureBridges.Unregister(null!));
        }

        /// <summary>Checks that the route adds the action once and moves it by removing it from the old bridge before adding it to the new one.</summary>
        [Test]
        public void Route_MovesActionBetweenBridges()
        {
            var log = new List<string>();
            var first = new RecordingBridge("first", _ => true, log);
            var second = new RecordingBridge("second", _ => true, log);
            var camera = Shell<Camera>();
            Action<RenderTargetIdentifier, CommandBuffer> action = (_, _) => { };
            var route = new CaptureBridgeRoute();

            route.MoveTo(camera, action, first);
            route.MoveTo(camera, action, first);
            route.MoveTo(camera, action, second);
            route.MoveTo(camera, action, null);

            Assert.That(log, Is.EqualTo(new[] { "first.Add", "first.Remove", "second.Add", "second.Remove" }));
            Assert.That(route.Current, Is.Null);
            Assert.That(first.Actions, Is.Empty);
            Assert.That(second.Actions, Is.Empty);
        }

        /// <summary>Checks that an action stays removable from the bridge that added it after that bridge is unregistered.</summary>
        [Test]
        public void Route_RemovesFromAddingBridgeAfterUnregistration()
        {
            var pipeline = Shell<TestPipelineAsset>();
            var bridge = Register(new RecordingBridge("host", asset => asset is TestPipelineAsset));
            var camera = Shell<Camera>();
            Action<RenderTargetIdentifier, CommandBuffer> action = (_, _) => { };
            var route = new CaptureBridgeRoute();
            route.MoveTo(camera, action, FFmpegCaptureBridges.Resolve(pipeline));

            FFmpegCaptureBridges.Unregister(bridge);
            var next = FFmpegCaptureBridges.Resolve(pipeline);
            Assert.That(next, Is.SameAs(FFmpegCaptureBridges.Core));
            route.MoveTo(camera, action, null);

            Assert.That(bridge.Actions, Is.Empty);
            Assert.That(route.Current, Is.Null);
        }

        /// <summary>Checks that a lost camera reference or action skips removal and clears the route.</summary>
        [Test]
        public void Route_WithoutCameraReference_ClearsWithoutRemoving()
        {
            var log = new List<string>();
            var bridge = new RecordingBridge("bridge", _ => true, log);
            Action<RenderTargetIdentifier, CommandBuffer> action = (_, _) => { };
            var route = new CaptureBridgeRoute();
            route.MoveTo(Shell<Camera>(), action, bridge);

            route.MoveTo(null, action, null);

            Assert.That(log, Is.EqualTo(new[] { "bridge.Add" }));
            Assert.That(route.Current, Is.Null);
        }

        /// <summary>Checks that the route records no bridge when adding the action fails.</summary>
        [Test]
        public void Route_FailedAdd_LeavesNoCurrentBridge()
        {
            var bridge = new RecordingBridge("bridge", _ => true) { FailAdd = true };
            Action<RenderTargetIdentifier, CommandBuffer> action = (_, _) => { };
            var route = new CaptureBridgeRoute();

            Assert.Throws<InvalidOperationException>(() => route.MoveTo(Shell<Camera>(), action, bridge));
            Assert.That(route.Current, Is.Null);
        }

        /// <summary>A pipeline asset type that tests select bridges for.</summary>
        private sealed class TestPipelineAsset : RenderPipelineAsset
        {
            /// <summary>Never called; the tests only pass the asset by reference.</summary>
            /// <returns>Never returns.</returns>
            /// <exception cref="NotSupportedException">Always.</exception>
            protected override RenderPipeline CreatePipeline()
            {
                throw new NotSupportedException();
            }
        }

        /// <summary>A pipeline asset type that no test pipeline is.</summary>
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

        /// <summary>Records the actions that a capturer adds and removes.</summary>
        private sealed class RecordingBridge : IFFmpegCaptureBridge
        {
            /// <summary>The name written to the call log.</summary>
            private readonly string _name;
            /// <summary>Decides which pipelines the bridge supports.</summary>
            private readonly Func<RenderPipelineAsset, bool> _supports;
            /// <summary>The shared call log, or null.</summary>
            private readonly List<string>? _log;

            /// <summary>Creates a bridge.</summary>
            /// <param name="name">The name written to the call log.</param>
            /// <param name="supports">Decides which pipelines the bridge supports.</param>
            /// <param name="log">The shared call log, or null.</param>
            public RecordingBridge(string name, Func<RenderPipelineAsset, bool> supports, List<string>? log = null)
            {
                _name = name;
                _supports = supports;
                _log = log;
            }

            /// <summary>Gets the actions that are currently added.</summary>
            public List<Action<RenderTargetIdentifier, CommandBuffer>> Actions { get; } =
                new List<Action<RenderTargetIdentifier, CommandBuffer>>();

            /// <summary>Gets or sets whether adding an action fails.</summary>
            public bool FailAdd { get; set; }

            /// <summary>Applies the configured pipeline test.</summary>
            /// <param name="pipeline">The active pipeline asset.</param>
            /// <returns>Whether the bridge supports the pipeline.</returns>
            public bool Supports(RenderPipelineAsset pipeline)
            {
                return _supports(pipeline);
            }

            /// <summary>Records an added action.</summary>
            /// <param name="camera">The camera, unused.</param>
            /// <param name="action">The action to record.</param>
            /// <exception cref="InvalidOperationException">Adding is configured to fail.</exception>
            public void AddCaptureAction(Camera camera, Action<RenderTargetIdentifier, CommandBuffer> action)
            {
                if (FailAdd)
                {
                    throw new InvalidOperationException("Add failed.");
                }

                _log?.Add(_name + ".Add");
                Actions.Add(action);
            }

            /// <summary>Records a removed action.</summary>
            /// <param name="camera">The camera, unused.</param>
            /// <param name="action">The action to remove.</param>
            public void RemoveCaptureAction(Camera camera, Action<RenderTargetIdentifier, CommandBuffer> action)
            {
                _log?.Add(_name + ".Remove");
                Actions.Remove(action);
            }
        }
    }
}
