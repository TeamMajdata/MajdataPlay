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
    public static class MajInstances { public static IO.AudioManager AudioManager = new(); public static SceneSwitcher SceneSwitcher = new(); }
}
