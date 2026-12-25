// Godot canvas adaptation of Common/Opaque.shader and UI/AtlasCutoff.shader.
shader_type canvas_item;
render_mode unshaded;

uniform bool atlas_cutoff;
uniform float _Cutoff = 0.1;
varying float tint_alpha;

void vertex() {
    tint_alpha = COLOR.a;
}

void fragment() {
    if (atlas_cutoff) {
        if (texture(TEXTURE, UV).a < _Cutoff || tint_alpha < 0.001) {
            discard;
        }
    } else if (COLOR.a < max(_Cutoff, 0.0001)) {
        discard;
    }
    COLOR.a = 1.0;
}
