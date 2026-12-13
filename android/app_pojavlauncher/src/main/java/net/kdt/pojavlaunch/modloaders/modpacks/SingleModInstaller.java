package net.kdt.pojavlaunch.modloaders.modpacks;

import android.content.Context;
import android.widget.Toast;
import com.kdt.mcgui.ProgressLayout;
import net.kdt.pojavlaunch.PojavApplication;
import net.kdt.pojavlaunch.R;
import net.kdt.pojavlaunch.Tools;
import net.kdt.pojavlaunch.modloaders.modpacks.api.ModFiles;
import net.kdt.pojavlaunch.modloaders.modpacks.models.ModDetail;
import net.kdt.pojavlaunch.progresskeeper.ProgressKeeper;
import net.kdt.pojavlaunch.utils.DownloadUtils;
import net.kdt.pojavlaunch.value.launcherprofiles.LauncherProfiles;
import net.kdt.pojavlaunch.value.launcherprofiles.MinecraftProfile;
import java.io.File;
import java.io.IOException;
import java.util.zip.ZipFile;

final class SingleModInstaller {
    private SingleModInstaller() {}

    static String label(Context context) {
        try {
            return context.getString(R.string.starlight_mod_target, LauncherProfiles.getCurrentProfile().name);
        } catch (RuntimeException missing) {
            return context.getString(R.string.generic_install);
        }
    }

    static void start(Context context, ModDetail mod, int selected) {
        if (ProgressKeeper.hasOngoingTasks()) {
            Toast.makeText(context, R.string.tasks_ongoing, Toast.LENGTH_LONG).show();
            return;
        }
        final MinecraftProfile profile;
        try { profile = LauncherProfiles.getCurrentProfile(); }
        catch (RuntimeException missing) {
            Toast.makeText(context, R.string.starlight_mod_profile, Toast.LENGTH_LONG).show();
            return;
        }
        File game = Tools.getGameDirPath(profile);
        Context app = context.getApplicationContext();
        ProgressLayout.setProgress(ProgressLayout.INSTALL_MODPACK, 0, mod.title);
        PojavApplication.sExecutorService.execute(() -> {
            try {
                install(game, mod.id, mod.versionUrls[selected], mod.versionHashes[selected]);
                Tools.runOnUiThread(() -> Toast.makeText(app,
                        app.getString(R.string.starlight_mod_installed, profile.name), Toast.LENGTH_LONG).show());
            } catch (IOException | RuntimeException e) {
                Tools.showErrorRemote(app, R.string.modpack_install_download_failed, e);
            } finally {
                ProgressLayout.clearProgress(ProgressLayout.INSTALL_MODPACK);
            }
        });
    }

    private static void install(File game, String project, String url, String hash) throws IOException {
        String name = ModFiles.fileName(project, url);
        File mods = new File(game.getCanonicalFile(), "mods");
        if (!mods.equals(mods.getCanonicalFile()) || (!mods.isDirectory() && !mods.mkdirs()))
            throw new IOException("Invalid mods directory");
        File target = new File(mods, name);
        if (hash == null || !hash.matches("[a-fA-F0-9]{40}")) throw new IOException("Missing mod hash");
        if (target.exists()) {
            if (Tools.compareSHA1(target, hash)) return;
            throw new IOException("A different mod file already exists: " + name);
        }
        File part = File.createTempFile("starlight-", ".part", mods);
        try {
            DownloadUtils.downloadFile(url, part);
            if (!Tools.compareSHA1(part, hash)) throw new IOException("Mod checksum mismatch");
            try (ZipFile jar = new ZipFile(part)) {
                if (jar.size() == 0) throw new IOException("Empty JAR");
            }
            if (target.exists() || !part.renameTo(target)) throw new IOException("Could not save mod: " + name);
        } finally {
            if (part.exists() && !part.delete()) android.util.Log.w("StarlightCatalog", "Temporary file remains");
        }
    }
}
