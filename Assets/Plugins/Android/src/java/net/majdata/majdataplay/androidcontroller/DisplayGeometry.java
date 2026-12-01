package net.majdata.majdataplay.androidcontroller;

/** Maps the complete portrait game into a centered 16:9 cabinet output. */
final class DisplayGeometry {
    static final int BUFFER_WIDTH = 1080, BUFFER_HEIGHT = 1920;

    // TextureView first maps the buffer onto its bounds. Map those bounds to the
    // rotated output explicitly, rather than rotating an oversized/clipped View.
    static float[] textureMatrix(int outputWidth, int outputHeight, boolean reverse) {
        float[] box = viewport(outputWidth, outputHeight);
        float x=box[0], y=box[1], w=box[2], h=box[3];
        return reverse
                ? new float[]{0, w/outputHeight, x, -h/outputWidth, 0, y+h, 0, 0, 1}
                : new float[]{0, -w/outputHeight, x+w, h/outputWidth, 0, y, 0, 0, 1};
    }
    // SurfaceControl receives the original portrait pixels, before TextureView's
    // implicit stretch. Keep the existing full-output mapping in both routes.
    static float[] surfaceMatrix(int outputWidth, int outputHeight, boolean reverse) {
        return surfaceMatrix(outputWidth, outputHeight, BUFFER_WIDTH, BUFFER_HEIGHT, reverse);
    }
    static float[] surfaceMatrix(int outputWidth, int outputHeight, int sourceWidth, int sourceHeight, boolean reverse) {
        if (sourceWidth <= 0 || sourceHeight <= 0) throw new IllegalArgumentException("Source size");
        float[] box = viewport(outputWidth, outputHeight);
        float x=box[0], y=box[1], w=box[2], h=box[3];
        return reverse
                ? new float[]{0, w/sourceHeight, x, -h/sourceWidth, 0, y+h, 0, 0, 1}
                : new float[]{0, -w/sourceHeight, x+w, h/sourceWidth, 0, y, 0, 0, 1};
    }
    static float[] viewport(int outputWidth, int outputHeight) {
        if (outputWidth <= 0 || outputHeight <= 0) throw new IllegalArgumentException("Display size");
        float scale=Math.min(outputWidth/1920f, outputHeight/1080f);
        float w=1920*scale, h=1080*scale;
        return new float[]{(outputWidth-w)/2, (outputHeight-h)/2, w, h};
    }
    static int angle(boolean reverse) { return reverse ? 270 : 90; }
}
