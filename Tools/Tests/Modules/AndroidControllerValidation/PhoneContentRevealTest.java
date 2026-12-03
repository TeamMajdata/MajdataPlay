package net.majdata.majdataplay.androidcontroller;

/**
 * Checks the removal of the Unity player's preserved phone picture: the package-private zero-argument method is
 * resolved once and invoked on exactly the owning player, and a player class without a usable method reports itself
 * unavailable instead of failing later.
 */
public final class PhoneContentRevealTest {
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

    /** A stand-in for the bundled Unity player: its cleanup is package-private, like Unity 6000.3.17f1's. */
    static class Player {
        /** The number of removals. */
        int hidden;

        /** Removes the preserved content. */
        @SuppressWarnings("unused")
        private void hidePreservedContent() {
            hidden++;
        }
    }

    /** A player whose cleanup fails. */
    static final class FailingPlayer extends Player {
        /** Fails like a broken player. */
        @SuppressWarnings("unused")
        private void hidePreservedContent() {
            throw new IllegalStateException("broken");
        }
    }

    /** A player class of a Unity version without the cleanup. */
    static final class FuturePlayer {
    }

    /** A player class whose method of that name has another signature. */
    static final class ChangedPlayer {
        /**
         * Returns a value instead of removing the content.
         *
         * @return Always true.
         */
        @SuppressWarnings("unused")
        private boolean hidePreservedContent() {
            return true;
        }
    }

    /** A player class whose method of that name is static. */
    static final class StaticPlayer {
        /** A static method of the same name. */
        @SuppressWarnings("unused")
        private static void hidePreservedContent() {
        }
    }

    /**
     * Runs the checks.
     *
     * @param args Ignored.
     */
    public static void main(String[] args) {
        PhoneContentReveal reveal = new PhoneContentReveal(Player.class);
        check(reveal.available() && reveal.unavailableReason() == null, "the package-private cleanup resolves");
        Player player = new Player();
        check(reveal.reveal(player) == null && player.hidden == 1, "the owning player's content is removed once");
        check(reveal.reveal(player) == null && player.hidden == 2, "a repeated removal is harmless");
        check(reveal.reveal(null) != null, "no player reveals nothing");
        check(reveal.reveal(new Object()) != null, "another object is never invoked");
        Player other = new Player();
        reveal.reveal(other);
        check(other.hidden == 1 && player.hidden == 2, "each call reaches only the player it names");

        PhoneContentReveal failing = new PhoneContentReveal(FailingPlayer.class);
        String failure = failing.reveal(new FailingPlayer());
        check(failing.available() && failure != null && failure.contains("IllegalStateException"),
            "a failing cleanup reports its exception type: " + failure);

        PhoneContentReveal future = new PhoneContentReveal(FuturePlayer.class);
        check(!future.available() && future.unavailableReason().contains("NoSuchMethodException"),
            "a player without the cleanup is unavailable: " + future.unavailableReason());
        check(future.reveal(new FuturePlayer()) != null, "an unavailable cleanup never reports success");
        check(!new PhoneContentReveal(ChangedPlayer.class).available(), "a changed signature is unavailable");
        check(!new PhoneContentReveal(StaticPlayer.class).available(), "a static method is unavailable");
        check(!new PhoneContentReveal(null).available(), "a missing player class is unavailable");
        System.out.println("PASS: " + checks + " phone content reveal checks");
    }
}
