// Converted from Assets/Rendering/Shaders/UI/TriangleGridTransition.shader and TriangleGridTransition - ScreenFader.mat.
shader_type canvas_item;
render_mode unshaded;

const vec2 _Center = vec2(0.5, 0.5);
const float _Radius = 0.5;
const float _Feather = 0.0;
const float SQRT_THREE = 1.73205080757;
uniform float _MajSceneTriangleColumns;
uniform float _MajSceneTriangleFadeSpan;
uniform float _MajSceneTriangleGridRotation;
uniform float _MajSceneTriangleSpinDegrees;
uniform float _MajSceneTriangleClosing;
uniform float _MajSceneTransitionProgress;

varying vec4 sprite_tint;

void vertex() {
    sprite_tint = COLOR;
}

float saturate(float x) {
    return clamp(x, 0.0, 1.0);
}

vec2 Rotate(vec2 value, float angle)
{
    float sine;
    float cosine;
    sine = sin(angle);
    cosine = cos(angle);
    return vec2(
        cosine * value.x - sine * value.y,
        sine * value.x + cosine * value.y);
}

// Same falloff as UI/Circle Mask: a distance-to-center smoothstep,
// widened by fwidth so the edge stays a stable ~1px wide at any scale.
float CircleMaskAlpha(vec2 uv)
{
    float dist = distance(uv, _Center);
    float aa = fwidth(dist);
    return 1.0 - smoothstep(
        _Radius - _Feather - aa,
        _Radius + aa,
        dist);
}

void fragment() {
    vec2 uv = vec2(UV.x, 1.0 - UV.y);
    vec4 tint = sprite_tint;
    float coverage = saturate(_MajSceneTransitionProgress);
    float columns = max(3.0, round(_MajSceneTriangleColumns));
    float fadeSpan = clamp(_MajSceneTriangleFadeSpan, 0.2, 0.4);

    // Open is normally disabled by CanvasRenderer, but this also keeps
    // material previews and interrupted terminal frames inexpensive.
    if (coverage <= 0.00001)
    {
        COLOR = vec4(0.0, 0.0, 0.0, 0.0);
    }
    else if (coverage >= 0.99999)
    {
        vec4 fullColor = texture(TEXTURE, vec2(uv.x, 1.0 - uv.y));
        fullColor.rgb *= tint.rgb;
        fullColor.a *= tint.a * CircleMaskAlpha(uv);

        COLOR = fullColor;
    }
    else
    {
        // MainImage is the square 1080 x 1080 Main Display quad. Building
        // the grid in its local UV space keeps the origin at its true center
        // on every aspect ratio, independent of a phone camera viewport.
        vec2 position = uv * 2.0 - 1.0;
        float gridRotation = radians(_MajSceneTriangleGridRotation);
        vec2 gridPosition = Rotate(position, gridRotation);

        // Build an equilateral-triangle lattice. Every rhombus is split into
        // one upright and one inverted triangle.
        float side = 2.0 / columns;
        float height = side * SQRT_THREE * 0.5;
        // Put the exact screen center on the shared horizontal edge of one
        // upright and one inverted triangle. The first fading pair is then
        // vertically symmetric; centering a single triangle's centroid here
        // makes the wave look shifted because a triangle is not Y-symmetric.
        vec2 centerOffset = vec2(side * 0.5, 0.0);
        vec2 latticePosition = gridPosition + centerOffset;
        float latticeY = latticePosition.y / height;
        float latticeX = latticePosition.x / side - latticeY * 0.5;
        vec2 latticeCell = floor(vec2(latticeX, latticeY));
        vec2 withinCell = fract(vec2(latticeX, latticeY));

        float upperHalf = step(1.0, withinCell.x + withinCell.y);
        float triangleCenterOffset = mix(1.0 / 3.0, 2.0 / 3.0, upperHalf);
        vec2 triangleCenterLattice = latticeCell + triangleCenterOffset;
        vec2 triangleCenter = vec2(
            side * (triangleCenterLattice.x + triangleCenterLattice.y * 0.5),
            height * triangleCenterLattice.y) - centerOffset;

        float circularDistance = saturate(length(triangleCenter));
        // Preserve the original radial fold: Close assembles edge-to-center
        // and Open is its exact opposite, center-to-edge.
        float closeOrder = 1.0 - circularDistance;
        float openOrder = circularDistance;
        float isClosing = step(0.5, _MajSceneTriangleClosing);
        float transitionProgress = mix(1.0 - coverage, coverage, isClosing);
        float tileOrder = mix(openOrder, closeOrder, isClosing);
        float fadeStart = tileOrder * (1.0 - fadeSpan);
        float localProgress = saturate(
            (transitionProgress - fadeStart) / fadeSpan);
        float tileAlpha = mix(1.0 - localProgress, localProgress, isClosing);

        // Rotate and scale every fragment around its triangle centroid.
        // Upright and inverted faces spin in opposite directions, while
        // the source texture follows the exact same transform.
        float foldScale = mix(0.03, 1.0, tileAlpha);
        float spinAmount = 1.0 - tileAlpha;
        float spinDirection = mix(-1.0, 1.0, upperHalf);
        float triangleRotation = radians(_MajSceneTriangleSpinDegrees)
            * spinDirection * spinAmount * spinAmount;
        vec2 unfoldedPosition = triangleCenter + Rotate(
            gridPosition - triangleCenter,
            -triangleRotation) / max(foldScale, 0.001);

        vec2 triangleCenterDisplayPosition = Rotate(
            triangleCenter,
            -gridRotation);
        vec2 triangleCenterUv = triangleCenterDisplayPosition
            * 0.5 + 0.5;
        vec2 foldedTextureUv = triangleCenterUv + Rotate(
            uv - triangleCenterUv,
            -triangleRotation) / max(foldScale, 0.001);
        foldedTextureUv = clamp(foldedTextureUv, vec2(0.0), vec2(1.0));
        foldedTextureUv = mix(
            foldedTextureUv,
            uv,
            smoothstep(0.995, 1.0, tileAlpha));

        vec2 unfoldedLatticePosition = unfoldedPosition + centerOffset;
        float unfoldedLatticeY = unfoldedLatticePosition.y / height;
        float unfoldedLatticeX = unfoldedLatticePosition.x / side
            - unfoldedLatticeY * 0.5;
        vec2 unfoldedWithinCell = vec2(
            unfoldedLatticeX,
            unfoldedLatticeY) - latticeCell;

        // Barycentric coordinates provide the rotated triangle mask.
        vec3 lowerBarycentric = vec3(
            1.0 - unfoldedWithinCell.x - unfoldedWithinCell.y,
            unfoldedWithinCell.x,
            unfoldedWithinCell.y);
        vec3 upperBarycentric = vec3(
            unfoldedWithinCell.x + unfoldedWithinCell.y - 1.0,
            1.0 - unfoldedWithinCell.y,
            1.0 - unfoldedWithinCell.x);
        vec3 barycentric = mix(
            lowerBarycentric,
            upperBarycentric,
            upperHalf);
        float minimumBarycentric = min(
            barycentric.x,
            min(barycentric.y, barycentric.z));
        float antialiasWidth = max(fwidth(minimumBarycentric), 0.0005);
        float foldShape = smoothstep(
            -antialiasWidth,
            0.0,
            minimumBarycentric);
        // Fully unfolded tiles bypass the AA ramp so no hairline seams
        // remain after Close has completed.
        foldShape = mix(
            foldShape,
            1.0,
            smoothstep(0.995, 1.0, tileAlpha));
        float foldPulse = 4.0 * tileAlpha * (1.0 - tileAlpha);
        float foldHighlight = foldPulse * (1.0 - saturate(
            abs(minimumBarycentric)
                                / (antialiasWidth * 4.5))) * 0.24;
        tileAlpha *= foldShape;

        vec4 color = texture(TEXTURE, vec2(foldedTextureUv.x, 1.0 - foldedTextureUv.y));
        color.rgb *= tint.rgb;
        color.rgb = mix(color.rgb, vec3(1.0, 1.0, 1.0), foldHighlight);
        // Circular clipping now lives entirely in this shader (see
        // CircleMaskAlpha) instead of relying on a stencil UI Mask, so the
        // fold effect and the 1080 circle boundary share one code path.
        color.a *= tint.a * tileAlpha * CircleMaskAlpha(uv);

        COLOR = color;
    }
}
