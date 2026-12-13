package net.kdt.pojavlaunch.updates;

public final class UpdateActions {
    private UpdateActions() {}
    public static boolean canInstall(AndroidUpdateManager.Phase phase) {
        return phase == AndroidUpdateManager.Phase.AVAILABLE || phase == AndroidUpdateManager.Phase.READY;
    }
    public static boolean isBusy(AndroidUpdateManager.Phase phase) {
        return phase == AndroidUpdateManager.Phase.CHECKING || phase == AndroidUpdateManager.Phase.DOWNLOADING;
    }
}
