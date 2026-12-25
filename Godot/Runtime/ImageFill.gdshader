// Unity Image.FillMethod.Horizontal (left origin) and Radial360 (clockwise from the top).
shader_type canvas_item;

uniform float amount : hint_range(0.0, 1.0) = 0.0;
uniform bool radial = false;
uniform vec2 extent = vec2(1.0);
varying vec2 local_position;

void vertex() {
    local_position = VERTEX / extent - vec2(0.5);
}

void fragment() {
    float progress = UV.x;
    if (radial) {
        progress = fract(atan(local_position.x, -local_position.y) / TAU + 1.0);
    }
    if (amount <= 0.0 || progress > amount) {
        discard;
    }
}
