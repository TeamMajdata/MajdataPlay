# Changelog

All notable changes to MajdataPlay, grouped by release tag and ordered from newest to oldest. Every entry links to the commit that introduced it.

## 2.1.6 (2026-12-30)

### New Features

- Added an ARM64 OpenHarmony build to Nightly. The ZIP contains a HAP signed with a development certificate, which some devices may reject. ([1155660b3](https://github.com/TeamMajdata/MajdataPlay/commit/1155660b3d91ac6098836c4943ebd3dacdeb3a75))
- OpenHarmony now uses OHAudio by default for music, previews, answer sounds and effects, with Unity audio as a fallback. ([c24dd2539](https://github.com/TeamMajdata/MajdataPlay/commit/c24dd2539fc98f7f1bf1066481a987e923610012))
- OpenHarmony now plays title and chart videos through FFmpeg. ([431ea3182](https://github.com/TeamMajdata/MajdataPlay/commit/431ea31829c9ced2048ef20ca3de6f3ae5bfdeaa))
- OpenHarmony can now import `.zip` and `.adx` archives opened from other apps and offers launcher shortcuts for importing archives and folders. ([23bc421de](https://github.com/TeamMajdata/MajdataPlay/commit/23bc421dea72153a8ffb749a97fc9d4ce86b0c12))
- OpenHarmony can save recordings to the `MajdataPlay` gallery album. Recordings stay in `RecordOutputs` if the save is declined or fails. ([c7f995c2d](https://github.com/TeamMajdata/MajdataPlay/commit/c7f995c2da73c9efc39822c10e07fe9595be747c))
- Added `Volume.LoudnessNormalization`, enabled by default, to even out music volume across charts. It targets -10 LUFS without boosting sample peaks past full scale. ([dfc4406ff](https://github.com/TeamMajdata/MajdataPlay/commit/dfc4406fff059058f6a560a257756edda0425ad2))
- Eligible online scores now include a replay with button and touch events, judgment timing, chart settings and random note placements. ([43eba26b0](https://github.com/TeamMajdata/MajdataPlay/commit/43eba26b041e9e16c72dc469ad20a625cb648083))
- Online scores now include the judgment style used during play and a breakdown of judgments by note type. ([ffdf50801](https://github.com/TeamMajdata/MajdataPlay/commit/ffdf50801e571617e53f25829c610211ee5df411))
- The online client can now retrieve recent plays, detailed scores and available input recordings for individual plays. ([cdf503d2d](https://github.com/TeamMajdata/MajdataPlay/commit/cdf503d2dd78edc34bbb27b88822a802fa1ac6ed))
- The result screen now shows elapsed time while saving a recording, then indicates whether the save succeeded or failed. ([631ab9583](https://github.com/TeamMajdata/MajdataPlay/commit/631ab95832b726eacf7140853b7774c392c46637))

### Improvements

- On first launch, mobile devices now scale the play area to 90% and position it below the upper display based on screen size. Existing layouts are preserved. ([52a1c5659](https://github.com/TeamMajdata/MajdataPlay/commit/52a1c5659ae49beabcbac2613fe0f3fe265967ec))
- The result screen now cycles through active status messages, leaving the feedback controls accessible. ([9eeffac45](https://github.com/TeamMajdata/MajdataPlay/commit/9eeffac4580870db9ebe8aec0e1fb35a6fff0f97))
- Online chart search now matches coauthors' usernames and nicknames. Older caches refresh once to pick up these names. ([2c58d8283](https://github.com/TeamMajdata/MajdataPlay/commit/2c58d8283b530621ef061a1edfcf91157456bde0))
- Account sign-in and logout now run in sequence through `MajdataNet.Client`, which also handles profiles, favorites and personal bests. ([4cac1f6ad](https://github.com/TeamMajdata/MajdataPlay/commit/4cac1f6ad05e5acc74927018c695143d70de50fe))
- QR sign-in now reuses cabinet registration when the code refreshes and stops polling when the login screen changes. ([7a55e7539](https://github.com/TeamMajdata/MajdataPlay/commit/7a55e75399c24a6ab6752e4a23bd8178c523d244))
- Online requests now use separate foreground and background channels per server. Leaving a scene cancels its pending reads. ([f38ca0f76](https://github.com/TeamMajdata/MajdataPlay/commit/f38ca0f76567e306ac428dad15ab8a8ebaf55f34))
- Chart downloads now verify the resume position and finish partial responses before making the file available in the cache. ([92d391082](https://github.com/TeamMajdata/MajdataPlay/commit/92d391082d9f1547e18bb68e9aec47891ca1837d))
- If a server rejects an oversized score submission with HTTP 413, the game retries once without the replay. ([f64c41217](https://github.com/TeamMajdata/MajdataPlay/commit/f64c4121742701ce263eef859e33424bd24b29b8))
- Windows now prefers the bundled BASS_AAC decoder for both local and streamed AAC tracks. ([0824a7913](https://github.com/TeamMajdata/MajdataPlay/commit/0824a79134e94481d01e8987b47cb356671d728d))
- Image loading now opens files off the main thread and uses a Burst job to build mipmaps directly in texture memory. ([7984b4951](https://github.com/TeamMajdata/MajdataPlay/commit/7984b49513fbff668c7e4e8296af434654c8cbe1))
- Android now shows distinct icons for the archive and folder import shortcuts. ([a938a6162](https://github.com/TeamMajdata/MajdataPlay/commit/a938a61621c11e19ad0a3c65c0e33973395a59e0))
- OpenHarmony keeps the screen awake while the game is in the foreground and requests the configured frame rate on API 20 and later. ([0cd2fd55b](https://github.com/TeamMajdata/MajdataPlay/commit/0cd2fd55bd2cea855bd27eb6db71ad43a07a7379))
- OpenHarmony now blocks back swipes from the sides of the screen to keep edge touches in the game. The bottom swipe still works. ([20a603036](https://github.com/TeamMajdata/MajdataPlay/commit/20a60303604992cc30ee18d88c5b5e219da8bd65))
- Pull requests now check Unity project files, C# syntax across supported platforms, settings, I/O, chart imports and storage without launching Unity. ([8c807d1e7](https://github.com/TeamMajdata/MajdataPlay/commit/8c807d1e7324a3b2665d27b869fe3ebb4ba6f0e9))

### Bug Fixes

- Fixed Windows ignoring exclusive fullscreen and always-on-top settings when applying the startup display mode. ([f1d6b8a4b](https://github.com/TeamMajdata/MajdataPlay/commit/f1d6b8a4becc5a110fe86d247eed0fea9919730a))
- Fixed per-chart volume offsets being ignored during gameplay and preview loops. A muted preview stays silent. ([dad403ee8](https://github.com/TeamMajdata/MajdataPlay/commit/dad403ee898085e6c704a6472da91f73c13ed7db))
- Fixed BASS losing the playback volume when the output device changed sample rate or channel count. ([22b14d475](https://github.com/TeamMajdata/MajdataPlay/commit/22b14d4755f820e7f99238f924fb8a797786122a))
- Fixed the right and center channels being swapped on 3.0 systems and incorrect speaker levels on uncommon channel layouts. ([56ab6d5b0](https://github.com/TeamMajdata/MajdataPlay/commit/56ab6d5b0aecf06aef77f40cfcd1aa444524be84))
- Fixed silent WASAPI and ASIO recordings when the front speakers were muted but other speakers were still playing. ([45e948a06](https://github.com/TeamMajdata/MajdataPlay/commit/45e948a068d44ba3945db8848fd4ea2dc16b29f5))
- Fixed the gameplay clock briefly moving backwards when the music started, which could invalidate a replay. ([0d946f41a](https://github.com/TeamMajdata/MajdataPlay/commit/0d946f41aab833fb9cc8fb76048a47eec06cfa59))
- Fixed replays matching simultaneous inputs to the wrong notes by recording the note pool sizes and spawn timing used during play. ([4d4d4e34c](https://github.com/TeamMajdata/MajdataPlay/commit/4d4d4e34c9d2fd9e72404f59d9516e950d0d1bd3))
- Fixed the end-of-track skip button covering the secondary score when pressed. ([6b5039f45](https://github.com/TeamMajdata/MajdataPlay/commit/6b5039f451da6041cbd43be6cb61851346a90d8f))
- Fixed score notifications hiding a recording save failure until after confirmation became available. ([936476ab9](https://github.com/TeamMajdata/MajdataPlay/commit/936476ab91c8b0d42b57824df414c13970ea7046))
- Fixed missing personal ranks when the signed-in player was outside the visible leaderboard rows. ([ce82ee942](https://github.com/TeamMajdata/MajdataPlay/commit/ce82ee94289050418a8fab9e54904c480786be2b))
- Fixed player cookies and delayed recommendation reports carrying over to the next account when logout failed or was canceled. ([985aa91ab](https://github.com/TeamMajdata/MajdataPlay/commit/985aa91ab77851aa6a18cc9f344516479974c41a))
- Fixed pending settings uploads being lost or applied to the wrong account during logout. ([4bc8a01d5](https://github.com/TeamMajdata/MajdataPlay/commit/4bc8a01d502dd526a298c1451c6e4f9b07addd86))
- Fixed Guest and Login accepting repeated taps while a password sign-in was in progress. ([07fc82a54](https://github.com/TeamMajdata/MajdataPlay/commit/07fc82a5459aeacaa63e307c93519121cac2f615))
- Fixed clicks made during QR sign-in triggering an unintended password login after the QR approval expired. ([c9c223803](https://github.com/TeamMajdata/MajdataPlay/commit/c9c223803176cb677d025d7fa2d88c2103e3cae9))
- Fixed Android ignoring chart archives opened from other apps. Returning through Recents no longer repeats the import. ([b8ac89337](https://github.com/TeamMajdata/MajdataPlay/commit/b8ac893379590980f5a9a6e5e19b215e99fba7d6))
- Fixed late touch judgments on OpenHarmony by using the time of contact for each press. ([8f479fc8d](https://github.com/TeamMajdata/MajdataPlay/commit/8f479fc8df5c2e163fa1190f4921efd65f7fc11b))
- Fixed OpenHarmony audio sometimes staying silent after a call or an output stall. ([84ad45445](https://github.com/TeamMajdata/MajdataPlay/commit/84ad45445052b2b44a4cf7b1d3b1dca024249635))
- Fixed music and answer sounds drifting out of sync after an audio interruption on OpenHarmony. ([e010abec2](https://github.com/TeamMajdata/MajdataPlay/commit/e010abec27981c4fc937c2d2a4c86772d34c7898))
- Fixed bundled chart checksums failing during mobile resource extraction when Git changed the line endings. ([66b167e07](https://github.com/TeamMajdata/MajdataPlay/commit/66b167e076c83bf617dc8d9f56b5e45b2023b476))
- Fixed a resource leak when the final progress notification failed after scanning local charts. ([2e46a68e8](https://github.com/TeamMajdata/MajdataPlay/commit/2e46a68e8d75bf55e0886132ce1f9116559a4686))

## 2.1.5 (2026-12-23)

### New Features

- Added the hidden `Rendering.ExclusiveFullScreen` option so Windows and Linux fullscreen can use a borderless window instead of exclusive mode. ([14d4d807b](https://github.com/TeamMajdata/MajdataPlay/commit/14d4d807b67f11f18d4353a493e89060f5bef4d8))
- Added `Display.TouchRadiusDisplay` with `Disable`, `Base` and `All` modes, drawing each contact's adjusted base radius, sensor-group radii and final input target. ([29edf9be1](https://github.com/TeamMajdata/MajdataPlay/commit/29edf9be1b482b322085836eceae07010399d347))
- Android recording now selects Vulkan surface capture and MediaCodec hardware encoding automatically, with `FFmpegEncoding.AndroidCaptureMode` to force surface or compatibility input. ([46c3cb636](https://github.com/TeamMajdata/MajdataPlay/commit/46c3cb636a31fc83625554e8e316667baeb17d3e))
- Added `FFmpegEncoding.AudioGain` to scale recorded audio independently of playback volume, with whole-track peak protection. ([51405b3bf](https://github.com/TeamMajdata/MajdataPlay/commit/51405b3bfe245f3c8ab4e32648c0be5b32cc6551))
- iOS recordings now convert resolved camera textures through Metal and VideoToolbox hardware encoding without a CPU readback. ([f54b59483](https://github.com/TeamMajdata/MajdataPlay/commit/f54b59483ac8d5409c8ea70d0c7df67c048f6ace))

### Improvements

- Online chart lists now perform a full refresh every 30 days instead of 14, fetching only changes in between. ([4fcdeb7ae](https://github.com/TeamMajdata/MajdataPlay/commit/4fcdeb7ae0080fa3435b6354b38ba05ac5ca1103))
- Online chart refreshes now reuse unchanged songs and merge edits incrementally, reducing work on large libraries. ([4a65d114f](https://github.com/TeamMajdata/MajdataPlay/commit/4a65d114f7da5d29ee34d70f636e7e89bb28b239))
- Cached online chart lists are now decoded in parallel. ([da08c8e56](https://github.com/TeamMajdata/MajdataPlay/commit/da08c8e56cdcb97b8153650853b11822bd204920))
- Music pre-roll now preserves float PCM instead of quantizing the stream to 16-bit. ([2c8eb8fac](https://github.com/TeamMajdata/MajdataPlay/commit/2c8eb8faca888a27a19285f0a3f27ba13bd12688))
- Android recording now captures mixer blocks outside IL2CPP, keeping the audio tap independent of managed pauses. ([f932b579e](https://github.com/TeamMajdata/MajdataPlay/commit/f932b579e3563e0624c047c800b80c4c88154951))
- Master volume is now applied after recording taps, so playback volume no longer changes the recorded audio. ([4902c9b9f](https://github.com/TeamMajdata/MajdataPlay/commit/4902c9b9f3b4d2dda8cc443e984a553d502ef786))
- Recording file publication, fallback and cleanup now run off the player loop. ([d1f1ae110](https://github.com/TeamMajdata/MajdataPlay/commit/d1f1ae1105450581620b0d1507ec0c7d1fc59992))
- Android now registers the bundled BASS_AAC decoder alongside BASSOpus so AAC streams use it before MediaCodec. ([afc13119b](https://github.com/TeamMajdata/MajdataPlay/commit/afc13119b162c2dfd26e9ea9d9edec9b6d91f6d0))
- iOS now prefers the bundled BASSOpus decoder over CoreAudio. ([d3affd8f1](https://github.com/TeamMajdata/MajdataPlay/commit/d3affd8f126a1fb99b7929ee7d6a1c689a4ada99))
- The FFmpeg plugin is now consumed from the standalone MajFFmpeg submodule, keeping its assembly names and script GUIDs. ([4ba2abf79](https://github.com/TeamMajdata/MajdataPlay/commit/4ba2abf794ff9d34d16e2f4c5677faa1dfccbb18))
- Online session state now lives on each endpoint instance, so the UI and network requests share the same login state across login, logout and endpoint changes. ([2bd49c713](https://github.com/TeamMajdata/MajdataPlay/commit/2bd49c7134a7df3b84a00d5509d4945473cbc455))
- In-game recordings now default to 320 kbps stereo AAC. ([293314360](https://github.com/TeamMajdata/MajdataPlay/commit/2933143603e77daf04dc9dd8278fed5e5f22f9e2))
- Menu input now publishes versioned control snapshots and routes them to active roots, so stale or duplicate presses after focus changes and overlapping scene transitions no longer trigger actions. ([f37e1ac8a](https://github.com/TeamMajdata/MajdataPlay/commit/f37e1ac8aea927b3e50cca771b92926092453f0f))

### Bug Fixes

- Fixed the result screen allowing confirmation, retries and song selection before the recording was saved; it now shows elapsed save time and waits for completion. ([6bfb9604e](https://github.com/TeamMajdata/MajdataPlay/commit/6bfb9604ec662cf5e845f767e9810bf95a5bd45b))
- Fixed the result confirmation button accepting presses before saving and recording finished; it now fades in when confirmation becomes available. ([8868f75e2](https://github.com/TeamMajdata/MajdataPlay/commit/8868f75e210892a5726ee611cef5090a9d606e6a))
- Fixed fast retry showing the recording wait text before the scene fade completed. ([3cae00cbb](https://github.com/TeamMajdata/MajdataPlay/commit/3cae00cbbcf7186cbb9f2dbbd998f096e4c40909))
- Fixed Android recording startup failures aborting gameplay; unavailable output or hardware now leaves the chart running. ([98de31653](https://github.com/TeamMajdata/MajdataPlay/commit/98de3165342c5c6d559a54a346346599cc71822e))
- Fixed Android surface capture committing a take before sustained muxed packets were confirmed; it now retries once with the same hardware codec and format. ([07506f9e3](https://github.com/TeamMajdata/MajdataPlay/commit/07506f9e3117696c9a410736778a445a71b7db75))
- Fixed muxed frames being lost after a surface fault by finishing the open Matroska cluster on the packet worker. ([467ff4c50](https://github.com/TeamMajdata/MajdataPlay/commit/467ff4c50e09b59f1f4f83443414f9a6b9cca9b9))
- Fixed transient Vulkan image timeouts on Android by retrying for up to 500 ms while keeping the acquired fence. ([96c0bb4c5](https://github.com/TeamMajdata/MajdataPlay/commit/96c0bb4c51683b51da667c968f355bcd36c012ed))
- Fixed iOS recordings failing on odd capture widths by rounding the capture size to even pixels, and moved software encoder input conversion off the main thread. ([f645f36a9](https://github.com/TeamMajdata/MajdataPlay/commit/f645f36a9123b04c6b40ad1ff9a236c8eb5dd402))
- Fixed Android audio capture adding silence when the reported device latency changed by confirming gaps on the sample clock. ([b00aa1e6d](https://github.com/TeamMajdata/MajdataPlay/commit/b00aa1e6de8d0512781cf5dc3fff54047d9c59e7))
- Fixed automatic sign-in being disabled after a failed startup attempt or an endpoint URL normalization. ([aaceab3b4](https://github.com/TeamMajdata/MajdataPlay/commit/aaceab3b462137f2f1c83af960325541bb0acf51))
- Fixed holds that started while a menu view was unfocused being applied when input sampling resumed. ([952aad8c1](https://github.com/TeamMajdata/MajdataPlay/commit/952aad8c13e781cbf3c2e7b61d46787c07466d5d))
- Fixed held note contacts triggering menu shortcuts by reserving them through release. ([3ddb668a8](https://github.com/TeamMajdata/MajdataPlay/commit/3ddb668a8c16c114c9e2196becfe8f9beaef14d6))
- Fixed start and skip prompts reacting to an already-held button; they now require a new press. ([a82417d42](https://github.com/TeamMajdata/MajdataPlay/commit/a82417d428c77a57f5981f765484b0f3bd387f4a))
- Fixed the xxlb mascot drawing in front of the global display mask. ([6f2045ea5](https://github.com/TeamMajdata/MajdataPlay/commit/6f2045ea537c1adba3a587759a8939056f4f7c97))
- Fixed Live2D models ignoring parent transforms, including the TotalResult sub-display. ([b8f276d57](https://github.com/TeamMajdata/MajdataPlay/commit/b8f276d572137c79465af6f27862c49901b36027))
- Fixed localization bindings in the search, login and result screens. ([ba89070a7](https://github.com/TeamMajdata/MajdataPlay/commit/ba89070a73602841e3cfb55ff7ae766c712c3f23))

## 2.1.4 (2026-12-06)

### New Features

- Added automatic offset analysis that measures the offset on chart load and caches it in the chart settings. ([79095a739](https://github.com/TeamMajdata/MajdataPlay/commit/79095a73947e93fa065b619e7d92eca848c8d1cc))
- Automatic offset analysis is now enabled by default through `Judge.AutoAdjustAudioOffset`. ([97e06d5c9](https://github.com/TeamMajdata/MajdataPlay/commit/97e06d5c9283770e035d2c039d11f8e2956146fb))
- Music now starts before chart zero from a pre-roll stream, letting the clock lock to audio on the first frame. ([239377426](https://github.com/TeamMajdata/MajdataPlay/commit/23937742601494a0408a97b121ce5a66ec4af308))
- Note answer sounds now play from a sample-aligned track instead of the frame loop. ([7f50d5386](https://github.com/TeamMajdata/MajdataPlay/commit/7f50d5386053ef727236953074f4504674308b89))
- Input edges are now stamped with a shared high-resolution clock, and screen touches use `Touch.startTime`. ([a0aba11a9](https://github.com/TeamMajdata/MajdataPlay/commit/a0aba11a93af9c5e0729a11b6f2d1ba2b508779a))
- Presses are now judged at the time they happened instead of at the frame boundary. ([88cf4dbee](https://github.com/TeamMajdata/MajdataPlay/commit/88cf4dbee4fb44fbaaf8dbfc8f465ce11b3922c2))
- Buttons now animate extending and retracting on `SetActive` instead of snapping. ([a1ebea723](https://github.com/TeamMajdata/MajdataPlay/commit/a1ebea723b1aa9b926854066f141b2642ca083bd))

### Improvements

- The pre-roll now waits for the clock to converge and skips unused lead-in silence before the music starts. ([bf46e07b1](https://github.com/TeamMajdata/MajdataPlay/commit/bf46e07b1905cb23cc02e83304470c0ebcad96ad))
- Gameplay time now follows a clock locked to the heard audio position, with phase and rate diagnostics. ([80e6e08df](https://github.com/TeamMajdata/MajdataPlay/commit/80e6e08df40975ee81b11daadea6341c5368d0b0))
- Removed the unused note sprite preload path: `NoteSpriteResources` cached per-skin meshes and materials that no prefab or runtime code ever read. ([59262ab82](https://github.com/TeamMajdata/MajdataPlay/commit/59262ab82dce0e64f6a659342222c97cf3bfdf26))
- Signed iOS builds now set `ITSAppUsesNonExemptEncryption` to false, and the IPA check verifies it. ([897796d1d](https://github.com/TeamMajdata/MajdataPlay/commit/897796d1da5e06826f90e61e2b1f06ce6d368305))

### Bug Fixes

- Fixed judgment window handling so out-of-window mapped presses are rejected and an in-window press is not treated as too late. ([6c2a921ad](https://github.com/TeamMajdata/MajdataPlay/commit/6c2a921ad7031324f4af54b430b1ca61ac91be2b))
- Fixed touches being dated by the moment the finger landed instead of the event that changed them. ([955db92cf](https://github.com/TeamMajdata/MajdataPlay/commit/955db92cfcd4fa5803312ab460732bae0bf644e8))
- Fixed the heard clock rejecting high-bit BASS handles, which left the sync rate at zero. ([434c6fc8d](https://github.com/TeamMajdata/MajdataPlay/commit/434c6fc8d1279500fd81136a819de7090fee2dc4))
- Fixed the initial clock lock moving game time backwards; the chart now waits for a phase under 3 ms. ([fe7aeedec](https://github.com/TeamMajdata/MajdataPlay/commit/fe7aeedec044cec27321697351bacb69026ffe3b))
- Fixed pre-roll audio resources leaking between games and the answer track outliving gameplay. ([68e3a97d8](https://github.com/TeamMajdata/MajdataPlay/commit/68e3a97d87f153958294694a2cd19738a14fa9fc))
- Fixed account skin and sound volumes not being applied on login and logout. ([559392539](https://github.com/TeamMajdata/MajdataPlay/commit/559392539b4b55ae75763debec8774bcaa84adf2))
- Fixed the practice range being computed in gameplay seconds instead of source seconds, so a speed modifier no longer shifts the fast-practice window. ([11671f97b](https://github.com/TeamMajdata/MajdataPlay/commit/11671f97bee5706a86aa0297f1628d8e5f523729))
- Fixed charts deleted on the server being marked instead of removed from storage. ([df31c2810](https://github.com/TeamMajdata/MajdataPlay/commit/df31c2810f82cffc07cd9291277e6b3f34b89e27))
- Fixed charts without a per-level `&des` showing a blank designer by falling back to the file-wide value. ([857ce553e](https://github.com/TeamMajdata/MajdataPlay/commit/857ce553e573fa657a1a3bd6d00252db07b6bf44))

## 2.1.3 (2026-11-20)

### Improvements

- Reverted the Windows graphics API order, making Direct3D 12 the default again until the Vulkan fix lands. ([2f20f85b9](https://github.com/TeamMajdata/MajdataPlay/commit/2f20f85b9058bd015a65076b17404f85d214fa42))

### Bug Fixes

- Fixed the build workflow by reverting `UNITY_VERSION` to `6000.3.17f1`, the editor version the project pins. ([70c86d913](https://github.com/TeamMajdata/MajdataPlay/commit/70c86d913dab6bb15f9ad4db109585c15e2c72e2))

## 2.1.2 (2026-11-19)

### Improvements

- Language file scanning is now logged. ([bb7370309](https://github.com/TeamMajdata/MajdataPlay/commit/bb737030947dbac118a6cf797d865e8b9fb9f9a8))
- The song feedback panel now detects chart interaction support through the counts API. ([18a238a91](https://github.com/TeamMajdata/MajdataPlay/commit/18a238a914dd4b6d5c76456f4c8c3b4b080842a5))

### Bug Fixes

- Fixed setting option values being formatted with the current culture instead of invariantly. ([d51948347](https://github.com/TeamMajdata/MajdataPlay/commit/d51948347ff6e74bcd1298a0cebb650a8bf54681))
- Fixed the `Step` attribute parsing its value with the current culture. ([0429583a6](https://github.com/TeamMajdata/MajdataPlay/commit/0429583a61e3f1c70f8d76ebc806f1c759648523))

## 2.1.0 (2026-11-18)

### New Features

- User settings now sync with the logged-in account, so they follow the player across devices. ([a667b90aa](https://github.com/TeamMajdata/MajdataPlay/commit/a667b90aa10442019349e6041e84ef5801e02898))
- Added an Android display refresh-rate API that requests the fastest available display mode. ([6ab65c20e](https://github.com/TeamMajdata/MajdataPlay/commit/6ab65c20ede0b6b583591350e56502c094ed4643))
- Online scores are now submitted through the level score API with a legacy fallback. ([c08cbff98](https://github.com/TeamMajdata/MajdataPlay/commit/c08cbff98aa38ffdbbe7ac987a23b3b1ddf04a6b))
- Added UI style materials and streamlined the UI backdrop rendering path. ([4905493c4](https://github.com/TeamMajdata/MajdataPlay/commit/4905493c43c16193dff14eb53a1b0e7cf4b8cd66))

### Improvements

- Difficulty selection now skips levels without a chart instead of stopping on them. ([49428a863](https://github.com/TeamMajdata/MajdataPlay/commit/49428a863f2c1906a970d313d35aa2a1e0a199e0))
- Score storage now isolates online scores by level content hash. ([ae0de807c](https://github.com/TeamMajdata/MajdataPlay/commit/ae0de807c29c0576e341ebfbba583448763d30a1))
- Frame-rate requests now go through `GameManager.SetFrameRate`, and `FPSLimit` has a minimum of 30. ([fe405bac9](https://github.com/TeamMajdata/MajdataPlay/commit/fe405bac99e84c704c570aeb86aa100d8acd83a2))
- Install and setup instructions moved to the docs site, dropping the legacy PPT/PDF tutorial. ([19f918b29](https://github.com/TeamMajdata/MajdataPlay/commit/19f918b291675e572a44d6b862945e1c521a76fb))
- Fixed the Android cache and iOS export preparation scripts in CI. ([0c890a41c](https://github.com/TeamMajdata/MajdataPlay/commit/0c890a41cb22c19a87cf4b5fd789ec71c37fc133))

### Bug Fixes

- Fixed the diagnostics overlay rendering below scene UI by moving its material to the front render queue. ([aa212d210](https://github.com/TeamMajdata/MajdataPlay/commit/aa212d2101a8806d7d5ad30ecc9337cf1ed48c7a))
- Fixed menu layering, category and folder icons, and liquid glass edges. ([3699cc687](https://github.com/TeamMajdata/MajdataPlay/commit/3699cc6878b5764cd7482ae337b17c448173e3a8))
- Fixed the Android refresh-rate request applying through Java fields and honoring Xiaomi's per-game policy. ([81d55ea31](https://github.com/TeamMajdata/MajdataPlay/commit/81d55ea31542a060f57c4411e015d9e754b899d2))
- Fixed missing translations and switched recorder and syntax errors to `MAJTEXT` keys. ([8254dc708](https://github.com/TeamMajdata/MajdataPlay/commit/8254dc7081871f7ee3a63cf5f625e54ba5518cff))
- Fixed iOS requesting the wrong keyboard for account usernames. ([cb78c99cb](https://github.com/TeamMajdata/MajdataPlay/commit/cb78c99cb7258da373d142ba7f80c67c8b38f517))

## 2.1.0-preview6 (2026-11-07)

### New Features

- Added low-latency VSync pacing for Vulkan with a native Windows pacing layer. ([a2df98ac4](https://github.com/TeamMajdata/MajdataPlay/commit/a2df98ac42332583bf9e7c5244efc5f9793d2214))
- Added Intel QSV hardware encoding for FFmpeg recordings on Windows and Linux. ([bf45601ed](https://github.com/TeamMajdata/MajdataPlay/commit/bf45601edb73d033038efe01eec83b2f31eea71a))

### Improvements

- Added frame timing diagnostics for render queue latency behind the hidden `Debug.FrameTimingDiagnostics` setting. ([9cb571f49](https://github.com/TeamMajdata/MajdataPlay/commit/9cb571f49057a294b8603f360912e16aa6dfb17c))
- Encoder and decoder selection now falls back to other GPUs before software codecs. ([1da5e66bf](https://github.com/TeamMajdata/MajdataPlay/commit/1da5e66bf3f392f0214aeb6c4033489c234ad874))
- Split settings into user (`settings.json`) and system (`system-settings.json`) files with reorganized categories. ([4abb1d5e6](https://github.com/TeamMajdata/MajdataPlay/commit/4abb1d5e6556fa635a8ef033d77c004f6ee9fcd8))
- Added timeout and connection-pool settings to `CurlHttpMessageHandler`. ([8d430e69a](https://github.com/TeamMajdata/MajdataPlay/commit/8d430e69a042abbf5b219aca6336c4ced787c0e9))
- Added `PreferredHttpVersion` and `EnabledHttpVersions`; curl now reports the response HTTP version and which limit failed. ([5ba99d71a](https://github.com/TeamMajdata/MajdataPlay/commit/5ba99d71ad600555914ae7a9aa297259cf757414))
- Online chart files are deduplicated in a content-addressed object store keyed by server identity. ([b7c53c5ac](https://github.com/TeamMajdata/MajdataPlay/commit/b7c53c5acb317ecf9de9564b6ad36eb97c628227))
- The online chart list now refreshes from `GET maichart/changes`, and rankings come from the maiscore leaderboard API. ([af12619ab](https://github.com/TeamMajdata/MajdataPlay/commit/af12619ab2042b241e54984043b4518a988ddb60))
- The selected song is now persisted as `SelectedSongId` instead of a collection index. ([1e95549c1](https://github.com/TeamMajdata/MajdataPlay/commit/1e95549c1ad586a13e6ec2219d08c6ac6576a50f))
- Updated MajSimai to 3.0.1 as a NuGet package and migrated to its 3.0 note model. ([ee849de03](https://github.com/TeamMajdata/MajdataPlay/commit/ee849de0316c32cec3c2c7f6aeaf9a7b8e67adf4))
- Fixed the macOS CI runner's signing keychain path, submodule cleanup and duplicated iOS export phases. ([3498f8385](https://github.com/TeamMajdata/MajdataPlay/commit/3498f83859c4045b6bfc9f14aaa27773c7ea8cc3))

### Bug Fixes

- Fixed gameplay layer ordering so tap lines and the top info displayer render in the intended order. ([2af0066c8](https://github.com/TeamMajdata/MajdataPlay/commit/2af0066c83a49c66ac603014ed52f5888473c74c))
- Fixed the song search ignoring matching tags. ([382c420d6](https://github.com/TeamMajdata/MajdataPlay/commit/382c420d61c72386c42b62ce69d12030a0a886d5))
- Fixed chart analyzer timing so the practice range and visual axes stay aligned with the audio. ([a48b06580](https://github.com/TeamMajdata/MajdataPlay/commit/a48b065803683cda81e4581e7ee9a7b0a9309dad))
- Fixed resource checking on Linux and macOS, which now uses the desktop restorer. ([de87189cb](https://github.com/TeamMajdata/MajdataPlay/commit/de87189cb359998f547ade729a5cb080692ca115))
- Fixed Android storage startup and opened the APK once per resource extraction worker. ([5f6afe5da](https://github.com/TeamMajdata/MajdataPlay/commit/5f6afe5da3f726e100dac3459c516e739c3194e9))
- The online folder is now always shown in the song list. ([085ab42fd](https://github.com/TeamMajdata/MajdataPlay/commit/085ab42fdad5f6beaed8f8ce1017895c04bb4fc8))
- Fixed the Vulkan pacer continuing after device loss. ([c13d0439f](https://github.com/TeamMajdata/MajdataPlay/commit/c13d0439fa93afd591d1a7602350a137276b3828))
- Fixed HTTP timeouts: requests may now take 90 seconds, with separate connect and low-speed timeouts. ([bb45ce844](https://github.com/TeamMajdata/MajdataPlay/commit/bb45ce844bcd95243a519a7ffb38bfb817222fee))
- Fixed the local chart scan blocking thread-pool threads. ([88e645499](https://github.com/TeamMajdata/MajdataPlay/commit/88e645499e28ebcb3cbc1c66f4e22daf76542baa))

## 2.1.0-preview3 (2026-10-29)

### New Features

- Connection slides now chain slide code segments with their Simai segments. ([2230d3d1d](https://github.com/TeamMajdata/MajdataPlay/commit/2230d3d1df3f0d72b86fcf1efa7267ce3e857116))
- Added Classic, Medium and Perfect arrow styles for connection slides. ([bda964d23](https://github.com/TeamMajdata/MajdataPlay/commit/bda964d2336e8177b539ba9e731f5602a1eb56b4))
- The TMP font prewarmer can now bake characters into static font assets. ([0bb1f8f44](https://github.com/TeamMajdata/MajdataPlay/commit/0bb1f8f4481a95ec16b3929d41876e44090cfed4))
- The TMP font prewarmer can now clear prewarmed glyphs from dynamic, static or both targets. ([8c18c4820](https://github.com/TeamMajdata/MajdataPlay/commit/8c18c4820c8df140bfbeb30a73ec26ed50dfc8ab))

### Improvements

- Added a `DisableValues` attribute for per-platform setting values, used to hide OBS Trigger recording on mobile. ([6ade4a4d0](https://github.com/TeamMajdata/MajdataPlay/commit/6ade4a4d04dbfbb487713078ca835ab49a060284))
- Moved runtime config and favorites into `{PersistentDirectory}/Runtime/runtime.db`. ([d58d85beb](https://github.com/TeamMajdata/MajdataPlay/commit/d58d85beb9ae2a107942e8f9ff91fe4a873ae83d))
- Reduced TMP atlas memory by merging duplicate font assets into material presets and baking static atlases. ([b97a5c943](https://github.com/TeamMajdata/MajdataPlay/commit/b97a5c94350fa5047a98a62dbfadfa785e73c669))
- Scene and material references now use the static `GenJyuuGothicX-Medium SDF` font asset. ([5570bfe59](https://github.com/TeamMajdata/MajdataPlay/commit/5570bfe597987bdf3cc5c6a9d2ae72dd75f728a5))

### Bug Fixes

- Fixed `MajBehaviour.RuntimeDatabase` being serialized instead of resolving `GameRuntime.Instance`. ([9871add2b](https://github.com/TeamMajdata/MajdataPlay/commit/9871add2b25292ae07bdf3bdc03d3b3681246336))
- Fixed the result scene's song title breaking on special characters. ([3261ce8d0](https://github.com/TeamMajdata/MajdataPlay/commit/3261ce8d0bdd4eb65edc11d2902ca33662cfe234))

## 2.1.0-preview2 (2026-10-27)

### New Features

- Added an editor window that prewarms TMP font atlases from character sets. ([126d967d6](https://github.com/TeamMajdata/MajdataPlay/commit/126d967d6bf2bfc6eebd12034e6445e92d04e7c0))
- Added a serializable `RuntimeEvent` with Inspector bindings and `Add`/`Remove` helpers. ([e7fd8914b](https://github.com/TeamMajdata/MajdataPlay/commit/e7fd8914b7a30bd90794a6e00455c7a20bb62e32))

### Improvements

- Added the `FoldNumber` attribute so large numeric setting values display folded. ([76a0f8e88](https://github.com/TeamMajdata/MajdataPlay/commit/76a0f8e885da363b1a0158fa1a64cde89a6ca58e))
- Camera captures now convert to NV12 on the GPU before readback, with profiler samples along the recording path. ([beeed9aae](https://github.com/TeamMajdata/MajdataPlay/commit/beeed9aae3fcfaa3bfa5e13a9690f9512f88f2df))
- Lowered the default FFmpeg bitrate to 4 Mbps and added step and range controls for bitrate settings. ([53fe7dd33](https://github.com/TeamMajdata/MajdataPlay/commit/53fe7dd33df1a0b7e99b16f2dde9a4423075e732))
- Cached chart analysis and radar results so the list and visual displayer stop re-analysing charts. ([f26fd28a6](https://github.com/TeamMajdata/MajdataPlay/commit/f26fd28a64b73e3d0d63c4f08f3f62ac23a5f7fe))
- Replaced song resource weak references with LRU caches. ([2948b56ac](https://github.com/TeamMajdata/MajdataPlay/commit/2948b56ac77291c47ea2a3356bbd9375964bbc28))
- Textures are now prepared off the main thread without Skia lock stalls. ([e9736205f](https://github.com/TeamMajdata/MajdataPlay/commit/e9736205f1340c87458eb556b016788e0bfaacbc))
- Task tracking now registers tasks only in the Editor. ([bec94266d](https://github.com/TeamMajdata/MajdataPlay/commit/bec94266d6c88692aa2c26dbd534d9a28bac662b))
- Curl response reads no longer rent buffers or block threads. ([ee351b2db](https://github.com/TeamMajdata/MajdataPlay/commit/ee351b2db7784a2bebfe7be01e809544390a0a7f))
- Updated the Cabinet LED, FnController and button animation tests for the new lifecycle. ([6d1a94e46](https://github.com/TeamMajdata/MajdataPlay/commit/6d1a94e4671051944c647b3fc5b4362b7fc94068))

### Bug Fixes

- Fixed the recorder not re-initializing after the record mode changed, which also duplicated `OnAppQuit` subscriptions. ([332aae86f](https://github.com/TeamMajdata/MajdataPlay/commit/332aae86f5d2440ab00acd3543b47e0d365571d3))
- Fixed the radar value animation writing into a disposed pooled list. ([f56a0e218](https://github.com/TeamMajdata/MajdataPlay/commit/f56a0e2188c39b0534125300b2cfe0b4e9982fda))
- Fixed `UniTask.Yield` and player loop waits resuming off the main thread. ([4d40e77cc](https://github.com/TeamMajdata/MajdataPlay/commit/4d40e77cc859146ab9d9706207cd499642bcf131))

## 2.1.0-preview1 (2026-10-26)

### New Features

- Added `FFmpegVideoPlayer`, an FFmpeg-based video player for background videos with hardware decoding. ([a0520042d](https://github.com/TeamMajdata/MajdataPlay/commit/a0520042dd40e9dd5fc4d2192e2d0e3672122b9b))
- Added an FFmpeg-based camera capturer and encoder for recording gameplay video. ([8304ff817](https://github.com/TeamMajdata/MajdataPlay/commit/8304ff81749d4c9690172a9214728fbbedc0911f))
- Recording now captures the Bass output audio and muxes it with the captured video. ([17c8cd8e2](https://github.com/TeamMajdata/MajdataPlay/commit/17c8cd8e28f4043178d000f427bfb2749a569641))
- Android recording can now use hardware MediaCodec encoders for VBR output. ([6c4326d6f](https://github.com/TeamMajdata/MajdataPlay/commit/6c4326d6f51c6853116dbe17943a62bede36260f))
- Added `MajRenderPipeline`, a custom render pipeline with a camera capture bridge for recording. ([eada4471d](https://github.com/TeamMajdata/MajdataPlay/commit/eada4471dfaf72d760d0e12557dcddb2ae3df86a))
- Added NPro WinUSB input and LED lighting support. ([c50167287](https://github.com/TeamMajdata/MajdataPlay/commit/c50167287e45f9c121ff0b3af9f5f68e72b50e3b))
- Added Android Storage Access Framework support for reading charts and resources from user-chosen folders. ([8aa54c10d](https://github.com/TeamMajdata/MajdataPlay/commit/8aa54c10dce3ab05c2505668ca5ece0ade4fa248))
- Play now shows personal recommendations, reports impressions and provides a recommendation folder. ([249900efd](https://github.com/TeamMajdata/MajdataPlay/commit/249900efdde94c1e6aa3b35541e288810338bd98))
- Added a chart feedback flow on the Result screen backed by new online interaction APIs. ([0bca7bf7d](https://github.com/TeamMajdata/MajdataPlay/commit/0bca7bf7db1318f06b59ab67748332fb8fcabcfd))
- Exposed FFmpeg decoding and encoding options through new `FFmpegDecoderOptions` and `FFmpegEncoderOptions` setting groups. ([af4d45551](https://github.com/TeamMajdata/MajdataPlay/commit/af4d45551479c6b0254bbf93ee591553476b9bbd))
- Added `ShowInSettingUIWhen` so settings and menu entries only appear when a condition holds. ([c14295216](https://github.com/TeamMajdata/MajdataPlay/commit/c1429521682095c8cd2c718780620b1abbaa1491))
- Added `UseTranslation`, `UseGeneralTranslation`, `NoTranslation` and `TranslateValues` attributes to control setting localization. ([213f0b4aa](https://github.com/TeamMajdata/MajdataPlay/commit/213f0b4aa6910ef7d60ed6bc8e117a17eaa9e307))
- Added Windows ARM64 SkiaSharp and HarfBuzzSharp native libraries. ([55b89641d](https://github.com/TeamMajdata/MajdataPlay/commit/55b89641dcad611c98ad1b3a991f1109e2c310b4))

### Improvements

- Moved FFmpeg video conversion and audio mixing to Burst-compiled kernels. ([04cb96a25](https://github.com/TeamMajdata/MajdataPlay/commit/04cb96a25fed4c7bcf87680babe663861be7204a))
- Software video encoding in `FFmpegCameraCapturer` now runs on multiple threads. ([db9c3ae7d](https://github.com/TeamMajdata/MajdataPlay/commit/db9c3ae7db0a7fe22a0b6c85081f0bbdaa933fdb))
- CPU video uploads now convert frames to RGBA across multiple threads. ([6afc59637](https://github.com/TeamMajdata/MajdataPlay/commit/6afc59637646195927ffa0004704308c35f59edc))
- The video decoder now drops expired frames and catches up with the playback clock. ([bed220117](https://github.com/TeamMajdata/MajdataPlay/commit/bed2201176e6476300a1cee779d1eece48984bcc))
- Reworked the input and output layer into a device framework shared by HID, button ring and LED devices. ([fbfe11d7f](https://github.com/TeamMajdata/MajdataPlay/commit/fbfe11d7f1541736c97a67095cd40a8b7998dc70))
- `Assets/Scripts` now compiles into the `MajdataPlay.Core` assembly, with a separate editor assembly. ([9e2d7614c](https://github.com/TeamMajdata/MajdataPlay/commit/9e2d7614cc991ace2d41d0a62ca8262a8c4a6d21))
- Moved the Unity Test Framework suite into `Assets/Tests` so it runs from the main project's Test Runner. ([ba49e2736](https://github.com/TeamMajdata/MajdataPlay/commit/ba49e2736be6ee732b1b75e5e283423c5dc358ca))
- Updated ManagedBass for IL2CPP callbacks and added tests for the callback trampolines. ([3d4a4834b](https://github.com/TeamMajdata/MajdataPlay/commit/3d4a4834bcde69098ac535868d1e9d867ad19002))
- Online audio is now streamed through the project `HttpClient` instead of the BASS network stack. ([76a8e4e29](https://github.com/TeamMajdata/MajdataPlay/commit/76a8e4e295cf88f4af46e5be03bb2685fc99352f))
- Legacy `settings.json` values are now migrated when the settings file is read. ([6be40f52c](https://github.com/TeamMajdata/MajdataPlay/commit/6be40f52cbbcfc3f5816530ca5be0f7716203ac4))

### Bug Fixes

- Fixed FFmpeg video rendering being blocked on Direct3D 11, Direct3D 12 and Vulkan. ([135580f37](https://github.com/TeamMajdata/MajdataPlay/commit/135580f378f56b5ffd4ccd2c48c50b91f429d894))
- Fixed `FFmpegVideoPlayer` ignoring the playback speed requested by the game. ([73d958a82](https://github.com/TeamMajdata/MajdataPlay/commit/73d958a8219ca3d89a2105e543eb4f99f170429a))
- Fixed the background video failing to load on the first startup. ([b5c3d8cb2](https://github.com/TeamMajdata/MajdataPlay/commit/b5c3d8cb2df4868a2c781177b4d92f27dc6352c7))
- Fixed recorded audio drifting from the moment it was actually played. ([6af2bc847](https://github.com/TeamMajdata/MajdataPlay/commit/6af2bc847dec8eaf986691d9b6c287a8a856d302))
- Fixed audio dropouts by feeding the WASAPI output natively so garbage collection cannot pause it. ([abbf77448](https://github.com/TeamMajdata/MajdataPlay/commit/abbf77448dec7280cdd65a7fd8483e8ff88d7c5e))
- Fixed scene-switch stutter by rendering the global mixer on the output thread. ([d5bb1b3cb](https://github.com/TeamMajdata/MajdataPlay/commit/d5bb1b3cbf21304ab6babda01f84178c05b61b95))
- Fixed keyboard controls firing while a text field was being edited. ([2a083ec88](https://github.com/TeamMajdata/MajdataPlay/commit/2a083ec88591879bfee4b65166e260cc68a87413))
- Fixed result comments losing their draft text after a failed submission. ([e55a89113](https://github.com/TeamMajdata/MajdataPlay/commit/e55a89113c8f07c4cdc91e411aca633f69e72bfd))
- Fixed a libcurl crash on Linux IL2CPP builds. ([fc8116010](https://github.com/TeamMajdata/MajdataPlay/commit/fc8116010062204113ed271fb0d86a70aa81796d))
- Fixed z-index ordering for notes sharing the exact same grid position. ([92bcdb8c0](https://github.com/TeamMajdata/MajdataPlay/commit/92bcdb8c0da00d8344a4104835c9d29208d8ee46))

## 2.0.5 (2026-10-18)

### Improvements

- Warm up shaders before entering the Game scene to avoid first-play hitches. ([99694753c](https://github.com/TeamMajdata/MajdataPlay/commit/99694753c413236b3820bb7afb04105475b4811f))
- Added `BassHttpFileSource` so BASS streams are fed by the project `HttpClient` instead of BASS network code. ([e421b5145](https://github.com/TeamMajdata/MajdataPlay/commit/e421b5145c43ffb2d2623e27ece6782144abab05))
- Optimized list and setting UI rendering with shared materials. ([dc19722d6](https://github.com/TeamMajdata/MajdataPlay/commit/dc19722d602f099131d93b37091624ad30150ad1))
- Optimized opaque rendering and note rendering. ([17a69556a](https://github.com/TeamMajdata/MajdataPlay/commit/17a69556a25e5f3da4ab964157f7f54e6c4d825c))

### Bug Fixes

- Fixed custom skin atlases being packed at the maximum texture size, which broke skin loading on low-end devices. ([bdc462049](https://github.com/TeamMajdata/MajdataPlay/commit/bdc4620496fe0cd68006da80258fa51091caa843))
- Fixed the finale slide constants and widened the classic hold end judgment window. ([72add0e77](https://github.com/TeamMajdata/MajdataPlay/commit/72add0e770560ce0bef92f99110d8400137c509f))
- Reworked curl disposal ownership and stopped the network worker before releasing native handles. ([b7decc0d8](https://github.com/TeamMajdata/MajdataPlay/commit/b7decc0d8c9d56edbcc89b93b224c975323ee70b))
- Fixed `CurlUtility` CA certificate setup on Android. ([209852aa4](https://github.com/TeamMajdata/MajdataPlay/commit/209852aa4ef60ca621b8ed41a5a639bfdcfc1fc2))
- Fixed `ScreenPosCanvasMover` sub cover mask placement and updated the camera mover in `LateUpdate`. ([54fc9a218](https://github.com/TeamMajdata/MajdataPlay/commit/54fc9a2183d5e5b55e40f0409d7fa7e3023678ba))

## 2.0.4 (2026-09-30)

### New Features

- Added support for the PDX TouchPanel v2 and the PDX IO4 button ring. ([493747c6a](https://github.com/TeamMajdata/MajdataPlay/commit/493747c6a3f9edac7e584220dea2d31ede52c73e))
- Added chart radar analysis with a radar chart and estimated rating on the song list, powered by `MajRadar`. ([5f4938f73](https://github.com/TeamMajdata/MajdataPlay/commit/5f4938f730b1f52f751fc0b7b230554662ff1e39))
- Added a render scale control to the display settings. ([15e54e89d](https://github.com/TeamMajdata/MajdataPlay/commit/15e54e89d76596b33452eff1621bf5e459100c4a))
- Added a `Wasapi.AsyncMode` setting that controls the asynchronous WASAPI initialization flag. ([eabc9b0ec](https://github.com/TeamMajdata/MajdataPlay/commit/eabc9b0ecbb39a25334fa040a0f036d720cf5bce))

### Improvements

- Replaced `ArrayOwner`, `ArrayLease` and `RentedList` with the `PooledArray` and `PooledList` types. ([69ccb372d](https://github.com/TeamMajdata/MajdataPlay/commit/69ccb372d973bc2fcb0632a8b23adbee02ad6913))
- Added `RawSpriteRenderer` and `RawSpriteMeshBuilder` to draw note sprites from generated meshes. ([6d1e6286d](https://github.com/TeamMajdata/MajdataPlay/commit/6d1e6286d35064f21396cca9e06e48bc0b30a18f))
- Moved tap, hold, touch, touch hold, slide and wifi note rendering onto the raw sprite renderer. ([f7e70be0b](https://github.com/TeamMajdata/MajdataPlay/commit/f7e70be0b34d5fe7f934fbc9005b2ccc0e787557))
- Added a `RadialMask` shader and `TouchHoldMask` material for touch hold masks. ([0740d04ed](https://github.com/TeamMajdata/MajdataPlay/commit/0740d04edfb58b85d8d922650943c080f41232bc))
- Gameplay background brightness is now applied through a `BrightnessAdjust` shader material. ([09d1f78c2](https://github.com/TeamMajdata/MajdataPlay/commit/09d1f78c25ccea57e2adbd7990258f57a0b22e2b))
- Added a `TaskTrackerWindow` editor tool and registered scene, list and IO tasks with the tracker. ([fae730fb6](https://github.com/TeamMajdata/MajdataPlay/commit/fae730fb68ec576b45cd3f4f442008b133c60af6))
- Removed the mask from `TransitionLayer` to reduce overdraw during scene transitions. ([3a7a6f84f](https://github.com/TeamMajdata/MajdataPlay/commit/3a7a6f84fec01095ee128dbb2610d66d50695cac))
- Firework effects now play through a single request-driven `FireworkDisplayer` instead of per-hit instances. ([84783c169](https://github.com/TeamMajdata/MajdataPlay/commit/84783c1690f8ba64424a220ee851ef8d52c2fab8))

### Bug Fixes

- Mine notes are no longer included in the note normal distribution list. ([3e35dc799](https://github.com/TeamMajdata/MajdataPlay/commit/3e35dc7993873147971078f6cef8e4f5820162d5))
- Fixed the radar analysis task not cancelling when the chart level changed. ([c292734d0](https://github.com/TeamMajdata/MajdataPlay/commit/c292734d028c7993688813d82007a93a631fffc1))
- Fixed a HidSharp crash on Linux with the IL2CPP backend. ([d745e5cb7](https://github.com/TeamMajdata/MajdataPlay/commit/d745e5cb7d3adcae369a0f159b73a1bf39e9580c))
- Fixed the display quality setting not being applied on startup. ([0f0ceec43](https://github.com/TeamMajdata/MajdataPlay/commit/0f0ceec439c268b68e1e60a2df71d614bc8947b6))
- Fixed macOS thread id retrieval by using the `pthread_threadid_np` entry point. ([850f3e3ea](https://github.com/TeamMajdata/MajdataPlay/commit/850f3e3eac354d328b1e9e8bde50b64c4946faf5))
- Fixed IO pipe packets being parsed before the full packet had arrived. ([e98d0c69d](https://github.com/TeamMajdata/MajdataPlay/commit/e98d0c69d6f9dc289a05d337cd175a9647206147))
- Fixed the gameplay background rotating twice by removing the extra rotation from the screen rotation setting. ([d2a2ce8be](https://github.com/TeamMajdata/MajdataPlay/commit/d2a2ce8be65a8ee257aa1f7d61cf5f7203fddb4b))
- Removed the forced WASAPI backend in view mode so the configured audio backend is used. ([baab122d5](https://github.com/TeamMajdata/MajdataPlay/commit/baab122d52b475951c1dde413e772ac97a54ec03))

## 2.0.3 (2026-09-18)

### Bug Fixes

- Fixed `Ex` slides resolving to the `v1` slide prefab index, which prevented 1v1 slides from parsing. ([b3f8fb8c2](https://github.com/TeamMajdata/MajdataPlay/commit/b3f8fb8c270564cd506ea4d058875a581701dc1c))

## 2.0.2 (2026-09-13)

### New Features

- Added support for Simai slide codes, including extend slides with parametric paths built from arc, circle and line segments. ([acd295d3f](https://github.com/TeamMajdata/MajdataPlay/commit/acd295d3f878f53ecd412d150936a465ed2e3d28))

### Improvements

- Packed the gameplay effect sprites into a sprite atlas. ([fab8cab4e](https://github.com/TeamMajdata/MajdataPlay/commit/fab8cab4ec425adaf6821d2ffaed35a0d355c9ae))
- Reworked `CustomSkin` to select sprites from a packed atlas instead of individual textures. ([5e8622dc2](https://github.com/TeamMajdata/MajdataPlay/commit/5e8622dc2dd2c02a3b8d5180af29c29c6da642a9))
- Added a `TextureLoader` that decodes textures from memory, including on the thread pool. ([07b1addb2](https://github.com/TeamMajdata/MajdataPlay/commit/07b1addb27909b5d3821895cb4763e3fd397674a))
- Added an `AnimatorMonitorWindow` listing animators, culling modes and animation CPU cost. ([3970103e9](https://github.com/TeamMajdata/MajdataPlay/commit/3970103e9c837fcfbdb781aad2bdf69dec91be26))
- Added a `ButtonAnimationInspector` that previews button animation states in the editor. ([cce9880eb](https://github.com/TeamMajdata/MajdataPlay/commit/cce9880eb84b47dd84344d7d55f07abbc53d699c))
- Delayed stopping the result screen recording by three seconds, only while recording is enabled. ([1eddad46b](https://github.com/TeamMajdata/MajdataPlay/commit/1eddad46b6abf904e28e206b0a3b1a414b87d540))
- Rebuilt the Android build workflow around Fastlane and Gradle with dynamic versioning. ([3cf9e2c25](https://github.com/TeamMajdata/MajdataPlay/commit/3cf9e2c256247eba098bf7f6d1fe0f0ff61653d1))
- Set the Android `targetSdkVersion` to 29 for FOSS builds and 36 for Play builds. ([1d8ea241e](https://github.com/TeamMajdata/MajdataPlay/commit/1d8ea241edca3598fa7d5966a0837f71e32abd74))

### Bug Fixes

- Fixed animator CPU usage at high note density by pooling and resetting hold effect displayers. ([c3423a4bb](https://github.com/TeamMajdata/MajdataPlay/commit/c3423a4bba536e53921e8fdedab2b9d91121b393))
- Manual gameplay start now accepts the accept button or the A4 sensor. ([766a8a413](https://github.com/TeamMajdata/MajdataPlay/commit/766a8a41373811d92bb4d8fde361ed7df4c4dbb8))
- Fixed extend slides with a conditional last arrow spawning an extra arrow at the penultimate pose. ([639d8113d](https://github.com/TeamMajdata/MajdataPlay/commit/639d8113d0ea1f2294a8df6eb3a31dc2886cdca2))
- Fixed a freeze when pressing 3456 shortly after 2367 by disarming shortcuts during scene loading. ([485c6fec2](https://github.com/TeamMajdata/MajdataPlay/commit/485c6fec243a76d76ba5656e90ab43338f709ab9))
- Fixed skip button touch areas not rotating with the gameplay screen. ([d0ef9d5de](https://github.com/TeamMajdata/MajdataPlay/commit/d0ef9d5de33bc172259881db64e677d45c8c5e1b))

## 2.0.1 (2026-08-23)

### New Features

- Added native serial port streams for Windows, Linux and macOS, including hotplug detection for serial and HID devices. ([ac753e1ee](https://github.com/TeamMajdata/MajdataPlay/commit/ac753e1eef920c1b18aa45b4a358686fabe9301c))
- Added pipe-based IO packets so `ButtonRing` and `TouchPanel` devices stream input over a shared pipe. ([7ebe57c3b](https://github.com/TeamMajdata/MajdataPlay/commit/7ebe57c3bb56be2e40de5992a1b882f693dd1a5c))
- Added an experimental global camera that owns the main camera and Cubism render order across scenes. ([d9498b6cf](https://github.com/TeamMajdata/MajdataPlay/commit/d9498b6cfe182428cdd3171678b49492badd7517))
- Added `CurlHttpMessageHandler`, a libcurl-backed HTTP handler with native bindings in the new `MajdataPlay.Net.Curl` assembly. ([98c99ff0a](https://github.com/TeamMajdata/MajdataPlay/commit/98c99ff0a0dc019263515e31066317248466a93d))
- Online song resources can now resume interrupted downloads instead of restarting from the beginning. ([05763e359](https://github.com/TeamMajdata/MajdataPlay/commit/05763e359c72cfa3505cc3ceb4dad96147289b3a))

### Improvements

- Migrated shaders and rendering to URP with separate HQ, LQ and VLQ pipeline assets. ([f4fe7e2e0](https://github.com/TeamMajdata/MajdataPlay/commit/f4fe7e2e08c94695fe72c01c3605cdfcafe46d2a))
- Upgraded the bundled Live2D Cubism SDK to 5-r.5. ([7379c096e](https://github.com/TeamMajdata/MajdataPlay/commit/7379c096eb2718880cdfc55e6bfeb4ec51cb356d))
- Centralized UI button press, hold and click handling into shared components used by every screen. ([883740012](https://github.com/TeamMajdata/MajdataPlay/commit/883740012a9f59f7779c6be9e7bc7724dc64e43f))
- Consolidated FPS, version and runtime information into a single `RuntimeInfoDisplayer`. ([988d8f730](https://github.com/TeamMajdata/MajdataPlay/commit/988d8f73058796844aab46f7def994d93be33fde))
- Added `SharedArrayPool` so network and IO buffers are pooled instead of allocated per operation. ([e14de902d](https://github.com/TeamMajdata/MajdataPlay/commit/e14de902d2057c8dedb941e92c6a86f103976cf1))
- Merged the `MajdataPlay.Net.Curl` assembly into `MajdataPlay.Net` to simplify assembly references. ([a77cfdcd4](https://github.com/TeamMajdata/MajdataPlay/commit/a77cfdcd465a7666949b449d99a5c61d1b0e409a))
- Nightly builds are now published as prereleases. ([2b452e46f](https://github.com/TeamMajdata/MajdataPlay/commit/2b452e46fb601236868427ca049ac8f83c080260))

### Bug Fixes

- Fixed Hold and TouchHold tail judgment so the end grade follows the actual player release time. ([1b4358232](https://github.com/TeamMajdata/MajdataPlay/commit/1b435823209253cc6683986f4758e4d2b6ac524d))
- Fixed Hold and TouchHold notes being stuck in the pressed state during AutoPlay. ([8cf218603](https://github.com/TeamMajdata/MajdataPlay/commit/8cf2186030d994de9173640dfb4ac65619be6f80))
- Fixed the background video renderer staying disabled in normal scenes. ([40278cb85](https://github.com/TeamMajdata/MajdataPlay/commit/40278cb8582225d73183a3b21be07ddfd9e7d7d2))
- Fixed global singletons being destroyed on scene load by marking them `[DontDestroyOnLoad]`. ([ee214a0b2](https://github.com/TeamMajdata/MajdataPlay/commit/ee214a0b24f5e8f3fa1be118fdcfac3e0e459838))
- Fixed UI input state not being reset when switching scenes. ([d63d01de8](https://github.com/TeamMajdata/MajdataPlay/commit/d63d01de83dad8400e0d48a15fbd623327152330))
- Fixed release events being dropped while the button press animation was still playing. ([d56b9b6e0](https://github.com/TeamMajdata/MajdataPlay/commit/d56b9b6e07caf02e3fbe78bcd758cd075ede1b4c))
- Fixed the chart settings menu disappearing when the selected song was outside the working collection. ([93d9ea7fa](https://github.com/TeamMajdata/MajdataPlay/commit/93d9ea7faed62196f8f4ab615d04e1ac4f191e56))
- Fixed audio offset correction not being applied when using `BassSimple`. ([025a5c0ec](https://github.com/TeamMajdata/MajdataPlay/commit/025a5c0ecccffd35761e5fd44a2e802158f5be71))
- Fixed curl response header parsing when a request returns multiple header blocks. ([ce4ce337b](https://github.com/TeamMajdata/MajdataPlay/commit/ce4ce337b2d1e34bd4c07f7a9e5ad2e22c6617e1))
- Fixed curl response streams being disposed twice, which surfaced as disposed-object errors. ([8a79ad149](https://github.com/TeamMajdata/MajdataPlay/commit/8a79ad1491a1aebb455878b9ab9a17c8c797cb18))

## v2.0.0 (2026-08-04)

### New Features

- Added a `Calibrator` scene that measures audio delay from four timed taps and shows the average offset. ([0cb5ea667](https://github.com/TeamMajdata/MajdataPlay/commit/0cb5ea667847b06455e852d89c440924d7f32fbb))
- Added `AndroidRuntime` and `IOSRuntime` with native app status callbacks for background and foreground transitions. ([a7caf96ca](https://github.com/TeamMajdata/MajdataPlay/commit/a7caf96ca3cbd945ddc5e7228076488401fb9707))
- Added an iOS native keyboard bridge so text input uses the system keyboard. ([0f630c184](https://github.com/TeamMajdata/MajdataPlay/commit/0f630c1841abf520e9796763f82425f66b3e4151))
- Added a mobile resource migration updater that upgrades existing V1 asset folders from hash manifests. ([46ac0ae09](https://github.com/TeamMajdata/MajdataPlay/commit/46ac0ae0905b222d3963744bee72b58398f73aa6))
- Added the `MajdataPlay.Diagnostics` assembly with the structured `MajDebug` logging API. ([a53df1bcc](https://github.com/TeamMajdata/MajdataPlay/commit/a53df1bcc0550c4dbcb2bd4d137817680bce3ff6))
- Added a `RuntimeDatabase` asset and a `MajBehaviour` base class for shared runtime state. ([d2d284753](https://github.com/TeamMajdata/MajdataPlay/commit/d2d284753f3cf27dfecdbdf06426d300eb3d0b54))
- Added per-language font selection through `FontLCIDAttribute` and the runtime database. ([ef779a3c9](https://github.com/TeamMajdata/MajdataPlay/commit/ef779a3c906ab44d2b5dbefd5b3d9c4f96d8ebbd))
- Added a configurable gameplay lead-in setting, defaulting to three seconds. ([8b088d5dc](https://github.com/TeamMajdata/MajdataPlay/commit/8b088d5dc9e3719ee9fc32a0977b6f1ceb7356c2))
- Added a triangle grid scene transition effect with an editable `SceneSwitcher` inspector. ([4c309f63a](https://github.com/TeamMajdata/MajdataPlay/commit/4c309f63a6f4a003c28a6a4b36cdc49983418eae))
- Added a looping category carousel to the song list. ([0ee4c0353](https://github.com/TeamMajdata/MajdataPlay/commit/0ee4c035346802361c56f8d0cd8baf2e80e361b2))
- Added a looping settings category carousel with hold-to-repeat navigation. ([f9392f4db](https://github.com/TeamMajdata/MajdataPlay/commit/f9392f4db17a125bbfe28a3b062a69f9282665a6))
- Added random song selection with a dice button and shuffle animation. ([50a4c21df](https://github.com/TeamMajdata/MajdataPlay/commit/50a4c21dfbda4c34ec582154386b7eb1c09ca728))
- Added an animated title screen intro and loop. ([ec533a4bc](https://github.com/TeamMajdata/MajdataPlay/commit/ec533a4bcde37bdb6a3b3c260095fa84433794f5))
- Added animated DX score text and slider transitions on the result screen. ([ffa1f1e20](https://github.com/TeamMajdata/MajdataPlay/commit/ffa1f1e2038481b23beb499a5c382418e42ae727))
- Completed the sort and find scene with localized search and sort options. ([fb4b603dc](https://github.com/TeamMajdata/MajdataPlay/commit/fb4b603dc34e3a3c5330f91ec8fbbaf8c324b2ea))
- Added a list filter indicator that shows the active search keyword. ([9f3519163](https://github.com/TeamMajdata/MajdataPlay/commit/9f35191631bad253b762fb628c6a58b737bc4669))
- Added a hold-to-confirm animation for the favorite button. ([36fedb565](https://github.com/TeamMajdata/MajdataPlay/commit/36fedb5659352e4f6eee3f7fe7081393429f58ea))
- Added touch radius limiting and accidental-touch prevention in the list scene. ([8bd06132d](https://github.com/TeamMajdata/MajdataPlay/commit/8bd06132dcdc0e6cb63c7952974a8fd21613ee4b))

### Improvements

- Smoothed settings item navigation and removed the restore animation. ([5064bb30d](https://github.com/TeamMajdata/MajdataPlay/commit/5064bb30d7fdab656293c017fffd9f07133f1bda))
- Initialized `MajEnv` and `MajDebug` with `RuntimeInitializeOnLoadMethod` instead of scene startup. ([e7bcdda9a](https://github.com/TeamMajdata/MajdataPlay/commit/e7bcdda9a694581dc8bbef0bc1ab7bdfba6da865))
- Reworked note updating around a pooled `NoteComponentInfo` buffer and a shared `NoteComponentUpdater`. ([b786d8b2b](https://github.com/TeamMajdata/MajdataPlay/commit/b786d8b2b9af6bfd4a24c3eaf1196a28c816c4fe))
- Deferred cover and metadata loading while the list is sliding quickly. ([101bfa578](https://github.com/TeamMajdata/MajdataPlay/commit/101bfa578ed8b34068868bb0963c425584e154b6))
- Added a `UnityWebRequest`-backed `HttpMessageHandler` so `HttpClient` works on every platform. ([782a77834](https://github.com/TeamMajdata/MajdataPlay/commit/782a7783437b7b9724272913f18f996ead25e385))
- Reworked the build workflow for iOS and Android versioning, builds and artifact uploads. ([c6ba5a18f](https://github.com/TeamMajdata/MajdataPlay/commit/c6ba5a18f1e5bb21f23f05e9694096e0568ae78a))
- Enabled Burst AOT, Graphics Jobs and dynamic batching to improve performance. ([dfa2cf163](https://github.com/TeamMajdata/MajdataPlay/commit/dfa2cf1639794263cf56bc0c0db6de09dab48537))

### Bug Fixes

- Completed missing translations and localized the empty collection notice. ([7c48031c5](https://github.com/TeamMajdata/MajdataPlay/commit/7c48031c5864ee34f4fb25b55e7e2182c9c4f03e))
- Restored finite category lists in the song list and settings menus. ([b6a6cf962](https://github.com/TeamMajdata/MajdataPlay/commit/b6a6cf962eaec90713f23b3cff4874f22abce3d7))
- Fixed an exception thrown by `ListManager.Awake` during list scene startup. ([4c46025e9](https://github.com/TeamMajdata/MajdataPlay/commit/4c46025e926f0a6032904847f4c196281773174a))
- Muted audio output while the app is in the background. ([55bd49e00](https://github.com/TeamMajdata/MajdataPlay/commit/55bd49e002bf7a9eb139a69b0fe3c4cfbcc0467b))
- Fixed missing glyphs in the Traditional Chinese and Japanese fonts. ([309924796](https://github.com/TeamMajdata/MajdataPlay/commit/3099247963fd7a3b4dcf8745c61d845cdd2e316a))
- Fixed UniTask `UnityWebRequest` calls throwing `UnityWebRequestException`. ([9ba0742b5](https://github.com/TeamMajdata/MajdataPlay/commit/9ba0742b51421109e2854c0bc8b08ace85c0a84e))
- Fixed an index-out-of-range crash in `SlideUpdater`. ([f54f89ad2](https://github.com/TeamMajdata/MajdataPlay/commit/f54f89ad29efe28938c4a62e3caf66ef4c7ede3e))
- Fixed the `SkipVideoDownload` setting being ignored for online songs. ([fb246ccbc](https://github.com/TeamMajdata/MajdataPlay/commit/fb246ccbc51d3a897658928914581a2eb5b48023))
- Fixed WASAPI init failing on some devices by retrying exclusive, shared and raw combinations. ([830878daa](https://github.com/TeamMajdata/MajdataPlay/commit/830878daa63b697c2cbdee7f6162d692c134553f))

## 0.1.53 (2026-06-30)

### New Features

- Added mine note support for tap, hold, touch and touch hold notes. ([c3ff2fc85](https://github.com/TeamMajdata/MajdataPlay/commit/c3ff2fc85e2d68f8dcd2a3d9c8bc0a2f0ef118a9))
- Mine notes now also work on slides and Wi-Fi slides. ([8f88760a3](https://github.com/TeamMajdata/MajdataPlay/commit/8f88760a3ea7589f904a82022ac34641bbec1602))
- Mine notes now play a dedicated sound effect. ([24db92a58](https://github.com/TeamMajdata/MajdataPlay/commit/24db92a5802697bdba01c5685d86c50d28e2b0bc))
- Custom skins can now define sprites for mine note guides and mine hold end points. ([c024dd029](https://github.com/TeamMajdata/MajdataPlay/commit/c024dd0294616b1b995853ca4d614d3ccacba82e))
- Added the `Game.FastPractice` setting that opens the practice menu when 1+2+7+8 are held in game. ([2abc62710](https://github.com/TeamMajdata/MajdataPlay/commit/2abc62710236ec20244839335c328d79eb120c17))
- Added `machine_description.json` to customize the machine name and description sent for QR code authentication. ([6c40a7da4](https://github.com/TeamMajdata/MajdataPlay/commit/6c40a7da49c05faa0ac4652b303b3a9aee8074da))

### Improvements

- Note updaters now avoid virtual method calls, reducing IL2CPP overhead during gameplay. ([13c771363](https://github.com/TeamMajdata/MajdataPlay/commit/13c7713636c4a1ba256381efee4332b0c8cc1865))
- Scores are now stored in a SQLite database, with legacy JSON data migrated on first launch. ([790366aae](https://github.com/TeamMajdata/MajdataPlay/commit/790366aaee44ff5567f929c6c4da35b5eb684069))
- Judgment details now live in a dedicated `JudgeInfoRecords` table instead of a JSON blob. ([948010801](https://github.com/TeamMajdata/MajdataPlay/commit/9480108014afb30ab68828303e0443821d11564c))
- Runtime favorites are now stored in SQLite, migrating the legacy JSON file automatically. ([909a1c8ac](https://github.com/TeamMajdata/MajdataPlay/commit/909a1c8ac48dcf93b261c90da4708c30bfff816a))
- Each-line guides now bind their notes through `EachLineBinding`, removing repeated type checks when spawning. ([d7e36c2f3](https://github.com/TeamMajdata/MajdataPlay/commit/d7e36c2f3e5cf86256e7f6604d19d0fbef3c80ff))
- The build workflow now installs Bundler and Fastlane 2.235.0 and runs Fastlane through `bundle exec`. ([895884e96](https://github.com/TeamMajdata/MajdataPlay/commit/895884e963c615d9eeed0a586a6659e8cabb6155))

### Bug Fixes

- Fixed background and music video rotation in game not following the gameplay screen rotation setting. ([9b2adffb1](https://github.com/TeamMajdata/MajdataPlay/commit/9b2adffb1b06eb2d6874b1f3ffda5dda9c2df339))
- Fixed each-note grouping so mine notes and headless slides no longer count as each members. ([97e1d609a](https://github.com/TeamMajdata/MajdataPlay/commit/97e1d609a1d25d0122ebf7181a404cb14ff7a16c))
- Mine notes now check player input before the mine check, so valid taps are no longer missed. ([1c5e03f3a](https://github.com/TeamMajdata/MajdataPlay/commit/1c5e03f3a7f3138bb57bffe52390f4783bde4188))
- Fixed mine hold and touch hold notes blocking the note judgment queue. ([74c49252e](https://github.com/TeamMajdata/MajdataPlay/commit/74c49252e5c59ba64e97cec77f6799204cae0a98))
- Fixed mine note effects and judgment results across tap, hold and touch notes. ([7144aad16](https://github.com/TeamMajdata/MajdataPlay/commit/7144aad16a52cad4573bb73900e0e6a75e312235))
- Fixed the score database not closing on quit and its tables being created after migration. ([bbb61b379](https://github.com/TeamMajdata/MajdataPlay/commit/bbb61b379ff14c8ee4d29f2d99e044c666170a5e))
- Fixed song cover loading by rewriting the `SKBitmap` to `Texture2D` conversion. ([baa307076](https://github.com/TeamMajdata/MajdataPlay/commit/baa3070769a7e1fcf7c5053f6b3095f0c2ad9185))
- Fixed QR code login failing when the server returns a lowercase `Location` header. ([72e35cefd](https://github.com/TeamMajdata/MajdataPlay/commit/72e35cefd45025687e721190cb42f2aa8e27c19f))
- Fixed Chinese chart level names being clipped in the result textbox. ([b672323e4](https://github.com/TeamMajdata/MajdataPlay/commit/b672323e4d2417946a39577a88efb9bb7ba08bd5))
- Fixed stale login sessions by clearing the web request cookie cache on startup. ([3eff2fab7](https://github.com/TeamMajdata/MajdataPlay/commit/3eff2fab7a0935c431df6a69a885ef7ebc2804e3))

## 0.1.52 (2026-05-13)

### New Features

- Added the `ManualStartGame` setting so the track audio starts only after the 4th button is pressed. ([93957ae43](https://github.com/TeamMajdata/MajdataPlay/commit/93957ae43736d2bc3fe98c7f83fec19543797476))
- Added the `EnableJudgeTimingGauge` setting that plots recent hit timings on a gauge during gameplay. ([1d8bbd9b9](https://github.com/TeamMajdata/MajdataPlay/commit/1d8bbd9b931c8ba24428a6fa5a69b41533bc55ec))
- Added the `EnforceGameFailure` setting to skip or retry a track when a grade, FC or AP condition is met. ([620a71f78](https://github.com/TeamMajdata/MajdataPlay/commit/620a71f7841336a6f3184c79f1361162814e62c7))
- Added the `GameplayScreenRotationAngle` setting to rotate the gameplay screen in 90-degree steps. ([5e9f47e49](https://github.com/TeamMajdata/MajdataPlay/commit/5e9f47e497e87ba8a77697305b945b0772b9b745))
- Added a total achievement display for dan mode on the total result screen. ([88a077de7](https://github.com/TeamMajdata/MajdataPlay/commit/88a077de7d2bef83f9263a046968c275966c5ba1))
- Added cabinet light support for the DAO input device. ([2feead56a](https://github.com/TeamMajdata/MajdataPlay/commit/2feead56a287875e00a5efcd5a36dca57692b1bf))
- Added a GitHub release check on the title screen that reports when a newer version is available. ([b0832e573](https://github.com/TeamMajdata/MajdataPlay/commit/b0832e573507af1d187dd2db2ecf65407753a4e1))
- Added Discord Rich Presence support that reports the current activity. ([1596dac87](https://github.com/TeamMajdata/MajdataPlay/commit/1596dac8703540c82c513292d1c7cea97801ba2f))
- Added online favourite song collections loaded from the server. ([f9e715cc7](https://github.com/TeamMajdata/MajdataPlay/commit/f9e715cc74a948d5c1572b770e9110e7b4b09e06))
- Added secondary and sub-screen info displayers with configurable `BGInfoOption` content. ([e2f355d06](https://github.com/TeamMajdata/MajdataPlay/commit/e2f355d06daf3529a6bd2e2367f14a2036f24582))
- Added a game over animation for track skip and dan mode failures. ([112ab8e19](https://github.com/TeamMajdata/MajdataPlay/commit/112ab8e196db759f4bec9e9359b9afcd0b0d8870))

### Improvements

- Split input handling into `IODetector`, `InputManager` and `OutputManager`, and renamed `LedRing` to `CabinetLed`. ([4798d71a8](https://github.com/TeamMajdata/MajdataPlay/commit/4798d71a8fbb198cc20b5ef41ad043955b8784b1))
- Migrated the legacy `InputField` controls in the login and sort-find screens to TextMeshPro. ([5c7c881bd](https://github.com/TeamMajdata/MajdataPlay/commit/5c7c881bd606263318bc15c13d426cdb64ba3496))
- Added `TMPMarqueeText` so long info texts scroll instead of overflowing. ([c0b53c0b1](https://github.com/TeamMajdata/MajdataPlay/commit/c0b53c0b1c57de9cbffbea8c297c4a21ae743f10))
- Added a translation manager editor window for maintaining the language files. ([2e182d5ac](https://github.com/TeamMajdata/MajdataPlay/commit/2e182d5aca4797e81b385e6a564aca052c876763))
- Updated the GitHub Actions workflows, including moving the macOS runner to `macos-26`. ([e542eba09](https://github.com/TeamMajdata/MajdataPlay/commit/e542eba090235d93c7e399c1602af5f229519575))

### Bug Fixes

- Fixed touch panel input on mobile devices by rebuilding the touch position bitmask handling. ([48119f229](https://github.com/TeamMajdata/MajdataPlay/commit/48119f22958bd9630fc8b0f79306297a86e5e1a0))
- Fixed the dummy LED renderer so the on-screen LED ring shows the current colours. ([49a332d0d](https://github.com/TeamMajdata/MajdataPlay/commit/49a332d0d547a0e7cce05246131bdc44b2cc019e))
- Fixed keyboard input in the login and sort-find screens on macOS. ([ee6af6e3a](https://github.com/TeamMajdata/MajdataPlay/commit/ee6af6e3a2baca7f6813b44cfd8a6e8edf0851b8))
- Fixed DAO HID input on macOS and enabled DAO LED output on non-Windows standalone. ([f98be5663](https://github.com/TeamMajdata/MajdataPlay/commit/f98be5663a96535ce780ad64c9635756ffcc7be8))
- Fixed fullscreen behaviour on macOS through a native presentation bridge. ([300d7463e](https://github.com/TeamMajdata/MajdataPlay/commit/300d7463e9ce64158ba509c0707d650db5fd9b1a))
- Fixed a deadlock in the online API request pipeline. ([70ebcbd9f](https://github.com/TeamMajdata/MajdataPlay/commit/70ebcbd9f7616cf21d7bde78b8c52c1deb4cd6b4))

## 0.1.51 (2026-04-06)

### New Features

- Added chart import from `.zip` and `.adx` archives opened through Android system intents. ([26221475b](https://github.com/TeamMajdata/MajdataPlay/commit/26221475b4c7a3185040f33af166f6b1252455e1))
- Added chart import from archives opened on iOS through the native open-file bridge. ([2c2fcddc0](https://github.com/TeamMajdata/MajdataPlay/commit/2c2fcddc0444c21a8dffe24b96d81803cfc51b35))
- Added auto-login on the login scene when a username and password are configured. ([bd233d41b](https://github.com/TeamMajdata/MajdataPlay/commit/bd233d41b5ec0153ba9f588226bd10553b860063))
- Added optional chart settings that inherit the game setting, starting with a per-chart `SlideSkipping`. ([a2bdf1c7a](https://github.com/TeamMajdata/MajdataPlay/commit/a2bdf1c7a86834c2823d779c7d34ab9f8105e1a3))
- Added volume options for the hanabi effect and exnote. ([a5678d63a](https://github.com/TeamMajdata/MajdataPlay/commit/a5678d63a50b731f4a7f982c38267bec3e78dc36))
- Added a `(-N)` plain Perfect sub-count under the result Perfect count. ([e5842e4d8](https://github.com/TeamMajdata/MajdataPlay/commit/e5842e4d8fd96d26fbaae5f831bf4c72f3fbd0b4))
- Displayed 2550/2500 break perfect counts in the result note table. ([ebb81715a](https://github.com/TeamMajdata/MajdataPlay/commit/ebb81715ab664c923f1b391fed4bc9849a049d4b))

### Improvements

- Reworked the iOS CI workflow with fastlane code signing, provisioning and TestFlight changelogs. ([54061bd30](https://github.com/TeamMajdata/MajdataPlay/commit/54061bd3093aa0f5f1f90a63beaf4679b49ef0a9))
- Added an install section with store badges to the README. ([f6ac3425f](https://github.com/TeamMajdata/MajdataPlay/commit/f6ac3425f31a1bfe59b0e9e3ba73e9a9920bece4))
- Localized setting option names and descriptions and simplified `DescriptionAttribute` to a single string. ([910d25587](https://github.com/TeamMajdata/MajdataPlay/commit/910d25587ec6d7ae3286f9f8a003f01c8363f9d3))
- Added SFX preview playback while adjusting volume options. ([312a3b142](https://github.com/TeamMajdata/MajdataPlay/commit/312a3b142b20a97d9a7b31cb75acbfe5b9adbf09))
- Made the iOS native keyboard retry initialization after read errors instead of stopping. ([263eebc74](https://github.com/TeamMajdata/MajdataPlay/commit/263eebc742aefcd77a8bbd86d7045b97a116f2ec))
- Added login scene hints for missing credentials and avatar downloads. ([e53912481](https://github.com/TeamMajdata/MajdataPlay/commit/e53912481ef16384ed9bd7a11af170250a0b105b))

### Bug Fixes

- Fixed the practice end-time control reading the wrong sensor area. ([0f15438d1](https://github.com/TeamMajdata/MajdataPlay/commit/0f15438d1ff4df0762b612f29726ddf55ae756ca))
- Fixed online data locks being awaited with cancellation instead of polling `Task.WhenAny`. ([af24d0f46](https://github.com/TeamMajdata/MajdataPlay/commit/af24d0f46876eed57bb13d070fdbc1ce4d318ba3))
- Fixed the online song detail cover loader falling back to the empty cover instead of the cached cover. ([dd9930a65](https://github.com/TeamMajdata/MajdataPlay/commit/dd9930a659cc81da669c10d054319baaab8894fd))
- Fixed recursive auto-login by disabling auto-login after a failed attempt. ([eb8b89366](https://github.com/TeamMajdata/MajdataPlay/commit/eb8b89366120c542572f3d25c62bf74c2b735660))
- Fixed `UnityAudioSample` URL encoding so audio paths with spaces or `+` load correctly. ([9260add33](https://github.com/TeamMajdata/MajdataPlay/commit/9260add3334c162de57c89e79a2095730e26d039))
- Fixed classic judgement mode slides using the wrong length constant and judge windows. ([46312b05b](https://github.com/TeamMajdata/MajdataPlay/commit/46312b05b20de23ea00f9233d68ca08f21e2263a))
- Fixed classic judgement mode hold autoplay and hold effect display. ([7457f2783](https://github.com/TeamMajdata/MajdataPlay/commit/7457f27833a041ed84298d33e491d64eba36e9a7))
- Fixed chart import from archive while the game is already running. ([11bb7508d](https://github.com/TeamMajdata/MajdataPlay/commit/11bb7508d74af26f8574406b8004a57496d883da))
- Fixed the FiNALE 100- achievement rate using the current note base score instead of the total. ([728dad52a](https://github.com/TeamMajdata/MajdataPlay/commit/728dad52a856d5f16dbc78cc947e31e76418d1d1))

## 0.1.50 (2026-03-19)

### Improvements

- Updated the bundled Un4seen.Bass native libraries. ([02f6cbf2e](https://github.com/TeamMajdata/MajdataPlay/commit/02f6cbf2e6b21743068432bed602a7f74a5fca6e))
- Removed leftover debug logging from the iOS native keyboard initialization. ([deb2f0579](https://github.com/TeamMajdata/MajdataPlay/commit/deb2f0579068024121a7d33b885b3166377e90a3))

### Bug Fixes

- Fixed automatic audio offset correction not applying in Practice mode. ([7352e9cb9](https://github.com/TeamMajdata/MajdataPlay/commit/7352e9cb9d0dfea0cd26238ee680079054d8cdd9))
- Fixed invalid scores being uploaded when mods were enabled. ([66b4c780a](https://github.com/TeamMajdata/MajdataPlay/commit/66b4c780a8c5e37e42a2c4056555cfca82a6f001))
- Fixed the touch radius options using a `-5` to `5` range instead of `0` to `2`. ([3934f33bd](https://github.com/TeamMajdata/MajdataPlay/commit/3934f33bd3007fe767dac7f1fc9aab97776106ca))

## 0.1.49 (2026-03-18)

### New Features

- Replaced the single `Audio.Channel.Main` option with separate volumes for the front, center/LFE, side and rear speaker groups. ([6186e3da2](https://github.com/TeamMajdata/MajdataPlay/commit/6186e3da20188305d8bb1551505f6529b302f9a5))
- BGM and SFX now pause automatically when the application loses focus on Android and iOS. ([d9de07acb](https://github.com/TeamMajdata/MajdataPlay/commit/d9de07acbe93f5ff2b061cfb83715a7849127d25))
- Added keyboard, gamepad and button-ring input support on Android and iOS. ([9f0f57be1](https://github.com/TeamMajdata/MajdataPlay/commit/9f0f57be106429fc94ff55d1e62f7b1735bcb633))
- Added a native iOS keyboard for text input such as the login screen. ([67de3918c](https://github.com/TeamMajdata/MajdataPlay/commit/67de3918cb9bf5a6af258313ee7ce647eb12e8a6))
- Added fetching of the player's own MajNet scores from the API endpoint. ([05bba358a](https://github.com/TeamMajdata/MajdataPlay/commit/05bba358a4d466c1ac569ff18340b7491ea70506))
- Added `ScreenScale` and `SubDisplayScale` settings with live adjustment of `MainScreenPos`. ([eacc50099](https://github.com/TeamMajdata/MajdataPlay/commit/eacc500995252525e70d439864c724426a3ea551))
- Added sorting the song list by rank, with a new listing style on the sort screen. ([4b0fba8ea](https://github.com/TeamMajdata/MajdataPlay/commit/4b0fba8ea941daeac9db85f340deb4ce884ba065))
- Default charts and skins are now extracted from streaming assets on first launch. ([99fbc99c1](https://github.com/TeamMajdata/MajdataPlay/commit/99fbc99c114b10262a64982acd3dd6250177b171))
- Added PDX `ExclusiveTouch` support with automatic manufacturer detection for Nov touch panels. ([e8040227f](https://github.com/TeamMajdata/MajdataPlay/commit/e8040227fdfc0f1b3930d1bcb754f00cd999813e))
- Added an iOS native settings bundle for online features, API endpoints and caching. ([5be1a2a29](https://github.com/TeamMajdata/MajdataPlay/commit/5be1a2a2911f5ff474ce63fee7ce150e320f71bf))
- Added support for the simai `&mv_seek`, `&mv_wait`, `&demo_seek` and `&demo_len` commands. ([779e7f822](https://github.com/TeamMajdata/MajdataPlay/commit/779e7f82247f2c125db6de7242f886986620a3b8))

### Improvements

- Bundled BASS native libraries for macOS, Linux and iOS, and moved ManagedBass to a submodule. ([f512c5407](https://github.com/TeamMajdata/MajdataPlay/commit/f512c5407272a03925e0ca72fe1be98233271d63))
- Consolidated the SkiaSharp native libraries for Windows, Linux, Android and iOS under `Assets/Plugins/SkiaForUnity`. ([fe74da71b](https://github.com/TeamMajdata/MajdataPlay/commit/fe74da71b0712a6796fbe5188f840efaa6587ee3))
- Reworked the GitHub Actions workflow for multi-platform builds with `Library` caching and nightly releases. ([5f233f601](https://github.com/TeamMajdata/MajdataPlay/commit/5f233f60145a6ce9689d8e060597e6215b857c5a))
- The settings screen now builds its options from attribute-driven enumerators in `MajdataPlay.Settings`. ([7d2a59ba5](https://github.com/TeamMajdata/MajdataPlay/commit/7d2a59ba51ad1a6b10d6eccf21be4af307444e10))
- Reworked localization around the new i18n system and refreshed all four language files. ([ec83d8868](https://github.com/TeamMajdata/MajdataPlay/commit/ec83d886828251fb843a2876d106783da154d512))
- Cut note rendering allocations with pooled `ArrayOwner` and `RentedList` buffers and a faster `SlideBase` fade-in. ([52af54aad](https://github.com/TeamMajdata/MajdataPlay/commit/52af54aadf6e2d412513c84c497ab5be47a71714))

### Bug Fixes

- Fixed crashes when loading charts in random modes or with chart rotation enabled. ([8d8f3f5f3](https://github.com/TeamMajdata/MajdataPlay/commit/8d8f3f5f3abb2b2fa34436d1e3095e73f282bcd3))
- Fixed favourites keeping null references after rescanning the chart library. ([fa029a2d2](https://github.com/TeamMajdata/MajdataPlay/commit/fa029a2d290bf36620d396b52512189bbb31c252))
- Fixed touch input on Android and iOS. ([0f65532a5](https://github.com/TeamMajdata/MajdataPlay/commit/0f65532a516914a435409aeca1ac1799d7ebaa28))
- Fixed the TouchHold judgment text level being ignored by adding a dedicated `TouchHoldEffect`. ([2d2653653](https://github.com/TeamMajdata/MajdataPlay/commit/2d2653653c0aac8d3943fd96d8c47b5bbf5d05de))
- Fixed audio output falling back to `Front` when the configured channel count is unsupported. ([1909b62aa](https://github.com/TeamMajdata/MajdataPlay/commit/1909b62aabf969e6b39626bf2f28ef19968bec78))

## 0.1.0-rc47 (2026-02-02)

### Improvements

- Updated the bundled `MajSimai` package to 2.0.6. ([a53faf740](https://github.com/TeamMajdata/MajdataPlay/commit/a53faf740892665307dc615d13685670a9dacba6))
- Updated the Traditional Chinese localization. ([417f6421c](https://github.com/TeamMajdata/MajdataPlay/commit/417f6421c4a01ad1ebde14115aa652bcc7f559f3))

### Bug Fixes

- Fixed touch hold sound effects continuing to play after leaving a song. ([0c5d90c27](https://github.com/TeamMajdata/MajdataPlay/commit/0c5d90c270ea1aa45156abab45818f9241634049))
- Fixed classic hold judging by extending the body check range and ignoring input before the head is judged. ([7c7771b2e](https://github.com/TeamMajdata/MajdataPlay/commit/7c7771b2e65ca26989b1223215667bf795edbbc7))

## 0.1.0-rc46 (2026-01-28)

### Bug Fixes

- Fixed hold and touch-hold body checks running only after the head was judged, which skipped hold effects. ([60596cb91](https://github.com/TeamMajdata/MajdataPlay/commit/60596cb91d2988a6aa8414ec86c6b2ec7c866d1f))
- Fixed practice mode leaving `Mod.PlaybackSpeed` modified after exit and rounded the speed to two decimals. ([1bb11e3d5](https://github.com/TeamMajdata/MajdataPlay/commit/1bb11e3d5f0caed5e0c7e89715d65328b7fe17cc))

## 0.1.0-rc45 (2026-01-28)

### New Features

- Added a `.nomedia` flag file in the Android storage root so the system media scanner ignores chart files. ([6ef734dbb](https://github.com/TeamMajdata/MajdataPlay/commit/6ef734dbbf109d2d869799d6cfb776de14f5ed8c))
- Logging in from the list now refreshes the song collection in the background before returning to it. ([80028ab0f](https://github.com/TeamMajdata/MajdataPlay/commit/80028ab0f054a45ae0ef5d1e8f61f7613a46e3fa))

### Bug Fixes

- Fixed break slide bars receiving the break material at creation; it is now applied when the bar finishes fading in. ([012084313](https://github.com/TeamMajdata/MajdataPlay/commit/0120843131eb3a16948cb5d255ee61c017a7bc49))

## 0.1.0-rc44 (2026-01-13)

### Bug Fixes

- Fixed online features on IL2CPP builds by treating `POST` responses as successful and accepting `201`/`202` status codes. ([56756eb1b](https://github.com/TeamMajdata/MajdataPlay/commit/56756eb1ba41196c123a323d01904b189be36336))
- Fixed the in-game time display rendering four-digit milliseconds instead of three. ([f10a46362](https://github.com/TeamMajdata/MajdataPlay/commit/f10a46362feb6782906e529c1ba387b16e4ea9bf))
- Fixed the title screen opening Login instead of List when online features are disabled. ([0f8aa5a0b](https://github.com/TeamMajdata/MajdataPlay/commit/0f8aa5a0b3039dbc661bc9a5699d18f1030f262e))

## 0.1.0-rc43 (2026-01-04)

### New Features

- Added support for `track.opus` and `track.aac` chart audio, with architecture-specific `bassopus` and `bass_aac` plugin loading. ([2d7476acd](https://github.com/TeamMajdata/MajdataPlay/commit/2d7476acd85765f9126045188a49f24805c4d895))

### Improvements

- Chart scanning now matches `maidata.txt`, `track.*`, cover and video file names case-insensitively. ([9ff2cc59f](https://github.com/TeamMajdata/MajdataPlay/commit/9ff2cc59fc5ab32f2c8faa360564e5a6244a7e25))
- Song covers, audio tracks and chart analysis results are now cached through weak references so unused assets can be collected. ([9554dc19b](https://github.com/TeamMajdata/MajdataPlay/commit/9554dc19b5f08d4d269d0ae95f3b43a72664648c))

### Bug Fixes

- Fixed a single unparsable chart aborting the whole collection scan; failures are now logged and skipped. ([b285eda2a](https://github.com/TeamMajdata/MajdataPlay/commit/b285eda2a438abf9f6ce0d00a409006c191c3bc8))
- Login failures now show localized messages for timeouts, incorrect credentials and unknown errors. ([af9117563](https://github.com/TeamMajdata/MajdataPlay/commit/af911756370e20d25d8476e4452fce2818b91a57))
- Fixed the break slide end sound playing on non-perfect judgments; it now only plays on `Perfect`. ([1d86ec633](https://github.com/TeamMajdata/MajdataPlay/commit/1d86ec63353f517c117b71c2294862031ede4bfc))

## 0.1.0-rc42 (2026-01-03)

### Bug Fixes

- Fixed local and guest plays still sending likes and scores to the server. ([bb3410af4](https://github.com/TeamMajdata/MajdataPlay/commit/bb3410af4d75c745fabb44ce3bb6cf12f71532c3))
- Fixed API endpoints from `settings.json` being dropped by deduplicating them by URL on load. ([4bdbabe72](https://github.com/TeamMajdata/MajdataPlay/commit/4bdbabe722ce117855ba8be60e9bc7cd72ed66ea))

## 0.1.0-rc41 (2026-01-03)

### New Features

- Added manual score reposting from the result screen. ([24cf580ef](https://github.com/TeamMajdata/MajdataPlay/commit/24cf580ef8811a89acb237d1abc5dcb37ea30609))
- Added an error icon when the login QR code cannot be generated. ([cc3ba11be](https://github.com/TeamMajdata/MajdataPlay/commit/cc3ba11bef0da419f27d2adb8b8b76f84fc37012))

### Improvements

- Added localized text for the like and score upload states, including session expiry. ([ad7b55ad6](https://github.com/TeamMajdata/MajdataPlay/commit/ad7b55ad6fa6ace2b549cbd1143ba1f66725d70a))
- Added per-endpoint runtime config caching the avatar and clearing it when the session is dead. ([b876ce513](https://github.com/TeamMajdata/MajdataPlay/commit/b876ce513d54c5606e1bbefc643e7ffd0dc8c32c))
- Improved LED ring handling with download progress feedback and updates from the LED device loop. ([4b07acff9](https://github.com/TeamMajdata/MajdataPlay/commit/4b07acff9b77d16e3e9f55206036402b7147d044))

### Bug Fixes

- Fixed like and score uploads by moving them into `Online` with retries and per-request locks. ([9c94407ed](https://github.com/TeamMajdata/MajdataPlay/commit/9c94407ed0c49108e0fb0f805bb860d578ee29b5))
- Fixed chart analysis continuing after leaving the list by linking it to the scene cancellation token. ([99e2acd32](https://github.com/TeamMajdata/MajdataPlay/commit/99e2acd3248527c0595ee1d1348274a05072b0ca))
- Fixed short holds sticking to the outer ring in the modern judge style. ([5cac5deca](https://github.com/TeamMajdata/MajdataPlay/commit/5cac5deca8aa0430a7af760b31362b2be80b4a25))

## 0.1.0-rc40 (2026-01-03)

### New Features

- Added an in-memory cache for user avatars downloaded from the online API. ([008bf6bac](https://github.com/TeamMajdata/MajdataPlay/commit/008bf6bacf1f54d8e5b6f1fb915141bc4fe24642))

### Bug Fixes

- Fixed an exception when the user info panel was shown without a signed-in account. ([081fb627a](https://github.com/TeamMajdata/MajdataPlay/commit/081fb627a1b19f028d780c310dda64030392121a))

## 0.1.0-rc39 (2026-01-03)

### New Features

- Added a user info panel showing the signed-in account on the list and result screens. ([fc49e17ed](https://github.com/TeamMajdata/MajdataPlay/commit/fc49e17edc2fd7477958855f722008802c125b46))
- Added an inactivity timer that returns to the `Login` scene after five minutes without input. ([50395a472](https://github.com/TeamMajdata/MajdataPlay/commit/50395a47239c4c264b2826a5fbe4b5f6b6e933b9))

### Improvements

- Changed `CheckLoginAsync` to return the user summary so callers can display the account. ([648b6e02e](https://github.com/TeamMajdata/MajdataPlay/commit/648b6e02edb6dc0790c08fe9b83dc678b85d3564))
- Improved the QR-code login screen input handling and added the related translations. ([8f66a22c1](https://github.com/TeamMajdata/MajdataPlay/commit/8f66a22c12ddb0dde93ba354822e159ca277e5cf))
- Moved online chart list fetching into `Online` and dropped the duplicated IL2CPP request path. ([48dc0d036](https://github.com/TeamMajdata/MajdataPlay/commit/48dc0d036ddc3b78765b63aa70721c675fa20491))

### Bug Fixes

- Fixed repeated logout attempts by skipping the inactivity check once the scene is exiting. ([18529d5a6](https://github.com/TeamMajdata/MajdataPlay/commit/18529d5a605324725e7548290849a6c65812ed89))
- Fixed the song list background music continuing to play on the login screen. ([34edc68ae](https://github.com/TeamMajdata/MajdataPlay/commit/34edc68aeb951ae4c07cfac19c46856ce82c7a69))
- Fixed score uploads triggering another login request. ([1d2616403](https://github.com/TeamMajdata/MajdataPlay/commit/1d26164038eb69cb0e9f51e38f5af33c90661c15))

## 0.1.0-rc38 (2026-01-03)

### Bug Fixes

- Fixed QR-code login by polling the auth check endpoint and revoking the request when cancelled. ([4e33ea5f6](https://github.com/TeamMajdata/MajdataPlay/commit/4e33ea5f60e58a09fac7cfbea3ee9f9f5d113f2d))

## 0.1.0-rc37 (2026-01-03)

### Bug Fixes

- Fixed a login deadlock by removing the nested endpoint statistics lock in `Online`. ([cf6bf4b80](https://github.com/TeamMajdata/MajdataPlay/commit/cf6bf4b8036a1a3ae961d1b83dd0144a86e9c670))

## 0.1.0-rc36 (2026-01-03)

### New Features

- Added a dedicated `Login` scene that signs in to an online API endpoint with a password or a QR code. ([fd520a65f](https://github.com/TeamMajdata/MajdataPlay/commit/fd520a65fbee8b7e35de7094a74ebe8b47e988cf))
- Added an online heartbeat that keeps the session alive outside gameplay. ([f3e33a76a](https://github.com/TeamMajdata/MajdataPlay/commit/f3e33a76a15670af5f25f069241304680dda9fcb))
- Added logging out from the song list, which returns to the `Login` scene. ([59d8c2d35](https://github.com/TeamMajdata/MajdataPlay/commit/59d8c2d3541fe563061b1bde2c67ecf236c176f8))
- Added `NetAuthMethodOption` so each API endpoint declares how players authenticate. ([12fe6905e](https://github.com/TeamMajdata/MajdataPlay/commit/12fe6905e8b20c05b27ee82d5e6f48d16f61d530))
- Added `AuthCheckAsync` for polling whether a machine auth request was approved. ([f03a88ce4](https://github.com/TeamMajdata/MajdataPlay/commit/f03a88ce4dc3190abad9695eb0d373222626418b))
- Added Opus and AAC audio playback support for the Bass backend. ([b0b7d3dbb](https://github.com/TeamMajdata/MajdataPlay/commit/b0b7d3dbb6ad0ddc84c8970dd50da26ec6a3461f))

### Improvements

- Reworked `Online` requests to return `EndpointResponse` instead of throwing for expected failures. ([27d3c0c03](https://github.com/TeamMajdata/MajdataPlay/commit/27d3c0c03cebef019549be4bfb1e707893c8d309))
- Added response headers and `TryDeserialize` to `EndpointResponse`. ([fff263be4](https://github.com/TeamMajdata/MajdataPlay/commit/fff263be47651bd6d445d284375e6447734a1002))
- Refactored `AudioManager` music loading into a shared `LoadMusic` path with a `normalize` option. ([2460faf2c](https://github.com/TeamMajdata/MajdataPlay/commit/2460faf2c9c29958f3433835efbdb967364877d8))
- Reduced per-frame input overhead by copying button and touch state with spans under a `SpinLock`. ([b5608ab07](https://github.com/TeamMajdata/MajdataPlay/commit/b5608ab07c559a10ef4511d51e464f9c7ea90775))
- Sent the MajdataPlay user agent to the Bass network stack. ([3de22a4f5](https://github.com/TeamMajdata/MajdataPlay/commit/3de22a4f50c2a83989365ce58dc0026b133ce7e4))

### Bug Fixes

- Fixed likes and score posting staying enabled when the endpoint authentication method is `None`. ([efa3a1536](https://github.com/TeamMajdata/MajdataPlay/commit/efa3a15361d0ead5afcf0e392a09281707ebcd2d))
- Fixed online asset downloads never reporting full progress. ([ad42d3444](https://github.com/TeamMajdata/MajdataPlay/commit/ad42d344472ce800a05a73142e8c56cd99188d7b))

## 0.1.0-rc35 (2025-11-03)

### New Features

- Added returning to the `Practice` scene after exiting a practice session. ([63a231822](https://github.com/TeamMajdata/MajdataPlay/commit/63a231822360880c24495d8472a56a698475448f))

### Improvements

- Updated `MajSimai` to 2.0.4. ([ed9f9e48d](https://github.com/TeamMajdata/MajdataPlay/commit/ed9f9e48d9c0ca5b212c7ca147e91a529ea29212))

### Bug Fixes

- Fixed `HttpException` not carrying the request URL of the failed online request. ([c643bccaf](https://github.com/TeamMajdata/MajdataPlay/commit/c643bccafd54328b7fefae7e3aba3242b6108530))
- Fixed Android audio time correction running while the audio sample was paused. ([2ca888af5](https://github.com/TeamMajdata/MajdataPlay/commit/2ca888af55b7d55b11c0684f82c9aabbc23583ca))
- Fixed the practice playback speed title using the wrong localization key. ([5ce804b92](https://github.com/TeamMajdata/MajdataPlay/commit/5ce804b925f0ed2be4fd6de167f2a5385c401d42))
- Fixed the 5.1 mixing matrix being selected for the wrong channel count. ([0edd61742](https://github.com/TeamMajdata/MajdataPlay/commit/0edd6174266c15594982adf66021a4b7c4fb7523))

## 0.1.0-rc34 (2025-11-03)

### New Features

- Added a `Led.Brightness` setting that scales the RGB values sent to the LED device. ([33a58b024](https://github.com/TeamMajdata/MajdataPlay/commit/33a58b02496f210de1709759bc19d65b047223b4))
- Added SHA-256 integrity verification for downloaded online chart assets. ([283c99090](https://github.com/TeamMajdata/MajdataPlay/commit/283c99090e889a994926e0ff010848cfe7d80719))

### Improvements

- Removed the `Contest` entry from the default API endpoints. ([8d0a59154](https://github.com/TeamMajdata/MajdataPlay/commit/8d0a59154dec1a2df1bd764ed00d30925cef19c5))

### Bug Fixes

- Fixed Android gameplay timing drifting when the audio clock falls behind the chart. ([09d4b5a12](https://github.com/TeamMajdata/MajdataPlay/commit/09d4b5a1257a55e3df03c60c665b32a4b34cd718))
- Fixed `Online` JSON handling under IL2CPP by reusing a single `JsonSerializerSettings` instance. ([ff79b8b67](https://github.com/TeamMajdata/MajdataPlay/commit/ff79b8b67d85971fe95fdc0c3bd0abc6bbf1bfef))

## 0.1.0-rc33 (2025-11-03)

### New Features

- Added a SHA-256 integrity check for downloaded online song files. ([2795904ae](https://github.com/TeamMajdata/MajdataPlay/commit/2795904ae72449c5604647f3f8b9ff1a6c2b66ed))

### Improvements

- The build workflow now only builds the `Release` configuration. ([42b6f838c](https://github.com/TeamMajdata/MajdataPlay/commit/42b6f838c0a1c78b3a4a527c2fea6f434f8aceae))

### Bug Fixes

- Fixed online song detail deserialization and comment author display. ([e33691bf5](https://github.com/TeamMajdata/MajdataPlay/commit/e33691bf5be47bc22c591c64e691f1e4c2fa4cb2))

## 0.1.0-rc32 (2025-10-23)

### New Features

- Added Android BASS device period and buffer length settings to reduce audio latency. ([b84e5b5f4](https://github.com/TeamMajdata/MajdataPlay/commit/b84e5b5f4d3522f79b76d72d097158a093019bde))

### Improvements

- Updated the `Majplay` documentation deck. ([ebda576ee](https://github.com/TeamMajdata/MajdataPlay/commit/ebda576ee8351e353f8e215ff70a683b4f88bdb4))

### Bug Fixes

- Fixed autoplay for hold and touch-hold notes. ([f52eee038](https://github.com/TeamMajdata/MajdataPlay/commit/f52eee038278bbacabd0438f42b2f82ff5fdeb96))
- Fixed `DJAuto` on Android by merging button clicks into sensor clicks. ([c86d67782](https://github.com/TeamMajdata/MajdataPlay/commit/c86d67782d4a68f1fb47108ae1ff56699b9c2bff))
- Fixed the hold body check range boundary for short holds and touch holds. ([44bdf72c4](https://github.com/TeamMajdata/MajdataPlay/commit/44bdf72c49c9c2ca2265063e2f7f7ea54bada6e8))
- Removed invalid `using` directives from `BassAudioSample`. ([fe47775fb](https://github.com/TeamMajdata/MajdataPlay/commit/fe47775fb4c3bef195655748b7f1590af42f8e75))

## 0.1.0-rc31 (2025-10-22)

### New Features

- Added 3, 4, 6 and 8 channel audio output support. ([3b545ad58](https://github.com/TeamMajdata/MajdataPlay/commit/3b545ad584b3143f32b3972df2bb0d96a70f3c82))
- Split audio settings into `Wasapi` and `Asio` groups with configurable buffer size, period and sample rate. ([48d61949c](https://github.com/TeamMajdata/MajdataPlay/commit/48d61949c5c874c71a128e2a5d13e56ce3d47160))

### Improvements

- Updated the `MajSimai` package to 2.0.3. ([32f3f2b26](https://github.com/TeamMajdata/MajdataPlay/commit/32f3f2b26b7d0b75cf5488e1bcfd0c887193b4dc))
- Added `SimaiChart.AddOffset` to shift note and comma timings, used to apply chart offsets. ([f0a9d74a3](https://github.com/TeamMajdata/MajdataPlay/commit/f0a9d74a3e59506d4083fd20b6130669cd9c0540))

### Bug Fixes

- Fixed autoplay for tap, hold, touch and touch-hold notes. ([1cd731f43](https://github.com/TeamMajdata/MajdataPlay/commit/1cd731f4313144da2757f76faf39359f6174d40f))
- Fixed a Simplified Chinese translation string. ([c91ec8b45](https://github.com/TeamMajdata/MajdataPlay/commit/c91ec8b45667830866e8461f9777b01f67d7237d))
- Fixed `BassSimpleAudioSample` passing the speaker flag to the wrong BASS call. ([090ef33b9](https://github.com/TeamMajdata/MajdataPlay/commit/090ef33b9a553d8c169e08a7d31efe22a8674509))
- Fixed `LedCommonUpdateFunction` not resetting its elapsed time on a new `LinearTo` call. ([78887068a](https://github.com/TeamMajdata/MajdataPlay/commit/78887068a38d1d5be14a5cae4d4c3d9ee5ca488f))

## 0.1.0-rc30 (2025-10-12)

### New Features

- Android now stores user data under `/sdcard/Documents/MajdataPlay`. ([693fca814](https://github.com/TeamMajdata/MajdataPlay/commit/693fca81493ba844754f251c263bf45db10c4f68))
- Added a `UnityWebRequestFactory` used by the online song detail and list requests. ([211a38266](https://github.com/TeamMajdata/MajdataPlay/commit/211a38266c065c83e8f857141358695d7227fa6b))
- Added a proxy server setting for online requests. ([24fa3138f](https://github.com/TeamMajdata/MajdataPlay/commit/24fa3138f3a1fd217212eb39d4dfd6ff95477f1a))
- Added a `DebugLevel` setting that controls log verbosity. ([ff7683c65](https://github.com/TeamMajdata/MajdataPlay/commit/ff7683c6532e08e3102c16c27382c792c9d0213d))
- Added a 1% low frame time readout to the FPS displayer. ([18631556a](https://github.com/TeamMajdata/MajdataPlay/commit/18631556a6f0143340b0a2ded14171d70ee40a44))

### Improvements

- Removed redundant null and bounds checks in game buffers and displayers for IL2CPP. ([b1dd2d228](https://github.com/TeamMajdata/MajdataPlay/commit/b1dd2d2285726400d1e4cb310a0d9a9c4f659291))
- Reduced per-frame GC allocations in the game scene UI and note effect pools. ([e313710c2](https://github.com/TeamMajdata/MajdataPlay/commit/e313710c20e97eed57d8a0cdc9da39190498b186))
- Enabled pixel-perfect rendering on the `CanvasTemplate` canvases. ([74c3a1608](https://github.com/TeamMajdata/MajdataPlay/commit/74c3a160801423cbd4e7c6236295b812ed644409))
- Stripped unnecessary note effect objects from the effect displayers. ([98c9fb583](https://github.com/TeamMajdata/MajdataPlay/commit/98c9fb583921a54682dbfac3d2d3fb3a965b010d))
- Removed the unused `NoteLoader.SLIDE_AREA_STEP_MAP` table. ([5c8edac2e](https://github.com/TeamMajdata/MajdataPlay/commit/5c8edac2e4a39e3d5f3b0c3ca31fb7ac5ca89df8))
- Touch notes now fade in three frames earlier. ([4f9f34288](https://github.com/TeamMajdata/MajdataPlay/commit/4f9f34288f406c6e67132c81f66b6d1b0cd6b391))

### Bug Fixes

- Fixed tap and touch notes not being judged correctly in extreme cases. ([76274193a](https://github.com/TeamMajdata/MajdataPlay/commit/76274193a958b1c49a665e446e1665425b9f9405))
- Fixed inverted connector-slide conditions in `SlideBase` judgment and finishing. ([9c59feec7](https://github.com/TeamMajdata/MajdataPlay/commit/9c59feec795e0c414a4579d6f690a0f6fda4b91d))
- Fixed slides checking more than two sensor areas per frame. ([cedd431c9](https://github.com/TeamMajdata/MajdataPlay/commit/cedd431c9eaf5adccc29dd4cbb9e2ca937c3a88e))
- Fixed the BASS WASAPI and ASIO callbacks under IL2CPP. ([d491448b6](https://github.com/TeamMajdata/MajdataPlay/commit/d491448b6efe30ad12edb835b9e780f03b72732d))
- Fixed unrecognized 404 responses from the online API. ([1b57a3692](https://github.com/TeamMajdata/MajdataPlay/commit/1b57a3692a1d24e706be5cb0455cbf84049f9089))
- Removed a `UnityEditor` using that broke player builds in `HttpException`. ([b3a54cb50](https://github.com/TeamMajdata/MajdataPlay/commit/b3a54cb500d59e1283245ba19145a22e283916fc))

## 0.1.0-rc27 (2025-10-07)

### New Features

- Added multi-click support for the Android touch panel. ([eeecbc41a](https://github.com/TeamMajdata/MajdataPlay/commit/eeecbc41aade67c55575cccec16c8516b55ec633))

### Improvements

- Switched the Windows build to the Mono scripting backend. ([e9d8ea012](https://github.com/TeamMajdata/MajdataPlay/commit/e9d8ea012cb1bc4ea69b5e926e9964caa890e7de))
- Android builds now target both ARMv7 and ARM64 and emit one APK per CPU architecture. ([877db65ae](https://github.com/TeamMajdata/MajdataPlay/commit/877db65ae0c783f9c69635fa52521d46c7f4b7bb))
- Added OpenGLES3 as a fallback graphics API on Android. ([7e293ed15](https://github.com/TeamMajdata/MajdataPlay/commit/7e293ed15e0dde07f9f1947a0e9f1d2513151c56))
- Migrated JSON serialization from `System.Text.Json` to `Newtonsoft.Json`. ([13a51b777](https://github.com/TeamMajdata/MajdataPlay/commit/13a51b77790e74a4b61ef08b398e6d638d43c52e))
- Moved `ManagedBass` from a bundled NuGet package into `Assets/Plugins`. ([ab98ffe15](https://github.com/TeamMajdata/MajdataPlay/commit/ab98ffe15395d62caef43407c70c72de28901b81))
- Added `ISongDetail.Dispose` and disposed song details in the cover list and sprite loader. ([d5c630f56](https://github.com/TeamMajdata/MajdataPlay/commit/d5c630f562752c03b63a64851ef00e20db1b05f8))
- Improved Android touch panel sampling and tightened the classic hold end judgment window. ([d9f612517](https://github.com/TeamMajdata/MajdataPlay/commit/d9f612517a28963c30453a3e0366ce24e701280b))
- Reworked the `Check` implementation shared by tap, hold, touch and touch-hold notes. ([91e0307ec](https://github.com/TeamMajdata/MajdataPlay/commit/91e0307ec3bbb3f17013c36f20ca07452d1f6b27))

### Bug Fixes

- Fixed the preview audio track being disposed twice in `OnlineSongDetail`. ([c7bdac5ad](https://github.com/TeamMajdata/MajdataPlay/commit/c7bdac5ad3b64ea0ef9b268da6e862fe49b7a3ad))
- Removed `UnityEditor` usings that broke player builds in the online code paths. ([97b0ced2e](https://github.com/TeamMajdata/MajdataPlay/commit/97b0ced2eed7df012f808850783556ea5aa1786e))
- Fixed a potential memory leak in the BASS audio sample wrappers under IL2CPP. ([7be6fa6c9](https://github.com/TeamMajdata/MajdataPlay/commit/7be6fa6c976ca61385b13ee37fb0690c900d8fad))
- Fixed video fetching failing under IL2CPP. ([32dae9a13](https://github.com/TeamMajdata/MajdataPlay/commit/32dae9a137bcda3e33cf6a5060a22190040b2472))
- Fixed HTTP requests failing under IL2CPP. ([b92c417e0](https://github.com/TeamMajdata/MajdataPlay/commit/b92c417e0ae2e439066ca9ed071b09bfb33a1bf0))
- Fixed `DJAuto` click detection in `NoteManager`. ([2caf7dc17](https://github.com/TeamMajdata/MajdataPlay/commit/2caf7dc17802c29500c4816d81616fbe19d3aa1d))
- Fixed settings deserialization by setting `ObjectCreationHandling.Replace`. ([b7c7580f6](https://github.com/TeamMajdata/MajdataPlay/commit/b7c7580f6aa9b04cb74020b7984ee1b0036eef9d))
- Fixed the `JudgeDetailConverter` and `JudgeInfoConverter` writers to emit key/value pairs. ([9c97f65cd](https://github.com/TeamMajdata/MajdataPlay/commit/9c97f65cdd5662833043faf6f1dd6078f9b8d97a))
- Fixed `BassSimpleAudioSample` stream creation under IL2CPP. ([6e0f004c2](https://github.com/TeamMajdata/MajdataPlay/commit/6e0f004c23e9b3e294e4c1fe2b8dbd471dddca43))
- The Android audio backend now falls back to `BassSimple` only for unsupported backends. ([5429ed180](https://github.com/TeamMajdata/MajdataPlay/commit/5429ed180d5ebe679a037344c58403eb71b89308))

## 0.1.0-rc26 (2025-10-05)

### New Features

- On Android the button ring now always acts as a touch panel, so `ButtonRingForTouch` is no longer exposed there. ([ba18553aa](https://github.com/TeamMajdata/MajdataPlay/commit/ba18553aa506596361d509209064926f1c1f84a9))
- Unwritten log entries are now saved automatically when the application loses focus. ([643926fc3](https://github.com/TeamMajdata/MajdataPlay/commit/643926fc31f1888b814d875e9ac530e91d12bcbf))
- Added error and help status icons to the chart analyzer in the song list. ([80d686d57](https://github.com/TeamMajdata/MajdataPlay/commit/80d686d5757bbcbe9113bbb02243c02b9af8eace))
- Added `MajEnv.RequestSave` and an `OnSave` event so managers can flush settings and storages. ([88e31c4fa](https://github.com/TeamMajdata/MajdataPlay/commit/88e31c4fa2aa5d3e3470d8bf3e833f382b478215))

### Improvements

- Migrated input handling and UI event modules to the Unity Input System package. ([3327d7204](https://github.com/TeamMajdata/MajdataPlay/commit/3327d7204e9e4c2ffe539021c8571962915182ca))
- `ScreenPosCanvasMover` now resizes the sub cover to match the selected main screen position. ([a7b656f25](https://github.com/TeamMajdata/MajdataPlay/commit/a7b656f25c2460ad0f700e7afb60e1756465a484))
- The note judge-diff graph is now destroyed when leaving the `Result` scene. ([9a5f3e010](https://github.com/TeamMajdata/MajdataPlay/commit/9a5f3e010232d530066a5a6ef88c6ff4c6e08108))
- Disabled VSync and optimized frame pacing on Android. ([f5a37501f](https://github.com/TeamMajdata/MajdataPlay/commit/f5a37501fac409bd845cd915639b4f9015308fca))
- Cached touch positions to cut per-frame allocation in `InputManager`. ([9c59e6d47](https://github.com/TeamMajdata/MajdataPlay/commit/9c59e6d473434c936117ee52b09efb94c4cde24b))
- Garbage collection is now disabled during gameplay on Android. ([2cfb79266](https://github.com/TeamMajdata/MajdataPlay/commit/2cfb79266171688631a3150467bf866545973c8f))
- Added a `MAX_CACHE_COUNT` limit and a rented line-graph cache to `ChartAnalyzer`. ([94917f09d](https://github.com/TeamMajdata/MajdataPlay/commit/94917f09d12e37323c01df949d597672c8040394))
- Added `[Preserve]` attributes so IL2CPP stripping keeps reflection-only settings and data types. ([530cc67cd](https://github.com/TeamMajdata/MajdataPlay/commit/530cc67cdfbaee15e0664fbb227962b2725c833d))
- Moved manager singletons such as `FPSDisplayer` into `MajInstances`. ([9a0bc5f6d](https://github.com/TeamMajdata/MajdataPlay/commit/9a0bc5f6d8f16ab142ff5fdfc2c2fa8aa681ba45))
- Device detection and button-ring pre-update now run only in standalone builds. ([1a0c210ed](https://github.com/TeamMajdata/MajdataPlay/commit/1a0c210ed369276bfe98f5361854e3f0dcbe1c5a))

### Bug Fixes

- Fixed Android sensor clicks being missed by the button/sensor switch detection. ([e8284d8b8](https://github.com/TeamMajdata/MajdataPlay/commit/e8284d8b8186d3826b3442bb4146a0954a093861))
- Fixed the `OnSave` event not taking effect on Windows. ([72459dde5](https://github.com/TeamMajdata/MajdataPlay/commit/72459dde53383d066dac94e44fe9b1676a1e48c8))
- Replaced the custom `HttpTransporter` stack with `UnityWebRequest` in `OnlineSongDetail`. ([3e8ad74e6](https://github.com/TeamMajdata/MajdataPlay/commit/3e8ad74e6f07bc29f4682ee8b017636eabc82700))
- Fixed `SongDetail` metadata not refreshing when a chart is reloaded. ([a26a798a8](https://github.com/TeamMajdata/MajdataPlay/commit/a26a798a8c31960c55c331aee9ffb2ccfd8b8fad))
- Fixed the overly long preparation time when entering the game. ([2729737b2](https://github.com/TeamMajdata/MajdataPlay/commit/2729737b2ce7bba806617d7097241e256edea56d))
- Corrected the classic-mode slide judgment range with the new `SlideTable.ClassicConst` table. ([70b628235](https://github.com/TeamMajdata/MajdataPlay/commit/70b62823587e9669eabb74934d2b9bc7557a5b3b))
- `ScreenPosCanvasMover` now applies the screen position in `Awake` through a reusable `Refresh` method. ([a217532f3](https://github.com/TeamMajdata/MajdataPlay/commit/a217532f35b186c4b041ca6b12ed49e6595b872e))

## 0.1.0-rc25 (2025-09-12)

### New Features

- Added the `ILedUpdateFunction` abstraction with linear and sine update functions for `LedRing`. ([7f8bdcd86](https://github.com/TeamMajdata/MajdataPlay/commit/7f8bdcd86f4a106320c751f49cbc1dcb0441a2a4))
- Added `LedRing.SetAllLightLinearTo` to fade every LED of the ring between two colors. ([4267f2b9d](https://github.com/TeamMajdata/MajdataPlay/commit/4267f2b9d4fa0d65db238893786de771e5495611))

### Improvements

- The combo-level LED effect shown at the end of a game now pulses with a sine fade. ([9985ea684](https://github.com/TeamMajdata/MajdataPlay/commit/9985ea684ace8db48b09117176b921a90ea31d9a))

### Bug Fixes

- Fixed `LedRing` not advancing its LED update functions each frame. ([b9f587c62](https://github.com/TeamMajdata/MajdataPlay/commit/b9f587c62dca7ef6acb3efba9f487c8527424999))

## 0.1.0-rc24 (2025-09-12)

### Bug Fixes

- Fixed the general 2P HID device being detected with the wrong product ID. ([1df175c8d](https://github.com/TeamMajdata/MajdataPlay/commit/1df175c8d59128d00003af9cc78da30565bd16a0))

## 0.1.0-rc23 (2025-09-12)

### Improvements

- The result screen now sends the thumbs-up interaction from `Update` instead of rebinding input events. ([3a7dd2e9b](https://github.com/TeamMajdata/MajdataPlay/commit/3a7dd2e9b2ffc7b488e7cffaf79b91127e240a08))

### Bug Fixes

- Fixed the online cache folder not being created automatically. ([dc074745f](https://github.com/TeamMajdata/MajdataPlay/commit/dc074745fc345503be482271da232b44198ff495))
- Fixed IO4 second-player input detection. ([301759ed2](https://github.com/TeamMajdata/MajdataPlay/commit/301759ed29479be1ffb19ff1d174215232f03e36))
- Fixed the `xxlb` title sprite being parented outside the canvas with the wrong scale. ([fedf252aa](https://github.com/TeamMajdata/MajdataPlay/commit/fedf252aa63ad0b45b0bcc29ec4ff64ae73c06db))

## 0.1.0-rc22 (2025-09-09)

### Improvements

- Updated MajSimai to 2.0.2. ([88e567197](https://github.com/TeamMajdata/MajdataPlay/commit/88e567197fef1a6fc5b244cca61e4cf6547a5f2e))

### Bug Fixes

- Fixed `SongDetail.Hash` not refreshing when the chart cache is ignored. ([ec98586f0](https://github.com/TeamMajdata/MajdataPlay/commit/ec98586f09986df177b07b0d0b42d8562101ce73))

## 0.1.0-rc21 (2025-09-09)

### New Features

- Song collections now keep a persistent ID in a hidden `.MajdataPlay` folder so the last selection is restored reliably. ([e6be63074](https://github.com/TeamMajdata/MajdataPlay/commit/e6be630744de58af5e6aa5fca53d14e27dc298fa))
- Added `ChartSetting.TrackVolumeOffset` and `SFXVolume.Track` for per-chart track volume. ([a601f6279](https://github.com/TeamMajdata/MajdataPlay/commit/a601f62798df32a2da1c43138bb60cd977b5a385))
- Split runtime-only state out of `settings.json` into a new `RuntimeConfig`. ([2ae108bf4](https://github.com/TeamMajdata/MajdataPlay/commit/2ae108bf4d426a8ce4e1dce424a8c8bcbb648ad6))

### Improvements

- Updated MajSimai from 1.16 to 2.0. ([c11aab2fd](https://github.com/TeamMajdata/MajdataPlay/commit/c11aab2fd0a753137b53dacfcdcf74b745885159))
- Setting menu and cover list initialization are now faster. ([3ce37474f](https://github.com/TeamMajdata/MajdataPlay/commit/3ce37474fc65fac9dad8eeec7d4f986cf7f6840a))
- Scene changes are now recorded in the log. ([7f2e76bca](https://github.com/TeamMajdata/MajdataPlay/commit/7f2e76bca9900e08c39071c084fb43fa33ecdbeb))
- Chart clamping and connected slide parsing now use pooled buffers instead of new lists. ([96313ffc0](https://github.com/TeamMajdata/MajdataPlay/commit/96313ffc0a8a4015c73336b81579dd3b1822f384))

### Bug Fixes

- Fixed scene fade-out waiting `AUTO_FADE_OUT_DELAY_MS` frames instead of milliseconds. ([4fb2dc785](https://github.com/TeamMajdata/MajdataPlay/commit/4fb2dc7858e8d8457af626824e7d6592b62a012b))
- Fixed metadata folder creation for empty collections and the `MyFavorites` collection name. ([a7fd5991b](https://github.com/TeamMajdata/MajdataPlay/commit/a7fd5991bde4393b5f20a1c7475c7122e7976d16))
- Fixed `NoteLoader` removing notes while iterating and an off-by-one in slide content parsing. ([e0d976dbe](https://github.com/TeamMajdata/MajdataPlay/commit/e0d976dbe71eb70b4ada4919e7e26c697ee466c8))
- Fixed chart processing helpers not returning the modified chart, so the view screen keeps the clamped chart. ([5c8c84114](https://github.com/TeamMajdata/MajdataPlay/commit/5c8c8411416e3a02c0611eabea0a8bf845b21f99))
- Fixed song detail disposal destroying cover objects off the main thread. ([e9e8c17ba](https://github.com/TeamMajdata/MajdataPlay/commit/e9e8c17bada297a7927cab2a9e0de72a0f3b9a98))

## 0.1.0-rc20 (2025-09-06)

### Improvements

- Touch panel sensitivity now has separate `A` to `E` values for finer adjustment. ([496696024](https://github.com/TeamMajdata/MajdataPlay/commit/496696024ad0bd283a1b7f362cfb2c447f9e3418))
- Added `AudioSampleWrap.DisposeAsync` so audio samples are released asynchronously. ([2366ea45d](https://github.com/TeamMajdata/MajdataPlay/commit/2366ea45d23861a6bc1f4dc6e3d77e637b877732))

### Bug Fixes

- Fixed note answer audio using the audio offset instead of `AnswerOffset` plus `DisplayOffset`. ([47a39ebcc](https://github.com/TeamMajdata/MajdataPlay/commit/47a39ebccf9125e79c4f81b6ec002b525041a5bb))
- Fixed touch panel sensitivity not being applied after reconnecting. ([3b3648665](https://github.com/TeamMajdata/MajdataPlay/commit/3b364866590ad8e59500d71a787d3ba9b3125b0b))
- Fixed `SongStorage.GetCollections` crashing when a chart scan task faulted. ([06dc64ef4](https://github.com/TeamMajdata/MajdataPlay/commit/06dc64ef492b6fa5e92888476574637f3440962f))
- Fixed `NoteInfo` caching note behaviour methods that return a value. ([2f9388416](https://github.com/TeamMajdata/MajdataPlay/commit/2f9388416e0122f9cc117fcdade377f2788b29a9))
- Fixed `UniTask` throwing when `SynchronizationContext.Current` is null by falling back to the thread pool. ([817fdb568](https://github.com/TeamMajdata/MajdataPlay/commit/817fdb568b3e02efeb00737f34da315005e8b2a8))
- Fixed `WaitForBackgroundTask` so list and cover loaders wait for pending work. ([71bb622a4](https://github.com/TeamMajdata/MajdataPlay/commit/71bb622a4cb38aa3d575f52e047f1d3116786502))

## 0.1.0-rc19 (2025-08-25)

### New Features

- Added IO4 and ADX HID 2P support, and the touch panel now reconnects automatically when the connection drops. ([28f0f66a0](https://github.com/TeamMajdata/MajdataPlay/commit/28f0f66a004fd0545e6db96627f455a680e23c84))

### Improvements

- Note audio timing now caches the first clock timing instead of exposing the whole answer SFX span. ([7f15f41ad](https://github.com/TeamMajdata/MajdataPlay/commit/7f15f41adf161a06643716e8a1609b89b690a285))
- Audio, IO and manager logs now use the proper `MajDebug` levels instead of plain `Log`. ([3b03818e3](https://github.com/TeamMajdata/MajdataPlay/commit/3b03818e3d1a5385aeae8c33ba20e8db7aa69ab5))
- Updated the Traditional Chinese localization. ([efb8af8e6](https://github.com/TeamMajdata/MajdataPlay/commit/efb8af8e67790ee6ad89d3743209fe0fc05fdb7f))

### Bug Fixes

- Fixed the touch hold note using the wrong center point, which offset its sprite. ([ab4f2d209](https://github.com/TeamMajdata/MajdataPlay/commit/ab4f2d2095498cff9a3c60429b8bf56434c1d486))
- Removed the stale `curvSprites` array from the `EachLine` prefab. ([e2e0911bc](https://github.com/TeamMajdata/MajdataPlay/commit/e2e0911bcd852f92c7f6d32a8e633ff84ded595e))

## 0.1.0-rc18 (2025-08-15)

### Bug Fixes

- Fixed the IO detector assigning Dao HID identifiers to Yuan devices and vice versa. ([9d70eecd5](https://github.com/TeamMajdata/MajdataPlay/commit/9d70eecd591acfa1678f5ff27028607807bcb122))

## 0.1.0-rc17 (2025-08-15)

### New Features

- Added an IO device detector that picks the manufacturer, button ring, LED device and touch panel connections automatically. ([7c5f8576f](https://github.com/TeamMajdata/MajdataPlay/commit/7c5f8576f1f2bb46633a3c982629d6b898b1eed0))

### Improvements

- IO device detection now logs the devices it finds. ([9da444b7a](https://github.com/TeamMajdata/MajdataPlay/commit/9da444b7a7a0153dfb3af42811afd8dc4f6e66c5))
- The cover list and `SongCollection` now allocate less during list updates. ([6e1e29af7](https://github.com/TeamMajdata/MajdataPlay/commit/6e1e29af7ef2e4df2634cfa42f78d4988ad2a143))
- Serial port reads now use a pooled buffer instead of calling `ReadByte` per byte. ([beceba2eb](https://github.com/TeamMajdata/MajdataPlay/commit/beceba2eba922a2719c1af85df624142a59ba8a0))

### Bug Fixes

- Fixed adding or removing favorite songs throwing an out-of-range exception. ([326a6e00a](https://github.com/TeamMajdata/MajdataPlay/commit/326a6e00a5db12500d7400ac202759b04903208d))
- Fixed IO detection without a configured button ring type, and the LED device now gets its serial connection. ([87834a0e9](https://github.com/TeamMajdata/MajdataPlay/commit/87834a0e9b1350b1cb43d32d126e7484ca78bcfd))

## 0.1.0-rc16 (2025-08-06)

### New Features

- Added `SongStorage.RefreshAsync` and `ListManager.RefreshList` to rescan the chart library without leaving the list scene. ([ece66f924](https://github.com/TeamMajdata/MajdataPlay/commit/ece66f924f2bec24ca03ac6e2ce25f07ec3fca0a))

### Improvements

- Note pools, updaters and slide tables now reuse rented arrays from the new `Pool<T>`, `RentedArray<T>` and `RentedList<T>` helpers. ([466392425](https://github.com/TeamMajdata/MajdataPlay/commit/4663924253062e580c7af3489eadc29ca25990ea))
- Note loading and initialization are now parallelized across lines. ([10fa0a2c9](https://github.com/TeamMajdata/MajdataPlay/commit/10fa0a2c9a902d10dfd8c1eece416dee8d25bcbf))
- Custom note skins now load asynchronously through `CustomSkin.LoadAsync` and the new `ToTexture2DAsync` helpers. ([76c9adb53](https://github.com/TeamMajdata/MajdataPlay/commit/76c9adb53ec2501f6324d8319be40afef181444d))
- Skin initialization now runs asynchronously through `SkinManager.InitAsync`. ([213367508](https://github.com/TeamMajdata/MajdataPlay/commit/213367508381aa833afa8f91bd4abc012020f16e))
- Chart scanning and returning to the song list now allocate less. ([53bf0210f](https://github.com/TeamMajdata/MajdataPlay/commit/53bf0210f63fabf046e42de2cff8450441380763))
- Added `SceneSwitcher.FadeInAsync` and `FadeOutAsync` for scene transition fades. ([3ab0ca69a](https://github.com/TeamMajdata/MajdataPlay/commit/3ab0ca69a54fde716056e06c0e4daea047e73eb1))
- Progress and loading text now use `MAJTEXT_*` localization keys in every language. ([228fca793](https://github.com/TeamMajdata/MajdataPlay/commit/228fca793b2f8b663e176ee6e3986fe3fbe06143))
- Offset settings now show the configured unit in their description. ([f0b3cbe74](https://github.com/TeamMajdata/MajdataPlay/commit/f0b3cbe7411d30d68bfc3b6ee7ce596f2b2019e4))
- Slide OK text now always renders on top, regardless of the slide grade. ([453b49c34](https://github.com/TeamMajdata/MajdataPlay/commit/453b49c346b1266b09694a472150115571e4fb55))
- Android builds now use Vulkan and pass extra compiler arguments. ([c1535990e](https://github.com/TeamMajdata/MajdataPlay/commit/c1535990ee35e866acc2aaf70d653bda7041ab66))
- Switched to the C# preview language version and added the PolySharp polyfill package. ([be446a6f2](https://github.com/TeamMajdata/MajdataPlay/commit/be446a6f2ff1b701f119deab3c5dacdb9f00ff5b))
- Changed the default refresh rate to 120. ([8621685ae](https://github.com/TeamMajdata/MajdataPlay/commit/8621685aeff44bc80b6ae73112f216d0970fa7c2))

### Bug Fixes

- Fixed waiting for background tasks to suspend before switching scenes. ([fbf85ba1e](https://github.com/TeamMajdata/MajdataPlay/commit/fbf85ba1edd21a991951622592ccb9cb4e47740b))
- Fixed the setting screen applying `VSync`, `FPSLimit` and quality options through invalid casts. ([083cc618a](https://github.com/TeamMajdata/MajdataPlay/commit/083cc618a5556f0a06921debb1cea6576a74918a))
- Fixed offset settings rejecting negative values. ([ff7442d9e](https://github.com/TeamMajdata/MajdataPlay/commit/ff7442d9eea4ada0f231deee28145d7f47891008))
- Fixed the function key buffer not being cleared before `UpdateKeyboardFn`, which left function keys stuck. ([2c916084e](https://github.com/TeamMajdata/MajdataPlay/commit/2c916084e402618d0ce6a2556ed30eda0131d914))
- Fixed the last song list position not being restored. ([9d2f54831](https://github.com/TeamMajdata/MajdataPlay/commit/9d2f548313bc2d0fc3e760e665bcc0d2f886242f))
- Fixed `My Favorite` loading, and corrupted favorites files are now backed up before being discarded. ([2dbb5c355](https://github.com/TeamMajdata/MajdataPlay/commit/2dbb5c3554f4d965697a44789ad00c8d8e93c3dd))
- Fixed rented arrays larger than 2 MB being rejected instead of allocated directly. ([c15294ffe](https://github.com/TeamMajdata/MajdataPlay/commit/c15294ffe930f0ee62f7f1928e77df72f9251bf0))
- Fixed `SlideTable` and `WifiTable` dispose throwing `ObjectDisposedException` and leaking their rented arrays. ([68a140b09](https://github.com/TeamMajdata/MajdataPlay/commit/68a140b09898be86fb63d8d54cd855a42fe1ba31))
- Fixed the `VLCUnity` plugin layout so its assemblies load again. ([9b9540ddd](https://github.com/TeamMajdata/MajdataPlay/commit/9b9540ddd5403121a03bd4e3385b1c4d4bd6e30f))

## 0.1.0-rc15 (2025-08-01)

### Improvements

- Added a `Pool<T>` buffer for reusing objects without allocating. ([b8d021ba3](https://github.com/TeamMajdata/MajdataPlay/commit/b8d021ba32515e54b97fe88cc105d250e03405fd))
- Changed the default FPS limit from 240 to 120. ([d142ffa7c](https://github.com/TeamMajdata/MajdataPlay/commit/d142ffa7ce1e3f60880247c52cd8448be22f2b98))

### Bug Fixes

- Fixed the remembered list position by ordering collections and online endpoints by name. ([42828bf29](https://github.com/TeamMajdata/MajdataPlay/commit/42828bf29d204277483b4845241c2505ccc9095c))
- Fixed the Fast/Late indicator colours being swapped in the game scene. ([a8f483e70](https://github.com/TeamMajdata/MajdataPlay/commit/a8f483e70fe465670cad893ecbba05080c7b6221))
- Fixed offset options in the settings UI refusing negative values. ([e9e621179](https://github.com/TeamMajdata/MajdataPlay/commit/e9e621179915c4815efe7f9ee8d72a8f2841cdca))
- Fixed settings option casts failing on boxed values by using `Convert`. ([ad5eb85ff](https://github.com/TeamMajdata/MajdataPlay/commit/ad5eb85ff6304a03db66a677e52ef573fa860785))

## 0.1.0-rc14 (2025-07-31)

### New Features

- The settings screen now remembers the last opened page and selected option. ([6ce5ee3da](https://github.com/TeamMajdata/MajdataPlay/commit/6ce5ee3da8381a916158651979e74329fb9a5bb1))

### Improvements

- Added pooled `RentedArray<T>` and `RentedList<T>` buffers with `AddRange` support. ([0997697c8](https://github.com/TeamMajdata/MajdataPlay/commit/0997697c8a3d8b392882a15cded52f58af244d42))
- Unity-generated projects now use C# `preview` through the new `LangVersionPostprocessor`. ([c4b065db6](https://github.com/TeamMajdata/MajdataPlay/commit/c4b065db65760a6cd008291273b4dd82e0fdbb0b))
- Added the PolySharp package to provide modern C# polyfills. ([be446a6f2](https://github.com/TeamMajdata/MajdataPlay/commit/be446a6f2ff1b701f119deab3c5dacdb9f00ff5b))
- Optimized `SlideArea` and `SlideTables` lookups. ([d2134a67e](https://github.com/TeamMajdata/MajdataPlay/commit/d2134a67ee8a5a054a0d38d5bc7dbf85c063ad36))
- Updated the practice scene UI. ([f2a3bd822](https://github.com/TeamMajdata/MajdataPlay/commit/f2a3bd822160843106f0cdff9499c1895d65227c))
- Added new dan rank and all-perfect voice lines plus `bgm_dan.mp3`. ([5343b63f3](https://github.com/TeamMajdata/MajdataPlay/commit/5343b63f3282bd5905cf134a1d4fdf1ff9212c3b))

### Bug Fixes

- Fixed audio stuttering by moving the BASS WASAPI/ASIO callbacks to static delegates. ([7943dc5f9](https://github.com/TeamMajdata/MajdataPlay/commit/7943dc5f9cb9f4faf598cc3a8acbb3744c3cbf89))
- Fixed the result screen refusing to exit. ([7943dc5f9](https://github.com/TeamMajdata/MajdataPlay/commit/7943dc5f9cb9f4faf598cc3a8acbb3744c3cbf89))

## 0.1.0-rc13 (2025-07-29)

### New Features

- Added per-chart settings so the audio offset can be stored and reused per chart hash. ([9080ff9f4](https://github.com/TeamMajdata/MajdataPlay/commit/9080ff9f4e8c79a207a08544a708ef9699939970))
- Added the `OffsetUnit` setting to display and edit offsets in seconds or frames. ([048c32b9a](https://github.com/TeamMajdata/MajdataPlay/commit/048c32b9a26efcf6762f3982b8e957a65fdfb738))

### Improvements

- Reworked `SongStorage.InitAsync` to scan chart folders in parallel with fewer allocations. ([dfce8f00f](https://github.com/TeamMajdata/MajdataPlay/commit/dfce8f00ff6ca55db11f600ae96eff9f13ea2632))
- Cover list bindings now rent pooled arrays instead of allocating on every switch. ([fe0499cb5](https://github.com/TeamMajdata/MajdataPlay/commit/fe0499cb53051f5a8bcdc43febc139c2ca3e28b2))
- Restructured settings localization keys and refreshed all four language files. ([acb9cbe99](https://github.com/TeamMajdata/MajdataPlay/commit/acb9cbe99f1766e0921d74954a64fc5632f00b6c))

### Bug Fixes

- Fixed achievements such as 100.5% being displayed as 100.49% by computing rates in `decimal`. ([a3b96d1ec](https://github.com/TeamMajdata/MajdataPlay/commit/a3b96d1ec0819ed34dd3ccb2bbfcf4acd06f7554))
- Fixed `DisplayOffset` being scaled by playback speed by caching chart offsets at load. ([c0141fd53](https://github.com/TeamMajdata/MajdataPlay/commit/c0141fd538f6b9e277849fe548bf857d144611ca))
- Fixed offset values converting incorrectly when switching between seconds and frames. ([dd0977c36](https://github.com/TeamMajdata/MajdataPlay/commit/dd0977c36ab3adfea33c53eefae21becb1a047e1))
- Fixed hold and touch-hold bodies using the wrong timing range and never ending after a late head. ([d1c1ecff9](https://github.com/TeamMajdata/MajdataPlay/commit/d1c1ecff9bb8f42d12ea1390c5c250247e408100))
- Fixed judge text effects starting a frame late and the judge-diff graph using the wrong good-note colour. ([ea00a49f2](https://github.com/TeamMajdata/MajdataPlay/commit/ea00a49f2a21953a9c06d42e021adfc69a8f3858))

## 0.1.0-rc12 (2025-07-23)

### New Features

- Practice mode now has an adjustable playback speed with its own on-screen value. ([55eeaeb05](https://github.com/TeamMajdata/MajdataPlay/commit/55eeaeb05a7731c1f57d976d6fc9019c14c52708))
- Switching from folder view to the song list now jumps back to the first song. ([83085f9a9](https://github.com/TeamMajdata/MajdataPlay/commit/83085f9a9807cfae8c5f2d4ff359b4d35747c6cd))

### Improvements

- Added `ISongDetail.Preload` so song details load ahead of time without list hitches. ([ba7d0e536](https://github.com/TeamMajdata/MajdataPlay/commit/ba7d0e536abe6ebcf2099e60e6ad78ee5d7a2493))
- Cover preloading now waits for a short cooldown after the list cursor settles. ([56b0d97fe](https://github.com/TeamMajdata/MajdataPlay/commit/56b0d97fe4329d09c7aca13ac4d6e576f0c907a7))
- Hid internal performance settings from the settings UI with `[SettingVisualizationIgnore]`. ([c38b2a6ab](https://github.com/TeamMajdata/MajdataPlay/commit/c38b2a6aba4dd3478375fe4b0024cbdbe452182f))

### Bug Fixes

- Fixed the settings UI modifying the value of options that are not selected. ([35d70fa43](https://github.com/TeamMajdata/MajdataPlay/commit/35d70fa43f184538fbc999f0dbb197204c959157))
- Fixed `NoteLoader` continuing to run after leaving the game scene. ([fe0a5d989](https://github.com/TeamMajdata/MajdataPlay/commit/fe0a5d989b8c7d6e5799b216931e6e0e5830d335))
- Fixed game audio and preview samples looping by explicitly clearing `IsLoop` when playback starts. ([3a8382eae](https://github.com/TeamMajdata/MajdataPlay/commit/3a8382eae5013a52dcc6caff4abdd35f6734faa9))

## 0.1.0-rc11 (2025-07-17)

### New Features

- The title screen now shows scan progress text while loading chart folders. ([5901cb1d3](https://github.com/TeamMajdata/MajdataPlay/commit/5901cb1d3995602eb6ece35d4a4f831118098c1e))

### Improvements

- Updated the Traditional Chinese translation. ([821c8c877](https://github.com/TeamMajdata/MajdataPlay/commit/821c8c8772a925e454a8ab324739edb26a3c1817))

### Bug Fixes

- Fixed the list cursor being lost after sorting by matching songs on hash instead of instance. ([72beb7a94](https://github.com/TeamMajdata/MajdataPlay/commit/72beb7a94557bd36a4b0fed36cb8705c4b3955bd))
- Fixed empty folders breaking sorting and switching between folder and song lists. ([8398b03ad](https://github.com/TeamMajdata/MajdataPlay/commit/8398b03ad2f0361656bfb16bd0cd4acda5f522ef))
- Fixed online chart lists being fetched repeatedly and not counted towards scan progress. ([0c825c9ca](https://github.com/TeamMajdata/MajdataPlay/commit/0c825c9ca08d5e20ab2e6bd8dbe5943506ac8da1))

## 0.1.0-rc10 (2025-07-12)

### New Features

- Added the `DisplayOffset` setting to shift note and answer timing independently of playback speed. ([4d82b254d](https://github.com/TeamMajdata/MajdataPlay/commit/4d82b254d194961c02793b8ab3b1e36a798c734d))
- Added `MenuOptionIterationSpeed` to control how fast held menu options repeat. ([7832ea523](https://github.com/TeamMajdata/MajdataPlay/commit/7832ea523e227ef9fa0b7bda653d3ede0ee08126))
- Online chart tags are now matched by list keyword search. ([4081ead9b](https://github.com/TeamMajdata/MajdataPlay/commit/4081ead9ba41c0de09a3896877ddbd1c28a556dc))

### Bug Fixes

- Fixed the song cursor jumping to the wrong entry after sorting or filtering. ([ce5c6d4ee](https://github.com/TeamMajdata/MajdataPlay/commit/ce5c6d4ee38de6bb35607e86840fcf038a120462))

## 0.1.0-rc9 (2025-07-09)

### New Features

- Android players can now pause by holding `P1` for one second, with a pause icon shown in game. ([89c40d847](https://github.com/TeamMajdata/MajdataPlay/commit/89c40d847ac967ecc714fedff6701327274c5dc6))
- Touches outside the touch panel now register as sensor input during gameplay. ([ef5f85395](https://github.com/TeamMajdata/MajdataPlay/commit/ef5f85395a4dd3a22d4d87551c7c307357355e72))

### Improvements

- Hid the in-game pause button on platforms without touch pause support. ([3158232aa](https://github.com/TeamMajdata/MajdataPlay/commit/3158232aace223fbc1de3737eac77d80b277f46f))

### Bug Fixes

- Fixed the default debounce threshold of 16 ms swallowing quick inputs. ([a5296153c](https://github.com/TeamMajdata/MajdataPlay/commit/a5296153c0ef40710bce63efe7607b26780ff3f0))
- Fixed dan and favourite collections ignoring the saved chart order. ([2d40d6017](https://github.com/TeamMajdata/MajdataPlay/commit/2d40d6017fc2e56709d0b7f5e563eb7b9fb416fa))
- Fixed ASIO output joining only one channel instead of stereo. ([827c61484](https://github.com/TeamMajdata/MajdataPlay/commit/827c61484ab589a956d843e88cbd1bda10cd172e))
- Fixed download progress exceeding 100% and missing for maidata, cover and video downloads. ([b46eed399](https://github.com/TeamMajdata/MajdataPlay/commit/b46eed399b14d2d441e4557d6640826f4bbc9fc8))

## 0.1.0-rc8 (2025-07-04)

### New Features

- The loading screen now shows download progress percentages for online charts. ([2010ddde3](https://github.com/TeamMajdata/MajdataPlay/commit/2010ddde3817e7cc20219bfd762ea84387afc570))
- Added video background playback on Android through a `RenderTexture`-backed `UnityVideoPlayer`. ([d77092839](https://github.com/TeamMajdata/MajdataPlay/commit/d770928397c3938e55189371a0c44f740aa7a75a))

### Improvements

- Moved per-chart mod state into `GameModInfo` with dedicated note timing and controller interfaces. ([0972b74a7](https://github.com/TeamMajdata/MajdataPlay/commit/0972b74a78d8f55f0c2105dbd805ee670123e8a6))
- New installs now default to `TrackSkip`, `FastRetry` and VSync enabled with `RenderQualityLevel.Low`. ([e73d170a4](https://github.com/TeamMajdata/MajdataPlay/commit/e73d170a46993467d29dc28b9de2ce3ccf0f4d0d))

### Bug Fixes

- Fixed practice menu buttons reading `SensorArea` instead of `ButtonZone`, so start and back work again. ([4ed85d5a7](https://github.com/TeamMajdata/MajdataPlay/commit/4ed85d5a78652b8dcace0a07b2845f3a6dc6700c))
- Fixed list navigation by tracking button press and release state instead of per-frame polling. ([58bd8d5f6](https://github.com/TeamMajdata/MajdataPlay/commit/58bd8d5f6adbfde8071d34229414a4b006da4ba1))
- Fixed the favourite collection not being built when no favourites file existed yet. ([e3f2d701a](https://github.com/TeamMajdata/MajdataPlay/commit/e3f2d701a205f12718dbfd803d47bc2f89d12b38))
- Fixed cached online chart files being accepted while empty and raised `HTTP_TIMEOUT_MS` to 8000. ([04e841bda](https://github.com/TeamMajdata/MajdataPlay/commit/04e841bda3e7fecdd3f14ab421a9491b322f2ac3))
- Fixed the Android UI layout on tall screens by fitting the camera rect to the screen aspect ratio. ([4701b12a2](https://github.com/TeamMajdata/MajdataPlay/commit/4701b12a29319232934e3a9bb07585689260a307))

## 0.1.0-rc7 (2025-07-04)

### New Features

- Added the `Debug.NoteFolding` setting to toggle note folding. ([5bea841da](https://github.com/TeamMajdata/MajdataPlay/commit/5bea841dab77177538a406ffb59f013fc6269520))
- Added slide folding, where folded slide groups are judged once and reported with a `Multiple` factor. ([3b54dfc1c](https://github.com/TeamMajdata/MajdataPlay/commit/3b54dfc1c5123636775e5e4450cf9e7fc555b5a7))
- Added Android streaming-asset extraction to `persistentDataPath`, driven by a build-generated `StreamingAssetPaths.txt` manifest. ([d731ff7c6](https://github.com/TeamMajdata/MajdataPlay/commit/d731ff7c6c895ff607936d3b345f60e72a111e3a))
- Added Android BASS libraries and the `BassSimple` sound backend for mobile playback. ([2f8eeb5e1](https://github.com/TeamMajdata/MajdataPlay/commit/2f8eeb5e1e6cf236e659d317ab902020110ab20a))
- Added SkiaSharp Android native libraries and moved writable paths to `persistentDataPath` off Windows. ([e4f0f20f5](https://github.com/TeamMajdata/MajdataPlay/commit/e4f0f20f5fb5923784c9b5f0efec7c8aa774aace))
- Added the `Display.MainScreenPosition` setting to shift the playfield vertically. ([e60d1743b](https://github.com/TeamMajdata/MajdataPlay/commit/e60d1743bc34987d34a2ee5da5ad020ac682bd8b))

### Improvements

- Converted `ScoreManager` to a static class with async initialization and removed its object from the Init scene. ([1cacb6613](https://github.com/TeamMajdata/MajdataPlay/commit/1cacb6613394dec710ef80935d236bbbb2855e78))
- Removed `Test`, `P1`, `Service` and `P2` from `SensorArea` now that `ButtonZone` exists. ([edd577c60](https://github.com/TeamMajdata/MajdataPlay/commit/edd577c602080e55d4f48efb73773028ee5fd081))

### Bug Fixes

- Moved the favorites file to `Cache/Runtime` and merged it with the exported `MyFavorites.json` list to prevent losses. ([614ebdb41](https://github.com/TeamMajdata/MajdataPlay/commit/614ebdb41693419765afea8f39c73fcea11ae934))
- Fixed the keyboard helper's `#else if UNITY_ANDROID` directive so Android builds no longer fall through to `Input.GetKey`. ([4b8fe8a90](https://github.com/TeamMajdata/MajdataPlay/commit/4b8fe8a90be4411890dbed9901765495772f67f0))
- Fixed `GenerateTouchPanelMappingTable` dropping the last four areas when building random mapping tables. ([db116e3a1](https://github.com/TeamMajdata/MajdataPlay/commit/db116e3a1c1f0a0e8ebd115eae25d79ae3bb3954))
- Reset the cached audio track and maidata and logged the exception when an online song fails to load. ([3234a4606](https://github.com/TeamMajdata/MajdataPlay/commit/3234a4606321c5e60ea97c6868ff248195140f8a))

## 0.1.0-rc6 (2025-07-01)

### Improvements

- Introduced a dedicated `ButtonZone` enum for button-only zones such as `P1` and `Service`. ([b1d07b1f1](https://github.com/TeamMajdata/MajdataPlay/commit/b1d07b1f1851ecedd13cc504a42e2a9741a9c34d))
- Renamed `SensorStatus` to `SwitchStatus` across the input pipeline. ([40ddb46f2](https://github.com/TeamMajdata/MajdataPlay/commit/40ddb46f22f95602e7737bfa4dd20dd821b33d67))
- `NoteManager` now logs a warning and returns a default value for null or out-of-range areas instead of throwing. ([16e6736b7](https://github.com/TeamMajdata/MajdataPlay/commit/16e6736b707c173df3bc24b5bbfe468cee43f71e))

### Bug Fixes

- Restored the P1 pause shortcut by polling the button each frame instead of the removed event binding. ([eb8063f84](https://github.com/TeamMajdata/MajdataPlay/commit/eb8063f84ad2ba5693e6f4dd2f0193dca141be98))
- Enabled button ring and touch panel support for `DeviceManufacturer.Yuan`. ([9d1c480a2](https://github.com/TeamMajdata/MajdataPlay/commit/9d1c480a2890fa64e5fdc3ca5fd95c3bfcacb42c))
- Fixed the result screen comparing `SensorArea` where `ButtonZone` was intended, restoring the A4/A5 actions. ([77f6b3105](https://github.com/TeamMajdata/MajdataPlay/commit/77f6b3105697a34bc4f037c0eeb5886ba454ca4b))

## 0.1.0-rc5 (2025-07-01)

### New Features

- Keyboard input for the Fn keys (`Test`, `P1`, `Service`, `P2`) now works when the IO mode is set to HID. ([8afe93f8b](https://github.com/TeamMajdata/MajdataPlay/commit/8afe93f8b6d06ada42312976eafada8dfb8e1089))

### Improvements

- Replaced the result screen BGM track. ([0c832b0ef](https://github.com/TeamMajdata/MajdataPlay/commit/0c832b0ef9363748be2b5909ca761875d7ef631a))

## 0.1.0-rc4 (2025-06-20)

### New Features

- Added the `Display.SubdivideSlideJudgeGrade` setting to keep subdivided slide judge grades instead of collapsing them. ([03f0d1bfb](https://github.com/TeamMajdata/MajdataPlay/commit/03f0d1bfb08b02829c0c2d089eb7e2ca430f01d3))

### Improvements

- Replaced the title screen BGM track. ([ea415ea08](https://github.com/TeamMajdata/MajdataPlay/commit/ea415ea0800019e0f8dbd2f4638b7975bb9c8bfb))

## 0.1.0-rc3 (2025-06-19)

### Improvements

- Replaced area event bindings with per-frame `InputManager` polling in the list, practice, sort/find and setting screens. ([0322c23be](https://github.com/TeamMajdata/MajdataPlay/commit/0322c23be053a1668c33121e40113da0cf186077))
- Unsubscribed language and input handlers when result and setting screens are destroyed to avoid leaks. ([afee1125a](https://github.com/TeamMajdata/MajdataPlay/commit/afee1125ad40487e65efd464de019f027a924603))

## 0.1.0-rc2 (2025-06-19)

### Improvements

- Updated UPM packages and the `MychIO` submodule. ([54d5f7701](https://github.com/TeamMajdata/MajdataPlay/commit/54d5f7701698533451b5a9a3e5555aadb65bd304))

### Bug Fixes

- Fixed classic-mode accuracy being computed against the total note score instead of the base score. ([96004d5de](https://github.com/TeamMajdata/MajdataPlay/commit/96004d5de9121a3b5e6f736f13fcf6ec9801c287))

## 0.1.0-rc1 (2025-05-20)

### New Features

- Added the `Display.DisplayHoldHeadJudgeResult` setting to show judgement results for hold heads. ([e5dafc421](https://github.com/TeamMajdata/MajdataPlay/commit/e5dafc421b4d5de38911c9d6dfd9b075960e2e0b))

### Improvements

- Moved note skins, reference types and other shared code into their feature folders. ([56019cf2f](https://github.com/TeamMajdata/MajdataPlay/commit/56019cf2fe534caca707ef398c6c0cde3c6c43a6))
- Stopped ignoring `Assets/StreamingAssets/Skins` so the bundled skins are tracked again. ([e4b2ec664](https://github.com/TeamMajdata/MajdataPlay/commit/e4b2ec66444f35ef0fc560efe4bdf83e9f1622f3))

### Bug Fixes

- Cancelled the BGM fade on scene unload and restored the original volume, so retries no longer start quiet. ([8c588c478](https://github.com/TeamMajdata/MajdataPlay/commit/8c588c47813cf94a147bc92f07cb9bfcf52f7923))
- Reverted the `ZString` top-info counters so zero values are hidden again instead of shown as `0`. ([1d3955e23](https://github.com/TeamMajdata/MajdataPlay/commit/1d3955e2331692776cb01cfc7e5f20d94d3eeef1))

## Alpha4.7.36 (2025-05-20)

### Improvements

- Restructured the script tree, moving `IO/Types` into `IO/Base` and grouping scene code by feature. ([d8c480ab6](https://github.com/TeamMajdata/MajdataPlay/commit/d8c480ab6189855d1e855d15361734280c94a8b8))

### Bug Fixes

- Fixed the Dao touch panel and button ring IO threads to notify each other in the correct order. ([87cf9f2e4](https://github.com/TeamMajdata/MajdataPlay/commit/87cf9f2e4d6d68512c1d5b9692e235bafe82bce9))
- Initialized the VLC library in `MajEnv.Init()` from `GameManager.Awake` so it is ready before first use. ([43d6b3686](https://github.com/TeamMajdata/MajdataPlay/commit/43d6b36864a3918c02e1b4ca295c1e1e94765f80))

## Alpha4.7.35 (2025-05-15)

### New Features

- Added the `IO.OutputDevice.Led.Throttler` setting to skip LED reports whose color has not changed. ([de074812f](https://github.com/TeamMajdata/MajdataPlay/commit/de074812fa45256c250025a6738e013dcb51d549))

### Improvements

- Added editor-only `_isEnterTest` and `_isEnterView` fields to `GameManager` to start directly in test or view mode. ([b9f947d89](https://github.com/TeamMajdata/MajdataPlay/commit/b9f947d898e0068a548b044b413b5346a80d7998))
- Mouse input is now sampled in the Unity Editor even when dummy input mode is off. ([1b4e6dd18](https://github.com/TeamMajdata/MajdataPlay/commit/1b4e6dd18538abc7b7d2e523d916cb32a615da84))

### Bug Fixes

- Fixed the LED update packet writing three bytes per LED instead of overwriting neighbouring entries. ([6158cbe10](https://github.com/TeamMajdata/MajdataPlay/commit/6158cbe100ea6c8727324daf9aca1afdc652914f))
- Initialized `ButtonRing`, `TouchPanel` and `LedDevice` from `InputManager` init instead of their static constructors. ([1382d624e](https://github.com/TeamMajdata/MajdataPlay/commit/1382d624ebdef548550ac9921ea0248ceb2dfd60))
- Fixed Dao button ring detection by ordering HID devices by interface index through `HidDeviceExtensions.GetInterfaceIndex`. ([27b0f7033](https://github.com/TeamMajdata/MajdataPlay/commit/27b0f70338572dde3a3c50d59c1ef36123ef8eef))
- Kept the cursor visible in the Unity Editor by skipping `HideCursorInGame` there. ([01f48725f](https://github.com/TeamMajdata/MajdataPlay/commit/01f48725fa60a17c5a2fc395b2c269add5cdd2b4))

## Alpha4.7.34 (2025-05-09)

### New Features

- Added `InputManager.LedDevice`, a dedicated loop that pushes LED colors to serial and HID devices. ([a885107b6](https://github.com/TeamMajdata/MajdataPlay/commit/a885107b6d9039de8daa88ac7247f99543349971))
- Added the `Debug.HideCursorInGame` setting and renamed `Debug.DisableGCInGameing` to `Debug.DisableGCInGame`. ([fc19d35f9](https://github.com/TeamMajdata/MajdataPlay/commit/fc19d35f9ed0685da1714a5dc21a788556614de0))

### Improvements

- Renamed `LightManager` to `LedRing` and updated every caller. ([4af08b491](https://github.com/TeamMajdata/MajdataPlay/commit/4af08b4915d87b3245a8c6883d637dc870474b0b))
- Touch notes now enable their just-border effect only once they arrive. ([db216a09b](https://github.com/TeamMajdata/MajdataPlay/commit/db216a09b2a157500951c8fe87036581575a65e6))
- Assigned the correct layers to the objects in the `Init` scene. ([36372d327](https://github.com/TeamMajdata/MajdataPlay/commit/36372d3278c410da3a9afe1cc54f8052a3f2b9a6))
- Updated the `Doc/Majplay.pptx` documentation deck. ([92fcd43d1](https://github.com/TeamMajdata/MajdataPlay/commit/92fcd43d1c87d0eb9cde6ae0f98c9a558c7161d8))

### Bug Fixes

- Removed a stray keyframe from the `touchGood` animation. ([443776d98](https://github.com/TeamMajdata/MajdataPlay/commit/443776d98f5dbc34661128a61ba0c466b49d3881))
- Fixed a startup crash when `MyFavorites.json` is missing. ([1614048d8](https://github.com/TeamMajdata/MajdataPlay/commit/1614048d8bdce892e5ce11b1279f201e5d99092a))

## Alpha4.7.33 (2025-05-03)

### Improvements

- The LED update loop now skips work while LED output is disabled. ([ea87fb62a](https://github.com/TeamMajdata/MajdataPlay/commit/ea87fb62a31d9a50fb221ac8df3ce4da65161483))
- Introduced `IThreadNotifySource` and `IIOThreadNotifySource` to abstract IO thread notifications with separate read and write buffers. ([8fa72a91d](https://github.com/TeamMajdata/MajdataPlay/commit/8fa72a91d2b421e04c73ac292bae7e21dbc0050b))

### Bug Fixes

- Fixed each-line note handling by moving it into a dedicated `EachLineUpdater`. ([f220d3640](https://github.com/TeamMajdata/MajdataPlay/commit/f220d3640e4c185bd182052144af70a55b91092c))

## Alpha4.7.32 (2025-05-01)

### Bug Fixes

- Favorites are now read once at startup, so a song rescan no longer loses them. ([f1185f519](https://github.com/TeamMajdata/MajdataPlay/commit/f1185f519b512c6f78da767546148db3a616feb1))
- Recording calls are now skipped when the recorder is not connected. ([86a516a98](https://github.com/TeamMajdata/MajdataPlay/commit/86a516a9868b1fac998195a162673b4191fd47ca))
- Score saving is now awaited from the result screen, so local and online scores are written before the scene changes. ([1514a07a2](https://github.com/TeamMajdata/MajdataPlay/commit/1514a07a25a8e56d831209e4c212119d253d4771))
- The shared HTTP client is now cancelled and disposed when the application quits. ([588880bc0](https://github.com/TeamMajdata/MajdataPlay/commit/588880bc0adf325868607dd9258d8e8442a84dae))

## Alpha4.7.31 (2025-05-01)

### Bug Fixes

- HID device lookup now tries every matching device until one opens, so IO4 no longer fails on the first busy device. ([c66bb92eb](https://github.com/TeamMajdata/MajdataPlay/commit/c66bb92eb3bce62a194520758f227238a9c1cd2d))
- Classic slide perfect windows now scale with the slide's stay time instead of using fixed frame counts. ([acd2bf089](https://github.com/TeamMajdata/MajdataPlay/commit/acd2bf089044c71c660910170ce22a69f94bc7b4))
- Invalid Simai syntax now reports the line, column and offending content in the loading message. ([89228b408](https://github.com/TeamMajdata/MajdataPlay/commit/89228b4080ab023be3c82e3079f1252ea7cc75ad))
- Classic hold ends now use a single 12-frame perfect window instead of three graded windows. ([d90a6d507](https://github.com/TeamMajdata/MajdataPlay/commit/d90a6d507336eabc6b79670412bded6c72e6b94a))

## Alpha4.7.30 (2025-04-30)

### Improvements

- Note updaters are now called through cached references in `NoteManager` instead of a per-frame array loop. ([d030ae6e5](https://github.com/TeamMajdata/MajdataPlay/commit/d030ae6e5aea56fab1358d8cbda2969cc7b925b9))
- A failed recorder start now aborts gameplay loading with the underlying error instead of being ignored. ([a0bea7247](https://github.com/TeamMajdata/MajdataPlay/commit/a0bea7247a6f1b91b4e76ebecf0c228f2da03ed9))

### Bug Fixes

- IO4 button rings are now matched by an empty device name for the General and Yuan manufacturers. ([c74535a1d](https://github.com/TeamMajdata/MajdataPlay/commit/c74535a1d7427d6fc4ea98a72334312a45b2859e))

## Alpha4.7.29 (2025-04-29)

### Improvements

- The settings menu now builds its option list by reflection and honours `SettingVisualizationIgnoreAttribute`. ([bc1cced29](https://github.com/TeamMajdata/MajdataPlay/commit/bc1cced294d0ecc558d3f225a74a4de4ebf96ddf))

### Bug Fixes

- DJ auto no longer simulates button presses during the final frames of a hold note. ([b80deae8a](https://github.com/TeamMajdata/MajdataPlay/commit/b80deae8a664530672bb30d0cedd266964f70c8b))
- Classic holds now use their own body check range and a dedicated force-end check. ([6a3e85b88](https://github.com/TeamMajdata/MajdataPlay/commit/6a3e85b886894d17eacbb824a7a29eb2e3a69ee9))
- Reworked DAO IO setup around `ButtonRingDeviceType` and a new `Manufacturer` setting in the `IOOptions` group. ([7fa98a55f](https://github.com/TeamMajdata/MajdataPlay/commit/7fa98a55fd22d6a6b9cc961cab0d4ddcd2c1913e))

## Alpha4.7.28 (2025-04-28)

### New Features

- The gameplay background now fades in over 0.25 seconds instead of snapping to the configured dim level. ([2aa5e8817](https://github.com/TeamMajdata/MajdataPlay/commit/2aa5e88176bbb772db6f2f13bc0f2843766dd89b))

### Improvements

- Reworked `BGManager` to run from late update and to guard against a missing media player. ([dc506b555](https://github.com/TeamMajdata/MajdataPlay/commit/dc506b555c709d61c7257422cba077a5d16d3395))
- Top info counters now format their numbers with `ZString.Concat` and show zero values instead of blank text. ([7d32353ce](https://github.com/TeamMajdata/MajdataPlay/commit/7d32353ced865257e02bed86a7a938a884fdb788))

## Alpha4.7.27 (2025-04-28)

### New Features

- Added a `HidManager` that caches HID devices and resolves them by vendor ID, product ID and device name. ([dd24c509c](https://github.com/TeamMajdata/MajdataPlay/commit/dd24c509cdf0f975f7596d285f2660dca4ca91ea))
- Added DAO LED support, letting the LED ring be driven over a serial port or a HID device. ([12bcc9000](https://github.com/TeamMajdata/MajdataPlay/commit/12bcc9000a7617a0bbff88a4e9077124905da8f4))

### Improvements

- IO settings now expose a `DeviceName` filter plus per-device `SerialPortOptions` and `HidOptions` blocks. ([0f748b022](https://github.com/TeamMajdata/MajdataPlay/commit/0f748b022afd46b7202f0df1e465a01f5d53190e))

## Alpha4.7.26 (2025-04-28)

### Bug Fixes

- Fixed DAO HID touch panel detection by correcting the expected device name to `SkyStar Maimoller`. ([b9afdd477](https://github.com/TeamMajdata/MajdataPlay/commit/b9afdd4776b5798086cd1a9fdb81ce4332b82f72))

## Alpha4.7.25 (2025-04-27)

### New Features

- Added an `Input_Hint` text on the init and song list screens describing the available controls. ([a5899e575](https://github.com/TeamMajdata/MajdataPlay/commit/a5899e57560c628eaef072b712d9568ebcd36ffc))

### Improvements

- Moved the VLCUnity plugin into `Assets/Plugins`. ([bc1c7c815](https://github.com/TeamMajdata/MajdataPlay/commit/bc1c7c815a7ae01f4b64b55245ba9fa54111634d))
- Reorganized `GamePlayManager` into loading, update and ending regions and shortened the track-skip hold to 0.3 seconds. ([80beebd6d](https://github.com/TeamMajdata/MajdataPlay/commit/80beebd6d34722dae1705f8e4439faf7e2fcf291))
- Updated the result screen BGM. ([d1864a306](https://github.com/TeamMajdata/MajdataPlay/commit/d1864a306996f442ae45881300aba7df34a04399))

### Bug Fixes

- Fixed practice mode ignoring the chart offset, so the selected range and timeline no longer drift. ([60c41ca66](https://github.com/TeamMajdata/MajdataPlay/commit/60c41ca66e2c272fa7de6e53fde0c608bdff20a0))

## Alpha4.7.24 (2025-04-25)

### Improvements

- Removed the bundled FFmpeg recorder; recording now always uses OBS and `RecordMode.TrackStart` became `OBSTrigger`. ([e282097eb](https://github.com/TeamMajdata/MajdataPlay/commit/e282097eb4f896f911f06aba4d850e9f87654b6f))
- Replaced the title and song select BGM tracks. ([8a32bfb72](https://github.com/TeamMajdata/MajdataPlay/commit/8a32bfb7296a868641bec2b577e7223c98c9f8b0))
- Polished the game and init UI: font sizes, sorting layers, button sprites and settings order. ([5c73d53c9](https://github.com/TeamMajdata/MajdataPlay/commit/5c73d53c95c143c9c2edfb58aa00e0bff9f02945))
- Updated the zh-CN locale for the OBS-only recording mode and the renamed central display setting. ([6d4bf3999](https://github.com/TeamMajdata/MajdataPlay/commit/6d4bf3999e944c296720693f70642241533643c5))

### Bug Fixes

- Fixed OBS connection failures hanging the game; they now raise `OBSRecorderException` and return to the list. ([bc223fa14](https://github.com/TeamMajdata/MajdataPlay/commit/bc223fa14dced4aeca8b0e126854ce60d479fa6e))
- Fixed `OBSRecorder.StopRecordAsync` sending a stop request while disconnected or not recording. ([ff9a13e86](https://github.com/TeamMajdata/MajdataPlay/commit/ff9a13e8692146178661ce011af1328326192a27))
- Fixed the loading screen fading out before the recorder had finished starting. ([c266e3056](https://github.com/TeamMajdata/MajdataPlay/commit/c266e30565906a6502afcfb3a8a50c221b319548))
- Fixed the default background shown for charts without a video. ([993a96185](https://github.com/TeamMajdata/MajdataPlay/commit/993a96185381e441dc5fa9e908295645649f5b7a))

## Alpha4.7.23 (2025-04-23)

### New Features

- Added libVLCSharp background video playback, replacing the Unity `VideoPlayer` and syncing playback with the audio clock. ([7133fc9e0](https://github.com/TeamMajdata/MajdataPlay/commit/7133fc9e0915cd3db682701143d45081f4e17682))
- Added the game version to the title screen. ([7c5552d9a](https://github.com/TeamMajdata/MajdataPlay/commit/7c5552d9ab9b4158eabffdd648f49b8e34762218))
- Added a backup of `settings.json` when the file cannot be deserialized. ([aa4b67b40](https://github.com/TeamMajdata/MajdataPlay/commit/aa4b67b40fb24b64ca3284c194f511d06e41c33a))

### Improvements

- The runtime log now keeps the previous session as `MajPlayRuntime.log.old` instead of deleting it. ([939d441f9](https://github.com/TeamMajdata/MajdataPlay/commit/939d441f9abff5a458482bc8af766d1c83ad80c6))
- Added a `JudgeDetailConverter` and grouped the judge JSON converters under `Misc/Json/JsonConverters`. ([56e17ab91](https://github.com/TeamMajdata/MajdataPlay/commit/56e17ab91c7236c8441d1f63ce3ed280764019b6))

### Bug Fixes

- Fixed recording output: OBS videos are moved to the game folder and named after the song. ([11f78f1d2](https://github.com/TeamMajdata/MajdataPlay/commit/11f78f1d28cf3441bb782ee93d11476dc86107d3))
- Fixed score upload failing on a request timeout by retrying up to `MajEnv.HTTP_REQUEST_MAX_RETRY` times. ([284fee192](https://github.com/TeamMajdata/MajdataPlay/commit/284fee192c43171dc7c82a33b696d57d630ce970))
- Fixed the button and sensor debounce bounds checks that disabled jitter filtering for every valid index. ([acc05b11e](https://github.com/TeamMajdata/MajdataPlay/commit/acc05b11ea0158ce95380dcea34cf2426b93da9d))
- Fixed the button and sensor debounce re-pushing an event when the state had not changed. ([e7a7238ad](https://github.com/TeamMajdata/MajdataPlay/commit/e7a7238adff7553b32c4498c66bd74443f46fb23))

## Alpha4.7.22 (2025-04-20)

### Bug Fixes

- Fixed the touch panel latching sensors on by accumulating packet state instead of overwriting it. ([aa849918f](https://github.com/TeamMajdata/MajdataPlay/commit/aa849918f05ccab692a6520ec0ecff16357295f7))

## Alpha4.7.21 (2025-04-20)

### Bug Fixes

- Fixed the touch panel HID device never starting; the update loop is now chosen from `TouchPanel.Type`. ([d3c21c8bb](https://github.com/TeamMajdata/MajdataPlay/commit/d3c21c8bbf7df800444359ff82fd262530c932db))
- Fixed the DAO button ring mapping the TEST, SELECT and SERVICE side buttons to the wrong bits. ([6b94d914a](https://github.com/TeamMajdata/MajdataPlay/commit/6b94d914ac611cef48f10338aa9ca10c3bb6fe15))

## Alpha4.7.20 (2025-04-20)

### New Features

- Added DAO device support for the button ring and touch panel through the new `DeviceManufacturer` setting. ([ef78cf994](https://github.com/TeamMajdata/MajdataPlay/commit/ef78cf994d37e2573f4bf1075dd6ba10615962b7))
- Added a `TopInfo` setting that shows judge counts, timing or a timing gauge during gameplay. ([11d441941](https://github.com/TeamMajdata/MajdataPlay/commit/11d44194177b9a1845a467576959177abaa1c107))

### Improvements

- Split `InputManager` into partial files for events, dequeue logic and raw device handling. ([bc8b3d772](https://github.com/TeamMajdata/MajdataPlay/commit/bc8b3d772f1f7e68896ba0f8c57411b7f767e158))
- Raised the default process priority to above normal and slowed the default polling and LED refresh rates. ([8794de512](https://github.com/TeamMajdata/MajdataPlay/commit/8794de5125a973683841d4914b9573fc2452ba6e))

### Bug Fixes

- Fixed the touch panel reading `COMPort` and `BaudRate` from the removed fields instead of `SerialPortOptions`. ([9b99803cc](https://github.com/TeamMajdata/MajdataPlay/commit/9b99803cc54abcc1e328a360f4cc9d99be7952fc))
- Fixed `EachLinePool` choosing the wrong distance provider for tap and hold pairs. ([dee14f658](https://github.com/TeamMajdata/MajdataPlay/commit/dee14f658612786f431755d7e0644d3c767d84fa))

## Alpha4.7.19 (2025-04-19)

### Bug Fixes

- Fixed the LED output writing every light each frame with the wrong index; only changed colors are sent now. ([05d70b491](https://github.com/TeamMajdata/MajdataPlay/commit/05d70b49138b9e4dd400dc4791cbcc4a395ff387))

## Alpha4.7.18E (2025-04-19)

### Improvements

- Judge effects now advance their animators manually from `NoteEffectPool.OnLateUpdate` using the gameplay delta time. ([c1bfe6606](https://github.com/TeamMajdata/MajdataPlay/commit/c1bfe6606ab2b941e8292f5180d076bb5c31439d))

### Bug Fixes

- Fixed settings options repeating every frame while a direction key was held by adding an iteration throttle. ([9d94e7aae](https://github.com/TeamMajdata/MajdataPlay/commit/9d94e7aae1be0b0064e5ed31bb1df8a87c4ef7a5))
- Fixed the touch judge effect not playing for break notes. ([00d72d297](https://github.com/TeamMajdata/MajdataPlay/commit/00d72d2978b336ffba6cf5fd88a1bac1160f57e8))

## Alpha4.7.17E (2025-04-19)

### New Features

- Added `HidOptions` to the button ring settings, so HID devices can be opened exclusively with a configurable `OpenPriority`. ([df4780af3](https://github.com/TeamMajdata/MajdataPlay/commit/df4780af3169a3d927c61b4413caba6a05864ba3))

### Bug Fixes

- Fixed autoplay input being mixed with real button and sensor input in `NoteManager`. ([24367a03c](https://github.com/TeamMajdata/MajdataPlay/commit/24367a03cd44b2afcec7754f269e01ef070d2bd5))
- Fixed tap and touch notes hit outside the good window being judged as `TooFast` or `Miss` instead of Good. ([ee8a127b2](https://github.com/TeamMajdata/MajdataPlay/commit/ee8a127b2140ef530e9670d4fee82bac7ce67c02))

## Alpha4.7.16E (2025-04-18)

### New Features

- Added the `ProcessPriority` debug setting, applied when entering the title and test scenes. ([850bc0ad1](https://github.com/TeamMajdata/MajdataPlay/commit/850bc0ad1355805645a0fbf0a2e47a56fbc2c501))

### Improvements

- Fullscreen now uses `FullScreenMode.ExclusiveFullScreen`. ([7fb6c6a36](https://github.com/TeamMajdata/MajdataPlay/commit/7fb6c6a360d913ab0e0900c738e209849eeffe4a))

## Alpha4.7.15E (2025-04-18)

### New Features

- Added the `MainThreadPriority` and `IOThreadPriority` debug settings. ([501c5debc](https://github.com/TeamMajdata/MajdataPlay/commit/501c5debcc5deb9d5107ab6d040139d57246d187))

### Bug Fixes

- Fixed the mouse watcher fallback not being enabled when the touch panel serial port failed to open. ([144cd4d36](https://github.com/TeamMajdata/MajdataPlay/commit/144cd4d36a8c313f8ce15625a3060fae2d761991))
- Removed an accidental `UnityEditor` using from `InputManager` that broke player builds. ([421c958ca](https://github.com/TeamMajdata/MajdataPlay/commit/421c958ca5f1d9a779d790e28ee1f82390cd166d))

## Alpha4.7.14E (2025-04-18)

### Improvements

- Documented the `InputManager` input APIs with XML comments. ([ca4c3512d](https://github.com/TeamMajdata/MajdataPlay/commit/ca4c3512d4ba1a63e0fc1e24876c29112075f171))
- Input connection state is now tracked per device and exposed as `InputManager.IsButtonRingConnected`. ([5165a2cee](https://github.com/TeamMajdata/MajdataPlay/commit/5165a2cee00528253f801c248438ef2586897259))
- The logger now writes through one open `StreamWriter` instead of reopening the log file for every line. ([8fd7631cf](https://github.com/TeamMajdata/MajdataPlay/commit/8fd7631cf396d5e76e03ed45906230f536815a74))
- Removed per-frame slide diff logging that allocated a string on every judgment. ([5c1e18a3e](https://github.com/TeamMajdata/MajdataPlay/commit/5c1e18a3e447dd51f3c90c0653472da87585bdfd))

## Alpha4.7.13E (2025-04-17)

### Improvements

- Replaced the `HidSharp` NuGet package with a forked submodule. ([4fd901ebf](https://github.com/TeamMajdata/MajdataPlay/commit/4fd901ebfee95e727ce2c27e615e95b13094c568))
- Moved touch panel serial handling from `COMListener` into `InputManager` and deleted the listener. ([3eae1902d](https://github.com/TeamMajdata/MajdataPlay/commit/3eae1902d611835c004626914218fa68b6cc9ffc))
- The keyboard and HID polling threads are now background threads. ([9b2825093](https://github.com/TeamMajdata/MajdataPlay/commit/9b2825093a92e4f123f8014e2f431b87c01bb223))

### Bug Fixes

- Fixed the game freezing on exit by shutting down the Windows HID manager when the application quits. ([cea1d6e16](https://github.com/TeamMajdata/MajdataPlay/commit/cea1d6e1645ce856737f9c0673657ddabdbd69f7))
- Fixed the IO4 board's `Test`, `Select` and `Service` keys reading inverted states. ([812f3be25](https://github.com/TeamMajdata/MajdataPlay/commit/812f3be25a8e4dcdf29b887ac131ec135ec2bbd7))
- Fixed button ring states being overwritten instead of merged in `KeyboardListener`. ([a34771e1b](https://github.com/TeamMajdata/MajdataPlay/commit/a34771e1b24e8eb3dfd6825d8eec132c88204286))
- Fixed touch panel sensor mapping so panel sensors line up with the `SensorArea` values. ([47996d4f8](https://github.com/TeamMajdata/MajdataPlay/commit/47996d4f81981154336bfb791a1b373ecc671d33))

## Alpha4.7.12 (2025-04-17)

### Improvements

- Updated the `MychIO` submodule so the HID thread runs at the highest priority. ([fcd8b1628](https://github.com/TeamMajdata/MajdataPlay/commit/fcd8b1628fc5d6ef95137b7b2eaa53777cd9ec41))

## Alpha4.7.11 (2025-04-16)

### Bug Fixes

- Fixed the serial and keyboard listener threads holding `Highest` priority by lowering them to `AboveNormal`. ([3b60a2a6f](https://github.com/TeamMajdata/MajdataPlay/commit/3b60a2a6f4f78694f0dfacc76837f8f1a68f6109))

## Alpha4.7.10 (2025-04-16)

### Improvements

- The log writer thread now runs at `Lowest` priority. ([9b2b6b9f5](https://github.com/TeamMajdata/MajdataPlay/commit/9b2b6b9f5216a7cd28e653e8e73bc01aeb3890d7))

### Bug Fixes

- Fixed the game process being set to `RealTime` priority on the title and test scenes. ([d7e0080aa](https://github.com/TeamMajdata/MajdataPlay/commit/d7e0080aacad424b028b9b496f68639e537e536e))
- Capped the serial and keyboard listener threads at `Highest` priority instead of `RealTime`. ([700ff0d6d](https://github.com/TeamMajdata/MajdataPlay/commit/700ff0d6d42e98de33489863949eb229ff79a7ff))

## Alpha4.7.9 (2025-04-15)

### New Features

- Online chart lists now fall back to the cached copy when the API request times out. ([41911acc6](https://github.com/TeamMajdata/MajdataPlay/commit/41911acc6e5b29742c8de64965175ccd815d1a3a))
- Custom skins now supply their own note guide lines, per-line guides and hold end points from a `NoteGuideSkins` folder. ([1498d9ad1](https://github.com/TeamMajdata/MajdataPlay/commit/1498d9ad15584ef8a3bd6b60c9cfe37609b82ebf))
- Added the `DJAutoPolicy` setting, which controls whether DJAuto may fall back to the other input surface. ([16170d268](https://github.com/TeamMajdata/MajdataPlay/commit/16170d2686ba4f530a945b12212f55cbaf232e42))

### Improvements

- Raised the keyboard and serial listener threads from `BelowNormal` to `AboveNormal` priority. ([72e71ec4f](https://github.com/TeamMajdata/MajdataPlay/commit/72e71ec4f816d04355e412e9032ee1eb06c868ca))

### Bug Fixes

- Fixed star notes using the tap and hold EX effect colors instead of their own. ([a733f17b9](https://github.com/TeamMajdata/MajdataPlay/commit/a733f17b98168b921663f9fdf580c34a615551c1))

## Alpha4.7.8 (2025-04-14)

### New Features

- Split the `DJAuto` autoplay mode into `DJAuto_ButtonRing_First` and `DJAuto_TouchPanel_First`, which simulate button-ring or touch-panel input. ([9b6eb7780](https://github.com/TeamMajdata/MajdataPlay/commit/9b6eb7780fbebb05e835f18183bb35f437d09d95))

### Improvements

- Note timing thresholds now use the shared `FRAME_LENGTH_SEC` constant instead of hard-coded frame lengths. ([fbbccc195](https://github.com/TeamMajdata/MajdataPlay/commit/fbbccc195ed8b75e8303b22cf032afe1c87da337))
- Autoplay now skips the too-late check, so autoplayed notes are no longer ended before they are judged. ([b30a79702](https://github.com/TeamMajdata/MajdataPlay/commit/b30a7970272e1e543c17724a0c13deccc993aadb))
- DJAuto now spaces simulated slide presses according to slide length instead of a fixed step. ([5d9867463](https://github.com/TeamMajdata/MajdataPlay/commit/5d986746382d572a46ced327b790e58112177681))
- WiFi slides now support DJAuto, which simulates presses along the slide path. ([fefeb01e7](https://github.com/TeamMajdata/MajdataPlay/commit/fefeb01e7f30c1ff67e53c31b6cff491b7e698dc))
- Added Simplified Chinese translations for the new autoplay modes. ([ca42314dc](https://github.com/TeamMajdata/MajdataPlay/commit/ca42314dc17dc32ae292219221160e8e7599eec2))

### Bug Fixes

- Fixed DJAuto dropping simulated presses when several notes are played in the same frame. ([fc0895d37](https://github.com/TeamMajdata/MajdataPlay/commit/fc0895d370cea57da2938f048c41c41b0c999ee3))
- Fixed slide notes never being autoplayed in `DJAuto_TouchPanel_First` mode. ([b141747e6](https://github.com/TeamMajdata/MajdataPlay/commit/b141747e6d5e38a865221cced3fe2f15a233cb07))
- Fixed `FFmpegRecorder.StopRecordAsync` running the shutdown sequence again when recording had already stopped. ([7a41f25a5](https://github.com/TeamMajdata/MajdataPlay/commit/7a41f25a5aeb13815fb3456fb3e302a000e979fa))

## Alpha4.7.7 (2025-04-12)

### Bug Fixes

- Fixed recording with VSync enabled by pinning the target frame rate to the display refresh rate. ([e31917e78](https://github.com/TeamMajdata/MajdataPlay/commit/e31917e7882cbe0d671b48fd5aab535c77e47de0))

## Alpha4.7.6 (2025-04-12)

### New Features

- Added an in-game recorder status icon showing recording, ready and not-ready states. ([638b9e7fb](https://github.com/TeamMajdata/MajdataPlay/commit/638b9e7fbb159411f2547bab78fffcff7df90db9))

### Improvements

- Improved `RecorderStatusDisplayer` to hide the icon and skip updates while recording is disabled. ([6b3c6451d](https://github.com/TeamMajdata/MajdataPlay/commit/6b3c6451db7295f53d4eea04c47e05ff5dfd7123))
- Updated the bundled `ffmpeg` binary. ([0329bfa4b](https://github.com/TeamMajdata/MajdataPlay/commit/0329bfa4b8f46015164c7781d1ac69f59230b003))
- Moved the bundled `ffmpeg.exe` into `StreamingAssets/Libraries` and updated `FFMPEG_PATH`. ([e41bb7068](https://github.com/TeamMajdata/MajdataPlay/commit/e41bb70686353498e1d2631722cb03e456776a04))
- Updated the `MychIO` input submodule. ([1b71e5e9d](https://github.com/TeamMajdata/MajdataPlay/commit/1b71e5e9d8e725e818a40cb3bcf6caca0c21baf4))

## Alpha4.7.5 (2025-04-12)

### New Features

- Added gameplay screen recording that pipes captured frames into the bundled `ffmpeg.exe`. ([30e9a731a](https://github.com/TeamMajdata/MajdataPlay/commit/30e9a731a4199f521608a9272c7eb26d0950eb47))
- Added WASAPI audio capture so recordings include the gameplay audio track. ([80bb895a0](https://github.com/TeamMajdata/MajdataPlay/commit/80bb895a0c7f6ce08ea524d0607eaf41649c14fd))
- ASIO audio output now works, with both channels joined and switched to float format. ([f1c5edfae](https://github.com/TeamMajdata/MajdataPlay/commit/f1c5edfae5dd54bfbdac80c03d576503f359f5af))
- Added a recorder choice between `FFmpeg` and `OBS`, with `TrackStart` and `AlwaysOn` record modes. ([8240826d0](https://github.com/TeamMajdata/MajdataPlay/commit/8240826d05841d54c5502c6381440810d2531e80))
- Added codec selection (`H264`, `HEVC`, `VP9`, `AV1`) and optional NVENC/AMF/QSV hardware encoding. ([7b5c3dd4c](https://github.com/TeamMajdata/MajdataPlay/commit/7b5c3dd4c9b15af88499423ddd59ce82c8498b05))
- Added separate note scale settings for tap/hold, touch and slide notes. ([eff1fb0dd](https://github.com/TeamMajdata/MajdataPlay/commit/eff1fb0dd75713f72dc591fadc1ff97f47ccf989))
- Added a recording status icon showing whether the recorder is connected or recording. ([774886929](https://github.com/TeamMajdata/MajdataPlay/commit/774886929f1d70f888df523d96496cf65a9ad26c))
- Added OBS WebSocket message receiving so the game follows the OBS recording state. ([7c4c482cf](https://github.com/TeamMajdata/MajdataPlay/commit/7c4c482cf735bde107c5c7ffca2b7ccd7f483cb3))
- Added a custom `AndroidManifest.xml` enabling legacy external storage for Android builds. ([a7517c168](https://github.com/TeamMajdata/MajdataPlay/commit/a7517c168abc175a5165ec00b0e2be4f98f2c35d))

### Improvements

- Made `InputManager` and `LightManager` static so hot paths no longer resolve manager instances. ([8ed20246c](https://github.com/TeamMajdata/MajdataPlay/commit/8ed20246cd08dd8b79a4740e918a9773c27ba99e))
- Consolidated the recording backends behind an `IRecorder` interface under `Misc/Recording`. ([de4f037bd](https://github.com/TeamMajdata/MajdataPlay/commit/de4f037bdc475af325cfafdbd3a8aab598500d7d))
- Moved screen recording into `FFmpegRecordHelper` and capture frames from a coroutine. ([3fbf6d5a0](https://github.com/TeamMajdata/MajdataPlay/commit/3fbf6d5a0ddd2370787e34042c2e1c1a64515255))
- Reorganized runtime scripts into `Global`, `IO` and `Misc` folders with matching namespaces. ([fa5c7a5b5](https://github.com/TeamMajdata/MajdataPlay/commit/fa5c7a5b50d16c4cfe481056b33c26d47ca97e6c))
- Added `IMainCameraProvider` so input code resolves the main camera without `GameManager`. ([31c77b7f9](https://github.com/TeamMajdata/MajdataPlay/commit/31c77b7f9f72d9c3b519de0c4d2be86db5287411))
- Moved keyboard polling into `InputManager` and added static `TouchPanel` and `ButtonRing` state helpers. ([f1a45d442](https://github.com/TeamMajdata/MajdataPlay/commit/f1a45d442e4f756485759bf68105e60d95aa8999))
- Expanded the Chinese translations for the recording settings. ([b831a7ecf](https://github.com/TeamMajdata/MajdataPlay/commit/b831a7ecfe9552815bb1079716ffcebb4ac7a4b8))
- All ASIO output channels now join channel 0, so every output carries the mix. ([38d38d507](https://github.com/TeamMajdata/MajdataPlay/commit/38d38d507599ffa671882edb6c12c7670823ee37))

### Bug Fixes

- Fixed later recordings lowering the frame rate and not restoring the original full screen mode. ([88eaf3824](https://github.com/TeamMajdata/MajdataPlay/commit/88eaf3824f1966add6fdd0ec54b5cced8264f395))
- Fixed audio/video desync by pacing recorded frames with a stopwatch-based interval. ([8ac523135](https://github.com/TeamMajdata/MajdataPlay/commit/8ac523135d915d4fbd53cbcdda0ce76507b1103b))
- Fixed a recording memory leak by destroying the captured screenshot texture after copying its pixels. ([136e108df](https://github.com/TeamMajdata/MajdataPlay/commit/136e108df36c4cfd60b4363bccebe4dd5b65664f))
- Fixed `AlwaysOn` record mode being interrupted when gameplay started or stopped recording. ([0b4b924c1](https://github.com/TeamMajdata/MajdataPlay/commit/0b4b924c1593b7f58d0814a3f5fd111d43d452eb))
- Fixed the OBS WebSocket handshake headers so status messages are accepted. ([f6c43a410](https://github.com/TeamMajdata/MajdataPlay/commit/f6c43a4104351f27e12ea4eb7b6a6eb1afce1209))

## Alpha4.7.4 (2025-04-05)

### Bug Fixes

- Fixed `AdxHIDButtonRing` input device support through a `MychIO` submodule update. ([1cf2085ad](https://github.com/TeamMajdata/MajdataPlay/commit/1cf2085ad38cf75739fae17aa5dc5573e3ab69e9))

## Alpha4.7.3 (2025-04-05)

### New Features

- Touching the button-ring area of the touch panel now presses the matching outer button. ([685f5cc56](https://github.com/TeamMajdata/MajdataPlay/commit/685f5cc5693ddd5357c4078aa71adcda76b05766))
- Added touch sub screen input: far touches outside the button ring now trigger the `ArrowUp` button. ([3d6200966](https://github.com/TeamMajdata/MajdataPlay/commit/3d6200966ec94e0880ddb10af590525f14377f57))

## Alpha4.7.2 (2025-04-05)

### Bug Fixes

- Removed the duplicate `EventSystem` object from the SortFind scene. ([cd21da9ad](https://github.com/TeamMajdata/MajdataPlay/commit/cd21da9adc59c6c1bc0aaf5bd923e8b66024693d))
- Fixed practice mode reusing a cached chart analysis result instead of analyzing the requested length. ([56ec4dd5f](https://github.com/TeamMajdata/MajdataPlay/commit/56ec4dd5f65111fba05b4693188e98207eef6ce1))

## Alpha4.7.1 (2025-04-04)

### Improvements

- Reworked the gameplay pre-roll to take the larger of the first clock and first note timings. ([7a5bbca05](https://github.com/TeamMajdata/MajdataPlay/commit/7a5bbca051328326755ef262d7cbf57d8c3acaba))

### Bug Fixes

- Fixed stuck keys by updating button states even when the input buffer is empty. ([e021e4dc9](https://github.com/TeamMajdata/MajdataPlay/commit/e021e4dc9b9710a97719c595682e83f6659c65a4))
- Fixed LED writes to await `WriteToDeviceAsync` again after the `MychIO` submodule update. ([17f3ee962](https://github.com/TeamMajdata/MajdataPlay/commit/17f3ee962156989e2b922f5e2a196f730a881140))

## Alpha4.7.0 (2025-04-02)

### Improvements

- Sealed the note updater classes so per-frame update calls can be devirtualized. ([a47ec3fa6](https://github.com/TeamMajdata/MajdataPlay/commit/a47ec3fa6598981c0f333d2581333aea39c327a2))

### Bug Fixes

- Fixed practice mode reusing a cached chart analysis result instead of analyzing the requested length. ([56ec4dd5f](https://github.com/TeamMajdata/MajdataPlay/commit/56ec4dd5f65111fba05b4693188e98207eef6ce1))

## Alpha4.6.31 (2025-03-30)

### Bug Fixes

- Updated LED command dispatch to the synchronous `WriteToDevice` call after the `MychIO` submodule bump. ([3e078c3ae](https://github.com/TeamMajdata/MajdataPlay/commit/3e078c3aebd8cec7803f85700463cdc4926d67b1))

## Alpha4.6.30 (2025-03-28)

### New Features

- Added a button test page to the sensor test scene. ([dd4bc6aad](https://github.com/TeamMajdata/MajdataPlay/commit/dd4bc6aad3a46827bcbdef1aa2e786b44f4f6998))

### Improvements

- Brightened the sensor overlay colors in the editor for easier input debugging. ([72992c5b9](https://github.com/TeamMajdata/MajdataPlay/commit/72992c5b950a66a973c0ae2a973b0ee9f4a4df63))
- Moved touch panel serial reads into a stack-allocated helper to avoid per-read allocations. ([6e373431c](https://github.com/TeamMajdata/MajdataPlay/commit/6e373431c2f907676950a607c8f7905d5abe8ce5))
- Updated the `MychIO` submodule and its `LightManager` integration. ([3640786be](https://github.com/TeamMajdata/MajdataPlay/commit/3640786be365d6ec3aa92f5b886659d056311900))

### Bug Fixes

- Fixed slide judgement timing by rounding the `SlideTables` area constants to three decimals. ([2fbd3a80f](https://github.com/TeamMajdata/MajdataPlay/commit/2fbd3a80f951d0b6ed481631988e9c15ec9d7078))
- Fixed slide arrows disappearing at the on and finished boundaries. ([d3d349ea0](https://github.com/TeamMajdata/MajdataPlay/commit/d3d349ea026d5eea2b20c89524e521796838a0be))
- Fixed autoplay hiding slide arrows too early during a slide. ([236be7ff1](https://github.com/TeamMajdata/MajdataPlay/commit/236be7ff1e287c09ce869096490007d69c8219f4))

## Alpha4.6.29 (2025-03-26)

### Bug Fixes

- Fixed the internal touch panel reader, which lost data buffered by `SerialPort.BaseStream`. ([dc194f338](https://github.com/TeamMajdata/MajdataPlay/commit/dc194f3381a72fb2126aef9327f6065b1ad33cd6))

## Alpha4.6.28 (2025-03-25)

### Bug Fixes

- Fixed the input pipeline by removing the duplicated latest-state logger writes and their locks. ([a21586487](https://github.com/TeamMajdata/MajdataPlay/commit/a21586487b76a80d7c7fb96ef83af0f88b47a37e))

## Alpha4.6.27 (2025-03-25)

### Improvements

- Disabled managed code stripping for Standalone builds. ([29f51ef20](https://github.com/TeamMajdata/MajdataPlay/commit/29f51ef20843ae30d0562518e2be6b9ad8b72e8d))

## Alpha4.6.26 (2025-03-25)

### Improvements

- Reduced lock contention in the touch panel reader by building the new states before taking the lock. ([8697d68c6](https://github.com/TeamMajdata/MajdataPlay/commit/8697d68c6e13ffe883f1f4f8082557c6f8814e7e))

### Bug Fixes

- Fixed duplicated button ring and touch panel buffering by routing both through single state change handlers. ([29da90adc](https://github.com/TeamMajdata/MajdataPlay/commit/29da90adc2fbf7160391d15a5401ff879628d101))

## Alpha4.6.25 (2025-03-25)

### New Features

- Added a `TouchSimulationRadius` setting that widens the simulated touch area for mouse and touch input. ([25a13c720](https://github.com/TeamMajdata/MajdataPlay/commit/25a13c720d4a4231ddc876b999850d26358cce61))

### Improvements

- Process priority is now set per scene instead of a global high priority. ([2c4703f3d](https://github.com/TeamMajdata/MajdataPlay/commit/2c4703f3d099748e084fb1153d3eac56d7925974))
- Removed the fixed one-second delays when loading a chart and entering the list scene. ([4b480ddfe](https://github.com/TeamMajdata/MajdataPlay/commit/4b480ddfe8b85c660c198762469211dead17534f))
- Reworked the touch judgement effects and dimmed the touch feedback flash. ([7b1a9e313](https://github.com/TeamMajdata/MajdataPlay/commit/7b1a9e313570ef539af66f895d425f4e919df53c))
- Moved online API calls from the `OnlineManager` component into a static `Online` helper. ([39e64ad25](https://github.com/TeamMajdata/MajdataPlay/commit/39e64ad25e0b0cc025f304df7db67f8c3abc4b74))
- Reorganized the game scripts into `NoteBehaviours`, `Buffers` and `Controllers` folders. ([43fc633fb](https://github.com/TeamMajdata/MajdataPlay/commit/43fc633fbd2770ddb961c858bce2db638f8da0e1))
- Added a new-song template presentation to `Doc/`. ([c6c680c8d](https://github.com/TeamMajdata/MajdataPlay/commit/c6c680c8d4015d5cea6785669979e3b01972f8a7))

### Bug Fixes

- Reworked `SensorManager` to aggregate queued reports per frame and merge the 35 reported zones onto the real sensors. ([a852dc263](https://github.com/TeamMajdata/MajdataPlay/commit/a852dc263336577e37d4ae42f638a0b24ded0b30))
- Fixed `NoteManager` button and sensor presses to trigger only on the off-to-on edge. ([a09f1d890](https://github.com/TeamMajdata/MajdataPlay/commit/a09f1d890a3ac278672bf00cb7b2fb1782083e7e))
- Fixed the game starting in the sensor test scene instead of the title screen. ([334d4dcc5](https://github.com/TeamMajdata/MajdataPlay/commit/334d4dcc5d5ccddc9f9c7fa6542d791ec05dbddf))
- Fixed classic hold end judgement to apply the touch panel offset only while the sensor is held. ([ce436d0c0](https://github.com/TeamMajdata/MajdataPlay/commit/ce436d0c0b1ca2feb94187e2c11dea6b04834c69))
- Judge offsets and judge mode are now read from settings once per note instead of every frame. ([1b1a3df61](https://github.com/TeamMajdata/MajdataPlay/commit/1b1a3df612e98b4e9cee5ead223b347c334789e2))
- Fixed the break slide effect using the wrong animation clip for curved slides. ([a34333a8f](https://github.com/TeamMajdata/MajdataPlay/commit/a34333a8fef264faa0f80719671fde106c721690))
- Fixed the list screen button lights being applied before the scene finished loading. ([8a4d2cd97](https://github.com/TeamMajdata/MajdataPlay/commit/8a4d2cd975b9ae79adfa68553d7fe365290df6cc))
- Fixed the folder icon shown for directories in the song list. ([53ac8ef93](https://github.com/TeamMajdata/MajdataPlay/commit/53ac8ef930e966277eada73bb2b11222d15c9522))

## Alpha4.6.24 (2025-03-20)

### Improvements

- Judgement timing now uses the shared judge area constants and `MajTimeline.DeltaTime`. ([c7b6dfbbe](https://github.com/TeamMajdata/MajdataPlay/commit/c7b6dfbbe53759e1032e5dcb1cd14daf0ba0878d))

### Bug Fixes

- Fixed Wi-Fi slide star rotation speed and the slide length used for its animation. ([f71968fb5](https://github.com/TeamMajdata/MajdataPlay/commit/f71968fb5b8f5df6597da6f34d697f0af2ba4eb1))
- Fixed duplicate tap and touch input handling by removing the per-note IO listeners. ([1fb18cefc](https://github.com/TeamMajdata/MajdataPlay/commit/1fb18cefc5c4d2152f4a73a21ded6612cc890968))
- Rebuilt the judgement windows from frame-length constants so touch and slide judges keep their intended timing. ([a005b7840](https://github.com/TeamMajdata/MajdataPlay/commit/a005b7840fcd857605dce2e5e7bd7e6aa121f7d3))

## Alpha4.6.23 (2025-03-19)

### New Features

- Added a `Random` chart setting with `RANDOM` and `S_RANDOM` modes. ([c0d9d44ec](https://github.com/TeamMajdata/MajdataPlay/commit/c0d9d44ece7e145bdb2177be86a621064566b139))
- Added the `SlideNoHead` and `SlideNoTrack` gameplay modifiers. ([41b92d3a9](https://github.com/TeamMajdata/MajdataPlay/commit/41b92d3a9f17696094f99a172abf41ebf60c85b7))
- Added a favorite button to the result screen. ([372507fc6](https://github.com/TeamMajdata/MajdataPlay/commit/372507fc65c72e4cff464ba41418ccdf6081f620))
- Added random song selection from the list screen with the center sensor. ([d75e00895](https://github.com/TeamMajdata/MajdataPlay/commit/d75e008951c2ee7bb5c19bd6a33f9d86972923ff))

### Improvements

- List scrolling now skips the slide animation while a direction is held. ([3b84251dc](https://github.com/TeamMajdata/MajdataPlay/commit/3b84251dc14a05cdf151e2decbf51f2a3e07354c))
- Updated the en-US, ja-JP and zh-CN localizations. ([0f095d3ee](https://github.com/TeamMajdata/MajdataPlay/commit/0f095d3ee399c1e80b8f282edba2cbab80daa26d))
- Reduced note loader work by generating the button ring and touch panel mapping tables in one pass. ([970c36481](https://github.com/TeamMajdata/MajdataPlay/commit/970c364811c4baf15baa4d62f9c07c41981b1d08))

### Bug Fixes

- Fixed hold and touch hold end judgements using the wrong release timing. ([8b6f89fcf](https://github.com/TeamMajdata/MajdataPlay/commit/8b6f89fcf7f335453e64f49b84174f279bfdce28))
- Fixed `RANDOM` and `S_RANDOM` shifting slide start positions by one sensor. ([faa17961c](https://github.com/TeamMajdata/MajdataPlay/commit/faa17961c5949b966744238e178c2abd016218f6))
- Fixed the touch group allocator when several touch notes share one sensor area. ([48ae5be3a](https://github.com/TeamMajdata/MajdataPlay/commit/48ae5be3aefefb716b062ec2523a5637c171de60))
- Fixed the hold note effect by judging holds through the shared `Judge` path. ([7dfb7d864](https://github.com/TeamMajdata/MajdataPlay/commit/7dfb7d864af05fc8c84f0bc2c16d4315bdc6e398))
- Fixed slide length and the star start position when a slide starts at sensor zero. ([fd5b9a507](https://github.com/TeamMajdata/MajdataPlay/commit/fd5b9a50724184d5b1d28b23ced9403438849e71))
- Fixed the song list sort by resetting each collection before sorting and filtering. ([e46c57b8b](https://github.com/TeamMajdata/MajdataPlay/commit/e46c57b8be939654af1ac91354f14fe7739c24be))
- Fixed the light effect during scene switching by applying a loading color and restoring white afterwards. ([2264cb311](https://github.com/TeamMajdata/MajdataPlay/commit/2264cb3118c28b596557e080b51f996adf146d3e))

## Alpha4.6.22 (2025-03-17)

### Bug Fixes

- Fixed star notes not rotating because the game start flag was tied to audio playback. ([84fbdb9ea](https://github.com/TeamMajdata/MajdataPlay/commit/84fbdb9ea490f50bd1f363203568ebec34b71202))

## Alpha4.6.21 (2025-03-17)

### Bug Fixes

- Fixed the song list acting on the wrong collection by exposing the displayed `SelectedCollection` and `SelectedSong` from `CoverListDisplayer`. ([5034c84a2](https://github.com/TeamMajdata/MajdataPlay/commit/5034c84a2b96527ff7bfd872c41773bcddb807e6))

## Alpha4.6.20 (2025-03-17)

### Bug Fixes

- Fixed the default-cover shortcut on the video loading screen to react to a button click in the current frame. ([6176b8944](https://github.com/TeamMajdata/MajdataPlay/commit/6176b8944cf6ce79786191af6ec9394d60771e84))
- Fixed recycled song cover items briefly showing the previous chart's artwork by clearing the sprite on rebind. ([7faddfe4d](https://github.com/TeamMajdata/MajdataPlay/commit/7faddfe4d34821142719e77d53c68032f0e7d66b))

## Alpha4.6.19 (2025-03-17)

### New Features

- Added `PlayerLoopFunctionAttribute` with `OnUpdate`, `OnPreUpdate`, `OnLateUpdate` and `OnFixedUpdate` variants for cached player loop dispatch. ([ac792c620](https://github.com/TeamMajdata/MajdataPlay/commit/ac792c6202bdb559b0e263035fbe3b9618c44778))

### Improvements

- Virtualized the song list, reusing a pool of 16 cover items instead of instantiating one per chart. ([a3fb619be](https://github.com/TeamMajdata/MajdataPlay/commit/a3fb619bebf67ecc97d01310e7725b87a6fc060d))
- Deferred the title screen music scan by three seconds. ([4878159ae](https://github.com/TeamMajdata/MajdataPlay/commit/4878159aecffa16d6c50fd8aab6165b5c715d6fe))

### Bug Fixes

- Fixed hold and touch hold note effect state handling and restored the missing break sound at break slide ends. ([dd76942d5](https://github.com/TeamMajdata/MajdataPlay/commit/dd76942d52d06ecda27a24c54c52c31bb9aa6d14))
- Fixed `EachLineDrop` no longer updating because its `OnLateUpdate` lacked the player loop attribute. ([c8d2cc006](https://github.com/TeamMajdata/MajdataPlay/commit/c8d2cc006511e40729ede7e4cc3152374ccf63e7))

## Alpha4.6.18 (2025-03-15)

### Bug Fixes

- Fixed the touch panel serial listener to use blocking reads with explicit read and write timeouts. ([c4d387b62](https://github.com/TeamMajdata/MajdataPlay/commit/c4d387b62bedb3fea0c0de6072428f2e52a7b49c))

## Alpha4.6.17 (2025-03-15)

### Improvements

- Touch panel sensitivity override is now always applied, and the `SensitivityOverride` setting was removed. ([64a7d27e2](https://github.com/TeamMajdata/MajdataPlay/commit/64a7d27e2fb6569f35905760831572cddb9f9a27))
- Touch panel serial reads now use a fixed `MajEnv.SERIAL_READ_BUFFER_SIZE` stack buffer with span-based packet parsing. ([d5dd67823](https://github.com/TeamMajdata/MajdataPlay/commit/d5dd678234bf01273df6918ca8c9497c6b011e39))

### Bug Fixes

- Fixed the game always booting into the `SensorTest` scene instead of entering test mode only when requested. ([534a8fb44](https://github.com/TeamMajdata/MajdataPlay/commit/534a8fb442de46264455a30b75c2f1f5d6b9e36c))
- Fixed the online like and score upload status messages not being localized. ([86f7e54ce](https://github.com/TeamMajdata/MajdataPlay/commit/86f7e54ce4e91ac95eeb97b38026f4cc1dc13298))
- Fixed sort and find not applying the entered keyword and sort type to the song list. ([9a0760f04](https://github.com/TeamMajdata/MajdataPlay/commit/9a0760f0450275400b7b4cfadfaed29ae6eac03c))
- Fixed the song ID being cleared when only the interaction panel is hidden. ([12c307fa0](https://github.com/TeamMajdata/MajdataPlay/commit/12c307fa012871b222b452cd7f33fbc106c552b8))

## Alpha4.6.16 (2025-03-13)

### Bug Fixes

- Fixed note device-usage checks to return early when the sensor index is invalid. ([6f176af48](https://github.com/TeamMajdata/MajdataPlay/commit/6f176af480538f76fb50b0b304b5b893d33ed32f))
- Reverted the `COMListener` performance change so touch panel reads rent a buffer from the shared memory pool. ([930bd9092](https://github.com/TeamMajdata/MajdataPlay/commit/930bd90926bb2f70d3ee12fc0aa580c55d226210))

## Alpha4.6.15 (2025-03-13)

### Bug Fixes

- Reverted the `COMListener` buffer changes, restoring the stack-allocated touch panel read buffer that grows on demand. ([d05ffbed0](https://github.com/TeamMajdata/MajdataPlay/commit/d05ffbed0dacbb4b1933c643a361318fa0ab4866))

## Alpha4.6.14 (2025-03-13)

### Bug Fixes

- Fixed sort and find by sorting and filtering every song collection on a background task at list load. ([18bbd1765](https://github.com/TeamMajdata/MajdataPlay/commit/18bbd17654889c19605f26c534eb04b2946902ec))

## Alpha4.6.13 (2025-03-13)

### Bug Fixes

- Fixed touch and touch hold notes not registering their grade in touch groups when judged by a sensor click. ([6ce497e80](https://github.com/TeamMajdata/MajdataPlay/commit/6ce497e804f8a7f0cfb699f72c4063948b3a2a7b))
- Fixed input debounce state being shared between sensors by tracking last trigger times per sensor index. ([ba300cc39](https://github.com/TeamMajdata/MajdataPlay/commit/ba300cc392a47d66c86e160462b560862fa422a0))
- Fixed the touch panel serial read loop to reuse a fixed 8192-byte stack buffer. ([c93c68372](https://github.com/TeamMajdata/MajdataPlay/commit/c93c683722b2fd310c742c119026d74eb3552046))

## Alpha4.6.10E (2025-03-12)

### Improvements

- Note input is now polled before the note updaters run instead of relying on area events. ([5f943e8d8](https://github.com/TeamMajdata/MajdataPlay/commit/5f943e8d8ff77852e861f2d883b2e4fd1e46e410))

### Bug Fixes

- Removed the duplicate any-area input binding in `NoteManager` so note judgments no longer fire twice. ([bf1969c0f](https://github.com/TeamMajdata/MajdataPlay/commit/bf1969c0f480cf21728f06df9623ce13d766ee3f))

## Alpha4.6.9 (2025-03-12)

### Improvements

- Input now tracks `SensorStatus` for the current and previous frame instead of boolean state arrays. ([8d0576e6d](https://github.com/TeamMajdata/MajdataPlay/commit/8d0576e6d750a2424eea7e9029d79f34c6bb011e))
- The playback speed setting can now be adjusted in 0.01 steps. ([0d742281f](https://github.com/TeamMajdata/MajdataPlay/commit/0d742281f5b9c8b43de6e7ef4da28d0117723547))
- Converted `Heap<T>` into a struct with disposal checks and added a `ReadOnlyHeap<T>` type. ([636b9c9c4](https://github.com/TeamMajdata/MajdataPlay/commit/636b9c9c4ef2b9789962c5fa596e5e7e0a90e914))
- MajTimeline now takes an `ITimeProvider` selected from the built-in time providers instead of a timer type enum. ([d3b2bfc67](https://github.com/TeamMajdata/MajdataPlay/commit/d3b2bfc67a7b5ee4dc7665e257027bd73965f912))

### Bug Fixes

- Disabled the obsolete `HeapStream` wrapper that no longer compiled after the heap rework. ([51f8a21e9](https://github.com/TeamMajdata/MajdataPlay/commit/51f8a21e9587beab70ef899f698045a0c48f6fbc))

## Alpha4.6.8 (2025-03-11)

### New Features

- Added a `ButtonRingForTouch` mod setting that makes the button ring act as a touch panel. ([c7b24d4e6](https://github.com/TeamMajdata/MajdataPlay/commit/c7b24d4e6f3f8d0de6e8c611edbc63a3b0260ffa))
- Slides and Wi-Fi notes now accept button ring input when the ring is used as a touch panel. ([d92253d56](https://github.com/TeamMajdata/MajdataPlay/commit/d92253d56d739c23ce418e02a65728e83e477f7b))

### Improvements

- Setting scene titles now use dedicated localization keys across all bundled languages. ([2f6d29eaf](https://github.com/TeamMajdata/MajdataPlay/commit/2f6d29eaf38582b030d9ef290c9037e7706a4846))
- Added `i18n` and `Tryi18n` string extension methods for localization. ([a6bab675c](https://github.com/TeamMajdata/MajdataPlay/commit/a6bab675c4e130c6c6ef771afea9180bf2014c08))
- Input state is now updated before the scene pre-update logic runs. ([bc2522ee5](https://github.com/TeamMajdata/MajdataPlay/commit/bc2522ee5f0117b4921061ef8863c323edc120ad))
- Input debounce now runs inside each input device's own pre-update pass. ([58935e80d](https://github.com/TeamMajdata/MajdataPlay/commit/58935e80d6d43776298d0b550fac4d913e026748))
- Added `Ref`, `ValueRef` and `ReadOnlyRef` reference wrapper types. ([10377a9bb](https://github.com/TeamMajdata/MajdataPlay/commit/10377a9bbaf586f970b74c052efd71f909db909f))

### Bug Fixes

- Song collections rebuilt by `CoverListDisplayer` now keep their type, location and dan metadata. ([ea045a49f](https://github.com/TeamMajdata/MajdataPlay/commit/ea045a49f7d80453fa5348c794ab69cbc8a43822))
- Background video playback now waits for `videoPlayer.isPrepared` before starting. ([2e3c0e89e](https://github.com/TeamMajdata/MajdataPlay/commit/2e3c0e89e8d459de4685d04a0b34993c4adf17bb))

## Alpha4.6.7 (2025-03-10)

### Improvements

- Touch panel serial reads now use a stack buffer instead of renting from the shared pool on every read. ([dab1845a7](https://github.com/TeamMajdata/MajdataPlay/commit/dab1845a7fea10cfc884f02c85e82fea773fb9f8))
- The song list now keeps internal collections such as the favorites list instead of copying them. ([4b6a4f4bf](https://github.com/TeamMajdata/MajdataPlay/commit/4b6a4f4bf3df1ded30208c85f99c01661a82febf))

### Bug Fixes

- Adding or removing a favorite now keeps the sorted song view in sync. ([8edeb75fa](https://github.com/TeamMajdata/MajdataPlay/commit/8edeb75fac9cd05d5dd0f1a3b63af2710a0b8d41))
- Touch panel sensitivity override is now enabled by default. ([0d3c93bdf](https://github.com/TeamMajdata/MajdataPlay/commit/0d3c93bdf1619d41b42e2a777d6a0609e0d9029b))

## Alpha4.6.6 (2025-03-10)

### New Features

- Added a favorites list screen with a button to add or remove the selected song. ([dffec38f8](https://github.com/TeamMajdata/MajdataPlay/commit/dffec38f87620b6b3308b6f00cf02ed1c942fcba))

### Improvements

- Added Unity Profiler samples around `GameUpdater` and the note updater phases. ([4903349b5](https://github.com/TeamMajdata/MajdataPlay/commit/4903349b570fa074d0dcd12dcc12d8b6b3211687))
- Added a `GameUpdater` pre-update pass that runs scene-specific logic before the regular update. ([831ace8d0](https://github.com/TeamMajdata/MajdataPlay/commit/831ace8d0aa73db97bd597d78fb26a22630729a6))
- Added `SceneSwitcher.CurrentScene` to track the active scene. ([0ac893ecd](https://github.com/TeamMajdata/MajdataPlay/commit/0ac893ecd00f8a3c02c316768ddf01b8e97d75d1))

### Bug Fixes

- Fixed `MajTimeline.UnscaledDeltaTime` reporting milliseconds instead of seconds. ([ffcb8d5b7](https://github.com/TeamMajdata/MajdataPlay/commit/ffcb8d5b76d92f9204913b50ce16f13df51eedf0))
- Fixed the song list display prefab, which referenced a removed object. ([7d56c2dd4](https://github.com/TeamMajdata/MajdataPlay/commit/7d56c2dd4fc8a222b65bc923482a0ca0ae94f84b))

## Alpha4.6.5 (2025-03-09)

### New Features

- Added a persisted `MyFavorites` song collection. ([847a7bb8f](https://github.com/TeamMajdata/MajdataPlay/commit/847a7bb8fe7bf179338f8c6909b61ee3532fc956))

### Improvements

- Updated `MajSimai` to 1.16.0 along with the other NuGet packages. ([14387383b](https://github.com/TeamMajdata/MajdataPlay/commit/14387383b831d958c505ad30608ffdd2e3a1de74))
- Charts with Simai syntax errors now show the error message on the loading screen. ([cfecfbdd2](https://github.com/TeamMajdata/MajdataPlay/commit/cfecfbdd22d3e4c9404799487ffe12fe40bac673))
- Song storage can now remove a favorite by its hash without scanning the whole list. ([543a6cf8a](https://github.com/TeamMajdata/MajdataPlay/commit/543a6cf8a2e11e18d96320483bdc48cf45f056c0))
- Song collections now implement `IReadOnlyCollection` and gained a `PlayList` storage type. ([3c4795d62](https://github.com/TeamMajdata/MajdataPlay/commit/3c4795d6287ad09ec1c1b6255e33e66cf8d4c9ec))
- Song storage is now saved when the application quits. ([8f551fd9c](https://github.com/TeamMajdata/MajdataPlay/commit/8f551fd9ccb789c6f4c3c7d32c87b9c64c79c37f))

### Bug Fixes

- Accuracy rates no longer divide by zero when a chart has no break notes. ([00dfb9f7e](https://github.com/TeamMajdata/MajdataPlay/commit/00dfb9f7e65dee5faf3b7ed619ac95e5972958ed))

## Alpha4.6.4 (2025-03-09)

### Bug Fixes

- Note timing now resolves through a registered `INoteTimeProvider`, so View mode animates notes correctly. ([72e72ef33](https://github.com/TeamMajdata/MajdataPlay/commit/72e72ef3380159397c607dbd76e3d25684b43b8e))
- Average judge time now shows `0.000s` when no judge differences were recorded. ([28f79bff2](https://github.com/TeamMajdata/MajdataPlay/commit/28f79bff2bae9e5c372fb0e973347e963e0ea3ad))

## Alpha4.6.3 (2025-03-09)

### New Features

- Touch panel sensitivity override is now applied in IO4/HID input mode. ([2412cacba](https://github.com/TeamMajdata/MajdataPlay/commit/2412cacba6ec5d6f6cb310861e00bc9172e1cb75))
- Game results now record per-note judge timing differences in `GameResult.NoteJudgeDiffs`. ([07224e882](https://github.com/TeamMajdata/MajdataPlay/commit/07224e8829d3fb5000c09fe90171b44079c7ab15))
- Added a judge timing difference graph to the result screen. ([8694284b7](https://github.com/TeamMajdata/MajdataPlay/commit/8694284b7eb976d31d5a3973e84236f898091f03))

### Improvements

- The result screen now shows the average judge timing offset and a resized diff graph. ([b3b963b64](https://github.com/TeamMajdata/MajdataPlay/commit/b3b963b646fdc281feeb5f4045d1e2df683c20eb))
- The `ObjectCounter` now caches total and current note score counters instead of recomputing them. ([2be1476ec](https://github.com/TeamMajdata/MajdataPlay/commit/2be1476ecf409ab20fec3b6fe3a748853967bb96))
- Judge diff graph curves now start at the chart baseline so the filled areas render correctly. ([2ee1a5546](https://github.com/TeamMajdata/MajdataPlay/commit/2ee1a5546ad69d1623fc3713c615659bd5c06e7a))

### Bug Fixes

- Fixed the `ObjectCounter` total base score not including touch notes. ([13573c6a8](https://github.com/TeamMajdata/MajdataPlay/commit/13573c6a80a6f629eb265d75d11a3c47e9a43e17))
- The result screen now draws the judge diff graph from the finished result instead of an empty texture. ([8d8229b36](https://github.com/TeamMajdata/MajdataPlay/commit/8d8229b36012015642a7ef4022b096cac7c1e8a1))
- Fixed the WebSocket service throwing when no `ViewManager` exists. ([f9bfaaabe](https://github.com/TeamMajdata/MajdataPlay/commit/f9bfaaabe808e3abbb5988ec76c037850cb261de))
- The `WsServer` now destroys duplicate instances and guards its socket on destroy. ([1a46a7e3b](https://github.com/TeamMajdata/MajdataPlay/commit/1a46a7e3bd8d2907c2c286a569447d0935804360))
- View mode now keeps loaded audio, cover and video across scene switches. ([edf2a988c](https://github.com/TeamMajdata/MajdataPlay/commit/edf2a988cafd1d0cd90462127d4bcb4e1d47806e))

## Alpha4.6.2 (2025-03-07)

### New Features

- View mode now reads autoplay and judge style from the user's Mod settings so chart authors can preview while writing. ([6ea796f2b](https://github.com/TeamMajdata/MajdataPlay/commit/6ea796f2bca3731c4266d37ae66a4861878643ef))
- Added a setting button to the View scene so chart authors can open settings without leaving it. ([c3ae398c1](https://github.com/TeamMajdata/MajdataPlay/commit/c3ae398c113d3705dbc5621ec1d3ea8455a33ca4))

### Improvements

- Note pools now destroy their note objects by walking the pool hierarchy, speeding up `NoteDrop.End`. ([f9d65f13f](https://github.com/TeamMajdata/MajdataPlay/commit/f9d65f13f0600b23ec627cfcfb5dbdf2394b6bda))
- View mode now selects the WASAPI shared-mode audio backend outside the editor. ([86c438d45](https://github.com/TeamMajdata/MajdataPlay/commit/86c438d4525ef30d89531ebf1c9aa37f7b62b9fc))
- Updated the `MychIO` submodule. ([f7e4070d3](https://github.com/TeamMajdata/MajdataPlay/commit/f7e4070d301dd4e661b3aa1f997aa75ce7de8896))

### Bug Fixes

- Fixed `NotePoolManager.Clear` leaving note objects behind under the pool hierarchy. ([7e9dd62e4](https://github.com/TeamMajdata/MajdataPlay/commit/7e9dd62e4aa55ef2b3995491a1446ea7bc1989f4))
- Leaving the settings screen in View mode now returns to the View scene instead of the song list. ([bb77d973c](https://github.com/TeamMajdata/MajdataPlay/commit/bb77d973c82f53bb7b95ff4fbfef15f9f7a43a6c))
- View mode now starts without a cached cover, so the default background picture is shown. ([1f64957f3](https://github.com/TeamMajdata/MajdataPlay/commit/1f64957f35b58ea5fa3776a525f962780a6a66e9))

## Alpha4.6.1 (2025-03-06)

### New Features

- Added `ReadOnlyRef<T>` and `ReadOnlyValueRef<T>` for read-only managed references. ([44159742d](https://github.com/TeamMajdata/MajdataPlay/commit/44159742de710688bdfdaaa90a52ed32154c1196))

### Improvements

- Updated the `MychIO` input plugin submodule. ([f18e6e68c](https://github.com/TeamMajdata/MajdataPlay/commit/f18e6e68cdbf7cfe7c005c4df220430263a7172a))
- Changed default settings: `TouchFeedback` off, `Topmost` off and global volume 0.8. ([00e5dcc5d](https://github.com/TeamMajdata/MajdataPlay/commit/00e5dcc5d506d7880b83bcc222d7b1919a2f47a9))

### Bug Fixes

- Fixed the previous chart's video still playing when the new chart has none. ([70a6a1783](https://github.com/TeamMajdata/MajdataPlay/commit/70a6a1783ff288e3afda4aa27963553fa1fbb99b))

## Alpha4.6 (2025-03-06)

### New Features

- Added an `xxlb` rest prompt with a blinking animation to the title screen. ([4d6a4ea2e](https://github.com/TeamMajdata/MajdataPlay/commit/4d6a4ea2e179451ff2868d6b13c9cae92f6af661))

### Improvements

- Slide updates now use a sorted `Memory<SlideQueueInfo>` queue buffer and skip empty queues. ([ca3575da6](https://github.com/TeamMajdata/MajdataPlay/commit/ca3575da69714e9714f216c78b303a7e04be317f))
- View mode now shows a loading indicator, time display and chart graph, and replies with `LoadOk`. ([59504d6e7](https://github.com/TeamMajdata/MajdataPlay/commit/59504d6e72a889f56817fb6203b67f7b909e4cf9))
- The view API now returns the playback summary with every response. ([e299ad87f](https://github.com/TeamMajdata/MajdataPlay/commit/e299ad87f7fe3a6d140ba9ed6537861a1bf28406))
- Note indexing in `NoteManager` now uses fixed arrays instead of per-area dictionaries. ([10dd7fa29](https://github.com/TeamMajdata/MajdataPlay/commit/10dd7fa29fcf6d83b0e25a0444d577717753d1cc))

## Alpha4.5.29 (2025-03-05)

### Improvements

- Mouse drags now map to touch panel zones, and multi-touch input is enabled globally. ([f148e1b19](https://github.com/TeamMajdata/MajdataPlay/commit/f148e1b19ac34499c0cf04c51c35f0609cd34406))

### Bug Fixes

- Allowed charts without notes to play in view mode instead of failing to load. ([eb15d047f](https://github.com/TeamMajdata/MajdataPlay/commit/eb15d047fd01d0e7e313acbd1d1c2473323b1b2a))
- Fixed touch feedback effects staying hidden after being reset. ([c9a170ca2](https://github.com/TeamMajdata/MajdataPlay/commit/c9a170ca292e78344204057afa7f6690ad47ffcd))
- Fixed the view scene filling the disk by stopping the background video on load. ([947f37e0b](https://github.com/TeamMajdata/MajdataPlay/commit/947f37e0bb84ce01d1bbb0bda522f48844716a2b))

## Alpha4.5.28 (2025-03-04)

### New Features

- Added the `--view-mode` and `--test-mode` command-line arguments to select the running mode at launch. ([c96afe433](https://github.com/TeamMajdata/MajdataPlay/commit/c96afe4333ec1ea6e7777ad11422e0ff2c4acd74))

### Improvements

- Result reporting in `ObjectCounter` now happens in `OnLateUpdate`, deferring outline and xxlb dance requests. ([e7af69a3c](https://github.com/TeamMajdata/MajdataPlay/commit/e7af69a3c795657b487c5c288aeb525070d09917))
- Changed the default graphics API to Direct3D 11. ([be3faae99](https://github.com/TeamMajdata/MajdataPlay/commit/be3faae9931f1ae7277b43fede4498646b926515))
- Instance lookups in `Majdata<T>` now go through unsafe pointers instead of a static field. ([109032ab3](https://github.com/TeamMajdata/MajdataPlay/commit/109032ab363a9c00cdbfa9c4939ccad222a039d0))

### Bug Fixes

- Fixed truncated view-mode audio by forcing the WASAPI shared backend and updating note audio before note movement. ([b91b834d5](https://github.com/TeamMajdata/MajdataPlay/commit/b91b834d5f2140870109278a6e700f1240f3c3c8))
- Fixed star rotation in view mode by deriving `IsStart` from the playback state. ([6823072fa](https://github.com/TeamMajdata/MajdataPlay/commit/6823072fac675260dd6a26dbd725b5c5b2026107))
- Fixed video playback by updating the bundled `MajSimai` parser package to 1.11.0. ([abf8cfa95](https://github.com/TeamMajdata/MajdataPlay/commit/abf8cfa95a2fb05a8e97e81683a54ab5035ad862))

## Alpha4.5.27 (2025-03-03)

### New Features

- Added a WebSocket server on `ws://127.0.0.1:8083/majdata` with typed request and response messages for the view scene. ([1250e18d5](https://github.com/TeamMajdata/MajdataPlay/commit/1250e18d5237348b9418a2bea5dfc82e17a93ca8))
- Implemented the view API handlers for the `load`, `play`, `pause`, `stop` and `status` requests. ([84966d3dd](https://github.com/TeamMajdata/MajdataPlay/commit/84966d3dd769e304763c770e47bb7929e7501c0c))
- Added a `parse` request and a `PlaybackMode` enum so view playback can start from raw Simai text. ([50e976cca](https://github.com/TeamMajdata/MajdataPlay/commit/50e976cca675d8f1955015b9d6a9d89173848ad7))
- View playback now applies a speed multiplier and a configurable timing offset. ([053067684](https://github.com/TeamMajdata/MajdataPlay/commit/053067684339944466c6f362a50fbb98c78eae2c))
- The view server can load audio, image and video assets from raw bytes instead of file paths. ([c3e9be9e8](https://github.com/TeamMajdata/MajdataPlay/commit/c3e9be9e81a5129084738d8770c168a346a60df7))
- View mode now renders notes by driving the note pools from the view timeline. ([56b40c504](https://github.com/TeamMajdata/MajdataPlay/commit/56b40c504e3790eed1e34dcd3fb4906473758894))
- The view server broadcasts the playback summary to all clients as a heartbeat. ([c2bd6f05e](https://github.com/TeamMajdata/MajdataPlay/commit/c2bd6f05ee5533d88d704ffe128bc6d54e12ebc2))
- The `stop` request now clears pooled notes, touch borders and note audio before returning to idle. ([88cd872e2](https://github.com/TeamMajdata/MajdataPlay/commit/88cd872e28618dd59d8c944019b037377f0ec71b))

### Bug Fixes

- Fixed note effects lingering between view loads by resetting the effect pool. ([2832c2a5f](https://github.com/TeamMajdata/MajdataPlay/commit/2832c2a5f35078360997261f73cda385381054f5))
- Fixed the background video ignoring pause and resume in view mode. ([a43eff14f](https://github.com/TeamMajdata/MajdataPlay/commit/a43eff14f21a7b376a576e07ed02510faf99eaf8))
- Fixed resuming view playback not restoring the timer and video position. ([17bcb737f](https://github.com/TeamMajdata/MajdataPlay/commit/17bcb737f43de7aaf2d72ac78a5272dd7cef973f))
- Fixed the view server ignoring binary WebSocket frames. ([a7ab0567d](https://github.com/TeamMajdata/MajdataPlay/commit/a7ab0567d48d5f5f292c2b12d960051416ce7473))
- Fixed null-reference exceptions in view mode, which can now be entered directly from the `Init` scene. ([b1b8ce489](https://github.com/TeamMajdata/MajdataPlay/commit/b1b8ce4892e6c6d31852f4a78bfff6c2f37af0e7))

## Alpha4.5.26 (2025-03-01)

### Improvements

- Reworked the list and result UI with regenerated fonts, and made the empty-chart notice localized with a one-second return. ([3eb0d280b](https://github.com/TeamMajdata/MajdataPlay/commit/3eb0d280b4b762275c53f85fd90e83c523af280d))
- Reworked the title screen layout and animations with updated loading and `xxlb` artwork. ([93bc1a2a9](https://github.com/TeamMajdata/MajdataPlay/commit/93bc1a2a9a319b6d7d5f6d19bae3f52ff891372e))

### Bug Fixes

- Fixed the like button and its text appearing on the result screen for local charts. ([56dd1bad7](https://github.com/TeamMajdata/MajdataPlay/commit/56dd1bad74b068867d186ef837c27d56d34dfa8a))

## Alpha4.5.25 (2025-02-28)

### New Features

- Added the `Display.Topmost` setting so the window is only forced on top when enabled. ([b480e3411](https://github.com/TeamMajdata/MajdataPlay/commit/b480e34119afd999085f0ea18195c66c75d223ab))

## Alpha4.5.24 (2025-02-28)

### New Features

- Added the `Debug.Direct3DMaxQueuedFrames` setting to control `QualitySettings.maxQueuedFrames`. ([0a47bae22](https://github.com/TeamMajdata/MajdataPlay/commit/0a47bae22dae6eeaf8f76186f5a94e2f8ab9fd87))

### Improvements

- The time display is now driven by `INoteController` and only rewrites its text when the displayed second changes. ([4a50602c1](https://github.com/TeamMajdata/MajdataPlay/commit/4a50602c12a204278a62d2e22b1d3e607ee164c0))
- Note and component update loops now use index-based iteration and cached delegates instead of enumerable wrappers. ([959e759e1](https://github.com/TeamMajdata/MajdataPlay/commit/959e759e170df88ddf4508bf274918ddfd47d41d))
- Replaced `LoadJustSprite` with a pooled `SlideOK` component that selects just sprites by slide shape. ([d8226cf1b](https://github.com/TeamMajdata/MajdataPlay/commit/d8226cf1b6867c3dea8f9753f176ad0d86b22f63))
- Slide OK effects now deactivate themselves after 0.5 seconds and restore their default material. ([4edf1d23d](https://github.com/TeamMajdata/MajdataPlay/commit/4edf1d23d333d418f1ea00df75d6a339dd578a00))

## Alpha4.5.23 (2025-02-28)

### Improvements

- Log writeback now runs on a dedicated long-running task with a lock instead of awaiting every batch. ([aabb3e64e](https://github.com/TeamMajdata/MajdataPlay/commit/aabb3e64ecf783b5e7ae4fc65cd4617c58323f51))
- Input event handlers are now static and enqueue sensor states directly, removing per-event closures and hold debug logging. ([94a99ce24](https://github.com/TeamMajdata/MajdataPlay/commit/94a99ce2449436cd21f0c46f55423b9c2548525a))

## Alpha4.5.22 (2025-02-28)

### Improvements

- Note SFX scheduling now lives in `NoteAudioManager` instead of `GamePlayManager`. ([f23a17a43](https://github.com/TeamMajdata/MajdataPlay/commit/f23a17a435e3855b709d37f355a4273d555ffff6))
- Note pools now store timing points in `Memory<T>` and walk them with `ref` access. ([f6d0e0fbd](https://github.com/TeamMajdata/MajdataPlay/commit/f6d0e0fbd50c2dd5fe333583e9fad5ba60cf1b9d))
- Each-line notes now resolve their controller once in `Awake` instead of on activation. ([8e5cc5a00](https://github.com/TeamMajdata/MajdataPlay/commit/8e5cc5a00c86bad1d1aa33afa99b5bd2fb64962c))
- Touch borders now cache their child renderers and sprites at startup. ([ef8eb9a8c](https://github.com/TeamMajdata/MajdataPlay/commit/ef8eb9a8c8a244564a9adc55c4e1fa4770b96011))
- Touch note geometry moved into a static `NoteHelper` shared by all touch notes. ([6a1c7cea8](https://github.com/TeamMajdata/MajdataPlay/commit/6a1c7cea86b71d9f2a2a5609297156c7247ae3d4))
- Touch note positions on the A, B and E rings were adjusted. ([a78f2e8a3](https://github.com/TeamMajdata/MajdataPlay/commit/a78f2e8a39c76f55e7ee51454ff022923f43e14f))
- Default note pool capacities were reduced. ([edad24570](https://github.com/TeamMajdata/MajdataPlay/commit/edad2457061fe18d28be2333476a2227c88218fd))

### Bug Fixes

- Fixed each-line notes not receiving their members because the pooling info stored a `GameObject` instead of a `NoteDrop`. ([0aef9ef47](https://github.com/TeamMajdata/MajdataPlay/commit/0aef9ef473394afbc699f7dd118a2e58a72caf8b))

## Alpha4.5.21 (2025-02-27)

### New Features

- The View scene HTTP server now handles GET and POST requests from the editor. ([224371d62](https://github.com/TeamMajdata/MajdataPlay/commit/224371d62d771936748eb31752d4464bb009faa4))
- Dan charts can now override gameplay mods through a `Mods` entry in `DanInfo`. ([2289798c0](https://github.com/TeamMajdata/MajdataPlay/commit/2289798c0d27107e68c75a058ee5c0de3bddcce7))

### Improvements

- Note SFX playback was consolidated into `NoteAudioManager`. ([adb6c82d1](https://github.com/TeamMajdata/MajdataPlay/commit/adb6c82d161e3de948fcd1eacfb1aa8329828292))
- Answer SFX playback now runs on a long-running background thread with below-normal priority. ([1006366bf](https://github.com/TeamMajdata/MajdataPlay/commit/1006366bf9b75d1a094c4a44948c53fbc541abbe))
- The game window is set to topmost on Windows at startup. ([331bfb82b](https://github.com/TeamMajdata/MajdataPlay/commit/331bfb82b0a44b5044a78894a9caf06b886644ac))
- LED output now honors the `Led.Enable` setting. ([18d028128](https://github.com/TeamMajdata/MajdataPlay/commit/18d0281282351bb1c40105fae4db2cca55a5755a))
- View-mode initialization moved into `EnterView`, and `MajEnv.Mode` is now settable. ([d67196f13](https://github.com/TeamMajdata/MajdataPlay/commit/d67196f13771fe4250b7806c80458e8405a32d19))

## Alpha4.5.20 (2025-02-25)

### Improvements

- Added an `Init` scene that hosts the persistent managers and loads before `Title`. ([de68245cd](https://github.com/TeamMajdata/MajdataPlay/commit/de68245cdf98be1d3658ef94aaab763fdd5c34f7))
- Replaced the `UnityRawInput` plugin with an in-house keyboard listener. ([0af69a35f](https://github.com/TeamMajdata/MajdataPlay/commit/0af69a35feccd9e2ff89a39bf3ded2373a247d4f))
- Keyboard input now falls back to `Input.GetKey` on non-Windows platforms. ([7a6e0d520](https://github.com/TeamMajdata/MajdataPlay/commit/7a6e0d520060958b614bb7c80e818672d1b47ec0))
- Sensors no longer derive from `MonoBehaviour`, removing per-sensor component overhead. ([f57c521d9](https://github.com/TeamMajdata/MajdataPlay/commit/f57c521d957f5543e0e290752dd4efb8bdbf9905))
- Input debounce is now off by default and the default SFX volume is lower. ([460222f3b](https://github.com/TeamMajdata/MajdataPlay/commit/460222f3bf3a5b86de58022ca58d4303ed96e3f2))
- Judge grade members were renamed to ordinal names such as `LateGreat2nd` and `FastPerfect3rd`. ([e71e2f77b](https://github.com/TeamMajdata/MajdataPlay/commit/e71e2f77bae89dbb4fc29abf38a485bdec0e356a))

### Bug Fixes

- Fixed `JudgeInfo` failing to read judge counts saved under the legacy grade names. ([87fc01e04](https://github.com/TeamMajdata/MajdataPlay/commit/87fc01e046ac9e28c9224e588e4481266da3771d))
- Fixed hold, slide and touch judgement windows, which mixed seconds and millisecond thresholds. ([60e12298e](https://github.com/TeamMajdata/MajdataPlay/commit/60e12298eba1585961c5fad8078d0ce97b58d9e0))
- Fixed slide judgement comparing the offset in seconds against millisecond boundaries. ([de9ea6d80](https://github.com/TeamMajdata/MajdataPlay/commit/de9ea6d8008d371b90ba5adcb4929197f7153113))
- Fixed classic-mode hold end windows to 66.7/133.3/200 ms. ([526828b1c](https://github.com/TeamMajdata/MajdataPlay/commit/526828b1c292eece6105ae028aa55d418e67ef31))

## Alpha4.5.19 (2025-02-24)

### New Features

- Added a dedicated `TapPerfectEffectDisplayer` effect for perfect tap judgments. ([216f5f943](https://github.com/TeamMajdata/MajdataPlay/commit/216f5f9437851dda3f846c1da88057a9291263d0))

### Improvements

- Tap and touch effects were split into per-grade displayers to cut per-frame work. ([c2a3ed0b8](https://github.com/TeamMajdata/MajdataPlay/commit/c2a3ed0b8450bfc1ca921fdb7507fda763c81628))
- Judge text and fast/late displayers now cache transforms and animator hashes. ([5667beabb](https://github.com/TeamMajdata/MajdataPlay/commit/5667beabba17e4f29812b072f33b3c7c1e95427a))
- Gameplay timing now advances from `Update` instead of `FixedUpdate`. ([462b997eb](https://github.com/TeamMajdata/MajdataPlay/commit/462b997eb3578c9fcac1ad8de9b4b7495857a35e))
- Log writeback in `MajDebug` now uses a `ConcurrentQueue` and a background task. ([763aa81f8](https://github.com/TeamMajdata/MajdataPlay/commit/763aa81f8f6939f9c1b710715af864fe875ac8a8))

### Bug Fixes

- Fixed the hold effect resetting and restarting every frame while the note was held. ([edaae614b](https://github.com/TeamMajdata/MajdataPlay/commit/edaae614b818b301e4871f3fdbdd032f0286656a))
- Fixed hold and touch-hold notes ending after a momentary release. ([7566a9fed](https://github.com/TeamMajdata/MajdataPlay/commit/7566a9fed1b1208fbc32a4a4cbfedc632063c401))
- Fixed online song covers showing the empty cover when the cached file existed. ([50fdf4771](https://github.com/TeamMajdata/MajdataPlay/commit/50fdf477147bd45f5aca5986fb71fa9656ab8b9b))

## Alpha4.5.18 (2025-02-22)

### New Features

- Touch panel serial baud rate is now configurable through the `BaudRate` input setting. ([d0f4fc4a2](https://github.com/TeamMajdata/MajdataPlay/commit/d0f4fc4a256904353f86ac7a60f1720b268f4118))
- LED devices now read their COM port and baud rate from settings. ([2d34f5f05](https://github.com/TeamMajdata/MajdataPlay/commit/2d34f5f05a93fc396a68c8a8331a251417825d9d))

### Improvements

- All LED lights are now turned off before the game exits. ([2bb18d7cf](https://github.com/TeamMajdata/MajdataPlay/commit/2bb18d7cf487fd62591afc669f2efac17a3e9b9b))
- The default graphics API on Windows is now D3D12. ([789fad664](https://github.com/TeamMajdata/MajdataPlay/commit/789fad6645b2b2c9fc9baf01cad9a42cead2de6f))

### Bug Fixes

- Fixed a slide that was mapped to sensor A1 instead of B1 in the slide table. ([aec87f744](https://github.com/TeamMajdata/MajdataPlay/commit/aec87f744a617bc5068ce5935c4676f96d6a29e6))

## Alpha4.5.17 (2025-02-20)

### New Features

- Added a `Judge.AnswerOffset` setting that shifts answer-sound playback timing. ([1afe56f26](https://github.com/TeamMajdata/MajdataPlay/commit/1afe56f266b0cc3ec77a13ad3bbb647f18ba8c86))

### Improvements

- Hold notes now ignore releases shorter than 50 ms so the hold effect no longer flickers. ([97829c749](https://github.com/TeamMajdata/MajdataPlay/commit/97829c7490032ae825fde3d1d886cd0c4e9bfb4d))
- Touch-hold notes now start their hold effect once per hold instead of every frame. ([081953ddc](https://github.com/TeamMajdata/MajdataPlay/commit/081953ddc0b19fbb820902c61d8d51fe1ba6c1dc))

## Alpha4.5.16 (2025-02-20)

### New Features

- Added a `SensorTest` scene that highlights pressed sensors for hardware diagnostics. ([36f0913d3](https://github.com/TeamMajdata/MajdataPlay/commit/36f0913d3d49b00fe9e6b4b043089da8972f154f))
- The sensor test scene now shows the number of every sensor. ([8c5ff29d9](https://github.com/TeamMajdata/MajdataPlay/commit/8c5ff29d99a8ff9fd154e0d31e8e097fdff433ce))
- Added a `--test-mode` launch argument that boots directly into the sensor test scene. ([8a9842bbd](https://github.com/TeamMajdata/MajdataPlay/commit/8a9842bbddd823d0c41cc99d0279965ae9dbb3d0))
- Added a `VSync` display setting and renamed the frame-rate cap to `FPSLimit`. ([1107ab2ca](https://github.com/TeamMajdata/MajdataPlay/commit/1107ab2ca3d5860ddfe11fb9bb4feda7f0792e85))

### Improvements

- MajSimai is now consumed from a NuGet package instead of a submodule. ([c9e7278fe](https://github.com/TeamMajdata/MajdataPlay/commit/c9e7278fecdeb256c13caf1ecdeb3d27a150dda9))
- Touch panel polling now reads the serial stream synchronously on a dedicated task, improving input response. ([6add5591c](https://github.com/TeamMajdata/MajdataPlay/commit/6add5591ca694fdf7f4a4452e38893a3bf0cdcfe))
- The `MajEnv` static cache now holds the break, default and hold-shine materials. ([8bdfb09a9](https://github.com/TeamMajdata/MajdataPlay/commit/8bdfb09a9b1e9cfb9dfd720cdbeecef0d6620de4))
- Song list covers were split into `SongCoverSmallDisplayer` and `FolderCoverSmallDisplayer`. ([8b0e84ac3](https://github.com/TeamMajdata/MajdataPlay/commit/8b0e84ac36ba9fa22291102cc3f1f45f4f38e375))
- Updated the English localization wording for offset, judgment and volume settings. ([37dbcd114](https://github.com/TeamMajdata/MajdataPlay/commit/37dbcd1147af88897fec24a91035ddc2683f4633))

### Bug Fixes

- Fixed song detail preloading iterating over the cover list instead of the song list. ([b4e7984a2](https://github.com/TeamMajdata/MajdataPlay/commit/b4e7984a29e9c4b78397891c7751fcedb58e82ac))
- Fixed `ChartAnalyzer` throwing on charts that contain no notes. ([bf978aae6](https://github.com/TeamMajdata/MajdataPlay/commit/bf978aae6bea6f1a4c65332c9330d9e9efdd1f87))
- Fixed the 2367 exit shortcut so it behaves like the in-game back button. ([47a9d4fa8](https://github.com/TeamMajdata/MajdataPlay/commit/47a9d4fa8b5837816029f0f74b8667204f554bf0))
- Fixed `GamePlayManager` null references while loading notes into the pool. ([224999f88](https://github.com/TeamMajdata/MajdataPlay/commit/224999f880f57ff8a7f9271b054a23c6925781d3))

## Alpha4.5.15E (2025-02-15)

### Improvements

- IO polling now runs from `Update` instead of a fixed-step update. ([5392abb70](https://github.com/TeamMajdata/MajdataPlay/commit/5392abb7041bc01944b4fd5bf31ec9ba78fe1928))

### Bug Fixes

- Fixed the cover preloader throwing when a song entry was still null. ([b1682bd6b](https://github.com/TeamMajdata/MajdataPlay/commit/b1682bd6bf68c3eec49fbcaedf588cb704987095))
- Fixed a null reference in `CoverSmallDisplayer` by reading `ListManager` in `Start` instead of `Awake`. ([714172aed](https://github.com/TeamMajdata/MajdataPlay/commit/714172aed04a51f7dce7e870365ac18f1519d466))

## Alpha4.5.15 (2025-02-15)

### Bug Fixes

- Fixed the cover preloader throwing when a song entry was still null. ([869aa8345](https://github.com/TeamMajdata/MajdataPlay/commit/869aa8345ef105ad4d0da4278e35944e9f97fba6))
- Fixed a null reference in `CoverSmallDisplayer` by reading `ListManager` in `Start` instead of `Awake`. ([bf6248aa9](https://github.com/TeamMajdata/MajdataPlay/commit/bf6248aa93809ac5ab1f36640c2fd9e9846748a0))

## Alpha4.5.14E (2025-02-15)

### Improvements

- Input polling and the too-late note check now run from `Update` instead of `FixedUpdate`. ([5392abb70](https://github.com/TeamMajdata/MajdataPlay/commit/5392abb7041bc01944b4fd5bf31ec9ba78fe1928))

### Bug Fixes

- Fixed the `CoverSmallDisplayer` null reference by reading the cancellation token after `ListManager` is resolved. ([714172aed](https://github.com/TeamMajdata/MajdataPlay/commit/714172aed04a51f7dce7e870365ac18f1519d466))

## Alpha4.5.14 (2025-02-15)

### Bug Fixes

- Fixed a null reference in `CoverSmallDisplayer` by resolving `ListManager` in `Start`. ([bf6248aa9](https://github.com/TeamMajdata/MajdataPlay/commit/bf6248aa93809ac5ab1f36640c2fd9e9846748a0))

## Alpha4.5.13 (2025-02-14)

### Improvements

- Renamed `SensorType` to `SensorArea` and its extension helpers to match. ([20be127ac](https://github.com/TeamMajdata/MajdataPlay/commit/20be127ac5a724e56f437f6e1d8cd221d826973d))
- Added `MajCache` and cached chart analysis results to avoid recomputing them. ([fa55c7e0a](https://github.com/TeamMajdata/MajdataPlay/commit/fa55c7e0a64a665dfdb2b30448092ecaf9b1227f))
- The mouse cursor is now hidden during gameplay and restored on exit. ([3974ffdee](https://github.com/TeamMajdata/MajdataPlay/commit/3974ffdeef1e967c29576a3a5199032d54d082f2))
- Moved `ListManager` instance registration from its constructor to `Awake`. ([f18a64e59](https://github.com/TeamMajdata/MajdataPlay/commit/f18a64e59c3617c7b92d7955666ef50878c09695))
- Increased the default button LED highlight duration from 300 ms to 500 ms. ([35b3417bc](https://github.com/TeamMajdata/MajdataPlay/commit/35b3417bc9889443ae7845069e5e075ee8f5169d))
- Moved the API documents into `Doc/` and added an event proposal document. ([03c9d94bd](https://github.com/TeamMajdata/MajdataPlay/commit/03c9d94bd1e765085b0550f06b8e47b1042cd77e))

### Bug Fixes

- Fixed the 2367 and 3456 hold shortcuts firing in practice mode and during the first five seconds. ([a4fd9b382](https://github.com/TeamMajdata/MajdataPlay/commit/a4fd9b3822e60b2509b44d84026e85288558b746))

## Alpha4.5.12 (2025-02-14)

### Bug Fixes

- Input debounce now runs in `InputManager` instead of the HID and IO4 listeners, preventing lost input events. ([600b5da8e](https://github.com/TeamMajdata/MajdataPlay/commit/600b5da8e4d304d6f9a458cfc20f50f0353a2160))

## Alpha4.5.11 (2025-02-13)

### New Features

- Added the `Game.RenderQuality` setting with six levels from `VeryLow` to `Ultra`. ([761ed0c04](https://github.com/TeamMajdata/MajdataPlay/commit/761ed0c049d71e4679dddb96658f9dd07b279cf6))
- Added note pool capacity settings for tap, hold, touch, touch hold and each-line notes. ([0c5029523](https://github.com/TeamMajdata/MajdataPlay/commit/0c502952307baca8987ab3e7dacaca4273c9da29))
- Added `Game.TrackSkip` and `Game.FastRetry` settings, triggered by holding 2367 or 3456 for one second. ([771b2ac96](https://github.com/TeamMajdata/MajdataPlay/commit/771b2ac962397a92c80eb3733343fce48046b6d5))
- Added a loading animation to song cards while their covers are being fetched. ([abb07eac5](https://github.com/TeamMajdata/MajdataPlay/commit/abb07eac5cd73d645229a29d101ff3fb5c0d7d9e))

### Improvements

- Gameplay now waits for all list background tasks to suspend before loading the chart. ([14a52b1d0](https://github.com/TeamMajdata/MajdataPlay/commit/14a52b1d030a3ac44cc4ad4fde08c95194fa0a6d))
- Default input polling is now 1 ms with a 16 ms debounce threshold. ([41d948359](https://github.com/TeamMajdata/MajdataPlay/commit/41d948359b70d30987f5eb5e9ef64961381981b3))
- Refactored the gameplay state machine into the `GamePlayStatus` enum. ([289dbf46c](https://github.com/TeamMajdata/MajdataPlay/commit/289dbf46c862a14e9ee1f8a24efcde82c02b5fa7))
- Applied aggressive inlining and allocation cleanup across note hot paths. ([91ca115db](https://github.com/TeamMajdata/MajdataPlay/commit/91ca115db6af016296e8e162038dbf8654b7d6c0))

### Bug Fixes

- Fixed the empty-chart countdown blocking the return to the list; pressing P1 now skips it. ([091b698b7](https://github.com/TeamMajdata/MajdataPlay/commit/091b698b72011c39fbf3a1e5793b42b44de4b674))
- Fixed a deadlock when loading online song assets. ([860661069](https://github.com/TeamMajdata/MajdataPlay/commit/860661069d1110a189f4db7fad6ba355e18ff731))
- Fixed slide start and arrive timings being swapped in `SlideDrop` and `WifiDrop`. ([86cb5764d](https://github.com/TeamMajdata/MajdataPlay/commit/86cb5764d3c512fe147cfcb576d918c683d9afcd))
- Fixed slide remaining time and note effect pool initialization. ([3fbb00bad](https://github.com/TeamMajdata/MajdataPlay/commit/3fbb00bad5db81ec732e2b3d0da405ef08db865f))
- Fixed a null reference in the small cover displayer when no loading indicator is assigned. ([17cea9382](https://github.com/TeamMajdata/MajdataPlay/commit/17cea93829acebf4cc2a9d0e30630d2ebea4cb23))

## Alpha4.5.10 (2025-02-11)

### Bug Fixes

- Fixed autoplay judging notes while autoplay is disabled. ([bf7b2a1d4](https://github.com/TeamMajdata/MajdataPlay/commit/bf7b2a1d4bcb3b5bc39300e643ca9765892381a3))

## Alpha4.5.9 (2025-02-11)

### New Features

- Added a `View` scene with `RunningMode.View` so the game can be driven by external tooling. ([0ec889d1c](https://github.com/TeamMajdata/MajdataPlay/commit/0ec889d1ceb6a86d4385eba6e512b95df24ee1b6))
- Added `ViewManager` to load charts, audio tracks, covers and PVs for external preview requests. ([05cf9af56](https://github.com/TeamMajdata/MajdataPlay/commit/05cf9af56bc214ed5c7f4f36298b1e8687068102))
- Added a localhost HTTP server and a `MajdataPipe` named pipe that reports the chosen port. ([e7dbadc72](https://github.com/TeamMajdata/MajdataPlay/commit/e7dbadc7256e58a031525eea8de3dc50e5bb3085))
- Added `AutoplayMode` with `Enable` and `DJAuto` modes, replacing the boolean `AutoPlay` setting. ([1b3ff2864](https://github.com/TeamMajdata/MajdataPlay/commit/1b3ff286456bf681205c6a1323ae330a0932fa7b))

### Improvements

- Notes now read timing, materials and autoplay state through the new `INoteController` interface. ([f171a8c2c](https://github.com/TeamMajdata/MajdataPlay/commit/f171a8c2c24e8283aeb603054d71d10a53b62d41))
- Autoplay judging now runs from the note update loop instead of a per-note async task. ([e30501576](https://github.com/TeamMajdata/MajdataPlay/commit/e30501576d06468adafe89070104c9e9e929cb74))
- Added the external editor API proposal and a song card UI mockup. ([3921b5fe3](https://github.com/TeamMajdata/MajdataPlay/commit/3921b5fe3d9bd6fbaca9246834e5a7ffe5a99c74))

### Bug Fixes

- Fixed the E8 touch zone not responding because its touch panel report was discarded. ([9935a0a96](https://github.com/TeamMajdata/MajdataPlay/commit/9935a0a965ddb1ab4f750f3a70769f63e2e991c0))

## Alpha4.5.8 (2025-02-10)

### Bug Fixes

- Fixed the skip button not responding because button reports above index 7 were discarded. ([268cfc005](https://github.com/TeamMajdata/MajdataPlay/commit/268cfc005749f02362f83c5e2ff0146b5db94fdd))

## Alpha4.5.7 (2025-02-10)

### New Features

- Added the `Judge.TouchPanelOffset` option to compensate touch panel latency for hits that do not come from buttons. ([59ce032cb](https://github.com/TeamMajdata/MajdataPlay/commit/59ce032cba1e8dd51821b8c45fc2ead16c08a508))

### Improvements

- Async continuations now run on `UniTaskSynchronizationContext` instead of the default Unity context. ([d570824f4](https://github.com/TeamMajdata/MajdataPlay/commit/d570824f4b4d759de597f33caeb8e3974a8a12a4))

### Bug Fixes

- Fixed the touch panel COM handler accepting packets whose body is not exactly 7 bytes. ([35262ca6b](https://github.com/TeamMajdata/MajdataPlay/commit/35262ca6b5f752d9771b7aa159f7c7eeaed4055c))

## Alpha4.5.6 (2025-02-09)

### Improvements

- Input listeners now queue timestamped `InputDeviceReport` items that `SensorManager` drains. ([156ef8a14](https://github.com/TeamMajdata/MajdataPlay/commit/156ef8a14f4052f4d9c10369a9314b19b09ea6b3))

### Bug Fixes

- Fixed touch panel input being queued into the button ring buffer instead of the touch buffer. ([8eb00603a](https://github.com/TeamMajdata/MajdataPlay/commit/8eb00603a6d37bdcd284b9076dcad25661a42908))
- Fixed serial input blocking the main thread by moving reads into a background task. ([c961f9626](https://github.com/TeamMajdata/MajdataPlay/commit/c961f9626d35bcd694e853c96bb2be235071d11a))
- Online songs now show per-file download progress on the loading screen. ([64e098a44](https://github.com/TeamMajdata/MajdataPlay/commit/64e098a44d213cffade935675571bfebd409f3ca))

## Alpha4.5.5 (2025-02-07)

### Bug Fixes

- Restored the debug-build guard so Unity log forwarding is not registered in debug builds. ([2458c01b0](https://github.com/TeamMajdata/MajdataPlay/commit/2458c01b0d2a081e52e1f15ee00eac46d540ebf1))

## Alpha4.5.4 (2025-02-07)

### Bug Fixes

- Fixed `CoverBigDisplayer` setup order and let debug builds report the placeholder game version. ([74ebfa7df](https://github.com/TeamMajdata/MajdataPlay/commit/74ebfa7dfd7c3e12a936ada0774d9c3b5cb3429a))

## Alpha4.5.3 (2025-02-07)

### Bug Fixes

- Fixed `SongStorage` aborting a whole folder scan when one chart failed to parse. ([18e53e00c](https://github.com/TeamMajdata/MajdataPlay/commit/18e53e00c1d2d0718d6df9e48b15dbe7aabf8116))

## Alpha4.5.2 (2025-02-07)

### New Features

- Added a touch panel sensitivity override that is written to the panel over serial. ([8495be552](https://github.com/TeamMajdata/MajdataPlay/commit/8495be552ded923e90042282b8097c429cc291a7))

### Improvements

- Chart analysis now runs asynchronously and returns a `MaidataAnalyzeResult`. ([5043df519](https://github.com/TeamMajdata/MajdataPlay/commit/5043df519e28750badba1b57d7f5fa9bcbc5497f))

### Bug Fixes

- Fixed the BG info header fade-out animation and its trigger for combo display modes. ([0fa2e6189](https://github.com/TeamMajdata/MajdataPlay/commit/0fa2e618999cf617f0866955ce335a578c69d495))
- Fixed online video lookups so absent videos are remembered instead of retried. ([719cf7dfc](https://github.com/TeamMajdata/MajdataPlay/commit/719cf7dfc927ef9079342553e6cee1a166266962))
- Fixed the touch panel sensitivity override hanging when the panel does not support it. ([48748b7f2](https://github.com/TeamMajdata/MajdataPlay/commit/48748b7f27cc1c594b10dbc308fb2cc6898409b5))

## Alpha4.5.1 (2025-02-04)

### New Features

- Added `ISongDetail` and an `OnlineSongDetail` that caches MajNet charts, audio, covers and video per hash. ([af346595a](https://github.com/TeamMajdata/MajdataPlay/commit/af346595a4ef17fed8de0deb3cea11186b88efd1))
- Reworked `SongDetail` into a local-only type and routed every caller through `ISongDetail`. ([3162e3aa4](https://github.com/TeamMajdata/MajdataPlay/commit/3162e3aa403fe75b802193ab0dfba3dddc450136))

### Improvements

- Switched chart parsing from `MajSimaiDecode` to the new `MajSimai` package. ([13336086d](https://github.com/TeamMajdata/MajdataPlay/commit/13336086d9e7e188aa10189b81bd924251e95d58))
- Reworked the LED refresher in `LightManager`. ([628adb832](https://github.com/TeamMajdata/MajdataPlay/commit/628adb8328943c845eec9aaaaf85ee993af1518c))
- Reworked the serial port and raw keyboard listeners into long-running async loops. ([0f3622179](https://github.com/TeamMajdata/MajdataPlay/commit/0f3622179984e1a3e266db2082e1de511c3321a5))
- Changed the default input polling to 2 ms and the debounce threshold to 5 ms. ([0322c0f2c](https://github.com/TeamMajdata/MajdataPlay/commit/0322c0f2c8cab2d83c5ac14eb9c88b496e95ae02))

### Bug Fixes

- Fixed `Display.TargetFPS` missing from the serialized settings JSON. ([3017e1fd0](https://github.com/TeamMajdata/MajdataPlay/commit/3017e1fd03ce4ce5f79c2fd4838df1062087481a))
- Fixed songs without artwork falling back to an unloaded dummy cover. ([7bc1544f5](https://github.com/TeamMajdata/MajdataPlay/commit/7bc1544f5c643d1f081922105306e65f37a8a1bb))
- Fixed MajNet requests and pulls so refreshed song data is applied correctly. ([61296f9a9](https://github.com/TeamMajdata/MajdataPlay/commit/61296f9a9c1bce0dfd4ae6a737a4bd4f21927a83))

## Alpha4.5 (2025-01-24)

### New Features

- Added a Practice scene and `PracticeManager` for choosing a practice start and end time. ([3ca334a18](https://github.com/TeamMajdata/MajdataPlay/commit/3ca334a1891d776080ca9dbf812b6d13c475ca67))
- Practice playback now starts at the selected range with a BGM fade-in over the lead-in. ([10527214a](https://github.com/TeamMajdata/MajdataPlay/commit/10527214a850bd53c2b290a1d8093ae56296ddd2))
- Added a practice count setting adjustable with the `B1` and `E2` sensors. ([5ae6749a6](https://github.com/TeamMajdata/MajdataPlay/commit/5ae6749a6844f2465af298f2b730ac78051127a2))
- The practice range is kept when practice mode is entered again from the list. ([df893c1d8](https://github.com/TeamMajdata/MajdataPlay/commit/df893c1d84939cafeec38e6cc23f0cde4f578c53))
- Added a global volume multiplier applied on top of every audio sample. ([3df310847](https://github.com/TeamMajdata/MajdataPlay/commit/3df31084781b058aba1c6e0bb0d2e566710dd838))
- Added a `Display.TargetFPS` setting applied through `Application.targetFrameRate`. ([29ca36ab0](https://github.com/TeamMajdata/MajdataPlay/commit/29ca36ab08dff9d108cb8f2942456834d8a700c1))
- The song list now shows chart density analysis with estimated level, length and BPM range. ([f45482a05](https://github.com/TeamMajdata/MajdataPlay/commit/f45482a057eda169944a60ee65eea31b9b9d531f))
- Unity touch input is now mapped to sensors so touch screens can play charts. ([cab8e8ec5](https://github.com/TeamMajdata/MajdataPlay/commit/cab8e8ec545386b2229e0b2159ed7b57437efa7c))

### Improvements

- Added a `MajComponent` base class that caches its `GameObject` and `Transform` references. ([7b94b0567](https://github.com/TeamMajdata/MajdataPlay/commit/7b94b05672201c56ca43d85f32bd2a2a161fa9c7))
- Cover and background images are now decoded off the main thread with SkiaSharp. ([cac8a0e11](https://github.com/TeamMajdata/MajdataPlay/commit/cac8a0e11e4d6f29fac104c3ec4223b623ef1f7c))
- Moved online chart downloading out of `GamePlayManager` into `ChartDownloader`. ([b0d4fbd14](https://github.com/TeamMajdata/MajdataPlay/commit/b0d4fbd14cb55ee967c4c0a1c0326e9eec19bda2))
- Changed the fixed timestep from 5 ms to 1/240 s. ([5de33f528](https://github.com/TeamMajdata/MajdataPlay/commit/5de33f528567946d484d3b4415cde7f4292334fe))
- Reworked the list, title and setting UI with new sprites, fonts and layouts. ([16c987934](https://github.com/TeamMajdata/MajdataPlay/commit/16c987934d5b66f8d04e1d77da0cc877e5f8e982))

### Bug Fixes

- Unity log messages and exceptions are now written to the log file in player builds. ([c93575a01](https://github.com/TeamMajdata/MajdataPlay/commit/c93575a01246f7e1de0fa8225de830a688c68e29))
- Notes now appear at least 0.15 s before their timing at low note speeds. ([a58e001df](https://github.com/TeamMajdata/MajdataPlay/commit/a58e001df08a919c00cde5e38acf06fea96d6889))
- An empty chart now shows a localized message and returns to the list. ([31104834b](https://github.com/TeamMajdata/MajdataPlay/commit/31104834b8a9dafcba024b750589219460943e77))
- Fixed the dan-mode HP display being replaced by other BG info modes. ([bb8e334bf](https://github.com/TeamMajdata/MajdataPlay/commit/bb8e334bf18715b845ca17c242470f477cd411b4))
- Fixed cover sprite loading leaving its lock held after a failed load. ([b8e7ec3ab](https://github.com/TeamMajdata/MajdataPlay/commit/b8e7ec3ab16e77675aaac5414614357a19400fda))
- Re-enabled 2x MSAA for every quality level. ([c2f70d1c8](https://github.com/TeamMajdata/MajdataPlay/commit/c2f70d1c893c89fb328ac6e5116ec2b99084b244))
- Fixed p/q slide orientation by removing the special-flip workaround. ([633d13033](https://github.com/TeamMajdata/MajdataPlay/commit/633d1303386710d5f14b37893f02089294d32fe2))
- Fixed slide and touch judge effects referring to the break judge display level. ([cc78d5377](https://github.com/TeamMajdata/MajdataPlay/commit/cc78d53776aadf3dfb7e2d6f7caa689fb712f8ab))
- Fixed the practice preview audio ignoring the BGM volume setting. ([3672e36e3](https://github.com/TeamMajdata/MajdataPlay/commit/3672e36e34963acaf961276ab302d3bea163a071))

## Alpha4.4.10E (2025-01-17)

### New Features

- Replaced the `WasapiShared` backend with an `Audio.Exclusive` option that falls back to shared mode. ([d81551e78](https://github.com/TeamMajdata/MajdataPlay/commit/d81551e78568db1c3ed115dc30510f67b0e99ded))
- Added `SimaiProcess.Clamp` extensions that trim a chart by note index or timestamp range. ([44b8cd820](https://github.com/TeamMajdata/MajdataPlay/commit/44b8cd820c0469f4ccf129cf1e041e546694308b))

### Improvements

- Unified the scene-switch delay into `SWITCH_ELAPSED` and hid the loading text after fading out. ([2bc3cc21b](https://github.com/TeamMajdata/MajdataPlay/commit/2bc3cc21bf2bdcf4aba749a229070583fa55e1bd))
- Note updates now call delegates cached by `ComponentInfo` instead of reflecting every frame. ([9eee9aabb](https://github.com/TeamMajdata/MajdataPlay/commit/9eee9aabb04060e99ba85ef9f3b7de6b6e907442))

## Alpha4.4.9E (2025-01-16)

### Improvements

- Added the `MajEnv.MainThread` property so background work can check thread affinity. ([5139d8476](https://github.com/TeamMajdata/MajdataPlay/commit/5139d84766f5259bd9d37b89289b101b6fa24b0b))
- The too-late miss check now runs from `NoteManager.OnFixedUpdate` for every note type. ([2a709d596](https://github.com/TeamMajdata/MajdataPlay/commit/2a709d596001b90f6324425178af45f1d5ffac10))

## Alpha4.4.8E (2025-01-15)

### New Features

- Notes now receive gameplay input through `GameInputEventArgs` from `NoteManager` instead of per-note event handlers. ([df8a46d61](https://github.com/TeamMajdata/MajdataPlay/commit/df8a46d61a5d2f8a2709ef912d5272ff478a38ac))
- Added a persistent `GameUpdater` that drives `GamePlayManager`, `NoteManager` and `InputManager` from `FixedUpdate`. ([e2f583a57](https://github.com/TeamMajdata/MajdataPlay/commit/e2f583a57f0ee0607ad94f61ece31051f21f0831))

### Improvements

- `NoteManager.NextNote` and `NextTouch` no longer advance the queue index twice for the same note. ([541fc7a4d](https://github.com/TeamMajdata/MajdataPlay/commit/541fc7a4d0be39339a418ddd24424db3739b40f2))

### Bug Fixes

- Judge segment bounds are now inclusive so timings exactly on a threshold keep the intended grade. ([0441d8d81](https://github.com/TeamMajdata/MajdataPlay/commit/0441d8d818ef1b9124e1b7bf87d96701aab4b692))
- Reverted the async IO polling so note input is read in `Update` and gameplay time in `FixedUpdate` again. ([d7bece335](https://github.com/TeamMajdata/MajdataPlay/commit/d7bece335e6e9ed8c2a0c86d5e32e15d0b16afa5))
- Reverted the Alpha4.4.2E note judgment changes, restoring `Time.fixedDeltaTime` hold and slide timing. ([b103dd4f3](https://github.com/TeamMajdata/MajdataPlay/commit/b103dd4f3c1c44a94893b9bb6701e5d3b8dbafcc))

## Alpha4.4.7E (2025-01-14)

### Improvements

- Gameplay time is now computed in `LateUpdate` from the audio timer, and input polling yields on `EarlyUpdate`. ([adfed30be](https://github.com/TeamMajdata/MajdataPlay/commit/adfed30be1ac27a6cc667c0bcd34f9b3e5798ea2))

## Alpha4.4.6E (2025-01-14)

### New Features

- Dan playlists now search the online chart first so dan scores can be uploaded. ([abb559707](https://github.com/TeamMajdata/MajdataPlay/commit/abb559707a2688d09e8a2be1fbd9b788ec31f5c7))

### Bug Fixes

- Fixed `ThisFrameSec` to subtract the chart offset and the audio start time. ([98d471996](https://github.com/TeamMajdata/MajdataPlay/commit/98d4719968eb0197305aa5825868379100bb4563))
- Fixed dan playlist lookup matching any online chart instead of one with the same hash. ([da5902fd5](https://github.com/TeamMajdata/MajdataPlay/commit/da5902fd5ce656bbe48f1693972c17a1ef4d9bae))
- Fixed Majnet chart folder names by replacing `/` in the chart hash with `_`. ([a8f51eb86](https://github.com/TeamMajdata/MajdataPlay/commit/a8f51eb86b5ff922c08cafbd406210fd305b655e))

## Alpha4.4.5E (2025-01-14)

### Improvements

- `ThisFrameSec` is now refreshed on a `PreUpdate` loop instead of in `Update`. ([83bdaf90a](https://github.com/TeamMajdata/MajdataPlay/commit/83bdaf90ae98104a5a7e69c6b7ee7614b34a328d))

### Bug Fixes

- Fixed the classic slide star effect not fading out by extending `ClassicStarOver`. ([800cac7fd](https://github.com/TeamMajdata/MajdataPlay/commit/800cac7fd76d6b4d933d4a694fcfaec2d6a9fd8a))

## Alpha4.4.4E (2025-01-14)

### New Features

- Added a `WasapiShared` audio backend that outputs through shared-mode WASAPI. ([87eb7c2a0](https://github.com/TeamMajdata/MajdataPlay/commit/87eb7c2a0b8f373b6ec4cd4960d825915b1b246a))
- Added dedicated star prefabs for each slide shape. ([400de5ef6](https://github.com/TeamMajdata/MajdataPlay/commit/400de5ef6886f3fb28e11c802858a050e7e12137))

### Improvements

- Slide initialization is now deferred and `SlideLength` is cached to cut load-time work. ([96c71ac11](https://github.com/TeamMajdata/MajdataPlay/commit/96c71ac11d2322eb1dbcdae84cc6dd116b5a25c5))
- Replaced `JudgeArea` and `Area` with `SlideArea` and `AreaPolicy` and added span helpers for slide checks. ([171f57fcc](https://github.com/TeamMajdata/MajdataPlay/commit/171f57fccd5d0974bb521e115051f696ec5bb69f))
- Removed per-note input event subscriptions in favour of frame-based checks. ([8e2d5d32f](https://github.com/TeamMajdata/MajdataPlay/commit/8e2d5d32fddbbd4ca95e3df6d9cf06d32d91a393))
- Slide bars now hide using the arrow progress index from the slide table. ([b3acd3836](https://github.com/TeamMajdata/MajdataPlay/commit/b3acd3836df5f0f810dbe537d376a8f4eef3ca6e))
- Reworked the slide star completion effect and its prefabs. ([b24dafab5](https://github.com/TeamMajdata/MajdataPlay/commit/b24dafab50af2cf22a751db67678afbab13320ad))

### Bug Fixes

- Fixed hold notes stopping their effect instead of resetting it when the hold ends. ([2dd46ea61](https://github.com/TeamMajdata/MajdataPlay/commit/2dd46ea61d96e7cd4634d201cf3903934d1c5ae9))
- Fixed note judging to check the judgable range before sampling input state and clamped slide position indices. ([f52ef6f3f](https://github.com/TeamMajdata/MajdataPlay/commit/f52ef6f3fc8952d0f582d7dbe8a2699c3d9e20ab))
- Fixed slide and wifi slide star paths and the slide OK effect parenting. ([d75ca3f90](https://github.com/TeamMajdata/MajdataPlay/commit/d75ca3f90e37c2e07b46793b501d2f47dc64100b))

## Alpha4.4.2E (2025-01-12)

### Improvements

- Moved note input polling to an async `PreUpdate` loop that cancels with `NoteManager`. ([5582c279a](https://github.com/TeamMajdata/MajdataPlay/commit/5582c279abdeb6b5de798da7bef6e336fad2fe0a))
- Introduced `MajDebug` as the project logging facade and reduced its overhead. ([fcd05caeb](https://github.com/TeamMajdata/MajdataPlay/commit/fcd05caeb64921faeebc74cfe2cde564215531de))
- Added `MajEnv` to centralize the environment paths used by IO, managers and score data. ([340d742fc](https://github.com/TeamMajdata/MajdataPlay/commit/340d742fcccc48cc17d6472fa51fb3fc08f60d1a))
- Reduced GC allocations caused by slide judgment. ([70ac90258](https://github.com/TeamMajdata/MajdataPlay/commit/70ac90258c3f90c1935ffeb0ea8cbe5df18304c3))

### Bug Fixes

- Fixed the per-sensor used flag array being sized for eight areas instead of thirty-three. ([fdb1b748a](https://github.com/TeamMajdata/MajdataPlay/commit/fdb1b748a9d014e3c6b15349e3cccca8421a297d))
- Fixed judging failing when the note or touch speed is set very high. ([79c38f602](https://github.com/TeamMajdata/MajdataPlay/commit/79c38f602499bc318cb3213d203c9e02b376719d))
- Fixed `GameInfo.GetLastResult` returning the wrong result in dan mode. ([a03040fb2](https://github.com/TeamMajdata/MajdataPlay/commit/a03040fb28eb0a32358b65e22e494b3f58eb3fe3))
- Fixed the background info header text not fully fading out. ([7d814b4d7](https://github.com/TeamMajdata/MajdataPlay/commit/7d814b4d7f78f6ccfa93b5d8e2809d6541a4793e))

## Alpha4.4.1 (2025-01-10)

### New Features

- Added LED device support through MychIO. ([49ca68342](https://github.com/TeamMajdata/MajdataPlay/commit/49ca683428decbb4bcec4ddb875905783e152bd3))

### Improvements

- Reduced per-frame allocations in `InputManager` and `LightManager`. ([b5cb7595d](https://github.com/TeamMajdata/MajdataPlay/commit/b5cb7595dea839a5129c348388754f7e6e69124f))
- Updated the MychIO submodule and removed redundant light manager code. ([e18274c80](https://github.com/TeamMajdata/MajdataPlay/commit/e18274c80ea633964e57482d820a730b8c56c1d6))

### Bug Fixes

- Fixed LED update commands never being sent by appending `LedCommand.Update` to the output buffer. ([863264a85](https://github.com/TeamMajdata/MajdataPlay/commit/863264a85cff6f3e2a2cc0258395f343f1df0ad1))
- Fixed the score uploaded to the server by sending the raw result instead of the saved record. ([6addd8d8d](https://github.com/TeamMajdata/MajdataPlay/commit/6addd8d8dd058186e6f5a783c0f184b8da5979a0))
- Fixed dan results being stored at the wrong index when recording a round. ([5ce2ea043](https://github.com/TeamMajdata/MajdataPlay/commit/5ce2ea0437d47177fabd5baea87dc8c440e6c14b))

## Alpha4.4 (2025-01-07)

### Bug Fixes

- Fixed some song covers not loading by reusing `HttpTransporter.ShareClient` and always releasing the `SongDetail` load lock. ([53ab4e612](https://github.com/TeamMajdata/MajdataPlay/commit/53ab4e612e8d20cc914d9ae116aa5e31cbc62ffd))

## Alpha4.3.5 (2025-01-07)

### New Features

- Added Majnet score upload from the result screen through the new `OnlineManager`. ([9342814e7](https://github.com/TeamMajdata/MajdataPlay/commit/9342814e77ccda504b290631564c495e5280fb76))
- The total result screen now shows the start life and the life restored during a dan. ([9c38640bb](https://github.com/TeamMajdata/MajdataPlay/commit/9c38640bb8cacf226d24233c6393c45127cc1ff6))
- Judge distance options set to `0` now hide that judge text and read `OFF` in the settings menu. ([dd10008b2](https://github.com/TeamMajdata/MajdataPlay/commit/dd10008b2eb65c5b61a38641507fafe242b7c6ba))

### Improvements

- `OnlineManager` is now a persistent service registered in `MajInstances`. ([6bfcab5e5](https://github.com/TeamMajdata/MajdataPlay/commit/6bfcab5e53959ac614745fa69e0521ff92930dbd))
- Added a finish animation to the title screen. ([776e40d4b](https://github.com/TeamMajdata/MajdataPlay/commit/776e40d4b4bc165fc374f355d0b9e9691c3334cd))
- Reorganized scripts into folder-matching namespaces across game, IO, list and misc code. ([4c182656c](https://github.com/TeamMajdata/MajdataPlay/commit/4c182656c1a1bf6c8b3c622d933cb67f4f86f62c))
- Split the single `Enums.cs` into one file per enum type. ([2d786c52b](https://github.com/TeamMajdata/MajdataPlay/commit/2d786c52bc9bef1a5451edcd22e1ec2218a2f7e7))
- Added the `GameInfo` type to carry the chart queue and results between screens. ([c6e5b1671](https://github.com/TeamMajdata/MajdataPlay/commit/c6e5b16718d861d7d74610ad403e54070dff19d7))
- The background info header now fades out after three seconds, except for `Diff` and `DXScoreRank`. ([8ccac716e](https://github.com/TeamMajdata/MajdataPlay/commit/8ccac716e10bce4ebbabd557030d2ca55d42e0d3))
- Renamed the `JudgeType` enum to `JudgeGrade` across the gameplay code. ([b8125f6b0](https://github.com/TeamMajdata/MajdataPlay/commit/b8125f6b058fccd3a995b6f504a270c6f880834c))

### Bug Fixes

- Fixed judge text position by loading judge text skins during initialization instead of `Start`. ([449e8d581](https://github.com/TeamMajdata/MajdataPlay/commit/449e8d5818c1c2d716f8c2a96289e00686bfc35c))
- Fixed overlapping tap and touch judge text by adding a second fast/late displayer to the effect prefabs. ([40e96340a](https://github.com/TeamMajdata/MajdataPlay/commit/40e96340aeef29f31a7e56c93c9afba2e7b60c80))
- Removed an editor-only `UnityEditor.PackageManager` using that broke `OnlineManager` outside the editor. ([ec9ffbc9d](https://github.com/TeamMajdata/MajdataPlay/commit/ec9ffbc9d485f999ce3570bbba73e371926a79b4))
- Added a load lock to `SongDetail.GetSpriteAsync` so concurrent cover requests no longer race. ([8af155664](https://github.com/TeamMajdata/MajdataPlay/commit/8af155664b10fbc7f72fc4e92f58069731c91499))
- Fixed touch and touch hold notes appearing too early by comparing against the whole duration. ([1bd3f52c9](https://github.com/TeamMajdata/MajdataPlay/commit/1bd3f52c9b350fa5bc91bbcc926c41cd4c480d18))
- Fixed hold and touch hold end judging and the touch hold judge sound effect. ([6d5951170](https://github.com/TeamMajdata/MajdataPlay/commit/6d5951170551b1dcc7219d50a2ce5463d52e8ad5))

## Alpha4.3.4 (2025-01-04)

### New Features

- Added loading of dan course and playlist files from JSON. ([6cff14dcb](https://github.com/TeamMajdata/MajdataPlay/commit/6cff14dcbf1ee4b8aa32af9f39ee2328165a1f6f))
- Added a `TotalResult` scene summarizing each song in a dan course. ([a87669c4c](https://github.com/TeamMajdata/MajdataPlay/commit/a87669c4c9032c112ddfd776f6ab6db964098ce2))
- Dan course songs now play in order. ([d51b33106](https://github.com/TeamMajdata/MajdataPlay/commit/d51b33106959bbf204c46ef86f92eccc0c86738a))
- Dan courses now force a game over when the life gauge reaches zero. ([7ba3318a2](https://github.com/TeamMajdata/MajdataPlay/commit/7ba3318a22b306f0f7c02fe9a1466f1121a4285c))
- Added LED output settings for enabling output, the COM port and the refresh rate. ([0308d8945](https://github.com/TeamMajdata/MajdataPlay/commit/0308d8945ad4159afe0425b96a4d158edf41fecf))

### Improvements

- Refactored audio sample creation into async factories and added `LoadMusicFromUri`. ([da1ff0776](https://github.com/TeamMajdata/MajdataPlay/commit/da1ff077684a93cff6947f0df3f0df0953db2556))
- Online audio previews now stream directly through BASS. ([f28b0905d](https://github.com/TeamMajdata/MajdataPlay/commit/f28b0905d238c0b6b5bd45531629a0c211ab4a52))
- Cover art loading is now cancellable and supports online chart URIs. ([acd260487](https://github.com/TeamMajdata/MajdataPlay/commit/acd26048700ebd9bdad888637a2171ff017aa61d))
- ASIO output now uses the configured sample rate. ([b06986f34](https://github.com/TeamMajdata/MajdataPlay/commit/b06986f34f198197785022d0d16c640756cb51fe))

### Bug Fixes

- Fixed ASIO and WASAPI output initialization and routing. ([749995ef6](https://github.com/TeamMajdata/MajdataPlay/commit/749995ef6d16da56c4c871f9887b4bb6464bdf15))
- Fixed audio track previews and touch-hold riser playback. ([3530045f7](https://github.com/TeamMajdata/MajdataPlay/commit/3530045f7d49cdccdb789ba683a61d3d62cd3244))
- Fixed the result screen not opening when a dan course fails. ([323512f47](https://github.com/TeamMajdata/MajdataPlay/commit/323512f47a19d09cb63056ec2f28aae2146dc01e))
- Fixed the life gauge disappearing when the combo display is enabled. ([8da76637a](https://github.com/TeamMajdata/MajdataPlay/commit/8da76637adde698b75d7a05a4fba65c0c5bfbdf8))
- Fixed a `NullReferenceException` in `TotalResultManager`. ([cc6b51dff](https://github.com/TeamMajdata/MajdataPlay/commit/cc6b51dff2f91b4c988c737e69c605478cb6b920))
- Fixed a `NullReferenceException` in `LightManager` and caught LED updater exceptions. ([6c7cb763e](https://github.com/TeamMajdata/MajdataPlay/commit/6c7cb763e5fd47ac30566f0913b187674a0781c7))

## Alpha4.3.3 (2024-12-25)

### Improvements

- Reworked LED output around a new `LedDevice` type that supports timed color overrides. ([73ba2ca5c](https://github.com/TeamMajdata/MajdataPlay/commit/73ba2ca5cae5219a2c8bacb86cf66009a9ea2416))

## Alpha4.3.2 (2024-12-25)

### Improvements

- The background is no longer loaded when the background dim is 1 or higher. ([a6079d3f2](https://github.com/TeamMajdata/MajdataPlay/commit/a6079d3f286b777b6a8cdb21e3a87829dd3959b5))
- Updated the online API client to the new MajNet endpoints and interaction fields. ([4b0985c78](https://github.com/TeamMajdata/MajdataPlay/commit/4b0985c78c676ba9acb2044b45f1687777bfdf30))

### Bug Fixes

- Fixed the chart analyzer graph when a playback speed mod is active. ([2f766681f](https://github.com/TeamMajdata/MajdataPlay/commit/2f766681fe8f7a7559b3ea629cc31849a6ad2516))

## Alpha4.3.1 (2024-12-25)

### New Features

- Added a `ChartAnalyzer` that graphs the chart while playing. ([ead2e3cd2](https://github.com/TeamMajdata/MajdataPlay/commit/ead2e3cd20a6d9f29c5511114d25d35a7d78b54a))
- The title screen now reports chart scanning progress. ([b21848d8c](https://github.com/TeamMajdata/MajdataPlay/commit/b21848d8cd741a410e957655b956e980ba6a5a0d))
- Added a `ChartInfoDisplayer` that shows chart info on the sub screen. ([f6fbd27e9](https://github.com/TeamMajdata/MajdataPlay/commit/f6fbd27e968c3ae5be578ef7f9e04b7781780032))
- Directories containing online charts now show an online icon. ([b9670ff4d](https://github.com/TeamMajdata/MajdataPlay/commit/b9670ff4dadb386aad84c8ff7afa5c5f84059fce))
- Added a classic slide star-over judge animation. ([3f032b9d7](https://github.com/TeamMajdata/MajdataPlay/commit/3f032b9d7f8eaef9c32427ce609b7d9df8cb4535))
- The game now quits when another `MajdataPlay` process is already running. ([f34d7c57b](https://github.com/TeamMajdata/MajdataPlay/commit/f34d7c57ba6b462f7e47d46bc121af8108b5e68b))

### Improvements

- Added the `GraphicesAPI` setting, with Windows builds preferring Vulkan and falling back to Direct3D and OpenGL. ([0730a71f2](https://github.com/TeamMajdata/MajdataPlay/commit/0730a71f28a3bedcdc09c394e593bb9f3d759d8f))
- Replaced XCharts with SkiaSharp for chart analyzer rendering. ([7578d0bb5](https://github.com/TeamMajdata/MajdataPlay/commit/7578d0bb58a4203e511c83dbaef6781d717884ff))
- Optimized `TapDrop`, `HoldDrop`, `TouchDrop` and `TouchHoldDrop` updates. ([4fecd0cff](https://github.com/TeamMajdata/MajdataPlay/commit/4fecd0cff527cfa25388eade4a1ec637f1528b74))
- Optimized `CoverListDisplayer` and `CoverSmallDisplayer`. ([7c551cd73](https://github.com/TeamMajdata/MajdataPlay/commit/7c551cd73477a4be8a285507e77579036c210ab3))
- Added a `HoldShineShader` and moved break shine brightness into a dedicated shader. ([d0809effa](https://github.com/TeamMajdata/MajdataPlay/commit/d0809effa65da4986682bce3489c84c903ab185e))
- Rearranged the sub screen and added the song cover. ([6f8bebe3b](https://github.com/TeamMajdata/MajdataPlay/commit/6f8bebe3b0c8d850907cc20455a103a42ac8307c))

### Bug Fixes

- Fixed button and sensor debounce to follow their own `Debounce` settings. ([6972992a8](https://github.com/TeamMajdata/MajdataPlay/commit/6972992a831d2782dc8d91c2aff66a8752acb6f0))
- Fixed combo state not being saved. ([fc9e9adc1](https://github.com/TeamMajdata/MajdataPlay/commit/fc9e9adc1e3908bc700f539f0736a8d6bde1d045))
- Online charts are now included in the collection counts. ([76ec58e4d](https://github.com/TeamMajdata/MajdataPlay/commit/76ec58e4db192383f90a3afa31dc40b8a015a80d))
- Fixed hold note judging. ([bfb02933f](https://github.com/TeamMajdata/MajdataPlay/commit/bfb02933f35e96359d51808fe656f9d61714ac85))
- Fixed break judge text using the wrong perfect sprite. ([03b3d5fd2](https://github.com/TeamMajdata/MajdataPlay/commit/03b3d5fd23971cf1c774ce3d4aaceb009591ae68))
- Fixed each-line note drops and their grouping for star notes. ([fd301cd4a](https://github.com/TeamMajdata/MajdataPlay/commit/fd301cd4a3773924862c4be5a084d526354b31d2))

## Alpha4.3 (2024-12-08)

### New Features

- Added an `All` collection containing every local and online chart. ([da2f4ebda](https://github.com/TeamMajdata/MajdataPlay/commit/da2f4ebda02ab36cb4ef18af285ec5ad179418df))
- Added a `NoteMask` setting with `Disable`, `Inner` and `Outer` options. ([f3cb2f19b](https://github.com/TeamMajdata/MajdataPlay/commit/f3cb2f19bbb7a037e468ebc3330ba90dedc5340d))

### Improvements

- The setting menu now switches continuously when scrolling. ([d94ec34d1](https://github.com/TeamMajdata/MajdataPlay/commit/d94ec34d14489f1985b17d0ecee78d3e260b59ca))
- Updated the README and the en-US and zh-CN translations. ([61f237c7c](https://github.com/TeamMajdata/MajdataPlay/commit/61f237c7ceb16624d811c88c035d8814b8b71164))
- Added a new `notouch_5` voice line. ([0439d65de](https://github.com/TeamMajdata/MajdataPlay/commit/0439d65defedcd4f879d65378b37e397aaddcdc9))

### Bug Fixes

- Fixed the touch great judge effect color. ([821133e58](https://github.com/TeamMajdata/MajdataPlay/commit/821133e58d3f594b57b2dedc6bf131a6b8f56d86))
- Fixed overlapping text on the result screen by repositioning the labels. ([cec7e25e8](https://github.com/TeamMajdata/MajdataPlay/commit/cec7e25e8738bc6dd12c3ac8c608a87cd043116d))

## Alpha4.2.18 (2024-12-07)

### New Features

- Mod settings are now editable in the setting menu, grouped by `ModGroupingType`. ([51c74db8f](https://github.com/TeamMajdata/MajdataPlay/commit/51c74db8fc58ca63fe19a996b66e7cbb116192c0))
- Added a mod indicator and a looping settings menu. ([3afe87185](https://github.com/TeamMajdata/MajdataPlay/commit/3afe87185840fca3cc770a3acb6ae597cc00e8f5))
- Added a shortcut to open the mod menu from the list. ([d8373f0f2](https://github.com/TeamMajdata/MajdataPlay/commit/d8373f0f203548bd8e121a68bab556e9aa7717f5))
- Cleared charts now show a clear mark on the list. ([fa121e23a](https://github.com/TeamMajdata/MajdataPlay/commit/fa121e23ab900626ec00e79112552422ca40b04c))

### Improvements

- Renewed the result screen layout and fonts. ([da6dbffb4](https://github.com/TeamMajdata/MajdataPlay/commit/da6dbffb4db3d43fe03c289dc55a9f35e4a17595))
- `TouchHold` notes are now assigned to their touch group. ([fa61f266f](https://github.com/TeamMajdata/MajdataPlay/commit/fa61f266f0cc6f30ca3d2d6750a936cd023312fe))

### Bug Fixes

- Fixed the touch perfect judge effect color. ([82947a651](https://github.com/TeamMajdata/MajdataPlay/commit/82947a651db7bfe5d479da5a056c48aa61841b90))
- Fixed touch group allocation in `NoteLoader`. ([964d0409a](https://github.com/TeamMajdata/MajdataPlay/commit/964d0409aee32483063f80f908cbc0649d4eb1e3))

## Alpha4.2.17 (2024-12-02)

### New Features

- Added a `TouchFeedbackDisplayer` that plays an effect when a touch area is hit. ([403d0f778](https://github.com/TeamMajdata/MajdataPlay/commit/403d0f7789eb511973cbe380df03533379d0db41))
- Added the `TouchFeedbackLevel` setting with `All`, `Outer_Only`, `Inner_Only` and `Disable` options. ([5f17e4e95](https://github.com/TeamMajdata/MajdataPlay/commit/5f17e4e95ac74f259728f3af6ab8a45bfaa5e28e))

### Improvements

- Touch feedback is no longer played for the D areas. ([a490ec15e](https://github.com/TeamMajdata/MajdataPlay/commit/a490ec15e4c4c8d39fd7ab7dc7358803fe3870a4))

### Bug Fixes

- Fixed touch feedback playing when a sensor is triggered again too soon. ([db8dad1aa](https://github.com/TeamMajdata/MajdataPlay/commit/db8dad1aad02c8761c5e9a4245b2d422fa723513))
- Removed an editor-only `using` from `NoteEffectManager` that broke player builds. ([7bc54d671](https://github.com/TeamMajdata/MajdataPlay/commit/7bc54d6713ddc6f7666278536008367982462a7f))
- The game window can no longer be resized. ([bc88410ca](https://github.com/TeamMajdata/MajdataPlay/commit/bc88410cafe5f7d5bc26412303b6c24da689ec13))
- Fixed break note brightness in the `BrightnessAdjustAnimate` shader. ([ba3da1677](https://github.com/TeamMajdata/MajdataPlay/commit/ba3da167783eda8caf9b02c9d03536bf19f7c560))
- Fixed list scrolling by moving `CoverListDisplayer` updates to `FixedUpdate`. ([473cda879](https://github.com/TeamMajdata/MajdataPlay/commit/473cda879570195b8e4d9ca1f426c2690db3e913))

## Alpha4.2.16 (2024-11-28)

### New Features

- Class C judge results now show dedicated touch effect sprites. ([e5d3a6527](https://github.com/TeamMajdata/MajdataPlay/commit/e5d3a652714282d9a6470071c26ba8ed48d1ccb3))

## Alpha4.2.15 (2024-11-28)

### New Features

- Class C judge results now display dedicated judge text and tap effect sprites from the skin. ([fa4d1ec2a](https://github.com/TeamMajdata/MajdataPlay/commit/fa4d1ec2af989ccf12905d62682c302a492d0dba))
- Added fade-in and fade-out animations for the background info header. ([eaf4fff9f](https://github.com/TeamMajdata/MajdataPlay/commit/eaf4fff9fef1b621728c07e719c92c37a25e5047))

### Improvements

- Added a `BreakShineShader` Shader Graph driving the break note shine. ([74ec05a13](https://github.com/TeamMajdata/MajdataPlay/commit/74ec05a137df659bac95d468fe159278b009471a))
- Removed `BreakShineController`; break shine now runs through the shared `BreakMaterial` and `BrightnessAdjustAnimate` shader. ([759476953](https://github.com/TeamMajdata/MajdataPlay/commit/7594769534e534d320eff60af779b70769016015))
- Added detailed logging while scanning `maidata` files. ([a762a1ea6](https://github.com/TeamMajdata/MajdataPlay/commit/a762a1ea62f1731eb3f84b5c27f1392645d4082a))
- `ObjectCounter` now toggles game objects through layers instead of `SetActive`. ([2449c0a2c](https://github.com/TeamMajdata/MajdataPlay/commit/2449c0a2cee4e3b7ee76f2dd113f83d6d0f3ec24))

## Alpha4.2.14 (2024-11-27)

### Bug Fixes

- Fixed arrived slides skipping their wait step because `_isArrived` returned before `Check()`. ([c162b27c8](https://github.com/TeamMajdata/MajdataPlay/commit/c162b27c889181448b26c822376f83637975a497))

## Alpha4.2.13 (2024-11-27)

### Bug Fixes

- Fixed the `TouchHold` mask covering regular touch notes. ([7a7657a97](https://github.com/TeamMajdata/MajdataPlay/commit/7a7657a972e87e0b3b0e8eb13ed4c98b1e3a72ca))

## Alpha4.2.12 (2024-11-26)

### Bug Fixes

- Fixed a stale script reference in the `Tap_01` prefab. ([c0a3769f3](https://github.com/TeamMajdata/MajdataPlay/commit/c0a3769f3613cc0eebf0b6a62a9f80bc1a47e3a2))

## Alpha4.2.11 (2024-11-26)

### New Features

- Added keyboard debounce support with per-zone jitter detection. ([4d04a1547](https://github.com/TeamMajdata/MajdataPlay/commit/4d04a15476a76b4712ce9a7e46aef7d0064f9d79))
- Mouse input now raycasts against the sensor colliders instead of approximating a polar region. ([37293ccb0](https://github.com/TeamMajdata/MajdataPlay/commit/37293ccb0372eb573d5fff6ea0b9fa4f427f97ce))

### Improvements

- Notes are now ticked by a central `NoteUpdater` that drives `IUpdatableComponent` implementations. ([79e662ddc](https://github.com/TeamMajdata/MajdataPlay/commit/79e662ddcb99eb1cc86cd17931314f137e546698))
- Note updates are split into per-type updaters (`TapUpdater`, `HoldUpdater`, `SlideUpdater`, etc.) with timing readouts. ([03c5eefc6](https://github.com/TeamMajdata/MajdataPlay/commit/03c5eefc6794b1eba89e4345c46d0af94337dc9b))
- Added a generic `ObjectPool`/`NotePool` layer that replaces the per-note-type pools. ([4faf4b1dd](https://github.com/TeamMajdata/MajdataPlay/commit/4faf4b1dd27bd6cb4cf103da8a8e5b67ac451cf7))
- Merged `StarDrop` and `TapBase` into `TapDrop`, removing a duplicate note class and its pool. ([d9a0a3b46](https://github.com/TeamMajdata/MajdataPlay/commit/d9a0a3b46150a995d23edc6c35ac4e16562cc81d))
- Break shine effects now cache their `Material` and shader property IDs instead of resolving them per frame. ([cd2f84934](https://github.com/TeamMajdata/MajdataPlay/commit/cd2f84934fcf30fbe3d2d0146edcc349c1fd9a85))
- Reduced per-frame GC allocations in slide rendering, input polling and the object counter. ([886f3c7ab](https://github.com/TeamMajdata/MajdataPlay/commit/886f3c7abf2ccd1286b6ac29fc5557eed24843be))
- Added `Ref<T>` and `ValueRef<T>` wrappers and moved the judge collections into `MajdataPlay.Collections`. ([090316eaf](https://github.com/TeamMajdata/MajdataPlay/commit/090316eafcff4c98f3e92a0cf8dbebe583f83856))
- Hidden slide bars now use `forceRenderingOff` and a dedicated `Hidden` layer instead of deactivating GameObjects. ([def3f607e](https://github.com/TeamMajdata/MajdataPlay/commit/def3f607ec63491feefe5a0be3b1e01a01b3c6cd))

### Bug Fixes

- Fixed `NoteUpdater` calling `Update` before a note's first frame had begun. ([b5edd4afc](https://github.com/TeamMajdata/MajdataPlay/commit/b5edd4afce02e5a5cd6be69fd420b5f7e85a8b89))
- Fixed the sensor prefab order in `IOManager` so zone indices match their types. ([6fa359261](https://github.com/TeamMajdata/MajdataPlay/commit/6fa35926107888c284d964383ca27efba365c1c9))
- Fixed slide star rotation speed to follow the slide's length and duration. ([084b2e46a](https://github.com/TeamMajdata/MajdataPlay/commit/084b2e46a57623e97c6a38c1738310c9bd3b4541))
- Fixed `CS0208` in `Ref<T>` by reading the target through `Unsafe.AsRef`. ([2e5faf989](https://github.com/TeamMajdata/MajdataPlay/commit/2e5faf9892c9c9dcef0433825996a97ed182dc7d))

## Alpha4.2.10 (2024-11-20)

### New Features

- Added note masks (`NoteMaskA` to `NoteMaskC`) and enabled mask interaction on the note prefabs. ([c65eb1a2e](https://github.com/TeamMajdata/MajdataPlay/commit/c65eb1a2eb538d4b5271159df22b0d333b624525))

### Improvements

- Introduced `MajTimeline` with pluggable `ITimeProvider`s (Unity, `Stopwatch`, WinAPI) for game timing. ([ae99187cd](https://github.com/TeamMajdata/MajdataPlay/commit/ae99187cd56e803205afde39f1e639240865cf7d))
- Renamed `MajTimer.Time` to `ElapsedTime` and removed its unused members. ([1c8eba097](https://github.com/TeamMajdata/MajdataPlay/commit/1c8eba097bf2a19770c0e1ba96e8f34b13e5629f))
- `MajInstances` accessors are now aggressively inlined to remove property-call overhead. ([508e53202](https://github.com/TeamMajdata/MajdataPlay/commit/508e53202435152df1b8e90acac62a785e2faca0))

### Bug Fixes

- Fixed `MajInstances.GameVersion` throwing in the editor by falling back to `0.1.0`. ([a00536335](https://github.com/TeamMajdata/MajdataPlay/commit/a00536335eb4bcbf917c2679018eafedc33dbb3a))

## Alpha4.2.9 (2024-11-14)

### New Features

- Autoplay now awards the judge result set by the `Autoplay` mod value, randomising outside `0` to `14`. ([de60ad0dc](https://github.com/TeamMajdata/MajdataPlay/commit/de60ad0dccbcb672d62e55542ab82c70913981f0))

### Improvements

- Sensor debug highlighting now tints a mesh material instead of a UI `Image`. ([01a7e38e6](https://github.com/TeamMajdata/MajdataPlay/commit/01a7e38e67760ede0fff335d5fe324addd057b1c))
- Sensor zones were rebuilt as polygon prefabs using the new `JudgeAreas` mesh, shrinking the `Title` scene. ([ca22be718](https://github.com/TeamMajdata/MajdataPlay/commit/ca22be7185b196b1cab36bc1ba5f9c67d92d1081))
- Removed the unused `MainThreadDispatcher` object from the `Title` scene. ([540a9e613](https://github.com/TeamMajdata/MajdataPlay/commit/540a9e6137728d77a36a912df34e656e26c0f4d3))

### Bug Fixes

- Fixed history scores failing to load when a stored score was missing a judge type. ([520cd7c54](https://github.com/TeamMajdata/MajdataPlay/commit/520cd7c54f33b10ed118eeeab9d2fed2e9c4217f))
- Track skipping is now blocked while the game settles on the result screen. ([7de099b2b](https://github.com/TeamMajdata/MajdataPlay/commit/7de099b2b6b09127c7248c8f6b0c676ee3d54e71))
- Fixed `Judge Style` conversion for hold, slide, touch hold and wifi judgement. ([0c2537c09](https://github.com/TeamMajdata/MajdataPlay/commit/0c2537c09b39664ab69d00a97b293fe70d4f4ba2))
- Fixed pooled hold notes reusing stale animation state, and switched the canvas to the `Expand` screen match mode. ([eb1a722a0](https://github.com/TeamMajdata/MajdataPlay/commit/eb1a722a02d027d98c350c5f21e25483dc1007be))

## Alpha4.2.8 (2024-11-10)

### New Features

- Added a `TooFast` judge result that taps, holds, slides and wifis now report instead of a miss. ([ef17de5d9](https://github.com/TeamMajdata/MajdataPlay/commit/ef17de5d977a67bae2b1c90c807a0a18c9ee5b50))
- Added classic mode outline effects that play on judgement and tint by chart difficulty. ([380722906](https://github.com/TeamMajdata/MajdataPlay/commit/38072290674773ad0c5365c83d5062fc16baf5d6))
- Classic mode now clears `IsEach` on the trailing slide of an odd simultaneous slide group. ([d4a251dc0](https://github.com/TeamMajdata/MajdataPlay/commit/d4a251dc066e0658d64f834b6d3bad1f303b79a0))
- Added a `Judge Style` mod with `DEFAULT`, `MAJI`, `GACHI` and `GORI` grading. ([2051848ca](https://github.com/TeamMajdata/MajdataPlay/commit/2051848cae4f370c307d030992c64d4b9086c532))

### Improvements

- Autoplay text is now drawn in the center of the screen. ([d6e882db5](https://github.com/TeamMajdata/MajdataPlay/commit/d6e882db5043735eb44bec583f59b3a5466569ea))
- Judge windows moved to a generic `Range<T>` type and the tap/touch judge path now uses a switch expression. ([895c01fec](https://github.com/TeamMajdata/MajdataPlay/commit/895c01fec08a997939220fc0386ce77b9b2f43aa))
- GitHub Actions builds now run through a custom `CustomBuild` editor script. ([93b3de4d3](https://github.com/TeamMajdata/MajdataPlay/commit/93b3de4d3962a57a362dd2e21251861810eb1e32))

### Bug Fixes

- Fixed autoplay runs missing hit sound effects. ([a3c8042d6](https://github.com/TeamMajdata/MajdataPlay/commit/a3c8042d6222a81867e72bcea628efa6dedd5273))
- Fixed `NoHeadSlide` notes being misdetected as `Each` notes. ([f460f50aa](https://github.com/TeamMajdata/MajdataPlay/commit/f460f50aab0e0afb259add7c6fbcdbd58c95d1b3))
- Fixed slide and wifi judge conversion, and classic holds now end on `Miss` or `TooFast`. ([84f342485](https://github.com/TeamMajdata/MajdataPlay/commit/84f3424858c70e3d7bcb1d13adeb2ecb7aed0ee2))

## Alpha4.2.7 (2024-11-08)

### New Features

- Charts can now be rotated during gameplay through the new `Game.Rotation` setting. ([4fb003cb3](https://github.com/TeamMajdata/MajdataPlay/commit/4fb003cb328ef60df51104c8ffef23b2a6242242))
- Added chart mirroring with `MirrorType.Off`, `LRMirror` and `UDMirror`, applied by a new `SimaiMirror` rewriter. ([6d914fde8](https://github.com/TeamMajdata/MajdataPlay/commit/6d914fde8b9fdf2827335fe9f2d93d47662d5f5b))

### Improvements

- Updated the `zh-CN` translation strings. ([0632efd0b](https://github.com/TeamMajdata/MajdataPlay/commit/0632efd0b39898e59292c2e7733844149336a04e))
- The build workflow now checks out submodules and the full git history. ([9f4e10c39](https://github.com/TeamMajdata/MajdataPlay/commit/9f4e10c39fbf5791884ff09e4a927d2477b00047))

### Bug Fixes

- Fixed the `Debounce` toggle being ignored, so debouncing can be disabled again. ([8f63c9013](https://github.com/TeamMajdata/MajdataPlay/commit/8f63c901338617cb32d6990597f954d2c9db430b))
- Fixed `DeviceErrorHandler` increasing the retry count while the device was still connected. ([2d3baf02e](https://github.com/TeamMajdata/MajdataPlay/commit/2d3baf02eb0fc1ee1dad9fd99bb8185b58f30526))

## Alpha4.2.6 (2024-11-06)

### New Features

- Input devices accept custom `ProductId`, `VendorId` and `ComPortNumber` connection properties. ([46a5529bb](https://github.com/TeamMajdata/MajdataPlay/commit/46a5529bb15aef195a187544b2816fc79a817ef6))
- Debouncing now applies to the button ring and touch panel through the updated `MychIO` backend. ([3edf8a577](https://github.com/TeamMajdata/MajdataPlay/commit/3edf8a577ed7dcb8736eebf765d127879cbc92d2))

### Improvements

- Input `PollingRateMs` and `DebounceThresholdMs` values are now clamped at startup. ([07fe5ffa7](https://github.com/TeamMajdata/MajdataPlay/commit/07fe5ffa742c6fbdf5635cd875304ac0c5a6db13))
- Changed the default touch panel `COMPort` from 21 to 3. ([37c034e46](https://github.com/TeamMajdata/MajdataPlay/commit/37c034e46dfa98e0926d4eca318cee61ae3f5dd0))

### Bug Fixes

- Fixed FMOD sound effects failing in the Unity Editor by queueing playback on the main thread. ([6a3163c6b](https://github.com/TeamMajdata/MajdataPlay/commit/6a3163c6b99535393a3e929992574aa71a230094))
- Fixed slide appearance so a large `SlideFadeInOffset` no longer delays the star past its fade-in timing. ([654f7d02c](https://github.com/TeamMajdata/MajdataPlay/commit/654f7d02c23e561fcde14fd173a411e5dca83eb8))

## Alpha4.2.5 (2024-11-05)

### New Features

- Added a configurable polling rate for button and touch panel input. ([bb0016a39](https://github.com/TeamMajdata/MajdataPlay/commit/bb0016a3919bff50e64daee5ea97712250880b09))
- Added input debounce for IO4 and HID devices. ([e265c0fe6](https://github.com/TeamMajdata/MajdataPlay/commit/e265c0fe6da77cc5942ca0238ed000568225e56b))
- Added autoplay support as a game mod. ([eb30d530b](https://github.com/TeamMajdata/MajdataPlay/commit/eb30d530b1fdac720a318cd15792c9b09f0bf32a))
- Added saving and loading of mod settings in `ModSettings.json`. ([8999f8c44](https://github.com/TeamMajdata/MajdataPlay/commit/8999f8c44c4410820db14f684e32c062ea2540fa))
- Mod settings are now refreshed before each play. ([c96dafea2](https://github.com/TeamMajdata/MajdataPlay/commit/c96dafea226c422d2e29f5339de9cc14bdb9905a))
- Play results are no longer saved while any mod is enabled. ([482aa8ceb](https://github.com/TeamMajdata/MajdataPlay/commit/482aa8ceba4ec6a4f47725a13e23f75b3f7963f5))

### Improvements

- Log entries now carry more precise timestamps. ([8f90286f6](https://github.com/TeamMajdata/MajdataPlay/commit/8f90286f6ea89c49f80f018e596f8a7bbfb655b3))
- Implemented time scaling across chart timing and audio sample playback speed. ([729a38cbd](https://github.com/TeamMajdata/MajdataPlay/commit/729a38cbdb252d94ebcf3497134c681f3df82a2a))
- Updated the MychIO submodule. ([a797649ae](https://github.com/TeamMajdata/MajdataPlay/commit/a797649ae605ccd144ed0f34ce8a0cea89455e04))

### Bug Fixes

- Fixed star rotation and `chartOffset` when time scaling is enabled. ([9c540c75d](https://github.com/TeamMajdata/MajdataPlay/commit/9c540c75d315b5813c16503a1f75962251bc5238))

## Alpha4.2.4 (2024-11-03)

### New Features

- Added more voice lines, including rank and all-perfect announcements. ([38b42d099](https://github.com/TeamMajdata/MajdataPlay/commit/38b42d0996330b0f5596b7a31f47db0e60a090f6))
- Added All Perfect and Full Combo background movies. ([d9ffcd4c4](https://github.com/TeamMajdata/MajdataPlay/commit/d9ffcd4c4abacd053c4276e1b000148ca1f56a6d))

### Improvements

- Removed the remaining NAudio workaround. ([9f34b3242](https://github.com/TeamMajdata/MajdataPlay/commit/9f34b3242a2b85b1e26e0a660a364b33d05a64ea))

### Bug Fixes

- Fixed volume handling for break and touch sound effects. ([af5acdf44](https://github.com/TeamMajdata/MajdataPlay/commit/af5acdf44dca252473ea77547d9ae1e30cbde39d))
- Fixed the AP+ rank, which now also requires a theoretical break score. ([c951375ec](https://github.com/TeamMajdata/MajdataPlay/commit/c951375ecf3ae5a76716aad629a76ca9c7ebec90))
- Fixed gameplay not ending after the chart finished. ([4fa0f3738](https://github.com/TeamMajdata/MajdataPlay/commit/4fa0f3738ce2a2682acc309724856aad2655c513))
- Fixed hold note LED lighting, which now follows the judgement type. ([48511ec0e](https://github.com/TeamMajdata/MajdataPlay/commit/48511ec0e8ae856474801d8028242ef8b0c72765))

## Alpha4.2.3 (2024-11-01)

### Bug Fixes

- Fixed the game having no sound during gameplay. ([52abe8578](https://github.com/TeamMajdata/MajdataPlay/commit/52abe8578482d68aee6405ac22a7889cf64976f3))

## Alpha4.2.2 (2024-11-01)

### New Features

- Added audio playback speed control through the `bass_fx` add-on. ([877a58d72](https://github.com/TeamMajdata/MajdataPlay/commit/877a58d727cc683595eeb7585a4f65737828c97e))

### Improvements

- Added a dummy image fallback for songs without a cover. ([e0520aaa7](https://github.com/TeamMajdata/MajdataPlay/commit/e0520aaa76c00e95cd68b94e10310cc5cf181be7))

### Bug Fixes

- Fixed the preview sound not being released. ([0add92a85](https://github.com/TeamMajdata/MajdataPlay/commit/0add92a85d318551baf92af74cd12f28cbc08f8d))
- Fixed button light positions and animation. ([906b83025](https://github.com/TeamMajdata/MajdataPlay/commit/906b83025ead9d2d2f445ff655a7671e2283ccfa))

## Alpha4.2.1 (2024-10-31)

### New Features

- Added preview sound playback for online songs. ([1be6ed193](https://github.com/TeamMajdata/MajdataPlay/commit/1be6ed1938cfcb05c2e665c0f7ab15a25261ec8f))
- Added music normalization, which evens out loudness by applying a computed gain. ([49ecf23ed](https://github.com/TeamMajdata/MajdataPlay/commit/49ecf23edba417bc87360adad28ef514973102c9))

### Improvements

- Made `PreviewSoundPlayer.DelayPlayPreview` asynchronous. ([934a7bfc3](https://github.com/TeamMajdata/MajdataPlay/commit/934a7bfc3ac554f3fa64e779f6b5389eff215019))
- Reduced the hold delay before list navigation repeats from 0.6 s to 0.4 s. ([a14ba4b35](https://github.com/TeamMajdata/MajdataPlay/commit/a14ba4b353266856b029ca10b2f94b34d9c1be8a))
- Removed NAudio and other unused packages. ([e76227c0f](https://github.com/TeamMajdata/MajdataPlay/commit/e76227c0fc11fcb0944e805c82d904943ed4fd3e))
- Added an English (`en-US`) translation file. ([1b13076c1](https://github.com/TeamMajdata/MajdataPlay/commit/1b13076c1b6a0550ecf9e5bfba009646eaebc973))

### Bug Fixes

- Fixed button LED lighting, which now follows the judgement type. ([f1f12dca4](https://github.com/TeamMajdata/MajdataPlay/commit/f1f12dca43264459e472df1b982278cdb14562f2))

## Alpha4.2 (2024-10-29)

### Improvements

- Logs are now written to a `Logs` directory with timestamped file names. ([245787e41](https://github.com/TeamMajdata/MajdataPlay/commit/245787e4113f13597b50f0c2f0b39b4cb9ec2589))
- Consolidated external I/O event handling into a single `SubscribeAllEvents` handler. ([f5984b166](https://github.com/TeamMajdata/MajdataPlay/commit/f5984b1660409206a8c78d4dee2cd8a773b6ea1e))
- Updated the MychIO submodule. ([d2bf2ab92](https://github.com/TeamMajdata/MajdataPlay/commit/d2bf2ab9234b5dc306d36f2895611ae26ba8939d))
- Updated `README.md`. ([c1ba50aea](https://github.com/TeamMajdata/MajdataPlay/commit/c1ba50aea2b1cfd8e8f7d3fce715e3b3d3305730))

## Alpha4.1.6 (2024-10-28)

### New Features

- Added `IDeviceErrorHandler`, which retries external I/O device reads and reconnects up to four times. ([8079e2533](https://github.com/TeamMajdata/MajdataPlay/commit/8079e25337cc5e9c4b74860206ba67f7f4934816))

### Improvements

- Introduced `IEventPublisher<T>` for input event publishing. ([53b269c3c](https://github.com/TeamMajdata/MajdataPlay/commit/53b269c3c03ace2e8d11a292cdc39ae7d2eedb26))

### Bug Fixes

- Fixed a remaining `NullReferenceException` in slide break shine handling. ([c4157e431](https://github.com/TeamMajdata/MajdataPlay/commit/c4157e431ac833e840add59d6b3821195aa9c786))

## Alpha4.1.5 (2024-10-27)

### New Features

- Added an environment check that warns when the MSVC runtime required by IO4 and HID input is missing. ([2de488253](https://github.com/TeamMajdata/MajdataPlay/commit/2de488253c20a35372a95dcc7dce6739a77b525a))
- Added the `DisplayBreakScore` option to show break score in the judgement text. ([80db813f0](https://github.com/TeamMajdata/MajdataPlay/commit/80db813f0b8fb0a986342ce9d39e310d1c7e6c24))
- Added an external I/O manager for MychIO devices. ([f45a8ff05](https://github.com/TeamMajdata/MajdataPlay/commit/f45a8ff05621fedf6a3c83fa9e1a9bd72605963a))
- Pressing A3 or A6 now pages the song list. ([fee4acd3a](https://github.com/TeamMajdata/MajdataPlay/commit/fee4acd3ab6bf85daff0c2aaa8a762f4e08a5179))

### Improvements

- Reworked the break shine effect into a shared `BreakSlideShineController`. ([439324a33](https://github.com/TeamMajdata/MajdataPlay/commit/439324a330c4ecab38c02704b21358d13cc07fa6))

### Bug Fixes

- Fixed a `NullReferenceException` when a slide's break shine was destroyed. ([f1351e42e](https://github.com/TeamMajdata/MajdataPlay/commit/f1351e42e93c82690b254b504a587e1280121f8b))
- Fixed an exception in the sensor status loop that stopped further sensor updates. ([3c56a358b](https://github.com/TeamMajdata/MajdataPlay/commit/3c56a358b375dbccd324567d3d8b241f47bcd6a0))
- Fixed note layer ordering. ([6840df6f6](https://github.com/TeamMajdata/MajdataPlay/commit/6840df6f6624660dd8587b76b9c6147a0904e2ca))
- Fixed the default language and language changes not taking effect. ([d57bb9ca2](https://github.com/TeamMajdata/MajdataPlay/commit/d57bb9ca29ffe0aac5db5c9db8441c21c391e9e9))
- Fixed slide prefabs carrying leftover animator components. ([07b81dad0](https://github.com/TeamMajdata/MajdataPlay/commit/07b81dad0715e7816983c3da162ad087ae60b63d))

## Alpha4.1 (2024-10-25)

### New Features

- Added a BASS audio backend with ASIO and WASAPI output modes. ([cc5de2ef6](https://github.com/TeamMajdata/MajdataPlay/commit/cc5de2ef6a0dc1af6971713dce40fc9f1060742f))
- Added song preview playback in the song list. ([0b03fb0a6](https://github.com/TeamMajdata/MajdataPlay/commit/0b03fb0a69b4f5ddca009e20d2aeb73998a3bfda))
- Added an overlay that displays online interactions as danmaku in the song list. ([46f4737a3](https://github.com/TeamMajdata/MajdataPlay/commit/46f4737a3306309d3d22cef54af7317f9dafe033))
- Added a thumbs-up submission after finishing a song. ([808ba7db4](https://github.com/TeamMajdata/MajdataPlay/commit/808ba7db4a7e560b7efce5e525237b92558d76c5))
- Added support for configuring multiple online API sources. ([d8f387f1b](https://github.com/TeamMajdata/MajdataPlay/commit/d8f387f1b38d80376c5c144cb05b11ee90f536f9))
- Added downloading of song videos for online charts. ([df75a2725](https://github.com/TeamMajdata/MajdataPlay/commit/df75a27254b99ddeb860467a9f876ddf6b9f26c6))
- Holding an option key now repeatedly increments or decrements its value. ([2f647c957](https://github.com/TeamMajdata/MajdataPlay/commit/2f647c957659926530920918a7aa4088f9a8e1b9))

### Improvements

- Added a multi-threaded `HttpDownloader` with progress reporting. ([83397e392](https://github.com/TeamMajdata/MajdataPlay/commit/83397e392b4fc2d39eb16bc9251de3855509efa8))
- Added `HttpTransporter.PostAsync` for sending JSON POST requests. ([06397475c](https://github.com/TeamMajdata/MajdataPlay/commit/06397475c30c749094c9289926990ce7453cc24b))
- Reused a shared `HttpClient` in `SongStorage.GetOnlineCollection`. ([d5926c0c2](https://github.com/TeamMajdata/MajdataPlay/commit/d5926c0c2029bc15e6018eabb28ab61cf4f472f0))
- Optimized the touch and touch-hold note update loops. ([83a41483d](https://github.com/TeamMajdata/MajdataPlay/commit/83a41483d0098326743c4986a5694e67d57bd94e))
- Optimized the connected-slide judge queue. ([6046af290](https://github.com/TeamMajdata/MajdataPlay/commit/6046af2904b7eadd019b6900c0688a8c3d55bb0d))
- Added an animated loading prefab shown while the list loads. ([dc3b8c64f](https://github.com/TeamMajdata/MajdataPlay/commit/dc3b8c64f8c21ee317b6579ea252aee3cf44ec11))
- Added localization for the sort and find screen. ([3d4a0f99b](https://github.com/TeamMajdata/MajdataPlay/commit/3d4a0f99b46e88274436736a31a03d49d0d439c4))
- Cleared all input event subscribers when switching scenes. ([fcfaa82b3](https://github.com/TeamMajdata/MajdataPlay/commit/fcfaa82b3b3a4af659846b414333c83e0af78d57))

### Bug Fixes

- Fixed the step size of the volume options. ([38674945b](https://github.com/TeamMajdata/MajdataPlay/commit/38674945bc25798ff0173ce1aa98cf85fe2e903f))
- Fixed negative chart speeds not being supported, including in the note pool. ([1ebb31dbb](https://github.com/TeamMajdata/MajdataPlay/commit/1ebb31dbb08d5a53a6b56dfa021b13a08ded975c))
- Fixed notes drifting out of sync after the audio track started. ([1c86a9fa8](https://github.com/TeamMajdata/MajdataPlay/commit/1c86a9fa8c26de3eba50749020526e425b864be1))
- Fixed downloads failing when `Content-Length` is zero. ([634bec9c1](https://github.com/TeamMajdata/MajdataPlay/commit/634bec9c14d0b3e4f25dfae796bab453cbc8716a))
- Fixed a null reference on scene switch by unbinding result events earlier. ([a603a3cb4](https://github.com/TeamMajdata/MajdataPlay/commit/a603a3cb4303ce2fbc5c7fc669743ec10af7ed23))
- Fixed the select BGM replaying when returning to the song list. ([49641a473](https://github.com/TeamMajdata/MajdataPlay/commit/49641a47376afa027fe930d1fd71e28bee0a55cd))
- Fixed the Unity audio backend being called from a background thread. ([9f635b06e](https://github.com/TeamMajdata/MajdataPlay/commit/9f635b06e48298052d330e97e8e5e6f1fb7e52df))

## Alpha4.0 (2024-10-14)

### New Features

- Added a Sort & Find screen for filtering and sorting the song list, with the order saved in `Misc.OrderBy`. ([b024f6fdc](https://github.com/TeamMajdata/MajdataPlay/commit/b024f6fdc5135eb102a23012b74545d7f61733be))
- Added a JSON-driven localization system with `zh-CN` and `ja-JP` language tables. ([44c71de25](https://github.com/TeamMajdata/MajdataPlay/commit/44c71de258837d582c5926964218dcaf3459e7d8))
- Break notes now load dedicated skin sprites for judge text and touch-hold notes. ([17226d291](https://github.com/TeamMajdata/MajdataPlay/commit/17226d291ba51f4b06752a1d9156c89edbd9efd4))
- Classic mode now renders WiFi slides, judged against the classic WiFi area table. ([ea68eb8e7](https://github.com/TeamMajdata/MajdataPlay/commit/ea68eb8e7fd863c6f5a6a5bf7c09c429ab7f9c6c))
- Classic mode gained a slide display order that stacks later slides on top, chosen via `Display.SlideSortOrder`. ([594b3ee18](https://github.com/TeamMajdata/MajdataPlay/commit/594b3ee18c4f6d86f0df879d26d7bb080ece871d))
- Touch hold notes are now placed and judged in the A, B, D and E sensor areas. ([d3788f511](https://github.com/TeamMajdata/MajdataPlay/commit/d3788f51157909474b965642650b3d3ddfb6a77a))
- Judgement effects now use dedicated displayers for tap, touch and touch-hold notes. ([c9f869d58](https://github.com/TeamMajdata/MajdataPlay/commit/c9f869d58dc3cec2019345dde92266308699f769))
- Added a fade in and fade out overlay that covers scene switches. ([5bbe147d5](https://github.com/TeamMajdata/MajdataPlay/commit/5bbe147d504fa046e48fd4742f5acfd5df8e2bdf))
- Added a `SkipButton` that ends gameplay when a player presses the outer sensor areas. ([a2615ec50](https://github.com/TeamMajdata/MajdataPlay/commit/a2615ec50695e37dcd83f53c9ac4208ded98f34f))
- Added a `DisableGCInGameing` setting that turns off garbage collection during gameplay. ([2ab53168d](https://github.com/TeamMajdata/MajdataPlay/commit/2ab53168dcf9326483351c37656437f7b6117170))

### Improvements

- Notes, their effects and touch pools are now pooled and reused instead of instantiated per note. ([929e0bdfa](https://github.com/TeamMajdata/MajdataPlay/commit/929e0bdfa6f8eb834f9141b759bc849b128517d9))
- Decoded audio is now cached in unmanaged memory and read straight from file to cut allocations. ([1ee7b9274](https://github.com/TeamMajdata/MajdataPlay/commit/1ee7b9274335f1857121870de04b9ea8f70309a8))
- Moved song sorting and filtering from `SongStorage` into `SongCollection`. ([a738e33dd](https://github.com/TeamMajdata/MajdataPlay/commit/a738e33dd02a9c9e66f854c04663ad9932bee3cd))
- Replaced scattered singleton lookups with the `MajInstances` and `MajInstanceHelper` accessors. ([a05838280](https://github.com/TeamMajdata/MajdataPlay/commit/a0583828028715c1995f95ca8cc36cd81ff821d0))
- Updated the Unity editor to `2022.3.49f1` and refreshed the bundled packages. ([76722c5b6](https://github.com/TeamMajdata/MajdataPlay/commit/76722c5b64912e09e98dfef0553d0312cb8578e3))

### Bug Fixes

- Fixed scores for online charts not being saved by restoring the song hash after reparsing. ([e1c497f35](https://github.com/TeamMajdata/MajdataPlay/commit/e1c497f35a40b0b38cfaf39e6d97c04dfedcc2b0))
- Fixed the song index jumping to another song after the list was sorted or reset. ([fe0bf692d](https://github.com/TeamMajdata/MajdataPlay/commit/fe0bf692d500ca0fc0618bc87f536024b422a1b0))
- Fixed button and sensor states not returning to idle, which broke the judge system. ([3e1360b3f](https://github.com/TeamMajdata/MajdataPlay/commit/3e1360b3f1a5a728ce2d088217d2abff9df7a32c))
- Fixed notes throwing during destroy, which left their input events still bound. ([aad170bfc](https://github.com/TeamMajdata/MajdataPlay/commit/aad170bfc5eb49320e73e6509318bc35a7154a32))
- Fixed the background video flickering when a song ends. ([69fd27b8d](https://github.com/TeamMajdata/MajdataPlay/commit/69fd27b8d40ac9bcb86fe9308e3cae88f0afd7a5))
- Fixed gameplay refusing to end when the audio track stopped playing. ([01eeafb3e](https://github.com/TeamMajdata/MajdataPlay/commit/01eeafb3eb8799ecd9658870ebfb0a53f831bbbd))
- Fixed missing Chinese characters in the UI font atlases. ([556a07683](https://github.com/TeamMajdata/MajdataPlay/commit/556a07683e25bf20c823a321510d1abeeefe901f))

## Alpha3.0 (2024-09-22)

### New Features

- The song list now also loads charts from the `majdata.net` API alongside local folders. ([4f7c068cf](https://github.com/TeamMajdata/MajdataPlay/commit/4f7c068cf33018975a5ce733d8e6a3f80c55a08f))
- Online charts are now downloaded into `MajnetPlayed` through `SongDetail.DumpToLocal` before play. ([a6aa30710](https://github.com/TeamMajdata/MajdataPlay/commit/a6aa30710e60f28df4174975fe64ecc15541d509))
- The setting screen is now generated from `GameSetting` properties via reflection instead of hand-wired options. ([14dfc4325](https://github.com/TeamMajdata/MajdataPlay/commit/14dfc4325d19068a0fb0d8221fecb3fc5278c039))
- Setting values can now be edited in place with stepped numbers, enum and boolean cycling and skin selection. ([5c334ce46](https://github.com/TeamMajdata/MajdataPlay/commit/5c334ce4601fb4643cbf1f798457fbe7c1de6dff))
- The title screen now shows `No Charts` and blocks entry when no chart was found. ([a199620a5](https://github.com/TeamMajdata/MajdataPlay/commit/a199620a54f681f01317e1fb6f824f7df9a0b07c))
- Added a WASAPI exclusive-mode audio backend selectable through `SoundBackendType`. ([6191d9ab6](https://github.com/TeamMajdata/MajdataPlay/commit/6191d9ab6aa3e97558a4f8b0ff74ced7be449586))

### Improvements

- The setting screen now uses a horizontal board layout with section titles and sensor-area navigation. ([19ec29564](https://github.com/TeamMajdata/MajdataPlay/commit/19ec29564814198f47ff141998db4adaf2d34261))
- Setting menus now switch to the previous or next menu when the selection leaves a list. ([4e4a087b3](https://github.com/TeamMajdata/MajdataPlay/commit/4e4a087b3a5275d52959ecd43c0f2aed832bf931))
- Online cover art is now cached on disk under `GameManager.CachePath` so repeated loads skip the network. ([f563c39ab](https://github.com/TeamMajdata/MajdataPlay/commit/f563c39ab3f6aad89dec5ab42359a61c3619f7a4))
- Chart scanning moved to `SongStorage` and runs asynchronously so the title screen stays responsive. ([1ab62218b](https://github.com/TeamMajdata/MajdataPlay/commit/1ab62218b517d2f87b00f353db32699c6183a3eb))
- Note SFX are now triggered through `SFXSampleType` instead of per-hit file name strings. ([db7dd0ecc](https://github.com/TeamMajdata/MajdataPlay/commit/db7dd0eccd9e4c45612703b94e224974bfec7bbb))
- Note judgment now receives the frame time as a parameter instead of querying the audio clock per note. ([a306eaf57](https://github.com/TeamMajdata/MajdataPlay/commit/a306eaf57f8e1af1357502696f1564c4c79dbb6d))
- Slide fade-in is now driven by code with `forceRenderingOff`, removing the `SlideFadeIn` Animator. ([d1dbc43a1](https://github.com/TeamMajdata/MajdataPlay/commit/d1dbc43a16efc2e6b0929978a8ddbec4e5226536))
- Removed the bundled `Newtonsoft.Json` package and its license files. ([b8547ba3b](https://github.com/TeamMajdata/MajdataPlay/commit/b8547ba3b4af510fdc576260fe33716ed7448bf5))

### Bug Fixes

- Fixed the generated `pq` and `ppqq` star slide prefabs so stars follow the slide track. ([c80bcb5a8](https://github.com/TeamMajdata/MajdataPlay/commit/c80bcb5a805ef0c3aaed99582d86ab145083cac9))
- Fixed the `line`, `L` and circle star slide prefabs and the slide bar sprite index. ([11703536b](https://github.com/TeamMajdata/MajdataPlay/commit/11703536b075b89735da412f2f0f10a428e1b20f))
- Online charts now download the full-size `ImageFull` background and use the system proxy by default. ([2b8df32c5](https://github.com/TeamMajdata/MajdataPlay/commit/2b8df32c5a2a55f76f433d3956751052dce6fd29))
- Score calculation now includes `TouchHold` notes and uses the corrected `Math.Clamp` argument order. ([5ad915b98](https://github.com/TeamMajdata/MajdataPlay/commit/5ad915b98cd0ada25f0c3696a2ff39adb3616368))
- Serial touch sensors now get `RSET`/`HALT` and ratio setup on connect, and sensitivity acknowledgements are consumed. ([af9c52a5a](https://github.com/TeamMajdata/MajdataPlay/commit/af9c52a5a154eb3f9aeb5ff854a69e5832ab3941))
- Setting options now apply the chosen skin, refresh volume on exit and round numeric values to three decimals. ([6e4b747bd](https://github.com/TeamMajdata/MajdataPlay/commit/6e4b747bd31ffdd3dcf6d9b9cdf2190f8ffb6b59))
- Reduced firework flicker and fixed the break shine, break tap SFX and `TouchHold` sorting order. ([400b544d6](https://github.com/TeamMajdata/MajdataPlay/commit/400b544d627d4a951e449752e7333e2b6a54f602))
- Judge results that do not meet the display condition are no longer shown, reverting the earlier change. ([5536bec32](https://github.com/TeamMajdata/MajdataPlay/commit/5536bec32ea8bf29b80a579990e28f58c8cb5f77))

## Alpha2.1 (2024-09-11)

### Bug Fixes

- Fixed `Debug.FullScreen` being ignored when enabled; the setting now always applies the window mode. ([99a553514](https://github.com/TeamMajdata/MajdataPlay/commit/99a5535141465f2022d40e9d2396d848efc9050f))
- Fixed imprecise gameplay timing by switching the clock from `Time.unscaledTime` to `GetSystemTimePreciseAsFileTime`. ([c720d8c76](https://github.com/TeamMajdata/MajdataPlay/commit/c720d8c7691e1b6103a7af3689b1360db476aaa2))

## Alpha2.0 (2024-09-11)

### New Features

- Songs can now be organized in sub-directories and browsed as folders in the song list. ([82430872d](https://github.com/TeamMajdata/MajdataPlay/commit/82430872d5044a697f9e50d3c0c2a8190775d630))
- Charts can now declare a designer for each difficulty, shown on the list and result screens. ([6b3a4e4b3](https://github.com/TeamMajdata/MajdataPlay/commit/6b3a4e4b3c691882447592dc4ce3b5f809f1492a))
- Added DX score tracking with a result-screen readout and a `DXScoreRank` rating. ([2d3be352a](https://github.com/TeamMajdata/MajdataPlay/commit/2d3be352a7ab1091e5b744830d5a1c785ccfd967))
- Added a configurable background info panel through `Game.BGInfo`, including a `MyBest` score board. ([8dc1718aa](https://github.com/TeamMajdata/MajdataPlay/commit/8dc1718aa7031897c3ee214e79c4fa92fd2186a2))
- Added a `Judge.JudgeOffset` setting that shifts judgment timing for taps, holds, slides and touches. ([1463f60d6](https://github.com/TeamMajdata/MajdataPlay/commit/1463f60d68c63417ec0e44cc025e0ae71159d6cc))
- Added hold end judgment, which downgrades a hold's result by the share of its duration that was held. ([d74b3c58d](https://github.com/TeamMajdata/MajdataPlay/commit/d74b3c58d2d08782344ba3adf5abdfb3c748d2b0))
- Added count-in clock sounds generated from the chart's `&clock_count` and first BPM. ([7d8e28683](https://github.com/TeamMajdata/MajdataPlay/commit/7d8e28683ad93bf20d2e169f9d01d98f02933de7))
- Added a `Display` settings section with judge text filters, fast/late indicators, judge distances and custom resolution. ([dd1ec5cca](https://github.com/TeamMajdata/MajdataPlay/commit/dd1ec5ccaa6f4d2a2176c62646383c9421469f1f))
- Skins are now grouped in folders and loaded through per-note skin classes such as `TapSkin` and `HoldSkin`. ([ddf8006d1](https://github.com/TeamMajdata/MajdataPlay/commit/ddf8006d1cf5d78e0be4dd0484154642ce3c4d6e))
- Added a classic slide judge mode through the `Judge.Mode` setting. ([fb797522d](https://github.com/TeamMajdata/MajdataPlay/commit/fb797522d5b400615c878f99ccf1b61561b1316e))
- Added touch judgment effects with separate good, great and perfect animations. ([36f0867d0](https://github.com/TeamMajdata/MajdataPlay/commit/36f0867d06947959a999a8d885bf517a070f2e3c))

### Improvements

- Slide judgment now uses judge-area tables covering the circle, line, v, ppqq, pq and sz shapes. ([5da4ef555](https://github.com/TeamMajdata/MajdataPlay/commit/5da4ef5559099b7eb704ec8281876aa15ceb9a63))
- Charts are now read from `maidata.txt` when a song starts, loading only the selected difficulty. ([42c4a012a](https://github.com/TeamMajdata/MajdataPlay/commit/42c4a012a21644ffefd12c91fe2ab506ae007d20))
- Added an FPS displayer through `Debug.DisplayFPS` and asynchronous runtime log writeback to `MajPlayRuntime.log`. ([8f5ebbeb1](https://github.com/TeamMajdata/MajdataPlay/commit/8f5ebbeb14773228d555d3a0f6a8afc1352b0004))
- Added background music for the select and result screens, a sub background layer and light color changes. ([db80676ed](https://github.com/TeamMajdata/MajdataPlay/commit/db80676eda4d31366d11abd299ea9d5bbcb8e1f6))
- Added the UniTask dependency and committed the `MajSimaiDecode` plugin so GitHub Actions builds succeed. ([9d31e928c](https://github.com/TeamMajdata/MajdataPlay/commit/9d31e928c193ca8cdfcc629482f8fa0ba1b4f6db))

### Bug Fixes

- Fixed audio desync and missed first-beat notes by correcting the gameplay clock and `Judge.AudioOffset` handling. ([b810d36b6](https://github.com/TeamMajdata/MajdataPlay/commit/b810d36b63ac3e8d0da3d2d5ef5d45df8e7bd587))
- Fixed slide judge timing, wifi and connected slide judgment, destroy timing, loading and mirroring. ([0993e5c9b](https://github.com/TeamMajdata/MajdataPlay/commit/0993e5c9b241484c3c5fe53a56d57b7232a7109f))
- Fixed keys staying pressed when the main thread is busy by polling button state in `FixedUpdate`. ([3f132687b](https://github.com/TeamMajdata/MajdataPlay/commit/3f132687b606f3a5072a21ff06333549f29836ba))
- Fixed touch hold judge effects and results being displayed incorrectly. ([f747e342e](https://github.com/TeamMajdata/MajdataPlay/commit/f747e342ea5730ca2f9ca7fc50c225d34aa19f2c))
- Fixed frame drops when audio and video start by preloading the audio sample and not seeking the video. ([ac1418ffd](https://github.com/TeamMajdata/MajdataPlay/commit/ac1418ffda0e172ca567dd882f4c852fa0a30cee))
- Fixed the song list triggering the game scene repeatedly and showing level text for the wrong song. ([fc0d59567](https://github.com/TeamMajdata/MajdataPlay/commit/fc0d59567a9b54a598f899b88e8935a89c3dc263))

## Alpha1.0 (2024-08-18)

### New Features

- Added `IOManager` with a serial sensor reader, mouse fallback and touch-area and button events. ([a01d65c91](https://github.com/TeamMajdata/MajdataPlay/commit/a01d65c91ff2875d10cba1d270b6426bfc4fe2b2))
- Added an `AudioManager` with a playback API, an audio-stopped event and selectable ASIO, waveout and WASAPI outputs. ([9be46e0cc](https://github.com/TeamMajdata/MajdataPlay/commit/9be46e0cc4352f385dcc34389ba9efae5f37b51b))
- Added the song select scene with cover cards, list navigation buttons and a title voice. ([79b11c99f](https://github.com/TeamMajdata/MajdataPlay/commit/79b11c99f5be6bd3c87ef5bd22fe149bba7b5027))
- Integrated Live2D (Cubism) rendering and added the animated mascot to the song select and Result screens. ([684e01026](https://github.com/TeamMajdata/MajdataPlay/commit/684e0102662c501b7c7b7744c71d485152bea73e))
- Implemented song discovery and chart metadata loading in `SongLoader`. ([82665bfa7](https://github.com/TeamMajdata/MajdataPlay/commit/82665bfa74650ca1607d71aecf96a06777e1acf0))
- Implemented tap notes, judgment effects, the combo counter and the gameplay HUD. ([e361e1420](https://github.com/TeamMajdata/MajdataPlay/commit/e361e142077791f364f2ce5192203ed68da8b2e2))
- Added the Result screen with accuracy, judgment counts, chart credits and a game-over voice. ([f7cac6221](https://github.com/TeamMajdata/MajdataPlay/commit/f7cac6221e103cb74786412fc0616a896133efb4))
- Added persistent best-score storage per chart, shown in the song list and on the Result screen. ([6cd8b4d33](https://github.com/TeamMajdata/MajdataPlay/commit/6cd8b4d33fbaca5cc67865b3d65147f5a6c07d95))
- Added note hit sounds with separate good and great clips and a note volume setting. ([774d2de5e](https://github.com/TeamMajdata/MajdataPlay/commit/774d2de5e372e929f125856c3fd5b705045c0fc8))
- Added `AudioOffset`, `DisplayOffset` and last-selected song settings. ([ef6603b05](https://github.com/TeamMajdata/MajdataPlay/commit/ef6603b05e64eafd968eb44d3a2f99931ba11c6d))
- Added the ability to leave a running chart and return to the song list. ([353ab5cdc](https://github.com/TeamMajdata/MajdataPlay/commit/353ab5cdc96928ddfd90530c0cc90bf514a5b31a))

### Improvements

- Set up the Unity project and a GitHub Actions workflow that builds it automatically. ([cd176e6a2](https://github.com/TeamMajdata/MajdataPlay/commit/cd176e6a20303338eff3239d793f7ee342aa3537))
- Switched UI text to TextMeshPro with the bundled GenJyuuGothicX and Source Han Sans fonts. ([9f2fe36fa](https://github.com/TeamMajdata/MajdataPlay/commit/9f2fe36fa6db7f814f06cd12c2877c56f8d36bd7))
- Refactored the IO layer into `IOManager`, `RawInputListener`, `COMListener` and `SensorManager`, adding a sensor debug overlay. ([d6f59a7da](https://github.com/TeamMajdata/MajdataPlay/commit/d6f59a7da48a72d1be7b1fef635a5cb6a1ddada1))
- Restructured gameplay code into `DontDestroy` managers and dedicated controllers. ([97735b382](https://github.com/TeamMajdata/MajdataPlay/commit/97735b3829ff27d828337e164030b639709b4e77))

### Bug Fixes

- Fixed the Unity FMOD fallback backend producing no sound and reduced waveout latency. ([90e5b8681](https://github.com/TeamMajdata/MajdataPlay/commit/90e5b868125d22d87b35bed2bfe27f93f9df0e6c))
- Fixed notes not releasing their sensors and corrected the IO manager sensor positions. ([c634d4a04](https://github.com/TeamMajdata/MajdataPlay/commit/c634d4a04696cfe1520c1615fa54726810b0c6a0))
- Fixed the skin manager not applying skins to spawned notes and effects. ([a775d82f1](https://github.com/TeamMajdata/MajdataPlay/commit/a775d82f164be3b369b9add6584f6c46477ebf08))
- Fixed the video background, wifi notes and judge effects rendering on the wrong layer or position. ([62d099126](https://github.com/TeamMajdata/MajdataPlay/commit/62d0991264944e70f0d9f8f61991f192d97801d3))
- Fixed the song list losing the selected song and keeping stale button states. ([467fa286c](https://github.com/TeamMajdata/MajdataPlay/commit/467fa286c0a8c4dbe3f76a4da1e99809ace5b262))
- Fixed tap notes not rotating to their line angle and tap lines not displaying. ([34470979b](https://github.com/TeamMajdata/MajdataPlay/commit/34470979bd9e1b197335ec81443c0b6d756eabf2))
- Fixed the audio clock drifting out of sync by resyncing it and warning the player. ([6f7e0e58b](https://github.com/TeamMajdata/MajdataPlay/commit/6f7e0e58b8f10b119945e07403236b4d4af31dee))
