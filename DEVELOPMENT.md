# A first change to Karaokous

Want to change the hint under **Perform**? Open [HomeMenu.cs](src/App/HomeMenu.cs) and find the row containing `"Start performing!"`. It also names the artwork and the action to run when the user presses Enter. The arrow keys wrap using the length of that same list.

The [build instructions](README.md#build-from-source) cover the SDK, native worker and media tools. Run the application from the repository root with `dotnet run -c Release --project src`. Omit `--browser` when you want to see the home screen.

## Where to make a change

| I want to change… | Start here | Check the result |
| --- | --- | --- |
| A home menu item or hint | [HomeMenu](src/App/HomeMenu.cs) | `CheckHomeMenu` and the menu screenshots |
| Settings navigation and layout | [ConfigurationMenu](src/App/ConfigurationMenu.cs), [AudioDevices](src/App/AudioDevices.cs) and [FolderPicker](src/App/FolderPicker.cs) | [Menu frames](tests/MenuFrames.cs) and [desktop test](tests/desktop.py) |
| A setting or its default | [Desktop.Configuration](src/App/Desktop.Configuration.cs) and [Settings](src/App/Settings.cs) | Change it, save, reopen the player |
| Search, sort, filters or autoplay eligibility | [SongBrowser](src/App/SongBrowser.cs) | `CheckBrowser` and the [library benchmark](README.md#library-benchmark) |
| A playback shortcut | [Desktop.StageControls](src/App/Desktop.StageControls.cs) | [Desktop test](tests/desktop.py) |
| The order guests sing in | [Playlist](src/Library/Playlist.cs) | `CheckQueue` and `CheckWeb` |
| The phone API | [Remote](src/Web/Remote.cs) | `CheckWeb` and [phone test](tests/phone.mjs) |
| Cyrillic lookalikes in Latin words | [LyricText](src/Graphics/LyricText.cs) | `CheckLyricText` and `CheckGraphics` |
| How a line breaks | [Wrap](src/Graphics/Wrap.cs) | `wrap` and `shrink` captures |
| How a syllable lights up | [Lyrics](src/Graphics/Lyrics.cs) | `asian`, `western` and `onset` captures |
| Glyph outlines and spacing | [TextPainter](src/Graphics/TextPainter.cs) and [Style](src/Graphics/Style.cs) | `CheckGraphics`, CJK and RTL captures |

The named checks live in [tests/Program.cs](tests/Program.cs). The [verification commands](README.md#develop-and-verify) run them against a temporary profile.

## Follow one song from the menu to the screen

1. [Program](src/Program.cs) loads the profile and starts a scan. [Catalog](src/Library/Catalog.cs) builds a new song list off the display thread. It publishes the complete list in one assignment so a phone search never sees a half-built library.
2. [Desktop.Run](src/App/Desktop.cs) drains completed work, reads input, updates playback and draws a frame. Files named `Desktop.*.cs` are parts of this same class. [Input](src/App/Desktop.Input.cs) routes keys by screen and [Paint](src/App/Desktop.Paint.cs) draws the active screen.
3. Pressing Enter on **Perform** opens the browser. [Desktop.Browser](src/App/Desktop.Browser.cs) handles the keys and preview delay. `SongBrowser` keeps the selected chart by file path across sorts.
4. Choosing a song calls [Choose](src/App/Desktop.Playback.cs). [SongSelection](src/App/SongSelection.cs) reads the chart and tracks the selected vocal parts. A guest can still cancel a request during this step.
5. `BeginSong` opens the [Stage](src/Graphics/Stage.cs) and asks the playlist to claim the request by ID. A restart or reload keeps the current turn. This is why the play count changes only on the first successful start.
6. Each frame, the stage samples audio time and draws the background, video, borders, lyrics and clock in order. When the song ends, `Leave` finishes the turn and returns to the playlist or browser.

## Three details worth knowing before editing

**Two clocks.** Idle timeouts use the desktop stopwatch. [AudioPlayer.Position](src/Playback/AudioPlayer.cs) measures playback from bytes sent to SDL minus bytes still buffered. The stage subtracts the video delay from audio time, then subtracts the song gap for lyrics. The clock uses seconds. The two settings use milliseconds.

**Two threads can touch the playlist.** Phone requests and desktop controls go through the same locked operations. A row number can become stale while a guest is looking at it. Pass the entry ID when moving or removing a request. Scheduling predicts future turns on a copy of the balances. Only elapsed singing time affects the permanent balance for this session.

**One thread owns the display.** A scan or export posts its result to the desktop's pending queue. [MenuBackground](src/Graphics/MenuBackground.cs) prepares tinted pixels in the background. The display thread uploads the texture. Keep SDL window and texture operations on that thread.

## Checking a visual change

Run [both visual suites](README.md#visual-regression-checks) on Linux x64. [Frames](tests/Frames.cs) supplies fixed playback times. [MenuFrames](tests/MenuFrames.cs) sends SDL keys before the first frame, so the hue is repeatable. For timing and motion, run the live desktop test as well.

When a screenshot changes, compare it with a capture from the previous revision. The comparison tool reports differences per RGB channel on a 0–255 scale. Keep the existing hashes for a refactor. Use `--record` only after reviewing a deliberate visual change.
