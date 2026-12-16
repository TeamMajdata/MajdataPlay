using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace MajdataPlay.i18n
{
    public sealed class Language
    {
        readonly string _name;
        public readonly string Code;
        Language(string name, string code) { _name = name; Code = code; }
        public static readonly Language English = new("English", "en-US"), Chinese = new("Chinese", "zh-CN"),
            TraditionalChinese = new("TraditionalChinese", "zh-TW"), Japanese = new("Japanese", "ja-JP");
        public static readonly Language[] All = { English, Chinese, TraditionalChinese, Japanese };
        public override string ToString() => _name;
    }
}
