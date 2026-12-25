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
            var script := instance.get_script() as Script
            if not script or not script.can_instantiate():
                reject("Missing controller for " + file)
            expected.erase(file)
        scenes += 1
        nodes += instance.find_children("*", "", true, false).size() + 1
        instance.free()
    for name in DirAccess.get_directories_at(folder):
        scan(folder.path_join(name))
