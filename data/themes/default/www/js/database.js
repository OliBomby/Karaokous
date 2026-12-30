"use strict";

(function () {
    var table = $("#database-songs");
    var sort = "artist";
    var order = "ascending";
    var latestRequest = 0;
    var songs = [];

    function refresh() {
        var request = ++latestRequest;
        var options = { source: databaseSource(), sort: sort, order: order };
        $.get("api/getDataBase.json", options, function (data) {
            if (request !== latestRequest) return;
            songs = data;
            clearTable("database-songs");
            table.find("tbody").append(buildTable(songs));
            if (!songs.length) {
                buildAlertMessage("no_songs_found_with_current_filter.", "warning");
            }
        });
    }

    $("#refresh-database").click(refresh);
    $("#database-source").on("change", function () {
        // A source change in Search also invalidates the hidden database.
        ++latestRequest;
        clearTable("database-songs");
        songs = [];
        if ($("#database").hasClass("active")) refresh();
    });
    $("a[href='#database']").click(function () {
        if (!songs.length) refresh();
    });

    table.on("click", "a[id^='sort-by-']", function (event) {
        event.preventDefault();
        var column = this.id.replace("sort-by-", "");
        order = sort === column && order === "ascending" ? "descending" : "ascending";
        sort = column;
        table.find("th .glyphicon").removeClass("glyphicon-menu-up").addClass("glyphicon-menu-down");
        if (order === "descending") {
            $(this).find("span").removeClass("glyphicon-menu-down").addClass("glyphicon-menu-up");
        }
        refresh();
    });

    table.on("click", "tr[id^='database-songs-']", function () {
        var index = Number(this.id.slice("database-songs-".length));
        addSong(JSON.stringify(songs[index]));
    });

    refresh();
})();
