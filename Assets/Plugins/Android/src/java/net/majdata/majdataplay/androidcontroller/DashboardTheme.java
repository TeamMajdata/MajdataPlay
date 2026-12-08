package net.majdata.majdataplay.androidcontroller;

import android.content.Context;
import android.content.res.TypedArray;
import android.graphics.Typeface;
import android.view.ContextThemeWrapper;

import net.majdata.majdataplay.androidcontroller.dashboard.R;

/**
 * The dashboard presentation values, resolved once from the {@code AndroidControllerDashboard} theme style of the
 * dashboard Android library. Logic and drawing code read colors, dimensions and typography only from this object, so
 * the dashboard can be restyled by changing resources alone.
 */
final class DashboardTheme {
    /** The themed context used to inflate dashboard layouts. */
    final Context context;
    /** Page and pattern background. */
    final int paper;
    /** Background pattern shapes. */
    final int pattern;
    /** Primary text. */
    final int ink;
    /** Secondary text and hints. */
    final int muted;
    /** Accent strokes, selection and links. */
    final int accent;
    /** Text on dark panels and pressed buttons. */
    final int highlight;
    /** Dark panels and primary actions. */
    final int panel;
    /** Tile titles. */
    final int tileTitle;
    /** Invalid drop targets. */
    final int error;
    /** Metric chips and progress tracks. */
    final int chip;
    /** Fast timing and DX values. */
    final int fast;
    /** Late timing and the progress marker. */
    final int late;
    /** Connected status. */
    final int ready;
    /** Tile fill. */
    final int cardFill;
    /** Tile outline. */
    final int cardStroke;
    /** Tile inner stitch. */
    final int cardStitch;
    /** Editor grid dots. */
    final int gridDot;
    /** Alternating judgment rows. */
    final int rowStripe;
    /** Valid drop target fill. */
    final int dropValid;
    /** Invalid drop target fill. */
    final int dropInvalid;
    /** Artwork backdrop. */
    final int artworkRing;
    /** Released touch sensors. */
    final int sensorIdle;
    /** Pressed touch sensors. */
    final int sensorPressed;
    /** Touch sensor outlines. */
    final int sensorStroke;
    /** Labels of pressed touch sensors. */
    final int sensorTextPressed;
    /** Labels of pressed ring buttons. */
    final int buttonTextPressed;
    /** Judgment colors from Critical to Miss. */
    final int[] judgments;
    /** Tile corner radius in pixels. */
    final float cardRadius;
    /** Dark panel corner radius in pixels. */
    final float panelRadius;
    /** Metric chip corner radius in pixels. */
    final float chipRadius;
    /** Gap between grid cells in pixels. */
    final int tileGap;
    /** Tile content inset in pixels. */
    final int tilePadding;
    /** Tile title band height in pixels. */
    final int tileTitleHeight;
    /** Small spacing in pixels. */
    final int spacing;
    /** Page edge padding in pixels. */
    final int pagePadding;
    /** Hairline stroke width in pixels. */
    final float stroke;
    /** Selection stroke width in pixels. */
    final float selectedStroke;
    /** Stitch dash length in pixels. */
    final float stitchDash;
    /** Stitch inset in pixels. */
    final float stitchInset;
    /** Widget footer height in pixels. */
    final int footerHeight;
    /** Smallest square tile side that keeps the compact board layout, in pixels. */
    final int minimumTileSide;
    /** Hint text size in pixels. */
    final float hintTextSize;
    /** Widget label text size in pixels. */
    final float labelTextSize;
    /** Widget value text size in pixels. */
    final float valueTextSize;
    /** Largest widget value text size in pixels. */
    final float heroTextSize;
    /** Typeface of headlines, values and labels. */
    final Typeface typeface;
    /** Typeface of body text. */
    final Typeface bodyTypeface;
    /** Drawable resource shown while no song is playing, or 0. */
    final int idleArtwork;

    /**
     * Resolves the theme.
     *
     * @param themed The context carrying the dashboard theme style.
     * @param values The resolved attributes, recycled by the caller.
     */
    private DashboardTheme(Context themed, TypedArray values) {
        context = themed;
        paper = values.getColor(R.styleable.AndroidControllerDashboard_dashboardPaper, 0);
        pattern = values.getColor(R.styleable.AndroidControllerDashboard_dashboardPattern, 0);
        ink = values.getColor(R.styleable.AndroidControllerDashboard_dashboardInk, 0);
        muted = values.getColor(R.styleable.AndroidControllerDashboard_dashboardMuted, 0);
        accent = values.getColor(R.styleable.AndroidControllerDashboard_dashboardAccent, 0);
        highlight = values.getColor(R.styleable.AndroidControllerDashboard_dashboardHighlight, 0);
        panel = values.getColor(R.styleable.AndroidControllerDashboard_dashboardPanel, 0);
        tileTitle = values.getColor(R.styleable.AndroidControllerDashboard_dashboardTileTitle, 0);
        error = values.getColor(R.styleable.AndroidControllerDashboard_dashboardError, 0);
        chip = values.getColor(R.styleable.AndroidControllerDashboard_dashboardChip, 0);
        fast = values.getColor(R.styleable.AndroidControllerDashboard_dashboardFast, 0);
        late = values.getColor(R.styleable.AndroidControllerDashboard_dashboardLate, 0);
        ready = values.getColor(R.styleable.AndroidControllerDashboard_dashboardReady, 0);
        cardFill = values.getColor(R.styleable.AndroidControllerDashboard_dashboardCardFill, 0);
        cardStroke = values.getColor(R.styleable.AndroidControllerDashboard_dashboardCardStroke, 0);
        cardStitch = values.getColor(R.styleable.AndroidControllerDashboard_dashboardCardStitch, 0);
        gridDot = values.getColor(R.styleable.AndroidControllerDashboard_dashboardGridDot, 0);
        rowStripe = values.getColor(R.styleable.AndroidControllerDashboard_dashboardRowStripe, 0);
        dropValid = values.getColor(R.styleable.AndroidControllerDashboard_dashboardDropValid, 0);
        dropInvalid = values.getColor(R.styleable.AndroidControllerDashboard_dashboardDropInvalid, 0);
        artworkRing = values.getColor(R.styleable.AndroidControllerDashboard_dashboardArtworkRing, 0);
        sensorIdle = values.getColor(R.styleable.AndroidControllerDashboard_dashboardSensorIdle, 0);
        sensorPressed = values.getColor(R.styleable.AndroidControllerDashboard_dashboardSensorPressed, 0);
        sensorStroke = values.getColor(R.styleable.AndroidControllerDashboard_dashboardSensorStroke, 0);
        sensorTextPressed = values.getColor(R.styleable.AndroidControllerDashboard_dashboardSensorTextPressed, 0);
        buttonTextPressed = values.getColor(R.styleable.AndroidControllerDashboard_dashboardButtonTextPressed, 0);
        judgments = new int[]{
            values.getColor(R.styleable.AndroidControllerDashboard_dashboardCritical, 0),
            values.getColor(R.styleable.AndroidControllerDashboard_dashboardPerfect, 0),
            values.getColor(R.styleable.AndroidControllerDashboard_dashboardGreat, 0),
            values.getColor(R.styleable.AndroidControllerDashboard_dashboardGood, 0),
            values.getColor(R.styleable.AndroidControllerDashboard_dashboardMiss, 0),
        };
        cardRadius = values.getDimension(R.styleable.AndroidControllerDashboard_dashboardCardRadius, 0);
        panelRadius = values.getDimension(R.styleable.AndroidControllerDashboard_dashboardPanelRadius, 0);
        chipRadius = values.getDimension(R.styleable.AndroidControllerDashboard_dashboardChipRadius, 0);
        tileGap = values.getDimensionPixelSize(R.styleable.AndroidControllerDashboard_dashboardTileGap, 0);
        tilePadding = values.getDimensionPixelSize(R.styleable.AndroidControllerDashboard_dashboardTilePadding, 0);
        tileTitleHeight = values.getDimensionPixelSize(R.styleable.AndroidControllerDashboard_dashboardTileTitleHeight, 0);
        spacing = values.getDimensionPixelSize(R.styleable.AndroidControllerDashboard_dashboardSpacing, 0);
        pagePadding = values.getDimensionPixelSize(R.styleable.AndroidControllerDashboard_dashboardPagePadding, 0);
        stroke = values.getDimension(R.styleable.AndroidControllerDashboard_dashboardStroke, 1);
        selectedStroke = values.getDimension(R.styleable.AndroidControllerDashboard_dashboardSelectedStroke, 2);
        stitchDash = values.getDimension(R.styleable.AndroidControllerDashboard_dashboardStitchDash, 0);
        stitchInset = values.getDimension(R.styleable.AndroidControllerDashboard_dashboardStitchInset, 0);
        footerHeight = values.getDimensionPixelSize(R.styleable.AndroidControllerDashboard_dashboardFooterHeight, 0);
        minimumTileSide = values.getDimensionPixelSize(R.styleable.AndroidControllerDashboard_dashboardMinimumTileSide, 0);
        hintTextSize = values.getDimension(R.styleable.AndroidControllerDashboard_dashboardHintTextSize, 0);
        labelTextSize = values.getDimension(R.styleable.AndroidControllerDashboard_dashboardLabelTextSize, 0);
        valueTextSize = values.getDimension(R.styleable.AndroidControllerDashboard_dashboardValueTextSize, 0);
        heroTextSize = values.getDimension(R.styleable.AndroidControllerDashboard_dashboardHeroTextSize, 0);
        typeface = family(values.getString(R.styleable.AndroidControllerDashboard_dashboardFontFamily));
        bodyTypeface = family(values.getString(R.styleable.AndroidControllerDashboard_dashboardBodyFontFamily));
        idleArtwork = values.getResourceId(R.styleable.AndroidControllerDashboard_dashboardIdleArtwork, 0);
    }

    /**
     * Resolves the dashboard theme over a context's own theme.
     *
     * @param base The Activity or Presentation context.
     * @return The resolved theme.
     */
    static DashboardTheme resolve(Context base) {
        Context themed = new ContextThemeWrapper(base, R.style.AndroidControllerDashboard);
        TypedArray values = themed.obtainStyledAttributes(R.styleable.AndroidControllerDashboard);
        try {
            return new DashboardTheme(themed, values);
        }
        finally {
            values.recycle();
        }
    }

    /**
     * Creates a system typeface of a family.
     *
     * @param family The family name, or null for the default family.
     * @return The typeface.
     */
    private static Typeface family(String family) {
        return Typeface.create(family == null ? "sans-serif" : family, Typeface.NORMAL);
    }
}
