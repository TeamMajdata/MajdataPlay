using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace UnityEngine
{
    public class MonoBehaviour : Component
    {
        /// <summary>Provides an uncancelled lifetime for this harness, which has no Unity player loop.</summary>
        public CancellationToken destroyCancellationToken => CancellationToken.None;
    }
}
