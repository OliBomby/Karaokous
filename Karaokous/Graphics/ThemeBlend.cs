using SkiaSharp;

namespace Karaokous;

/// <summary>Converts theme blending values to the color space used by the stage.</summary>
/// <remarks>
/// The original fading shadow uses division by 255, truncating both terms.
/// Ordinary sprites can use Skia's fast source-over blend (division by 256).
/// </remarks>
internal static class ThemeBlend
{
    /// <summary>
    /// Creates a Skia paint that preserves the theme’s integer rounding when a shadow fades.
    /// </summary>
    public static SKPaint FadingShadow()
    {
        using var effect = SKRuntimeEffect.CreateBlender("""
            half4 main(half4 src, half4 dst) {
                float remaining = 255 - floor(src.a * 255 + 0.5);
                float3 color = floor(floor(dst.rgb * 255 + 0.5) * remaining / 255.0);
                return half4(src.rgb + color / 255, 1);
            }
            """, out var error);

        using var blender = effect?.ToBlender() ?? throw new InvalidOperationException(error);

        return new SKPaint { Blender = blender };
    }
}
