# Make and share song charts

A chart tells [Karaokous](README.md) what to sing and when. For your own library, you can start with a recording and a [plain text LRC file](#make-a-local-chart). To contribute to [kara.moe](https://kara.moe/), start with [ASS in Aegisub](#make-a-karaoke-mugen-chart).

## Make a local chart

1. Put a recording in a song folder, for example `Studio - Sample.mp4`. Audio files such as MP3 and Ogg work too.
2. Save the following text as `Studio - Sample.lrc` in the same folder. Replace the sample words and times with your own.

   ```text
   [00:02.00]One, two
   [00:04.00]Three, <00:05.00>four
   [00:06.00]
   ```

3. Drag the folder onto Karaokous and open **Perform**. Search for `Sample` and press **Enter**.

Square brackets mark the start of each line in minutes and seconds. Angle brackets mark individual words. Here, “Three” starts at four seconds, “four” starts at five, and the empty timestamp ends the line at six.

Karaokous scans subfolders in place. Matching filenames tell it which recording to play. If the names differ, it looks for a single main recording in the folder. The `Artist - Title` filename supplies missing song details.

## Make a Karaoke Mugen chart

If you plan to submit to kara.moe, check its [song catalog](https://kara.moe/), works in progress and [submission rules](https://gitlab.com/kara.moe/karaokebase/-/wikis/home) before you start.

1. Open the template from the [Karaoke Mugen timing guide](https://docs.karaokes.moe/contrib-guide/create-karaoke/karaoke/) in [Aegisub](https://aegisub.org/). Save a copy as `Studio - Sample.ass` beside your recording.
2. Load the exact recording you’ll share. Enter one phrase per line and use the audio waveform to set each line’s start and end.
3. In Aegisub’s karaoke mode, split the words into syllables. Move each boundary to the start of the next syllable and replay the line to check it. Assign [singer parts](#singer-parts) for duets and group songs.
4. Choose **Automation → Apply karaoke template** and save. Keep both the `karaoke` source comments and the generated `fx` dialogue. Karaokous reads the source timing, while subtitle players display the dialogue.

### Test your chart

Drag the folder onto Karaokous or add it under **Configure → Paths**. In **Perform**, choose **Local** if the **Source** row is visible. Press **Ctrl+R** to rescan after adding files.

- While singing, press **Ctrl+Shift+R** to reload edits at the current position or **Ctrl+R** to restart. Check the first and last lines for timing drift.
- For a group song, try **Start** for all voices, then play each part separately to check shared lines.
- With all voices selected, press **F8** to compare the **Karaokous** layout with the original ASS or SSA **Subtitles**. This requires visible dialogue. Individual parts always use the Karaokous layout.

If the timing only works with a playback adjustment, fix it in the chart before sharing. **F7** resets the song’s timing correction.

### Submit to kara.moe

Adding a folder or connecting a repository only changes your own library. To publish a chart, use the repository’s submission form.

1. Open the [kara.moe submission form](https://kara.moe/import) and review its terms. Upload the recording you tested and its `.ass` file. Only share material you have permission to distribute.
2. For an alternate version, select the parent song. Enter the title, language and relevant singer, band or series tags. For a title in a non-Latin script, add the romanized title and make it the default.
3. Credit the chart author under **Karaoke created by**, add any notes for the reviewers and choose **Send karaoke**. The kara.moe team reviews submissions before publication.
4. Once published, use **Configure → Repositories → Update catalogs** with `kara.moe` connected. Search for the song in **Perform**. If you’ve filtered out repository songs, set **Source** to **All**.

## Supported formats

| Format | What to include |
| --- | --- |
| LRC (`.lrc`) | Line timestamps and optional word timestamps. |
| ASS / SSA (`.ass`, `.ssa`) | Timed dialogue or karaoke syllables. Karaoke Mugen manifests use ASS. |
| Music TTML (`.ttml`) | Timed spans, singer names, backing vocals and optional pronunciation or translation text. |
| UltraStar (`.txt`) | Timed notes and lyrics. Player markers assign singers and shared lines. |
| Karaoke Builder Studio (`.kbp`) | Synchronized `PAGEV2` lines and a companion recording. Static captions and page graphics are skipped. |
| KaraFun (`.kfn`) | Unprotected KFNB or ZIP projects with synchronized `Song.ini` lyrics and embedded media. Encrypted projects and compressed KFNB entries are unsupported. |
| SingStar / Frets on Fire | SingStar melody XML or Frets on Fire `song.ini` and vocal MIDI alongside the recording. |

For audio-only songs, Karaokous can use embedded artwork as the cover and background. A chart’s own background takes priority.

### Instrumental versions

Put a matching instrumental beside the recording, for example `Song.ogg` and `Song-instrumental.ogg`. Their durations must match within two seconds. Press **Ctrl+B** while singing to switch mixes.

**Ctrl+Shift+B** in the browser or during playback finds an existing mix or creates one locally. For local UltraStar and standalone ASS or SSA songs, Karaokous also writes a companion chart such as `Song.off-vocal.ass`. It keeps the original video and leaves existing charts intact.

## ASS and SSA details

Karaokous reads [karaoke tags](https://aegisub.org/docs/latest/ass_tags/) in hundredths of a second. It supports `\k`, `\K`, `\kf`, `\ko` and `\kt`. Without karaoke tags, the dialogue times control the whole line.

### Singer parts

- Give each singer a consistent **Actor** name, or use numbered styles such as `[Voice 1]`, `[Voice 2]` and `[Voice 1&2]`. The last one assigns a line to both voices.
- With no actor, Mugen’s `[Up]` and `[Down]` lines belong to everyone. A style such as `[Up] - Alex` assigns a solo. Consistent singer and furigana styles can resolve conflicting actor names.
- If the chart includes a singer legend, keep symbols consistent across solo and choir lines. A line marked ♣ ♦ belongs to both singers.
- Karaokous treats consecutive `Choir` lines as a shared chorus when at least two lines cover three seconds of singing with little overlap with the leads. Short or overlapping responses keep a separate part.

Karaokous may shorten a final hold by up to half a second when the next line starts early. Syllable start times stay the same.

### Readings and translations

Use `base|reading` for the first syllable and `#|continuation` for the next. In this example, the empty `{\k100}` gives a one-second lead-in. The two readings above 空 then light up for half a second each.

```ass
[Events]
Format: Layer, Start, End, Style, Name, MarginL, MarginR, MarginV, Effect, Text
Dialogue: 0,0:00:01.00,0:00:03.00,Default,Lead,0,0,0,,{\k100}{\kf50}空|そ{\kf50}#|ら
```

For Mugen source comments, these optional **Effect** values add romanization and translation in **Karaokous** mode. Match the original start, end, style and actor for `romanization`. A `translation:en` caption can have its own timing. Replace `en` with the desired language code.

```ass
Comment: 0,0:00:01.00,0:00:03.00,Lead,Lead,0,0,0,karaoke,{\k100}空|そ{\k100}#|ら
Comment: 0,0:00:01.00,0:00:03.00,Lead,Lead,0,0,0,romanization,{\k100}so{\k100}ra
Comment: 0,0:00:01.00,0:00:03.00,Caption,,0,0,0,translation:en,Sky
```

**Subtitles** mode uses [libass](https://github.com/libass/libass) to display the original dialogue, including positioning, animations, drawings and embedded fonts. Put extra fonts in a `fonts` folder beside a standalone chart or in the Mugen repository root.

## Music TTML details

Save this example as `Studio - Sample.ttml` beside `Studio - Sample.mp4`. It times the two readings of 空 separately. Enable **Lyrics → Pronunciation → Romanization below** to see the Latin reading.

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

- Assign singers with `ttm:agent`. A `ttm:name` with `type="alias"` can hold a single singer symbol such as ★ alongside the full name.
- Use `ttm:role="x-bg"` for backing vocals and `ttm:role="x-roman"` for romanization.
- Use an inline `x-translation` span with `xml:lang` or a translation in keyed metadata. For independent timing, use a separate `p` with `ttm:role="x-translation"`, `xml:lang`, `begin` and `end`.

## Local Karaoke Mugen repositories

For a personal repository, use [Karaoke Mugen’s System Panel](https://docs.karaokes.moe/contrib-guide/manage/) to import songs and generate the `.kara.json` manifests. In Karaokous, add the parent folder under **Configure → Paths**. A typical library looks like this.

```text
repos/kara.moe/
  json/
    karaokes/sample.kara.json
    lyrics/sample.ass
    tags/singer.tag.json
  medias/sample.mp4
```

- The manifest selects the default recording and subtitle by filename. The names can differ. Keep `tags` for artist names and other metadata. Karaokous also accepts this layout without the `json` level or a loose manifest beside its files.
- For a `.karabundle.json`, keep the manifest, recording and ASS file together. If the subtitle’s UUID filename is missing, Karaokous also looks for an ASS file named after the bundle’s `songname`.
- If a local and remote song share the same valid `data.kid` UUID, **All** lists one entry and Karaokous plays the local copy. Give distinct charts their own IDs. When checking a published version, keep in mind that even **Remote** prefers a matching local copy.
