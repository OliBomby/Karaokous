# A first change to Karaokous

Want to change the hint under **Perform**? Open [HomeMenu.cs](src/App/HomeMenu.cs) and find the row containing `"Start performing!"`. It also names the artwork and the action to run when the user presses Enter. The arrow keys wrap using the length of that same list.

The [build instructions](README.md#build-from-source) cover the SDK, native worker and media tools. Run the application from the repository root with `dotnet run -c Release --project src`. Omit `--browser` when you want to see the home screen.

## Where to make a change

| I want to change… | Start here | Check the result |
| --- | --- | --- |
| Desktop startup and service lifetimes | [DesktopHost](src/App/DesktopHost.cs) and [Program](src/Program.cs) | Start with `--browser`, `--play` and `--server-only` |
| Which screen opens next | [Navigation](src/App/Navigation.cs) | [Desktop test](tests/desktop.py) |
| A home menu item or hint | [HomeMenu](src/App/HomeMenu.cs) | `CheckHomeMenu` and the menu screenshots |
| Settings navigation and layout | [ConfigurationMenu](src/App/ConfigurationMenu.cs), [AudioDevices](src/App/AudioDevices.cs) and [FolderPicker](src/App/FolderPicker.cs) | [Menu frames](tests/MenuFrames.cs) and [desktop test](tests/desktop.py) |
| A setting or its default | [SettingsScreen](src/App/SettingsScreen.cs) and [Settings](src/App/Settings.cs) | Change it, save, reopen the player |
| Search, sort, filters or autoplay eligibility | [SongBrowser](src/App/SongBrowser.cs) | `CheckBrowser` and the [library benchmark](README.md#library-benchmark) |
| Preview timing and jukebox controls | [BrowserScreen](src/App/BrowserScreen.cs) | [Desktop test](tests/desktop.py) |
| Start, restart or finish a guest turn | [PlaybackSession](src/App/PlaybackSession.cs) | Play counts and guest cancellation in the desktop test |
| Effects, vocals or guide tone | [AudioMixer](src/Playback/AudioMixer.cs) | `CheckAudioMixer` |
| A playback shortcut | [PerformanceScreen](src/App/PerformanceScreen.cs) | [Desktop test](tests/desktop.py) |
| The order guests sing in | [Playlist](src/Library/Playlist.cs) | `CheckQueue` and `CheckWeb` |
| Web server access and restarts | [GuestServer](src/Web/GuestServer.cs) | Change access in Game while a phone is connected |
| Scan, loudness and export jobs | [BackgroundJobs](src/App/BackgroundJobs.cs) | Rescan with Ctrl+R and run the [inference checks](README.md#inference-checks) |
| The phone API | [Remote](src/Web/Remote.cs) | `CheckWeb` and [phone test](tests/phone.mjs) |
| Cyrillic lookalikes in Latin words | [LyricText](src/Graphics/LyricText.cs) | `CheckLyricText` and `CheckGraphics` |
| How a line breaks | [LyricLayout](src/Graphics/LyricLayout.cs) and [Wrap](src/Graphics/Wrap.cs) | `wrap` and `shrink` captures |
| How a syllable lights up | [Lyrics](src/Graphics/Lyrics.cs) | `asian`, `western` and `onset` captures |
| Glyph outlines and spacing | [TextPainter](src/Graphics/TextPainter.cs) and [Style](src/Graphics/Style.cs) | `CheckGraphics`, CJK and RTL captures |

The named checks live in [tests/Program.cs](tests/Program.cs). The [verification commands](README.md#develop-and-verify) run them against a temporary profile.

## What lives for one desktop run

[Program](src/Program.cs) reads the profile and command line before it starts the desktop. The standalone server and single-file export paths can run without a display.

[DesktopHost](src/App/DesktopHost.cs) registers the long-lived objects with the .NET Generic Host. To use another service in a screen, add it to the constructor. The host resolves the desktop once, and the rest of the app uses ordinary method calls. Create short-lived objects such as a preview, song selection or pause menu where they are used.

[BackgroundJobs](src/App/BackgroundJobs.cs) runs the initial scan and restores the queue while the window opens. The hosted service and the object injected into screens are the same instance. Completed work is delivered on the display thread. On exit the host cancels analysis and export, waits for outstanding work, then disposes the screens and window before SDL shuts down.

[DesktopWindow](src/App/DesktopWindow.cs) owns the current canvas. Changing the theme or monitor replaces it. Fetch the current canvas when starting a song and keep the old one out of long-lived menu state.

## Follow one guest request

1. [Remote](src/Web/Remote.cs) validates the phone request and calls [Playlist.Add](src/Library/Playlist.cs). Both the desktop and phone use this queue.
2. [Desktop](src/App/Desktop.cs) processes completed jobs and input, updates the visible screen and presents the next frame. [Navigation](src/App/Navigation.cs) decides which screen to show.
3. Enter or a timeout calls `PlayEntry`. [SongSelection](src/App/SongSelection.cs) parses the chart before the browser closes its preview. A guest can still cancel while the host selects parts.
4. [PlaybackSession.TryStart](src/App/PlaybackSession.cs) opens audio and claims the request by ID. If the guest cancelled, it closes the stage and returns to the queue. A successful start counts once. Restarting or reloading keeps the same turn.
5. [Stage](src/Graphics/Stage.cs) samples the audio clock. [LyricLayout](src/Graphics/LyricLayout.cs) measures the lines and [Lyrics](src/Graphics/Lyrics.cs) uses the time to animate them. [PerformanceScreen](src/App/PerformanceScreen.cs) handles the pause menu and shortcuts.
6. When the song ends, navigation finishes the turn and opens the queue or browser. [BrowserScreen](src/App/BrowserScreen.cs) owns preview and jukebox playback separately, so neither changes a guest's turn.

## Three details worth knowing before editing

**Two clocks.** Idle timeouts use the desktop stopwatch. [AudioPlayer.Position](src/Playback/AudioPlayer.cs) measures playback from bytes sent to SDL minus bytes still buffered. The stage subtracts the video delay from audio time, then subtracts the song gap for lyrics. The clock uses seconds. The two settings use milliseconds.

**Two threads can touch the playlist.** Phone requests and desktop controls go through the same locked operations. A row number can become stale while a guest is looking at it. Pass the entry ID when moving or removing a request. Scheduling predicts future turns on a copy of the balances. Only elapsed singing time affects the permanent balance for this session.

**One thread owns the display.** A scan or export posts its result to the desktop's pending queue. [MenuBackground](src/Graphics/MenuBackground.cs) prepares tinted pixels in the background. The display thread uploads the texture. Keep SDL window and texture operations on that thread.

## Checking a visual change

Run [both visual suites](README.md#visual-regression-checks) on Linux x64. [Frames](tests/Frames.cs) supplies fixed playback times. [MenuFrames](tests/MenuFrames.cs) sends SDL keys before the first frame, so the hue is repeatable. For timing and motion, run the live desktop test as well.

When a screenshot changes, compare it with a capture from the previous revision. The comparison tool reports differences per RGB channel on a 0–255 scale. Keep the existing hashes for a refactor. Use `--record` only after reviewing a deliberate visual change.
