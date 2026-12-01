package net.majdata.majdataplay.androidcontroller;

import android.content.Context;
import android.graphics.Bitmap;
import android.graphics.Canvas;
import android.graphics.DashPathEffect;
import android.graphics.Paint;
import android.graphics.Path;
import android.graphics.RectF;
import android.os.Build;
import android.os.SystemClock;
import android.text.Layout;
import android.text.StaticLayout;
import android.text.TextPaint;
import android.text.TextUtils;
import android.util.TypedValue;
import android.view.View;
import android.widget.FrameLayout;
import android.widget.LinearLayout;
import android.widget.TextView;

import java.text.SimpleDateFormat;
import java.util.Date;
import java.util.Locale;

import org.json.JSONObject;

import net.majdata.majdataplay.androidcontroller.dashboard.R;

/**
 * Read-only, size-independent content of one dashboard tile. Text comes from {@link DashboardTextCatalog}; colors,
 * dimensions and typography come from {@link DashboardTheme}; the remaining numbers are proportions of the tile.
 */
final class DashboardWidget extends FrameLayout {
    /** The placeholder for a value that is not available. */
    private static final String DASH = "—";
    /** The statistics keys of the five judgments, from Critical to Miss. */
    private static final String[] JUDGMENT_KEYS = {"critical", "perfect", "great", "good", "miss"};
    /** The catalog suffixes of the five judgment names. */
    private static final String[] JUDGMENT_NAMES = {"CRITICAL", "PERFECT", "GREAT", "GOOD", "MISS"};

    /** The state a widget observes besides the statistics frame. */
    interface Host {
        /**
         * Returns the current text catalog.
         *
         * @return The catalog.
         */
        DashboardTextCatalog text();

        /**
         * Returns the observed controller.
         *
         * @return The controller state.
         */
        DashboardInputSource input();

        /**
         * Returns the external display status.
         *
         * @return A display code of {@link ControllerStatus}, or 0 while external output is off.
         */
        int displayStatus();
    }

    /** The widget type, one of the {@link DashboardLayout} types. */
    private final String type;
    /** The observed state. */
    private final Host host;
    /** The dashboard theme. */
    private final DashboardTheme theme;
    /** The canvas-drawn content, or null for the sensor widget. */
    private final Content content;
    /** The sensor widget's summary line, or null. */
    private TextView sensorFooter;
    /** The sensor widget's board, or null. */
    private SensorBoard sensorBoard;
    /** The latest statistics frame. */
    private JSONObject frame = new JSONObject();
    /** The connection widget's input row value. */
    private String inputStatus = "";
    /** The connection widget's lighting row value. */
    private String ledStatus = "";
    /** The connection widget's display row value. */
    private String outputStatus = "";
    /** The song cover, or null. */
    private Bitmap cover;
    /** The density graph, or null. */
    private Bitmap graph;
    /** Whether the statistics are older than the stale timeout. */
    private boolean stale = true;
    /** The tile width in grid cells. */
    private int gridWidth = 2;
    /** The tile height in grid cells. */
    private int gridHeight = 2;
    /** The minute the clock widget last drew. */
    private long minute = -1;
    /** The connection flags the connection widget last drew. */
    private long inputFlags;
    /** The catalog the widget last drew with. */
    private DashboardTextCatalog drawnText;

    /**
     * Creates a widget.
     *
     * @param context The themed context.
     * @param type The widget type.
     * @param host The observed state.
     * @param theme The dashboard theme.
     */
    DashboardWidget(Context context, String type, Host host, DashboardTheme theme) {
        super(context);
        this.type = type;
        this.host = host;
        this.theme = theme;
        setClipChildren(true);
        setClipToPadding(true);
        if (DashboardLayout.SENSORS.equals(type)) {
            content = null;
            LinearLayout body = new LinearLayout(context);
            body.setOrientation(LinearLayout.VERTICAL);
            sensorBoard = new SensorBoard(context, host.input(), theme, host::text);
            sensorBoard.compact(true);
            body.addView(sensorBoard, new LinearLayout.LayoutParams(-1, 0, 1));
            sensorFooter = (TextView) DashboardUi.inflate(theme, R.layout.android_controller_dashboard_sensor_footer, body);
            TextView footerText = sensorFooter;
            // Auto-sizing exists from API 26; API 25 keeps the themed hint size.
            TextAutoSize.apply(Build.VERSION.SDK_INT, new TextAutoSize.Target() {
                @Override
                public void autoSize(int minPx, int maxPx, int stepPx) {
                    footerText.setAutoSizeTextTypeUniformWithConfiguration(minPx, maxPx, stepPx,
                        TypedValue.COMPLEX_UNIT_PX);
                }

                @Override
                public void fixedSize(float px) {
                    footerText.setTextSize(TypedValue.COMPLEX_UNIT_PX, px);
                }
            }, theme.hintTextSize);
            LinearLayout.LayoutParams footer = new LinearLayout.LayoutParams(-1, theme.footerHeight);
            footer.topMargin = theme.spacing;
            body.addView(sensorFooter, footer);
            addView(body, new FrameLayout.LayoutParams(-1, -1));
        }
        else {
            content = new Content(context);
            content.setImportantForAccessibility(IMPORTANT_FOR_ACCESSIBILITY_NO);
            addView(content, new FrameLayout.LayoutParams(-1, -1));
        }
        setImportantForAccessibility(IMPORTANT_FOR_ACCESSIBILITY_YES);
        update(new JSONObject(), true, null, null);
    }

    /**
     * Sets the tile size in grid cells.
     *
     * @param width The width in cells.
     * @param height The height in cells.
     */
    void setGridSize(int width, int height) {
        if (gridWidth == width && gridHeight == height) {
            return;
        }
        gridWidth = width;
        gridHeight = height;
        if (sensorBoard != null) {
            sensorBoard.compact(width == 2);
        }
        if (content != null) {
            content.invalidate();
        }
    }

    /**
     * Shows a statistics frame.
     *
     * @param next The parsed statistics frame, shared by every tile of one update.
     * @param isStale Whether the statistics are older than the stale timeout.
     * @param coverArt The song cover, or null.
     * @param graphArt The density graph, or null.
     */
    void update(JSONObject next, boolean isStale, Bitmap coverArt, Bitmap graphArt) {
        DashboardTextCatalog text = host.text();
        boolean dirty = stale != isStale || drawnText != text
            || (DashboardLayout.SONG.equals(type) && cover != coverArt)
            || (DashboardLayout.GRAPH.equals(type) && graph != graphArt)
            || (frame != next && WidgetFields.changed(type, frame::opt, next::opt));
        frame = next;
        stale = isStale;
        cover = coverArt;
        graph = graphArt;
        drawnText = text;
        if (DashboardLayout.SENSORS.equals(type)) {
            // diagnostic() does not consume edges queued for the game.
            long[] input = host.input().diagnostic(SystemClock.uptimeMillis());
            String detail = sensorSummary(text, input);
            DashboardUi.setText(sensorFooter, detail);
            setContentDescription(SensorBoard.describe(text, input[1], (int) input[0]) + ". " + text.status(host.input().status()));
            return;
        }
        if (DashboardLayout.CONNECTION.equals(type)) {
            String input = text.status(host.input().status());
            String led = text.get(host.input().lightsConnected() ? "ON" : "OFF");
            int display = host.displayStatus();
            String output = display == 0 ? text.get("OFF") : text.status(display);
            long flags = host.input().diagnostic(SystemClock.uptimeMillis())[3];
            dirty |= !inputStatus.equals(input) || !ledStatus.equals(led) || !outputStatus.equals(output) || inputFlags != flags;
            inputStatus = input;
            ledStatus = led;
            outputStatus = output;
            inputFlags = flags;
        }
        if (DashboardLayout.CLOCK.equals(type)) {
            long now = System.currentTimeMillis() / 60000;
            dirty |= minute != now;
            minute = now;
        }
        if (dirty) {
            content.postInvalidateOnAnimation();
            setContentDescription(description(text));
        }
    }

    /**
     * Formats the sensor summary line.
     *
     * @param text The text catalog.
     * @param input The observed diagnostic frame.
     * @return The summary.
     */
    private static String sensorSummary(DashboardTextCatalog text, long[] input) {
        String p1 = text.get((input[0] & 256) != 0 ? "ON" : "OFF");
        return text.get("TOUCH") + " " + Long.bitCount(input[1]) + "/34 · " + text.get("BUTTONS") + " "
            + Integer.bitCount((int) input[0] & 255) + "/8 · " + text.get("P1") + " " + p1;
    }

    /**
     * Returns whether a song is playing and its statistics are fresh.
     *
     * @return True while live statistics are shown.
     */
    private boolean live() {
        return !stale && frame.optBoolean("game", false);
    }

    /**
     * Returns the waiting message.
     *
     * @param text The text catalog.
     * @return The localized message.
     */
    private String waiting(DashboardTextCatalog text) {
        return text.get(stale ? "WAITING_FOR_STATS" : "WAITING_FOR_GAME");
    }

    /**
     * Formats an integer statistic.
     *
     * @param key The statistics key.
     * @return The value, or a dash when unavailable.
     */
    private String count(String key) {
        return live() && frame.has(key) && !frame.isNull(key) ? String.valueOf(frame.optLong(key)) : DASH;
    }

    /**
     * Formats the achievement rate.
     *
     * @return The percentage with four decimals, or a dash.
     */
    private String achievement() {
        double value = frame.optDouble("achievement", Double.NaN);
        return live() && Double.isFinite(value) ? String.format(Locale.ROOT, "%.4f%%", value) : DASH;
    }

    /**
     * Returns the song title, or the current scene while no song is playing.
     *
     * @param text The text catalog.
     * @return The title.
     */
    private String title(DashboardTextCatalog text) {
        return live() ? frame.optString("title", text.get("PLAYING")) : scene(text, frame.optString("scene"));
    }

    /**
     * Returns the artist, or the waiting message while no song is playing.
     *
     * @param text The text catalog.
     * @return The artist.
     */
    private String artist(DashboardTextCatalog text) {
        return live() ? frame.optString("artist") : waiting(text);
    }

    /**
     * Returns the song level.
     *
     * @return The level, or a dash.
     */
    private String level() {
        String value = live() ? frame.optString("level", "").trim() : "";
        return value.isEmpty() ? DASH : value;
    }

    /**
     * Formats seconds as minutes and seconds.
     *
     * @param value The seconds.
     * @return The time, or a dash.
     */
    private static String elapsed(double value) {
        if (!Double.isFinite(value) || value < 0) {
            return DASH;
        }
        int seconds = (int) value;
        return String.format(Locale.ROOT, "%d:%02d", seconds / 60, seconds % 60);
    }

    /**
     * Formats the play position and song length.
     *
     * @return The times.
     */
    private String times() {
        if (!live()) {
            return DASH + " / " + DASH;
        }
        return elapsed(frame.optDouble("seconds", Double.NaN)) + " / " + elapsed(frame.optDouble("length", Double.NaN));
    }

    /**
     * Maps a Unity scene name to its localized label.
     *
     * @param text The text catalog.
     * @param name The scene name Unity reports.
     * @return The localized label.
     */
    static String scene(DashboardTextCatalog text, String name) {
        switch (name) {
            case "Title":
                return text.get("SCENE_TITLE");
            case "List":
                return text.get("SCENE_LIST");
            case "SortFind":
                return text.get("SCENE_SORT_FIND");
            case "Setting":
                return text.get("SCENE_SETTING");
            case "Result":
            case "TotalResult":
                return text.get("SCENE_RESULT");
            case "Login":
                return text.get("SCENE_LOGIN");
            case "Practice":
            case "Parctice":
                return text.get("SCENE_PRACTICE");
            default:
                return text.get("SCENE_OTHER");
        }
    }

    /**
     * Formats the local time.
     *
     * @param locale The formatting locale.
     * @return The time.
     */
    private String localTime(Locale locale) {
        boolean clock24 = android.text.format.DateFormat.is24HourFormat(getContext());
        return new SimpleDateFormat(clock24 ? "HH:mm" : "h:mm", locale).format(new Date());
    }

    /**
     * Formats the local date with the localized skeleton of month, day and weekday.
     *
     * @param locale The formatting locale.
     * @return The date.
     */
    private static String localDate(Locale locale) {
        String pattern = android.text.format.DateFormat.getBestDateTimePattern(locale, "MdE");
        return new SimpleDateFormat(pattern, locale).format(new Date());
    }

    /**
     * Describes the widget for accessibility services.
     *
     * @param text The text catalog.
     * @return The localized description.
     */
    private String description(DashboardTextCatalog text) {
        switch (type) {
            case DashboardLayout.SONG:
                return text.format("A11Y_SONG", title(text), artist(text), level());
            case DashboardLayout.SCORE:
                return text.format("A11Y_SCORE", achievement(), count("combo"), count("dx"));
            case DashboardLayout.TIMING:
                return text.format("A11Y_TIMING", count("fast"), count("late"));
            case DashboardLayout.JUDGMENTS:
                return text.format("A11Y_JUDGMENTS", count("critical"), count("perfect"), count("great"), count("good"), count("miss"));
            case DashboardLayout.GRAPH:
                return text.format("A11Y_GRAPH", times());
            case DashboardLayout.CONNECTION:
                return text.format("A11Y_CONNECTION", inputStatus, ledStatus, outputStatus);
            case DashboardLayout.CLOCK:
                return text.format("A11Y_CLOCK", localDate(text.locale()), localTime(text.locale()));
            default:
                return "";
        }
    }

    /** Draws the tile content of every widget type except the sensor board. */
    private final class Content extends View {
        /** The shape paint. */
        private final Paint paint = new Paint(Paint.ANTI_ALIAS_FLAG | Paint.FILTER_BITMAP_FLAG);
        /** The text paint. */
        private final TextPaint textPaint = new TextPaint(Paint.ANTI_ALIAS_FLAG);
        /** The stitch dash effect. */
        private final DashPathEffect stitch = new DashPathEffect(new float[]{theme.stitchDash, theme.stitchDash}, 0);
        /** A reusable rectangle. */
        private final RectF rect = new RectF();
        /** A reusable clip path. */
        private final Path clip = new Path();

        /**
         * Creates the content view.
         *
         * @param context The themed context.
         */
        Content(Context context) {
            super(context);
        }

        @Override
        protected void onDraw(Canvas canvas) {
            super.onDraw(canvas);
            float w = getWidth();
            float h = getHeight();
            if (w < 1 || h < 1) {
                return;
            }
            DashboardTextCatalog text = host.text();
            switch (type) {
                case DashboardLayout.SONG:
                    song(canvas, text, w, h);
                    break;
                case DashboardLayout.SCORE:
                    score(canvas, text, w, h);
                    break;
                case DashboardLayout.JUDGMENTS:
                    judgments(canvas, text, w, h);
                    break;
                case DashboardLayout.TIMING:
                    timing(canvas, text, w, h);
                    break;
                case DashboardLayout.GRAPH:
                    graph(canvas, text, w, h);
                    break;
                case DashboardLayout.CONNECTION:
                    connection(canvas, text, w, h);
                    break;
                case DashboardLayout.CLOCK:
                    clock(canvas, text, w, h);
                    break;
                default:
                    break;
            }
        }

        /**
         * Draws a single-line label vertically centered by font metrics.
         *
         * @param c The canvas.
         * @param value The text.
         * @param x The box left.
         * @param y The box top.
         * @param width The box width.
         * @param height The box height.
         * @param size The largest text size.
         * @param color The text color.
         * @param align The horizontal alignment.
         * @param fitWidth Whether to shrink the text to fit instead of ellipsizing it.
         */
        private void line(Canvas c, String value, float x, float y, float width, float height, float size, int color,
                          Paint.Align align, boolean fitWidth) {
            if (width <= 0 || height <= 0 || size <= 0) {
                return;
            }
            String shown = value == null ? "" : value;
            textPaint.setTypeface(theme.typeface);
            textPaint.setTextSize(size);
            textPaint.setColor(color);
            float lineHeight = textPaint.descent() - textPaint.ascent();
            float fitted = size * Math.min(1, height / Math.max(1, lineHeight));
            textPaint.setTextSize(fitted);
            if (fitWidth) {
                float measured = textPaint.measureText(shown);
                textPaint.setTextSize(fitted * Math.min(1, width / Math.max(1, measured)));
            }
            else {
                shown = TextUtils.ellipsize(shown, textPaint, width, TextUtils.TruncateAt.END).toString();
            }
            float measured = textPaint.measureText(shown);
            float left = align == Paint.Align.RIGHT ? x + width - measured : align == Paint.Align.CENTER ? x + (width - measured) / 2 : x;
            float baseline = y + (height - textPaint.descent() - textPaint.ascent()) / 2;
            c.save();
            c.clipRect(x, y, x + width, y + height);
            c.drawText(shown, left, baseline, textPaint);
            c.restore();
        }

        /**
         * Draws wrapped text in a bounded box so long names cannot collide with neighbouring text.
         *
         * @param c The canvas.
         * @param value The text.
         * @param x The box left.
         * @param y The box top.
         * @param width The box width.
         * @param height The box height.
         * @param size The largest text size.
         * @param color The text color.
         * @param center Whether to center the lines.
         * @param lines The maximum line count.
         */
        private void paragraph(Canvas c, String value, float x, float y, float width, float height, float size, int color,
                               boolean center, int lines) {
            if (width < 1 || height < 1 || size < 1) {
                return;
            }
            String shown = trim(value);
            textPaint.setTypeface(theme.typeface);
            textPaint.setColor(color);
            textPaint.setTextSize(size);
            if (shown.indexOf('\n') < 0 && textPaint.measureText(shown) <= width) {
                line(c, shown, x, y, width, height, size, color, center ? Paint.Align.CENTER : Paint.Align.LEFT, false);
                return;
            }
            StaticLayout layout = fittedParagraph(shown, width, height, size, color, center, lines);
            c.save();
            c.clipRect(x, y, x + width, y + height);
            c.translate(x, y + Math.max(0, (height - layout.getHeight()) / 2));
            layout.draw(c);
            c.restore();
        }

        /**
         * Limits text to a drawable length.
         *
         * @param value The text, or null.
         * @return The text, at most 512 characters.
         */
        private String trim(String value) {
            String shown = value == null ? "" : value;
            return shown.length() > 512 ? shown.substring(0, 512) : shown;
        }

        /**
         * Measures wrapped lines with a private paint, shrinking the text until it fits.
         *
         * @param value The text.
         * @param width The box width.
         * @param height The box height.
         * @param size The largest text size.
         * @param color The text color.
         * @param center Whether to center the lines.
         * @param lines The maximum line count.
         * @return The layout.
         */
        private StaticLayout fittedParagraph(String value, float width, float height, float size, int color, boolean center,
                                             int lines) {
            String shown = trim(value);
            TextPaint paragraphPaint = new TextPaint(textPaint);
            paragraphPaint.setTypeface(theme.typeface);
            paragraphPaint.setColor(color);
            paragraphPaint.setTextSize(size);
            StaticLayout layout = null;
            for (int pass = 0; pass < 3; pass++) {
                layout = StaticLayout.Builder.obtain(shown, 0, shown.length(), paragraphPaint, Math.max(1, (int) width))
                    .setAlignment(center ? Layout.Alignment.ALIGN_CENTER : Layout.Alignment.ALIGN_NORMAL)
                    .setIncludePad(false)
                    .setMaxLines(lines)
                    .setEllipsize(TextUtils.TruncateAt.END)
                    .setLineSpacing(theme.stroke, 1)
                    .build();
                if (layout.getHeight() <= height || pass == 2) {
                    break;
                }
                paragraphPaint.setTextSize(Math.max(1, paragraphPaint.getTextSize() * Math.max(1, height - 1) / layout.getHeight()));
            }
            return layout;
        }

        /**
         * Fills a rounded rectangle.
         *
         * @param c The canvas.
         * @param x The left.
         * @param y The top.
         * @param width The width.
         * @param height The height.
         * @param radius The corner radius.
         * @param color The fill color.
         */
        private void round(Canvas c, float x, float y, float width, float height, float radius, int color) {
            if (width <= 0 || height <= 0) {
                return;
            }
            paint.setColor(color);
            paint.setStyle(Paint.Style.FILL);
            rect.set(x, y, x + width, y + height);
            c.drawRoundRect(rect, radius, radius, paint);
        }

        /**
         * Returns whether the tile is wider than tall.
         *
         * @return True for wide tiles.
         */
        private boolean wide() {
            return gridWidth > gridHeight;
        }

        /**
         * Draws a centered label shrunk to fit.
         *
         * @param c The canvas.
         * @param value The text.
         * @param x The box left.
         * @param y The box top.
         * @param width The box width.
         * @param height The box height.
         * @param size The largest text size.
         * @param color The text color.
         */
        private void centered(Canvas c, String value, float x, float y, float width, float height, float size, int color) {
            line(c, value, x, y, width, height, size, color, Paint.Align.CENTER, true);
        }

        /**
         * Draws a centered label ellipsized to fit.
         *
         * @param c The canvas.
         * @param value The text.
         * @param x The box left.
         * @param y The box top.
         * @param width The box width.
         * @param height The box height.
         * @param size The largest text size.
         * @param color The text color.
         */
        private void centeredLine(Canvas c, String value, float x, float y, float width, float height, float size, int color) {
            line(c, value, x, y, width, height, size, color, Paint.Align.CENTER, false);
        }

        /**
         * Draws a dark panel with a stitched inner outline.
         *
         * @param c The canvas.
         * @param x The left.
         * @param y The top.
         * @param width The width.
         * @param height The height.
         */
        private void stitched(Canvas c, float x, float y, float width, float height) {
            round(c, x, y, width, height, Math.min(theme.panelRadius, height * .28f), theme.panel);
            float inset = Math.min(theme.stitchInset, height * .10f);
            float radius = Math.min(theme.panelRadius - inset, height * .22f);
            rect.set(x + inset, y + inset, x + width - inset, y + height - inset);
            paint.setColor(theme.highlight);
            paint.setStyle(Paint.Style.STROKE);
            paint.setStrokeWidth(theme.stroke);
            paint.setPathEffect(stitch);
            c.drawRoundRect(rect, radius, radius, paint);
            paint.setPathEffect(null);
            paint.setStyle(Paint.Style.FILL);
        }

        /**
         * Draws circular artwork.
         *
         * @param c The canvas.
         * @param bitmap The artwork, or null for an empty frame.
         * @param x The left.
         * @param y The top.
         * @param size The diameter.
         * @param crop Whether to fill the circle instead of fitting the artwork.
         */
        private void artwork(Canvas c, Bitmap bitmap, float x, float y, float size, boolean crop) {
            if (size < 1) {
                return;
            }
            paint.setStyle(Paint.Style.FILL);
            paint.setColor(theme.artworkRing);
            c.drawCircle(x + size / 2, y + size / 2, size / 2, paint);
            float inset = Math.min(theme.stitchInset * .7f, size * .06f);
            float inner = size - 2 * inset;
            paint.setColor(live() ? theme.highlight : theme.chip);
            paint.setStyle(Paint.Style.STROKE);
            paint.setStrokeWidth(inset);
            c.drawCircle(x + size / 2, y + size / 2, (size - inset) / 2, paint);
            paint.setStyle(Paint.Style.FILL);
            if (bitmap == null || bitmap.isRecycled()) {
                return;
            }
            float bw = bitmap.getWidth();
            float bh = bitmap.getHeight();
            if (bw < 1 || bh < 1) {
                return;
            }
            float scale = crop ? Math.max(inner / bw, inner / bh) : Math.min(inner / bw, inner / bh);
            clip.reset();
            clip.addCircle(x + size / 2, y + size / 2, inner / 2, Path.Direction.CW);
            c.save();
            c.clipPath(clip);
            paint.setColor(theme.artworkRing);
            c.drawBitmap(bitmap, null,
                new RectF(x + (size - bw * scale) / 2, y + (size - bh * scale) / 2, x + (size + bw * scale) / 2, y + (size + bh * scale) / 2),
                paint);
            c.restore();
        }

        /**
         * Draws the song widget.
         *
         * @param c The canvas.
         * @param text The text catalog.
         * @param w The width.
         * @param h The height.
         */
        private void song(Canvas c, DashboardTextCatalog text, float w, float h) {
            Bitmap art = live() ? cover : DashboardUi.idleArtwork(theme);
            if (wide()) {
                float edge = Math.min(h * .91f, w * .32f);
                float x = edge + theme.tilePadding;
                float ww = w - x;
                artwork(c, art, 0, (h - edge) / 2, edge, live());
                float gap = Math.min(theme.spacing, h * .045f);
                float labelHeight = Math.min(theme.footerHeight, h * .19f);
                float artistHeight = Math.min(theme.footerHeight, h * .17f);
                StaticLayout titleLayout = fittedParagraph(title(text), ww, h * .42f, Math.min(theme.valueTextSize * .85f, h * .19f), theme.ink, false, 2);
                float titleHeight = titleLayout.getHeight();
                float blockHeight = labelHeight + titleHeight + artistHeight + gap * 2;
                float y = (h - blockHeight) / 2;
                float labelWidth = Math.min(ww, w * .3f);
                round(c, x, y, labelWidth, labelHeight, labelHeight / 2, theme.chip);
                centered(c, text.get("LEVEL") + " " + level(), x + theme.spacing, y, labelWidth - 2 * theme.spacing, labelHeight,
                    Math.min(theme.hintTextSize, h * .10f), theme.tileTitle);
                // A one-line title reserves one line, while a wrapped title reserves its actual two lines.
                float titleY = y + labelHeight + gap;
                c.save();
                c.clipRect(x, titleY, x + ww, titleY + titleHeight);
                c.translate(x, titleY);
                titleLayout.draw(c);
                c.restore();
                line(c, artist(text), x, titleY + titleHeight + gap, ww, artistHeight, Math.min(theme.labelTextSize, h * .11f),
                    theme.muted, Paint.Align.LEFT, false);
                return;
            }
            float top = h * .45f;
            float gap = Math.min(theme.tileGap, w * .06f);
            float edge = Math.min(w * .46f, top);
            float badgeX = edge + gap;
            float badgeW = w - badgeX;
            artwork(c, art, 0, (top - edge) / 2, edge, live());
            float badgeH = top * .82f;
            float badgeY = (top - badgeH) / 2;
            stitched(c, badgeX, badgeY, badgeW, badgeH);
            float inner = theme.spacing * .6f;
            centered(c, text.get("LEVEL"), badgeX + inner, badgeY + badgeH * .20f, badgeW - 2 * inner, badgeH * .20f,
                Math.min(theme.hintTextSize, badgeH * .21f), theme.highlight);
            centered(c, level(), badgeX + inner, badgeY + badgeH * .46f, badgeW - 2 * inner, badgeH * .38f,
                Math.min(theme.valueTextSize, badgeH * .40f), theme.highlight);
            paragraph(c, title(text), 0, h * .49f, w, h * .34f, Math.min(theme.valueTextSize * .66f, h * .135f), theme.ink, true, 2);
            centeredLine(c, artist(text), 0, h * .87f, w, h * .13f, Math.min(theme.hintTextSize, h * .095f), theme.muted);
        }

        /**
         * Draws a labelled metric chip.
         *
         * @param c The canvas.
         * @param label The localized label.
         * @param value The value.
         * @param x The left.
         * @param y The top.
         * @param width The width.
         * @param height The height.
         * @param color The value color.
         */
        private void metric(Canvas c, String label, String value, float x, float y, float width, float height, int color) {
            round(c, x, y, width, height, Math.min(theme.chipRadius, height * .25f), theme.chip);
            boolean shortRow = height < theme.footerHeight * 2.2f;
            float labelY = shortRow ? .05f : .13f;
            float labelHeight = shortRow ? .32f : .22f;
            float valueY = shortRow ? .47f : .43f;
            float valueHeight = shortRow ? .46f : .43f;
            float inner = theme.spacing * .6f;
            centeredLine(c, label, x + inner, y + height * labelY, width - 2 * inner, height * labelHeight,
                Math.min(theme.labelTextSize, height * labelHeight), theme.muted);
            centered(c, value, x + inner, y + height * valueY, width - 2 * inner, height * valueHeight,
                Math.min(theme.valueTextSize, height * (shortRow ? .43f : .38f)), color);
        }

        /**
         * Draws the score widget.
         *
         * @param c The canvas.
         * @param text The text catalog.
         * @param w The width.
         * @param h The height.
         */
        private void score(Canvas c, DashboardTextCatalog text, float w, float h) {
            float gap = theme.spacing;
            float mainW = wide() ? w * .60f : w;
            float mainH = wide() ? h : h * .61f;
            stitched(c, 0, 0, mainW, mainH);
            centered(c, text.get("ACHIEVEMENT"), theme.spacing, mainH * .14f, mainW - 2 * theme.spacing, mainH * .18f,
                Math.min(theme.labelTextSize * 1.3f, mainH * .15f), theme.highlight);
            centered(c, achievement(), theme.tileGap, mainH * .37f, mainW - 2 * theme.tileGap, mainH * .45f,
                Math.min(theme.heroTextSize, mainH * .36f), theme.highlight);
            if (wide()) {
                float x = mainW + gap;
                float ww = w - x;
                float hh = (h - gap) / 2;
                metric(c, text.get("COMBO"), count("combo"), x, 0, ww, hh, theme.ink);
                metric(c, text.get("REMAINING_DX"), count("dx"), x, hh + gap, ww, hh, theme.fast);
                return;
            }
            float y = mainH + gap;
            float ww = (w - gap) / 2;
            float hh = h - y;
            metric(c, text.get("COMBO"), count("combo"), 0, y, ww, hh, theme.ink);
            metric(c, text.get("REMAINING_DX"), count("dx"), ww + gap, y, ww, hh, theme.fast);
        }

        /**
         * Draws the judgments widget.
         *
         * @param c The canvas.
         * @param text The text catalog.
         * @param w The width.
         * @param h The height.
         */
        private void judgments(Canvas c, DashboardTextCatalog text, float w, float h) {
            if (gridWidth == 2) {
                float rh = h / 5;
                float gutter = Math.min(theme.tileGap, w * .055f);
                float labelX = gutter + theme.tileGap;
                float valueX = w * .64f;
                float rowSize = Math.min(theme.labelTextSize * 1.4f, rh * .45f);
                for (int i = 0; i < 5; i++) {
                    float y = i * rh;
                    float mark = Math.min(theme.spacing * .6f, rh * .10f);
                    if (i % 2 == 0) {
                        round(c, 0, y, w, rh, Math.min(theme.tileGap, rh * .22f), theme.rowStripe);
                    }
                    paint.setColor(theme.judgments[i]);
                    c.drawCircle(gutter, y + rh / 2, mark, paint);
                    line(c, text.get(JUDGMENT_NAMES[i]), labelX, y, valueX - labelX - theme.spacing * .75f, rh, rowSize,
                        theme.judgments[i], Paint.Align.LEFT, false);
                    line(c, count(JUDGMENT_KEYS[i]), valueX, y, w - valueX - gutter, rh, rowSize, theme.ink, Paint.Align.RIGHT, true);
                }
                return;
            }
            float gap = Math.min(theme.tileGap, h * .055f);
            float cw = (w - 2 * gap) / 3;
            float rh = (h - gap) / 2;
            long total = 0;
            boolean totalKnown = live();
            for (String key : JUDGMENT_KEYS) {
                totalKnown &= frame.has(key) && !frame.isNull(key);
                total += frame.optLong(key);
            }
            for (int i = 0; i < 6; i++) {
                float x = (i % 3) * (cw + gap);
                float y = (i / 3) * (rh + gap);
                boolean summary = i == 5;
                round(c, x, y, cw, rh, Math.min(theme.chipRadius, rh * .25f), summary ? theme.panel : theme.rowStripe);
                String name = summary ? text.get("TOTAL") : text.get(JUDGMENT_NAMES[i]);
                String value = summary ? (totalKnown ? String.valueOf(total) : DASH) : count(JUDGMENT_KEYS[i]);
                float inner = theme.spacing * .5f;
                centered(c, name, x + inner, y + rh * .13f, cw - 2 * inner, rh * .22f, Math.min(theme.labelTextSize * 1.25f, rh * .18f),
                    summary ? theme.highlight : theme.judgments[i]);
                centered(c, value, x + inner, y + rh * .42f, cw - 2 * inner, rh * .43f, Math.min(theme.heroTextSize, rh * .35f),
                    summary ? theme.highlight : theme.ink);
            }
        }

        /**
         * Draws the timing widget.
         *
         * @param c The canvas.
         * @param text The text catalog.
         * @param w The width.
         * @param h The height.
         */
        private void timing(Canvas c, DashboardTextCatalog text, float w, float h) {
            float gap = Math.min(theme.spacing, w * .055f);
            float cw = (w - gap) / 2;
            float footer = Math.min(theme.footerHeight, h * .19f);
            float bottom = h - footer - theme.spacing * .75f;
            metric(c, text.get("FAST"), count("fast"), 0, 0, cw, bottom, theme.fast);
            metric(c, text.get("LATE"), count("late"), cw + gap, 0, cw, bottom, theme.late);
            float bar = Math.min(theme.spacing * .5f, footer * .20f);
            float y = h - footer / 2 - bar / 2;
            round(c, 0, y, w, bar, bar / 2, theme.chip);
            long fast = frame.optLong("fast");
            long late = frame.optLong("late");
            if (live() && fast + late > 0) {
                float fraction = (float) fast / (fast + late);
                float split = fast > 0 && late > 0 ? theme.selectedStroke : 0;
                round(c, 0, y, Math.max(0, w * fraction - split / 2), bar, bar / 2, theme.fast);
                round(c, w * fraction + split / 2, y, Math.max(0, w * (1 - fraction) - split / 2), bar, bar / 2, theme.late);
            }
        }

        /**
         * Draws the progress and density graph widget.
         *
         * @param c The canvas.
         * @param text The text catalog.
         * @param w The width.
         * @param h The height.
         */
        private void graph(Canvas c, DashboardTextCatalog text, float w, float h) {
            float footer = Math.min(theme.footerHeight, h * .19f);
            float gap = Math.min(theme.spacing * .75f, h * .045f);
            float barH = Math.min(theme.spacing * .5f, h * .035f);
            float barY = h - footer - gap - barH;
            float bottom = barY - gap;
            float pad = Math.min(theme.tileGap, h * .055f);
            round(c, 0, 0, w, bottom, theme.chipRadius, theme.artworkRing);
            if (live() && graph != null && !graph.isRecycled()) {
                rect.set(pad, pad, w - pad, bottom - pad);
                clip.reset();
                clip.addRoundRect(rect, theme.tileGap, theme.tileGap, Path.Direction.CW);
                c.save();
                c.clipPath(clip);
                paint.setColor(theme.artworkRing);
                c.drawBitmap(graph, null, rect, paint);
                c.restore();
            }
            else {
                centered(c, live() ? text.get("NO_GRAPH") : waiting(text), pad, bottom * .30f, w - 2 * pad, bottom * .27f,
                    Math.min(theme.labelTextSize * 1.15f, h * .11f), theme.muted);
                round(c, pad, bottom * .82f, w - 2 * pad, theme.selectedStroke, theme.stroke, theme.chip);
            }
            double length = frame.optDouble("length", 0);
            double seconds = frame.optDouble("seconds", 0);
            round(c, 0, barY, w, barH, barH / 2, theme.chip);
            if (live() && length > 0 && Double.isFinite(length) && Double.isFinite(seconds)) {
                float progress = (float) Math.max(0, Math.min(1, seconds / length));
                paint.setColor(theme.late);
                paint.setStrokeWidth(theme.selectedStroke);
                c.drawLine(pad + progress * (w - 2 * pad), pad, pad + progress * (w - 2 * pad), bottom - pad, paint);
                round(c, 0, barY, w * progress, barH, barH / 2, theme.late);
            }
            centered(c, times(), 0, h - footer, w, footer, Math.min(theme.hintTextSize, footer * .68f), theme.tileTitle);
        }

        /**
         * Draws the connection widget.
         *
         * @param c The canvas.
         * @param text The text catalog.
         * @param w The width.
         * @param h The height.
         */
        private void connection(Canvas c, DashboardTextCatalog text, float w, float h) {
            String[] names = {text.get("TOUCH") + " / " + text.get("BUTTONS"), text.get("LED"), text.get("DISPLAY")};
            String[] values = {(inputFlags & 3) == 3 ? text.get("READY") : inputStatus, ledStatus, outputStatus};
            int displayStatus = host.displayStatus();
            int[] colors = {
                (inputFlags & 3) == 3 ? theme.ready : theme.muted,
                host.input().lightsConnected() ? theme.fast : theme.muted,
                displayStatus == ControllerStatus.DISPLAY_ACTIVE ? theme.ready : theme.muted,
            };
            float gap = Math.min(theme.spacing * .75f, h * .035f);
            float rh = (h - 2 * gap) / 3;
            for (int i = 0; i < 3; i++) {
                float y = i * (rh + gap);
                float tagWidth = w * .31f;
                round(c, 0, y, w, rh, Math.min(theme.chipRadius * .75f, rh * .30f), theme.chip);
                float inset = Math.min(theme.tileGap, w * .065f);
                float rowText = Math.min(theme.labelTextSize, rh * .38f);
                line(c, names[i], inset, y, tagWidth - inset, rh, rowText, colors[i], Paint.Align.LEFT, false);
                float left = tagWidth + theme.spacing * .5f;
                float available = w - left - theme.spacing * .75f;
                if (wide()) {
                    line(c, values[i], left, y, available, rh, rowText, theme.ink, Paint.Align.LEFT, false);
                }
                else {
                    paragraph(c, values[i], left, y + rh * .08f, available, rh * .84f, Math.min(rh * .34f, theme.hintTextSize),
                        theme.ink, false, 2);
                }
            }
        }

        /**
         * Draws the clock widget.
         *
         * @param c The canvas.
         * @param text The text catalog.
         * @param w The width.
         * @param h The height.
         */
        private void clock(Canvas c, DashboardTextCatalog text, float w, float h) {
            Locale locale = text.locale();
            float timeWidth = wide() ? w * .62f : w;
            float timeHeight = wide() ? h : h * .69f;
            stitched(c, 0, 0, timeWidth, timeHeight);
            centered(c, localTime(locale), theme.tileGap, 0, timeWidth - 2 * theme.tileGap, timeHeight,
                Math.min(theme.heroTextSize * 1.5f, h * .40f), theme.highlight);
            boolean clock24 = android.text.format.DateFormat.is24HourFormat(getContext());
            String period = clock24 ? "" : new SimpleDateFormat("a", locale).format(new Date());
            if (wide()) {
                float x = timeWidth + theme.tileGap;
                float ww = w - x;
                float dateHeight = h * .23f;
                float periodHeight = period.isEmpty() ? 0 : h * .15f;
                float gap = period.isEmpty() ? 0 : Math.min(theme.spacing, h * .06f);
                float y = (h - dateHeight - periodHeight - gap) / 2;
                centered(c, localDate(locale), x, y, ww, dateHeight, Math.min(theme.valueTextSize * .7f, h * .17f), theme.ink);
                if (!period.isEmpty()) {
                    centered(c, period, x, y + dateHeight + gap, ww, periodHeight, Math.min(theme.labelTextSize, h * .12f), theme.fast);
                }
                return;
            }
            float y = timeHeight + theme.spacing * .75f;
            String date = localDate(locale) + (period.isEmpty() ? "" : " · " + period);
            centered(c, date, 0, y, w, h - y, Math.min(theme.labelTextSize * 1.25f, h * .13f), theme.ink);
        }
    }
}
