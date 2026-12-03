package net.majdata.majdataplay.androidcontroller;

/**
 * Checks the final drain of an ended binding: the HID, stream and key records it accepted before a detach, a failure or
 * a stop reach Unity once more under its own generation, flagged {@link UsbBatch#FLAG_UNBOUND} so Unity releases what
 * they leave held; the batch after it names no binding, or the replacement generation with that generation's own reset
 * and neutral gate; and a pause, an empty queue or a second ended binding deliver nothing stale.
 */
public final class UsbBatchUnbindTest {
    /** A ring report holding A1. */
    private static final byte[] A1_DOWN = {0, 1, 0, 0, 0, 0, 0, 0};
    /** A ring report holding nothing. */
    private static final byte[] NEUTRAL = {0, 0, 0, 0, 0, 0, 0, 0};

    private static int checks;

    private static void check(boolean ok, String message) {
        checks++;
        if (!ok) {
            throw new AssertionError(message + " (#" + checks + ")");
        }
    }

    private static UsbBatchTestSupport.Batch drain(UsbBatchQueue queue, long cutoff) {
        return UsbBatchTestSupport.decode(queue.drain(cutoff, 9));
    }

    private static boolean has(UsbBatchTestSupport.Batch batch, int flag) {
        return (batch.flags & flag) != 0;
    }

    public static void main(String[] args) {
        tapBeforeUnplug();
        heldBeforeUnplug();
        replacementKeepsItsGate();
        streamsAndKeys();
        nothingQueued();
        pauseDropsFinalRecords();
        secondUnbindWhileFinalPending();
        System.out.println("PASS: " + checks + " USB unbind final-drain checks");
    }

    /** Codex's check: a complete A1 tap queued, then unbind() before Unity polls; the next poll still drains it. */
    private static void tapBeforeUnplug() {
        UsbBatchQueue queue = new UsbBatchQueue();
        queue.bind(5, 11, 3);
        queue.status(ControllerStatus.CONNECTED);
        drain(queue, 100);
        queue.hidReport(5, 0, 7, 110, A1_DOWN, A1_DOWN.length);
        queue.hidReport(5, 0, 7, 111, NEUTRAL, NEUTRAL.length);
        queue.unbind();
        queue.status(ControllerStatus.DISCONNECTED);
        queue.catalogue(4);

        UsbBatchTestSupport.Batch batch = drain(queue, 120);
        check(batch.records.size() == 2, "the next poll still drains the press and the release");
        check(batch.records.get(0).kind == UsbBatch.KIND_HID_REPORT && batch.records.get(0).payload[1] == 1
                && batch.records.get(1).payload[1] == 0
                && batch.records.get(0).sequence < batch.records.get(1).sequence, "press before release, in order");
        check(batch.records.get(0).handle == 7 && batch.records.get(0).capture == 110, "records keep handle and time");
        check(batch.binding == 5 && batch.attachment == 11 && batch.plan == 3,
                "the final batch names the ended binding, so its driver applies it");
        check(has(batch, UsbBatch.FLAG_UNBOUND) && has(batch, UsbBatch.FLAG_INPUT_OPEN),
                "Unity releases what the final records leave held");
        check(!has(batch, UsbBatch.FLAG_RESET), "nothing is released before the final records apply");
        check(batch.revision == 0, "the final batch selects nothing");
        check(batch.cutoff == 120 && batch.dashboard == 9 && batch.status == ControllerStatus.DISCONNECTED,
                "the final batch carries the poll's cutoff, dashboard and status");

        batch = drain(queue, 130);
        check(batch.records.isEmpty() && batch.binding == 0 && batch.plan == 0 && batch.attachment == 0,
                "the batch after the final one names no binding");
        check(has(batch, UsbBatch.FLAG_RESET) && !has(batch, UsbBatch.FLAG_UNBOUND) && batch.revision == 4,
                "it releases the held state and selects from the latest catalogue");
        queue.hidReport(5, 0, 7, 131, A1_DOWN, A1_DOWN.length);
        check(drain(queue, 140).records.isEmpty(), "the ended binding accepts nothing more");
    }

    /** A press still held at the unplug: the final batch delivers it, flagged for its release. */
    private static void heldBeforeUnplug() {
        UsbBatchQueue queue = new UsbBatchQueue();
        queue.bind(5, 11);
        drain(queue, 100);
        queue.hidReport(5, 0, 7, 110, A1_DOWN, A1_DOWN.length);
        queue.unbind();
        UsbBatchTestSupport.Batch batch = drain(queue, 120);
        check(batch.records.size() == 1 && batch.records.get(0).payload[1] == 1 && has(batch, UsbBatch.FLAG_UNBOUND),
                "a press held at the unplug is delivered and then released");
        check(has(drain(queue, 130), UsbBatch.FLAG_RESET), "the next batch resets");
    }

    /**
     * A physical reattachment that binds before Unity polls: the ended binding's records come first and alone, then the
     * replacement generation with its reset and neutral gate and only its own records.
     */
    private static void replacementKeepsItsGate() {
        UsbBatchQueue queue = new UsbBatchQueue();
        queue.bind(5, 11, 3);
        drain(queue, 100);
        queue.hidReport(5, 0, 7, 110, A1_DOWN, A1_DOWN.length);
        queue.hidReport(5, 0, 7, 111, NEUTRAL, NEUTRAL.length);
        queue.unbind();
        queue.bind(6, 12, 4);
        queue.lifecycle(6, UsbBatch.KIND_OPENED, 0, 8, 112);
        queue.hidReport(6, 0, 8, 113, A1_DOWN, A1_DOWN.length);
        queue.hidReport(5, 0, 7, 114, NEUTRAL, NEUTRAL.length);

        UsbBatchTestSupport.Batch batch = drain(queue, 120);
        check(batch.binding == 5 && batch.plan == 3 && batch.records.size() == 2 && has(batch, UsbBatch.FLAG_UNBOUND),
                "the ended binding's final batch comes first, with only its records");
        check(!has(batch, UsbBatch.FLAG_AWAIT_NEUTRAL), "the replacement's neutral gate does not leak into it");

        batch = drain(queue, 130);
        check(batch.binding == 6 && batch.attachment == 12 && batch.plan == 4, "then the replacement generation");
        check(batch.flags == (UsbBatch.FLAG_RESET | UsbBatch.FLAG_AWAIT_NEUTRAL | UsbBatch.FLAG_INPUT_OPEN),
                "the replacement keeps its reset and neutral gate");
        check(batch.records.size() == 2 && batch.records.get(0).kind == UsbBatch.KIND_OPENED
                && batch.records.get(1).handle == 8, "with only its own records");

        // A focus return awaits neutral before the unplug: both the final batch and the replacement keep that gate.
        queue = new UsbBatchQueue();
        queue.bind(5, 11);
        drain(queue, 100);
        queue.foreground(false);
        queue.foreground(true);
        queue.hidReport(5, 0, 7, 110, A1_DOWN, A1_DOWN.length);
        queue.unbind();
        queue.bind(6, 11);
        batch = drain(queue, 120);
        check(batch.binding == 5 && has(batch, UsbBatch.FLAG_AWAIT_NEUTRAL) && has(batch, UsbBatch.FLAG_UNBOUND),
                "the final batch keeps the focus return's neutral gate for its own records");
        batch = drain(queue, 130);
        check(batch.binding == 6 && has(batch, UsbBatch.FLAG_RESET) && has(batch, UsbBatch.FLAG_AWAIT_NEUTRAL),
                "the replacement still awaits the neutral report the focus return asked for");
    }

    /** Stream chunks, owned keys and a pending gap of the ended binding stay in arrival order. */
    private static void streamsAndKeys() {
        UsbBatchQueue queue = new UsbBatchQueue(4, 16);
        queue.bind(5, 11);
        drain(queue, 100);
        byte[] reader = {9, 9, 0x28, 1, 0x29};
        queue.stream(5, 1, 3, 101, reader, 2, 3);
        queue.key(4, true, 102);
        queue.key(4, false, 103);
        queue.stream(5, 2, 4, 104, new byte[20], 0, 20);
        queue.unbind();
        UsbBatchTestSupport.Batch batch = drain(queue, 110);
        check(batch.binding == 5 && batch.records.size() == 4 && has(batch, UsbBatch.FLAG_UNBOUND),
                "stream, keys and the gap of the ended binding are drained once more");
        check(batch.records.get(0).kind == UsbBatch.KIND_STREAM_DATA && batch.records.get(0).payload.length == 3
                && batch.records.get(1).kind == UsbBatch.KIND_KEY_EVENT && batch.records.get(1).payload[1] == 1
                && batch.records.get(2).kind == UsbBatch.KIND_KEY_EVENT && batch.records.get(2).payload[1] == 0
                && batch.records.get(3).kind == UsbBatch.KIND_GAP && batch.records.get(3).slot == 2,
                "in arrival order");
        check(has(batch, UsbBatch.FLAG_RECORDS_DROPPED), "the ended binding's loss is flagged with its gap");
        batch = drain(queue, 120);
        check(batch.binding == 0 && batch.records.isEmpty() && !has(batch, UsbBatch.FLAG_RECORDS_DROPPED),
                "the next batch has no stale loss");
        // The keys of the ended binding are released: a new binding's key mask starts empty.
        queue.bind(6, 11);
        for (int i = 0; i <= UsbBatchQueue.KEY_CAPACITY; i++) {
            queue.key(1, i % 2 == 0, 130);
        }
        UsbBatchTestSupport.Record state = drain(queue, 140).records.get(0);
        check(state.kind == UsbBatch.KIND_KEY_STATE && UsbBatch.getInt(state.payload, 0) == (1 << 1),
                "the key state of the next binding holds none of the ended binding's keys");
    }

    /** Without queued input an unbind is released at once, as before. */
    private static void nothingQueued() {
        UsbBatchQueue queue = new UsbBatchQueue();
        queue.bind(5, 11);
        queue.lifecycle(5, UsbBatch.KIND_OPENED, 0, 7, 100);
        queue.unbind();
        UsbBatchTestSupport.Batch batch = drain(queue, 110);
        check(batch.binding == 0 && batch.records.isEmpty() && has(batch, UsbBatch.FLAG_RESET)
                && !has(batch, UsbBatch.FLAG_UNBOUND), "an unbind without queued input has no final batch");
    }

    /** Leaving the foreground drops the final records with every other queued input. */
    private static void pauseDropsFinalRecords() {
        UsbBatchQueue queue = new UsbBatchQueue();
        queue.bind(5, 11);
        drain(queue, 100);
        queue.hidReport(5, 0, 7, 110, A1_DOWN, A1_DOWN.length);
        queue.unbind();
        queue.foreground(false);
        UsbBatchTestSupport.Batch batch = drain(queue, 120);
        check(batch.binding == 0 && batch.records.isEmpty() && !has(batch, UsbBatch.FLAG_UNBOUND)
                && !has(batch, UsbBatch.FLAG_INPUT_OPEN), "a pause drops the final records");
        queue.foreground(true);
        queue.bind(6, 11);
        queue.hidReport(6, 0, 8, 130, A1_DOWN, A1_DOWN.length);
        queue.unbind();
        queue.foreground(false);
        queue.foreground(true);
        check(drain(queue, 140).binding == 0, "nothing of the ended binding survives a focus loss");
    }

    /** While a final batch is undrained, a later binding that ends drops its own records. */
    private static void secondUnbindWhileFinalPending() {
        UsbBatchQueue queue = new UsbBatchQueue();
        queue.bind(5, 11);
        drain(queue, 100);
        queue.hidReport(5, 0, 7, 110, A1_DOWN, A1_DOWN.length);
        queue.unbind();
        queue.bind(6, 11);
        queue.hidReport(6, 0, 8, 111, NEUTRAL, NEUTRAL.length);
        queue.unbind();
        UsbBatchTestSupport.Batch batch = drain(queue, 120);
        check(batch.binding == 5 && batch.records.size() == 1 && batch.records.get(0).handle == 7,
                "the first ended binding keeps its final batch");
        batch = drain(queue, 130);
        check(batch.binding == 0 && batch.records.isEmpty() && has(batch, UsbBatch.FLAG_RESET),
                "the second one is released without stale records");
    }
}
