"""Convert the Unity glass material, ordered capture kernel and existing optical textures."""

import json
from pathlib import Path
import re
import textwrap
import zlib


REPO = Path(__file__).resolve().parents[2]
SOURCE = REPO / "Assets/Rendering/Shaders/UI"


def export_optics(project):
    """Preserve the raw linear pixel rows. The contour coordinates stay in Unity's original UV space."""
    asset = REPO / "Assets/Resources/Rendering/UI/GlassOpticsAtlas.asset"
    destination = project / "Assets/Rendering/UI"
    destination.mkdir(parents=True, exist_ok=True)
    names = {16: ("GlassProfile", 256, 1), 4: ("GlassDistance", 4096, 2048)}
    ready = False
    with asset.open(encoding="utf-8-sig") as source:
        for line in source:
            if line.startswith("  _encodingVersion:"):
                ready = int(line.split(":")[1]) == 7
            elif line.startswith("      _spriteName:"):
                name = line.partition(":")[2].strip()
                if not (name.startswith("newui@3x_") or name in {"ResultBackground", "ResultPanel"}):
                    raise ValueError("Unexpected artwork in the UI contour atlas")
            elif line.startswith("  m_Width:"):
                width = int(line.split(":")[1])
            elif line.startswith("  m_Height:"):
                height = int(line.split(":")[1])
            elif line.startswith("  m_TextureFormat:"):
                texture_format = int(line.split(":")[1])
            elif line.startswith("  _typelessdata:"):
                name, x, y = names.pop(texture_format)
                data = bytes.fromhex(line.partition(":")[2])
                if not ready or (width, height) != (x, y) or len(data) != x * y * 4:
                    raise ValueError(f"Incompatible {name} texture")
                path = destination / (name + ".bytes")
                if not path.exists() or zlib.decompress(path.read_bytes()) != data:
                    path.write_bytes(zlib.compress(data, 9))
    if names:
        raise ValueError("Missing glass texture(s) in the original atlas")


def floats(body):
    """Resolve HLSL's implicit numeric conversions for Godot shader expressions."""
    body = re.sub(r"//[^\n]*", "", body)
    body = body.replace("half(0xff)", "255.0").replace("UNITY_BRANCH", "")
    body = re.sub(r"(?<=\d)h\b", "", body)
    body = re.sub(r"(?<![\w.])(?<![eE][-+])(\d+)(?![\w.])", r"\1.0", body)
    body = re.sub(r"(?:half|float)([234])\b", r"vec\1", body)
    body = re.sub(r"\bhalf\b", "float", body)
    body = re.sub(r"\b(vec[234]) (\w+) = (0\.0|1\.0);", r"\1 \2 = \1(\3);", body)
    body = re.sub(r"\bdistance\b", "signed_distance", body)
    body = re.sub(r"\blight\b", "light_ink", body)
    body = body.replace("lerp(", "mix(").replace("ddx(", "dFdx(").replace("ddy(", "dFdy(")
    body = body.replace("rsqrt(", "inversesqrt(").replace("saturate(1.0 - surface)", "saturate_rgb(1.0 - surface)")
    body = body.replace("saturate(backdrop /", "saturate_rgb(backdrop /").replace("saturate(mix(", "saturate_rgb(mix(")
    return "\n".join(line.rstrip() for line in body.splitlines() if line.strip())


def lighting():
    """Use the source's material depth and bounded optical reflection equations."""
    source = (SOURCE / "GlassSurfaceLighting.hlsl").read_text(encoding="utf-8-sig")
    start = source.index("half MajGlassMaterialDepth")
    body = re.sub(r"#ifdef UNITY_COLORSPACE_GAMMA.*?#endif", "", source[start:source.rindex("#endif")], flags=re.S)
    return floats(body)


def sampler(kernel):
    """Use the same separable bilinear taps on Godot's quarter-size back buffer."""
    weights = json.loads(kernel.read_text(encoding="utf-8-sig"))
    if len(weights) != 7 or abs(weights[0] + 2 * sum(weights[1::2]) - 1.0) > 1e-5:
        raise ValueError("Unexpected UiPvBackdropBlur Gaussian kernel")
    # The original full resolution to quarter resolution pass averages four bilinear
    # 2x2 samples. Godot exposes the same footprint on mip level two.
    lines = ["vec4 gaussian_row(vec2 uv, float dx) {",
             f"    vec4 result = textureLod(back_buffer, uv, 2.0) * {weights[0]};"]
    for weight, offset in zip(weights[1::2], weights[2::2]):
        for sign in ("+", "-"):
            lines.append(f"    result += textureLod(back_buffer, uv {sign} vec2(dx * {offset}, 0.0), 2.0) * {weight};")
    lines.extend(["    return result;", "}", "", "vec4 SampleBackdrop(vec2 uv) {",
                  "    if (MAJ_UI_LIQUID_STYLE > 0.5 && _BackdropUsesPanelBlur < 0.5) {",
                  "        return textureLod(back_buffer, uv, 0.0);", "    }",
                  "    vec2 pixel = 1.0 / ceil(vec2(textureSize(back_buffer, 0)) * 0.25);",
                  f"    vec4 result = gaussian_row(uv, pixel.x) * {weights[0]};"])
    for weight, offset in zip(weights[1::2], weights[2::2]):
        for sign in ("+", "-"):
            lines.append(f"    result += gaussian_row(uv {sign} vec2(0.0, pixel.y * {offset}), pixel.x) * {weight};")
    lines.extend(["    return result;", "}"])
    return "\n".join(lines)


def uniforms(shader):
    """Bind only original properties consumed by this shader."""
    block = shader[shader.index("            half _FillAlpha;"):shader.index("            sampler2D _MajPvBlurTexture;")]
    declarations = []
    for kind, keys in re.findall(r"^\s*(half[234]?|float[234]?) (_[A-Za-z, _]+);", block, re.MULTILINE):
        for key in keys.split(", "):
            declarations.append(f"uniform {floats(kind)} {key};")
    declarations.extend([
        "uniform float MAJ_UI_LIQUID_STYLE;",
        "uniform sampler2D back_buffer : hint_screen_texture, repeat_disable, filter_linear_mipmap;",
        "uniform sampler2D _PanelBaseTex : source_color, hint_default_white, repeat_disable, filter_linear;",
        "uniform sampler2D _LiquidTintSourceTex : source_color, hint_default_white, repeat_disable, filter_linear;",
        "uniform sampler2D _LiquidContourTex : hint_default_black, repeat_disable, filter_linear;",
        "uniform sampler2D _LiquidProfileTex : hint_default_black, repeat_disable, filter_linear;",
        "uniform vec4 original_rect;",
        "uniform vec4 capture_x;",
        "uniform vec4 capture_y;",
        "uniform vec4 capture_bounds;",
        "uniform float _MajUiPanelCaptureHasCoverage;",
        "uniform bool atlas_mesh;",
        "varying vec4 tint;",
        "varying vec2 original_position;",
    ])
    return "\n".join(declarations)


def helpers(shader):
    start = shader.index("            half4 SamplePeripheralBackdrop")
    end = shader.index("            half4 frag(Varyings input)")
    source = textwrap.dedent(shader[start:end])
    source = re.sub(r"#if defined\(SHADER_API_GLES\).*?#endif",
                    "encoded = textureLod(_LiquidContourTex, uv, 0.0);", source, flags=re.S)
    source = source.replace("#ifdef MAJ_UI_LIQUID_GLASS", "").replace("#endif", "")
    source = re.sub(r"tex2Dlod\(_MajUiButtonBlurTexture, float4\((.*?), 0, 0\)\)",
                    r"textureLod(back_buffer, \1, 0.0)", source)
    source = source.replace("_MajUiButtonCaptureInvSize", "1.0 / vec2(textureSize(back_buffer, 0))")
    return floats(source).replace("textureSize(back_buffer, 0.0)", "textureSize(back_buffer, 0)")


def fragment(shader):
    source = shader[shader.index("                const half alphaPrecision"):shader.index("            ENDHLSL")]
    source = textwrap.dedent(source.rstrip().removesuffix("}"))
    source = re.sub(r"#ifdef UNITY_UI_(?:CLIP_RECT|ALPHACLIP).*?#endif", "", source, flags=re.S)
    source = re.sub(r"#else\s*authoredFilter = lerp.*?#endif", "", source, flags=re.S)
    source = source.replace("#ifdef MAJ_UI_LIQUID_GLASS", "").replace("#endif", "")
    source = re.sub(r"half ready = .*?;", "half ready = 1;", source, flags=re.S)
    source = source.replace("input.pvUV.xy / input.pvUV.w", "SCREEN_UV")
    source = re.sub(r"float4 captureClipUvX =.*?;", "float4 captureClipUvX = capture_x;", source, flags=re.S)
    source = re.sub(r"float4 captureClipUvY =.*?;", "float4 captureClipUvY = capture_y;", source, flags=re.S)
    source = re.sub(r"float4 captureSampleBounds =.*?;", "float4 captureSampleBounds = capture_bounds;", source, flags=re.S)
    source = source.replace("input.color", "source_color_value").replace("input.localPosition", "original_position")
    source = source.replace("input.", "")
    source = source.replace("MAJ_SAMPLE_TEX2D(_MainTex, texcoord) + _TextureSampleAdd", "texture(TEXTURE, UV)")
    source = source.replace("MAJ_SAMPLE_TEX2D(_PanelBaseTex, texcoord)", "texture(_PanelBaseTex, UV)")
    source = source.replace("all(dataUV >= _LiquidContourClamp.xy)", "all(greaterThanEqual(dataUV, _LiquidContourClamp.xy))")
    source = source.replace("all(dataUV <= _LiquidContourClamp.zw)", "all(lessThanEqual(dataUV, _LiquidContourClamp.zw))")
    source = re.sub(r"tex2Dlod\(_LiquidProfileTex,\s*float4\((.*?), 0.5, 0, 0\)\)",
                    r"textureLod(_LiquidProfileTex, vec2(\1, 0.5), 0.0)", source)
    source = source.replace("smoothstep(aa, -aa, distance)", "1.0 - smoothstep(-aa, aa, distance)")
    source = source.replace("return color;", "COLOR = color;")
    return textwrap.indent(floats(source), "    ")


def convert_backdrop(kernel, project):
    """Adapt PvGlass and its surface lighting to the screen copy preceding each ordered UI stage."""
    shader = (SOURCE / "PvGlass.shader").read_text(encoding="utf-8-sig")
    copyright_notice = shader[:shader.index('Shader "Maj/UI/PV Glass"')].rstrip()
    bindings = """float saturate(float value) {
    return clamp(value, 0.0, 1.0);
}

vec3 saturate_rgb(vec3 value) {
    return clamp(value, vec3(0.0), vec3(1.0));
}"""
    # The original vertex samples use logical atlas coordinates. Godot canvas texture V runs down.
    setup = """void vertex() {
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
    vec4 liquidTintAndMaterialDepth = vec4(sourceTint, MajGlassMaterialDepth(fillColor * tint.rgb * sourceTint));"""
    parts = [copyright_notice, "// Converted from PvGlass.shader, PvGaussian.shader and GlassSurfaceLighting.hlsl.",
             "shader_type canvas_item;\nrender_mode unshaded, blend_premul_alpha;", uniforms(shader), bindings,
             lighting(), sampler(kernel), helpers(shader), setup + "\n" + fragment(shader) + "\n}"]
    (project / "Runtime/PvGlass.gdshader").write_text("\n\n".join(parts) + "\n", encoding="utf-8")
    export_optics(project)
    convert_cover_frame(project)


def convert_cover_frame(project):
    """Translate the Unity cover's late glass rim and its original concentric inlay."""
    source = (SOURCE / "List/CoverDecorationGlass.shader").read_text(encoding="utf-8-sig")
    notice = source[:source.index('Shader "Maj/UI/List/Cover Decoration Glass"')].rstrip()
    body = source[source.index("                half4 artwork ="):source.index("            ENDHLSL")]
    body = textwrap.dedent(body.rstrip().removesuffix("}"))
    body = re.sub(r"#ifdef UNITY_UI_(?:CLIP_RECT|ALPHACLIP).*?#endif", "", body, flags=re.S)
    body = body.replace("MAJ_SAMPLE_TEX2D(_MainTex, input.uv.xy) + _TextureSampleAdd", "texture(TEXTURE, UV)")
    body = body.replace("input.uv.xy", "vec2(UV.x, 1.0 - UV.y)")
    body = body.replace("input.uv.z", "inlay.x").replace("input.uv.w", "inlay.y")
    body = body.replace("input.color", "tint").replace("input.screenPosition.xy / input.screenPosition.w", "SCREEN_UV")
    body = body.replace("rcp(determinant)", "1.0 / determinant")
    body = body.replace("tex2Dlod(_MajUiButtonBlurTexture, float4(sampleUV, 0, 0))",
                        "textureLod(back_buffer, sampleUV, 0.0)")
    body = body.replace("_MajUiButtonClipUvX", "capture_x").replace("_MajUiButtonClipUvY", "capture_y")
    body = body.replace("_MajUiButtonClipSampleBounds", "capture_bounds")
    body = body.replace("return 0;", "discard;").replace("return color;", "COLOR = color;")
    header = """// Converted from List/CoverDecorationGlass.shader and GlassSurfaceLighting.hlsl.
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
}"""
    code = "\n\n".join([notice, header, lighting(), "void fragment() {\n" + textwrap.indent(floats(body), "    ") + "\n}"])
    (project / "Runtime/CoverDecorationGlass.gdshader").write_text(code + "\n", encoding="utf-8")
