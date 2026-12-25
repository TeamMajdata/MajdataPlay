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
    public static class MajEnv
    {
        public const float FRAME_LENGTH_SEC = 1f / 60;
        public static Settings.UserSetting UserSettings = new();
        public static Settings.SystemSetting SystemSettings = new();
        public static Settings.Runtime.RuntimeConfig RuntimeConfig = new();
        public static RunningMode Mode;
    }
}
