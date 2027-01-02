"use strict";

(function () {
    var input = $("#search-field");
    var results = [];
    var submitted = null;
    var suggestions;

    function request(action, query, page) {
        return $.ajax({
            url: "api/" + action,
            type: "POST",
            data: JSON.stringify({ query: query, source: databaseSource(), page: page }),
            contentType: "application/json; charset=utf-8"
        });
    }

    // Only the ten best matches cross the network. A slow response must
    // never reopen the menu after a new query, a source change or submission.
    function cancelSuggestions() {
        clearTimeout(input.data("typeahead").lookupWorker);
        if (suggestions) suggestions.abort();
        input.typeahead("hide");
    }

    input.typeahead({
        delay: 150,
        autoSelect: false,
        items: 10,
        source: function (query, process) {
            if (suggestions) suggestions.abort();
            suggestions = request("suggest", query);
            suggestions.done(function (songs) {
                if (input.val() !== query || !input.is(":focus")) return;
                songs.forEach(function (song) {
                    if (song.IsRemote) song.name += " [" + remoteLabel(song) + "]";
                });
                process(songs);
            });
        },
        // The host already matched and ranked every keyword, including metadata
        // that isn't part of the name shown in the dropdown.
        matcher: function () { return true; },
        sorter: function (songs) { return songs; },
        highlighter: function (name) {
            var terms = this.query.match(/\S+/g);
            if (!terms) return escapeHtml(name);
            var pattern = terms.map(function (term) {
                return term.replace(/[.*+?^$(){}|[\]\\]/g, "\\$&");
            }).join("|");
            return name.split(new RegExp("(" + pattern + ")", "gi")).map(function (part, i) {
                return i % 2 ? "<strong>" + escapeHtml(part) + "</strong>" : escapeHtml(part);
            }).join("");
        },
        select: function () {
            var song = this.$menu.find(".active").data("value");
            if (song) {
                if (addSong(JSON.stringify(song))) input.val("");
            } else {
                search();
            }
            this.hide();
        }
    });

    var pages = songPager($("#searched-songs"), function (page) {
        return request("search", submitted, page);
    }, function (songs) {
        results = songs;
        clearList("searched-songs");
        var html = songs.map(function (song, index) {
            var fields = [remoteLabel(song), song.Language, song.Edition, song.ProvidedBy, song.Comment];
            var label = (song.HasError ? "⚠️" : "") + song.Artist + " - " + song.Title;
            return '<a href="#" data-index="' + index + '" class="list-group-item">' +
                escapeHtml([label].concat(fields.filter(Boolean)).join(" | ")) +
                '<span class="glyphicon glyphicon-plus"></span></a>';
        });
        $("#searched-songs").append(html.join(""));
    });

    function search() {
        cancelSuggestions();
        submitted = input.val();
        pages.first();
    }

    $("#database-source").on("change", function () {
        cancelSuggestions();
        pages.clear();
        if ($("#search").hasClass("active") && (input.val() || submitted !== null)) search();
        else submitted = null;
    });
    $("#search-tab").click(function () {
        if (submitted !== null && databaseSource() === "localcached") pages.refresh();
    });
    $("#search-database").click(search);
    input.on("input", function () {
        // A highlighted result from the previous query must not accept Enter.
        input.typeahead("hide");
    });
    input.keypress(function (event) {
        if (event.which === 13 && !input.data("typeahead").shown) search();
    });
    $("#searched-songs").on("click", "a", function (event) {
        event.preventDefault();
        addSong(JSON.stringify(results[this.dataset.index]));
    });
})();
