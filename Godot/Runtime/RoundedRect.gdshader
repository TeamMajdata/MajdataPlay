// Converted from Assets/Rendering/Shaders/UI/RoundedRect.shader.
shader_type canvas_item;
render_mode unshaded;
uniform vec4 corners;
uniform bool opaque;
varying vec2 local_position;

void vertex() {
    local_position = VERTEX;
}

void fragment() {
    vec2 uv = vec2(UV.x, 1.0 - UV.y);
    float w = length(vec2(dFdx(local_position.x), dFdy(local_position.x))) / (length(vec2(dFdx(uv.x), dFdy(uv.x))) + 1e-5);
    float h = length(vec2(dFdx(local_position.y), dFdy(local_position.y))) / (length(vec2(dFdx(uv.y), dFdy(uv.y))) + 1e-5);
    vec2 size = vec2(w, h);
    vec2 halfSize = size * 0.5;

    vec2 p = (uv - 0.5) * size;

    float topRadius = p.x >= 0.0 ? corners.y : corners.x;
    float bottomRadius = p.x >= 0.0 ? corners.w : corners.z;
    float radius = max(p.y >= 0.0 ? topRadius : bottomRadius, 0.0);
    radius = min(radius, min(halfSize.x, halfSize.y));

    vec2 q = abs(p) - (halfSize - radius);
    float dist = length(max(q, 0.0)) + min(max(q.x, q.y), 0.0) - radius;

    float aa = max(length(vec2(dFdx(dist), dFdy(dist))), 1e-3);
    float alpha = 1.0 - smoothstep(-aa, aa, dist);
    if (opaque) {
        if (alpha < 0.5 || COLOR.a < 0.001) {
            discard;
        }
        COLOR.a = 1.0;
    } else {
        COLOR.a *= alpha;
    }
}
