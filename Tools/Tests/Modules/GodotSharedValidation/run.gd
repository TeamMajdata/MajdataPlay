extends SceneTree

func _initialize() -> void:
    var config := ConfigFile.new()
    var source := ProjectSettings.globalize_path("res://").path_join("../../../../Godot/project.godot")
    if config.load(source) != OK:
        push_error("Cannot find the player settings")
        quit(1)
        return
    ProjectSettings.set_setting("application/config/version", config.get_value("application", "config/version"))
    # Wait for the real viewport before testing focus changes in keyboard input fields.
    run_tests.call_deferred()

func run_tests() -> void:
    var host = preload("res://TestHost.cs").new()
    quit(host.Run())
