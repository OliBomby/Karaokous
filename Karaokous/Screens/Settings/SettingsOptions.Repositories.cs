using static Karaokous.ConfigurationMenu;

namespace Karaokous;

internal sealed partial class SettingsOptions
{
    int sourceIndex;
    Repository? Source => settings.Repositories.Sources.ElementAtOrDefault(sourceIndex);

    Section[] RepositorySections()
    {
        var config = settings.Repositories;
        return [
            new("Add repository", "Connect a Karaoke Mugen server. Songs download when queued.",
                Open: () => edit("Add repository", "Enter a server name. Only add libraries you can use.",
                    "kara.moe", AddRepository)),
            new("Update catalogs", "Refresh charts from all enabled repositories.", Open: () => jobs.UpdateRepositories()),
            new("Manage repositories", "Choose a repository to enable, disable, clear or remove.", ManageRepositories()),
            new("Download settings", "Manage offline access, automatic updates and storage.", [
                Switch("Offline mode", "Only list songs available locally and pause repository updates.",
                    () => config.Offline, v => { config.Offline = v; Rescan(); }),
                Switch("Update at startup", "Refresh charts from enabled repositories when Karaokous starts online.",
                    () => config.UpdateAtStartup, v => config.UpdateAtStartup = v),
                Count("Storage limit", "Stop new downloads when cached recordings reach this limit across all repositories.",
                    () => config.LimitGB, v => config.LimitGB = v, 1, 2000, 20, 1, " GB"),
                new("Collection", "Filter Mugen songs by collection.", () => config.Collection == "" ? "All" : config.Collection,
                    Filter, () => { config.Collection = ""; Rescan(); })
            ])
        ];

        void Filter(int step)
        {
            string[] collections = ["", .. jobs.Collections];
            int i = Array.IndexOf(collections, config.Collection);
            config.Collection = collections[(i + step + collections.Length) % collections.Length];
            Rescan();
        }
    }

    void AddRepository(string address)
    {
        var config = settings.Repositories;
        if (config.Offline)
            throw new ArgumentException("Turn off offline mode in Download settings to add a repository");

        sourceIndex = config.Connect(address);
        jobs.UpdateRepositories(Source);
    }

    void Rescan()
    {
        settings.Save();
        jobs.Scan(false);
    }

    Option[] ManageRepositories()
    {
        var config = settings.Repositories;

        void Select(int step)
        {
            int length = config.Sources.Length;
            sourceIndex = length == 0 ? 0 : (sourceIndex + step + length) % length;
        }

        Option Confirm(string title, string hint, Action<Repository> action, string keyword) =>
            new(title, hint, () => Source?.Name ?? "None", _ =>
            {
                if (Source is not { } source)
                    return;
                edit(title, $"{source.Name} — {hint}", "", value =>
                {
                    if (value != keyword)
                        throw new ArgumentException($"Type {keyword} to confirm or Esc to cancel");
                    action(source);
                });
            }, () => { });

        return [
            new("Repository", "Choose which repository the settings and actions below apply to.",
                () => Source?.Name ?? "None", Select, () => sourceIndex = 0),
            Switch("Enabled", "Include this repository's songs in the library and its charts in catalog updates.",
                () => Source?.Enabled == true, v =>
                {
                    if (Source != null)
                    {
                        Source.Enabled = v;
                        Rescan();
                    }
                }, true),
            Confirm("Clear cached media", "Type CLEAR to remove recordings and off-vocal mixes. Queued songs keep both.",
                jobs.ClearRecordings, "CLEAR"),
            Confirm("Remove repository", "Type REMOVE to disconnect. Cached files are kept.", source =>
            {
                config.Sources = config.Sources.Where(s => s != source).ToArray();
                sourceIndex = 0;
                Rescan();
            }, "REMOVE")
        ];
    }
}
