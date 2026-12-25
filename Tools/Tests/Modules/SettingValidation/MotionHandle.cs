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
    public readonly struct MotionHandle
    {
        readonly Motion _motion;
        public MotionHandle(Motion motion) => _motion = motion;
        public bool TryCancel() { if (_motion == null) return false; var active = _motion.Active; _motion.Active = false; return active; }
    }
}
