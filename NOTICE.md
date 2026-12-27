Karaokous is a C# adaptation of Performous. It uses the artwork, menu music, fonts, browser client and
karaoke algorithms from Performous (Rust Edition), revision 64cad86d1.
The Rust worker adapts its playback/separation code, including the MDX and
BS-RoFormer transforms, graph rewrites, adapter selection and reference tests.
See LICENSE.md, Authors.txt, license/ and the individual theme credits.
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
See [Avalonia](license/Avalonia.txt) and [ANGLE](license/ANGLE.txt) for their licenses.

The menu view models use [CommunityToolkit.Mvvm](license/CommunityToolkit.Mvvm.md).
See its [third-party notices](license/CommunityToolkit.Notices.txt).

Dependencies include SDL2, ppy.SDL2-CS, DryWetMIDI, TagLibSharp, QRCoder,
ort, prost, rustfft and the Windows bindings. The release includes FFmpeg.
Package versions are
recorded in src/packages.lock.json and worker/Cargo.lock.

Graphics use SkiaSharp, HarfBuzzSharp, RichTextKit and Svg.Skia. Fallback
fonts include [DejaVu Sans](https://dejavu-fonts.github.io/) regular and bold
and [Noto Sans CJK](https://github.com/notofonts/noto-cjk/tree/f8d157532fbfaeda587e826d4cd5b21a49186f7c/Sans/OTC)
regular. See license/DejaVu.txt and license/NotoSansCJK.txt.

FFMpegCore handles media inspection and OggVorbisEncoder writes the exported
mixes. Releases include the unmodified FFmpeg and ffprobe executables from
[Shaka n8.1.2-2](https://github.com/shaka-project/static-ffmpeg-binaries/releases/tag/n8.1.2-2)
under GPLv3 or later. See license/GPL-3.0.txt,
[FFmpeg n8.1.2 source](https://github.com/FFmpeg/FFmpeg/tree/n8.1.2)
and the [build scripts and dependency sources](https://github.com/shaka-project/static-ffmpeg-binaries/tree/n8.1.2-2).
