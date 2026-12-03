package net.majdata.majdataplay.androidcontroller;

import java.util.LinkedHashMap;
import java.util.Map;

/**
 * Holds the saved dashboard layout and the editor's draft in memory. Unity persists them as one versioned document
 * under its persistent data directory: it loads the document through {@link #load(String)} and takes every change
 * through {@link #takeChange()}. No Android preference store is used. Thread-safe.
 */
final class DashboardLayoutStore {
    /** The document version written by this store. */
    static final int VERSION = 1;

    /** The saved layout encoding, or an empty string for the default layout. */
    private String layout = "";
    /** The draft encoding of an unfinished edit, or null. */
    private String draft;
    /** The changed document Unity has not taken yet, or null. */
    private String pending;

    /**
     * Loads a document Unity read from storage. A malformed document or another version loads the default layout.
     * Loading never marks a change.
     *
     * @param document The versioned document, or null for the default layout.
     */
    synchronized void load(String document) {
        layout = "";
        draft = null;
        Map<String, String> members = FlatJson.parse(document);
        if (members == null || !String.valueOf(VERSION).equals(members.get("version"))) {
            return;
        }
        String saved = members.get("layout");
        layout = saved == null ? "" : saved;
        draft = members.get("draft");
    }

    /**
     * Returns the saved layout encoding.
     *
     * @return The {@link DashboardLayout} encoding, or an empty string for the default layout.
     */
    synchronized String layout() {
        return layout;
    }

    /**
     * Returns the draft of an unfinished edit.
     *
     * @return The {@link DashboardLayout} encoding of the draft, or null without one.
     */
    synchronized String draft() {
        return draft;
    }

    /**
     * Saves a layout and ends any draft.
     *
     * @param encoded The {@link DashboardLayout} encoding to save.
     */
    synchronized void save(String encoded) {
        layout = encoded == null ? "" : encoded;
        draft = null;
        changed();
    }

    /**
     * Records or clears the draft of an unfinished edit.
     *
     * @param encoded The draft encoding, or null when editing finished.
     */
    synchronized void setDraft(String encoded) {
        if (encoded == null ? draft == null : encoded.equals(draft)) {
            return;
        }
        draft = encoded;
        changed();
    }

    /**
     * Takes the document changed since the previous call.
     *
     * @return The changed versioned document, or null when nothing changed.
     */
    synchronized String takeChange() {
        String result = pending;
        pending = null;
        return result;
    }

    /** Marks the current state as a document for Unity to persist. */
    private void changed() {
        pending = document(layout, draft);
    }

    /**
     * Writes a versioned document.
     *
     * @param layout The saved layout encoding.
     * @param draft The draft encoding, or null.
     * @return The document.
     */
    static String document(String layout, String draft) {
        Map<String, String> members = new LinkedHashMap<>();
        members.put("version", String.valueOf(VERSION));
        members.put("layout", layout);
        members.put("draft", draft);
        return FlatJson.write(members);
    }
}
