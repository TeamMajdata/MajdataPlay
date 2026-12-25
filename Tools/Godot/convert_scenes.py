"""Write Godot scenes from resolved Unity scene instances exported by GodotSceneExporter.

Run from the checkout with UNITY pointing to the editor in ProjectSettings/ProjectVersion.txt.
Set MAJ_SCENE_EXPORT to an empty intermediate directory outside Assets.

    "$UNITY" -batchmode -nographics -projectPath "$PWD" -quit \
        -executeMethod MajdataPlay.Editor.GodotSceneExporter.Export
    python3 Tools/Godot/convert_scenes.py "$MAJ_SCENE_EXPORT"

Export both variables before invoking Unity. Use --ffmpeg to refresh the title background.
"""

import argparse
import json
from pathlib import Path
import re
import shutil
import struct
import textwrap
import subprocess
import sys
import tempfile
import zlib
from functools import lru_cache

from convert_ui import ATLAS, OUTLINED, convert_quality_shaders
from convert_backdrop import convert_backdrop
from convert_text import (FONT_FILES, font_resources, font_size, horizontal, input_lines, label_lines, line_shift,
                          margin_resources, quoted, register_font, vector, vertical)


REPO = Path(__file__).resolve().parents[2]
PROJECT = REPO / "Godot"
FLOW = {"Init", "Title", "Login", "List", "Game", "Result", "SortFind", "Empty", "Setting", "Calibrator", "Practice", "TotalResult", "Test", "View",
        "SlideTest"}
# Scenes with the note controllers. Game and SlideTest also share the complete gameplay canvas.
PLAY_SCENES = {"Game": "Game.unity", "View": "unused/View.unity", "SlideTest": "Tests/SlideTest.unity"}
GAME_CANVAS = {"Game", "SlideTest"}
# Development scenes outside the scene flow. Their host exposes the serialized component settings.
TOOL_SCENES = {"SampleScene": "unused/SampleScene.unity", "FFmpegTest": "Tests/FFmpegTest.unity"}
VIDEO_PLAYER = "MajdataPlay.FFmpeg.FFmpegVideoPlayer"
SPINNER_CONTROLLER = "Assets/Animation/UI/LoadingAnimController.controller"
SKIN_BACKGROUND = "MajdataPlay.LoadSubBg"
BUILTIN_SPRITE = "Resources/unity_builtin_extra"
LUCIDE = Path("Assets/Sprites/UI/Icon/Lucide icons")
FONT_LICENSES = ("Assets/Fonts/General/NotoSansSymbols2/OFL.txt",
                 "Assets/TextMesh Pro/Fonts/LiberationSans - OFL.txt")
RECORD_ICONS = {
    "notReady": "Assets/Sprites/RecordStatusIcons/record_not_ready_white.png",
    "ready": "Assets/Sprites/RecordStatusIcons/record_ready_white.png",
    "recording": "Assets/Sprites/RecordStatusIcons/recording_white.png",
}
# Only named UI textures enter the port. Jackets and note skins are loaded from the checkout at runtime.
IMAGE_PATHS = {
    "Assets/Sprites/icon_0002.png",
    "Assets/Sprites/List/comment.png", "Assets/Sprites/Ribbon/圆形 270@3x.png",
    "Assets/Sprites/Ribbon/MajRadarBG.png", "Assets/Sprites/Ribbon/dices.png",
    "Assets/Sprites/Ribbon/text-search.png", "Assets/Sprites/List/settings_39dp_FFFFFF_FILL0_wght400_GRAD0_opsz40.png",
    "Assets/Sprites/Game/NoteMaskA.png", "Assets/Sprites/Game/NoteMaskB.png",
    "Assets/Sprites/Game/UIs/1080Circle.png", "Assets/Sprites/Game/UIs/128circle.png",
    "Assets/Sprites/Game/UIs/256circle.png", "Assets/Sprites/1080Circle_Rev.png",
    "Assets/Sprites/List/heart_minus_24dp_E3E3E3_FILL0_wght400_GRAD0_opsz24.png",
    "Assets/Sprites/List/heart_plus_24dp_E3E3E3_FILL0_wght400_GRAD0_opsz24.png",
    "Assets/Sprites/List/mountain_flag_96dp_E3E3E3_FILL0_wght400_GRAD0_opsz48.png",
    "Assets/Sprites/List/round_add_white_48dp.png", "Assets/Sprites/List/round_done_white_48dp.png",
    "Assets/Sprites/List/round_navigate_next_white_48dp.png", "Assets/Sprites/Ribbon/heart_empty.png",
    "Assets/Sprites/Ribbon/heart_full.png", "Assets/Sprites/Ribbon/fast_forward_256dp_FFFFFF_FILL0_wght400_GRAD0_opsz48.png",
    "Assets/Sprites/Ribbon/result_chart.png",
    "Assets/Sprites/Ribbon/titlerb_1.png", "Assets/Sprites/Ribbon/titlerb_2.png",
    "Assets/Sprites/Ribbon/newui@3x.png", "Assets/Sprites/Ribbon/icons.png",
    "Assets/Sprites/Result/ResultBackground.png", "Assets/Sprites/Result/ResultPanel.png",
    "Assets/Sprites/Game/Info.png", "Assets/Sprites/Game/UIs/color.png",
    "Assets/Sprites/loading.png", "Assets/Sprites/boxbg.png",
    "Assets/Sprites/error_512dp.png", "Assets/Sprites/help_512dp.png",
    "Assets/Sprites/Game/JudgeTimingGauge.png", "Assets/Sprites/Game/JudgeTimingGaugeCursor.png",
    "Assets/Sprites/Game/Pause icon.png", "Assets/Sprites/UI/play.png",
    "Assets/Sprites/button.png", "Assets/Sprites/outline.png",
    *((LUCIDE / icon).as_posix() for icon in (
        "Heart.svg", "check.svg", "cloud-alert.svg", "cloud-check.svg", "cloud-upload.svg",
        "message-square-text.svg", "undo-2.svg", "save.svg", "save-check.svg"
    )),
}

FEEDBACK_TEXTURE = "Assets/Sprites/Circle.png"
RING_FLASH = "Assets/Sprites/Game/outline_effect.bak.png"
HIT_SPRITES = {f"Assets/Sprites/Game/EffectSprites/{name}.png" for name in (
    "Hex", "Hex_Green", "Hex_Pink", "Star", "Star_Green", "Star_Pink", "TouchEff", "TouchEffparts_01", "TouchEffparts_02")}
HIT_SPRITES |= {f"Assets/Sprites/Game/{name}.png" for name in ("ColorBall", "Firework_new", "CircleMiss")}
# Textures drawn by the note and effect layers, which sample mipmaps like the Unity sprites.
FIELD_TEXTURES = HIT_SPRITES | {FEEDBACK_TEXTURE, RING_FLASH, "Assets/Sprites/Game/NoteMaskA.png",
                                "Assets/Sprites/Game/NoteMaskB.png"}
TEXTURE_PATHS = IMAGE_PATHS | {OUTLINED, FEEDBACK_TEXTURE, RING_FLASH, *RECORD_ICONS.values()}


@lru_cache(maxsize=None)
def png_size(path):
    with (REPO / path).open("rb") as image:
        header = image.read(24)
    return struct.unpack(">II", header[16:24])


def unique_name(original, used):
    cleaned = re.sub(r'[.:@/%"\x00-\x1f\\]', '_', original).strip() or "Node"
    name = cleaned
    suffix = 1
    while name in used:
        suffix += 1
        name = f"{cleaned}_{suffix}"
    used.add(name)
    return name


def layout(node, shift=0):
    """Emit anchors and offsets. A label's shift moves its rectangle by the inset from convert_text.py."""
    if node["rootCanvas"]:
        return ["anchor_right = 1.0", "anchor_bottom = 1.0"]
    lines = []
    shifts = (0, shift, 0, shift)
    for edge, anchor, offset, inset in zip(("left", "top", "right", "bottom"), node["anchors"], node["offsets"], shifts):
        lines.extend([f"anchor_{edge} = {anchor:.9g}", f"offset_{edge} = {offset + inset:.9g}"])
    lines.extend([f"rotation = {node['angle']:.9g}", "scale = " + vector("Vector2", node["scale"][:2]),
                  "pivot_offset_ratio = " + vector("Vector2", node["pivot"])])
    return lines


def spatial(node):
    x, y, z = node["position"]
    qx, qy, qz, qw = node["rotation"]
    return ["position = " + vector("Vector3", (x, y, -z)),
            "quaternion = " + vector("Quaternion", (-qx, -qy, qz, qw)),
            "scale = " + vector("Vector3", node["scale"])]


def difficulty_colors():
    database = (REPO / "Assets/Resources/Databases/RuntimeDatabase.asset").read_text()
    colors = database.split("_difficultyColors:", 1)[1].splitlines()[1:8]
    return [float(v) for line in colors for v in re.findall(r"[rgba]: ([0-9.]+)", line)]


def note_effects(effects):
    """Keep the source animation samples and the prefab's world units on the converted Notes node."""
    lines = [
        "metadata/touch_fan_angles = " + vector("PackedFloat32Array", effects["touch_fan_angles"]),
        "metadata/touch_hold_fan_angles = " + vector("PackedFloat32Array", effects["touch_hold_fan_angles"]),
        "metadata/wifi_positions = " + vector("PackedVector2Array", effects["wifi_positions"]),
        "metadata/wifi_transforms = " + vector("PackedVector3Array", effects["wifi_transforms"]),
        "metadata/wifi_result = " + vector("Vector3", effects["wifi_result"]),
        f'metadata/touch_offset = {effects["touch_offset"]:.9g}',
    ]
    for track in effects["native_slides"]:
        # Positions and Z angles in the original child order. The last entry is the judgment pose.
        index = track["index"]
        name = track["shape"]
        lines.append(f"metadata/slide_{index}_shape = " + json.dumps(name))
        lines.append(f"metadata/slide_{index}_poses = " + vector("PackedVector3Array", track["poses"]))
    for key, clip in effects["clips"].items():
        lines.append(f'metadata/{key}_rate = {clip["rate"]:.9g}')
        lines.append(f"metadata/{key}_frames = " + vector("PackedVector4Array", clip["frames"]))
        lines.append(f"metadata/{key}_visible = " + vector("PackedInt32Array", clip["visible"]))
    return lines


def sensor_runs(node):
    """Keep Unity's original raycast winners in physical channel order, including the two C sensors."""
    names = [f"{area}{number}" for area in "ABCDE" for number in range(1, 3 if area == "C" else 9)]
    actual = [child["name"] for child in node["children"] if child.get("sensor")]
    if names != actual:
        raise ValueError("The Init sensor order differs from the cabinet input order")
    runs = node["sensorRuns"]
    if len(runs) % 3 or set(runs[2::3]) != set(range(len(names))):
        raise ValueError("Missing Unity sensor samples")
    end = 0
    for start, length in zip(runs[0::3], runs[1::3]):
        if start < end or length <= 0 or start + length > 1280 * 1280:
            raise ValueError("Invalid sensor span in Init")
        end = start + length
    return vector("PackedInt32Array", runs)


def display_scale(size):
    """Return the pixels per unit of an orthographic camera with the given full height."""
    config = (PROJECT / "project.godot").read_text(encoding="utf-8")
    return int(re.search(r"window/size/viewport_height=(\d+)", config)[1]) / size


def prepare_test_display(roots):
    """Project the Test scene meshes and world-space TextMeshPro bounds using its orthographic camera."""
    camera = next(item for item in roots if "camera" in item)
    pixels = display_scale(camera["camera"]["size"])
    height = pixels * camera["camera"]["size"]
    objects = next(item for item in roots if item["name"] == "Objects")
    objects["test_position"] = [-camera["position"][0] * pixels, height / 2 + camera["position"][1] * pixels]
    for group in objects["children"]:
        x, y, _ = group["position"]
        group["test_position"] = [x * pixels, -y * pixels]
        for item in group["children"]:
            if "sensor" in item:
                triangles = [v * pixels * (-1 if i % 2 else 1) for i, v in enumerate(item["sensor"])]
                if len(triangles) % 6:
                    raise ValueError("Incomplete projected collider triangle")
                item["test_polygon"] = triangles
            elif "TMPro.TextMeshPro" in item["components"]:
                item["anchors"] = [0, 0, 0, 0]
                item["offsets"] = [value * pixels for value in item["offsets"]]
                item["fontSize"] *= pixels


@lru_cache(maxsize=1)
def note_layers():
    """Map the original pool children to their back-to-front groups in NoteHelper.Sorting."""
    helper = (REPO / "Assets/Scripts/Scenes/Game/Utils/NoteHelper.cs").read_text(encoding="utf-8-sig")
    body = re.search(r"enum NoteLayer\s*\{([^}]+)\}", helper)[1]
    order = re.findall(r"^\s*(\w+),?\s*$", body, re.MULTILINE)
    groups = {"TapPool": "Tap", "HoldPool": "Tap", "EachLines": "TapLines",
              "TapLines": "TapLines", "TouchPool": "Touch", "TouchHoldPool": "Touch"}
    return {name: order.index(layer) for name, layer in groups.items()}


def recorder_status(source, texture):
    """Resolve the game's status sprites and renderer tint by their serialized GUIDs."""
    result = []
    for key, path in RECORD_ICONS.items():
        meta = (REPO / (path + ".meta")).read_text(encoding="utf-8-sig")
        guid = re.search(r"guid: (\w+)", meta)[1]
        if not re.search(rf"^  _{key}: .*guid: {guid}", source, re.MULTILINE):
            raise ValueError(f"Unexpected recording sprite for {key}")
        width, height = png_size(path)
        sprite = {"image": path, "textureSize": [width, height], "region": [0, 0, width, height]}
        result.append(f"metadata/{key} = " + texture(sprite))
        if key == "notReady":
            tint = re.search(rf"m_Sprite: .*guid: {guid}.*\n  m_Color: \{{([^}}]+)\}}", source)[1]
            channels = [float(pair.split(":")[1]) for pair in tint.split(",")]
            result.append("self_modulate = " + vector("Color", channels))
    return result


def note_mask(source, texture):
    """Retain both approved SpriteMask textures, their Unity scale and the alpha test."""
    node_id = re.search(r"_noteMask: \{fileID: (\d+)\}", source)[1]
    mask = re.search(rf"--- !u!\d+ &{node_id}\n(.+?)(?=\n---|\Z)", source, re.DOTALL)[1]
    cutoff = re.search(r"m_MaskAlphaCutoff: ([\d.]+)", mask)[1]
    result = [f"metadata/alpha_cutoff = {cutoff}"]
    for key in ("A", "B"):
        path = f"Assets/Sprites/Game/NoteMask{key}.png"
        meta = (REPO / (path + ".meta")).read_text(encoding="utf-8-sig")
        guid = re.search(r"^guid: (\w+)", meta, re.MULTILINE)[1]
        if not re.search(rf"_maskSprite{key}: .*guid: {guid}", source):
            raise ValueError("The game's SpriteMask references have changed")
        pixels = re.search(r"spritePixelsToUnits: ([\d.]+)", meta)[1]
        width, height = png_size(path)
        sprite = {"image": path, "textureSize": [width, height], "region": [0, 0, width, height]}
        result.append(f"metadata/mask_{key} = " + texture(sprite))
        result.append(f"metadata/mask_{key}_pixels = {float(pixels)}")
        alpha = int(re.search(r"alphaUsage: (\d+)", meta)[1])
        result.append(f"metadata/mask_{key}_alpha_source = {alpha}")
    return result


@lru_cache(maxsize=None)
def spinner_line():
    """Export the rotation of the loading indicators in clockwise degrees per second."""
    clip = (REPO / "Assets/Animation/UI/LoadingAnim.anim").read_text(encoding="utf-8-sig")
    controller = (REPO / SPINNER_CONTROLLER).read_text(encoding="utf-8-sig")
    keys = re.findall(r"time: ([0-9.]+)\s+value: \{x: 0, y: 0, z: ([-0-9.]+)\}", clip)
    if len(keys) != 2 or keys[0] != ("0", "0") or "m_CanTransitionToSelf: 1" not in controller:
        raise ValueError("The loading clip has changed")
    speed = float(re.search(r"m_Speed: ([0-9.]+)", controller)[1])
    return f"metadata/spinner_speed = {-float(keys[1][1]) * speed / float(keys[1][0]):.9g}"


def transition_settings():
    """Export SceneSwitcher's references and timings."""
    scene = (REPO / "Assets/Scenes/Init.unity").read_text(encoding="utf-8-sig")
    switcher = (REPO / "Assets/Scripts/Global/SceneSwitcher.cs").read_text(encoding="utf-8-sig")
    for key in ("openDuration", "closeDuration", "coveredMaskSize", "triangleColumns",
                "triangleFadeSpan", "triangleGridRotation", "triangleSpinDegrees"):
        value = re.search(rf"^  _{key}: ([-0-9.]+)$", scene, re.MULTILINE)[1]
        yield f"metadata/{key} = {value}"
    color = re.search(r"  _loadingLightColor: \{([^}]+)\}", scene)[1]
    yield "metadata/loadingLightColor = " + vector("Color", [float(s.split(":")[1]) for s in color.split(",")])
    for key in ("CLOSE_CONTENT_START_SCALE", "OPEN_CONTENT_END_SCALE", "OVERLAY_IMAGE_DELAY_SEC",
                "LOADING_TEXT_FADE_DURATION_SEC", "AUTO_FADE_OUT_DELAY_MS"):
        value = re.search(rf"const (?:float|int) {key} = ([0-9.]+)f?;", switcher)[1]
        yield f"metadata/{key} = {value}"


def convert_transition_shader(project):
    """Translate the original triangle lattice and its circle mask to top-down canvas UVs."""
    source = REPO / "Assets/Rendering/Shaders/UI/TriangleGridTransition.shader"
    shader = source.read_text(encoding="utf-8-sig")
    mat = REPO / "Assets/Rendering/Materials/UI/TriangleGridTransition - ScreenFader.mat"
    material = mat.read_text(encoding="utf-8-sig")
    center = re.search(r"_Center: \{r: ([0-9.]+), g: ([0-9.]+)", material)
    lines = [f"// Converted from {source.relative_to(REPO)} and {mat.name}.",
             "shader_type canvas_item;", "render_mode unshaded;", "",
             f"const vec2 _Center = vec2({center[1]}, {center[2]});"]
    for key in ("_Radius", "_Feather"):
        value = float(re.search(rf"{key}: ([0-9.]+)", material)[1])
        lines.append(f"const float {key} = {value};")
    lines.append(re.search(r"const float SQRT_THREE = [0-9.]+;", shader)[0])
    for uniform in re.findall(r"float (_MajScene\w+);", shader):
        lines.append(f"uniform float {uniform};")
    body = textwrap.dedent(shader[shader.index("            float2 Rotate("):shader.index("            ENDHLSL")])
    body = body.replace("sincos(angle, sine, cosine);", "sine = sin(angle);\n    cosine = cos(angle);")
    body = body.replace("half4 frag(v2f input) : SV_Target\n{", "void fragment() {\n    vec2 uv = vec2(UV.x, 1.0 - UV.y);\n    vec4 tint = sprite_tint;")
    body = body.replace("input.texcoord", "uv").replace("input.color", "tint")
    body = re.sub(r"MAJ_SAMPLE_TEX2D\(_MainTex, (\w+)\) \+ _TextureSampleAdd",
                  r"texture(TEXTURE, vec2(\1.x, 1.0 - \1.y))", body)
    body = re.sub(r"\s*#ifdef UNITY_UI_ALPHACLIP[^#]*#endif", "", body)
    body = body.replace("float2", "vec2").replace("float3", "vec3").replace("half3", "vec3").replace("half4", "vec4")
    body = body.replace("lerp(", "mix(").replace("frac(", "fract(")
    body = body.replace("saturate(foldedTextureUv)", "clamp(foldedTextureUv, vec2(0.0), vec2(1.0))")
    # A Godot canvas fragment cannot return early or pass its built-in sampler to a helper on all backends.
    body = body.replace("if (coverage >=", "else if (coverage >=")
    body = body.replace("return vec4(", "COLOR = vec4(").replace("return fullColor;", "COLOR = fullColor;")
    prefix, grid = body.split("    // MainImage is the square")
    grid = "    // MainImage is the square" + grid.rstrip().removesuffix("}")
    body = prefix.rstrip() + "\n    else\n    {\n" + textwrap.indent(grid.rstrip(), "    ") + "\n    }\n}"
    lines.extend(["", "varying vec4 sprite_tint;", "", "void vertex() {", "    sprite_tint = COLOR;", "}", "",
                  "float saturate(float x) {", "    return clamp(x, 0.0, 1.0);", "}", "",
                  body.replace("return color;", "COLOR = color;")])
    target = project / "Runtime/TriangleGridTransition.gdshader"
    target.write_text("\n".join(lines) + "\n", encoding="utf-8")


@lru_cache(maxsize=None)
def render_queue(name):
    """Read the barriers in MajRenderPipeline without a new Unity editor assembly dependency."""
    bridge = REPO / "Assets/Plugins/MajdataPlay/Rendering/RenderPipelines/MajRenderPipeline/Runtime/MajUiBackdropBridge.cs"
    if name == "ButtonGlyphQueueLowerBound":
        if "ButtonGlyphQueueLowerBound = ButtonBodyQueue + 1;" not in bridge.read_text(encoding="utf-8-sig"):
            raise ValueError("The button foreground offset has changed")
        return render_queue("ButtonBodyQueue") + 1
    return int(re.search(rf"const int {name} = (\d+);", bridge.read_text(encoding="utf-8-sig"))[1])


def ui_parameters(parameters):
    """Keep the field types of the runtime material and serialized panel controls."""
    fields = []
    for key, value in parameters.items():
        if isinstance(value, list):
            tag = "Color" if key in {"_ShadowColor", "_OutlineColor"} else f"Vector{len(value)}"
            literal = vector(tag, value)
        elif isinstance(value, float):
            literal = format(value, ".9g")
            if "." not in literal and "e" not in literal:
                literal += ".0"
        else:
            literal = quoted(value)
        fields.append(f"{quoted(key)}: {literal}")
    return "{ " + ", ".join(fields) + " }"


def quality_image(node, texture):
    """Store the two approved atlas slices and the exact output of UiAtlasMeshGenerator."""
    source = node["quality"]
    yield "metadata/ui_shader = " + quoted(source["shader"])
    yield "metadata/ui_alpha = " + quoted(source["alpha"])
    fields = {k: v for k, v in source.items() if k.startswith("_") or k == "corners"}
    if fields.pop("_Color", [1, 1, 1, 1]) != [1, 1, 1, 1]:
        raise ValueError("Unexpected material tint on " + node["name"])
    if fields:
        yield "metadata/ui_parameters = " + ui_parameters(fields)
    if "outlined" in source:
        if node["image"] != ATLAS or source["outlined"] != OUTLINED or node["textureSize"] != [4096, 4096]:
            raise ValueError("The source UI atlas mapping has changed")
        for key, atlas in (("legacy", ATLAS), ("expanded", OUTLINED)):
            if not source[key] or len(source[key]) % 12:
                raise ValueError("Incomplete source triangle in " + node["name"])
            yield "metadata/ui_" + key + " = " + vector("PackedVector4Array", source[key])
            yield "metadata/ui_" + key + "_atlas = " + texture({"image": atlas, "textureSize": [4096, 4096],
                                                               "region": [0, 0, 4096, 4096]})
    if "liquidMaterial" in source:
        liquid = source["liquidMaterial"]
        yield f'metadata/liquid_queue = {liquid["queue"]}'
        if liquid["shader"] == "Maj/UI/List/Cover Decoration Glass":
            frame = {key: value for key, value in liquid.items() if key.startswith("_")}
            frame["role"] = "Peripheral"
            frame["captureQueue"] = render_queue("ButtonBodyQueue")
            frame["inlay"] = liquid.get("inlay", "")
            yield "metadata/cover_frame = " + ui_parameters(frame)
    if "before" in source:
        yield f'metadata/before_queue = {source["before"]}'
    if source.get("capture"):
        yield f'metadata/cover_queue = {render_queue("CategoryBackgroundQueue")}'
    if "backdrop" in node:
        panel = node["backdrop"].copy()
        role = panel["role"]
        name = {"Board": "BoardQueue", "Category": "CategoryQueue", "Peripheral": "ButtonBodyQueue"}[role]
        panel["captureQueue"] = render_queue(name)
        texture_path = panel.pop("source", None)
        if texture_path:
            if texture_path != ATLAS:
                raise ValueError("Unexpected source tint texture")
            yield "metadata/tint_atlas = " + texture({"image": ATLAS, "textureSize": [4096, 4096],
                                                     "region": [0, 0, 4096, 4096]})
        yield "metadata/backdrop = " + ui_parameters(panel)


def copy_source_fonts(project):
    """Retain the original font files and available license texts without changing their data."""
    for name in sorted(FONT_FILES.union(FONT_LICENSES)):
        source, target = REPO / name, project / name
        if not target.exists() or source.read_bytes() != target.read_bytes():
            target.parent.mkdir(parents=True, exist_ok=True)
            shutil.copyfile(source, target)


def fitter_lines(node):
    """Keep the axes of a ContentSizeFitter and the padding of its layout group for text set at runtime."""
    if "fit" in node:
        fit = node["fit"]
        yield "metadata/content_fit = " + vector("Vector2i", fit["axes"])
        yield "metadata/content_padding = " + vector("Vector4", fit["padding"])


def warn_skipped(scene_name, path, image):
    """Report a source picture which is not on the approved list and is therefore absent from the port."""
    print(f"Warning: {scene_name} {path} is converted without its image {image}", file=sys.stderr)


def play_settings(scene_name, original):
    """Read the palettes and test settings serialized on the source note controllers."""
    for key in ("buttonGoodColor", "buttonGreatColor", "buttonPerfectColor"):
        field = re.search(rf"  {key}: \{{([^}}]+)\}}", original)[1]
        values = [float(component.split(":")[1]) for component in field.split(",")]
        yield f"metadata/{key} = " + vector("Color", values)
    if scene_name in GAME_CANVAS:
        for field in ("mainScreenInfoDisplayerColorPalette", "subScreenInfoDisplayerColorPalette"):
            block = re.search(rf"  _{field}:\n((?:  - \{{[^}}]+\}}\n)+)", original)[1]
            values = [float(channel) for channel in re.findall(r"[rgba]: ([0-9.]+)", block)]
            if len(values) != 40:
                raise ValueError(f"Invalid ObjectCounter palette {field}")
            yield f"metadata/{field} = " + vector("PackedColorArray", values)
        combo = re.search(r"^  ComboColor: \{([^}]+)\}", original, re.MULTILINE)[1]
        values = [float(component.split(":")[1]) for component in combo.split(",")]
        yield "metadata/comboColor = " + vector("Color", values)
    if scene_name == "Game":
        yield from info_header_clips()
    if scene_name == "SlideTest":
        yield from slide_test_settings(original)


def info_header_clips():
    """Read the horizontal scale keys which GamePlayManager plays on the title of the center display."""
    folder = REPO / "Assets/Animation/BGInfoHeader"
    controller = (folder / "BGInfoHeader.controller").read_text(encoding="utf-8-sig")
    transitions = re.findall(r"m_TransitionDuration: (\S+)", controller)
    if set(transitions) != {"0"} or set(re.findall(r"m_Speed: (\S+)", controller)) != {"1"}:
        raise ValueError("The info header controller has changed")
    for key, name in (("infoHeaderFadeIn", "FadeInAnim"), ("infoHeaderFadeOut", "FadeOutAnim")):
        clip = (folder / f"{name}.anim").read_text(encoding="utf-8-sig")
        curve = clip.split("  m_ScaleCurves:", 1)[1].split("  m_FloatCurves:", 1)[0]
        keys = re.findall(r"time: (\S+)\s+value: \{x: (\S+), y: 1, z: 1\}", curve)
        flat = re.findall(r"(?:in|out)Slope: \{x: 0, y: 0, z: 0\}", curve)
        if len(keys) < 2 or len(flat) != 2 * len(keys) or curve.count("time: ") != len(keys):
            raise ValueError(f"Unexpected keys in {name}")
        yield f"metadata/{key} = " + vector("PackedVector2Array", [float(value) for pair in keys for value in pair])


def slide_test_settings(original):
    """Bind every serialized field of SlideTestManager to the exported property of its Godot host."""
    script = REPO / "Assets/Scripts/TestScenes/SlideTest/SlideTestManager.cs"
    guid = re.search(r"guid: (\w+)", script.with_suffix(".cs.meta").read_text(encoding="utf-8-sig"))[1]
    block = re.search(rf"m_Script: .*guid: {guid}.*\n((?:  .*\n)+)", original)[1]
    serialized = dict(re.findall(r"^  (_\w+): (.*)$", block, re.MULTILINE))
    code = script.read_text(encoding="utf-8-sig")
    fields = re.findall(r"\[SerializeField\](?:\s*\[[^\n]+\])*\s*private (\S+) (_\w+)(?: = ([^;]+))?;", code)
    if not serialized.keys() <= {name for _, name, _ in fields}:
        raise ValueError("SlideTestManager no longer declares a serialized field")
    for kind, name, initial in fields:
        value = serialized.get(name)
        if value is None:
            # The scene predates this field, so Unity keeps the initial value of the class.
            option = initial.removeprefix(kind + ".")
            enum = next((REPO / "Assets/Scripts").rglob(kind + ".cs")).read_text(encoding="utf-8-sig")
            enum = re.sub(r"//.*", "", enum)
            body = re.search(rf"enum {kind}\s*\{{([^}}]+)\}}", enum)[1]
            value = str(re.findall(r"^\s*(\w+),?\s*$", body, re.MULTILINE).index(option))
        if value == "{fileID: 0}":
            continue
        if kind == "string":
            value = quoted(value.strip("'"))
        elif kind == "bool":
            value = "true" if value == "1" else "false"
        elif kind == "float":
            value = str(float(value))
        yield f"{name[1].upper()}{name[2:]} = {value}"


def component_fields(original, name):
    """Read the plain serialized fields of the only component with this class name."""
    block = re.search(rf"m_EditorClassIdentifier: \S+::{re.escape(name)}\n((?:  .*\n)+)", original)[1]
    # Unity folds long quoted strings. A line break stands for one space.
    block = re.sub(r"\n    (?=[^\n]*'\n)", " ", block)
    return {(match[1] or match[2]): match[3] for match in
            re.finditer(r"^ +(?:<(\w+)>k__BackingField|(\w+)): (.*)$", block, re.MULTILINE)}


def tool_settings(scene_name, original):
    """Bind the serialized settings of a development scene to the exported properties of its Godot host."""
    size = re.search(r"m_ReferenceResolution: \{x: (\d+), y: (\d+)\}", original).groups()
    yield "metadata/reference_size = " + vector("Vector2i", [int(value) for value in size])
    if scene_name == "SampleScene":
        color = re.search(r"m_BackGroundColor: \{r: ([^,]+), g: ([^,]+), b: ([^,]+),", original).groups()
        yield "metadata/background = " + vector("Color", [float(value) for value in color] + [1.0])
        fields = component_fields(original, "MajdataPlay.Scenes.Other.MultiHttpTest")
        for name in ("testUrl", "method", "payload"):
            yield f"{name[0].upper()}{name[1:]} = " + quoted(fields[name].strip("'"))
        yield f'ConcurrentRequests = {fields["concurrentRequests"]}'
        return
    fields = component_fields(original, VIDEO_PLAYER)
    yield "Source = " + quoted(fields["_source"])
    for name in ("PlayOnAwake", "Loop", "_preferHardwareDecoding", "_preferNativeTextures", "_requireHardwareDecoding"):
        key = name.lstrip("_")
        yield f"{key[0].upper()}{key[1:]} = " + ("true" if fields[name] == "1" else "false")
    yield f'PlaybackRate = {float(fields["_playbackRate"])}'
    for name in ("BufferedFrameLimit", "IOTimeoutSeconds"):
        yield f"{name} = {fields[name]}"
    fields = component_fields(original, "MajdataPlay.FFmpeg.FFmpegCameraCapturer")
    for name in ("Width", "Height", "FrameRate", "PreferredEncoderType", "MaximumSoftwareThreads", "Format",
                 "BitRate", "MaximumBitRate", "RateControlMode"):
        yield f"{name} = {fields[name]}"
    yield f'CaptureFrameLimit = {fields["_bufferedFrameLimit"]}'


def convert(source, destination, scene_name, project, prefab=False):
    roots = json.loads(source.read_text(encoding="utf-8-sig"))
    lines = [f'[node name={quoted(scene_name)} type="Node"]']
    if prefab:
        lines.clear()
    resources = {}
    regions = {}
    masks = {}
    fonts = {}
    margins = {}
    if scene_name in FLOW or scene_name in TOOL_SCENES:
        lines.append('script = ExtResource("scene")')

    if scene_name in TOOL_SCENES:
        original = (REPO / "Assets/Scenes" / TOOL_SCENES[scene_name]).read_text(encoding="utf-8-sig")
        lines.extend(tool_settings(scene_name, original))
    if scene_name == "Init":
        lines.extend(transition_settings())
    if scene_name in PLAY_SCENES:
        original = (REPO / "Assets/Scenes" / PLAY_SCENES[scene_name]).read_text(encoding="utf-8-sig")
        lines.extend(play_settings(scene_name, original))
    if scene_name == "View":
        # The editor canvas is landscape and scales against the height of its own orthographic camera.
        original = (REPO / "Assets/Scenes/unused/View.unity").read_text(encoding="utf-8-sig")
        values = re.search(r"m_ReferenceResolution: \{x: (\d+), y: (\d+)\}", original)
        lines.append("metadata/reference_size = " + vector("Vector2i", [int(v) for v in values.groups()]))
    if scene_name == "Test":
        prepare_test_display(roots)
    if scene_name == "Login":
        # Read the exact colors serialized on the source login controller.
        scene = (REPO / "Assets/Scenes/Login.unity").read_text(encoding="utf-8-sig")
        for key in ("errorColor", "succeedColor"):
            field = re.search(rf"  _{key}: \{{([^}}]+)\}}", scene)[1]
            values = [float(component.split(":")[1]) for component in field.split(",")]
            lines.append(f"metadata/{key} = " + vector("Color", values))
    if scene_name == "Result":
        scene = (REPO / "Assets/Scenes/Result.unity").read_text(encoding="utf-8-sig")
        for key in ("critColor", "perfectColor", "greatColor", "goodColor"):
            field = re.search(rf"  {key}: \{{([^}}]+)\}}", scene)[1]
            values = [float(component.split(":")[1]) for component in field.split(",")]
            lines.append(f"metadata/{key} = " + vector("Color", values))
    if scene_name in {"Game", "List", "Result", "TotalResult"}:
        lines.append("metadata/difficulty_colors = " + vector("PackedColorArray", difficulty_colors()))

    def texture(node):
        path = node["image"]
        if path not in TEXTURE_PATHS:
            raise ValueError(f"Unapproved image in {scene_name}")
        if path not in resources:
            target = project / path
            target.parent.mkdir(parents=True, exist_ok=True)
            if not target.exists() or target.read_bytes() != (REPO / path).read_bytes():
                shutil.copyfile(REPO / path, target)
            resources[path] = str(len(resources) + 1)
        image = f'ExtResource("{resources[path]}")'
        if path.endswith(".svg"):
            license_path = LUCIDE / "LICENSE.txt"
            shutil.copyfile(REPO / license_path, project / license_path)
            return image
        width, height = node["textureSize"]
        if node["region"] == [0, 0, width, height] or "border" in node:
            return image
        # Unity sprite rectangles use the imported resolution, which can differ from the PNG.
        original_width, original_height = png_size(path)
        if path in {"Assets/Sprites/Ribbon/newui@3x.png", "Assets/Sprites/Ribbon/icons.png"}:
            # The checked-in .import files use Unity's 4096 pixel atlas limit.
            original_width, original_height = width, height
        scale = (original_width / width, original_height / height)
        rect = tuple(value * scale[i % 2] for i, value in enumerate(node["region"]))
        key = (image, rect)
        if key not in regions:
            regions[key] = "atlas_" + str(len(regions) + 1)
        return f'SubResource("{regions[key]}")'

    def visit(nodes, parent, active):
        used = set()
        for node in nodes:
            name = unique_name(node["name"], used)
            live = active and node["active"]
            kind = "Node3D"
            if scene_name == "Init" and name == "IOManager" and parent == ".":
                kind = "Node2D"
            elif scene_name == "Init" and parent == "IOManager" and "sensor" in node:
                kind = "MeshInstance2D"
            elif scene_name in PLAY_SCENES and name == "Firework" and parent.endswith("FireworkEffect"):
                kind = "Node2D"
            elif "feedback" in node:
                kind = "Node2D"
            elif "movie" in node:
                kind = "TextureRect"
            elif "test_polygon" in node:
                kind = "Polygon2D"
            elif "test_position" in node:
                kind = "Node2D"
            elif scene_name == "View" and name in {"CenterDisplayer", "Background"}:
                kind = "Control"
            elif scene_name == "Init" and parent == "Canvas_Background/Main_Display/GlobalBackgroundVideo":
                kind = "VideoStreamPlayer"
            elif scene_name in PLAY_SCENES and parent == "." and name == "Notes":
                kind = "Node2D"
            elif scene_name in PLAY_SCENES and parent == "Notes" and name in note_layers():
                kind = "Node2D"
            elif scene_name in PLAY_SCENES and parent == "." and name == "NoteAudioManager":
                kind = "AudioStreamPlayer"
            elif "anchors" in node:
                kind = "Control"
                if parent.endswith("JudgeTimingGauge/Scales") and "UnityEngine.UI.RawImage" in node["components"]:
                    kind = "ColorRect"
                elif name == "Radar" and "UnityEngine.UI.RawImage" in node["components"]:
                    kind = "ColorRect"
                elif SKIN_BACKGROUND in node["components"]:
                    kind = "TextureRect"
                elif "MajdataPlay.Scenes.Game.RecorderStatusDisplayer" in node["components"]:
                    kind = "TextureRect"
                elif "MajdataPlay.Scenes.Game.ChartVisualDisplayer" in node["components"]:
                    kind = "TextureRect"
                elif name == "Icon" and "/CollectionList/Collections/" in parent:
                    kind = "TextureRect"
                elif name == "Graph" and parent.endswith("NoteDiffGraph"):
                    kind = "TextureRect"
                elif name == "UserIcon" and parent.endswith("UserInfo/UserIconBg"):
                    kind = "TextureRect"
                elif scene_name == "Login" and name == "QRCode":
                    kind = "TextureRect"
                elif name == "VideoRenderer" and "UnityEngine.UI.RawImage" in node["components"]:
                    kind = "TextureRect"
                elif "text" in node:
                    kind = "Label"
                    if scene_name == "List" and "/CoverList/Inicators/" in parent and node["text"].startswith("<#"):
                        kind = "RichTextLabel"
                    if scene_name in {"SortFind", "Login", "Result"} and parent.endswith("/Text Area"):
                        kind = "LineEdit"
                elif scene_name == "Init" and parent == "GlobalCanvas/Main_Display/Image" and name == "Image":
                    # Keep the original rect without the reserved art.
                    kind = "TextureRect"
                elif name in {"CoverImage", "SongCover", "Cover"} and "image" in node:
                    kind = "TextureRect"
                elif "outlined" in node.get("quality", {}):
                    kind = "TextureRect"
                elif node.get("image") in IMAGE_PATHS and any(node.get("border", [])):
                    kind = "NinePatchRect"
                elif node.get("image") in IMAGE_PATHS:
                    kind = "TextureRect"
                elif node.get("image") == "":
                    kind = "ColorRect"
                elif scene_name in TOOL_SCENES and node.get("image") == BUILTIN_SPRITE:
                    # Unity's built-in button sprite is white and cannot be redistributed.
                    kind = "ColorRect"
                elif VIDEO_PLAYER in node["components"]:
                    kind = "TextureRect"
            elif "camera" in node and node["camera"]["enabled"] and live:
                kind = "Camera3D"
            if kind == "Control" and node.get("image"):
                warn_skipped(scene_name, f"{parent}/{name}", node["image"])
            ownership = f" parent={quoted(parent)}" if parent else ""
            lines.extend(["", f'[node name={quoted(name)} type="{kind}"{ownership}]'])
            for key in ("_thumbUpGoldColor", "_thumbUpGreenColor", "_thumbUpNormalColor", "_apColor", "_fcColor"):
                if key in node:
                    lines.append(f"metadata/{key[1:]} = " + vector("Color", node[key]))
            if "drawStage" in node:
                lines.append(f'metadata/draw_queue = {render_queue(node["drawStage"])}')
            if "liquidQueue" in node:
                lines.append(f'metadata/liquid_queue = {node["liquidQueue"]}')
            if "quality" in node:
                lines.extend(quality_image(node, texture))
            if "indicatorPaths" in node:
                lines.append("metadata/indicator_paths = " + quoted(node["indicatorPaths"]))
            if "marquee" in node:
                lines.append("metadata/marquee = " + vector("Vector3", node["marquee"]))
            if "button" in node:
                button = node["button"]
                if button["ease"] != "OutQuad":
                    raise ValueError(f"Unsupported Unity button easing in {scene_name}/{name}")
                for key in ("_bindButton", "_bindSensor"):
                    lines.append(f"metadata/{key[1:]} = " + vector("PackedInt32Array", button[key]))
                for key in ("_holdTriggerTime", "_releasedScale", "_pressedScale", "_collapsedScale", "_animationDuration"):
                    lines.append(f"metadata/{key[1:]} = {button[key]:.9g}")
                lines.append("metadata/ease = " + quoted(button["ease"]))
                if "circle" in button:
                    lines.append("metadata/holdCircle = " + quoted(button["circle"] or "."))
                    for key in ("_startColor", "_endColor"):
                        lines.append(f"metadata/{key[1:]} = " + vector("Color", button[key]))
            if "cabinetColors" in node:
                lines.append("metadata/cabinetColors = " + vector("PackedColorArray", node["cabinetColors"]))
            if "_rankerRankColors" in node:
                lines.append("metadata/rankerRankColors = " + vector("PackedColorArray", node["_rankerRankColors"]))
            if "_radarFillColors" in node:
                for key in ("_radarFillColors", "_radarOutlineColors"):
                    lines.append(f"metadata/{key[1:]} = " + vector("PackedColorArray", node[key]))
                lines.append(f"metadata/outlineWidth = {node['outlineWidth']:.9g}")
            if "languageKey" in node:
                lines.append("metadata/language_key = " + quoted(node["languageKey"]))
            for key, icon in node.get("icons", {}).items():
                if icon["image"] not in IMAGE_PATHS:
                    raise ValueError(f"Unexpected icon source for {scene_name} {name} {key}")
                lines.append(f"metadata/{key}_icon = " + texture(icon))
                lines.append(f"metadata/{key}_color = " + vector("Color", icon["color"]))
            if "title_positions" in node:
                lines.append("metadata/selectedIconPosition = " + vector("Vector2", node["selectedIconPosition"]))
                for key in ("selectedIconScale", "unselectedTitleInset"):
                    lines.append(f"metadata/{key} = {node[key]:.9g}")
                lines.append("metadata/title_positions = " + vector("PackedFloat32Array", node["title_positions"]))
                for key in ("selected_background", "selected_text"):
                    lines.append(f"metadata/{key} = " + vector("Color", node[key]))
                for key in ("_selectedWidth", "_selectedTitleInset", "_selectedFontSize"):
                    lines.append(f"metadata/{key[1:]} = {node[key]:.9g}")
            if "option_positions" in node:
                lines.append("metadata/option_positions = " + vector("PackedVector3Array", node["option_positions"]))
                lines.append("metadata/option_colors = " + vector("PackedColorArray", node["option_colors"]))
            if kind == "VideoStreamPlayer":
                lines.extend(['stream = ExtResource("title_video")', "expand = true", "loop = true",
                              "mouse_filter = 2", "anchor_top = 1.0", "anchor_right = 1.0",
                              "anchor_bottom = 1.0", 'offset_top = -1080.0'])
            elif "anchors" in node:
                lines.extend(fitter_lines(node))
                lines.extend(layout(node, line_shift(node) if kind == "Label" else 0))
                lines.append("mouse_filter = 0" if kind == "LineEdit" else "mouse_filter = 2")
            elif kind == "Control":
                lines.extend(["anchor_right = 1.0", "anchor_bottom = 1.0", "mouse_filter = 2"])
            elif kind == "Polygon2D":
                points = node["test_polygon"]
                lines.append("polygon = " + vector("PackedVector2Array", points))
                faces = [f"PackedInt32Array({i}, {i+1}, {i+2})" for i in range(0, len(points) // 2, 3)]
                lines.append("polygons = [" + ", ".join(faces) + "]")
            elif "test_position" in node:
                origin = list(node["test_position"])
                if name == "Objects":
                    config = (PROJECT / "project.godot").read_text(encoding="utf-8")
                    origin[0] += int(re.search(r"window/size/viewport_width=(\d+)", config)[1]) / 2
                lines.append("position = " + vector("Vector2", origin))
            elif kind == "MeshInstance2D" and parent == "IOManager":
                lines.append("visible = false")
                lines.append("metadata/sensor_border = " + vector("PackedVector2Array", node["sensorBorder"]))
            elif kind == "Node2D" and name == "IOManager":
                # Keep the original raycast table separate from the two display meshes.
                lines.append("metadata/sensor_runs = " + sensor_runs(node))
                lines.append("position = Vector2(0, 0)")
            elif kind == "Node2D" and name == "Firework":
                lines.append("material = SubResource(\"firework\")")
            elif "feedback" in node:
                feedback = node["feedback"]
                if feedback["sprite"] != FEEDBACK_TEXTURE:
                    raise ValueError("Unexpected touch feedback sprite")
                width, height = png_size(feedback["sprite"])
                image = {"image": feedback["sprite"], "textureSize": [width, height],
                         "region": [0, 0, width, height]}
                lines.append("metadata/feedback_texture = " + texture(image))
                lines.append(f'metadata/feedback_units = {feedback["units"]}')
                lines.append(f'metadata/feedback_rate = {feedback["rate"]}')
                lines.append("metadata/feedback_scales = " + vector("PackedVector2Array", feedback["scales"]))
                lines.append("metadata/feedback_colors = " + vector("PackedColorArray", feedback["colors"]))
            elif "movie" in node:
                # Older View instances still carry the old .mp4 suffix.
                movie = node["movie"].removesuffix(".mp4")
                if movie not in {"/MovieBG/GameOver", "/MovieBG/allperfect", "/MovieBG/fullcombo"}:
                    raise ValueError("Unexpected effect video reference")
                lines.append("metadata/movie = " + quoted(movie.lstrip("/")))
                lines.append("metadata/movie_rect = " + vector("Rect2", node["movie_rect"]))
                lines.append("flip_v = true")
                lines.append("mouse_filter = 2")
            elif kind == "Node2D" and parent == "Notes":
                if node["rotation"] != [0, 0, 0, 1]:
                    raise ValueError(f"Unexpected source rotation on {name}")
                x, y, _ = node["position"]
                lines.append("position = " + vector("Vector2", [x, -y]))
                lines.append("scale = " + vector("Vector2", node["scale"][:2]))
                layer = note_layers()[name]
                if name == "TouchHoldPool":
                    layer -= 1  # NoteHelper.Sorting.NoteLayer.TouchHoldBorder
                lines.append(f"z_index = {layer}")
            elif kind == "Node2D":
                lines.append('script = ExtResource("field")')
                lines.extend(note_effects(node["effects"]))
            elif kind != "AudioStreamPlayer":
                lines.extend(spatial(node))
            if scene_name in PLAY_SCENES and name == "Outline" and parent == ".":
                flash = node["ringFlash"]
                sprite = flash["sprite"]
                if sprite["image"] != RING_FLASH:
                    raise ValueError("Unexpected classic outline sprite")
                lines.append("metadata/ring_texture = " + texture(sprite))
                lines.append("metadata/ring_tint = " + vector("Color", sprite["color"]))
                lines.append("metadata/ring_center = " + vector("Vector2", flash["center"]))
                lines.append("metadata/ring_size = " + vector("Vector2", flash["size"]))
                lines.append(f'metadata/ring_angle = {flash["angle"]:.9g}')
                lines.append(f'metadata/ring_rate = {flash["rate"]:.9g}')
                lines.append("metadata/ring_alpha = " + vector("PackedFloat32Array", flash["alpha"]))
            if "sensor" in node and parent == "IOManager":
                lines.append("metadata/sensor_triangles = " + vector("PackedVector2Array", node["sensor"]))
            if "opacity" in node:
                lines.append(f'modulate = Color(1, 1, 1, {node["opacity"]:.9g})')
            if "UnityEngine.UI.RectMask2D" in node["components"]:
                lines.append("clip_contents = true")
            if not node["active"]:
                lines.extend(["visible = false", "process_mode = 4"])
            if kind in {"Label", "RichTextLabel", "LineEdit"}:
                if "fontSources" not in node and (scene_name in FLOW or prefab):
                    raise ValueError(f"Missing source font for {scene_name}/{name}. Refresh the Unity export.")
                if "fontSources" in node and kind != "Label":
                    lines.append(register_font(node, kind, fonts))
            if kind == "LineEdit":
                lines.extend(["flat = true", "select_all_on_focus = false"])
                if scene_name == "Login" and "/Password input/" in parent:
                    lines.extend(["secret = true", "context_menu_enabled = false", "virtual_keyboard_type = 6"])
                lines.append(f"theme_override_font_sizes/font_size = {font_size(node)}")
                lines.extend(input_lines(node["input"], node["color"]))
            if kind == "RichTextLabel":
                # Both source badges use the same TMP color spans. Only the keyword changes at runtime.
                spans = re.findall(r"<#([0-9A-Fa-f]{6})>([^<]*)", node["text"])
                first, second = spans[:2]
                lines.append("metadata/prefix = " + quoted(first[1]))
                lines.append("metadata/content = " + quoted(second[1] if parent.endswith("/Mod") else ""))
                for key, color in (("prefix_color", first[0]), ("content_color", second[0])):
                    rgb = [int(color[i:i + 2], 16) / 255 for i in (0, 2, 4)]
                    lines.append(f"metadata/{key} = " + vector("Color", rgb + [1.0]))
                lines.append(f"theme_override_font_sizes/normal_font_size = {font_size(node)}")
                lines.extend(["scroll_active = false", "autowrap_mode = 0"])
                lines.extend([f'horizontal_alignment = {horizontal(node["alignment"])}',
                              f'vertical_alignment = {vertical(node["alignment"])}'])
            elif kind == "Label":
                lines.extend(label_lines(node, fonts, margins))
            elif kind in {"TextureRect", "NinePatchRect"}:
                if node.get("image") in IMAGE_PATHS:
                    reference = node
                    if "outlined" in node.get("quality", {}):
                        reference = {key: value for key, value in node.items() if key != "border"}
                    lines.append("texture = " + texture(reference))
                if kind == "TextureRect":
                    if name == "VideoRenderer" or VIDEO_PLAYER in node["components"]:
                        lines.append("flip_v = true")
                    lines.extend(["expand_mode = 1", f"stretch_mode = {5 if node.get('preserveAspect', False) else 0}"])
                else:
                    lines.append("region_rect = " + vector("Rect2", node["region"]))
                    for edge, border in zip(("left", "top", "right", "bottom"), node["border"]):
                        lines.append(f"patch_margin_{edge} = {round(border)}")
            elif kind == "Camera3D":
                camera = node["camera"]
                lines.extend([f"projection = {int(camera['orthogonal'])}", f"size = {camera['size']}",
                              f"fov = {camera['fov']}", f"near = {camera['near']}", f"far = {camera['far']}"])
            if scene_name in GAME_CANVAS and name == "NoteMask" and "UnityEngine.SpriteMask" in node["components"]:
                lines.extend(note_mask(original, texture))
            if scene_name in GAME_CANVAS and "MajdataPlay.Scenes.Game.RecorderStatusDisplayer" in node["components"]:
                lines.extend(recorder_status(original, texture))
            if scene_name == "Init" and parent == "GlobalCanvas/Main_Display/Image" and name == "Image":
                lines.append('material = SubResource("transition")')
            elif "radius" in node and kind == "TextureRect":
                key = (node["radius"], node["feather"])
                if key not in masks:
                    masks[key] = "mask_" + str(len(masks) + 1)
                lines.append(f'material = SubResource("{masks[key]}")')
            # The modulation of an input field would also tint its selection.
            if "color" in node and kind != "LineEdit":
                color = list(node["color"])
                if kind == "RichTextLabel":
                    # TMP markup supplies both foreground colors, including the symbol.
                    color[:3] = [1.0, 1.0, 1.0]
                if not node["graphicEnabled"]:
                    color[3] = 0
                lines.append("self_modulate = " + vector("Color", color))
            if node.get("controller") == SPINNER_CONTROLLER:
                lines.append(spinner_line())
            lines.append("metadata/unity_components = " + quoted(node["components"]))
            child_parent = name if parent == "." else f"{parent}/{name}"
            visit(node["children"], child_parent if parent else ".", live)

    visit(roots, "" if prefab else ".", True)
    header = scene_header(scene_name, lines, resources, masks, fonts, margins, regions)
    destination.parent.mkdir(parents=True, exist_ok=True)
    destination.write_text("\n".join(header + [""] + lines) + "\n", encoding="utf-8")


def scene_header(scene_name, lines, resources, masks, fonts, margins, regions):
    """Declare the files and generated resources in the order of their first use."""
    header = ["[gd_scene format=3]", ""]
    if scene_name in FLOW or scene_name in TOOL_SCENES:
        header.append('[ext_resource type="Script" path="res://Runtime/' + scene_name.removesuffix("Scene") + 'Scene.cs" id="scene"]')
    if scene_name in PLAY_SCENES:
        header.append('[ext_resource type="Script" path="res://Runtime/Playfield.cs" id="field"]')
    if scene_name == "Init":
        header.append('[ext_resource type="VideoStream" path="res://Assets/MovieBG/title.ogv" id="title_video"]')
        header.append('[ext_resource type="Shader" path="res://Runtime/TriangleGridTransition.gdshader" id="transition"]')
    if masks:
        header.append('[ext_resource type="Shader" path="res://Runtime/CoverMask.gdshader" id="mask"]')
    if scene_name in PLAY_SCENES:
        header.append('[ext_resource type="Shader" path="res://Runtime/Firework.gdshader" id="firework"]')
    for path, identifier in resources.items():
        header.append(f'[ext_resource type="Texture2D" path={quoted("res://" + path)} id="{identifier}"]')
    if 'script = ExtResource("text_fit")' in lines:
        header.append('[ext_resource type="Script" path="res://Runtime/FittedLabel.cs" id="text_fit"]')
    header.extend(font_resources(fonts))
    header.extend(margin_resources(margins))
    if scene_name in PLAY_SCENES:
        header.extend(["", '[sub_resource type="ShaderMaterial" id="firework"]', 'shader = ExtResource("firework")'])
    if scene_name == "Init":
        header.extend(["", '[sub_resource type="ShaderMaterial" id="transition"]', 'shader = ExtResource("transition")'])
    for (radius, feather), identifier in masks.items():
        header.extend(["", f'[sub_resource type="ShaderMaterial" id="{identifier}"]',
                       'shader = ExtResource("mask")', f"shader_parameter/radius = {radius}",
                       f"shader_parameter/feather = {feather}"])
    for (image, rect), identifier in regions.items():
        header.extend(["", f'[sub_resource type="AtlasTexture" id="{identifier}"]',
                       "atlas = " + image, "region = " + vector("Rect2", rect), "filter_clip = true"])
    return header


def convert_note_material(project):
    """Convert the source instanced Break and Hold fragment code, retaining the ring mask."""
    source = Path("Assets/Rendering/Shaders/Notes/Common.shader")
    shader = (REPO / source).read_text(encoding="utf-8-sig")
    fragment = shader[shader.index("                float wave ="):shader.index("            ENDHLSL")]
    fragment = textwrap.dedent(fragment.rstrip().removesuffix("}")).rstrip()
    # MajCameraRenderer publishes _Time.x as the game time divided by twenty.
    fragment = fragment.replace("_Time.x", "(TIME / 20.0)").replace("shineMode", "shine_mode")
    fragment = fragment.replace("half3", "vec3").replace("half ", "float ").replace("lerp(", "mix(")
    fragment = fragment.replace("0.65, 0)", "0.65, 0.0)").replace("-0.55, 0)", "-0.55, 0.0)")
    fragment = fragment.replace("return half4(finalColor, renderTex.a);", "COLOR = vec4(finalColor, renderTex.a);")
    template = """// Unity SpriteMask, SpriteMaskInteraction.VisibleOutsideMask on the ring note layers.
shader_type canvas_item;
uniform bool use_mask = false;
varying flat float shine_mode;
uniform sampler2D mask_texture : filter_linear_mipmap, repeat_disable;
uniform float alpha_cutoff;
uniform int alpha_source;
uniform vec2 mask_origin;
uniform vec2 mask_size;
varying vec2 mask_uv;

void vertex() {
    // The original shine variants use white sprite modulation. Carry the instance
    // material in RGB so adjacent canvas primitives can use different materials.
    shine_mode = 0.0;
    if (COLOR.rgb == vec3(0.0, 1.0, 0.0)) {
        shine_mode = 1.0;
    } else if (COLOR.rgb == vec3(0.0, 0.0, 1.0)) {
        shine_mode = 2.0;
    }
    if (shine_mode > 0.5) {
        COLOR.rgb = vec3(1.0);
    }
    vec2 point = (MODEL_MATRIX * vec4(VERTEX, 0.0, 1.0)).xy;
    mask_uv = (point - mask_origin) / max(mask_size, vec2(1.0)) + vec2(0.5);
}

void fragment() {
    if (use_mask && all(greaterThanEqual(mask_uv, vec2(0.0))) && all(lessThanEqual(mask_uv, vec2(1.0)))) {
        vec4 mask = texture(mask_texture, mask_uv);
        // The source masks store identical grayscale channels. Unity derives alpha at import.
        float alpha = alpha_source == 2 ? mask.r : mask.a;
        if (alpha >= alpha_cutoff) {
            discard;
        }
    }
    if (shine_mode > 0.5) {
        vec4 renderTex = COLOR;
__SOURCE__
    }
}
"""
    output = template.replace("__SOURCE__", textwrap.indent(fragment, "        "))
    (project / "Runtime/NoteMask.gdshader").write_text(f"// Converted from {source}\n" + output, encoding="utf-8")


def convert_radial_mask(project):
    """Translate the Unity touch-hold radial cutoff and the mask material properties."""
    path = Path("Assets/Rendering/Shaders/Common/RadialMask.shader")
    shader = (REPO / path).read_text(encoding="utf-8-sig")
    material = (REPO / "Assets/Rendering/Materials/Notes/TouchHoldMask.mat").read_text(encoding="utf-8-sig")
    constants = {}
    for key in ("Softness", "CounterClockwise", "InvertMask"):
        constants[key] = float(re.search(rf"- _{key}: ([0-9.]+)", material)[1])
    source = shader[shader.index("                if (isCCW"):shader.index("                return col;")]
    source = textwrap.dedent(source).replace("atan2(", "atan(").replace("MAJ_MASK_PI", "PI")
    source = source.replace("angle < 0)", "angle < 0.0)").replace("col.a *= mask;", "COLOR.a *= mask;")
    lines = [f"// Converted from {path} and TouchHoldMask.mat.", "shader_type canvas_item;", "",
             "varying vec2 dir_local;", "varying float progress;", "",
             "void vertex() {", "    dir_local = vec2(VERTEX.x, -VERTEX.y);", "    progress = COLOR.a;",
             "    COLOR.a = 1.0;", "}", "", "void fragment() {", "    vec2 dir = dir_local;",
             "    float currentProgress = progress;", f"    float softness = {constants['Softness']};",
             f"    float invertMask = {constants['InvertMask']};", f"    float isCCW = {constants['CounterClockwise']};",
             textwrap.indent(source.strip(), "    "), "}"]
    (project / "Runtime/TouchHoldMask.gdshader").write_text("\n".join(lines) + "\n", encoding="utf-8")


def import_settings(path, text):
    """Generate mipmaps in a Godot .import file exactly when Unity's importer does."""
    meta = (REPO / (path + ".meta")).read_text(encoding="utf-8-sig")
    enabled = re.search(r"^    enableMipMap: ([01])$", meta, re.MULTILINE)[1] == "1"
    result, count = re.subn(r"^mipmaps/generate=\w+$", f"mipmaps/generate={str(enabled).lower()}", text, flags=re.MULTILINE)
    if count != 1:
        raise ValueError(f"Unexpected import settings for {path}")
    return result


def convert_hits(source, project):
    """Convert the resolved sprite frames once for both Game and View."""
    clips = json.loads(source.read_text(encoding="utf-8-sig"))
    target = project / "Prefabs/Game/HitClips.tres"
    target.parent.mkdir(parents=True, exist_ok=True)
    lines = ['[resource]', 'metadata/clips = PackedStringArray(' + ', '.join(map(quoted, clips)) + ')']
    header = ['[gd_resource type="Resource" format=3]', ""]
    images = {}
    for key, clip in clips.items():
        refs = []
        materials = []
        for sprite in clip["sprites"]:
            path = sprite["image"]
            if path not in HIT_SPRITES:
                raise ValueError(f"Unapproved effect {path}")
            # Sprite.texture may reference a packed atlas. Every source sprite
            # here occupies its full independent PNG, in the lower left corner.
            w, h = png_size(path)
            if sprite["region"] != [0, sprite["textureSize"][1] - h, w, h]:
                raise ValueError(f"Unexpected effect sprite region in {path}")
            if path not in images:
                destination = project / path
                destination.parent.mkdir(parents=True, exist_ok=True)
                if not destination.exists() or destination.read_bytes() != (REPO / path).read_bytes():
                    shutil.copyfile(REPO / path, destination)
                images[path] = str(len(images) + 1)
                header.append(f'[ext_resource type="Texture2D" path={quoted("res://" + path)} id="{images[path]}"]')
            refs.append(f'ExtResource("{images[path]}")')
            materials.append(quoted(sprite["material"]))
        if not refs or len(clip["samples"]) != len(clip["indices"]) * 6 or len(clip["sources"]) != len(clip["indices"]):
            raise ValueError(f"Invalid animation samples in {key}")
        lines.extend([f'metadata/{key}_textures = [' + ', '.join(refs) + ']',
                      f'metadata/{key}_materials = PackedStringArray(' + ', '.join(materials) + ')',
                      f'metadata/{key}_rate = {clip["rate"]}'])
        for name, kind in (("sources", "PackedInt32Array"), ("indices", "PackedInt32Array"), ("frames", "PackedInt32Array"),
                           ("samples", "PackedVector2Array"), ("colors", "PackedColorArray")):
            lines.append(f'metadata/{key}_{name} = ' + vector(kind, clip[name]))
    target.write_text("\n".join(header + [""] + lines) + "\n", encoding="utf-8")


def convert_firework(project):
    """Translate the radial effect pass with the material values used by Firework.prefab."""
    shader = (REPO / "Assets/Rendering/Shaders/MaimaiColorEffect.shader").read_text(encoding="utf-8-sig")
    material = (REPO / "Assets/Rendering/Materials/Hanabi.mat").read_text(encoding="utf-8-sig")
    constants = []
    for key in ("_InnerLB", "_InnerUB", "_OuterLB", "_OuterUB", "_Brightness", "_Speed", "_Saturation"):
        value = re.search(rf"^    - {key}: (.+)$", material, re.MULTILINE)[1]
        constants.append(f"const float {key} = {float(value)};")
    color = textwrap.dedent(shader[shader.index("\t\t\thalf3 hsb2rgb"):shader.index("\t\t\tv2f vert")])
    color = color.replace("(half3)", "").replace("(half)", "").replace("half3", "vec3").replace("float3", "vec3")
    color = color.replace("fmod(", "mod(").replace("lerp(", "mix(").replace("6) -", "6.0) -")
    color = color.replace("0, 1)", "0.0, 1.0)").replace(".0h", ".0")
    body = shader[shader.index("float x = i.uv.x"):shader.index("ENDHLSL")]
    body = body[:body.index("return half4")].strip()
    body = body.replace("half3", "vec3").replace("float3", "vec3").replace("i.uv", "uv")
    body = body.replace("atan2(", "atan(").replace("fmod(", "mod(").replace("_Time.y", "TIME")
    body = re.sub(r"(?<![\w.])([0-9]+)(?![\w.])", r"\1.0", body)
    body = "\n".join("    " + line.strip() for line in body.splitlines() if line.strip() and "//" not in line)
    output = ["// Converted from MaimaiColorEffect.shader and Hanabi.mat.", "shader_type canvas_item;",
              "varying float _Alpha;", *constants, color.strip(), "void vertex() {", "    _Alpha = COLOR.a;", "}",
              "void fragment() {", "    vec4 col = texture(TEXTURE, UV);", "    vec2 uv = vec2(UV.x, 1.0 - UV.y);",
              body, "    COLOR = vec4(diffues, col.a * alpha);", "}"]
    (project / "Runtime/Firework.gdshader").write_text("\n".join(output) + "\n", encoding="utf-8")


def convert_touch_radius_shader(project):
    """Keep the original HLSL contact markers, signed group radii and antialiasing."""
    source = REPO / "Assets/Resources/Rendering/TouchRadius.shader"
    shader = source.read_text(encoding="utf-8-sig")
    body = shader[shader.index("                float2 p = input.geometry.xy;"):shader.index("            ENDHLSL")]
    body = textwrap.dedent(body.rstrip().removesuffix("}")).rstrip()
    body = body.replace("float2", "vec2").replace("float4", "vec4").replace("half3", "vec3")
    body = body.replace("half ", "float ").replace("lerp(", "mix(").replace("frac(", "fract(")
    body = body.replace("input.geometry", "sample_geometry").replace("input.target", "sample_target").replace("atan2(", "atan(").replace("ddx(", "dFdx(")
    body = body.replace("input.groups", "sample_groups")
    body = re.sub(r"saturate\((.+?)\)(?=;| \* 0\.12)", r"clamp(\1, 0.0, 1.0)", body)
    body = re.sub(r"([<>]|==) ([01])\b(?!\.)", r"\1 \2.0", body)
    body = body.replace("step(distances, nearest + 0.0001)", "step(distances, vec4(nearest + 0.0001))")
    body = body.replace("return half4(", "COLOR = vec4(")
    frame = (REPO / "Assets/Scripts/IO/TouchRadiusFrame.cs").read_text(encoding="utf-8-sig")
    capacity = re.search(r"const int Capacity = (\d+)", frame)[1]
    header = f"""// Converted from {source.relative_to(REPO)}. Each instance is one Unity contact quad.
shader_type canvas_item;
render_mode unshaded, blend_premul_alpha;

uniform vec4 sensor_groups[{capacity}];
varying vec4 sample_geometry;
varying vec4 sample_groups;
varying vec2 sample_target;

void vertex() {{
    sample_geometry = vec4(VERTEX * INSTANCE_CUSTOM.x, INSTANCE_CUSTOM.yz);
    sample_groups = sensor_groups[INSTANCE_ID];
    sample_target = vec2(mod(INSTANCE_CUSTOM.w, 2.0), floor(INSTANCE_CUSTOM.w / 2.0));
}}

void fragment() {{
"""
    target = project / "Runtime/TouchRadius.gdshader"
    target.write_text(header + textwrap.indent(body, "    ") + "\n}\n", encoding="utf-8")


def convert_radar_shader(project):
    """Translate the existing URP radar fragment calculations to the Godot canvas backend."""
    source = REPO / "Assets/Rendering/Shaders/UI/MajRadar.shader"
    shader = source.read_text(encoding="utf-8-sig")
    uniforms = re.findall(r"^\s+(float4|float) (_\w+);", shader, re.MULTILINE)
    lines = [f"// Converted from {source.relative_to(REPO)}", "shader_type canvas_item;", ""]
    for kind, name in uniforms:
        decl = f"uniform vec4 {name} : source_color" if kind == "float4" else f"uniform float {name}"
        lines.append(decl + ";")
    functions = textwrap.dedent(shader[shader.index("            // Polygon tests"):shader.index("            ENDHLSL")])
    functions = functions.replace("half4 frag(Varyings IN) : SV_Target", "void fragment()")
    functions = functions.replace("IN.uv", "vec2(UV.x, 1.0 - UV.y)")
    functions = functions.replace("return col * IN.color;", "COLOR *= col;")
    functions = functions.replace("float2", "vec2").replace("float4", "vec4").replace("lerp(", "mix(")
    functions = functions.replace("idx * 60.0", "float(idx) * 60.0")
    functions = functions.replace("[unroll]\n    ", "").replace("saturate(", "clamp(")
    functions = functions.replace("dot(p - a, ab) / denom", "dot(p - a, ab) / denom, 0.0, 1.0")
    functions = re.sub(r"([<>]=) 0\b", r"\1 0.0", functions)
    target = project / "Runtime/MajRadar.gdshader"
    target.write_text("\n".join(lines) + "\n\n" + functions.rstrip() + "\n", encoding="utf-8")


def write_project(args, project):
    """Write the resolved scene tree and translated resources to the selected root."""
    (project / "Runtime").mkdir(parents=True, exist_ok=True)
    copy_source_fonts(project)
    convert_hits(args.export / "HitClips.json", project)
    convert_firework(project)
    convert_radar_shader(project)
    convert_touch_radius_shader(project)
    convert_transition_shader(project)
    convert_quality_shaders(project / "Runtime")
    convert_backdrop(args.export / "PanelKernel.json", project)
    convert_note_material(project)
    convert_radial_mask(project)
    # Keep the application icon tied to the approved texture from Unity Player Settings.
    icon = Path("Assets/Sprites/icon_0002.png")
    meta = (REPO / icon.with_suffix(".png.meta")).read_text(encoding="utf-8-sig")
    guid = re.search(r"^guid: ([0-9a-f]{32})$", meta, re.MULTILINE)
    settings = (REPO / "ProjectSettings/ProjectSettings.asset").read_text(encoding="utf-8-sig")
    if not guid or f"m_Icon: {{fileID: 2800000, guid: {guid[1]}, type: 3}}" not in settings:
        raise ValueError("The Unity application icon reference has changed")
    (project / icon).parent.mkdir(parents=True, exist_ok=True)
    shutil.copyfile(REPO / icon, project / icon)
    video = project / "Assets/MovieBG/title.ogv"
    if not args.check and (args.ffmpeg or not video.exists()):
        video.parent.mkdir(parents=True, exist_ok=True)
        original = REPO / "Assets/StreamingAssets/MovieBG/title.webm"
        temporary = video.with_suffix(".tmp.ogv")
        try:
            subprocess.run([args.ffmpeg or "ffmpeg", "-y", "-i", str(original), "-an",
                            "-c:v", "libtheora", "-q:v", "8", "-pix_fmt", "yuv420p", str(temporary)], check=True)
            temporary.replace(video)
        finally:
            temporary.unlink(missing_ok=True)
    for name in ("Menu", "MenuTitleDisplayer", "Option"):
        relative = Path("Prefabs/Setting") / name
        convert(args.export / relative.with_suffix(".json"), project / relative.with_suffix(".tscn"), name, project, prefab=True)
    for scene in sorted((REPO / "Assets/Scenes").rglob("*.unity")):
        relative = scene.relative_to(REPO / "Assets/Scenes")
        source = args.export / relative.with_suffix(".unity.json")
        convert(source, project / "Scenes" / relative.with_suffix(".tscn"), scene.stem, project)


def check_video(ffmpeg):
    """Compare the silent Theora conversion against every frame of the local Unity background."""
    converted = PROJECT / "Assets/MovieBG/title.ogv"
    original = REPO / "Assets/StreamingAssets/MovieBG/title.webm"
    info = subprocess.check_output(["ffprobe", "-v", "error", "-show_entries",
                                    "stream=codec_type,codec_name,width,height,r_frame_rate", "-of", "json", converted])
    streams = json.loads(info)["streams"]
    if len(streams) != 1 or streams[0].get("codec_name") != "theora":
        raise ValueError("Expected the silent, single-track Theora background")
    info = subprocess.check_output(["ffprobe", "-v", "error", "-select_streams", "v:0", "-show_entries",
                                    "stream=codec_type,width,height,r_frame_rate", "-of", "json", original])
    source = json.loads(info)["streams"][0]
    if any(streams[0].get(key) != value for key, value in source.items()):
        raise ValueError("The title video dimensions or frame rate changed")

    def sample(path):
        return subprocess.check_output([ffmpeg, "-nostdin", "-v", "error", "-i", path, "-map", "0:v:0",
                                        "-an", "-sn", "-vf", "scale=32:32:flags=area,format=gray",
                                        "-fps_mode", "passthrough", "-f", "rawvideo", "-"])

    expected, actual = sample(original), sample(converted)
    stride = 32 * 32
    if not expected or len(expected) != len(actual) or len(actual) % stride:
        raise ValueError("The title video frame count changed")
    # Allow one mean 8-bit luma value of codec variation per frame after downsampling.
    error = max(sum(abs(a - b) for a, b in zip(expected[i:i+stride], actual[i:i+stride])) / stride
                for i in range(0, len(expected), stride))
    if error > 1:
        raise ValueError(f"Title frame mismatch, maximum mean luma error {error:.3f}")
    print(f"Verified {len(actual) // stride} silent title frames, maximum mean luma error {error:.3f}")


def check_project(staged):
    """Compare a clean conversion with the project without rewriting working-tree files."""
    expected = {p.relative_to(staged) for p in staged.rglob("*") if p.is_file()}
    actual = {p.relative_to(PROJECT) for folder in ("Assets", "Prefabs", "Scenes")
              for p in (PROJECT / folder).rglob("*") if p.is_file() and p.suffix not in {".import", ".uid"}}
    extra = actual - expected - {Path("Assets/MovieBG/title.ogv")}
    if extra:
        raise ValueError(f"Unexpected files in the converted folders {sorted(map(str, extra))}")
    for name in sorted(expected):
        current, reference = PROJECT / name, staged / name
        if current.is_symlink() or not current.is_file():
            raise ValueError(f"Missing converted file {name}")
        if name.suffix == ".bytes":
            matches = zlib.decompress(current.read_bytes()) == zlib.decompress(reference.read_bytes())
        elif name.suffix in {".tscn", ".tres", ".gdshader"}:
            matches = current.read_text(encoding="utf-8") == reference.read_text(encoding="utf-8")
        else:
            matches = current.read_bytes() == reference.read_bytes()
        if not matches:
            raise ValueError(f"Conversion differs from Unity source for {name}")
    print(f"Verified {len(expected)} converted scene, prefab, shader and asset files")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("export", type=Path)
    parser.add_argument("--ffmpeg", help="Reconvert the silent Unity title background using a libtheora-enabled FFmpeg")
    parser.add_argument("--check", action="store_true", help="Check a clean conversion and the silent title video without writing to Godot/")
    args = parser.parse_args()
    if args.check:
        with tempfile.TemporaryDirectory() as temporary:
            staged = Path(temporary)
            write_project(args, staged)
            check_project(staged)
            check_video(args.ffmpeg or "ffmpeg")
    else:
        write_project(args, PROJECT)


if __name__ == "__main__":
    main()
