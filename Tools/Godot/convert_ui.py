"""Translate the project's Unity UI shader bodies and serialized material parameters to Godot."""

from pathlib import Path
import re
import textwrap


SOURCE = Path(__file__).resolve().parents[2] / "Assets/Rendering/Shaders/UI"
ATLAS = "Assets/Sprites/Ribbon/newui@3x.png"
OUTLINED = "Assets/Sprites/Ribbon/newui-outlined@3x.png"


def translate(body):
    """Replace scalar/vector syntax common to the original HLSL fragments."""
    body = textwrap.dedent(body)
    body = re.sub(r"(?<=\d)h\b", "", body)
    body = re.sub(r"(?:half|float)([234])\b", r"vec\1", body)
    return (body.replace("half ", "float ").replace("lerp(", "mix(")
            .replace("ddx(", "dFdx(").replace("ddy(", "dFdy("))


def convert_circle(target):
    """Keep the source's premultiplied circle, outline and soft shadow."""
    shader = (SOURCE / "UICircleOutlineShadow.shader").read_text(encoding="utf-8-sig")
    body = translate(shader[shader.index("            float circleDistance"):shader.index("            ENDHLSL")])
    body = body.replace("vec4 frag (v2f i) : SV_Target", "void fragment()")
    body = body.replace("vec2 uv = i.uv;", "vec2 uv = vec2(UV.x, 1.0 - UV.y);")
    body = body.replace("MAJ_SAMPLE_TEX2D(_MainTex, uv)", "texture(TEXTURE, UV)")
    body = body.replace("i.color", "tint").replace("return finalCol;", "COLOR = finalCol;")
    header = """// Converted from Assets/Rendering/Shaders/UI/UICircleOutlineShadow.shader.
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

"""
    (target / "CircleOutlineShadow.gdshader").write_text(header + body.rstrip() + "\n", encoding="utf-8")


def convert_blurred_cover(target):
    """Retain BlurCircleFade's nine taps, UV orientation, circle and vertical fade."""
    shader = (SOURCE / "BlurCircleFade_Gaussian.shader").read_text(encoding="utf-8-sig")
    body = translate(shader[shader.index("            half4 frag "):shader.index("            ENDHLSL")])
    body = body.replace("vec4 frag (v2f i) : SV_Target", "void fragment()")
    body = body.replace("vec2 uv = i.uv;", "vec2 uv = UV;").replace("_MainTex_TexelSize.xy", "TEXTURE_PIXEL_SIZE")
    body = body.replace("vec4 sum = 0;", "vec4 sum = vec4(0.0);")
    body = body.replace("MAJ_SAMPLE_TEX2D(_MainTex,", "texture(TEXTURE,")
    body = body.replace("distance(uv, _CircleCenter.xy)", "distance(vec2(uv.x, 1.0 - uv.y), _CircleCenter)")
    body = body.replace("uv.y - _FadeEndY", "1.0 - uv.y - _FadeEndY")
    body = body.replace("i.color", "tint").replace("return col;", "COLOR = col;")
    header = """// Converted from Assets/Rendering/Shaders/UI/BlurCircleFade_Gaussian.shader.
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

"""
    (target / "BlurCircleFade.gdshader").write_text(header + body.rstrip() + "\n", encoding="utf-8")


def rounded_coverage():
    """Return the original radius selection and distance math with downward Godot canvas Y."""
    shader = (SOURCE / "RoundedRect.shader").read_text(encoding="utf-8-sig")
    start = shader.index("                float w = length")
    stop = shader.index("                float4 sampled", start)
    body = translate(shader[start:stop]).strip()
    body = body.replace("IN.localPos", "local_position").replace("IN.texcoord", "uv")
    for corner, member in zip(("TL", "TR", "BL", "BR"), "xyzw"):
        body = body.replace("_Radius" + corner, "corners." + member)
    # GLSL smoothstep has undefined behavior for reversed endpoints.
    body = body.replace("smoothstep(aa, -aa, dist)", "1.0 - smoothstep(-aa, aa, dist)")
    return body


def convert_rounded(target):
    """Use the source signed-distance edge in both cutout and blended category modes."""
    body = textwrap.indent(rounded_coverage(), "    ")
    shader = """// Converted from Assets/Rendering/Shaders/UI/RoundedRect.shader.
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
""" + body + """
    if (opaque) {
        if (alpha < 0.5 || COLOR.a < 0.001) {
            discard;
        }
        COLOR.a = 1.0;
    } else {
        COLOR.a *= alpha;
    }
}
"""
    (target / "RoundedRect.gdshader").write_text(shader, encoding="utf-8")


def convert_quality_shaders(target):
    """Update the UI shaders derived from the checked-in Unity sources."""
    convert_circle(target)
    convert_blurred_cover(target)
    convert_rounded(target)
