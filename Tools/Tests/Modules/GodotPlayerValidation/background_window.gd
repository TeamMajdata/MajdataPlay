extends RefCounted

# Leave two pixels of the window inside the screen corner. The window server keeps drawing it there,
# but it neither covers other applications nor receives the pointer.
const VISIBLE := Vector2i(2, 2)

static func place(window: Window) -> void:
    if DisplayServer.get_name() == "headless" or not OS.has_environment("MAJDATA_TEST_BACKGROUND"):
        return
    # macOS moves a window that opens outside the screen back into it, so move it after it is shown.
    for i in range(3):
        await window.get_tree().process_frame
    var screen := window.current_screen
    window.position = DisplayServer.screen_get_position(screen) + DisplayServer.screen_get_size(screen) - VISIBLE
    await window.get_tree().process_frame
    window.size = Vector2i(ProjectSettings.get_setting("display/window/size/window_width_override"),
        ProjectSettings.get_setting("display/window/size/window_height_override"))
