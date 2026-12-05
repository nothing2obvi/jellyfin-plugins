#!/usr/bin/env python3
"""Archive the entire committed repository for the shared jellyfin-plugins release."""
import argparse
import hashlib
from pathlib import Path
import subprocess

REPO = Path(__file__).resolve().parents[1]


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--output-dir", type=Path, required=True)
    parser.add_argument("--ref", default="HEAD", help="Committed revision to archive (default: HEAD)")
    args = parser.parse_args()
    commit = subprocess.check_output(
        ["git", "-C", str(REPO), "rev-parse", "--verify", args.ref + "^{commit}"], text=True
    ).strip()
    output = args.output_dir.resolve()
    output.mkdir(parents=True, exist_ok=True)
    archive = output / f"jellyfin-plugins-source-{commit[:12]}.zip"
    subprocess.run([
        "git", "-C", str(REPO), "archive", "--format=zip", "--prefix=jellyfin-plugins/",
        "--output", str(archive), commit
    ], check=True)
    digest = hashlib.sha256(archive.read_bytes()).hexdigest()
    archive.with_suffix(archive.suffix + ".sha256").write_text(f"{digest}  {archive.name}\n")
    print(archive)


if __name__ == "__main__":
    main()
