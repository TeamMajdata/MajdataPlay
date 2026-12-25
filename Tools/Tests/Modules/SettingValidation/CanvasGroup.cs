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
    /// <summary>Stores arrow opacity without modelling Unity Canvas composition.</summary>
    public class CanvasGroup : Component
    {
        /// <summary>Gets or sets the opacity supplied by production navigation callbacks.</summary>
        public float alpha { get; set; } = 1f;
    }
}
