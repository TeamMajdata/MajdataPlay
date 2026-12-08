package net.majdata.majdataplay.androidcontroller;

/** Checks the in-memory dashboard layout and draft document that Unity persists instead of Android preferences. */
public final class DashboardLayoutStoreTest {
    /** The number of checks run. */
    private static int checks;

    /**
     * Counts one check and fails when its condition is false.
     *
     * @param value The checked condition.
     * @param label The check description.
     */
    private static void check(boolean value, String label) {
        checks++;
        if (!value) {
            throw new AssertionError(label);
        }
    }

    /**
     * Runs the checks.
     *
     * @param args Unused.
     */
    public static void main(String[] args) {
        DashboardLayoutStore store = new DashboardLayoutStore();
        check(store.layout().isEmpty() && store.draft() == null, "A new store shows the default layout");
        check(store.takeChange() == null, "A new store has nothing to persist");

        String saved = DashboardLayout.defaults().encode();
        store.load(DashboardLayoutStore.document(saved, null));
        check(saved.equals(store.layout()) && store.draft() == null, "A saved document loads its layout");
        check(store.takeChange() == null, "Loading never asks Unity to persist");
        check(DashboardLayout.parse(store.layout()).items().size() == DashboardLayout.defaults().items().size(),
            "The loaded layout round-trips through DashboardLayout");

        DashboardLayout edited = DashboardLayout.parse(saved).copy();
        edited.add(DashboardLayout.CLOCK);
        store.setDraft(edited.encode());
        String draftDocument = store.takeChange();
        check(draftDocument != null && draftDocument.contains("\"draft\""), "A draft change is persisted for recovery");
        store.setDraft(edited.encode());
        check(store.takeChange() == null, "An unchanged draft is not persisted again");

        DashboardLayoutStore recovered = new DashboardLayoutStore();
        recovered.load(draftDocument);
        check(edited.encode().equals(recovered.draft()) && saved.equals(recovered.layout()), "A persisted draft is recovered");

        store.save(edited.encode());
        String savedDocument = store.takeChange();
        check(store.draft() == null && edited.encode().equals(store.layout()), "Save replaces the layout and ends the draft");
        check(savedDocument != null && savedDocument.contains("\"draft\":null"), "The saved document has no draft");
        check(store.takeChange() == null, "A change is taken once");

        store.setDraft(null);
        check(store.takeChange() == null, "Clearing an absent draft persists nothing");

        for (String invalid : new String[]{null, "", "garbage", "{\"version\":2,\"layout\":\"x\"}", "{\"layout\":\"x\"}"}) {
            store.load(invalid);
            check(store.layout().isEmpty() && store.draft() == null, "An invalid document loads the default layout: " + invalid);
        }
        System.out.println("PASS: " + checks + " dashboard layout store checks");
    }
}
