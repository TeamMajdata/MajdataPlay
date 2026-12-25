// Converted from Assets/Rendering/Shaders/UI/MajRadar.shader
shader_type canvas_item;

uniform vec4 _FillColor : source_color;
uniform vec4 _OutlineColor : source_color;
uniform float _OutlineWidth;
uniform float _V0;
uniform float _V1;
uniform float _V2;
uniform float _V3;
uniform float _V4;
uniform float _V5;

// Polygon tests, distances and derivative AA stay float to avoid shifting thin radar edges.
vec2 GetVertex(int idx)
{
    float value;

    switch(idx)
    {
        case 0: value = _V0; break;
        case 1: value = _V1; break;
        case 2: value = _V2; break;
        case 3: value = _V3; break;
        case 4: value = _V4; break;
        default: value = _V5; break;
    }
    float radius = max(value, 0.01);
    float angle = radians(90.0 - float(idx) * 60.0);

    return vec2(
        cos(angle),
        sin(angle)
    ) * radius;
}

float Cross2D(vec2 a, vec2 b)
{
    return a.x * b.y - a.y * b.x;
}

bool PointInTriangle(
    vec2 p,
    vec2 a,
    vec2 b,
    vec2 c)
{
    float d1 = Cross2D(b - a, p - a);
    float d2 = Cross2D(c - b, p - b);
    float d3 = Cross2D(a - c, p - c);

    return
    (
        d1 >= 0.0 &&
        d2 >= 0.0 &&
        d3 >= 0.0
    )
    ||
    (
        d1 <= 0.0 &&
        d2 <= 0.0 &&
        d3 <= 0.0
    );
}

float SquaredDistanceToSegment(
    vec2 p,
    vec2 a,
    vec2 b)
{
    vec2 ab = b - a;

    float denom = max(dot(ab, ab), 0.0001);

    float t =
        clamp(
            dot(p - a, ab) / denom, 0.0, 1.0
        );

    vec2 closest = a + ab * t;

    vec2 delta = p - closest;
    return dot(delta, delta);
}

void fragment()
{

    vec2 p = vec2(UV.x, 1.0 - UV.y) * 2.0 - 1.0;

    vec2 verts[6];

    for (int v = 0; v < 6; v++)
    {
        verts[v] = GetVertex(v);
    }

    bool inside = false;

    for (int tri = 0; tri < 6; tri++)
    {
        int next = (tri + 1) % 6;

        inside =
            inside ||
            PointInTriangle(
                p,
                vec2(0,0),
                verts[tri],
                verts[next]
            );
    }

    float edgeDistSq = 999.0 * 999.0;

    for (int edge = 0; edge < 6; edge++)
    {
        int next = (edge + 1) % 6;

        edgeDistSq = min(
            edgeDistSq,
            SquaredDistanceToSegment(
                p,
                verts[edge],
                verts[next]
            )
        );
    }

    // Select the nearest edge before taking a single square root.
    float edgeDist = sqrt(edgeDistSq);
    float aa = fwidth(edgeDist);

    float outline =
        1.0 -
        smoothstep(
            _OutlineWidth - aa,
            _OutlineWidth + aa,
            edgeDist
        );

    vec4 col = vec4(0,0,0,0);

    if (inside)
    {
        col = _FillColor;
    }

    col = mix(col, _OutlineColor, outline);

    COLOR *= col;
}
