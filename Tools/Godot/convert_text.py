"""Translate TextMeshPro and uGUI text settings to Godot labels.

Shared by convert_scenes.py, which starts from a Unity export, and refresh_scenes.py, which starts from the
committed YAML. Lengths marked "em" are multiples of the font size.

Line boxes. A Godot Label reserves the tallest ascent plus descent among a font and all of its fallbacks for every
line ("box") and centers the shaped line inside it. TextMeshPro only counts the fonts used by the text ("height") and
advances by the face's line height ("pitch"). line_spacing is therefore pitch - box, and "inset" is the distance which
moves the Godot line onto the TMP one. With the baseline (ascent - descent) / 2 below the middle of a line, it is

    top       -(box - height) / 2
    bottom    +(box - height) / 2
    middle    0, also for Midline, which TMP centers on the rendered glyph bounds
    capline   (capLine - (ascent - descent)) / 2
    baseline  -(ascent - descent) / 2

TextMeshPro starts a line with its first character, so that one trailing line feed takes no space. Godot reserves a
line for it, and the converter leaves it out.

SDF materials. The TMP shaders move the edge by a material value v * ScaleRatio / 2 in atlas alpha. One unit of alpha
spans 2 * GradientScale atlas pixels, and an atlas em has faceInfo.pointSize pixels, so that

    em(v, ratio) = v * ratio * GradientScale / pointSize
    dilate = em(FaceDilate, ScaleRatioA)        moves the face edge outward
    width = em(OutlineWidth, ScaleRatioA)       covers width on both sides of that edge

The visible face ends at dilate - width and the outline is a ring of 2 * width. GetColor in TMPro.cginc multiplies the
outline by sqrt(min(1, width in pixels)), which is evaluated here at the reference resolution. The underlay repeats
the glyph at em(UnderlayOffset, ScaleRatioC), grown to dilate + em(UnderlayDilate, ScaleRatioC). A Godot shadow has a
hard edge. It is placed in the middle of the ramp made by UnderlaySoftness, and OutlineSoftness is ignored.

Godot units. variation_embolden moves each edge by 1 / 32 em. outline_size and shadow_outline_size are quarter pixels.
"""

from functools import lru_cache
import json
import math
from pathlib import Path
import struct


REPO = Path(__file__).resolve().parents[2]
FONT_FILES = {
    "Assets/Fonts/General/AlimamaFangYuanTiVF-Thin-2.ttf",
    "Assets/Fonts/General/GenJyuuGothicX-Medium.ttf",
    "Assets/Fonts/General/Jua-Regular.ttf",
    "Assets/Fonts/General/NotoSansSymbols2/NotoSansSymbols2-Regular.ttf",
    "Assets/Fonts/General/SourceHanSans-Medium.ttc",
    "Assets/Fonts/General/rounded-x-mplus-1c-bold.ttf",
    "Assets/TextMesh Pro/Fonts/LiberationSans.ttf",
}
# TMP_Text.m_isOrthographic is false for a TextMeshPro mesh. Its font size is then in tenths of a unit.
WORLD_TEXT_SCALE = 0.1
CENTER, RIGHT = 2, 4
TOP, MIDDLE, BOTTOM, BASELINE, MIDLINE, CAPLINE = 256, 512, 1024, 2048, 4096, 8192
EMBOLDEN_PER_EM = 32
OUTLINE_PER_PIXEL = 4


def quoted(value):
    """Write a Godot string literal."""
    return json.dumps(value, ensure_ascii=False)


def vector(name, values):
    """Write a Godot constructor with single-precision components."""
    return f"{name}({', '.join(format(x, '.9g') for x in values)})"


def decimal(value):
    """Write a derived number which stays a float in a Godot dictionary."""
    literal = format(round(value, 6) + 0.0, ".9g")
    return literal if "." in literal or "e" in literal else literal + ".0"


@lru_cache(maxsize=None)
def font_metrics(path):
    """Read ascent, descent and line gap in em from the hhea table, which FreeType also uses."""
    with (REPO / path).open("rb") as font:
        start = 0
        if font.read(4) == b"ttcf":
            font.seek(12)
            start = struct.unpack(">I", font.read(4))[0]
        font.seek(start + 4)
        count = struct.unpack(">H", font.read(2))[0]
        font.seek(start + 12)
        tables = {}
        for _ in range(count):
            tag, _, offset, _ = struct.unpack(">4sIII", font.read(16))
            tables[tag] = offset
        font.seek(tables[b"head"] + 18)
        units = struct.unpack(">H", font.read(2))[0]
        font.seek(tables[b"hhea"] + 4)
        ascent, descent, gap = struct.unpack(">hhh", font.read(6))
    return ascent / units, -descent / units, gap / units


def font_scale(node):
    """Convert the font size unit of world-space TextMeshPro to that of the other labels."""
    return WORLD_TEXT_SCALE if node.get("worldText") else 1


def font_size(node):
    """Return the whole-pixel font size of a text node."""
    return max(1, round(node["fontSize"] * font_scale(node)))


def horizontal(align):
    """Map TMP's horizontal bits to a Godot alignment."""
    return 1 if align & CENTER else 2 if align & RIGHT else 0


def vertical(align):
    """Map TMP's vertical bits to a Godot alignment. The inset accounts for the anchors Godot does not have."""
    if align & (MIDDLE | MIDLINE | CAPLINE | BASELINE):
        return 1
    return 2 if align & BOTTOM else 0


def metrics(node):
    """Resolve the line box, text height, line pitch and inset of a label in em."""
    if not node.get("fontSources"):
        return None
    box = max(sum(font_metrics(path)[:2]) for path in node["fontSources"])
    if "face" in node:
        ascent, descent, cap, line = node["face"]
    else:
        ascent, descent, gap = font_metrics(node["fontSources"][0])
        cap, line = ascent - descent, ascent + descent + gap
    height = ascent + descent
    align = node["alignment"]
    inset = 0
    if align & CAPLINE:
        inset = (cap - (ascent - descent)) / 2
    elif align & BASELINE:
        inset = -(ascent - descent) / 2
    elif align & BOTTOM:
        inset = (box - height) / 2
    elif align & TOP:
        inset = -(box - height) / 2
    return {"box": box, "height": height, "pitch": line + node.get("lineSpacing", 0) * 0.01, "inset": inset}


def line_shift(node):
    """Return the whole pixels by which a label's rectangle moves so that its lines match TMP."""
    values = metrics(node)
    return round(round(values["inset"], 6) * font_size(node)) if values else 0


def material_style(node):
    """Convert an SDF material to a face offset, an outline ring and a shadow, all in em."""
    source = node.get("textMaterial")
    if not source:
        return {}
    atlas = source["_GradientScale"] / source["pointSize"]
    dilate = source["_FaceDilate"] * source["_ScaleRatioA"] * atlas
    width = source["_OutlineWidth"] * source["_ScaleRatioA"] * atlas
    if source["_OutlineColor"][3] == 0:
        width = 0
    style = {"face": dilate - width}
    if width > 0:
        tint = list(source["_OutlineColor"])
        tint[3] *= math.sqrt(min(1, width * font_size(node)))
        style.update(outline=2 * width, outline_color=tint)
    if "underlay" in source:
        underlay = source["underlay"]
        ratio = source["_ScaleRatioC"] * atlas
        style["shadow"] = [underlay["_UnderlayOffsetX"] * ratio, -underlay["_UnderlayOffsetY"] * ratio]
        style["shadow_outline"] = max(0, underlay["_UnderlayDilate"] * ratio + width)
        style["shadow_color"] = underlay["_UnderlayColor"]
    return style


def effect_style(node):
    """Convert uGUI Outline and Shadow components, whose distances are pixels at the authored size."""
    style = {}
    size = font_size(node)
    for effect in node.get("textEffects", []):
        x, y = effect["distance"]
        color = list(effect["color"])
        if effect["useAlpha"]:
            color[3] *= node["color"][3]
        if effect["type"] == "Outline":
            # Outline draws four diagonal copies.
            style.update(outline=max(abs(x), abs(y)) / size, outline_color=color)
        else:
            # Shadow also repeats the vertices made by a preceding Outline.
            style.update(shadow=[x / size, -y / size], shadow_outline=style.get("outline", 0), shadow_color=color)
    return style


def register_font(node, kind, fonts):
    """Resolve a single TMP font variation, preserving the serialized fallback order."""
    sources = tuple(node["fontSources"])
    if not sources or any(path not in FONT_FILES for path in sources):
        raise ValueError("Unexpected font in the Unity text conversion")
    embolden = node.get("embolden", 0) + material_style(node).get("face", 0) * EMBOLDEN_PER_EM
    spacing = round(node.get("characterSpacing", 0) * 0.01 * font_size(node))
    key = (sources, round(embolden, 4), node.get("shear", 0), spacing)
    identifier = fonts.setdefault(key, "font_set_" + str(len(fonts) + 1))
    slot = "normal_font" if kind == "RichTextLabel" else "font"
    return f'theme_override_fonts/{slot} = SubResource("{identifier}")'


def font_resources(fonts):
    """Emit the shared font files and variation definitions for a converted scene or prefab."""
    names = sorted({name for paths, _, _, _ in fonts for name in paths})
    ids = {name: "font_" + str(i + 1) for i, name in enumerate(names)}
    for name in names:
        yield f'[ext_resource type="FontFile" path={quoted("res://" + name)} id="{ids[name]}"]'
    for (paths, embolden, shear, spacing), identifier in fonts.items():
        yield ""
        yield f'[sub_resource type="FontVariation" id="{identifier}"]'
        yield f'base_font = ExtResource("{ids[paths[0]]}")'
        if len(paths) > 1:
            refs = ", ".join(f'ExtResource("{ids[path]}")' for path in paths[1:])
            yield f'fallbacks = Array[Font]([{refs}])'
        if embolden:
            yield f"variation_embolden = {embolden:.9g}"
        if shear:
            yield f"variation_transform = Transform2D(1, 0, {-shear:.9g}, 1, 0, 0)"
        if spacing:
            yield f"spacing_glyph = {spacing}"


def margin_resources(margins):
    """Emit the TMP text margins as empty style boxes."""
    for values, identifier in margins.items():
        yield ""
        yield f'[sub_resource type="StyleBoxEmpty" id="{identifier}"]'
        for edge, value in zip(("left", "top", "right", "bottom"), values):
            yield f"content_margin_{edge} = {value:.9g}"


def style_lines(style, size):
    """Emit theme overrides at the authored size and the em values used to scale them."""
    if "outline" in style:
        yield "theme_override_colors/font_outline_color = " + vector("Color", style["outline_color"])
        yield f"theme_override_constants/outline_size = {max(1, round(style['outline'] * size * OUTLINE_PER_PIXEL))}"
    if "shadow" in style:
        x, y = style["shadow"]
        yield "theme_override_colors/font_shadow_color = " + vector("Color", style["shadow_color"])
        yield f"theme_override_constants/shadow_offset_x = {round(x * size)}"
        yield f"theme_override_constants/shadow_offset_y = {round(y * size)}"
        yield f"theme_override_constants/shadow_outline_size = {round(style['shadow_outline'] * size * OUTLINE_PER_PIXEL)}"


def input_lines(field, color, margins):
    """Emit the colors and the blinking of a TMP input field, whose caret and selected text use the color of the text."""
    text = vector("Color", color)
    # TMP draws no frame around the active field, unlike the default theme of Godot.
    yield f"theme_override_styles/focus = {margin_reference((0, 0, 0, 0), margins)}"
    # A field which only waits for the server keeps its color in the source.
    for key in ("font_color", "font_uneditable_color", "font_selected_color"):
        yield f"theme_override_colors/{key} = {text}"
    yield "theme_override_colors/caret_color = " + (vector("Color", field["caretColor"]) if "caretColor" in field else text)
    yield "theme_override_colors/selection_color = " + vector("Color", field["selectionColor"])
    if "mask" in field:
        yield "secret_character = " + quoted(field["mask"])
    if field["blinkRate"] > 0:
        # The source gives the blinks per second and shows the caret for the first half of each.
        yield "caret_blink = true"
        yield f"caret_blink_interval = {0.5 / field['blinkRate']:.9g}"


def margin_reference(values, margins):
    """Register the empty style box of a margin and return its reference."""
    return f'SubResource("{margins.setdefault(values, "margin_" + str(len(margins) + 1))}")'


def label_lines(node, fonts, margins):
    """Emit every text property of a Label after its layout and visibility."""
    size = font_size(node)
    values = metrics(node)
    style = {**material_style(node), **effect_style(node)}
    if values:
        yield register_font(node, "Label", fonts)
    margin = tuple(node.get("margin", ()))
    if any(margin):
        if min(margin) < 0:
            raise ValueError("A Godot style box cannot extend the text area")
        yield f"theme_override_styles/normal = {margin_reference(margin, margins)}"
    if node.get("autoSize"):
        yield 'script = ExtResource("text_fit")'
        yield "metadata/size_range = " + vector("Vector2", [node[key] * font_scale(node) for key in ("minSize", "maxSize")])
    if values:
        fields = {key: decimal(value) for key, value in values.items()}
        if "outline" in style:
            fields["outline"] = decimal(style["outline"])
        if "shadow" in style:
            fields["shadow"] = "Vector2(" + ", ".join(decimal(value) for value in style["shadow"]) + ")"
            fields["shadow_outline"] = decimal(style["shadow_outline"])
        yield "metadata/text_em = { " + ", ".join(f"{quoted(key)}: {value}" for key, value in fields.items()) + " }"
    if node.get("embolden"):
        # A bold tag does not change a label which is bold already.
        yield "metadata/bold = true"
    align = vertical(node["alignment"])
    if align:
        # The control grows to its line box. Keep the edge or center on which Unity places the text.
        yield f"grow_vertical = {2 if align == 1 else 0}"
    overflow = node.get("overflow", "Overflow")
    if node.get("wrap") and overflow == "Overflow" and "marquee" not in node:
        # clip_text would hide a line whose fallback box is taller than the rectangle.
        yield "autowrap_mode = 3"
    else:
        yield "clip_text = true"
    if overflow == "Ellipsis":
        yield "text_overrun_behavior = 3"
    text = node["text"] or ""
    yield "text = " + quoted(text.removesuffix("\n") if values else text)
    yield f"theme_override_font_sizes/font_size = {size}"
    if values:
        yield f"theme_override_constants/line_spacing = {round((values['pitch'] - values['box']) * size)}"
    yield from style_lines(style, size)
    yield f"horizontal_alignment = {horizontal(node['alignment'])}"
    yield f"vertical_alignment = {align}"
