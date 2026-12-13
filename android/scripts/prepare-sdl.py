"""Build-time dependencies for the Android 26.3 backend, isolated from the GLFW renderer."""
from pathlib import Path
import hashlib
import importlib.util
import os
import shutil
import subprocess
import zipfile

spec = importlib.util.spec_from_file_location("runtime", Path(__file__).with_name("prepare-runtime-assets.py"))
runtime = importlib.util.module_from_spec(spec)
spec.loader.exec_module(runtime)
android = runtime.ANDROID
app = android / "app_pojavlauncher"
native = app / "build/generated/starlight/jniLibs/arm64-v8a"
java = app / "build/generated/starlight/java/git/mojo/sdl"
assets = app / "build/generated/starlight/assets"
cache = android.parent / "artifacts/runtime-source"
for directory in (native, java, assets, cache):
    directory.mkdir(parents=True, exist_ok=True)

mojo = cache / "mojo-justicia-h2.apk"
runtime.download("https://github.com/MojoLauncher/MojoLauncher/releases/download/justicia-h2/MojoLauncher-release.apk",
                 "ce0eddcff81766fc305b29a08f402b0c8eccf62eee9fdebd2bc5afbcae1881b5", mojo)
with zipfile.ZipFile(mojo) as apk:
    for name in ("libSDL3.so", "libltw.so", "libshaderc.so", "libspirv-cross-c-shared.so"):
        (native / name).write_bytes(apk.read("lib/arm64-v8a/" + name))

lwjgl = cache / "lwjgl-android-3.4.3.zip"
runtime.download("https://github.com/FlameLaunchers/FlameLauncher-SDL3/releases/download/lwjgl-v3.4.3-1/lwjgl-android-arm64-v8a.zip",
                 "35ab39ff5d71370829937b87b12e2c49b3e62dc59b564f7ff282a3dbf133a11f", lwjgl)
with zipfile.ZipFile(lwjgl) as archive:
    for suffix in ("", "_opengl", "_stb", "_vma"):
        (native / ("libstarlight343" + suffix + ".so")).write_bytes(archive.read("liblwjgl" + suffix + ".so"))

# OpenJDK 25 and VMA need the NDK shared C++ runtime.
ndk = Path(os.environ["ANDROID_HOME"]) / "ndk/25.2.9519653/toolchains/llvm/prebuilt/linux-x86_64"
shutil.copyfile(ndk / "sysroot/usr/lib/aarch64-linux-android/libc++_shared.so", native / "libc++_shared.so")
# JNI classes must match the SDL .so exactly. Pin the git blobs in addition to the source commit.
commit = "b997051f89c348168788730e732979e1af2aa995"
bindings = {
    "GrabListener.java": "42a99e0b33a99fc0169e6be8fdc887df13c722ec",
    "HIDDevice.java": "7eb0b1f1c98d491c6511eefdd60cfa8292396c5b",
    "HIDDeviceBLESteamController.java": "141ff7acfed8fd6a40a2429d67ac2b1ea550a32a",
    "HIDDeviceManager.java": "9620bf44f12d880000c04aed86476b206ffa04b8",
    "HIDDeviceUSB.java": "eb136785f1752b38e2d30482cb32f2b8650edd2e",
    "SDL.java": "bf4ae7ee3ac5dff16fe1aeedb97a10891f77d0d0",
    "SDLActivity.java": "3a90be89c9b936e4ca03e90d145bd2e0a4b74f83",
    "SDLAudioManager.java": "81e4060b2a92683846a8bc48d4ecac5f4bdebb04",
    "SDLClipboard.java": "e0815bb018543fce93bba2e1077106249120b2d6",
    "SDLControllerManager.java": "493be86b0d30259e54025c6e227e76de1a8c808e",
    "SDLCursor.java": "0d9ca62122c4b2f98ed9903e4f9a20766f43c942",
    "SDLInputConnection.java": "c7a9c4d25ae005a14550749a14cde7aa08194f14",
    "SDLKeyboardCaller.java": "9295d1365f6e29f8e214b16be7250e730168130b",
    "SDLSensorManager.java": "fd2974078a40087d4c6b745e6dd85f5748ec1107",
}
for name, expected in bindings.items():
    url = f"https://raw.githubusercontent.com/MojoLauncher/MojoSDL/{commit}/jni_bindings/src/main/java/git/mojo/sdl/{name}"
    with runtime.urllib.request.urlopen(url, timeout=60) as response:
        data = response.read()
    if hashlib.sha1(f"blob {len(data)}\0".encode() + data).hexdigest() != expected:
        raise ValueError("SDL source mismatch: " + name)
    (java / name).write_bytes(data)

classes = cache / "mapper-classes"
classes.mkdir(exist_ok=True)
subprocess.run(["javac", "--release", "8", "-d", classes, android / "scripts/StarlightNatives.java"], check=True)
subprocess.run(["jar", "cf", assets / "starlight343.jar", "-C", classes, "StarlightNatives.class"], check=True)
print("PASS Android SDL3, LWJGL 3.4.3 and JNI bindings")
