package net.majdata.majdataplay.androidcontroller;

import java.util.Collection;
import java.util.HashMap;
import java.util.Iterator;
import java.util.List;
import java.util.Map;
import java.util.concurrent.atomic.AtomicLong;

/**
 * The descriptor catalogue Unity selects a controller from. Every attached device receives a process-unique
 * attachment token that a reattached device never shares, and each enumeration publishes an immutable JSON snapshot
 * under a new revision; {@code usbDescriptors(revision)} returns it while it is the latest and null once superseded.
 * Revisions are process-wide and only grow, so the catalogue of a recreated Activity's host never repeats a revision
 * Unity already selected from. No Android dependency.
 */
final class UsbCatalogue {
    /** The source of attachment tokens; process-wide, so a replacement host never reuses one. */
    private static final AtomicLong NEXT_ATTACHMENT = new AtomicLong();
    /** The source of catalogue revisions; process-wide, so a replacement host never restarts at revision 1. */
    private static final AtomicLong NEXT_REVISION = new AtomicLong();

    /** The attachment token by device path, for the devices of the latest enumeration. */
    private final Map<String, Long> attachments = new HashMap<>();
    /** The latest revision of this catalogue, or zero before its first publication. */
    private long revision;
    /** The snapshot of {@link #revision}, or null before the first publication. */
    private String snapshot;

    /**
     * Returns the attachment token of an attached device, assigning a new one at its first sighting.
     *
     * @param path The device path.
     * @return The token; never zero.
     */
    synchronized long attachment(String path) {
        Long token = attachments.get(path);
        if (token == null) {
            token = NEXT_ATTACHMENT.incrementAndGet();
            attachments.put(path, token);
        }
        return token;
    }

    /**
     * Returns the device path of an attachment token.
     *
     * @param attachment The token.
     * @return The path, or null when the device is no longer attached.
     */
    synchronized String path(long attachment) {
        for (Map.Entry<String, Long> entry : attachments.entrySet()) {
            if (entry.getValue() == attachment) {
                return entry.getKey();
            }
        }
        return null;
    }

    /**
     * Forgets the tokens of devices no longer attached, so a reattached device receives a new token.
     *
     * @param attached The paths still attached.
     */
    synchronized void retain(Collection<String> attached) {
        Iterator<String> paths = attachments.keySet().iterator();
        while (paths.hasNext()) {
            if (!attached.contains(paths.next())) {
                paths.remove();
            }
        }
    }

    /**
     * Publishes a snapshot under a new process-wide revision.
     *
     * @param devices The candidate devices.
     * @param denied The device paths the user denied during their attachment.
     * @param pendingPermission The path of the outstanding permission request, or null.
     * @return The new revision.
     */
    synchronized long publish(List<UsbDeviceDescriptor> devices, Collection<String> denied, String pendingPermission) {
        revision = NEXT_REVISION.incrementAndGet();
        Long pending = pendingPermission == null ? null : attachments.get(pendingPermission);
        snapshot = write(revision, devices, attachments, denied, pending == null ? 0 : pending);
        return revision;
    }

    /**
     * Returns the latest revision.
     *
     * @return The revision; zero before the first publication.
     */
    synchronized long revision() {
        return revision;
    }

    /**
     * Returns the snapshot of a revision.
     *
     * @param requested The revision Unity saw in a batch.
     * @return The snapshot JSON, or null when the revision is not the latest.
     */
    synchronized String snapshot(long requested) {
        return requested == revision ? snapshot : null;
    }

    /**
     * Writes a snapshot in the format of the C# {@code AndroidUsbDescriptorSnapshot}.
     *
     * @param revision The revision.
     * @param devices The candidate devices.
     * @param attachments The attachment token by device path.
     * @param denied The denied device paths.
     * @param pendingPermission The attachment token of the outstanding permission request, or zero.
     * @return The JSON.
     */
    static String write(long revision, List<UsbDeviceDescriptor> devices, Map<String, Long> attachments,
                        Collection<String> denied, long pendingPermission) {
        StringBuilder out = new StringBuilder(256 + devices.size() * 512);
        out.append("{\"revision\":").append(revision).append(",\"pendingPermission\":").append(pendingPermission)
                .append(",\"devices\":[");
        for (int d = 0; d < devices.size(); d++) {
            UsbDeviceDescriptor device = devices.get(d);
            Long attachment = attachments.get(device.deviceName);
            if (d > 0) {
                out.append(',');
            }
            out.append("{\"attachment\":").append(attachment == null ? 0 : attachment).append(",\"path\":");
            UsbJson.quote(out, device.deviceName);
            out.append(",\"vendorId\":").append(device.vendorId).append(",\"productId\":").append(device.productId)
                    .append(",\"manufacturer\":");
            UsbJson.quote(out, device.manufacturer);
            out.append(",\"product\":");
            UsbJson.quote(out, device.product);
            out.append(",\"permitted\":").append(device.permitted).append(",\"denied\":")
                    .append(denied.contains(device.deviceName)).append(",\"interfaces\":[");
            for (int i = 0; i < device.interfaces.size(); i++) {
                if (i > 0) {
                    out.append(',');
                }
                writeInterface(out, device.interfaces.get(i));
            }
            out.append("]}");
        }
        out.append("]}");
        return out.toString();
    }

    /**
     * Writes one interface.
     *
     * @param out The output.
     * @param descriptor The interface.
     */
    private static void writeInterface(StringBuilder out, InterfaceDescriptor descriptor) {
        out.append("{\"id\":").append(descriptor.id).append(",\"alternate\":").append(descriptor.alternateSetting)
                .append(",\"class\":").append(descriptor.interfaceClass).append(",\"subclass\":")
                .append(descriptor.interfaceSubclass).append(",\"protocol\":").append(descriptor.interfaceProtocol)
                .append(",\"name\":");
        UsbJson.quote(out, descriptor.name);
        out.append(",\"cdcData\":").append(descriptor.cdcDataInterface).append(",\"hid\":");
        HidReportInfo reports = descriptor.hidReports;
        if (reports == null) {
            out.append("null");
        }
        else {
            out.append("{\"numbered\":").append(reports.numbered).append(",\"input\":");
            writeReports(out, reports.inputSizes);
            out.append(",\"output\":");
            writeReports(out, reports.outputSizes);
            out.append('}');
        }
        out.append(",\"endpoints\":[");
        for (int e = 0; e < descriptor.endpoints.size(); e++) {
            EndpointDescriptor endpoint = descriptor.endpoints.get(e);
            if (e > 0) {
                out.append(',');
            }
            out.append("{\"address\":").append(endpoint.address).append(",\"type\":").append(endpoint.type)
                    .append(",\"maxPacket\":").append(endpoint.maxPacketSize).append('}');
        }
        out.append("]}");
    }

    /**
     * Writes report payload sizes by report ID.
     *
     * @param out The output.
     * @param sizes The payload sizes in ascending ID order.
     */
    private static void writeReports(StringBuilder out, Map<Integer, Integer> sizes) {
        out.append('[');
        boolean first = true;
        for (Map.Entry<Integer, Integer> entry : sizes.entrySet()) {
            if (!first) {
                out.append(',');
            }
            first = false;
            out.append("{\"id\":").append(entry.getKey()).append(",\"size\":").append(entry.getValue()).append('}');
        }
        out.append(']');
    }
}
