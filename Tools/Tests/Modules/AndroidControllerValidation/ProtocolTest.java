package net.majdata.majdataplay.androidcontroller;
import java.util.*;

public final class ProtocolTest {
    static int checks;
    static void check(boolean b,String name){checks++;if(!b)throw new AssertionError(name);}
    static void invalid(Runnable f,String name){try{f.run();throw new AssertionError(name);}catch(IllegalArgumentException expected){checks++;}}
    public static void main(String[] args){
        for(int zone=0;zone<34;zone++){
            List<boolean[]> got=new ArrayList<>();Protocol.TouchParser parser=new Protocol.TouchParser(got::add);byte[] packet=new byte[9];packet[0]=40;packet[8]=41;packet[1+zone/5]=(byte)(1<<(zone%5));for(byte v:packet)parser.feed(new byte[]{v},1);
            check(got.size()==1&&got.get(0)[zone],"Touch serial zone "+zone);
        }
        List<boolean[]> malformed=new ArrayList<>();Protocol.TouchParser tp=new Protocol.TouchParser(malformed::add);tp.feed(new byte[]{40,1,2,41,40,32,0,0,0,0,0,0,41},13);check(malformed.isEmpty(),"Malformed touch rejected");
        check(Protocol.hex(Protocol.led(17,0x31,new byte[]{3,(byte)255,(byte)255,(byte)255})).equals("E01101053103FFFFFF48"),"Published Mai2LED single LED vector");
        check(Protocol.hex(Protocol.led(17,0x39,new byte[]{(byte)0xd0,(byte)0xd0,(byte)255})).equals("E011010439D0CFD0CFFFEE"),"Published Mai2LED escape vector");
        check(Protocol.hex(Protocol.led(17,0x3c,new byte[0])).equals("E01101013C4F"),"Published LED update vector");
        byte[] ack={(byte)0xe0,1,17,3,1,0x3c,1,0x53};List<Integer> gotAck=new ArrayList<>();Protocol.LedParser lp=new Protocol.LedParser((source,cmd,status,report,p)->gotAck.add(cmd));for(byte v:ack)lp.feed(new byte[]{v},1);check(gotAck.equals(Arrays.asList(0x3c)),"LED ACK checksum");ack[7]=0;lp.feed(ack,ack.length);check(gotAck.size()==1,"LED bad checksum rejected");
        byte[] io4=new byte[64];io4[0]=1;int idle=0xf80d;io4[29]=(byte)idle;io4[30]=(byte)(idle>>8);boolean[] idleButtons=Protocol.io4(io4,0);check(!idleButtons[0]&&!idleButtons[7],"IO4 active-low idle");io4[29]&=~4;check(Protocol.io4(io4,0)[0],"IO4 button 1");invalid(()->Protocol.io4(new byte[16],0),"Unknown HID report not guessed");
        check(!Protocol.io4P1(io4),"IO4 P1 idle");
        io4[29]|=2; check(Protocol.io4P1(io4),"IO4 P1 active high independent of button bank");
        io4[29]&=~2; check(!Protocol.io4P1(io4),"IO4 P1 release");
        io4[29]|=64; check(!Protocol.io4P1(io4),"IO4 P2 is not P1");
        invalid(()->Protocol.io4P1(new byte[16]),"P1 rejects unknown report");
        System.out.println("PASS: "+checks+" protocol checks");
    }
}
