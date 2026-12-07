#!/usr/bin/env python3
"""Writes the .meta file of every file and folder of the package that has none.

Unity ignores a file without a .meta in a package that comes from git, so they are committed. A guid comes from the
path (md5), so running this again changes nothing and a moved file only gets a new one. Run it from the root of the repo.
"""
import hashlib
import os

ROOTS = ["Runtime", "Editor", "Tests", "Samples"]

# The native libraries under Runtime/Plugins, which platforms load each one: [Editor OS, Editor CPU, standalone target, standalone CPU] or a phone target
PLUGINS = {
    "Windows": {"editor": ("Windows", "x86_64"), "standalone": ("Win64", "x86_64")},
    "macOS": {"editor": ("OSX", "AnyCPU"), "standalone": ("OSXUniversal", "AnyCPU")},
    "Linux": {"editor": ("Linux", "x86_64"), "standalone": ("Linux64", "x86_64")},
    "Android": {"phone": ("Android", "Android", "ARM64")},
    "iOS": {"phone": ("iPhone", "iOS", "ARM64")},
    "WebGL": {"phone": ("WebGL", "WebGL", "AnyCPU")},
}
LIBRARIES = (".so", ".dll", ".dylib", ".a", ".jslib")


def plugin_importer(path):
    parts = path.replace(os.sep, "/").split("/")
    platform = parts[parts.index("Plugins") + 1] if "Plugins" in parts[:-1] and len(parts) > parts.index("Plugins") + 2 else None

    if platform not in PLUGINS:
        raise SystemExit("a library of a platform that isn't known: " + path)

    rule = PLUGINS[platform]
    body = ("PluginImporter:\n  externalObjects: {}\n  serializedVersion: 2\n  iconMap: {}\n  executionOrder: {}\n  defineConstraints: []\n"
            "  isPreloaded: 0\n  isOverridable: 1\n  isExplicitlyReferenced: 0\n  validateReferences: 1\n  platformData:\n"
            "  - first:\n      Any: \n    second:\n      enabled: 0\n      settings: {}\n")

    if "editor" in rule:
        os_name, cpu = rule["editor"]
        body += ("  - first:\n      Editor: Editor\n    second:\n      enabled: 1\n      settings:\n        CPU: " + cpu + "\n        DefaultValueInitialized: true\n        OS: " + os_name + "\n")
        target, cpu = rule["standalone"]
        body += "  - first:\n      Standalone: " + target + "\n    second:\n      enabled: 1\n      settings:\n        CPU: " + cpu + "\n"
    else:
        group, name, cpu = rule["phone"]
        body += "  - first:\n      " + group + ": " + name + "\n    second:\n      enabled: 1\n      settings:\n        CPU: " + cpu + "\n"

        # A static library is linked into the app, nothing is embedded
        if platform == "iOS":
            body += "        AddToEmbeddedBinaries: false\n"

    return body + "  userData: \n  assetBundleName: \n  assetBundleVariant: \n"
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

    # A sample has the guids it gets in the Assets folder of the Asset Store package, so its scene finds its script both ways
    guid = hashlib.md5(path.replace(os.sep, "/").replace("Samples~/", "Samples/").encode()).hexdigest()
    body = "fileFormatVersion: 2\nguid: " + guid + "\n"

    if folder:
        body += "folderAsset: yes\n" + PLAIN_IMPORTER
    elif path.endswith(LIBRARIES) and "Plugins" in path.replace(os.sep, "/").split("/"):
        body += plugin_importer(path)
    else:
        body += IMPORTERS.get(os.path.splitext(path)[1], PLAIN_IMPORTER)

    with open(meta, "w") as file:
        file.write(body)

    print("wrote", meta)


for top in ["package.json", "README.md", "LICENSE", "CHANGELOG.md"]:
    if os.path.exists(top):
        write(top, False)

# Unity skips a folder that ends with ~, a sample is copied out of it with its .meta files when it is imported
for root in ROOTS + ["Samples~"]:
    if not os.path.isdir(root):
        continue

    if not root.endswith("~"):
        write(root, True)

    for base, folders, files in os.walk(root):
        folders[:] = [name for name in folders if not name.startswith(".") and not name.endswith("~")]

        for name in folders:
            write(os.path.join(base, name), True)

        for name in files:
            if not name.endswith(".meta") and not name.startswith("."):
                write(os.path.join(base, name), False)
