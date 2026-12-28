# Credits and notices

Karaokous is a C# adaptation of Performous. It uses the artwork, menu music, fonts, browser client and
karaoke algorithms from Performous (Rust Edition), revision 64cad86d1.
The Rust worker adapts its playback/separation code, including the MDX and
BS-RoFormer transforms, graph rewrites, adapter selection and reference tests.
See [the project license](LICENSE.md), [asset licenses](licenses) and the individual theme credits.
Third-party assets and libraries retain their own licenses.

The Karaokous wordmarks use the original themes’ colors and positioning.
The default logo was drawn with [Georgia Bold Italic](https://sourceforge.net/projects/corefonts/files/the%20fonts/final/georgi32.exe/).
The two Performous+ themes use [Arciform by Matt Ellis](https://www.dafontfree.io/arciform-font-free/).
Only the finished artwork is included for those faces. The dark-green
theme uses the bundled NewRocker font.

The optional local separation feature downloads [ONNX Runtime](https://onnxruntime.ai/),
[DirectML on Windows](https://www.nuget.org/packages/Microsoft.AI.DirectML/1.15.4),
and [UVR MDX-Net Inst HQ 3 by Anjok07 and aufr33](https://github.com/Anjok07/ultimatevocalremovergui)
or [ViperX BS-RoFormer EP317, exported by xycld and packaged by clementoeee](https://huggingface.co/clementoeee/bs-roformer-ep317-onnx).
The model files are separate downloads. Consult their respective terms.

The desktop uses [Avalonia](https://avaloniaui.net/) and includes ANGLE on Windows.
See [Avalonia](licenses/Avalonia.txt) and [ANGLE](licenses/ANGLE.txt) for their licenses.

The menu view models use [CommunityToolkit.Mvvm](licenses/CommunityToolkit.Mvvm.md).
See its [third-party notices](licenses/CommunityToolkit.Notices.txt).

Dependencies include SDL2, ppy.SDL2-CS, DryWetMIDI, TagLibSharp, QRCoder,
ort, prost, rustfft and the Windows bindings. The release includes FFmpeg.
Package versions are
recorded in Karaokous/packages.lock.json and worker/Cargo.lock.

Graphics use SkiaSharp, HarfBuzzSharp, RichTextKit and Svg.Skia. Fallback
fonts include [DejaVu Sans](https://dejavu-fonts.github.io/) regular and bold
and [Noto Sans CJK](https://github.com/notofonts/noto-cjk/tree/f8d157532fbfaeda587e826d4cd5b21a49186f7c/Sans/OTC)
regular. See licenses/DejaVu.txt and licenses/NotoSansCJK.txt.

ffprobe handles media inspection and OggVorbisEncoder writes the exported
mixes. Releases include the unmodified FFmpeg and ffprobe executables from
[Shaka n8.1.2-2](https://github.com/shaka-project/static-ffmpeg-binaries/releases/tag/n8.1.2-2)
under GPLv3 or later. See licenses/GPL-3.0.txt,
[FFmpeg n8.1.2 source](https://github.com/FFmpeg/FFmpeg/tree/n8.1.2)
and the [build scripts and dependency sources](https://github.com/shaka-project/static-ffmpeg-binaries/tree/n8.1.2-2).

## Performous credits

The original Performous team credited the following contributors. The roles refer to the upstream project.

```text
ACTIVE DEVELOPERS
-----------------

Vincent Le Ligeour  <yoda-jm at users.sourceforge.net>
	* Original author
	* Core developer

Lasse Kärkkäinen  <tronic+ndrm at trn.iki.fi>
	* Core developer
	* FFT/Analyzer, LibDA and a lot of other things

Tapio Vierros <aave000 at users.sourceforge.net>
	* Core developer
	* Lots of stuff in various areas
	* Overall quality control

Niek Nooijens <https://github.com/nieknooijens>
	* Playlist Support
	* SDL2.0 Port
	* Some minor usability improvements
	* libavresample port with help from Tobix and Elenril (libav-irc channel)
	* Emedded Webserver (with help from Lasse Kärkkäinen)
	* Mobile page design.

Arjan Speiard <https://asgardsings.nl>
	* WebServer features.
		* Autocompletion
		* Localization
		* Structure
		* Set song position
	* Introduced 8 player mode.

Gregorio Litenstein <http://www.fail.cl>
	* macOS builds, fixes and testing.
	* Spanish localization.
	* Very occasional contributions in other areas.
	* A doctor, not an engineer; goddamn it, Jim.


INACTIVE DEVELOPERS
-------------------

No commits for a long time, but their stuff is still used.

Stefan Kristiansson  <stekern at users.sourceforge.net>
	* Core developer

jEsuSdA  <info at jesusda.com>
	* SVG design (the original lima theme)

Tobias Gehrig <tgehrig at users.sourceforge.net>
	* Pre-calculate FFT window patch

Topnob <topnob at users.sourceforge.net>
	* Non-power-of-two texture loading on older hardware
	* Many other fixes
	* SVG design (tux theme)

Jack_MD <jack-md at users.sourceforge.net>
	* OSX build fixes and testing

zarrn <zarrn at users.sourceforge.net>
	* OSX build fixes and testing

knittl <knittl at users.sourceforge.net>
	* Code documentation (Doxygen comments)
	* SVG design

Fabian Fingerle  <fabian at datensalat.eu>
	* Dependency testing

Miguel Sánchez de León Peque <msdeleonpeque at gmail.com>
	* Main menu
	* SVG design

Xaldyz <xaldyz at users.sourceforge.net>
	* Windows build fixes and testing

Markus Raab <ich at markus-raab.org>
	* Hiscore (xml + ultrastar format)

Matti Kemppainen <mpkemppa at users.sf.net>
	* Prototyping dance game

Jaakko Nikkola <jnikkola at users.sourceforge.net>
	* Dance game developer

Fredrik Klasson <scientica at gmail.com>
	* Logging stuff, xml i18n, image loading tweaks


GUEST DEVELOPERS
----------------

These guys have provided some important part for the game, but have never been
directly involved in the project.

Tryad <http://tryad.org/>
	* The menu song (CC-BY-SA 3.0),
	  by john holowach, “\//\\/” (Vavrek), rjmarshall

Oxetti choir <http://www.oxetti.info/>
	* Practice background vocalization (recorded for this project)

Joonas Kerttula / Frets on Fire <http://fretsonfire.sourceforge.net/>
	* SVGs borrowed from FoF under GNU GPL :)


PAST DEVELOPERS
---------------

Cool guys who have contributed to the project in the past, but whose
contributions have been superceded and are no longer part of the distribution.

John Stumpo <stump at jstump.com>
	* Windows compilation scripts

dex7 <dex7 at users.sourceforge.net>
	* Website layout

Jami Pekkanen  <jami.pekkanen at ateco.fi>
	* Cairotosdl and pitchgraph class

Sebastian Sproesser  <sebastian at sproesser.org>
	* Background management
	* Song sync improvement
	* Current position in the track

Matias Holte  <matiasholte at users.sourceforge.net>
	* Screen sing propositions and patchs

Ignacio Casal Quinteiro  <nacho.resa at gmail.com>
	* GStreamer implementation

Sylvain Henry <hsyl20 at yahoo.fr>
	* Long sentence display patch

Olli Salli <osalli at cc.hut.fi>
	* Silky Strings glfw window management, input and graphics

Ville Virkkala <vvirkkal at cc.hut.fi>
	* Silky Strings original MIDI parser
	* Silky Strings game logic

Tuomas Perälä <tuomas.perala at hut.fi>
	* Silky Strings Qt-based launcher
```
