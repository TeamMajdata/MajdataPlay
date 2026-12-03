package net.majdata.majdataplay.androidcontroller;

import java.util.ArrayList;
import java.util.List;

/**
 * Checks the split of the Unity player's public surface change: the private surface method and override field are
 * resolved once with their exact types, a submission never touches the flag or a view, and a commit sets the flag
 * before it removes an attached phone view, leaves a never-attached view alone and undoes the flag when the removal
 * fails. A player class without usable members reports itself unavailable.
 */
public final class PlayerDisplayAccessTest {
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

    /** A stand-in surface type. */
    static final class Surface {
    }

    /** A stand-in for the bundled Unity player, with the members of Unity 6000.3.17f1. */
    static class Player {
        /** The override flag. */
        private boolean mMainDisplayOverride;
        /** Whether the native player is initialized. */
        boolean initialized = true;
        /** The targets queued for window 0, in order. */
        final List<Surface> queued = new ArrayList<>();
        /** The window indices of the queued targets. */
        final List<Integer> windows = new ArrayList<>();

        /**
         * Queues a target like Unity's private method.
         *
         * @param window The window index.
         * @param surface The target.
         * @return False while not initialized.
         */
        @SuppressWarnings("unused")
        private boolean updateDisplayInternal(int window, Surface surface) {
            if (!initialized) {
                return false;
            }
            windows.add(window);
            queued.add(surface);
            return true;
        }

        /**
         * Returns the override flag.
         *
         * @return The flag.
         */
        boolean overridden() {
            return mMainDisplayOverride;
        }
    }

    /** A player whose surface method fails. */
    static final class ThrowingPlayer extends Player {
        /**
         * Fails like a broken player.
         *
         * @param window The window index.
         * @param surface The target.
         * @return Never.
         */
        @SuppressWarnings("unused")
        private boolean updateDisplayInternal(int window, Surface surface) {
            throw new IllegalStateException("broken");
        }

        /** The override flag of this class. */
        @SuppressWarnings("unused")
        private boolean mMainDisplayOverride;
    }

    /** A player class of a Unity version without the surface method. */
    static final class NoMethodPlayer {
        /** The override flag. */
        @SuppressWarnings("unused")
        private boolean mMainDisplayOverride;
    }

    /** A player class of a Unity version without the override field. */
    static final class NoFieldPlayer {
        /**
         * Queues a target.
         *
         * @param window The window index.
         * @param surface The target.
         * @return True.
         */
        @SuppressWarnings("unused")
        private boolean updateDisplayInternal(int window, Surface surface) {
            return true;
        }
    }

    /** A player class whose surface method returns nothing. */
    static final class VoidPlayer {
        /** The override flag. */
        @SuppressWarnings("unused")
        private boolean mMainDisplayOverride;

        /**
         * Queues a target without a result.
         *
         * @param window The window index.
         * @param surface The target.
         */
        @SuppressWarnings("unused")
        private void updateDisplayInternal(int window, Surface surface) {
        }
    }

    /** A player class whose override field has another type. */
    static final class IntFieldPlayer {
        /** The override as a number. */
        @SuppressWarnings("unused")
        private int mMainDisplayOverride;

        /**
         * Queues a target.
         *
         * @param window The window index.
         * @param surface The target.
         * @return True.
         */
        @SuppressWarnings("unused")
        private boolean updateDisplayInternal(int window, Surface surface) {
            return true;
        }
    }

    /** A player class whose override field is static. */
    static final class StaticFieldPlayer {
        /** A static flag. */
        @SuppressWarnings("unused")
        private static boolean mMainDisplayOverride;

        /**
         * Queues a target.
         *
         * @param window The window index.
         * @param surface The target.
         * @return True.
         */
        @SuppressWarnings("unused")
        private boolean updateDisplayInternal(int window, Surface surface) {
            return true;
        }
    }

    /** A phone root that records its removal and the flag seen at that moment. */
    static final class Root implements PlayerDisplayAccess.PhoneRoot {
        /** The frame layout. */
        Object frame = new Object();
        /** The current parent. */
        Object parent = frame;
        /** The player whose flag is read at the removal. */
        final Player player;
        /** The removals. */
        int detaches;
        /** The flag at the last removal. */
        boolean overriddenAtDetach;
        /** Whether the removal fails. */
        boolean failing;

        /**
         * Creates an attached root.
         *
         * @param player The owning player.
         */
        Root(Player player) {
            this.player = player;
        }

        @Override
        public Object frame() {
            return frame;
        }

        @Override
        public Object parent() {
            return parent;
        }

        @Override
        public void detach() {
            detaches++;
            overriddenAtDetach = player.overridden();
            if (failing) {
                throw new IllegalStateException("removal failed");
            }
            parent = null;
        }
    }

    /**
     * Runs the checks.
     *
     * @param args Ignored.
     */
    public static void main(String[] args) {
        PlayerDisplayAccess access = new PlayerDisplayAccess(Player.class, Surface.class);
        check(access.available() && access.unavailableReason() == null, "the private members resolve");

        Player player = new Player();
        Root root = new Root(player);
        Surface external = new Surface();
        check(access.submit(player, external), "an initialized player queues the external target");
        check(player.queued.size() == 1 && player.queued.get(0) == external && player.windows.get(0) == 0,
            "the target goes to window 0 only");
        check(!access.overridden(player) && root.parent == root.frame && root.detaches == 0,
            "a submission leaves the override clear and the phone view attached");
        check(access.submit(player, null) && player.queued.get(1) == null, "a null target detaches the window");

        player.initialized = false;
        check(!access.submit(player, external) && player.queued.size() == 2,
            "a player that is not initialized refuses without queueing");
        player.initialized = true;

        check(access.commit(player, root) == null, "an attached phone view commits");
        check(root.detaches == 1 && root.overriddenAtDetach && root.parent == null && access.overridden(player),
            "the override is set before the phone view is removed");

        Player cold = new Player();
        Root never = new Root(cold);
        never.parent = null;
        check(access.commit(cold, never) == null && never.detaches == 0 && access.overridden(cold),
            "a never-attached phone view is left alone and the override still set");

        Player elsewhere = new Player();
        Root other = new Root(elsewhere);
        other.parent = new Object();
        check(access.commit(elsewhere, other) != null && other.detaches == 0 && !access.overridden(elsewhere),
            "a phone view of another parent changes nothing");

        Player frameless = new Player();
        Root noFrame = new Root(frameless);
        noFrame.frame = null;
        check(access.commit(frameless, noFrame) != null && noFrame.detaches == 0 && !access.overridden(frameless),
            "a player without a frame layout changes nothing");

        Player failing = new Player();
        Root stuck = new Root(failing);
        stuck.failing = true;
        String failure = access.commit(failing, stuck);
        check(failure != null && failure.contains("IllegalStateException") && stuck.detaches == 1
            && stuck.overriddenAtDetach && !access.overridden(failing) && stuck.parent == stuck.frame,
            "a failed removal clears the override again: " + failure);

        check(access.commit(new Object(), new Root(new Player())) != null, "another object is never committed");
        check(access.commit(null, new Root(new Player())) != null, "no player commits nothing");
        boolean thrown = false;
        try {
            access.submit(new Object(), external);
        }
        catch (IllegalStateException expected) {
            thrown = true;
        }
        check(thrown, "another object is never submitted to");

        PlayerDisplayAccess broken = new PlayerDisplayAccess(ThrowingPlayer.class, Surface.class);
        thrown = false;
        try {
            broken.submit(new ThrowingPlayer(), external);
        }
        catch (IllegalStateException expected) {
            thrown = expected.getMessage().contains("IllegalStateException");
        }
        check(broken.available() && thrown, "a failing surface method is reported with its exception type");

        PlayerDisplayAccess noMethod = new PlayerDisplayAccess(NoMethodPlayer.class, Surface.class);
        check(!noMethod.available() && noMethod.unavailableReason().contains("NoSuchMethodException"),
            "a player without the surface method is unavailable: " + noMethod.unavailableReason());
        PlayerDisplayAccess noField = new PlayerDisplayAccess(NoFieldPlayer.class, Surface.class);
        check(!noField.available() && noField.unavailableReason().contains("NoSuchFieldException"),
            "a player without the override field is unavailable: " + noField.unavailableReason());
        check(!new PlayerDisplayAccess(VoidPlayer.class, Surface.class).available(),
            "a surface method without a boolean result is unavailable");
        check(!new PlayerDisplayAccess(IntFieldPlayer.class, Surface.class).available(),
            "an override field of another type is unavailable");
        check(!new PlayerDisplayAccess(StaticFieldPlayer.class, Surface.class).available(),
            "a static override field is unavailable");
        check(!new PlayerDisplayAccess(Player.class, Object.class).available(),
            "a surface method of another parameter type is unavailable");
        check(!new PlayerDisplayAccess(null, Surface.class).available(), "a missing player class is unavailable");
        check(noMethod.commit(new NoMethodPlayer(), new Root(new Player())) != null,
            "an unavailable adapter never reports a commit");
        thrown = false;
        try {
            noMethod.submit(new NoMethodPlayer(), external);
        }
        catch (IllegalStateException expected) {
            thrown = true;
        }
        check(thrown, "an unavailable adapter never submits");
        System.out.println("PASS: " + checks + " player display access checks");
    }
}
