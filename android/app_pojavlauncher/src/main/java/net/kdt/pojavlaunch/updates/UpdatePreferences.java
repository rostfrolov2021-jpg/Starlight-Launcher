package net.kdt.pojavlaunch.updates;

import android.content.Intent;
import android.net.Uri;
import android.os.Build;
import android.provider.Settings;
import android.widget.Toast;
import androidx.appcompat.app.AlertDialog;
import androidx.core.content.FileProvider;
import androidx.fragment.app.FragmentActivity;
import androidx.lifecycle.Lifecycle;
import androidx.lifecycle.ViewModelProvider;
import androidx.preference.Preference;
import androidx.preference.PreferenceFragmentCompat;
import net.kdt.pojavlaunch.R;
import net.kdt.pojavlaunch.progresskeeper.ProgressKeeper;

/** Stable Check / Install actions, with one automatic prompt per release per launch. */
public final class UpdatePreferences {
    private UpdatePreferences() {}
    private static AndroidUpdateManager manager(FragmentActivity activity) {
        return new ViewModelProvider(activity).get(AndroidUpdateManager.class);
    }
    public static void bind(PreferenceFragmentCompat fragment) {
        Preference check = fragment.findPreference("starlight_update");
        if (check == null) return;
        Preference install = fragment.findPreference("starlight_install_update");
        Preference cancel = fragment.findPreference("starlight_cancel_update");
        AndroidUpdateManager manager = manager(fragment.requireActivity());
        manager.state().observe(fragment.getViewLifecycleOwner(), state -> {
            check.setEnabled(!UpdateActions.isBusy(state.phase));
            install.setEnabled(UpdateActions.canInstall(state.phase));
            cancel.setVisible(UpdateActions.isBusy(state.phase));
            switch (state.phase) {
                case CHECKING:
                    check.setSummary(R.string.starlight_update_checking); break;
                case DOWNLOADING:
                    check.setSummary(fragment.getString(R.string.starlight_update_progress, state.progress)); break;
                case AVAILABLE:
                    check.setSummary(R.string.starlight_update_available); break;
                case READY:
                    check.setSummary(R.string.starlight_update_ready); break;
                case CURRENT:
                    check.setSummary(R.string.starlight_update_current); break;
                case ERROR:
                    check.setSummary(R.string.starlight_update_error); break;
                default:
                    check.setSummary(R.string.starlight_update_description);
            }
            install.setSummary(state.phase == AndroidUpdateManager.Phase.READY
                    ? R.string.starlight_update_ready
                    : state.phase == AndroidUpdateManager.Phase.AVAILABLE
                    ? R.string.starlight_update_install_summary : R.string.starlight_update_install_disabled);
        });
        check.setOnPreferenceClickListener(preference -> { manager.check(); return true; });
        cancel.setOnPreferenceClickListener(preference -> { manager.cancel(); return true; });
        install.setOnPreferenceClickListener(preference -> { beginInstall(fragment.requireActivity()); return true; });
    }
    public static void observeActivity(FragmentActivity activity) {
        manager(activity).state().observe(activity, state -> present(activity));
    }
    public static void onResume(FragmentActivity activity) {
        // FragmentActivity reaches RESUMED after its own onPostResume callback returns.
        activity.getWindow().getDecorView().post(() -> {
            if (activity.isDestroyed() || activity.isFinishing()) return;
            AndroidUpdateManager manager = manager(activity);
            if (manager.awaitingInstallPermission) {
                manager.awaitingInstallPermission = false;
                manager.installRequested = Build.VERSION.SDK_INT < 26 || activity.getPackageManager().canRequestPackageInstalls();
            }
            present(activity);
        });
    }
    private static void present(FragmentActivity activity) {
        if (activity.isFinishing() || !activity.getLifecycle().getCurrentState().isAtLeast(Lifecycle.State.RESUMED)) return;
        AndroidUpdateManager manager = manager(activity);
        AndroidUpdateManager.State state = manager.state().getValue();
        if (state == null) return;
        if (state.phase == AndroidUpdateManager.Phase.ERROR && manager.installRequested) {
            manager.installRequested = false;
            Toast.makeText(activity, R.string.starlight_update_error, Toast.LENGTH_LONG).show();
        } else if (state.phase == AndroidUpdateManager.Phase.AVAILABLE && manager.announcedVersion != state.update.versionCode) {
            manager.announcedVersion = state.update.versionCode;
            new AlertDialog.Builder(activity)
                .setTitle(R.string.starlight_update_available)
                .setMessage(activity.getString(R.string.starlight_update_prompt) + "\n\n" +
                        activity.getString(R.string.starlight_update_size, (int) ((state.update.size + 1048575) / 1048576)))
                .setPositiveButton(R.string.starlight_update_install, (dialog, which) -> beginInstall(activity))
                .setNegativeButton(R.string.starlight_update_later, null).show();
        } else if (state.phase == AndroidUpdateManager.Phase.READY && manager.installRequested) {
            openInstaller(activity, manager);
        }
    }
    private static void beginInstall(FragmentActivity activity) {
        AndroidUpdateManager manager = manager(activity);
        AndroidUpdateManager.State state = manager.state().getValue();
        if (state == null || !UpdateActions.canInstall(state.phase)) return;
        manager.installRequested = true;
        if (state.phase == AndroidUpdateManager.Phase.READY) openInstaller(activity, manager);
        else {
            manager.download(state.update);
            Toast.makeText(activity, R.string.starlight_update_started, Toast.LENGTH_LONG).show();
        }
    }
    private static void openInstaller(FragmentActivity activity, AndroidUpdateManager manager) {
        manager.installRequested = false;
        if (ProgressKeeper.getTaskCount() > 0) {
            Toast.makeText(activity, R.string.tasks_ongoing, Toast.LENGTH_LONG).show(); return;
        }
        if (Build.VERSION.SDK_INT >= 26 && !activity.getPackageManager().canRequestPackageInstalls()) {
            new AlertDialog.Builder(activity).setMessage(R.string.starlight_update_permission)
                .setPositiveButton(R.string.starlight_settings, (dialog, which) -> {
                    manager.awaitingInstallPermission = true;
                    try {
                        activity.startActivity(new Intent(Settings.ACTION_MANAGE_UNKNOWN_APP_SOURCES,
                            Uri.parse("package:" + activity.getPackageName())));
                    } catch (android.content.ActivityNotFoundException error) {
                        manager.awaitingInstallPermission = false;
                        Toast.makeText(activity, R.string.starlight_update_error, Toast.LENGTH_LONG).show();
                    }
                }).setNegativeButton(android.R.string.cancel, null).show();
            return;
        }
        if (!manager.apkFile().isFile()) { manager.check(); return; }
        Uri apk = FileProvider.getUriForFile(activity, activity.getPackageName() + ".updates", manager.apkFile());
        Intent installer = new Intent(Intent.ACTION_VIEW).setDataAndType(apk, "application/vnd.android.package-archive")
                .addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION);
        try { activity.startActivity(installer); }
        catch (android.content.ActivityNotFoundException error) {
            Toast.makeText(activity, R.string.starlight_update_error, Toast.LENGTH_LONG).show();
        }
    }
}
