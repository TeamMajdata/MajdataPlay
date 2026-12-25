// Derived from Maj/UI/Default and the official Unity 6000.3.17f1 built-in UI shader.
// Preserves UGUI mask, tint, and List depth while replacing large panel fills with a shared background snapshot.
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

// Converted from PvGlass.shader, PvGaussian.shader and GlassSurfaceLighting.hlsl.

shader_type canvas_item;
render_mode unshaded, blend_premul_alpha;

uniform float _FillAlpha;
uniform float _ReferenceOpacity;
uniform vec4 _FillSampleUV;
uniform float _TintStrength;
uniform float _LiquidTintStrength;
uniform float _LiquidArtworkBlend;
uniform float _GaussianButtonTintStrength;
uniform vec4 _LiquidArtworkProtection;
uniform vec4 _LiquidTintSourceUV;
uniform vec4 _LiquidTintSourceColor;
uniform float _FrostStrength;
uniform float _BackdropIsButton;
uniform float _BackdropIsCategory;
uniform float _BackdropIsNativeControl;
uniform float _BackdropUsesPanelBlur;
uniform float _BackdropIsPanel;
uniform float _BackdropIsRoundedRect;
uniform float _RadiusTL;
uniform float _RadiusTR;
uniform float _RadiusBL;
uniform float _RadiusBR;
uniform float _GlassRefraction;
uniform float _GlassHighlight;
uniform vec4 _GlassUvToLocal;
uniform vec4 _GlassShape;
uniform vec4 _LiquidGlassRect;
uniform vec4 _LiquidGlassShape;
uniform vec4 _LiquidGlassCircle;
uniform float _LiquidGlassClipSmoothness;
uniform vec4 _LiquidGlassCorners;
uniform vec4 _LiquidGlassOptics;
uniform float _LiquidRefractionTail;
uniform vec4 _LiquidGlassUvToLocal;
uniform vec4 _LiquidGlassSpriteRect;
uniform vec4 _LiquidGlassSpriteCorners;
uniform vec4 _LiquidContourUV;
uniform vec4 _LiquidContourClamp;
uniform vec2 _LiquidContourDecode;
uniform float _LiquidContourReady;
uniform float _LiquidNativeContourReady;
uniform float _LiquidRefractionReady;
uniform vec4 _LiquidProfileUV;
uniform float _LiquidProfileReady;
uniform float MAJ_UI_LIQUID_STYLE;
uniform sampler2D back_buffer : hint_screen_texture, repeat_disable, filter_linear_mipmap;
uniform sampler2D _PanelBaseTex : source_color, hint_default_white, repeat_disable, filter_linear;
uniform sampler2D _LiquidTintSourceTex : source_color, hint_default_white, repeat_disable, filter_linear;
uniform sampler2D _LiquidContourTex : hint_default_black, repeat_disable, filter_linear;
uniform sampler2D _LiquidProfileTex : hint_default_black, repeat_disable, filter_linear;
uniform vec4 original_rect;
uniform vec4 capture_x;
uniform vec4 capture_y;
uniform vec4 capture_bounds;
uniform float _MajUiPanelCaptureHasCoverage;
uniform bool atlas_mesh;
varying vec4 tint;
varying vec2 original_position;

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

vec4 gaussian_row(vec2 uv, float dx) {
    vec4 result = textureLod(back_buffer, uv, 2.0) * 0.137022823;
    result += textureLod(back_buffer, uv + vec2(dx * 1.45842957, 0.0), 2.0) * 0.23933731;
    result += textureLod(back_buffer, uv - vec2(dx * 1.45842957, 0.0), 2.0) * 0.23933731;
    result += textureLod(back_buffer, uv + vec2(dx * 3.40398479, 0.0), 2.0) * 0.1394403;
    result += textureLod(back_buffer, uv - vec2(dx * 3.40398479, 0.0), 2.0) * 0.1394403;
    result += textureLod(back_buffer, uv + vec2(dx * 5.35180569, 0.0), 2.0) * 0.05271096;
    result += textureLod(back_buffer, uv - vec2(dx * 5.35180569, 0.0), 2.0) * 0.05271096;
    return result;
}

vec4 SampleBackdrop(vec2 uv) {
    if (MAJ_UI_LIQUID_STYLE > 0.5 && _BackdropUsesPanelBlur < 0.5) {
        return textureLod(back_buffer, uv, 0.0);
    }
    vec2 pixel = 1.0 / ceil(vec2(textureSize(back_buffer, 0)) * 0.25);
    vec4 result = gaussian_row(uv, pixel.x) * 0.137022823;
    result += gaussian_row(uv + vec2(0.0, pixel.y * 1.45842957), pixel.x) * 0.23933731;
    result += gaussian_row(uv - vec2(0.0, pixel.y * 1.45842957), pixel.x) * 0.23933731;
    result += gaussian_row(uv + vec2(0.0, pixel.y * 3.40398479), pixel.x) * 0.1394403;
    result += gaussian_row(uv - vec2(0.0, pixel.y * 3.40398479), pixel.x) * 0.1394403;
    result += gaussian_row(uv + vec2(0.0, pixel.y * 5.35180569), pixel.x) * 0.05271096;
    result += gaussian_row(uv - vec2(0.0, pixel.y * 5.35180569), pixel.x) * 0.05271096;
    return result;
}

vec4 SamplePeripheralBackdrop(vec2 uv)
{
    vec2 offset = 1.0 / vec2(textureSize(back_buffer, 0));
    vec4 center = textureLod(back_buffer, uv, 0.0);
    return center * 0.4 + (textureLod(back_buffer, uv - offset, 0.0)
        + textureLod(back_buffer, uv + offset, 0.0)
        + textureLod(back_buffer, uv + vec2(-offset.x, offset.y), 0.0)
        + textureLod(back_buffer, uv + vec2(offset.x, -offset.y), 0.0)) * 0.15;
}
float SampleLiquidContour(vec2 uv)
{
    vec4 encoded;
    encoded = textureLod(_LiquidContourTex, uv, 0.0);
    float normalizedDistance = dot(encoded.rgb, vec3(1.0 / 3.0, 1.0 / 3.0, 1.0 / 3.0)) + encoded.a / 765.0;
    return normalizedDistance * _LiquidContourDecode.x + _LiquidContourDecode.y;
}
float GlassCropDistance(float ellipseDistance, float slabDistance)
{
    float result = max(ellipseDistance, slabDistance);
    if (_LiquidGlassClipSmoothness > 0.0)
    {
        float join = max(_LiquidGlassClipSmoothness - abs(ellipseDistance - slabDistance), 0.0);
        result += join * join / (4.0 * _LiquidGlassClipSmoothness);
    }
    return result;
}
float GlassArtworkCoverage(vec2 p, vec2 halfSize, vec4 corners)
{
    halfSize = max(halfSize, 1e-4);
    if (_LiquidGlassShape.y > 0.5 || _LiquidGlassShape.z > 0.5)
    {
        vec2 radii = halfSize;
        if (_LiquidGlassShape.z > 0.5)
        {
            float radius = _LiquidGlassCircle.z > 0.0 ? _LiquidGlassCircle.z : halfSize.x;
            float radiusY = _LiquidGlassCircle.w > 0.0 ? _LiquidGlassCircle.w : radius;
            radii = max(vec2(radius, radiusY), 1e-4);
            p -= _LiquidGlassCircle.xy;
        }
        vec2 ellipse = p / radii;
        float edge = dot(ellipse, ellipse) - 1.0;
        float aa = max(fwidth(edge) * 0.75, 1e-5);
        float coverage = 1.0 - smoothstep(-aa, aa, edge);
        if (_LiquidGlassShape.z > 0.5)
        {
            float slab = abs(p.y + _LiquidGlassCircle.y) - halfSize.y;
            float slabAA = max(fwidth(slab) * 0.75, 1e-5);
            coverage *= 1.0 - smoothstep(-slabAA, slabAA, slab);
        }
        return coverage;
    }
    float top = p.x < 0.0 ? corners.x : corners.y;
    float bottom = p.x < 0.0 ? corners.w : corners.z;
    float radius = clamp(p.y >= 0.0 ? top : bottom, 0.0, min(halfSize.x, halfSize.y));
    vec2 corner = abs(p) - halfSize + radius;
    float edge = length(max(corner, 0.0)) + min(max(corner.x, corner.y), 0.0) - radius;
    float aa = max(fwidth(edge) * 0.75, 1e-5);
    return 1.0 - smoothstep(-aa, aa, edge);
}

void vertex() {
    tint = COLOR;
    vec2 ratio = atlas_mesh ? VERTEX : UV;
    original_position = original_rect.xy + vec2(ratio.x, 1.0 - ratio.y) * original_rect.zw;
}

void fragment() {
    vec4 source_color_value = tint;
    vec2 texcoord = vec2(UV.x, 1.0 - UV.y);
    vec2 glassLocal = texcoord * _GlassUvToLocal.xy + _GlassUvToLocal.zw;
    if (MAJ_UI_LIQUID_STYLE > 0.5) {
        glassLocal = original_position - _LiquidGlassRect.xy;
    }
    vec3 fillColor = textureLod(TEXTURE, vec2(_FillSampleUV.x, 1.0 - _FillSampleUV.y), 0.0).rgb;
    vec3 inverseFillColor = vec3(1.0) / max(fillColor, vec3(0.0001));
    vec3 inverseRemainingFillColor = vec3(1.0) / max(vec3(1.0) - fillColor, vec3(0.0001));
    vec3 sourceTint = vec3(1.0);
    if (MAJ_UI_LIQUID_STYLE > 0.5 && _LiquidTintSourceColor.a > 0.0) {
        vec3 sourceFill = textureLod(_LiquidTintSourceTex, vec2(_LiquidTintSourceUV.x, 1.0 - _LiquidTintSourceUV.y), 0.0).rgb;
        sourceTint = mix(vec3(1.0), sourceFill * _LiquidTintSourceColor.rgb, _LiquidTintSourceColor.a);
    }
    vec4 liquidTintAndMaterialDepth = vec4(sourceTint, MajGlassMaterialDepth(fillColor * tint.rgb * sourceTint));
    const float alphaPrecision = 255.0;
    source_color_value.a = round(source_color_value.a * alphaPrecision) / alphaPrecision;
    vec4 artwork = texture(TEXTURE, UV);
    bool usesPanelCapture = _BackdropUsesPanelBlur > 0.5;
    bool usesButtonCapture = _BackdropIsButton > 0.5;
    bool isPeripheralLens = usesButtonCapture && _BackdropIsNativeControl < 0.5;
    float ready = 1.0;
    bool liquidEnabled = false;
    bool nativeLiquidContour = _LiquidNativeContourReady > 0.5 && _BackdropIsRoundedRect > 0.5;
    liquidEnabled = MAJ_UI_LIQUID_STYLE > 0.5 && ready >= 0.5 &&
        _LiquidRefractionReady > 0.5 && _LiquidProfileReady > 0.5 &&
        (nativeLiquidContour || (_LiquidContourReady > 0.5 && _LiquidGlassShape.w > 0.5));
    float signed_distance = 0.0;
    float shortHalfSize = max(min(_GlassShape.x, _GlassShape.y), 1.0);
    float shapeEnabled = _GlassShape.w;
    vec2 roundedGradient = vec2(0.0);
    float roundedUnitsPerPixel = 1.0;
    float roundedCoverage = 1.0;
    if (_BackdropIsRoundedRect > 0.5)
    {
        float width = length(vec2(dFdx(original_position.x), dFdy(original_position.x)))
            / (length(vec2(dFdx(texcoord.x), dFdy(texcoord.x))) + 1e-5);
        float height = length(vec2(dFdx(original_position.y), dFdy(original_position.y)))
            / (length(vec2(dFdx(texcoord.y), dFdy(texcoord.y))) + 1e-5);
        vec2 halfSize = vec2(width, height) * 0.5;
        vec2 p = (texcoord - 0.5) * vec2(width, height);
        float topRadius = p.x >= 0.0 ? _RadiusTR : _RadiusTL;
        float bottomRadius = p.x >= 0.0 ? _RadiusBR : _RadiusBL;
        float radius = min(max(p.y >= 0.0 ? topRadius : bottomRadius, 0.0), min(halfSize.x, halfSize.y));
        vec2 q = abs(p) - (halfSize - radius);
        signed_distance = length(max(q, 0.0)) + min(max(q.x, q.y), 0.0) - radius;
        roundedGradient = vec2(dFdx(signed_distance), dFdy(signed_distance));
        roundedUnitsPerPixel = length(roundedGradient);
        float aa = max(roundedUnitsPerPixel, 1e-3);
        roundedCoverage = 1.0 - smoothstep(-aa, aa, signed_distance);
        shortHalfSize = max(min(halfSize.x, halfSize.y), 1.0);
        shapeEnabled = 1.0;
    }
    else if (MAJ_UI_LIQUID_STYLE <= 0.5 && ready >= 0.5 && _BackdropIsNativeControl < 0.5 && shapeEnabled > 0.0)
    {
        vec2 q = abs(glassLocal) - (_GlassShape.xy - _GlassShape.z);
        signed_distance = length(max(q, 0.0)) + min(max(q.x, q.y), 0.0) - _GlassShape.z;
    }
    vec2 liquidNormal = vec2(0.0);
    float liquidUnitsPerPixel = 1.0;
    float liquidSurfaceDepth = 0.0;
    float liquidBodyCoverage = 1.0;
    if (liquidEnabled && nativeLiquidContour)
    {
        liquidUnitsPerPixel = max(roundedUnitsPerPixel, 1e-5);
        liquidNormal = roundedGradient / liquidUnitsPerPixel;
        liquidSurfaceDepth = max(-signed_distance, 0.0) / shortHalfSize;
    }
    else if (liquidEnabled)
    {
        vec2 localDx = dFdx(glassLocal);
        vec2 localDy = dFdy(glassLocal);
        vec2 bodyPosition = texcoord * _LiquidGlassUvToLocal.xy + _LiquidGlassUvToLocal.zw
            - _LiquidGlassSpriteRect.xy;
        vec2 dataUV = texcoord * _LiquidContourUV.xy + _LiquidContourUV.zw;
        float sourceDistance = SampleLiquidContour(clamp(dataUV, _LiquidContourClamp.xy, _LiquidContourClamp.zw));
        if (_LiquidGlassShape.z > 0.5)
        {
            sourceDistance = GlassCropDistance(sourceDistance, abs(bodyPosition.y) - _LiquidGlassSpriteRect.w);
        }
        liquidSurfaceDepth = max(-sourceDistance, 0.0)
            / max(min(_LiquidGlassSpriteRect.z, _LiquidGlassSpriteRect.w), 1e-4);
        vec2 sourceGradient = vec2(dFdx(sourceDistance), dFdy(sourceDistance));
        float sourceRate = max(length(sourceGradient), 1e-5);
        liquidNormal = sourceGradient / sourceRate;
        liquidUnitsPerPixel = max(length(localDx * liquidNormal.x + localDy * liquidNormal.y), 1e-5);
        signed_distance = sourceDistance * liquidUnitsPerPixel / sourceRate;
        liquidBodyCoverage = 1.0 - smoothstep(-liquidUnitsPerPixel * 0.75,
            liquidUnitsPerPixel * 0.75, signed_distance);
        shortHalfSize = max(min(_LiquidGlassRect.z, _LiquidGlassRect.w), 1e-4);
        shapeEnabled = 1.0;
        liquidEnabled = all(greaterThanEqual(dataUV, _LiquidContourClamp.xy)) && all(lessThanEqual(dataUV, _LiquidContourClamp.zw));
    }
    if (MAJ_UI_LIQUID_STYLE > 0.5 && ready >= 0.5 && !liquidEnabled)
    {
        vec2 bodyPosition = glassLocal;
        vec2 halfSize = _LiquidGlassRect.zw;
        vec4 corners = _LiquidGlassCorners;
        if (_LiquidGlassShape.w > 0.5)
        {
            bodyPosition = texcoord * _LiquidGlassUvToLocal.xy + _LiquidGlassUvToLocal.zw
                - _LiquidGlassSpriteRect.xy;
            halfSize = _LiquidGlassSpriteRect.zw;
            corners = _LiquidGlassSpriteCorners;
        }
        liquidBodyCoverage = GlassArtworkCoverage(bodyPosition, halfSize, corners);
    }
    vec2 normal = vec2(0.0);
    float bevel = 0.0;
    float rim = 0.0;
    if (MAJ_UI_LIQUID_STYLE <= 0.5 && ready >= 0.5 && _BackdropIsNativeControl < 0.5 && shapeEnabled > 0.0)
    {
        vec2 gradient = vec2(dFdx(signed_distance), dFdy(signed_distance));
        float inverseGradient = inversesqrt(max(dot(gradient, gradient), 1e-8));
        normal = gradient * inverseGradient;
        float bevelWidth = shortHalfSize * 0.08;
        bevel = (1.0 - smoothstep(0.0, bevelWidth, max(-signed_distance, 0.0))) * shapeEnabled;
        rim = (1.0 - smoothstep(0.0, bevelWidth * 0.18, abs(signed_distance))) * shapeEnabled;
    }
    vec2 pvUV = SCREEN_UV;
    bool usesCategoryCapture = !usesPanelCapture && !usesButtonCapture;
    vec4 captureClipUvX = capture_x;
    vec4 captureClipUvY = capture_y;
    vec4 captureSampleBounds = capture_bounds;
    bool clipsBackdropCapture = (usesCategoryCapture || isPeripheralLens) && captureClipUvX.w > 0.5;
    if (liquidEnabled)
    {
        vec2 captureDx = dFdx(pvUV);
        vec2 captureDy = dFdy(pvUV);
        float bandWidth = max(_LiquidGlassOptics.x, 1e-4);
        float capDepth = saturate(max(-signed_distance, 0.0) / bandWidth);
        float refractionStrength = saturate(_GlassRefraction / 0.008);
        float normalizedDisplacement = 0.0;
        if (capDepth < 1.0)
        {
            normalizedDisplacement = textureLod(_LiquidProfileTex, vec2(capDepth * _LiquidProfileUV.x + _LiquidProfileUV.y, 0.5), 0.0).r;
        }
        if (_LiquidRefractionTail > 0.0)
        {
            float onset = capDepth * capDepth * capDepth * (10.0 + capDepth * (-15.0 + 6.0 * capDepth));
            float remainingRadius = 1.0 - saturate(liquidSurfaceDepth);
            float headroom = 1.0 - saturate(normalizedDisplacement / 0.397008);
            normalizedDisplacement += _LiquidRefractionTail * onset * remainingRadius * remainingRadius * headroom;
        }
        float displacementPixels = normalizedDisplacement * bandWidth * refractionStrength / liquidUnitsPerPixel;
        pvUV -= (captureDx * liquidNormal.x + captureDy * liquidNormal.y) * displacementPixels;
    }
    vec4 color;
    if (ready < 0.5)
    {
        color = artwork * source_color_value;
        color.a *= roundedCoverage;
        color.rgb *= color.a;
    }
    else
    {
        vec4 baseArtwork = texture(_PanelBaseTex, UV);
        float coverage = saturate(baseArtwork.a / _FillAlpha) * roundedCoverage;
        if (clipsBackdropCapture)
        {
            vec3 samplePosition = vec3(pvUV, 1.0);
            vec2 sampleCircle = vec2(dot(samplePosition, captureClipUvX.xyz),
                dot(samplePosition, captureClipUvY.xyz));
            float radiusSquared = dot(sampleCircle, sampleCircle);
            float safeRadius = captureSampleBounds.z;
            if (radiusSquared > safeRadius * safeRadius)
            {
                float radialScale = safeRadius * inversesqrt(radiusSquared);
                pvUV = captureSampleBounds.xy
                    + (pvUV - captureSampleBounds.xy) * radialScale;
            }
        }
        vec4 captured;
        if (isPeripheralLens && liquidEnabled && coverage > 0.0)
        {
            captured = SamplePeripheralBackdrop(pvUV);
        }
        else
        {
            captured = SampleBackdrop(pvUV);
        }
        vec3 backdrop = captured.rgb;
        bool hasBoardCoverage = MAJ_UI_LIQUID_STYLE > 0.5 && usesPanelCapture
            && _MajUiPanelCaptureHasCoverage > 0.5;
        if (clipsBackdropCapture || hasBoardCoverage)
        {
            backdrop = saturate_rgb(backdrop / max(captured.a, 1.0 / 255.0));
        }
        bool useGlassColor = MAJ_UI_LIQUID_STYLE > 0.5 || usesButtonCapture || _BackdropIsCategory > 0.5
            || _BackdropIsNativeControl > 0.5;
        vec3 authoredColor = fillColor * source_color_value.rgb;
        vec3 authoredFilter = authoredColor;
        float artworkShare = _LiquidArtworkBlend;
        if (useGlassColor)
        {
            float tintStrength = _LiquidTintStrength;
            if (MAJ_UI_LIQUID_STYLE < 0.5 && usesButtonCapture)
            {
                tintStrength = min(tintStrength, _GaussianButtonTintStrength);
            }
            if (MAJ_UI_LIQUID_STYLE > 0.5 && _BackdropIsPanel > 0.5)
            {
                authoredColor *= liquidTintAndMaterialDepth.rgb;
                authoredFilter = mix(vec3(1.0, 1.0, 1.0), authoredColor, 0.65);
                artworkShare = 0.15;
            }
            else
            {
                if (MAJ_UI_LIQUID_STYLE > 0.5 && isPeripheralLens)
                {
                    tintStrength = min(tintStrength, 0.72);
                    artworkShare = min(artworkShare, 0.18);
                }
                authoredFilter = mix(vec3(1.0, 1.0, 1.0), authoredFilter, tintStrength)
                    * liquidTintAndMaterialDepth.rgb;
            }
            backdrop *= authoredFilter;
        }
        else
        {
            vec3 colorFilter = mix(vec3(1.0, 1.0, 1.0), authoredFilter, _TintStrength);
            backdrop = (backdrop * (1.0 - _FrostStrength) + _FrostStrength) * colorFilter;
        }
        if (MAJ_UI_LIQUID_STYLE <= 0.5 && _BackdropIsNativeControl < 0.5)
        {
            float lighting = dot(normal, vec2(-0.6, -0.8));
            float highlight = _GlassHighlight * (rim * (0.45 + 0.55 * max(lighting, 0.0))
                + bevel * bevel * 0.12);
            backdrop *= 1.0 - _GlassHighlight * bevel * max(-lighting, 0.0) * 0.35;
            backdrop = mix(backdrop, vec3(1.0, 1.0, 1.0), highlight);
        }
        if (useGlassColor)
        {
            backdrop = mix(backdrop, authoredColor, artworkShare);
        }
        if (liquidEnabled)
        {
            float height = glassLocal.y / max(_LiquidGlassRect.w, 1e-4);
            float reflectionWidth = max(_LiquidGlassOptics.z, _LiquidGlassOptics.w * 1.7);
            backdrop = MajApplyGlassSurfaceLighting(backdrop, -signed_distance,
                liquidNormal * liquidUnitsPerPixel, liquidSurfaceDepth, height,
                reflectionWidth, liquidTintAndMaterialDepth.w, max(_GlassHighlight / 0.045, 0.0),
                _BackdropIsPanel > 0.5, isPeripheralLens);
        }
        vec3 dark = max((fillColor - artwork.rgb) * inverseFillColor, 0.0);
        vec3 light_ink = max((artwork.rgb - fillColor) * inverseRemainingFillColor, 0.0);
        vec3 difference = max(dark, light_ink);
        float inkAlpha = saturate(max(difference.r, max(difference.g, difference.b)));
        vec3 inkPremultiplied = max(artwork.rgb - fillColor * (1.0 - inkAlpha), 0.0);
        vec3 surface = backdrop * (1.0 - inkAlpha) + inkPremultiplied * source_color_value.rgb;
        if (liquidEnabled)
        {
            surface = saturate_rgb(mix(artwork.rgb * source_color_value.rgb, surface, liquidBodyCoverage));
        }
        else if (MAJ_UI_LIQUID_STYLE > 0.5)
        {
            surface = mix(artwork.rgb * source_color_value.rgb, surface, liquidBodyCoverage);
        }
        float remaining = max(1.0 - baseArtwork.a, 1.0 / 255.0);
        float shadowAlpha = saturate((artwork.a - baseArtwork.a) / remaining);
        vec3 shadow = clamp((artwork.rgb * artwork.a - baseArtwork.rgb * baseArtwork.a)
            / remaining, 0.0, shadowAlpha);
        float opacity = saturate(source_color_value.a / _ReferenceOpacity);
        color = vec4(surface * coverage + shadow * (1.0 - coverage),
            coverage + shadowAlpha * (1.0 - coverage));
        color.rgb *= opacity;
        color.a *= opacity;
        if (MAJ_UI_LIQUID_STYLE > 0.5 && _LiquidArtworkProtection.z > 0.5)
        {
            float sourceX = texcoord.x * _LiquidGlassUvToLocal.x + _LiquidGlassUvToLocal.z;
            float feather = max(_LiquidArtworkProtection.y,
                max(abs(dFdx(sourceX)) + abs(dFdy(sourceX)), 1e-5));
            float preserve = 1.0 - smoothstep(_LiquidArtworkProtection.x - feather,
                _LiquidArtworkProtection.x + feather, sourceX);
            vec4 original = artwork * source_color_value;
            original.rgb *= original.a;
            color = mix(color, original, preserve);
        }
    }
    COLOR = color;
}
