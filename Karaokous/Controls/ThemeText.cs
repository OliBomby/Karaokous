using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace Karaokous;

/// <summary>Measures and draws a shaped theme label as an Avalonia control.</summary>
/// <remarks>
/// The SVG themes need both inner and outer strokes and their own fallback
/// fonts. This control measures one line of shaped text, like a TextBlock.
/// Layout, opacity, hit testing and button interaction belong to Avalonia.
/// </remarks>
internal sealed class ThemeText : Control
{
    public static readonly AttachedProperty<MenuTheme?> PaletteProperty =
        AvaloniaProperty.RegisterAttached<ThemeText, Control, MenuTheme?>("Palette", inherits: true);

    public static MenuTheme? GetPalette(Control control) => control.GetValue(PaletteProperty);
    public static void SetPalette(Control control, MenuTheme? value) => control.SetValue(PaletteProperty, value);

    public static readonly StyledProperty<string?> TextProperty =
        AvaloniaProperty.Register<ThemeText, string?>(nameof(Text));

    /// <summary>Avalonia binding for the mark next to a singer's name.</summary>
    public static readonly StyledProperty<string?> SymbolProperty =
        AvaloniaProperty.Register<ThemeText, string?>(nameof(Symbol));

    /// <summary>Avalonia binding for a per-label fill override.</summary>
    public static readonly StyledProperty<System.Drawing.Color?> TextColorProperty =
        AvaloniaProperty.Register<ThemeText, System.Drawing.Color?>(nameof(TextColor));
    public static readonly StyledProperty<string> FaceProperty =
        AvaloniaProperty.Register<ThemeText, string>(nameof(Face), "mainmenu_comment");
    public static readonly StyledProperty<double> ZoomProperty =
        AvaloniaProperty.Register<ThemeText, double>(nameof(Zoom), 1);

    /// <summary>Avalonia binding for the single-line contrast mask.</summary>
    public static readonly StyledProperty<bool> LyricShadowProperty =
        AvaloniaProperty.Register<ThemeText, bool>(nameof(LyricShadow));
    public static readonly StyledProperty<TextAlignment> AlignmentProperty =
        AvaloniaProperty.Register<ThemeText, TextAlignment>(nameof(Alignment));

    public string? Text { get => GetValue(TextProperty); set => SetValue(TextProperty, value); }

    /// <summary>Optional singer mark rendered alongside the text.</summary>
    public string? Symbol { get => GetValue(SymbolProperty); set => SetValue(SymbolProperty, value); }

    /// <summary>Optional fill override for a singer's label.</summary>
    public System.Drawing.Color? TextColor { get => GetValue(TextColorProperty); set => SetValue(TextColorProperty, value); }
    public string Face { get => GetValue(FaceProperty); set => SetValue(FaceProperty, value); }
    public double Zoom { get => GetValue(ZoomProperty); set => SetValue(ZoomProperty, value); }

    /// <summary>Whether to draw the lyric contrast mask behind this label.</summary>
    public bool LyricShadow { get => GetValue(LyricShadowProperty); set => SetValue(LyricShadowProperty, value); }
    public TextAlignment Alignment { get => GetValue(AlignmentProperty); set => SetValue(AlignmentProperty, value); }

    /// <summary>Prepares the control for measuring and drawing theme text.</summary>
    static ThemeText()
    {
        AffectsMeasure<ThemeText>(PaletteProperty, TextProperty, SymbolProperty, FaceProperty, ZoomProperty);
        AffectsRender<ThemeText>(PaletteProperty, TextProperty, SymbolProperty, TextColorProperty, FaceProperty,
            ZoomProperty, AlignmentProperty, LyricShadowProperty);
    }

    /// <summary>Resolves the text, font and style against the inherited palette.</summary>
    MenuTheme.Ink? Ink => string.IsNullOrEmpty(Text) ? null : GetValue(PaletteProperty)?.Label(Face, Text, TextColor, Symbol);

    protected override Size MeasureOverride(Size availableSize)
    {
        if (Ink is not { } ink)
            return default;

        return new Size(ink.Advance * Zoom, ink.Height * Zoom);
    }

    /// <summary>Draws the shaped label and any requested shadow inside the control.</summary>
    /// <param name="context">Avalonia drawing context for the current pass.</param>
    public override void Render(DrawingContext context)
    {
        if (Ink is not { } ink || ink.Advance <= 0)
            return;

        double scale = Math.Min(Zoom, Math.Min(Bounds.Width / ink.Advance, Bounds.Height / ink.Height));
        double remaining = Bounds.Width - ink.Advance * scale;
        double x = Alignment switch
        {
            TextAlignment.Center => remaining / 2,
            TextAlignment.Right => remaining,
            _ => 0
        };

        if (LyricShadow && GetPalette(this) is { } theme && ink.Height > 0)
        {
            // Fit the feathered edges to the rendered line, including long messages
            // that have been scaled down to fit the window.
            double shadowScale = ink.Height * scale / LyricLayout.RowSpacing;
            double inset = Shadow.SideInset * shadowScale;
            double shadowHeight = Shadow.SingleLineHeight * shadowScale;
            var mask = theme.NoticeShadow(ink.Advance * LyricLayout.RowSpacing / ink.Height, singleLine: true);
            context.DrawImage(mask, new Rect(x - inset, (Bounds.Height - shadowHeight) / 2,
                ink.Advance * scale + 2 * inset, shadowHeight));
        }

        // Let italics and outlines extend past the text advance.
        double pad = ink.Padding * scale;
        double width = ink.Advance * scale + 2 * pad;
        double height = ink.Height * scale + 2 * pad;
        var bounds = new Rect(x - pad, (Bounds.Height - height) / 2, width, height);

        context.DrawImage(ink.Image, Snap(bounds));
    }

    /// <summary>Aligns menu text to the device pixel grid at the current display scale.</summary>
    Rect Snap(Rect bounds)
    {
        if (TopLevel.GetTopLevel(this) is not { } root ||
            this.TransformToVisual(root) is not { } transform)
            return bounds;

        double scale = transform.M11 * root.RenderScaling;

        if (scale <= 0)
            return bounds;

        var origin = transform.Transform(bounds.Position) * root.RenderScaling;
        double x = bounds.X + (Math.Truncate(origin.X) - origin.X) / scale;
        double y = bounds.Y + (Math.Truncate(origin.Y) - origin.Y) / scale;

        return new Rect(x, y, Math.Truncate(bounds.Width * scale) / scale,
            Math.Truncate(bounds.Height * scale) / scale);
    }
}
