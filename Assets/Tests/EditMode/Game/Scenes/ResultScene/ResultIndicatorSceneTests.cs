using System.Linq;
using MajdataPlay.Behaviours.UI;
using MajdataPlay.Scenes.Result;
using MajdataPlay.Scenes.Result.Components.Indicators;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

#nullable enable
namespace MajdataPlay.Tests.Game.Scenes.ResultScene
{
    /// <summary>Checks the indicator hierarchy and assets that the result scene actually loads.</summary>
    public sealed class ResultIndicatorSceneTests
    {
        /// <summary>The preview scene kept separate from the user's open scenes.</summary>
        private Scene _scene;

        /// <summary>The recording indicator referenced by the result screen manager.</summary>
        private RecordSaveIndicator _record = null!;

        /// <summary>Opens the result scene and resolves its serialized recording status.</summary>
        [OneTimeSetUp]
        public void OpenScene()
        {
            _scene = EditorSceneManager.OpenPreviewScene("Assets/Scenes/Result.unity");
            var screen = _scene.GetRootGameObjects()
                .SelectMany(root => root.GetComponentsInChildren<ResultScreenManager>(true))
                .Single();
            _record = PrivateMember.GetField<RecordSaveIndicator>(screen, "_recordSaveIndicator");
            Assert.That(_record, Is.Not.Null);
        }

        /// <summary>Closes the preview without saving it.</summary>
        [OneTimeTearDown]
        public void CloseScene()
        {
            EditorSceneManager.ClosePreviewScene(_scene);
        }

        /// <summary>Checks the rotation order, initial eligibility and separation from interactive controls.</summary>
        [Test]
        public void Indicators_RotateOnlyStatusContent()
        {
            var parent = _record.transform.parent;
            Assert.That(parent.name, Is.EqualTo("Indicators"));
            Assert.That(_record.name, Is.EqualTo("RecordSave"));
            var score = parent.GetComponentInChildren<ScoreUploadIndicator>(true);
            Assert.That(score.gameObject.activeSelf, Is.False);
            Assert.That(_record.gameObject.activeSelf, Is.False);
            Assert.That(score.GetComponent<ButtonAnimation>(), Is.Not.Null);
            var carousel = parent.GetComponent<ResultIndicatorCarousel>();
            var groups = PrivateMember.GetField<CanvasGroup[]>(carousel, "_indicators");
            Assert.That(groups, Is.EqualTo(new[]
            {
                parent.Find("Mod").GetComponent<CanvasGroup>(),
                score.GetComponentInChildren<CanvasGroup>(true),
                _record.GetComponent<CanvasGroup>()
            }));
            foreach (var group in groups)
            {
                Assert.That(group.GetComponent<ButtonAnimation>(), Is.Null);
                Assert.That(group.blocksRaycasts, Is.False);
            }
        }

        /// <summary>Checks that the expected vector sprite is bound to the right icon.</summary>
        /// <param name="field">The serialized icon reference.</param>
        /// <param name="name">The Lucide SVG file name without the extension.</param>
        [TestCase("_savingIconDisplayer", "save")]
        [TestCase("_successIconDisplayer", "save-check")]
        public void RecordSave_UsesLucideSprites(string field, string name)
        {
            var icon = PrivateMember.GetField<Graphic>(_record, field);
            Assert.That(icon.transform.IsChildOf(_record.transform), Is.True);
            Assert.That(icon.raycastTarget, Is.False);
            using var image = new SerializedObject(icon);
            var sprite = image.FindProperty("m_Sprite").objectReferenceValue as Sprite;
            Assert.That(sprite, Is.Not.Null);
            Assert.That(AssetDatabase.GetAssetPath(sprite), Is.EqualTo($"Assets/Sprites/UI/Icon/Lucide icons/{name}.svg"));
        }

        /// <summary>Checks the translated outcome and that the timer needs no new glyphs on its first frame.</summary>
        /// <param name="language">The language of the save message.</param>
        [TestCase("zh-CN")]
        [TestCase("zh-TW")]
        [TestCase("en-US")]
        [TestCase("ja-JP")]
        public void RecordSave_HasTranslatedStatusAndTimerGlyphs(string language)
        {
            var label = PrivateMember.GetField<TMP_Text>(_record, "_textDisplayer");
            Assert.That(label.transform.IsChildOf(_record.transform), Is.True);
            Assert.That(label.raycastTarget, Is.False);
            var document = AssetDatabase.LoadAssetAtPath<TextAsset>($"Assets/Resources/Langs/{language}.json");
            var translations = JObject.Parse(document.text)["Translations"]!;
            var timer = translations["MAJTEXT_SAVING_RECORDING"]?.Value<string>();
            Assert.That(timer, Is.Not.Null.And.Not.Empty);
            Assert.That(translations["MAJTEXT_RECORDING_SAVED"]?.Value<string>(), Is.Not.Null.And.Not.Empty);
            Assert.That(translations["MAJTEXT_RECORDING_SAVE_FAILED"]?.Value<string>(), Is.Not.Null.And.Not.Empty);
            foreach (var character in timer + " 0123456789s")
            {
                Assert.That(label.font.HasCharacter(character), Is.True, $"Missing recording timer glyph '{character}' in {language}");
            }
        }
    }
}
