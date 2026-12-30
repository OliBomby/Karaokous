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
2. **Find a song.** Choose **Perform**. Type to search, then use **← / →** to select a song. Hold either arrow to scroll faster. The list wraps at both ends, and the preview switches when you stop scrolling.
3. **Press Enter** to sing. For a duet or group song, choose **Start** for all voices or highlight a singer and press **Enter** for just that part. In a duet, use **↑ / ↓** to move between the two names. After five seconds without input, all voices start automatically. Moving the cursor stops the timer.

![Karaokous highlighting the current lyric with the next line underneath](.github/images/stage.png)

**No songs showing up?** No songs are included. Add a recording with a chart, then press **Ctrl+R** in the browser to rescan. To see recordings without charts, turn on **Configure → Repositories → Show uncharted music**.

## Charts and repositories

Drag a folder onto the window or add it in **Configure → Paths**. Karaokous scans subfolders and indexes supported charts in place. Press **Ctrl+R** in the browser after adding or editing files. You can keep the original format and edit the chart with its usual tools.

For a standalone subtitle, put the recording and lyrics in the same folder with matching names, for example `Studio - Sample.mp4` and `Studio - Sample.ttml`. The MP4 supplies both picture and sound. An audio file works too. A subtitle with a different name can use the only main recording in its folder.

| Format | When to use it |
| --- | --- |
| UltraStar `.txt` | Choose this to author pitched notes for the guide tone. Singer names, player markers, shared lines, freestyle, golden and rap notes drive the display settings. |
| Music TTML `.ttml` | Choose this for timed furigana, translations, romanization, named singers and backing vocals. Use timed spans, `tts:ruby`, `ttm:agent` and the `x-bg`, `x-roman` and `x-translation` roles. |
| [ASS](https://aegisub.org/docs/latest/ass_tags/) `.ass` | Useful for Aegisub and Mugen. Karaoke tags `\k`, `\K`, `\kf`, `\ko` and `\kt` use centiseconds. Untimed text within a dialogue event uses the line times. The reader understands `base\|reading` and `#\|continuation` in timed syllables. |
| LRC `.lrc` | Use line timestamps or enhanced word timestamps. |
| Karaoke Builder Studio `.kbp` | Import synchronized PAGEV2 lines with a companion recording. Static captions and page graphics are skipped. |
| KaraFun `.kfn` | Import unprotected KFNB or ZIP projects with synchronized `Song.ini` lyrics and embedded media. The player extracts supported tracks into its profile. Encrypted projects, compressed KFNB entries and KaraFun subscriptions are unsupported. |
| SingStar melody XML and Frets on Fire | Keep the original `.xml` or `song.ini` and vocal MIDI alongside the recording. |

The stage uses the same layout for all formats. Chart colors, fonts, transitions and jumps are optional. Scripts, embedded fonts, drawing commands and absolute subtitle positions are ignored. The guide tone requires pitched notes.

<details>
<summary>Try a timed reading in TTML or ASS</summary>

Save this as `Studio - Sample.ttml` beside `Studio - Sample.mp4`. At two seconds, the two reading syllables above the character light up in sequence. Choose **Lyrics → Languages and readings → Secondary lyrics → Translation** to see the English line.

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
      <span ttm:role="x-translation" xml:lang="en">Sky</span>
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

The `.kara.json` manifest selects the default media and subtitle by filename. The filenames can differ. Karaokous also recognizes the same folders without the `json` level and a loose manifest beside its subtitle and media.

[Karaoke Mugen can fetch recordings when you queue songs](https://docs.karaokes.moe/user-guide/download/index.html). In Karaokous, adding the kara.moe catalog alone lets the host browse the titles. On-demand playback also requires a media directory. Karaokous doesn't discover that directory from the catalog or sign in to a media service.

1. To browse a catalog without copying a whole library, choose **Configure → Repositories → Add catalog**. Enter a local Mugen ZIP path or an HTTPS ZIP address. The suggested address is the kara.moe catalog. Updates import metadata, tags and ASS subtitles. Startup updates are optional.
2. Select the catalog and set **Media library** to a folder or HTTPS directory containing recordings you have permission to use. For example, if the manifest names `sample.mp4` and the file is at `D:\Karaoke\medias\sample.mp4`, enter `D:\Karaoke\medias`. Guests can now request uncached entries. Karaokous checks for each file when preparing it.
3. **Ctrl+D** caches an individual recording. Playing a remote song or adding it to the desktop queue, including from a phone, also prepares it. Browsing alone never fetches a recording.
4. **Offline mode** hides uncached songs and disables catalog and Unison requests. **Collection** filters Mugen entries. Set a storage limit for recordings or type **CLEAR** in **Clear cached media** for the selected catalog. Queued songs are kept. Disconnecting a repository leaves the cache on disk.

### Find synced lyrics with Unison

For recordings without a chart, turn on **Configure → Repositories → Show uncharted music**. Select a local recording outside a Mugen catalog and press **Ctrl+U**. The search sends the artist and title to [Unison](https://docs.betterlyrics.org/unison). Audio stays on the computer. Choose a match with **↑ / ↓** and press **Enter** to preview the timing. Press **Enter** again to save TTML or LRC beside the recording and rescan. **Esc** cancels. An existing file is never overwritten.

Unison and contributor links appear with the lyrics. Credits are stored in the profile by chart path. Check [Unison’s usage terms](https://docs.betterlyrics.org/unison) before using the service. Its API excludes business use.

## Let guests request songs

1. Connect the computer and phones to the same trusted network.
2. Set **Configure → Game → Webserver access** to **Local network**.
3. Return to the home screen. Guests can scan the QR code, enter a name, search for a song and add it to the playlist.

Anyone who can reach the guest page can edit the queue. Choose **This computer** for local access only or **Off** to stop sharing. The default local address is [localhost:8000](http://127.0.0.1:8000).

To show a custom link on the home screen and in the QR code, open **Configure → Game → Webserver address** and press **Enter**. Type or paste a URL such as `https://karaoke.example.org` or `192.168.1.5:8000`. Press **Enter** to save or **Esc** to cancel. Clear the field to restore automatic detection. This only changes the advertised link. **Webserver access** still controls who can connect.

### Manage the playlist

Open **Playlist** from the home screen. In the song browser, **Insert** queues the selected song. **Enter** plays it immediately if the queue is empty, or adds it to the queue if people are waiting. Press **↓** from the song row and then **Enter** to open the playlist menu. Choose **View playlist** to manage individual requests.

- Use **↑ / ↓** to select a request. Press **→** or **Space** for song actions. Press **←** or choose **View more options** to add songs, shuffle or clear the playlist.
- Press **Enter** to play a request directly, **Delete** to remove it, **Ctrl+↑ / ↓** to move it or **Ctrl+S** to shuffle. **Esc** closes a popup or returns to the song browser.
- First-time singers get priority. A `~` marks a start time that may change. Under **Configure → Game**, set **Confirm songs ahead** to control how far ahead turns are fixed. Set **Playlist screen timeout** to zero to start each song yourself.
- **Autoplay** runs only in playlist mode. After the last request, the playlist screen returns and each timeout starts a random song from the current search and filter. Songs marked broken are skipped. A song played directly from the browser returns you there unless someone queued a request.

## Keyboard shortcuts

On macOS, use **Command** in place of **Ctrl**.

| While singing | Action |
| --- | --- |
| Pause or Ctrl+P | Pause or resume |
| Esc | Open the pause menu. During the first second, return to the browser |
| Enter | Skip an instrumental break or finish after the last line |
| Ctrl+← / → | Jump by section, or five seconds if there are no section markers |
| Ctrl+Home | Return to the start |
| Ctrl+H | Switch between Asian highlighting (the default) and Western highlighting |
| Ctrl+K / Ctrl+L | Center the lyrics / toggle the lyric shadow |
| Ctrl++ / Ctrl+− / Ctrl+0 | Enlarge lyrics / shrink lyrics / reset to 100% |
| Ctrl+F5 / Ctrl+F6 | Adjust lyric timing by −10 / +10 ms. Hold Shift for 100 ms steps |
| Ctrl+F7 | Reset lyric timing for this song |
| Ctrl+, / Ctrl+. | Adjust video delay |
| Ctrl+R / Ctrl+Shift+R | Reload from the start / reload at the current position |
| Ctrl+S | Toggle the guide tone on pitched charts |

In the pause menu, **Quit** returns to the browser. **Abort** also marks the song as broken. **Skip** appears during playlist playback if another song is queued or autoplay is on.

| In the song browser | Action |
| --- | --- |
| ↑ / ↓ | Choose a row (songs, playlist, sort, filter or details) |
| ← / → | Change the selection on the current row |
| Backspace | Delete the last character of your search |
| Esc | Press repeatedly to clear the search, clear the filter and return home |
| Home / End | Jump to the first or last song |
| Page Up / Page Down | Move ten songs |
| Tab / F5 | Change sort order / cycle filters |
| Ctrl+F / Ctrl+B | Toggle favorite / toggle broken status |
| Ctrl+U | Find timed lyrics on Unison |
| Ctrl+D | Cache a selected remote recording |
| F4 | Toggle jukebox mode. Use ↑ / ↓ to seek |

**F11** or **Alt+Enter** toggles fullscreen. **Ctrl+↑ / ↓** changes music volume during a song and menu volume while browsing. **Print Screen** or **Ctrl+F12** saves a screenshot in your profile folder.

The main menu and Configure share the theme’s music. Press **Ctrl+P** to pause or resume it.

## Sing without the lead vocal

- **Ctrl+B** during playback switches between mixes. To use your own, place a file such as `Song-instrumental.ogg` next to the original. Its duration must match within two seconds.
- **Ctrl+Shift+B** in the browser or during playback looks for an existing mix or creates one. When it’s ready, press **Ctrl+B** during playback to hear it.

The first time you create a mix, Karaokous downloads the tools and model. Your audio stays on your computer. Choose **MDX-Net HQ 3** (about 67 MB) or **BS-RoFormer** (about 645 MB, needs several GB of memory) under **Configure → Audio**. The new mix is saved beside the original.

## Settings and themes

| Configure | Lyrics |
| --- | --- |
| ![Configure categories](.github/images/configure.png) | ![Lyrics with a preview of two singers](.github/images/lyrics.png) |

Use **↑ / ↓** to choose an option and **← / →** to change it. Press **Ctrl+S** to save and look for **Settings saved**. **Ctrl+R** resets the selected option and **Esc** goes back.

- **Game** changes the theme, autoplay, playlist timing and guest access.
- **Lyrics** previews changes using the stage renderer. Press **Enter** to open a group and **Esc** to return.
  - **Appearance** controls font family and weight, outline thickness, shadow opacity, line spacing and zero to two upcoming lines.
  - **Colors and singers** offers theme, custom and high-contrast colors. Set which text uses the singer color, when to show names and how shared lines look. Use arrows for swatches or **Enter** to type a color such as `#FFE080`. In the part picker, highlight a singer and press **C** to cycle a per-song override, including back to automatic.
  - **Effects** controls instant, wipe or fade highlighting, zoom, line transitions and special notes. **Reduced motion** keeps timed highlights while disabling animation.
  - **Languages and readings** lets you choose original, romanized or reading text, add translations or romanization underneath, customize furigana and hide or separate backing vocals. Missing alternatives fall back to the original lyrics.
  - **Chart styling** lets you choose which suggestions to accept. High contrast takes priority over singer colors. An explicit font takes priority over a chart font.
  - **Lyric font size** adjusts both the current and upcoming lines from 50% to 200% in 10% steps. At 100%, the lyrics use the theme’s original size. The player still fits the lines to the space available for each singer.
  - **Lyric jump** defaults to **Gaps only**, which lifts the first syllable after a pause of at least 1.5 seconds. Choose **Every syllable** to lift each syllable before its cue, or **Off** to disable the jump.
  - **Lyric jump height** sets the lift from 1 to 100 pixels in one-pixel steps. The default is 5 pixels.
- **Graphic** selects the display, fullscreen mode and video options.
- **Audio Devices** selects the playback device. **Ctrl+R** selects the system default. **Enter** saves the choice for the next song and **Esc** cancels.
- **Audio** has separate **Menu volume** (menu music, previews and jukebox) and **Music volume** (singing) controls. You can also configure song previews, vocal removal and volume normalization. **Write ReplayGain tags to files** is off by default. Turning it on lets Karaokous modify your audio files.
- **Repositories** manages [Mugen catalogs and Unison searches](#charts-and-repositories).
- **Paths** adds or removes song folders. Saving with **Ctrl+S** scans changed folders while you stay in the menu. **Backspace** goes up one level. On Windows, press **Backspace** at the root of a drive or select **.. (Drives)** to switch drives.

Karaokous keeps its settings, favorites, queue and screenshots in its own profile folder. Take a screenshot to see the full path briefly on screen. To install a custom theme, put its files in `themes/MyTheme` inside that folder, then select **MyTheme** under **Configure → Game → Theme**.

[GPL version 2 or later](LICENSE.md) · [Credits and third-party notices](NOTICE.md) · [Contributing](https://github.com/OliBomby/Karaokous/blob/main/CONTRIBUTING.md)
