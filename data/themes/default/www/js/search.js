/*
    Scripts related to the search tab.
    Most of these are click events on the search tab.
*/
"use strict";

// Initialize once, before the first database response. The typeahead
// plugin ignores new options after it has attached to the input.
(function () {
    var input = $("#search-field");
    var latestRequest = 0;
    var limit = 10;
    var songs = [];
    var names = [];

    // Match the plugin's stable ranking without sorting every hit. Only
    // prefix matches are guaranteed to survive later, higher-ranked hits.
    function suggest(query, process) {
        var term = query.toLowerCase();
        var prefixes = [], exactCase = [], other = [];
        for (var i = 0; i < names.length; ++i) {
            var position = names[i].indexOf(term);
            if (position === 0) {
                prefixes.push(songs[i]);
                if (prefixes.length === limit) break;
            } else if (position > 0 && exactCase.length < limit) {
                if (songs[i].name.indexOf(query) !== -1) {
                    exactCase.push(songs[i]);
                } else if (other.length < limit) {
                    other.push(songs[i]);
                }
            }
        }
        process(prefixes.concat(exactCase, other).slice(0, limit));
    }

    input.typeahead({
        source: suggest,
        autoSelect: false,
        items: limit,
        select: function () {
            var val = this.$menu.find(".active").data("value");
            if (val) {
                if (addSong(JSON.stringify(val))) {
                    input.val("");
                }
            } else {
                $("#search-database").click();
            }
            this.hide();
        }
    });

    function loadSuggestions() {
        var request = ++latestRequest;
        $.get("api/getDataBase.json", { source: databaseSource() }, function (data) {
            if (request !== latestRequest) {
                return;
            }
            songs = data;
            names = songs.map(function (song) {
                if (song.IsRemote) song.name += " [" + remoteLabel(song) + "]";
                return song.name.toLowerCase();
            });
            if (input.is(":focus")) {
                input.typeahead("lookup");
            }
        });
    }

    $("#search-tab").click(loadSuggestions);

    var latestSearch = 0;
    var results = [];

    function showResults(data) {
        results = data;
        clearList("searched-songs");
        var html = data.map(function (song, index) {
            var fields = [remoteLabel(song), song.Language, song.Edition, song.ProvidedBy, song.Comment];
            var label = (song.HasError ? "⚠️" : "") + song.Artist + " - " + song.Title;
            return '<a href="#" data-index="' + index + '" class="list-group-item">' +
                escapeHtml([label].concat(fields.filter(Boolean)).join(" | ")) +
                '<span class="glyphicon glyphicon-plus"></span></a>';
        });
        $("#searched-songs").append(html.join(""));
        if (!data.length) buildAlertMessage("no_songs_found_with_current_filter.", "warning");
    }

    function search() {
        var request = ++latestSearch;
        var source = databaseSource();
        var query = input.val();
        var response = query ? $.ajax({
            url: "api/search",
            type: "POST",
            data: JSON.stringify({ query: query, source: source }),
            contentType: "application/json; charset=utf-8"
        }) : $.get("api/getDataBase.json", { source: source });
        response.done(function (data) {
            if (request === latestSearch) showResults(data);
        });
    }

    $("#database-source").on("change", function () {
        ++latestRequest;
        ++latestSearch;
        songs = [];
        names = [];
        results = [];
        input.typeahead("hide");
        clearList("searched-songs");
        if ($("#search").hasClass("active")) {
            loadSuggestions();
            if (input.val()) search();
        }
    });

    $("#search-database").click(search);
    input.keypress(function (event) {
        if (event.which === 13) search();
    });
    $("#searched-songs").on("click", "a", function (event) {
        event.preventDefault();
        addSong(JSON.stringify(results[this.dataset.index]));
    });
})();
