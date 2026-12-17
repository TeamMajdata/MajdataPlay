using System.Linq;
using MajdataPlay.Behaviours.UI;
using MajdataPlay.i18n;
using MajdataPlay.Scenes.Result;
using NUnit.Framework;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

#nullable enable
namespace MajdataPlay.Tests.Game.EditorTools
{
    /// <summary>Checks script bindings on imported assets, including inactive objects and nested prefabs.</summary>
    public sealed class ScriptReferenceTests
    {
        /// <summary>Checks the legacy list prefabs without instantiating them in the active scene.</summary>
        /// <param name="path">The prefab asset to inspect.</param>
        [TestCase("Assets/Prefabs/List/DanImageSmall.prefab")]
        [TestCase("Assets/Prefabs/List/DirImageSmall.prefab")]
        [TestCase("Assets/Prefabs/List/Danmaku.prefab")]
        public void ListPrefab_HasNoMissingScripts(string path)
        {
            var root = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            Assert.That(root, Is.Not.Null, path);
            AssertNoMissingScripts(root);
        }

        /// <summary>Checks the repaired scenes without changing the user's open scenes.</summary>
        /// <param name="path">The scene asset to inspect.</param>
        [TestCase("Assets/Scenes/Login.unity")]
        [TestCase("Assets/Scenes/Result.unity")]
        [TestCase("Assets/Scenes/SortFind.unity")]
        [TestCase("Assets/Scenes/unused/SampleScene.unity")]
        public void Scene_HasNoMissingScripts(string path)
        {
            var scene = EditorSceneManager.OpenPreviewScene(path);
            try
            {
                foreach (var root in scene.GetRootGameObjects())
                {
                    AssertNoMissingScripts(root);
                }
            }
            finally
            {
                EditorSceneManager.ClosePreviewScene(scene);
            }
        }

        /// <summary>Checks that both search texts still have live localization components.</summary>
        [Test]
        public void SortFind_RetainsSearchLabelAndPlaceholderLocalization()
        {
            var scene = EditorSceneManager.OpenPreviewScene("Assets/Scenes/SortFind.unity");
            try
            {
                var keys = scene.GetRootGameObjects()
                    .SelectMany(root => root.GetComponentsInChildren<LocalizeTMP>(true))
                    .Where(label => label.enabled && label.GetComponent<TMP_Text>() != null)
                    .Select(label => label.local_key)
                    .ToArray();
                Assert.That(keys, Does.Contain("MAJTEXT_SORTFIND_Search"));
                Assert.That(keys, Does.Contain("MAJTEXT_SORTFIND_UseKeyboardHint"));
            }
            finally
            {
                EditorSceneManager.ClosePreviewScene(scene);
            }
        }

        /// <summary>Checks that the actual result screen animates the button containing both confirmation visuals.</summary>
        [Test]
        public void Result_ConfirmAnimationOwnsIconAndLabel()
        {
            var scene = EditorSceneManager.OpenPreviewScene("Assets/Scenes/Result.unity");
            try
            {
                var manager = scene.GetRootGameObjects()
                    .SelectMany(root => root.GetComponentsInChildren<ResultScreenManager>(true))
                    .Single();
                using var screen = new SerializedObject(manager);
                var confirm = screen.FindProperty("_confirmBtnAnim").objectReferenceValue as ButtonAnimation;
                Assert.That(confirm, Is.Not.Null);
                Assert.That(confirm!.transform, Is.EqualTo(manager.transform.Find("Buttons/Button4")));
                using var feedback = new SerializedObject(screen.FindProperty("_feedbackPanel").objectReferenceValue);
                var icon = (GameObject)feedback.FindProperty("_nextIcon").objectReferenceValue;
                var label = (TMP_Text)feedback.FindProperty("_nextLabel").objectReferenceValue;
                Assert.That(icon.transform.IsChildOf(confirm.transform), Is.True);
                Assert.That(label.transform.IsChildOf(confirm.transform), Is.True);
            }
            finally
            {
                EditorSceneManager.ClosePreviewScene(scene);
            }
        }

        /// <summary>Reports each object with a broken script binding by hierarchy path.</summary>
        /// <param name="root">The hierarchy to inspect.</param>
        private static void AssertNoMissingScripts(GameObject root)
        {
            var missing = root.GetComponentsInChildren<Transform>(true)
                .Where(child => GameObjectUtility.GetMonoBehavioursWithMissingScriptCount(child.gameObject) > 0)
                .Select(child => AnimationUtility.CalculateTransformPath(child, null))
                .ToArray();
            Assert.That(missing, Is.Empty);
        }
    }
}
