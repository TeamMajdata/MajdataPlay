# MajdataNet.Client

A standalone .NET Standard 2.1 client for all 129 current MajdataNET HTTP operations. It exposes the original 31 operations used by MajdataPlay and 98 more. The SDK uses `HttpClient`, `CancellationToken` and System.Text.Json source generation in metadata mode. It has no Unity or backend project references.

## Getting started

Build and test from this repository with the .NET 10 SDK.

```sh
dotnet restore MajdataNet.Client.slnx
dotnet test MajdataNet.Client.slnx -c Release
dotnet pack src/MajdataNet.Client/MajdataNet.Client.csproj -c Release --no-build -o artifacts
```

Install the locally built `TeamMajdata.MajdataNet.Client` package in a consumer, adding the absolute path of `artifacts` as a local NuGet source alongside nuget.org. Use the standard public NuGet feed for System.Text.Json and its dependencies. Alternatively, reference the SDK project directly.

The API root includes the complete directory up to and including `api/`. A missing trailing slash is normalized. The client preserves path prefixes such as `/api3/`. Use one long-lived client per independent session.

```csharp
using MajdataNet.Client;
using MajdataNet.Client.Models;
using System;
using System.Threading;

#nullable enable

using var client = new MajdataNetClient(new Uri("https://majdata.net/api3/api/"));
using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
var page = await client.Charts.ListAsync(new ChartListQuery { Page = 0 }, timeout.Token);
if (page.TryGetValue(out var charts))
{
    foreach (var chart in charts)
    {
        Console.WriteLine(chart.Title);
    }
}
else
{
    Console.WriteLine($"{page.StatusCode} {page.Error?.Kind} {page.Error?.Code}");
}
```

## Session and lifetime

The default session has a private cookie container. The handler stores and refreshes both account and cabinet cookies. Disposing the SDK releases its private HTTP clients without sending a logout request. Call `Account.LogoutAsync` to log out of the current account.

Hosts can pass `httpClient`, `backgroundHttpClient` and `downloadHttpClient` to the constructor. The SDK leaves those clients open. Share a cookie container between foreground and background clients for one account. Recommendation calls use the background channel if supplied. A dedicated anonymous download client must have no session cookies or default authorization headers. Disable automatic redirects on injected handlers if the SDK should follow file redirects and preserve the original digest.

`LoginRequest` takes the exact credential string expected by the account service, including any transformation already performed by the host. No plaintext conversion is performed. Optional email verification fields and remember-me are supported. A 403 with `ApiReturnCode.AlreadyLoggedIn` refers to the existing session. Confirm the identity through `GetProfileAsync` before using it. The service restricts cabinet registration by the host's User-Agent and may vary favorite collections by client. Configure the real product identity on the supplied HTTP clients.

For QR sign-in, register the cabinet, call `RequestAuthorizationAsync` and display its `Location`. Pass the unescaped `RequestId` to `CheckAuthorizationAsync`. HTTP 202 gives a successful value with `IsPending` set. HTTP 200 consumes the grant. A caller controls the polling interval, cancellation and revocation. Do not log login forms, cookies, authorization URLs or grants.

## Response and retry semantics

- `ApiResult<T>.TryGetValue` returns a decoded value only on success. Empty arrays are valid successes. Bodyless operations return `ApiResult`. Inspect `StatusCode`, `Location`, `RetryAfter` and `Error` as needed.
- Business codes use `ApiReturnCode` independently of the HTTP status. The SDK reads JSON integers and quoted decimal codes. `ApiStatus.Code` and `ApiError.Code` are nullable. `CollectionUpdateResult.Code` is non-nullable. Compare a returned code with `ApiReturnCode.Success` or a specific failure such as `ApiReturnCode.PermissionDenied`. Zero and unrecognized numeric values are preserved.
- `ApiError.Kind` classifies the failure. An absent or invalid error code yields `null`. HTTP failures can also carry a plain string or ASP.NET field errors in `ValidationErrors`.
- Invalid arguments throw locally. Caller cancellation propagates as `OperationCanceledException`. Timeouts, transport errors and invalid response formats have distinct error kinds. Losing the response to a write can set `OutcomeUnknown`. Cancellation cannot undo a request that reached the server.
- The SDK does not replay failed operations. A score submission can update history and play counters. Submit a level score with `Scores.SubmitAsync` or `Scores.SubmitWithResultAsync` using the 64-character lowercase level hash. A compatibility client can inspect `ScoresApi.IsLevelRouteUnsupported` and explicitly choose `SubmitLegacyAsync` with the chart hash and difficulty index. HTTP 404 with business code 40400 or legacy code 13 indicates a business rejection. Keep that error and do not submit again.
- `Charts.GetInfosAsync` deduplicates IDs before batching, limits concurrency and returns found entries in first-request order. The defaults are 500 IDs and four concurrent requests, configurable through `ChartBatchOptions`. A failed batch fails the aggregate. An empty input completes without HTTP and has a null status.
- Changes are queried in UTC at millisecond precision over `[from, to)`. An incomplete window needs a full refresh. Save the returned `To` only after applying a successful update. In resource changes, an absent key is unchanged and a null value removes the resource.
- Settings are raw JSON text up to 1 MiB. Pass the original document directly. The response to a save contains its Base64 representation. Feed pages start at zero and comment pages at one. The default recommendation source is `play-feed`.

## Working with the extended API

### Sessions and account changes

Use `Account.GetSessionAsync` for the active session's permission mask and effective groups. `Account.GetSessionsAsync` lists the sessions that the account can manage. Pass the chosen session's `Id` to `Account.LogoutAsync(sessionId, cancellationToken)` for remote logout. `RegistrationRequest`, `PasswordResetRequest` and the administrator account models take the same prepared credential format as login. Registration returns a profile and requires a separate login.

`Account.RequestEmailChallengeAsync` and `Account.RequestPasswordResetAsync` return the challenge key as a string. Supply that key with the emailed code to the matching flow. The SDK never persists verification tokens. Keep credentials, challenges, tickets and private message bodies out of logs.

### Collections, scores and recommendations

Pass raw identifiers and hashes. The SDK escapes path segments and query values once, including slashes in Base64 hashes. Collection and score-total pages start at zero. Comment pages start at one. Message pages use the last received message ID as an exclusive `before` cursor. The default recommendation source is `PlayFeed`. Use `GetFeedForUserAsync` to have the server check that the supplied account ID matches the session.

`Collections.GetHashesAsync` exposes the playable hashes as `SongHashes`. `Collections.GetSongsAsync` provides ordered chart IDs for batch metadata lookup. `CollectionUpdate.Items` replaces the full list when supplied. A null value leaves it unchanged and an empty array clears it. Tag replacements and patches have separate methods for uploader and community tags.

```csharp
var result = await client.Collections.GetSongsAsync(collectionId, cancellationToken);
if (result.TryGetValue(out var collection))
{
    var details = await client.Charts.GetInfosAsync(collection.Items, cancellationToken);
    if (details.TryGetValue(out var songs))
    {
        Console.WriteLine(songs.Length);
    }
}
```

For both score submission methods, set the `User-Agent` header on the supplied `HttpClient`. The service ignores `userAgent` in the JSON body. `RecentPlay.UserAgent` identifies the client used for that play. `AccountScore.UserAgent` (including entries in `PlayerRating.Best`) and `LeaderboardEntry.UserAgent` refer to the last play that set or improved any personal best, which may predate `Timestamp`. All three properties accept a missing or null `userAgent` and return `null` in either case.

`AccountScore` and `LeaderboardEntry` expose the stable best-score `Id` and an ordered `Modifications` log. Each entry identifies the source play and contains a bitwise `ScoreModificationType` value describing the fields it established or improved. `RecentPlay.Id` identifies one individual play. These identifiers and logs default to empty values when an older server omits them.

`ScoreRequest` and `LegacyScoreRequest` accept optional `Detail` and `JudgeStyle` independently. Leave either property null to omit it. The SDK sends `judge_style` as a number matching MajdataPlay's setting. `Default` sends 0, `Maji` 1, `Gachi` 2 and `Gori` 3. `Scores.GetDetailsAsync` returns these fields for the individual play when reported. Both are null for best scores and older responses.

`JudgeDetail` groups counts under `Tap`, `Hold` (including TOUCH HOLD), `Slide`, `Break` and `Touch`. Each `JudgeInfo` starts with 15 zero counts. `Perfect` counts critical perfects. `Miss` and `TooFast` are separate. JSON keys use camel case, for example `detail.tap.lateGreat3rd`. The SDK rejects negative counts, null groups and unknown styles before sending.

```csharp
var score = new ScoreRequest
{
    ChartId = chartId,
    Acc = new Accuracy { Dx = 100.8, Classic = 100.8 },
    DxScore = 1132,
    ComboState = ComboState.FC,
    JudgeStyle = JudgeStyle.Gachi,
    Detail = new JudgeDetail
    {
        Tap = new JudgeInfo { Perfect = 247, LateGood = 2, FastGreat = 1 },
        Hold = new JudgeInfo { Perfect = 40 },
        Slide = new JudgeInfo { Perfect = 30 },
        Break = new JudgeInfo { Perfect = 30 },
        Touch = new JudgeInfo { Perfect = 30 }
    }
};
var submission = await client.Scores.SubmitWithResultAsync(levelHash, score, cancellationToken);
if (submission.TryGetValue(out var ids))
{
    var lookup = await client.Scores.GetDetailsAsync(ids.PlayRecordId, cancellationToken);
    if (lookup.TryGetValue(out var play) && play.Detail is { } detail)
    {
        Console.WriteLine(detail.Tap.LateGood);
    }
}
```

Both score requests accept an optional `PlaybackRecord` serialized as `playback_record`. Leave it null to submit a score without a recording. The recording uses `version: 1` once for the entire play. All times and offsets are single-precision seconds with an absolute limit of 86,400. A complete score request can occupy up to 32 MiB.

- `settings` contains the effective audio offset excluding the chart's own first offset, the display offset, the judgment offset already including the display correction, and the touch panel offset. It also records timestamp judging, judgment mode, mirror, rotation, slide skipping, slide grade subdivision and button ring mapping. Randomized plays include `random_maps` with up to 16,384 placement changes starting at timing point zero. Each map permutes the 33 sensor IDs within their own rings. The optional `continuous_slide_path` flag is sent only when enabled.
- The loader can change which same-frame click is consumed first. `settings.spawn_leads` stores the effective leads in seconds once per distinct nonzero chart `hs`, with `ring_sec`, `touch_sec` and `slide_sec` only for the categories present. Zero HS and zero touch lead mean immediate admission. The slide fade-in lead also requires a ring lead. Omitted timing data uses the standard game settings. `pool_capacities` overrides the tap, hold, touch and touch hold limits of 96, 96, 64 and 64. `unfold_slides` is present when folding was disabled.
- `frames` contains 1 to 262,144 updates, including idle frames. Each has a nondecreasing music clock `time` and an independent nonnegative hold clock `delta`. Negative lead-in times and repeated music times are valid.
- `records` contains up to 131,072 inputs, ordered by zero-based `frame_index`. A play with no inputs uses an empty array. Physical `input_id` values are 0–32 for sensors and 128–135 for buttons. A `state` of 0 releases the input, 1 clicks it and 2 marks it held without a click. A mapped click can have a `press_time` even when timestamp judging is disabled. Keep the original order within a frame, including repeated clicks and releases.

```csharp
score.PlaybackRecord = new PlaybackRecord
{
    Settings = new PlaybackSettings { AudioOffsetSec = 0.017828422f },
    Frames = new[]
    {
        new PlaybackFrame { Time = -0.01f, Delta = 0.016f },
        new PlaybackFrame { Time = 0.009f, Delta = 0.017f }
    },
    Records = new[]
    {
        new PlaybackInput { FrameIndex = 0, InputId = 5, State = 1, PressTime = -0.012f },
        new PlaybackInput { FrameIndex = 1, InputId = 5, State = 0 }
    }
};
await client.Scores.SubmitAsync(levelHash, score, cancellationToken);
```

`Scores.SubmitWithResultAsync` returns a `ScoreSubmissionResult` with the stable best-score `Id` and the individual `PlayRecordId`. The JSON field `play_record_id` maps to `PlayRecordId` on `ScoreSubmissionResult`, `ScoreModification` and `PlayRecord`. The existing `SubmitAsync` keeps its no-value signature and discards those identifiers. The compatibility `SubmitLegacyAsync` still returns an empty response.

`Scores.GetDetailsAsync` reads a best score or an individual play by its 24-character hexadecimal document identifier. Use the identifiers exposed by score lists, recent plays or a result-returning submission. A best score has a `Modifications` array, which can be empty. An individual play uses its own `Id` and leaves `Modifications` null. The lookup still works after the chart is deleted and never returns the raw IO recording.

**Migrating from 1.0.3** — Replace `RecentPlay.PlayRecordId` with `RecentPlay.Id` and use `ScoreDetails.Id` for an individual play. To distinguish a best score from a play, check whether `ScoreDetails.Modifications` is non-null. `ScoreSubmissionResult.PlayRecordId` and `ScoreModification.PlayRecordId` continue to identify the individual play.

`Scores.GetRecordAsync` takes an individual score ID and returns a `PlayRecord` with the matching `PlayRecordId` and a validated `PlaybackRecord`. Pass a recent play's `Id`, a submission's `PlayRecordId` or the `PlayRecordId` of a chosen best-score modification. A best-score ID or a play without a recording returns HTTP 404. The SDK makes one read and never selects another play.

Check `RecentPlay.HasRecord` or `ScoreModification.HasRecord` before offering a replay. Both default to false when an older server omits the flag. `ScoreDetails.HasRecord` is nullable. It is true or false for a current individual play and null for a best score or an older response without the flag. Availability is checked at query time, so handle a later 404 even when the flag was true.

```csharp
var result = await client.Scores.GetDetailsAsync(bestScoreId, cancellationToken);
if (result.TryGetValue(out var best) && best.Modifications is { } changes)
{
    foreach (var change in changes)
    {
        if (change.HasRecord)
        {
            var replay = await client.Scores.GetRecordAsync(change.PlayRecordId, cancellationToken);
            if (replay.TryGetValue(out var play))
            {
                var recording = play.PlaybackRecord;
                Console.WriteLine($"{recording.Frames.Length} frames, {recording.Records.Length} inputs");
            }
            break;
        }
    }
}
```

The response contains `play_record_id` and the same `playback_record` object used for submission. The SDK rejects unsupported versions, unknown fields within the recording, invalid clocks, out-of-order frame references and malformed placement maps. An invalid response yields `ApiErrorKind.InvalidResponse`. A malformed recording supplied for submission throws `ArgumentException` before the request is sent.

`Statistics.GetRatingAsync` reads the detailed score objects in `Best`, including `ChartLevel`, `Acc` and `ChartInfo`. `Charts.GetRadarAsync` preserves the feature order and nullable feature values. Period rankings use an inclusive time range. The period and multi-chart summary POST requests are read-only.

### Transfers and coauthors

Read `ChartTransfers.GetAsync` or `Coauthors.ListAsync` as the uploader. Pass the returned `CsrfToken` to the corresponding write method on the same client. The SDK sends `RequestVerificationToken` only on that request and the session handler retains the paired cookie. A newly created invitation returns 201. A matching pending invitation may return 200 with the same event ID.

Recipients first call `GetPreviewAsync` using their own session. After an explicit decision, create `new InvitationDecision(ticket, accept)` from the email link fragment and the user’s choice. Pass that decision and the preview’s `CsrfToken` as separate arguments to `DecideAsync`. The ticket is sent in JSON. Removing a coauthor also requires the expected `CoauthorStatus`. Preserve the status to detect a concurrent change.

### Events, administration and messages

`Events` lists public events and uploads banners. Direct publication, replacement and deletion require administrator rights. Organizers use `EventApplications` for their own proposals. `Admin.Applications` lists and reviews submissions across accounts. Submit a kind and an `EventDraft` with its ID for a new proposal. Supply the complete draft on replacement, where the unchanged ID can be omitted. Event and ban timestamps are written in UTC with millisecond precision.

`Messages` lists the inbox, sends private messages and marks individual messages as read. `Admin.Groups`, `Admin.Users` and `Admin.Messages` use the same session and require the server's administrator permission. Listing messages leaves their read state unchanged.

## Files

The seven `Files.Get*Uri` helpers construct addresses without sending requests. The `Open*Async` methods stream the final response and support server redirects. Chart resource methods accept a byte range. A resume caller should check for HTTP 206 and examine `ContentRange` before appending data. The service's `hash` response header is SHA-256 in Base64. The chart resource metadata uses hexadecimal digests. The caller owns file verification, caching and persistence.

```csharp
var result = await client.Files.OpenTrackAsync(chartId, cancellationToken: cancellationToken);
if (result.TryGetValue(out var download))
{
    using (download)
    {
        await download.Content.CopyToAsync(destination, cancellationToken);
    }
}
```

For uploads, create an `UploadFile` with a wire filename, readable stream and optional media type. The SDK reads from the current position. Keep each stream open until completion, then dispose it in the caller. `ChartUpload` expects `maidata.txt`, `bg.jpg` or `bg.png`, `track.mp3` and optionally `bg.mp4` or `pv.mp4`. Every chart file is sent under `formfiles`. A successful upload returns the service acknowledgement. Use `Charts.GetHashStatusAsync` to find the chart by hash. For avatars use `ProfileUpdate.Avatar`. For banners pass the complete `EventImage.ImageKey` to `Files.OpenEventImageAsync`.

## Operation map

Each row below represents one HTTP verb and route template, relative to the configured API root. Overloads share a row. Request and response models are in `MajdataNet.Client.Models`. This list follows the service’s 129 current endpoints, excluding seven deprecated aliases and fourteen retired operations.

### Account, session and server

| HTTP method and path | Client member |
| --- | --- |
| `GET info` | `Server.GetInfoAsync` |
| `GET Ping` | `Server.PingAsync` |
| `POST account/Login` | `Account.LoginAsync` |
| `GET account/profile` | `Account.GetProfileAsync` |
| `GET account/scores` | `Account.GetScoresAsync` |
| `GET account/favorite/collection/list` | `Account.GetFavoritesAsync` |
| `POST account/logout` | `Account.LogoutAsync` |
| `GET account/recent` | `Account.GetRecentAsync` |
| `GET account/session` | `Account.GetSessionAsync` |
| `GET account/sessions` | `Account.GetSessionsAsync` |
| `POST account/password-reset/request` | `Account.RequestPasswordResetAsync` |
| `POST account/password-reset/confirm` | `Account.ConfirmPasswordResetAsync` |
| `POST account/profile` | `Account.UpdateProfileAsync` |
| `POST account/register` | `Account.RegisterAsync` |
| `POST account/favorite/collection/diff` | `Account.AddFavoritesAsync` |
| `DELETE account/favorite/collection/diff` | `Account.RemoveFavoritesAsync` |
| `POST challenge/email` | `Account.RequestEmailChallengeAsync` |
| `GET account/gamesetting` | `Settings.GetRawAsync` |
| `POST account/gamesetting` | `Settings.SaveRawAsync` |
| `POST machine/register` | `Machine.RegisterAsync` |
| `GET machine/info` | `Machine.GetInfoAsync` |
| `POST machine/auth/request` | `Machine.RequestAuthorizationAsync` |
| `GET machine/auth/check` | `Machine.CheckAuthorizationAsync` |
| `POST machine/auth/revoke` | `Machine.RevokeAuthorizationAsync` |
| `POST machine/unregister` | `Machine.UnregisterAsync` |
| `GET machine/auth/info` | `Machine.GetAuthorizationInfoAsync` |
| `POST machine/auth/permit` | `Machine.PermitAuthorizationAsync` |

### Collections and chart management

| HTTP method and path | Client member |
| --- | --- |
| `GET collection/{collectionId}/hashlist` | `Collections.GetHashesAsync` |
| `GET collection/{collectionId}/songlist` | `Collections.GetSongsAsync` |
| `GET collection/list` | `Collections.ListAsync` |
| `POST collection/create` | `Collections.CreateAsync` |
| `POST collection/{collectionId}/destroy` | `Collections.DeleteAsync` |
| `PUT collection/{collectionId}/modify` | `Collections.UpdateAsync` |
| `GET maichart/list` | `Charts.ListAsync` |
| `GET maichart/changes` | `Charts.GetChangesAsync` |
| `POST maichart/info` | `Charts.GetInfosAsync` |
| `GET maichart/{chartId}/info` | `Charts.GetInfoAsync` |
| `GET maichart/hash-status` | `Charts.GetHashStatusAsync` |
| `GET maichart/{chartId}/radar` | `Charts.GetRadarAsync` |
| `GET maichart/{chartId}/summary` | `Charts.GetSummaryAsync` |
| `POST maichart/delete` | `Charts.DeleteAsync` |
| `POST maichart/upload` | `Charts.UploadAsync` |
| `PUT maichart/{chartId}/tags` | `Charts.ReplaceTagsAsync` |
| `PATCH maichart/{chartId}/tags` | `Charts.PatchTagsAsync` |
| `PUT maichart/{chartId}/publictags` | `Charts.ReplacePublicTagsAsync` |
| `PATCH maichart/{chartId}/publictags` | `Charts.PatchPublicTagsAsync` |

### Invitations and credits

| HTTP method and path | Client member |
| --- | --- |
| `GET maichart/{chartId}/transfer` | `ChartTransfers.GetAsync` |
| `POST maichart/{chartId}/transfer` | `ChartTransfers.OfferAsync` |
| `GET maichart/{chartId}/transfer/search` | `ChartTransfers.SearchAsync` |
| `GET maichart/{chartId}/transfer/{eventId}` | `ChartTransfers.GetPreviewAsync` |
| `POST maichart/{chartId}/transfer/{eventId}/decision` | `ChartTransfers.DecideAsync` |
| `POST maichart/{chartId}/transfer/{eventId}/resend` | `ChartTransfers.ResendAsync` |
| `DELETE maichart/{chartId}/transfer/{eventId}` | `ChartTransfers.WithdrawAsync` |
| `GET maichart/{chartId}/coauthors` | `Coauthors.ListAsync` |
| `POST maichart/{chartId}/coauthors` | `Coauthors.InviteAsync` |
| `GET maichart/{chartId}/coauthors/search` | `Coauthors.SearchAsync` |
| `GET maichart/{chartId}/coauthors/{eventId}` | `Coauthors.GetPreviewAsync` |
| `POST maichart/{chartId}/coauthors/{eventId}/decision` | `Coauthors.DecideAsync` |
| `POST maichart/{chartId}/coauthors/{eventId}/resend` | `Coauthors.ResendAsync` |
| `DELETE maichart/{chartId}/coauthors/{eventId}` | `Coauthors.RemoveAsync` |

### Votes and discussions

| HTTP method and path | Client member |
| --- | --- |
| `GET maichart/{chartId}/interactsum` | `Interactions.GetSummaryAsync` |
| `PUT maichart/{chartId}/vote` | `Interactions.SetVoteAsync` |
| `GET maichart/{chartId}/comments` | `Interactions.GetCommentsAsync` |
| `POST maichart/{chartId}/comments` | `Interactions.PostCommentAsync` |
| `GET maichart/{chartId}/interact` | `Interactions.GetLegacyAsync` |
| `POST maichart/{chartId}/interact` | `Interactions.PostLegacyAsync` |
| `DELETE maichart/{chartId}/interact` | `Interactions.DeleteLegacyAsync` |
| `POST maichart/interactsum` | `Interactions.GetSummariesAsync` |
| `GET comment/{commentId}` | `Comments.GetThreadAsync` |
| `PATCH comment/{commentId}` | `Comments.EditAsync` |
| `DELETE comment/{commentId}` | `Comments.DeleteAsync` |
| `PUT comment/{commentId}/vote` | `Comments.SetVoteAsync` |
| `GET account/comments` | `Comments.ListByUserAsync` |

### Scores and recommendations

| HTTP method and path | Client member |
| --- | --- |
| `GET maiscore/leaderboard/chart/by-id/{chartId}` | `Scores.GetLeaderboardAsync` |
| `POST maiscore/level/{levelHash}` | `Scores.SubmitWithResultAsync`, `Scores.SubmitAsync` |
| `GET maiscore/by-id/{scoreId}` | `Scores.GetDetailsAsync` |
| `GET maiscore/{scoreId}/record` | `Scores.GetRecordAsync` |
| `POST maichart/{chartId}/score` | `Scores.SubmitLegacyAsync` |
| `GET maiscore/leaderboard/chart/by-level/{levelHash}` | `Scores.GetLevelLeaderboardAsync` |
| `POST maiscore/leaderboard/period` | `Scores.GetPeriodLeaderboardAsync` |
| `GET maiscore/sum/chart/by-author/{username}` | `Statistics.GetAuthorTotalsAsync` |
| `GET maiscore/rating/by-username/{username}` | `Statistics.GetRatingAsync` |
| `GET maiscore/sum/all` | `Statistics.GetTotalsAsync` |
| `GET maiscore/sum/chart/by-hash/{hash}` | `Statistics.GetChartTotalsByHashAsync` |
| `GET maiscore/sum/chart/by-id/{chartId}` | `Statistics.GetChartTotalsAsync` |
| `GET maiscore/sum/chart/by-uploader/{uploader}` | `Statistics.GetUploaderTotalsAsync` |
| `GET maiscore/sum/user/by-id/{userId}` | `Statistics.GetPlayerTotalAsync` |
| `GET maiscore/sum/user/by-username/{username}` | `Statistics.GetPlayerTotalByUsernameAsync` |
| `GET maiscore/history/heatmap` | `Statistics.GetHeatmapAsync` |
| `GET recommend/feed` | `Recommendations.GetFeedAsync` |
| `POST recommend/impressions` | `Recommendations.ReportImpressionsAsync` |
| `GET recommend/song` | `Recommendations.GetRelatedAsync` |

### Streaming resources

| HTTP method and path | Client member |
| --- | --- |
| `GET avatar/{avatarId}` | `Files.OpenAvatarAsync` |
| `GET maichart/{chartId}/chart` | `Files.OpenChartAsync` |
| `GET maichart/{chartId}/track` | `Files.OpenTrackAsync` |
| `GET maichart/{chartId}/image` | `Files.OpenImageAsync` |
| `GET maichart/{chartId}/video` | `Files.OpenVideoAsync` |
| `GET account/icon` | `Files.OpenAccountIconAsync` |
| `GET eventimage/{**imageKey}` | `Files.OpenEventImageAsync` |

### Events and inbox

| HTTP method and path | Client member |
| --- | --- |
| `GET event` | `Events.ListAsync` |
| `GET event/{eventId}` | `Events.GetAsync` |
| `POST event` | `Events.CreateAsync` |
| `PUT event/{eventId}` | `Events.ReplaceAsync` |
| `DELETE event/{eventId}` | `Events.DeleteAsync` |
| `POST eventimage` | `Events.UploadImageAsync` |
| `GET event/applications` | `EventApplications.ListAsync` |
| `GET event/applications/{applicationId}` | `EventApplications.GetAsync` |
| `POST event/applications` | `EventApplications.SubmitAsync` |
| `PUT event/applications/{applicationId}` | `EventApplications.ReplaceAsync` |
| `DELETE event/applications/{applicationId}` | `EventApplications.WithdrawAsync` |
| `GET messages` | `Messages.ListAsync` |
| `POST messages/private/{recipientId}` | `Messages.SendPrivateAsync` |
| `PUT messages/{messageId}/read` | `Messages.MarkReadAsync` |

### Administration

| HTTP method and path | Client member |
| --- | --- |
| `GET admin/groups` | `Admin.Groups.ListAsync` |
| `GET admin/groups/{group}/members` | `Admin.Groups.ListMembersAsync` |
| `GET admin/users/{username}/groups` | `Admin.Groups.GetForUserAsync` |
| `PUT admin/users/{username}/groups/{group}` | `Admin.Groups.AddMemberAsync` |
| `DELETE admin/users/{username}/groups/{group}` | `Admin.Groups.RemoveMemberAsync` |
| `GET admin/users/{username}` | `Admin.Users.GetAsync` |
| `POST admin/users` | `Admin.Users.CreateAsync` |
| `PATCH admin/users/{username}` | `Admin.Users.UpdateAsync` |
| `PUT admin/users/{username}/ban` | `Admin.Users.BanAsync` |
| `DELETE admin/users/{username}/ban` | `Admin.Users.UnbanAsync` |
| `GET admin/event/applications` | `Admin.Applications.ListAsync` |
| `GET admin/event/applications/{applicationId}` | `Admin.Applications.GetAsync` |
| `POST admin/event/applications/{applicationId}/approve` | `Admin.Applications.ApproveAsync` |
| `POST admin/event/applications/{applicationId}/reject` | `Admin.Applications.RejectAsync` |
| `POST admin/messages/broadcast` | `Admin.Messages.BroadcastAsync` |
| `POST admin/messages/notifications/{recipientId}` | `Admin.Messages.NotifyAsync` |

## Publishing to NuGet.org

[Publish to NuGet](https://github.com/TeamMajdata/MajdataNet.Client/blob/main/.github/workflows/publish-nuget.yml) runs when a new tag is pushed to GitHub. It accepts `v1.0.6`, `1.0.6` and prereleases such as `v1.1.0-rc.1`. The tag supplies the build and package version after removing an optional lowercase `v`. Use three numeric components without leading zeros and omit build metadata. Invalid tags fail before publishing. Branch pushes, moved tags and deleted tags do not publish.

Configure one of the following in the repository or its `nuget` GitHub Actions environment. Limit publishing to `TeamMajdata.MajdataNet.Client` and allow new packages for the first release.

- **[NuGet Trusted Publishing](https://learn.microsoft.com/en-us/nuget/nuget-org/trusted-publishing)** (recommended). Set the GitHub Actions variable `NUGET_USER` to the NuGet.org profile name. On NuGet.org, create a GitHub policy for owner `TeamMajdata`, repository `MajdataNet.Client`, workflow file `publish-nuget.yml` and environment `nuget`.
- **NuGet API key**. Leave `NUGET_USER` unset and store the scoped key in the GitHub Actions secret `NUGET_API_KEY`.

Restrict who can create release tags and deploy to the `nuget` environment. Once the release commit contains the workflow, tag it with the next unpublished version and push that tag. For example, to release `1.0.6` use the following commands.

```sh
git tag v1.0.6
git push origin refs/tags/v1.0.6
```

The build job runs the Release tests before packing the SDK. The publish job downloads that exact package from the workflow run. A retry skips an existing NuGet version. Use a new version tag to publish different contents.

## Unity

Compile the SDK outside Unity. The precompiled library already includes the generated JSON metadata. To collect the runtime dependencies, build the library with the following command.

```sh
dotnet build src/MajdataNet.Client/MajdataNet.Client.csproj -c Release -p:CopyLocalLockFileAssemblies=true -o artifacts/unity
```

Use a single copy of each compatible runtime assembly in the player. The SDK references System.Text.Json 10.0.16. Its .NET Standard dependency set includes System.Text.Encodings.Web, System.IO.Pipelines, Microsoft.Bcl.AsyncInterfaces and System.Runtime.CompilerServices.Unsafe. MajdataPlay already supplies Unsafe 6.1.2. Keep analyzers, .NET build output and test assemblies out of Unity's runtime plugin directory.

The isolated macOS checks use Unity 6000.3.17f1, .NET Framework compatibility and synthetic HTTP responses with reflection defaults disabled. The test player uses the `net462` asset from System.Runtime.CompilerServices.Unsafe 6.1.2 alongside the other .NET Standard runtime DLLs. They exercised the 127 requests available when those checks were run in the Editor and in Mono Low, Mono Medium and IL2CPP High players. Those checks predate score lookup and replay retrieval.

With default Mono High stripping, the player raised `FieldAccessException` on `JsonTypeInfo._createObject` in System.Text.Json. Preserving the assembly via `link.xml` alone did not fix this. On the same Unity version, setting the following environment variable **for the Mono High build process only** let all 127 operations pass.

```sh
UNITYLINKER_ADDITIONAL_ARGS='--additional-action=copy,System.Text.Json' "$UNITY_EXECUTABLE" -batchmode -projectPath "$PROJECT" -executeMethod "$BUILD_METHOD" -quit
```

Append the option to any existing linker arguments. Run a clean player build after changing the variable (`BuildOptions.CleanBuildCache` in a build script). An incremental build can reuse the previous linker output. Check the UnityLinker command in the build log for `--additional-action=copy,System.Text.Json`. This setting can increase the output size. Retest when changing the target platform, Unity version, runtime DLLs or stripping level. The SDK does not modify Unity settings.

## Tests and license

The test process disables the serializer's default reflection fallback. Most tests use in-memory HTTP handlers. Loopback tests exercise the default HTTP handler, cookie isolation, logout, concurrent invitation tokens, anonymous redirects, streaming multipart bodies, PATCH and DELETE forms. Tests require no MajdataNET credentials, live service or database.

The project uses the MIT License. See [LICENSE](LICENSE).
