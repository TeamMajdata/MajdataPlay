// Converted from MaimaiColorEffect.shader and Hanabi.mat.
shader_type canvas_item;
varying float _Alpha;
const float _InnerLB = 0.018;
const float _InnerUB = 0.054;
const float _OuterLB = 0.36;
const float _OuterUB = 0.429;
const float _Brightness = 0.5;
const float _Speed = 0.5;
const float _Saturation = 0.506;
vec3 hsb2rgb(vec3 c) {
	vec3 rgb = clamp(abs(mod(c.x * 6.0 + vec3(0.0, 4.0, 2.0), 6.0) - 3.0) - 1.0, 0.0, 1.0);
	rgb = rgb * rgb * (3.0 - 2.0 * rgb);
	return c.z * mix(vec3(1.0, 1.0, 1.0), rgb, c.y);
}

float clamp01(float x, float lb, float ub) {
	return (clamp(x, lb, ub) - lb) / (ub - lb);
}
void vertex() {
    _Alpha = COLOR.a;
}
void fragment() {
    vec4 col = texture(TEXTURE, UV);
    vec2 uv = vec2(UV.x, 1.0 - UV.y);
    float x = uv.x - 0.5;
    float y = uv.y - 0.5;
    float radius = clamp((y * y + x * x) * 4.0, 0.0, 1.0) * _Alpha;
    float alpha = 1.0 * _Alpha * clamp01(radius, _InnerLB, _InnerUB) * clamp01(1.0 - radius, 1.0 - _OuterUB, 1.0 - _OuterLB);
    float angle = atan(y, x);
    angle = angle + step(0.0, -angle) * 3.14159 * 2.0;
    angle = angle / 6.28;
    float hsb_h = ceil(mod(angle * 3.0 + ceil(TIME * _Speed * 5.0) * 0.2, 1.0) * 5.0) / 5.0;
    vec3 color = hsb2rgb(vec3(hsb_h, _Saturation, _Brightness));
    vec3 albedo = col.rgb;
    vec3 diffues = color * albedo;
    COLOR = vec4(diffues, col.a * alpha);
}
