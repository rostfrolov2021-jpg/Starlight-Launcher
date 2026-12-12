package net.kdt.pojavlaunch.updates;

import android.content.Intent;
import android.net.Uri;
import android.os.Build;
import android.provider.Settings;
import android.widget.Toast;
import androidx.appcompat.app.AlertDialog;
import androidx.core.content.FileProvider;
import androidx.lifecycle.ViewModelProvider;
import androidx.preference.Preference;
import androidx.preference.PreferenceFragmentCompat;
import net.kdt.pojavlaunch.R;
import net.kdt.pojavlaunch.progresskeeper.ProgressKeeper;

public final class UpdatePreferences {
    private UpdatePreferences() {}
    public static void bind(PreferenceFragmentCompat fragment) {
        Preference action = fragment.findPreference("starlight_update");
        if (action == null) return;
        AndroidUpdateManager manager = new ViewModelProvider(fragment.requireActivity()).get(AndroidUpdateManager.class);
        manager.state().observe(fragment.getViewLifecycleOwner(), state -> {
            switch (state.phase) {
                case CHECKING:
                    action.setTitle(R.string.starlight_update_checking); action.setSummary(R.string.starlight_update_cancel_hint); break;
                case DOWNLOADING:
                    action.setTitle(fragment.getString(R.string.starlight_update_progress, state.progress)); action.setSummary(R.string.starlight_update_cancel_hint); break;
                case AVAILABLE:
                    action.setTitle(R.string.starlight_update_available); action.setSummary(state.update.versionName); break;
                case READY:
                    action.setTitle(R.string.starlight_update_install); action.setSummary(state.update.versionName); break;
                case CURRENT:
                    action.setTitle(R.string.starlight_update_check); action.setSummary(R.string.starlight_update_current); break;
                case ERROR:
                    action.setTitle(R.string.starlight_update_retry); action.setSummary(R.string.starlight_update_error); break;
                default:
                    action.setTitle(R.string.starlight_update_check); action.setSummary(R.string.starlight_update_description);
            }
        });
        action.setOnPreferenceClickListener(preference -> {
            AndroidUpdateManager.State state = manager.state().getValue();
            if (state == null) return true;
            switch (state.phase) {
                case CHECKING: case DOWNLOADING: manager.cancel(); break;
                case AVAILABLE:
                    new AlertDialog.Builder(fragment.requireContext())
                        .setTitle(fragment.getString(R.string.starlight_update_available) + " · " + state.update.versionName)
                        .setMessage(state.update.notes + "\n\n" + fragment.getString(R.string.starlight_update_size, (int)(state.update.size / (1024 * 1024))))
                        .setPositiveButton(R.string.starlight_update_download, (dialog, which) -> manager.download(state.update))
                        .setNegativeButton(android.R.string.cancel, null).show();
                    break;
                case READY:
                    if (ProgressKeeper.getTaskCount() > 0) {
                        Toast.makeText(fragment.requireContext(), R.string.tasks_ongoing, Toast.LENGTH_LONG).show(); break;
                    }
                    if (Build.VERSION.SDK_INT >= 26 && !fragment.requireContext().getPackageManager().canRequestPackageInstalls()) {
                        new AlertDialog.Builder(fragment.requireContext()).setMessage(R.string.starlight_update_permission)
                            .setPositiveButton(R.string.starlight_settings, (dialog, which) ->
                                fragment.startActivity(new Intent(Settings.ACTION_MANAGE_UNKNOWN_APP_SOURCES,
                                    Uri.parse("package:" + fragment.requireContext().getPackageName()))))
                            .setNegativeButton(android.R.string.cancel, null).show();
                        break;
                    }
                    if (!manager.apkFile().isFile()) { manager.check(); break; }
                    Uri apk = FileProvider.getUriForFile(fragment.requireContext(), fragment.requireContext().getPackageName() + ".updates", manager.apkFile());
                    Intent installer = new Intent(Intent.ACTION_VIEW).setDataAndType(apk, "application/vnd.android.package-archive")
                        .addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION);
                    try { fragment.startActivity(installer); }
                    catch (android.content.ActivityNotFoundException error) {
                        Toast.makeText(fragment.requireContext(), R.string.starlight_update_error, Toast.LENGTH_LONG).show();
                    }
                    break;
                default: manager.check();
            }
            return true;
        });
    }
}
