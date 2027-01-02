# Contributing to Karaokous

For installation, controls and guest requests, see the [player guide](README.md).

[Build](#build-from-source) · [Find the right file](#where-to-make-a-change) · [Run tests](#run-the-tests) · [Launch options](#advanced-launch-options) · [Themes](#themes-and-profiles) · [Package a release](#create-a-release)

## Build from source

Install the **.NET 11 SDK** directly or with `mise install`. From the repository root, start the player with one command.

```sh
dotnet run --project Karaokous
```

Use `dotnet build` to compile the solution or `dotnet test` to build and run the tests. To open a song folder directly, run `dotnet run --project Karaokous -- --browser "/path/to/songs"`.

The first build needs internet access for NuGet and the pinned FFmpeg, ffprobe and subtitle runtime downloads. [NativeTools.targets](Karaokous/NativeTools.targets) checks their SHA-256 hashes and caches them under `Karaokous/obj/media` and `Karaokous/obj/subtitles`. It copies the tools and shared libraries beside the player. The [vocal separator](Karaokous/Separation) builds as part of the player. The same setup works for Windows x64, Linux x64 and both Intel and Apple silicon Macs.

For offline builds, restore NuGet packages in advance and keep both tool caches. You can also set `KARAOKOUS_TOOL_CACHE` to a directory with the original release files for your platform, such as `ffmpeg-linux-x64`, `ffprobe-linux-x64` and `ffmpeg-runtime-linux-x64-gpl-shared-9.0.2.zip`.

## Where to make a change

Open [Karaokous.slnx](Karaokous.slnx) for the application and its xUnit tests.

Start in [Karaokous/Screens](Karaokous/Screens). Each folder contains one screen and its helpers. For example, open [Browser](Karaokous/Screens/Browser) to work on song selection.

| File | What to change |
| --- | --- |
| [BrowserView.axaml](Karaokous/Screens/Browser/BrowserView.axaml) | Layout, controls and bindings |
| [BrowserView.axaml.cs](Karaokous/Screens/Browser/BrowserView.axaml.cs) | Avalonia behavior such as where the system displays text composition |
| [BrowserViewModel.cs](Karaokous/Screens/Browser/BrowserViewModel.cs) | What a click or key does and which values the view displays |
| [SongBrowser.cs](Karaokous/Screens/Browser/SongBrowser.cs) | Search, sorting, filters and the selected song |
| [BrowserPlayback.cs](Karaokous/Screens/Browser/BrowserPlayback.cs) | Preview timing and jukebox playback |
| [BrowserArtwork.cs](Karaokous/Screens/Browser/BrowserArtwork.cs) and [BrowserAnimation.cs](Karaokous/Screens/Browser/BrowserAnimation.cs) | Cover selection, background artwork and motion |

For a small first change, open [HomeViewModel.cs](Karaokous/Screens/Home/HomeViewModel.cs) and find `"Start performing!"`. That row defines the hint, artwork and action for **Perform**. [HomeView.axaml](Karaokous/Screens/Home/HomeView.axaml) places the hint at the bottom of the screen.

### Other starting points

| I want to change… | Start here | Check the result |
| --- | --- | --- |
| Desktop startup and service lifetimes | [DesktopHost](Karaokous/Desktop/DesktopHost.cs) and [Program](Karaokous/Program.cs) | Start with `--browser`, `--play` and `--server-only` |
| Window, fullscreen or keyboard events | [MainWindow](Karaokous/Desktop/MainWindow.axaml.cs) | Toggle fullscreen with F11 and Alt+Enter |
| The view for each screen | [MainWindow.axaml](Karaokous/Desktop/MainWindow.axaml) and [screen folders](Karaokous/Screens) | [Headless captures](Karaokous.Tests/Visual/MenuFrames.cs) |
| Which screen opens next | [Navigation](Karaokous/Desktop/Navigation.cs) | [Menu frames](Karaokous.Tests/Visual/MenuFrames.cs) |
| Settings layout and navigation | [SettingsView](Karaokous/Screens/Settings/SettingsView.axaml), [SettingsViewModel](Karaokous/Screens/Settings/SettingsViewModel.cs) and [ConfigurationMenu](Karaokous/Screens/Settings/ConfigurationMenu.cs) | [Menu frames](Karaokous.Tests/Visual/MenuFrames.cs) |
| Lyric controls and defaults | [SettingsOptions.Lyrics](Karaokous/Screens/Settings/SettingsOptions.Lyrics.cs) and [LyricPreferences](Karaokous/App/LyricPreferences.cs) | `NavigationTests` and `LyricStyleTests` |
| Repository controls and background jobs | [SettingsOptions.Repositories](Karaokous/Screens/Settings/SettingsOptions.Repositories.cs) and [BackgroundJobs.Repositories](Karaokous/App/BackgroundJobs.Repositories.cs) | `RepositoryTests` |
| The audio device list or folder picker | [AudioDevices](Karaokous/Screens/Settings/AudioDevices) and [FolderPicker](Karaokous/Screens/Settings/FolderPicker) | `NavigationTests` and the menu screenshots |
| A setting or its default | [SettingsOptions](Karaokous/Screens/Settings/SettingsOptions.cs) and [Settings](Karaokous/App/Settings.cs) | Change it, save, reopen the player |
| Playlist rows and actions | [PlaylistViewModel](Karaokous/Screens/Playlist/PlaylistViewModel.cs) and [PlaylistPopup](Karaokous/Screens/Playlist/PlaylistPopup.cs) | `PlaylistTests` and the menu screenshots |
| Guest address and QR code | [NoticeView](Karaokous/Screens/Home/NoticeView.axaml) and [NoticeViewModel](Karaokous/Screens/Home/NoticeViewModel.cs) | `GuestTests` and the menu screenshots |
| Home and Configure music | [MenuMusic](Karaokous/Desktop/MenuMusic.cs) | `AudioTests` |
| Part selection and group layout | [VocalSelectionViewModel](Karaokous/Screens/VocalSelection/VocalSelectionViewModel.cs) and [VoiceGrid](Karaokous/Graphics/VoiceGrid.cs) | `NavigationTests` and the menu screenshots |
| Popup spacing and cover perspective | [PopupViewModel](Karaokous/Controls/PopupViewModel.cs) and [Cover](Karaokous/Controls/Cover.cs) | Menu screenshots |
| Start, restart or finish a guest turn | [PlaybackSession](Karaokous/Screens/Singing/PlaybackSession.cs) | Restart a guest song and verify it counts as one play |
| Off-vocal models or GPU selection | [Separation](Karaokous/Separation) | [Inference checks](#inference-checks) |
| Effects, vocals or guide tone | [AudioMixer](Karaokous/Playback/Audio/AudioMixer.cs) | `AudioTests` |
| A playback shortcut | [SingingViewModel](Karaokous/Screens/Singing/SingingViewModel.cs) | Try the shortcut during playback and while paused |
| Guest priority and the confirmation window | [GuestScheduler](Karaokous/Library/GuestScheduler.cs) | `PlaylistTests` |
| Phone edits and queue persistence | [Playlist](Karaokous/Library/Playlist.cs) | `PlaylistTests` and `GuestTests` |
| Web server access and restarts | [GuestServer](Karaokous/Web/GuestServer.cs) | Change access in Game while a phone is connected |
| Scan, loudness and export jobs | [BackgroundJobs](Karaokous/App/BackgroundJobs.cs) | Rescan with Ctrl+R and [export an off-vocal mix](#off-vocal-mixes) |
| The phone API | [Remote](Karaokous/Web/Remote.cs) | `GuestTests` |
| Phone pagination and search suggestions | [RemoteLibrary](Karaokous/Web/RemoteLibrary.cs), [songs.js](data/themes/default/www/js/songs.js) and [search.js](data/themes/default/www/js/search.js) | `GuestTests` and [SearchTests](Karaokous.Tests/Web/SearchTests.cs) |
| Cyrillic lookalikes in Latin words | [LyricText](Karaokous/Graphics/LyricText.cs) | `LyricTextTests` and `RenderingTests` |
| Subtitle timing, readings and alternate text | [TimedLyrics](Karaokous/Library/TimedLyrics.cs), [ASS](Karaokous/Library/Ass.cs) and [TTML](Karaokous/Library/Ttml.cs) | `SubtitleTests` |
| Discovering files and reusing chart metadata | [CatalogScan](Karaokous/Library/CatalogScan.cs) and [Mugen](Karaokous/Library/Mugen.cs) | `ProfileTests` and `RepositoryTests` |
| Resolving a queue request or choosing a local copy | [Catalog](Karaokous/Library/Catalog.cs) and [SongSelection](Karaokous/Screens/Singing/SongSelection.cs) | `RepositoryTests` |
| Repository downloads and cached recordings | [Mugen](Karaokous/Library/Mugen.cs), [RepositoryStore](Karaokous/Library/RepositoryStore.cs) and [MediaDownloads](Karaokous/App/MediaDownloads.cs) | `RepositoryTests` uses temporary media and a simulated service |
| Singer colors and chart hints | [LyricPreferences](Karaokous/App/LyricPreferences.cs) and [LyricStyles](Karaokous/Graphics/LyricStyles.cs) | `LyricStyleTests` |
| UltraStar tempo changes | [TempoMap](Karaokous/Library/TempoMap.cs) and [UltraStar](Karaokous/Library/UltraStar.cs) | `TempoTests` |
| Overlapping lines, preview slots, slides and fades | [LyricTimeline](Karaokous/Graphics/LyricTimeline.cs) | `LyricTimelineTests` and `VocalArrangementTests` |
| Shared lines, choruses and singer handoffs | [VocalArrangement](Karaokous/Graphics/VocalArrangement.cs) and [CombinedGrid](Karaokous/Graphics/CombinedGrid.cs) | `VocalArrangementTests` |
| Panel scale, spacing and placement | [LyricLayout](Karaokous/Graphics/LyricLayout.cs) and [VoiceGrid](Karaokous/Graphics/VoiceGrid.cs) | `RenderingTests` and `VocalArrangementTests` |
| How a line breaks | [LyricRows](Karaokous/Graphics/LyricRows.cs) and [Wrap](Karaokous/Graphics/Wrap.cs) | `wrap` and `shrink` captures |
| How a syllable lights up | [Lyrics](Karaokous/Graphics/Lyrics.cs) | `asian`, `western` and `onset` captures |
| Glyph outlines and spacing | [TextPainter](Karaokous/Graphics/TextPainter.cs) and [Style](Karaokous/Graphics/Style.cs) | `RenderingTests`, CJK and RTL captures |

The automated checks live in [Karaokous.Tests](Karaokous.Tests). See [Run the tests](#run-the-tests) for commands.

## What lives for one desktop run

[Program](Karaokous/Program.cs) reads the profile and command line before it starts the desktop. The standalone server and single-file export paths can run without a display.

[DesktopHost](Karaokous/Desktop/DesktopHost.cs) registers the long-lived objects with the .NET Generic Host. To use another service in a screen, add it to the constructor. The host resolves the desktop once, and the rest of the app uses ordinary method calls. Create short-lived objects such as a preview, song selection or pause menu where they are used.

[KaraokeApplication](Karaokous/Desktop/KaraokeApplication.cs) starts the host in `OnFrameworkInitializationCompleted`, after Avalonia owns the UI dispatcher. Keep that order because restoring even an empty queue can post to the dispatcher from a background thread.

[BackgroundJobs](Karaokous/App/BackgroundJobs.cs) runs the initial scan while the menus and guest server accept input. [Catalog](Karaokous/Library/Catalog.cs) restores the saved queue before publishing local songs, then indexes the remaining repository charts. Guest searches wait for their selected source to be ready. The hosted service and the object injected into screens are the same instance. Completed work is delivered on the display thread. On exit the host cancels scanning, analysis and export, waits for outstanding work, then disposes the screens and window before SDL shuts down.

[Navigation](Karaokous/Desktop/Navigation.cs) chooses the current view model and handles transitions between screens. Configure owns its two pickers. Each picker lives in its own folder under [Settings](Karaokous/Screens/Settings).

[MenuPresenter](Karaokous/Desktop/MenuPresenter.cs) listens for input and changes to navigation, the library, previews and the playlist. When something changes, it immediately retires the old [button commands](Karaokous/Desktop/MenuActions.cs). It combines changes from one action into a single `RefreshView` call on the Avalonia dispatcher. Keeping the same view model lets a search keep keyboard focus as results change.

[MainWindow](Karaokous/Desktop/MainWindow.axaml.cs) handles window events, shortcuts and screenshots. There is no application-wide update loop. Avalonia bindings propagate changes to the controls. For example, [Notifications](Karaokous/Desktop/Notifications.cs) exposes the current message and starts a one-shot timer to clear it. A new message cancels the previous timer.

Each view owns its motion. [MenuBackground](Karaokous/Controls/MenuBackground.cs) uses an Avalonia animation to fade between tints. [ChoiceList](Karaokous/Controls/ChoiceList.axaml.cs) requests frames while the Home or Configure highlight moves or the options fade in. [BrowserView](Karaokous/Screens/Browser/BrowserView.axaml.cs) requests them while artwork moves or a cover pulses. Leaving a screen stops its animation.

The data templates in [MainWindow.axaml](Karaokous/Desktop/MainWindow.axaml) map view models to their AXAML views. When adding a screen, add its view model to the `Screen` union in Navigation and register its template here. The view and its code-behind share a class name. Keep the code-behind small so the same view model can handle keyboard input and button commands.

[Shared controls](Karaokous/Controls) include the [selection bar](Karaokous/Controls/ChoiceList.axaml) for Home and Configure, [covers](Karaokous/Controls/CoversView.axaml) for the browser and playlist, and the [popup panel](Karaokous/Controls/PopupView.axaml) for part selection, playlist actions and pause. Each screen supplies its own choices.

[MenuStyles](Karaokous/Desktop/MenuStyles.axaml) defines the control templates. Keep keyboard focus on the screen so typing in the browser still reaches the IME. Buttons invoke the same actions as the keyboard. Use [ThemeText](Karaokous/Controls/ThemeText.cs) for a single SVG-styled label. It shares the stage’s font shaping and outline code. Avalonia handles layout, image transforms, hit testing and compositing. [MenuTheme](Karaokous/Controls/MenuTheme.cs) caches the pictures and shaped runs.

### Audio and video

[AudioPlayer](Karaokous/Playback/Audio/AudioPlayer.cs) coordinates one session. [AudioTracks](Karaokous/Playback/Audio/AudioTracks.cs) chooses the recording, [AudioStream](Karaokous/Playback/Audio/AudioStream.cs) decodes stereo blocks and [AudioMixer](Karaokous/Playback/Audio/AudioMixer.cs) applies gain and effects. [AudioDevice](Karaokous/Playback/Audio/AudioDevice.cs) owns the SDL queue and subtracts buffered samples from the playback clock.

[VideoPlayer](Karaokous/Playback/Video/VideoPlayer.cs) chooses the frame for that clock. [VideoDecoder](Karaokous/Playback/Video/VideoDecoder.cs) reads FFmpeg output into three reusable buffers. The [media helpers](Karaokous/Playback/Media) handle process startup and metadata.

SDL copies samples during `AudioDevice.Queue`. Skia can hold a video frame after the draw returns, so [VideoFrame.BorrowImage](Karaokous/Playback/Video/VideoFrame.cs) keeps that buffer pinned until Skia releases the image.

### Vocal separation

[Separator](Karaokous/Separation/Separator.cs) prepares the audio, starts another copy of Karaokous and writes the finished Ogg and chart. The [worker](Karaokous/Separation/SeparationWorker.cs) runs before desktop startup. Closing the parent pipe stops it even if a driver is busy. Native inference libraries and device memory belong to that process alone.

- [Audio](Karaokous/Separation/Audio) converts stereo samples to spectra and blends overlapping predictions. MDX predicts the backing track directly. BS-RoFormer predicts a vocal mask.
- [Inference](Karaokous/Separation/Inference) loads the verified runtime, selects a provider and retries a failed window. The original spectrum stays intact until a prediction passes validation.
- [RoFormer](Karaokous/Separation/RoFormer) splits the pinned EP317 export into four reusable graphs. Its `BindParameter` method pins the model’s weight bytes until ONNX Runtime releases the tensor. This avoids a second copy of every transformer layer. On large DirectML adapters, [TileGrid](Karaokous/Separation/RoFormer/TileGrid.cs) keeps intermediate results on the device.

### Playback rendering

[StageSurface](Karaokous/Controls/StageSurface.cs) sits underneath the AXAML menus. On a song, overlay, window size or DPI change, the UI thread sends the current [scene](Karaokous/Graphics/StageScene.cs) and its dimensions to [StageRenderer](Karaokous/Controls/StageRenderer.cs). This Avalonia `CompositionCustomVisualHandler` borrows the compositor’s Skia canvas for one paint pass. Print Screen uses the same drawing code inside the control tree to include the stage below the menus.

[Canvas](Karaokous/Graphics/Canvas.cs) maps theme coordinates to physical pixels. [StageImage](Karaokous/Graphics/StageImage.cs) uses SDL’s fixed-point image filter for scaled theme artwork. For live video, Skia scales the decoded frame and the 32 × 18 blurred backdrop directly as it draws. This keeps the cached images at their original sizes and avoids allocating window-sized bitmaps on the render thread. The compositor reuses those images between video frames while drawing lyrics and progress at fractional positions.

[LyricDisplay](Karaokous/Graphics/LyricDisplay.cs) chooses the renderer for each performance. Both renderers receive the same lyric time, so F8 does not restart audio or video. [AssRenderer](Karaokous/Graphics/AssRenderer.cs) uses the libass API exported by the bundled avfilter library. It composites the native masks into a transparent image only when the subtitle changes. The normalized renderer uses [VocalArrangement](Karaokous/Graphics/VocalArrangement.cs) to lay out singer timelines while keeping individual parts available for selection.

Between slides, [LyricFrame](Karaokous/Graphics/LyricFrame.cs) prepares up to one missing syllable per frame for the next line change. [TextPainter](Karaokous/Graphics/TextPainter.cs) keeps the raster for screenshots and only uses a prepared texture on the GPU context that created it. The GPU also scales and fades the 400 × 68 lyric shadow as the rows move.

A moving layer calls `Canvas.RequestAnimationFrame()` while drawing. The renderer asks Avalonia for another frame only if a layer requested one. A paused song stops scheduling updates. A resize, a seek or the arrival of the first decoded video frame can still change its picture.

## Follow one guest request

1. [Remote](Karaokous/Web/Remote.cs) validates the phone request and calls [Playlist.Add](Karaokous/Library/Playlist.cs). Both the desktop and phone use this queue.
2. [Desktop](Karaokous/Desktop/Desktop.cs) routes input and raises `SceneChanged` when the screen, selection or preview changes. [Navigation](Karaokous/Desktop/Navigation.cs) decides which screen to show.
3. Enter plays the request selected in [PlaylistViewModel](Karaokous/Screens/Playlist/PlaylistViewModel.cs). A timeout plays the first request. [Catalog](Karaokous/Library/Catalog.cs) resolves the request against the current manifest before the recording is prepared. [SongSelection](Karaokous/Screens/Singing/SongSelection.cs) parses the chart before the browser closes its preview. [VocalSelectionViewModel](Karaokous/Screens/VocalSelection/VocalSelectionViewModel.cs) displays the duet or group choices over the prepared [StageView](Karaokous/Graphics/StageView.cs). A guest can still cancel while the host selects parts.
4. [PlaybackSession.TryStart](Karaokous/Screens/Singing/PlaybackSession.cs) opens audio and claims the request by ID. If the guest cancelled, it closes the stage and returns to the queue. A successful start counts once. Restarting or reloading keeps the same turn.
5. [Stage](Karaokous/Graphics/Stage.cs) samples the audio clock. [LyricLayout](Karaokous/Graphics/LyricLayout.cs) places the panels and [LyricRows](Karaokous/Graphics/LyricRows.cs) wraps the text to fit. [LyricFrame](Karaokous/Graphics/LyricFrame.cs) asks [LyricTimeline](Karaokous/Graphics/LyricTimeline.cs) which rows are visible and draws their shadows. [Lyrics](Karaokous/Graphics/Lyrics.cs) then paints the words and translations. [SingingViewModel](Karaokous/Screens/Singing/SingingViewModel.cs) handles the pause menu and shortcuts.
6. After SDL plays the last buffered sample, [AudioPlayer](Karaokous/Playback/Audio/AudioPlayer.cs) posts an end event to the UI thread. Navigation finishes the turn and opens the queue or browser. [BrowserPlayback](Karaokous/Screens/Browser/BrowserPlayback.cs) owns the preview and jukebox player. Neither changes a guest’s turn.

## Three details worth knowing before editing

**Timing.** Playlist and part-selection timeouts use one-shot dispatcher timers. Input cancels or restarts them. [AudioPlayer.Position](Karaokous/Playback/Audio/AudioPlayer.cs) measures playback from bytes sent to SDL minus bytes still buffered. The stage subtracts the video delay from audio time, then subtracts the song gap for lyrics. The clock uses seconds. The two settings use milliseconds.

**Two threads can touch the playlist.** Phone requests and desktop controls go through the same locked operations. A row number can become stale while a guest is looking at it. Pass the entry ID when moving or removing a request. Wait estimates and predicted guest balances use the full audio duration, even if a chart specifies an earlier cutoff. Only elapsed singing time affects the permanent balance for this session.

**Keep UI state out of render callbacks.** Read controls and view models on the UI thread. Capture the selected player and visible captions when creating a scene. The compositor reads the audio clock as it paints. Call `Canvas.StopDrawing()` before replacing a decoder or releasing stage resources. It waits for the current paint to finish and makes a late callback harmless. [Video](Karaokous/Playback/Video/VideoPlayer.cs) returns each pinned frame to its decoder pool only after Skia releases the buffer.

## Run the tests

Run the xUnit suite from the repository root. It includes the [visual regression checks](#visual-regression-checks) and [phone search tests](Karaokous.Tests/Web/SearchTests.cs). The search tests use Jint to run the bundled [search.js](data/themes/default/www/js/search.js) without starting a browser or the player.

```sh
dotnet test
dotnet format whitespace Karaokous.slnx --verify-no-changes
```

### Visual regression checks

`dotnet test` renders 135 playback frames and 188 menu screenshots. The menu tests use a headless Avalonia window, the real AXAML controls and routed key events. Every platform checks the expected filenames and decodes each PNG. Linux x64 also compares every RGB pixel against the [saved hashes](Karaokous.Tests/Visual).

To inspect the images, choose an empty output folder. To see the pixels that changed between two builds, point `KARAOKOUS_REFERENCE` at a previous capture containing `frames/` and `menus/`.

```sh
KARAOKOUS_CAPTURES="$PWD/artifacts/after" KARAOKOUS_REFERENCE="$PWD/artifacts/before" \
  dotnet test -c Release -- --filter-class Karaokous.Tests.VisualTests
```

Changed pixels appear in magenta in the corresponding `differences/` folder. For an intentional visual change, review the PNGs before copying the generated `frames.json` or `menus.json` over the matching Linux x64 manifest.

### Inference checks

The offline [separation tests](Karaokous.Tests/Separation/SeparationTests.cs) cover timing, stereo channels, overlaps, partial batches and fallback rules. To exercise the real models, export a mix with each model first. Set `KARAOKOUS_TEST_MODELS` to the profile’s `models` directory. For CUDA, set `ORT_DYLIB_PATH` to the full path of its `cuda/libonnxruntime.so`.

The first command compares the parallel CPU paths with the reference models and runs the mixed-precision, tiled and wide graphs on CPU. The second requires an accelerator. Both open the selected backend directly so a fallback cannot hide an error.

```sh
dotnet test -c Release -- --explicit only --filter-trait Provider=CPU
dotnet test -c Release -- --explicit only --filter-trait Provider=GPU
```

## Advanced launch options

Run the following examples from the extracted player folder. On Windows, use `.\Karaokous.exe` in PowerShell. Use `--help` for the full option list. Display numbers start at zero on the command line.

```sh
./Karaokous --browser "$HOME/Songs"
./Karaokous --play "/music/Artist/Track.txt" --fullscreen --monitor 0
```

### Guest server

The desktop guest server is off by default. Use `--local` to enable it on this computer or `--lan` to allow local network access. The desktop uses [port 8000](http://127.0.0.1:8000) when first enabled and tries 8001 if that port is busy. Anyone who can reach the guest page can edit the queue.

```sh
./Karaokous --lan --port 8000 "$HOME/Songs"
./Karaokous --local --url https://karaokous.example.org "$HOME/Songs"
./Karaokous --server-only --port 8000 "$HOME/Songs"
```

The event URL changes the QR code and displayed address only. The operator provides any reverse proxy. Use `--port 0` to disable the desktop server. Server-only mode runs a separate headless queue. With `--server-only --port 0`, the operating system chooses a port and the app prints the assigned address unless you supply an event URL. Use different profiles for simultaneous instances.

### Off-vocal mixes

Karaokous recognizes alternate recordings with names ending in `off-vocal`, `offvocal`, `instrumental`, `no-vocals` or `karaoke`. Their duration must be within two seconds of the original.

```sh
./Karaokous --separate "/music/Artist/Track.txt" --mdx
./Karaokous --separate "/music/Artist/Track.txt" --roformer
```

A matching mix is reused. Otherwise the first run downloads ONNX Runtime and the chosen model, verifies the pinned SHA-256 digests and caches them under `models/`. Audio stays local. The MDX-Net HQ 3 model is about 67 MB. BS-RoFormer EP317 is about 645 MB and needs several GB of RAM. The output is a sibling `.off-vocal.ogg`. UltraStar and standalone ASS or SSA songs also get a companion chart with the same extension. The ASS and SSA copies use Aegisub’s project fields to pair the instrumental with the original video. Existing files are preserved. See [model sources and credits](NOTICE.md).

### Hardware acceleration

On Windows, optional inference may require the [Microsoft Visual C++ x64 Redistributable](https://aka.ms/vs/17/release/vc_redist.x64.exe).

Windows uses [DirectML](https://onnxruntime.ai/docs/execution-providers/DirectML-ExecutionProvider.html). On capable adapters BS-RoFormer starts with the original mixed-precision fused graph and validates its mask against the CPU reference. It retries with other layouts if needed. macOS uses [Core ML](https://onnxruntime.ai/docs/execution-providers/CoreML-ExecutionProvider.html). Apple decides which units run supported operations. Linux x64 selects the pinned CUDA runtime on systems with an NVIDIA device or WSL GPU device. The [CUDA provider](https://onnxruntime.ai/docs/execution-providers/CUDA-ExecutionProvider.html) needs compatible NVIDIA drivers, CUDA 12.8 libraries and cuDNN 9 on the loader path. The CUDA archive adds about 196 MiB to the first download.

By default, if acceleration fails, the worker can retry with the parallel and then ordinary CPU implementation. Use `--require-gpu` at desktop launch or on a separation command to reject a CPU-only retry. The flag applies to that run. It requires the accelerator provider to initialize successfully. ONNX Runtime can still run individual operations on CPU, and provider selection alone does not measure GPU utilization. The console logs the backend and retries. Existing mixes skip inference entirely.

```sh
./Karaokous --separate "/music/Artist/Track.txt" --roformer --require-gpu
```

To bring your own trusted ONNX Runtime and adjacent providers, set `ORT_DYLIB_PATH` to the library file. This bypasses runtime downloads and verification. The model weights are still checked. The worker takes uncompressed stereo floating-point PCM and writes the same frame count, so allow about 40 MiB of temporary space per minute of audio.

## Themes and profiles

Put a `menu.ogg` in your theme folder to override the main menu music. Home and Configure share the same player. Switching themes keeps the track running when both resolve to the same file. The default theme supplies the music when a theme omits it.

The default profile is the platform application data directory under `Karaokous`, usually `~/.config/Karaokous` on Linux. Override it with `KARAOKOUS_HOME`. Karaokous starts with a fresh profile and leaves Performous and the earlier C# player’s `Karaoke` profile untouched. A saved `Port` in `settings.json` overrides the default. Remove that field to return to port 8000.

Back up `settings.json` for preferences, `songs.json` for favorites, play counts, autoplay exclusions and timing corrections, and `queue.json` for pending requests. Older profiles migrate automatically on save. The player writes `songs.json` before removing those fields from `settings.json`.

The player can rebuild `catalog.json` and `loudness.json`. Unchanged scans leave the catalog file alone. After a repository update, [CatalogScan](Karaokous/Library/CatalogScan.cs) reads the new metadata and reuses a chart’s voice count if the subtitle text has the same hash. A forced scan parses the lyrics again.

Library analysis appends batches of 100 changed recordings to `loudness.jsonl`, then merges them into `loudness.json` when the analysis ends. With normalization enabled, [MediaDownloads](Karaokous/App/MediaDownloads.cs) checks the recording’s timestamp and saves any new loudness reading before signaling that a remote song is ready. After an interruption, the next run recovers complete batches. Only completed scans remove recordings that are no longer in the library.

Create `themes/MyTheme` inside the profile, then copy over just the SVGs, fonts, backgrounds or `www` files you want to change. Missing files fall back to the installed theme and then the default assets. For example, copy `data/themes/default/sing_lyricshighlight.svg`, change the text fill and run with `--theme MyTheme`. Text uses the first styled SVG text element. Preserve its inline font, fill, stroke and opacity attributes. Custom artwork should specify intrinsic dimensions. `KARAOKOUS_DATA` selects another installed data directory.

The home and configuration menus cycle the hue of `intro_bg.svg` every 20 seconds. They draw the logo, singer and text separately so their colors stay fixed. The category menu uses `intro_configure.svg`. Paths and Audio Devices share `audiodevices_bg.svg`. A profile SVG takes precedence over packaged artwork. The player renders SVGs with the active theme fonts and reuses the images in memory. Restart the player to pick up edits.

The dark-green logo uses editable SVG text and the bundled NewRocker face. To use your own logo, add a `logo.svg` to your profile’s theme folder. The bundled designs use a 360 × 85 canvas.

## Create a release

Run `dotnet publish` from the repository root for this computer. The self-contained ReadyToRun application goes into `Karaokous/bin/Release/net11.0/<rid>/publish/`. Distribute the whole folder.

To target another platform, choose `win-x64`, `linux-x64`, `osx-arm64` or `osx-x64`. Use a separate output directory for each platform.

```sh
dotnet publish Karaokous -r win-x64 -o artifacts/win-x64/Karaokous
```

Run the [Desktop workflow](.github/workflows/desktop.yml) manually with **tag** empty to build all installers and portable archives without creating a release. These test downloads omit the version from their filenames. Verify playback before release. Windows and macOS packages are unsigned and the Mac packages are not notarized.

The [packaging scripts](packaging) use the self-contained output in `artifacts/Karaokous`. The workflow supplies `APP_VERSION` and the output filename stem in `PACKAGE`. Each platform tests the result before uploading it.

- Windows runs Inno Setup 6, installs the player in a temporary directory, launches it with `--help` and uninstalls it.
- macOS uses Swift and the system icon and disk image tools, mounts the DMG and launches a copy of the app.
- Linux extracts the DEB and RPM, runs their launchers and tests the AppImage without FUSE. One DEB serves both Ubuntu 24.04 and Debian 13. The AppImage runtime download is pinned by version and SHA-256.

1. Update `VersionPrefix` in [Karaokous.csproj](Karaokous/Karaokous.csproj) and the [download table](README.md#start-singing).
2. Commit and push the changes to `main`. Tag that commit with the version number, such as `1.0.0` or `1.0.0-rc1`, and push the tag. A tag push publishes automatically. Release candidates are marked as prereleases.
3. Check the [workflow run](https://github.com/OliBomby/Karaokous/actions/workflows/desktop.yml). Each platform builds, tests and launches the player with `--help`. The publisher checks all ten packages, uploads them and `SHA256SUMS` to a draft, then verifies GitHub’s file hashes and the tag before publishing.
4. Edit the generated notes on GitHub as needed. The workflow lists up to 100 recent commit subjects since the previous stable tag and links to the full comparison. Release candidates use the same stable base. For the first release it uses the tag's commit history.

To retry an existing tag, run Desktop manually with **tag** set. Manual runs leave the release as a draft by default. The publisher stops if a release or draft already exists. If an upload failed, inspect the draft and remove it only if incomplete before retrying.
