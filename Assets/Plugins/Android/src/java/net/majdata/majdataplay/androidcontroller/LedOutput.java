package net.majdata.majdataplay.androidcontroller;

import android.hardware.usb.UsbManager;
import android.os.SystemClock;
import java.io.IOException;
import java.nio.charset.StandardCharsets;
import java.util.concurrent.*;
import java.util.concurrent.atomic.AtomicInteger;

/** USB LED traffic never runs on the Unity, UI, or sensor-reader threads. */
final class LedOutput {
    private final UsbManager usb;
    private volatile int[] latestFrame = new int[9];
    private volatile long frameAt;
    private final ScheduledExecutorService io=Executors.newSingleThreadScheduledExecutor();
    private final AtomicInteger generation=new AtomicInteger();
    private volatile boolean running,destroyed,foreground=true;
    /** Whether the latest LED attempt failed; input keeps running meanwhile. */
    private volatile boolean failed;
    /** Whether the LED board answered the handshake and the frame pump runs. */
    private volatile boolean ready;
    private volatile long sent,events;
    private volatile int seen,nativeStatus;
    private volatile int brightness=100,rotation;
    private volatile boolean reverse,ring;
    // Owned exclusively by the LED worker.
    private LedChannel channel;
    private ScheduledFuture<?> pump,retry;
    private UsbIo.Port selectedPort;
    private int selectedAddress,failures;
    private int base;
    private int[] last;
    private boolean lastRing,blank;
    private long lastPing;
    LedOutput(UsbManager usb){this.usb=usb;}
    void submit(int[] frame){
        if(frame==null||frame.length!=9)return;
        latestFrame=frame.clone();frameAt=SystemClock.uptimeMillis();
    }
    boolean running(){return running;}
    /**
     * Returns whether the LED board is open and its frame pump runs, so a submitted frame reaches it.
     *
     * @return False while connecting, retrying or stopped.
     */
    boolean ready() {
        return ready;
    }
    /** Returns whether the LED board failed and a reconnect is pending. */
    boolean failed(){return failed;}
    /** Returns the number of complete frames the board acknowledged in this session. */
    long sent(){return sent;}
    void settings(int brightness,int rotation,boolean reverse,boolean ring){
        this.brightness=Math.max(0,Math.min(100,brightness));this.rotation=rotation;this.reverse=reverse;this.ring=ring;
    }
    void foreground(boolean value){foreground=value;}
    void start(UsbIo.Port port,int address,int base){
        if(destroyed||running)return;
        if(address<1||address>255||base<0||base>24)throw new IllegalArgumentException("LED address or base out of range");
        int gen=generation.incrementAndGet();running=true;sent=0;failed=false;
        io.execute(()->{
            closeCurrent();if(gen!=generation.get()||destroyed)return;
            selectedPort=port;selectedAddress=address;this.base=base;failures=0;
            open(gen);
        });
    }
    private void open(int gen){
        if(gen!=generation.get()||destroyed)return;
        // Keep the enabled session alive without opening USB handles in the background.
        if(!foreground){retry=io.schedule(()->open(gen),1000,TimeUnit.MILLISECONDS);return;}
        try{
                channel=new LedChannel(new UsbIo.Cdc(usb,selectedPort,115200),selectedAddress);
                channel.enableReplies();byte[] info=channel.request(0xf0);
                if(info.length<8||!new String(info,0,8,StandardCharsets.US_ASCII).equals("15070-04"))throw new IOException("Unsupported LED board reply");
                if(gen!=generation.get()||destroyed){closeCurrent();return;}
                last=null;lastRing=false;blank=false;lastPing=0;
                pump=io.scheduleWithFixedDelay(()->poll(gen),0,33,TimeUnit.MILLISECONDS);
                ready = true;
        }catch(Exception e){fail(gen,e);}
    }
    private void poll(int gen){
        if(gen!=generation.get()||destroyed)return;
        try{
            if(!foreground){if(!blank){blackout();blank=true;}return;}
            if(blank){last=null;blank=false;}
            long now=SystemClock.uptimeMillis();int[] colors=new int[9];
            if(now-frameAt<1000){colors=latestFrame.clone();nativeStatus=255;seen=511;events++;}
            else {nativeStatus=0;seen=0;}
            int[] frame=LedFrames.physical(colors,brightness,rotation,reverse);
            send(frame,ring);
            // Confirm a quiet/static connection too. Failure only closes this LED port.
            if(now-lastPing>=2000){channel.request(0xf0);lastPing=now;}
            failures=0;failed=false;
        }catch(Exception e){fail(gen,e);}
    }
    private void send(int[] frame,boolean useRing)throws IOException{
        boolean changed=false;
        for(int i=0;i<8;i++)if(last==null||last[i]!=frame[i]){channel.request(0x31,LedFrames.color(base+i,frame[i]));changed=true;}
        if(changed){channel.request(0x3c);sent++;}
        if(useRing&&(last==null||!lastRing||last[8]!=frame[8]))channel.request(0x39,new byte[]{(byte)frame[8],(byte)frame[8],(byte)frame[8]});
        else if(!useRing&&lastRing)channel.request(0x39,new byte[3]);
        last=frame;lastRing=useRing;
    }
    private void blackout()throws IOException{
        if(channel==null||channel.isClosed())return;
        for(int i=0;i<8;i++)channel.request(0x31,LedFrames.color(base+i,0));
        channel.request(0x3c);if(lastRing)channel.request(0x39,new byte[3]);last=null;lastRing=false;
    }
    private void closeCurrent(){
        closeCurrent(true);
    }
    private void closeCurrent(boolean clear){
        ready = false;
        if(pump!=null){pump.cancel(false);pump=null;}
        if(retry!=null){retry.cancel(false);retry=null;}
        if(clear)try{blackout();}catch(Exception ignored){}
        if(channel!=null){channel.close();channel=null;}
    }
    private void fail(int gen,Exception error){
        closeCurrent(false);
        if(gen!=generation.get()||destroyed)return;
        int seconds=1<<Math.min(failures++,3);
        failed=true;
        System.err.println("AndroidController LED retry in "+seconds+"s: "+error.getMessage());
        // running remains true while enabled, preventing UI refresh from starting a second session.
        retry=io.schedule(()->open(gen),seconds,TimeUnit.SECONDS);
    }
    void stop(){
        if(destroyed)return;generation.incrementAndGet();running=false;failed=false;ready=false;io.execute(this::closeCurrent);
    }
    void destroy(){
        if(destroyed)return;destroyed=true;generation.incrementAndGet();running=false;ready=false;io.execute(this::closeCurrent);io.shutdown();
    }
}
