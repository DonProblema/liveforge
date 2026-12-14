#!/usr/bin/env python3
"""Creates the .meta files Unity needs for every asset of the package, or checks that none is missing.

Unity ignores a file or folder without a .meta in an immutable package (one installed from git), so a missing
.meta means a script that silently does not exist in the game. GUIDs derive from the path: generating twice gives
the same files, and a moved file gets a new GUID, as it would in the editor.

    python3 clients/unity/generate-metas.py          # add missing .meta files
    python3 clients/unity/generate-metas.py --check  # fail if any is missing or orphaned (CI)
"""
import hashlib
import sys
from pathlib import Path

PACKAGE = Path(__file__).resolve().parent / "com.liveforge.client"

FOLDER = "folderAsset: yes\nDefaultImporter:\n  externalObjects: {}\n  userData: \n  assetBundleName: \n  assetBundleVariant: \n"

MONO = (
    "MonoImporter:\n  externalObjects: {}\n  serializedVersion: 2\n  defaultReferences: []\n  executionOrder: 0\n"
    "  icon: {instanceID: 0}\n  userData: \n  assetBundleName: \n  assetBundleVariant: \n"
)

TEXT = "TextScriptImporter:\n  externalObjects: {}\n  userData: \n  assetBundleName: \n  assetBundleVariant: \n"

ASMDEF = "AssemblyDefinitionImporter:\n  externalObjects: {}\n  userData: \n  assetBundleName: \n  assetBundleVariant: \n"

PACKAGE_MANIFEST = "PackageManifestImporter:\n  externalObjects: {}\n  userData: \n  assetBundleName: \n  assetBundleVariant: \n"

# Enabled for WebGL players only: the editor and other platforms use System.Net.WebSockets.
WEBGL_PLUGIN = """PluginImporter:
  externalObjects: {}
  serializedVersion: 2
  iconMap: {}
  executionOrder: {}
  defineConstraints: []
  isPreloaded: 0
  isOverridable: 0
  isExplicitlyReferenced: 0
  validateReferences: 1
  platformData:
  - first:
      Any: 
    second:
      enabled: 0
      settings: {}
  - first:
      Editor: Editor
    second:
      enabled: 0
      settings:
        DefaultValueInitialized: true
  - first:
      WebGL: WebGL
    second:
      enabled: 1
      settings: {}
  userData: 
  assetBundleName: 
  assetBundleVariant: 
"""

IMPORTERS = {
    ".cs": MONO,
    ".asmdef": ASMDEF,
    ".jslib": WEBGL_PLUGIN,
    ".md": TEXT,
    ".xml": TEXT,
}


def ignored(path: Path) -> bool:
    """What Unity does not import: hidden files and folders, and those ending in ~ (e.g. Samples~)."""
    relative = path.relative_to(PACKAGE)
    return any(part.startswith(".") or part.endswith("~") for part in relative.parts)


def assets():
    for path in sorted(PACKAGE.rglob("*")):
        if path.suffix == ".meta" or ignored(path):
            continue
        yield path


def meta_for(path: Path) -> str:
    relative = path.relative_to(PACKAGE).as_posix()
    guid = hashlib.md5(f"com.liveforge.client/{relative}".encode()).hexdigest()
    if path.is_dir():
        body = FOLDER
    elif path.name == "package.json":
        body = PACKAGE_MANIFEST
    elif path.suffix in IMPORTERS:
        body = IMPORTERS[path.suffix]
    else:
        raise SystemExit(f"No importer known for {relative}: add one to {Path(__file__).name}.")
    return f"fileFormatVersion: 2\nguid: {guid}\n{body}"


def main() -> int:
    check = "--check" in sys.argv[1:]
    problems = []
    for path in assets():
        meta = path.with_name(path.name + ".meta")
        if meta.exists():
            continue
        if check:
            problems.append(f"missing {meta.relative_to(PACKAGE)}")
        else:
            meta.write_text(meta_for(path), encoding="utf-8")
            print(f"created {meta.relative_to(PACKAGE)}")

    for meta in sorted(PACKAGE.rglob("*.meta")):
        if ignored(meta):
            continue
        if not meta.with_name(meta.name[: -len(".meta")]).exists():
            problems.append(f"orphaned {meta.relative_to(PACKAGE)}")

    for problem in problems:
        print(problem, file=sys.stderr)
    if problems:
        print("Run: python3 clients/unity/generate-metas.py", file=sys.stderr)
    return 1 if problems else 0


if __name__ == "__main__":
    sys.exit(main())
