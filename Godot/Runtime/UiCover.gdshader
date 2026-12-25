// Canvas translation of Assets/Rendering/Shaders/UI/List/CoverShader.shader and CoverAlpha.shader.
shader_type canvas_item;
render_mode unshaded;

uniform vec2 _Center;
uniform float _Radius;
uniform float _Feather;
uniform float _Cutoff;
uniform float _Brightness;
uniform bool smooth_cover;
uniform bool msaa;

void fragment() {
    float dist = distance(vec2(UV.x, 1.0 - UV.y), _Center);
    float aa = max(fwidth(dist), 0.00001);
    if (smooth_cover) {
        float half_width = max(aa * 0.5, max(_Feather, 0.0) * 0.5);
        COLOR.a *= 1.0 - smoothstep(_Radius - half_width, _Radius + half_width, dist);
    } else {
        COLOR.a *= 1.0 - smoothstep(_Radius - _Feather - aa, _Radius + aa, dist);
        if (!msaa) {
            if (COLOR.a < max(_Cutoff, 0.00001)) {
                discard;
            }
            COLOR.a = 1.0;
        }
    }
    COLOR.rgb *= _Brightness;
}
