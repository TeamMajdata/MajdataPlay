package net.majdata.majdataplay.androidcontroller;

import java.io.ByteArrayOutputStream;
import java.util.Arrays;

/** Oniimai touch, LED and IO4 wire formats; no original vendor code is bundled. */
final class Protocol {
    private Protocol() {}
    public static final String[] ZONES = {"A1","A2","A3","A4","A5","A6","A7","A8","B1","B2","B3","B4","B5","B6","B7","B8","C1","C2","D1","D2","D3","D4","D5","D6","D7","D8","E1","E2","E3","E4","E5","E6","E7","E8"};
    public static int u(byte b) { return b & 255; }
    public static int u16(byte[] b,int o) { return u(b[o]) | u(b[o+1])<<8; }
    public static long u32(byte[] b,int o) { return (long)u16(b,o) | (long)u16(b,o+2)<<16; }
    public static void range(int value,int min,int max) {
        if(value<min || value>max) throw new IllegalArgumentException("Value "+value+" outside "+min+"-"+max);
    }
    private static void escaped(ByteArrayOutputStream out,int b,int sync,int esc,boolean decrement) {
        if(b==sync || b==esc) { out.write(esc); if(decrement) b=(b-1)&255; }
        out.write(b);
    }
    public interface TouchListener { void accept(boolean[] pressed); }
    public static final class TouchParser {
        private final byte[] body=new byte[7]; private int size=-1; private final TouchListener listener;
        public TouchParser(TouchListener listener) { this.listener=listener; }
        public void feed(byte[] bytes,int length) {
            for(int i=0;i<length;i++) {
                int b=u(bytes[i]);
                if(b==40) {size=0;continue;}
                if(b==41) {
                    if(size==7) { boolean[] p=new boolean[34];for(int j=0;j<34;j++) p[j]=(body[j/5]&(1<<(j%5)))!=0;listener.accept(p); }
                    size=-1;continue;
                }
                if(size>=0) {if(size<7 && b<=31) body[size++]=(byte)b;else size=-1;}
            }
        }
    }
    /** Mai2LED / BD15070-04: corroborated by onii.cc and Sucareto/Mai2Touch. */
    public static byte[] led(int destination,int cmd,byte[] payload) {
        range(destination,1,255);range(payload.length,0,254);
        ByteArrayOutputStream out=new ByteArrayOutputStream();out.write(0xe0);
        byte[] body=new byte[4+payload.length];body[0]=(byte)destination;body[1]=1;body[2]=(byte)(payload.length+1);body[3]=(byte)cmd;
        System.arraycopy(payload,0,body,4,payload.length);int sum=0;
        for(byte b:body) {sum=(sum+u(b))&255;escaped(out,u(b),0xe0,0xd0,true);}
        escaped(out,sum,0xe0,0xd0,true);return out.toByteArray();
    }
    public interface LedReply {void accept(int source,int command,int status,int report,byte[] payload);}
    public static final class LedParser {
        private final byte[] buf=new byte[260]; private int n;private boolean active,escape;private final LedReply listener;
        public LedParser(LedReply listener) {this.listener=listener;}
        public void feed(byte[] bytes,int length) {
            for(int i=0;i<length;i++) {
                int b=u(bytes[i]);
                if(!escape && b==0xe0) {active=true;escape=false;n=0;continue;}
                if(!active) continue;
                if(!escape && b==0xd0) {escape=true;continue;}
                if(escape) b=(b+1)&255;escape=false;
                if(n>=buf.length) {active=false;continue;}
                buf[n++]=(byte)b;
                if(n>=3 && n==u(buf[2])+4) {
                    active=false;int sum=0;for(int j=0;j<n-1;j++)sum=(sum+u(buf[j]))&255;
                    if(n>=7 && sum==u(buf[n-1]) && u(buf[0])==1)
                        listener.accept(u(buf[1]),u(buf[4]),u(buf[3]),u(buf[5]),Arrays.copyOfRange(buf,6,n-1));
                }
            }
        }
    }
    public static String hex(byte[] b) {StringBuilder s=new StringBuilder();for(byte v:b)s.append(String.format("%02X",u(v)));return s.toString();}
    public static boolean[] io4(byte[] report,int player) {
        // SEGA IO4 report ID 1, 63-byte payload. Button banks begin at payload offset 28.
        if(report.length!=64 || u(report[0])!=1) throw new IllegalArgumentException("IO4 report ID/length mismatch");
        range(player,0,1);int word=u16(report,29+player*2);int[] bit={2,3,0,15,14,13,12,11,9,6,1};
        boolean[] states=new boolean[11];for(int i=0;i<11;i++)states[i]=((word&(1<<bit[i]))!=0)==(i>=8);return states;
    }
    public static boolean io4P1(byte[] report) {
        if(report.length!=64 || u(report[0])!=1) throw new IllegalArgumentException("IO4 report ID/length mismatch");
        // MajdataPlay GeneralHIDDevice: payload byte 28, bit 1, active high.
        // P1 is a function switch independent of the selected ring-button bank.
        return (u(report[29]) & 2) != 0;
    }
}
