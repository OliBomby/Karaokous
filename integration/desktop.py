"""Drive the actual desktop window on an isolated X display with silent media."""

import json
import os
from pathlib import Path
import shutil
import subprocess as sp
import sys
import tempfile
from time import sleep, monotonic
import urllib.request

from PIL import Image, ImageGrab

if os.environ.get("KARAOKOUS_TEST_DISPLAY") != "1":
    os.environ["KARAOKOUS_TEST_DISPLAY"] = "1"
    os.execvp("xvfb-run", ["xvfb-run", "-a", "-s", "-screen 0 1366x768x24 -noreset", sys.executable, *sys.argv])

sp.run(["setxkbmap", "-option", "srvrkeys:none"], check=True)
app = Path(sys.argv[1]).resolve()
os.environ.update(SDL_AUDIODRIVER="dummy", SDL_VIDEODRIVER="x11")
base = "http://127.0.0.1:32891/api/"


def key(*keys):
    for k in keys:
        sp.run(["xdotool", "key", k], check=True)
        sleep(.13)


def wait(condition, message, timeout=6):
    deadline = monotonic() + timeout
    while monotonic() < deadline:
        if condition():
            return
        sleep(.08)
    raise AssertionError(message)


def pixels():
    return ImageGrab.grab().tobytes()


def check_screenshot(home, expected):
    # The file becomes visible before the window finishes encoding the PNG.
    def captured():
        path = next(home.glob("karaokous-*.png"), None)
        if path is None:
            return False
        try:
            with Image.open(path) as screenshot:
                actual = screenshot.convert("RGB").tobytes()
        except OSError:
            return False
        assert actual == expected, "compositor preserves the pause frame"
        return True

    wait(captured, "no complete screenshot")


def api(path, body=None):
    data = json.dumps(body).encode() if body else None
    with urllib.request.urlopen(base + path, data, timeout=3) as response:
        return response.read()


def songs():
    try:
        return json.loads(api("getDataBase.json"))
    except OSError:
        return []


def queue():
    return json.loads(api("getCurrentPlaylist.json"))


def create_fixture(folder):
    folder.mkdir()
    track = folder / "test.ogg"
    sp.run(["ffmpeg", "-v", "error", "-f", "lavfi", "-i", "anullsrc=r=48000:cl=stereo",
            "-t", "24", "-c:a", "libopus", track], check=True)
    shutil.copyfile(track, folder / "off-vocal.ogg")
    sp.run(["ffmpeg", "-v", "error", "-f", "lavfi", "-i", "testsrc2=s=320x240:r=20",
            "-t", "24", "-c:v", "mpeg4", folder / "test.mp4"], check=True)
    headers = "#ARTIST:Demo\n#AUDIO:test.ogg\n#VIDEO:test.mp4\n#BPM:120\n"
    lyrics = ": 0 56 3 Light\n: 56 32 4  up\n- 88\n: 140 30 3 Again\n"
    (folder / "test.txt").write_text(headers + "#TITLE:Solo\n" + lyrics + "E\n")
    (folder / "duet.txt").write_text(headers + "#TITLE:Duet\nP 1\n" + lyrics + "P 2\n" + lyrics + "E\n")


def configure(home, folder):
    settings = home / "settings.json"

    def saved():
        return json.loads(settings.read_text())

    key("Down", "Down", "Return", "Return", "Right", "Down", "Left", "ctrl+s")
    assert saved()["Centered"] and not saved()["Progressive"], "save in Game"
    key("ctrl+r", "ctrl+s")
    assert saved()["Centered"] and saved()["Progressive"], "reset only the selected setting"
    key("Up", "ctrl+r", "Escape")
    assert not saved()["Centered"], "save on leaving a submenu"

    key("Down", "Return", "Down", "Down", "Return", "Down", "Left", "ctrl+s")
    assert not saved()["Video"] and saved()["Bars"] == 2, "Graphic"
    key("ctrl+r", "Up", "ctrl+r", "Escape")
    assert saved()["Video"] and saved()["Bars"] == 3

    key("Down", "Return", "Down", "Escape", "ctrl+s")
    assert saved()["Output"] == "", "cancel a device change"
    key("Return", "Down", "Return")
    assert saved()["Output"], "choose SDL's dummy playback device"
    key("Return", "ctrl+r", "Return")
    assert saved()["Output"] == "", "restore default output"

    key("Down", "Return", "Return", "ctrl+s")
    assert not saved()["Preview"], "Audio"
    key("ctrl+r", "Down", "Right", "Down", "Left", "ctrl+s")
    assert saved()["MenuVolume"] == 37 and saved()["Volume"] == 75, "independent audio controls"
    key("ctrl+r", "Up", "ctrl+r", "ctrl+s")
    assert saved()["MenuVolume"] == 32 and saved()["Volume"] == 80, "reset both volumes"
    key("Escape", "Down", "Return", "Return", "ctrl+s")
    assert saved()["Preview"] and saved()["ShowHiddenFolders"], "Paths"
    key("Return", "Down", "Return", "ctrl+s")
    assert saved()["Folders"] == [str(folder), str(home)], "add a song folder"
    key("Return", "Escape", "Escape", "Up", "Up")
    assert saved()["Folders"] == [str(folder)] and not saved()["ShowHiddenFolders"]
    assert saved()["Port"] == 32891, "preserve a custom port"
    wait(lambda: len(songs()) == 2, "rescan after leaving Paths")


def check_menu_tint():
    # A single still cannot catch a flash of the previous shade when one
    # crossfade ends and the next begins. Sample across several handoffs.
    def distance(a, b):
        return max(abs(x - y) for x, y in zip(a, b))

    start = ImageGrab.grab()
    colors = [start.getpixel((430, 290))]
    deadline = monotonic() + 3.2
    while monotonic() < deadline:
        sleep(.025)
        image = ImageGrab.grab()
        assert image.getpixel((1000, 355)) == start.getpixel((1000, 355)), "singer keeps its color"
        colors.append(image.getpixel((430, 290)))

    assert any(abs(c[0] - colors[0][0]) > 10 for c in colors), "cycling menu tint"
    for step in (1, 2):
        for a, b, c in zip(colors, colors[step:], colors[2 * step:]):
            jump = min(distance(a, b), distance(b, c)) - distance(a, c)
            assert jump < 10, "tint jumped back to an earlier shade"


def exercise(home, folder):
    wait(lambda: len(songs()) == 2, "server did not start")
    wait(lambda: max(ImageGrab.grab().getpixel((430, 290))) > 20, "home screen")
    check_menu_tint()
    configure(home, folder)
    # KeyDown must leave printable input for Avalonia's TextInput event.
    # With no filtering, Home would select the duet instead of the solo.
    key("Return", "s", "o", "l", "o", "Home", "ctrl+f")
    favorites = json.loads((home / "settings.json").read_text())["Favorites"]
    assert favorites == [str(folder / "test.txt")], "keyboard search and favorite shortcut"
    key("Escape", "End", "Return")
    sleep(2)
    first = pixels()
    sleep(.4)
    assert first != pixels(), "moving video"
    key("ctrl+p")
    sleep(.4)
    paused = pixels()
    sleep(.4)
    assert paused == pixels(), "pause freezes video"
    key("Down")
    assert paused != pixels(), "pause menu moves to Restart"
    key("Up")
    wait(lambda: paused == pixels(), "pause menu returns to Resume")
    key("Print")
    check_screenshot(home, paused)
    wait(lambda: pixels() != paused, "screenshot notification")
    wait(lambda: pixels() == paused, "notification should expire on a still stage")
    key("ctrl+p", "ctrl+F6", "ctrl+shift+F6")
    settings = home / "settings.json"
    assert json.loads(settings.read_text())["Gaps"][str(folder / "test.txt")] == 110
    key("ctrl+F7", "ctrl+F5", "ctrl+b", "ctrl+s", "ctrl+c", "ctrl+v", "ctrl+h", "ctrl+k", "ctrl+l")
    key("ctrl+Right", "ctrl+Left", "ctrl+Home", "ctrl+shift+r")
    sleep(.5)
    key("ctrl+r", "Escape")
    sleep(.4)
    key("Return")
    sleep(.9)
    # A guest joining after a direct start must not insert Skip before Abort.
    duet = next(s for s in songs() if s["Title"] == "Duet")
    api("add", dict(duet, RequestedBy="Guest"))
    key("ctrl+p", "Down", "Down", "Return")
    wait(lambda: json.loads(settings.read_text())["Broken"] == [str(folder / "test.txt")], "Abort flags song")
    api("remove", {"songId": 0, "entryId": queue()[0]["EntryId"]})
    key("ctrl+b")
    wait(lambda: not json.loads(settings.read_text())["Broken"], "clear broken flag")
    key("F4", "Up", "Down", "F4", "ctrl+r")
    sleep(.5)
    assert json.loads(settings.read_text())["Gaps"][str(folder / "test.txt")] == -10

    api("add", dict(duet, RequestedBy="Guest"))
    key("Down", "Return")
    api("remove", {"songId": 0, "entryId": queue()[0]["EntryId"]})
    key("Return")
    assert not queue(), "a withdrawn request cannot start from the browser popup"

    api("add", dict(duet, RequestedBy="Guest"))
    key("Down", "Return", "Down", "Down", "Down", "Return")
    wait(lambda: not queue(), "Clear playlist from the browser popup")

    api("add", dict(duet, RequestedBy="Guest"))
    key("Down", "Return", "Return")
    sleep(.8)
    start_menu = pixels()
    # Ignore temporary notifications at the edge when recognizing the picker again.
    picker_area = (385, 235, 981, 530)
    picker = ImageGrab.grab(bbox=picker_area).tobytes()
    sleep(.35)
    assert pixels() == start_menu, "pre-song menu holds the first video frame"
    key("Down", "Right")
    assert pixels() != start_menu, "selected duet part should change"
    key("Down")
    sleep(5.2)
    assert len(queue()) == 1, "a highlighted Quit must never auto-start a song"
    key("Return")
    assert len(queue()) == 1, "cancelled part selection lost the request"
    # Wait for the picker to open before cancelling. Opening the decoder can
    # take longer than the delay between key presses on a busy test machine.
    key("Return")
    wait(lambda: ImageGrab.grab(bbox=picker_area).tobytes() == picker, "reopen the duet picker")
    api("remove", {"songId": 0, "entryId": queue()[0]["EntryId"]})
    key("Return")
    assert not queue(), "cancelled guest should be gone"
    wait(lambda: ImageGrab.grab(bbox=picker_area).tobytes() != picker, "leave the cancelled duet picker")
    api("add", dict(duet, RequestedBy="Guest"))
    key("Return", "Return")
    wait(lambda: not queue(), "start duet after a guest cancellation")
    sleep(2)
    key("Escape", "Up", "Return", "Escape", "Escape")


def click(x, y, button=1):
    sp.run(["xdotool", "mousemove", str(x), str(y), "click", str(button)], check=True)
    sleep(.22)


def pointer_controls(home, folder):
    settings = home / "settings.json"
    settings.write_text(json.dumps({"Timeout": 0, "Normalize": False, "Preview": False}))

    def saved():
        return json.loads(settings.read_text())

    def back():
        click(1000, 410, button=3)

    with sp.Popen([app, "--port", "32891", folder]) as game:
        try:
            wait(lambda: len(songs()) == 2, "mouse fixture")
            wait(lambda: max(ImageGrab.grab().getpixel((430, 290))) > 20, "home screen")
            click(250, 424)  # Configure
            click(250, 247)  # Game
            click(325, 336)  # centered lyrics
            back()
            assert saved()["Centered"], "click a settings value"

            click(250, 425)  # Audio Devices
            click(795, 201)
            assert saved()["Output"], "choose an output with the mouse"
            click(250, 602)  # Paths
            click(115, 179)
            back()
            assert saved()["ShowHiddenFolders"], "toggle hidden folders"
            back()

            duet = next(song for song in songs() if song["Title"] == "Duet")
            click(250, 336)  # Playlist
            api("add", dict(duet, RequestedBy="Guest"))
            sleep(.4)
            click(290, 179)  # request actions
            click(678, 384)  # remove
            wait(lambda: not queue(), "remove an incoming request by clicking")
            back()

            click(565, 585)  # selected duet cover
            sleep(.5)
            click(683, 350)  # Start
            sleep(.8)
            playing = pixels()
            wait(lambda: pixels() != playing, "moving duet video")
            key("ctrl+p")
            sleep(.4)
            paused = pixels()
            click(683, 333)  # Resume
            wait(lambda: pixels() != paused, "resume from the pause popup")
            key("ctrl+p")
            click(683, 434)  # Quit to browser
            back()
            click(250, 515)  # Quit
            assert game.wait(timeout=5) == 0
            assert saved()["Plays"] == {str(folder / "duet.txt"): 1}
        finally:
            if game.poll() is None:
                game.kill()
    print("Mouse navigation, settings, remote queue update, song selection and pause passed.")


def unattended_playback(home, folder):
    # The first song ends naturally. No input should be needed to start the
    # next request, including the five-second wait for duet part selection.
    settings = home / "settings.json"
    settings.write_text(json.dumps({"Timeout": 1, "Normalize": False, "Preview": False}))
    solo = folder / "test.txt"
    solo.write_text("#END:1\n" + solo.read_text())

    with sp.Popen([app, "--port", "32891", folder]) as game:
        try:
            wait(lambda: len(songs()) == 2, "unattended playback fixture")
            library = {song["Title"]: song for song in songs()}
            for title in ("Solo", "Duet"):
                api("add", dict(library[title], RequestedBy="Guest"))
            assert len(queue()) == 2
            key("Down", "Return")
            wait(lambda: len(queue()) == 1, "playlist timeout starts the first request")
            wait(lambda: not queue(), "song end and part timeout advance the queue", timeout=13)

            key("ctrl+p", "Up", "Return", "Escape", "Escape")
            assert game.wait(timeout=5) == 0
            assert json.loads(settings.read_text())["Plays"] == {str(solo): 1, str(folder / "duet.txt"): 1}
        finally:
            if game.poll() is None:
                game.kill()
    print("Unattended playback, end of audio and automatic duet selection passed.")


def missing_chart(home, folder):
    # A guest request can outlive its chart. Let the playlist timeout start
    # it, then use a browser shortcut to prove recovery without a restart.
    settings = home / "settings.json"
    settings.write_text(json.dumps({"Timeout": 1, "Normalize": False, "Preview": False}))
    log = home / "errors.txt"
    with log.open("w") as errors, sp.Popen([app, "--port", "32891", folder], stderr=errors) as game:
        try:
            wait(lambda: len(songs()) == 2, "reopen the cached library")
            solo = next(s for s in songs() if s["Title"] == "Solo")
            api("add", dict(solo, RequestedBy="Guest"))
            (folder / "test.txt").unlink()
            key("Down", "Return")
            wait(lambda: "test.txt" in log.read_text(), "report the missing chart")
            key("ctrl+f")
            wait(lambda: json.loads(settings.read_text()).get("Favorites"), "return to browsing")
            assert len(queue()) == 1, "failed playback must not consume the request"
            key("Escape", "Escape")
            assert game.wait(timeout=5) == 0
        finally:
            if game.poll() is None:
                game.kill()


def capture_menus(library, target):
    target.mkdir(parents=True, exist_ok=True)
    screens = [
        ("home", []),
        ("options", ["Down", "Down", "Return"]),
        ("library", ["Escape", "Up", "Up", "Return"]),
        ("browser-popup", ["Insert", "Down", "Return"]),
        ("queue", ["Down", "Down", "Return"]),
    ]
    for theme in ("default", "dark-green", "performous+ (Black)", "performous+ (Colors)"):
        prefix = theme.removeprefix("performous+ (").rstrip(")").lower()
        with tempfile.TemporaryDirectory() as home:
            os.environ["KARAOKOUS_HOME"] = home
            # Supply one background so the random queue art matches across builds.
            art = Path(home) / "themes" / theme / "backgrounds"
            art.mkdir(parents=True)
            shutil.copyfile(app.parent / "data/backgrounds/blue_band.svg", art / "blue_band.svg")
            with sp.Popen([app, "--port", "0", "--theme", theme, library]) as game:
                try:
                    sleep(2.2)
                    for name, keys in screens:
                        key(*keys)
                        sleep(.55)
                        assert game.poll() is None, f"{theme} exited during {name}"
                        ImageGrab.grab().save(target / f"{prefix}-live-{name}.png")
                finally:
                    game.terminate()


if sys.argv[2:3] == ["--menus"]:
    capture_menus(Path(sys.argv[3]), Path(sys.argv[4]))
    sys.exit()


with tempfile.TemporaryDirectory() as temp:
    home = Path(temp)
    os.environ.update(KARAOKOUS_HOME=temp, HOME=temp)
    folder = home / "songs"
    create_fixture(folder)
    with sp.Popen([app, "--port", "32891", folder], stderr=sp.PIPE, text=True) as game:
        try:
            exercise(home, folder)
            game.wait(timeout=5)
        finally:
            if game.poll() is None:
                game.kill()
            errors = game.stderr.read()
            if errors:
                print(errors)
    assert game.returncode == 0 and not errors
    profile = json.loads((home / "settings.json").read_text())
    assert len(profile["Favorites"]) == 1
    # Solo was started twice. Reloading it and cancelling the first duet
    # during part selection should not count as additional turns.
    assert profile["Plays"] == {str(folder / "test.txt"): 2, str(folder / "duet.txt"): 1}, profile["Plays"]
    assert profile["Centered"] and not profile["Shadow"] and not profile["Progressive"]
    assert profile["MutedVocals"] and profile["Suppress"]
    missing_chart(home, folder)
    print("Settings, playback, video, pause, persistence, guest cancellation and missing chart recovery passed.")

with tempfile.TemporaryDirectory() as temp:
    home = Path(temp)
    os.environ.update(KARAOKOUS_HOME=temp, HOME=temp)
    folder = home / "songs"
    create_fixture(folder)
    pointer_controls(home, folder)
    unattended_playback(home, folder)
