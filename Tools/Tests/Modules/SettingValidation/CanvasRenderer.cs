using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace UnityEngine
{
    public class CanvasRenderer : Component
    {
        Color _color = Color.white;
        public void SetColor(Color value) => _color = value;
        public Color GetColor() => _color;
    }
}
