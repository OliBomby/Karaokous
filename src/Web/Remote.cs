using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.StaticFiles;
using Microsoft.Extensions.Logging;

namespace Karaoke;

// Keep the phone API independent of paths, preferences and native resources.
internal static class Remote
{
    static object Listing(Song s, bool search) => new
    {
        s.Artist,
        s.Title,
        s.Edition,
        s.Language,
        s.Creator,
        s.ProvidedBy,
        s.Comment,
        ChartId = s.Id,
        HasError = false,
        name = search ? null : $"{s.Artist} {s.Title}"
    };

    static object Scheduled(Upcoming row)
    {
        var e = row.Entry;
        var s = e.Song;
        return new
        {
            s.Artist,
            s.Title,
            s.Edition,
            s.Language,
            s.Creator,
            s.ProvidedBy,
            s.Comment,
            HasError = false,
            EntryId = e.Id,
            RequestedBy = e.Name,
            e.Duration,
            row.Confirmed,
            row.StartsIn
        };
    }

    public static WebApplication Start(Settings settings, Catalog catalog, Playlist queue)
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.ConfigureKestrel(k => k.Limits.MaxRequestBodySize = 32768);
        builder.WebHost.UseUrls($"http://{(settings.Lan ? "0.0.0.0" : "127.0.0.1")}:{settings.Port}");
        var app = builder.Build();
        var mime = new FileExtensionContentTypeProvider();

        app.MapGet("/api/getDataBase.json", (string? sort, string? order) =>
        {
            var songs = catalog.Songs.OrderBy(s => sort?.ToLowerInvariant() switch
            {
                "title" => s.Title,
                "edition" => s.Edition,
                "language" => s.Language,
                "creator" => s.Creator,
                _ => s.Artist
            });
            var ordered = order == "descending" ? songs.Reverse() : songs;
            return Results.Json(ordered.Select(s => Listing(s, false)), Json);
        });
        app.MapGet("/api/getCurrentPlaylist.json", () => Results.Json(queue.Snapshot().Select(Scheduled), Json));
        app.MapGet("/api/getplaylistTimeout", () => settings.Timeout.ToString());
        app.MapGet("/api/language", () => Results.File(Assets.Find(settings.Theme, "language.json")!, "application/json"));
        app.MapGet("/{**path}", (string? path) =>
        {
            if (string.IsNullOrEmpty(path)) path = "index.html";
            if (path.Contains('\\') || path.Contains(':') || path.Split('/').Any(s => s is "" or "." or ".."))
                return Results.NotFound();
            var file = Assets.Find(settings.Theme, "www/" + path);
            // The original client asks for some scripts by basename.
            if (file == null && !path.Contains('/') && path.EndsWith(".js"))
                file = Assets.Find(settings.Theme, "www/js/" + path);
            if (file == null) return Results.NotFound();
            if (path.EndsWith(".map")) return Results.File(file, "application/json");
            return mime.TryGetContentType(file, out var type) ? Results.File(file, type) : Results.NotFound();
        });

        // Older theme clients send JSON with a form content type.
        app.MapPost("/api/{action}", async (string action, HttpRequest request) =>
        {
            try
            {
                var body = await JsonSerializer.DeserializeAsync<JsonElement>(request.Body);
                if (body.ValueKind != JsonValueKind.Object) return Results.BadRequest();
                return Handle(action, body, catalog.Songs, queue);
            }
            catch (JsonException) { return Results.BadRequest(); }
        });

        try { app.StartAsync().GetAwaiter().GetResult(); }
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

    static IResult Handle(string action, JsonElement body, Song[] songs, Playlist queue)
    {
        string? Text(string key) => body.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString() : null;
        long? Number(string key) => body.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.Number &&
            value.TryGetInt64(out long n) && n >= 0 ? n : null;

        switch (action)
        {
            case "search":
                if (Text("query") is not string query) return Results.BadRequest();
                return Results.Json(songs.Where(s => s.Matches(query)).Select(s => Listing(s, true)), Json);
            case "add":
                var name = Text("RequestedBy")?.Trim();
                if (name is null or { Length: 0 or > 24 } || name.Any(c => char.IsControl(c) || c is '\u2028' or '\u2029'))
                    return Results.BadRequest("Enter a name of 1 to 24 characters.");
                var matches = songs.Where(s => body.TryGetProperty("ChartId", out _)
                    ? s.Id == Number("ChartId") : s.Title == Text("Title") && s.Artist == Text("Artist")
                    && s.Edition == Text("Edition") && s.Language == Text("Language")
                    && s.Creator == Text("Creator") && s.ProvidedBy == Text("ProvidedBy") && s.Comment == Text("Comment"))
                    .Take(2).ToArray();
                if (matches.Length != 1) return Results.NotFound();
                queue.Add(matches[0], Media.Duration(matches[0]), name);
                break;
            case "remove":
            case "setposition":
                var id = Number("entryId");
                if (body.TryGetProperty("entryId", out _) && id == null) return Results.BadRequest();
                var index = Number("songId");
                var target = action == "remove" ? null : Number("position");
                if (index == null || index >= queue.Count || target >= queue.Count ||
                    (action != "remove" && target == null)) return Results.BadRequest();
                if (queue.Edit((int)index, id, (int?)target) == null) return Results.Conflict();
                break;
            default: return Results.NotFound();
        }
        return Results.Text("success");
    }
}
