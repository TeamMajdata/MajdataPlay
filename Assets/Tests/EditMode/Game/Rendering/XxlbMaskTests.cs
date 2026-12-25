using System.Linq;
using MajdataPlay.Behaviours;
using NUnit.Framework;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UI;

#nullable enable
namespace MajdataPlay.Tests.Game.Rendering
{
    /// <summary>Exercises the real Cubism draw and the persistent outside-circle depth mask together.</summary>
    public sealed class XxlbMaskTests
    {
        /// <summary>Checks that the mask clips only the portion of the character outside the display.</summary>
        /// <param name="sceneName">The scene providing the model and its authored transform.</param>
        [TestCase("Calibrator")]
        [TestCase("List")]
        [TestCase("Practice")]
        [TestCase("Result")]
        [TestCase("TotalResult")]
        [Category("GPU")]
        public void GlobalMask_OccludesXxlbOutsideCircle(string sceneName)
        {
            if (SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null)
            {
                Assert.Ignore("Cubism occlusion requires a graphics device.");
            }

            const int size = 256;
            using var objects = new TestObjects();
            var target = objects.Track(new RenderTexture(size, size, 24));
            var reader = objects.Track(new Texture2D(size, size, TextureFormat.RGBA32, false));
            var camera = objects.Add<Camera>();
            camera.enabled = false;
            camera.targetTexture = target;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = Color.magenta;
            camera.orthographic = true;
            camera.orthographicSize = 5.4f;

            var canvas = objects.Add<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceCamera;
            canvas.worldCamera = camera;
            var init = EditorSceneManager.OpenPreviewScene("Assets/Scenes/Init.unity");
            Image mask;
            try
            {
                var global = init.GetRootGameObjects().Single(root => root.name == "GlobalCanvas").GetComponent<Canvas>();
                // Offset the view horizontally so the idle pose straddles the circle in every scene.
                camera.transform.position = new Vector3(-3f, 0f, global.worldCamera.transform.position.z);
                camera.transform.rotation = global.worldCamera.transform.rotation;
                canvas.planeDistance = global.planeDistance;
                canvas.sortingLayerID = global.sortingLayerID;
                mask = Object.Instantiate(global.transform.Find("Main_Display/Mask").GetComponent<Image>(), canvas.transform, false);
            }
            finally
            {
                EditorSceneManager.ClosePreviewScene(init);
            }

            var model = CreateModel(objects, sceneName, camera);

            var previous = RenderTexture.active;
            try
            {
                model.SetActive(false);
                mask.enabled = false;
                var background = Render(camera, reader);
                mask.enabled = true;
                var maskOnly = Render(camera, reader);
                model.SetActive(true);
                var masked = Render(camera, reader);
                mask.enabled = false;
                var unmasked = Render(camera, reader);
                var inside = 0;
                var clipped = 0;
                var leaked = 0;
                for (var i = 0; i < masked.Length; i++)
                {
                    var x = (i % size + 0.5f) / size - 0.5f;
                    var y = (i / size + 0.5f) / size - 0.5f;
                    var radiusSquared = x * x + y * y;
                    if (radiusSquared < 0.24f && !masked[i].Equals(maskOnly[i]))
                    {
                        inside++;
                    }
                    if (radiusSquared > 0.26f)
                    {
                        if (!masked[i].Equals(maskOnly[i]))
                        {
                            leaked++;
                        }
                        if (!unmasked[i].Equals(background[i]))
                        {
                            clipped++;
                        }
                    }
                }
                Assert.That(inside, Is.GreaterThan(50), "The visible part must still render.");
                Assert.That(clipped, Is.GreaterThan(50), "The unmasked model must cross the rim.");
                Assert.That(leaked, Is.Zero, "Cubism must not overwrite the global mask.");
            }
            finally
            {
                camera.targetTexture = null;
                RenderTexture.active = previous;
            }
        }

        /// <summary>Copies the authored pose, preserving the root or sub-display coordinate space.</summary>
        /// <param name="objects">Tracks temporary objects for disposal.</param>
        /// <param name="sceneName">The scene containing the model instance.</param>
        /// <param name="camera">The test camera used to position the sub-display plane.</param>
        /// <returns>The live model instance.</returns>
        private static GameObject CreateModel(TestObjects objects, string sceneName, Camera camera)
        {
            var scene = EditorSceneManager.OpenPreviewScene("Assets/Scenes/" + sceneName + ".unity");
            try
            {
                var source = scene.GetRootGameObjects()
                    .SelectMany(root => root.GetComponentsInChildren<CubismPlatformController>(true)).Single();
                if (source.transform.parent == null)
                {
                    return objects.Track(Object.Instantiate(source.gameObject));
                }

                // Move the sub-display into the same test view at its authored depth and reference scale.
                var display = source.GetComponentInParent<Canvas>().rootCanvas;
                var parent = objects.Create("Sub_Display").transform;
                parent.position = new Vector3(0f, -4f, camera.transform.position.z + display.planeDistance);
                parent.localScale = Vector3.one * (2f * camera.orthographicSize / 1080f);
                return Object.Instantiate(source.gameObject, parent, false);
            }
            finally
            {
                EditorSceneManager.ClosePreviewScene(scene);
            }
        }

        /// <summary>Renders and reads back one frame after updating the mask geometry.</summary>
        /// <param name="camera">The camera rendering the model and mask.</param>
        /// <param name="reader">The readback texture matching the camera target.</param>
        /// <returns>The rendered pixels.</returns>
        private static Color32[] Render(Camera camera, Texture2D reader)
        {
            Canvas.ForceUpdateCanvases();
            camera.Render();
            RenderTexture.active = camera.targetTexture;
            reader.ReadPixels(new Rect(0, 0, reader.width, reader.height), 0, 0);
            reader.Apply();
            return reader.GetPixels32();
        }
    }
}
