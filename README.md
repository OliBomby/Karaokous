# ![Karaokous](data/themes/default/logo.svg)

Karaokous is a karaoke player for Windows, macOS and Linux. Sing solo or with friends as the lyrics light up in time with the music.

[**Download Karaokous**](https://github.com/OliBomby/Karaokous/releases/latest) ·
[Keyboard shortcuts](#keyboard-shortcuts) ·
[Make and share song charts](CHARTS.md) ·
[Report an issue](https://github.com/OliBomby/Karaokous/issues)

![Karaokous highlighting two singers’ parts in teal and red over a music video](.github/images/stage.png)

## Features

- **Bring your own songs.** Drag a [Performous](https://performous.org/) song folder onto the window. Karaokous reads UltraStar, ASS/SSA, TTML, LRC and [other chart formats](CHARTS.md#supported-formats).
- **Browse online catalogs.** Add a Karaoke Mugen repository like [kara.moe](https://kara.moe/) under **Configure → Repositories**. Songs appear alongside yours and download when you play or queue them.
- **Sing duets and group songs.** Pick one part or follow every singer at once.
- **Customize the lyrics.** Choose your own fonts, layout and highlights or keep the original ASS/SSA subtitle styling and animations. Show furigana, romanization or translations when available.
- **Remove vocals with AI.** Switch to an existing instrumental or create one locally without uploading your audio.
- **Take requests.** Enable **Webserver access** on your local network so guests can scan a QR code and queue songs from their phones. Guests who haven’t sung yet get priority.

| Settings | Live lyrics preview |
| --- | --- |
| ![Settings categories](.github/images/configure.png) | ![Lyric layout options with a preview of two singers](.github/images/lyrics.png) |

## Keyboard shortcuts

| Key | General |
| --- | --- |
| F11 or Alt+Enter | Toggle fullscreen |
| Ctrl+P or Pause | Pause or resume playback |
| Ctrl+↑ / ↓ | Adjust volume in the browser or while singing |
| Print Screen or Ctrl+F12 | Save a screenshot |

| Key | Song browser |
| --- | --- |
| ← / → | Browse songs or change the selected option |
| ↑ / ↓ | Move between the song list, playlist, sort order, filters and source |
| Enter | Play the selected song or queue it if others are waiting |
| Insert | Add to the playlist without starting playback |
| Esc | Clear the search, clear the filter or go back |
| Home / End | Jump to the first or last song |
| Page Up / Page Down | Move ten songs |
| Tab / F5 | Change sort order / cycle filters |
| Ctrl+F | Add or remove a favorite |
| Ctrl+B | Mark a song as broken or clear the mark |
| Ctrl+D | Download a song for offline play |
| Ctrl+R | Rescan song folders |
| F4 | Toggle jukebox mode |

| Key | While singing |
| --- | --- |
| Esc | Open the pause menu or go back during the first second |
| Enter | Skip an instrumental break or finish after the last line |
| ← / → | Seek backward or forward five seconds |
| Ctrl+← / → | Jump by section, or five seconds without section markers |
| Ctrl+Home | Return to the start |
| Ctrl+B | Switch between vocal and instrumental mixes |
| Ctrl+Shift+B | Create an instrumental (also works in the browser) |
| F8 | Switch between Karaokous lyrics and original ASS/SSA subtitles when available |

<details>
<summary>Lyrics, timing and playlist shortcuts</summary>

| Key | Lyrics and timing while singing |
| --- | --- |
| Ctrl+H | Highlight the whole line or just the current syllable |
| Ctrl+K | Move lyrics between the center and bottom |
| Ctrl+L | Toggle the lyric shadow |
| Ctrl++ / Ctrl+− / Ctrl+0 | Enlarge, shrink or reset lyric size |
| F5 / F6 | Shift lyrics earlier or later by 10 ms. Hold Shift for 100 ms |
| F7 | Reset lyric timing for this song |
| Ctrl+, / Ctrl+. | Decrease or increase video delay |
| Ctrl+R / Ctrl+Shift+R | Reload from the start or at the current position |

| Key | Playlist |
| --- | --- |
| Enter | Play the selected request |
| → or Space | Open actions for the selected request |
| ← | Open playlist options |
| Ctrl+↑ / ↓ | Move a request up or down |
| Delete | Remove a request |
| Ctrl+S | Shuffle the playlist |

</details>
<br/>

Based on [Performous (Rust Edition)](https://github.com/OliBomby/performous-rs).

[Release notes](https://github.com/OliBomby/Karaokous/releases) · [Contributing](https://github.com/OliBomby/Karaokous/blob/main/CONTRIBUTING.md) · [GPL v2 or later](LICENSE.md) · [Credits and notices](NOTICE.md)
