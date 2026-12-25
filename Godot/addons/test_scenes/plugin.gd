@tool
extends EditorPlugin

var debugger: EditorDebuggerPlugin

func _enter_tree() -> void:
    debugger = preload("res://addons/test_scenes/debugger.gd").new()
    add_debugger_plugin(debugger)

func _exit_tree() -> void:
    remove_debugger_plugin(debugger)
    debugger = null
