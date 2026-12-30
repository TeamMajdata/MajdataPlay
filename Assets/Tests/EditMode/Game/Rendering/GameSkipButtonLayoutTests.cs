using System.Linq;
using MajdataPlay.Behaviours.UI;
using MajdataPlay.Scenes.Game;
using NUnit.Framework;
using TMPro;
using UnityEditor.SceneManagement;
using UnityEngine;

#nullable enable
namespace MajdataPlay.Tests.Game.Rendering
{
    /// <summary>Checks the end-of-track prompt against the actual gameplay HUD.</summary>
    public sealed class GameSkipButtonLayoutTests
    {
        /// <summary>Checks that even the enlarged skip button clears the secondary achievement text.</summary>
        [Test]
        public void SkipButton_StaysBelowSecondaryInfoWhenPressed()
        {
            var scene = EditorSceneManager.OpenPreviewScene("Assets/Scenes/Game.unity");
            try
            {
                var roots = scene.GetRootGameObjects();
                var manager = roots.SelectMany(root => root.GetComponentsInChildren<GamePlayManager>(true)).Single();
                var counter = roots.SelectMany(root => root.GetComponentsInChildren<ObjectCounter>(true)).Single();
                var button = PrivateMember.GetField<GameObject>(manager, "_skipBtn").GetComponent<RectTransform>();
                var info = PrivateMember.GetField<TextMeshProUGUI>(counter, "_secondaryInfoDisplayerText");

                // The large TMP layout rectangle includes empty space above and below the score.
                info.text = "100.0000%";
                info.ForceMeshUpdate();
                Assert.That(info.textBounds.size.y, Is.Positive);

                var animation = button.GetComponent<ButtonAnimation>();
                var pressedScale = PrivateMember.GetField<float>(animation, "_pressedScale");
                // Compare in main display units. The root canvas can have zero scale in a preview scene.
                var infoRect = info.rectTransform;
                Assert.That(button.parent, Is.SameAs(infoRect.parent));
                var buttonTop = button.localPosition.y + (button.rect.yMax * pressedScale);
                var infoBottom = infoRect.localPosition.y + (info.textBounds.min.y * infoRect.localScale.y);
                Assert.That(buttonTop, Is.LessThan(infoBottom),
                    "The skip button must leave the secondary score readable.");
            }
            finally
            {
                EditorSceneManager.ClosePreviewScene(scene);
            }
        }
    }
}
