using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace MajdataPlay.Editor
{
    [AttributeUsage(AttributeTargets.Field | AttributeTargets.Property)] public sealed class ReadOnlyFieldAttribute : Attribute { }
}
