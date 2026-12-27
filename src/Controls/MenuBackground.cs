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

// Home and Configure share this backdrop. Skia prepares one shade ahead
// while Avalonia crossfades the two images on its own animation clock.
internal sealed class MenuBackground : Panel
{
    const int Period = 20_000;
    const int Step = 1_000;

    public static readonly StyledProperty<MenuTheme?> PaletteProperty =
        AvaloniaProperty.Register<MenuBackground, MenuTheme?>(nameof(Palette));

    public MenuTheme? Palette
    {
        get => GetValue(PaletteProperty);
        set => SetValue(PaletteProperty, value);
    }

    readonly Image current = new() { Stretch = Stretch.UniformToFill };
    readonly Image next = new() { Stretch = Stretch.UniformToFill, Opacity = 0 };
    CancellationTokenSource? active;

    public MenuBackground()
    {
        Children.Add(current);
        Children.Add(next);
        IsHitTestVisible = false;
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == PaletteProperty && IsLoaded) Start();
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

    void Stop()
    {
        active?.Cancel();
        active = null;
        Clear(current);
        Clear(next);
    }

    static void Clear(Image layer)
    {
        var bitmap = layer.Source as Bitmap;
        layer.Source = null;
        bitmap?.Dispose();
    }

    async void Start()
    {
        Stop();
        using var source = Palette?.Load("intro_bg.svg");
        if (source == null) return;

        using var run = active = new CancellationTokenSource();
        var clock = Stopwatch.StartNew();
        var fade = new Animation
        {
            Children =
            {
                new KeyFrame { Cue = new Cue(0), Setters = { new Setter(OpacityProperty, 0d) } },
                new KeyFrame { Cue = new Cue(1), Setters = { new Setter(OpacityProperty, 1d) } }
            }
        };

        current.Source = MenuTheme.Copy(source);
        try
        {
            while (!run.IsCancellationRequested)
            {
                // Allow for the time spent filtering and uploading so a full
                // cycle still takes 20 seconds on a slower computer.
                long target = (clock.ElapsedMilliseconds / Step + 1) * Step;
                using var shade = await Task.Run(() => Shade(source, target));
                if (run.IsCancellationRequested) return;

                next.Source = MenuTheme.Copy(shade);
                fade.Duration = TimeSpan.FromMilliseconds(Math.Max(1, target - clock.ElapsedMilliseconds));
                await fade.RunAsync(next, run.Token);
                if (run.IsCancellationRequested) return;

                Clear(current);
                current.Source = next.Source;
                next.Source = null;
            }
        }
        catch (OperationCanceledException) when (run.IsCancellationRequested) { }
    }

    // Rotate around the neutral RGB axis in linear light, just like the
    // original menu shader. The background always sits above a black clear.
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
