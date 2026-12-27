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
| Full stage | 0.77 |
| Lyrics and shadow, x 340–1025 and y 565–729 | 3.19 |
| Full song browser | 2.58 |
| Full home screen | 16.42 |

The plain backdrop covers most of the stage, so the lyric crop is the more informative measure. The words, active syllable and positions align closely here. Look at the outline softness, next-line opacity, bottom border, small caption and timer gradient to see differences. SDL uses a different blending path from the original renderer. The caption and masks can vary with platform fonts. The home screen uses a static tint, replaces Practice with Playlist and omits the original loading popup. The cover carousel, configuration, part chooser, playlist and pause menus are simpler. A single frame cannot establish identical animation, audio sync or typography across a library.

The [custom highlight](docs/custom.png) uses one overridden SVG and the default theme for everything else. The [mobile capture](docs/phone.png) shows an actual request in Chromium.

## Code and maintenance

| Source measure | Rust project | C# app and Rust worker |
| --- | ---: | ---: |
| Application source files before filtering tests | 287 | 38 |
| Physical source lines including embedded tests | 75,872 | 5,725 |
| Estimated application lines excluding tests | 58,309 | 5,408 |
| Median lines per application file after filtering | 164 | 135.5 |
| Largest application file after filtering | 863 | 329 |

This is about **90.7% fewer application lines**. The baseline counts tracked Rust in `src`, the native helpers and `build.rs`. The estimate drops files ending in `tests.rs` and blocks marked with test or conditional test attributes, using the closing brace at the same indentation. It is an approximation. The new count covers 3,691 C# lines under `src` and 2,034 Rust lines under `worker/src` before filtering. The same test filter applies to both projects. Both counts include blank lines and comments and exclude standalone tests, packaging tools, assets, the shared phone client and dependency sources. The raw reduction is 92.5% including embedded tests.

The baseline is the complete game. There is no equivalent stripped Rust build in this comparison. Removing game modes, sharing original assets, narrowing platform integrations and using existing libraries all contribute. The result says little about the relative expressiveness of Rust and C#.

The easiest changes should be to parsing, lyric timing and scheduling. A chart becomes immutable timed phrases, the stage samples one playback clock, and the phones and desktop call the same queue. FFmpeg owns codec state, DryWetMIDI owns MIDI decoding, ASP.NET Core owns HTTP, and Pango shapes the text. The hardest code remains the native graphics declarations, process cancellation, synchronization, FFT layouts and model formats. The desktop partial class shares state across its files. The optional inference process keeps the original hardware-specific algorithms, at the cost of a second build toolchain and temporary PCM files. The original has broader automated coverage and more mature native packaging. Fewer lines alone do not prove reliability or lower maintenance cost.

## Performance

Release builds were tested on the same Linux x64 host using Xvfb, software OpenGL, a warmed PulseAudio null sink, a cached one-chart library and normalization disabled. The original was rebuilt from the checkout with Cargo in release mode. Karaoke used .NET SDK 11.0.101 and its framework-dependent release build. Both used the same menu, browser and stage sequence. The C# desktop normally targets 60 frames per second.

| Median of three launches per player | Rust | C# |
| --- | ---: | ---: |
| Process start to first visible menu sample | 0.462 s | 0.466 s |
| Stage CPU, 100% equals one logical core | 437.8% | 97.2% |
| Stage resident memory, MiB | 245.6 | 327.3 |

Each run sampled an interior menu pixel every roughly 25 ms plus capture time. The startup difference is small relative to that polling interval. The playback interval began 2.35 seconds after Enter and lasted three seconds. CPU is the process tree's CPU time divided by wall time. Memory is the average of two summed RSS samples, including FFmpeg children, and may count shared pages more than once. The display and sound servers are outside both totals. C# used about 82 MiB more resident memory. Different frame pacing and rendering paths account for part of the CPU difference. These figures do not predict frame rate, hardware video decode, latency on real speakers, large-library startup or battery life.

| Linux x64 distribution | Download | Extracted |
| --- | ---: | ---: |
| Performous 2.0.0 Ubuntu 24.04 deb | 49.8 MiB | 70.4 MiB |
| Karaoke including .NET and ASP.NET Core | 64.7 MiB | 132.5 MiB |
| Karaoke using installed runtimes | 17.7 MiB | 26.3 MiB |

Sizes use the existing Ubuntu release package and local gzip archives, so packaging, compression and included features differ. Both Linux archives include the worker, SDL, the default and alternate themes, fonts, browser client and documentation. Both use system FFmpeg and native graphics libraries. The slim one also needs installed .NET and ASP.NET Core 11 runtimes. Songs, the SDK and optional separation downloads are excluded.

The cross-published Windows x64, macOS Apple Silicon and macOS Intel archives are approximately 17.9, 17.3 and 17.5 MiB respectively. All three are framework-dependent and require platform media and graphics libraries. The estimates exclude those prerequisites. No native Windows or Mac performance results are available.

### Inference

The worker reuses the original MDX-Net and BS-RoFormer transforms, fused graph, DirectML adapter selection and reference masks. Windows uses DirectML, macOS uses Core ML and Linux supports CUDA. On compatible Windows hardware, the mixed-precision fused path is attempted first for BS-RoFormer. It retains the original memory budget, reference validation, tiling and smaller batch retries. Automatic mode can retry on CPU. The `--require-gpu` option refuses the CPU-only retry. A provider can still delegate individual operations to the CPU.

The app starts a fresh worker per export and exchanges temporary PCM files. It does not carry the original thread-priority scheduling or adapter failure history from one job to the next. Runtime versions, accelerator support, memory pressure and driver behavior can all affect timing. GPU throughput and native platform behavior have not been measured. The test in `tests/separation.py` times each model on a fresh fixture, checks the selected provider in strict mode and verifies output media. Optional worker tests compare full tensors directly with CPU reference output.

## Feature coverage

| Area | Result and differences |
| --- | --- |
| Lyrics | Asian progressive and Western highlighting, current and preview lines, wrapping, zoom, entry lift, slide, soft shadow, centering, timing corrections and multiple voices. Timing and fading are recalculated from playback time. |
| Charts and library | UltraStar, SingStar XML, and vocal MIDI with song.ini. Search, sorting, filters, favorites, play counts, cached scanning and previews. Unusual encodings, paths outside the chart directory and format extensions may need adjustments. |
| Audio | Playback devices, volume, vocal stem mute, center suppression, guide tone, synchronized alternate mixes and background ReplayGain with optional tag writing. FFmpeg's measurement and the synthesized guide can sound different. |
| Video and themes | SVG artwork and text styles, song backgrounds, four video bar modes, and monitor selection. Video uses a CPU pipeline at 30 fps up to 3840 × 2160. Blur, transitions and adaptive progress contrast are approximations. |
| Guests | Original themed phone client, search and sort, named requests, stale edit detection, move, remove, queue persistence, fair scheduling, confirmation horizon, host insertions, QR code, playlist timeout, shuffle, autoplay and jukebox. |
| Off-vocal | Both models, local inference, verified downloads, alternate reuse and sibling UltraStar chart generation. GPU provider selection and retries are detailed above. |
| Intentional exclusions | Webcam capture, microphone input, pitch detection, scores, profiles for competitive play, practice, instrument and dance gameplay. The new JSON profile starts independently of the Rust XML database. |
| Remaining differences | English desktop and default phone labels, simplified menus, no bundled menu music, no controller remapping or original platform installers. The generic SVG loader expects styled text elements and sized artwork. |

## Acceptance evidence

- The release build completed with zero warnings and errors. The test executable passed 50 checks covering native rendering and worker startup, chart formats, Unicode and tempo, layout, persistence, confirmation boundaries, stale requests, real HTTP calls, decoding, pause, mix transitions, seeking, off-vocal reuse, non-overwrite and tag read-back.
- Both Node search tests passed. A 390 × 844 Chromium session loaded the original client, entered a name, searched the library, requested a song, saw the named playlist entry and removed it.
- A separate SDL test used FFmpeg-generated moving video and silence. It exercised browser selection, screenshots, pause stability, timing adjustments, vocal controls, mix changes, seeking, reloads, jukebox, rescan, remote requests, cancellation and playback of a duet, then checked the saved settings and history. These checks cover state and rendered activity. They do not measure perceived audio quality.
- The default, dark-green, Performous+ Black and Colors themes all entered playback. A user theme with just one SVG changed the highlighted color to amber.
- Both actual ONNX models processed one second of synthetic noise with cached downloads. Each wrote a matching chart and 1.000-second, stereo 44.1 kHz Vorbis audio with ReplayGain metadata. The complete CPU commands took 3.24 seconds for MDX and 25.04 seconds for BS-RoFormer, including model initialization and padding. This exercises the export pipeline only. It cannot establish vocal isolation quality or extrapolate time for a song.
- Five offline worker tests and five additional CPU reference tests passed, including full-output parallel comparisons and the tiled and wide layouts. The CUDA archive was downloaded and verified on a host without CUDA. A strict export failed with a missing CUDA dependency, left no mix and returned a nonzero exit code. Automatic mode retried on CPU and completed.
- The Windows and Mac builds were cross-published. Binary headers for the app, worker and SDL matched each target. The Mac cross-linker used Zig system stubs in the absence of an Xcode SDK. The repository includes native CI jobs, which have not run here. The archives have no publisher signature or notarization.

The tested environment had no physical audio output or second display. Windows and macOS, real phones on a LAN, event proxies, accelerator hardware, long live sessions and broad song collections remain unverified. For rehearsal, try your own charts and themes on the actual playback computer. Test commands and dependency notes are in the [README](README.md).
