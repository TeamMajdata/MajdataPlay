package net.majdata.majdataplay.androidcontroller;

import android.content.Context;
import android.content.pm.PackageManager;

/**
 * Checks the USB attach alias reconciliation: a cold start with the feature off disables an alias a previous run left
 * enabled, and nothing is written when the alias already has the wanted state.
 */
public final class UsbAttachAliasTest {
    /** The number of passed checks. */
    private static int checks;

    /**
     * Records one check.
     *
     * @param ok Whether the check passed.
     * @param message The failure message.
     */
    private static void check(boolean ok, String message) {
        checks++;
        if (!ok) {
            throw new AssertionError(message + " (#" + checks + ")");
        }
    }

    /** An app context with a recording package manager. */
    private static final class App extends Context {
        /** The package manager. */
        final PackageManager packages = new PackageManager();

        @Override
        public PackageManager getPackageManager() {
            return packages;
        }

        @Override
        public String getPackageName() {
            return "net.majdata.majdataplay";
        }
    }

    /**
     * Runs the checks.
     *
     * @param args Unused.
     */
    public static void main(String[] args) {
        App app = new App();
        check(!UsbAttachAlias.apply(app, false), "the default manifest state is already off");
        check(app.packages.writes == 0, "a cold start with the feature off writes nothing");
        check(UsbAttachAlias.ALIAS.equals(app.packages.lastComponent), "the alias component is read");

        check(UsbAttachAlias.apply(app, true), "enabling the feature enables the alias");
        check(app.packages.state == PackageManager.COMPONENT_ENABLED_STATE_ENABLED, "the alias is enabled");
        check(app.packages.lastFlags == PackageManager.DONT_KILL_APP, "the app keeps running");
        check(!UsbAttachAlias.apply(app, true), "an enabled alias is not written again");

        // An out-of-band settings reset: the next cold start with the feature off repairs the persisted alias.
        check(UsbAttachAlias.apply(app, false), "a left-over enabled alias is disabled");
        check(app.packages.state == PackageManager.COMPONENT_ENABLED_STATE_DEFAULT, "the alias returns to its default");
        check(app.packages.writes == 2, "exactly the two changes were written");

        app.packages.state = PackageManager.COMPONENT_ENABLED_STATE_DISABLED;
        check(!UsbAttachAlias.apply(app, false), "an explicitly disabled alias already counts as off");
        check(UsbAttachAlias.needsUpdate(PackageManager.COMPONENT_ENABLED_STATE_DISABLED, true),
            "an explicitly disabled alias is enabled for the feature");
        System.out.println("UsbAttachAlias: " + checks + " checks passed");
    }
}
