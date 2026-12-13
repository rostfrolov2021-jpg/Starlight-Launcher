package net.kdt.pojavlaunch.modloaders.modpacks.api;

import com.google.gson.Gson;
import com.google.gson.JsonArray;
import java.io.IOException;
import net.kdt.pojavlaunch.modloaders.modpacks.models.ModDetail;
import net.kdt.pojavlaunch.modloaders.modpacks.models.ModItem;
import org.junit.Test;
import static org.junit.Assert.*;

public class ModFilesTest {
    private static final String ROOT = "https://cdn.modrinth.com/data/Proj1/versions/v1/";
    private static final String HASH = "0123456789012345678901234567890123456789";
    private static final String RELEASE = "[{name:'Release',game_versions:['1.20','1.21'],loaders:['fabric'],"
            + "files:[{primary:false,url:'" + ROOT + "sources.jar'},"
            + "{primary:true,url:'" + ROOT + "example%20mod.jar',hashes:{sha1:'" + HASH + "'}}]}]";

    private ModDetail select(String data, String game) {
        ModItem item = new ModItem(0, false, "Proj1", "Example", "", "");
        item.minecraftFilter = game;
        return ModFiles.versions(item, new Gson().fromJson(data, JsonArray.class));
    }

    @Test public void matchesAnySupportedGameAndUsesPrimaryFile() throws IOException {
        ModDetail result = select(RELEASE, "1.20");
        assertArrayEquals(new String[]{"1.20"}, result.mcVersionNames);
        assertArrayEquals(new String[]{HASH}, result.versionHashes);
        assertTrue(result.versionNames[0].contains("fabric"));
        assertEquals("example mod.jar", ModFiles.fileName("Proj1", result.versionUrls[0]));
    }

    @Test public void skipsIncompatibleOrUnverifiableDownloads() {
        assertEquals(0, select(RELEASE, "1.19").versionUrls.length);
        assertEquals(0, select(RELEASE.replace(HASH, "invalid"), null).versionUrls.length);
        assertEquals(0, select(RELEASE.replace(".jar", ".zip"), null).versionUrls.length);
        assertEquals(0, select(RELEASE.replace("Proj1", "Other"), null).versionUrls.length);
    }

    @Test public void rejectsUnexpectedOriginsAndPaths() {
        for (String url : new String[]{ROOT + "../outside.jar", ROOT + "bad%2Fname.jar",
                ROOT + "bad%5Cname.jar", ROOT + "bad%0Aname.jar",
                ROOT.replace("cdn.modrinth.com", "example.org") + "test.jar"})
            assertThrows(IOException.class, () -> ModFiles.fileName("Proj1", url));
    }
}
