package net.kdt.pojavlaunch.tasks;

import android.app.Application;
import android.content.SharedPreferences;
import androidx.preference.PreferenceManager;
import com.kdt.mcgui.ProgressLayout;
import java.io.File;
import net.kdt.pojavlaunch.Tools;
import net.kdt.pojavlaunch.prefs.LauncherPreferences;
import net.kdt.pojavlaunch.utils.LocaleUtils;
import org.junit.After;
import org.junit.Before;
import org.junit.Test;
import org.junit.runner.RunWith;
import org.robolectric.RobolectricTestRunner;
import org.robolectric.RuntimeEnvironment;
import org.robolectric.annotation.Config;
import static org.junit.Assert.*;

@RunWith(RobolectricTestRunner.class)
@Config(sdk = 33, application = Application.class)
public class LauncherStartupTest {
    private Application app;
    private String versionPath;
    private static final String VERSION_JSON = "{\"downloads\":{\"client\":{\"size\":3,"
            + "\"sha1\":\"a9993e364706816aba3e25717850c26c9cd0d89d\",\"url\":\"invalid://offline\"}}}";

    @Before public void initialize() {
        app = RuntimeEnvironment.getApplication();
        LauncherPreferences.DEFAULT_PREF = null;
        LauncherPreferences.loadPreferences(app);
        versionPath = Tools.DIR_HOME_VERSION + "/fixture/fixture";
    }

    @After public void clearProgress() {
        ProgressLayout.clearProgress(ProgressLayout.DOWNLOAD_MINECRAFT);
    }

    @Test public void cleanStartReadsDefaults() {
        assertNotNull(LauncherPreferences.DEFAULT_PREF);
        assertEquals("opengles2", LauncherPreferences.PREF_RENDERER);
        assertNotNull(Tools.CTRLDEF_FILE);
    }

    @Test public void upgradeReadsExistingSettingsAfterProcessRestart() {
        SharedPreferences saved = PreferenceManager.getDefaultSharedPreferences(app);
        assertTrue(saved.edit().putString("renderer", "vulkan_zink").putString("starlight_language", "ru")
                .putBoolean("starlight_auto_update", false).commit());
        LauncherPreferences.DEFAULT_PREF = null;
        LauncherPreferences.loadPreferences(LocaleUtils.setLocale(app));
        assertEquals("vulkan_zink", LauncherPreferences.PREF_RENDERER);
        assertFalse(LauncherPreferences.DEFAULT_PREF.getBoolean("starlight_auto_update", true));
        assertEquals("ru", LauncherPreferences.DEFAULT_PREF.getString("starlight_language", ""));
    }

    @Test public void missingMetadataOrClientPromptsForLogin() throws Exception {
        assertThrows(MinecraftDownloader.SignInRequired.class, this::prepareLocalGame);
        Tools.write(versionPath + ".json", VERSION_JSON);
        assertThrows(MinecraftDownloader.SignInRequired.class, this::prepareLocalGame);
    }

    @Test public void damagedClientPromptsForRepairWithoutDeletingIt() throws Exception {
        Tools.write(versionPath + ".json", VERSION_JSON);
        Tools.write(versionPath + ".jar", "bad");
        assertThrows(MinecraftDownloader.SignInRequired.class, this::prepareLocalGame);
        assertEquals("bad", Tools.read(new File(versionPath + ".jar")));
    }

    @Test public void completeLocalFilesPassWithoutAConnection() throws Exception {
        Tools.write(versionPath + ".json", VERSION_JSON);
        Tools.write(versionPath + ".jar", "abc");
        prepareLocalGame();
    }

    private void prepareLocalGame() throws Exception {
        new MinecraftDownloader().downloadGame(null, null, "fixture");
    }
}
