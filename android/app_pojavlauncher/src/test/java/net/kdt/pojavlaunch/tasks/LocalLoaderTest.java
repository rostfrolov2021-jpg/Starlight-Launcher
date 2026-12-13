package net.kdt.pojavlaunch.tasks;

import android.app.Application;
import com.kdt.mcgui.ProgressLayout;
import net.kdt.pojavlaunch.Tools;
import net.kdt.pojavlaunch.modloaders.LoaderLibraries;
import net.kdt.pojavlaunch.prefs.LauncherPreferences;
import net.kdt.pojavlaunch.value.MinecraftAccount;
import org.junit.After;
import org.junit.Before;
import org.junit.Test;
import org.junit.runner.RunWith;
import org.robolectric.RobolectricTestRunner;
import org.robolectric.RuntimeEnvironment;
import org.robolectric.annotation.Config;
import java.io.*;
import java.util.zip.*;
import static org.junit.Assert.*;

@RunWith(RobolectricTestRunner.class)
@Config(sdk = 33, application = Application.class)
public class LocalLoaderTest {
    private static final String ID = "fabric-loader-0.16.10-1.20.1";
    private static final String PATH = "net/fabricmc/fabric-loader/0.16.10/fabric-loader-0.16.10.jar";
    private static final String REPO = "https://maven.fabricmc.net/";
    private byte[] data;
    private String hash;
    private int requests;
    private final LoaderLibraries.Source source = new LoaderLibraries.Source() {
        @Override public String checksum(String url) {
            assertEquals(REPO + PATH, url);
            requests++;
            return hash;
        }
        @Override public void fetch(String url, File destination) throws IOException {
            assertEquals(REPO + PATH, url);
            requests++;
            try (FileOutputStream output = new FileOutputStream(destination)) { output.write(data); }
        }
    };

    @Before public void setUp() throws Exception {
        LauncherPreferences.loadPreferences(RuntimeEnvironment.getApplication());
        ByteArrayOutputStream bytes = new ByteArrayOutputStream();
        try (ZipOutputStream zip = new ZipOutputStream(bytes)) {
            zip.putNextEntry(new ZipEntry("test.txt"));
            zip.write(1);
            zip.closeEntry();
        }
        data = bytes.toByteArray();
        hash = org.apache.commons.codec.digest.DigestUtils.sha1Hex(data);
    }

    @After public void finish() { ProgressLayout.clearProgress(ProgressLayout.DOWNLOAD_MINECRAFT); }

    private void writeVersion(String id, String json) throws Exception {
        Tools.write(Tools.DIR_HOME_VERSION + "/" + id + "/" + id + ".json", json);
    }

    private void baseGame() throws Exception {
        writeVersion("1.20.1", "{downloads:{client:{size:3,sha1:'a9993e364706816aba3e25717850c26c9cd0d89d'}}}");
        Tools.write(Tools.DIR_HOME_VERSION + "/1.20.1/1.20.1.jar", "abc");
    }

    private void loader(String repo, String sha) throws Exception {
        writeVersion(ID, "{inheritsFrom:'1.20.1',libraries:[{name:'net.fabricmc:fabric-loader:0.16.10',"
                + "url:'" + repo + "',sha1:'" + sha + "'}]}");
    }

    private void prepare() throws Exception { new MinecraftDownloader(source).downloadGame(null, null, ID); }

    @Test public void localAccountIsNotDemo() {
        MinecraftAccount account = new MinecraftAccount();
        assertTrue(account.isLocal());
        assertFalse(account.isDemo());
        account.username = "Demo.Player";
        assertTrue(account.isDemo());
        assertFalse(account.isLocal());
    }

    @Test public void missingBaseNamesMinecraftInsteadOfLoader() throws Exception {
        loader(REPO, hash);
        MinecraftDownloader.SignInRequired failure = assertThrows(MinecraftDownloader.SignInRequired.class, this::prepare);
        assertEquals("1.20.1", failure.versionId);
        assertEquals(0, requests);
    }

    @Test public void missingLoaderMetadataDoesNotTriggerLogin() {
        assertThrows(MinecraftDownloader.LoaderFailure.class, this::prepare);
    }

    @Test public void corruptLoaderIsRepairedAndNextLaunchUsesCache() throws Exception {
        baseGame();
        loader(REPO, hash);
        File target = new File(Tools.DIR_HOME_LIBRARY, PATH);
        Tools.write(target.getAbsolutePath(), "corrupt");
        prepare();
        assertTrue(Tools.compareSHA1(target, hash));
        prepare();
        assertEquals(1, requests);
    }

    @Test public void missingHashComesFromLoaderRepository() throws Exception {
        baseGame();
        loader(REPO, "");
        prepare();
        assertEquals(2, requests);
    }

    @Test public void badChecksumDoesNotReplaceFileOrRequestMicrosoft() throws Exception {
        baseGame();
        loader(REPO, "0000000000000000000000000000000000000000");
        File target = new File(Tools.DIR_HOME_LIBRARY, PATH);
        Tools.write(target.getAbsolutePath(), "original");
        assertThrows(MinecraftDownloader.LoaderFailure.class, this::prepare);
        assertEquals("original", Tools.read(target));
    }

    @Test public void untrustedUrlIsNotFetched() throws Exception {
        baseGame();
        loader("https://example.invalid/", hash);
        assertThrows(MinecraftDownloader.LoaderFailure.class, this::prepare);
        assertEquals(0, requests);
    }

    @Test public void cyclicInheritanceStopsBeforeDownloading() throws Exception {
        writeVersion(ID, "{inheritsFrom:'" + ID + "'}");
        assertThrows(MinecraftDownloader.LoaderFailure.class, this::prepare);
        assertEquals(0, requests);
    }
}
