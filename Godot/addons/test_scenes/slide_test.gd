@tool
extends ScrollContainer

# The Play Mode part of Assets/Scripts/Editor/Scripts/SlideTestManagerInspector.cs.
# The settings are the exported properties of the SlideTest node, edited in the Remote scene tree.

signal requested(action: String, data: Array)

const TABLE_BUTTONS_PER_ROW := 5
const HINT := "Run the player with -- --slide-test to generate slides. Edit the settings of the SlideTest node in the Remote scene tree."

var tables := GridContainer.new()
var state := Label.new()
var time := Label.new()
var progress := ProgressBar.new()
var end := Label.new()
var chart := Label.new()
var error := Label.new()
var slides := Label.new()
var generate := Button.new()
var pause := Button.new()
var step := Button.new()
var steps := Button.new()

func _init() -> void:
    var content := VBoxContainer.new()
    content.size_flags_horizontal = Control.SIZE_EXPAND_FILL
    add_child(content)
    content.add_child(titled("Generate a predefined table"))
    tables.columns = TABLE_BUTTONS_PER_ROW
    content.add_child(tables)
    content.add_child(titled("Clock"))
    progress.max_value = 1
    progress.step = 0
    progress.show_percentage = false
    for control in [state, time, progress, end, chart, error]:
        content.add_child(control)
    var actions := HBoxContainer.new()
    content.add_child(actions)
    generate.text = "Generate"
    generate.pressed.connect(func() -> void: requested.emit("generate", []))
    pause.pressed.connect(func() -> void: requested.emit("toggle_pause", []))
    step.text = "+1 frame"
    step.pressed.connect(func() -> void: requested.emit("step", [1]))
    steps.text = "+10 frames"
    steps.pressed.connect(func() -> void: requested.emit("step", [10]))
    for button in [generate, pause, step, steps]:
        actions.add_child(button)
    content.add_child(titled("Slides"))
    content.add_child(slides)
    clear()

func titled(text: String) -> Label:
    var label := Label.new()
    label.text = text
    return label

func clear() -> void:
    for child in tables.get_children():
        tables.remove_child(child)
        child.queue_free()
    progress.value = 0
    pause.text = "Pause"
    state.text = HINT
    for label in [time, end, chart, error, slides]:
        label.text = ""
    for button in [generate, pause, step, steps]:
        button.disabled = true

# Status of SlideTestScene: state, started, time, length, end, chart, error, slides, table names.
func display(status: Array) -> void:
    if tables.get_child_count() == 0:
        for table: String in status[8]:
            var button := Button.new()
            button.text = table
            button.pressed.connect(func() -> void: requested.emit("generate_table", [table]))
            tables.add_child(button)
    generate.disabled = false
    for button in [pause, step, steps]:
        button.disabled = not status[1]
    pause.text = "Resume" if status[0] == "Paused" else "Pause"
    state.text = "State  " + status[0]
    time.text = "Time  %.3f s / %.3f s" % [status[2], status[3]]
    progress.value = 0.0 if status[3] <= 0 else clampf(status[2] / status[3], 0, 1)
    end.text = "Last note ends at %.3f s" % status[4]
    chart.text = "" if status[5].is_empty() else "Chart  " + status[5]
    error.text = status[6]
    slides.text = "\n".join(PackedStringArray(status[7]))
