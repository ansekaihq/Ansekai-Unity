#!/usr/bin/env python3
"""Writes tools~/native.json: the release of Ansekai-Native the next release of this package is made with, and the SHA-256 of its libraries.

Usage: python3 tools~/pin-native.py <tag, like v1.4.0>

Run it after every release of Ansekai-Native, try the package with it and commit the file. The release of the package takes this tag
and nothing else, and stops when a library isn't the one that was tried. It needs gh, run it from the root of the repo.
"""
import hashlib
import json
import os
import subprocess
import sys
import tempfile

REPO = "ansekaihq/Ansekai-Native"


def main():
    if len(sys.argv) != 2 or not sys.argv[1].startswith("v"):
        raise SystemExit(__doc__)

    tag = sys.argv[1]
    digests = {}

    with tempfile.TemporaryDirectory() as folder:
        subprocess.run(["gh", "release", "download", tag, "--repo", REPO, "--dir", folder], check=True)

        for name in sorted(os.listdir(folder)):
            with open(os.path.join(folder, name), "rb") as file:
                digests[name] = hashlib.sha256(file.read()).hexdigest()

    with open(os.path.join(os.path.dirname(os.path.abspath(__file__)), "native.json"), "w") as file:
        json.dump({"tag": tag, "sha256": digests}, file, indent=2)
        file.write("\n")

    print("the next release takes", REPO, tag, "with", len(digests), "libraries")


main()
