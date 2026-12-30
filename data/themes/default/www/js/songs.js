/*
    Helper functions for songs.
*/
"use strict";

function databaseSource() {
    return $("#database-source").val() || "local";
}

// Each guest keeps their own view, shared by the database and search tabs.
(function () {
    var picker = $("#database-source");
    var key = "karaokous.songSource";
    try {
        var saved = localStorage.getItem(key);
        if (["local", "localcached", "remote", "both"].includes(saved)) picker.val(saved);
    } catch (error) {
        // The dropdown still works if browser storage is disabled.
    }
    picker.on("change", function (event, temporary) {
        if (temporary) return;
        try {
            localStorage.setItem(key, databaseSource());
        } catch (error) {
            // Keep the selection for this page only.
        }
    });
})();

// Local results can arrive before repository indexing finishes. Reveal the
// source picker as soon as the host has a usable remote catalog.
var sourceCheck;
function updateSources(data) {
    function show(available) {
        $("#source-picker").prop("hidden", !available);
        if (!available && databaseSource() !== "local") {
            $("#database-source").val("local").trigger("change", [true]);
        }
    }

    if (!data.indexing) {
        if (sourceCheck) sourceCheck.abort();
        show(data.hasRemote);
    } else if (!sourceCheck) {
        sourceCheck = $.get("api/hasRemote").done(show).always(function () {
            sourceCheck = null;
        });
    }
}

// Both tabs keep their own page and cancel superseded requests. The two
// controls share the same state so long lists can be paged from either end.
function songPager(list, request, render) {
    var current = 1;
    var pending;
    var top = $(
        '<nav class="song-pages" hidden>' +
        '<button type="button" class="btn btn-secondary previous"><i class="glyphicon glyphicon-chevron-left"></i> <span></span></button>' +
        '<label><span></span> <input type="number" min="1" inputmode="numeric" class="form-control"> / <output></output></label>' +
        '<button type="button" class="btn btn-secondary next"><span></span> <i class="glyphicon glyphicon-chevron-right"></i></button>' +
        '</nav>'
    );
    top.find(".previous span").text(translations.previous_page || "Previous");
    top.find(".next span").text(translations.next_page || "Next");
    top.find("label span").text(translations.page || "Page");
    var bottom = top.clone();
    var bars = top.add(bottom);
    list.before(top).after(bottom);

    function load(page, scroll) {
        if (pending) pending.abort();
        list.attr("aria-busy", "true");
        pending = request(page);
        pending.always(function () {
            // A source fallback in the success handler may start another request.
            list.attr("aria-busy", "false");
            pending = null;
        }).done(function (data) {
            current = data.page;
            render(data.songs);
            bars.prop("hidden", data.pages <= 1);
            bars.find(".previous").prop("disabled", current === 1);
            bars.find(".next").prop("disabled", current === data.pages);
            bars.find("input").attr("max", data.pages).val(current);
            bars.find("output").text(data.pages);
            if (!data.total) buildAlertMessage("no_songs_found_with_current_filter.", "warning");
            if (scroll && top.is(":visible")) top[0].scrollIntoView({ block: "start" });
            updateSources(data);
        }).fail(function (_, status) {
            if (status !== "abort") buildAlertMessage("failed_loading_songs", "danger");
        });
    }

    bars.find("button").click(function () {
        var step = $(this).hasClass("next") ? 1 : -1;
        load(current + step, bottom[0].contains(this));
    });
    bars.find("input").on("change", function () {
        var page = Number(this.value);
        if (this.value && this.validity.valid && page !== current) {
            load(page, bottom[0].contains(this));
        } else {
            this.value = current;
        }
    }).on("keydown", function (event) {
        if (event.key === "Enter") this.blur();
    });

    return {
        first: function () { load(1); },
        refresh: function () { load(current); },
        clear: function () {
            if (pending) pending.abort();
            current = 1;
            render([]);
            bars.prop("hidden", true);
        }
    };
}

function remoteLabel(song) {
    if (!song.IsRemote) return "";
    return song.Available ? translations.source_cached || "Remote · cached" : translations.source_remote || "Remote";
}

function requesterName(submitting) {
    var field = $("#requester-name");
    var name = (field.val() || "").trim();
    var invalid = (submitting === true && !name) || name.length > field.data("max-length");
    field.attr("aria-invalid", String(invalid));
    $("#requester-error").prop("hidden", !invalid);
    return invalid ? null : name;
}

$(function () {
    var field = $("#requester-name");
    var key = "karaokous.requesterName";
    try {
        field.val(localStorage.getItem(key) || "");
    } catch (error) {
        // The field still remembers the name across tabs when storage is disabled.
    }
    requesterName();
    field.on("input", function () {
        var name = requesterName();
        if (name === null) {
            return;
        }
        try {
            if (name) {
                localStorage.setItem(key, name);
            } else {
                localStorage.removeItem(key);
            }
        } catch (error) {
            // Storage can be blocked or full.
        }
    });
});

/*
    Adds a song to the current playlist.
    This function is used within 'search.js' and 'database.js'.
    After the API call it builds an alert wether it succeeded or failed.
    Upon success the player will be moved to the playlist tab.
*/
function addSong(songObjectToSend) {
    var name = requesterName(true);
    if (name === null) {
        $("#requester-name").focus();
        return false;
    }
    var song = JSON.parse(songObjectToSend);
    song.RequestedBy = name;
    $.ajax({
        url: "api/add",
        type: "POST",
        data: JSON.stringify(song),
        contentType: "application/json; charset=utf-8",
        success: function(data, textStatus, jqXHR) {
            buildAlertMessage("successfully_added_song_to_the_playlist.", "success");
            $("a[href='#playlist']").trigger("click");
        },
        error: function(jqXHR, textStatus, errorThrown) {
            buildAlertMessage("failed_adding_song_to_the_playlist!", "danger");
        }
    });
    return true;
}
