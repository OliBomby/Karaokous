"""Generate a repeatable, silent UltraStar library for scan and search timings."""

import argparse
import os
from pathlib import Path
import wave


def write_silence(path):
    with wave.open(str(path), "wb") as track:
        track.setparams((1, 1, 8000, 0, "NONE", ""))
        track.writeframes(b"\x80" * (8000 * 70))


def notes():
    for index in range(128):
        if index and index % 8 == 0:
            yield f"- {4 * index - 1}"
        yield f": {4 * index} 3 1  Test"


def generate(root, count):
    # Refuse to mix generated files with an existing library.
    root.mkdir(parents=True)
    artists = ["Studio", "Café", "Sol", "Luna", "東京", "Лето", "Morgen", "Night"]
    titles = ["River", "Valley", "海", "City", "Forêt", "Hill", "Forest", "Sun", "Lake", "Bay"]
    body = "\n".join(notes())

    for index in range(count):
        folder = root / f"set{index // 10000:02}" / f"{index:06}"
        folder.mkdir(parents=True)
        track = folder / "silence.wav"
        # Stay below common hard link limits and avoid copying audio per song.
        if index % 1000 == 0:
            write_silence(track)
            source = track
        else:
            os.link(source, track)

        artist = artists[index % len(artists)]
        title = titles[index % len(titles)]
        chart = (f"#ARTIST:{artist} {index % 4093:04}\n#TITLE:{title} {index:06}\n"
                 f"#MP3:silence.wav\n#BPM:120\n#GAP:0\n{body}\nE\n")
        (folder / "song.txt").write_text(chart, encoding="utf-8")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("folder", type=Path)
    parser.add_argument("--count", type=int, default=100_000)
    args = parser.parse_args()
    generate(args.folder, args.count)
    print(f"Generated {args.count:,} charts in {args.folder}")
