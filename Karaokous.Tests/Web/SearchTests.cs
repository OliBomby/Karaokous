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
            var openTab, suggest, reply;

            function $(selector) {
                return {
                    click(handler) {
                        if (selector === "#search-tab") openTab = handler;
                    },
                    typeahead(options) { suggest = options.source; },
                    is() { return false; },
                    keypress() {},
                    on() {}
                };
            }

            $.get = (url, callback) => { reply = callback; };

            function lookup(query) {
                let hits;
                suggest(query, songs => { hits = songs; });
                return hits;
            }
            """);

        string script = Path.Combine(AppContext.BaseDirectory, "data", "themes", "default", "www", "js", "search.js");
        client.Execute(File.ReadAllText(script), script);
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
