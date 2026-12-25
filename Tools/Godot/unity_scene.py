"""Read the committed Unity YAML without an editor and resolve prefab instances like the editor does.

Only the Python standard library is used. The reader covers the subset of YAML written by Unity 6000.3.17f1.
Paths containing the reserved character are never opened, so its prefabs and sprites stay unresolved references.
"""

import copy
from dataclasses import dataclass, field
from functools import lru_cache
import os
from pathlib import Path
import re


REPO = Path(__file__).resolve().parents[2]
RESERVED = "xxlb"
MASK = 0x7FFFFFFFFFFFFFFF
# Script GUIDs of the uGUI 2.0 package, which is identical for every Unity 6000.3 installation.
PACKAGE_SCRIPTS = {
    "2da0c512f12947e489f739169773d7ca": "TMP_InputField",
    "fe87c0e1cc204ed48ad3b37840f39efc": "Image",
    "1344c3c82d62a2a41a3576d8abb8e3ea": "RawImage",
    "5f7201a12d95ffc409449d95f23cf332": "Text",
    "f4688fdb7df04437aeb418b961361dc5": "TextMeshProUGUI",
    "9541d86e2fd84c1d9990edf0852d74ab": "TextMeshPro",
    "30649d3a9faa99c48a7b1166b86bf2a0": "HorizontalLayoutGroup",
    "59f8146938fff824cb5fd77236b75775": "VerticalLayoutGroup",
    "3245ec927659c4140ac4f8d17403cc18": "ContentSizeFitter",
    "cfabb0440166ab443bba8876756fdfa9": "Shadow",
    "e19747de3f5aca642ab2be37e372fb86": "Outline",
}
# Meshes, textures, animation clips, terrain and lighting blocks hold no authored UI property.
SKIPPED_CLASSES = {"21", "28", "43", "49", "74", "83", "104", "157", "196"}
KEY = re.compile(r"""^((?:[^\s:'"{\[-]|-(?! ))[^:]*?|'[^']*'|"[^"]*"):(?: (.*)|)$""")
ESCAPES = {"n": "\n", "t": "\t", "r": "\r", "0": "\0", "a": "\a", "b": "\b", "v": "\v", "f": "\f", "e": "\x1b"}


@dataclass
class Document:
    """One serialized Unity object with its class name and fields."""

    kind: str
    data: dict
    stripped: bool = False


@dataclass
class Node:
    """A GameObject of the resolved hierarchy, or an unavailable prefab instance."""

    name: str
    active: bool
    transform: dict
    components: list
    children: list = field(default_factory=list)
    missing: str | None = None

    def component(self, *kinds):
        """Return the data of the first component with one of the given class names."""
        for kind, data in self.components:
            if kind in kinds:
                return data
        return None


def unquote(text):
    """Decode a single or double quoted scalar and leave plain scalars as strings."""
    text = text.strip()
    if text[:1] == "'":
        return text[1:-1].replace("''", "'")
    if text[:1] != '"':
        return text
    body, result, index = text[1:-1], [], 0
    while index < len(body):
        if body[index] != "\\":
            result.append(body[index])
            index += 1
            continue
        code = body[index + 1]
        digits = {"x": 2, "u": 4, "U": 8}.get(code, 0)
        if digits:
            result.append(chr(int(body[index + 2:index + 2 + digits], 16)))
        else:
            result.append(ESCAPES.get(code, code))
        index += 2 + digits
    return "".join(result).encode("utf-16", "surrogatepass").decode("utf-16")


def closed(text):
    """Check whether a quoted scalar ends within the collected text."""
    if text[0] == "'":
        return text.count("'") % 2 == 0
    index = 1
    while index < len(text):
        if text[index] == "\\":
            index += 2
            continue
        if text[index] == '"':
            return True
        index += 1
    return False


class Block:
    """Recursive reader over the indented lines of one serialized object."""

    def __init__(self, text):
        self.lines = text.split("\n")
        self.index = 0

    def indentation(self):
        """Skip blank lines and return the next indentation, or -1 at the end."""
        while self.index < len(self.lines) and not self.lines[self.index].strip():
            self.index += 1
        if self.index == len(self.lines):
            return -1
        line = self.lines[self.index]
        return len(line) - len(line.lstrip(" "))

    def read(self):
        """Read the sequence or mapping starting at the current line."""
        indent = self.indentation()
        if indent < 0:
            return ""
        line = self.lines[self.index][indent:]
        return self.sequence(indent) if line == "-" or line.startswith("- ") else self.mapping(indent)

    def sequence(self, indent):
        """Read list entries, which Unity writes at the indentation of their key."""
        result = []
        while self.indentation() == indent and re.match(r"-( |$)", self.lines[self.index][indent:]):
            rest = self.lines[self.index][indent + 1:].strip()
            if not rest:
                self.index += 1
                result.append(self.read())
            elif rest[0] not in "{['\"" and KEY.match(rest):
                self.lines[self.index] = " " * (indent + 2) + rest
                result.append(self.mapping(indent + 2))
            else:
                self.index += 1
                result.append(self.value(rest, indent))
        return result

    def mapping(self, indent):
        """Read key and value pairs at one indentation."""
        result = {}
        while self.indentation() == indent:
            match = KEY.match(self.lines[self.index][indent:])
            if not match:
                break
            self.index += 1
            text = (match[2] or "").strip()
            if text:
                value = self.value(text, indent)
            else:
                following = self.indentation()
                entry = self.lines[self.index][indent:] if following == indent else ""
                nested = following > indent or entry == "-" or entry.startswith("- ")
                value = self.read() if nested else ""
            result[unquote(match[1])] = value
        return result

    def value(self, text, indent):
        """Read a flow collection or a scalar, including its folded continuation lines."""
        if text[0] in "{[":
            while text.count("{") + text.count("[") > text.count("}") + text.count("]"):
                text += " " + self.lines[self.index].strip()
                self.index += 1
            return self.flow(text)
        blank = 0
        quoted = text[0] in "'\""
        while self.index < len(self.lines):
            line = self.lines[self.index]
            if quoted and closed(text):
                break
            if not quoted and line.strip() and len(line) - len(line.lstrip(" ")) <= indent:
                break
            self.index += 1
            part = line.strip()
            if not part:
                blank += 1
                continue
            if quoted and text.endswith("\\") and not text.endswith("\\\\"):
                # An escaped line end joins both parts. A leading escaped space is kept.
                text = text[:-1] + (part[1:] if part.startswith("\\ ") else part)
            else:
                text += ("\n" * blank if blank else " ") + part
            blank = 0
        return unquote(text)

    @staticmethod
    def flow(text):
        """Read the flat inline lists and mappings used for references, vectors and colors."""
        body = text[1:-1].strip()
        if text[0] == "[":
            return [unquote(item) for item in body.split(",")] if body else []
        result = {}
        for pair in re.split(r",\s*(?=[\w-]+:)", body) if body else []:
            key, _, value = pair.partition(":")
            result[key.strip()] = unquote(value)
        return result


def reserved(path):
    """Tell whether a path belongs to the character excluded from the port."""
    return RESERVED in str(path).lower()


@lru_cache(maxsize=1)
def asset_paths():
    """Index asset GUIDs from the committed .meta files outside the reserved character's folders."""
    result = {}
    for folder, names, files in os.walk(REPO / "Assets"):
        names[:] = sorted(name for name in names if not reserved(name))
        for name in files:
            if not name.endswith(".meta") or reserved(name):
                continue
            path = Path(folder) / name
            with path.open(encoding="utf-8-sig", errors="replace") as stream:
                match = re.search(r"^guid: (\w+)", stream.read(256), re.MULTILINE)
            if match:
                result[match[1]] = path.relative_to(REPO).with_suffix("").as_posix()
    return result


def file_id(reference):
    """Return a reference's file ID, or None for null."""
    value = reference.get("fileID") if isinstance(reference, dict) else None
    return None if value in {None, "", "0"} else value


def asset(reference):
    """Resolve an object reference to its asset path, or None for null, built-in and reserved assets."""
    return asset_paths().get(reference.get("guid")) if file_id(reference) else None


@lru_cache(maxsize=None)
def documents(path):
    """Parse the objects of a scene, prefab, material or font asset by file ID."""
    if reserved(path):
        raise ValueError("Refusing to read a reserved asset")
    text = (REPO / path).read_text(encoding="utf-8-sig")
    result = {}
    pattern = re.compile(r"^--- !u!(\d+) &(-?\d+)( stripped)?\n(.*?)(?=^--- !u!|\Z)", re.DOTALL | re.MULTILINE)
    for number, identifier, stripped, body in pattern.findall(text):
        if number in SKIPPED_CLASSES and path.endswith((".unity", ".prefab")):
            continue
        root = Block(body).read()
        kind = next(iter(root))
        result[identifier] = Document(kind, root[kind] or {}, bool(stripped))
    return result


def remap(value, change):
    """Rename the local references in a value after moving it to another file."""
    if isinstance(value, list):
        return [remap(item, change) for item in value]
    if not isinstance(value, dict):
        return value
    if "fileID" in value:
        local = "guid" not in value and file_id(value)
        return {**value, "fileID": change(value["fileID"])} if local else value
    return {key: remap(item, change) for key, item in value.items()}


def set_property(data, path, value):
    """Apply a prefab override to a serialized property path."""
    path = path.replace(".Array.size", ".[size]").replace(".Array.data[", ".[")
    keys = [int(key[1:-1]) if re.fullmatch(r"\[\d+\]", key) else key for key in path.split(".")]
    target = data
    for key, following in zip(keys, keys[1:]):
        if isinstance(target, list):
            while len(target) <= key:
                target.append({})
        if following == "[size]":
            items = target.get(key) if isinstance(target, dict) else target[key]
            items = list(items) if isinstance(items, list) else []
            while len(items) < int(value):
                items.append(copy.deepcopy(items[-1]) if items else {})
            target[key] = items[:int(value)]
            return
        current = target.get(key) if isinstance(target, dict) else target[key]
        if not isinstance(current, (dict, list)):
            current = [] if isinstance(following, int) else {}
            target[key] = current
        target = current
    if isinstance(target, list):
        while len(target) <= keys[-1]:
            target.append({})
    target[keys[-1]] = value


def instance_id(source, instance):
    """Derive the file ID which Unity gives an object inside a prefab instance."""
    return str((int(source) ^ int(instance)) & MASK)


def expand_instance(identifier, data, local, result):
    """Add the objects of one prefab instance with its overrides applied."""
    change = data["m_Modification"]
    parent = local(file_id(change.get("m_TransformParent")) or "0")
    path = asset(data.get("m_SourcePrefab"))
    if not path or not path.endswith(".prefab"):
        # A model file or a reserved prefab. Keep a placeholder so that its siblings retain their order.
        names = [item["value"] for item in change["m_Modifications"] if item["propertyPath"] == "m_Name"]
        result["U" + identifier] = Document("Missing", {"name": names[0] if names else "", "m_Father": {"fileID": parent},
                                                        "source": path or "unresolved prefab"})
        return

    def renamed(source):
        return instance_id(source, identifier)

    objects = {renamed(key): Document(item.kind, remap(copy.deepcopy(item.data), renamed))
               for key, item in resolve(path).items() if not key.startswith("U")}
    removed = {renamed(file_id(item)) for item in change.get("m_RemovedComponents") or []}
    for entry in change.get("m_Modifications") or []:
        target = objects.get(renamed(file_id(entry["target"])))
        if target is None:
            continue
        value = entry.get("value", "")
        reference = entry.get("objectReference")
        if file_id(reference):
            value = remap(reference, local)
        elif value == "" and re.search(r"(Sprite|Material|Texture|fontAsset|Font)$", entry["propertyPath"]):
            value = {"fileID": "0"}
        set_property(target.data, entry["propertyPath"], value)

    def discard(transform):
        for child in objects[transform].data.get("m_Children") or []:
            if file_id(child) in objects:
                discard(file_id(child))
        owner = file_id(objects[transform].data.get("m_GameObject"))
        removed.update(file_id(item["component"]) for item in objects[owner].data.get("m_Component") or [])
        removed.add(owner)

    for item in change.get("m_RemovedGameObjects") or []:
        owner = objects.get(renamed(file_id(item)))
        if owner:
            discard(file_id(owner.data["m_Component"][0]["component"]))
    for key in removed:
        objects.pop(key, None)
    for item in objects.values():
        if item.kind in {"Transform", "RectTransform"} and not file_id(item.data.get("m_Father")):
            item.data["m_Father"] = {"fileID": parent}
    result.update(objects)


@lru_cache(maxsize=None)
def resolve(path):
    """Resolve every nested prefab instance of a scene or prefab into one object table."""
    source = documents(path)
    aliases = {}
    for key, item in source.items():
        original = file_id(item.data.get("m_CorrespondingSourceObject"))
        instance = file_id(item.data.get("m_PrefabInstance"))
        if item.stripped and original and instance:
            aliases[key] = instance_id(original, instance)

    def local(key):
        return aliases.get(key, key)

    result = {key: Document(item.kind, remap(item.data, local)) for key, item in source.items()
              if not item.stripped and item.kind != "PrefabInstance"}
    instances = {key: item.data for key, item in source.items() if item.kind == "PrefabInstance"}
    for key, data in instances.items():
        expand_instance(key, data, local, result)
    for key, data in instances.items():
        change = data["m_Modification"]
        for group, name, wrap in (("m_AddedGameObjects", "m_Children", False), ("m_AddedComponents", "m_Component", True)):
            for item in change.get(group) or []:
                target = result.get(instance_id(file_id(item["targetCorrespondingSourceObject"]), key))
                if target is None:
                    continue
                reference = {"fileID": local(file_id(item["addedObject"]))}
                entries = list(target.data.get(name) or [])
                index = int(item.get("insertIndex", -1))
                entries.insert(len(entries) if index < 0 else index, {"component": reference} if wrap else reference)
                target.data[name] = entries
    return result


def script_name(item):
    """Name a component by its class, using the script file for behaviours in this repository."""
    if item.kind != "MonoBehaviour":
        return item.kind
    script = item.data.get("m_Script")
    name = PACKAGE_SCRIPTS.get(script.get("guid"))
    path = asset(script)
    return name or (Path(path).stem if path else "")


def hierarchy(path):
    """Return the ordered root nodes of a scene or prefab with every override applied."""
    objects = resolve(path)
    source = documents(path)
    transforms = {key: item for key, item in objects.items() if item.kind in {"Transform", "RectTransform", "Missing"}}
    children = {}
    for key, item in transforms.items():
        children.setdefault(file_id(item.data.get("m_Father")) or "0", []).append(key)
    placeholders = {}
    for key, item in source.items():
        instance = file_id(item.data.get("m_PrefabInstance")) if item.stripped else None
        if instance and item.kind in {"Transform", "RectTransform"}:
            placeholders["U" + instance] = key

    def ordered(parent):
        if parent == "0":
            listed = next((item.data.get("m_Roots") or [] for item in objects.values() if item.kind == "SceneRoots"), [])
        else:
            listed = transforms[parent].data.get("m_Children") or []
        order = {}
        for index, reference in enumerate(listed):
            key = file_id(reference)
            order.setdefault(key, index)
            order.setdefault("U" + key, index)
            if key in source and source[key].kind == "PrefabInstance":
                for root in children.get("0", []):
                    if root in instance_objects(key):
                        order.setdefault(root, index)

        def position(key):
            return order.get(key, order.get(placeholders.get(key), len(listed)))

        return sorted(children.get(parent, []), key=position)

    @lru_cache(maxsize=None)
    def instance_objects(identifier):
        prefab = asset(source[identifier].data.get("m_SourcePrefab"))
        if not prefab or not prefab.endswith(".prefab"):
            return frozenset()
        return frozenset(instance_id(key, identifier) for key in resolve(prefab) if not key.startswith("U"))

    def build(key):
        item = transforms[key]
        if item.kind == "Missing":
            return Node(item.data["name"], True, item.data, [], missing=item.data["source"])
        owner = objects[file_id(item.data["m_GameObject"])].data
        components = [objects[file_id(entry["component"])] for entry in owner["m_Component"]
                      if file_id(entry["component"]) in objects]
        node = Node(str(owner.get("m_Name", "")), owner.get("m_IsActive") != "0", item.data,
                    [(script_name(component), component.data) for component in components])
        node.children = [build(child) for child in ordered(key)]
        return node

    return [build(key) for key in ordered("0")]
