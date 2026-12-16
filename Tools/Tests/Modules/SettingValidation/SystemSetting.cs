using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace MajdataPlay.Settings
{
    public class SystemSetting { public CommonOptions Common { get; } = new(); public RenderingOptions Rendering { get; } = new(); [HideInSettingUI] public AudioOptions Audio { get; } = new(); public DebugOptions Debug { get; } = new(); }
}
