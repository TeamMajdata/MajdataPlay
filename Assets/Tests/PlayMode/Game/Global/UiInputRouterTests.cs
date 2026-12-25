using System.Collections;
using MajdataPlay.IO;
using MajdataPlay.Tests.Game.Scenes.PlayMode.Support;
using NUnit.Framework;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

#nullable enable
namespace MajdataPlay.Tests.Game.Global.PlayMode
{
    /// <summary>Exercises scene root lifetimes against real Unity activation and frame publication.</summary>
    public class UiInputRouterTests : SceneTestBase
    {
        /// <summary>Checks duplicate, reentrant and stale deliveries, including a reset at the same timeline frame.</summary>
        [Test]
        public void Dispatch_AdmitsOnlyCurrentPublicationOncePerGeneration()
        {
            var root = AddInactive<TestUiInputRoot>();
            Activate(root);
            InputSimulator.Step();
            var first = InputManager.CurrentUiFrame;
            UiInputRouter.Dispatch(first);
            Assert.That(root.Deliveries, Is.EqualTo(1));
            InputManager.PublishCurrentUiInputFrame();
            UiInputRouter.Dispatch(InputManager.CurrentUiFrame);
            Assert.That(root.Deliveries, Is.EqualTo(1));
            InputManager.ResetUIInputForSceneChange();
            InputManager.PublishCurrentUiInputFrame();
            UiInputRouter.Dispatch(first);
            Assert.That(root.Deliveries, Is.EqualTo(1));
            UiInputRouter.Dispatch(InputManager.CurrentUiFrame);
            Assert.That(root.Deliveries, Is.EqualTo(2));
        }

        /// <summary>Checks replacement registration and late teardown of the previous manager.</summary>
        [Test]
        public void Registration_OnlyTheEnabledReplacementReceivesInput()
        {
            var first = AddInactive<TestUiInputRoot>();
            var second = AddInactive<TestUiInputRoot>();
            Activate(first);
            InputSimulator.Step();
            Activate(second);
            Assert.That(UiInputRouter.IsCurrentRoot(first), Is.False);
            Assert.That(UiInputRouter.IsCurrentRoot(second), Is.True);
            first.enabled = false;
            InputSimulator.Step();
            Assert.That(first.Deliveries, Is.EqualTo(1));
            Assert.That(first.Cancellations, Is.EqualTo(1));
            Assert.That(second.Deliveries, Is.EqualTo(1));
            second.enabled = false;
            InputSimulator.Step();
            Assert.That(second.Cancellations, Is.EqualTo(1));
            Assert.That(second.Deliveries, Is.EqualTo(1));
            second.enabled = true;
            InputSimulator.Step();
            Assert.That(second.Deliveries, Is.EqualTo(2));
            PrivateMember.SetStaticProperty(typeof(SceneSwitcher), nameof(SceneSwitcher.CurrentScene), MajScenes.Title);
            InputSimulator.Step();
            Assert.That(second.Deliveries, Is.EqualTo(2));
            Assert.That(second.Cancellations, Is.EqualTo(2));
        }

        /// <summary>Checks that an enabled manager in another loaded scene cannot receive input.</summary>
        /// <returns>The scene cleanup coroutine.</returns>
        [UnityTest]
        public IEnumerator Dispatch_IgnoresAnInactiveUnityScene()
        {
            var other = SceneManager.CreateScene("UiInputRouterTests.Additive");
            var root = AddInactive<TestUiInputRoot>();
            SceneManager.MoveGameObjectToScene(root.gameObject, other);
            Activate(root);
            InputSimulator.Step();
            var eligible = UiInputRouter.IsCurrentRoot(root);
            var deliveries = root.Deliveries;
            yield return SceneManager.UnloadSceneAsync(other);
            Assert.That(deliveries, Is.Zero);
            Assert.That(eligible, Is.False);
        }
    }
}
