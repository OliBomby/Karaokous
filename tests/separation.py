"""Time fresh end-to-end exports and catch mix reuse or CPU fallback on a GPU host."""

import argparse
import json
import os
from pathlib import Path
import random
import shutil
import subprocess
import tempfile
import time
import wave


def probe_path(app):
    folders = [app.parent, Path(r"C:\msys64\ucrt64\bin"), Path(r"C:\msys64\mingw64\bin"),
               Path("/opt/homebrew/opt/ffmpeg-full/bin"), Path("/usr/local/opt/ffmpeg-full/bin")]
    if os.getenv("KARAOKE_NATIVE"):
        folders.insert(0, Path(os.environ["KARAOKE_NATIVE"]))
    for folder in folders:
        if path := shutil.which("ffprobe", path=str(folder)):
            return path
    return "ffprobe"


def exercise(options, model):
    # A fresh chart for every export prevents an old mix from passing this check.
    with tempfile.TemporaryDirectory(prefix="karaoke inference ") as folder:
        chart = Path(folder) / "check.txt"
        chart.write_text("#TITLE:Noise\n#ARTIST:Test\n#AUDIO:test.wav\n#BPM:120\n: 0 1 0 Test\nE\n")
        with wave.open(str(chart.with_name("test.wav")), "wb") as track:
            track.setparams((2, 2, 44100, 0, "NONE", ""))
            noise = random.Random(42)
            for _ in range(options.seconds):
                track.writeframes(noise.randbytes(44100 * 4))

        command = [options.app, "--separate", chart, "--" + model]
        if options.require_gpu:
            command.append("--require-gpu")
        start = time.monotonic()
        result = subprocess.run(command, stdout=subprocess.PIPE, text=True)
        elapsed = time.monotonic() - start
        print(result.stdout, end="")
        if result.returncode:
            assert not list(Path(folder).glob("*.ogg")), "partial mix leaked"
            result.check_returncode()
        assert "Backend: " in result.stdout and "100%" in result.stdout
        if options.require_gpu:
            assert "Backend: CPU" not in result.stdout
            assert any(f"Backend: {name}" in result.stdout for name in ("DirectML", "Core ML", "CUDA"))

        mix = chart.with_name("test.off-vocal.ogg")
        assert mix.name in chart.with_suffix(".off-vocal.txt").read_text()
        probe = subprocess.check_output([probe_path(options.app), "-v", "error", "-show_streams",
                                         "-show_format", "-of", "json", mix])
        data = json.loads(probe)
        audio = data["streams"][0]
        assert (audio["codec_name"], audio["channels"], audio["sample_rate"]) == ("vorbis", 2, "44100")
        assert "REPLAYGAIN_TRACK_GAIN" in audio["tags"]
        assert abs(float(data["format"]["duration"]) - options.seconds) < .001
        print(f"{model}: {options.seconds} s of input in {elapsed:.2f} s including setup")


parser = argparse.ArgumentParser(description=__doc__)
parser.add_argument("app", type=lambda p: Path(p).resolve())
parser.add_argument("--require-gpu", action="store_true")
parser.add_argument("--seconds", type=int, default=1)
parser.add_argument("--model", choices=["mdx", "roformer"])
args = parser.parse_args()
if args.seconds < 1:
    parser.error("Provide a positive duration")
for name in ([args.model] if args.model else ["mdx", "roformer"]):
    exercise(args, name)
