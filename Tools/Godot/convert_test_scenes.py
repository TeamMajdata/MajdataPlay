"""Rebuild the development scenes from the committed conversions without a new Unity export.

SlideTest.unity is a copy of Game.unity that keeps its file IDs. Older exports resolved the note, effect and
mask components only for Game and View. This script proves in the Unity YAML that both scenes hold the same
components, takes their converted data from Game.tscn, and reads the remaining values from SlideTest.unity.
SampleScene and FFmpegTest keep their converted layout. Their settings come from the Unity YAML.
The result is what convert_scenes.py writes from an export of the current GodotSceneExporter.

    python3 Tools/Godot/convert_test_scenes.py [--check]
"""

import argparse
import re

from convert_scenes import (PLAY_SCENES, PROJECT, REPO, TOOL_SCENES, VIDEO_PLAYER, play_settings, scene_header,
                            tool_settings)


SCENES = REPO / "Assets/Scenes"
# Root objects whose converted components depend on the play scene list of the exporter.
SHARED_ROOTS = {"Notes", "NoteMask", "Outline", "NoteAudioManager", "Effects"}
# These nodes keep the layout of SlideTest and take only the component data of Game.
OWN_LAYOUT = {"Outline", "NoteMask"}
RECORDER = "CanvasTemplate/Sub_Display/Static/Indicators/RecorderStateDisplayer"
SPATIAL = ("position = ", "quaternion = ", "scale = ")


def load_unity(name):
    text = (SCENES / PLAY_SCENES[name]).read_text(encoding="utf-8-sig")
    pattern = r"^--- !u!(\d+) &(-?\d+)[^\n]*\n(.*?)(?=^--- |\Z)"
    return text, {match[2]: match[3] for match in re.finditer(pattern, text, re.DOTALL | re.MULTILINE)}


def normalized(document):
    """Ignore the injected database and the depth of an object, which stays with its own scene."""
    document = re.sub(r"  <RuntimeDatabase>k__BackingField: .*\n", "", document)
    document = re.sub(r"(m_LocalPosition: \{x: [^,]+, y: [^,]+), z: [^}]+\}", r"\1}", document)
    return re.sub(r"(propertyPath: m_LocalPosition\.z\n\s+value:) .*", r"\1", document)


def subtree(documents, root):
    """Collect an object, its components, its children and the prefab instances under it."""
    pending = [root]
    found = set()
    while pending:
        identifier = pending.pop()
        if identifier in found or identifier not in documents:
            continue
        found.add(identifier)
        document = documents[identifier]
        pending.extend(re.findall(r"component: \{fileID: (-?\d+)\}", document))
        children = re.search(r"m_Children:\n((?:  - \{fileID: -?\d+\}\n)+)", document)
        if children:
            pending.extend(re.findall(r"-?\d+", children[1]))
        owner = re.search(r"^  m_GameObject: \{fileID: (-?\d+)\}", document, re.MULTILINE)
        if owner:
            pending.append(owner[1])
        pending.extend(other for other, text in documents.items()
                       if f"m_PrefabInstance: {{fileID: {identifier}}}" in text
                       or f"m_TransformParent: {{fileID: {identifier}}}" in text)
    return found


def verify_sources():
    """Check that the components converted only for Game are the same objects in SlideTest."""
    _, game = load_unity("Game")
    text, test = load_unity("SlideTest")
    roots = {name: identifier for identifier, document in test.items()
             if (match := re.search(r"^  m_Name: (.+)$", document, re.MULTILINE))
             and (name := match[1]) in SHARED_ROOTS and "m_Component:" in document}
    if roots.keys() != SHARED_ROOTS:
        raise ValueError(f"Missing play objects {sorted(SHARED_ROOTS - roots.keys())}")
    recorder = (REPO / "Assets/Scripts/Scenes/Game/RecorderStatusDisplayer.cs.meta").read_text(encoding="utf-8-sig")
    guid = re.search(r"guid: (\w+)", recorder)[1]
    roots["RecorderStateDisplayer"] = next(key for key, value in test.items() if guid in value)
    count = 0
    for name, root in roots.items():
        for identifier in subtree(test, root):
            count += 1
            if identifier not in game or normalized(game[identifier]) != normalized(test[identifier]):
                raise ValueError(f"{name} differs between Game.unity and SlideTest.unity at {identifier}")
    print(f"Verified {count} shared objects in Game.unity and SlideTest.unity")
    return text


class Scene:
    """The nodes of a converted scene with the resources declared in its header."""

    def __init__(self, path):
        header, *nodes = re.split(r"\n(?=\[node )", path.read_text(encoding="utf-8").rstrip("\n"))
        self.files = dict((identifier, file) for file, identifier in
                          re.findall(r'^\[ext_resource .*path="([^"]+)" id="([^"]+)"\]$', header, re.MULTILINE))
        blocks = re.findall(r'^\[sub_resource type="\w+" id="([^"]+)"\]\n((?:[^\[\n].*\n?)*)', header, re.MULTILINE)
        self.blocks = dict(blocks)
        self.nodes = {}
        for node in nodes:
            lines = node.rstrip("\n").split("\n")
            name = re.match(r'\[node name="(.*)" type="\w+"(?: parent="([^"]*)")?\]', lines[0])
            parent = name[2]
            path = "." if parent is None else name[1] if parent == "." else f"{parent}/{name[1]}"
            self.nodes[path] = lines

    def file(self, reference):
        return self.files[re.search(r'ExtResource\("([^"]+)"\)', reference)[1]].removeprefix("res://")

    def field(self, identifier, name):
        match = re.search(rf"^{re.escape(name)} = (.+)$", self.blocks[identifier], re.MULTILINE)
        return match[1] if match else None


class Writer:
    """Register resources in the order of their first use, as convert_scenes.convert does."""

    def __init__(self):
        self.lines = []
        self.resources = {}
        self.regions = {}
        self.masks = {}
        self.fonts = {}
        self.margins = {}

    def texture(self, path):
        identifier = self.resources.setdefault(path, str(len(self.resources) + 1))
        return f'ExtResource("{identifier}")'

    def resource(self, scene, identifier):
        if identifier.startswith("atlas_"):
            image = self.texture(scene.file(scene.field(identifier, "atlas")))
            rect = tuple(float(value) for value in re.findall(r"-?[\d.]+(?:e-?\d+)?", scene.field(identifier, "region")[6:]))
            return self.regions.setdefault((image, rect), "atlas_" + str(len(self.regions) + 1))
        if identifier.startswith("mask_"):
            key = tuple(float(scene.field(identifier, "shader_parameter/" + name)) for name in ("radius", "feather"))
            return self.masks.setdefault(key, "mask_" + str(len(self.masks) + 1))
        if identifier.startswith("font_set_"):
            fallbacks = re.findall(r'ExtResource\("[^"]+"\)', scene.field(identifier, "fallbacks") or "")
            sources = tuple(map(scene.file, [scene.field(identifier, "base_font"), *fallbacks]))
            embolden = float(scene.field(identifier, "variation_embolden") or 0)
            shear = scene.field(identifier, "variation_transform")
            shear = -float(shear.split(",")[2]) if shear else 0
            spacing = int(scene.field(identifier, "spacing_glyph") or 0)
            return self.fonts.setdefault((sources, embolden, shear, spacing), "font_set_" + str(len(self.fonts) + 1))
        if identifier.startswith("margin_"):
            key = tuple(float(scene.field(identifier, "content_margin_" + edge)) for edge in ("left", "top", "right", "bottom"))
            return self.margins.setdefault(key, "margin_" + str(len(self.margins) + 1))
        return identifier

    def node(self, scene, lines):
        def replace(match):
            kind, identifier = match.groups()
            if kind == "Sub":
                return f'SubResource("{self.resource(scene, identifier)}")'
            return self.texture(scene.files[identifier].removeprefix("res://")) if identifier.isdecimal() else match[0]
        if self.lines:
            self.lines.append("")
        self.lines.extend(re.sub(r'(Ext|Sub)Resource\("([^"]+)"\)', replace, line) for line in lines)

    def text(self, name):
        header = scene_header(name, self.lines, self.resources, self.masks, self.fonts, self.margins, self.regions)
        return "\n".join(header + [""] + self.lines) + "\n"


def rebuild(name, nodes):
    writer = Writer()
    for scene, lines in nodes:
        writer.node(scene, lines)
    return writer.text(name)


def merge(game, test, source):
    root = ['[node name="SlideTest" type="Node"]', 'script = ExtResource("scene")']
    yield test, root + list(play_settings("SlideTest", source))
    for path, lines in test.nodes.items():
        if path == ".":
            continue
        shared = path == RECORDER or path.split("/")[0] in SHARED_ROOTS
        if not shared:
            yield test, lines
            continue
        converted = game.nodes[path]
        if path in OWN_LAYOUT or path == "Effects/NoteEffects/FireworkEffect":
            layout = iter([line for line in lines if line.startswith(SPATIAL)])
            converted = [next(layout) if line.startswith(SPATIAL) else line for line in converted]
        yield game, converted


def tool_nodes(name, scene):
    """Attach the host and its settings, and select the node types that draw the source graphics."""
    source = (SCENES / TOOL_SCENES[name]).read_text(encoding="utf-8-sig")
    # 10905 is UISprite in Unity's built-in resources, the only sprite of these scenes.
    images = re.findall(r"m_Sprite: \{fileID: (\d+), guid: 0000000000000000f000000000000000", source)
    if set(images) - {"10905"} or len(images) != source.count("m_Sprite: "):
        raise ValueError(f"Unexpected sprite in {name}")
    yield scene, [f'[node name="{name}" type="Node"]', 'script = ExtResource("scene")', *tool_settings(name, source)]
    for path, lines in scene.nodes.items():
        components = lines[-1]
        if path == ".":
            continue
        if '"UnityEngine.UI.Image"' in components:
            lines[0] = lines[0].replace('type="Control"', 'type="ColorRect"')
        elif f'"{VIDEO_PLAYER}"' in components and 'type="Control"' in lines[0]:
            lines[0] = lines[0].replace('type="Control"', 'type="TextureRect"')
            graphic = next(i for i, line in enumerate(lines) if line.startswith("self_modulate"))
            lines[graphic:graphic] = ["flip_v = true", "expand_mode = 1", "stretch_mode = 0"]
        yield scene, lines


def main():
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--check", action="store_true", help="Compare the committed scenes without writing them")
    args = parser.parse_args()
    source = verify_sources()
    game_path = PROJECT / "Scenes/Game.tscn"
    test_path = PROJECT / "Scenes" / PLAY_SCENES["SlideTest"].replace(".unity", ".tscn")
    game = Scene(game_path)
    # An unchanged scene must survive the resource numbering used below.
    if rebuild("Game", ((game, lines) for lines in game.nodes.values())) != game_path.read_text(encoding="utf-8"):
        raise ValueError("The resource order no longer matches convert_scenes.py")
    outputs = {test_path: rebuild("SlideTest", merge(game, Scene(test_path), source))}
    for name, relative in TOOL_SCENES.items():
        path = PROJECT / "Scenes" / relative.replace(".unity", ".tscn")
        outputs[path] = rebuild(name, tool_nodes(name, Scene(path)))
    for path, output in outputs.items():
        if not args.check:
            path.write_text(output, encoding="utf-8")
        elif output != path.read_text(encoding="utf-8"):
            raise ValueError(f"{path.name} differs from its Unity sources")
        else:
            print(f"Verified {path.name}")


if __name__ == "__main__":
    main()
