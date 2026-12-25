using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace MajdataPlay
{
    public static class GameManager
    {
        public static int RenderingApplies;
        public static int SaveRequests;
        public static object LastSaveRequester;
        public static void ApplyRenderingSettings() => RenderingApplies++;
        public static void SetFrameRate(int fps) => UnityEngine.Application.targetFrameRate = fps;
        public static void RequestSave(object value) { SaveRequests++; LastSaveRequester = value; }
    }
}
