using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using Avalonia;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using SkiaSharp;

[assembly: AvaloniaTestApplication(typeof(Karaokous.Tests.TestApplication))]

namespace Karaokous.Tests;

/// <summary>Bootstraps real Skia drawing on an isolated Avalonia test dispatcher.</summary>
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
        string folder = Path.Combine(profile.Temp.FullName, "frames");
        Frames.Capture(folder, profile.Temp.FullName);
        Compare(folder);
    }

    [AvaloniaFact]
    public async Task MenuScreens()
    {
        using var profile = new TestProfile();
        string folder = Path.Combine(profile.Temp.FullName, "menus");
        await MenuFrames.Capture(folder, profile.Songs);
        Compare(folder);
    }

    // Compare only files produced by this run. An old screenshot in the
    // output folder must never hide a missing capture.
    static void Compare(string folder)
    {
        string suite = Path.GetFileName(folder);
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

        string? output = Environment.GetEnvironmentVariable("KARAOKOUS_CAPTURES");
        if (differences.Count > 0 || !expected.Keys.Order().SequenceEqual(actual.Keys.Order()))
            output ??= Path.Combine(AppContext.BaseDirectory, "captures");

        if (output != null)
            Export(folder, Path.Combine(output, suite), actual);

        Assert.Equal(expected.Keys.Order(), actual.Keys.Order());
        Assert.True(differences.Count == 0,
            $"Changed images in {output}\n{string.Join(Environment.NewLine, differences)}");
    }

    static void Export(string source, string destination, SortedDictionary<string, string> hashes)
    {
        Directory.CreateDirectory(destination);

        foreach (string file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
        {
            string target = Path.Combine(destination, Path.GetRelativePath(source, file));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(file, target, overwrite: true);
        }

        string manifest = JsonSerializer.Serialize(hashes, new JsonSerializerOptions { WriteIndented = true });
        File.WriteAllText(destination + ".json", manifest + "\n");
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

        string path = Path.Combine(root, suite, name);
        if (!File.Exists(path))
            return;

        using var reference = SKBitmap.Decode(path);

        if (reference == null || reference.Width != actual.Width || reference.Height != actual.Height)
            return;

        var pixels = actual.Pixels;
        var before = reference.Pixels;

        for (int i = 0; i < pixels.Length; i++)
            pixels[i] = pixels[i] == before[i] ? SKColors.Black : SKColors.Magenta;

        using var mask = new SKBitmap(actual.Width, actual.Height);
        mask.Pixels = pixels;

        string differences = Directory.CreateDirectory(Path.Combine(folder, "differences")).FullName;
        using var output = File.Create(Path.Combine(differences, name));

        mask.Encode(output, SKEncodedImageFormat.Png, 100);
    }
}
