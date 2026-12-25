extends SceneTree

# Check the development scenes that run on their own. Requests only reach a loopback server.
const REPLY := "{\"ok\": true}"

var storage: DirAccess
var server := TCPServer.new()
var clients := []
var requests := []
var deadline := 0

func _initialize() -> void:
    AudioServer.set_bus_mute(0, true)
    # The desktop window can receive physical events. Only open the viewport for the dispatches below.
    root.gui_disable_input = true
    root.unfocusable = true
    root.mouse_passthrough = true
    deadline = Time.get_ticks_msec() + 45000
    start.call_deferred()

func start() -> void:
    await load(get_script().resource_path.get_base_dir().path_join("background_window.gd")).place(root)
    await run()

func _process(_delta: float) -> bool:
    if server.is_connection_available():
        clients.append([server.take_connection(), ""])
    for client in clients:
        var stream: StreamPeerTCP = client[0]
        stream.poll()
        if stream.get_status() != StreamPeerTCP.STATUS_CONNECTED:
            continue
        var size := stream.get_available_bytes()
        if size > 0:
            client[1] += stream.get_utf8_string(size)
        var head: String = client[1].get_slice("\r\n\r\n", 0)
        if client[1].contains("\r\n\r\n") and client[1].length() - head.length() - 4 >= content_length(head):
            requests.append(client[1])
            client[1] = ""
            stream.put_data(("HTTP/1.1 200 OK\r\nContent-Length: %d\r\nConnection: close\r\n\r\n%s" % [REPLY.length(), REPLY]).to_utf8_buffer())
    if Time.get_ticks_msec() > deadline:
        deadline = 9223372036854775807
        fail("Timed out with %d connections and %d requests" % [clients.size(), requests.size()])
    return false

func content_length(head: String) -> int:
    for line in head.split("\r\n"):
        if line.to_lower().begins_with("content-length:"):
            return int(line.get_slice(":", 1))
    return 0

func fail(reason: String) -> bool:
    push_error(reason)
    root.get_node("PlayerSession").RequestQuit(1)
    return false

func run() -> void:
    storage = DirAccess.create_temp("majdata-tool-validation")
    root.get_node("PlayerSession").DataDirectory = storage.get_current_dir()
    if await check_http() and await check_ffmpeg():
        print("GODOT_TOOL_SCENES_PASSED")
        root.get_node("PlayerSession").RequestQuit(0)

func click(target: Control) -> void:
    # A physical pointer event between both halves would cancel the click.
    root.gui_disable_input = false
    for pressed in [true, false]:
        var event := InputEventMouseButton.new()
        event.button_index = MOUSE_BUTTON_LEFT
        event.pressed = pressed
        event.position = target.get_global_rect().get_center()
        event.global_position = event.position
        root.push_input(event, true)
    root.gui_disable_input = true
    await process_frame

func check_http() -> bool:
    var scene: Node = load("res://Scenes/unused/SampleScene.tscn").instantiate()
    if [scene.TestUrl, scene.Method, scene.ConcurrentRequests] != ["http://dlptest.com/api/http-post/", "POST", 1]:
        return fail("The request settings were not converted")
    if JSON.parse_string(scene.Payload) != {"Name": "MajdataPlay Client", "Description": "MajdataPlay Client QR Code Authentication"}:
        return fail("The request content was not converted " + scene.Payload)
    # Replace the external address before the scene creates its clients.
    server.listen(0, "127.0.0.1")
    scene.TestUrl = "http://127.0.0.1:%d/post" % server.get_local_port()
    scene.ConcurrentRequests = 3
    root.add_child(scene)
    await process_frame
    await process_frame
    var log: Label = scene.get_node("Canvas/Text (Legacy)")
    await click(scene.get_node("Canvas/UWR"))
    if not requests.is_empty() or log.text != "":
        return fail("A request was sent without its button")
    var hash := REPLY.sha256_text()
    for kind in ["Curl", "HttpClient"]:
        requests.clear()
        await click(scene.get_node("Canvas/" + kind))
        while not log.text.contains("[" + kind + "] Total: "):
            await process_frame
        if log.text.count(" SUCCESS ") != 3 or log.text.count("BodyLen=%d SHA256=%s" % [REPLY.length(), hash]) != 3:
            return fail("Unexpected log " + log.text)
        if requests.size() != 3 or not requests.all(func(text): return text.begins_with("POST /post ") and text.ends_with(scene.Payload)):
            return fail("Unexpected requests " + str(requests))
    server.stop()
    scene.free()
    return true

func check_ffmpeg() -> bool:
    var scene: Node = load("res://Scenes/Tests/FFmpegTest.tscn").instantiate()
    if not scene.Source.ends_with("pv.mp4") or scene.PlayOnAwake or scene.Loop or scene.IOTimeoutSeconds != 15:
        return fail("The video player settings were not converted")
    if [scene.Format, scene.MaximumSoftwareThreads, scene.CaptureFrameLimit, scene.RateControlMode] != [4, 8, 3, 1]:
        return fail("The capturer settings were not converted")
    scene.Source = ProjectSettings.globalize_path("res://../Assets/StreamingAssets/MaiCharts/Original/EX-AID/bg.mp4").simplify_path()
    scene.PreferHardwareDecoding = false
    root.add_child(scene)
    var surface: TextureRect = scene.get_node("Canvas/FFmpeg")
    if root.content_scale_size != Vector2i(3840, 2160):
        return fail("The source canvas scale was not applied")
    scene.RequireHardwareDecoding = true
    scene.Play()
    if scene.LastError != "Native GPU video playback is unavailable.":
        return fail("Required native frames did not report an error " + scene.LastError)
    scene.RequireHardwareDecoding = false
    scene.Preload()
    while not scene.IsPrepared:
        await process_frame
    if not surface.visible or not surface.texture or surface.scale != Vector2.ONE or scene.TimeSeconds != 0:
        return fail("The first frame was not presented over the RawImage")
    var recording := storage.get_current_dir().path_join("camera.mp4")
    scene.Width = 320
    scene.Height = 180
    scene.StartRecording(recording)
    scene.Play()
    while scene.TimeSeconds < 1:
        await process_frame
    if not scene.IsRecording:
        return fail("The recording did not start " + scene.LastError)
    scene.StopRecording()
    scene.Pause()
    var paused: float = scene.TimeSeconds
    await create_timer(0.3).timeout
    if scene.TimeSeconds != paused:
        return fail("The movie advanced while paused")
    scene.PlaybackRate = 16
    scene.Play()
    while scene.IsPlaying:
        await process_frame
    if scene.TimeSeconds != scene.LengthSeconds or scene.LengthSeconds < 1:
        return fail("The movie did not stop at its end")
    scene.Play()
    if scene.TimeSeconds != 0 or not scene.IsPlaying:
        return fail("The finished movie did not start again")
    scene.Stop()
    if scene.IsPlaying or scene.TimeSeconds != 0:
        return fail("The movie did not return to its start")
    scene.Close()
    if scene.IsPrepared or surface.texture:
        return fail("The movie was not closed")
    # The finished recording must be a playable movie of the requested size.
    scene.Source = recording
    scene.Preload()
    while not scene.IsPrepared:
        await process_frame
    if surface.texture.get_size() != Vector2(320, 180) or scene.LengthSeconds < 0.5:
        return fail("Unexpected recording " + str([surface.texture.get_size(), scene.LengthSeconds]))
    scene.free()
    return panel()

func panel() -> bool:
    var tab: Control = load("res://addons/test_scenes/ffmpeg_test.gd").new()
    root.add_child(tab)
    var actions := []
    tab.requested.connect(func(action: String, data: Array) -> void: actions.append([action, data]))
    if not tab.movie.Play.disabled or not tab.start.disabled:
        return fail("The movie actions are available without a player")
    tab.display([true, true, 1.0, 2.0, true, 42, ""])
    for button in tab.movie.values() + [tab.finish]:
        button.pressed.emit()
    tab.dialog.file_selected.emit("/camera.mp4")
    if actions.map(func(item): return item[0]) != ["preload", "play", "pause", "stop", "close", "stop_recording", "start_recording"]:
        return fail("Unexpected movie actions " + str(actions))
    if tab.recording.text != "Recording  42 frames" or not tab.start.disabled:
        return fail("The recording status is incomplete")
    tab.free()
    return true
