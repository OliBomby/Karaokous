using System.Text.Json.Serialization;

namespace Karaokous;

/// <summary>A Karaoke Mugen server supplies both the chart archive and on-demand media.</summary>
internal sealed class Repository
{
    const string CatalogPath = "/downloads/master.zip";

    // Keep the original archive URL as the cache key so existing charts, queues and mixes survive upgrades.
    public string Catalog { get; init; } = "";
    public bool Enabled { get; set; } = true;

    // Earlier profiles could explicitly pair an archive with a local folder or another media server.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Library { get; init; }

    Uri? Server => Uri.TryCreate(Catalog, UriKind.Absolute, out var url) &&
        IsServer(url) && url.AbsolutePath == CatalogPath ? url : null;

    [JsonIgnore] public string Name => Server?.Authority ?? Path.GetFileName(Catalog);
    [JsonIgnore]
    public string? MediaSource => !string.IsNullOrWhiteSpace(Library) ? Library :
        Server is { } server ? new Uri(server, "/downloads/medias/").AbsoluteUri : null;

    [JsonIgnore] public string Id => Charts.ChartId(Catalog).ToString();
    [JsonIgnore] public string Folder => Path.Combine(Storage.Home, "repositories", Id);
    [JsonIgnore] public string Root => Path.Combine(Folder, "json");
    [JsonIgnore] public string MediaFolder => Path.Combine(Folder, "medias");

    static bool IsServer(Uri url) => url.UserInfo == "" && url.Query == "" && url.Fragment == "" &&
        (url.Scheme == "https" || url.IsLoopback && url.Scheme == "http");

    public static Repository FromServer(string address)
    {
        address = address.Trim();
        if (!address.Contains("://"))
            address = "https://" + address;

        if (!Uri.TryCreate(address, UriKind.Absolute, out var url) || !IsServer(url) ||
            url.AbsolutePath is not ("/" or CatalogPath) || address.Contains('\\'))
            throw new ArgumentException("Enter a Karaoke Mugen server name such as kara.moe");

        return new Repository { Catalog = new Uri(url, CatalogPath).AbsoluteUri };
    }
}

internal sealed class RepositorySettings
{
    public bool Offline { get; set; }
    public bool UpdateAtStartup { get; set; }
    public string Collection { get; set; } = "";
    public int LimitGB { get; set => field = Math.Clamp(value, 1, 2000); } = 20;
    public Repository[] Sources { get; set; } = [];
    [JsonIgnore] public IEnumerable<string> Roots => Sources.Where(r => r.Enabled).Select(r => r.Root);

    public int Connect(string address)
    {
        var source = Repository.FromServer(address);
        int index = Array.FindIndex(Sources, s => s.Catalog == source.Catalog);
        if (index >= 0)
        {
            Sources[index].Enabled = true;
            return index;
        }

        Sources = [.. Sources, source];
        return Sources.Length - 1;
    }
}
