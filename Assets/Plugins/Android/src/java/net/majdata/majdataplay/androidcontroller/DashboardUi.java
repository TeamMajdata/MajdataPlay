package net.majdata.majdataplay.androidcontroller;

import android.app.AlertDialog;
import android.graphics.Bitmap;
import android.graphics.BitmapFactory;
import android.graphics.Canvas;
import android.graphics.ColorFilter;
import android.graphics.Paint;
import android.graphics.Path;
import android.graphics.PixelFormat;
import android.graphics.Rect;
import android.graphics.drawable.Drawable;
import android.text.TextUtils;
import android.view.LayoutInflater;
import android.view.View;
import android.view.ViewGroup;
import android.view.accessibility.AccessibilityNodeInfo;
import android.widget.TextView;
import android.widget.Toast;

import java.util.function.IntConsumer;

import net.majdata.majdataplay.androidcontroller.dashboard.R;

/** Small view helpers shared by the dashboard views. Every visual value comes from {@link DashboardTheme}. */
final class DashboardUi {
    /** The idle artwork decoded once per process, or null before the first use. */
    private static Bitmap idleArtwork;
    /** Whether decoding the idle artwork was attempted. */
    private static boolean idleArtworkLoaded;

    private DashboardUi() {
    }

    /**
     * Inflates a dashboard action from its layout template.
     *
     * @param theme The dashboard theme.
     * @param parent The parent the action will join; it is not attached.
     * @param primary Whether to use the primary action style.
     * @param label The localized label, also used as content description.
     * @param action Runs on click.
     * @return The action view.
     */
    static TextView action(DashboardTheme theme, ViewGroup parent, boolean primary, String label, Runnable action) {
        int layout = primary
            ? R.layout.android_controller_dashboard_action_primary
            : R.layout.android_controller_dashboard_action_secondary;
        TextView view = (TextView) LayoutInflater.from(theme.context).inflate(layout, parent, false);
        view.setText(label);
        view.setContentDescription(label);
        view.setOnClickListener(v -> action.run());
        buttonRole(view);
        return view;
    }

    /**
     * Inflates a template view.
     *
     * @param theme The dashboard theme.
     * @param layout The layout resource.
     * @param parent The parent the view will join; it is not attached.
     * @return The view.
     */
    static View inflate(DashboardTheme theme, int layout, ViewGroup parent) {
        return LayoutInflater.from(theme.context).inflate(layout, parent, false);
    }

    /**
     * Announces a view as a button to accessibility services.
     *
     * @param view The view.
     */
    static void buttonRole(View view) {
        view.setAccessibilityDelegate(new View.AccessibilityDelegate() {
            @Override
            public void onInitializeAccessibilityNodeInfo(View host, AccessibilityNodeInfo info) {
                super.onInitializeAccessibilityNodeInfo(host, info);
                info.setClassName("android.widget.Button");
            }
        });
    }

    /**
     * Changes a text view's text only when it differs, avoiding a relayout.
     *
     * @param view The text view, or null.
     * @param text The new text.
     */
    static void setText(TextView view, CharSequence text) {
        if (view != null && !TextUtils.equals(view.getText(), text)) {
            view.setText(text);
        }
    }

    /**
     * Shows a short localized message.
     *
     * @param theme The dashboard theme.
     * @param message The localized message.
     */
    static void toast(DashboardTheme theme, String message) {
        Toast.makeText(theme.context, message, Toast.LENGTH_SHORT).show();
    }

    /**
     * Shows a localized list of choices.
     *
     * @param theme The dashboard theme.
     * @param title The localized title.
     * @param options The localized options.
     * @param checked The checked option, or -1 for a plain list.
     * @param chosen Receives the chosen option index.
     */
    static void choose(DashboardTheme theme, String title, String[] options, int checked, IntConsumer chosen) {
        AlertDialog.Builder builder = new AlertDialog.Builder(theme.context).setTitle(title);
        if (checked >= 0) {
            builder.setSingleChoiceItems(options, checked, (dialog, which) -> {
                dialog.dismiss();
                chosen.accept(which);
            });
        }
        else {
            builder.setItems(options, (dialog, which) -> chosen.accept(which));
        }
        builder.show();
    }

    /**
     * Returns the artwork shown while no song is playing.
     *
     * @param theme The dashboard theme.
     * @return The decoded artwork, or null when the theme has none or it cannot be decoded.
     */
    static Bitmap idleArtwork(DashboardTheme theme) {
        if (!idleArtworkLoaded) {
            idleArtworkLoaded = true;
            if (theme.idleArtwork != 0) {
                BitmapFactory.Options options = new BitmapFactory.Options();
                options.inSampleSize = 2;
                idleArtwork = BitmapFactory.decodeResource(theme.context.getResources(), theme.idleArtwork, options);
            }
        }
        return idleArtwork;
    }

    /** The page background: the paper color with a pale pattern of circles, rings and stars. */
    static final class Pattern extends Drawable {
        /** The pattern paint. */
        private final Paint paint = new Paint(Paint.ANTI_ALIAS_FLAG);
        /** The dashboard theme. */
        private final DashboardTheme theme;

        /**
         * Creates the background.
         *
         * @param theme The dashboard theme.
         */
        Pattern(DashboardTheme theme) {
            this.theme = theme;
        }

        @Override
        public void draw(Canvas canvas) {
            Rect bounds = getBounds();
            canvas.drawColor(theme.paper);
            float unit = Math.max(50, bounds.width() / 6f);
            paint.setColor(theme.pattern);
            for (int y = -1; y < bounds.height() / unit + 1; y++) {
                for (int x = -1; x < 7; x++) {
                    shape(canvas, Math.floorMod(x + y * 3, 5), (x + .3f + (y % 2) * .5f) * unit, (y + .25f) * unit, unit);
                }
            }
        }

        /**
         * Draws one pattern shape.
         *
         * @param canvas The canvas.
         * @param kind The shape kind, 0 to 4.
         * @param cx The center x.
         * @param cy The center y.
         * @param unit The pattern cell size.
         */
        private void shape(Canvas canvas, int kind, float cx, float cy, float unit) {
            float radius = unit * .22f;
            paint.setStyle(Paint.Style.FILL);
            if (kind == 0) {
                canvas.drawCircle(cx, cy, radius, paint);
                return;
            }
            if (kind == 1) {
                paint.setStyle(Paint.Style.STROKE);
                paint.setStrokeWidth(unit * .055f);
                canvas.drawCircle(cx, cy, radius, paint);
                return;
            }
            Path path = new Path();
            int count = kind == 2 ? 10 : kind == 3 ? 12 : 6;
            for (int n = 0; n < count; n++) {
                double angle = Math.PI * 2 * n / count - Math.PI / 2;
                float r;
                if (kind == 2) {
                    r = n % 2 == 0 ? radius : radius * .58f;
                }
                else if (kind == 3) {
                    r = n % 3 == 1 ? radius * .22f : radius;
                }
                else {
                    r = n % 3 == 0 ? radius * .18f : radius;
                }
                float px = cx + (float) Math.cos(angle) * r;
                float py = cy + (float) Math.sin(angle) * r;
                if (n == 0) {
                    path.moveTo(px, py);
                }
                else {
                    path.lineTo(px, py);
                }
            }
            path.close();
            canvas.drawPath(path, paint);
        }

        @Override
        public void setAlpha(int alpha) {
        }

        @Override
        public void setColorFilter(ColorFilter filter) {
        }

        @Override
        public int getOpacity() {
            return PixelFormat.OPAQUE;
        }
    }
}
