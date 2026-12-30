using Jint;
using Jint.Native;

namespace Karaokous.Tests;

/// <summary>Exercises the phone client's search suggestions against the bundled JavaScript.</summary>
public sealed class SearchTests : IDisposable
{
    readonly Engine client = new();

    public SearchTests()
    {
        // Stand in for jQuery and the typeahead plugin. The real search.js
        // registers the handlers and decides which songs to suggest.
        client.Execute("""
            var openTab, suggest, reply, requestedSource;
            var source = "", translations = {}, handlers = [];
            var localStorage = {
                getItem(key) { return this[key]; },
                setItem(key, value) { this[key] = value; }
            };
            function changeSource() { handlers.forEach(handler => handler()); }

            function $(selector) {
                return {
                    click(handler) {
                        if (selector === "#search-tab") openTab = handler;
                    },
                    typeahead(options) {
                        if (typeof options === "object") suggest = options.source;
                    },
                    is() { return false; },
                    hasClass() { return selector === "#search"; },
                    val(value) {
                        if (selector !== "#database-source") return "";
                        if (value) source = value;
                        return source;
                    },
                    keypress() {},
                    on(event, handler) {
                        if (selector === "#database-source") handlers.push(handler);
                    }
                };
            }

            function clearList() {}
            $.get = (url, options, callback) => {
                requestedSource = options.source;
                reply = callback;
            };

            function lookup(query) {
                let hits;
                suggest(query, songs => { hits = songs; });
                return hits;
            }
            """);

        foreach (string name in new[] { "songs.js", "search.js" })
        {
            string script = Path.Combine(AppContext.BaseDirectory, "data", "themes", "default", "www", "js", name);
            client.Execute(File.ReadAllText(script), script);
        }
    }

    [Fact]
    public void RanksPrefixesBeforeExactCaseAndCaseInsensitiveSubstrings()
    {
        var songs = new[] { Song("An ÉTÉ"), Song("Un été"), Song("Été"), Song("Été"), Song("Autumn") };
        var respond = OpenSearchTab();
        respond(songs);

        // Identical titles can refer to different songs in the request queue.
        var hits = Lookup("été");

        Assert.Equal([songs[2], songs[3], songs[1], songs[0]], hits);
        Assert.Same(songs[3], hits[1]);
        Assert.Empty(Lookup("winter"));
    }

    [Fact]
    public void SwitchingSourcesClearsSuggestionsAndRejectsLateResponses()
    {
        var old = OpenSearchTab();
        Assert.Equal("local", client.GetValue("requestedSource").AsString());
        client.Execute("source = 'remote'; changeSource();");
        Assert.Equal("remote", client.GetValue("requestedSource").AsString());
        Assert.Equal("remote", client.Evaluate("localStorage.getItem('karaokous.songSource')").AsString());

        var cached = Song("Artist");
        cached.AsObject()["IsRemote"] = true;
        cached.AsObject()["Available"] = true;
        client.Invoke("reply", new JsArray(client, [cached]));
        old([Song("Artist from local library")]);
        var suggestion = Assert.Single(Lookup("artist"));
        Assert.Equal("Artist [Remote · cached]", suggestion.AsObject()["name"].AsString());

        client.Execute("source = 'local'; changeSource();");
        Assert.Equal("local", client.GetValue("requestedSource").AsString());
        Assert.Empty(Lookup("artist"));
    }

    [Fact]
    public void KeepsTheLatestCatalogAndLimitsResultsToTheTenBestMatches()
    {
        var substrings = Enumerable.Range(0, 20).Select(i => Song($"{i} artist"));
        var prefixes = Enumerable.Range(0, 20).Select(i => Song($"Artist {i}")).ToArray();

        var first = OpenSearchTab();
        var second = OpenSearchTab();

        second([.. substrings, .. prefixes]);
        first([Song("Another")]);

        Assert.Equal(prefixes.Take(10), Lookup("a"));
    }

    /// <summary>Captures one request's callback so the test can deliver responses out of order.</summary>
    Action<JsValue[]> OpenSearchTab()
    {
        client.Invoke("openTab");
        var reply = client.GetValue("reply");

        return songs => client.Invoke(reply, new JsArray(client, songs));
    }

    JsValue Song(string name) => new JsObject(client) { ["name"] = name };

    /// <summary>Collects the suggestions returned by the registered typeahead handler.</summary>
    JsValue[] Lookup(string query) => client.Invoke("lookup", query).AsArray().ToArray();

    public void Dispose() => client.Dispose();
}
