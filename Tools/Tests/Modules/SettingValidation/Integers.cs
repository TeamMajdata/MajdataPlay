using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace MajdataPlay.Numerics
{
    public static class Integers { public static int Clamp(this int x, int min, int max) => Math.Clamp(x, min, max); }
}
