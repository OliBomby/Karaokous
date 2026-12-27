# Contributing to Karaokous

For installation, controls and guest requests, see the [player guide](README.md).

[Build](#build-from-source) · [Find the right file](#where-to-make-a-change) · [Run tests](#run-the-tests) · [Launch options](#advanced-launch-options) · [Themes](#themes-and-profiles) · [Package a release](#create-a-release)

## Build from source

Install the .NET 11 SDK, Python 3 and [stable Rust](https://rustup.rs/) with a platform linker. On Windows use the MSVC Rust toolchain with the Visual Studio C++ Build Tools. On macOS use the Xcode command line tools. The .NET build runs Cargo with the checked-in lockfile. NuGet supplies Avalonia, the graphics packages and the SDL bindings. Run from the repository root.

```sh
dotnet restore --locked-mode
python3 tools/package.py linux-x64 --tools-only artifacts/media
export KARAOKOUS_NATIVE="$PWD/artifacts/media"
dotnet run -c Release --project src -- --browser "$HOME/Songs"
```

On macOS, substitute `osx-arm64` for Apple silicon or `osx-x64` for Intel. In Windows PowerShell, use the following commands.

```powershell
dotnet restore --locked-mode
python tools/package.py win-x64 --tools-only artifacts/media
$env:KARAOKOUS_NATIVE = "$PWD\artifacts\media"
dotnet run -c Release --project src -- --browser "$HOME\Songs"
```

Omit `--browser` to see the home screen. The player looks for FFmpeg and ffprobe beside the executable first. If you already have both programs on your PATH, you can skip the media download and leave `KARAOKOUS_NATIVE` unset.

The release archives use ReadyToRun and include pre-rendered menu artwork. A normal source build reads SVGs directly. To try the faster menu path in a local release build, run `dotnet run -c Release --project tools -- data src/bin/Release/net11.0/menu` once. The desktop can still run with an empty or missing `menu` directory.

### Try a silent chart

With Bash and FFmpeg on your PATH, create an 18-second chart in a new directory. The temporary profile keeps the demo separate from your library.

```sh
tests/fixture.sh /tmp/karaokous-demo
KARAOKOUS_HOME=$(mktemp -d) dotnet run -c Release --project src -- --play /tmp/karaokous-demo/song.txt
```

## Where to make a change

Start in [src/Screens](src/Screens). Each folder contains one screen and its helpers. For example, open [Browser](src/Screens/Browser) to work on song selection.

| File | What to change |
| --- | --- |
| [BrowserView.axaml](src/Screens/Browser/BrowserView.axaml) | Layout, controls and bindings |
| [BrowserView.axaml.cs](src/Screens/Browser/BrowserView.axaml.cs) | Avalonia behavior such as where the system displays text composition |
| [BrowserViewModel.cs](src/Screens/Browser/BrowserViewModel.cs) | What a click or key does and which values the view displays |
| [SongBrowser.cs](src/Screens/Browser/SongBrowser.cs) | Search, sorting, filters and the selected song |
| [BrowserPlayback.cs](src/Screens/Browser/BrowserPlayback.cs) | Preview timing and jukebox playback |
| [BrowserArtwork.cs](src/Screens/Browser/BrowserArtwork.cs) and [BrowserAnimation.cs](src/Screens/Browser/BrowserAnimation.cs) | Cover selection, background artwork and motion |

For a small first change, open [HomeViewModel.cs](src/Screens/Home/HomeViewModel.cs) and find `"Start performing!"`. That row defines the hint, artwork and action for **Perform**. [HomeView.axaml](src/Screens/Home/HomeView.axaml) places the hint at the bottom of the screen.

### Other starting points

| I want to change… | Start here | Check the result |
| --- | --- | --- |
| Desktop startup and service lifetimes | [DesktopHost](src/Desktop/DesktopHost.cs) and [Program](src/Program.cs) | Start with `--browser`, `--play` and `--server-only` |
| Window, fullscreen or keyboard events | [MainWindow](src/Desktop/MainWindow.axaml.cs) | [Desktop test](tests/desktop.py) |
| The view for each screen | [MainWindow.axaml](src/Desktop/MainWindow.axaml) and [screen folders](src/Screens) | [Headless captures](tests/MenuFrames.cs) |
| Which screen opens next | [Navigation](src/Desktop/Navigation.cs) | [Desktop test](tests/desktop.py) |
| Settings layout and navigation | [SettingsView](src/Screens/Settings/SettingsView.axaml), [SettingsViewModel](src/Screens/Settings/SettingsViewModel.cs) and [ConfigurationMenu](src/Screens/Settings/ConfigurationMenu.cs) | [Menu frames](tests/MenuFrames.cs) and [desktop test](tests/desktop.py) |
| The audio device list or folder picker | [AudioDevices](src/Screens/Settings/AudioDevices) and [FolderPicker](src/Screens/Settings/FolderPicker) | `CheckFolderPicker` and the desktop test |
| A setting or its default | [SettingsOptions](src/Screens/Settings/SettingsOptions.cs) and [Settings](src/App/Settings.cs) | Change it, save, reopen the player |
| Playlist rows and actions | [PlaylistViewModel](src/Screens/Playlist/PlaylistViewModel.cs) and [PlaylistPopup](src/Screens/Playlist/PlaylistPopup.cs) | `CheckPlaylistActions` and the desktop test |
| Guest address and QR code | [NoticeView](src/Screens/Home/NoticeView.axaml) and [NoticeViewModel](src/Screens/Home/NoticeViewModel.cs) | `CheckGuestAddress` and the menu screenshots |
| Home and Configure music | [MenuMusic](src/Desktop/MenuMusic.cs) | `CheckAudioMixer` and `CheckMedia` |
| Part selection and group layout | [VocalSelectionViewModel](src/Screens/VocalSelection/VocalSelectionViewModel.cs) and [VoiceGrid](src/Graphics/VoiceGrid.cs) | `CheckSongSelection` and the menu screenshots |
| Popup spacing and cover perspective | [PopupViewModel](src/Controls/PopupViewModel.cs) and [Cover](src/Controls/Cover.cs) | Menu screenshots |
| Start, restart or finish a guest turn | [PlaybackSession](src/Screens/Performance/PlaybackSession.cs) | Play counts and guest cancellation in the desktop test |
| Effects, vocals or guide tone | [AudioMixer](src/Playback/AudioMixer.cs) | `CheckAudioMixer` |
| A playback shortcut | [PerformanceViewModel](src/Screens/Performance/PerformanceViewModel.cs) | [Desktop test](tests/desktop.py) |
| Guest priority and the confirmation window | [GuestScheduler](src/Library/GuestScheduler.cs) | `CheckGuestScheduling` and `CheckQueue` |
| Phone edits and queue persistence | [Playlist](src/Library/Playlist.cs) | `CheckQueue` and `CheckWeb` |
| Web server access and restarts | [GuestServer](src/Web/GuestServer.cs) | Change access in Game while a phone is connected |
| Scan, loudness and export jobs | [BackgroundJobs](src/App/BackgroundJobs.cs) | Rescan with Ctrl+R and run the [inference checks](#inference-checks) |
| The phone API | [Remote](src/Web/Remote.cs) | `CheckWeb` and [phone test](tests/phone.mjs) |
| Cyrillic lookalikes in Latin words | [LyricText](src/Graphics/LyricText.cs) | `CheckLyricText` and `CheckGraphics` |
| UltraStar tempo changes | [TempoMap](src/Library/TempoMap.cs) and [UltraStar](src/Library/UltraStar.cs) | `CheckTempoChanges` |
| How a line breaks | [LyricLayout](src/Graphics/LyricLayout.cs) and [Wrap](src/Graphics/Wrap.cs) | `wrap` and `shrink` captures |
| How a syllable lights up | [Lyrics](src/Graphics/Lyrics.cs) | `asian`, `western` and `onset` captures |
| Glyph outlines and spacing | [TextPainter](src/Graphics/TextPainter.cs) and [Style](src/Graphics/Style.cs) | `CheckGraphics`, CJK and RTL captures |

The named checks live in [tests/Program.cs](tests/Program.cs). The [verification commands](#run-the-tests) run them against a temporary profile.

## What lives for one desktop run

[Program](src/Program.cs) reads the profile and command line before it starts the desktop. The standalone server and single-file export paths can run without a display.

[DesktopHost](src/Desktop/DesktopHost.cs) registers the long-lived objects with the .NET Generic Host. To use another service in a screen, add it to the constructor. The host resolves the desktop once, and the rest of the app uses ordinary method calls. Create short-lived objects such as a preview, song selection or pause menu where they are used.

[BackgroundJobs](src/App/BackgroundJobs.cs) runs the initial scan and restores the queue while the window opens. The hosted service and the object injected into screens are the same instance. Completed work is delivered on the display thread. On exit the host cancels analysis and export, waits for outstanding work, then disposes the screens and window before SDL shuts down.

[KaraokeApplication](src/Desktop/KaraokeApplication.cs) opens one Avalonia window, awaits startup and connects the host’s shutdown signal to the window. [Navigation](src/Desktop/Navigation.cs) chooses the current view model and handles transitions between screens. Configure owns its two pickers. Each picker lives in its own folder under [Settings](src/Screens/Settings).

[MenuPresenter](src/Desktop/MenuPresenter.cs) listens for input and changes to navigation, the library, previews and the playlist. When something changes, it immediately retires the old [button commands](src/Desktop/MenuActions.cs). It combines changes from one action into a single `RefreshView` call on the Avalonia dispatcher. Keeping the same view model lets a search keep keyboard focus as results change.

[MainWindow](src/Desktop/MainWindow.axaml.cs) handles window events, shortcuts and screenshots. There is no application-wide update loop. Avalonia bindings propagate changes to the controls. For example, [Notifications](src/Desktop/Notifications.cs) exposes the current message and starts a one-shot timer to clear it. A new message cancels the previous timer.

Each view owns its motion. [MenuBackground](src/Controls/MenuBackground.cs) uses an Avalonia animation to fade between tints. [SettingsView](src/Screens/Settings/SettingsView.axaml.cs) requests frames while the highlight moves or the options fade in. [BrowserView](src/Screens/Browser/BrowserView.axaml.cs) requests them while artwork moves or a cover pulses. Leaving a screen stops its animation.

The data templates in [MainWindow.axaml](src/Desktop/MainWindow.axaml) map view models to their AXAML views. When adding a screen, add its view model to the `Screen` union in Navigation and register its template here. The view and its code-behind share a class name. Keep the code-behind small so the same view model can handle keyboard input and button commands.

[Shared controls](src/Controls) include the [selection bar](src/Controls/ChoiceList.axaml) for Home and Configure, [covers](src/Controls/CoversView.axaml) for the browser and playlist, and the [popup panel](src/Controls/PopupView.axaml) for part selection, playlist actions and pause. Each screen supplies its own choices.

[MenuStyles](src/Desktop/MenuStyles.axaml) defines the control templates. Keep keyboard focus on the screen so typing in the browser still reaches the IME. Buttons invoke the same actions as the keyboard. Use [ThemeText](src/Controls/ThemeText.cs) for a single SVG-styled label. It shares the stage’s font shaping and outline code. Avalonia handles layout, image transforms, hit testing and compositing. [MenuTheme](src/Controls/MenuTheme.cs) caches the pictures and shaped runs.

### Playback rendering

[StageSurface](src/Controls/StageSurface.cs) sits underneath the AXAML menus. On a song, overlay, window size or DPI change, the UI thread sends the current [scene](src/Graphics/StageScene.cs) and its dimensions to [StageRenderer](src/Controls/StageRenderer.cs). This Avalonia `CompositionCustomVisualHandler` borrows the compositor’s Skia canvas for one paint pass. Print Screen uses the same drawing code inside the control tree to include the stage below the menus.

[Canvas](src/Graphics/Canvas.cs) maps theme coordinates to physical pixels. [StageImage](src/Graphics/StageImage.cs) uses SDL’s fixed-point image filter to preserve the original sampling of scaled artwork and video. It caches the result as an immutable Skia image. The compositor reuses it between video frames while drawing lyrics and progress at fractional positions. The complete window never passes through a software SDL renderer or an Avalonia bitmap during playback.

A moving layer calls `Canvas.RequestAnimationFrame()` while drawing. The renderer asks Avalonia for another frame only if a layer requested one. A paused song stops scheduling updates. A resize, a seek or the arrival of the first decoded video frame can still change its picture.

## Follow one guest request

1. [Remote](src/Web/Remote.cs) validates the phone request and calls [Playlist.Add](src/Library/Playlist.cs). Both the desktop and phone use this queue.
2. [Desktop](src/Desktop/Desktop.cs) routes input and raises `SceneChanged` when the screen, selection or preview changes. [Navigation](src/Desktop/Navigation.cs) decides which screen to show.
3. Enter plays the request selected in [PlaylistViewModel](src/Screens/Playlist/PlaylistViewModel.cs). A timeout plays the first request. [SongSelection](src/Screens/Performance/SongSelection.cs) parses the chart before the browser closes its preview. [VocalSelectionViewModel](src/Screens/VocalSelection/VocalSelectionViewModel.cs) displays the duet or group choices over the prepared [StageView](src/Graphics/StageView.cs). A guest can still cancel while the host selects parts.
4. [PlaybackSession.TryStart](src/Screens/Performance/PlaybackSession.cs) opens audio and claims the request by ID. If the guest cancelled, it closes the stage and returns to the queue. A successful start counts once. Restarting or reloading keeps the same turn.
5. [Stage](src/Graphics/Stage.cs) samples the audio clock. [LyricLayout](src/Graphics/LyricLayout.cs) measures the lines and [Lyrics](src/Graphics/Lyrics.cs) uses the time to animate them. [PerformanceViewModel](src/Screens/Performance/PerformanceViewModel.cs) handles the pause menu and shortcuts.
6. After SDL plays the last buffered sample, [AudioPlayer](src/Playback/AudioPlayer.cs) posts an end event to the UI thread. Navigation finishes the turn and opens the queue or browser. [BrowserPlayback](src/Screens/Browser/BrowserPlayback.cs) owns the preview and jukebox player. Neither changes a guest’s turn.

## Three details worth knowing before editing

**Timing.** Playlist and part-selection timeouts use one-shot dispatcher timers. Input cancels or restarts them. [AudioPlayer.Position](src/Playback/AudioPlayer.cs) measures playback from bytes sent to SDL minus bytes still buffered. The stage subtracts the video delay from audio time, then subtracts the song gap for lyrics. The clock uses seconds. The two settings use milliseconds.

**Two threads can touch the playlist.** Phone requests and desktop controls go through the same locked operations. A row number can become stale while a guest is looking at it. Pass the entry ID when moving or removing a request. Scheduling predicts future turns on a copy of the balances. Only elapsed singing time affects the permanent balance for this session.

**Keep UI state out of render callbacks.** Read controls and view models on the UI thread. Capture the selected player and visible captions when creating a scene. The compositor reads the audio clock as it paints. Call `Canvas.StopDrawing()` before replacing a decoder or releasing stage resources. It waits for the current paint to finish and makes a late callback harmless. [Video](src/Playback/Video.cs) returns each pinned frame to its decoder pool only after Skia releases the buffer.

## Run the tests

Run from the repository root after setting up the media tools. The web tests use Node.js. The Linux desktop test needs Python with Pillow, Xvfb, xauth, setxkbmap, xdotool and a system FFmpeg with test sources. Keep the system FFmpeg on your PATH and point `KARAOKOUS_NATIVE` at the player’s media tools.

```sh
dotnet build -c Release
cargo test --locked --release --manifest-path worker/Cargo.toml
dotnet run --project tools -c Release --no-build -- data tests/bin/Release/net11.0/menu
SDL_AUDIODRIVER=dummy dotnet run -c Release --no-build --project tests
node --test tests/search.test.js
dotnet format whitespace Karaokous.slnx --verify-no-changes
python3 tests/desktop.py src/bin/Release/net11.0/Karaokous
```

The desktop test creates silent media, drives keyboard and mouse controls under Xvfb and checks state on disk and over HTTP. It covers search input, an exact comparison of the paused image with Print Screen, notification expiry, and unattended playback from the first request through the next duet.

### Phone requests

Install Playwright locally. Start a server with the [silent chart](#try-a-silent-chart) and a temporary profile, then run the phone test in a second terminal.

```sh
KARAOKOUS_HOME=$(mktemp -d) dotnet run --project src -c Release --no-build -- --server-only /tmp/karaokous-demo
```

```sh
node tests/phone.mjs http://127.0.0.1:8000
```

Set `CHROMIUM` to use an existing Chromium executable.

### Desktop benchmark

[desktop_benchmark.py](tests/desktop_benchmark.py) compares two Linux builds on the same display. Give each executable its own build directory. Use identical build flags, menu artwork and native tools. Install `python-xlib` alongside the desktop test dependencies. The script starts a local server on port 33821 and creates a fresh CSV file.

```sh
LIBGL_ALWAYS_SOFTWARE=1 xvfb-run -a -s "-screen 0 1366x768x24 -noreset" \
  python3 tests/desktop_benchmark.py /path/to/before/Karaokous /path/to/after/Karaokous desktop.csv
```

The script generates silent audio and a 30 fps test video. It runs one warmup per build, then five pairs in alternating order. Each launch uses a new profile and records the time to the first visible menu. The five rows for that launch repeat the same startup time. Compare medians within each scene. Avoid running other tests while measuring.

The window counter records full-width X11 damage events. A separate marker in the video changes once per source frame. Two solid bands in the video isolate the progress bar and the lyric area. The benchmark counts changes in each region and reports the 95th percentile of the gaps between them. The lyric area includes the shadow and can stay still between notes. These are observed pixel changes on the virtual display. They cannot measure the refresh rate of a physical monitor.

### Library benchmark

After the Release build above, use a temporary directory on a volume that supports hard links. The generator creates 100,000 folders with a chart and a link to silent audio in each. It refuses to overwrite an existing directory. Allow space for 200,000 files plus the scan cache. Use `--count 10000` for a smaller run.

```sh
work=$(mktemp -d)
python3 tests/library_fixture.py "$work/songs"
dotnet run -c Release --no-build --project tests -- --benchmark "$work/songs/set00" > "$work/10k.csv"
dotnet run -c Release --no-build --project tests -- --benchmark "$work/songs" > "$work/100k.csv"
```

The checks use an isolated profile, time full and cached scans, and compare the number of matches in the browser and the local web API. The CSV records each measured run in milliseconds. Delete the temporary directory when you finish. See [large library results](COMPARISON.md#large-libraries) for the separate desktop and mobile browser measurements.

### Visual regression checks

The tests draw the stage onto an offscreen Skia canvas using a silent audio fixture. They cover 4:3 and widescreen layouts, a custom highlight, all four installed themes, Latin and non-Latin text, duets and four separate lyric panels. [Frames](tests/Frames.cs) supplies fixed playback times. [MenuFrames](tests/MenuFrames.cs) opens the actual AXAML window on Avalonia.Headless, routes key events, flushes pending bindings and renders the window to a bitmap before animations advance. It also renders pause and guest overlays with fixed clocks and addresses.

There are 135 fixed rendering samples and 176 menu and webserver notice screenshots. The menu set covers the browser playlist popup, duet and group selectors, and all five pause actions. Each theme has a fixed playlist background for these checks. The notice tests draw a sample address without opening a network listener.

```sh
dotnet run --project tests -c Release --no-build -- --frames artifacts/frames
python3 tests/visual.py artifacts/frames

dotnet run --project tests -c Release --no-build -- --menus artifacts/menus
python3 tests/visual.py artifacts/menus --menus
```

The default check uses Linux x64 reference dimensions and SHA-256 hashes of the decoded RGB pixels. For a refactor, keep the existing hashes. Compare any changed images with the previous revision. Use `--record` only after reviewing a deliberate visual change. Linux graphics library or CPU changes may require investigation. Native Mac and Windows runs upload their captures for review.

```sh
python3 tests/visual.py artifacts/frames --reference artifacts/before
python3 tests/visual.py artifacts/frames --record
```

For live comparisons add menus to both folders with the same single-song fixture. Run `python3 tests/desktop.py src/bin/Release/net11.0/Karaokous --menus /tmp/karaokous-demo artifacts/frames` on Linux. Live frames have real clocks. The reference comparison reports their mean absolute RGB differences and the exact check excludes them.

### Inference checks

The optional end-to-end inference check downloads the models into the selected profile and uses a fresh noise fixture per model. The first run includes downloads. Repeat with a warm cache for timings. A hardware run should also be checked with the target machine's GPU tools.

```sh
python3 tests/separation.py ./Karaokous
python3 tests/separation.py ./Karaokous --require-gpu --seconds 60
```

For the lower-level tensor checks, set `KARAOKOUS_TEST_MODELS` to the profile's `models` directory. For CUDA set `ORT_DYLIB_PATH` to its `cuda/libonnxruntime.so`. Use the following from the source root. The second command needs accelerator hardware and runs the provider directly.

```sh
cargo test --manifest-path worker/Cargo.toml --release --locked -- --include-ignored --skip gpu_ --skip fused_directml --test-threads=1
cargo test --manifest-path worker/Cargo.toml --release --locked gpu_ -- --ignored --nocapture --test-threads=1
```

## Advanced launch options

Run the following examples from the extracted player folder. On Windows, use `.\Karaokous.exe` in PowerShell. Use `--help` for the full option list. Display numbers start at zero on the command line.

```sh
./Karaokous --browser "$HOME/Songs"
./Karaokous --play "/music/Artist/Track.txt" --fullscreen --monitor 0
```

### Guest server

By default the desktop listens on [port 8000](http://127.0.0.1:8000) on this computer and tries 8001 if the default port is busy. Use `--lan` only on a trusted network. Anyone who can reach the guest page can edit the queue.

```sh
./Karaokous --lan --port 8000 "$HOME/Songs"
./Karaokous --local --url https://karaokous.example.org "$HOME/Songs"
./Karaokous --server-only --port 8000 "$HOME/Songs"
```

The event URL changes the QR code and displayed address only. The operator provides any reverse proxy. Use `--port 0` to disable the desktop server. Server-only mode runs a separate headless queue and uses an ephemeral port for zero. Use different profiles for simultaneous instances.

### Off-vocal mixes

Karaokous recognizes alternate recordings with names ending in `off-vocal`, `offvocal`, `instrumental`, `no-vocals` or `karaoke`. Their duration must be within two seconds of the original.

```sh
./Karaokous --separate "/music/Artist/Track.txt" --mdx
./Karaokous --separate "/music/Artist/Track.txt" --roformer
```

A matching mix is reused. Otherwise the first run downloads ONNX Runtime and the chosen model, verifies the pinned SHA-256 digests and caches them under `models/`. Audio stays local. The MDX-Net HQ 3 model is about 67 MB. BS-RoFormer EP317 is about 645 MB and needs several GB of RAM. The output is a sibling `.off-vocal.ogg`. UltraStar also gets an `.off-vocal.txt` edition. Existing files are preserved. See [model sources and credits](NOTICE.md).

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

The default profile is the platform application data directory under `Karaokous`, usually `~/.config/Karaokous` on Linux. Override it with `KARAOKOUS_HOME`. Settings, library cache, loudness, queue, favorites, play counts and timing corrections are JSON. Karaokous starts with a fresh profile and leaves Performous and the earlier C# player’s `Karaoke` profile untouched. A saved `Port` in `settings.json` overrides the default. Remove that field to return to port 8000.

Create `themes/MyTheme` inside the profile, then copy over just the SVGs, fonts, backgrounds or `www` files you want to change. Missing files fall back to the installed theme and then the default assets. For example, copy `data/themes/default/sing_lyricshighlight.svg`, change the text fill and run with `--theme MyTheme`. Text uses the first styled SVG text element. Preserve its inline font, fill, stroke and opacity attributes. Custom artwork should specify intrinsic dimensions. `KARAOKOUS_DATA` selects another installed data directory.

The home and configuration menus cycle the hue of `intro_bg.svg` every 20 seconds. They draw the logo, singer and text separately so their colors stay fixed. The category menu uses `intro_configure.svg`. Paths and Audio Devices share `audiodevices_bg.svg`. A profile SVG takes precedence over packaged artwork. Editing an installed menu SVG changes its content hash, so the player renders the edited SVG on the next launch. A profile font directory also disables the menu cache for that theme.

![A custom highlight color using a one-file override](docs/custom.png)

### Regenerating the logos

The finished logos are checked in. Normal builds need no extra fonts. To regenerate the outlined logos and the two phone header images, supply local copies of Georgia Bold Italic and Arciform Regular.

```sh
dotnet run --project tools -c Release -- --wordmarks data /path/to/Georgiaz.TTF /path/to/Arciform.otf
```

The dark-green logo uses editable SVG text and the bundled NewRocker face. To use your own logo, add a `logo.svg` to your profile’s theme folder. The bundled designs use a 360 × 85 canvas.

## Create a release

Run `python3 tools/package.py linux-x64` for a native Linux build. The same script accepts `win-x64`, `osx-arm64` and `osx-x64`. It publishes self-contained ReadyToRun binaries, renders the bundled menu art on the build host, verifies the two pinned media binaries and creates the archive in `artifacts/`. For a cross-build supply `--worker PATH` to the release worker compiled for that target. To package offline with restored dependencies, set `KARAOKOUS_TOOL_CACHE` to a directory containing the original release assets, such as `ffmpeg-linux-x64` and `ffprobe-linux-x64`. Cached files are verified too.

See [the comparison and acceptance report](COMPARISON.md) for measurements and limits.

The archives include the .NET 11 runtime, ASP.NET Core, Avalonia, SDL2, Skia, HarfBuzz, theme fonts, FFmpeg, ffprobe, the phone client and the Rust inference worker. Linux x64 needs a glibc desktop. The Windows and macOS builds were cross-published and inspected on Linux. Verify playback on native machines before release. The packages are unsigned and the macOS packages are not notarized.
