package net.kdt.pojavlaunch;

import android.app.*;
import android.content.*;
import android.content.res.*;
import android.os.*;

import android.util.*;
import java.io.*;
import java.text.*;
import java.util.*;
import java.util.concurrent.ExecutorService;
import java.util.concurrent.LinkedBlockingQueue;
import java.util.concurrent.ThreadPoolExecutor;
import java.util.concurrent.TimeUnit;

import net.kdt.pojavlaunch.lifecycle.ContextExecutor;
import net.kdt.pojavlaunch.prefs.LauncherPreferences;
import net.kdt.pojavlaunch.tasks.AsyncAssetManager;
import net.kdt.pojavlaunch.utils.*;

public class PojavApplication extends Application {
	public static final String CRASH_REPORT_TAG = "PojavCrashReport";
	public static final ExecutorService sExecutorService = new ThreadPoolExecutor(4, 4, 500, TimeUnit.MILLISECONDS,  new LinkedBlockingQueue<>());
	
	@Override
	public void onCreate() {
		ContextExecutor.setApplication(this);
		Thread.setDefaultUncaughtExceptionHandler((thread, th) -> {
			reportCrash(th);
			Tools.fullyExit();
		});

		try {
			super.onCreate();
			if(Tools.checkStorageRoot(this)){
				LauncherPreferences.loadPreferences(this);
			} else {
				LauncherPreferences.initPreferences(this);
				Tools.initEarlyConstants(this);
			}
			Tools.DEVICE_ARCHITECTURE = Architecture.getDeviceArchitecture();
			if (Architecture.isx86Device() && Architecture.is32BitsDevice()) {
				String original = getApplicationInfo().nativeLibraryDir;
				getApplicationInfo().nativeLibraryDir = original.substring(0, original.lastIndexOf("/")) + "/x86";
			}
			prepareRuntime();
		} catch (Throwable throwable) {
			reportCrash(throwable);
		}
	}

	void prepareRuntime() {
		AsyncAssetManager.unpackRuntime(getAssets());
	}

	private void reportCrash(Throwable th) {
		// App-private storage is available even when the game directory is not mounted.
		String savedPath = null;
		try {
			File crashFile = new File(getFilesDir(), "latestcrash.txt");
			try (PrintStream crashStream = new PrintStream(crashFile)) {
				crashStream.append("Starlight crash report\n");
				crashStream.append(" - Time: ").append(DateFormat.getDateTimeInstance().format(new Date())).append("\n");
				crashStream.append(" - Device: ").append(Build.PRODUCT).append(" ").append(Build.MODEL).append("\n");
				crashStream.append(" - Android version: ").append(Build.VERSION.RELEASE).append("\n");
				crashStream.append(" - Crash stack trace:\n");
				crashStream.append(" - Launcher version: " + BuildConfig.VERSION_NAME + " (" + BuildConfig.VERSION_CODE + ")\n");
				crashStream.append(Log.getStackTraceString(th));
				if (!crashStream.checkError()) savedPath = crashFile.getAbsolutePath();
			}
		} catch (Throwable throwable) {
			Log.e(CRASH_REPORT_TAG, "Failed to save crash report", throwable);
			Log.e(CRASH_REPORT_TAG, "Original exception", th);
		}
		FatalErrorActivity.showError(this, savedPath, savedPath != null, th);
	}

	@Override
	public void onTerminate() {
		super.onTerminate();
		ContextExecutor.clearApplication();
	}

	@Override
    protected void attachBaseContext(Context base) {
        // This runs before providers, activities and onCreate in each Android process.
        LauncherPreferences.initPreferences(base);
        super.attachBaseContext(LocaleUtils.setLocale(base));
    }

    @Override
    public void onConfigurationChanged(Configuration newConfig) {
        super.onConfigurationChanged(newConfig);
        LocaleUtils.setLocale(this);
    }
}
