@tool
extends ScrollContainer

# The Play Mode actions of FFmpegVideoPlayerEditor.cs and FFmpegCameraCapturerEditor.cs.
# The settings are the exported properties of the FFmpegTest node, edited in the Remote scene tree.

signal requested(action: String, data: Array)

const HINT := "Run Scenes/Tests/FFmpegTest.tscn to control its movie. Edit the settings of the FFmpegTest node in the Remote scene tree."

var state := Label.new()
var time := Label.new()
var recording := Label.new()
var error := Label.new()
var movie := {}
var start := Button.new()
var finish := Button.new()
var dialog := FileDialog.new()

func _init() -> void:
    var content := VBoxContainer.new()
    content.size_flags_horizontal = Control.SIZE_EXPAND_FILL
    add_child(content)
    for control in [state, time]:
        content.add_child(control)
    var actions := HBoxContainer.new()
    content.add_child(actions)
    for action in ["Preload", "Play", "Pause", "Stop", "Close"]:
        var button := Button.new()
        button.text = action
        button.pressed.connect(func() -> void: requested.emit(action.to_lower(), []))
        actions.add_child(button)
        movie[action] = button
    var capture := HBoxContainer.new()
    content.add_child(capture)
    start.text = "Start Recording"
    start.pressed.connect(select_output)
    finish.text = "Stop Recording"
    finish.pressed.connect(func() -> void: requested.emit("stop_recording", []))
    capture.add_child(start)
    capture.add_child(finish)
    content.add_child(recording)
    content.add_child(error)
    dialog.title = "Record Camera"
    dialog.file_mode = FileDialog.FILE_MODE_SAVE_FILE
    dialog.access = FileDialog.ACCESS_FILESYSTEM
    dialog.filters = PackedStringArray(["*.mp4", "*.webm"])
    dialog.file_selected.connect(func(path: String) -> void: requested.emit("start_recording", [path]))
    add_child(dialog, false, Node.INTERNAL_MODE_BACK)
    clear()

func select_output() -> void:
    dialog.current_file = "camera-" + Time.get_datetime_string_from_system().replace("-", "").replace(":", "").replace("T", "-") + ".mp4"
    dialog.popup_centered_ratio(0.5)

func clear() -> void:
    state.text = HINT
    for label in [time, recording, error]:
        label.text = ""
    for button in movie.values() + [start, finish]:
        button.disabled = true

# Status of FFmpegTestScene: prepared, playing, time, length, recording, encoded frames, error.
func display(status: Array) -> void:
    for button in movie.values():
        button.disabled = false
    start.disabled = status[4]
    finish.disabled = not status[4]
    state.text = "State  " + ("Playing" if status[1] else "Prepared" if status[0] else "Idle")
    time.text = "Time  %.3f s / %.3f s" % [status[2], status[3]]
    recording.text = "Recording  %d frames" % status[5] if status[4] else ""
    error.text = status[6]
