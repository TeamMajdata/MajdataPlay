// Converted from Assets/Rendering/Shaders/Common/RadialMask.shader and TouchHoldMask.mat.
shader_type canvas_item;

varying vec2 dir_local;
varying float progress;

void vertex() {
    dir_local = vec2(VERTEX.x, -VERTEX.y);
    progress = COLOR.a;
    COLOR.a = 1.0;
}

void fragment() {
    vec2 dir = dir_local;
    float currentProgress = progress;
    float softness = 0.005;
    float invertMask = 0.0;
    float isCCW = 0.0;
    if (isCCW > 0.5) dir.x = -dir.x;

    float angle = atan(dir.x, dir.y);

    if (angle < 0.0) angle += PI * 2.0;

    float normalizedAngle = angle / (PI * 2.0);
    float safeSoftness = max(softness, 0.0001);
    float fillEnd = currentProgress * (1.0 + safeSoftness);
    float mask = 1.0 - smoothstep(fillEnd - safeSoftness, fillEnd, normalizedAngle);

    if (invertMask > 0.5)
    {
        mask = 1.0 - mask;
    }

    COLOR.a *= mask;
}
