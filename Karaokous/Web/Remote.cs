using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.StaticFiles;
using Microsoft.Extensions.Logging;

namespace Karaokous;

/// <summary>
/// Hosts the themed phone client and translates its HTTP requests into catalog and playlist
/// operations.
/// </summary>
internal static class Remote
{
    /// <summary>
    /// Configures the HTTP routes and starts listening on the requested interface and port.
    /// </summary>
    /// <param name="settings">Interface, port and theme choices for the listener.</param>
    /// <param name="catalog">Source of the current song snapshot.</param>
    /// <param name="queue">Shared playlist edited by the host and guests.</param>
    /// <returns>Running web application that the caller must stop and dispose.</returns>
    public static WebApplication Start(Settings settings, Catalog catalog, Playlist queue)
    {
        var builder = WebApplication.CreateSlimBuilder();

        builder.Logging.ClearProviders();
        builder.WebHost.ConfigureKestrel(k => k.Limits.MaxRequestBodySize = 32768);
        builder.WebHost.UseUrls($"http://{(settings.Lan ? "0.0.0.0" : "127.0.0.1")}:{settings.Port}");

        var app = builder.Build();
        var mime = new FileExtensionContentTypeProvider();

        app.MapGet("/api/getDataBase.json", (string? sort, string? order, string? source, CancellationToken token) =>
            Library(catalog, sort, order, source, token));
        app.MapGet("/api/getCurrentPlaylist.json", () => Results.Json(queue.Snapshot().Select(Scheduled), Json));
        app.MapGet("/api/getplaylistTimeout", () => settings.Timeout.ToString());
        app.MapGet("/api/language", () => Results.File(Assets.Find(settings.Theme, "language.json")!, "application/json"));
        app.MapGet("/{**path}", (string? path) => ThemeFile(settings.Theme, path, mime));
        app.MapPost("/api/{action}", (string action, HttpRequest request) => Handle(action, request, catalog, queue));

        try
        {
            app.StartAsync().GetAwaiter().GetResult();
        }
        catch
        {
            app.DisposeAsync().AsTask().GetAwaiter().GetResult();
            throw;
        }

        return app;
    }

    static readonly JsonSerializerOptions Json = new()
    {
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull
    };

    /// <summary>Returns public song metadata in the order selected by the guest.</summary>
    static async Task<IResult> Library(Catalog catalog, string? sort, string? order, string? source, CancellationToken token)
    {
        if (!TrySource(source, out var selected))
            return Results.BadRequest();

        await catalog.ReadyFor(selected).WaitAsync(token);
        string? column = sort?.ToLowerInvariant();
        var songs = catalog.ForSource(selected).OrderBy(song => column switch
        {
            "title" => song.Title,
            "edition" => song.Edition,
            "language" => song.Language,
            "creator" => song.Creator,
            _ => song.Artist
        });

        var ordered = order == "descending" ? songs.Reverse() : songs;

        return Results.Json(ordered.Select(song => Listing(song, search: false)), Json);
    }

    static bool TrySource(string? value, out SongSource source) =>
        Enum.TryParse(value ?? nameof(SongSource.Both), ignoreCase: true, out source) && Enum.IsDefined(source);

    /// <summary>Resolves an allowed phone asset, including the original client's script aliases.</summary>
    static IResult ThemeFile(string theme, string? path, FileExtensionContentTypeProvider mime)
    {
        if (string.IsNullOrEmpty(path))
            path = "index.html";
        if (path.Contains('\\') || path.Contains(':') || path.Split('/').Any(s => s is "" or "." or ".."))
            return Results.NotFound();

        var file = Assets.Find(theme, "www/" + path);

        // The original client asks for some scripts by basename.
        if (file == null && !path.Contains('/') && path.EndsWith(".js"))
            file = Assets.Find(theme, "www/js/" + path);
        if (file == null)
            return Results.NotFound();
        if (path.EndsWith(".map"))
            return Results.File(file, "application/json");

        return mime.TryGetContentType(file, out var type) ? Results.File(file, type) : Results.NotFound();
    }

    /// <summary>Reads JSON actions even when a legacy theme sends a form content type.</summary>
    static async Task<IResult> Handle(string action, HttpRequest request, Catalog catalog, Playlist queue)
    {
        JsonElement body;

        try
        {
            body = await JsonSerializer.DeserializeAsync<JsonElement>(request.Body);
        }
        catch (JsonException)
        {
            return Results.BadRequest();
        }

        if (body.ValueKind != JsonValueKind.Object)
            return Results.BadRequest();

        switch (action)
        {
            case "search":
                if (Text(body, "query") is not string query || !TrySource(Text(body, "source"), out var source))
                    return Results.BadRequest();
                await catalog.ReadyFor(source).WaitAsync(request.HttpContext.RequestAborted);
                var results = catalog.ForSource(source).Where(song => song.Matches(query));
                return Results.Json(results.Select(song => Listing(song, search: true)), Json);

            case "add":
                return Add(body, catalog.Songs, queue);

            case "remove":
                return Edit(body, queue, move: false);

            case "setposition":
                return Edit(body, queue, move: true);

            default:
                return Results.NotFound();
        }
    }

    /// <summary>
    /// Resolves an unambiguous chart and validates the guest name before queueing a turn.
    /// </summary>
    static IResult Add(JsonElement body, Song[] songs, Playlist queue)
    {
        var name = Text(body, "RequestedBy")?.Trim();

        if (name is null or { Length: 0 or > 24 } || name.Any(c => char.IsControl(c) || c is '\u2028' or '\u2029'))
            return Results.BadRequest("Enter a name of 1 to 24 characters.");

        // Legacy clients send the displayed metadata. Reject an ambiguous
        // match instead of guessing which recording the guest intended.
        bool hasId = body.TryGetProperty("ChartId", out _);
        long? id = Number(body, "ChartId");
        var matches = songs.Where(song => hasId ? song.Id == id : MatchesMetadata(song, body))
            .Take(2)
            .ToArray();

        if (matches.Length != 1)
            return Results.NotFound();

        var song = matches[0];

        queue.Add(song, name);

        return Results.Text("success");
    }

    /// <summary>Matches the displayed fields sent by clients that predate stable chart IDs.</summary>
    static bool MatchesMetadata(Song song, JsonElement body) =>
        song.Title == Text(body, "Title") &&
        song.Artist == Text(body, "Artist") &&
        song.Edition == Text(body, "Edition") &&
        song.Language == Text(body, "Language") &&
        song.Creator == Text(body, "Creator") &&
        song.ProvidedBy == Text(body, "ProvidedBy") &&
        song.Comment == Text(body, "Comment");

    /// <summary>
    /// Checks the entry ID as well as the displayed row to protect against concurrent edits.
    /// </summary>
    /// <param name="body">Phone JSON containing the row and optional stable entry ID.</param>
    /// <param name="queue">Shared playlist to edit.</param>
    /// <param name="move">Whether to reposition the entry or remove it.</param>
    static IResult Edit(JsonElement body, Playlist queue, bool move)
    {
        // The phone API calls the row index songId. Only entryId identifies
        // a particular request when a song appears more than once.
        long? id = Number(body, "entryId");

        if (body.TryGetProperty("entryId", out _) && id == null)
            return Results.BadRequest();

        long? index = Number(body, "songId");
        long? target = move ? Number(body, "position") : null;

        if (index == null || index >= queue.Count)
            return Results.BadRequest();
        if (move && (target == null || target >= queue.Count))
            return Results.BadRequest();

        var edited = queue.Edit((int)index, id, (int?)target);

        return edited == null ? Results.Conflict() : Results.Text("success");
    }

    /// <summary>Reads a string field from the request body when present.</summary>
    static string? Text(JsonElement body, string key)
    {
        if (!body.TryGetProperty(key, out var value))
            return null;

        return value.ValueKind == JsonValueKind.String ? value.GetString() : null;
    }

    /// <summary>Reads a numeric request field in the formats supported by the phone client.</summary>
    static long? Number(JsonElement body, string key)
    {
        if (!body.TryGetProperty(key, out var value) || value.ValueKind != JsonValueKind.Number)
            return null;

        return value.TryGetInt64(out long number) && number >= 0 ? number : null;
    }

    /// <summary>Formats a song for the phone API without exposing its local file paths.</summary>
    static object Listing(Song song, bool search) => new
    {
        song.Artist,
        song.Title,
        song.Edition,
        song.Language,
        song.Creator,
        song.ProvidedBy,
        song.IsRemote,
        song.Available,
        song.Comment,
        ChartId = song.Id,
        HasError = false,
        name = search ? null : $"{song.Artist} {song.Title}"
    };

    /// <summary>Formats a scheduled request with the identity needed for subsequent guest edits.</summary>
    static object Scheduled(Upcoming row)
    {
        var entry = row.Entry;
        var song = entry.Song;

        return new
        {
            song.Artist,
            song.Title,
            song.Edition,
            song.Language,
            song.Creator,
            song.ProvidedBy,
            song.Comment,
            HasError = false,
            EntryId = entry.Id,
            RequestedBy = entry.Name,
            entry.Duration,
            row.Confirmed,
            row.StartsIn
        };
    }
}
