// Converted from Assets/Resources/Rendering/TouchRadius.shader. Each instance is one Unity contact quad.
shader_type canvas_item;
render_mode unshaded, blend_premul_alpha;

uniform vec4 sensor_groups[64];
varying vec4 sample_geometry;
varying vec4 sample_groups;
varying vec2 sample_target;

void vertex() {
    sample_geometry = vec4(VERTEX * INSTANCE_CUSTOM.x, INSTANCE_CUSTOM.yz);
    sample_groups = sensor_groups[INSTANCE_ID];
    sample_target = vec2(mod(INSTANCE_CUSTOM.w, 2.0), floor(INSTANCE_CUSTOM.w / 2.0));
}

void fragment() {
    vec2 p = sample_geometry.xy;
    float radius = sample_geometry.z;
    float r = length(p);
    float pixel = max(length(dFdx(p)), 0.0001);
    float width = max(0.012, pixel);
    float button = sample_target.x;
    float sensor = sample_target.y;
    vec3 tint = mix(vec3(0.70, 0.76, 0.84), vec3(0.06, 0.89, 1.0), sensor);
    tint = mix(tint, vec3(1.0, 0.47, 0.07), button);

    // Solid base circle and distinct centre silhouettes, even for point-only input.
    float marker = mix(r, (abs(p.x) + abs(p.y)) * 0.76, button) - 3.1 * width;
    float ring = radius > 0.0 ? abs(r - radius) - width : 1.0;
    float ink = min(ring, marker);
    // A negative distance marks a hit. Find only the rings under this pixel.
    vec4 groups = sample_groups;
    float groupE = sample_geometry.w;
    vec4 distances = abs(r - abs(groups));
    float distanceE = abs(r - abs(groupE));
    float nearest = min(min(distances.x, distances.y), min(distances.z, distances.w));
    nearest = min(nearest, distanceE);
    float dashes = 1.0;
    vec3 accent = tint;
    if (nearest < 3.5 * width && r > pixel)
    {
        // Split a shared circumference in A-E order. Gaps reveal the solid base
        // even when all five groups have exactly the same reach as the base.
        vec4 matches = step(distances, vec4(nearest + 0.0001)) * step(0.0001, abs(groups));
        float matchE = step(distanceE, nearest + 0.0001) * step(0.0001, abs(groupE));
        float count = dot(matches, vec4(1, 1, 1, 1)) + matchE;
        if (count > 0.0)
        {
            float turns = atan(p.x, p.y) * 0.159154943;
            float repeats = count == 1.0 ? 12.0 : 4.0;
            // Keep short arcs legible on small circles and low-resolution displays.
            float reach = (dot(matches, abs(groups)) + matchE * abs(groupE)) / count;
            repeats = min(repeats, max(1.0, floor(reach * 0.5 / (count * pixel) + 0.5)));
            float sector = fract(turns * repeats) * count;
            float selected;
            if (sector < matches.x)
            {
                accent = vec3(1.0, 0.06, 0.12);
                selected = groups.x;
            }
            else if (sector < matches.x + matches.y)
            {
                accent = vec3(0.06, 0.32, 1.0);
                selected = groups.y;
            }
            else if (sector < matches.x + matches.y + matches.z)
            {
                accent = vec3(0.15, 1.0, 0.18);
                selected = groups.z;
            }
            else if (sector < count - matchE)
            {
                accent = vec3(1.0, 0.84, 0.04);
                selected = groups.w;
            }
            else
            {
                accent = vec3(0.68, 0.12, 1.0);
                selected = groupE;
            }
            float arcLength = 6.2831853 * abs(selected) / (repeats * count);
            float arcEdge = (abs(fract(sector) - 0.5) - 0.34) * arcLength;
            float thickness = selected < 0.0 ? 1.65 * width : width;
            dashes = max(nearest - thickness, arcEdge);
        }
    }

    // A dark keyline keeps both rings visible over bright charts and sensor highlights.
    float stroke = min(ink, dashes);
    float outline = clamp(0.5 + (width - stroke) / pixel, 0.0, 1.0);
    float foreground = clamp(0.5 - stroke / pixel, 0.0, 1.0);
    float dash = clamp(0.5 - dashes / pixel, 0.0, 1.0);
    vec3 color = mix(tint, accent, dash);
    // Premultiply each coverage band so partially covered outline pixels stay dark.
    float border = (outline - foreground) * 0.76;
    float fill = clamp((radius - r) / pixel, 0.0, 1.0) * 0.12 * (1.0 - outline);
    vec3 rgb = color * foreground + vec3(0.015, 0.03, 0.08) * border + tint * fill;
    COLOR = vec4(rgb, foreground + border + fill);
}
