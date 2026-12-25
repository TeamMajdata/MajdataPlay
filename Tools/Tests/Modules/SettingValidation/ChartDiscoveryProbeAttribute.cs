using System;
using System.Globalization;
using System.Linq;
using System.Reflection;
using LitMotion;
using MajdataPlay;
using MajdataPlay.i18n;
using MajdataPlay.IO;
using MajdataPlay.Rendering;
using MajdataPlay.Scenes.Setting;
using MajdataPlay.Settings;
using MajdataPlay.Settings.OptionEnumerators;
using TMPro;
using UnityEngine;
using UObject = UnityEngine.Object;

[AttributeUsage(AttributeTargets.Property)]
public sealed class ChartDiscoveryProbeAttribute : Attribute
{
    public static int Created;
    public ChartDiscoveryProbeAttribute() => Created++;
}
