// UGUI clipping follows the Unity 6000.3.17f1 built-in UI shader.
// Source: https://download.unity3d.com/download_unity/cf0352b38e81/builtin_shaders-6000.3.17f1.zip
/*
Copyright (c) 2016 Unity Technologies

Permission is hereby granted, free of charge, to any person obtaining a copy of
this software and associated documentation files (the "Software"), to deal in
the Software without restriction, including without limitation the rights to
use, copy, modify, merge, publish, distribute, sublicense, and/or sell copies
of the Software, and to permit persons to whom the Software is furnished to do
so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
*/

// Converted from List/CoverDecorationGlass.shader and GlassSurfaceLighting.hlsl.
shader_type canvas_item;
render_mode unshaded, blend_premul_alpha;
uniform sampler2D back_buffer : hint_screen_texture, repeat_disable, filter_linear;
uniform vec4 _ShapeUvTransform;
uniform float _Radius;
uniform float _BevelWidth;
uniform float _HighlightStrength;
uniform float _Refraction;
uniform float _Transmission;
uniform vec4 _ShadowColor : source_color;
uniform vec4 _ShadowOffset;
uniform float _ShadowSoftness;
uniform vec4 capture_x;
uniform vec4 capture_y;
uniform vec4 capture_bounds;
uniform vec2 inlay;
const float _MajUiButtonBlurReady = 1.0;
varying vec4 tint;

void vertex() {
    tint = COLOR;
}

float saturate(float value) {
    return clamp(value, 0.0, 1.0);
}

vec3 saturate_rgb(vec3 value) {
    return clamp(value, vec3(0.0), vec3(1.0));
}

float MajGlassMaterialDepth(vec3 baseColor)
{
    float luminance = dot(baseColor, vec3(0.2126, 0.7152, 0.0722));
    return 1.0 - smoothstep(0.55, 0.90, luminance);
}
vec3 MajApplyGlassSurfaceLighting(vec3 surface, float insideDistance, vec2 distanceGradient,
    float normalizedDepth, float normalizedHeight, float reflectionWidth,
    float materialDepth, float strength, bool isPanel, bool isPeripheralLens)
{
    float height = clamp(normalizedHeight, -1.0, 1.0);
    float shade;
    float reflection;
    float contourReflection = 0.28 + 0.28 * height * height;
    if (isPeripheralLens)
    {
        float colorDepth = normalizedDepth * 2.0;
        float bodyDepth = smoothstep(0.035, 0.80, colorDepth);
        float rimShoulder = 1.0 - smoothstep(0.035, 0.40, colorDepth);
        shade = mix(0.02, 0.16 + 0.045 * materialDepth, bodyDepth);
        reflection = (0.26 + 0.14 * materialDepth) * rimShoulder;
        contourReflection = 0.56;
    }
    else if (isPanel)
    {
        float upperEdge = smoothstep(0.8, 1.0, height);
        float lowerEdge = smoothstep(0.8, 1.0, -height);
        float edge = 1.0 - smoothstep(0.0, 0.2, normalizedDepth);
        shade = 0.015 + 0.015 * materialDepth + 0.035 * materialDepth * lowerEdge;
        reflection = (0.070 + 0.100 * materialDepth) * upperEdge + 0.045 * lowerEdge
            + 0.040 * edge;
    }
    else
    {
        float upper = max(height, 0.0);
        float lower = max(-height, 0.0);
        float center = 1.0 - height * height;
        shade = 0.012 + (0.030 + 0.025 * materialDepth) * center
            + 0.105 * materialDepth * lower;
        float faceReflection = (0.050 + 0.140 * materialDepth) * upper * upper
            + 0.025 * lower * lower;
        float broad = 1.0 - smoothstep(0.0, 0.45, normalizedDepth);
        reflection = faceReflection + broad * (0.120 + 0.080 * materialDepth)
            * (0.25 + 0.75 * height * height);
    }
    float fineWidth = reflectionWidth * 1.15;
    float footprintRadius = 0.25 * (abs(distanceGradient.x) + abs(distanceGradient.y));
    if (fineWidth > 0.0 && abs(insideDistance) < fineWidth + footprintRadius)
    {
        vec2 footprint = 0.25 * vec2(distanceGradient.x + distanceGradient.y,
            distanceGradient.x - distanceGradient.y);
        vec4 sampleDistance = insideDistance + vec4(footprint.x, -footprint.x, footprint.y, -footprint.y);
        vec4 profile = 1.0 - smoothstep(0.0, 1.0, abs(sampleDistance) / fineWidth);
        reflection += dot(profile, vec4(0.25, 0.25, 0.25, 0.25)) * contourReflection;
    }
    surface *= 1.0 - saturate(shade * strength);
    return surface + saturate_rgb(1.0 - surface) * saturate(reflection * strength);
}

void fragment() {
    vec4 artwork = texture(TEXTURE, UV);
    vec3 fill = artwork.rgb * tint.rgb;
    vec2 circlePosition = vec2(UV.x, 1.0 - UV.y) * _ShapeUvTransform.xy + _ShapeUvTransform.zw - 0.5;
    float distanceToCenter = length(circlePosition);
    vec2 radialGradient = vec2(dFdx(distanceToCenter), dFdy(distanceToCenter));
    float aa = max(abs(radialGradient.x) + abs(radialGradient.y), 0.00001) * 0.5;
    vec2 normal = circlePosition / max(distanceToCenter, 0.00001);
    vec2 screenUV = SCREEN_UV;
    vec2 shapeDx = dFdx(circlePosition);
    vec2 shapeDy = dFdy(circlePosition);
    vec2 screenDx = dFdx(screenUV);
    vec2 screenDy = dFdy(screenUV);
    float bodyAlpha = artwork.a;
    float inlayCoverage = 0.0;
    if (inlay.x > 0.0)
    {
        inlayCoverage = (1.0 - smoothstep(inlay.x - aa, inlay.x + aa, distanceToCenter)) * saturate(inlay.y);
    }
    float bodyCoverage = 1.0 - smoothstep(_Radius - aa, _Radius + aa, distanceToCenter);
    float innerRadius = max(_Radius - _BevelWidth, 0.0);
    float innerCoverage = smoothstep(innerRadius - aa, innerRadius + aa, distanceToCenter);
    bodyAlpha *= bodyCoverage * innerCoverage;
    if (_MajUiButtonBlurReady < 0.5)
    {
        bodyAlpha *= 1.0 - inlayCoverage;
    }
    float shadowDistance = length(circlePosition + _ShadowOffset.xy);
    float shadowWidth = max(_ShadowSoftness, max(fwidth(shadowDistance), 0.00001));
    float shadowOnset = smoothstep(0.0, shadowWidth * 0.5, distanceToCenter - _Radius);
    float shadowAlpha = _ShadowColor.a * shadowOnset
        * (1.0 - smoothstep(_Radius, _Radius + shadowWidth, shadowDistance)) * (1.0 - bodyCoverage);
    if (bodyAlpha + shadowAlpha <= 0.0)
    {
        discard;
    }
    if (_MajUiButtonBlurReady > 0.5 && bodyAlpha > 0.0)
    {
        vec2 sampleUV = screenUV;
        float determinant = shapeDx.x * shapeDy.y - shapeDx.y * shapeDy.x;
        if (bodyCoverage >= 1.0 && abs(determinant) > 1e-12)
        {
            float t = saturate((_Radius - distanceToCenter) / _BevelWidth);
            float lens = 4.0 * t * (1.0 - t);
            vec2 offset = -normal * (_Refraction * lens * lens);
            float inverseDeterminant = 1.0 / determinant;
            vec2 pixelOffset = vec2(shapeDy.y * offset.x - shapeDy.x * offset.y,
                shapeDx.x * offset.y - shapeDx.y * offset.x) * inverseDeterminant;
            sampleUV += screenDx * pixelOffset.x + screenDy * pixelOffset.y;
        }
        if (capture_x.w > 0.5)
        {
            vec3 position = vec3(sampleUV, 1.0);
            vec2 circle = vec2(dot(position, capture_x.xyz), dot(position, capture_y.xyz));
            float squaredRadius = dot(circle, circle);
            float safeRadius = capture_bounds.z;
            if (squaredRadius > safeRadius * safeRadius)
            {
                sampleUV = capture_bounds.xy + (sampleUV - capture_bounds.xy)
                    * (safeRadius * inversesqrt(squaredRadius));
            }
        }
        vec4 captured = textureLod(back_buffer, sampleUV, 0.0);
        vec3 backdrop = captured.rgb;
        if (capture_x.w > 0.5)
        {
            backdrop = saturate_rgb(backdrop / max(captured.a, 1.0 / 255.0));
        }
        float transmission = mix(_Transmission, 1.0, inlayCoverage);
        fill = mix(fill, backdrop * fill, transmission);
    }
    float materialDepth = MajGlassMaterialDepth(artwork.rgb * tint.rgb);
    fill = MajApplyGlassSurfaceLighting(fill, _Radius - distanceToCenter, radialGradient,
        max(_Radius - distanceToCenter, 0.0) / max(_BevelWidth, 0.00001),
        circlePosition.y / max(_Radius, 0.00001),
        0.0, materialDepth, max(_HighlightStrength, 0.0), false, false);
    float foregroundAlpha = saturate(bodyAlpha);
    vec4 color = vec4(fill * bodyAlpha + _ShadowColor.rgb * shadowAlpha,
        foregroundAlpha + shadowAlpha);
    color *= saturate(tint.a);
    COLOR = color;
}
