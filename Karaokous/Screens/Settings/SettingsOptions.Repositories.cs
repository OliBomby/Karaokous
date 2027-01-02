using static Karaokous.ConfigurationMenu;

namespace Karaokous;

internal sealed partial class SettingsOptions
{
    int sourceIndex;
    Repository? Source => settings.Repositories.Sources.ElementAtOrDefault(sourceIndex);

    /// <summary>Groups catalog connections, updates and local media preferences.</summary>
    /// <returns>Submenus and actions displayed under Repositories.</returns>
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
    }

    /// <summary>Cycles through known Mugen collections and rescans the library.</summary>
    /// <param name="step">Signed number of positions to move through the choices.</param>
    void Filter(int step)
    {
        var config = settings.Repositories;
        string[] collections = ["", .. jobs.Collections];
        int i = Array.IndexOf(collections, config.Collection);
        config.Collection = collections[(i + step + collections.Length) % collections.Length];
        Rescan();
    }

    /// <summary>Connects a server and schedules its initial catalog update.</summary>
    /// <param name="address">Server name or URL entered by the host.</param>
    void AddRepository(string address)
    {
        var config = settings.Repositories;
        if (config.Offline)
            throw new ArgumentException("Turn off offline mode in Download settings to add a repository");

        sourceIndex = config.Connect(address);
        jobs.UpdateRepositories(Source);
    }

    /// <summary>Saves repository changes before refreshing the library in the background.</summary>
    void Rescan()
    {
        settings.Save();
        jobs.Scan(false);
    }

    /// <summary>Cycles through configured connections without modifying them.</summary>
    /// <param name="step">Signed number of positions to move through the choices.</param>
    void SelectRepository(int step)
    {
        int length = settings.Repositories.Sources.Length;
        sourceIndex = length == 0 ? 0 : (sourceIndex + step + length) % length;
    }

    /// <summary>Changes whether the selected connection contributes to the catalog.</summary>
    /// <param name="enabled">True to include the connection on the next scan.</param>
    void SetEnabled(bool enabled)
    {
        if (Source is not { } source)
            return;

        source.Enabled = enabled;
        Rescan();
    }

    /// <summary>Disconnects a repository while retaining its downloaded files.</summary>
    /// <param name="source">Connection to remove from the profile.</param>
    void RemoveRepository(Repository source)
    {
        var config = settings.Repositories;
        config.Sources = config.Sources.Where(item => item != source).ToArray();
        sourceIndex = 0;
        Rescan();
    }

    /// <summary>Builds a repository action that prompts before making a change.</summary>
    /// <param name="title">Label displayed for this option.</param>
    /// <param name="hint">Help text for the selected option.</param>
    /// <param name="action">Operation to apply to the selected repository after confirmation.</param>
    /// <param name="keyword">Exact word required to confirm the operation.</param>
    /// <returns>Menu row showing the currently selected connection.</returns>
    Option Confirm(string title, string hint, Action<Repository> action, string keyword) =>
        new(title, hint, () => Source?.Name ?? "None",
            _ => RequestConfirmation(title, hint, action, keyword), () => { });

    /// <summary>Captures the current connection and asks the host to confirm the action.</summary>
    /// <param name="title">Label displayed for this option.</param>
    /// <param name="hint">Help text for the selected option.</param>
    /// <param name="action">Operation to apply to the selected repository after confirmation.</param>
    /// <param name="keyword">Exact word required to confirm the operation.</param>
    void RequestConfirmation(string title, string hint, Action<Repository> action, string keyword)
    {
        if (Source is not { } source)
            return;

        edit(title, $"{source.Name} - {hint}", "", value =>
        {
            if (value != keyword)
                throw new ArgumentException($"Type {keyword} to confirm or Esc to cancel");

            action(source);
        });
    }

    /// <summary>Binds management commands to the currently selected connection.</summary>
    /// <returns>Repository selector, enable switch and confirmed actions.</returns>
    Option[] ManageRepositories() =>
    [
        new("Repository", "Choose which repository the settings and actions below apply to.",
            () => Source?.Name ?? "None", SelectRepository, () => sourceIndex = 0),
        Switch("Enabled", "Include this repository's songs in the library and its charts in catalog updates.",
            () => Source?.Enabled == true, SetEnabled, true),
        Confirm("Clear cached media", "Type CLEAR to remove recordings and off-vocal mixes. Queued songs keep both.",
            jobs.ClearRecordings, "CLEAR"),
        Confirm("Remove repository", "Type REMOVE to disconnect. Cached files are kept.", RemoveRepository, "REMOVE")
    ];
}
