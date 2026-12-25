#nullable enable
using NUnit.Framework;
using System.Diagnostics;

namespace MajdataPlay.Tests.GodotValidation
{
    /// <summary>Checks the desktop settings that the source GameManager applies at startup.</summary>
    public class HostDisplayTests
    {
        /// <summary>Checks the priority classes of EnterTitle, EnterTestMode and EnterView.</summary>
        [Test]
        public void ProcessPriority_FollowsTheMode()
        {
            Assert.That(GameManager.GetProcessPriority(RunningMode.Play), Is.EqualTo(ProcessPriorityClass.AboveNormal));
            Assert.That(GameManager.GetProcessPriority(RunningMode.Test), Is.EqualTo(ProcessPriorityClass.AboveNormal));
            Assert.That(GameManager.GetProcessPriority(RunningMode.View), Is.EqualTo(ProcessPriorityClass.BelowNormal));
        }
    }
}
