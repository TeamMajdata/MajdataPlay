package net.majdata.majdataplay.androidcontroller;

import android.content.Context;
import android.graphics.Canvas;
import android.graphics.Color;
import android.graphics.Matrix;
import android.graphics.Paint;
import android.graphics.Path;
import android.graphics.RectF;
import android.os.SystemClock;
import android.view.View;

import java.util.function.Supplier;

/**
 * Draws the 34 physical touch sensors and 8 ring buttons of the controller. Read-only: it observes
 * {@link DashboardInputSource#diagnostic(long)} and never drains input edges queued for Unity. The geometry is drawn in
 * a fixed 400-unit design space and scaled to the view.
 */
final class SensorBoard extends View {
    /** The sensor names in physical order; C1 and C2 are reported separately. */
    static final String[] ZONES = {
        "A1", "A2", "A3", "A4", "A5", "A6", "A7", "A8", "B1", "B2", "B3", "B4", "B5", "B6", "B7", "B8",
        "C1", "C2", "D1", "D2", "D3", "D4", "D5", "D6", "D7", "D8", "E1", "E2", "E3", "E4", "E5", "E6", "E7", "E8",
    };
    /** The refresh interval of the observed state, in milliseconds. */
    private static final long REFRESH_MS = 33;

    /** The observed controller. */
    private final DashboardInputSource input;
    /** The dashboard theme. */
    private final DashboardTheme theme;
    /** The current text catalog. */
    private final Supplier<DashboardTextCatalog> text;
    /** The drawing paint. */
    private final Paint paint = new Paint(Paint.ANTI_ALIAS_FLAG);
    /** The sensor outlines. */
    private final Path[] paths = new Path[34];
    /** The ring button outlines. */
    private final Path[] buttonPaths = new Path[8];
    /** The sensor label positions. */
    private final float[] labelX = new float[34];
    /** The sensor label positions. */
    private final float[] labelY = new float[34];
    /** The observed held touch mask, or -1 before the first observation. */
    private long touches = -1;
    /** The observed connection flags. */
    private long flags;
    /** The observed held button mask, or -1 before the first observation. */
    private int buttons = -1;
    /** Whether the board uses its compact two-cell label size. */
    private boolean compact;

    /** Observes the controller and redraws on changes while attached. */
    private final Runnable refresh = new Runnable() {
        @Override
        public void run() {
            long[] frame = input.diagnostic(SystemClock.uptimeMillis());
            if (buttons != (int) frame[0] || touches != frame[1] || flags != frame[3]) {
                buttons = (int) frame[0];
                touches = frame[1];
                flags = frame[3];
                setContentDescription(describe(text.get(), touches, buttons));
                postInvalidateOnAnimation();
            }
            postDelayed(this, REFRESH_MS);
        }
    };

    /**
     * Creates the board.
     *
     * @param context The themed context.
     * @param input The observed controller.
     * @param theme The dashboard theme.
     * @param text Supplies the current text catalog.
     */
    SensorBoard(Context context, DashboardInputSource input, DashboardTheme theme, Supplier<DashboardTextCatalog> text) {
        super(context);
        this.input = input;
        this.theme = theme;
        this.text = text;
        setBackgroundColor(Color.TRANSPARENT);
        for (int i = 0; i < 8; i++) {
            buttonPaths[i] = sector(161, 188, i * 45 - 88, 41);
        }
        for (int i = 0; i < 34; i++) {
            buildSensor(i);
        }
    }

    /**
     * Describes the observed input for accessibility services.
     *
     * @param catalog The text catalog.
     * @param touches The held touch mask.
     * @param buttons The held button mask.
     * @return The localized description.
     */
    static String describe(DashboardTextCatalog catalog, long touches, int buttons) {
        String p1 = catalog.get((buttons & 256) != 0 ? "ON" : "OFF");
        return catalog.format("A11Y_SENSORS", Long.bitCount(Math.max(0, touches)), Integer.bitCount(Math.max(0, buttons) & 255), p1);
    }

    /**
     * Selects the compact label size used by two-cell tiles.
     *
     * @param value Whether the board is compact.
     */
    void compact(boolean value) {
        compact = value;
        invalidate();
    }

    /**
     * Builds the outline and label position of one sensor.
     *
     * @param i The physical sensor index.
     */
    private void buildSensor(int i) {
        String name = ZONES[i];
        if (i == 16 || i == 17) {
            // The actual centre electrode is an octagon split vertically.
            float side = i == 16 ? 1 : -1;
            paths[i] = polygon(new float[]{side, -29, 12 * side, -29, 29 * side, -12, 29 * side, 12, 12 * side, 29, side, 29});
            labelX[i] = side * 14;
            labelY[i] = 0;
            return;
        }
        char group = name.charAt(0);
        int n = name.charAt(1) - '1';
        float angle = n * 45 + (group == 'A' || group == 'B' ? 22.5f : 0) - 90;
        float radius = group == 'A' ? 127 : group == 'B' ? 61 : group == 'D' ? 131 : 90;
        labelX[i] = x(radius, angle);
        labelY[i] = y(radius, angle);
        if (group == 'B') {
            paths[i] = regular(labelX[i], labelY[i], 23, 8, 22.5f);
        }
        else if (group == 'E') {
            paths[i] = regular(labelX[i], labelY[i], 21, 4, angle);
        }
        else if (group == 'D') {
            // D's inner edge follows the neighbouring E diamond.
            Path p = new Path();
            p.moveTo(x(154, -97.2f), y(154, -97.2f));
            p.arcTo(new RectF(-154, -154, 154, 154), -97.2f, 14.4f);
            p.lineTo(11.8f, -101);
            p.lineTo(0, -113);
            p.lineTo(-11.8f, -101);
            p.close();
            rotate(p, n * 45);
            paths[i] = p;
        }
        else {
            // A's stepped inner edge borders E1's diamond and E2's square; it is not a wedge.
            Path p = new Path();
            p.moveTo(x(154, -81.6f), y(154, -81.6f));
            p.arcTo(new RectF(-154, -154, 154, 154), -81.6f, 28.2f);
            p.lineTo(59.4f, -80.3f);
            p.lineTo(44.8f, -80.3f);
            p.lineTo(25.4f, -88.6f);
            p.lineTo(15.6f, -98.8f);
            p.close();
            rotate(p, n * 45);
            paths[i] = p;
        }
    }

    /**
     * Rotates a path around the board center.
     *
     * @param path The path.
     * @param degrees The rotation.
     */
    private static void rotate(Path path, float degrees) {
        Matrix rotation = new Matrix();
        rotation.setRotate(degrees);
        path.transform(rotation);
    }

    /**
     * Returns the x coordinate of a polar point.
     *
     * @param r The radius.
     * @param angle The angle in degrees.
     * @return The x coordinate.
     */
    private static float x(float r, float angle) {
        return r * (float) Math.cos(Math.toRadians(angle));
    }

    /**
     * Returns the y coordinate of a polar point.
     *
     * @param r The radius.
     * @param angle The angle in degrees.
     * @return The y coordinate.
     */
    private static float y(float r, float angle) {
        return r * (float) Math.sin(Math.toRadians(angle));
    }

    /**
     * Creates a closed polygon.
     *
     * @param points Alternating x and y coordinates.
     * @return The path.
     */
    private static Path polygon(float[] points) {
        Path p = new Path();
        p.moveTo(points[0], points[1]);
        for (int i = 2; i < points.length; i += 2) {
            p.lineTo(points[i], points[i + 1]);
        }
        p.close();
        return p;
    }

    /**
     * Creates a regular polygon.
     *
     * @param cx The center x.
     * @param cy The center y.
     * @param radius The circumradius.
     * @param count The corner count.
     * @param start The angle of the first corner in degrees.
     * @return The path.
     */
    private static Path regular(float cx, float cy, float radius, int count, float start) {
        float[] points = new float[count * 2];
        for (int i = 0; i < count; i++) {
            points[i * 2] = cx + x(radius, start + i * 360f / count);
            points[i * 2 + 1] = cy + y(radius, start + i * 360f / count);
        }
        return polygon(points);
    }

    /**
     * Creates a ring sector.
     *
     * @param inner The inner radius.
     * @param outer The outer radius.
     * @param start The start angle in degrees.
     * @param sweep The sweep in degrees.
     * @return The path.
     */
    private static Path sector(float inner, float outer, float start, float sweep) {
        Path p = new Path();
        p.moveTo(x(outer, start), y(outer, start));
        p.arcTo(new RectF(-outer, -outer, outer, outer), start, sweep);
        p.lineTo(x(inner, start + sweep), y(inner, start + sweep));
        p.arcTo(new RectF(-inner, -inner, inner, inner), start + sweep, -sweep);
        p.close();
        return p;
    }

    @Override
    protected void onAttachedToWindow() {
        super.onAttachedToWindow();
        post(refresh);
    }

    @Override
    protected void onDetachedFromWindow() {
        removeCallbacks(refresh);
        super.onDetachedFromWindow();
    }

    @Override
    protected void onDraw(Canvas canvas) {
        super.onDraw(canvas);
        float extent = compact ? 388f : 400f;
        float scale = Math.min(getWidth() / extent, getHeight() / extent);
        if (scale <= 0) {
            return;
        }
        // Keep every electrode readable in the compact view by sizing labels in screen pixels.
        float labelSize = compact ? Math.max(13, Math.min(21, theme.hintTextSize * .6f / scale)) : 13;
        canvas.save();
        canvas.translate(getWidth() / 2f, getHeight() / 2f);
        canvas.scale(scale, scale);
        paint.setTypeface(theme.typeface);
        paint.setTextAlign(Paint.Align.CENTER);
        paint.setTextSize(labelSize);
        for (int i = 0; i < 34; i++) {
            boolean pressed = touches >= 0 && (touches & (1L << i)) != 0;
            paint.setStyle(Paint.Style.FILL);
            paint.setColor(pressed ? theme.sensorPressed : theme.sensorIdle);
            canvas.drawPath(paths[i], paint);
            paint.setStyle(Paint.Style.STROKE);
            paint.setStrokeWidth(1);
            paint.setColor(theme.sensorStroke);
            canvas.drawPath(paths[i], paint);
            paint.setStyle(Paint.Style.FILL);
            paint.setColor(pressed ? theme.sensorTextPressed : theme.ink);
            canvas.drawText(ZONES[i], labelX[i], labelY[i] - (paint.ascent() + paint.descent()) / 2, paint);
        }
        for (int i = 0; i < 8; i++) {
            float angle = i * 45 - 67.5f;
            boolean pressed = buttons >= 0 && (buttons & (1 << i)) != 0;
            paint.setColor(pressed ? theme.highlight : theme.panel);
            canvas.drawPath(buttonPaths[i], paint);
            paint.setColor(pressed ? theme.buttonTextPressed : theme.highlight);
            canvas.drawText(Integer.toString(i + 1), x(174, angle), y(174, angle) - (paint.ascent() + paint.descent()) / 2, paint);
        }
        canvas.restore();
    }
}
