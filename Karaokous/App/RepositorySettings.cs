using System.Text.Json.Serialization;

namespace Karaokous;

/// <summary>A Karaoke Mugen server supplies both the chart archive and on-demand media.</summary>
internal sealed class Repository
{
    const string CatalogPath = "/downloads/master.zip";

    /// <summary>Archive location used as the persistent connection identity.</summary>
    public string Catalog { get; init; } = "";

    /// <summary>Whether to include the connection in scans and catalog updates.</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>Explicit media directory or server retained from older profiles.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Library { get; init; }

    Uri? Server => Uri.TryCreate(Catalog, UriKind.Absolute, out var url) &&
        IsServer(url) && url.AbsolutePath == CatalogPath ? url : null;

    /// <summary>Server authority or local archive name displayed in the menu.</summary>
    [JsonIgnore] public string Name => Server?.Authority ?? Path.GetFileName(Catalog);

    /// <summary>Media root for downloads, or null for a catalog without a known media source.</summary>
    [JsonIgnore]
    public string? MediaSource => !string.IsNullOrWhiteSpace(Library) ? Library :
        Server is { } server ? new Uri(server, "/downloads/medias/").AbsoluteUri : null;

    /// <summary>Stable cache key derived from the archive location.</summary>
    [JsonIgnore] public string Id => Charts.ChartId(Catalog).ToString();

    /// <summary>Profile directory for this connection.</summary>
    [JsonIgnore] public string Folder => Path.Combine(Storage.Home, "repositories", Id);

    /// <summary>Directory containing the installed JSON catalog and subtitles.</summary>
    [JsonIgnore] public string Root => Path.Combine(Folder, "json");

    /// <summary>Local cache of recordings and generated mixes.</summary>
    [JsonIgnore] public string MediaFolder => Path.Combine(Folder, "medias");

    /// <summary>Checks the supported server address form.</summary>
    /// <param name="url">Absolute server URL to inspect.</param>
    /// <returns>True for HTTPS or loopback HTTP without credentials, query or fragment.</returns>
    static bool IsServer(Uri url) => url.UserInfo == "" && url.Query == "" && url.Fragment == "" &&
        (url.Scheme == "https" || url.IsLoopback && url.Scheme == "http");

    /// <summary>Normalizes a server name or archive URL into a repository connection.</summary>
    /// <param name="address">Server name, root URL or supported download URL.</param>
    /// <returns>Connection pointing to the server's catalog archive.</returns>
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

/// <summary>Sources, filters and storage preferences shared by library scans and media transfers.</summary>
internal sealed class RepositorySettings
{
    /// <summary>Limits browsing to available recordings and pauses repository updates.</summary>
    public bool Offline { get; set; }

    /// <summary>Whether to refresh enabled catalogs after loading the saved library.</summary>
    public bool UpdateAtStartup { get; set; }

    /// <summary>Mugen collection filter, empty for all collections.</summary>
    public string Collection { get; set; } = "";

    /// <summary>Storage budget across all connected media caches in gigabytes.</summary>
    public int LimitGB { get; set => field = Math.Clamp(value, 1, 2000); } = 20;

    /// <summary>Configured connections including disabled repositories.</summary>
    public Repository[] Sources { get; set; } = [];

    /// <summary>Adds a server or enables its existing connection.</summary>
    /// <param name="address">Mugen server name or URL.</param>
    /// <returns>Index of the enabled connection in the sources array.</returns>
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
