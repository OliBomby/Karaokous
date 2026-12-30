using Jint;

namespace Karaokous.Tests;

/// <summary>Checks ranking on the host and the phone's asynchronous search and source handling.</summary>
public sealed class SearchTests
{
    static Song Song(string name) => new("", name, "", "");

    [Fact]
    public void RanksPrefixesBeforeExactCaseAndCaseInsensitiveSubstrings()
    {
        Song[] songs = [Song("An ÉTÉ"), Song("Un été"), Song("Été"), Song("Été"), Song("Autumn")];
        var hits = Remote.Suggestions(songs, "été").ToArray();

        Assert.Equal([songs[2], songs[3], songs[1], songs[0]], hits);
        Assert.Same(songs[3], hits[1]);
        Assert.Empty(Remote.Suggestions(songs, "winter"));
    }

    [Fact]
    public void OnlyTheTenBestSuggestionsAreSent()
    {
        var substrings = Enumerable.Range(0, 20).Select(i => Song($"{i} artist"));
        var prefixes = Enumerable.Range(0, 20).Select(i => Song($"Artist {i}")).ToArray();

        var hits = Remote.Suggestions([.. substrings, .. prefixes], "a");
        Assert.Equal(prefixes.Take(10), hits);
    }

    [Fact]
    public void SearchRequestsOnlyTheSubmittedPageAndCancelsStaleSuggestions()
    {
        using var client = new Engine();
        // Capture the real typeahead, source-change and submit handlers. The pager
        // and jQuery stand-ins expose requests without requiring a browser.
        client.Execute("""
            var suggest, submit, loadPage, last, hits, source = "", query = "";
            var translations = {}, handlers = [], requests = [];
            var localStorage = {
                getItem(key) { return this[key]; },
                setItem(key, value) { this[key] = value; }
            };
            function changeSource(value) {
                source = value;
                handlers.forEach(handler => handler());
            }
            function lookup(value) {
                query = value;
                suggest(query, songs => { hits = songs; });
            }
            function $(selector) {
                return {
                    click(handler) {
                        if (selector === "#search-database") submit = handler;
                    },
                    typeahead(options) {
                        if (typeof options === "object") suggest = options.source;
                    },
                    data() { return {}; },
                    is() { return true; },
                    hasClass() { return selector === "#search"; },
                    val(value) {
                        if (selector !== "#database-source") return query;
                        if (value) source = value;
                        return source;
                    },
                    keypress() {},
                    on(event, handler) {
                        if (selector === "#database-source") handlers.push(handler);
                    }
                };
            }
            function clearTimeout() {}
            $.ajax = function (options) {
                last = {
                    url: options.url, body: JSON.parse(options.data),
                    done(handler) { this.reply = handler; },
                    abort() { this.cancelled = true; }
                };
                requests.push(last);
                return last;
            };
            """);

        string scripts = Path.Combine(AppContext.BaseDirectory, "data", "themes", "default", "www", "js");
        client.Execute(File.ReadAllText(Path.Combine(scripts, "songs.js")));
        client.Execute("""
            songPager = function (list, request) {
                loadPage = request;
                return { clear() {}, first() { request(1); } };
            };
            """);
        client.Execute(File.ReadAllText(Path.Combine(scripts, "search.js")));

        Assert.True(client.Evaluate("requests.length === 0").AsBoolean());
        client.Execute("lookup('art'); var first = last; lookup('artist');");
        Assert.True(client.Evaluate("first.cancelled").AsBoolean());
        Assert.Equal("api/suggest", client.Evaluate("last.url").AsString());
        Assert.Equal("local", client.Evaluate("last.body.source").AsString());
        client.Execute("var old = last; changeSource('localcached');");
        Assert.True(client.Evaluate("old.cancelled").AsBoolean());
        Assert.Equal("localcached", client.Evaluate("localStorage.getItem('karaokous.songSource')").AsString());

        client.Execute("lookup('artist'); last.reply([{name:'Artist', IsRemote:true, Available:true}]);");
        Assert.Equal("Artist [Remote · cached]", client.Evaluate("hits[0].name").AsString());
        client.Execute("submit(); query = 'edited'; loadPage(2);");
        Assert.Equal("api/search", client.Evaluate("last.url").AsString());
        Assert.Equal("artist", client.Evaluate("last.body.query").AsString());
        Assert.Equal("localcached", client.Evaluate("last.body.source").AsString());
        Assert.Equal(2, client.Evaluate("last.body.page").AsNumber());
    }
}
