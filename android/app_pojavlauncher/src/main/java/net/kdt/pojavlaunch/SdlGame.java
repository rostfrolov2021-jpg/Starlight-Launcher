package net.kdt.pojavlaunch;

import android.app.Activity;
import android.view.MotionEvent;
import android.view.Surface;

import git.mojo.sdl.SDL;
import git.mojo.sdl.SDLActivity;
import git.mojo.sdl.SDLClipboard;
import git.mojo.sdl.SDLControllerManager;
import git.mojo.sdl.SDLInputConnection;
import net.kdt.pojavlaunch.value.DependentLibrary;
import org.lwjgl.glfw.CallbackBridge;

import java.io.File;
import java.io.IOException;
import java.util.List;

/** SDL runs only in the game process. The launcher and GLFW profiles never load its JNI library. */
public final class SdlGame {
    private SdlGame() {}
    public static volatile boolean active;
    private static float previousX, previousY;
    private static float refreshRate;

    public static boolean usesSdl(DependentLibrary[] libraries) {
        if (libraries != null) for (DependentLibrary lib : libraries) {
            if (lib != null && lib.name != null && lib.name.equals("org.lwjgl:lwjgl-sdl:3.4.3")) return true;
        }
        return false;
    }

    public static boolean isJavaModule(String coordinate) {
        return coordinate.startsWith("org.lwjgl:") && coordinate.split(":").length == 3;
    }

    static void initialize(Activity activity) {
        if (active) {
            SDL.setContext(activity);
            return;
        }
        SDL.initialize();
        SDL.setContext(activity);
        SDL.setupJNI();
        SDLControllerManager.initializeDeviceListener();
        refreshRate = activity.getWindowManager().getDefaultDisplay().getRefreshRate();
        SDLActivity.setGrabListener(CallbackBridge::onGrabStateChanged);
        SDLActivity.setCursorCallback(cursor -> {});
        SDLActivity.setCursorWarpCallback((x, y) -> {
            previousX = CallbackBridge.mouseX = (float)x;
            previousY = CallbackBridge.mouseY = (float)y;
        });
        SDLActivity.setClipboard(new SDLClipboard() {
            @Override public String getClipboardString() {
                return CallbackBridge.accessAndroidClipboard(CallbackBridge.CLIPBOARD_PASTE, null);
            }
            @Override public void setClipboardString(String text) {
                CallbackBridge.accessAndroidClipboard(CallbackBridge.CLIPBOARD_COPY, text);
            }
        });
        active = true;
    }

    static void attach(Surface surface) {
        detach();
        SDLActivity.setNativeSurface(surface);
        SDLActivity.onNativeSurfaceCreated();
        resize(CallbackBridge.windowWidth, CallbackBridge.windowHeight);
        SDLActivity.onNativeSurfaceChanged();
    }

    static void detach() {
        if (active && SDLActivity.getNativeSurface() != null) {
            SDLActivity.onNativeSurfaceDestroyed();
            SDLActivity.setNativeSurface(null);
        }
    }

    public static void resize(int w, int h) {
        if (SDLActivity.getNativeSurface() == null || w <= 0 || h <= 0) return;
        SDLActivity.nativeSetScreenResolution(w, h, w, h, 1f, refreshRate);
        SDLActivity.onNativeResize();
    }

    public static void move(float x, float y) {
        boolean relative = CallbackBridge.isGrabbing();
        SDLActivity.onNativeMouse(0, MotionEvent.ACTION_MOVE,
                relative ? x - previousX : x, relative ? y - previousY : y, relative);
        previousX = x;
        previousY = y;
    }

    public static void button(int button, boolean down) {
        if (button >= 0 && button <= 2) SDLActivity.onNativeMouseButton(1 << button, down ? 1 : 0);
    }

    public static void scroll(double x, double y) {
        SDLActivity.onNativeMouse(0, MotionEvent.ACTION_SCROLL, (float)x, (float)y, false);
    }

    public static void key(int glfw, char codepoint, boolean down) {
        if (down && codepoint != 0) SDLInputConnection.nativeCommitText(String.valueOf(codepoint), 0);
        int key = EfficientAndroidLWJGLKeycode.toAndroid(glfw);
        if (key == 0) return;
        if (down) SDLActivity.onNativeKeyDown(key);
        else SDLActivity.onNativeKeyUp(key);
    }

    static String prepareClasspath(Activity activity, List<String> args) throws IOException {
        File dir = new File(activity.getFilesDir(), "lwjgl343");
        Tools.copyAssetFile(activity, "starlight343.jar", dir.getPath(), true);
        String lib = Tools.NATIVE_LIB_DIR + "/";
        args.add("-Dorg.lwjgl.system.bundledLibrary.nameMapper=StarlightNatives");
        args.add("-Dorg.lwjgl.librarypath=" + Tools.NATIVE_LIB_DIR);
        args.add("-Dorg.lwjgl.sdl.libname=" + lib + "libSDL3.so");
        args.add("-Dorg.lwjgl.shaderc.libname=" + lib + "libshaderc.so");
        args.add("-Dorg.lwjgl.spvc.libname=" + lib + "libspirv-cross-c-shared.so");
        args.add("-Dorg.lwjgl.openal.libname=" + lib + "libopenal.so");
        args.add("-Dorg.lwjgl.system.allocator=system");
        return new File(dir, "starlight343.jar").getPath();
    }
}
