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
    public static class Translations
    {
        static readonly Dictionary<string, Dictionary<string, string>> _renderingTranslations = new();
        // Keep old stub behavior for unrelated tests; rendering uses the four actual project tables.
        public static bool IsRenderingKey(string value) => value == "MAJSETTING_CATEGORY_Rendering" ||
            new[] { "RenderQuality", "AntiAliasing", "TextureQuality", "UIOutlineMode", "UIBackdropStyle", "RenderScale", "OutputMode", "CompatibilityMode", "SystemResolutionScaling", "FPSLimit", "VSync", "SystemScalingStatus", "DisplayBufferResolution", "SceneRenderResolution", "CurrentOutputPath", "SensorPosition", "SensorStyle", "SensorOpacity", "DisplaySensor", "TouchRadiusDisplay" }
                .Any(property => value == "MAJSETTING_PROPERTY_" + property || value.StartsWith("MAJSETTING_PROPERTY_" + property + "_", StringComparison.Ordinal));
        public static string LookupRendering(string value, global::MajdataPlay.i18n.Language language)
        {
            if (!_renderingTranslations.TryGetValue(language.Code, out var table))
            {
                using var json = JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Languages", language.Code + ".json")));
                table = new Dictionary<string, string>();
                foreach (var property in json.RootElement.GetProperty("Translations").EnumerateObject())
                {
                    if (IsRenderingKey(property.Name))
                    {
                        table[property.Name] = property.Value.GetString();
                    }
                }
                _renderingTranslations.Add(language.Code, table);
            }
            return table.TryGetValue(value, out var text) ? text : null;
        }
        public static string i18n(this string value) => IsRenderingKey(value)
            ? LookupRendering(value, global::MajdataPlay.i18n.Localization.Current) ?? value
            : $"{(global::MajdataPlay.i18n.Localization.Current)}:{value}";
        public static bool Tryi18n(this string value, out string text)
        {
            if (IsRenderingKey(value))
            {
                text = LookupRendering(value, global::MajdataPlay.i18n.Localization.Current);
                return text != null;
            }
            // Only bool values are translated so numeric assertions remain culture neutral.
            if (value.EndsWith("_True") || value.EndsWith("_False")) { text = value.i18n(); return true; }
            text = string.Empty;
            return false;
        }
    }
}
