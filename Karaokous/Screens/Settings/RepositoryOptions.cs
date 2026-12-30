using static Karaokous.ConfigurationMenu;

namespace Karaokous;

internal sealed partial class SettingsOptions
{
    int sourceIndex;
    Repository? Source => settings.Repositories.Sources.ElementAtOrDefault(sourceIndex);

    Option[] RepositoryOptions()
    {
        var config = settings.Repositories;

        void Rescan()
        {
            settings.Save();
            jobs.Scan(false);
        }

        void Add(string address)
        {
            RepositoryStore.ValidateSource(address);
            if (config.Sources.All(s => s.Catalog != address))
                config.Sources = [.. config.Sources, new Repository { Catalog = address }];
            sourceIndex = Array.FindIndex(config.Sources, s => s.Catalog == address);
            settings.Save();
            if (config.Offline)
                jobs.Scan(false);
            else
                jobs.UpdateRepositories();
        }

        void Select(int step)
        {
            int length = config.Sources.Length;
            sourceIndex = length == 0 ? 0 : (sourceIndex + step + length) % length;
        }

        void Filter(int step)
        {
            string[] collections = ["", .. jobs.Collections];
            int i = Array.IndexOf(collections, config.Collection);
            config.Collection = collections[(i + step + collections.Length) % collections.Length];
            Rescan();
        }

        Repository Selected() => Source ?? throw new ArgumentException("Add a catalog first");

        return [
            new("Add catalog", "Enter a Mugen catalog ZIP address or a local archive path.",
                () => "Open", _ => edit("Add catalog", "Choose a catalog ZIP you have permission to use.",
                    "https://kara.moe/downloads/master.zip", Add), () => { }),
            new("Selected repository", "Use the arrows to select a connected catalog.",
                () => Source?.Catalog ?? "None", Select, () => sourceIndex = 0),
            Switch("Enabled", () => Source?.Enabled == true, v =>
            {
                if (Source != null)
                {
                    Source.Enabled = v;
                    Rescan();
                }
            }, true),
            Field("Media library", "Absolute folder or HTTPS directory of recordings you have permission to use.",
                () => Source?.Library ?? "", value =>
                {
                    if (value.Length > 0)
                        RepositoryStore.ValidateSource(value);
                    Selected().Library = value;
                    Rescan();
                }),
            new("Update catalogs", "Refresh catalog files from all enabled sources.",
                () => "Update", _ => jobs.UpdateRepositories(), () => { }),
            Switch("Update at startup", () => config.UpdateAtStartup, v => config.UpdateAtStartup = v),
            new("Collection", "Filter Mugen songs by collection.", () => config.Collection == "" ? "All" : config.Collection,
                Filter, () => { config.Collection = ""; Rescan(); }),
            Switch("Offline mode", () => config.Offline, v => { config.Offline = v; Rescan(); }, false,
                "Hide uncached songs and disable network lookups."),
            Switch("Show uncharted music", () => config.ShowRecordings, v => { config.ShowRecordings = v; Rescan(); },
                false, "Find synced lyrics with Ctrl+U on music in your song folders."),
            Count("Storage limit", () => config.LimitGB, v => config.LimitGB = v, 1, 2000, 20, 1, " GB"),
            Field("Clear cached media", "Type CLEAR to remove cached recordings for this catalog. Queued songs are kept.",
                () => "", value => { if (value == "CLEAR") jobs.ClearRecordings(Selected()); }),
            Field("Disconnect repository", "Type REMOVE to forget this catalog. Cached files are kept.", () => "", value =>
            {
                if (value != "REMOVE")
                    return;
                var source = Selected();
                config.Sources = config.Sources.Where(s => s != source).ToArray();
                sourceIndex = 0;
                Rescan();
            })
        ];
    }
}
