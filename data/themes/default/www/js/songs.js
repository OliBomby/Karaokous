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
        if (saved === "local" || saved === "remote" || saved === "both") picker.val(saved);
    } catch (error) {
        // The dropdown still works if browser storage is disabled.
    }
    picker.on("change", function () {
        try {
            localStorage.setItem(key, databaseSource());
        } catch (error) {
            // Keep the selection for this page only.
        }
    });
})();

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
