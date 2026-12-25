using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace TMPro
{
    public static class TMP_Settings
    {
        public static int missingGlyphCharacter;
        public static bool getFontFeaturesAtRuntime = true;
        public static readonly List<TMP_FontAsset> fallbackFontAssets = new();
        public static TMP_FontAsset defaultFontAsset;
    }
}
