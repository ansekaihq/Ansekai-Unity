#!/usr/bin/env python3
"""Puts the native libraries built by Ansekai-Native into the package, where Unity looks for them, and writes their .meta files.

Usage: python3 tools~/assemble.py <folder with the libraries> [--require-all] [--check]

The folder holds the files of a release of Ansekai-Native under their asset names. The libraries are not kept in git, a release
of this package assembles them. With --check every library must be the one tools~/native.json names, tools~/pin-native.py writes
that file. Run it from the root of the repo.
"""
import hashlib
import json
import os
import shutil
import subprocess
import sys

# Asset of Ansekai-Native -> where it goes in the package
LIBRARIES = {
    "ansekai-windows-x86_64.dll": "Runtime/Plugins/Windows/x86_64/ansekai.dll",
    "libansekai-macos.dylib": "Runtime/Plugins/macOS/libansekai.dylib",
    "libansekai-linux-x86_64.so": "Runtime/Plugins/Linux/x86_64/libansekai.so",
    "libansekai-android-arm64.so": "Runtime/Plugins/Android/arm64-v8a/libansekai.so",
    "libansekai-ios-arm64.a": "Runtime/Plugins/iOS/libansekai.a",
}


def check(folder):
    """Every library is byte for byte the one of the release this package was made and tested with."""
    with open(os.path.join(os.path.dirname(os.path.abspath(__file__)), "native.json")) as file:
        known = json.load(file)

    for asset in LIBRARIES:
        path = os.path.join(folder, asset)

        if not os.path.exists(path):
            continue

        with open(path, "rb") as file:
            digest = hashlib.sha256(file.read()).hexdigest()

        if known["sha256"].get(asset) != digest:
            raise SystemExit(asset + " isn't the one of " + known["tag"] + " in tools~/native.json: " + digest)

    print("every library is the one of", known["tag"])


def main():
    arguments = [argument for argument in sys.argv[1:] if not argument.startswith("--")]
    require_all = "--require-all" in sys.argv

    if len(arguments) != 1 or not os.path.isdir(arguments[0]):
        raise SystemExit(__doc__)

    if "--check" in sys.argv:
        check(arguments[0])

    missing = []

    for asset, target in LIBRARIES.items():
        source = os.path.join(arguments[0], asset)

        if not os.path.exists(source):
            missing.append(asset)
            continue

        os.makedirs(os.path.dirname(target), exist_ok=True)
        shutil.copyfile(source, target)
        print("placed", target)

    if missing:
        print("missing:", ", ".join(missing))

        if require_all:
            raise SystemExit("a release of the package needs every library")

    # The metas tell Unity which platform loads which library
    subprocess.run([sys.executable, os.path.join(os.path.dirname(os.path.abspath(__file__)), "make-meta.py")], check=True)


main()
