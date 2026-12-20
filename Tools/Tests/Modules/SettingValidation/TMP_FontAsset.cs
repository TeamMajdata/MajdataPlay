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
    public sealed class TMP_FontAsset
    {
        public readonly Dictionary<uint, TMP_Character> characterLookupTable = new();
        public List<TMP_FontAsset> fallbackFontAssetTable = new();
        public AtlasPopulationMode atlasPopulationMode = AtlasPopulationMode.Dynamic;
        public bool getFontFeatures = true;
        public bool TryAddCharacters(uint[] values, out uint[] missing, bool includeFontFeatures)
        {
            foreach (var value in values) characterLookupTable[value] = new();
            missing = Array.Empty<uint>();
            return true;
        }
    }
}
