// Converted from Assets/Rendering/Shaders/UI/UICircleOutlineShadow.shader.
shader_type canvas_item;
render_mode unshaded, blend_premul_alpha;
uniform float _Radius;
uniform vec4 _OutlineColor : source_color;
uniform float _OutlineWidth;
uniform vec4 _ShadowColor : source_color;
uniform vec2 _ShadowOffset;
uniform float _ShadowSoftness;
varying vec4 tint;

void vertex() {
    tint = COLOR;
}

float saturate(float value) {
    return clamp(value, 0.0, 1.0);
}

float circleDistance(vec2 uv)
{
    vec2 center = vec2(0.5, 0.5);
    return length(uv - center);
}

void fragment()
{
    vec2 uv = vec2(UV.x, 1.0 - UV.y);

    // UI RGB 只着色主体；整体 Alpha 留到合成后应用，描边和阴影也须一起淡出。
    vec4 col = texture(TEXTURE, UV) * vec4(tint.rgb, 1.0);

    float dist = circleDistance(uv);
    // 圆周位于片元内部，不能只依赖 MSAA 的几何覆盖；过渡宽度随实际像素调整。
    float aa = max(fwidth(dist), 0.00001) * 0.5;

    // ---------- 阴影 ----------
    // 阴影使用偏移后的 UV
    vec2 shadowUV = uv + _ShadowOffset.xy;
    float shadowDist = circleDistance(shadowUV);

    // 保留设计的阴影模糊宽度；零 Softness 也至少有一个像素的稳定过渡。
    float shadowWidth = max(_ShadowSoftness, max(fwidth(shadowDist), 0.00001));
    float shadowMask = 1.0 - smoothstep(_Radius, _Radius + shadowWidth, shadowDist);
    float shadowAlpha = saturate(_ShadowColor.a) * shadowMask;

    // ---------- 圆形裁剪 ----------
    float outlineWidth = max(_OutlineWidth, 0.0);
    float edgeInner = _Radius - outlineWidth * 0.5;
    float edgeOuter = _Radius + outlineWidth * 0.5;

    float insideCoverage = 1.0 - smoothstep(edgeInner - aa, edgeInner + aa, dist);
    float outerCoverage = 1.0 - smoothstep(edgeOuter - aa, edgeOuter + aa, dist);

    // ---------- Outline ----------
    // 两个嵌套圆的覆盖率差就是描边，与主体互补，内接缝不会漏出背景。
    // 不能将两个 smoothstep 相乘：宽度为 0 时仍会留下 s*(1-s) 的假描边。
    float outlineCoverage = outlineWidth > 0.0
        ? max(outerCoverage - insideCoverage, 0.0)
        : 0.0;

    // ---------- 组合 ----------
    // 主体与描边占据互补区域，先合成一层预乘前景，再覆盖到阴影上。
    // 对它们各做一次 Over 会让内边缘的两份 0.5 覆盖只得到 0.75，产生透明接缝。
    float bodyAlpha = saturate(col.a) * insideCoverage;
    float outlineAlpha = saturate(_OutlineColor.a) * outlineCoverage;
    float foregroundAlpha = saturate(bodyAlpha + outlineAlpha);
    vec3 foregroundRGB = col.rgb * bodyAlpha + _OutlineColor.rgb * outlineAlpha;

    float shadowBehind = shadowAlpha * (1.0 - foregroundAlpha);
    vec4 finalCol = vec4(
        foregroundRGB + _ShadowColor.rgb * shadowBehind,
        foregroundAlpha + shadowBehind);

    // 对整层预乘 RGBA 应用一次 UI Alpha，保持颜色与覆盖率同步，避免主体重复衰减。
    finalCol *= saturate(tint.a);

    // 仅丢弃完全透明的尾部；保留圆周 AA 和有效软阴影，不增加纹理采样或 Pass。
    if (finalCol.a <= 0.0)
        discard;

    COLOR = finalCol;
}
