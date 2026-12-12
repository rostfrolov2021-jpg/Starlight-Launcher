#!/usr/bin/env python3
"""Check the actual distributable, not merely intermediate build outputs."""
import importlib.util
from pathlib import Path
import sys
import zipfile

spec = importlib.util.spec_from_file_location("runtimes", Path(__file__).with_name("prepare-runtime-assets.py"))
runtimes = importlib.util.module_from_spec(spec)
spec.loader.exec_module(runtimes)

with zipfile.ZipFile(sys.argv[1]) as apk:
    entries = set(apk.namelist())
    if apk.testzip() is not None:
        raise ValueError("APK ZIP checksum failed")
    for name in ("libpojavexec.so", "libpojavexec_awt.so", "libawt_xawt.so", "liblwjgl.so", "libgl4es_114.so", "libopenal.so"):
        path = "lib/arm64-v8a/" + name
        header = apk.read(path)[:20]
        if header[:4] != b"\x7fELF" or int.from_bytes(header[18:20], "little") != 183:
            raise ValueError("Invalid arm64 native library: " + name)
    for major, component in runtimes.COMPONENTS.items():
        prefix = "assets/components/" + component + "/"
        if not apk.read(prefix + "version").strip() or len(apk.read(prefix + "universal.tar.xz")) < 1024:
            raise ValueError("Incomplete Java component: " + component)
        runtimes.verify_binpack(apk.read(prefix + "bin-arm64.tar.xz"), major)
    for component in ("lwjgl3", "caciocavallo", "caciocavallo17", "forge_installer", "arc_dns_injector"):
        if not any(name.startswith("assets/components/" + component + "/") and name.endswith(".jar") for name in entries):
            raise ValueError("Missing game component: " + component)
    if not any(name.endswith(".dex") for name in entries):
        raise ValueError("No Android bytecode")
print("PASS APK: Java 8/17/21, arm64 JNI, LWJGL, renderer, audio, AWT, Forge installer and DEX")
