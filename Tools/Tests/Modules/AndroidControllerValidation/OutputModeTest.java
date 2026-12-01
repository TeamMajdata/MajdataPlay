package net.majdata.majdataplay.androidcontroller;
public final class OutputModeTest {
    private static int checks;
    private static void check(boolean ok){checks++;if(!ok)throw new AssertionError("check "+checks);}
    private static OutputMode.Mode mode(int id,int w,int h,float rate){return new OutputMode.Mode(id,w,h,rate);}
    public static void main(String[] args){
        OutputMode.Mode uhd60=mode(1,3840,2160,59.94f),fhd120=mode(2,1920,1080,119.88f);
        OutputMode.Mode uhd120=mode(3,3840,2160,120),fhd60=mode(4,1920,1080,60);
        check(OutputMode.choose(uhd60,new OutputMode.Mode[]{fhd60,uhd60,fhd120},60)==uhd60);
        check(OutputMode.choose(uhd60,new OutputMode.Mode[]{uhd60,fhd120},120)==fhd120);
        check(OutputMode.choose(uhd60,new OutputMode.Mode[]{fhd120,uhd120},120)==uhd120);
        check(OutputMode.choose(fhd60,new OutputMode.Mode[]{uhd120,fhd120},120)==fhd120);
        check(OutputMode.choose(uhd60,new OutputMode.Mode[]{uhd60,fhd60},120)==null);
        check(OutputMode.choose(uhd60,new OutputMode.Mode[]{mode(5,1600,1200,120)},120)==null);
        check(OutputMode.choose(uhd60,new OutputMode.Mode[]{mode(6,1920,1080,Float.NaN)},120)==null);
        check(OutputMode.choose(uhd60,new OutputMode.Mode[]{mode(7,3840,0,120)},120)==null);
        check(OutputMode.choose(uhd60,new OutputMode.Mode[0],60)==null);
        check(OutputMode.choose(fhd120,new OutputMode.Mode[]{fhd60,uhd60},60)==fhd60);
        // Every positive saved rate is requested as is; only a non-positive one selects 60 Hz.
        for(int saved:new int[]{30,60,90,120,144,240})check(OutputMode.frameRate(saved)==saved);
        for(int saved:new int[]{-1,0,Integer.MIN_VALUE})check(OutputMode.frameRate(saved)==60);
        OutputMode.Mode fhd90=mode(10,1920,1080,90),fhd144=mode(11,1920,1080,143.86f);
        OutputMode.Mode[] monitor90={fhd60,fhd90};
        // 90 FPS on a 90 Hz monitor selects 90 Hz instead of 60 Hz.
        check(OutputMode.select(fhd60,monitor90,OutputMode.frameRate(90))==fhd90);
        check(OutputMode.select(fhd60,new OutputMode.Mode[]{fhd60,fhd90,fhd120,fhd144},144)==fhd144);
        check(OutputMode.select(fhd60,new OutputMode.Mode[]{fhd60,fhd90,fhd120,fhd144},120)==fhd120);
        check(OutputMode.select(fhd60,monitor90,60)==fhd60);
        // A rate the monitor cannot supply falls back to the highest lower rate, else the lowest higher one.
        check(OutputMode.select(fhd60,monitor90,144)==fhd90);
        check(OutputMode.select(fhd60,new OutputMode.Mode[]{fhd60,fhd120},90)==fhd60);
        check(OutputMode.select(fhd60,new OutputMode.Mode[]{fhd60,fhd120},30)==fhd60);
        check(OutputMode.select(fhd120,new OutputMode.Mode[]{fhd120},60)==fhd120);
        check(OutputMode.select(uhd60,new OutputMode.Mode[]{uhd60,fhd120},120)==fhd120);
        // After the monitor did not apply a rate, the fallback never picks that rate again.
        check(OutputMode.fallback(fhd60,new OutputMode.Mode[]{fhd60,fhd90,fhd120},120)==fhd90);
        check(OutputMode.fallback(fhd60,new OutputMode.Mode[]{fhd120},120)==null);
        check(OutputMode.fallback(fhd60,new OutputMode.Mode[]{mode(12,1920,1080,Float.NaN),fhd60},120)==fhd60);
        check(OutputMode.select(uhd60,new OutputMode.Mode[0],90)==null);
        check(OutputMode.matches(119.88f,120));check(!OutputMode.matches(60,120));
        check(!OutputMode.matches(Float.POSITIVE_INFINITY,60));
        OutputMode.Mode standard=mode(8,1024,768,60), portrait=mode(9,1080,1920,60);
        check(OutputMode.choose(standard,new OutputMode.Mode[]{standard,fhd60},60)==fhd60);
        check(OutputMode.choose(portrait,new OutputMode.Mode[]{portrait,fhd60},60)==fhd60);
        check(OutputMode.choose(standard,new OutputMode.Mode[]{standard},60)==standard);
        check(OutputMode.choose(standard,new OutputMode.Mode[]{fhd60,standard,uhd60},60)==uhd60);
        System.out.println("OutputMode: "+checks+" checks passed");
    }
}
