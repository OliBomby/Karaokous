# Karaokous

A dedicated C# karaoke player for .NET 11. It opens Performous song folders, renders timed lyrics with the bundled Performous SVG themes and lets guests queue songs from their phones. Asian highlighting is the default. The app has no webcam capture, microphone input, scoring, practice mode or instrument gameplay. The C# desktop and phone server use a small native Rust process only when creating an off-vocal mix.

![The default karaoke screen during the silent acceptance chart](docs/new-stage.png)

## Start singing

Extract the entire archive and open the player inside the `Karaokous` folder. You can put this folder next to Performous. Keep the two sets of bundled libraries in their own folders. Each bundled theme displays the Karaokous name in its original lettering style.

Each build includes .NET 11, ASP.NET Core, SDL2, Skia, HarfBuzz, theme fonts, FFmpeg, ffprobe, the guest website and the inference worker. No separate .NET, Rust, Homebrew or MSYS2 installation is needed for normal playback. The computer still provides the desktop, audio and graphics drivers and standard OS libraries. [Optional AI separation](#hardware-acceleration) has additional requirements.

| Computer | Archive | How to start |
| --- | --- | --- |
| Windows x64 | `Karaokous-win-x64.zip` | Open `Karaokous.cmd` or run `.\Karaokous.exe --browser "$HOME\Songs"` in PowerShell |
| Apple Silicon | `Karaokous-osx-arm64.tar.gz` | Open `Karaokous.command` or run `./Karaokous --browser "$HOME/Songs"` |
| Intel Mac | `Karaokous-osx-x64.tar.gz` | Same commands as Apple Silicon |
| Linux x64 | `Karaokous-linux-x64.tar.gz` | Run `./Karaokous --browser "$HOME/Songs"` on a glibc desktop |

Linux x64 passed local acceptance tests. The Windows and macOS binaries were cross-published and inspected on Linux. Native runs on those systems are still needed. The releases have no publisher signature or notarization, so Gatekeeper or SmartScreen may prompt. On Windows, optional ONNX Runtime inference can require the [Microsoft Visual C++ x64 Redistributable](https://aka.ms/vs/17/release/vc_redist.x64.exe).

### Build from source

Install the .NET 11 SDK, Python 3 and [stable Rust](https://rustup.rs/) with a platform linker. On Windows use the MSVC Rust toolchain with the Visual Studio C++ Build Tools. On macOS use the Xcode command line tools. The .NET build runs Cargo with the checked-in lockfile. NuGet supplies the graphics packages and the SDL bindings. Run from the repository root.

```sh
dotnet restore --locked-mode
python3 tools/package.py linux-x64 --tools-only artifacts/media
export KARAOKOUS_NATIVE="$PWD/artifacts/media"
export PATH="$KARAOKOUS_NATIVE:$PATH"
dotnet run -c Release --project src -- --browser "$HOME/Songs"
```

Select the target from the archive table, for example `osx-arm64` on Apple Silicon. In PowerShell use `python tools/package.py win-x64 --tools-only artifacts/media` and `$env:KARAOKOUS_NATIVE = "$PWD\artifacts\media"`. Source builds can also use existing FFmpeg and ffprobe executables on PATH. The player searches its own directory first.

The release archives use ReadyToRun and include pre-rendered menu artwork. A normal source build reads SVGs directly. To try the faster menu path in a local release build, run `dotnet run -c Release --project tools -- data src/bin/Release/net11.0/menu` once. The desktop can still run with an empty or missing `menu` directory.

### Open a library

The desktop remembers the last folders you supplied. You can also drop a folder on the window or open **Configure → Paths**. Use **Perform** to browse. Type to search, use the arrows to select a song and press **Enter**. A duet or group song offers all voices together or one part. The default selection starts after five seconds.

The library accepts UltraStar text charts, SingStar melody XML and a Frets on Fire `song.ini` paired with a MIDI file containing vocals. Keep the chart and its media together. A chart supplies the words and timing. A recording alone has no timed lyrics. No songs are bundled.

To try the stage without a song library, make an 18-second silent fixture in a new directory.

```sh
tests/fixture.sh /tmp/karaokous-demo
KARAOKOUS_HOME=$(mktemp -d) dotnet run -c Release --project src -- --play /tmp/karaokous-demo/song.txt
```

## Controls

Use Command for Ctrl on macOS. The selected display is zero-based on the command line.

| Where | Keys | Action |
| --- | --- | --- |
| Everywhere | F11 or Alt+Enter | Toggle fullscreen |
| Everywhere | Print Screen or Ctrl+F12 | Save a PNG to the profile |
| Playback | Pause or Ctrl+P | Freeze or resume playback |
| Outside playlist | Ctrl+↑ / ↓ | Adjust volume |
| Browser | Type, Backspace, Esc | Search, delete a character, clear search or filter, go back |
| Browser | ↑ / ↓ and ← / → | Choose a row and change its selection |
| Browser | Home / End, Page Up / Down | Jump to an end or move ten songs |
| Browser | Tab, F5, Ctrl+F | Change sort, change filter, toggle favorite |
| Browser | Ctrl+B | Mark a song broken or clear the flag |
| Browser | Enter, Insert | Play or append when a queue exists, always enqueue |
| Browser | ↑ to Playlist, Enter | Open the queue or start one with the selected song |
| Browser | Ctrl+R, F4 | Rescan, toggle jukebox. In jukebox use ↑ / ↓ to seek |
| Playlist | Enter, Delete, Ctrl+↑ / ↓, Ctrl+S | Play, remove, move or shuffle |
| Performance | Esc | Open the pause menu. During the opening second it returns directly |
| Pause menu | ↑ / ↓, Enter | Resume, restart, abort to flag a broken song or quit to the browser. Skip is available with queued songs or autoplay |
| Performance | Enter | Skip an instrumental break or finish after the last line |
| Performance | Ctrl+← / →, Ctrl+Home | Seek by section or five seconds, go to the start |
| Performance | Ctrl+R, Ctrl+Shift+R | Reload and restart, reload in place |
| Performance | Ctrl+F5 / F6, Ctrl+F7 | Move lyrics by −10 / +10 ms or reset. Add Shift for 100 ms steps |
| Performance | Ctrl+, / Ctrl+. | Adjust audio to video delay |
| Performance | Ctrl+K, Ctrl+H, Ctrl+L | Center lyrics, switch Asian or Western highlighting, toggle shadow |
| Performance | Ctrl+S, Ctrl+V, Ctrl+C | Guide tone, vocal stem mute, stereo center suppression |
| Performance | Ctrl+B | Cycle synchronized mixes |
| Browser or performance | Ctrl+Shift+B | Create or check an off-vocal mix |
| Configure | ↑ / ↓, Enter, Esc | Select, open a section, save and go back one level |
| Game, Graphic, Audio | ← / →, Ctrl+S, Ctrl+R | Change a value, save, reset the selected option |

Autoplay picks from the current search and filter, skipping songs marked broken. When no eligible songs remain, it returns to the browser. You can still select a flagged song yourself or play an explicit request.

## Settings

| Configure | Game |
| --- | --- |
| ![Five settings sections](docs/configure.png) | ![The selected value below the option](docs/game.png) |

- **Game** controls lyric placement, highlighting, wrapping, shadow, autoplay, theme, playlist timing and web access.
- **Graphic** controls fullscreen, display, background video and video bars.
- **Audio Devices** lists playback outputs. Use the arrows to move the speaker. Enter saves the choice for the next playback, Esc cancels and Ctrl+R selects the system default.
- **Audio** controls previews, vocal removal, normalization and ReplayGain tags. **Write ReplayGain tags to files** is off by default. Enabling it allows the background analyzer to replace untagged audio files with tagged copies.
- **Paths** opens the folder browser. Press Enter to open a folder, show hidden folders or add or remove the current folder. Backspace goes up one level. Esc saves and rescans the library.

## Guest requests

The default desktop server listens at [localhost on port 8000](http://127.0.0.1:8000). If that port is in use the desktop tries 8001. Set **Configure → Game → Webserver access** to **Local network** to display a QR code. Guests enter a name, search, add songs and manage the queue. Anyone who can reach the server can change the queue. Use a trusted network.

```sh
./Karaokous --lan --port 8000 "$HOME/Songs"
./Karaokous --local --url https://karaokous.example.org "$HOME/Songs"
./Karaokous --server-only --port 8000 "$HOME/Songs"
```

The event URL changes the QR code and displayed address only. The operator provides any reverse proxy. Use `--port 0` to disable the desktop server. Server-only mode runs a separate headless queue and uses an ephemeral port for zero. Use different profiles for simultaneous instances.

Guests who have had no turn come first. The remaining order accounts for actual singing time and the next song's length. Each name has one place in the decision. A tilde marks a flexible start time. The default confirmation window is eight minutes. Set it to zero for a flexible queue or 61 to confirm everything. Host additions follow the last confirmed entry. Moving an entry manually can override a confirmation. A timeout of zero waits for the host.

## Media and off-vocal mixes

Place a full alternate mix ending in `off-vocal`, `instrumental`, `no-vocals` or `karaoke` next to the audio. The player accepts durations within two seconds of the original. Stereo center suppression also affects centered instruments. For a separate vocal stem use Ctrl+V.

```sh
./Karaokous --separate "/music/Artist/Track.txt" --mdx
./Karaokous --separate "/music/Artist/Track.txt" --roformer
```

A matching mix is reused. Otherwise the first run downloads ONNX Runtime and the chosen model, verifies the pinned SHA-256 digests and caches them under `models/`. Audio stays local. The MDX-Net HQ 3 model is about 67 MB. BS-RoFormer EP317 is about 645 MB and needs several GB of RAM. The output is a sibling `.off-vocal.ogg`. UltraStar also gets an `.off-vocal.txt` edition. Existing files are preserved. See [model sources and credits](NOTICE.md).


### Hardware acceleration

Windows uses [DirectML](https://onnxruntime.ai/docs/execution-providers/DirectML-ExecutionProvider.html). On capable adapters BS-RoFormer starts with the original mixed-precision fused graph and validates its mask against the CPU reference. It retries with other layouts if needed. macOS uses [Core ML](https://onnxruntime.ai/docs/execution-providers/CoreML-ExecutionProvider.html). Apple decides which units run supported operations. Linux x64 selects the pinned CUDA runtime on systems with an NVIDIA device or WSL GPU device. The [CUDA provider](https://onnxruntime.ai/docs/execution-providers/CUDA-ExecutionProvider.html) needs compatible NVIDIA drivers, CUDA 12.8 libraries and cuDNN 9 on the loader path. The CUDA archive adds about 196 MiB to the first download.

By default, if acceleration fails, the worker can retry with the parallel and then ordinary CPU implementation. Use `--require-gpu` at desktop launch or on a separation command to reject a CPU-only retry. The flag applies to that run. It requires the accelerator provider to initialize successfully. ONNX Runtime can still run individual operations on CPU, and provider selection alone does not measure GPU utilization. The console logs the backend and retries. Existing mixes skip inference entirely.

```sh
./Karaokous --separate "/music/Artist/Track.txt" --roformer --require-gpu
```

To bring your own trusted ONNX Runtime and adjacent providers, set `ORT_DYLIB_PATH` to the library file. This bypasses runtime downloads and verification. The model weights are still checked. The worker takes uncompressed stereo floating-point PCM and writes the same frame count, so allow about 40 MiB of temporary space per minute of audio.

## Themes and profiles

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

## Develop and verify

The [contributor guide](DEVELOPMENT.md) follows a song from selection to playback and maps common edits to source files and tests.

```sh
dotnet build -c Release
cargo test --locked --release --manifest-path worker/Cargo.toml
dotnet run --project tools -c Release --no-build -- data tests/bin/Release/net11.0/menu
SDL_AUDIODRIVER=dummy dotnet run -c Release --no-build --project tests
node --test tests/search.test.js
dotnet format whitespace Karaokous.slnx --verify-no-changes
python3 tests/desktop.py src/bin/Release/net11.0/Karaokous
```

The desktop test runs under a private Xvfb display and requires Python with Pillow, Xvfb, xauth, setxkbmap and xdotool. It creates silent media, drives the actual player and checks state on disk and over HTTP. For the phone test, install Playwright locally, run the server with an empty temporary profile and the fixture directory, then run `node tests/phone.mjs http://127.0.0.1:8000`. Set `CHROMIUM` to use an existing Chromium executable.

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

The test renderer uses SDL's software driver and a silent audio fixture. It captures the actual stage, 4:3 and widescreen layouts, a custom highlight, all four installed themes, Latin and non-Latin text, duets and four separate lyric panels. Install Pillow for the image comparisons.

There are 135 fixed rendering samples and 84 desktop menu screenshots. The menu suite sends SDL key presses on the four bundled themes, captures the first frame and checks it against the reviewed menu pixels.

```sh
dotnet run --project tests -c Release --no-build -- --frames artifacts/frames
python3 tests/visual.py artifacts/frames

dotnet run --project tests -c Release --no-build -- --menus artifacts/menus
python3 tests/visual.py artifacts/menus --menus
```

The default check uses Linux x64 reference dimensions and SHA-256 hashes of the decoded RGB pixels. When a rendering change is intentional, compare the captures before updating references. Linux graphics library or CPU changes may require investigation. Native Mac and Windows runs upload their captures for review.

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

### Create a release

Run `python3 tools/package.py linux-x64` for a native Linux build. The same script accepts `win-x64`, `osx-arm64` and `osx-x64`. It publishes self-contained ReadyToRun binaries, renders the bundled menu art on the build host, verifies the two pinned media binaries and creates the archive in `artifacts/`. For a cross-build supply `--worker PATH` to the release worker compiled for that target. To package offline with restored dependencies, set `KARAOKOUS_TOOL_CACHE` to a directory containing the original release assets, such as `ffmpeg-linux-x64` and `ffprobe-linux-x64`. Cached files are verified too.

See [the comparison and acceptance report](COMPARISON.md) for measurements and limits.

Distributed under [GPL version 2 or later](LICENSE.md). See [credits](Authors.txt), [notices](NOTICE.md) and [asset licenses](license).
