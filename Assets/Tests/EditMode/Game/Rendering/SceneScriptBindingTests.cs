using MajdataPlay.i18n;
using NUnit.Framework;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

#nullable enable
namespace MajdataPlay.Tests.Game.Rendering
{
    /// <summary>Checks the serialized scripts behind input hints and the legacy list prefabs.</summary>
    public sealed class SceneScriptBindingTests
    {
        /// <summary>Checks each authored hint keeps exactly one working localizer and its intended key.</summary>
        /// <param name="sceneName">Scene containing the label.</param>
        /// <param name="parentName">Name of the label's parent.</param>
        /// <param name="labelName">Name of the text object.</param>
        /// <param name="key">Expected localization key.</param>
        [TestCase("Login", "Password input", "Placeholder", "MAJTEXT_LOGIN_PASSWORD_PLACEHOLDER")]
        [TestCase("Login", "Username input", "Placeholder", "MAJTEXT_LOGIN_USERNAME_PLACEHOLDER")]
        [TestCase("SortFind", "Search input", "Placeholder", "MAJTEXT_SORTFIND_UseKeyboardHint")]
        [TestCase("SortFind", "Main_Display", "Text (TMP)", "MAJTEXT_SORTFIND_Search")]
        [TestCase("Result", "CommentInput", "Placeholder", "MAJTEXT_FEEDBACK_PLACEHOLDER")]
        public void SceneLabel_HasOneLocalizer(string sceneName, string parentName, string labelName, string key)
        {
            var path = $"Assets/Scenes/{sceneName}.unity";
            var scene = SceneManager.GetSceneByPath(path);
            var openedForTest = !scene.IsValid() || !scene.isLoaded;
            if (openedForTest)
            {
                scene = EditorSceneManager.OpenScene(path, OpenSceneMode.Additive);
            }
            try
            {
                var found = 0;
                foreach (var root in scene.GetRootGameObjects())
                {
                    foreach (var label in root.GetComponentsInChildren<TMP_Text>(true))
                    {
                        if (label.name != labelName || label.transform.parent?.name != parentName)
                        {
                            continue;
                        }
                        found++;
                        Assert.That(GameObjectUtility.GetMonoBehavioursWithMissingScriptCount(label.gameObject), Is.Zero);
                        var bindings = label.GetComponents<LocalizeTMP>();
                        Assert.That(bindings, Has.Length.EqualTo(1));
                        Assert.That(bindings[0].local_key, Is.EqualTo(key));
                    }
                }
                Assert.That(found, Is.EqualTo(1), $"{sceneName}/{parentName}/{labelName}");
            }
            finally
            {
                if (openedForTest)
                {
                    EditorSceneManager.CloseScene(scene, true);
                }
            }
        }

        /// <summary>Checks that deleted list presenters leave no missing components on prefab roots.</summary>
        /// <param name="name">List prefab to inspect.</param>
        [TestCase("DanImageSmall")]
        [TestCase("DirImageSmall")]
        [TestCase("Danmaku")]
        public void ListPrefab_HasNoMissingRootScripts(string name)
        {
            var root = AssetDatabase.LoadAssetAtPath<GameObject>($"Assets/Prefabs/List/{name}.prefab");
            Assert.That(root, Is.Not.Null);
            Assert.That(GameObjectUtility.GetMonoBehavioursWithMissingScriptCount(root), Is.Zero);
        }
    }
}
