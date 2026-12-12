package net.kdt.pojavlaunch.updates;

import com.google.gson.Gson;
import java.net.URI;
import java.util.Locale;

/** Android-only channel metadata. Desktop/latest releases are never used. */
public final class AndroidUpdate {
    public int schema;
    public long versionCode;
    public String versionName, packageName, sha256, apkUrl, releaseUrl, notes;
    public long size;
    public int minSdk;
    public static final String RELEASE_ROOT = "https://github.com/rostfrolov2021-jpg/Starlight-Launcher/releases/";
    public static AndroidUpdate parse(String json, String installedPackage) {
        AndroidUpdate update = new Gson().fromJson(json, AndroidUpdate.class);
        if (update == null || update.schema != 1 || update.versionCode <= 0 ||
                !installedPackage.equals(update.packageName) || update.versionName == null ||
                update.versionName.length() > 200 || update.size <= 0 || update.size > 300L * 1024 * 1024 ||
                update.minSdk < 21 || update.sha256 == null || !update.sha256.matches("[a-fA-F0-9]{64}"))
            throw new IllegalArgumentException("Invalid Android update metadata");
        validateReleaseUrl(update.apkUrl, "download/", "/Starlight-Android-arm64.apk");
        validateReleaseUrl(update.releaseUrl, "tag/", "");
        String tag = update.releaseUrl.substring((RELEASE_ROOT + "tag/").length());
        if (!update.apkUrl.equals(RELEASE_ROOT + "download/" + tag + "/Starlight-Android-arm64.apk"))
            throw new IllegalArgumentException("Release and APK do not match");
        update.sha256 = update.sha256.toLowerCase(Locale.ROOT);
        if (update.notes == null) update.notes = "";
        if (update.notes.length() > 16000) update.notes = update.notes.substring(0, 16000);
        return update;
    }
    private static void validateReleaseUrl(String value, String kind, String suffix) {
        if (value == null || !value.matches(java.util.regex.Pattern.quote(RELEASE_ROOT + kind) +
                "android-mobile-[a-f0-9]{8,40}" + java.util.regex.Pattern.quote(suffix)))
            throw new IllegalArgumentException("Unexpected update URL");
        URI uri = URI.create(value);
        if (!"https".equals(uri.getScheme()) || uri.getUserInfo() != null || uri.getFragment() != null)
            throw new IllegalArgumentException("Unsafe update URL");
    }
}
