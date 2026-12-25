@tool
extends EditorDebuggerPlugin

# Message prefix of each scene and the tab that shows its status.
const TABS := {"slide_test": "SlideTest", "ffmpeg_test": "FFmpegTest"}

var panels := {}

func _has_capture(capture: String) -> bool:
    return capture in TABS

func _capture(message: String, data: Array, session_id: int) -> bool:
    if message.get_slice(":", 1) != "status":
        return false
    panels[session_id][message.get_slice(":", 0)].display(data)
    return true

func _setup_session(session_id: int) -> void:
    var session := get_session(session_id)
    panels[session_id] = {}
    for prefix: String in TABS:
        var panel: Control = load("res://addons/test_scenes/" + prefix + ".gd").new()
        panel.name = TABS[prefix]
        panel.requested.connect(func(action: String, data: Array) -> void:
            if session.is_active():
                session.send_message(prefix + ":" + action, data))
        session.stopped.connect(panel.clear)
        session.add_session_tab(panel)
        panels[session_id][prefix] = panel
