#nullable enable
using Godot;
using MajdataPlay.GodotPlayer;
using NUnit.Framework;
using System;
using System.Runtime.CompilerServices;

namespace MajdataPlay.Tests.GodotValidation
{
    /// <summary>Checks scene loading while the finalizer of a collected resource wrapper is still pending.</summary>
    public class SceneResourcesTests
    {
        /// <summary>The engine error caused by an empty wrapper handle.</summary>
        private const string EmptyHandle = "Handle is not initialized";

        /// <summary>The shared resource of the temporary scene.</summary>
        private const string ResourcePath = "user://scene_resources_test.tres";

        /// <summary>A scene that references the shared resource.</summary>
        private const string ScenePath = "user://scene_resources_test.tscn";

        /// <summary>Counts the engine errors of the current test.</summary>
        private ErrorCounter _errors = null!;

        /// <summary>Saves a scene with an external resource and starts observing the engine log.</summary>
        [SetUp]
        public void SetUp()
        {
            SaveScene();
            SceneResources.ReleaseUnused();
            Assert.That(ResourceLoader.HasCached(ResourcePath), Is.False);
            _errors = new ErrorCounter(EmptyHandle);
            OS.AddLogger(_errors);
        }

        /// <summary>Stops observing the engine log and removes the temporary files.</summary>
        [TearDown]
        public void TearDown()
        {
            DelayedFinalizer.Release();
            GC.WaitForPendingFinalizers();
            OS.RemoveLogger(_errors);
            _errors.Dispose();
            DirAccess.RemoveAbsolute(ScenePath);
            DirAccess.RemoveAbsolute(ResourcePath);
        }

        /// <summary>Reproduces the engine defect that <see cref="SceneResources"/> avoids.</summary>
        /// <remarks>A failure means that the engine no longer needs the workaround.</remarks>
        [Test]
        public void Load_DuringPendingFinalizer_ReportsEmptyHandle()
        {
            DropWrapper();

            LoadScene();
            LoadScene();

            Assert.That(_errors.Count, Is.GreaterThan(0));
        }

        /// <summary>Checks that no pending wrapper survives until the scene is loaded.</summary>
        [Test]
        public void ReleaseUnused_CompletesPendingFinalizers()
        {
            DropWrapper();
            DelayedFinalizer.ReleaseAfter(TimeSpan.FromMilliseconds(100));

            SceneResources.ReleaseUnused();
            Assert.That(ResourceLoader.HasCached(ResourcePath), Is.False);
            LoadScene();
            LoadScene();

            Assert.That(_errors.Count, Is.Zero);
        }

        /// <summary>Holds up the finalizer thread, then collects the only owner of the cached resource.</summary>
        private static void DropWrapper()
        {
            DelayedFinalizer.Block();
            var wrapper = LoadWrapper();
            GC.Collect();
            Assert.That(wrapper.IsAlive, Is.False);
            Assert.That(ResourceLoader.HasCached(ResourcePath), Is.True);
        }

        /// <summary>Loads the shared resource without keeping its wrapper on the caller's stack.</summary>
        /// <returns>Observes the lifetime of the wrapper.</returns>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static WeakReference LoadWrapper()
        {
            return new WeakReference(ResourceLoader.Load(ResourcePath));
        }

        /// <summary>Loads the scene and releases it again.</summary>
        private static void LoadScene()
        {
            using var scene = ResourceLoader.Load<PackedScene>(ScenePath);
            scene.Instantiate().Free();
        }

        /// <summary>Writes the temporary resource and a scene with two references to it.</summary>
        private static void SaveScene()
        {
            using (var gradient = new Gradient())
            {
                Assert.That(ResourceSaver.Save(gradient, ResourcePath), Is.EqualTo(Error.Ok));
            }
            using var shared = ResourceLoader.Load(ResourcePath);
            var root = new Node { Name = "Root" };
            root.SetMeta("first", shared);
            root.SetMeta("second", shared);
            using var scene = new PackedScene();
            Assert.That(scene.Pack(root), Is.EqualTo(Error.Ok));
            Assert.That(ResourceSaver.Save(scene, ScenePath), Is.EqualTo(Error.Ok));
            root.Free();
        }
    }
}
