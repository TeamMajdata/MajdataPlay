@tool
extends EditorDebuggerPlugin

var panels := {}

func _has_capture(capture: String) -> bool:
    return capture == "slide_test"

func _capture(message: String, data: Array, session_id: int) -> bool:
    if message != "slide_test:status":
        return false
    panels[session_id].display(data)
    return true

func _setup_session(session_id: int) -> void:
    var session := get_session(session_id)
    var panel: Control = preload("res://addons/slide_test/panel.gd").new()
    panel.name = "SlideTest"
    panel.requested.connect(func(action: String, data: Array) -> void:
        if session.is_active():
            session.send_message("slide_test:" + action, data))
    session.stopped.connect(panel.clear)
    session.add_session_tab(panel)
    panels[session_id] = panel
