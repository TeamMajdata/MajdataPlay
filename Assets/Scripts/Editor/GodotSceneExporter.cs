#nullable enable
using MajdataPlay.IO.Storage;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace MajdataPlay.Editor
{
    /// <summary>Reads resolved scene instances using the Unity serializer for the Godot scene converter.</summary>
    public static class GodotSceneExporter
    {
        /// <summary>Exports each MajdataPlay scene into the intermediate directory selected by the caller.</summary>
        /// <exception cref="InvalidOperationException">The output directory has not been specified.</exception>
        public static void Export()
        {
            var output = Environment.GetEnvironmentVariable("MAJ_SCENE_EXPORT");
            if (string.IsNullOrEmpty(output))
            {
                throw new InvalidOperationException("Set MAJ_SCENE_EXPORT to the intermediate directory.");
            }
            Graphics.Clear();
            ExportSettingPrefabs(output);
            ExportHitClips(output);
            ExportPanelKernel(output);
            foreach (var guid in AssetDatabase.FindAssets("t:Scene", new[] { "Assets/Scenes" }))
            {
                var path = AssetDatabase.GUIDToAssetPath(guid);
                var scene = EditorSceneManager.OpenPreviewScene(path);
                try
                {
                    var roots = new JArray();
                    foreach (var root in scene.GetRootGameObjects())
                    {
                        Append(root.transform, roots);
                    }
                    ExportOrdering();
                    var file = output + "/" + path.Substring("Assets/Scenes/".Length) + ".json";
                    FileSystem.Directory.Create(file.Substring(0, file.LastIndexOf('/')));
                    FileSystem.File.Create(file, overwrite: true).WriteAllText(roots.ToString(Formatting.None));
                }
                finally
                {
                    EditorSceneManager.ClosePreviewScene(scene);
                }
            }
        }

        /// <summary>Converts the dynamic menu prefabs and the poses calculated by their Unity controllers.</summary>
        /// <param name="output">Intermediate export folder.</param>
        private static void ExportSettingPrefabs(string output)
        {
            var folder = FileSystem.Directory.Create(output + "/Prefabs/Setting");
            foreach (var name in new[] { "Menu", "MenuTitleDisplayer", "Option" })
            {
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>($"Assets/Prefabs/Setting/{name}.prefab");
                var roots = new JArray();
                Append(prefab.transform, roots);
                ExportOrdering();
                var root = (JObject)roots[0]!;
                if (name == "Option")
                {
                    const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Static;
                    var menu = typeof(Scenes.Setting.Menu);
                    var positions = new JArray();
                    var colors = new JArray();
                    for (var i = -1; i <= 1; i++)
                    {
                        var args = new object[] { (float)i };
                        var point = (Vector3)menu.GetMethod("GetOptionTransformPosition", flags)!.Invoke(null, args);
                        var scale = (Vector3)menu.GetMethod("GetOptionTransformScale", flags)!.Invoke(null, args);
                        var color = (Color)menu.GetMethod("GetOptionTextColor", flags)!.Invoke(null, args);
                        positions.Add(point.x);
                        positions.Add(-point.y);
                        positions.Add(scale.x);
                        colors.Add(color.r);
                        colors.Add(color.g);
                        colors.Add(color.b);
                        colors.Add(color.a);
                    }
                    root["option_positions"] = positions;
                    root["option_colors"] = colors;
                }
                var file = folder.Location + "/" + name + ".json";
                FileSystem.File.Create(file, overwrite: true).WriteAllText(roots.ToString(Formatting.None));
            }
        }

        /// <summary>Samples the sprite animators used by the original note hit and firework controllers.</summary>
        /// <param name="output">Intermediate directory used for all converted scene data.</param>
        private static void ExportHitClips(string output)
        {
            var clips = new JObject();
            var scene = EditorSceneManager.NewPreviewScene();
            try
            {
                void Sample(string prefab, params string[] names)
                {
                    var asset = AssetDatabase.LoadAssetAtPath<GameObject>($"Assets/Prefabs/Game/{prefab}.prefab");
                    foreach (var name in names)
                    {
                        var instance = (GameObject)PrefabUtility.InstantiatePrefab(asset, scene);
                        var animator = instance.GetComponent<Animator>();
                        var clip = animator.runtimeAnimatorController.animationClips.Single(c => c.name == name);
                        clips[name] = SampleHitClip(instance, clip);
                        UnityEngine.Object.DestroyImmediate(instance);
                    }
                }

                Sample("Effects/PerfectEffect", "tapEffect", "breakEffect", "breakGdEffect", "breakGrEffect");
                Sample("Effects/GreatEffect", "greatEffect");
                Sample("Effects/GoodEffect", "goodEffect");
                Sample("Effects/TouchJudgeEffect", "touchPerfect", "touchGreat", "touchGood");
                Sample("Firework", "fire");
                var holdPrefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Game/Hold_Effect.prefab");
                var hold = (GameObject)PrefabUtility.InstantiatePrefab(holdPrefab, scene);
                clips[holdPrefab.name] = SampleHoldEffect(hold, holdPrefab.GetComponent<ParticleSystem>());
                UnityEngine.Object.DestroyImmediate(hold);
            }
            finally
            {
                EditorSceneManager.ClosePreviewScene(scene);
            }
            var file = output + "/HitClips.json";
            FileSystem.File.Create(file, overwrite: true).WriteAllText(clips.ToString(Formatting.None));
        }

        /// <summary>Captures one loop of the original hold particles and their source material.</summary>
        /// <param name="instance">Temporary instance of the authored hold effect.</param>
        /// <param name="prefab">Particle system carrying the stored seed.</param>
        /// <returns>Billboard poses, particle colors and texture in the hit clip format.</returns>
        /// <exception cref="InvalidOperationException">The source no longer uses the supported billboard layout.</exception>
        private static JObject SampleHoldEffect(GameObject instance, ParticleSystem prefab)
        {
            var system = instance.GetComponent<ParticleSystem>();
            var renderer = instance.GetComponent<ParticleSystemRenderer>();
            var material = renderer.sharedMaterial;
            var texture = material.mainTexture;
            var main = system.main;
            var isBillboard = renderer.renderMode == ParticleSystemRenderMode.Billboard;
            var local = main.simulationSpace == ParticleSystemSimulationSpace.Local;
            var world = main.simulationSpace == ParticleSystemSimulationSpace.World;
            var supportedSpace = local || world;
            var usesLocalScale = main.scalingMode == ParticleSystemScalingMode.Local;
            if (!isBillboard || !supportedSpace || !usesLocalScale || !main.loop || texture == null)
            {
                throw new InvalidOperationException($"Unexpected hold effect {renderer.renderMode}, {main.simulationSpace}, {main.scalingMode}, loop={main.loop}, texture={texture != null}.");
            }
            var scale = instance.transform.localScale;
            var particles = new ParticleSystem.Particle[main.maxParticles];
            var samples = new JArray();
            var indices = new JArray();
            var frames = new JArray();
            var colors = new JArray();
            var sources = new JArray();
            var identities = new Dictionary<uint, int>();
            var duration = Mathf.RoundToInt(main.duration / MajEnv.FRAME_LENGTH_SEC);
            system.Stop(false, ParticleSystemStopBehavior.StopEmittingAndClear);
            system.useAutoRandomSeed = false;
            system.randomSeed = new SerializedObject(prefab).FindProperty("randomSeed").uintValue;
            system.Simulate(main.prewarm ? main.duration : 0f, false, true, false);
            for (var frame = 0; frame < duration; frame++)
            {
                frames.Add(indices.Count);
                var count = system.GetParticles(particles);
                for (var i = 0; i < count; i++)
                {
                    ref var particle = ref particles[i];
                    var position = local ? instance.transform.TransformVector(particle.position) : particle.position - instance.transform.position;
                    var size = particle.GetCurrentSize3D(system);
                    Color color = particle.GetCurrentColor(system);
                    var angle = particle.rotation * Mathf.Deg2Rad;
                    var x = scale.x * size.x;
                    var y = scale.y * size.y;
                    samples.Add(x * Mathf.Cos(angle));
                    samples.Add(x * Mathf.Sin(angle));
                    samples.Add(-y * Mathf.Sin(angle));
                    samples.Add(y * Mathf.Cos(angle));
                    samples.Add(position.x);
                    samples.Add(-position.y);
                    indices.Add(0);
                    // The system moves its last particle into the place of a dead one, so the array index is no identity.
                    if (!identities.TryGetValue(particle.randomSeed, out var identity))
                    {
                        identity = identities.Count;
                        identities.Add(particle.randomSeed, identity);
                    }
                    sources.Add(identity);
                    colors.Add(color.r);
                    colors.Add(color.g);
                    colors.Add(color.b);
                    colors.Add(color.a);
                }
                system.Simulate(MajEnv.FRAME_LENGTH_SEC, false, false, false);
            }
            if (indices.Count == 0)
            {
                throw new InvalidOperationException("Unity produced no hold particles.");
            }
            frames.Add(indices.Count);
            var sprite = new JObject
            {
                ["image"] = AssetDatabase.GetAssetPath(texture),
                ["textureSize"] = new JArray(texture.width, texture.height),
                ["region"] = new JArray(0, 0, texture.width, texture.height),
                ["material"] = material.name
            };
            return new JObject
            {
                ["sprites"] = new JArray(sprite),
                ["rate"] = Mathf.RoundToInt(1f / MajEnv.FRAME_LENGTH_SEC),
                ["sources"] = sources,
                ["indices"] = indices,
                ["frames"] = frames,
                ["samples"] = samples,
                ["colors"] = colors
            };
        }

        /// <summary>Evaluates nested sprite transforms without flattening the Unity curves into artwork.</summary>
        /// <param name="instance">Temporary prefab instance in a preview scene.</param>
        /// <param name="clip">A referenced animation clip in its original animator.</param>
        /// <returns>The source references and one matrix and tint per enabled sprite per frame, including transparent and empty ones.</returns>
        private static JObject SampleHitClip(GameObject instance, AnimationClip clip)
        {
            var renderers = instance.GetComponentsInChildren<SpriteRenderer>(true)
                .OrderBy(item => item.sortingOrder).ThenByDescending(item => item.transform.position.z).ToArray();
            var references = new JArray();
            var samples = new JArray();
            var indices = new JArray();
            var frames = new JArray();
            var colors = new JArray();
            var sources = new JArray();
            var images = new Dictionary<Sprite, int>();
            var alphaCurves = AnimationUtility.GetCurveBindings(clip)
                .Where(binding => binding.propertyName == "material._Alpha")
                .ToDictionary(binding => binding.path, binding => AnimationUtility.GetEditorCurve(clip, binding));
            var lastFrame = Mathf.RoundToInt(clip.length * clip.frameRate);
            for (var i = 0; i <= lastFrame; i++)
            {
                var time = i / clip.frameRate;
                clip.SampleAnimation(instance, time);
                frames.Add(indices.Count);
                for (var source = 0; source < renderers.Length; source++)
                {
                    var renderer = renderers[source];
                    var sprite = renderer.sprite;
                    if (sprite == null || !renderer.enabled || !renderer.gameObject.activeInHierarchy)
                    {
                        continue;
                    }
                    var color = renderer.color;
                    var path = AnimationUtility.CalculateTransformPath(renderer.transform, instance.transform);
                    if (alphaCurves.TryGetValue(path, out var curve))
                    {
                        color.a *= curve.Evaluate(time);
                    }
                    var matrix = renderer.transform.localToWorldMatrix;
                    var bounds = sprite.bounds;
                    var right = matrix.MultiplyVector(Vector3.right * bounds.size.x);
                    var down = matrix.MultiplyVector(Vector3.down * bounds.size.y);
                    var center = matrix.MultiplyPoint3x4(bounds.center);
                    if (!images.TryGetValue(sprite, out var index))
                    {
                        index = references.Count;
                        images.Add(sprite, index);
                        var reference = ExportIcon(sprite, Color.white);
                        reference["material"] = renderer.sharedMaterial.name;
                        references.Add(reference);
                    }
                    indices.Add(index);
                    sources.Add(source);
                    samples.Add(renderer.flipX ? -right.x : right.x);
                    samples.Add(renderer.flipX ? right.y : -right.y);
                    samples.Add(renderer.flipY ? -down.x : down.x);
                    samples.Add(renderer.flipY ? down.y : -down.y);
                    samples.Add(center.x);
                    samples.Add(-center.y);
                    colors.Add(color.r);
                    colors.Add(color.g);
                    colors.Add(color.b);
                    colors.Add(color.a);
                }
            }
            frames.Add(indices.Count);
            return new JObject
            {
                ["sprites"] = references,
                ["rate"] = clip.frameRate,
                ["sources"] = sources,
                ["indices"] = indices,
                ["frames"] = frames,
                ["samples"] = samples,
                ["colors"] = colors
            };
        }

        /// <summary>Compresses the original touch mapper's raycasts without changing the winning collider at shared edges.</summary>
        /// <param name="root">Ordered touch panel children in the resolved Init scene.</param>
        /// <returns>Start position, sample count and physical channel for each occupied run.</returns>
        /// <exception cref="InvalidOperationException">A physical sensor is missing or has no sampled points.</exception>
        private static JArray ExportSensorRuns(Transform root)
        {
            const int channels = 34;
            var mapping = new Dictionary<int, int>(channels);
            var masks = new Dictionary<ulong, int>(channels);
            for (var i = 0; i < root.childCount; i++)
            {
                var child = root.GetChild(i);
                if (!child.TryGetComponent<MeshCollider>(out var collider))
                {
                    throw new InvalidOperationException($"Missing cabinet collider on {child.name}.");
                }
                mapping.Add(collider.GetInstanceID(), i);
                masks.Add(1UL << (i + 12), i);
            }
            if (mapping.Count != channels)
            {
                throw new InvalidOperationException($"Expected {channels} cabinet colliders, found {mapping.Count}.");
            }

            Physics.SyncTransforms();
            var samples = new ulong[1280 * 1280];
            IO.ScreenTouchMapper.SampleSensors(root.gameObject.scene.GetPhysicsScene(), mapping, samples);
            var runs = new JArray();
            var occupied = new HashSet<int>();
            for (var start = 0; start < samples.Length;)
            {
                var mask = samples[start];
                var end = start + 1;
                while (end < samples.Length && samples[end] == mask)
                {
                    end++;
                }
                if (mask != 0)
                {
                    var index = masks[mask];
                    runs.Add(start);
                    runs.Add(end - start);
                    runs.Add(index);
                    occupied.Add(index);
                }
                start = end;
            }
            if (occupied.Count != channels)
            {
                throw new InvalidOperationException($"Unity raycasts covered {occupied.Count} out of {channels} sensors.");
            }
            return runs;
        }

        /// <summary>Projects one sensor area or border into the input plane in world units.</summary>
        /// <param name="item">Instance of the authored sensor transform.</param>
        /// <param name="mesh">Source area collider or border renderer mesh.</param>
        /// <returns>Triangle coordinates in the order used by the Unity mesh.</returns>
        private static JArray ExportSensorMesh(Transform item, Mesh mesh)
        {
            var vertices = mesh.vertices;
            var triangles = new JArray();
            foreach (var index in mesh.triangles)
            {
                var point = item.TransformPoint(vertices[index]);
                triangles.Add(point.x);
                triangles.Add(point.y);
            }
            return triangles;
        }

        /// <summary>Samples the active feedback sprite from its original animator and prefab.</summary>
        /// <returns>The Unity sprite reference, scale and color curves in clip frame order.</returns>
        private static JObject ExportTouchFeedback()
        {
            var effect = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/UI/TouchFeedback.prefab");
            var animator = effect.GetComponentInChildren<Animator>();
            var clip = animator.runtimeAnimatorController.animationClips.Single();
            var sprite = animator.GetComponentsInChildren<SpriteRenderer>().Single();
            var path = AnimationUtility.CalculateTransformPath(sprite.transform, animator.transform);
            var curves = AnimationUtility.GetCurveBindings(clip).Where(binding => binding.path == path).ToDictionary(
                binding => binding.propertyName, binding => AnimationUtility.GetEditorCurve(clip, binding));
            var scales = new JArray();
            var colors = new JArray();
            var lastFrame = Mathf.RoundToInt(clip.length * clip.frameRate);
            for (var i = 0; i <= lastFrame; i++)
            {
                var time = i / clip.frameRate;
                scales.Add(curves["m_LocalScale.x"].Evaluate(time));
                scales.Add(curves["m_LocalScale.y"].Evaluate(time));
                foreach (var channel in "rgba")
                {
                    colors.Add(curves["m_Color." + channel].Evaluate(time));
                }
            }
            return new JObject
            {
                ["sprite"] = AssetDatabase.GetAssetPath(sprite.sprite),
                ["units"] = sprite.sprite.pixelsPerUnit,
                ["rate"] = clip.frameRate,
                ["scales"] = scales,
                ["colors"] = colors
            };
        }

        /// <summary>Resolves the classic ring flash from the serialized controller and its sprite.</summary>
        /// <param name="loader">Scene instance with its applied animator overrides.</param>
        /// <returns>The sprite, local geometry, color and sampled opacity curve.</returns>
        private static JObject ExportOutline(Scenes.Game.OutlineLoader loader)
        {
            using var fields = new SerializedObject(loader);
            var animator = (Animator)fields.FindProperty("_effectAnim").objectReferenceValue;
            var renderer = animator.GetComponent<SpriteRenderer>();
            var clip = animator.runtimeAnimatorController.animationClips.Single(item => item.name == "OutlineEffect");
            var binding = AnimationUtility.GetCurveBindings(clip).Single(item => item.path == string.Empty && item.propertyName == "m_Color.a");
            var alpha = AnimationUtility.GetEditorCurve(clip, binding);
            var frames = new JArray();
            var lastFrame = Mathf.RoundToInt(clip.length * clip.frameRate);
            for (var frame = 0; frame <= lastFrame; frame++)
            {
                frames.Add(alpha.Evaluate(frame / clip.frameRate));
            }
            var bounds = renderer.sprite.bounds;
            var center = animator.transform.TransformPoint(bounds.center);
            var scale = animator.transform.lossyScale;
            return new JObject
            {
                ["sprite"] = ExportIcon(renderer.sprite, renderer.color),
                ["center"] = new JArray(center.x, -center.y),
                ["size"] = new JArray(bounds.size.x * scale.x, bounds.size.y * scale.y),
                ["angle"] = -animator.transform.eulerAngles.z * Mathf.Deg2Rad,
                ["rate"] = clip.frameRate,
                ["alpha"] = frames
            };
        }

        /// <summary>Converts the local rotations in the fan order used by the note's Awake callback.</summary>
        /// <param name="prefabName">The original touch or touch hold prefab name.</param>
        /// <param name="children">Transform child indices assigned to the four fan slots.</param>
        /// <returns>Canvas rotations in radians, with the vertical axis reflected.</returns>
        private static JArray ExportFanRotations(string prefabName, params int[] children)
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>($"Assets/Prefabs/Game/{prefabName}.prefab");
            var angles = new JArray();
            foreach (var child in children)
            {
                var transform = prefab.transform.GetChild(child);
                angles.Add(-transform.localEulerAngles.z * Mathf.Deg2Rad);
            }
            return angles;
        }

        /// <summary>Reads the native slide shapes from the serialized loader in its exact prefab order.</summary>
        /// <param name="scene">Game or View scene opened by the exporter.</param>
        /// <returns>Child positions and Z rotations, including the final judgment transform for each shape.</returns>
        /// <exception cref="InvalidOperationException">A native slide uses a non-planar transform.</exception>
        private static JArray ExportNativeSlides(Scene scene)
        {
            var loader = scene.GetRootGameObjects()
                .SelectMany(root => root.GetComponentsInChildren<Scenes.Game.NoteLoader>(true))
                .Single();
            var output = new JArray();
            for (var index = 0; index < loader.slidePrefab.Length; index++)
            {
                var prefab = loader.slidePrefab[index];
                if (!prefab.TryGetComponent<Scenes.Game.Notes.Behaviours.SlideDrop>(out var slide))
                {
                    continue;
                }
                var poses = new JArray();
                foreach (Transform child in prefab.transform)
                {
                    var rotation = child.localRotation;
                    if (Mathf.Abs(rotation.x) > 0.00001f || Mathf.Abs(rotation.y) > 0.00001f || child.localScale != Vector3.one)
                    {
                        throw new InvalidOperationException($"Unexpected slide transform at {prefab.name}/{child.name}.");
                    }
                    poses.Add(child.localPosition.x);
                    poses.Add(child.localPosition.y);
                    poses.Add(child.localEulerAngles.z);
                }
                output.Add(new JObject
                {
                    ["index"] = index,
                    ["shape"] = slide.SlideType,
                    ["poses"] = poses
                });
            }
            return output;
        }

        /// <summary>Reads the prefab poses and animation curves used by the in-game judgment displays.</summary>
        /// <param name="scene">Source scene providing the original loader and its prefabs.</param>
        /// <returns>Local positions in Unity world units and sampled animation frames.</returns>
        private static JObject ExportNoteEffects(Scene scene)
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Game/Slides/Slide_Wifi.prefab");
            var arrows = new JArray();
            var transforms = new JArray();
            foreach (Transform child in prefab.transform)
            {
                if (child.name.StartsWith("wifi_", StringComparison.Ordinal))
                {
                    arrows.Add(child.localPosition.x);
                    arrows.Add(child.localPosition.y);
                    transforms.Add(child.localScale.x);
                    transforms.Add(child.localScale.y);
                    transforms.Add(-child.localEulerAngles.z * Mathf.Deg2Rad);
                }
            }
            var just = prefab.transform.Find("Just_wifi");
            var touch = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Game/Effects/TouchEffect.prefab");
            return new JObject
            {
                ["native_slides"] = ExportNativeSlides(scene),
                ["touch_fan_angles"] = ExportFanRotations("Touch", 3, 2, 1, 4),
                ["touch_hold_fan_angles"] = ExportFanRotations("TouchHold", 4, 3, 2, 1),
                ["wifi_positions"] = arrows,
                ["wifi_transforms"] = transforms,
                ["wifi_result"] = new JArray(just.localPosition.x, just.localPosition.y, just.localEulerAngles.z),
                ["touch_offset"] = touch.transform.Find("JudgeText").localPosition.y,
                ["clips"] = new JObject
                {
                    ["judge"] = SampleClip("JudgeEffectAnims/JudgePerfect"),
                    ["judge_break"] = SampleClip("JudgeEffectAnims/JudgeBreak"),
                    ["slide"] = SampleClip("SlideAnims/StarOver"),
                    ["slide_classic"] = SampleClip("SlideAnims/ClassicStarOver"),
                    ["slide_break"] = SampleClip("SlideAnims/BreakStarOver")
                }
            };
        }

        /// <summary>Evaluates Unity's animation tangents at the source clip's frame rate.</summary>
        /// <param name="name">The path relative to the original note effects folder, without its suffix.</param>
        /// <returns>The sample rate, the scale, alpha, highlight alpha and brightness for each frame, and the enabled renderers.</returns>
        private static JObject SampleClip(string name)
        {
            var clip = AssetDatabase.LoadAssetAtPath<AnimationClip>($"Assets/Animation/NoteEffects/{name}.anim");
            var curves = AnimationUtility.GetCurveBindings(clip).ToDictionary(
                binding => (binding.path, binding.propertyName),
                binding => AnimationUtility.GetEditorCurve(clip, binding));
            var text = name.StartsWith("JudgeEffectAnims/", StringComparison.Ordinal);
            var sprite = text ? "JudgeObject/JudgeCPNormal" : string.Empty;
            const string shine = "JudgeObject/JudgeCPBreak";
            var scale = curves.GetValueOrDefault(("JudgeObject", "m_LocalScale.x"));
            var alpha = curves[(sprite, "m_Color.a")];
            var enabled = curves[(sprite, "m_Enabled")];
            var shineEnabled = curves.GetValueOrDefault((shine, "m_Enabled"));
            var shineAlpha = curves.GetValueOrDefault((shine, "m_Color.a"));
            var brightness = curves.GetValueOrDefault((sprite, "material._Brightness"));
            var frames = new JArray();
            var visible = new JArray();
            var lastFrame = Mathf.RoundToInt(clip.length * clip.frameRate);
            for (var i = 0; i <= lastFrame; i++)
            {
                var time = i / clip.frameRate;
                frames.Add(scale?.Evaluate(time) ?? 1);
                frames.Add(alpha.Evaluate(time));
                frames.Add(shineAlpha?.Evaluate(time) ?? 1);
                frames.Add(brightness?.Evaluate(time) ?? 1);
                // Unity holds these switches until the next key, while the player interpolates the other curves.
                var isShown = enabled.Evaluate(time) > 0.5f;
                var isShining = shineEnabled != null && shineEnabled.Evaluate(time) > 0.5f;
                visible.Add((isShown ? 1 : 0) | (isShining ? 2 : 0));
            }
            return new JObject { ["rate"] = clip.frameRate, ["frames"] = frames, ["visible"] = visible };
        }

        /// <summary>Exports the same title strip geometry for settings and chart collections.</summary>
        /// <param name="title">The authored category controller.</param>
        /// <param name="root">The corresponding converted node.</param>
        private static void ExportTitle(Scenes.Setting.MenuTitleDisplayer title, JObject root)
        {
            var fields = new SerializedObject(title);
            var background = fields.FindProperty("_selectedBackgroundColor").colorValue;
            var text = fields.FindProperty("_selectedTextColor").colorValue;
            root["selected_background"] = new JArray(background.r, background.g, background.b, background.a);
            root["selected_text"] = new JArray(text.r, text.g, text.b, text.a);
            foreach (var key in new[] { "_selectedWidth", "_selectedFontSize", "_selectedTitleInset" })
            {
                root[key] = fields.FindProperty(key).floatValue;
            }
            var positions = new JArray();
            var position = title.GetType().GetMethod("GetHorizontalPosition", BindingFlags.NonPublic | BindingFlags.Static)!;
            for (var i = -3; i <= 3; i++)
            {
                positions.Add((float)position.Invoke(null, new object[] { (float)i, Mathf.Abs((float)i) }));
            }
            root["title_positions"] = positions;
            var icon = fields.FindProperty("_selectedIconPosition").vector2Value;
            root["selectedIconPosition"] = new JArray(icon.x, -icon.y);
            root["selectedIconScale"] = fields.FindProperty("_selectedIconSizeMultiplier").floatValue;
            root["unselectedTitleInset"] = fields.FindProperty("_unselectedTitleInset").floatValue;
        }

        /// <summary>Reads a sprite reference and its atlas region without extracting any image data.</summary>
        /// <param name="sprite">The original sprite or icon.</param>
        /// <param name="tint">The exact tint used by the source display.</param>
        /// <returns>Asset location and geometry consumed by the converter's allowlist.</returns>
        private static JObject ExportIcon(Sprite sprite, Color tint)
        {
            var texture = sprite.texture;
            var region = sprite.rect;
            return new JObject
            {
                ["image"] = AssetDatabase.GetAssetPath(sprite),
                ["region"] = new JArray(region.x, texture.height - region.yMax, region.width, region.height),
                ["textureSize"] = new JArray(texture.width, texture.height),
                ["color"] = new JArray(tint.r, tint.g, tint.b, tint.a)
            };
        }

        /// <summary>Preserves the source controller's color order for Godot packed color arrays.</summary>
        /// <param name="colors">A serialized array of Unity colors.</param>
        /// <returns>The individual RGBA components in display order.</returns>
        private static JArray ExportPalette(SerializedProperty colors)
        {
            var palette = new JArray();
            for (var i = 0; i < colors.arraySize; i++)
            {
                var color = colors.GetArrayElementAtIndex(i).colorValue;
                palette.Add(color.r);
                palette.Add(color.g);
                palette.Add(color.b);
                palette.Add(color.a);
            }
            return palette;
        }

        /// <summary>Reads the serialized input sources and motion of a Unity button.</summary>
        /// <param name="button">The resolved animation component, including prefab overrides.</param>
        /// <returns>Its motion parameters and optional hold indicator relative to this button.</returns>
        /// <exception cref="InvalidOperationException">The hold image is not owned by the button.</exception>
        private static JObject ExportButton(Behaviours.UI.ButtonAnimation button)
        {
            using var fields = new SerializedObject(button);
            var result = new JObject();
            foreach (var key in new[] { "_bindButton", "_bindSensor" })
            {
                var field = fields.FindProperty(key);
                var bindings = new JArray();
                for (var i = 0; i < field.arraySize; i++)
                {
                    bindings.Add(field.GetArrayElementAtIndex(i).intValue);
                }
                result[key] = bindings;
            }
            foreach (var key in new[] { "_holdTriggerTime", "_releasedScale", "_pressedScale", "_collapsedScale", "_animationDuration" })
            {
                result[key] = fields.FindProperty(key).floatValue;
            }
            var ease = fields.FindProperty("_easeType");
            result["ease"] = ease.enumNames[ease.enumValueIndex];
            if (fields.FindProperty("_holdCircle").objectReferenceValue is Image circle)
            {
                if (!circle.transform.IsChildOf(button.transform))
                {
                    throw new InvalidOperationException($"Hold indicator outside button {button.name} in {button.gameObject.scene.path}.");
                }
                result["circle"] = AnimationUtility.CalculateTransformPath(circle.transform, button.transform);
                foreach (var key in new[] { "_startColor", "_endColor" })
                {
                    var color = fields.FindProperty(key).colorValue;
                    result[key] = new JArray(color.r, color.g, color.b, color.a);
                }
            }
            return result;
        }

        /// <summary>Associates source renderer references with the exact objects resolved from a scene or prefab.</summary>
        private static readonly Dictionary<GameObject, JObject> Graphics = new();

        /// <summary>Records the stage of each authored background and foreground without relying on duplicate node names.</summary>
        private static void ExportOrdering()
        {
            const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Static;
            var type = typeof(global::MajdataPlay.Rendering.UiBackdropPanel);
            var late = (int)type.GetField("LiquidForegroundQueue", flags)!.GetRawConstantValue();
            foreach (var item in Graphics)
            {
                if (!item.Key.TryGetComponent<global::MajdataPlay.Rendering.UiBackdropPanel>(out var panel) || !panel.enabled)
                {
                    continue;
                }
                using var fields = new SerializedObject(panel);
                var background = fields.FindProperty("_backgroundImage").objectReferenceValue as Graphic;
                if (background != null && Graphics.TryGetValue(background.gameObject, out var target))
                {
                    target["drawStage"] = "BackgroundQueueUpperBound";
                }
                var peripheral = panel.SourceRole == global::MajdataPlay.Rendering.UiBackdropSourceRole.Peripheral;
                if (peripheral || panel.IsCategory)
                {
                    var root = fields.FindProperty("_buttonForegroundRoot").objectReferenceValue as Transform;
                    var queue = panel.IsCategory ? "CategoryQueue" : "ButtonGlyphQueueLowerBound";
                    ExportForeground(root, queue, 0);
                }
                var overlay = fields.FindProperty("_liquidForegroundRoot").objectReferenceValue as Transform;
                ExportForeground(overlay, string.Empty, late);
            }
            Graphics.Clear();
        }

        /// <summary>Applies the source foreground exclusions to already exported graphic references.</summary>
        /// <param name="root">Source hierarchy that remains clear above its glass panel.</param>
        /// <param name="stage">Native category or button-glyph queue name.</param>
        /// <param name="liquidQueue">Explicit glass-only override, or zero for both styles.</param>
        private static void ExportForeground(Transform? root, string stage, int liquidQueue)
        {
            if (root == null)
            {
                return;
            }
            foreach (var graphic in root.GetComponentsInChildren<Graphic>(true))
            {
                if (!Graphics.TryGetValue(graphic.gameObject, out var target) || target.ContainsKey("backdrop"))
                {
                    continue;
                }
                if (liquidQueue > 0)
                {
                    target["liquidQueue"] = liquidQueue;
                }
                else
                {
                    target["drawStage"] = stage;
                }
            }
        }

        /// <summary>Captures the separate cover decoration shader and inlay reference from a quality-aware image.</summary>
        /// <param name="material">Authored foreground or glass-frame material.</param>
        /// <param name="image">Graphic owning the concentric source reference.</param>
        /// <param name="fields">Fields of the resolved quality component.</param>
        /// <returns>Queue, uniform values and optional relative path for the runtime inlay.</returns>
        private static JObject ExportCoverMaterial(Material material, Image image, SerializedObject fields)
        {
            var result = new JObject
            {
                ["queue"] = material.renderQueue,
                ["shader"] = material.shader.name
            };
            if (!material.HasProperty("_Frame"))
            {
                return result;
            }
            foreach (var key in new[] { "_Radius", "_BevelWidth", "_HighlightStrength", "_Refraction", "_Transmission", "_ShadowSoftness" })
            {
                result[key] = material.GetFloat(key);
            }
            result["_ShapeUvTransform"] = VectorValues(material.GetVector("_ShapeUvTransform"));
            result["_ShadowColor"] = VectorValues(material.GetColor("_ShadowColor"));
            result["_ShadowOffset"] = VectorValues(material.GetVector("_ShadowOffset"));
            var inlay = fields.FindProperty("_glassInlaySource").objectReferenceValue as Image;
            if (inlay != null)
            {
                result["inlay"] = AnimationUtility.CalculateTransformPath(inlay.transform, image.transform.parent);
            }
            return result;
        }

        /// <summary>Captures the numeric parameters of a UI material which has a converted canvas shader.</summary>
        /// <param name="material">The material assigned to the source graphic.</param>
        /// <param name="alpha">Whether UiOutlineTheme manages this graphic's alpha policy. It never does for a plain Image.</param>
        /// <returns>Shader name, alpha policy, declared parameters and corner radii.</returns>
        private static JObject ExportUiMaterial(Material material, bool alpha)
        {
            var result = new JObject
            {
                ["shader"] = material.shader.name,
                ["alpha"] = alpha
            };
            foreach (var key in new[]
            {
                "_Radius", "_Feather", "_Cutoff", "_Brightness", "_OutlineWidth", "_ShadowSoftness",
                "_BlurSize", "_BlurStrength", "_CircleRadius", "_CircleSoftness", "_FadeStartY", "_FadeEndY"
            })
            {
                if (material.HasProperty(key))
                {
                    result[key] = material.GetFloat(key);
                }
            }
            foreach (var key in new[] { "_Center", "_ShadowOffset", "_CircleCenter" })
            {
                if (material.HasProperty(key))
                {
                    var point = material.GetVector(key);
                    result[key] = new JArray(point.x, point.y);
                }
            }
            foreach (var key in new[] { "_Color", "_OutlineColor", "_ShadowColor" })
            {
                if (material.HasProperty(key))
                {
                    var tint = material.GetColor(key);
                    result[key] = new JArray(tint.r, tint.g, tint.b, tint.a);
                }
            }
            if (material.HasProperty("_RadiusTL"))
            {
                var corners = new JArray();
                foreach (var key in new[] { "_RadiusTL", "_RadiusTR", "_RadiusBL", "_RadiusBR" })
                {
                    corners.Add(material.GetFloat(key));
                }
                result["corners"] = corners;
            }
            return result;
        }

        /// <summary>Captures the settings which decide how a TextMeshPro component breaks, spaces and draws its lines.</summary>
        /// <param name="label">The source text on the resolved instance.</param>
        /// <param name="data">Destination node, whose fields are documented in Tools/Godot/convert_text.py.</param>
        private static void ExportTextLayout(TMP_Text label, JObject data)
        {
            data["worldText"] = label is TextMeshPro && !label.isOrthographic;
            data["wrap"] = label.textWrappingMode is TextWrappingModes.Normal or TextWrappingModes.PreserveWhitespace;
            data["overflow"] = label.overflowMode.ToString();
            data["characterSpacing"] = label.characterSpacing;
            data["lineSpacing"] = label.lineSpacing;
            data["margin"] = VectorValues(label.margin);
            if (label.font == null)
            {
                return;
            }
            var face = label.font.faceInfo;
            // Newtonsoft keeps doubles, so the ratios match the ones computed from the serialized numbers.
            var size = (double)face.pointSize;
            data["face"] = new JArray(face.ascentLine / size, -face.descentLine / size, face.capLine / size, face.lineHeight / size);
            var material = label.fontSharedMaterial;
            if (material == null || material.shader.name != "TextMeshPro/Distance Field")
            {
                return;
            }
            var style = new JObject
            {
                ["pointSize"] = face.pointSize
            };
            foreach (var key in new[] { "_FaceDilate", "_OutlineWidth", "_GradientScale", "_ScaleRatioA", "_ScaleRatioC" })
            {
                style[key] = material.GetFloat(key);
            }
            style["_OutlineColor"] = VectorValues(material.GetColor("_OutlineColor"));
            if (material.IsKeywordEnabled("UNDERLAY_ON"))
            {
                var underlay = new JObject
                {
                    ["_UnderlayColor"] = VectorValues(material.GetColor("_UnderlayColor"))
                };
                foreach (var key in new[] { "_UnderlayOffsetX", "_UnderlayOffsetY", "_UnderlayDilate" })
                {
                    underlay[key] = material.GetFloat(key);
                }
                style["underlay"] = underlay;
            }
            data["textMaterial"] = style;
        }

        /// <summary>Lists the enabled uGUI Outline and Shadow components of a text in their drawing order.</summary>
        /// <param name="obj">Object carrying the text component.</param>
        /// <param name="data">Destination node.</param>
        private static void ExportTextEffects(GameObject obj, JObject data)
        {
            var effects = new JArray();
            foreach (var effect in obj.GetComponents<Shadow>())
            {
                if (!effect.enabled)
                {
                    continue;
                }
                effects.Add(new JObject
                {
                    ["type"] = effect.GetType().Name,
                    ["color"] = VectorValues(effect.effectColor),
                    ["useAlpha"] = effect.useGraphicAlpha,
                    ["distance"] = new JArray(effect.effectDistance.x, effect.effectDistance.y)
                });
            }
            if (effects.Count != 0)
            {
                data["textEffects"] = effects;
            }
        }

        /// <summary>Captures a fitter which resizes a panel around its only text child at runtime.</summary>
        /// <param name="fitter">The enabled source component.</param>
        /// <param name="data">Destination panel node.</param>
        private static void ExportFitter(ContentSizeFitter fitter, JObject data)
        {
            var hasGroup = fitter.TryGetComponent<HorizontalOrVerticalLayoutGroup>(out var group);
            if (!hasGroup || fitter.transform.childCount != 1)
            {
                return;
            }
            var child = fitter.transform.GetChild(0);
            if (!child.TryGetComponent<TextMeshProUGUI>(out _) && !child.TryGetComponent<Text>(out _))
            {
                return;
            }
            var padding = group.padding;
            data["fit"] = new JObject
            {
                ["axes"] = new JArray((int)fitter.horizontalFit, (int)fitter.verticalFit),
                ["padding"] = new JArray(padding.left, padding.top, padding.right, padding.bottom)
            };
        }

        /// <summary>Resolves a matching outline through the source runtime's own geometry and atlas checks.</summary>
        /// <param name="image">The authored quality-aware image.</param>
        /// <returns>Shader name, alpha policy, corner radii and approved outline reference.</returns>
        private static JObject ExportQualityImage(global::MajdataPlay.Rendering.QualityUiImage image)
        {
            const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Static;
            var theme = typeof(global::MajdataPlay.Rendering.QualityUiImage).Assembly.GetType("MajdataPlay.Rendering.UiOutlineTheme", true)!;
            var alpha = theme.GetMethod("UsesAlphaCompositing", flags)!;
            var material = image.material;
            var result = ExportUiMaterial(material, (bool)alpha.Invoke(null, new object[] { material })!);
            using var settings = new SerializedObject(image);
            if (settings.FindProperty("_liquidGlassMaterial").objectReferenceValue is Material liquidMaterial)
            {
                result["liquidMaterial"] = ExportCoverMaterial(liquidMaterial, image, settings);
            }
            if (settings.FindProperty("_drawBeforeCameraExtension").boolValue)
            {
                result["before"] = (int)UnityEngine.Rendering.RenderQueue.GeometryLast;
            }
            if (settings.FindProperty("_captureBeforeBackdrop").boolValue)
            {
                result["capture"] = true;
            }
            var sprite = image.sprite;
            if (sprite != null && sprite.texture.name == "newui@3x")
            {
                var types = new[] { typeof(Sprite), typeof(bool), typeof(Sprite).MakeByRefType() };
                var resolve = theme.GetMethod("TryGetOutlinedSprite", flags, null, types, null)!;
                var arguments = new object?[] { sprite, true, null };
                if ((bool)resolve.Invoke(null, arguments)! && arguments[2] is Sprite outlined)
                {
                    result["outlined"] = AssetDatabase.GetAssetPath(outlined);
                    ExportAtlasVertices(image, result);
                }
            }
            return result;
        }

        /// <summary>Captures Unity's legacy geometry and the extended outline margins on the same source rectangle.</summary>
        /// <param name="image">The resolved atlas slice in the original hierarchy.</param>
        /// <param name="result">Target for normalized position and texture coordinates in triangle order.</param>
        private static void ExportAtlasVertices(global::MajdataPlay.Rendering.QualityUiImage image, JObject result)
        {
            if (!global::MajdataPlay.Rendering.UiAtlasMeshGenerator.TryGetLegacy(image.sprite, out var legacy, out var outerUv))
            {
                return;
            }
            var rect = image.GetPixelAdjustedRect();
            if (rect.width <= 0f || rect.height <= 0f)
            {
                return;
            }
            foreach (var expanded in new[] { false, true })
            {
                using var mesh = new VertexHelper();
                global::MajdataPlay.Rendering.UiAtlasMeshGenerator.Populate(image, legacy, outerUv, expanded, mesh);
                var vertices = new List<UIVertex>(mesh.currentIndexCount);
                mesh.GetUIVertexStream(vertices);
                var data = new JArray();
                foreach (var vertex in vertices)
                {
                    var x = (vertex.position.x - rect.xMin) / rect.width;
                    var y = (rect.yMax - vertex.position.y) / rect.height;
                    data.Add(x);
                    data.Add(y);
                    data.Add(vertex.uv0.x);
                    data.Add(1f - vertex.uv0.y);
                }
                if (data.Count != 0)
                {
                    result[expanded ? "expanded" : "legacy"] = data;
                }
            }
        }

        /// <summary>Serializes the source blur kernel without recomputing its weights or offsets.</summary>
        /// <param name="output">Intermediate conversion directory.</param>
        private static void ExportPanelKernel(string output)
        {
            const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Static;
            var blur = typeof(global::MajdataPlay.Rendering.UiPvBackdropBlur);
            var center = (float)blur.GetField("s_gaussianCenterWeight", flags)!.GetValue(null)!;
            var pairs = (Vector4[])blur.GetField("s_gaussianKernelPairs", flags)!.GetValue(null)!;
            var kernel = new JArray(center);
            foreach (var pair in pairs)
            {
                kernel.Add(pair.x);
                kernel.Add(pair.y);
            }
            var file = output + "/PanelKernel.json";
            FileSystem.File.Create(file, overwrite: true).WriteAllText(kernel.ToString(Formatting.None));
        }

        /// <summary>Captures the appearance of the caret and the selection of an input field.</summary>
        /// <param name="field">The field which edits the exported text.</param>
        /// <returns>The colors, the blinks per second and the character which hides a password.</returns>
        private static JObject ExportInputField(TMP_InputField field)
        {
            var data = new JObject
            {
                ["selectionColor"] = VectorValues(field.selectionColor),
                ["blinkRate"] = field.caretBlinkRate
            };
            if (field.customCaretColor)
            {
                data["caretColor"] = VectorValues(field.caretColor);
            }
            if (field.inputType == TMP_InputField.InputType.Password)
            {
                data["mask"] = field.asteriskChar.ToString();
            }
            return data;
        }

        /// <summary>Converts a Unity source-coordinate or optical parameter to four components.</summary>
        /// <param name="value">Resolved material property.</param>
        /// <returns>Components ordered as in the original HLSL.</returns>
        private static JArray VectorValues(Vector4 value)
        {
            return new JArray(value.x, value.y, value.z, value.w);
        }

        /// <summary>Captures the material resolved for an authored glass panel, including its original baked contour.</summary>
        /// <param name="panel">Resolved source instance with all serialized prefab overrides.</param>
        /// <returns>The original runtime's capture role, material parameters and source texture reference.</returns>
        private static JObject ExportBackdrop(global::MajdataPlay.Rendering.UiBackdropPanel panel)
        {
            using var fields = new SerializedObject(panel);
            var resources = Resources.Load<global::MajdataPlay.Rendering.UiOutlineResources>("Rendering/UI/OutlineTheme");
            var atlas = Resources.Load<global::MajdataPlay.Rendering.UiGlassOpticsAtlas>("Rendering/UI/GlassOpticsAtlas");
            var material = panel.ExportPanelMaterial(resources.PvGlassMaterial!);
            try
            {
                var data = new JObject
                {
                    ["role"] = panel.SourceRole.ToString(),
                    ["queue"] = material.renderQueue,
                    ["liquidOnly"] = fields.FindProperty("_liquidOnly").boolValue,
                    ["clipBoard"] = fields.FindProperty("_liquidClipBoardCapture").boolValue,
                    ["reusePanel"] = fields.FindProperty("_reusePanelCaptureOnly").boolValue
                };
                foreach (var key in new[]
                {
                    "_FillAlpha", "_ReferenceOpacity", "_TintStrength", "_FrostStrength", "_LiquidTintStrength",
                    "_LiquidArtworkBlend", "_GaussianButtonTintStrength", "_BackdropIsButton", "_BackdropIsCategory",
                    "_BackdropIsNativeControl", "_BackdropUsesPanelBlur", "_BackdropIsRoundedRect", "_BackdropIsPanel",
                    "_GlassRefraction", "_GlassHighlight", "_LiquidRefractionTail", "_LiquidGlassClipSmoothness",
                    "_RadiusTL", "_RadiusTR", "_RadiusBL", "_RadiusBR"
                })
                {
                    data[key] = material.GetFloat(key);
                }
                foreach (var key in new[]
                {
                    "_FillSampleUV", "_GlassShape", "_GlassUvToLocal", "_LiquidGlassRect", "_LiquidGlassShape",
                    "_LiquidGlassCircle", "_LiquidGlassCorners", "_LiquidGlassOptics", "_LiquidGlassSpriteRect",
                    "_LiquidGlassSpriteCorners", "_LiquidGlassUvToLocal", "_LiquidArtworkProtection",
                    "_LiquidTintSourceUV", "_LiquidTintSourceColor"
                })
                {
                    data[key] = VectorValues(material.GetVector(key));
                }
                var rect = panel.GetComponent<RectTransform>().rect;
                data["rect"] = VectorValues(new Vector4(rect.xMin, rect.yMin, rect.width, rect.height));
                var source = material.GetTexture("_LiquidTintSourceTex");
                if (source != null && AssetDatabase.Contains(source))
                {
                    data["source"] = AssetDatabase.GetAssetPath(source);
                }
                if (panel.TryGetOpticalContour(out var contour))
                {
                    var transform = material.GetVector("_LiquidGlassUvToLocal");
                    if (!atlas.TryResolveMapping(in contour, transform, out var uv, out var clamp, out var decode))
                    {
                        throw new InvalidOperationException($"Missing source optics for {panel.name} ({contour.SpriteName}).");
                    }
                    data["_LiquidContourUV"] = VectorValues(uv);
                    data["_LiquidContourClamp"] = VectorValues(clamp);
                    data["_LiquidContourDecode"] = new JArray(decode.x, decode.y);
                }
                return data;
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(material);
            }
        }

        /// <summary>Resolves static and dynamic TMP fonts in the same order as the text warmup.</summary>
        /// <param name="font">The actual font on the resolved prefab instance.</param>
        /// <returns>Ordered, distinct source font paths, including the configured TMP defaults.</returns>
        private static JArray ExportFontSources(TMP_FontAsset? font)
        {
            var sources = new List<string>();
            var visited = new HashSet<TMP_FontAsset>();
            AppendFontSources(font, sources, visited);
            if (TMP_Settings.fallbackFontAssets != null)
            {
                foreach (var fallback in TMP_Settings.fallbackFontAssets)
                {
                    AppendFontSources(fallback, sources, visited);
                }
            }
            AppendFontSources(TMP_Settings.defaultFontAsset, sources, visited);
            return JArray.FromObject(sources);
        }

        /// <summary>Follows the serialized source GUID even when TMP omits a static atlas's runtime Font.</summary>
        /// <param name="font">The font asset or fallback being visited.</param>
        /// <param name="sources">Source files to pass to the host font loader.</param>
        /// <param name="visited">Assets already visited on this fallback chain.</param>
        /// <exception cref="InvalidOperationException">The resolved file is outside the project font directories.</exception>
        private static void AppendFontSources(TMP_FontAsset? font, List<string> sources, HashSet<TMP_FontAsset> visited)
        {
            if (font == null || !visited.Add(font))
            {
                return;
            }
            using var fields = new SerializedObject(font);
            var guid = fields.FindProperty("m_SourceFontFileGUID")?.stringValue;
            var path = font.sourceFontFile != null ? AssetDatabase.GetAssetPath(font.sourceFontFile) : string.Empty;
            if (string.IsNullOrEmpty(path) && !string.IsNullOrEmpty(guid))
            {
                path = AssetDatabase.GUIDToAssetPath(guid);
            }
            if (!string.IsNullOrEmpty(path) && !sources.Contains(path))
            {
                var general = path.StartsWith("Assets/Fonts/General/", StringComparison.Ordinal);
                var bundled = path.StartsWith("Assets/TextMesh Pro/Fonts/", StringComparison.Ordinal);
                if (!general && !bundled)
                {
                    throw new InvalidOperationException("Unexpected source file for a TextMeshPro font.");
                }
                sources.Add(path);
            }
            if (font.fallbackFontAssetTable == null)
            {
                return;
            }
            foreach (var fallback in font.fallbackFontAssetTable)
            {
                AppendFontSources(fallback, sources, visited);
            }
        }

        /// <summary>Captures transform, layout and display properties without reading image or audio data.</summary>
        /// <param name="item">The transform in the resolved prefab hierarchy.</param>
        /// <param name="siblings">The ordered destination children.</param>
        private static void Append(Transform item, JArray siblings)
        {
            var obj = item.gameObject;
            var prefab = PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(obj);
            if (prefab.StartsWith("Assets/Models/xxlb/", StringComparison.OrdinalIgnoreCase))
            {
                return;
            }
            var labelOnly = obj.name == "Empty" && item.parent != null && item.parent.parent != null
                && item.parent.parent.TryGetComponent<Scenes.List.OnlineScoreRankDisplayer>(out _);
            if (!labelOnly && obj.TryGetComponent<Image>(out var sourceImage) && sourceImage.sprite != null)
            {
                var asset = AssetDatabase.GetAssetPath(sourceImage.sprite);
                if (asset.Contains("xxlb", StringComparison.OrdinalIgnoreCase))
                {
                    return;
                }
            }
            if (obj.name.Equals("XXLB Container", StringComparison.OrdinalIgnoreCase))
            {
                return;
            }
            if (obj.TryGetComponent<LayoutGroup>(out var layout) && layout.isActiveAndEnabled)
            {
                LayoutRebuilder.ForceRebuildLayoutImmediate((RectTransform)item);
            }
            var children = new JArray();
            var data = new JObject
            {
                ["name"] = obj.name,
                ["active"] = obj.activeSelf,
                ["position"] = JToken.FromObject(new[] { item.localPosition.x, item.localPosition.y, item.localPosition.z }),
                ["rotation"] = JToken.FromObject(new[] { item.localRotation.x, item.localRotation.y, item.localRotation.z, item.localRotation.w }),
                ["scale"] = JToken.FromObject(new[] { item.localScale.x, item.localScale.y, item.localScale.z }),
                ["components"] = new JArray(obj.GetComponents<Component>().Where(c => c != null).Select(c => c.GetType().FullName)),
                ["children"] = children
            };
            if (item.parent == null && obj.name == "IOManager")
            {
                var palette = new JArray();
                foreach (var color in new[] { Color.white, Color.red, Color.green, Color.blue, Color.yellow, Color.black })
                {
                    palette.Add(color.r);
                    palette.Add(color.g);
                    palette.Add(color.b);
                    palette.Add(color.a);
                }
                data["cabinetColors"] = palette;
                if (obj.scene.path == "Assets/Scenes/Init.unity")
                {
                    data["sensorRuns"] = ExportSensorRuns(item);
                }
            }
            var playScene = obj.scene.path is "Assets/Scenes/Game.unity" or "Assets/Scenes/unused/View.unity"
                or "Assets/Scenes/Tests/SlideTest.unity";
            if (item.parent == null && obj.name == "Notes" && playScene)
            {
                data["effects"] = ExportNoteEffects(obj.scene);
            }
            if (playScene && obj.TryGetComponent<Scenes.Game.OutlineLoader>(out var outline))
            {
                data["ringFlash"] = ExportOutline(outline);
            }
            if (playScene && obj.name == "TouchFeedbackEffects")
            {
                data["feedback"] = ExportTouchFeedback();
            }
            if (playScene && obj.TryGetComponent<Behaviours.UI.LoadVideoFromSA>(out var video)
                && obj.TryGetComponent<SpriteRenderer>(out var screen))
            {
                var fields = new SerializedObject(video);
                var bounds = screen.sprite.bounds;
                data["movie"] = fields.FindProperty("_videoPath").stringValue;
                data["movie_rect"] = new JArray(bounds.min.x, -bounds.max.y, bounds.size.x, bounds.size.y);
            }
            if (item is RectTransform rect)
            {
                data["anchors"] = new JArray(rect.anchorMin.x, 1 - rect.anchorMax.y, rect.anchorMax.x, 1 - rect.anchorMin.y);
                data["offsets"] = new JArray(rect.offsetMin.x, -rect.offsetMax.y, rect.offsetMax.x, -rect.offsetMin.y);
                data["pivot"] = new JArray(rect.pivot.x, 1 - rect.pivot.y);
                data["angle"] = -rect.localEulerAngles.z * Mathf.Deg2Rad;
                data["rootCanvas"] = obj.TryGetComponent<Canvas>(out var canvas) && canvas.isRootCanvas && canvas.renderMode != RenderMode.WorldSpace;
            }
            if (obj.TryGetComponent<global::MajdataPlay.Misc.Base.TMPMarqueeText>(out var marquee) && marquee.enabled)
            {
                data["marquee"] = new JArray(marquee.StartDelay, marquee.ScrollSpeed, marquee.EndRatio);
            }
            if (obj.TryGetComponent<Animator>(out var spinner) && spinner.enabled)
            {
                data["controller"] = AssetDatabase.GetAssetPath(spinner.runtimeAnimatorController);
            }
            if (obj.TryGetComponent<global::MajdataPlay.Rendering.QualityUiImage>(out var quality))
            {
                data["quality"] = ExportQualityImage(quality);
            }
            else if (!labelOnly && obj.TryGetComponent<Image>(out var plain) && plain.material.shader.name
                is "Maj/UI/Rounded Rect" or "Maj/UI/CircleMaskWithOutlineShadow")
            {
                data["quality"] = ExportUiMaterial(plain.material, alpha: false);
            }
            if (obj.TryGetComponent<ContentSizeFitter>(out var fitter) && fitter.enabled)
            {
                ExportFitter(fitter, data);
            }
            if (obj.TryGetComponent<global::MajdataPlay.Rendering.UiBackdropPanel>(out var panel) && panel.enabled)
            {
                data["backdrop"] = ExportBackdrop(panel);
            }
            if (obj.TryGetComponent<Behaviours.UI.ButtonAnimation>(out var button) && button.enabled)
            {
                data["button"] = ExportButton(button);
            }
            if (obj.TryGetComponent<i18n.LocalizeTMP>(out var localized))
            {
                data["languageKey"] = localized.local_key;
            }
            if (obj.TryGetComponent<Scenes.Setting.MenuTitleDisplayer>(out var title))
            {
                ExportTitle(title, data);
            }
            if (obj.TryGetComponent<Scenes.List.Models.CollectionDisplayer>(out var collection))
            {
                var fields = new SerializedObject(collection);
                var icons = new JObject();
                foreach (var name in new[] { "online", "folder", "favorite", "dan" })
                {
                    var key = $"_{name}CollectionIcon";
                    if (fields.FindProperty(key).objectReferenceValue is Sprite sprite)
                    {
                        icons[name] = ExportIcon(sprite, fields.FindProperty(key + "Color").colorValue);
                    }
                }
                data["icons"] = icons;
            }
            if (obj.TryGetComponent<Scenes.List.OnlineInfoDisplayer>(out var interaction))
            {
                var fields = new SerializedObject(interaction);
                foreach (var key in new[] { "_thumbUpGoldColor", "_thumbUpGreenColor", "_thumbUpNormalColor" })
                {
                    var color = fields.FindProperty(key).colorValue;
                    data[key] = new JArray(color.r, color.g, color.b, color.a);
                }
            }
            if (obj.TryGetComponent<Scenes.List.OnlineScoreRankDisplayer>(out var rank))
            {
                var fields = new SerializedObject(rank);
                foreach (var key in new[] { "_apColor", "_fcColor" })
                {
                    var color = fields.FindProperty(key).colorValue;
                    data[key] = new JArray(color.r, color.g, color.b, color.a);
                }
                data["_rankerRankColors"] = ExportPalette(fields.FindProperty("_rankerRankColors"));
            }
            if (obj.TryGetComponent<MajRadarDisplayer>(out var radar))
            {
                var fields = new SerializedObject(radar);
                foreach (var name in new[] { "_radarFillColors", "_radarOutlineColors" })
                {
                    data[name] = ExportPalette(fields.FindProperty(name));
                }
                var renderer = (RawImage)fields.FindProperty("_radarRawImage").objectReferenceValue;
                data["outlineWidth"] = renderer.material.GetFloat("_OutlineWidth");
            }
            if (obj.TryGetComponent<Scenes.List.FavoriteAdder>(out var favorite))
            {
                data["icons"] = new JObject
                {
                    ["add"] = ExportIcon(favorite.HeartAdd, Color.white),
                    ["remove"] = ExportIcon(favorite.HeartRemove, Color.white)
                };
            }
            if (obj.TryGetComponent<TMP_Text>(out var label))
            {
                data["text"] = label.text;
                data["fontSize"] = label.fontSize;
                data["alignment"] = (int)label.alignment;
                data["fontSources"] = ExportFontSources(label.font);
                if (label.font != null)
                {
                    if ((label.fontStyle & FontStyles.Bold) != 0)
                    {
                        data["embolden"] = label.font.boldStyle;
                    }
                    if ((label.fontStyle & FontStyles.Italic) != 0)
                    {
                        data["shear"] = label.font.italicStyle * 0.01f;
                    }
                }
                data["autoSize"] = label.enableAutoSizing;
                data["minSize"] = label.fontSizeMin;
                data["maxSize"] = label.fontSizeMax;
                ExportTextLayout(label, data);
                ExportTextEffects(obj, data);
                var field = obj.GetComponentInParent<TMP_InputField>(true);
                if (field != null && field.textComponent == label)
                {
                    data["input"] = ExportInputField(field);
                }
            }
            else if (obj.TryGetComponent<Text>(out var legacy))
            {
                data["text"] = legacy.text;
                data["fontSize"] = legacy.fontSize;
                data["autoSize"] = legacy.resizeTextForBestFit;
                data["minSize"] = legacy.resizeTextMinSize;
                data["maxSize"] = legacy.resizeTextMaxSize;
                data["wrap"] = legacy.horizontalOverflow == HorizontalWrapMode.Wrap;
                data["overflow"] = legacy.verticalOverflow == VerticalWrapMode.Truncate ? "Truncate" : "Overflow";
                ExportTextEffects(obj, data);
                if (legacy.font != null)
                {
                    var source = AssetDatabase.GetAssetPath(legacy.font);
                    if (source.StartsWith("Assets/Fonts/General/", StringComparison.Ordinal))
                    {
                        data["fontSources"] = new JArray(source);
                    }
                }
                var anchor = (int)legacy.alignment;
                data["alignment"] = (1 << (anchor % 3)) | (256 << (anchor / 3));
            }
            if (obj.TryGetComponent<Scenes.Result.Components.Indicators.ResultIndicatorCarousel>(out var carousel))
            {
                using var fields = new SerializedObject(carousel);
                var slots = fields.FindProperty("_indicators");
                var paths = new JArray();
                for (var i = 0; i < slots.arraySize; i++)
                {
                    var target = (CanvasGroup)slots.GetArrayElementAtIndex(i).objectReferenceValue;
                    paths.Add(AnimationUtility.CalculateTransformPath(target.transform, obj.transform));
                }
                data["indicatorPaths"] = paths;
            }
            if (obj.TryGetComponent<CanvasGroup>(out var group))
            {
                data["opacity"] = group.alpha;
            }
            if (obj.TryGetComponent<MeshCollider>(out var collider) && collider.sharedMesh != null)
            {
                var mesh = collider.sharedMesh;
                if (AssetDatabase.GetAssetPath(mesh) == "Assets/Models/JudgeAreas.fbx")
                {
                    data["sensor"] = ExportSensorMesh(item, mesh);
                    if (obj.TryGetComponent<MeshFilter>(out var filter) && filter.sharedMesh != null)
                    {
                        var asset = AssetDatabase.GetAssetPath(filter.sharedMesh);
                        if (asset.StartsWith("Assets/Models/JudgeAreaBorders/", StringComparison.Ordinal))
                        {
                            data["sensorBorder"] = ExportSensorMesh(item, filter.sharedMesh);
                        }
                    }
                }
            }
            if (!labelOnly && obj.TryGetComponent<Graphic>(out var graphic))
            {
                var material = graphic.material;
                if (material != null && material.HasProperty("_Radius") && material.HasProperty("_Feather"))
                {
                    data["radius"] = material.GetFloat("_Radius");
                    data["feather"] = material.GetFloat("_Feather");
                    data["material"] = material.name;
                }
                var color = graphic.color;
                data["color"] = new JArray(color.r, color.g, color.b, color.a);
                data["graphicEnabled"] = graphic.enabled;
                if (graphic.GetType().FullName == "Unity.VectorGraphics.SVGImage")
                {
                    var fields = new SerializedObject(graphic);
                    var path = AssetDatabase.GetAssetPath(fields.FindProperty("m_Sprite").objectReferenceValue);
                    if (path.StartsWith("Assets/Sprites/UI/Icon/Lucide icons/", StringComparison.Ordinal))
                    {
                        data["image"] = path;
                        data["preserveAspect"] = fields.FindProperty("m_PreserveAspect")?.boolValue ?? true;
                    }
                }
                else if (graphic is RawImage raw && raw.texture == null)
                {
                    // An empty RawImage draws its color, like an Image without a sprite.
                    data["image"] = "";
                }
                else if (graphic is Image image)
                {
                    data["image"] = image.sprite == null ? "" : AssetDatabase.GetAssetPath(image.sprite);
                    data["preserveAspect"] = image.preserveAspect;
                    if (image.sprite != null)
                    {
                        var sprite = image.sprite;
                        data["pixelRatio"] = image.pixelsPerUnit * image.pixelsPerUnitMultiplier;
                        var region = sprite.rect;
                        var texture = sprite.texture;
                        data["region"] = new JArray(region.x, texture.height - region.yMax, region.width, region.height);
                        data["textureSize"] = new JArray(texture.width, texture.height);
                        if (image.type == Image.Type.Sliced)
                        {
                            var border = sprite.border;
                            data["border"] = new JArray(border.x, border.w, border.z, border.y);
                        }
                    }
                }
            }
            if (obj.TryGetComponent<Camera>(out var camera))
            {
                data["camera"] = new JObject
                {
                    ["orthogonal"] = camera.orthographic,
                    ["size"] = 2 * camera.orthographicSize,
                    ["fov"] = camera.fieldOfView,
                    ["near"] = camera.nearClipPlane,
                    ["far"] = camera.farClipPlane,
                    ["enabled"] = camera.enabled
                };
            }
            if (obj.GetComponent<Graphic>() != null)
            {
                Graphics[obj] = data;
            }
            siblings.Add(data);
            foreach (Transform child in item)
            {
                Append(child, children);
            }
        }
    }
}
