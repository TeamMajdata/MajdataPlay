extends SceneTree

# Load every conversion without entering its scene tree. Active scenes must own a runnable script.
var expected := {}
var scenes := 0
var nodes := 0
var labels := 0
var fit := 0
var failed := false

func _initialize() -> void:
    var settings := FileAccess.get_file_as_string("res://../ProjectSettings/EditorBuildSettings.asset")
    var enabled := false
    for line in settings.split("\n"):
        var field := line.strip_edges()
        if field.begins_with("- enabled:"):
            enabled = field.ends_with("1")
        elif enabled and field.begins_with("path: Assets/Scenes/"):
            var relative := field.trim_prefix("path: Assets/Scenes/").get_basename()
            expected["res://Scenes/" + relative + ".tscn"] = true
    var active := expected.size()
    if active == 0 or ProjectSettings.get_setting("application/run/main_scene") not in expected:
        reject("No Unity build order or entry scene")
    scan("res://Scenes")
    if not expected.is_empty():
        reject("Missing active scenes " + str(expected.keys()))
    if not failed:
        print("GODOT_SCENES_VALIDATION_PASSED ", scenes, " scenes, ", active, " active, ", nodes, " nodes, ", labels, " font sets, ", fit, " adaptive")
    quit(1 if failed else 0)

func reject(reason: String) -> void:
    failed = true
    push_error(reason)

func inspect_fonts(instance: Node, file: String) -> void:
    for control in instance.find_children("*", "Control", true, false):
        if not (control is Label or control is LineEdit or control is RichTextLabel):
            continue
        var slot := "normal_font" if control is RichTextLabel else "font"
        if not control.has_theme_font_override(slot):
            reject("Missing converted font in " + file + " " + str(instance.get_path_to(control)))
            continue
        var font := control.get_theme_font(slot) as FontVariation
        if not font or not font.base_font:
            reject("Cannot resolve Unity font in " + file)
            continue
        var seen := {}
        for source in [font.base_font] + Array(font.fallbacks):
            if not source is FontFile or source.resource_path in seen:
                reject("Invalid or repeated font fallback in " + file)
                break
            if not FileAccess.file_exists(source.resource_path.replace("res://", "res://../")):
                reject("Missing original font for " + source.resource_path)
            seen[source.resource_path] = true
        labels += 1
        if control.has_meta("size_range"):
            var limits: Vector2 = control.get_meta("size_range")
            if limits.x < 0 or limits.y < limits.x or not control.get_script():
                reject("Invalid TMP size limits in " + file)
            fit += 1

# Properties which refresh_scenes.py takes from the Unity YAML. One authored example of each is resolved here.
func inspect_unity_style(instance: Node, file: String) -> void:
    for label in instance.find_children("*", "Label", true, false):
        var growth: int = label.grow_vertical
        var expected_growth: int = {VERTICAL_ALIGNMENT_TOP: Control.GROW_DIRECTION_END,
                                    VERTICAL_ALIGNMENT_CENTER: Control.GROW_DIRECTION_BOTH,
                                    VERTICAL_ALIGNMENT_BOTTOM: Control.GROW_DIRECTION_BEGIN}[label.vertical_alignment]
        if growth != expected_growth:
            reject("A fallback line box moves the text of " + file + " " + str(instance.get_path_to(label)))
    var main := "CanvasTemplate/Main_Display/"
    match file.get_file():
        "Practice.tscn":
            var limits := instance.find_children("*", "Label", true, false).filter(
                func(item: Node) -> bool: return item.has_meta("size_range") and is_equal_approx(item.get_meta("size_range").y, 38.4))
            if limits.is_empty():
                reject("The world-space playback speed lost its 0.1 scale")
        "Game.tscn":
            var details := instance.get_node("CanvasTemplate/Sub_Display/Dynamic/JudgmentDetail/Borders")
            if details.get_child_count() != 4 or details.get_children().any(func(item: Node) -> bool: return not item is ColorRect):
                reject("The RawImage separators are not solid rectangles")
        "List.tscn":
            var row := instance.get_node("CanvasTemplate/Sub_Display/OnlineScoreRankDisplayer/Rankers/Ranker #1")
            if row.get_meta("ui_shader", "") != "Maj/UI/Rounded Rect" or row.get_meta("ui_alpha", true):
                reject("The rounded material of a plain Image was dropped")
            var pill := instance.get_node(main + "CoverList/Inicators/List filtered")
            if pill.get_meta("content_fit", Vector2i.ZERO) != Vector2i(2, 0):
                reject("The filter indicator lost its ContentSizeFitter")
            if not instance.find_children("*", "Label", true, false).any(
                    func(item: Label) -> bool: return item.text_overrun_behavior == TextServer.OVERRUN_TRIM_ELLIPSIS):
                reject("The ellipsis overflow mode was dropped")
        "Result.tscn":
            var labels := instance.find_children("*", "Label", true, false)
            if not labels.any(func(item: Label) -> bool: return item.get_theme_font("font").get_spacing(TextServer.SPACING_GLYPH) != 0):
                reject("The TMP character spacing was dropped")
            if not labels.any(func(item: Label) -> bool: return item.has_theme_constant_override("outline_size")):
                reject("The TMP material outline was dropped")
            if not labels.any(func(item: Label) -> bool: return item.autowrap_mode == TextServer.AUTOWRAP_WORD_SMART):
                reject("The TMP wrapping mode was dropped")

func scan(folder: String) -> void:
    for name in DirAccess.get_files_at(folder):
        if not name.ends_with(".tscn"):
            continue
        var file := folder.path_join(name)
        var original := file.replace("res://Scenes/", "res://../Assets/Scenes/").get_basename() + ".unity"
        if not FileAccess.file_exists(original):
            reject("Missing source for " + file)
        var scene := load(file) as PackedScene
        if not scene or not scene.can_instantiate():
            reject("Cannot load " + file)
            continue
        var instance := scene.instantiate()
        if not instance:
            reject("Cannot instantiate " + file)
            continue
        if file in expected:
            inspect_fonts(instance, file)
            inspect_unity_style(instance, file)
            var script := instance.get_script() as Script
            if not script or not script.can_instantiate():
                reject("Missing controller for " + file)
            expected.erase(file)
        scenes += 1
        nodes += instance.find_children("*", "", true, false).size() + 1
        instance.free()
    for name in DirAccess.get_directories_at(folder):
        scan(folder.path_join(name))
