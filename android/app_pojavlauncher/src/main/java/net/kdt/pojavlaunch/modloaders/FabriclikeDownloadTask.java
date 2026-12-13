package net.kdt.pojavlaunch.modloaders;

import com.kdt.mcgui.ProgressLayout;

import net.kdt.pojavlaunch.R;
import net.kdt.pojavlaunch.Tools;
import net.kdt.pojavlaunch.progresskeeper.ProgressKeeper;
import net.kdt.pojavlaunch.utils.DownloadUtils;
import net.kdt.pojavlaunch.utils.FileUtils;
import net.kdt.pojavlaunch.value.launcherprofiles.LauncherProfiles;
import net.kdt.pojavlaunch.value.launcherprofiles.MinecraftProfile;

import org.json.JSONException;
import org.json.JSONObject;

import java.io.File;
import java.io.IOException;

public class FabriclikeDownloadTask implements Runnable, Tools.DownloaderFeedback{
    private final ModloaderDownloadListener mModloaderDownloadListener;
    private final FabriclikeUtils mUtils;
    private final String mGameVersion;
    private final String mLoaderVersion;
    private final boolean mCreateProfile;
    public FabriclikeDownloadTask(ModloaderDownloadListener modloaderDownloadListener, FabriclikeUtils utils, String mGameVersion, String mLoaderVersion, boolean mCreateProfile) {
        this.mModloaderDownloadListener = modloaderDownloadListener;
        this.mUtils = utils;
        this.mGameVersion = mGameVersion;
        this.mLoaderVersion = mLoaderVersion;
        this.mCreateProfile = mCreateProfile;
    }

    @Override
    public void run() {
        ProgressKeeper.submitProgress(ProgressLayout.INSTALL_MODPACK, 0, R.string.fabric_dl_progress, mUtils.getName());
        try {
            if(install(mUtils, mGameVersion, mLoaderVersion, mCreateProfile)) mModloaderDownloadListener.onDownloadFinished(null);
            else mModloaderDownloadListener.onDataNotAvailable();
        }catch (IOException | RuntimeException e) {
            mModloaderDownloadListener.onDownloadError(e);
        } finally {
            ProgressLayout.clearProgress(ProgressLayout.INSTALL_MODPACK);
        }
    }

    public static boolean install(FabriclikeUtils utils, String gameVersion, String loaderVersion,
                                  boolean createProfile) throws IOException {
        String fabricJson = DownloadUtils.downloadString(utils.createJsonDownloadUrl(gameVersion, loaderVersion));
        String versionId;
        try {
            JSONObject fabricJsonObject = new JSONObject(fabricJson);
            versionId = fabricJsonObject.getString("id");
            if (!versionId.matches("[A-Za-z0-9_+ .-]+") || versionId.startsWith(".")
                    || !gameVersion.equals(fabricJsonObject.optString("inheritsFrom"))) return false;
        }catch (JSONException e) {
            e.printStackTrace();
            return false;
        }
        // Used by both the New Instance screen and Modrinth packs. A profile is usable
        // only after the dependencies referenced by its loader JSON have been installed.
        net.kdt.pojavlaunch.JMinecraftVersionList.Version loader = Tools.GLOBAL_GSON.fromJson(
                fabricJson, net.kdt.pojavlaunch.JMinecraftVersionList.Version.class);
        if (loader.libraries == null || loader.libraries.length == 0) return false;
        LoaderLibraries.prepare(loader.libraries, new File(Tools.DIR_HOME_LIBRARY), LoaderLibraries.MAVEN);
        File versionJsonDir = new File(Tools.DIR_HOME_VERSION, versionId);
        File versionJsonFile = new File(versionJsonDir, versionId+".json");
        FileUtils.ensureDirectory(versionJsonDir);
        File temp = File.createTempFile("profile-", ".part", versionJsonDir);
        try {
            Tools.write(temp.getAbsolutePath(), fabricJson);
            if (!temp.renameTo(versionJsonFile)) throw new IOException("Cannot install loader profile");
        } finally {
            if (temp.exists() && !temp.delete()) android.util.Log.w("Starlight", "Temporary profile remains");
        }
        if(createProfile) {
            LauncherProfiles.load();
            MinecraftProfile fabricProfile = new MinecraftProfile();
            fabricProfile.lastVersionId = versionId;
            fabricProfile.name = utils.getName();
            fabricProfile.icon = utils.getIconName();
            LauncherProfiles.insertMinecraftProfile(fabricProfile);
            LauncherProfiles.write();
        }
        return true;
    }

    @Override
    public void updateProgress(int curr, int max) {
        int progress100 = (int)(((float)curr / (float)max)*100f);
        ProgressKeeper.submitProgress(ProgressLayout.INSTALL_MODPACK, progress100, R.string.fabric_dl_progress, mUtils.getName());
    }
}
