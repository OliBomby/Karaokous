# Karaoke and Performous compared

The C# player keeps the original song screen close on the tested chart and removes the game systems outside karaoke. **The main trade-off is deployment.** The player is small when .NET 11 is already installed. Carrying the .NET and web runtimes makes its download larger than the original Ubuntu package.

## What the stage looks like

| Performous, Rust revision `64cad86d1` | Karaoke, .NET 11 |
| --- | --- |
| ![Original stage](docs/ref-stage.png) | ![New stage](docs/new-stage.png) |
| ![Original browser](docs/ref-browser.png) | ![New browser](docs/new-browser.png) |
| ![Original home](docs/ref-home.png) | ![New home](docs/new-home.png) |

The two stage images use the same 1366 × 768 display, default theme, fonts, progressive highlight, silent 18-second chart and blue-gray backing image. Both clocks show 00:04. The samples were taken at the same wall-clock offset after pressing Enter, with no registration or color correction. The actual playback positions can differ by a few frames.

| Region | Mean absolute difference per RGB channel, 0 to 255 |
| --- | ---: |
| Full stage | 0.78 |
| Lyrics and shadow, x 340–1025 and y 565–729 | 3.24 |
| Full song browser | 2.58 |
| Full home screen | 16.42 |

The plain backdrop covers most of the stage, so the lyric crop is the more informative measure. The words, active syllable and positions align closely here. Look at the outline softness, next-line opacity, bottom border, small caption and timer gradient to see differences. SDL uses a different blending path from the original renderer. The caption and masks can vary with platform fonts. The home screen uses a static tint, replaces Practice with Playlist and omits the original loading popup. The cover carousel, configuration, part chooser, playlist and pause menus are simpler. A single frame cannot establish identical animation, audio sync or typography across a library.

The [custom highlight](docs/custom.png) uses one overridden SVG and the default theme for everything else. The [mobile capture](docs/phone.png) shows an actual request in Chromium.

## Code and maintenance

| Source measure | Rust project | C# project |
| --- | ---: | ---: |
| Application source files before filtering tests | 287 | 29 |
| Physical source lines including embedded tests | 75,872 | 3,686 |
| Estimated application lines excluding tests | 58,309 | 3,686 |
| Median lines per application file after filtering | 164 | 98 |
| Largest application file after filtering | 863 | 240 |

This is about **94% fewer application lines**. The baseline counts tracked Rust in `src`, the native helpers and `build.rs`. The estimate drops files ending in `tests.rs` and blocks marked with test or conditional test attributes, using the closing brace at the same indentation. It is an approximation. The new count covers tracked `src/**/*.cs`. Both counts include blank lines and comments and exclude standalone tests, packaging tools, assets, the shared phone client and dependency sources. The raw reduction is 95.1% if Rust's embedded tests are included.

The baseline is the complete game. There is no equivalent stripped Rust build in this comparison. Removing game modes, sharing original assets, narrowing platform integrations and using existing libraries all contribute. The result says little about the relative expressiveness of Rust and C#.

The easiest changes should be to parsing, lyric timing and scheduling. A chart becomes immutable timed phrases, the stage samples one playback clock, and the phones and desktop call the same queue. FFmpeg owns codec state, DryWetMIDI owns MIDI decoding, ASP.NET Core owns HTTP, and Pango shapes the text. The hardest code remains the native graphics declarations, process cancellation, synchronization, FFT layouts and model formats. The desktop partial class shares state across its files. The original has much broader automated coverage, native packaging and hardware-specific optimizations. Fewer lines alone do not prove reliability or lower maintenance cost.

## Performance

Release builds were tested on the same Linux x64 host using Xvfb, software OpenGL, a warmed PulseAudio null sink, a cached one-chart library and normalization disabled. The original was rebuilt from the checkout with Cargo in release mode. Karaoke used .NET SDK 11.0.101 and its framework-dependent release build. Both used the same menu, browser and stage sequence. The C# desktop normally targets 60 frames per second.

| Median of three launches per player | Rust | C# |
| --- | ---: | ---: |
| Process start to first visible menu sample | 0.471 s | 0.433 s |
| Stage CPU, 100% equals one logical core | 431.9% | 98.9% |
| Stage resident memory, MiB | 261.0 | 327.7 |

Each run sampled an interior menu pixel every roughly 25 ms plus capture time. The startup difference is small relative to that polling interval. The playback interval began 2.35 seconds after Enter and lasted three seconds. CPU is the process tree's CPU time divided by wall time. Memory is the average of two summed RSS samples, including FFmpeg children, and may count shared pages more than once. The display and sound servers are outside both totals. C# used about 67 MiB more resident memory. Different frame pacing and rendering paths account for part of the CPU difference. These figures do not predict frame rate, hardware video decode, latency on real speakers, large-library startup or battery life.

| Linux x64 distribution | Download | Extracted |
| --- | ---: | ---: |
| Performous 2.0.0 Ubuntu 24.04 deb | 49.8 MiB | 70.4 MiB |
| Karaoke including .NET and ASP.NET Core | about 65 MiB | about 133 MiB |
| Karaoke using installed runtimes | about 18 MiB | about 27 MiB |

Sizes use the existing Ubuntu release package and local gzip archives, so packaging, compression and included features differ. Both Karaoke archives include SDL, the default and alternate themes, fonts, browser client and documentation. Both use system FFmpeg and native graphics libraries. The slim one also needs installed .NET and ASP.NET Core 11 runtimes. Songs, the SDK and optional separation downloads are excluded.

## Feature coverage

| Area | Result and differences |
| --- | --- |
| Lyrics | Asian progressive and Western highlighting, current and preview lines, wrapping, zoom, entry lift, slide, soft shadow, centering, timing corrections and multiple voices. Timing and fading are recalculated from playback time. |
| Charts and library | UltraStar, SingStar XML, and vocal MIDI with song.ini. Search, sorting, filters, favorites, play counts, cached scanning and previews. Unusual encodings, paths outside the chart directory and format extensions may need adjustments. |
| Audio | Playback devices, volume, vocal stem mute, center suppression, guide tone, synchronized alternate mixes and background ReplayGain with optional tag writing. FFmpeg's measurement and the synthesized guide can sound different. |
| Video and themes | SVG artwork and text styles, song backgrounds, four video bar modes, webcam input and monitor selection. Video uses a CPU pipeline at 30 fps up to 3840 × 2160. Blur, transitions and adaptive progress contrast are approximations. |
| Guests | Original themed phone client, search and sort, named requests, stale edit detection, move, remove, queue persistence, fair scheduling, confirmation horizon, host insertions, QR code, playlist timeout, shuffle, autoplay and jukebox. |
| Off-vocal | Both models, local inference, verified downloads, alternate reuse and sibling UltraStar chart generation. CPU execution only. No DirectML, Core ML or CUDA acceleration or adaptive low-memory retry. |
| Intentional exclusions | Microphone input, pitch detection, scores, profiles for competitive play, practice, instrument and dance gameplay. The new JSON profile starts independently of the Rust XML database. |
| Remaining differences | English desktop and default phone labels, simplified menus, no bundled menu music, no controller remapping or original platform installers. The generic SVG loader expects styled text elements and sized artwork. |

## Acceptance evidence

- The release build completed with zero warnings and errors. The test executable passed 46 checks covering chart formats, Unicode and tempo, layout, persistence, confirmation boundaries, stale requests, real HTTP calls, decoding, pause, mix transitions, seeking, off-vocal reuse, non-overwrite and tag read-back.
- Both Node search tests passed. A 390 × 844 Chromium session loaded the original client, entered a name, searched the library, requested a song, saw the named playlist entry and removed it.
- A separate SDL test used FFmpeg-generated moving video and silence. It exercised browser selection, screenshots, pause stability, timing adjustments, vocal controls, mix changes, seeking, reloads, jukebox, rescan, remote requests, cancellation and playback of a duet, then checked the saved settings and history. These checks cover state and rendered activity. They do not measure perceived audio quality.
- The default, dark-green, Performous+ Black and Colors themes all entered playback. A user theme with just one SVG changed the highlighted color to amber.
- Both actual ONNX models processed one second of synthetic pink noise with cached downloads. Each wrote a matching chart and 1.000-second, stereo 44.1 kHz Vorbis audio with ReplayGain metadata. The complete CPU commands took about 6 seconds for MDX and 44 seconds for BS-RoFormer, including model initialization and padding. RoFormer reached roughly 8 GiB of process memory. This exercises the export pipeline only. It cannot establish vocal isolation quality or extrapolate time for a song.

The tested environment had no physical audio, camera or second display. Windows and macOS, real phones on a LAN, event proxies, accelerator hardware, long live sessions and broad song collections remain unverified. For rehearsal, try your own charts and themes on the actual playback computer. Test commands and dependency notes are in the [README](README.md).
