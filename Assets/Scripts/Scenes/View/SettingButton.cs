using MajdataPlay.Utils;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

#nullable enable
namespace MajdataPlay.Scenes.View
{
#if GODOT
    /// <summary>Forwards the editor settings button to the original navigation command.</summary>
    internal sealed class SettingButton
#else
    internal class SettingButton: MajComponent
#endif
    {
        public void OnClick()
        {
            MajInstances.SceneSwitcher.SwitchScene("Setting", false);
        }
    }
}
