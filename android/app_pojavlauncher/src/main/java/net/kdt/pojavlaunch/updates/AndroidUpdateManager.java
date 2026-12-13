package net.kdt.pojavlaunch.updates;

import android.app.Application;
import android.content.pm.PackageInfo;
import android.content.pm.PackageManager;
import android.content.pm.Signature;
import android.os.Build;
import android.util.Log;
import androidx.annotation.NonNull;
import androidx.lifecycle.AndroidViewModel;
import androidx.lifecycle.LiveData;
import androidx.lifecycle.MutableLiveData;
import com.google.gson.*;
import java.io.*;
import java.net.*;
import java.security.MessageDigest;
import java.util.*;
import java.util.concurrent.*;
import java.util.concurrent.atomic.AtomicInteger;

/** Retained across screen rotation. Network, hash and package checks run off the UI thread. */
public final class AndroidUpdateManager extends AndroidViewModel {
    public enum Phase { IDLE, CHECKING, AVAILABLE, CURRENT, DOWNLOADING, READY, ERROR }
    public static final class State {
        public final Phase phase;
        public final AndroidUpdate update;
        public final int progress;
        State(Phase phase, AndroidUpdate update, int progress) { this.phase = phase; this.update = update; this.progress = progress; }
    }
    private static final String API = "https://api.github.com/repos/rostfrolov2021-jpg/Starlight-Launcher/releases?per_page=100";
    private final MutableLiveData<State> state = new MutableLiveData<>(new State(Phase.IDLE, null, 0));
    private final ExecutorService executor = Executors.newSingleThreadExecutor();
    private final AtomicInteger generation = new AtomicInteger();
    private final android.os.Handler ui = new android.os.Handler(android.os.Looper.getMainLooper());
    private volatile HttpURLConnection connection;
    private volatile boolean busy;
    private boolean startupChecked;
    // UI intent survives rotation while an update downloads.
    boolean installRequested;
    boolean awaitingInstallPermission;
    long announcedVersion;
    public AndroidUpdateManager(@NonNull Application app) { super(app); }
    public LiveData<State> state() { return state; }
    public File apkFile() { return new File(getApplication().getCacheDir(), "updates/Starlight-Android-arm64.apk"); }
    public long installedCode() throws PackageManager.NameNotFoundException {
        return code(getApplication().getPackageManager().getPackageInfo(getApplication().getPackageName(), 0));
    }
    private static long code(PackageInfo info) { return Build.VERSION.SDK_INT >= 28 ? info.getLongVersionCode() : info.versionCode; }
    public void checkOnStartup() {
        if (startupChecked) return;
        startupChecked = true;
        if (androidx.preference.PreferenceManager.getDefaultSharedPreferences(getApplication()).getBoolean("starlight_auto_update", true)) check();
    }
    public synchronized void check() {
        if (busy) return;
        busy = true;
        final int token = generation.incrementAndGet();
        state.setValue(new State(Phase.CHECKING, null, 0));
        executor.execute(() -> {
            try {
                AndroidUpdate newest = null;
                for (int page = 1; page <= 3; page++) {
                    JsonArray releases = new Gson().fromJson(readText(API + "&page=" + page, 4 * 1024 * 1024, token), JsonArray.class);
                    for (JsonElement item : releases) {
                        checkCancelled(token);
                        JsonObject release = item.getAsJsonObject();
                        if (release.get("draft").getAsBoolean() || !release.get("tag_name").getAsString().matches("android-mobile-[a-f0-9]{8,40}")) continue;
                        for (JsonElement element : release.getAsJsonArray("assets")) {
                            JsonObject asset = element.getAsJsonObject();
                            if (!"android-update.json".equals(asset.get("name").getAsString())) continue;
                            String tag = release.get("tag_name").getAsString();
                            String manifestUrl = AndroidUpdate.RELEASE_ROOT + "download/" + tag + "/android-update.json";
                            if (!manifestUrl.equals(asset.get("browser_download_url").getAsString())) continue;
                            AndroidUpdate update = AndroidUpdate.parse(readText(manifestUrl, 65536, token), getApplication().getPackageName());
                            if (!update.releaseUrl.equals(AndroidUpdate.RELEASE_ROOT + "tag/" + tag)) throw new IOException("Manifest release mismatch");
                            if (update.minSdk > Build.VERSION.SDK_INT) continue;
                            if (newest == null || update.versionCode > newest.versionCode) newest = update;
                        }
                    }
                    if (releases.size() < 100) break;
                }
                checkCancelled(token);
                finish(token, new State(newest != null && newest.versionCode > installedCode() ? Phase.AVAILABLE : Phase.CURRENT, newest, 0));
            } catch (CancellationException ignored) {
            } catch (Exception error) { fail(token, error); }
        });
    }
    public synchronized void download(AndroidUpdate update) {
        if (busy || update == null) return;
        busy = true;
        final int token = generation.incrementAndGet();
        state.setValue(new State(Phase.DOWNLOADING, update, 0));
        executor.execute(() -> {
            File part = new File(apkFile().getParentFile(), "pending.apk");
            try {
                File folder = apkFile().getParentFile();
                if (!folder.isDirectory() && !folder.mkdirs()) throw new IOException("Cannot create update cache");
                if (folder.getUsableSpace() < update.size * 2) throw new IOException("Not enough storage for APK");
                HttpURLConnection request = open(update.apkUrl, token);
                long count = 0;
                int lastProgress = -1;
                MessageDigest digest = MessageDigest.getInstance("SHA-256");
                try (InputStream input = request.getInputStream(); FileOutputStream output = new FileOutputStream(part)) {
                    byte[] buffer = new byte[65536];
                    int length;
                    while ((length = input.read(buffer)) != -1) {
                        checkCancelled(token);
                        count += length;
                        if (count > update.size) throw new IOException("APK exceeds declared size");
                        output.write(buffer, 0, length); digest.update(buffer, 0, length);
                        int progress = (int) (count * 100 / update.size);
                        if (progress != lastProgress) {
                            lastProgress = progress;
                            ui.post(() -> {
                                if (generation.get() == token) state.setValue(new State(Phase.DOWNLOADING, update, progress));
                            });
                        }
                    }
                    output.getFD().sync();
                } finally { request.disconnect(); }
                if (count != update.size || !hex(digest.digest()).equals(update.sha256)) throw new IOException("APK checksum mismatch");
                verifyPackage(part, update);
                checkCancelled(token);
                if (apkFile().exists() && !apkFile().delete()) throw new IOException("Cannot replace cached APK");
                if (!part.renameTo(apkFile())) throw new IOException("Cannot finalize APK");
                finish(token, new State(Phase.READY, update, 100));
            } catch (CancellationException ignored) {
            } catch (Exception error) { fail(token, error); }
            finally { if (part.exists() && !part.delete()) Log.w("StarlightUpdate", "Could not remove partial APK"); }
        });
    }
    public synchronized void cancel() {
        installRequested = false;
        awaitingInstallPermission = false;
        generation.incrementAndGet();
        HttpURLConnection request = connection;
        if (request != null) request.disconnect();
        busy = false;
        state.setValue(new State(Phase.IDLE, null, 0));
    }
    private void verifyPackage(File file, AndroidUpdate update) throws Exception {
        PackageManager pm = getApplication().getPackageManager();
        PackageInfo incoming = pm.getPackageArchiveInfo(file.getPath(), PackageManager.GET_SIGNATURES);
        PackageInfo installed = pm.getPackageInfo(getApplication().getPackageName(), PackageManager.GET_SIGNATURES);
        if (incoming == null || !installed.packageName.equals(incoming.packageName) ||
                code(incoming) != update.versionCode || code(incoming) <= code(installed) ||
                incoming.signatures == null || installed.signatures == null ||
                incoming.signatures.length == 0 || !signatures(incoming.signatures).equals(signatures(installed.signatures)))
            throw new IOException("APK package, version or signing certificate mismatch");
    }
    private static Set<String> signatures(Signature[] signatures) throws Exception {
        Set<String> result = new HashSet<>();
        for (Signature signature : signatures) result.add(hex(MessageDigest.getInstance("SHA-256").digest(signature.toByteArray())));
        return result;
    }
    private String readText(String url, int limit, int token) throws IOException {
        HttpURLConnection request = open(url, token);
        try (InputStream stream = request.getInputStream(); ByteArrayOutputStream bytes = new ByteArrayOutputStream()) {
            byte[] buffer = new byte[8192]; int size;
            while ((size = stream.read(buffer)) != -1) {
                checkCancelled(token);
                if (bytes.size() + size > limit) throw new IOException("Update response too large");
                bytes.write(buffer, 0, size);
            }
            return bytes.toString("UTF-8");
        } finally { request.disconnect(); }
    }
    private HttpURLConnection open(String address, int token) throws IOException {
        // GitHub release assets redirect to its HTTPS CDN.
        for (int redirects = 0; redirects < 6; redirects++) {
            checkCancelled(token);
            URL url = new URL(address);
            if (!"https".equals(url.getProtocol())) throw new IOException("HTTPS required");
            HttpURLConnection request = (HttpURLConnection) url.openConnection();
            connection = request;
            request.setInstanceFollowRedirects(false);
            request.setConnectTimeout(15000); request.setReadTimeout(30000);
            request.setRequestProperty("User-Agent", "Starlight-Android");
            request.setRequestProperty("Accept", "application/vnd.github+json");
            int status = request.getResponseCode();
            if (status == 301 || status == 302 || status == 303 || status == 307 || status == 308) {
                String location = request.getHeaderField("Location"); request.disconnect();
                if (location == null) throw new IOException("Missing redirect");
                address = new URL(url, location).toString(); continue;
            }
            if (status != 200) { request.disconnect(); throw new IOException("Update HTTP " + status); }
            return request;
        }
        throw new IOException("Too many update redirects");
    }
    private void checkCancelled(int token) { if (generation.get() != token) throw new CancellationException(); }
    private void finish(int token, State value) {
        ui.post(() -> {
            if (generation.get() != token) return;
            busy = false;
            connection = null;
            state.setValue(value);
        });
    }
    private void fail(int token, Exception error) {
        Log.w("StarlightUpdate", "Update operation failed", error);
        finish(token, new State(Phase.ERROR, null, 0));
    }
    private static String hex(byte[] bytes) {
        StringBuilder result = new StringBuilder();
        for (byte value : bytes) result.append(String.format(Locale.ROOT, "%02x", value & 255));
        return result.toString();
    }
    @Override protected void onCleared() { generation.incrementAndGet(); if (connection != null) connection.disconnect(); executor.shutdownNow(); }
}
