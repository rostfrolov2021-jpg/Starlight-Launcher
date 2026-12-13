package net.kdt.pojavlaunch;

import static net.kdt.pojavlaunch.Architecture.archAsString;

import android.app.Activity;
import android.content.res.AssetManager;
import android.util.Log;

import net.kdt.pojavlaunch.multirt.MultiRTUtils;
import net.kdt.pojavlaunch.multirt.Runtime;
import net.kdt.pojavlaunch.utils.MathUtils;
import net.kdt.pojavlaunch.value.launcherprofiles.LauncherProfiles;
import net.kdt.pojavlaunch.value.launcherprofiles.MinecraftProfile;

import java.io.IOException;
import java.util.Arrays;
import java.util.List;

public class NewJREUtil {
    public static final class JavaFailure extends IOException {
        JavaFailure(String message, Throwable cause) {
            super(message, cause);
        }
    }

    public static int requiredJava(JMinecraftVersionList.Version version) {
        if (version.javaVersion == null) return 8;
        int major = version.javaVersion.majorVersion;
        return Math.max(8, major > 0 ? major : version.javaVersion.version);
    }

    public static void ensureLegacy(AssetManager assets) throws IOException {
        ensureInternal(assets, InternalRuntime.JRE_8);
    }

    static void ensureInternal(AssetManager assets, InternalRuntime jre) throws IOException {
        synchronized (MultiRTUtils.class) {
            String version;
            try (java.io.InputStream marker = assets.open(jre.path + "/version")) {
                version = Tools.read(marker);
            }
            if (version.equals(MultiRTUtils.readInternalRuntimeVersion(jre.name))
                    && MultiRTUtils.isComplete(jre.name, jre.majorVersion)) return;

            String platform = archAsString(Tools.DEVICE_ARCHITECTURE);
            try (java.io.InputStream common = assets.open(jre.path + "/universal.tar.xz");
                 java.io.InputStream binary = assets.open(jre.path + "/bin-" + platform + ".tar.xz")) {
                MultiRTUtils.installRuntimeNamedBinpack(common, binary, jre.name, version, jre.majorVersion);
            }
        }
    }

    private static void install(Activity activity, InternalRuntime jre, String game) throws JavaFailure {
        try {
            ensureInternal(activity.getAssets(), jre);
        } catch (IOException | RuntimeException e) {
            Log.e("NewJREAuto", "Minecraft " + game + ", Java " + jre.majorVersion, e);
            throw new JavaFailure(activity.getString(R.string.starlight_java_error,
                    game, jre.majorVersion, e.getMessage()), e);
        }
    }

    private static InternalRuntime getInternalRuntime(Runtime runtime) {
        for(InternalRuntime internalRuntime : InternalRuntime.values()) {
            if(internalRuntime.name.equals(runtime.name)) return internalRuntime;
        }
        return null;
    }

    private static MathUtils.RankedValue<Runtime> getNearestInstalledRuntime(int targetVersion) {
        List<Runtime> runtimes = MultiRTUtils.getRuntimes();
        return MathUtils.findNearestPositive(targetVersion, runtimes, (runtime)->runtime.javaVersion);
    }

    private static MathUtils.RankedValue<InternalRuntime> getNearestInternalRuntime(int targetVersion) {
        List<InternalRuntime> runtimeList = Arrays.asList(InternalRuntime.values());
        return MathUtils.findNearestPositive(targetVersion, runtimeList, (runtime)->runtime.majorVersion);
    }


    public static void installNewJreIfNeeded(Activity activity, int gameRequiredVersion, String game) throws JavaFailure {
        LauncherProfiles.load();
        MinecraftProfile minecraftProfile = LauncherProfiles.getCurrentProfile();
        String profileRuntime = Tools.getSelectedRuntime(minecraftProfile);
        Runtime runtime = MultiRTUtils.read(profileRuntime);
        // Partly trust the user with his own selection, if the game can even try to run in this case
        if (runtime.javaVersion >= gameRequiredVersion) {
            // Check whether the selection is an internal runtime
            InternalRuntime internalRuntime = getInternalRuntime(runtime);
            // If it is, check if updates are available from the APK file
            if (internalRuntime != null) install(activity, internalRuntime, game);
            return;
        }

        // If the runtime version selected by the user is not appropriate for this version (which means the game won't run at all)
        // automatically pick from either an already installed runtime, or a runtime packed with the launcher
        MathUtils.RankedValue<?> nearestInstalledRuntime = getNearestInstalledRuntime(gameRequiredVersion);
        MathUtils.RankedValue<?> nearestInternalRuntime = getNearestInternalRuntime(gameRequiredVersion);

        MathUtils.RankedValue<?> selectedRankedRuntime = MathUtils.objectMin(
                nearestInternalRuntime, nearestInstalledRuntime, (value)->value.rank
        );

        // No possible selections
        if(selectedRankedRuntime == null) {
            throw new JavaFailure("Minecraft " + game + " — " +
                    activity.getString(R.string.multirt_nocompatiblert, gameRequiredVersion), null);
        }

        Object selected = selectedRankedRuntime.value;
        String appropriateRuntime;
        InternalRuntime internalRuntime;

        // Perform checks on the picked runtime
        if(selected instanceof Runtime) {
            // If it's an already installed runtime, save its name and check if
            // it's actually an internal one (just in case)
            Runtime selectedRuntime = (Runtime) selected;
            appropriateRuntime = selectedRuntime.name;
            internalRuntime = getInternalRuntime(selectedRuntime);
        } else if (selected instanceof InternalRuntime) {
            // If it's an internal runtime, set it's name as the appropriate one.
            internalRuntime = (InternalRuntime) selected;
            appropriateRuntime = internalRuntime.name;
        } else {
            throw new RuntimeException("Unexpected type of selected: "+selected.getClass().getName());
        }

        // If it turns out the selected runtime is actually an internal one, attempt automatic installation or update
        if (internalRuntime != null) install(activity, internalRuntime, game);

        minecraftProfile.javaDir = Tools.LAUNCHERPROFILES_RTPREFIX + appropriateRuntime;
        LauncherProfiles.write();
    }

    enum InternalRuntime {
        JRE_8(8, "Internal", "components/jre"),
        JRE_17(17, "Internal-17", "components/jre-new"),
        JRE_21(21, "Internal-21", "components/jre-21"),
        JRE_25(25, "Internal-25", "components/jre-25");
        public final int majorVersion;
        public final String name;
        public final String path;
        InternalRuntime(int majorVersion, String name, String path) {
            this.majorVersion = majorVersion;
            this.name = name;
            this.path = path;
        }
    }

}
