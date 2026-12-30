using System.Text.Json.Serialization;

namespace Karaokous;

/// <summary>One opt-in Mugen catalog and its separately configured, authorized media library.</summary>
internal sealed class Repository
{
    public string Catalog { get; init; } = "";
    public string Library { get; set; } = "";
    public bool Enabled { get; set; } = true;
    [JsonIgnore] public string Id => Charts.ChartId(Catalog).ToString();
    [JsonIgnore] public string Folder => Path.Combine(Storage.Home, "repositories", Id);
    [JsonIgnore] public string Root => Path.Combine(Folder, "json");
    [JsonIgnore] public string MediaFolder => Path.Combine(Folder, "medias");
}

internal sealed class RepositorySettings
{
    public bool Offline { get; set; }
    public bool ShowRecordings { get; set; }
    public bool UpdateAtStartup { get; set; }
    public string Collection { get; set; } = "";
    public int LimitGB { get; set => field = Math.Clamp(value, 1, 2000); } = 20;
    public Repository[] Sources { get; set; } = [];
    [JsonIgnore] public IEnumerable<string> Roots => Sources.Where(r => r.Enabled).Select(r => r.Root);
}
