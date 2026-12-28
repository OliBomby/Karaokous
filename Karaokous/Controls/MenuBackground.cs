using System.Diagnostics;
using Avalonia;
using Avalonia.Animation;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Styling;
using SkiaSharp;

namespace Karaokous;

/// <summary>
/// Animates the theme's background hue independently of the foreground text and artwork.
/// </summary>
internal sealed class MenuBackground : Panel
{
    const int Period = 20_000;
    const int Step = 1_000;

    public static readonly StyledProperty<MenuTheme?> PaletteProperty =
        AvaloniaProperty.Register<MenuBackground, MenuTheme?>(nameof(Palette));

    /// <summary>Theme whose artwork supplies the background layers.</summary>
    public MenuTheme? Palette
    {
        get => GetValue(PaletteProperty);
        set => SetValue(PaletteProperty, value);
    }

    readonly Image current = new() { Stretch = Stretch.UniformToFill };
    readonly Image next = new() { Stretch = Stretch.UniformToFill, Opacity = 0 };
    CancellationTokenSource? active;

    /// <summary>Stacks the two tint layers behind the interactive controls for crossfading.</summary>
    public MenuBackground()
    {
        Children.Add(current);
        Children.Add(next);
        IsHitTestVisible = false;
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);

        if (change.Property == PaletteProperty && IsLoaded)
            Start();
    }

    protected override void OnLoaded(RoutedEventArgs e)
    {
        base.OnLoaded(e);
        Start();
    }

    protected override void OnUnloaded(RoutedEventArgs e)
    {
        Stop();
        base.OnUnloaded(e);
    }

    /// <summary>Stops animation and releases the current image layers.</summary>
    void Stop()
    {
        active?.Cancel();
        active = null;
        Clear(current);
        Clear(next);
    }

    /// <summary>Releases the bitmap held by an inactive background layer.</summary>
    static void Clear(Image layer)
    {
        var bitmap = layer.Source as Bitmap;
        layer.Source = null;
        bitmap?.Dispose();
    }

    /// <summary>Loads the current palette and starts the tint cycle for the attached control.</summary>
    async void Start()
    {
        Stop();

        using var source = Palette?.Load("intro_bg.svg");

        if (source == null)
            return;

        using var run = active = new CancellationTokenSource();
        var clock = Stopwatch.StartNew();
        var fade = new Animation
        {
            // Hold the final opacity until the next image takes its place.
            FillMode = FillMode.Forward,
            Children =
            {
                new KeyFrame { Cue = new Cue(0), Setters = { new Setter(OpacityProperty, 0d) } },
                new KeyFrame { Cue = new Cue(1), Setters = { new Setter(OpacityProperty, 1d) } }
            }
        };

        current.Source = MenuTheme.Copy(source);

        Task fading = Task.CompletedTask;
        long target = Step;

        try
        {
            while (!run.IsCancellationRequested)
            {
                // Filter the following shade during the current transition.
                using var shade = await Task.Run(() => Shade(source, target));

                await fading;

                if (run.IsCancellationRequested)
                    return;

                if (next.Source != null)
                {
                    Clear(current);
                    current.Source = next.Source;
                }

                next.Opacity = 0;
                next.Source = MenuTheme.Copy(shade);

                // Keep the 20-second cycle aligned after a slow frame.
                long now = clock.ElapsedMilliseconds;
                fade.Duration = TimeSpan.FromMilliseconds(Math.Max(1, target - now));
                fading = fade.RunAsync(next, run.Token);
                target = Math.Max(target + Step, (now / Step + 1) * Step);
            }
        }
        catch (OperationCanceledException) when (run.IsCancellationRequested) { }
    }

    /// <summary>
    /// Rotates the hue over a twenty-second cycle while keeping neutral grays unchanged.
    /// </summary>
    /// <param name="source">Untinted theme artwork, which remains unchanged.</param>
    /// <param name="time">Elapsed animation time in milliseconds.</param>
    /// <returns>A new bitmap owned by the caller.</returns>
    internal static SKBitmap Shade(SKBitmap source, long time)
    {
        var (sin, cos) = MathF.SinCos(MathF.Tau * (time % Period) / Period);

        float baseValue = (1 - cos) / 3;
        float offset = sin / MathF.Sqrt(3);
        float a = baseValue + cos, b = baseValue + offset, c = baseValue - offset;
        using var rotate = SKColorFilter.CreateColorMatrix(new float[] {
            a, b, c, 0, 0,
            c, a, b, 0, 0,
            b, c, a, 0, 0,
            0, 0, 0, 1, 0
        });

        using var linear = SKColorFilter.CreateSrgbToLinearGamma();
        using var srgb = SKColorFilter.CreateLinearToSrgbGamma();
        using var hue = SKColorFilter.CreateCompose(rotate, linear);
        using var filter = SKColorFilter.CreateCompose(srgb, hue);
        using var paint = new SKPaint { ColorFilter = filter };
        var image = new SKBitmap(source.Width, source.Height, SKColorType.Bgra8888, SKAlphaType.Opaque);
        using var dc = new SKCanvas(image);

        dc.Clear(SKColors.Black);
        dc.DrawBitmap(source, 0, 0, SKSamplingOptions.Default, paint);

        return image;
    }
}
