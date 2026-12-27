using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace Karaoke;

// Pin both downloads. Never load a cached model or native library without
// verifying it, and publish completed files with an atomic rename.
internal static class ModelFiles
{
    static readonly HttpClient Client = new() { Timeout = TimeSpan.FromHours(1) };
    static string Folder => Path.Combine(Storage.Home, "models");
    static readonly Dictionary<string, string> RuntimeHashes = new()
    {
        ["win-x64"] = "a2323bc49544645b911743052f1edce594e17df1e3423b71468c7386bc902f80",
        ["win-arm64"] = "c3dc84ec122a3ce2e69856260d731e697b1435ef00728d09843d872b77ca5e0f",
        ["linux-x64"] = "ffc84d48e845cf0b562ba4ea5ca32aaafc0d4069019fef4f63095b307d0270ad",
        ["linux-arm64"] = "e18fe095919d8613ead3a31ff78212bde4fad929418a9b48f49d61c829ed5c82",
        ["osx-x64"] = "c3b6c4eb78c7f4b52fb51bfff605176a01cee050f829326bb073ddd22fb42849",
        ["osx-arm64"] = "8e88284d3b4395b1e532831ac05eb0ffa3673a62df32349e1b0fd64542cb827d",
    };

    const string MDX = "https://github.com/TRvlvr/model_repo/releases/download/all_public_uvr_models/UVR-MDX-NET-Inst_HQ_3.onnx";
    const string MDX_SHA = "317554b07fe1ea5279a77f2b1520a41ea4b93432560c4ffd08792c30fddf9adc";
    const string BS_ROFORMER = "https://huggingface.co/clementoeee/bs-roformer-ep317-onnx/resolve/df961e9ed446685edecd8db7f4afcf0e5aa04a04/bs_roformer_ep317.onnx";
    const string BS_ROFORMER_SHA = "f478ec00943d1ea9c03af66bbf4f94d2e05dff28ba1348ec46836e7d05de8d53";

    static bool loaded;
    public static async Task<string> Prepare(bool roformer, CancellationToken token)
    {
        Directory.CreateDirectory(Folder);
        if (!loaded)
        {
            var rid = RuntimeInformation.RuntimeIdentifier;
            if (!RuntimeHashes.TryGetValue(rid, out var sha)) throw new PlatformNotSupportedException(rid);
            string library = OperatingSystem.IsWindows() ? "onnxruntime.dll" :
                OperatingSystem.IsMacOS() ? "libonnxruntime.dylib" : "libonnxruntime.so";
            string package = OperatingSystem.IsWindows() ? "microsoft.ml.onnxruntime.directml" : "microsoft.ml.onnxruntime";
            string version = rid == "osx-x64" ? "1.22.0" : "1.24.2";
            var url = $"https://api.nuget.org/v3-flatcontainer/{package}/{version}/{package}.{version}.nupkg";
            string path = await Fetch(url, sha, token, $"runtimes/{rid}/native/{library}");
            var handle = NativeLibrary.Load(path);
            System.Runtime.Loader.AssemblyLoadContext.Default.ResolvingUnmanagedDll +=
                (_, name) => name.Contains("onnxruntime") ? handle : 0;
            loaded = true;
        }

        return roformer ? await Fetch(BS_ROFORMER, BS_ROFORMER_SHA, token) : await Fetch(MDX, MDX_SHA, token);
    }

    static async Task<string> Fetch(string url, string hash, CancellationToken token, string? member = null)
    {
        string path = Path.Combine(Folder, Path.GetFileName(member ?? url));
        bool Valid(string file)
        {
            using var input = File.OpenRead(file);
            return Convert.ToHexStringLower(SHA256.HashData(input)) == hash;
        }
        if (File.Exists(path) && Valid(path)) return path;
        string temp = path + Guid.NewGuid().ToString("N");
        try
        {
            await using var stream = await Client.GetStreamAsync(url, token);
            await using (var output = File.Create(temp))
            {
                if (member == null) await stream.CopyToAsync(output, token);
                else
                {
                    using var zip = new ZipArchive(stream);
                    using var library = zip.GetEntry(member)!.Open();
                    await library.CopyToAsync(output, token);
                }
            }
            if (!Valid(temp)) throw new InvalidDataException($"Checksum failed for {path}");
            File.Move(temp, path, true);
            return path;
        }
        finally { File.Delete(temp); }
    }
}
