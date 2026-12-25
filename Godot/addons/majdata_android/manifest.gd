@tool
extends EditorExportPlugin

func _get_name() -> String:
    return "MajdataPlayAndroid"

func _supports_platform(platform: EditorExportPlatform) -> bool:
    return platform is EditorExportPlatformAndroid

func _get_android_manifest_activity_element_contents(_platform: EditorExportPlatform, _debug: bool) -> String:
    # Godot generates both the activity and the launcher alias with mergeOnlyAttributes.
    # The export hook places the original intent filters inside both generated elements.
    var source := "res://.godot/majdata-android/activity.xml"
    if not FileAccess.file_exists(source):
        push_error("Use Tools/Godot/export_player.py android to prepare the original Android sources.")
        return ""
    return FileAccess.get_file_as_string(source)
