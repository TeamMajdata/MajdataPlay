using MajdataPlay.Runtime;
using System;
using System.Collections.Generic;
using System.Text;

#nullable enable
namespace MajdataPlay.Behaviours
{
    public sealed class CubismPlatformController : MajBehaviour
    {
        protected override void Awake()
        {
            base.Awake();
            var unsupportedAndroid = PlatformInfo.IsAndroid && PlatformInfo.Is32bitProcessor;
            var unsupportedWindows = !unsupportedAndroid && PlatformInfo.IsWindows && PlatformInfo.IsArm64Processor;
            if (unsupportedAndroid || unsupportedWindows || (PlatformInfo.IsLinux && !PlatformInfo.IsX64Processor))
            {
                gameObject.SetActive(false);
            }
        }
    }
}
