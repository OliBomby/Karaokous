using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using Avalonia;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using SkiaSharp;

[assembly: AvaloniaTestApplication(typeof(Karaokous.Tests.TestApplication))]

namespace Karaokous.Tests;

internal class TestApplication
{
    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<Application>()
        .UseSkia()
        .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false, Fps = 1 });
}

/// <summary>Exercises the real playback renderer and the AXAML menus at reproducible times.</summary>
public sealed class VisualTests
{
    [Fact]
    public void PlaybackFrames()
    {
        using var profile = new TestProfile();
        string folder = CaptureFolder("frames");
        Frames.Capture(folder, profile.Temp.FullName);
        Compare(folder, "frames");
    }

    [AvaloniaFact]
    public void MenuScreens()
    {
        using var profile = new TestProfile();
        string folder = CaptureFolder("menus");
        MenuFrames.Capture(folder, profile.Songs);
        Compare(folder, "menus");
    }

    static string CaptureFolder(string suite)
    {
        string root = Environment.GetEnvironmentVariable("KARAOKOUS_CAPTURES")
            ?? Path.Combine(AppContext.BaseDirectory, "captures");

        return Path.GetFullPath(Path.Combine(root, suite));
    }

    static void Compare(string folder, string suite)
    {
        string baseline = Path.Combine(AppContext.BaseDirectory, "Visual", $"{suite}-linux-x64.json");
        var expected = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(baseline))!;
        var actual = new SortedDictionary<string, string>(StringComparer.Ordinal);
        var differences = new List<string>();

        // Other platforms use different font rasterizers. Still check the complete
        // set of filenames and decode every image, even there.
        bool comparePixels = OperatingSystem.IsLinux() && RuntimeInformation.ProcessArchitecture == Architecture.X64;
        foreach (string file in Directory.EnumerateFiles(folder, "*.png"))
        {
            string name = Path.GetFileName(file);
            using var image = SKBitmap.Decode(file);
            Assert.NotNull(image);

            string hash = Fingerprint(image);
            actual.Add(name, hash);

            if (comparePixels && expected.GetValueOrDefault(name) != hash)
            {
                differences.Add(name);
                SaveDifference(image, suite, name, folder);
            }
        }

        string manifest = JsonSerializer.Serialize(actual, new JsonSerializerOptions { WriteIndented = true });
        File.WriteAllText(folder + ".json", manifest + "\n");

        Assert.Equal(expected.Keys.Order(), actual.Keys.Order());
        Assert.True(differences.Count == 0,
            $"Changed images in {folder}\n{string.Join(Environment.NewLine, differences)}");
    }

    // Hash RGB values in row order. PNG compression and metadata vary by encoder.
    static string Fingerprint(SKBitmap image)
    {
        var rgb = new byte[image.Width * image.Height * 3];
        int offset = 0;
        foreach (var color in image.Pixels)
        {
            rgb[offset++] = color.Red;
            rgb[offset++] = color.Green;
            rgb[offset++] = color.Blue;
        }

        return $"{image.Width}x{image.Height} {Convert.ToHexStringLower(SHA256.HashData(rgb))}";
    }

    static void SaveDifference(SKBitmap actual, string suite, string name, string folder)
    {
        if (Environment.GetEnvironmentVariable("KARAOKOUS_REFERENCE") is not { } root)
            return;

        using var reference = SKBitmap.Decode(Path.Combine(root, suite, name));
        if (reference == null || reference.Width != actual.Width || reference.Height != actual.Height)
            return;

        var pixels = actual.Pixels;
        var before = reference.Pixels;
        for (int i = 0; i < pixels.Length; i++)
            pixels[i] = pixels[i] == before[i] ? SKColors.Black : SKColors.Magenta;

        using var mask = new SKBitmap(actual.Width, actual.Height);
        mask.Pixels = pixels;

        string path = Directory.CreateDirectory(Path.Combine(folder, "differences")).FullName;
        using var output = File.Create(Path.Combine(path, name));
        mask.Encode(output, SKEncodedImageFormat.Png, 100);
    }
}
