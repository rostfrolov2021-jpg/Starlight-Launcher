package net.kdt.pojavlaunch.updates;

import net.kdt.pojavlaunch.updates.AndroidUpdateManager.Phase;
import org.junit.Test;
import static org.junit.Assert.*;

public class UpdateActionsTest {
    @Test public void onlyAvailableOrVerifiedReleasesCanBeInstalled() {
        assertTrue(UpdateActions.canInstall(Phase.AVAILABLE));
        assertTrue(UpdateActions.canInstall(Phase.READY));
        for (Phase phase : new Phase[]{Phase.IDLE, Phase.CURRENT, Phase.ERROR, Phase.CHECKING, Phase.DOWNLOADING})
            assertFalse(UpdateActions.canInstall(phase));
    }
    @Test public void retryIsEnabledAfterFailureOrCancellation() {
        assertTrue(UpdateActions.isBusy(Phase.CHECKING));
        assertTrue(UpdateActions.isBusy(Phase.DOWNLOADING));
        assertFalse(UpdateActions.isBusy(Phase.ERROR));
        assertFalse(UpdateActions.isBusy(Phase.IDLE));
    }
}
