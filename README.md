![Karaokous](data/themes/default/logo.svg)

# Karaokous

Karaokous is a standalone karaoke player based on [Performous (Rust Edition)](https://github.com/OliBomby/performous-rs).
It runs on Windows, macOS and Linux and opens your existing [Performous](https://performous.org/) song folders.

Sing solo or with friends, follow the highlighted lyrics and switch between vocal
and instrumental tracks. Guests can browse your songs and queue requests from
their phones. There’s no scoring, and you don’t need a microphone.

[Download Karaokous](https://github.com/OliBomby/Karaokous/releases/latest) ·
[Changelog](https://github.com/OliBomby/Karaokous/releases) ·
[Start singing](#start-singing) · [Charts and repositories](#charts-and-repositories) ·
[Guest requests](#let-guests-request-songs) ·
[Keyboard shortcuts](#keyboard-shortcuts) ·
[Settings and themes](#settings-and-themes) ·
[Report an issue](https://github.com/OliBomby/Karaokous/issues)

## Start singing

Choose a download for your computer on the [Releases page](https://github.com/OliBomby/Karaokous/releases/latest). The installers and portable builds use the same Karaokous settings and song folders.

| Computer | Installer | How to install |
| --- | --- | --- |
| Windows x64 | `Karaokous-1.0.2-win-x64.exe` | Run Setup, then open Karaokous from the Start menu. |
| Mac with Apple silicon | `Karaokous-1.0.2-osx-arm64.dmg` | Drag Karaokous to Applications and eject the disk image. |
| Intel Mac | `Karaokous-1.0.2-osx-x64.dmg` | Drag Karaokous to Applications and eject the disk image. |
| Ubuntu 24.04 or Debian 13, x64 | `Karaokous-1.0.2-linux-x64.deb` | Open with your package manager or run `sudo apt install ./Karaokous-1.0.2-linux-x64.deb`. |
| Fedora x64 | `Karaokous-1.0.2-linux-x64.rpm` | Open with your package manager or run `sudo dnf install ./Karaokous-1.0.2-linux-x64.rpm`. |

Windows and Mac builds are unsigned, so you may see a warning when opening the installer or app. On Linux, launch the installed player from your applications menu or run `karaokous`.

**Prefer a portable copy?** On Linux x64, make `Karaokous-1.0.2-linux-x64.AppImage` executable and run it. You can also extract the entire Windows `.zip` or Mac or Linux `.tar.gz` for your architecture. Open `Karaokous.exe` on Windows, `Karaokous.command` on Mac or `./Karaokous` on Linux inside the extracted folder. Keep Karaokous and Performous in separate folders.

1. **Add songs.** Drag a song folder onto the window. Or open **Configure → Paths**, navigate into the folder, choose **Add this folder**, and press **Esc** to save and scan.
2. **Find a song.** Choose **Perform**. Type keywords in any order, then use **← / →** to select a song. Every word must match somewhere in the song metadata, so `bad end night` finds **Bad ∞ End ∞ Night**. Hold either arrow to scroll faster. The list wraps at both ends, and the preview switches when you stop scrolling.
3. **Press Enter** to sing. For a duet or group song, choose **Start** for all voices or highlight a singer and press **Enter** for just that part. In a duet, use **↑ / ↓** to move between the two names. After five seconds without input, all voices start automatically. Moving the cursor stops the timer.

![Karaokous highlighting the current lyric with the next line underneath](.github/images/stage.png)

**No songs showing up?** Karaokous lists only songs with charts. Add a recording with its chart and press **Ctrl+R** in the browser, or connect a [Karaoke Mugen repository](#connect-a-repository).

## Charts and repositories

Drag a folder onto the window or add it in **Configure → Paths**. Karaokous scans subfolders and indexes supported charts in place. Press **Ctrl+R** in the browser after adding or editing files. You can keep the original format and edit the chart with its usual tools.

For a standalone subtitle, put the recording and lyrics in the same folder with matching names, for example `Studio - Sample.mp4` and `Studio - Sample.ttml`. The MP4 supplies both picture and sound. An audio file works too. A subtitle with a different name can use the only main recording in its folder.

For audio-only songs, Karaokous can use a picture embedded in the recording as the browser artwork and the background during part selection and singing. A separate chart background takes precedence.

| Format | When to use it |
| --- | --- |
| UltraStar `.txt` | Choose this to author pitched notes for the guide tone. Player markers assign singers and shared lines. Freestyle and rap use italics. Golden status has no effect. |
| Music TTML `.ttml` | Choose this for timed furigana, romanization, named singers and backing vocals. Use timed spans, `tts:ruby`, `ttm:agent` and the `x-bg` and `x-roman` roles. |
| [ASS](https://aegisub.org/docs/latest/ass_tags/) `.ass` and `.ssa` | Useful for Aegisub and Mugen. Karaoke tags `\k`, `\K`, `\kf`, `\ko` and `\kt` use centiseconds. Untimed text within a dialogue event uses the line times. The reader understands `base\|reading` and `#\|continuation` in timed syllables. |
| LRC `.lrc` | Use line timestamps or enhanced word timestamps. |
| Karaoke Builder Studio `.kbp` | Import synchronized PAGEV2 lines with a companion recording. Static captions and page graphics are skipped. |
| KaraFun `.kfn` | Import unprotected KFNB or ZIP projects with synchronized `Song.ini` lyrics and embedded media. The player extracts supported tracks into its profile. Encrypted projects, compressed KFNB entries and KaraFun subscriptions are unsupported. |
| SingStar melody XML and Frets on Fire | Keep the original `.xml` or `song.ini` and vocal MIDI alongside the recording. |

### Choose how lyrics look

Open **Configure → Lyrics → Layout → Rendering mode**. For ASS and SSA charts with visible dialogue, press **F8** while singing to switch modes for the current performance. Both modes follow the same playback clock and song timing correction.

- **Karaokous** is the default. Your settings control fonts, layout, highlights and motion across chart formats. The chart supplies the words, singers, timing, readings and emphasis. Pitched notes also drive the optional guide tone.
- **Subtitles** renders the original ASS or SSA document with [libass](https://github.com/libass/libass), including Mugen display events, positions, animations, drawings and embedded fonts. The appearance depends on the available fonts. You can put extra fonts in a `fonts` folder next to a standalone chart or in a Mugen repository root.

TTML, UltraStar and other charts without playable ASS or SSA dialogue always use **Karaokous**. Selecting an individual part also uses **Karaokous** so you see only your lyrics and shared lines. Your saved rendering preference stays the same.

<details>
<summary>Try a timed reading in TTML or ASS</summary>

Save this as `Studio - Sample.ttml` beside `Studio - Sample.mp4`. At two seconds, the two reading syllables above the character light up in sequence. Choose **Lyrics → Pronunciation → Romanization below** to see the Latin reading.

```xml
<tt xmlns="http://www.w3.org/ns/ttml" xml:lang="ja"
    xmlns:ttm="http://www.w3.org/ns/ttml#metadata"
    xmlns:tts="http://www.w3.org/ns/ttml#styling">
  <body><div>
    <p begin="2s" end="3s">
      <span tts:ruby="container">
        <span tts:ruby="base">空</span>
        <span tts:ruby="textContainer">
          <span tts:ruby="text" begin="2s" end="2.5s">そ</span>
          <span tts:ruby="text" begin="2.5s" end="3s">ら</span>
        </span>
      </span>
      <span ttm:role="x-roman">sora</span>
    </p>
  </div></body>
</tt>
```

In an ASS file, the equivalent timed reading uses the following event. The empty first tag gives the line a one-second lead-in.

```text
[Events]
Format: Layer, Start, End, Style, Name, MarginL, MarginR, MarginV, Effect, Text
Dialogue: 0,0:00:01.00,0:00:03.00,Default,Lead,0,0,0,,{\k100}{\kf50}空|そ{\kf50}#|ら
```

</details>

### Alternate text in ASS

In **Karaokous** mode, **Lyrics → Pronunciation → Romanization below** highlights each timed syllable.
**Translation above** is off by default. Choose a language code (default `en`), a top or bottom position and a size.
Translations use their own line times, including during individual part playback. TTML supports inline
`x-translation` spans with `xml:lang` and translations in keyed metadata. Use a separate `p` with `ttm:role="x-translation"`,
`xml:lang`, `begin` and `end` for independent line times. To identify a singer, add a `ttm:name`
with `type="alias"` containing a single symbol such as ★ alongside the full name in `ttm:agent`.

For ASS, these optional Effect values extend the standard Mugen source comments. Use the same start, end,
style and actor as the original line for `romanization`. Use `translation:en` or another language code
for a separate caption. Other players ignore comments, so include rendered `fx` dialogue for Subtitles mode.

```ass
Comment: 0,0:00:01.00,0:00:03.00,Lead,Lead,0,0,0,karaoke,{\k100}空|そ{\k100}#|ら
Comment: 0,0:00:01.00,0:00:03.00,Lead,Lead,0,0,0,romanization,{\k100}so{\k100}ra
Comment: 0,0:00:01.00,0:00:03.00,Caption,,0,0,0,translation:en,Sky
```

### Karaoke Mugen

For a local [Karaoke Mugen repository](https://gitlab.com/kara.moe/karaokebase), add the parent folder in **Configure → Paths**. A typical library looks like this.

```text
repos/kara.moe/
  json/
    karaokes/sample.kara.json
    lyrics/sample.ass
    tags/singer.tag.json
  medias/sample.mp4
```

The `.kara.json` manifest selects the default media and subtitle by filename. The filenames can differ. Karaokous also recognizes the same folders without the `json` level and a loose manifest beside its subtitle and media. Keep the `tags` folder for artist names and other metadata. Karaokous checks the full tag ID inside files with short names such as `Singer.072da98b.tag.json`.

For a downloaded `.karabundle.json`, keep the manifest, recording and ASS file together. If the subtitle's UUID filename is missing, Karaokous also checks for an ASS file named after the bundle's `songname`.

Karaokous uses numbered voices and actor names to separate ASS parts. It can also infer singers from named Mugen styles. If the chart consistently pairs singers with matching styles and furigana styles, the style resolves conflicting actor labels. It shares unassigned `[Up]` and `[Down]` lines among the leads.

Some Mugen charts identify singers with symbols such as ♣ and ♦. Karaokous reads the singer legend and the symbols on rendered lines while keeping the original karaoke timing. A line marked ♣ ♦ belongs to both singers. A singer’s solo and choir lines stay in the same part when they share a symbol.

Mugen authors use styles containing `Choir` for both group singing and backing vocals. In **Karaokous** mode, two or more consecutive choir lines with at least three seconds of singing and little overlap with the leads count as a shared chorus. Short responses and overlapping passages keep a separate part. This is a timing estimate. TTML’s explicit `x-bg` always means backing vocals.

ASS charts sometimes hold the final syllable into the next line. Karaokous can shorten that hold by up to half a second to keep consecutive lines together. It preserves the start of every syllable and keeps short interjections separate.

Each singer has one entry in the part picker. Overlapping lines appear in singing order in the same panel and highlight independently. Karaokous temporarily adds rows during overlaps so you can see the next words while holding a note. Choose **Start** to see all parts together.

### Connect a repository

Open **Configure → Repositories → Add repository**. Press **Enter** to accept `kara.moe` or enter another compatible Karaoke Mugen server name. Only connect libraries you have permission to use.

Karaokous downloads the catalog, tags and timed subtitles first. You can use the menus while the library scans in the background. Local songs and saved requests become available before the remaining repository charts finish loading.

When an enabled repository has songs to browse, press **↑** three times from the song row to reach **Source**. Use **← / →** to switch views. Karaokous remembers your choice in your profile.

| Source | Songs shown |
|---|---|
| **Local** (default) | Charts added through **Paths**, including local Mugen folders |
| **Local + cached** | Local songs and repository songs whose recordings are already on disk |
| **Remote** | All songs from connected repositories, including cached songs |
| **All** | The entire library |

When a local Karaoke Mugen song and a repository song share the same valid `data.kid` UUID, Karaokous lists the song once in **All**. Even in **Remote**, picking that song uses the local chart and recording without downloading another copy. This also applies to guest requests. Different or missing IDs keep the entries separate, as do cached off-vocal mixes.

If you move or remove the local recording, press **Ctrl+R** to rescan. Karaokous can then use the cached recording or download it on demand. Existing cached files stay on disk until you clear them.

Cached songs use embedded artwork or a video frame for their cover when available. If no repository songs are available, the browser hides **Source** and shows local songs without overwriting your preference.

When someone queues or plays a remote song, Karaokous downloads its recording and checks for playable audio before caching it. With volume normalization enabled, playback waits for a valid loudness reading. Karaokous reuses saved readings for unchanged recordings. Browsing alone leaves recordings on the server. Press **Ctrl+D** to prepare a song ahead of time.

- **Update catalogs** refreshes the charts from enabled repositories.
- **Manage repositories** lets you disable or remove a repository and clear its cached recordings. Clearing keeps queued recordings. Removing a repository leaves its cache on disk.
- **Download settings** controls the storage limit, automatic catalog updates, collection filter and **Offline mode**. Offline mode lists only locally available songs and pauses updates.

## Let guests request songs

1. Connect the computer and phones to the same trusted network.
2. The webserver is off by default. To accept requests from phones, set **Configure → Game → Webserver access** to **Local network**.
3. Return to the home screen. Guests can scan the QR code, enter a name, search for a song and add it to the playlist.

**View database** and **Search and add** show up to 50 songs per page. Use the arrows above or below the results, or enter a page number to jump ahead. Sorting and searching cover the full selected source.

When repository songs are available, both tabs share a **Source** dropdown with the same four choices as the desktop. Each web browser starts on **Local** and remembers its choice for both tabs and search suggestions. The host and other guests keep their own filters.

Anyone who can reach the guest page can edit the queue. Choose **This computer** for local access only or **Off** to stop sharing. The default port is **8000**. On the host, open [localhost:8000](http://127.0.0.1:8000).

To show a custom link on the home screen and in the QR code, open **Configure → Game → Webserver address** and press **Enter**. Type or paste a URL such as `https://karaoke.example.org` or `192.168.1.5:8000`. Press **Enter** to save or **Esc** to cancel. Clear the field to restore automatic detection. This only changes the advertised link. **Webserver access** still controls who can connect.

### Manage the playlist

Open **Playlist** from the home screen. In the song browser, **Insert** queues the selected song. **Enter** plays it immediately if the queue is empty, or adds it to the queue if people are waiting. Press **↓** from the song row and then **Enter** to open the playlist menu. Choose **View playlist** to manage individual requests.

- Use **↑ / ↓** to select a request. Press **→** or **Space** for song actions. Press **←** or choose **View more options** to add songs, shuffle or clear the playlist.
- Press **Enter** to play a request directly, **Delete** to remove it, **Ctrl+↑ / ↓** to move it or **Ctrl+S** to shuffle. **Esc** closes a popup or returns to the song browser.
- First-time singers get priority. A `~` marks a start time that may change. Under **Configure → Game**, set **Confirm songs ahead** to control how far ahead turns are fixed. Set **Playlist screen timeout** to zero to start each song yourself.
- **Autoplay** runs only in playlist mode. After the last request, the playlist screen returns and each timeout starts a random song from the current search and filter. Songs marked broken are skipped. A song played directly from the browser returns you there unless someone queued a request.

## Keyboard shortcuts

On macOS, use **Command** in place of **Ctrl**.

On the main menu, **Esc** selects **Quit**. Press **Esc** again to exit. If **Quit** is already selected, one press exits.

| While singing | Action |
| --- | --- |
| Pause or Ctrl+P | Pause or resume |
| Esc | Open the pause menu. During the first second, return to the browser |
| Enter | Skip an instrumental break or finish after the last line |
| Click the progress bar | Seek to that position in the song |
| ← / → | Seek backward or forward five seconds |
| Ctrl+← / → | Jump by section, or five seconds if there are no section markers |
| Ctrl+Home | Return to the start |
| Ctrl+H | Keep syllables highlighted for the whole line or only the current syllable |
| Ctrl+K / Ctrl+L | Switch between center and bottom lyric positions / toggle the lyric shadow |
| Ctrl++ / Ctrl+− / Ctrl+0 | Enlarge lyrics / shrink lyrics / reset to 100% |
| Ctrl+F5 / Ctrl+F6 | Adjust lyric timing by −10 / +10 ms. Hold Shift for 100 ms steps |
| Ctrl+F7 | Reset lyric timing for this song |
| F8 | Switch between Karaokous and Subtitles for this performance when ASS or SSA dialogue is available |
| Ctrl+, / Ctrl+. | Adjust video delay |
| Ctrl+R / Ctrl+Shift+R | Reload from the start / reload at the current position |
| Ctrl+S | Toggle the guide tone on pitched charts |

In the pause menu, **Quit** returns to the browser. **Abort** also marks the song as broken. **Skip** appears during playlist playback if another song is queued or autoplay is on.

| In the song browser | Action |
| --- | --- |
| ↑ / ↓ | Choose a row (songs, playlist, sort, type filter, source or details) |
| ← / → | Change the selection on the current row |
| Backspace | Delete the last character of your search |
| Esc | Press repeatedly to clear the search, clear the filter and return home |
| Home / End | Jump to the first or last song |
| Page Up / Page Down | Move ten songs |
| Tab / F5 | Change sort order / cycle filters |
| Ctrl+F / Ctrl+B | Toggle favorite / toggle broken status |
| Ctrl+D | Cache a selected remote recording |
| F4 | Toggle jukebox mode. Use ↑ / ↓ to seek |

**F11** or **Alt+Enter** toggles fullscreen. **Ctrl+↑ / ↓** changes music volume during a song and menu volume while browsing. **Print Screen** or **Ctrl+F12** saves a screenshot in your profile folder.

The theme’s music loops continuously across the main menu and Configure. Press **Ctrl+P** to pause or resume it.

## Sing without the lead vocal

- **Ctrl+B** during playback switches between mixes. To use your own, match the original filename, for example `Song.ogg` and `Song-instrumental.ogg`. A generic name such as `Instrumental.ogg` also works when the folder contains just the original and the mix. Its duration must match within two seconds.
- **Ctrl+Shift+B** in the browser or during playback looks for an existing mix or creates one. When it’s ready, press **Ctrl+B** during playback to hear it.

For local UltraStar and standalone ASS or SSA songs, **Ctrl+Shift+B** also creates a second chart beside the original. For example, `Song.off-vocal.ass` appears as **Song (Off-vocal)** and plays the instrumental with the original video. If you already generated the instrumental, press **Ctrl+Shift+B** on the original again to add the missing chart. Existing charts are preserved.

For cached repository songs, the mix also appears as **(Off-vocal)** in the song browser and web UI under **Remote**, **Local + cached** and **All**. You can queue either version. They share the original lyrics, video and artwork. Existing mixes appear on the next scan. The mix stays on the host computer and survives catalog updates. Clearing cached media removes both versions unless either is queued.

The first time you create a mix, Karaokous downloads the tools and model. Your audio stays on your computer. Choose **MDX-Net HQ 3** (about 67 MB) or **BS-RoFormer** (about 645 MB, needs several GB of memory) under **Configure → Audio**. The new mix is saved beside the original.

## Settings and themes

| Configure | Lyrics |
| --- | --- |
| ![Configure categories](.github/images/configure.png) | ![Lyrics with a preview of two singers](.github/images/lyrics.png) |

Use **↑ / ↓** to choose an option and **← / →** to change it. Press **Ctrl+S** to save and look for **Settings saved**. **Ctrl+R** resets the selected option and **Esc** goes back.

- **Game** changes the theme, autoplay, playlist timing and guest access.
- **Lyrics** previews your Karaokous settings using the stage renderer. Press **Enter** to open a group and **Esc** to return.
  - **Layout** selects the [rendering mode](#choose-how-lyrics-look), singer layout, lyric position, word wrap and line spacing. **Lyric position** places solo lyrics and single-cell sections of **Combined** layout at the **Bottom** (default) or **Center**. **Separate** gives singers fixed panels. A chorus appears once in the center when no singer needs a solo preview during it. Otherwise each singer keeps the shared words in their own panel. **Combined** gives overlapping voices their own cells and previews. Returning singers keep their previous cells when available. When multiple cells are needed, the grid reserves the center for lines sung by everyone. It resizes only during a rest of at least two seconds. **Automatic** combines three or more singers when singer colors are on.
  - **Layout → Line transition** determines how lines change rows. **Slide** moves previews up. **Fade** and **Instant** keep lines in place, alternating between two rows with one upcoming line or cycling through three with two upcoming lines. **Upcoming lines** sets the usual number of previews (0–2). Overlapping lines can temporarily add preview rows. **Preview time** sets how early lyrics can appear, from 0 to 10 seconds in half-second steps. The default is 4 seconds.
  - **Appearance** controls font family, weight, outline and shadow. Custom fonts use their natural spacing with the outline off. Outside outlines add space between letters on both theme and custom fonts. **Outline thickness** defaults to **Thick (outside)**. Choose **Outside** to preserve the letter fill or **Centered** to draw over its edge. **Theme** keeps the original outline on the theme font and uses **Outside** for a different font. **Lyric font size** scales all rows from 50% to 200% in 10-point steps. **Shadow opacity** defaults to **88%** and changes in one-point steps. Set it to **0%** to turn the shadow off or **100%** for a fully opaque center.
  - **Colors** lets you select **Theme** or a named color for each element. Choose one **Lyrics** color for all lines. Upcoming lines use a slightly darker shade. **Theme** preserves the original theme shading.
  - **Colors → Singer colors** defaults to **Chart + generated**. It uses distinct chart colors first, looks up [signature colors](Karaokous/Graphics/SingerSignatureColors.cs) by part name, then generates colors for remaining singers. **Chart** uses the chart’s colors and your regular highlight for everyone else. **Combined** always fills missing colors to distinguish singers. Choosing **Off** switches a combined layout to **Separate**.
  - **Colors → Singer symbols** applies to multiple singers in **Combined** layout, including when **Automatic** chooses it. **Off** hides symbols. **Chart** shows the chart’s symbols beside names in the part picker and before lyric lines. **Chart + generated** (default) fills in missing symbols and shows the participating singers’ symbols together on shared lines. Solo and **Separate** layouts hide symbols. Subtitle mode keeps the original chart display.
  - The part picker shows each singer’s color and underlines the selection. With separate panels, the singer color appears on highlights. In **Combined**, it appears on unsung and upcoming words, which turn white as you sing. Shared lines, single-singer charts and solo selections use your regular colors.
  - **Effects** controls syllable highlights, zoom, jumps and text emphasis. For timed highlights without motion, turn off **Lyric jump**, set **Highlight zoom** to **100%** and choose **Instant** for both **Highlight transition** and **Layout → Line transition**. **Text emphasis** enables bold, italic and underlined lyrics. Bold applied to the entire chart is ignored.
  - **Pronunciation** lets you sing from the original, romanized or phonetic text. You can adjust furigana above the lyrics and show romanization below them. Romanization appears with every upcoming line and moves with it during slides. Missing readings fall back to the original words.
- **Graphic** selects the display, fullscreen mode and video options.
- **Audio Devices** selects the playback device. **Ctrl+R** selects the system default. **Enter** saves the choice for the next song and **Esc** cancels.
- **Audio** has separate **Menu volume** (menu music, previews and jukebox) and **Music volume** (singing) controls. You can also configure song previews, vocal removal and volume normalization. **Write ReplayGain tags to files** is off by default. Turning it on lets Karaokous modify your audio files.
- **Paths** adds or removes song folders. Saving with **Ctrl+S** scans changed folders while you stay in the menu. **Backspace** goes up one level. On Windows, press **Backspace** at the root of a drive or select **.. (Drives)** to switch drives.
- **Repositories** manages [Karaoke Mugen catalogs and on-demand downloads](#connect-a-repository).

Karaokous keeps its settings, favorites, queue and screenshots in its own profile folder. Take a screenshot to see the full path briefly on screen. To install a custom theme, put its files in `themes/MyTheme` inside that folder, then select **MyTheme** under **Configure → Game → Theme**.

[GPL version 2 or later](LICENSE.md) · [Credits and third-party notices](NOTICE.md) · [Contributing](https://github.com/OliBomby/Karaokous/blob/main/CONTRIBUTING.md)
