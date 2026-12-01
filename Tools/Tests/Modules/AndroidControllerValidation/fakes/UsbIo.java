package net.majdata.majdataplay.androidcontroller;
import java.io.IOException;
import java.util.function.Consumer;

/** JVM-only fake of the USB transports for logic tests. This file is never compiled into the Android app. */
public final class UsbIo {
    public interface Bytes {void accept(byte[] data,int length);}
    public interface Failure {void accept(String message);}
    public static final class Port {
        public Port(){}
        public Port(android.hardware.usb.UsbDevice device,int id,boolean hid,String name){}
    }
    public static final class Hid {
        public volatile int rgb=-1, writes;
        public volatile boolean fail, closed;
        public Hid(){}
        public Hid(android.hardware.usb.UsbManager manager,Port port,Bytes listener,Failure failure){}
        public Hid(android.hardware.usb.UsbManager manager,Port port,boolean prependReportId,Bytes listener,Failure failure){}
        public void writeCeiling(int rgb) throws IOException {
            if (fail || closed) throw new IOException("output unavailable");
            this.rgb=rgb; writes++;
        }
        /** Every write attempt, including failed ones. */
        public final java.util.concurrent.atomic.AtomicInteger attempts=new java.util.concurrent.atomic.AtomicInteger();
        /** The last written report. */
        public volatile byte[] last;
        /** The number of output re-arm requests. */
        public volatile int resets;
        public void write(byte[] report,boolean numbered) throws IOException {
            attempts.incrementAndGet();
            if (fail || closed) throw new IOException("output unavailable");
            last=report.clone(); writes++;
        }
        public boolean resetOutput(){resets++;return !closed;}
        public void close(){closed=true;}
    }
    public static final class Cdc {
        public static volatile Consumer<Cdc> opened;
        public Cdc(){}
        public Cdc(android.hardware.usb.UsbManager manager,Port port,int baud){if(opened!=null)opened.accept(this);}
        public Consumer<byte[]> onWrite;public Bytes incoming;public Failure failure;public boolean closed;
        public void start(Bytes bytes,Failure fail){incoming=bytes;failure=fail;}
        public void write(byte[] bytes) throws IOException {if(closed)throw new IOException("closed");if(onWrite!=null)onWrite.accept(bytes);}
        public void receive(byte[] bytes){incoming.accept(bytes,bytes.length);}
        public void close(){closed=true;}
    }
}
