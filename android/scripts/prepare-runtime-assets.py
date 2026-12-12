#!/usr/bin/env python3
"""Bundle pinned Android/Bionic runtimes. Never silently produce an APK without Java."""
import argparse
import hashlib
import io
import os
from pathlib import Path
import shutil
import subprocess
import tarfile
import urllib.request
import zipfile

ANDROID = Path(__file__).resolve().parents[1]
POJAV_APK = (
    "https://github.com/PojavLauncherTeam/PojavLauncher/releases/download/gladiolus/PojavLauncher.apk",
    "cc8479e1600e3a094d2184bbb88b19809ce41a0f8f7882aefd4527c9d032fc56",
)
RUNTIMES = {
    17: ("jre17-arm64-20261110-release.tar.xz", "5ad7254184061fc579860e14b10136bf8c8548a2ffb506dac1e552ed82eaf0d4"),
    21: ("jre21-arm64-20261110-release.tar.xz", "f9cd50e9316b03daa1a45f3152dfb7e7a86e582c916745e51b84cd270ade7d53"),
}
COMPONENTS = {8: "jre", 17: "jre-new", 21: "jre-21"}


def sha256(path):
    with path.open("rb") as stream:
        return hashlib.file_digest(stream, "sha256").hexdigest()


def download(url, digest, destination):
    if destination.is_file() and sha256(destination) == digest:
        return
    temporary = destination.with_suffix(destination.suffix + ".part")
    try:
        request = urllib.request.Request(url, headers={"User-Agent": "Starlight-Android-Build"})
        with urllib.request.urlopen(request, timeout=120) as source, temporary.open("wb") as target:
            shutil.copyfileobj(source, target, 1024 * 1024)
        if sha256(temporary) != digest:
            raise ValueError("Runtime SHA-256 mismatch: " + destination.name)
        temporary.replace(destination)
    finally:
        temporary.unlink(missing_ok=True)


def verify_binpack(binary, major):
    with tarfile.open(fileobj=io.BytesIO(binary), mode="r:xz") as archive:
        members = {m.name.removeprefix("./"): m for m in archive.getmembers()}
        release = archive.extractfile(members["release"]).read().decode("utf-8")
        if 'OS_ARCH="aarch64"' not in release or 'OS_NAME="Linux"' not in release:
            raise ValueError("Runtime is not Linux/Android arm64: " + release)
        expected = 'JAVA_VERSION="1.8.' if major == 8 else f'JAVA_VERSION="{major}.'
        if expected not in release:
            raise ValueError("Wrong Java major: " + release)
        jvm = next((m for name, m in members.items() if name.endswith("/libjvm.so")), None)
        if jvm is None:
            raise ValueError("Android libjvm.so missing (a Darwin .dylib is not usable)")
        header = archive.extractfile(jvm).read(20)
        if header[:4] != b"\x7fELF" or header[4] != 2 or int.from_bytes(header[18:20], "little") != 183:
            raise ValueError("libjvm.so must be ELF64 AArch64")


def verify_assets(components):
    for major, folder in COMPONENTS.items():
        runtime = components / folder
        if not (runtime / "version").read_text().strip():
            raise ValueError("Empty runtime version: " + folder)
        with tarfile.open(runtime / "universal.tar.xz", "r:xz") as universal:
            if not any(m.isfile() and m.size > 0 for m in universal.getmembers()):
                raise ValueError("Empty universal runtime: " + folder)
        verify_binpack((runtime / "bin-arm64.tar.xz").read_bytes(), major)
        print(f"PASS bundled Android Java {major}: ELF64 arm64")


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--cache", type=Path, default=ANDROID.parent / "artifacts" / "runtime-source")
    parser.add_argument("--verify-only", action="store_true")
    args = parser.parse_args()
    components = ANDROID / "app_pojavlauncher/src/main/assets/components"
    if not args.verify_only:
        args.cache.mkdir(parents=True, exist_ok=True)
        for major, (name, digest) in RUNTIMES.items():
            download("https://github.com/rostfrolov2021-jpg/Starlight-Launcher/releases/download/android-runtime/" + name,
                     digest, args.cache / name)
        # Only repack JRE 17/21. The legacy runtime is copied from the official Android APK,
        # not similarly named standalone upstream archives that can actually contain iOS binaries.
        staging = args.cache / "pinned-modern"
        staging.mkdir(exist_ok=True)
        for name, _ in RUNTIMES.values():
            shutil.copyfile(args.cache / name, staging / name)
        env = dict(os.environ, RUNTIME_VERSION="starlight-20261110")
        subprocess.run(["bash", str(ANDROID / "scripts/repack-jre-arm64.sh"), str(staging), str(components)], check=True, env=env)
        apk_path = args.cache / "PojavLauncher-gladiolus.apk"
        download(*POJAV_APK, apk_path)
        legacy = components / "jre"
        legacy.mkdir(exist_ok=True)
        with zipfile.ZipFile(apk_path) as apk:
            for name in ("universal.tar.xz", "bin-arm64.tar.xz", "version"):
                with apk.open("assets/components/jre/" + name) as source, (legacy / name).open("wb") as target:
                    shutil.copyfileobj(source, target, 1024 * 1024)
    verify_assets(components)


if __name__ == "__main__":
    main()
