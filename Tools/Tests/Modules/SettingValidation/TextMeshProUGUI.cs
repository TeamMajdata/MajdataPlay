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
    public class TextMeshProUGUI : UnityEngine.Component
    {
        string _text = string.Empty;
        public static int TotalWrites;
        public int Writes;
        public string text { get => _text; set { _text = value; Writes++; TotalWrites++; } }
        public UnityEngine.Color color;
        public TMP_FontAsset font;
        public event Action<TMP_TextInfo> OnPreRenderText;

        /// <summary>Simulates TMP discovering a new renderer before drawing glyphs.</summary>
        public void RaisePreRenderText()
        {
            OnPreRenderText?.Invoke(new TMP_TextInfo());
        }
    }
}
