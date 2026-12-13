package net.kdt.pojavlaunch;

import android.app.Activity;
import android.app.Application;
import android.view.KeyEvent;
import net.kdt.pojavlaunch.multirt.MultiRTUtils;
import net.kdt.pojavlaunch.prefs.LauncherPreferences;
import net.kdt.pojavlaunch.value.launcherprofiles.LauncherProfiles;
import org.junit.Before;
import org.junit.Test;
import org.junit.runner.RunWith;
import org.robolectric.Robolectric;
import org.robolectric.RobolectricTestRunner;
import org.robolectric.RuntimeEnvironment;
import org.robolectric.annotation.Config;

import java.io.ByteArrayInputStream;
import java.io.File;
import java.io.IOException;
import static org.junit.Assert.*;

@RunWith(RobolectricTestRunner.class)
@Config(sdk = 33, application = Application.class)
public class GameRuntimeTest {
    private Activity activity;
    @Before public void setUp() throws Exception {
        LauncherPreferences.loadPreferences(RuntimeEnvironment.getApplication());
        Tools.DEVICE_ARCHITECTURE = Architecture.ARCH_ARM64;
        activity = Robolectric.buildActivity(Activity.class).setup().get();
        Tools.NATIVE_LIB_DIR = activity.getCacheDir().getPath();
        Tools.write(Tools.NATIVE_LIB_DIR + "/libawt_xawt.so", "stub");
        LauncherProfiles.load();
        String key = LauncherProfiles.mainProfileJson.profiles.keySet().iterator().next();
        LauncherPreferences.DEFAULT_PREF.edit().putString(LauncherPreferences.PREF_KEY_CURRENT_PROFILE, key).commit();
    }

    @Test public void official263Selects25RepairsMissingFilesAndKeepsLastWorkingInstall() throws Exception {
        JMinecraftVersionList.Version version = Tools.GLOBAL_GSON.fromJson(
                "{\"id\":\"26.3\",\"javaVersion\":{\"component\":\"java-runtime-epsilon\",\"majorVersion\":25},"
                + "\"libraries\":[{\"name\":\"org.lwjgl:lwjgl-sdl:3.4.3\"},{\"name\":\"org.lwjgl:lwjgl:3.4.3:natives-linux\"}]}",
                JMinecraftVersionList.Version.class);
        assertEquals(25, NewJREUtil.requiredJava(version));
        assertTrue(SdlGame.usesSdl(version.libraries));
        assertEquals(1, Tools.generateLibClasspath(version).length);
        assertEquals(KeyEvent.KEYCODE_W, EfficientAndroidLWJGLKeycode.toAndroid(87));
        NewJREUtil.installNewJreIfNeeded(activity, NewJREUtil.requiredJava(version), version.id);
        String name = Tools.getSelectedRuntime(LauncherProfiles.getCurrentProfile());
        assertEquals("Internal-25", name);
        assertTrue(MultiRTUtils.isComplete(name, 25));
        File home = MultiRTUtils.getRuntimeHome(name);
        assertTrue(new File(home, "lib/server/libjvm.so").delete());
        NewJREUtil.installNewJreIfNeeded(activity, 25, version.id);
        assertTrue(MultiRTUtils.isComplete(name, 25));
        String marker = MultiRTUtils.readInternalRuntimeVersion(name);
        assertThrows(IOException.class, () -> MultiRTUtils.installRuntimeNamedBinpack(
                new ByteArrayInputStream(new byte[0]), new ByteArrayInputStream(new byte[0]), name, "bad", 25));
        assertEquals(marker, MultiRTUtils.readInternalRuntimeVersion(name));
        assertTrue(MultiRTUtils.isComplete(name, 25));
    }

    @Test public void olderProfilesKeepTheirOwnRuntimes() throws Exception {
        assertFalse(SdlGame.usesSdl(null));
        assertEquals(8, NewJREUtil.requiredJava(new JMinecraftVersionList.Version()));
        for (int major : new int[]{21, 17, 21}) {
            NewJREUtil.installNewJreIfNeeded(activity, major, "test");
            String selected = Tools.getSelectedRuntime(LauncherProfiles.getCurrentProfile());
            assertEquals("Internal-" + major, selected);
            assertTrue(selected, MultiRTUtils.isComplete(selected, major));
        }
    }

    @Test public void unsupportedVersionNamesRealRequirement() {
        IOException e = assertThrows(NewJREUtil.JavaFailure.class,
                () -> NewJREUtil.installNewJreIfNeeded(activity, 99, "future"));
        assertTrue(e.getMessage().contains("99"));
        assertFalse(e.getMessage().contains("17"));
    }
}
