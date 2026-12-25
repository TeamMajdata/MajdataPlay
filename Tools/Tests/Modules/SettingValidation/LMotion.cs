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
    public static class LMotion
    {
        public static readonly List<Motion> Motions = new();
        public static MotionBuilder Create(float from, float to, float duration) => new(from, to);
        public static void Step(float fraction)
        {
            foreach (var motion in Motions.Where(x => x.Active).ToArray())
            {
                motion.Bind(motion.From + (motion.To - motion.From) * fraction);
                if (fraction >= 1) { motion.Active = false; motion.Complete?.Invoke(); }
            }
            Motions.RemoveAll(x => !x.Active);
        }
    }
}
