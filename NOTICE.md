This C# adaptation of Performous uses the artwork, fonts, browser client and
karaoke algorithms from Performous (Rust Edition), revision 64cad86d1.
See LICENSE.md, Authors.txt, license/ and the individual theme credits.
Third-party assets and libraries retain their own licenses.

The optional local separation feature downloads [ONNX Runtime](https://onnxruntime.ai/),
[UVR MDX-Net Inst HQ 3 by Anjok07 and aufr33](https://github.com/Anjok07/ultimatevocalremovergui)
or [ViperX BS-RoFormer EP317, exported by xycld and packaged by clementoeee](https://huggingface.co/clementoeee/bs-roformer-ep317-onnx).
The model files are separate downloads. Consult their respective terms.

Dependencies include SDL2, ppy.SDL2-CS, DryWetMIDI, Math.NET Numerics,
TagLibSharp, Microsoft.ML.OnnxRuntime.Managed and QRCoder. The host supplies
FFmpeg, Pango, Cairo, GDK-Pixbuf, librsvg and Fontconfig. Package versions
are recorded in src/packages.lock.json.
