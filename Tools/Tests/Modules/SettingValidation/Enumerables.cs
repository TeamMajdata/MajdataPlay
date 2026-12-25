using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace MajdataPlay.Collections
{
    public static class Enumerables
    {
        public static IEnumerable<(int, T)> WithIndex<T>(this IEnumerable<T> source) => source.Select((item, index) => (index, item));
        public static int FindIndex<T>(this T[] source, Predicate<T> predicate) => Array.FindIndex(source, predicate);
    }
}
