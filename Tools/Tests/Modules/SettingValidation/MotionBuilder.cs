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
    public sealed class MotionBuilder
    {
        readonly Motion _motion;
        public MotionBuilder(float from, float to) => _motion = new Motion { From = from, To = to };
        public MotionBuilder WithScheduler(object scheduler) => this;
        public MotionBuilder WithEase(Ease ease) => this;
        public MotionBuilder WithOnComplete(Action action) { _motion.Complete = action; return this; }
        public MotionHandle Bind(Action<float> callback) { _motion.Bind = callback; LMotion.Motions.Add(_motion); return new(_motion); }
        public MotionHandle Bind<T>(T state, Action<float, T> callback) where T : class => Bind(value => callback(value, state));
    }
}
