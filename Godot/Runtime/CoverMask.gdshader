// Canvas adaptation of Assets/Rendering/Shaders/UI/List/CoverShader.shader.
shader_type canvas_item;

uniform float radius;
uniform float feather;

void fragment() {
    float dist = distance(UV, vec2(0.5));
    float aa = max(fwidth(dist), 0.00001);
    COLOR.a *= 1.0 - smoothstep(radius - feather - aa, radius + aa, dist);
}
