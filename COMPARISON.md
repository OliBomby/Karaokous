# Karaokous and Performous compared

## Skia playback on Avalonia’s compositor

The progress bar changed about 60 times a second after the switch to [StageRenderer](src/Controls/StageRenderer.cs), up from 47 in the same test. The gap between visible changes in the lyric area fell from 65 ms to 42 ms at the 95th percentile. Playback used 16% less CPU. Median resident memory increased by 10.6 MiB during playback, and the menu appeared 21 ms later at startup.

| Linux x64, median of five launches | Before `e4ed3dc` | After `1ec3501` |
| --- | ---: | ---: |
| First visible menu | 900.4 ms | 921.7 ms |
| Home CPU | 129.0% | 129.3% |
| Playlist CPU | 0.0% | 0.0% |
| Song browser CPU | 110.8% | 109.4% |
| Playback CPU | 138.6% | 116.6% |
| Playback RSS | 450.5 MiB | 461.1 MiB |
| Full-width window updates per second | 46.6 | 60.4 |
| Visible progress changes per second | 46.6 | 60.39 |
| P95 gap between progress changes | 33.9 ms | 23.7 ms |
| Lyric area changes per second | 25.18 | 33.2 |
| P95 gap between lyric area changes | 65.0 ms | 41.6 ms |
| Displayed video changes per second | 29.6 | 30.2 |
| P95 gap between video changes | 61.1 ms | 52.0 ms |
| Paused CPU | 0.4% | 0.8% |
| Paused window updates per second | 0.0 | 0.0 |

The [benchmark](CONTRIBUTING.md#desktop-benchmark) ran on a 1366 × 768 Xvfb display with software graphics, .NET 11 Release, shared runtime, pre-rendered artwork and dummy audio. Both builds played the same silent chart with a 1280 × 720, 30 fps video. The [raw measurements](docs/skia-desktop.csv) exclude a warmup per build and alternate launch order for five pairs. CPU includes FFmpeg, with 100% equal to one logical core. RSS sums the process tree and can count shared pages more than once.

The instrumented video has solid backgrounds behind two sampled regions. The benchmark counts visible changes to the bar and lyric area independently of the movie. A syllable can stay still between notes. A five-second sample can include an extra video change at its boundary. These numbers describe the virtual display and this chart. The earlier desktop comparison below used a different video and sampled only the video marker and window updates.

**Visual checks.** All 135 stage frames and 176 menu captures matched the existing Linux reference hashes. The visible pause screen matched Print Screen at 960 × 540, 1280 × 960 and 1920 × 1080, and at 125% and 150% display scaling. A separate before-and-after check of the first frame under the duet selector matched exactly for 1280 × 720, 640 × 480 and 1366 × 768 video sources.

The 40 live menu captures used four themes and five screens per theme. The median absolute channel difference per image was 0.023 out of 255 with still artwork and 0.391 with a running video, using the mean over pixels within each image. These captures include animated tints and unsynchronized video. The largest difference was in the song browser, where the video counters showed frames 205 and 208.

## Event-driven desktop

A paused song keeps the last picture until something changes. This eliminated repeated full-window updates in all five paused samples. Median CPU during playback fell by 8%. Startup times varied between launches.

The software display recorded 13% fewer full-width updates during playback. That leaves fewer intermediate positions for lyrics and progress animation. The video itself stayed close to 30 fps, with a shorter median P95 gap between visible changes. Physical displays and GPU drivers can produce different frame pacing.

| Linux x64, median of five launches | Before `1a179d8` | After `ca50eb4` |
| --- | ---: | ---: |
| First visible menu | 890.2 ms | 877.9 ms |
| Home CPU | 135.1% | 132.4% |
| Playlist CPU | 0.8% | 0.0% |
| Song browser CPU | 112.1% | 110.5% |
| Playing CPU | 157.7% | 144.4% |
| Paused CPU | 94.3% | 0.8% |
| Full-width window updates/s while paused | 59.1 | 0.0 |
| Full-width window updates/s while playing | 56.4 | 49.0 |
| Video changes/s on a 30 fps source | 28.99 | 30.19 |
| P95 gap between video changes | 62.5 ms | 51.8 ms |
| Home RSS | 267.5 MiB | 268.3 MiB |
| Playback RSS | 464.3 MiB | 443.3 MiB |

The [reproduction steps](CONTRIBUTING.md#desktop-benchmark) and [raw samples](docs/event-driven-desktop.csv) cover one excluded warmup per build followed by five pairs with alternating launch order. Both builds used .NET 11 Release, shared runtime, pre-rendered menu art, software graphics, a 1366 × 768 Xvfb display and SDL dummy audio. The portable builds further down use ReadyToRun and a different test setup.

Each fresh profile had a single silent chart, a local guest server and previews off. The test samples each scene for 2.5 seconds and active playback for five seconds. CPU includes decoder processes, with 100% equal to one logical core. RSS sums resident memory across the process tree and can count shared pages more than once. The test counts full-width X11 damage events separately from changes in a marker on the 1280 × 720 video. The dummy audio clock and sampling interval can shift the observed video rate slightly.

**Visual checks.** All 135 stage and 176 menu images matched the existing Linux references pixel for pixel. The live test captured five screens per theme. With a still background, the median of the 20 mean absolute channel differences was 0.07767 on a 0–255 scale. All four live playlists matched exactly. Live captures can differ in tint, cover pulse and video position. In the Black theme, the two runs caught opposite sides of the transition from cover art to preview video. Sampling ten points on the Colors theme every 50 ms for 24 seconds showed the same 20-second cycle in both builds.

## Avalonia on main

Karaokous `d5eef2e` and the preceding AXAML build matched the same **303 fixed screenshots**. The Linux releases also matched exactly in 12 of 20 live comparisons. The eight captures of Home and Configure have a cycling background. Their largest mean absolute channel difference was 0.39 on a 0–255 scale.

| Linux x64 | Performous-rs 2.0.0 | SDL `f58b355` | AXAML `73b2b64` | Main `d5eef2e` |
| --- | ---: | ---: | ---: | ---: |
| First visible menu, ms | 283.9 | 334.6 | 456.7 | 462.6 |
| Menu CPU, % | 535.5 | 177.3 | 106.6 | 108.6 |
| Menu RSS, MiB | 275.2 | 269.9 | 267.8 | 268.2 |
| Playback CPU, % | 468.7 | 167.3 | 111.8 | 112.8 |
| Playback RSS, MiB | 369.4 | 430.8 | 473.5 | 480.4 |
| Displayed video frames/s | 29.99 | 29.99 | 29.79 | 29.59 |
| P95 gap between video frames, ms | 41.4 | 50.3 | 52.4 | 51.9 |
| Portable download, MiB | 158.78 | 139.29 | 147.78 | 147.78 |
| Physical source lines | 75,872 | 8,370 | 9,375 | 9,586 |

Performous reached the menu sooner and used less memory during playback. Karaokous used less CPU. The applications ran at their own redraw rates. CPU includes decoder processes and 100% represents one logical core. RSS sums resident memory across the process tree and may count shared pages more than once. Both CPU and frame pacing can change on a hardware display.

The [raw desktop samples](docs/avalonia-desktop.csv) include a fifth build, the initial Avalonia shell `652b9e2`. Each build had one excluded warmup, ten timed launches, five three-second menu samples and five five-second playback samples in rotating order. The table shows medians. Startup ended at the first visible menu sample. A marker on a 30 fps synthetic video measured distinct displayed frames independently of window redraws. Each playback run contributed its own 95th percentile frame gap.

The host used Ubuntu 26.04, Xvfb at 1366 × 768, software graphics and a PulseAudio null sink. Each launch used a fresh profile, a localhost guest server and one silent UltraStar chart. The .NET processor count was four. Performous ran in karaoke mode from the 2.0.0 Ubuntu release with missing libraries supplied from its matching AppImage. The portable downloads compare the AppImage with self-contained tar archives. The smaller 49.82 MiB Ubuntu package relies on system libraries.

The refactor added **211 lines** across C# and AXAML. The counts include blanks, comments and embedded tests. Karaokous includes 7,205 lines of C#, 347 of AXAML and 2,034 in the unchanged Rust worker. Performous includes Rust in `src`, the native helpers and `build.rs`. Its broader game and input features account for part of the difference. See [the desktop guide](CONTRIBUTING.md#what-lives-for-one-desktop-run) for the navigation, input and rendering boundaries.

### Library checks on main

| Songs | Rebuild | Cached scan | Desktop filter | Karaokous HTTP | Performous HTTP | Phone suggestions |
| ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| 10,000 | 1.11 s | 195.1 ms | 21.6 ms | 26.5 ms | 23.9 ms | 0.085 ms |
| 100,000 | 4.11 s | 1.36 s | 195.4 ms | 221.4 ms | 236.9 ms | 0.97 ms |

The [library samples](docs/avalonia-library.csv) use the [generated library](CONTRIBUTING.md#library-benchmark) on memory-backed storage. Scans ran three times. Searches used 11 rounds of five queries after a warmup. The same client read complete responses from each running desktop. Both returned the expected counts. Phone suggestions measure the client function in Chromium with a mobile viewport, averaging 20 lookups per sample. They exclude the initial transfer and rendering.

### Acceptance checks on the merged code

The Release build completed with zero warnings. All 130 application checks, two JavaScript tests and nine CPU-compatible worker tests passed. The headless suite also checks that idle frames keep their page, old commands stop working, and phone requests refresh a visible playlist. Live runs covered keyboard and mouse controls, queue edits, guest cancellation, playback, missing songs and a mobile Chromium session. The four guest QR captures decoded to the expected URL.

The paused stage matched its saved screenshot at 960 × 540, 1280 × 960 and 1920 × 1080. A custom theme override and live theme switching worked. Both vocal separation models exported on CPU. The three hardware-only worker tests require GPU or DirectML support and were skipped. The Windows and macOS packages were cross-published and checked on Linux. Native testing on those operating systems remains outstanding.

## Earlier SDL comparison

The remaining sections document earlier releases. Their screenshots, measurements, feature descriptions and source counts refer to the builds tested at the time.

The C# karaoke app has about **88% fewer application lines** than the full Rust game. The self-contained Linux release carries its own media tools, graphics libraries, fallback fonts and .NET runtimes. This simplifies setup and increases the download. On the Linux test host, the menu opened sooner and the software-rendered stage used less CPU. The C# player used more resident memory.

## What the stage looks like

| Performous, Rust revision `64cad86d1` | Karaokous, .NET 11 |
| --- | --- |
| ![Original stage](docs/ref-stage.png) | ![New stage](docs/new-stage.png) |
| ![Original browser](docs/ref-browser.png) | ![New browser](docs/new-browser.png) |
| ![Original home](docs/ref-home.png) | ![New home](docs/new-home.png) |

The earlier Karaokous home and browser captures show the updated wordmark at a fixed clock. The browser has since gained angled covers and a playlist popup. The original Performous captures use a live clock, so the background tint can differ.

The two stage images use the same 1366 × 768 display, default theme, fonts, progressive highlight, silent 18-second chart and blue-gray backing image. Both clocks show 00:04. The samples were taken at the same wall-clock offset after pressing Enter, with no registration or color correction. The actual playback positions can differ by a few frames.

| Default theme example | Mean absolute difference per RGB channel, 0 to 255 |
| --- | ---: |
| Full stage | 0.78 |
| Lyrics and shadow, x 340–1025 and y 565–729 | 3.35 |
| Full song browser | 5.02 |
| Full home screen | 18.76 |

### Pre-song menus

| Performous, Rust revision `64cad86d1` | Karaokous |
| --- | --- |
| ![Performous duet](docs/ref-duet.jpg) | ![Karaokous duet](docs/new-duet.jpg) |
| ![Performous group](docs/ref-group.jpg) | ![Karaokous group](docs/new-group.jpg) |

Both applications ran at 1366 × 768 with the default theme, the same silent charts and the same background. Across the original lossless screenshots, the mean absolute difference per RGB channel was **0.95 out of 255** for the duet and **1.19** for the four-part song. The previews above are scaled down. Font rasterization, mask blending and image sampling still differ.

In Karaokous, Start keeps all voices. Selecting a name starts just that singer's part. Unattended songs start after five seconds. Moving the cursor stops that timer.

### Visual regression results

The current Linux suite has 303 fixed captures. Compared with `4f9163d`, 170 existing images matched exactly. The other 81 changed in the menu text, carousel or browser captions. The suite adds 52 captures across four themes for pre-song menus, pause actions and the browser playlist popup.

The desktop refactor matched **219 of 219** fixed Linux x64 images against both the existing reference hashes and captures from `88d91cf`. All 135 rendering samples and 84 menu captures had zero changed RGB pixels. The menu suite starts the real desktop host for each capture.

The current Configure menu restores the original five sections and their backgrounds. Audio Devices is playback-only. Compared with `c44dd7b`, all 135 fixed rendering samples and the 40 menu captures outside Configure matched exactly. The four themes each have three updated captures for Configure and eight new ones for its submenus. That version had 219 captures. The timings and package sizes below describe earlier builds.

In the wordmark update, compared with `c5436a1`, only the logo area changed in the 52 navigation captures and five additional menu examples. All 130 other captures matched pixel for pixel.

The readability refactor preserved all **187 fixed Linux x64 screenshots** from the previous release, `8cefade`. The suite combines 135 renderer checks with 52 navigation checks across four themes. Both sets use exact RGB comparisons at fixed clocks.

The earlier comparison below used **179 pairs of screenshots** on Linux x64. The table gives equal weight to each frame. Zero means identical RGB pixels. The two references answer different questions.

| Reference | What was captured | Pairs | Median | Largest |
| --- | --- | ---: | ---: | ---: |
| Previous C# renderer, commit `01fceb6` | Fixed clocks, five themes and four sizes | 135 | 0.24 | 1.36 |
| Previous C# renderer | Live home, options, library and queue | 16 | 10.78 | 16.32 |
| Rust Performous | Live stage, four themes at four offsets | 16 | 0.81 | 2.34 |
| Rust Performous | Pause menu | 4 | 0.43 | 0.69 |
| Rust Performous | Song browser | 4 | 4.37 | 6.20 |
| Rust Performous | Home | 4 | 5.01 | 8.99 |

The plain backdrop covers most of the stage. In the **lyric region alone**, the median difference across the 16 live stage samples was **4.93** and the largest was **17.35**. That outlier occurred on the dark-green theme during a line transition. The two captures showed 00:08 and 00:09. The incoming line was about 16 pixels higher in C#. The live test sampled 5.35, 7.6, 10.2 and 12.7 seconds after the play key. These captures include clock and frame pacing differences. They cannot establish exact audio synchronization.

The 135 fixed frames exercise progressive and Western highlighting, lift, onset, gaps, zoom, wrapping, shrinking, shadows, centered text, two and four voices, accented and combining characters, CJK, Hebrew, Arabic, song information, clock and theme graphics. The tests use 1366 × 768 plus solo and duet layouts at 960 × 540, 1280 × 960 and 1920 × 1080. The former renderer had access to the same fallback fonts via Fontconfig. All 135 RGB images matched exactly between the packaged PNG path and the live SVG path at the same fixed clock. Both paths matched the checked-in hashes. The checked-in hashes apply to the Linux software renderer. See [visual test instructions](CONTRIBUTING.md#visual-regression-checks).

The former C# player used a static tint, which explains much of the change in live menu scores. The new background follows the Rust 20-second hue cycle. Skia rotates colors in linear light on a worker thread once a second and SDL blends between adjacent shades. The first frame displays the source art. This approximates the original shader, so captures from separate launches can have different colors. Over one full cycle, sampled pixels inside the P, e and o in “Perform” tracked the background and returned to their initial values. The white lettering and black singer stayed fixed.

Combining bold outlines before simplifying them preserves the transparent openings in letters. Separate checks cover the fill color and three openings on a contrasting solid background. Other improvements include explicit fallback fonts and the original themed pause menu. Minor differences remain in contours, opacity, masks, gradients and transitions. The home screen replaces Practice with Playlist and omits the original loading popup. The cover carousel, configuration, part chooser and playlist are simplified.

The [custom highlight](docs/custom.png) uses one overridden SVG and the default theme for everything else. The [mobile capture](docs/phone.png) shows an actual request in Chromium.

## Code and maintenance

| Source measure | Rust project | C# app and Rust worker |
| --- | ---: | ---: |
| Application source files before filtering tests | 287 | 63 |
| Physical source lines including embedded tests | 75,872 | 7,590 |
| Estimated application lines excluding tests | 58,309 | 7,273 |
| Median lines per application file after filtering | 164 | 95 |
| Largest application file after filtering | 863 | 329 |

This is about **87.5% fewer application lines**. The baseline counts tracked Rust in `src`, the native helpers and `build.rs`. The estimate drops files ending in `tests.rs` and blocks marked with test or conditional test attributes, using the closing brace at the same indentation. It is an approximation. The new count covers 5,556 C# lines under `src` and 2,034 Rust lines under `worker/src` before filtering. The same test filter applies to both projects. Both counts include blank lines and comments and exclude standalone tests, packaging tools, assets, the shared phone client and dependency sources. The raw reduction is 90.0% including embedded tests.

The baseline is the complete game. There is no equivalent stripped Rust build in this comparison. Removing game modes, sharing original assets, narrowing platform integrations and using existing libraries all contribute. The result says little about the relative expressiveness of Rust and C#.

The easiest changes should be to parsing, lyric timing and scheduling. A chart becomes immutable timed phrases, the stage samples one playback clock, and the phones and desktop call the same queue. FFmpeg owns codec state, DryWetMIDI owns MIDI decoding, ASP.NET Core owns HTTP, and RichTextKit shapes text with HarfBuzz. SkiaSharp and Svg.Skia replace the former Pango, Cairo, GdkPixbuf, Fontconfig and librsvg bindings. SDL2, Skia and HarfBuzz still contain native code supplied through NuGet. The main implementation risks are synchronization, fallback font handling, process cancellation, FFT layouts and model formats. The .NET Generic Host constructs desktop services and manages background jobs. Navigation owns screen changes. Browser previews and guest performances have separate lifetimes. The audio mixer can run against memory buffers without starting a decoder or opening a device. The earlier readability refactor added 936 C# lines for named calculations, explicit branches, comments and spacing. No library dependency changed. The optional inference process keeps the original hardware-specific algorithms, at the cost of a second build toolchain and temporary PCM files. The original has broader automated coverage and more mature native packaging. Fewer lines alone do not prove reliability or lower maintenance cost.

The desktop refactor replaced the 1,060-line partial Desktop class with a 149-line entry loop and separate components. The C# application grew by 295 lines to 5,556 across 54 files. The largest C# file is Playlist at 255 lines. See the [contributor guide](CONTRIBUTING.md) for the ownership and lifetime of each component.

## Performance

The measurements below predate the desktop host refactor. The architecture pass checked behavior and image equality. It did not repeat the performance benchmarks.

### Large libraries

At 100,000 songs a desktop search took **219 ms** at the median. Filtering runs synchronously on the display thread, so fast typing can feel delayed. The two players had similar web search times on this host. Their ordering changed with library size.

| Median elapsed time | 10,000 songs | 100,000 songs |
| --- | ---: | ---: |
| Karaokous full catalog rebuild | 1.09 s | 4.52 s |
| Karaokous cached scan | 191 ms | 1.42 s |
| Karaokous desktop filter | 24 ms | 219 ms |
| Karaokous web search | 30 ms | 249 ms |
| Performous-rs web search | 28 ms | 262 ms |
| Karaokous autocomplete in Chromium | 0.085 ms | 0.970 ms |

The [fixture and benchmark instructions](CONTRIBUTING.md#library-benchmark) reproduce the Karaokous checks. The [raw measurements](docs/library-benchmark.csv) identify each environment. All runs used the same Linux x64 host and synthetic UltraStar charts on a RAM filesystem. Each chart has 128 notes and a silent audio file. Disk speed, media decoding, loudness analysis, and the mix of formats in a real collection can change the results.

- **Checks** timed three full rebuilds alternating with three cached scans. The desktop filter includes updating the selection and excludes drawing. Its 95th percentile was 30 ms at 10,000 songs and 263 ms at 100,000. The checks also timed their own local HTTP requests to verify result counts.
- **Desktop** web timings came from the two Release players running separately under Xvfb with fresh profiles. The same Python client sent sequential loopback requests to `POST /api/search`, reading the complete response before stopping the timer. At 100,000 songs, the 95th percentile was 292 ms for Karaokous and 291 ms for Performous-rs. The comparison uses these desktop runs only.
- **Chromium** ran the phone client's suggestion function with a mobile viewport on the Linux host. Each sample averaged 20 lookups. The timer excluded rendering, typing delays and the initial catalog transfer, which was about 2 MB or 20 MB of JSON. Physical phones and Wi-Fi speeds will vary.

Search timings use 11 rounds of five queries after a warmup round. Both players returned the same counts for all five. At 100,000 songs, `studio`, `cafe` and `東京` each matched 12,500 entries, `River 000000` matched one and `no-match-xyz` matched none. Autocomplete limits suggestions to ten and treats accents literally, so `cafe` found no suggestions for `Café` even though full search found it.

### Earlier startup and playback timings

The following timings and memory numbers predate the readability refactor. Release builds were tested on the same Linux x64 host using Xvfb, software OpenGL, a warmed PulseAudio null sink, a cached one-chart library and normalization disabled. The original was rebuilt from the checkout with Cargo in release mode. Karaokous used .NET SDK 11.0.101 and its self-contained release build. Both used the same menu, browser and stage sequence. The C# desktop normally targets 60 frames per second.

| Median of three launches per player | Rust | C# |
| --- | ---: | ---: |
| Process start to first visible menu sample | 0.606 s | 0.421 s |
| Stage CPU, 100% equals one logical core | 433.7% | 98.6% |
| Stage resident memory, MiB | 243.3 | 339.8 |

Each run sampled an interior menu pixel every roughly 25 ms plus capture time. The median launch difference was 185 ms in favor of Karaokous. The three Rust times ranged from 467 to 694 ms and the C# times from 388 to 430 ms. The playback interval began 2.35 seconds after Enter and lasted three seconds. CPU is the process tree's CPU time divided by wall time. Memory is the average of two summed RSS samples, including FFmpeg children, and may count shared pages more than once. The display and sound servers are outside both totals. C# used about 97 MiB more resident memory. Different frame pacing and rendering paths account for part of the CPU difference. These figures do not predict frame rate, hardware video decode, latency on real speakers, large-library startup or battery life.

### Startup changes

A separate test interleaved **nine launches of each C# build** on the same display. Timing ended at the first visible menu sample. All runs used the same cached library and enabled the guest server. These are warm launches.

| Linux x64 build | Median | Range |
| --- | ---: | ---: |
| Previous release, `5480bb3` | 774 ms | 726–809 ms |
| New code with pre-rendered menu PNGs | 468 ms | 444–503 ms |
| Same build with ReadyToRun | **410 ms** | 407–439 ms |

The new release reached the menu **364 ms earlier (47%)**. Packaging renders seven menu assets from each applicable theme and deduplicates them into 18 PNGs, about 4.2 MiB. The SVG assemblies were absent from the process memory map at first display on every cached run. The old player loaded them during every launch. The other changes in this release also affect the first comparison. Enabling ReadyToRun alone saved 58 ms in the second comparison. Custom artwork still renders from SVG and can cost more to open.

### Package size

| Distribution | Approximate download | Approximate extracted size |
| --- | ---: | ---: |
| Performous 2.0.0 Ubuntu 24.04 deb | 49.8 MiB | 70.4 MiB |
| Karaokous Linux x64 | 134 MiB | 280 MiB |
| Karaokous Windows x64 | 141 MiB | 295 MiB |
| Karaokous macOS Apple Silicon | 125 MiB | 266 MiB |
| Karaokous macOS Intel | 131 MiB | 271 MiB |

The faster Linux archive grew by about 8.6 MiB over the previous 125.3 MiB build. Sizes use the existing Ubuntu release package and local zip or gzip archives. Compression, features and system dependencies differ. For context the earlier self-contained C# Linux archive was 64.7 MiB and depended on installed media and graphics libraries. The releases now include FFmpeg, ffprobe, the worker, SDL2, Skia, HarfBuzz, .NET, ASP.NET Core, four themes, fonts including Noto Sans CJK, guest website and documentation. No music, model weights, optional AI runtime downloads, GPU drivers or SDKs are included. No native Windows or Mac performance results are available.

### Inference

The worker reuses the original MDX-Net and BS-RoFormer transforms, fused graph, DirectML adapter selection and reference masks. Windows uses DirectML, macOS uses Core ML and Linux supports CUDA. On compatible Windows hardware, the mixed-precision fused path is attempted first for BS-RoFormer. It retains the original memory budget, reference validation, tiling and smaller batch retries. Automatic mode can retry on CPU. The `--require-gpu` option refuses the CPU-only retry. A provider can still delegate individual operations to the CPU.

The app starts a fresh worker per export and exchanges temporary PCM files. It does not carry the original thread-priority scheduling or adapter failure history from one job to the next. Runtime versions, accelerator support, memory pressure and driver behavior can all affect timing. GPU throughput and native platform behavior have not been measured. The test in `tests/separation.py` times each model on a fresh fixture, checks the selected provider in strict mode and verifies output media. Optional worker tests compare full tensors directly with CPU reference output.

## Feature coverage

| Area | Result and differences |
| --- | --- |
| Lyrics | Asian progressive and Western highlighting, current and preview lines, wrapping, zoom, entry lift, slide, soft shadow, centering, timing corrections and multiple voices. Latin words with Cyrillic lookalikes are corrected across notes for display. Timing and fading are recalculated from playback time. |
| Charts and library | UltraStar, SingStar XML, and vocal MIDI with song.ini. Search, sorting, filters, favorites, broken-song flags, play counts, cached scanning and previews. Unusual encodings, paths outside the chart directory and format extensions may need adjustments. |
| Audio | Playback devices, volume, vocal stem mute, center suppression, guide tone, synchronized alternate mixes and background ReplayGain with optional tag writing. FFmpeg measures loudness and a streaming C# Vorbis encoder writes the tagged export. The synthesized guide can sound different. |
| Video and themes | SVG artwork and text styles, song backgrounds, four video bar modes, and monitor selection. Video uses a CPU pipeline at 30 fps up to 3840 × 2160. Blur, transitions and adaptive progress contrast are approximations. |
| Guests | Original themed phone client, search and sort, named requests, stale edit detection, move, remove, queue persistence, fair scheduling, confirmation horizon, host insertions, QR code, playlist timeout, shuffle, autoplay and jukebox. Autoplay skips flagged charts while hosts can still select them. |
| Off-vocal | Both models, local inference, verified downloads, alternate reuse and sibling UltraStar chart generation. GPU provider selection and retries are detailed above. |
| Intentional exclusions | Webcam capture, microphone input, pitch detection, scores, profiles for competitive play, practice, instrument and dance gameplay. The new JSON profile starts independently of the Rust XML database. |
| Remaining differences | English desktop and default phone labels, simplified menus, no bundled menu music, no controller remapping or original platform installers. The generic SVG loader expects styled text elements and sized artwork. |

## Acceptance evidence

- The release build completed with zero warnings and errors. With packaged menu art present the test executable passed 99 checks covering mixed-alphabet lyrics, autoplay exclusions, audio mixing, native rendering and worker startup, chart formats, Unicode and tempo, layout, persistence, confirmation boundaries, stale requests, real HTTP calls, decoding, pause, mix transitions, seeking, off-vocal reuse, non-overwrite, tag read-back and Vorbis duration and sample alignment.
- Replaying the same 1,800 scheduling operations before and after the refactor produced identical request IDs, start estimates and confirmation flags at every step.
- Both Node search tests passed. A 390 × 844 Chromium session loaded the original client, entered a name, searched the library, requested a song, saw the named playlist entry and removed it.
- A separate SDL test used FFmpeg-generated moving video and silence. It checked the changing tint and fixed foreground, then exercised browser selection, screenshots, pause stability, timing adjustments, vocal controls, mix changes, seeking, reloads, jukebox, rescan, remote requests, guest cancellation during part selection, duet playback and recovery after a queued chart disappeared, then checked the saved settings and history. These checks cover state and rendered activity. They do not measure perceived audio quality.
- The default, dark-green, Performous+ Black and Colors themes all entered playback. A user theme with just one SVG changed the highlighted color to amber. Separate overrides for the background and logo also took precedence over packaged images.
- Both actual ONNX models processed one second of synthetic noise with cached downloads. Each wrote a matching chart and 1.000-second, stereo 44.1 kHz Vorbis audio with ReplayGain metadata. The original package measurements used the parallel CPU backend and took 3.45 seconds for MDX and 25.39 seconds for BS-RoFormer, including model initialization and padding. This exercises the export pipeline only. It cannot establish vocal isolation quality or extrapolate time for a song.
- Five offline worker tests and five additional CPU reference tests passed, including full-output parallel comparisons and the tiled and wide layouts. The CUDA archive was downloaded and verified on a host without CUDA. Strict mode failed without a GPU provider, returned a nonzero exit code and left no partial mix. Automatic mode retried on CPU and completed.
- The Windows and Mac builds were cross-published. Binary headers for the app, worker, runtime, media tools, Skia, HarfBuzz and SDL matched each target. The Mac cross-linker used Zig system stubs in the absence of an Xcode SDK. The repository includes native CI jobs, which have not run here. The archives have no publisher signature or notarization.

The tested environment had no physical audio output or second display. Windows and macOS, real phones on a LAN, event proxies, accelerator hardware, long live sessions and broad song collections remain unverified. For rehearsal, try your own charts and themes on the actual playback computer. Test commands and dependency notes are in the [contributor guide](CONTRIBUTING.md#run-the-tests).
