package net.majdata.majdataplay.androidcontroller;

/** A plain snapshot of one USB endpoint. */
final class EndpointDescriptor {
    /** The bulk transfer type. */
    static final int TYPE_BULK = 2;
    /** The interrupt transfer type. */
    static final int TYPE_INTERRUPT = 3;

    /** The endpoint address, including the direction bit. */
    final int address;
    /** The transfer type. */
    final int type;
    /** Whether this is an IN (device to host) endpoint. */
    final boolean in;
    /** The maximum packet size in bytes. */
    final int maxPacketSize;

    /**
     * Creates an endpoint descriptor.
     *
     * @param address The endpoint address.
     * @param type The transfer type.
     * @param in Whether this is an IN endpoint.
     * @param maxPacketSize The maximum packet size in bytes.
     */
    EndpointDescriptor(int address, int type, boolean in, int maxPacketSize) {
        this.address = address;
        this.type = type;
        this.in = in;
        this.maxPacketSize = maxPacketSize;
    }
}
