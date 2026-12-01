package net.majdata.majdataplay.androidcontroller;

public final class DisplayGeometryTest {
    private static int checks;
    private static void near(float a, float b) {
        checks++; if (Math.abs(a-b) > .002f) throw new AssertionError(a+" != "+b);
    }
    private static void eq(long expected, long actual) {
        checks++; if (expected != actual) throw new AssertionError("expected " + expected + ", got " + actual + " (#" + checks + ")");
    }
    private static float[] map(float[] m, float x, float y) {
        return new float[]{m[0]*x+m[1]*y+m[2], m[3]*x+m[4]*y+m[5]};
    }
    public static void main(String[] args) {
        // Include a reduced-height OEM window and a rotated window. Removing
        // insets changes the target at runtime; neither size may shift the center.
        for (int[] size : new int[][]{{1920,1080},{1920,977},{1080,1920},{3840,2160},{2560,1440},{1280,720},{1024,768},{3440,1440}}) {
            int w=size[0], h=size[1];
            for (boolean reverse : new boolean[]{false,true}) {
                float[] surface=DisplayGeometry.surfaceMatrix(w,h,reverse);
                float[] texture=DisplayGeometry.textureMatrix(w,h,reverse);
                float scale=Math.min(w/1920f,h/1080f), bw=1920*scale,bh=1080*scale;
                float left=(w-bw)/2,top=(h-bh)/2,right=left+bw,bottom=top+bh;
                float[][] expected=reverse ? new float[][]{{left,bottom},{left,top},{right,top},{right,bottom},{w/2f,h/2f}}
                        : new float[][]{{right,top},{right,bottom},{left,bottom},{left,top},{w/2f,h/2f}};
                int[][] source={{0,0},{1080,0},{1080,1920},{0,1920},{540,960}};
                for (int i=0;i<source.length;i++) {
                    float[] point=map(surface,source[i][0],source[i][1]);
                    near(expected[i][0],point[0]); near(expected[i][1],point[1]);
                }
                // A route fallback must not move a note or sensor position.
                for (float x : new float[]{0,90,540,991,1080}) for (float y : new float[]{0,203,960,1701,1920}) {
                    float[] direct=map(surface,x,y), fallback=map(texture,x*w/1080f,y*h/1920f);
                    near(direct[0],fallback[0]); near(direct[1],fallback[1]);
                }
                near(Math.abs(surface[1]),Math.abs(surface[3]));
                // Different Unity backbuffers must share the exact center and edges.
                for(int[] buffer:new int[][]{{720,1280},{1440,2560},{1080,2400},{2400,1080}}) {
                    float[] actual=DisplayGeometry.surfaceMatrix(w,h,buffer[0],buffer[1],reverse);
                    for(int i=0;i<source.length;i++) {
                        float x=source[i][0]*buffer[0]/1080f,y=source[i][1]*buffer[1]/1920f;
                        float[] point=map(actual,x,y);
                        near(expected[i][0],point[0]);near(expected[i][1],point[1]);
                        float[] fallback=map(texture,x*w/buffer[0],y*h/buffer[1]);
                        near(point[0],fallback[0]);near(point[1],fallback[1]);
                    }
                }
            }
        }
        for(int[] size:new int[][]{{0,1920},{1080,0},{-1,1920},{1080,-1}}) {
            try { DisplayGeometry.surfaceMatrix(1920,1080,size[0],size[1],false);throw new AssertionError("invalid source"); }
            catch(IllegalArgumentException expected){checks++;}
        }
        for (int[] size : new int[][]{{0,1080},{1920,0},{-1,1080},{1920,-1}}) {
            try { DisplayGeometry.surfaceMatrix(size[0],size[1],false); throw new AssertionError("invalid display"); }
            catch (IllegalArgumentException expected) { checks++; }
        }
        // The rotation angles and the texture-matrix corner and aspect checks, moved from InputSnapshotTest.
        eq(90, DisplayGeometry.angle(false)); eq(270, DisplayGeometry.angle(true));
        // Check all corners and the centre. 4K must fill exactly like 1080p;
        // changing direction must not crop or stretch a circle on a 16:9 monitor.
        for (int[] output : new int[][]{{1920,1080},{3840,2160},{1280,720},{2560,1440}}) {
            int w = output[0], h = output[1];
            for (boolean reverse : new boolean[]{false,true}) {
                float[] m = DisplayGeometry.textureMatrix(w,h,reverse);
                int[][] src = {{0,0},{w,0},{w,h},{0,h},{w/2,h/2}};
                int[][] dst = reverse ? new int[][]{{0,h},{0,0},{w,0},{w,h},{w/2,h/2}}
                        : new int[][]{{w,0},{w,h},{0,h},{0,0},{w/2,h/2}};
                for (int i=0;i<src.length;i++) {
                    eq(dst[i][0], Math.round(m[0]*src[i][0]+m[1]*src[i][1]+m[2]));
                    eq(dst[i][1], Math.round(m[3]*src[i][0]+m[4]*src[i][1]+m[5]));
                }
                float xScale = Math.abs(m[3])*w/DisplayGeometry.BUFFER_WIDTH;
                float yScale = Math.abs(m[1])*h/DisplayGeometry.BUFFER_HEIGHT;
                eq(Math.round(xScale*10000), Math.round(yScale*10000));
            }
        }
        try { DisplayGeometry.textureMatrix(0,1080,false); throw new AssertionError("zero width accepted"); }
        catch (IllegalArgumentException expected) { checks++; }
        System.out.println("PASS: "+checks+" direct/fallback display geometry checks");
    }
}
