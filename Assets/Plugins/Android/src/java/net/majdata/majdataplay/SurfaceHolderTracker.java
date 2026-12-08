package net.majdata.majdataplay;

/**
 * Follows the holder of the game's attached {@code SurfaceView} for {@link SurfaceRefreshRate}. No Android
 * dependencies, so the binding rules can be tested without a device. All methods run on the UI thread.
 *
 * <p>Unity can replace its {@code SurfaceView}, for example when its output returns from an external display. A
 * view leaving the window always destroys its surface, so a destroyed surface starts watching layouts for the
 * attached view: a replacement moves the callback to its holder and receives the frame-rate request at once, while
 * the same view simply waits for its next surface.
 *
 * @param <H> The surface holder type.
 */
final class SurfaceHolderTracker<H>
{
    /** The view-system operations the tracker needs. */
    interface Surfaces<H>
    {
        /** Returns the holder of the attached SurfaceView, or null while none is attached. */
        H find();

        /** Registers the tracker's surface callback on a holder. */
        void addCallback(H holder);

        /** Removes the tracker's surface callback from a holder. */
        void removeCallback(H holder);

        /** Starts or stops observing layout passes; repeated calls with the same value do nothing. */
        void watchLayouts(boolean watch);

        /** Returns whether the holder's surface is valid. */
        boolean valid(H holder);

        /** Applies the frame-rate request to the holder's surface. */
        void apply(H holder);
    }

    private final Surfaces<H> surfaces;
    private H holder;
    private boolean watching;
    private boolean released;

    SurfaceHolderTracker(Surfaces<H> surfaces)
    {
        this.surfaces = surfaces;
    }

    /** Returns the holder currently bound, or null. */
    H holder()
    {
        return holder;
    }

    /** Returns whether layout passes are being observed. */
    boolean watching()
    {
        return watching;
    }

    /** Binds the attached view's holder and applies a new request to it, or waits for a view to attach. */
    void request()
    {
        if (released)
        {
            return;
        }
        follow();
        apply();
    }

    /** Handles a layout pass while waiting for a view to attach or for a destroyed surface to return. */
    void layout()
    {
        if (released || !watching)
        {
            return;
        }
        H before = holder;
        follow();
        if (holder != before)
        {
            // A replacement view: its surface receives the current request at once.
            apply();
        }
    }

    /** Applies the request to a new or changed surface of the bound holder. */
    void surfaceAvailable()
    {
        if (released)
        {
            return;
        }
        if (holder != null && surfaces.valid(holder))
        {
            // The bound view has its surface back; it is no longer being replaced.
            watch(false);
        }
        apply();
    }

    /**
     * Handles a destroyed surface of the bound holder. The view may be leaving the window for good, so layouts are
     * watched until either its surface returns or a replacement view attaches.
     */
    void surfaceDestroyed()
    {
        if (!released)
        {
            watch(true);
        }
    }

    /** Detaches every callback and watcher, for example when the Activity is destroyed or replaced. */
    void release()
    {
        released = true;
        watch(false);
        unbind();
    }

    /**
     * Binds the attached view's holder. Without an attached view the stale holder is dropped; until the attached view
     * has a valid surface it may still be replaced, so layouts stay watched.
     */
    private void follow()
    {
        H attached = surfaces.find();
        if (attached == null)
        {
            unbind();
            watch(true);
            return;
        }
        bind(attached);
        watch(!surfaces.valid(attached));
    }

    private void bind(H attached)
    {
        if (attached == holder)
        {
            return;
        }
        unbind();
        holder = attached;
        surfaces.addCallback(holder);
    }

    private void unbind()
    {
        if (holder != null)
        {
            surfaces.removeCallback(holder);
            holder = null;
        }
    }

    private void watch(boolean value)
    {
        if (watching != value)
        {
            watching = value;
            surfaces.watchLayouts(value);
        }
    }

    private void apply()
    {
        if (holder != null && surfaces.valid(holder))
        {
            surfaces.apply(holder);
        }
    }
}
