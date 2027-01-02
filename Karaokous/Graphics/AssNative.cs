using System.Runtime.InteropServices;

namespace Karaokous;

/// <summary>The stable libass C interface. The bundled avfilter library exports libass directly.</summary>
internal static unsafe class AssNative
{
    const string Library = "KaraokousAss";
    const CallingConvention Cdecl = CallingConvention.Cdecl;

    /// <summary>Registers a lazy resolver for the bundled libass entry points.</summary>
    static AssNative()
    {
        var handle = new Lazy<nint>(Load);
        NativeLibrary.SetDllImportResolver(typeof(AssNative).Assembly,
            (name, _, _) => name == Library ? handle.Value : 0);
    }

    /// <summary>Tries the bundled avfilter library before the system libass installation.</summary>
    /// <returns>Native module handle used to resolve subtitle functions.</returns>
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

    /// <summary>Borrowed coverage mask in a linked list owned by libass until the next render.</summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct Image
    {
        /// <summary>Pixel dimensions and row stride in bytes.</summary>
        public int Width, Height, Stride;

        /// <summary>One coverage byte per pixel.</summary>
        public byte* Bitmap;

        /// <summary>Packed red, green, blue and inverse alpha bytes.</summary>
        public uint Color;

        /// <summary>Destination coordinates in frame pixels.</summary>
        public int X, Y;

        /// <summary>Next mask in compositing order, or null at the end.</summary>
        public Image* Next;
    }

    /// <summary>Starts an isolated libass instance.</summary>
    /// <returns>Library handle, or zero on failure.</returns>
    [DllImport(Library, CallingConvention = Cdecl)]
    internal static extern nint ass_library_init();

    /// <summary>Releases the library after its renderer and tracks.</summary>
    /// <param name="library">Native library handle.</param>
    [DllImport(Library, CallingConvention = Cdecl)]
    internal static extern void ass_library_done(nint library);

    /// <summary>Controls use of fonts embedded in subtitle scripts.</summary>
    /// <param name="library">Native library handle.</param>
    /// <param name="extract">Nonzero to extract embedded fonts.</param>
    [DllImport(Library, CallingConvention = Cdecl)]
    internal static extern void ass_set_extract_fonts(nint library, int extract);

    /// <summary>Adds the chart's font directory to the subtitle font search.</summary>
    /// <param name="library">Native library handle.</param>
    /// <param name="folder">Local directory encoded as UTF-8.</param>
    [DllImport(Library, CallingConvention = Cdecl)]
    internal static extern void ass_set_fonts_dir(nint library, [MarshalAs(UnmanagedType.LPUTF8Str)] string folder);

    /// <summary>Creates a renderer for the supplied library.</summary>
    /// <param name="library">Native library handle.</param>
    /// <returns>Renderer handle, or zero on failure.</returns>
    [DllImport(Library, CallingConvention = Cdecl)]
    internal static extern nint ass_renderer_init(nint library);

    /// <summary>Releases the renderer and its mask buffers.</summary>
    /// <param name="renderer">Native renderer handle.</param>
    [DllImport(Library, CallingConvention = Cdecl)]
    internal static extern void ass_renderer_done(nint renderer);

    /// <summary>Configures font selection before the first frame.</summary>
    /// <param name="renderer">Native renderer handle.</param>
    /// <param name="font">Fallback font path, or null for automatic selection.</param>
    /// <param name="family">Default font family.</param>
    /// <param name="provider">Font provider selection.</param>
    /// <param name="config">Optional native font configuration path.</param>
    /// <param name="update">Nonzero to update the font cache.</param>
    [DllImport(Library, CallingConvention = Cdecl)]
    internal static extern void ass_set_fonts(nint renderer, [MarshalAs(UnmanagedType.LPUTF8Str)] string? font,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string family, int provider, nint config, int update);

    /// <summary>Sets the subtitle output size in pixels.</summary>
    /// <param name="renderer">Native renderer handle.</param>
    /// <param name="width">Frame width.</param>
    /// <param name="height">Frame height.</param>
    [DllImport(Library, CallingConvention = Cdecl)]
    internal static extern void ass_set_frame_size(nint renderer, int width, int height);

    /// <summary>Parses an in-memory subtitle script.</summary>
    /// <param name="library">Native library handle.</param>
    /// <param name="data">Script bytes.</param>
    /// <param name="length">Byte count excluding any terminating null.</param>
    /// <param name="codepage">Optional native character encoding name.</param>
    /// <returns>Track handle, or zero on failure.</returns>
    [DllImport(Library, CallingConvention = Cdecl)]
    internal static extern nint ass_read_memory(nint library, byte[] data, nuint length, nint codepage);

    /// <summary>Releases a parsed subtitle script.</summary>
    /// <param name="track">Parsed subtitle track.</param>
    [DllImport(Library, CallingConvention = Cdecl)]
    internal static extern void ass_free_track(nint track);

    /// <summary>Renders the track at an absolute playback time.</summary>
    /// <param name="renderer">Native renderer handle.</param>
    /// <param name="track">Parsed subtitle track.</param>
    /// <param name="milliseconds">Playback time in milliseconds.</param>
    /// <param name="changed">Nonzero on output when the previous image needs replacing.</param>
    /// <returns>Borrowed mask list, or null for an empty frame.</returns>
    [DllImport(Library, CallingConvention = Cdecl)]
    internal static extern Image* ass_render_frame(nint renderer, nint track, long milliseconds, out int changed);
}
