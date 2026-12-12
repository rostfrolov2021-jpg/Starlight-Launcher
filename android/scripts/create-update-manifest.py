#!/usr/bin/env python3
"""Describe the signed APK itself, not a manually entered app version."""
import hashlib
import json
import os
from pathlib import Path
import re
import subprocess
import sys

apk, destination = map(Path, sys.argv[1:])
badging = subprocess.check_output([str(Path(os.environ["ANDROID_HOME"]) / "build-tools/34.0.0/aapt"),
                                   "dump", "badging", str(apk)], text=True)
package = re.search(r"package: name='([^']+)' versionCode='(\d+)' versionName='([^']+)'", badging)
sdk = re.search(r"sdkVersion:'(\d+)'", badging)
if not package or not sdk:
    raise ValueError("Cannot read APK identity")
if package[1] != "company.starlight.launcher.debug":
    raise ValueError("Unexpected Android update package")
commit = os.environ["GITHUB_SHA"]
if not re.fullmatch(r"[a-f0-9]{40}", commit):
    raise ValueError("Expected a source commit")
release = "https://github.com/rostfrolov2021-jpg/Starlight-Launcher/releases/"
tag = "android-mobile-" + commit[:8]
with apk.open("rb") as stream:
    digest = hashlib.file_digest(stream, "sha256").hexdigest()
manifest = dict(schema=1, versionCode=int(package[2]), versionName=package[3],
                packageName=package[1], minSdk=int(sdk[1]), size=apk.stat().st_size,
                sha256=digest, apkUrl=release + "download/" + tag + "/" + apk.name,
                releaseUrl=release + "tag/" + tag,
                notes=Path("RELEASE_NOTES.md").read_text(encoding="utf-8"))
destination.write_text(json.dumps(manifest, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
print("PASS Android update manifest: version, package, size and SHA-256 from signed APK")
