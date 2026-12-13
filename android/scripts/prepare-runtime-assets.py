#!/usr/bin/env python3
"""Bundle pinned Android/Bionic runtimes. Never silently produce an APK without Java."""
import argparse
import hashlib
import io
import os
import lzma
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
JRE25 = (
    "https://github.com/AngelAuraMC/angelauramc-openjdk-build/releases/download/download_jre25/jre25-android-arm64.tar.xz",
    "d3eb7afe2240c26728a1bb440502c5f18ac3883e932d202dd7f0c9bcbbce4c37",
)
COMPONENTS = {8: "jre", 17: "jre-new", 21: "jre-21", 25: "jre-25"}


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
        # Keep the Android JDK 25 layout (including legal notices) intact.
        java25 = args.cache / "jre25-android-arm64.tar.xz"
        download(*JRE25, java25)
        modern = components / COMPONENTS[25]
        modern.mkdir(exist_ok=True)
        # Link resolution seeks backwards. Avoid repeatedly decompressing the whole archive.
        unpacked = args.cache / "jdk25.tar"
        with lzma.open(java25) as src, unpacked.open("wb") as dst:
            shutil.copyfileobj(src, dst)
        with tarfile.open(unpacked, "r:") as source, \
                tarfile.open(modern / "universal.tar.xz", "w:xz", preset=4) as common, \
                tarfile.open(modern / "bin-arm64.tar.xz", "w:xz", preset=4) as native:
            for entry in source:
                if entry.isdir():
                    continue
                name = entry.name.removeprefix("./")
                if name.startswith("/") or ".." in Path(name).parts:
                    raise ValueError("Invalid archive path " + name)
                stream = source.extractfile(entry)
                if not entry.isfile():
                    if not (entry.issym() or entry.islnk()):
                        raise ValueError("Unexpected runtime entry " + name)
                    entry.type, entry.size, entry.linkname = tarfile.REGTYPE, stream.seek(0, 2), ""
                    stream.seek(0)
                output = native if name != "lib/modules" else common
                with stream:
                    output.addfile(entry, stream)
        unpacked.unlink()
        (modern / "version").write_text("25-" + JRE25[1][:16])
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
