package net.kdt.pojavlaunch.utils;

import android.content.Context;
import android.content.ContextWrapper;
import android.content.SharedPreferences;
import android.content.res.Configuration;
import android.content.res.Resources;
import android.os.Build;
import android.os.LocaleList;
import androidx.preference.PreferenceManager;
import java.util.Locale;

/** Applies the saved UI language without changing the device configuration. */
public class LocaleUtils extends ContextWrapper {
    public static final String LANGUAGE_KEY = "starlight_language";
    public LocaleUtils(Context base) { super(base); }

    public static ContextWrapper setLocale(Context context) {
        SharedPreferences prefs = PreferenceManager.getDefaultSharedPreferences(context);
        // Preserve the old force-English preference on first upgrade.
        String choice = prefs.getString(LANGUAGE_KEY, prefs.getBoolean("force_english", false) ? "en" : "system");
        Configuration system = Resources.getSystem().getConfiguration();
        Locale locale = "ru".equals(choice) ? new Locale("ru")
                : "en".equals(choice) ? Locale.ENGLISH
                : Build.VERSION.SDK_INT >= 24 ? system.getLocales().get(0) : system.locale;
        Configuration config = new Configuration(context.getResources().getConfiguration());
        config.setLocale(locale);
        config.setLayoutDirection(locale);
        if (Build.VERSION.SDK_INT >= 24) config.setLocales(new LocaleList(locale));
        Locale.setDefault(locale);
        return new LocaleUtils(context.createConfigurationContext(config));
    }
}
