using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace MajdataPlay.Recording
{
    /// <summary>Isolates settings-menu close callbacks from the recording backend.</summary>
    internal static class Recorder
    {
        /// <summary>Accepts the production settings-change notification without starting a recorder.</summary>
        internal static void OnSettingsChanged()
        {
        }
    }
}
