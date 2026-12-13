package net.kdt.pojavlaunch.prefs;

import static android.os.Build.VERSION.SDK_INT;
import static android.os.Build.VERSION_CODES.P;

import static net.kdt.pojavlaunch.Architecture.is32BitsDevice;

import android.app.Activity;
import android.content.*;
import android.content.res.Configuration;
import android.graphics.Rect;
import android.os.Build;
import android.util.DisplayMetrics;
import android.util.Log;

import net.kdt.pojavlaunch.*;
import net.kdt.pojavlaunch.multirt.MultiRTUtils;
import net.kdt.pojavlaunch.utils.JREUtils;

import java.io.IOException;

public class LauncherPreferences {
    public static final String PREF_KEY_CURRENT_PROFILE = "currentProfile";
    public static final String PREF_KEY_SKIP_NOTIFICATION_CHECK = "skipNotificationPermissionCheck";

    public static volatile SharedPreferences DEFAULT_PREF;
    public static String PREF_RENDERER = "opengles2";

	public static boolean PREF_IGNORE_NOTCH = false;
	public static int PREF_NOTCH_SIZE = 0;
	public static float PREF_BUTTONSIZE = 100f;
	public static float PREF_MOUSESCALE = 1f;
	public static int PREF_LONGPRESS_TRIGGER = 300;
	public static String PREF_DEFAULTCTRL_PATH = Tools.CTRLDEF_FILE;
	public static String PREF_CUSTOM_JAVA_ARGS;
    public static boolean PREF_FORCE_ENGLISH = false;
    public static final String PREF_VERSION_REPOS = "https://piston-meta.mojang.com/mc/game/version_manifest_v2.json";
    public static boolean PREF_CHECK_LIBRARY_SHA = true;
    public static boolean PREF_DISABLE_GESTURES = false;
    public static boolean PREF_DISABLE_SWAP_HAND = false;
    public static float PREF_MOUSESPEED = 1f;
    public static int PREF_RAM_ALLOCATION;
    public static String PREF_DEFAULT_RUNTIME;
    public static boolean PREF_SUSTAINED_PERFORMANCE = false;
    public static boolean PREF_VIRTUAL_MOUSE_START = false;
    public static boolean PREF_ARC_CAPES = false;
    public static boolean PREF_USE_ALTERNATE_SURFACE = true;
    public static boolean PREF_JAVA_SANDBOX = true;
    public static float PREF_SCALE_FACTOR = 1f;

    public static boolean PREF_ENABLE_GYRO = false;
    public static float PREF_GYRO_SENSITIVITY = 1f;
    public static int PREF_GYRO_SAMPLE_RATE = 16;
    public static boolean PREF_GYRO_SMOOTHING = true;
    public static boolean PREF_GYRO_INVERT_X = false;
    public static boolean PREF_GYRO_INVERT_Y = false;

    public static boolean PREF_FORCE_VSYNC = false;

    public static boolean PREF_BUTTON_ALL_CAPS = true;
    public static boolean PREF_DUMP_SHADERS = false;
    public static float PREF_DEADZONE_SCALE = 1f;
    public static boolean PREF_BIG_CORE_AFFINITY = false;
    public static boolean PREF_ZINK_PREFER_SYSTEM_DRIVER = false;
    
    public static boolean PREF_VERIFY_MANIFEST = true;
    public static String PREF_DOWNLOAD_SOURCE = "default";
    public static boolean PREF_SKIP_NOTIFICATION_PERMISSION_CHECK = false;
    public static boolean PREF_VSYNC_IN_ZINK = true;


    // Each Android process has its own statics. This also works before external storage is ready.
    public static SharedPreferences initPreferences(Context ctx) {
        SharedPreferences preferences = androidx.preference.PreferenceManager.getDefaultSharedPreferences(ctx);
        DEFAULT_PREF = preferences;
        return preferences;
    }

    // Read a consistent snapshot. A single obsolete preference type must not abort startup.
    private static final class Settings {
        private final java.util.Map<String, ?> values;

        Settings(SharedPreferences preferences) {
            values = preferences.getAll();
        }

        String getString(String key, String fallback) {
            Object value = values.get(key);
            return value instanceof String ? (String) value : fallback;
        }

        int getInt(String key, int fallback) {
            Object value = values.get(key);
            return value instanceof Integer ? (Integer) value : fallback;
        }

        boolean getBoolean(String key, boolean fallback) {
            Object value = values.get(key);
            return value instanceof Boolean ? (Boolean) value : fallback;
        }
    }

    public static void loadPreferences(Context ctx) {
        final SharedPreferences store = initPreferences(ctx);
        final Settings settings = new Settings(store);
        //Required for CTRLDEF_FILE and MultiRT
        Tools.initStorageConstants(ctx);
        boolean isDevicePowerful = isDevicePowerful(ctx);

        PREF_RENDERER = settings.getString("renderer", "opengles2");
        PREF_BUTTONSIZE = settings.getInt("buttonscale", 100);
        PREF_MOUSESCALE = settings.getInt("mousescale", 100)/100f;
        PREF_MOUSESPEED = ((float)settings.getInt("mousespeed",100))/100f;
        PREF_IGNORE_NOTCH = settings.getBoolean("ignoreNotch", false);
		PREF_LONGPRESS_TRIGGER = settings.getInt("timeLongPressTrigger", 300);
		PREF_DEFAULTCTRL_PATH = settings.getString("defaultCtrl", Tools.CTRLDEF_FILE);
        PREF_FORCE_ENGLISH = settings.getBoolean("force_english", false);
        PREF_CHECK_LIBRARY_SHA = settings.getBoolean("checkLibraries",true);
        PREF_DISABLE_GESTURES = settings.getBoolean("disableGestures",false);
        PREF_DISABLE_SWAP_HAND = settings.getBoolean("disableDoubleTap", false);
        PREF_RAM_ALLOCATION = settings.getInt("allocation", findBestRAMAllocation(ctx));
        PREF_CUSTOM_JAVA_ARGS = settings.getString("javaArgs", "");
        PREF_SUSTAINED_PERFORMANCE = settings.getBoolean("sustainedPerformance", isDevicePowerful);
        PREF_VIRTUAL_MOUSE_START = settings.getBoolean("mouse_start", false);
        PREF_ARC_CAPES = settings.getBoolean("arc_capes",false);
        PREF_USE_ALTERNATE_SURFACE = settings.getBoolean("alternate_surface", isDevicePowerful);
        PREF_JAVA_SANDBOX = settings.getBoolean("java_sandbox", true);
        PREF_SCALE_FACTOR = settings.getInt("resolutionRatio", findBestResolution(ctx, isDevicePowerful))/100f;
        PREF_ENABLE_GYRO = settings.getBoolean("enableGyro", false);
        PREF_GYRO_SENSITIVITY = ((float)settings.getInt("gyroSensitivity", 100))/100f;
        PREF_GYRO_SAMPLE_RATE = settings.getInt("gyroSampleRate", 16);
        PREF_GYRO_SMOOTHING = settings.getBoolean("gyroSmoothing", true);
        PREF_GYRO_INVERT_X = settings.getBoolean("gyroInvertX", false);
        PREF_GYRO_INVERT_Y = settings.getBoolean("gyroInvertY", false);
        PREF_FORCE_VSYNC = settings.getBoolean("force_vsync", isDevicePowerful);
        PREF_BUTTON_ALL_CAPS = settings.getBoolean("buttonAllCaps", true);
        PREF_DUMP_SHADERS = settings.getBoolean("dump_shaders", false);
        PREF_DEADZONE_SCALE = ((float) settings.getInt("gamepad_deadzone_scale", 100))/100f;
        PREF_BIG_CORE_AFFINITY = settings.getBoolean("bigCoreAffinity", false);
        PREF_ZINK_PREFER_SYSTEM_DRIVER = settings.getBoolean("zinkPreferSystemDriver", false);
        PREF_DOWNLOAD_SOURCE = settings.getString("downloadSource", "default");
        PREF_VERIFY_MANIFEST = settings.getBoolean("verifyManifest", true);
        PREF_SKIP_NOTIFICATION_PERMISSION_CHECK = settings.getBoolean(PREF_KEY_SKIP_NOTIFICATION_CHECK, false);
        PREF_VSYNC_IN_ZINK = settings.getBoolean("vsync_in_zink", true);

        String argLwjglLibname = "-Dorg.lwjgl.opengl.libname=";
        // JREUtils loads native libraries. Ordinary settings reads do not need the JVM bridge.
        if (PREF_CUSTOM_JAVA_ARGS.contains(argLwjglLibname)) {
            for (String arg : JREUtils.parseJavaArguments(PREF_CUSTOM_JAVA_ARGS)) {
                if (arg.startsWith(argLwjglLibname)) {
                    PREF_CUSTOM_JAVA_ARGS = PREF_CUSTOM_JAVA_ARGS.replace(arg, "");
                    store.edit().putString("javaArgs", PREF_CUSTOM_JAVA_ARGS).apply();
                }
            }
        }
        if(settings.getString("defaultRuntime", null) != null) {
            PREF_DEFAULT_RUNTIME = settings.getString("defaultRuntime","");
        }else{
            java.util.List<net.kdt.pojavlaunch.multirt.Runtime> runtimes = MultiRTUtils.getRuntimes();
            if(runtimes.isEmpty()) {
                PREF_DEFAULT_RUNTIME = "";
                return;
            }
            PREF_DEFAULT_RUNTIME = runtimes.get(0).name;
            store.edit().putString("defaultRuntime",LauncherPreferences.PREF_DEFAULT_RUNTIME).apply();
        }
    }

    /**
     * This functions aims at finding the best default RAM amount,
     * according to the RAM amount of the physical device.
     * Put not enough RAM ? Minecraft will lag and crash.
     * Put too much RAM ?
     * The GC will lag, android won't be able to breathe properly.
     * @param ctx Context needed to get the total memory of the device.
     * @return The best default value found.
     */
    private static int findBestRAMAllocation(Context ctx){
        int deviceRam = Tools.getTotalDeviceMemory(ctx);
        if (deviceRam < 1024) return 296;
        if (deviceRam < 1536) return 448;
        if (deviceRam < 2048) return 656;
        // Limit the max for 32 bits devices more harshly
        if (is32BitsDevice()) return 696;

        if (deviceRam < 3064) return 936;
        if (deviceRam < 4096) return 1144;
        if (deviceRam < 6144) return 1536;
        return 2048; //Default RAM allocation for 64 bits
    }

    /// Find a correct resolution for the device
    ///
    /// Some devices are shipped with a ridiculously high resolution, which can cause performance issues
    /// This function will try to find a resolution that is good enough for the device
    private static int findBestResolution(Context context, boolean isDevicePowerful) {
        DisplayMetrics metrics = context.getResources().getDisplayMetrics();
        int minSide = Math.min(metrics.widthPixels, metrics.heightPixels);
        int targetSide = isDevicePowerful ? 1080 : 720;
        if (minSide <= targetSide) return 100; // No need to scale down

        float ratio = (100f * targetSide / minSide);
        // The value must match the seekbar values
        int increment = context.getResources().getInteger(R.integer.resolution_seekbar_increment);
        return (int) (Math.ceil(ratio / increment) * increment);
    }

    /// Check if the device is considered powerful.
    /// Powerful devices will have some energy saving tweaks enabled by default
    private static boolean isDevicePowerful(Context context) {
        if (SDK_INT < Build.VERSION_CODES.Q) return false;
        if (Tools.getTotalDeviceMemory(context) <= 4096) return false;
        DisplayMetrics metrics = context.getResources().getDisplayMetrics();
        if (Math.min(metrics.widthPixels, metrics.heightPixels) < 1080) return false;
        if (Runtime.getRuntime().availableProcessors() <= 4) return false;
        if (hasAllCoreSameFreq()) return false;
        return true;
    }

    private static boolean hasAllCoreSameFreq() {
        int coreCount = Runtime.getRuntime().availableProcessors();
        try {
            String freq0 = Tools.read("/sys/devices/system/cpu/cpu0/cpufreq/cpuinfo_max_freq");
            String freqX = Tools.read("/sys/devices/system/cpu/cpu" + (coreCount - 1) + "/cpufreq/cpuinfo_max_freq");
            if(freq0.equals(freqX)) return true;
        } catch (IOException e) {
            Log.e("LauncherPreferences", "Failed to read CPU frequencies", e);
        }
        return false;
    }

    /** Compute the notch size to avoid being out of bounds */
    public static void computeNotchSize(Activity activity) {
        if (Build.VERSION.SDK_INT < P) return;
        try {
            final Rect cutout;
            if(SDK_INT >= Build.VERSION_CODES.S){
                cutout = activity.getWindowManager().getCurrentWindowMetrics().getWindowInsets().getDisplayCutout().getBoundingRects().get(0);
            } else {
                cutout = activity.getWindow().getDecorView().getRootWindowInsets().getDisplayCutout().getBoundingRects().get(0);
            }

            // Notch values are rotation sensitive, handle all cases
            int orientation = activity.getResources().getConfiguration().orientation;
            if (orientation == Configuration.ORIENTATION_PORTRAIT) LauncherPreferences.PREF_NOTCH_SIZE = cutout.height();
            else if (orientation == Configuration.ORIENTATION_LANDSCAPE) LauncherPreferences.PREF_NOTCH_SIZE = cutout.width();
            else LauncherPreferences.PREF_NOTCH_SIZE = Math.min(cutout.width(), cutout.height());

        }catch (Exception e){
            Log.i("NOTCH DETECTION", "No notch detected, or the device if in split screen mode");
            LauncherPreferences.PREF_NOTCH_SIZE = -1;
        }
        Tools.updateWindowSize(activity);
    }
}
