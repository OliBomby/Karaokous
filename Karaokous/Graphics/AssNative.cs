using System.Runtime.InteropServices;

namespace Karaokous;

/// <summary>The stable libass C interface. The bundled avfilter library exports libass directly.</summary>
internal static unsafe class AssNative
{
    const string Library = "KaraokousAss";
    const CallingConvention Cdecl = CallingConvention.Cdecl;

    static AssNative()
    {
        var handle = new Lazy<nint>(Load);
        NativeLibrary.SetDllImportResolver(typeof(AssNative).Assembly,
            (name, _, _) => name == Library ? handle.Value : 0);
    }

    static nint Load()
    {
        string file = OperatingSystem.IsWindows() ? "avfilter-12.dll" :
            OperatingSystem.IsMacOS() ? "libavfilter.12.dylib" : "libavfilter.so.12";
        if (NativeLibrary.TryLoad(Path.Combine(AppContext.BaseDirectory, file), out nint library))
            return library;

        // Some Linux distributions have an older glibc than the bundled runtime.
        return NativeLibrary.Load(OperatingSystem.IsWindows() ? "libass-9.dll" :
            OperatingSystem.IsMacOS() ? "libass.9.dylib" : "libass.so.9");
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct Image
    {
        public int Width, Height, Stride;
        public byte* Bitmap;
        public uint Color;
        public int X, Y;
        public Image* Next;
    }

    [DllImport(Library, CallingConvention = Cdecl)]
    internal static extern nint ass_library_init();
    [DllImport(Library, CallingConvention = Cdecl)]
    internal static extern void ass_library_done(nint library);
    [DllImport(Library, CallingConvention = Cdecl)]
    internal static extern void ass_set_extract_fonts(nint library, int extract);
    [DllImport(Library, CallingConvention = Cdecl)]
    internal static extern void ass_set_fonts_dir(nint library, [MarshalAs(UnmanagedType.LPUTF8Str)] string folder);
    [DllImport(Library, CallingConvention = Cdecl)]
    internal static extern nint ass_renderer_init(nint library);
    [DllImport(Library, CallingConvention = Cdecl)]
    internal static extern void ass_renderer_done(nint renderer);
    [DllImport(Library, CallingConvention = Cdecl)]
    internal static extern void ass_set_fonts(nint renderer, [MarshalAs(UnmanagedType.LPUTF8Str)] string? font,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string family, int provider, nint config, int update);
    [DllImport(Library, CallingConvention = Cdecl)]
    internal static extern void ass_set_frame_size(nint renderer, int width, int height);
    [DllImport(Library, CallingConvention = Cdecl)]
    internal static extern nint ass_read_memory(nint library, byte[] data, nuint length, nint codepage);
    [DllImport(Library, CallingConvention = Cdecl)]
    internal static extern void ass_free_track(nint track);
    [DllImport(Library, CallingConvention = Cdecl)]
    internal static extern Image* ass_render_frame(nint renderer, nint track, long milliseconds, out int changed);
}
