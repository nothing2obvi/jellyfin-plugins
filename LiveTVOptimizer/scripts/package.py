#!/usr/bin/env python3
"""Package an already built release, without shipping Jellyfin framework DLLs."""
from pathlib import Path
import hashlib
import json
import shutil
import subprocess
import sys
import zipfile
import xml.etree.ElementTree as ET

ROOT = Path(__file__).resolve().parents[1]
PROJECT = ET.parse(ROOT / "Jellyfin.Plugin.LiveTVOptimize.csproj")
VERSION = PROJECT.findtext(".//Version")
ASSEMBLY_VERSION = PROJECT.findtext(".//AssemblyVersion")
NAME = f"Live TV Optimizer_{ASSEMBLY_VERSION}"
OUT = ROOT / "artifacts"
BUILD = ROOT / "bin" / "Release" / "net10.0"
REQUIRED = ["Jellyfin.Plugin.LiveTVOptimize.dll", "Jellyfin.Plugin.LiveTVOptimize.deps.json", "0Harmony.dll"]


def main():
    for name in REQUIRED:
        if not (BUILD / name).is_file():
            raise SystemExit(f"Missing {name}; build Release first")
    deps = json.loads((BUILD / REQUIRED[1]).read_text())
    runtime_files = {filename for target in deps["targets"].values()
                     for package in target.values() for filename in package.get("runtime", {})}
    if {Path(filename).name for filename in runtime_files} != {REQUIRED[0]}:
        raise SystemExit("Unexpected runtime dependency: review package contents")
    stage = OUT / NAME
    if stage.exists():
        shutil.rmtree(stage)
    stage.mkdir(parents=True)
    for name in REQUIRED:
        shutil.copy2(BUILD / name, stage / name)
    for name in ["README.md", "LICENSE", "THIRD-PARTY-NOTICES.txt"]:
        shutil.copy2(ROOT / name, stage / name)
    shutil.copy2(ROOT / "assets" / "live-tv-optimizer.png", stage / "live-tv-optimizer.png")
    shutil.copy2(ROOT / "licenses" / "Harmony-LICENSE", stage / "Harmony-LICENSE")
    (stage / "meta.json").write_text(json.dumps({
        "guid": "291646f6-43cf-45f8-b3bc-b863d8d5b351", "name": "Live TV Optimizer",
        "description": "Live TV startup optimizations tuned for my Jellyfin 12.4.x setup; they might work for yours too. See README for setup and compatibility.",
        "overview": "Startup reduced from 15–17 seconds to an average of 3–4 seconds on my setup; your results may vary.",
        "owner": "nothing2obvi", "category": "Live TV", "version": ASSEMBLY_VERSION,
        "targetAbi": "12.4.0", "status": "Active", "autoUpdate": True,
        "imagePath": "live-tv-optimizer.png",
        "assemblies": ["Jellyfin.Plugin.LiveTVOptimize.dll"]
    }, indent=2) + "\n")
    binary = OUT / f"LiveTVOptimizer_{VERSION}_Jellyfin-12.4.zip"
    with zipfile.ZipFile(binary, "w", zipfile.ZIP_DEFLATED) as archive:
        for path in sorted(stage.iterdir()):
            archive.write(path, path.name)
    (OUT / "release-candidate.json").write_text(json.dumps({"asset": binary.name, "version": ASSEMBLY_VERSION, "abi": "12.4.0"}) + "\n")
    repo = ROOT.parent
    commit = subprocess.check_output(["git", "-C", str(repo), "rev-parse", "HEAD"], text=True).strip()
    subprocess.run([sys.executable, str(repo / "scripts" / "package-source.py"),
                    "--output-dir", str(OUT), "--ref", commit], check=True)
    source = OUT / f"jellyfin-plugins-source-{commit[:12]}.zip"
    sums = "".join(f"{hashlib.sha256(path.read_bytes()).hexdigest()}  {path.name}\n" for path in [binary, source])
    (OUT / f"LiveTVOptimizer_{VERSION}_SHA256SUMS").write_text(sums)
    print(sums, end="")


if __name__ == "__main__":
    main()
