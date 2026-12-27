# Karaoke

A dedicated C# karaoke player for .NET 11. It opens Performous song folders, renders timed lyrics with the original SVG themes and lets guests queue songs from their phones. Asian highlighting is the default. There is no microphone input, scoring, practice mode or instrument gameplay.

![The default karaoke screen during the silent acceptance chart](docs/new-stage.png)

## Start singing

The tested platform is Linux x64. On Ubuntu or Debian, install the media and rendering dependencies.

```sh
sudo apt install ffmpeg libpango-1.0-0 libpangocairo-1.0-0 libcairo2 \
  libfontconfig1 librsvg2-2 libgdk-pixbuf-2.0-0 libglib2.0-0t64
```

Use a recent distribution with librsvg 2.52 or later. Some older releases name the last package `libglib2.0-0`. Install system fonts for the languages in your library. FFmpeg and ffprobe must be on PATH or next to the executable.

For the Linux archive, extract the directory and run the executable inside. It includes SDL, the .NET runtime and the ASP.NET Core runtime.

```sh
tar -xzf Karaoke-linux-x64.tar.gz
./Karaoke/Karaoke --browser "$HOME/Songs"
```

The smaller `Karaoke-linux-x64-slim.tar.gz` uses installed .NET 11 and ASP.NET Core 11 runtimes. Extract it instead if you already have both.

For a source checkout, install the .NET 11 SDK and run from the repository root.

```sh
dotnet restore --locked-mode
dotnet run -c Release --project src -- --browser "$HOME/Songs"
```

The desktop remembers the last folders you supplied. You can also drop a folder on the window or open **Configure → Song folders**. Use **Perform** to browse. Type to search, use the arrows to select a song and press **Enter**. A duet or group song offers all voices together or one part. The default selection starts after five seconds.

The library accepts UltraStar text charts, SingStar melody XML and a Frets on Fire `song.ini` paired with a MIDI file containing vocals. Keep the chart and its media together. A chart supplies the words and timing. A recording alone has no timed lyrics. No songs are bundled.

To try the stage without a song library, make an 18-second silent fixture in a new directory.

```sh
tests/fixture.sh /tmp/karaoke-demo
KARAOKE_HOME=$(mktemp -d) dotnet run -c Release --project src -- --play /tmp/karaoke-demo/song.txt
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
| Browser | Enter, Insert | Play or append when a queue exists, always enqueue |
| Browser | ↑ to Playlist, Enter | Open the queue or start one with the selected song |
| Browser | Ctrl+R, F4 | Rescan, toggle jukebox. In jukebox use ↑ / ↓ to seek |
| Playlist | Enter, Delete, Ctrl+↑ / ↓, Ctrl+S | Play, remove, move or shuffle |
| Performance | Esc | Pause menu with resume, restart, skip and quit. During the opening second it returns directly |
| Performance | Enter | Skip an instrumental break or finish after the last line |
| Performance | Ctrl+← / →, Ctrl+Home | Seek by section or five seconds, go to the start |
| Performance | Ctrl+R, Ctrl+Shift+R | Reload and restart, reload in place |
| Performance | Ctrl+F5 / F6, Ctrl+F7 | Move lyrics by −10 / +10 ms or reset. Add Shift for 100 ms steps |
| Performance | Ctrl+, / Ctrl+. | Adjust audio to video delay |
| Performance | Ctrl+K, Ctrl+H, Ctrl+L | Center lyrics, switch Asian or Western highlighting, toggle shadow |
| Performance | Ctrl+A | Toggle the camera background |
| Performance | Ctrl+S, Ctrl+V, Ctrl+C | Guide tone, vocal stem mute, stereo center suppression |
| Performance | Ctrl+B | Cycle synchronized mixes |
| Browser or performance | Ctrl+Shift+B | Create or check an off-vocal mix |
| Configure | ← / →, Ctrl+S, Esc | Change, save, return |

**Configure** includes wrapping, previews, playback device, normalization, four video bar styles, display, fullscreen, playlist timing, autoplay, phone access and separation model. The player remembers per-chart timing in the profile. **Write ReplayGain tags to audio files** is off by default. Enabling it allows the background analyzer to replace untagged audio files with tagged copies.

## Guest requests

The default desktop server listens at [localhost on port 8000](http://127.0.0.1:8000). If that port is in use the desktop tries 8001. Set **Phone access** to **Local network** to display a QR code. Guests enter a name, search, add songs and manage the queue. Anyone who can reach the server can change the queue. Use a trusted network.

```sh
./Karaoke --lan --port 8000 "$HOME/Songs"
./Karaoke --local --url https://karaoke.example.org "$HOME/Songs"
./Karaoke --server-only --port 8000 "$HOME/Songs"
```

The event URL changes the QR code and displayed address only. The operator provides any reverse proxy. Use `--port 0` to disable the desktop server. Server-only mode runs a separate headless queue and uses an ephemeral port for zero. Use different profiles for simultaneous instances.

Guests who have had no turn come first. The remaining order accounts for actual singing time and the next song's length. Each name has one place in the decision. A tilde marks a flexible start time. The default confirmation window is eight minutes. Set it to zero for a flexible queue or 61 to confirm everything. Host additions follow the last confirmed entry. Moving an entry manually can override a confirmation. A timeout of zero waits for the host.

## Media and off-vocal mixes

Place a full alternate mix ending in `off-vocal`, `instrumental`, `no-vocals` or `karaoke` next to the audio. The player accepts durations within two seconds of the original. Stereo center suppression also affects centered instruments. For a separate vocal stem use Ctrl+V.

```sh
./Karaoke --separate "/music/Artist/Track.txt" --mdx
./Karaoke --separate "/music/Artist/Track.txt" --roformer
```

A matching mix is reused. Otherwise the first run downloads ONNX Runtime and the chosen model, verifies the pinned SHA-256 digests and caches them under `models/`. Audio stays local. The MDX-Net HQ 3 model is about 67 MB. BS-RoFormer EP317 is about 645 MB and needs several GB of RAM. Both run on CPU. The output is a sibling `.off-vocal.ogg`. UltraStar also gets an `.off-vocal.txt` edition. Existing files are preserved. See [model sources and credits](NOTICE.md).

To choose the camera pass `--camera /dev/video0` on Linux, a DirectShow device name on Windows or an AVFoundation video index on macOS. The camera path requests video only.

## Themes and profiles

The default profile is the platform application data directory under `Karaoke`, usually `~/.config/Karaoke` on Linux. Override it with `KARAOKE_HOME`. Settings, library cache, loudness, queue, favorites, play counts and timing corrections are JSON. The original Performous profile is separate.

Create `themes/MyTheme` inside the profile, then copy over just the SVGs, fonts, backgrounds or `www` files you want to change. Missing files fall back to the installed theme and then the default assets. For example, copy `data/themes/default/sing_lyricshighlight.svg`, change the text fill and run with `--theme MyTheme`. Text uses the first styled SVG text element. Preserve its inline font, fill, stroke and opacity attributes. Custom artwork should specify intrinsic dimensions. `KARAOKE_DATA` selects another installed data directory.

![A custom highlight color using a one-file override](docs/custom.png)

## Develop and verify

- [Program.cs](src/Program.cs) starts the desktop or headless server. [App](src/App) keeps SDL input, drawing and navigation on one thread.
- [Library](src/Library) holds immutable song data and parsers. [Playlist.cs](src/Library/Playlist.cs) owns the scheduling rules shared with [the web server](src/Web/Remote.cs).
- [Playback](src/Playback) owns FFmpeg processes and the sample clock. [Graphics](src/Graphics) lays out and draws lyrics at that clock position. [Separation](src/Separation) is independent of the display.

```sh
dotnet build -c Release
SDL_AUDIODRIVER=dummy dotnet run -c Release --no-build --project tests
node --test tests/search.test.js
dotnet format whitespace Karaoke.slnx --verify-no-changes
python3 tests/desktop.py src/bin/Release/net11.0/Karaoke
tools/package.sh linux-x64
```

The desktop test runs under a private Xvfb display and requires Python with Pillow, Xvfb, xauth, setxkbmap and xdotool. It creates silent media, drives the actual player and checks state on disk and over HTTP. For the phone test, install Playwright locally, run the server with an empty temporary profile and the fixture directory, then run `node tests/phone.mjs http://127.0.0.1:8000`. Set `CHROMIUM` to use an existing Chromium executable.

For other desktop targets supply SDL2, Cairo, Pango, Fontconfig, GDK-Pixbuf and librsvg in the native library search path. Windows and macOS have library mappings but remain unverified. See [the comparison and acceptance report](COMPARISON.md) for measurements and limits.

Distributed under [GPL version 2 or later](LICENSE.md). See [credits](Authors.txt), [notices](NOTICE.md) and [asset licenses](license).
