using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace MajdataPlay
{
    public sealed class SceneSwitcher
    {
        public readonly List<string> SwitchedScenes = new();
        public void SwitchScene(string scene, bool value = true) => SwitchedScenes.Add(scene);
        public void FadeOut() { }
    }
}
