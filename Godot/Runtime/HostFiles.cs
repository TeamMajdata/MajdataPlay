#nullable enable
using Godot;
using System;
using FileSystem = MajdataPlay.IO.Storage.FileSystem;

namespace MajdataPlay.GodotPlayer
{
    /// <summary>Locates raw media and native libraries that the source loaders open outside the PCK.</summary>
    internal sealed class HostFiles
    {
        /// <summary>Gets the source-compatible read-only asset tree.</summary>
        internal string Assets { get; }

        /// <summary>Gets whether packaged streaming assets must pass through the mobile importer.</summary>
        internal bool UsesMobilePack { get; }

        /// <summary>Gets the native search root for BASS and its add-ons.</summary>
        internal string Bass { get; }

        /// <summary>Gets the search root for the original FFmpeg native providers.</summary>
        internal string FFmpeg { get; }

        /// <summary>Resolves a checkout, a mobile resource pack or a desktop player bundle.</summary>
        /// <param name="storage">The writable application data root.</param>
        /// <exception cref="InvalidOperationException">The deployment lacks its required source assets.</exception>
        internal HostFiles(string storage)
        {
            var executable = OS.GetExecutablePath().GetBaseDir();
            if (OS.HasFeature("editor"))
            {
                var original = FileSystem.Directory.Open(ProjectSettings.GlobalizePath("res://") + "../Assets").Location;
                UsesMobilePack = OS.HasEnvironment("MAJDATA_TEST_PROFILE") && Godot.FileAccess.FileExists("res://Majdata.mobile");
                Assets = UsesMobilePack ? MobileAssets.GetAssetsPath(storage) : original;
                Bass = original + "/Plugins/Un4seen.Bass";
                FFmpeg = original + "/Plugins/MajdataPlay/FFmpeg/Native";
            }
            else if (OS.GetName() is "Android" or "iOS")
            {
                UsesMobilePack = true;
                Assets = MobileAssets.GetAssetsPath(storage);
                Bass = string.Empty;
                FFmpeg = string.Empty;
            }
            else if (OperatingSystem.IsMacOS())
            {
                Assets = FileSystem.Directory.Open(executable + "/../Resources/Majdata/Assets").Location;
                Bass = FileSystem.Directory.Open(executable + "/../Frameworks").Location;
                FFmpeg = Bass;
            }
            else
            {
                Assets = executable + "/Majdata/Assets";
                Bass = Assets + "/Plugins/Un4seen.Bass";
                FFmpeg = Assets + "/Plugins/MajdataPlay/FFmpeg/Native";
            }
            // The mobile pack is installed behind the loading screen, which verifies every packaged file.
            if (!UsesMobilePack && !FileSystem.File.Open(Assets + "/Resources/Langs/en-US.json").Exists)
            {
                throw new InvalidOperationException("Missing Majdata assets. Use Tools/Godot/export_player.py to stage the original runtime data.");
            }
        }
    }
}
