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
    if "assets/starlight343.jar" not in entries:
        raise ValueError("Missing 3.4.3 library mapper")
    for name in ("libpojavexec.so", "libpojavexec_awt.so", "libawt_xawt.so", "liblwjgl.so", "libgl4es_114.so", "libopenal.so",
                 "libc++_shared.so", "libSDL3.so", "libmojoexec.so", "libltw.so", "libshaderc.so", "libspirv-cross-c-shared.so",
                 "libstarlight343.so", "libstarlight343_opengl.so", "libstarlight343_stb.so", "libstarlight343_vma.so"):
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
    dex = [apk.read(name) for name in entries if name.startswith("classes") and name.endswith(".dex")]
    if not dex or not any(b"LauncherPreferences$Settings;" in data for data in dex):
        raise ValueError("Startup preferences missing in packaged bytecode")
    if any(b"Storage permission is required to save crash stack trace!" in data for data in dex):
        raise ValueError("Stale startup error handler found in APK")
    print("PASS APK contains updated preferences and no legacy storage warning")
print("PASS APK: Java 8/17/21/25, arm64 JNI, SDL3, LWJGL 3.4.3, renderer, audio, AWT, Forge installer and DEX")
