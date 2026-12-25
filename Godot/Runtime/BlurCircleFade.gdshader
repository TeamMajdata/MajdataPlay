// Converted from Assets/Rendering/Shaders/UI/BlurCircleFade_Gaussian.shader.
shader_type canvas_item;
render_mode unshaded;
uniform float _BlurSize;
uniform float _BlurStrength;
uniform vec2 _CircleCenter;
uniform float _CircleRadius;
uniform float _CircleSoftness;
uniform float _FadeStartY;
uniform float _FadeEndY;
varying vec4 tint;

void vertex() {
    tint = COLOR;
}

float saturate(float value) {
    return clamp(value, 0.0, 1.0);
}

void fragment()
{
    vec2 uv = UV;

    vec2 texel = TEXTURE_PIXEL_SIZE * _BlurSize;

    // Keep UV offsets, normalized weights and mask evaluation in float; the color accumulator is already half.
    // normalized gaussian weights
    float w00 = 0.05 / 0.72;
    float w01 = 0.09 / 0.72;
    float w02 = 0.05 / 0.72;

    float w10 = 0.09 / 0.72;
    float w11 = 0.16 / 0.72;
    float w12 = 0.09 / 0.72;

    float w20 = 0.05 / 0.72;
    float w21 = 0.09 / 0.72;
    float w22 = 0.05 / 0.72;

    vec4 sum = vec4(0.0);

    sum += texture(TEXTURE, uv + texel * vec2(-1, -1)) * w00;
    sum += texture(TEXTURE, uv + texel * vec2( 0, -1)) * w01;
    sum += texture(TEXTURE, uv + texel * vec2( 1, -1)) * w02;

    sum += texture(TEXTURE, uv + texel * vec2(-1,  0)) * w10;
    sum += texture(TEXTURE, uv)                         * w11;
    sum += texture(TEXTURE, uv + texel * vec2( 1,  0)) * w12;

    sum += texture(TEXTURE, uv + texel * vec2(-1,  1)) * w20;
    sum += texture(TEXTURE, uv + texel * vec2( 0,  1)) * w21;
    sum += texture(TEXTURE, uv + texel * vec2( 1,  1)) * w22;

    vec4 baseCol = texture(TEXTURE, uv);
    vec4 blurCol = mix(baseCol, sum, _BlurStrength);

    // circle mask
    float dist = distance(vec2(uv.x, 1.0 - uv.y), _CircleCenter);
    float circleMask = saturate(1.0 - smoothstep(_CircleRadius, _CircleRadius + _CircleSoftness, dist));

    // bottom fade
    float fadeMask = saturate((1.0 - uv.y - _FadeEndY) / max(0.0001, (_FadeStartY - _FadeEndY)));

    float finalMask = circleMask * fadeMask;

    vec4 col = blurCol * tint;
    col.rgb *= finalMask;
    col.a *= finalMask;

    COLOR = col;
}
