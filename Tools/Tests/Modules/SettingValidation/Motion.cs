using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace LitMotion
{
    public sealed class Motion
    {
        public float From, To;
        public bool Active = true;
        public Action<float> Bind;
        public Action Complete;
    }
}
