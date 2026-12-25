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

public sealed class WarmupEnumerator : DefaultNumberEnumerator
{
    public static int Created, Initialized, Disposed;
    public WarmupEnumerator() => Created++;
    protected override void InitInternal()
    {
        Initialized++;
        if (GetCustomAttribute<DiscoveryProbeAttribute>() == null)
            throw new InvalidOperationException("Enumerator did not receive its cached option attributes.");
        base.InitInternal();
    }
    public override void Dispose() => Disposed++;
}
