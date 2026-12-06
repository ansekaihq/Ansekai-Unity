#!/usr/bin/env python3
"""Writes the .meta file of every file and folder of the package that has none.

Unity ignores a file without a .meta in a package that comes from git, so they are committed. A guid comes from the
path (md5), so running this again changes nothing and a moved file only gets a new one. Run it from the root of the repo.
"""
import hashlib
import os

ROOTS = ["Runtime", "Editor", "Tests", "Samples"]
PLAIN_IMPORTER = "DefaultImporter:\n  externalObjects: {}\n  userData: \n  assetBundleName: \n  assetBundleVariant: \n"
IMPORTERS = {
    ".cs": "MonoImporter:\n  externalObjects: {}\n  serializedVersion: 2\n  defaultReferences: []\n  executionOrder: 0\n  icon: {instanceID: 0}\n  userData: \n  assetBundleName: \n  assetBundleVariant: \n",
    ".asmdef": "AssemblyDefinitionImporter:\n  externalObjects: {}\n  userData: \n  assetBundleName: \n  assetBundleVariant: \n",
    ".md": "TextScriptImporter:\n  externalObjects: {}\n  userData: \n  assetBundleName: \n  assetBundleVariant: \n",
    ".json": "TextScriptImporter:\n  externalObjects: {}\n  userData: \n  assetBundleName: \n  assetBundleVariant: \n",
    ".txt": "TextScriptImporter:\n  externalObjects: {}\n  userData: \n  assetBundleName: \n  assetBundleVariant: \n",
}


def write(path, folder):
    meta = path + ".meta"

    if os.path.exists(meta):
        return

    guid = hashlib.md5(path.replace(os.sep, "/").encode()).hexdigest()
    body = "fileFormatVersion: 2\nguid: " + guid + "\n"

    if folder:
        body += "folderAsset: yes\n" + PLAIN_IMPORTER
    else:
        body += IMPORTERS.get(os.path.splitext(path)[1], PLAIN_IMPORTER)

    with open(meta, "w") as file:
        file.write(body)

    print("wrote", meta)


for top in ["package.json", "README.md", "LICENSE", "CHANGELOG.md"]:
    if os.path.exists(top):
        write(top, False)

for root in ROOTS:
    if not os.path.isdir(root):
        continue

    write(root, True)

    for base, folders, files in os.walk(root):
        folders[:] = [name for name in folders if not name.startswith(".") and not name.endswith("~")]

        for name in folders:
            write(os.path.join(base, name), True)

        for name in files:
            if not name.endswith(".meta") and not name.startswith("."):
                write(os.path.join(base, name), False)
