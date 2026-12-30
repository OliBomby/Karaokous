"use strict";

(function () {
    var table = $("#database-songs");
    var sort = "artist";
    var order = "ascending";
    var songs = [];
    var pages = songPager(table.closest(".table-responsive"), function (page) {
        return $.get("api/getDataBase.json", {
            source: databaseSource(), sort: sort, order: order, page: page
        });
    }, function (rows) {
        songs = rows;
        clearTable("database-songs");
        table.find("tbody").append(buildTable(rows));
    });

    $("#refresh-database").click(pages.refresh);
    $("#database-source").on("change", function () {
        pages.clear();
        if ($("#database").hasClass("active")) pages.first();
    });
    $("a[href='#database']").click(function () {
        if (!songs.length || databaseSource() === "localcached") pages.refresh();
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
        pages.first();
    });

    table.on("click", "tr[id^='database-songs-']", function () {
        var index = Number(this.id.slice("database-songs-".length));
        addSong(JSON.stringify(songs[index]));
    });

    pages.first();
})();
