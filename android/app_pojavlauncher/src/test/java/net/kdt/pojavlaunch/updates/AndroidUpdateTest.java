package net.kdt.pojavlaunch.updates;
import org.junit.Test;
import static org.junit.Assert.*;

public class AndroidUpdateTest {
    private static final String PACKAGE = "company.starlight.launcher.debug";
    private static String valid() {
        return "{\"schema\":1,\"versionCode\":9934849,\"versionName\":\"preview\",\"packageName\":\"" + PACKAGE +
                "\",\"minSdk\":21,\"size\":90000000,\"sha256\":\"" + new String(new char[64]).replace('\0','a') +
                "\",\"apkUrl\":\"" + AndroidUpdate.RELEASE_ROOT + "download/android-mobile-1234abcd/Starlight-Android-arm64.apk" +
                "\",\"releaseUrl\":\"" + AndroidUpdate.RELEASE_ROOT + "tag/android-mobile-1234abcd\"}";
    }
    @Test public void acceptsAndroidManifest() {
        AndroidUpdate update = AndroidUpdate.parse(valid(), PACKAGE);
        assertEquals(9934849, update.versionCode);
        assertEquals("", update.notes);
    }
    private void reject(String json) {
        try { AndroidUpdate.parse(json, PACKAGE); fail("Invalid manifest accepted"); }
        catch (IllegalArgumentException expected) { }
    }
    @Test public void rejectsOtherPackage() { reject(valid().replace(PACKAGE, "unrelated.app")); }
    @Test public void rejectsOtherHost() { reject(valid().replace("github.com/", "github.com.evil.example/")); }
    @Test public void rejectsDesktopChannel() { reject(valid().replace("android-mobile-1234abcd", "v1.4.1")); }
    @Test public void rejectsHttp() { reject(valid().replace("https:", "http:")); }
    @Test public void rejectsOversize() { reject(valid().replace("90000000", "900000000")); }
    @Test public void rejectsBadHash() { reject(valid().replace("aaaaaaaa", "zzzzzzzz")); }
    @Test public void rejectsDifferentRelease() { reject(valid().replace("tag/android-mobile-1234abcd", "tag/android-mobile-1234abce")); }
    @Test public void rejectsUnknownSchema() { reject(valid().replace("\"schema\":1", "\"schema\":2")); }
}
