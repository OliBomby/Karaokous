using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace Karaokous;

/// <summary>
/// Installs the selected vocal separation model and its platform runtime in the user's
/// profile.
/// </summary>
/// <remarks>Verify cached downloads before use and publish completed files by atomic rename.</remarks>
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

    /// <summary>
    /// Resolves the runtime and model paths, reusing verified local files when possible.
    /// </summary>
    /// <param name="roformer">True for BS-RoFormer, false for MDX-Net.</param>
    /// <param name="requireGpu">Whether the requested backend must support GPU execution.</param>
    /// <param name="token">Cancels outstanding transfers and extraction.</param>
    /// <returns>Native runtime and model paths ready to pass to the worker.</returns>
    public static async Task<(string Runtime, string Weights)> Prepare(bool roformer, bool requireGpu, CancellationToken token)
    {
        Directory.CreateDirectory(Folder);

        var runtime = await Runtime(requireGpu, token);
        var (url, sha) = roformer ? (BS_ROFORMER, BS_ROFORMER_SHA) : (MDX, MDX_SHA);

        string weights = Path.Combine(Folder, Path.GetFileName(url));

        if (!Valid(weights, sha))
        {
            await using var model = await Client.GetStreamAsync(url, token);
            await Install(model, weights, sha, token);
        }

        return (Path.GetFullPath(runtime), Path.GetFullPath(weights));
    }

    /// <summary>Chooses a runtime for the current operating system and requested acceleration.</summary>
    static async Task<string> Runtime(bool requireGpu, CancellationToken token)
    {
        // An explicitly supplied runtime can use locally installed CUDA providers.
        if (Environment.GetEnvironmentVariable("ORT_DYLIB_PATH") is { Length: > 0 } custom)
        {
            if (!File.Exists(custom))
                throw new FileNotFoundException("Missing ORT_DYLIB_PATH", custom);

            return custom;
        }

        string rid = RuntimeInformation.RuntimeIdentifier;

        if (!RuntimeHashes.TryGetValue(rid, out var sha))
            throw new PlatformNotSupportedException(rid);
        if (rid == "linux-x64" && (requireGpu || File.Exists("/dev/nvidiactl") || File.Exists("/dev/dxg")))
            return await CudaRuntime(token);

        if (OperatingSystem.IsWindows())
        {
            const string directML = "https://api.nuget.org/v3-flatcontainer/microsoft.ai.directml/1.15.4/microsoft.ai.directml.1.15.4.nupkg";
            var dll = rid == "win-arm64"
                ? ("bin/arm64-win/DirectML.dll", "77b0db83ff903f2323f5caf538499d75af6038bbea23b7959f7d232d9a4ab9d4")
                : ("bin/x64-win/DirectML.dll", "9c9e6d822561c6c41b90e6994b3e8857cf1d66dbfb1e0c4c799c7c89b4e92da1");
            await Package(directML, Folder, token, dll);
        }

        string library = OperatingSystem.IsWindows() ? "onnxruntime.dll" :
            OperatingSystem.IsMacOS() ? "libonnxruntime.dylib" : "libonnxruntime.so";
        string package = OperatingSystem.IsWindows() ? "microsoft.ml.onnxruntime.directml" : "microsoft.ml.onnxruntime";
        string version = rid == "osx-x64" ? "1.22.0" : "1.24.2";
        var url = $"https://api.nuget.org/v3-flatcontainer/{package}/{version}/{package}.{version}.nupkg";

        return await Package(url, Folder, token, ($"runtimes/{rid}/native/{library}", sha));
    }

    /// <summary>Locates or installs the CUDA provider and matching native runtime.</summary>
    static Task<string> CudaRuntime(CancellationToken token)
    {
        const string url = "https://api.nuget.org/v3-flatcontainer/microsoft.ml.onnxruntime.gpu.linux/1.24.2/microsoft.ml.onnxruntime.gpu.linux.1.24.2.nupkg";
        const string prefix = "runtimes/linux-x64/native/libonnxruntime";

        return Package(url, Path.Combine(Folder, "cuda"), token,
            (prefix + ".so", "4f79ab81eda5f5ef3bf4b280cb4aed6eb96f30153ae9a5593735a4bddacab74e"),
            (prefix + "_providers_shared.so", "c6a12593396095f5670160e284c35d1700b7708cf3037b7042e2a5200ccae772"),
            (prefix + "_providers_cuda.so", "b65915a8126be3ad1f7fdf36d738e7262f678adb0683fa45ff5289685d689015"));
    }

    /// <summary>
    /// Extracts only the requested members of a runtime package and checks their expected hashes.
    /// </summary>
    static async Task<string> Package(string url, string folder, CancellationToken token,
        params (string Member, string Hash)[] files)
    {
        Directory.CreateDirectory(folder);

        string Target(string member) => Path.Combine(folder, Path.GetFileName(member));

        string library = Target(files[0].Member);

        if (files.All(f => Valid(Target(f.Member), f.Hash)))
            return library;

        // A seekable temporary file keeps large NuGet archives out of the managed heap.
        await using var download = await Client.GetStreamAsync(url, token);
        await using var buffer = new FileStream(Path.Combine(folder, Path.GetRandomFileName()),
            FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 81920, FileOptions.DeleteOnClose);

        await download.CopyToAsync(buffer, token);
        buffer.Position = 0;

        using var zip = new ZipArchive(buffer, ZipArchiveMode.Read);
        foreach (var (member, hash) in files)
        {
            var entry = zip.GetEntry(member) ?? throw new InvalidDataException($"Missing {member}");
            await using var contents = entry.Open();
            await Install(contents, Target(member), hash, token);
        }

        return library;
    }

    /// <summary>Checks whether an installed file matches the pinned download digest.</summary>
    static bool Valid(string path, string hash)
    {
        if (!File.Exists(path))
            return false;

        using var input = File.OpenRead(path);

        return Convert.ToHexStringLower(SHA256.HashData(input)) == hash;
    }

    /// <summary>Validates a temporary download before replacing the destination file.</summary>
    static async Task Install(Stream contents, string path, string hash, CancellationToken token)
    {
        string temp = path + Guid.NewGuid().ToString("N");

        try
        {
            await using (var output = File.Create(temp))
                await contents.CopyToAsync(output, token);

            if (!Valid(temp, hash))
                throw new InvalidDataException($"Checksum failed for {path}");

            File.Move(temp, path, true);
        }
        finally
        {
            File.Delete(temp);
        }
    }
}
