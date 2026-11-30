"""Stage the pinned Embree runtime and notices from Intel's release archives."""

import argparse
import hashlib
from pathlib import Path
import shutil
import tempfile
from urllib.request import urlopen
from zipfile import ZipFile

VERSION = "4.5.0"
RELEASE = f"https://github.com/RenderKit/embree/releases/download/v{VERSION}"
PLATFORMS = {
    "osx-arm64": ("arm64.macosx", "3517a6a1bf643dad5539bf53a5eda3670083c33fa9766233f059f8e597d09353"),
    "osx-x64": ("x86_64.macosx", "23cc087bc744a7d3919e8a1b4be0343bc0adea283d7ce27c3d6ad86b9633bc07"),
    "win-x64": ("x64.windows", "06771c1463008e2fac2c9ae165902de302946f70b1b0fd21f91c55a4c88683f6"),
}
NOTICES = ("LICENSE.txt", "third-party-programs.txt", "third-party-programs-TBB.txt")


def extract(archive_path, checksum, rid, output):
    digest = hashlib.sha256()
    with archive_path.open("rb") as source:
        for block in iter(lambda: source.read(1024 * 1024), b""):
            digest.update(block)
    if digest.hexdigest() != checksum:
        raise SystemExit(f"SHA-256 mismatch for {archive_path}")

    with ZipFile(archive_path) as archive:
        if rid.startswith("osx-"):
            files = {
                "libembree4.dylib": "lib/libembree4.4.dylib",
                "libtbb.12.dylib": "lib/libtbb.12.17.dylib",
            }
            doc = "doc"
        else:
            files = {name: f"bin/{name}" for name in ("embree4.dll", "tbb12.dll", "tbbmalloc.dll")}
            doc = "share/doc/Embree_superbuild"
        files.update({f"embree-notices/{name}": f"{doc}/{name}" for name in NOTICES})

        for name, entry in files.items():
            destination = output / name
            destination.parent.mkdir(parents=True, exist_ok=True)
            with archive.open(entry) as source, destination.open("wb") as target:
                shutil.copyfileobj(source, target)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("rid", choices=PLATFORMS)
    parser.add_argument("output", type=Path)
    parser.add_argument("--archive", type=Path, help="Use a previously downloaded release ZIP")
    args = parser.parse_args()
    suffix, checksum = PLATFORMS[args.rid]
    if args.archive:
        extract(args.archive, checksum, args.rid, args.output)
        return

    name = f"embree-{VERSION}.{suffix}.zip"
    with tempfile.TemporaryDirectory() as directory:
        path = Path(directory) / name
        with urlopen(f"{RELEASE}/{name}", timeout=60) as response, path.open("wb") as target:
            shutil.copyfileobj(response, target)
        extract(path, checksum, args.rid, args.output)


if __name__ == "__main__":
    main()
