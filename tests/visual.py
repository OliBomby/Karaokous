"""Check Linux software-rendered pixels or measure two sets of screenshots."""

import argparse
import hashlib
import json
from pathlib import Path
from statistics import mean, median

from PIL import Image, ImageChops, ImageStat

REFERENCES = Path(__file__).parent


def pixels(path):
    with Image.open(path) as image:
        return image.convert("RGB")


def digest(path):
    image = pixels(path)
    return f"{image.width}x{image.height} " + hashlib.sha256(image.tobytes()).hexdigest()


def compare(before, after):
    left, right = pixels(before), pixels(after)
    if left.size != right.size:
        raise ValueError(f"{before.name} changed size from {left.size} to {right.size}")

    difference = ImageChops.difference(left, right)
    return round(mean(ImageStat.Stat(difference).mean), 5)


def verify(actual, expected):
    changed = sorted(name for name in actual.keys() | expected.keys()
                     if actual.get(name) != expected.get(name))
    if changed:
        raise SystemExit("Changed or missing frames\n" + "\n".join(changed))
    print(f"Matched {len(actual)} frames exactly.")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("folder", type=Path)
    parser.add_argument("--menus", action="store_true", help="Check desktop menus instead of stage fixtures")
    group = parser.add_mutually_exclusive_group()
    group.add_argument("--reference", type=Path, help="Measure RGB differences against a second folder")
    group.add_argument("--record", action="store_true", help="Replace the reviewed Linux reference hashes")
    args = parser.parse_args()
    suite = "menus" if args.menus else "frames"
    golden = REFERENCES / f"{suite}-linux-x64.json"
    expected_count = 116 if args.menus else 135
    frames = sorted(args.folder.glob("*.png"))
    if not frames:
        parser.error("No PNG captures found")

    if args.reference:
        if {p.name for p in frames} != {p.name for p in args.reference.glob("*.png")}:
            parser.error("The two folders must contain the same frame names")
        scores = {p.name: compare(args.reference / p.name, p) for p in frames}
        for name, value in sorted(scores.items(), key=lambda pair: -pair[1]):
            print(f"{value:9.5f}  {name}")
        print(f"{len(scores)} pairs, median channel difference {median(scores.values()):.5f} / 255")
    else:
        # Live captures include clocks and transitions. Only compare those by eye or metric.
        actual = {p.name: digest(p) for p in frames if "-live-" not in p.name}
        if args.record:
            if len(actual) != expected_count:
                parser.error(f"Expected the complete set of {expected_count} fixed frames")
            golden.write_text(json.dumps(actual, indent=2) + "\n")
        else:
            verify(actual, json.loads(golden.read_text()))
