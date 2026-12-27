This C# adaptation of Performous uses the artwork, fonts, browser client and
karaoke algorithms from Performous (Rust Edition), revision 64cad86d1.
The Rust worker adapts its playback/separation code, including the MDX and
BS-RoFormer transforms, graph rewrites, adapter selection and reference tests.
See LICENSE.md, Authors.txt, license/ and the individual theme credits.
Third-party assets and libraries retain their own licenses.

The optional local separation feature downloads [ONNX Runtime](https://onnxruntime.ai/),
[DirectML on Windows](https://www.nuget.org/packages/Microsoft.AI.DirectML/1.15.4),
and [UVR MDX-Net Inst HQ 3 by Anjok07 and aufr33](https://github.com/Anjok07/ultimatevocalremovergui)
or [ViperX BS-RoFormer EP317, exported by xycld and packaged by clementoeee](https://huggingface.co/clementoeee/bs-roformer-ep317-onnx).
The model files are separate downloads. Consult their respective terms.

Dependencies include SDL2, ppy.SDL2-CS, DryWetMIDI, TagLibSharp, QRCoder,
ort, prost, rustfft and the Windows bindings. The host supplies FFmpeg,
Pango, Cairo, GDK-Pixbuf, librsvg and Fontconfig. Package versions are
recorded in src/packages.lock.json and worker/Cargo.lock.
