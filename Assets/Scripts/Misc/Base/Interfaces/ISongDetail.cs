using MajdataPlay.IO;
#if !GODOT
using UnityEngine;
#endif
using MajdataPlay.Net;
using MajSimai;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
#nullable enable
namespace MajdataPlay
{
    public interface ISongDetail
    {
        /// <summary>
        /// Gets the chart's identity. A local chart reads it from its directory's <c>.MajdataPlay/id</c> marker file, which is
        /// created lazily: until then the identity is derived from the chart's location, and code that stores the identity
        /// writes the marker so the stored reference survives renaming or moving the folder.
        /// </summary>
        string Id { get; }
        string Title { get; }
        string Artist { get; }
        string Description { get; }
        ReadOnlySpan<string> Designers { get; }
        ReadOnlySpan<string> Levels { get; }
        /// <summary>Gets the normalized inote SHA-256 hashes indexed by level; a missing or unknown level has no hash.</summary>
        ReadOnlySpan<string?> LevelHashes { get; }
        ReadOnlySpan<string> Tags { get; }
        ChartStorageLocation Location { get; }
        DateTime Timestamp { get; }
        string Hash { get; }
        bool IsOnline => Location == ChartStorageLocation.Online;

#if GODOT
        /// <summary>Gets the selected track in the mounted library.</summary>
        string TrackPath { get; }

        /// <summary>Gets the existing cover file available to the rendering backend.</summary>
        string CoverPath { get; }

        /// <summary>Gets the existing background video file.</summary>
        string VideoPath { get; }
#else
        bool IsVideoLoaded { get; }
        bool IsCoverLoaded { get; }
        bool IsCompressedCoverLoaded { get; }
#endif
        bool IsAudioTrackLoaded { get; }
        bool IsPreviewAudioTrackLoaded { get; }
        bool IsMaidataLoaded { get; }

#if !GODOT
        ValueTask PreloadAsync(INetProgress? progress = null, CancellationToken token = default);
        ValueTask<string> GetVideoPathAsync(INetProgress? progress = null, CancellationToken token = default);
        ValueTask<Sprite> GetCoverAsync(bool isCompressed, INetProgress? progress = null, CancellationToken token = default);
#endif
        ValueTask<AudioSampleWrap> GetAudioTrackAsync(INetProgress? progress = null, CancellationToken token = default);
        ValueTask<AudioSampleWrap> GetPreviewAudioTrackAsync(INetProgress? progress = null, CancellationToken token = default);
        ValueTask<SimaiFile> GetMaidataAsync(bool ignoreCache = false, INetProgress? progress = null, CancellationToken token = default);
    }
}
