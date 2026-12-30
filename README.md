![Karaokous](data/themes/default/logo.svg)

# Karaokous

Karaokous is a standalone karaoke player based on [Performous (Rust Edition)](https://github.com/OliBomby/performous-rs).
It runs on Windows, macOS and Linux and opens your existing [Performous](https://performous.org/) song folders.

Sing solo or with friends, follow the highlighted lyrics and switch between vocal
and instrumental tracks. Guests can browse your songs and queue requests from
their phones. There’s no scoring, and you don’t need a microphone.

[Download Karaokous](https://github.com/OliBomby/Karaokous/releases/latest) ·
[Changelog](https://github.com/OliBomby/Karaokous/releases) ·
[Start singing](#start-singing) ·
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
2. **Find a song.** Choose **Perform**. Type to search, then use **← / →** to select a song.
3. **Press Enter** to sing. For a duet or group song, choose **Start** for all voices or highlight a singer and press **Enter** for just that part. In a duet, use **↑ / ↓** to move between the two names. After five seconds without input, all voices start automatically. Moving the cursor stops the timer.

![Karaokous highlighting the current lyric with the next line underneath](.github/images/stage.png)

**No songs showing up?** No songs are included. Each recording needs a file with timed lyrics. Keep the audio alongside an UltraStar text file, a SingStar melody XML file, or a Frets on Fire `song.ini` with vocal MIDI. Press **Ctrl+R** in the browser to rescan.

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
| Ctrl+S | Toggle the guide tone |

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
| F4 | Toggle jukebox mode. Use ↑ / ↓ to seek |

**F11** or **Alt+Enter** toggles fullscreen. **Ctrl+↑ / ↓** changes music volume during a song and menu volume while browsing. **Print Screen** or **Ctrl+F12** saves a screenshot in your profile folder.

The main menu and Configure share the theme’s music. Press **Ctrl+P** to pause or resume it.

## Sing without the lead vocal

- **Ctrl+V** mutes or restores a separate vocal track. **Ctrl+C** reduces centered vocals on a stereo recording. This can also affect instruments.
- **Ctrl+B** during playback switches between mixes. To use your own, place a file such as `Song-instrumental.ogg` next to the original. Its duration must match within two seconds.
- **Ctrl+Shift+B** in the browser or during playback looks for an existing mix or creates one. When it’s ready, press **Ctrl+B** during playback to hear it.

The first time you create a mix, Karaokous downloads the tools and model. Your audio stays on your computer. Choose **MDX-Net HQ 3** (about 67 MB) or **BS-RoFormer** (about 645 MB, needs several GB of memory) under **Configure → Audio**. The new mix is saved beside the original.

## Settings and themes

| Configure | Game |
| --- | --- |
| ![The five settings sections](.github/images/configure.png) | ![Lyric settings in the Game menu](.github/images/game.png) |

Use **↑ / ↓** to choose an option and **← / →** to change it. Press **Ctrl+S** to save and look for **Settings saved**. **Ctrl+R** resets the selected option and **Esc** goes back.

- **Game** changes the theme, lyrics, autoplay, playlist timing and guest access.
  - **Lyric font size** adjusts both the current and upcoming lines from 50% to 200% in 10% steps. At 100%, the lyrics use the theme’s original size. The player still fits the lines to the space available for each singer.
  - **Lyric jump** defaults to **Gaps only**, which lifts the first syllable after a pause of at least 1.5 seconds. Choose **Every syllable** to lift each syllable before its cue, or **Off** to disable the jump.
  - **Lyric jump height** sets the lift from 1 to 100 pixels in one-pixel steps. The default is 5 pixels.
- **Graphic** selects the display, fullscreen mode and video options.
- **Audio Devices** selects the playback device. **Ctrl+R** selects the system default. **Enter** saves the choice for the next song and **Esc** cancels.
- **Audio** has separate **Menu volume** (menu music, previews and jukebox) and **Music volume** (singing) controls. You can also configure song previews, vocal removal and volume normalization. **Write ReplayGain tags to files** is off by default. Turning it on lets Karaokous modify your audio files.
- **Paths** adds or removes song folders. Saving with **Ctrl+S** scans changed folders while you stay in the menu. **Backspace** goes up one level. On Windows, press **Backspace** at the root of a drive or select **.. (Drives)** to switch drives.

Karaokous keeps its settings, favorites, queue and screenshots in its own profile folder. Take a screenshot to see the full path briefly on screen. To install a custom theme, put its files in `themes/MyTheme` inside that folder, then select **MyTheme** under **Configure → Game → Theme**.

[GPL version 2 or later](LICENSE.md) · [Credits and third-party notices](NOTICE.md) · [Contributing](https://github.com/OliBomby/Karaokous/blob/main/CONTRIBUTING.md)
