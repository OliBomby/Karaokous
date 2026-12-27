using System.Runtime.InteropServices;

namespace Karaoke;

// Only this file knows the platform library names and C signatures.
internal static class Native
{
    [DllImport("SDL2")] internal static extern void SDL_free(nint ptr);
    const string Cairo = "cairo";
    const string Pango = "pango-1.0";
    const string PangoCairo = "pangocairo-1.0";
    const string Svg = "rsvg-2";
    const string Pix = "gdk_pixbuf-2.0";

    public static void Register()
    {
        NativeLibrary.SetDllImportResolver(typeof(Native).Assembly, (name, assembly, search) =>
        {
            var version = name switch
            {
                Cairo or Svg => 2,
                "fontconfig" => 1,
                _ => 0
            };
            var filename = OperatingSystem.IsWindows() ? $"lib{name}-{version}.dll" :
                OperatingSystem.IsMacOS() ? $"lib{name}.{version}.dylib" : $"lib{name}.so.{version}";
            return NativeLibrary.TryLoad(filename, assembly, search, out var lib) ? lib : 0;
        });
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct Rect { public int X, Y, Width, Height; }

    [StructLayout(LayoutKind.Sequential)]
    internal struct Viewport { public double X, Y, Width, Height; }

    [DllImport("gobject-2.0")] internal static extern void g_object_unref(nint obj);
    [DllImport("fontconfig")] internal static extern int FcConfigAppFontAddFile(nint config, [MarshalAs(UnmanagedType.LPUTF8Str)] string file);
    [DllImport(Pix)] internal static extern nint gdk_pixbuf_get_file_info([MarshalAs(UnmanagedType.LPUTF8Str)] string path, out int width, out int height);
    [DllImport(Pix)] internal static extern nint gdk_pixbuf_new_from_file_at_scale([MarshalAs(UnmanagedType.LPUTF8Str)] string path, int width, int height, int preserve, nint error);
    [DllImport(Pix)] internal static extern int gdk_pixbuf_get_width(nint image);
    [DllImport(Pix)] internal static extern int gdk_pixbuf_get_height(nint image);
    [DllImport(Pix)] internal static extern int gdk_pixbuf_get_rowstride(nint image);
    [DllImport(Pix)] internal static extern int gdk_pixbuf_get_n_channels(nint image);
    [DllImport(Pix)] internal static extern nint gdk_pixbuf_get_pixels(nint image);
    [DllImport(Svg)] internal static extern nint rsvg_handle_new_from_file([MarshalAs(UnmanagedType.LPUTF8Str)] string path, nint error);
    [DllImport(Svg)] internal static extern int rsvg_handle_get_intrinsic_size_in_pixels(nint doc, out double width, out double height);
    [DllImport(Svg)] internal static extern int rsvg_handle_render_document(nint doc, nint dc, in Viewport viewport, nint error);

    [DllImport(Cairo)] internal static extern nint cairo_image_surface_create(int format, int width, int height);
    [DllImport(Cairo)] internal static extern nint cairo_image_surface_get_data(nint image);
    [DllImport(Cairo)] internal static extern int cairo_surface_write_to_png(nint surface, [MarshalAs(UnmanagedType.LPUTF8Str)] string name);
    [DllImport(Cairo)] internal static extern void cairo_surface_flush(nint image);
    [DllImport(Cairo)] internal static extern void cairo_surface_mark_dirty(nint image);
    [DllImport(Cairo)] internal static extern void cairo_surface_destroy(nint image);
    [DllImport(Cairo)] internal static extern nint cairo_create(nint image);
    [DllImport(Cairo)] internal static extern void cairo_destroy(nint dc);
    [DllImport(Cairo)] internal static extern void cairo_set_source_rgba(nint dc, double r, double g, double b, double a);
    [DllImport(Cairo)] internal static extern void cairo_set_line_width(nint dc, double width);
    [DllImport(Cairo)] internal static extern void cairo_set_line_join(nint dc, int join);
    [DllImport(Cairo)] internal static extern void cairo_move_to(nint dc, double x, double y);
    [DllImport(Cairo)] internal static extern void cairo_fill_preserve(nint dc);
    [DllImport(Cairo)] internal static extern void cairo_stroke_preserve(nint dc);

    [DllImport(PangoCairo)] internal static extern nint pango_cairo_create_layout(nint dc);
    [DllImport(PangoCairo)] internal static extern void pango_cairo_layout_path(nint dc, nint layout);
    [DllImport(Pango)] internal static extern nint pango_font_description_new();
    [DllImport(Pango)] internal static extern void pango_font_description_free(nint desc);
    [DllImport(Pango)] internal static extern void pango_font_description_set_family(nint desc, [MarshalAs(UnmanagedType.LPUTF8Str)] string family);
    [DllImport(Pango)] internal static extern void pango_font_description_set_weight(nint desc, int weight);
    [DllImport(Pango)] internal static extern void pango_font_description_set_style(nint desc, int style);
    [DllImport(Pango)] internal static extern void pango_font_description_set_absolute_size(nint desc, double size);
    [DllImport(Pango)] internal static extern void pango_layout_set_font_description(nint layout, nint desc);
    [DllImport(Pango)] internal static extern void pango_layout_set_text(nint layout, [MarshalAs(UnmanagedType.LPUTF8Str)] string text, int length);
    [DllImport(Pango)] internal static extern void pango_layout_get_pixel_extents(nint layout, out Rect ink, out Rect logical);
    [DllImport(Pango)] internal static extern void pango_layout_index_to_pos(nint layout, int index, out Rect pos);
    [DllImport(Pango)] internal static extern nint pango_attr_list_new();
    [DllImport(Pango)] internal static extern nint pango_attr_shape_new(in Rect ink, in Rect logical);
    [DllImport(Pango)] internal static extern void pango_attr_list_insert(nint list, nint attr);
    [DllImport(Pango)] internal static extern void pango_layout_set_attributes(nint layout, nint list);
    [DllImport(Pango)] internal static extern void pango_attr_list_unref(nint list);
}
