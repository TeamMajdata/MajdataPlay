using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace Cysharp.Text
{
    public readonly struct Utf16PreparedFormat<T, U>
    {
        readonly string _format;
        public Utf16PreparedFormat(string format) => _format = format;
        public string Format(T first, U second) => string.Format(_format, first, second);
    }
}
