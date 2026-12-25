"""Sample the Unity animation clips of the game effects from the committed YAML.

GodotSceneExporter writes the same arrays from a Unity editor. These functions evaluate the source curves and prefab
transforms without one, so refresh_scenes.py can verify the committed samples or complete them.
"""

import math
import struct

from unity_scene import asset, documents, hierarchy
from convert_scenes import png_size


EFFECTS = "Assets/Animation/NoteEffects/"
# Clip, prefab and animation path in the order of GodotSceneExporter.ExportHitClips.
HITS = (
    ("tapEffect", "Effects/PerfectEffect", EFFECTS + "JudgeEffectAnims/tapEffect.anim"),
    ("breakEffect", "Effects/PerfectEffect", EFFECTS + "JudgeEffectAnims/breakEffect.anim"),
    ("breakGdEffect", "Effects/PerfectEffect", EFFECTS + "JudgeEffectAnims/breakGdEffect.anim"),
    ("breakGrEffect", "Effects/PerfectEffect", EFFECTS + "JudgeEffectAnims/breakGrEffect.anim"),
    ("greatEffect", "Effects/GreatEffect", EFFECTS + "JudgeEffectAnims/greatEffect.anim"),
    ("goodEffect", "Effects/GoodEffect", EFFECTS + "JudgeEffectAnims/goodEffect.anim"),
    ("touchPerfect", "Effects/TouchJudgeEffect", "Assets/Animation/TouchEffects/touchPerfect.anim"),
    ("touchGreat", "Effects/TouchJudgeEffect", "Assets/Animation/TouchEffects/touchGreat.anim"),
    ("touchGood", "Effects/TouchJudgeEffect", "Assets/Animation/TouchEffects/touchGood.anim"),
    ("fire", "Firework", EFFECTS + "FireworkAnims/fire.anim"),
)
RESULTS = {
    "judge": "JudgeEffectAnims/JudgePerfect",
    "judge_break": "JudgeEffectAnims/JudgeBreak",
    "slide": "SlideAnims/StarOver",
    "slide_classic": "SlideAnims/ClassicStarOver",
    "slide_break": "SlideAnims/BreakStarOver",
}
TRANSFORMS = {"m_PositionCurves": "position", "m_EulerCurves": "angle", "m_ScaleCurves": "scale"}
# The key times are printed with single precision, so a whole frame can fall just before its key.
TIME_EPSILON = 1e-6


def single(value):
    """Round to the precision stored by Unity."""
    return struct.unpack("f", struct.pack("f", value))[0]


def evaluate(keys, time):
    """Evaluate one channel with Unity's clamped ends, constant tangents and weighted tangents."""
    if time <= keys[0]["time"] + TIME_EPSILON:
        return keys[0]["value"]
    for start, end in zip(keys, keys[1:]):
        if time >= end["time"] - TIME_EPSILON:
            continue
        if math.isinf(start["outSlope"]) or math.isinf(end["inSlope"]):
            return start["value"]
        width = end["time"] - start["time"]
        out_weight = start["outWeight"] if start["weightedMode"] in (2, 3) else 1 / 3
        in_weight = end["inWeight"] if end["weightedMode"] in (1, 3) else 1 / 3
        target = (time - start["time"]) / width
        # A cubic Bezier in time and value. Weights of one third reduce it to the Hermite form.
        low, high = 0.0, 1.0
        for _ in range(60):
            middle = (low + high) / 2
            rest = 1 - middle
            x = 3 * rest * rest * middle * out_weight + 3 * rest * middle * middle * (1 - in_weight) + middle ** 3
            low, high = (middle, high) if x < target else (low, middle)
        rest = 1 - low
        first = start["value"] + start["outSlope"] * width * out_weight
        second = end["value"] - end["inSlope"] * width * in_weight
        return (rest ** 3 * start["value"] + 3 * rest * rest * low * first
                + 3 * rest * low * low * second + low ** 3 * end["value"])
    return keys[-1]["value"]


class Clip:
    """The curves of one .anim file, indexed by child path and property."""

    def __init__(self, path):
        data = next(item.data for item in documents(path).values() if item.kind == "AnimationClip")
        self.rate = float(data["m_SampleRate"])
        self.curves = {}
        for group in ("m_RotationCurves", "m_CompressedRotationCurves"):
            if data.get(group):
                raise ValueError(f"Unsupported rotation curves in {path}")
        for group, name in TRANSFORMS.items():
            for item in data.get(group) or []:
                for axis in "xyz":
                    self.add(item.get("path") or "", f"{name}.{axis}", item["curve"]["m_Curve"], axis)
        for item in data.get("m_FloatCurves") or []:
            self.add(item.get("path") or "", item["attribute"], item["curve"]["m_Curve"], None)
        self.sprites = {item.get("path") or "": item["curve"] for item in data.get("m_PPtrCurves") or []
                        if item["attribute"] == "m_Sprite"}
        setting = data["m_AnimationClipSettings"]
        self.length = round((float(setting["m_StopTime"]) - float(setting["m_StartTime"])) * self.rate)

    def add(self, path, name, curve, axis):
        """Read the keys of one scalar channel."""
        keys = []
        for key in curve:
            def part(field, key=key):
                value = key[field][axis] if axis else key[field]
                return math.inf if str(value).lstrip("-") in {"Infinity", "inf"} else float(value)
            keys.append({"time": float(key["time"]), "weightedMode": int(key["weightedMode"]),
                         **{field: part(field) for field in ("value", "inSlope", "outSlope", "inWeight", "outWeight")}})
        self.curves[path, name] = keys

    def value(self, path, name, frame, default):
        """Evaluate a property at a whole frame, or return the authored value without a curve."""
        keys = self.curves.get((path, name))
        return default if keys is None else evaluate(keys, frame / self.rate)


def multiply(a, b):
    """Combine two planar matrices stored as x axis, y axis and origin."""
    return tuple(a[i % 2] * b[i - i % 2] + a[2 + i % 2] * b[i - i % 2 + 1] + (a[4 + i % 2] if i > 3 else 0)
                 for i in range(6))


def settle(committed, computed):
    """Keep the digits written by Unity where they agree with the source curves."""
    if len(committed) != len(computed):
        return computed
    return [old if math.isclose(old, new, rel_tol=1e-5, abs_tol=2e-6) else new for old, new in zip(committed, computed)]


def local_matrix(clip, path, transform, frame):
    """Evaluate one transform of the animated prefab in the XY plane."""
    def vector_part(name, field, axis):
        return clip.value(path, f"{name}.{axis}", frame, float(transform[field][axis]))

    rotation = transform["m_LocalRotation"]
    if float(rotation["x"]) or float(rotation["y"]):
        raise ValueError(f"Unexpected 3D rotation at {path}")
    authored = math.degrees(2 * math.atan2(float(rotation["z"]), float(rotation["w"])))
    angle = math.radians(clip.value(path, "angle.z", frame, authored))
    x, y = (vector_part("scale", "m_LocalScale", axis) for axis in "xy")
    return (x * math.cos(angle), x * math.sin(angle), -y * math.sin(angle), y * math.cos(angle),
            vector_part("position", "m_LocalPosition", "x"), vector_part("position", "m_LocalPosition", "y"))


def renderers(node, path=""):
    """List the child path, ancestors and sprite renderer of a prefab in hierarchy order."""
    result = []

    def visit(item, path, chain, depth):
        chain = chain + [(path, item.transform)]
        depth += float(item.transform["m_LocalPosition"]["z"])
        renderer = item.component("SpriteRenderer")
        if not item.active:
            raise ValueError(f"Unexpected inactive object {path}")
        if renderer:
            result.append((int(renderer["m_SortingOrder"]), -depth, path, chain, renderer))
        for child in item.children:
            visit(child, (path + "/" if path else "") + child.name, chain, depth)

    visit(node, path, [], 0.0)
    return sorted(result, key=lambda item: item[:2])


def hit_clip(prefab, animation):
    """Sample the pose and tint of every sprite renderer on every frame of a hit clip."""
    clip = Clip(animation)
    root, = hierarchy(f"Assets/Prefabs/Game/{prefab}.prefab")
    images, materials, indices, frames, samples, colors, sources = [], [], [], [], [], [], []
    sprites = []
    for source, (_, _, path, chain, renderer) in enumerate(renderers(root)):
        keys = clip.sprites.get(path)
        references = [key["value"] for key in keys] if keys else [renderer["m_Sprite"]]
        names = {asset(reference) for reference in references}
        if len(names) != 1:
            raise ValueError(f"Unexpected sprite change at {path}")
        image = names.pop()
        if image:
            sprites.append((source, path, chain, renderer, image))
    for frame in range(clip.length + 1):
        frames.append(len(indices))
        for source, path, chain, renderer, image in sprites:
            matrix = (1.0, 0.0, 0.0, 1.0, 0.0, 0.0)
            for part, transform in chain:
                matrix = multiply(matrix, local_matrix(clip, part, transform, frame))
            if image not in images:
                images.append(image)
                materials.append(asset(renderer["m_Materials"][0]))
            tint = [clip.value(path, "m_Color." + channel, frame, float(renderer["m_Color"][channel])) for channel in "rgba"]
            tint[3] *= clip.value(path, "material._Alpha", frame, 1.0)
            # The effect sprites have a centered pivot and 100 pixels per unit.
            width, height = (size / 100 for size in png_size(image))
            flip_x, flip_y = (-1 if int(renderer[key]) else 1 for key in ("m_FlipX", "m_FlipY"))
            samples += [matrix[0] * width * flip_x, -matrix[1] * width * flip_x,
                        -matrix[2] * height * flip_y, matrix[3] * height * flip_y, matrix[4], -matrix[5]]
            colors += tint
            indices.append(images.index(image))
            sources.append(source)
    frames.append(len(indices))
    return {"images": images, "materials": materials, "rate": clip.rate, "sources": sources, "indices": indices,
            "frames": frames, "samples": [single(value) + 0.0 for value in samples], "colors": [single(value) for value in colors]}


def result_clip(name):
    """Sample a grade or slide result clip, keeping its stepped renderer switches apart from the opacity."""
    clip = Clip(EFFECTS + RESULTS[name] + ".anim")
    sprite = "JudgeObject/JudgeCPNormal" if name.startswith("judge") else ""
    shine = "JudgeObject/JudgeCPBreak"
    frames, visible = [], []
    for frame in range(clip.length + 1):
        frames += [single(clip.value("JudgeObject", "scale.x", frame, 1)),
                   single(clip.value(sprite, "m_Color.a", frame, None)),
                   single(clip.value(shine, "m_Color.a", frame, 1)),
                   single(clip.value(sprite, "material._Brightness", frame, 1))]
        shown = clip.value(sprite, "m_Enabled", frame, None) > 0.5
        visible.append(int(shown) | int(clip.value(shine, "m_Enabled", frame, 0) > 0.5) << 1)
    return {"rate": clip.rate, "frames": frames, "visible": visible}
