package net.majdata.majdataplay.androidcontroller;

import java.util.ArrayList;
import java.util.Collections;
import java.util.List;
import java.util.Locale;

/** A plain snapshot of one USB interface, its endpoints and, for HID interfaces, its report layout. */
final class InterfaceDescriptor {
    /** The USB HID interface class. */
    static final int CLASS_HID = 3;
    /** The USB communications (CDC) interface class. */
    static final int CLASS_CDC = 2;
    /** The CDC abstract control model subclass. */
    static final int SUBCLASS_ACM = 2;
    /** The USB CDC data interface class. */
    static final int CLASS_CDC_DATA = 10;

    /** The interface number. */
    final int id;
    /** The alternate setting. */
    final int alternateSetting;
    /** The interface class. */
    final int interfaceClass;
    /** The interface subclass. */
    final int interfaceSubclass;
    /** The interface protocol. */
    final int interfaceProtocol;
    /** The interface string, or null while it cannot be read. */
    final String name;
    /** The data interface named by a CDC union functional descriptor, or -1. */
    final int cdcDataInterface;
    /** The parsed HID report layout, or null when unavailable or not a HID interface. */
    final HidReportInfo hidReports;
    /** The endpoints. */
    final List<EndpointDescriptor> endpoints;

    /**
     * Creates an interface descriptor.
     *
     * @param id The interface number.
     * @param alternateSetting The alternate setting.
     * @param interfaceClass The interface class.
     * @param interfaceSubclass The interface subclass.
     * @param interfaceProtocol The interface protocol.
     * @param name The interface string, or null.
     * @param cdcDataInterface The CDC union data interface, or -1.
     * @param hidReports The HID report layout, or null.
     * @param endpoints The endpoints.
     */
    InterfaceDescriptor(int id, int alternateSetting, int interfaceClass, int interfaceSubclass, int interfaceProtocol,
                        String name, int cdcDataInterface, HidReportInfo hidReports, List<EndpointDescriptor> endpoints) {
        this.id = id;
        this.alternateSetting = alternateSetting;
        this.interfaceClass = interfaceClass;
        this.interfaceSubclass = interfaceSubclass;
        this.interfaceProtocol = interfaceProtocol;
        this.name = name;
        this.cdcDataInterface = cdcDataInterface;
        this.hidReports = hidReports;
        this.endpoints = Collections.unmodifiableList(new ArrayList<>(endpoints));
    }

    /**
     * Returns whether this is a HID interface with alternate setting zero.
     *
     * @return True for an active HID interface.
     */
    boolean isHid() {
        return alternateSetting == 0 && interfaceClass == CLASS_HID;
    }

    /**
     * Returns whether this is a CDC ACM control interface with alternate setting zero.
     *
     * @return True for an active CDC ACM control interface.
     */
    boolean isCdcControl() {
        return alternateSetting == 0 && interfaceClass == CLASS_CDC && interfaceSubclass == SUBCLASS_ACM;
    }

    /**
     * Returns the interface string trimmed and lowercased with {@link Locale#ROOT}.
     *
     * @return The normalized name, or an empty string while it is unknown.
     */
    String normalizedName() {
        return name == null ? "" : name.trim().toLowerCase(Locale.ROOT);
    }

    /**
     * Returns the first endpoint of a transfer type and direction.
     *
     * @param type The transfer type, such as {@link EndpointDescriptor#TYPE_INTERRUPT}.
     * @param in True for an IN endpoint.
     * @return The endpoint, or null.
     */
    EndpointDescriptor endpoint(int type, boolean in) {
        for (EndpointDescriptor endpoint : endpoints) {
            if (endpoint.type == type && endpoint.in == in) {
                return endpoint;
            }
        }
        return null;
    }
}
