#nullable enable
using MajdataPlay.Tests;
using NUnit.Framework;
using System;

namespace MajdataPlay.Tests.GodotValidation
{
    /// <summary>Checks the Godot host's application events against the source GameManager.</summary>
    public class HostLifecycleTests
    {
        /// <summary>The static events replaced during a test.</summary>
        private static readonly string[] s_eventFields = { "OnAppQuit", "OnSave" };

        /// <summary>The handlers registered before the test.</summary>
        private readonly Delegate?[] _savedHandlers = new Delegate?[s_eventFields.Length];

        /// <summary>Detaches the handlers of the running host.</summary>
        [SetUp]
        public void SetUp()
        {
            for (var i = 0; i < s_eventFields.Length; i++)
            {
                _savedHandlers[i] = PrivateMember.GetStaticField<Delegate?>(typeof(GameManager), s_eventFields[i]);
                PrivateMember.SetStaticField(typeof(GameManager), s_eventFields[i], null);
            }
        }

        /// <summary>Restores the handlers of the running host.</summary>
        [TearDown]
        public void TearDown()
        {
            for (var i = 0; i < s_eventFields.Length; i++)
            {
                PrivateMember.SetStaticField(typeof(GameManager), s_eventFields[i], _savedHandlers[i]);
            }
        }

        /// <summary>Checks that a failing quit handler cannot stop shutdown and that no handler survives it.</summary>
        [Test]
        public void PublishQuit_ContainsFailuresAndClearsEvents()
        {
            var quits = 0;
            GameManager.OnSave += static (_, _) => { };
            GameManager.OnAppQuit += (_, _) => quits++;
            GameManager.OnAppQuit += static (_, _) => throw new InvalidOperationException("quit failed");

            Assert.DoesNotThrow(GameManager.PublishQuit);
            Assert.DoesNotThrow(GameManager.PublishQuit);

            Assert.That(quits, Is.EqualTo(1));
            Assert.That(PrivateMember.GetStaticField<Delegate?>(typeof(GameManager), "OnAppQuit"), Is.Null);
            Assert.That(PrivateMember.GetStaticField<Delegate?>(typeof(GameManager), "OnSave"), Is.Null);
        }
    }
}
