#!/usr/bin/env python3
"""Makes the folder that goes to the Asset Store: the package laid out under Assets/Ansekai, with its samples and the PDF manual.

Usage: python3 tools~/make-asset-store.py <git ref with the libraries, like upm/v1.0.3> <output folder>

The Asset Store takes a folder of Assets, not a package of Packages. The ref must be a release tag of the package, only those
have the native libraries. Unity skips folders that end with ~, so the samples move to Samples/ with the .meta files they
have, and the manual is made from Documentation~/manual.typ with the typst module of Python. Run it from the root of the repo.
"""
import hashlib
import json
import os
import shutil
import subprocess
import sys
import tempfile

import typst

# What a user of the Asset Store gets, the tests, the bridge source and the tools stay in git
KEPT = ["Runtime", "Editor", "README.md", "LICENSE", "CHANGELOG.md"]
PLAIN_IMPORTER = "DefaultImporter:\n  externalObjects: {}\n  userData: \n  assetBundleName: \n  assetBundleVariant: \n"


def meta(path, guid_path, body):
    guid = hashlib.md5(guid_path.encode()).hexdigest()

    with open(path + ".meta", "w") as file:
        file.write("fileFormatVersion: 2\nguid: " + guid + "\n" + body)


def main():
    if len(sys.argv) != 3:
        raise SystemExit(__doc__)

    ref, output = sys.argv[1], sys.argv[2]
    root = os.path.join(output, "Ansekai")

    if os.path.exists(root):
        shutil.rmtree(root)

    os.makedirs(root)

    with tempfile.TemporaryDirectory() as source:
        archive = subprocess.run(["git", "archive", ref], check=True, capture_output=True).stdout
        subprocess.run(["tar", "-x", "-C", source], input=archive, check=True)
        version = json.load(open(os.path.join(source, "package.json")))["version"]

        if not os.path.isdir(os.path.join(source, "Runtime", "Plugins", "iOS")):
            raise SystemExit(ref + " has no native libraries, use a release tag like upm/v" + version)

        for name in KEPT:
            path = os.path.join(source, name)
            (shutil.copytree if os.path.isdir(path) else shutil.copy)(path, os.path.join(root, name))
            shutil.copy(path + ".meta", os.path.join(root, name + ".meta"))

        # A sample has the guids make-meta.py gave it for this place, so its scene finds its script
        shutil.copytree(os.path.join(source, "Samples~"), os.path.join(root, "Samples"))
        meta(os.path.join(root, "Samples"), "Samples", "folderAsset: yes\n" + PLAIN_IMPORTER)

        # The manual of the version that goes out
        documentation = os.path.join(root, "Documentation")
        os.makedirs(documentation)
        meta(documentation, "Documentation", "folderAsset: yes\n" + PLAIN_IMPORTER)
        manual = os.path.join(documentation, "Ansekai Manual.pdf")
        typst.compile(os.path.join(source, "Documentation~", "manual.typ"), output=manual, sys_inputs={"version": version})
        meta(manual, "Documentation/Ansekai Manual.pdf", PLAIN_IMPORTER)

    # Package.json only means something in Packages/, the version stays in the manual and the changelog
    meta(root, "Ansekai", "folderAsset: yes\n" + PLAIN_IMPORTER)

    for base, _, files in os.walk(root):
        for name in files:
            if not name.endswith(".meta") and not os.path.exists(os.path.join(base, name + ".meta")):
                raise SystemExit("no .meta for " + os.path.join(base, name))

    print("made", root, "for", version)


if __name__ == "__main__":
    main()
