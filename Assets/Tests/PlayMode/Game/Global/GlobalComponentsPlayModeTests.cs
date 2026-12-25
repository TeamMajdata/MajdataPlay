using System;
using System.Collections;
using System.Threading.Tasks;
using MajdataPlay.FFmpeg;
using MajdataPlay.IO;
using MajdataPlay.Settings;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.TestTools;
using UnityEngine.TestTools.Constraints;
using Is = UnityEngine.TestTools.Constraints.Is;

#nullable enable
namespace MajdataPlay.Tests.Game.Global.PlayMode
{
    /// <summary>
    /// Verifies the global debug renderers, background video controller and frame updater in Play Mode, where Unity runs
    /// their Awake, Start, Update and LateUpdate messages.
    /// </summary>
    public class GlobalComponentsPlayModeTests
    {
        /// <summary>The created objects.</summary>
        private TestObjects _objects = null!;

        /// <summary>The installed default settings.</summary>
        private PlayModeSettingsScope _settings = null!;

        /// <summary>Creates the object tracker and settings.</summary>
        [SetUp]
        public void SetUp()
        {
            _objects = new TestObjects();
            _settings = new PlayModeSettingsScope();
        }

        /// <summary>Destroys the objects, releases the singletons and restores the settings.</summary>
        [TearDown]
        public void TearDown()
        {
            _objects.Dispose();
            FreeSingleton<DummyLedRenderer>();
            FreeSingleton<DummyTouchPanelRenderer>();
            FreeSingleton<BackgroundVideoController>();
            FreeSingleton<GameUpdater>();
            _settings.Dispose();
        }

        /// <summary>Checks that the LED dummy renderer colours its child sprites with the published ring colours.</summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator DummyLedRenderer_ColoursChildSprites()
        {
            var renderer = CreateLedRenderer(8);
            var colors = new Color[8];
            for (var i = 0; i < colors.Length; i++)
            {
                colors[i] = new Color(i / 8f, 1f - (i / 8f), 0.5f, 1f);
            }

            DummyLedRenderer.SetLedRingColorData(colors);
            renderer.OnLateUpdate();
            yield return null;

            Assert.That(MajdataPlay.Majdata<DummyLedRenderer>.Instance, Is.SameAs(renderer));
            var sprites = renderer.GetComponentsInChildren<SpriteRenderer>();
            for (var i = 0; i < sprites.Length; i++)
            {
                Assert.That(sprites[i].color, Is.EqualTo(colors[i]), $"LED {i}");
            }
        }

        /// <summary>Checks that the touch panel dummy renderer maps colliders, starts hidden and colours sensors when enabled.</summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator DummyTouchPanelRenderer_ShowsSensorStates()
        {
            var renderer = CreateTouchPanelRenderer(34);
            var raw = PrivateMember.GetStaticField<Memory<bool>>(typeof(InputManager), "_sensorStates");
            var saved = raw.ToArray();
            try
            {
                yield return null;
                var renderers = renderer.GetComponentsInChildren<MeshRenderer>(true);
                Assert.That(renderer.InstanceID2SensorIndexMappingTable, Has.Count.EqualTo(34));
                Assert.That(renderers[0].enabled, Is.False, "sensors start hidden");
                foreach (var sensor in renderers)
                {
                    Assert.That(sensor.sortingLayerName, Is.EqualTo("Debug"));
                    Assert.That(sensor.sortingOrder, Is.EqualTo(short.MaxValue));
                }

                _settings.UserSettings.Display.DisplaySensor = true;
                _settings.UserSettings.Display.SensorOpacity = 30;
                raw.Span.Clear();
                raw.Span[3] = true;
                renderer.OnPreUpdate();
                renderer.OnPreUpdate();

                Assert.That(renderers[0].enabled, Is.True);
                Assert.That(ReadColor(renderers[3]), Is.EqualTo(new Color(0f, 1f, 0f, 0.3f)));
                Assert.That(ReadColor(renderers[0]), Is.EqualTo(new Color(1f, 0f, 0f, 0.3f)));

                _settings.UserSettings.Display.DisplaySensor = false;
                renderer.OnPreUpdate();
                Assert.That(renderers[3].enabled, Is.False);
            }
            finally
            {
                saved.CopyTo(raw);
            }
        }

        /// <summary>Checks one reusable mesh for simultaneous contacts, release, hiding and cleanup.</summary>
        /// <returns>The lifecycle test coroutine.</returns>
        [UnityTest]
        public IEnumerator TouchRadiusOverlay_ReusesOneMesh()
        {
            var overlay = _objects.Add<TouchRadiusOverlay>();
            var contacts = new[]
            {
                new TouchRadiusFrame.Sample(Vector2.left, 0.5f, 1UL << 28, 0f, 0f, 0.25f, 0.2f, 0.1f),
                new TouchRadiusFrame.Sample(Vector2.right, 0f, 1UL, 0f, 0f, 0f, 0f, 0f)
            };
            overlay.Draw(contacts);
            var mesh = overlay.GetComponent<MeshFilter>().sharedMesh;
            var renderer = overlay.GetComponent<MeshRenderer>();
            var material = renderer.sharedMaterial;
            Assert.That(mesh.vertexCount, Is.EqualTo(8));
            Assert.That(mesh.GetIndexCount(0), Is.EqualTo(12));
            Assert.That(renderer.sortingLayerName, Is.EqualTo("Debug"));
            Assert.That(material.renderQueue, Is.EqualTo(5000));
            Assert.That(renderer.enabled, Is.True);
            yield return null;

            overlay.Draw(contacts.AsSpan(1));
            Assert.That(mesh.vertexCount, Is.EqualTo(4));
            Assert.That(mesh.GetIndexCount(0), Is.EqualTo(6));
            Assert.That(mesh.bounds.center.x, Is.EqualTo(1f).Within(0.001f));
            overlay.Draw(contacts.AsSpan(0, 1));
            Assert.That(mesh.bounds.center.x, Is.EqualTo(-1f).Within(0.001f));
            overlay.Hide();
            Assert.That(renderer.enabled, Is.False);
            overlay.Draw(contacts);
            Assert.That(overlay.GetComponent<MeshFilter>().sharedMesh, Is.SameAs(mesh));
            Assert.That(renderer.sharedMaterial, Is.SameAs(material));
            UnityEngine.Object.Destroy(overlay.gameObject);
            yield return null;
            yield return null;
            Assert.That(mesh == null && material == null, Is.True);
        }

        /// <summary>Checks that warmed ten-finger capture and mesh updates do not allocate managed memory.</summary>
        [Test]
        public void TouchRadiusOverlay_WarmFramesDoNotAllocate()
        {
            var overlay = _objects.Add<TouchRadiusOverlay>();
            TestDelegate draw = () =>
            {
                TouchRadiusFrame.Begin(TouchRadiusMode.All);
                for (var finger = 0; finger < 10; finger++)
                {
                    TouchRadiusFrame.Add(new Vector2(finger - 5f, 0f), 0.5f, 1UL << 12, 0f, 0f, 0.25f, 0.2f, 0.1f);
                }
                overlay.Draw(TouchRadiusFrame.Samples);
            };
            try
            {
                draw();
                draw();
                Assert.That(draw, Is.Not.AllocatingGCMemory());
                Assert.That(overlay.GetComponent<MeshFilter>().sharedMesh.vertexCount, Is.EqualTo(40));
            }
            finally
            {
                TouchRadiusFrame.Begin(TouchRadiusMode.Disable);
            }
        }

        /// <summary>Checks partially and fully coincident group rings and both routing markers through MRP.</summary>
        [Test]
        [Category("GPU")]
        public void TouchRadiusOverlay_RendersBothTargetsAndGroupReach()
        {
            if (SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null)
            {
                Assert.Ignore("Touch overlay readback requires a graphics device.");
            }

            const int size = 512;
            var camera = _objects.Add<Camera>();
            camera.enabled = false;
            camera.orthographic = true;
            camera.orthographicSize = 2f;
            camera.transform.position = new Vector3(0f, 0f, -10f);
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = Color.black;
            camera.targetTexture = _objects.Track(new RenderTexture(size, size, 24));
            var reader = _objects.Track(new Texture2D(size, size, TextureFormat.RGBA32, false));
            var overlay = _objects.Add<TouchRadiusOverlay>();
            overlay.Draw(new[]
            {
                new TouchRadiusFrame.Sample(Vector2.left, 0.5f, 1UL << 28, 0f, 0f, 0.25f, 0.2f, 0.1f),
                new TouchRadiusFrame.Sample(Vector2.right, 0.5f, 1UL, 0f, 0f, 0f, 0f, 0f)
            });

            var previous = RenderTexture.active;
            try
            {
                camera.Render();
                RenderTexture.active = camera.targetTexture;
                reader.ReadPixels(new Rect(0, 0, size, size), 0, 0);
                var sensor = reader.GetPixel(128, 256);
                var button = reader.GetPixel(384, 256);
                var ring = reader.GetPixel(192, 256);
                Assert.That(sensor.b, Is.GreaterThan(sensor.r + 0.3f), "cyan sensor");
                Assert.That(button.r, Is.GreaterThan(button.b + 0.3f), "orange button");
                Assert.That(ring.b, Is.GreaterThan(0.7f), "base radius at 64 pixels");
                // The default C and D offsets both reach 0.75 while E reaches 0.625.
                var c = ReadArc(reader, 128, 96, 22.5f);
                var d = ReadArc(reader, 128, 96, 67.5f);
                var e = ReadArc(reader, 128, 80, 15f);
                Assert.That(c.g, Is.GreaterThan(c.r + 0.3f), "C shares the outer ring with D");
                Assert.That(d.r, Is.GreaterThan(d.b + 0.3f), "D shares the outer ring with C");
                Assert.That(e.b, Is.GreaterThan(e.g + 0.3f), "E keeps its own radius");

                // With zero extras all five colors and the orange base must fit on the same circle.
                var red = ReadArc(reader, 384, 64, 9f);
                var blue = ReadArc(reader, 384, 64, 27f);
                var green = ReadArc(reader, 384, 64, 45f);
                var yellow = ReadArc(reader, 384, 64, 63f);
                var purple = ReadArc(reader, 384, 64, 81f);
                var gap = ReadArc(reader, 384, 64, 90f);
                Assert.That(red.r, Is.GreaterThan(Mathf.Max(red.g, red.b) + 0.3f), "A");
                Assert.That(blue.b, Is.GreaterThan(blue.r + 0.5f), "B");
                Assert.That(green.g, Is.GreaterThan(Mathf.Max(green.r, green.b) + 0.3f), "C");
                Assert.That(Mathf.Min(yellow.r, yellow.g), Is.GreaterThan(yellow.b + 0.4f), "D");
                Assert.That(Mathf.Min(purple.r, purple.b), Is.GreaterThan(purple.g + 0.3f), "E");
                Assert.That(gap.r, Is.EqualTo(button.r).Within(0.06f));
                Assert.That(gap.g, Is.EqualTo(button.g).Within(0.06f));
                Assert.That(reader.GetPixel(480, 256).maxColorComponent, Is.LessThan(0.1f), "no artificial radius offsets");

                // Switch the same mesh to base-only with both overlapping and distinct group radii.
                overlay.Draw(new[]
                {
                    new TouchRadiusFrame.Sample(Vector2.left, 0.5f, 1UL << 28, 0f, 0f, 0.25f, 0.2f, 0.1f, includeGroups: false),
                    new TouchRadiusFrame.Sample(Vector2.right, 0.5f, 1UL, 0f, 0f, 0f, 0f, 0f, includeGroups: false)
                });
                camera.Render();
                RenderTexture.active = camera.targetTexture;
                reader.ReadPixels(new Rect(0, 0, size, size), 0, 0);
                Assert.That(reader.GetPixel(128, 256), Is.EqualTo(sensor));
                Assert.That(reader.GetPixel(384, 256), Is.EqualTo(button));
                Assert.That(ReadArc(reader, 128, 96, 22.5f).maxColorComponent, Is.LessThan(0.1f));
                Assert.That(ReadArc(reader, 128, 80, 15f).maxColorComponent, Is.LessThan(0.1f));
                Assert.That(ReadArc(reader, 128, 64, 22.5f).b, Is.GreaterThan(0.7f));
                Assert.That(ReadArc(reader, 384, 64, 45f).r, Is.GreaterThan(0.7f));
            }
            finally
            {
                RenderTexture.active = previous;
                camera.targetTexture = null;
            }
        }

        /// <summary>Samples a point clockwise from the top of a rendered test contact.</summary>
        /// <param name="reader">The 512-pixel render readback.</param>
        /// <param name="centerX">Horizontal contact center in pixels.</param>
        /// <param name="radius">Distance from the center in pixels.</param>
        /// <param name="degrees">Clockwise angle from the top.</param>
        /// <returns>The sampled pixel color.</returns>
        private static Color ReadArc(Texture2D reader, int centerX, int radius, float degrees)
        {
            var angle = degrees * Mathf.Deg2Rad;
            return reader.GetPixel(Mathf.FloorToInt(centerX + (radius * Mathf.Sin(angle))),
                Mathf.FloorToInt(256 + (radius * Mathf.Cos(angle))));
        }

        /// <summary>Checks that hiding and showing the background video disables and enables its renderer.</summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator BackgroundVideo_HideAndShowToggleRenderer()
        {
            var root = InactiveObjects.Create(_objects, "BackgroundVideo");
            var player = root.AddComponent<FFmpegVideoPlayer>();
            var spriteObject = _objects.Create("BackgroundSprite", root.transform);
            var sprite = spriteObject.AddComponent<SpriteRenderer>();
            var controller = root.AddComponent<BackgroundVideoController>();
            // Exercise the controls without starting the global game initialization and video preparation.
            controller.enabled = false;
            PrivateMember.SetField(controller, "_videoPlayer", player);
            PrivateMember.SetField(controller, "_videoRenderer", sprite);
            root.SetActive(true);
            yield return null;

            controller.Hide();
            Assert.That(sprite.enabled, Is.False);
            controller.Pause();
            controller.Stop();
            var error = Assert.Throws<InvalidOperationException>(() => controller.Show(), "no video source is configured");
            Assert.That(error.Message, Does.Contain("Url"));
            Assert.That(sprite.enabled, Is.True);
            Assert.Throws<InvalidOperationException>(() => controller.Play());
            Assert.That(MajdataPlay.Majdata<BackgroundVideoController>.Instance, Is.SameAs(controller));
        }

        /// <summary>Checks that the updater drives the timeline, the debug renderers and the LED output every frame.</summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator GameUpdater_DrivesTheFrame()
        {
            var led = CreateLedRenderer(8);
            CreateTouchPanelRenderer(0);
            var root = InactiveObjects.Create(_objects, "GameUpdater");
            var updater = root.AddComponent<GameUpdater>();
            PrivateMember.SetField(updater, "_onlineHeartbeatTask", new TaskCompletionSource<bool>().Task);
            root.SetActive(true);
            var frames = MajTimeline.FrameCount;
            var scene = SceneSwitcher.CurrentScene;
            try
            {
                yield return null;
                yield return null;

                Assert.That(MajTimeline.FrameCount, Is.GreaterThan(frames));
                Assert.That(PrivateMember.GetField<DummyLedRenderer>(updater, "_dummyLedRenderer"), Is.SameAs(led));
                var ringColors = PrivateMember.GetStaticField<Color[]>(typeof(DummyLedRenderer), "_ledRingColors");
                Assert.That(led.GetComponentsInChildren<SpriteRenderer>()[0].color, Is.EqualTo(ringColors[0]));

                PrivateMember.SetStaticProperty(typeof(SceneSwitcher), nameof(SceneSwitcher.CurrentScene), MajScenes.Game);
                var heartbeatCts = PrivateMember.GetField<System.Threading.CancellationTokenSource>(updater, "_heartbeatCts");
                yield return null;
                yield return null;

                Assert.That(heartbeatCts.IsCancellationRequested, Is.True, "entering the game cancels a running heartbeat");
                Assert.That(PrivateMember.GetField<MajScenes>(updater, "_currentScene"), Is.EqualTo(MajScenes.Game));
            }
            finally
            {
                PrivateMember.SetStaticProperty(typeof(SceneSwitcher), nameof(SceneSwitcher.CurrentScene), scene);
            }
        }

        /// <summary>Creates an LED dummy renderer with sprite children and runs its Awake.</summary>
        /// <param name="lights">The number of child sprites.</param>
        /// <returns>The renderer.</returns>
        private DummyLedRenderer CreateLedRenderer(int lights)
        {
            var root = InactiveObjects.Create(_objects, "DummyLed");
            for (var i = 0; i < lights; i++)
            {
                _objects.Create($"Led{i}", root.transform).AddComponent<SpriteRenderer>();
            }
            var renderer = root.AddComponent<DummyLedRenderer>();
            root.SetActive(true);
            return renderer;
        }

        /// <summary>Creates a touch panel dummy renderer with sensor children and runs its Awake.</summary>
        /// <param name="sensors">The number of sensor children.</param>
        /// <returns>The renderer.</returns>
        private DummyTouchPanelRenderer CreateTouchPanelRenderer(int sensors)
        {
            var root = InactiveObjects.Create(_objects, "DummyTouchPanel");
            for (var i = 0; i < sensors; i++)
            {
                var child = _objects.Create($"Sensor{i}", root.transform);
                child.AddComponent<MeshFilter>();
                child.AddComponent<MeshRenderer>();
                child.AddComponent<MeshCollider>();
            }
            var renderer = root.AddComponent<DummyTouchPanelRenderer>();
            PrivateMember.SetField(renderer, "_sharedInstancedMaterial", _objects.Track(new Material(Shader.Find("Sprites/Default"))));
            root.SetActive(true);
            return renderer;
        }

        /// <summary>Reads the sensor colour written to a renderer's property block.</summary>
        /// <param name="renderer">The sensor renderer.</param>
        /// <returns>The colour.</returns>
        private static Color ReadColor(MeshRenderer renderer)
        {
            var block = new MaterialPropertyBlock();
            renderer.GetPropertyBlock(block);
            return block.GetColor("_BaseColor");
        }

        /// <summary>Releases a singleton registered by a component under test.</summary>
        /// <typeparam name="T">The singleton type.</typeparam>
        private static void FreeSingleton<T>() where T : class
        {
            if (MajdataPlay.Majdata<T>.IsSingleton)
            {
                MajdataPlay.Majdata<T>.Free();
            }
        }
    }
}
