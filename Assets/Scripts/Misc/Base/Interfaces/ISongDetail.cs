using Cysharp.Threading.Tasks;
using MajdataPlay.IO;
using MajdataPlay.Net;
using MajSimai;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;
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
        /// <summary>Gets the names of the credited coauthors, which are searchable but not displayed; empty for a chart without credits.</summary>
        ReadOnlySpan<string> CoauthorNames => ReadOnlySpan<string>.Empty;
        ReadOnlySpan<string> Levels { get; }
        /// <summary>Gets the normalized inote SHA-256 hashes indexed by level; a missing or unknown level has no hash.</summary>
        ReadOnlySpan<string?> LevelHashes { get; }
        ReadOnlySpan<string> Tags { get; }
        ChartStorageLocation Location { get; }
        DateTime Timestamp { get; }
        string Hash { get; }
        bool IsOnline => Location == ChartStorageLocation.Online;

        bool IsVideoLoaded { get; }
        bool IsCoverLoaded { get; }
        bool IsCompressedCoverLoaded { get; }
        bool IsAudioTrackLoaded { get; }
        bool IsPreviewAudioTrackLoaded { get; }
        bool IsMaidataLoaded { get; }

        ValueTask PreloadAsync(INetProgress? progress = null, CancellationToken token = default);
        ValueTask<string> GetVideoPathAsync(INetProgress? progress = null, CancellationToken token = default);
        ValueTask<Sprite> GetCoverAsync(bool isCompressed, INetProgress? progress = null, CancellationToken token = default);
        ValueTask<AudioSampleWrap> GetAudioTrackAsync(INetProgress? progress = null, CancellationToken token = default);
        ValueTask<AudioSampleWrap> GetPreviewAudioTrackAsync(INetProgress? progress = null, CancellationToken token = default);
        ValueTask<SimaiFile> GetMaidataAsync(bool ignoreCache = false, INetProgress? progress = null, CancellationToken token = default);
    }
}
