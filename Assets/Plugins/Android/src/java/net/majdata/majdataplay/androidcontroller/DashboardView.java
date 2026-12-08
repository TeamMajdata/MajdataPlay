package net.majdata.majdataplay.androidcontroller;

import android.graphics.Bitmap;
import android.graphics.Canvas;
import android.graphics.ColorFilter;
import android.graphics.DashPathEffect;
import android.graphics.Insets;
import android.graphics.Paint;
import android.graphics.PixelFormat;
import android.graphics.Rect;
import android.graphics.RectF;
import android.graphics.drawable.Drawable;
import android.os.Build;
import android.view.HapticFeedbackConstants;
import android.view.MotionEvent;
import android.view.View;
import android.view.ViewConfiguration;
import android.view.ViewGroup;
import android.view.WindowInsets;
import android.view.accessibility.AccessibilityNodeInfo;
import android.widget.FrameLayout;
import android.widget.LinearLayout;
import android.widget.ScrollView;
import android.widget.TextView;

import java.util.ArrayList;
import java.util.List;

import org.json.JSONException;
import org.json.JSONObject;

import net.majdata.majdataplay.androidcontroller.dashboard.R;

/**
 * The phone's widget board while the game renders to an external display. Editing uses a private draft; only Save
 * changes the saved board. Layout and draft live in {@link DashboardLayoutStore}, which Unity persists.
 */
final class DashboardView extends FrameLayout {
    /** The widget types in catalog order. */
    private static final String[] TYPES = {
        DashboardLayout.SONG, DashboardLayout.SCORE, DashboardLayout.JUDGMENTS, DashboardLayout.TIMING,
        DashboardLayout.GRAPH, DashboardLayout.SENSORS, DashboardLayout.CONNECTION, DashboardLayout.CLOCK,
    };
    /** The refresh interval of live statistics, in milliseconds. */
    private static final long REFRESH_MS = 150;

    /** The state the dashboard shows. */
    interface Source extends DashboardWidget.Host {
        /**
         * Pushes the latest statistics and artwork to a dashboard.
         *
         * @param view The dashboard to update.
         */
        void refresh(DashboardView view);
    }

    /** The shown state. */
    private final Source source;
    /** The dashboard theme. */
    private final DashboardTheme theme;
    /** The saved layout and draft. */
    private final DashboardLayoutStore store;
    /** Returns the game to the phone. */
    private final Runnable switchToPhone;
    /** The header row. */
    private final LinearLayout header;
    /** The headline. */
    private final TextView title;
    /** The hint line. */
    private final TextView hint;
    /** The bottom toolbar. */
    private final LinearLayout toolbar;
    /** The board's scroll container. */
    private final ScrollView scroll;
    /** The widget grid. */
    private final Board board;
    /** The header action: Edit or Save. */
    private TextView action;
    /** The shown layout: the saved one, or the draft while editing. */
    private DashboardLayout layout;
    /** Whether the editor is open. */
    private boolean editing;
    /** The scroll viewport height. */
    private int viewportHeight;
    /** The selected widget while editing, or -1. */
    private int selected = -1;
    /** The last statistics document parsed. */
    private String previousJson = "";
    /** The parsed statistics frame shared by every tile. */
    private JSONObject statsFrame = new JSONObject();

    /** Pushes live statistics while attached. */
    private final Runnable refresh = new Runnable() {
        @Override
        public void run() {
            source.refresh(DashboardView.this);
            postOnAnimationDelayed(this, REFRESH_MS);
        }
    };

    /**
     * Creates the dashboard.
     *
     * @param theme The dashboard theme.
     * @param store The saved layout and draft.
     * @param source The shown state.
     * @param switchToPhone Returns the game to the phone.
     */
    DashboardView(DashboardTheme theme, DashboardLayoutStore store, Source source, Runnable switchToPhone) {
        super(theme.context);
        this.theme = theme;
        this.store = store;
        this.source = source;
        this.switchToPhone = switchToPhone;
        View root = DashboardUi.inflate(theme, R.layout.android_controller_dashboard, this);
        addView(root, new LayoutParams(-1, -1));
        setBackground(new DashboardUi.Pattern(theme));
        setClickable(true);
        if (Build.VERSION.SDK_INT >= 29) {
            setForceDarkAllowed(false);
        }
        if (Build.VERSION.SDK_INT >= 30) {
            setOnApplyWindowInsetsListener((view, insets) -> {
                Insets safe = insets.getInsets(WindowInsets.Type.systemBars() | WindowInsets.Type.displayCutout());
                setPadding(safe.left, safe.top, safe.right, safe.bottom);
                return insets;
            });
        }
        header = root.findViewById(R.id.android_controller_dashboard_header);
        title = root.findViewById(R.id.android_controller_dashboard_title);
        hint = root.findViewById(R.id.android_controller_dashboard_hint);
        toolbar = root.findViewById(R.id.android_controller_dashboard_toolbar);
        scroll = new ScrollView(theme.context) {
            @Override
            protected void onMeasure(int widthSpec, int heightSpec) {
                viewportHeight = Math.max(0, MeasureSpec.getSize(heightSpec) - getPaddingTop() - getPaddingBottom());
                super.onMeasure(widthSpec, heightSpec);
            }
        };
        scroll.setFillViewport(true);
        scroll.setClipToPadding(true);
        scroll.setPadding(theme.pagePadding, theme.spacing, theme.pagePadding, theme.pagePadding);
        scroll.setVerticalScrollBarEnabled(true);
        scroll.setScrollBarStyle(View.SCROLLBARS_OUTSIDE_OVERLAY);
        scroll.setVerticalFadingEdgeEnabled(true);
        scroll.setFadingEdgeLength(theme.pagePadding);
        board = new Board();
        scroll.addView(board, new ScrollView.LayoutParams(-1, -2));
        ((ViewGroup) root.findViewById(R.id.android_controller_dashboard_board)).addView(scroll, new LayoutParams(-1, -1));
        loadFromStore();
    }

    /** Shows the saved layout, or resumes the stored draft of an unfinished edit. */
    void loadFromStore() {
        String draft = store.draft();
        editing = draft != null;
        layout = DashboardLayout.parse(editing ? draft : store.layout());
        selected = -1;
        chrome();
        board.rebuild();
    }

    /** Re-applies the localized text after Unity delivered a new catalog. */
    void refreshText() {
        chrome();
        board.rebuild();
    }

    /**
     * Returns the localized title of a widget type.
     *
     * @param text The text catalog.
     * @param type The widget type.
     * @return The title.
     */
    static String title(DashboardTextCatalog text, String type) {
        return text.get("WIDGET_" + type.toUpperCase(java.util.Locale.ROOT));
    }

    /**
     * Returns the localized description of a widget type.
     *
     * @param text The text catalog.
     * @param type The widget type.
     * @return The description.
     */
    private static String description(DashboardTextCatalog text, String type) {
        return text.get("WIDGET_" + type.toUpperCase(java.util.Locale.ROOT) + "_DESC");
    }

    /** Rebuilds the header, hint and toolbar for the current mode. */
    private void chrome() {
        DashboardTextCatalog text = source.text();
        if (action != null) {
            header.removeView(action);
        }
        toolbar.removeAllViews();
        title.setText(text.get(editing ? "EDIT_DASHBOARD" : "DASHBOARD"));
        action = DashboardUi.action(theme, header, true, text.get(editing ? "SAVE" : "EDIT"), () -> {
            if (editing) {
                save();
            }
            else {
                edit(-1);
            }
        });
        action.setContentDescription(text.get(editing ? "A11Y_SAVE" : "A11Y_EDIT"));
        header.addView(action);
        hint.setText(text.get(editing ? "EDIT_HINT" : "VIEW_HINT"));
        if (editing) {
            footer(text.get("ADD_WIDGET"), this::catalog, true);
            footer(text.get("ARRANGE"), this::arrange, false);
            footer(text.get("CANCEL"), this::finish, false);
        }
        else {
            footer(text.get("SWITCH_TO_PHONE"), switchToPhone, false);
        }
    }

    /**
     * Adds a toolbar action.
     *
     * @param label The localized label.
     * @param run Runs on click.
     * @param primary Whether to use the primary style.
     */
    private void footer(String label, Runnable run, boolean primary) {
        TextView view = DashboardUi.action(theme, toolbar, primary, label, run);
        LinearLayout.LayoutParams params = new LinearLayout.LayoutParams(0, -2, 1);
        if (toolbar.getChildCount() > 0) {
            params.leftMargin = theme.spacing;
        }
        toolbar.addView(view, params);
    }

    /**
     * Opens the editor on a draft copy.
     *
     * @param id The widget to select, or -1.
     */
    private void edit(int id) {
        if (!editing) {
            layout = layout.copy();
            editing = true;
            store.setDraft(layout.encode());
        }
        selected = id;
        chrome();
        board.rebuild();
    }

    /** Saves the draft as the board and closes the editor. */
    private void save() {
        store.save(layout.encode());
        finish();
        DashboardUi.toast(theme, source.text().get("SAVED"));
    }

    /** Closes the editor and returns to the saved board. */
    private void finish() {
        editing = false;
        store.setDraft(null);
        selected = -1;
        layout = DashboardLayout.parse(store.layout());
        chrome();
        board.rebuild();
    }

    /** Records the current draft for recovery after the dashboard closes. */
    private void draftChanged() {
        if (editing) {
            store.setDraft(layout.encode());
        }
    }

    /**
     * Returns whether the widget editor is open; Back then saves or discards instead of reaching the game.
     *
     * @return True while editing.
     */
    boolean editing() {
        return editing;
    }

    /**
     * Handles Back: while editing, asks whether to save, discard or continue.
     *
     * @return True when the dashboard consumed Back.
     */
    boolean back() {
        if (!editing) {
            return false;
        }
        DashboardTextCatalog text = source.text();
        String[] options = {text.get("SAVE_AND_FINISH"), text.get("DISCARD"), text.get("CONTINUE_EDITING")};
        DashboardUi.choose(theme, text.get("FINISH_EDITING"), options, -1, i -> {
            if (i == 0) {
                save();
            }
            else if (i == 1) {
                finish();
            }
        });
        return true;
    }

    /** Offers the widget types to add. */
    private void catalog() {
        DashboardTextCatalog text = source.text();
        String[] options = new String[TYPES.length];
        for (int i = 0; i < TYPES.length; i++) {
            StringBuilder dimensions = new StringBuilder();
            for (int[] size : DashboardLayout.sizes(TYPES[i])) {
                if (dimensions.length() > 0) {
                    dimensions.append("  ·  ");
                }
                dimensions.append(size[0]).append('×').append(size[1]);
            }
            options[i] = title(text, TYPES[i]) + "  ·  " + dimensions + "\n" + description(text, TYPES[i]);
        }
        DashboardUi.choose(theme, text.get("ADD_WIDGET"), options, -1, i -> {
            DashboardLayout.Item item = layout.add(TYPES[i]);
            if (item == null) {
                DashboardUi.toast(theme, source.text().get("LIMIT_REACHED"));
                return;
            }
            selected = item.id;
            draftChanged();
            board.rebuild();
            board.post(() -> scroll.smoothScrollTo(0, board.rowTop(item.y)));
        });
    }

    /** Offers the layout tools. */
    private void arrange() {
        DashboardTextCatalog text = source.text();
        String[] options = {
            text.get("ALL_SMALL"), text.get("PACK_GRID"), text.get("DEFAULT_LAYOUT"),
            text.get("PLAY_LAYOUT"), text.get("INPUT_LAYOUT"), text.get("CLEAR_LAYOUT"),
        };
        DashboardUi.choose(theme, text.get("ARRANGE"), options, -1, i -> {
            if (i == 0) {
                layout.compact();
            }
            else if (i == 1) {
                layout.pack();
            }
            else if (i == 2) {
                layout = DashboardLayout.defaults();
            }
            else {
                for (DashboardLayout.Item item : new ArrayList<>(layout.items())) {
                    layout.remove(item.id);
                }
                String[] types = new String[0];
                if (i == 3) {
                    types = new String[]{DashboardLayout.SONG, DashboardLayout.SCORE, DashboardLayout.TIMING,
                        DashboardLayout.JUDGMENTS, DashboardLayout.GRAPH};
                }
                else if (i == 4) {
                    types = new String[]{DashboardLayout.CONNECTION, DashboardLayout.SENSORS, DashboardLayout.CLOCK};
                }
                for (String type : types) {
                    layout.add(type);
                }
            }
            selected = -1;
            draftChanged();
            board.rebuild();
            scroll.smoothScrollTo(0, 0);
        });
    }

    /**
     * Offers the actions of one widget.
     *
     * @param id The widget.
     */
    private void options(int id) {
        DashboardLayout.Item item = layout.get(id);
        if (item == null) {
            return;
        }
        select(id);
        DashboardTextCatalog text = source.text();
        String[] options = {
            text.get("RESIZE") + "  ·  " + item.w + " × " + item.h, text.get("MOVE_FORWARD"),
            text.get("MOVE_BACKWARD"), text.get("DUPLICATE"), text.get("DELETE"),
        };
        DashboardUi.choose(theme, title(text, item.type), options, -1, i -> {
            if (i == 0) {
                sizes(id);
                return;
            }
            if (i == 1 || i == 2) {
                if (!layout.moveBy(id, i == 1 ? -1 : 1)) {
                    DashboardUi.toast(theme, source.text().get("MOVE_LIMIT"));
                }
            }
            else if (i == 3) {
                DashboardLayout.Item added = layout.add(item.type);
                if (added != null) {
                    selected = added.id;
                }
                else {
                    DashboardUi.toast(theme, source.text().get("NO_SPACE"));
                }
            }
            else {
                layout.remove(id);
            }
            draftChanged();
            board.rebuild();
        });
    }

    /**
     * Offers the sizes of one widget.
     *
     * @param id The widget.
     */
    private void sizes(int id) {
        DashboardLayout.Item item = layout.get(id);
        if (item == null) {
            return;
        }
        DashboardTextCatalog text = source.text();
        int[][] sizes = DashboardLayout.sizes(item.type);
        String[] names = new String[sizes.length];
        int checked = -1;
        for (int n = 0; n < sizes.length; n++) {
            int[] size = sizes[n];
            String kind = size[0] != size[1] ? "SIZE_WIDE" : size[0] == 4 ? "SIZE_LARGE" : "SIZE_SQUARE";
            names[n] = size[0] + " × " + size[1] + "  ·  " + text.get(kind);
            if (item.w == size[0] && item.h == size[1]) {
                checked = n;
            }
        }
        DashboardUi.choose(theme, text.get("RESIZE"), names, checked, i -> {
            int[] size = sizes[i];
            if (!layout.resizeAndPack(id, size[0], size[1])) {
                DashboardUi.toast(theme, source.text().get("NO_SPACE"));
            }
            draftChanged();
            board.rebuild();
        });
    }

    /**
     * Highlights a widget while editing.
     *
     * @param id The widget.
     */
    private void select(int id) {
        selected = id;
        for (int n = 0; n < board.getChildCount(); n++) {
            board.getChildAt(n).invalidate();
        }
    }

    /**
     * Shows the latest statistics on every tile.
     *
     * @param json The statistics document.
     * @param stale Whether the statistics are older than the stale timeout.
     * @param cover The song cover, or null.
     * @param graph The density graph, or null.
     */
    void update(String json, boolean stale, Bitmap cover, Bitmap graph) {
        String document = json == null ? "{}" : json;
        if (!previousJson.equals(document)) {
            try {
                statsFrame = new JSONObject(document);
            }
            catch (JSONException error) {
                statsFrame = new JSONObject();
            }
            previousJson = document;
        }
        // Immutable for this update: every tile shares one parsed statistics frame.
        for (int i = 0; i < board.getChildCount(); i++) {
            ((Tile) board.getChildAt(i)).content.update(statsFrame, stale, cover, graph);
        }
    }

    @Override
    protected void onAttachedToWindow() {
        super.onAttachedToWindow();
        post(refresh);
        requestApplyInsets();
    }

    @Override
    protected void onDetachedFromWindow() {
        draftChanged();
        removeCallbacks(refresh);
        super.onDetachedFromWindow();
    }

    /** The widget grid of four columns. */
    private final class Board extends ViewGroup {
        /** The overlay paint. */
        private final Paint paint = new Paint(Paint.ANTI_ALIAS_FLAG);
        /** The cell width in pixels. */
        private float cellWidth;
        /** The cell height in pixels. */
        private float cellHeight;
        /** The grid's left offset in pixels. */
        private float gridLeft;
        /** The drop target cell. */
        private int ghostX;
        /** The drop target cell. */
        private int ghostY;
        /** The drop target size. */
        private int ghostW;
        /** The drop target size. */
        private int ghostH;
        /** Whether a drop target is shown. */
        private boolean ghost;
        /** Whether the drop target is valid. */
        private boolean valid;

        /** Creates the grid. */
        Board() {
            super(theme.context);
            setWillNotDraw(false);
            setClipChildren(false);
            setClipToPadding(false);
            setOnLongClickListener(v -> {
                edit(-1);
                return true;
            });
        }

        /**
         * Returns the top of a grid row.
         *
         * @param row The row.
         * @return The top in pixels.
         */
        int rowTop(int row) {
            return Math.round(row * (cellHeight + theme.tileGap));
        }

        /**
         * Returns whether the board consists only of 2×2 tiles in two columns, which may shrink to fit the viewport.
         *
         * @return True for a compact board.
         */
        private boolean compactBoard() {
            List<DashboardLayout.Item> items = layout.items();
            if (items.isEmpty() || layout.rows() != 2 * ((items.size() + 1) / 2)) {
                return false;
            }
            for (DashboardLayout.Item item : items) {
                if (item.w != 2 || item.h != 2 || (item.x != 0 && item.x != 2) || item.y % 2 != 0) {
                    return false;
                }
            }
            return true;
        }

        /** Recreates every tile from the layout. */
        void rebuild() {
            removeAllViews();
            ghost = false;
            for (DashboardLayout.Item item : layout.items()) {
                addView(new Tile(item));
            }
            requestLayout();
            invalidate();
            source.refresh(DashboardView.this);
        }

        @Override
        protected void onMeasure(int widthSpec, int heightSpec) {
            int gap = theme.tileGap;
            int width = MeasureSpec.getSize(widthSpec);
            cellWidth = Math.max(1, (width - gap * 3) / 4f);
            gridLeft = 0;
            // Recover the last whole row when only a small width reduction is needed. Editing and deliberately
            // spaced layouts keep their normal cell geometry.
            if (!editing && compactBoard() && viewportHeight > 0) {
                float fitCell = (viewportHeight - 2 - (layout.rows() - 1) * gap) / (float) layout.rows();
                float fitWidth = fitCell * 4 + gap * 3;
                if (fitCell < cellWidth && fitWidth >= width * .88f && fitCell * 2 + gap >= theme.minimumTileSide * 2) {
                    cellWidth = fitCell;
                    gridLeft = (width - fitWidth) / 2;
                }
            }
            cellHeight = cellWidth;
            for (int i = 0; i < getChildCount(); i++) {
                Tile tile = (Tile) getChildAt(i);
                DashboardLayout.Item item = layout.get(tile.id);
                tile.measure(
                    MeasureSpec.makeMeasureSpec(Math.round(item.w * cellWidth + (item.w - 1) * gap), MeasureSpec.EXACTLY),
                    MeasureSpec.makeMeasureSpec(Math.round(item.h * cellHeight + (item.h - 1) * gap), MeasureSpec.EXACTLY));
            }
            int rows = Math.max(editing ? 5 : 1, layout.rows() + (editing ? 4 : 0));
            setMeasuredDimension(width, Math.max(MeasureSpec.getSize(heightSpec), rowTop(rows) - gap));
        }

        @Override
        protected void onLayout(boolean changed, int l, int t, int r, int b) {
            for (int i = 0; i < getChildCount(); i++) {
                Tile tile = (Tile) getChildAt(i);
                DashboardLayout.Item item = layout.get(tile.id);
                int x = Math.round(gridLeft + item.x * (cellWidth + theme.tileGap));
                int y = rowTop(item.y);
                tile.layout(x, y, x + tile.getMeasuredWidth(), y + tile.getMeasuredHeight());
            }
        }

        @Override
        protected void onDraw(Canvas canvas) {
            super.onDraw(canvas);
            if (editing) {
                paint.setColor(theme.gridDot);
                for (float y = cellHeight / 2; y < getHeight(); y += cellHeight + theme.tileGap) {
                    for (float x = gridLeft + cellWidth / 2; x < getWidth() - gridLeft; x += cellWidth + theme.tileGap) {
                        canvas.drawCircle(x, y, theme.selectedStroke, paint);
                    }
                }
            }
            if (getChildCount() == 0) {
                paint.setColor(theme.muted);
                paint.setTypeface(theme.typeface);
                paint.setTextSize(theme.labelTextSize * 1.25f);
                paint.setTextAlign(Paint.Align.CENTER);
                String message = source.text().get("EMPTY_HINT");
                float width = paint.measureText(message);
                float available = getWidth() - 2 * theme.spacing;
                if (width > available) {
                    paint.setTextSize(paint.getTextSize() * available / width);
                }
                canvas.drawText(message, getWidth() / 2f, theme.tileTitleHeight * 2.5f, paint);
            }
        }

        @Override
        protected void dispatchDraw(Canvas canvas) {
            super.dispatchDraw(canvas);
            if (!ghost) {
                return;
            }
            float left = gridLeft + ghostX * (cellWidth + theme.tileGap);
            RectF target = new RectF(left, rowTop(ghostY), left + ghostW * cellWidth + (ghostW - 1) * theme.tileGap,
                rowTop(ghostY) + ghostH * cellHeight + (ghostH - 1) * theme.tileGap);
            paint.setStyle(Paint.Style.FILL);
            paint.setColor(valid ? theme.dropValid : theme.dropInvalid);
            canvas.drawRoundRect(target, theme.cardRadius, theme.cardRadius, paint);
            paint.setStyle(Paint.Style.STROKE);
            paint.setStrokeWidth(theme.selectedStroke);
            paint.setColor(valid ? theme.accent : theme.error);
            canvas.drawRoundRect(target, theme.cardRadius, theme.cardRadius, paint);
            paint.setStyle(Paint.Style.FILL);
        }

        /**
         * Shows the drop target of a drag or resize gesture.
         *
         * @param id The dragged widget.
         * @param x The target column.
         * @param y The target row.
         * @param w The target width.
         * @param h The target height.
         * @param resizing Whether the gesture resizes the widget.
         */
        void propose(int id, int x, int y, int w, int h, boolean resizing) {
            ghost = true;
            ghostX = x;
            ghostY = y;
            ghostW = w;
            ghostH = h;
            DashboardLayout test = layout.copy();
            valid = resizing ? test.resizeAndPack(id, w, h) : test.move(id, x, y);
            if (valid && resizing) {
                DashboardLayout.Item target = test.get(id);
                ghostX = target.x;
                ghostY = target.y;
            }
            invalidate();
        }
    }

    /** One widget tile: title band, content and the editor's drag and resize handles. */
    private final class Tile extends FrameLayout {
        /** The widget. */
        final int id;
        /** The widget content. */
        final DashboardWidget content;
        /** The handle paint. */
        private final Paint pen = new Paint(Paint.ANTI_ALIAS_FLAG);
        /** The gesture start. */
        private float downX;
        /** The gesture start. */
        private float downY;
        /** The latest pointer position. */
        private float rawX;
        /** The latest pointer position. */
        private float rawY;
        /** The scroll position at the gesture start. */
        private int initialScroll;
        /** Whether a drag is in progress. */
        private boolean dragging;
        /** Whether the gesture resizes the widget. */
        private boolean resizing;
        /** A reusable screen location. */
        private final int[] scrollLocation = new int[2];

        /** Scrolls the board while a drag rests near its top or bottom edge. */
        private final Runnable edgeScroll = new Runnable() {
            @Override
            public void run() {
                if (!dragging || !isAttachedToWindow()) {
                    return;
                }
                scroll.getLocationOnScreen(scrollLocation);
                float y = rawY - scrollLocation[1];
                int before = scroll.getScrollY();
                int zone = theme.tileTitleHeight * 2;
                if (y < zone) {
                    scroll.scrollBy(0, -theme.tilePadding);
                }
                else if (y > scroll.getHeight() - zone) {
                    scroll.scrollBy(0, theme.tilePadding);
                }
                if (before != scroll.getScrollY()) {
                    updateGesture();
                }
                postDelayed(this, 32);
            }
        };

        /**
         * Creates a tile.
         *
         * @param item The widget.
         */
        Tile(DashboardLayout.Item item) {
            super(theme.context);
            id = item.id;
            DashboardTextCatalog text = source.text();
            setWillNotDraw(false);
            setBackground(new CardSkin(id));
            setElevation(editing && selected == id ? theme.selectedStroke * 1.5f : theme.stroke);
            TextView label = (TextView) DashboardUi.inflate(theme, R.layout.android_controller_dashboard_tile_title, this);
            label.setText(title(text, item.type));
            LayoutParams titleParams = new LayoutParams(-1, theme.tileTitleHeight);
            titleParams.leftMargin = theme.tilePadding;
            titleParams.rightMargin = editing ? theme.tileTitleHeight * 2 : theme.tilePadding;
            addView(label, titleParams);
            content = new DashboardWidget(theme.context, item.type, source, theme);
            content.setGridSize(item.w, item.h);
            LayoutParams body = new LayoutParams(-1, -1);
            body.setMargins(theme.tilePadding, theme.tileTitleHeight, theme.tilePadding, theme.tilePadding);
            addView(content, body);
            setFocusable(true);
            setClickable(true);
            setContentDescription(text.format("A11Y_WIDGET_POSITION", title(text, item.type), item.w, item.h));
            setOnLongClickListener(v -> {
                edit(id);
                performHapticFeedback(HapticFeedbackConstants.LONG_PRESS);
                return true;
            });
            setOnClickListener(v -> {
                if (editing) {
                    options(id);
                }
            });
            String editLabel = text.get("A11Y_EDIT");
            setAccessibilityDelegate(new View.AccessibilityDelegate() {
                @Override
                public void onInitializeAccessibilityNodeInfo(View host, AccessibilityNodeInfo info) {
                    super.onInitializeAccessibilityNodeInfo(host, info);
                    info.addAction(new AccessibilityNodeInfo.AccessibilityAction(AccessibilityNodeInfo.ACTION_LONG_CLICK, editLabel));
                }
            });
        }

        /** Updates the drop target of the current drag or resize gesture. */
        private void updateGesture() {
            DashboardLayout.Item item = layout.get(id);
            if (item == null) {
                return;
            }
            float dx = rawX - downX;
            float dy = rawY - downY + scroll.getScrollY() - initialScroll;
            setAlpha(.65f);
            setElevation(theme.selectedStroke * 3);
            float cellX = board.cellWidth + theme.tileGap;
            float cellY = board.cellHeight + theme.tileGap;
            if (resizing) {
                int[] size = DashboardLayout.nearestSize(item.type, item.w + dx / cellX, item.h + dy / cellY);
                board.propose(id, item.x, item.y, size[0], size[1], true);
                return;
            }
            int x = Math.max(0, Math.min(DashboardLayout.COLS - item.w, item.x + Math.round(dx / cellX)));
            int y = Math.max(0, Math.min(DashboardLayout.MAX_ROWS - item.h, item.y + Math.round(dy / cellY)));
            board.propose(id, x, y, item.w, item.h, false);
            setTranslationX(dx);
            setTranslationY(dy);
        }

        @Override
        public boolean onInterceptTouchEvent(MotionEvent event) {
            return editing || super.onInterceptTouchEvent(event);
        }

        @Override
        public boolean onTouchEvent(MotionEvent event) {
            if (!editing) {
                return super.onTouchEvent(event);
            }
            DashboardLayout.Item item = layout.get(id);
            if (item == null) {
                return true;
            }
            switch (event.getActionMasked()) {
                case MotionEvent.ACTION_DOWN:
                    removeCallbacks(edgeScroll);
                    select(id);
                    rawX = event.getRawX();
                    downX = rawX;
                    rawY = event.getRawY();
                    downY = rawY;
                    initialScroll = scroll.getScrollY();
                    dragging = false;
                    float handle = theme.tileTitleHeight;
                    resizing = event.getX() > getWidth() - handle && event.getY() > getHeight() - handle;
                    getParent().requestDisallowInterceptTouchEvent(true);
                    return true;
                case MotionEvent.ACTION_MOVE:
                    rawX = event.getRawX();
                    rawY = event.getRawY();
                    float dx = rawX - downX;
                    float dy = rawY - downY + scroll.getScrollY() - initialScroll;
                    if (!dragging && Math.hypot(dx, dy) < ViewConfiguration.get(getContext()).getScaledTouchSlop()) {
                        return true;
                    }
                    if (!dragging) {
                        dragging = true;
                        post(edgeScroll);
                    }
                    updateGesture();
                    return true;
                case MotionEvent.ACTION_UP:
                    removeCallbacks(edgeScroll);
                    getParent().requestDisallowInterceptTouchEvent(false);
                    if (dragging) {
                        boolean done = board.valid && (resizing
                            ? layout.resizeAndPack(id, board.ghostW, board.ghostH)
                            : layout.move(id, board.ghostX, board.ghostY));
                        if (!done) {
                            DashboardUi.toast(theme, source.text().get("DROP_HINT"));
                        }
                        draftChanged();
                        board.rebuild();
                    }
                    else {
                        performClick();
                    }
                    return true;
                case MotionEvent.ACTION_CANCEL:
                    removeCallbacks(edgeScroll);
                    dragging = false;
                    resizing = false;
                    getParent().requestDisallowInterceptTouchEvent(false);
                    setAlpha(1);
                    setElevation(theme.stroke);
                    setTranslationX(0);
                    setTranslationY(0);
                    board.ghost = false;
                    board.invalidate();
                    return true;
                default:
                    return true;
            }
        }

        @Override
        public boolean performClick() {
            return super.performClick();
        }

        @Override
        protected void onDetachedFromWindow() {
            removeCallbacks(edgeScroll);
            super.onDetachedFromWindow();
        }

        @Override
        protected void dispatchDraw(Canvas canvas) {
            super.dispatchDraw(canvas);
            if (!editing) {
                return;
            }
            pen.setColor(theme.accent);
            pen.setStrokeWidth(theme.selectedStroke);
            pen.setStrokeCap(Paint.Cap.ROUND);
            float inset = theme.tilePadding;
            float r = getWidth() - inset;
            float b = getHeight() - inset;
            canvas.drawLine(r - inset, b, r, b - inset, pen);
            canvas.drawLine(r - inset / 2, b, r, b - inset / 2, pen);
            DashboardLayout.Item item = layout.get(id);
            if (item != null) {
                pen.setTypeface(theme.typeface);
                pen.setTextSize(theme.hintTextSize);
                pen.setTextAlign(Paint.Align.RIGHT);
                canvas.drawText(item.w + "×" + item.h, getWidth() - inset, theme.tileTitleHeight * .63f, pen);
            }
        }
    }

    /** The tile background: a filled card with an outline and a stitched inset. */
    private final class CardSkin extends Drawable {
        /** The card paint. */
        private final Paint paint = new Paint(Paint.ANTI_ALIAS_FLAG);
        /** The stitch dash effect. */
        private final DashPathEffect stitch = new DashPathEffect(new float[]{theme.stitchDash, theme.stitchDash}, 0);
        /** The widget the card belongs to. */
        private final int id;

        /**
         * Creates the background.
         *
         * @param id The widget.
         */
        CardSkin(int id) {
            this.id = id;
        }

        @Override
        public void draw(Canvas canvas) {
            boolean highlighted = editing && selected == id;
            Rect b = getBounds();
            float r = theme.cardRadius;
            paint.setStyle(Paint.Style.FILL);
            paint.setColor(theme.cardFill);
            canvas.drawRoundRect(b.left, b.top, b.right, b.bottom, r, r, paint);
            paint.setStyle(Paint.Style.STROKE);
            float stroke = highlighted ? theme.selectedStroke : theme.stroke;
            paint.setStrokeWidth(stroke);
            paint.setColor(highlighted ? theme.accent : theme.cardStroke);
            canvas.drawRoundRect(b.left + stroke, b.top + stroke, b.right - stroke, b.bottom - stroke, r, r, paint);
            paint.setColor(theme.cardStitch);
            paint.setStrokeWidth(theme.stroke);
            paint.setPathEffect(stitch);
            float inset = theme.stitchInset;
            float inner = Math.max(0, r - inset);
            canvas.drawRoundRect(b.left + inset, b.top + inset, b.right - inset, b.bottom - inset, inner, inner, paint);
            paint.setPathEffect(null);
        }

        @Override
        public void setAlpha(int alpha) {
        }

        @Override
        public void setColorFilter(ColorFilter filter) {
        }

        @Override
        public int getOpacity() {
            return PixelFormat.TRANSLUCENT;
        }
    }
}
