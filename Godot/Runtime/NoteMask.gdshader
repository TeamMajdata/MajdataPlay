// Converted from Assets/Rendering/Shaders/Notes/Common.shader
// Unity SpriteMask, SpriteMaskInteraction.VisibleOutsideMask on the ring note layers.
shader_type canvas_item;
uniform bool use_mask = false;
varying flat float shine_mode;
uniform sampler2D mask_texture : filter_linear_mipmap, repeat_disable;
uniform float alpha_cutoff;
uniform int alpha_source;
uniform vec2 mask_origin;
uniform vec2 mask_size;
varying vec2 mask_uv;

void vertex() {
    // The original shine variants use white sprite modulation. Carry the instance
    // material in RGB so adjacent canvas primitives can use different materials.
    shine_mode = 0.0;
    if (COLOR.rgb == vec3(0.0, 1.0, 0.0)) {
        shine_mode = 1.0;
    } else if (COLOR.rgb == vec3(0.0, 0.0, 1.0)) {
        shine_mode = 2.0;
    }
    if (shine_mode > 0.5) {
        COLOR.rgb = vec3(1.0);
    }
    vec2 point = (MODEL_MATRIX * vec4(VERTEX, 0.0, 1.0)).xy;
    mask_uv = (point - mask_origin) / max(mask_size, vec2(1.0)) + vec2(0.5);
}

void fragment() {
    if (use_mask && all(greaterThanEqual(mask_uv, vec2(0.0))) && all(lessThanEqual(mask_uv, vec2(1.0)))) {
        vec4 mask = texture(mask_texture, mask_uv);
        // The source masks store identical grayscale channels. Unity derives alpha at import.
        float alpha = alpha_source == 2 ? mask.r : mask.a;
        if (alpha >= alpha_cutoff) {
            discard;
        }
    }
    if (shine_mode > 0.5) {
        vec4 renderTex = COLOR;
        float wave = sin((TIME / 20.0) * 250.0);

        float brightness;
        float contrast;

        if (shine_mode < 1.5)
        {
            // Break
            brightness = 0.95 + max(wave * 0.65, 0.0);
            contrast = 1.0 + min(wave * -0.55, 0.0);
        }
        else
        {
            // Hold
            brightness = 0.95 + abs(wave) * 0.5;
            contrast = 1.0;
        }

        vec3 finalColor = renderTex.rgb * brightness;

        float gray =
            0.2125 * renderTex.r +
            0.7154 * renderTex.g +
            0.0721 * renderTex.b;

        finalColor = mix(
            vec3(gray, gray, gray),
            finalColor,
            1.0
        );

        finalColor = mix(
            vec3(0.5, 0.5, 0.5),
            finalColor,
            contrast
        );

        COLOR = vec4(finalColor, renderTex.a);
    }
}
