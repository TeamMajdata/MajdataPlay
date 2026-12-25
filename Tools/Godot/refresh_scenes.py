"""Apply the UI text and material rules of convert_scenes.py to the committed Godot scenes without a Unity editor.

    python3 Tools/Godot/refresh_scenes.py            # rewrite the scenes and prefabs
    python3 Tools/Godot/refresh_scenes.py --check    # fail when a committed file differs

The properties are read from the committed Unity YAML (scenes, prefab overrides, materials and font assets). They are
passed to the same functions as the JSON written by GodotSceneExporter, so a later full export produces the same lines.
Every other line of a .tscn file is preserved. The refreshed properties are

  - text size, limits, alignment, wrapping, overflow, spacing, margins and line metrics,
  - TMP material dilation, outline and underlay, and the uGUI Outline and Shadow components of a text,
  - solid RawImage rectangles, skin backgrounds, and rounded or circular materials on plain Image components,
  - ContentSizeFitter axes and layout padding,
  - the speed of the loading indicators,
  - the sampled curves of the hit, grade and slide result clips,
  - the mipmap setting in the .import files of the sprites.

The hold particles need Unity's simulation. Their samples stay as exported.
Font files, rectangles and text other than a trailing TMP line feed stay as exported. --exclude leaves a scene owned by
another change untouched.
"""

import argparse
from dataclasses import dataclass, field
from functools import lru_cache
import json
from pathlib import Path
import re
import sys

import convert_clips
import convert_scenes
from convert_text import (font_resources, horizontal, input_lines, label_lines, line_shift, margin_resources, register_font,
                          vector, vertical)
from unity_scene import asset, documents, file_id, hierarchy


REPO = Path(__file__).resolve().parents[2]
PROJECT = REPO / "Godot"
PREFABS = ("Menu", "MenuTitleDisplayer", "Option")
BUILTIN = {"0000000000000000e000000000000000", "0000000000000000f000000000000000"}
PLAIN_SHADERS = {"Maj/UI/Rounded Rect", "Maj/UI/CircleMaskWithOutlineShadow"}
SDF_SHADER = "TextMeshPro/Distance Field"
OVERFLOW = {"0": "Overflow", "1": "Ellipsis", "2": "Masking", "3": "Truncate"}
BOLD, ITALIC = 1, 2
LABEL_KEYS = {"theme_override_fonts/font", "theme_override_styles/normal", "script", "metadata/size_range",
              "metadata/text_em", "metadata/bold", "grow_vertical", "autowrap_mode", "clip_text", "text_overrun_behavior", "text",
              "theme_override_font_sizes/font_size", "horizontal_alignment", "vertical_alignment"}
LABEL_PREFIXES = ("theme_override_constants/", "theme_override_colors/")
MATERIAL_KEYS = {"metadata/ui_shader", "metadata/ui_alpha", "metadata/ui_parameters"}
FITTER_KEYS = {"metadata/content_fit", "metadata/content_padding"}
# TMP_InputField.InputType.Password.
PASSWORD = "2"
INPUT_KEYS = {"self_modulate", "theme_override_styles/focus", "secret_character", "caret_blink", "caret_blink_interval"}
# quality_image() follows these lines in convert_scenes.convert().
BEFORE_MATERIAL = {"metadata/" + key for key in ("thumbUpGoldColor", "thumbUpGreenColor", "thumbUpNormalColor", "apColor",
                                                "fcColor", "draw_queue", "liquid_queue")}


@dataclass
class GodotNode:
    """The header and property lines of one node in a .tscn file."""

    name: str
    kind: str
    path: str
    header: str
    lines: list = field(default_factory=list)

    def find(self, key):
        """Return the literal assigned to a property, or None."""
        prefix = key + " = "
        return next((line[len(prefix):] for line in self.lines if line.startswith(prefix)), None)

    def replace(self, keys, lines, prefixes=(), after=None, before=None):
        """Replace the managed properties at their current place, or at the given neighbor when they are new."""
        def managed(line):
            key = line.partition(" = ")[0]
            return key in keys or bool(prefixes) and key.startswith(prefixes)

        position = next((i for i, line in enumerate(self.lines) if managed(line)), None)
        if position is None and before:
            position = next(i for i, line in enumerate(self.lines) if line.startswith(before))
        elif position is None:
            position = sum(line.partition(" = ")[0] in after for line in self.lines)
        kept = [line for line in self.lines if not managed(line)]
        self.lines = kept[:position] + list(lines) + kept[position:]


class GodotScene:
    """A converted scene split into resource declarations and nodes."""

    def __init__(self, text):
        head, *blocks = re.split(r"\n(?=\[node )", text.rstrip("\n"))
        declarations, *resources = head.rstrip("\n").split("\n\n[sub_resource ")
        self.start, *externals = declarations.split("\n[ext_resource ")
        self.externals = ["[ext_resource " + line for line in externals]
        self.resources = ["[sub_resource " + block.strip("\n") for block in resources]
        self.nodes = []
        for block in blocks:
            header, *lines = block.rstrip("\n").split("\n")
            fields = {key: json.loads(value) for key, value in re.findall(r'(\w+)=("(?:[^"\\]|\\.)*")', header)}
            parent = fields.get("parent")
            if parent is None:
                path = ""
            else:
                path = fields["name"] if parent == "." else parent + "/" + fields["name"]
            self.nodes.append(GodotNode(fields["name"], fields["type"], path, header, lines))

    def fonts(self):
        """Return the ordered font files of every font set."""
        files = {match[2]: match[1].removeprefix("res://") for line in self.externals
                 if (match := re.search(r'type="FontFile" path="([^"]+)" id="([^"]+)"', line))}
        result = {}
        for block in self.resources:
            if 'type="FontVariation"' in block:
                result[re.search(r'id="([^"]+)"', block)[1]] = [files[key] for key in re.findall(r'ExtResource\("([^"]+)"\)', block)]
        return result

    def render(self, fonts, margins, prefab):
        """Write the scene with regenerated font and margin resources in the order used by convert()."""
        script = '[ext_resource type="Script" path="res://Runtime/FittedLabel.cs" id="text_fit"]'
        lines = [self.start.rstrip("\n"), ""]
        lines.extend(line for line in self.externals if 'type="FontFile"' not in line and line != script)
        if any('script = ExtResource("text_fit")' in node.lines for node in self.nodes):
            lines.append(script)
        lines.extend(font_resources(fonts))
        lines.extend(margin_resources(margins))
        for block in self.resources:
            if 'type="FontVariation"' not in block and 'type="StyleBoxEmpty"' not in block:
                lines.extend(["", block])
        lines.append("")
        for index, node in enumerate(self.nodes):
            lines.extend([""] * (prefab or index > 0) + [node.header, *node.lines])
        return "\n".join(lines) + "\n"


def number(value):
    """Read a serialized number, keeping integers exact for Godot literals."""
    value = float(value)
    return int(value) if value == int(value) else value


def color(value):
    """Read a serialized color or vector in component order."""
    return [number(value[key]) for key in ("r", "g", "b", "a")]


@lru_cache(maxsize=None)
def shader(path):
    """Read a shader's name and the defaults of its declared numeric properties."""
    text = (REPO / path).read_text(encoding="utf-8-sig")
    defaults = {}
    for name, kind, value in re.findall(r'(_\w+)\s*\("[^"]*",\s*([^)]+\)?)\)\s*=\s*(\([^)]*\)|[-\d.]+)', text):
        if value[0] == "(":
            defaults[name] = [number(item) for item in value[1:-1].split(",")]
        elif kind != "2D":
            defaults[name] = number(value)
    return re.search(r'Shader "([^"]+)"', text)[1], defaults


def material(reference):
    """Resolve a material's shader name, declared properties and enabled keywords."""
    path = asset(reference)
    if not path or not path.endswith((".mat", ".asset")):
        return None
    data = documents(path)[file_id(reference)].data
    source = asset(data["m_Shader"])
    if not source or not source.endswith(".shader"):
        return None
    name, properties = shader(source)
    properties = dict(properties)
    saved = data["m_SavedProperties"]
    for group in ("m_Floats", "m_Colors"):
        for item in saved[group] or []:
            for key, value in item.items():
                if key in properties:
                    properties[key] = color(value) if isinstance(value, dict) else number(value)
    return name, properties, data.get("m_ValidKeywords") or []


def mask_material(image):
    """Read a rounded or circular material the way GodotSceneExporter.ExportUiMaterial does."""
    resolved = material(image.get("m_Material"))
    if not resolved or resolved[0] not in PLAIN_SHADERS:
        return None
    name, properties, _ = resolved
    result = {"shader": name, "alpha": False}
    for key in ("_Radius", "_OutlineWidth", "_ShadowSoftness"):
        if key in properties:
            result[key] = float(properties[key])
    if "_ShadowOffset" in properties:
        result["_ShadowOffset"] = properties["_ShadowOffset"][:2]
    for key in ("_Color", "_OutlineColor", "_ShadowColor"):
        if key in properties:
            result[key] = properties[key]
    if "_RadiusTL" in properties:
        result["corners"] = [properties["_Radius" + corner] for corner in ("TL", "TR", "BL", "BR")]
    return result


@lru_cache(maxsize=None)
def font_asset(path):
    """Return the TMP font asset object which holds the face metrics."""
    return next(item.data for item in documents(path).values() if "m_FaceInfo" in item.data)


def tmp_fields(kind, data):
    """Read the exporter's text fields from a TextMeshPro component."""
    result = {
        "fontSize": number(data["m_fontSize"]),
        "minSize": number(data["m_fontSizeMin"]),
        "maxSize": number(data["m_fontSizeMax"]),
        "autoSize": data["m_enableAutoSizing"] == "1",
        "alignment": int(data["m_HorizontalAlignment"]) | int(data["m_VerticalAlignment"]),
        "worldText": kind == "TextMeshPro" and data.get("m_isOrthographic") != "1",
        # TextWrappingModes.Normal and PreserveWhitespace.
        "wrap": data["m_TextWrappingMode"] in {"1", "2"},
        "overflow": OVERFLOW.get(data["m_overflowMode"], "Overflow"),
        "characterSpacing": number(data["m_characterSpacing"]),
        "lineSpacing": number(data["m_lineSpacing"]),
        "margin": [number(data["m_margin"][key]) for key in ("x", "y", "z", "w")],
    }
    path = asset(data["m_fontAsset"])
    if not path:
        return result
    font = font_asset(path)
    face = font["m_FaceInfo"]
    size = number(face["m_PointSize"])
    result["face"] = [number(face[key]) / size for key in ("m_AscentLine", "m_DescentLine", "m_CapLine", "m_LineHeight")]
    result["face"][1] *= -1
    style = int(data["m_fontStyle"])
    if style & BOLD:
        result["embolden"] = number(font["boldStyle"])
    if style & ITALIC:
        result["shear"] = number(font["italicStyle"]) * 0.01
    resolved = material(data["m_sharedMaterial"])
    if resolved and resolved[0] == SDF_SHADER:
        _, properties, keywords = resolved
        result["textMaterial"] = {key: properties[key] for key in (
            "_FaceDilate", "_OutlineWidth", "_OutlineColor", "_GradientScale", "_ScaleRatioA", "_ScaleRatioC")}
        result["textMaterial"]["pointSize"] = size
        if "UNDERLAY_ON" in keywords:
            result["textMaterial"]["underlay"] = {key: properties[key] for key in (
                "_UnderlayOffsetX", "_UnderlayOffsetY", "_UnderlayDilate", "_UnderlayColor")}
    return result


def legacy_fields(data):
    """Read the exporter's text fields from a uGUI Text component."""
    font = data["m_FontData"]
    anchor = int(font["m_Alignment"])
    return {
        "fontSize": number(font["m_FontSize"]),
        "minSize": number(font["m_MinSize"]),
        "maxSize": number(font["m_MaxSize"]),
        "autoSize": font["m_BestFit"] == "1",
        "alignment": (1 << (anchor % 3)) | (256 << (anchor // 3)),
        "wrap": font["m_HorizontalOverflow"] == "0",
        "overflow": "Truncate" if font["m_VerticalOverflow"] == "0" else "Overflow",
    }


def input_fields(data):
    """Read the exporter's fields of an input field."""
    result = {"selectionColor": color(data["m_SelectionColor"]), "blinkRate": number(data["m_CaretBlinkRate"])}
    if data["m_CustomCaretColor"] == "1":
        result["caretColor"] = color(data["m_CaretColor"])
    if data["m_InputType"] == PASSWORD:
        result["mask"] = chr(int(data["m_AsteriskChar"]))
    return result


def text_fields(source):
    """Collect the text fields of a node from either text component, or None without one."""
    kind, data = next(((kind, data) for kind, data in source.components
                       if kind in {"TextMeshProUGUI", "TextMeshPro", "Text"}), (None, None))
    if not kind:
        return None
    result = legacy_fields(data) if kind == "Text" else tmp_fields(kind, data)
    result["color"] = color(data["m_Color" if kind == "Text" else "m_fontColor"])
    effects = [(name, item) for name, item in source.components if name in {"Outline", "Shadow"} and item["m_Enabled"] == "1"]
    if effects:
        result["textEffects"] = [{
            "type": name, "color": color(item["m_EffectColor"]), "useAlpha": item["m_UseGraphicAlpha"] == "1",
            "distance": [number(item["m_EffectDistance"][key]) for key in ("x", "y")]} for name, item in effects]
    return result


def fitter(source):
    """Read an enabled ContentSizeFitter together with the padding of its layout group."""
    data = source.component("ContentSizeFitter")
    group = source.component("VerticalLayoutGroup", "HorizontalLayoutGroup")
    if not data or data["m_Enabled"] != "1" or not group or len(source.children) != 1:
        return None
    if not source.children[0].component("TextMeshProUGUI", "Text"):
        return None
    padding = group["m_Padding"]
    return {"axes": [int(data["m_HorizontalFit"]), int(data["m_VerticalFit"])],
            "padding": [number(padding[key]) for key in ("m_Left", "m_Top", "m_Right", "m_Bottom")]}


def excluded(source, grandparent):
    """Repeat the exporter's rule for the reserved character, whose assets have no readable GUID."""
    if source.missing:
        return True
    if source.name.lower() == "xxlb container":
        return True
    label_only = source.name == "Empty" and grandparent and grandparent.component("OnlineScoreRankDisplayer")
    image = source.component("Image", "QualityUiImage")
    if not image or label_only or not file_id(image["m_Sprite"]):
        return False
    return not asset(image["m_Sprite"]) and image["m_Sprite"].get("guid") not in BUILTIN


class Refresher:
    """Update the nodes of one converted scene from its Unity source."""

    def __init__(self, source, target):
        self.roots = hierarchy(source)
        self.scene = GodotScene(target.read_text(encoding="utf-8"))
        self.nodes = {node.path: node for node in self.scene.nodes}
        self.sources = self.scene.fonts()
        self.name = target.stem
        self.prefab = source.endswith(".prefab")
        self.pairs = []
        self.scales = {}
        self.fields = {}

    def match(self, sources, parent, ancestors):
        """Pair the hierarchies by the converter's names and reject any structural difference."""
        used = set()
        for source in sources:
            grandparent = ancestors[-2] if len(ancestors) > 1 else None
            if excluded(source, grandparent):
                continue
            name = convert_scenes.unique_name(source.name, used)
            if parent is None:
                path = ""
            else:
                path = parent + "/" + name if parent else name
            if path not in self.nodes:
                raise ValueError(f"{self.name} has no converted node {path}")
            self.pairs.append((source, self.nodes[path]))
            if self.nodes[path].kind == "LineEdit":
                self.fields[path] = ancestors[-2].component("TMP_InputField")
            self.match(source.children, path, ancestors + [source])

    def test_scales(self):
        """Repeat the orthographic projection of the Test scene's world text."""
        if self.name != "Test":
            return
        camera = next(root.component("Camera") for root in self.roots if root.component("Camera"))
        pixels = convert_scenes.display_scale(2 * float(camera["orthographic size"]))
        for source, node in self.pairs:
            if node.path.startswith("Objects/") and source.component("TextMeshPro"):
                self.scales[node.path] = pixels

    def refresh_text(self, source, node, fonts, margins):
        """Regenerate the managed lines of a label, tagged text or input field."""
        slot = "theme_override_fonts/normal_font" if node.kind == "RichTextLabel" else "theme_override_fonts/font"
        reference = node.find(slot)
        fields = text_fields(source)
        if not fields:
            raise ValueError(f"{self.name} has no source text for {node.path}")
        if reference:
            fields["fontSources"] = self.sources[re.search(r'"([^"]+)"', reference)[1]]
        fields["fontSize"] *= self.scales.get(node.path, 1)
        if node.kind != "Label":
            if reference:
                node.replace({slot}, [register_font(fields, node.kind, fonts)])
            if node.kind == "LineEdit":
                lines = list(input_lines(input_fields(self.fields[node.path]), fields["color"], margins))
                node.replace(INPUT_KEYS, lines, LABEL_PREFIXES[1:], before="metadata/unity_components")
            if node.kind == "RichTextLabel":
                node.replace({"horizontal_alignment", "vertical_alignment"},
                             [f'horizontal_alignment = {horizontal(fields["alignment"])}',
                              f'vertical_alignment = {vertical(fields["alignment"])}'])
            return
        fields["text"] = json.loads(node.find("text"))
        size_key = "theme_override_font_sizes/font_size"
        current = int(node.find(size_key))
        if fields["autoSize"] and not fields.get("worldText"):
            # The editor stores the last fitted size, which FittedLabel resolves again.
            fields["fontSize"] = current
        if node.find("metadata/marquee"):
            fields["marquee"] = True
        previous = 0
        if node.find("metadata/text_em"):
            previous = round(json.loads(re.sub(r"Vector2\([^)]*\)", "0", node.find("metadata/text_em")))["inset"] * current)
        change = line_shift(fields) - previous
        if change:
            for key in ("offset_top", "offset_bottom"):
                node.replace({key}, [f"{key} = {float(node.find(key)) + change:.9g}"])
        node.replace(LABEL_KEYS, label_lines(fields, fonts, margins), LABEL_PREFIXES)

    def refresh_graphic(self, source, node):
        """Restore solid rectangles, mask materials, fitted panels and spinners, and report skipped pictures."""
        raw = source.component("RawImage")
        if raw and not file_id(raw["m_Texture"]) and node.kind == "Control":
            node.kind = "ColorRect"
            node.header = node.header.replace('type="Control"', 'type="ColorRect"')
        if source.component("LoadSubBg") and node.kind == "ColorRect":
            node.kind = "TextureRect"
            node.header = node.header.replace('type="ColorRect"', 'type="TextureRect"')
            node.replace({"expand_mode", "stretch_mode"}, ["expand_mode = 1", "stretch_mode = 0"], before="self_modulate")
        image = source.component("Image")
        parameters = mask_material(image) if image else None
        if parameters:
            lines = convert_scenes.quality_image({"name": node.name, "quality": parameters}, None)
            node.replace(MATERIAL_KEYS, lines, after=BEFORE_MATERIAL)
        animator = source.component("Animator")
        if animator and animator["m_Enabled"] == "1" and asset(animator["m_Controller"]) == convert_scenes.SPINNER_CONTROLLER:
            node.replace({"metadata/spinner_speed"}, [convert_scenes.spinner_line()], before="metadata/unity_components")
        fit = fitter(source)
        if fit:
            node.replace(FITTER_KEYS, convert_scenes.fitter_lines({"fit": fit}), before="anchor_left")
        picture = source.component("Image", "QualityUiImage", "SVGImage")
        path = asset(picture["m_Sprite"]) if picture else None
        if path and node.kind == "Control":
            convert_scenes.warn_skipped(self.name, node.path, path)

    def run(self):
        """Return the refreshed file."""
        self.match(self.roots, None if self.prefab else "", [])
        self.test_scales()
        sources = {node.path: source for source, node in self.pairs}
        fonts, margins = {}, {}
        for node in self.scene.nodes:
            source = sources.get(node.path)
            refresh_results(node)
            if node.kind in {"Label", "RichTextLabel", "LineEdit"}:
                self.refresh_text(source, node, fonts, margins)
            elif source:
                self.refresh_graphic(source, node)
        return self.scene.render(fonts, margins, self.prefab)


def numbers(line):
    """Read the components of a packed array literal."""
    return [float(value) for value in line[line.index("(") + 1:line.rindex(")")].split(",") if value.strip()]


def refresh_results(node):
    """Compare the grade and slide result samples on a Notes node with the source curves."""
    for name in convert_clips.RESULTS:
        committed = node.find(f"metadata/{name}_frames")
        if committed is None:
            continue
        clip = convert_clips.result_clip(name)
        frames = convert_clips.settle(numbers(committed), clip["frames"])
        node.replace({f"metadata/{name}_{key}" for key in ("rate", "frames", "visible")},
                     [f'metadata/{name}_rate = {clip["rate"]:.9g}',
                      f"metadata/{name}_frames = " + vector("PackedVector4Array", frames),
                      f"metadata/{name}_visible = " + vector("PackedInt32Array", clip["visible"])])


def refresh_hits(text):
    """Compare the hit clip samples shared by every play scene with the source prefabs and curves."""
    lines = text.rstrip("\n").split("\n")
    for name, prefab, animation in convert_clips.HITS:
        clip = convert_clips.hit_clip(prefab, animation)
        for key, kind in (("sources", "PackedInt32Array"), ("indices", "PackedInt32Array"), ("frames", "PackedInt32Array"),
                          ("samples", "PackedVector2Array"), ("colors", "PackedColorArray")):
            prefix = f"metadata/{name}_{key} = "
            index = next(i for i, line in enumerate(lines) if line.startswith(prefix))
            lines[index] = prefix + vector(kind, convert_clips.settle(numbers(lines[index]), clip[key]))
    return "\n".join(lines) + "\n"


def targets():
    """List every Unity source with its converted file."""
    for name in PREFABS:
        yield f"Assets/Prefabs/Setting/{name}.prefab", PROJECT / f"Prefabs/Setting/{name}.tscn"
    for path in sorted((REPO / "Assets/Scenes").rglob("*.unity")):
        relative = path.relative_to(REPO / "Assets/Scenes")
        yield path.relative_to(REPO).as_posix(), PROJECT / "Scenes" / relative.with_suffix(".tscn")


def sprite_imports():
    """List the source path and the Godot .import file of every staged image which Unity imports as a texture."""
    result = []
    for target in sorted((PROJECT / "Assets").rglob("*.import")):
        path = target.relative_to(PROJECT).as_posix().removesuffix(".import")
        meta = REPO / (path + ".meta")
        if meta.exists() and "\nTextureImporter:\n" in meta.read_text(encoding="utf-8-sig"):
            result.append((path, target))
    return result


def main():
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--check", action="store_true", help="Report files which differ, without writing them")
    parser.add_argument("--exclude", action="append", default=[], metavar="SCENE", help="Scene name to leave untouched")
    args = parser.parse_args()
    listed = [(source, target) for source, target in targets() if target.stem not in args.exclude]
    unknown = set(args.exclude) - {target.stem for _, target in targets()}
    if unknown:
        parser.error("Unknown scene " + ", ".join(sorted(unknown)))
    different = []
    for source, target in listed:
        result = Refresher(source, target).run()
        if result == target.read_text(encoding="utf-8"):
            continue
        different.append(target.relative_to(REPO).as_posix())
        if not args.check:
            target.write_text(result, encoding="utf-8")
    clips = PROJECT / "Prefabs/Game/HitClips.tres"
    committed = clips.read_text(encoding="utf-8")
    result = refresh_hits(committed)
    if result != committed:
        different.append(clips.relative_to(REPO).as_posix())
        if not args.check:
            clips.write_text(result, encoding="utf-8")
    sprites = sprite_imports()
    for path, target in sprites:
        committed = target.read_text(encoding="utf-8")
        result = convert_scenes.import_settings(path, committed)
        if result != committed:
            different.append(target.relative_to(REPO).as_posix())
            if not args.check:
                target.write_text(result, encoding="utf-8")
    if args.check and different:
        print("Not refreshed: " + ", ".join(different))
        return 1
    count = len(listed) + 1 + len(sprites)
    print(f"{'Verified' if args.check else 'Refreshed'} {count} files, {len(different)} changed")
    return 0


if __name__ == "__main__":
    sys.exit(main())
