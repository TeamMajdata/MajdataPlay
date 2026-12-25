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
    public static class ZString
    {
        public static Utf16PreparedFormat<T> PrepareUtf16<T>(string format) => new(format);
        public static Utf16PreparedFormat<T, U> PrepareUtf16<T, U>(string format) => new(format);
    }
}
