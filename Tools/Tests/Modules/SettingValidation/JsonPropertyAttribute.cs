using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace Newtonsoft.Json
{
    /// <summary>Represents the JSON-name annotation; real JSON behavior is validated with Newtonsoft separately.</summary>
    [AttributeUsage(AttributeTargets.Property | AttributeTargets.Field)]
    public sealed class JsonPropertyAttribute : Attribute
    {
        /// <summary>Accepts the serialized property name used by the production model.</summary>
        /// <param name="name">The JSON property name.</param>
        public JsonPropertyAttribute(string name)
        {
        }
    }
}
