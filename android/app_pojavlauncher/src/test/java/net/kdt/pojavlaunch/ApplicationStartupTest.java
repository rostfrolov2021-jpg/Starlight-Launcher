package net.kdt.pojavlaunch;

import android.content.Context;
import android.content.SharedPreferences;
import android.os.Environment;
import androidx.preference.PreferenceManager;
import net.kdt.pojavlaunch.prefs.LauncherPreferences;
import org.junit.Test;
import org.junit.runner.RunWith;
import org.robolectric.RobolectricTestRunner;
import org.robolectric.RuntimeEnvironment;
import org.robolectric.annotation.Config;
import org.robolectric.shadows.ShadowEnvironment;
import static org.junit.Assert.*;
import static org.robolectric.Shadows.shadowOf;

@RunWith(RobolectricTestRunner.class)
@Config(sdk = {33, 34}, application = ApplicationStartupTest.StartupApp.class)
public class ApplicationStartupTest {
    // Use the production attachBaseContext and onCreate. Stop at the ARM-only extraction step.
    public static class StartupApp extends PojavApplication {
        boolean attachedWithPreferences;
        boolean reachedRuntime;
        Throwable startupError;

        @Override protected void attachBaseContext(Context base) {
            ShadowEnvironment.setExternalStorageState(Environment.MEDIA_MOUNTED);
            // The Android path-based query has a separate state in Robolectric.
            ShadowEnvironment.setExternalStorageState(base.getExternalFilesDir(null), Environment.MEDIA_MOUNTED);
            LauncherPreferences.DEFAULT_PREF = null;
            super.attachBaseContext(base);
            attachedWithPreferences = LauncherPreferences.DEFAULT_PREF != null;
        }

        @Override public void onCreate() {
            Thread.UncaughtExceptionHandler previous = Thread.getDefaultUncaughtExceptionHandler();
            try {
                super.onCreate();
            } finally {
                Thread.setDefaultUncaughtExceptionHandler(previous);
            }
        }

        @Override void prepareRuntime() {
            reachedRuntime = true;
        }

        @Override public void startActivity(android.content.Intent intent) {
            if (intent.hasExtra("throwable")) {
                startupError = (Throwable) intent.getSerializableExtra("throwable");
            }
            super.startActivity(intent);
        }
    }

    @Test public void coldStartReachesRuntimeWithoutOpeningTheCrashScreen() {
        StartupApp app = (StartupApp) RuntimeEnvironment.getApplication();
        if (app.startupError != null) throw new AssertionError(app.startupError);
        assertTrue(app.attachedWithPreferences);
        assertTrue(app.reachedRuntime);
        assertNotNull(LauncherPreferences.DEFAULT_PREF);
        assertNotNull(Tools.CTRLDEF_FILE);
        assertEquals("opengles2", LauncherPreferences.PREF_RENDERER);
        assertNull(shadowOf(app).getNextStartedActivity());
    }

    @Test public void reloadAfterUpdateKeepsValidValuesAndIgnoresWrongTypes() {
        StartupApp app = (StartupApp) RuntimeEnvironment.getApplication();
        SharedPreferences store = PreferenceManager.getDefaultSharedPreferences(app);
        assertTrue(store.edit().putInt("renderer", 7).putString("buttonscale", "invalid")
                .putInt("mousespeed", 140).putString("currentProfile", "my-world").commit());
        LauncherPreferences.DEFAULT_PREF = null;
        LauncherPreferences.loadPreferences(app);
        assertEquals("opengles2", LauncherPreferences.PREF_RENDERER);
        assertEquals(100f, LauncherPreferences.PREF_BUTTONSIZE, 0f);
        assertEquals(1.4f, LauncherPreferences.PREF_MOUSESPEED, 0.001f);
        assertEquals("my-world", LauncherPreferences.DEFAULT_PREF.getString("currentProfile", ""));
    }

    @Test public void unavailableGameDirectoryDoesNotBreakPreferences() {
        StartupApp app = (StartupApp) RuntimeEnvironment.getApplication();
        ShadowEnvironment.setExternalStorageState(app.getExternalFilesDir(null), Environment.MEDIA_UNMOUNTED);
        assertFalse(Tools.checkStorageRoot(app));
        assertNotNull(LauncherPreferences.initPreferences(app));
        assertNotNull(LauncherPreferences.DEFAULT_PREF);
    }
}
