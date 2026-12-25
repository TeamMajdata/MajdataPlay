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
    /// <summary>Does not select a chart while validating standalone settings menus.</summary>
    internal static class SongStorage
    {
        /// <summary>Returns no selected chart; chart storage is outside this fixture.</summary>
        internal static object FindSelectedSong()
        {
            return null;
        }
    }
}
