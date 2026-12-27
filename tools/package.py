"""Publish a self-contained desktop archive, or stage just the media tools for tests."""

import argparse
import hashlib
import os
from pathlib import Path
import shutil
import subprocess
import tempfile
import urllib.request

ROOT = Path(__file__).resolve().parents[1]
RELEASE = "https://github.com/shaka-project/static-ffmpeg-binaries/releases/download/n8.1.2-2"
SHA256 = {
    "ffmpeg-linux-x64": "9eac5b2b5076db5ff853a6fa0dcd6b8de7d0cac8481eadda6c47cd935825f1ee",
    "ffmpeg-osx-arm64": "bae78d9849a6e99eadcc83872f4de68adbd149d0847290bbada612d25c12f15e",
    "ffmpeg-osx-x64": "241c8d5718ceb8b6741887cc13b70cf2b07bf5393356407c83fafe798d0b0930",
    "ffmpeg-win-x64.exe": "e86f2793c73ae6ab4256428a7b5a75a3d323fcd743a7272a948e77f916a87da0",
    "ffprobe-linux-x64": "065d3c56926052a76e884c4e4b51b7d95248da9391ab7effdcca6b94ceab98cf",
    "ffprobe-osx-arm64": "e510a6099182ab55ab062f7e29d3662e587a954a39d0bbae0c6aa3ad110b5478",
    "ffprobe-osx-x64": "c5a93f563e7b3e27b73af99aaa1b06db4140c6ed2ae0e1baa2819f648b0dc87e",
    "ffprobe-win-x64.exe": "ec5099f30ff7b151ef6db4b2d4e7fcc97660c8b82a184567daa4c8eb6ed2eb5a",
}


def media_tools(rid, destination):
    destination.mkdir(parents=True, exist_ok=True)
    suffix = ".exe" if rid == "win-x64" else ""
    for tool in ("ffmpeg", "ffprobe"):
        name = f"{tool}-{rid}{suffix}"
        with tempfile.TemporaryDirectory(dir=destination) as folder:
            temp = Path(folder) / name
            if cache := os.getenv("KARAOKOUS_TOOL_CACHE"):
                shutil.copyfile(Path(cache) / name, temp)
            else:
                urllib.request.urlretrieve(f"{RELEASE}/{name}", temp)

            if hashlib.sha256(temp.read_bytes()).hexdigest() != SHA256[name]:
                raise ValueError(f"Checksum mismatch for {name}")
            temp.chmod(0o755)
            temp.replace(destination / (tool + suffix))


def check_libraries(app):
    # An interrupted ReadyToRun publish can leave an empty cached assembly.
    # A subsequent publish can copy it without reporting a build error.
    for library in app.glob("*.dll"):
        if library.stat().st_size == 0:
            raise ValueError(f"Empty library {library.name}. Clean the build outputs and republish.")


def package(rid, output, worker):
    with tempfile.TemporaryDirectory() as work:
        app = Path(work) / "Karaokous"
        worker_path = [f"-p:WorkerPath={worker.resolve()}"] if worker else []
        subprocess.run(["dotnet", "publish", "src", "-c", "Release", "-r", rid,
                        "--self-contained", "true", "-p:PublishReadyToRun=true", "-o", str(app), *worker_path,
                        f"-p:NuGetLockFilePath={work}/publish.lock.json"], cwd=ROOT, check=True)

        check_libraries(app)

        # The artwork generator runs locally, including for cross-published archives.
        subprocess.run(["dotnet", "run", "--project", "tools", "-c", "Release",
                        "-p:UseCurrentRuntimeIdentifier=true", *worker_path,
                        f"-p:NuGetLockFilePath={work}/art.lock.json",
                        "--", app / "data", app / "menu"], cwd=ROOT, check=True)
        media_tools(rid, app)
        # Native graphics packages also ship large Windows debugger symbols.
        for symbols in app.glob("*.pdb"):
            symbols.unlink()
        for name in ("Authors.txt", "LICENSE.md", "NOTICE.md", "README.md", "CONTRIBUTING.md", "COMPARISON.md"):
            shutil.copy(ROOT / name, app)
        for name in ("docs", "license"):
            shutil.copytree(ROOT / name, app / name)
        (app / "tests").mkdir()
        shutil.copy(ROOT / "tests/separation.py", app / "tests")
        if rid.startswith("osx"):
            shutil.copy(ROOT / "tools/Karaokous.command", app)
        if rid.startswith("win"):
            shutil.copy(ROOT / "tools/Karaokous.cmd", app)

        output.mkdir(parents=True, exist_ok=True)
        kind = "zip" if rid.startswith("win") else "gztar"
        print(shutil.make_archive(str(output / f"Karaokous-{rid}"), kind, work, "Karaokous"))


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("rid", choices=["linux-x64", "win-x64", "osx-x64", "osx-arm64"])
    parser.add_argument("--output", type=Path, default=ROOT / "artifacts")
    parser.add_argument("--worker", type=Path, help="Prebuilt target worker for cross-publishing")
    parser.add_argument("--tools-only", type=Path, metavar="DIRECTORY")
    args = parser.parse_args()
    if args.tools_only:
        media_tools(args.rid, args.tools_only)
    else:
        package(args.rid, args.output, args.worker)
