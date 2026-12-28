"""Build LetItSnow and make the release zip: python tools/pack.py

The version comes from [BepInPlugin] in Plugin.cs. An existing or signed zip is never overwritten:
the signature covers exactly that file.
"""
import re
import subprocess
import sys
import zipfile
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
SRC = ROOT / "src/LetItSnow"
DLL = SRC / "bin/Release/netstandard2.1/letitsnow.dll"
BUNDLE = ROOT / "bundles/letitsnow.bundle"   # built with Unity, see README
FOLDER = "BepInEx/plugins/LetItSnow/"

version = re.search(r'Version = "([^"]+)"', (SRC / "Plugin.cs").read_text(encoding="utf-8-sig")).group(1)
if f"<Version>{version}</Version>" not in (SRC / "LetItSnow.csproj").read_text(encoding="utf-8-sig"):
    sys.exit(f"The version in LetItSnow.csproj is not {version}")
if not BUNDLE.exists():
    sys.exit(f"{BUNDLE} is missing: build it with Unity first")
target = ROOT / f"dist/LethalFantasy-LetItSnow-{version}.zip"
if target.exists() or target.with_name(target.name + ".sig").exists():
    sys.exit(f"{target} (or its .sig) exists already: raise the version, or delete an unsigned one yourself")

subprocess.run(["dotnet", "build", str(SRC / "LetItSnow.csproj"), "-c", "Release", "--no-incremental"], check=True)
target.parent.mkdir(exist_ok=True)
with zipfile.ZipFile(target, "x", zipfile.ZIP_DEFLATED) as z:
    z.write(DLL, FOLDER + "letitsnow.dll")
    z.write(BUNDLE, FOLDER + "letitsnow.bundle")
    z.write(SRC / "game-versions.txt", FOLDER + "game-versions.txt")
with zipfile.ZipFile(target) as z:
    names = sorted(z.namelist())
if names != [FOLDER + "game-versions.txt", FOLDER + "letitsnow.bundle", FOLDER + "letitsnow.dll"]:
    target.unlink()
    sys.exit(f"Something else got into the zip: {names}")
print(target)
