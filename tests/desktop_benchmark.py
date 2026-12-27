"""Compare two Linux builds under Xvfb using an identical silent chart."""

import argparse
import csv
import os
from pathlib import Path
import signal
from statistics import mean
import subprocess as sp
import tempfile
from time import monotonic, sleep

from Xlib import X, display
from Xlib.ext import damage


def fixture(folder):
    # A 32px gray marker changes each source frame. Its position is clear of
    # lyrics, overlays and progress. Sampling counts distinct frames on X11.
    track = folder / 'track.mp4'
    marker = "nullsrc=s=32x32:r=30:duration=20,geq=lum='16+mod(40*N,216)':cb=128:cr=128"
    sp.run(['ffmpeg', '-v', 'error', '-f', 'lavfi', '-i', 'testsrc2=s=1280x720:r=30:duration=20',
            '-f', 'lavfi', '-i', marker, '-filter_complex', '[0][1]overlay=624:344',
            '-threads', '3', '-c:v', 'mpeg4', '-q:v', '4', track], check=True)
    sp.run(['ffmpeg', '-v', 'error', '-f', 'lavfi', '-i', 'anullsrc=r=48000:cl=stereo',
            '-t', '20', '-c:a', 'libopus', folder / 'track.ogg'], check=True)
    sp.run(['ffmpeg', '-v', 'error', '-f', 'lavfi', '-i', 'color=0x506480:s=1366x768',
            '-frames:v', '1', folder / 'back.png'], check=True)
    chart = folder / 'song.txt'
    chart.write_text("""#TITLE:Acceptance Test
#ARTIST:Studio
#BPM:120
#AUDIO:track.ogg
#VIDEO:track.mp4
#BACKGROUND:back.png
: 0 16 2 Light
: 16 16 4  up
: 32 16 6  the
: 48 16 8  sky
- 64
: 64 16 2 Sing
: 80 16 2  with
: 96 16 2  me
E
""")
    return chart


def process_tree(pid):
    # Include active FFmpeg processes and CPU time from exited children.
    jobs = [pid]
    cpu = pages = 0
    for job in jobs:
        path = Path(f'/proc/{job}')
        try:
            cols = (path / 'stat').read_text().split()
            cpu += sum(map(int, cols[13:17]))
            pages += int(cols[23])
            for task in (path / 'task').iterdir():
                jobs.extend((task / 'children').read_text().split())
        except OSError:
            pass  # A decoder can exit during sampling.
    return cpu / os.sysconf('SC_CLK_TCK'), pages * os.sysconf('SC_PAGESIZE') / 1048576


def blue(x, y):
    return root.get_image(x, y, 1, 1, X.ZPixmap, 0xffffffff).data[0]


def count_updates():
    # A full-width X11 damage event counts a window update. The video
    # marker is sampled independently because lyrics can move between frames.
    count = 0
    while connection.pending_events():
        event = connection.next_event()
        if hasattr(event, 'area') and event.area.width == 1366 and event.area.y == 0:
            count += 1
    return count


def sample(app, scene):
    video = scene == 'play'
    seconds = 5 if video else 2.5
    cpu, rss = process_tree(app.pid)
    memory = [rss]
    previous = blue(683, 384)
    changes = []
    updates = 0
    count_updates()

    start = monotonic()
    next_sample = start + .25
    while monotonic() - start < seconds:
        if monotonic() >= next_sample:
            memory.append(process_tree(app.pid)[1])
            next_sample += .25
        if video:
            value = blue(683, 384)
            if abs(value - previous) > 16:
                previous = value
                changes.append(monotonic())
        updates += count_updates()
        sleep(.002 if video else .008)

    elapsed = monotonic() - start
    cpu_used = process_tree(app.pid)[0] - cpu
    result = dict(cpu_percent=round(100 * cpu_used / elapsed, 1),
                  rss_mib=round(mean(memory), 1),
                  window_updates_s=round(updates / elapsed, 1))
    if video:
        gaps = sorted(1000 * (b - a) for a, b in zip(changes, changes[1:]))
        if not gaps:
            raise RuntimeError('No video changes detected')
        result['video_fps'] = round(len(changes) / elapsed, 2)
        result['video_gap_p95_ms'] = round(gaps[int(.95 * len(gaps))], 1)
    return result


def press(*keys):
    for key in keys:
        sp.run(['xdotool', 'key', key], check=True)
        sleep(.12)


def wait_for_menu(app, started):
    # Wait for the home artwork and selected menu row, past the black window.
    while blue(430, 290) < 32 or blue(235, 247) < 30:
        if monotonic() - started > 10 or app.poll() is not None:
            raise RuntimeError('The home menu did not appear')
        sleep(.003)
    startup = round((monotonic() - started) * 1000, 1)
    sleep(1)
    window = sp.check_output(['xdotool', 'search', '--onlyvisible', '--name', '^Karaokous$'])
    sp.run(['xdotool', 'windowfocus', window.splitlines()[0]], check=True)
    return startup


def measure(app, name, index, started, writer):
    startup = wait_for_menu(app, started)
    for scene, keys, settle in [
        ('home', (), 0),
        ('playlist', ('Down', 'Return'), .85),
        ('browser', ('Escape',), .85),
        ('play', ('Return',), 2.5),
        ('paused', ('Escape',), .9),
    ]:
        press(*keys)
        sleep(settle)
        data = sample(app, scene)
        print(index, name, scene, startup, data, flush=True)
        if index > 0:
            writer.writerow(dict(name=name, run=index, scene=scene, startup_ms=startup, **data))


def run(name, exe, chart, index, writer):
    with tempfile.TemporaryDirectory() as home:
        (Path(home) / 'settings.json').write_text('{"Normalize":false,"Preview":false,"Timeout":0}')
        env = dict(os.environ, KARAOKOUS_HOME=home, HOME=home, SDL_AUDIODRIVER='dummy',
                   XDG_CONFIG_HOME=home + '/.config', XDG_CACHE_HOME=home + '/.cache')
        if blue(430, 290) >= 5:
            raise RuntimeError('Run under a fresh 1366x768 Xvfb display')

        args = [exe, '--local', '--port', '33821', chart.parent]
        started = monotonic()
        with sp.Popen(args, env=env, cwd=home, stdout=sp.DEVNULL) as app:
            try:
                measure(app, name, index, started, writer)
                app.send_signal(signal.SIGINT)
                if app.wait(timeout=8) != 0:
                    raise RuntimeError('Player exited with an error')
            finally:
                if app.poll() is None:
                    app.kill()


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('before', type=Path)
    parser.add_argument('after', type=Path)
    parser.add_argument('output', type=Path)
    parser.add_argument('--pairs', type=int, default=5)
    options = parser.parse_args()
    builds = [('before', options.before.resolve()), ('after', options.after.resolve())]

    connection = display.Display()
    connection.damage_query_version()
    root = connection.screen().root
    watch = root.damage_create(damage.DamageReportRawRectangles)
    fields = ['name', 'run', 'scene', 'startup_ms', 'cpu_percent', 'rss_mib',
              'window_updates_s', 'video_fps', 'video_gap_p95_ms']

    with tempfile.TemporaryDirectory() as folder, options.output.open('x') as log:
        writer = csv.DictWriter(log, fields, lineterminator='\n')
        writer.writeheader()
        chart = fixture(Path(folder))
        # Warm each build once, then alternate which build goes first.
        for index in range(options.pairs + 1):
            for name, exe in builds if index % 2 else builds[::-1]:
                run(name, exe, chart, index, writer)
                log.flush()
                sleep(.3)
