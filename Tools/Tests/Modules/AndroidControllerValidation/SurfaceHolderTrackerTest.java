package net.majdata.majdataplay;

import java.util.ArrayList;
import java.util.HashSet;
import java.util.List;
import java.util.Set;

/** Checks how the refresh-rate request follows a replaced SurfaceView and drops its listeners on destruction. */
public final class SurfaceHolderTrackerTest {
    private static int checks;
    private static void check(boolean ok, String message) { checks++; if (!ok) throw new AssertionError(message + " (#" + checks + ")"); }

    /** A substitute view system: one attached holder at a time, its callbacks, the layout watcher and frame-rate hints. */
    private static final class Window implements SurfaceHolderTracker.Surfaces<String> {
        String attached;
        final Set<String> validSurfaces = new HashSet<>();
        final Set<String> callbacks = new HashSet<>();
        final List<String> hints = new ArrayList<>();
        boolean watching;
        int watcherChanges;

        @Override public String find() { return attached; }
        @Override public void addCallback(String holder) { check(callbacks.add(holder), "callback added twice to " + holder); }
        @Override public void removeCallback(String holder) { check(callbacks.remove(holder), "callback removed twice from " + holder); }
        @Override public void watchLayouts(boolean watch) { check(watching != watch, "watcher toggled redundantly"); watching = watch; watcherChanges++; }
        @Override public boolean valid(String holder) { return validSurfaces.contains(holder); }
        @Override public void apply(String holder) { hints.add(holder); }
    }

    public static void main(String[] args) {
        // (a) The view is present at request time and replaced afterwards.
        Window w = new Window();
        SurfaceHolderTracker<String> t = new SurfaceHolderTracker<>(w);
        w.attached = "old"; w.validSurfaces.add("old");
        t.request();
        check(w.callbacks.equals(Set.of("old")) && w.hints.equals(List.of("old")) && !w.watching, "binds the present view");
        // Unity replaces the view: the old one leaves the window (its surface is destroyed), then the new one attaches.
        w.validSurfaces.remove("old"); w.attached = null;
        t.surfaceDestroyed();
        check(w.watching, "a destroyed surface starts watching layouts");
        t.layout();
        check(w.callbacks.isEmpty() && t.holder() == null, "the removed view's holder loses its callback");
        w.attached = "new"; w.validSurfaces.add("new");
        t.layout();
        check(w.callbacks.equals(Set.of("new")) && t.holder().equals("new"), "the replacement holder gains the callback");
        check(w.hints.equals(List.of("old", "new")), "and receives the frame-rate hint at once");
        check(!w.watching, "watching stops once the replacement has a surface");
        t.layout();
        check(w.hints.size() == 2, "layouts without watching do nothing");

        // Replacement without an intermediate pass where no view is attached.
        w.validSurfaces.remove("new"); t.surfaceDestroyed();
        w.attached = "third"; w.validSurfaces.add("third");
        t.layout();
        check(w.callbacks.equals(Set.of("third")) && w.hints.get(w.hints.size() - 1).equals("third") && !w.watching,
                "a direct swap also moves the callback and the hint");

        // The same view only loses its surface while backgrounded: no rebinding, its own callback reapplies.
        w.validSurfaces.remove("third"); t.surfaceDestroyed();
        t.layout();
        check(w.callbacks.equals(Set.of("third")) && w.watching, "the same view keeps its callback while waiting");
        w.validSurfaces.add("third"); int before = w.hints.size();
        t.surfaceAvailable();
        check(w.hints.size() == before + 1 && !w.watching, "its returning surface gets the hint and ends watching");

        // A request while the bound view has no surface keeps watching for a replacement.
        w.validSurfaces.remove("third");
        t.request();
        check(w.watching && w.callbacks.equals(Set.of("third")), "an invalid surface may still be replaced");

        // Destroying the Activity drops the holder callback and the layout watcher.
        t.release();
        check(w.callbacks.isEmpty() && !w.watching, "release detaches every listener");
        w.attached = "late"; w.validSurfaces.add("late"); before = w.hints.size();
        t.layout(); t.request(); t.surfaceAvailable(); t.surfaceDestroyed();
        check(w.callbacks.isEmpty() && !w.watching && w.hints.size() == before, "a released tracker never binds again");

        // (b) No view at request time; the Activity is destroyed while waiting.
        Window empty = new Window();
        SurfaceHolderTracker<String> waiting = new SurfaceHolderTracker<>(empty);
        waiting.request();
        check(empty.watching && empty.callbacks.isEmpty() && empty.hints.isEmpty(), "waits for the view to attach");
        waiting.release();
        check(!empty.watching && empty.watcherChanges == 2, "the layout watcher is removed cleanly");

        // Late attach: the first view to appear is bound and receives the hint.
        Window late = new Window();
        SurfaceHolderTracker<String> cold = new SurfaceHolderTracker<>(late);
        cold.request(); late.attached = "game"; late.validSurfaces.add("game"); cold.layout();
        check(late.callbacks.equals(Set.of("game")) && late.hints.equals(List.of("game")) && !late.watching, "cold bind");
        System.out.println("SurfaceHolderTracker: " + checks + " checks passed");
    }
}
