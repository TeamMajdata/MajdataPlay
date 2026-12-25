extends SceneTree

# Exercise the regular input and audio paths with MAJTITLE's existing Easy chart.
const MAIN := "CanvasTemplate/Main_Display/"
const SUB := "CanvasTemplate/Sub_Display/"
const SONG_TITLE := MAIN + "CoverList/CenterCoverDisplayer/ChartMetadataDisplayer/Title"
const KEYS := [KEY_W, KEY_E, KEY_D, KEY_C, KEY_X, KEY_Z, KEY_A, KEY_Q]
# Navigation names used by the cases, resolved to the source action maps. Ring keys, function
# keys and text input are sent unchanged.
const RING := {KEY_UP: KEY_W, KEY_RIGHT: KEY_D, KEY_ENTER: KEY_C, KEY_ESCAPE: KEY_X,
    KEY_LEFT: KEY_Z, KEY_DOWN: KEY_Q, KEY_F3: KEY_KP_MULTIPLY}
const SENSORS := {
    "List": {KEY_PAGEUP: "B8", KEY_PAGEDOWN: "B1", KEY_F: "B2", KEY_R: "C1"},
    "Setting": {KEY_PAGEUP: "B8", KEY_PAGEDOWN: "B1", KEY_UP: "E4", KEY_DOWN: "E6"},
    "SortFind": {KEY_UP: "E4", KEY_DOWN: "E6", KEY_ESCAPE: "A5"},
    "Practice": {KEY_LEFT: "A6", KEY_RIGHT: "B5", KEY_PAGEUP: "B4", KEY_PAGEDOWN: "A3",
        KEY_UP: "B2", KEY_DOWN: "B7"},
}
const BEAT := 60.0 / 130.0
const OFFSET := 0.04

const NEVER := 9223372036854775807

var deadline := 0
# Report the state shortly before verify.py stops the process.
var process_deadline := NEVER
var storage: DirAccess
var obs: RefCounted
var effects: Array[AudioStreamPlayer] = []
var played := {}
var native_audio := false
var sensor_contacts := {}

func _initialize() -> void:
    # Keep verification silent even on a desktop with CoreAudio output.
    AudioServer.set_bus_mute(0, AudioServer.get_driver_name() != "Dummy")
    # The desktop window can receive physical events while this replay is active.
    # Only open the viewport for the synchronous event dispatches below.
    root.gui_disable_input = true
    if DisplayServer.get_name() == "headless":
        root.size = root.content_scale_size
    else:
        root.unfocusable = true
        root.mouse_passthrough = true
    var short_case := OS.get_cmdline_user_args().has("--search")
    deadline = Time.get_ticks_msec() + (45000 if short_case else 165000)
    if OS.has_environment("MAJDATA_TEST_TIMEOUT"):
        process_deadline = int(OS.get_environment("MAJDATA_TEST_TIMEOUT")) * 1000 - 5000
    start.call_deferred()

func start() -> void:
    await load(get_script().resource_path.get_base_dir().path_join("background_window.gd")).place(root)
    await run()

func _process(_delta: float) -> bool:
    for effect in effects:
        if is_instance_valid(effect) and effect.playing:
            played[effect.name] = true
    if Time.get_ticks_msec() > mini(deadline, process_deadline):
        var scene := str(current_scene.name) if current_scene else "no scene"
        fail("Timed out waiting for the next scene or audio frame in " + scene)
    return false

func finish(code := 0) -> void:
    deadline = NEVER
    process_deadline = NEVER
    var session := root.get_node_or_null("PlayerSession")
    if session and session.has_method("RequestQuit"):
        session.RequestQuit(code)
    else:
        quit(code)
    if obs:
        var complete: bool = obs.shutdown()
        obs = null
        if not complete:
            push_error("OBS request order did not match identify, start and stop")
            quit(1)
        elif code == 0:
            print("GODOT_OBS_VALIDATION_PASSED")

func fail(reason: String) -> void:
    push_error(reason)
    finish(1)

func scene_named(expected: String) -> void:
    while not current_scene or current_scene.name != expected:
        await process_frame
    await process_frame
    if expected in ["List", "Setting"]:
        # These managers accept input from the frame in which they start their own reveal.
        while revealing_scene() != expected:
            await process_frame

# Gives the current scene once the loading canvas has started to open.
func revealing_scene() -> String:
    var splash: TextureRect = root.get_node("PlayerSession/GlobalCanvas/Main_Display/Image/Image")
    var material: ShaderMaterial = splash.material
    if not current_scene or float(material.get_shader_parameter("_MajSceneTriangleClosing")) != 0.0:
        return ""
    return current_scene.name

func dispatch(event: InputEvent) -> void:
    root.gui_disable_input = false
    root.push_input(event, true)
    root.gui_disable_input = true

func send_key(code: Key, pressed: bool) -> void:
    if sensor_contacts.has(code):
        # Release the control that was pressed even if it has changed the scene.
        contact(sensor_contacts[code], pressed, code)
        sensor_contacts.erase(code)
        return
    var scene := str(current_scene.name) if current_scene else ""
    var sensor: String = SENSORS.get(scene, {}).get(code, "")
    if pressed and not sensor.is_empty():
        sensor_contacts[code] = sensor_center(sensor)
        contact(sensor_contacts[code], true, code)
        return
    # A focused field submits with Enter. GameScene checks that Escape does not leave a round.
    var native: bool = scene == "Game" or (code == KEY_ENTER and scene in ["Login", "SortFind"])
    if not native:
        code = RING.get(code, code)
    var event := InputEventKey.new()
    event.physical_keycode = code
    event.keycode = code
    event.pressed = pressed
    dispatch(event)

func key_stroke(code: Key) -> void:
    var selection := ""
    var song := ""
    if code in [KEY_LEFT, KEY_RIGHT] and current_scene and current_scene.name == "List":
        selection = current_scene.get_node(MAIN + "CoverList/Progress").text
        song = current_scene.get_node(SONG_TITLE).text
    send_key(code, true)
    await process_frame
    await process_frame
    send_key(code, false)
    await process_frame
    await process_frame
    if code in [KEY_RIGHT, KEY_LEFT] and current_scene and current_scene.name == "Setting":
        await create_timer(0.21).timeout
    if code in [KEY_PAGEUP, KEY_PAGEDOWN] and current_scene and current_scene.name in ["List", "Setting"]:
        await create_timer(0.28).timeout
    if code in [KEY_LEFT, KEY_RIGHT] and current_scene and current_scene.name == "List":
        # Let CoverListManager's 250 ms selection motion complete before reading settled metadata.
        await create_timer(0.28).timeout
        # The position changes at once, but the metadata only follows at the end of the motion.
        var limit := Time.get_ticks_msec() + 5000
        while current_scene.get_node(MAIN + "CoverList/Progress").text != selection \
                and current_scene.get_node(SONG_TITLE).text == song and Time.get_ticks_msec() < limit:
            await process_frame

func selected_level() -> String:
    var slots: Control = current_scene.get_node(MAIN + "CoverList/SongCovers")
    for slot in slots.get_children():
        if slot.visible and slot.get_node("SelectedLevel").visible:
            return slot.get_node("SelectedLevel/Title").text
    return ""

func audio_time(player: AudioStreamPlayer) -> float:
    if native_audio:
        return current_scene.MusicPosition
    return player.get_playback_position() + AudioServer.get_time_since_last_mix() - AudioServer.get_output_latency()

func at_beat(player: AudioStreamPlayer, beat: float, adjustment := 0.0, speed := 1.0) -> void:
    var target := (OFFSET + beat * BEAT) / speed + adjustment
    while audio_time(player) < target:
        await process_frame

func title_scanned() -> void:
    while current_scene.get_node(MAIN + "Title echo bg/LoadingPrefab").visible:
        await process_frame

# TitleManager only reads the button ring and sensor E4 on desktop, so other releases must not leave the scene.
func check_title_releases() -> bool:
    var center: Vector2 = current_scene.get_node(MAIN.trim_suffix("/")).get_global_rect().get_center()
    for pressed in [true, false]:
        send_key(KEY_T, pressed)
        mouse_contact(center, pressed)
        contact(center, pressed, 1)
        await process_frame
        await process_frame
    for frame in range(8):
        await process_frame
    if current_scene.name != "Title" or loading_label().visible:
        fail("A release outside the ring buttons and sensor E4 left the title")
        return false
    return true

# Offline play goes straight to the song list, without stopping at the login scene.
func enter_offline_list(touch: bool) -> bool:
    if touch:
        var sensor: Node2D = root.get_node("PlayerSession/IOManager/E4")
        var mesh: PackedVector2Array = sensor.get_meta("sensor_triangles")
        var point := sensor.to_global((mesh[0] + mesh[1] + mesh[2]) / 3)
        contact(point, true)
        await process_frame
        await process_frame
        contact(point, false)
    else:
        await key_stroke(KEY_C)
    while not current_scene or current_scene.name != "List":
        if current_scene and current_scene.name == "Login":
            fail("Offline play stopped at the login scene")
            return false
        await process_frame
    await scene_named("List")
    return true

func contact(position: Vector2, pressed: bool, index := 0) -> void:
    var touch := InputEventScreenTouch.new()
    touch.index = index
    touch.position = position
    touch.pressed = pressed
    dispatch(touch)

func tap_sensor(player: AudioStreamPlayer, beat: float, lane: int, radius: float) -> void:
    await at_beat(player, beat)
    var display: Control = current_scene.get_node(MAIN.trim_suffix("/"))
    var center := display.get_global_rect().get_center()
    var point := center + Vector2.UP.rotated((lane - 0.5) * PI / 4) * radius
    contact(point, true)
    await process_frame
    await process_frame
    contact(point, false)
    await process_frame

func live_counts() -> Vector2i:
    var panel := current_scene.get_node(SUB + "Dynamic/JudgmentDetail")
    var hits := 0
    for kind in ["Critical", "Perfect", "Great", "Good"]:
        hits += int(panel.get_node(kind + "/Count").text)
    return Vector2i(hits, int(panel.get_node("Miss/Count").text))

func skip_track(target: String) -> void:
    # The shortcut ignores the first second of the scene and contacts reserved by a note.
    var game := current_scene.get_instance_id()
    while current_scene and current_scene.get_instance_id() == game:
        # The chord follows the rotation of the gameplay screen, two buttons for every quarter turn.
        var turn := roundi(current_scene.get_node(MAIN.trim_suffix("/")).rotation_degrees / 45.0)
        await chord([2, 3, 6, 7].map(func(lane): return posmod(lane - 1 + turn, 8) + 1), 0.61)
        var retry_at := Time.get_ticks_msec() + 4000
        while current_scene and current_scene.get_instance_id() == game and Time.get_ticks_msec() < retry_at:
            await process_frame
    await scene_named(target)

func cancel_round(player: AudioStreamPlayer) -> bool:
    # Godot retires stopped playback on a subsequent mixer cycle.
    var track_id := player.stream.get_instance_id()
    var playback_id := player.get_stream_playback().get_instance_id()
    await skip_track("List")
    var release_deadline := Time.get_ticks_msec() + 2000
    while is_instance_id_valid(track_id) or is_instance_id_valid(playback_id):
        if Time.get_ticks_msec() >= release_deadline:
            fail("Stopped playback retained its track or mixer instance")
            return false
        await process_frame
    if current_scene.get_node(MAIN + "CoverList/CenterCoverDisplayer/MaiScoreDisplayer").visible:
        fail("The interrupted round was recorded")
        return false
    return true

func check_sensors(style: String) -> void:
    await key_stroke(KEY_ENTER)
    await scene_named("Game")
    var track: AudioStreamPlayer = current_scene.get_node("NoteAudioManager")
    while not track.playing:
        await process_frame
    var manager: Node2D = root.get_node("PlayerSession/IOManager")
    var area: MeshInstance2D = manager.get_node("A1")
    var border := style == "RedGreen"
    var geometry: PackedVector2Array = area.get_meta("sensor_border" if border else "sensor_triangles")
    if not area.is_visible_in_tree() or not area.mesh or area.mesh.surface_get_array_len(0) != geometry.size():
        fail("Incorrect Unity sensor mesh for " + style)
        return
    var idle := Color(1, 0, 0, 0.4)
    var active := Color(0, 1, 0, 0.4)
    if style == "Classic":
        idle = Color(0, 13.0 / 255, 105.0 / 255, 0.4)
        active = Color(93.0 / 255, 13.0 / 255, 6.0 / 255, 0.4)
        var bounds: Rect2 = current_scene.get_node(SUB.trim_suffix("/")).get_global_rect()
        if area.global_position.distance_to(bounds.get_center()) > 2 or area.scale.y >= 1:
            fail("The secondary sensor panel does not fit the source sub display")
            return
    elif style == "Brightness":
        idle = Color(0, 0, 0, 0.2)
        active = Color(0, 0, 0, 0.8)
    if not area.self_modulate.is_equal_approx(idle):
        fail("Incorrect idle sensor opacity " + str(area.self_modulate))
        return
    var point: Vector2 = manager.to_global(Vector2.DOWN.rotated(-PI / 8) * 4.1)
    var last := Time.get_ticks_msec()
    contact(point, true)
    contact(manager.global_position, true, 1)
    await process_frame
    await process_frame
    var markers: MultiMeshInstance2D = root.get_node_or_null("PlayerSession/TouchRadiusOverlay")
    if not markers or not markers.visible or markers.multimesh.visible_instance_count != 2:
        fail("Missing the two source touch radius samples")
        return
    if not area.self_modulate.is_equal_approx(active):
        fail("The first contact did not light up A1 " + str(area.self_modulate))
        return
    var feedback := current_scene.get_node("Effects/NoteEffects/TouchFeedbackEffects")
    var outer: Sprite2D = feedback.get_node("A1")
    var center: Sprite2D = feedback.get_node("C")
    # Follow the whole clip before reading the picture back, which can outlast it on a busy machine.
    # A clip that was not observed because the player itself stood still is played again.
    var shown := {}
    var peaks := {}
    var scales: Array[float] = []
    for attempt in range(5):
        if attempt > 0:
            contact(point, false)
            contact(manager.global_position, false, 1)
            await process_frame
            await process_frame
            last = Time.get_ticks_msec()
            contact(point, true)
            contact(manager.global_position, true, 1)
        shown.clear()
        peaks.clear()
        var stall := 0
        var limit := Time.get_ticks_msec() + 2000
        while Time.get_ticks_msec() < limit:
            await process_frame
            stall = maxi(stall, Time.get_ticks_msec() - last)
            last = Time.get_ticks_msec()
            for sprite in [outer, center]:
                if sprite.visible:
                    shown[sprite] = true
                    scales.append(sprite.scale.x * 2)
                    peaks[sprite] = maxf(peaks.get(sprite, 0.0), minf(sprite.self_modulate.a, sprite.scale.x))
            if not shown.is_empty() and not outer.visible and not center.visible:
                break
        # The clip is visible for thirteen of its samples at 60 per second.
        if stall < 180:
            break
    if feedback.get_child_count() != 33 or shown.has(outer) != (style != "Brightness") or shown.has(center) != (style != "Classic"):
        fail("Wrong touch feedback range " + str([style, shown.has(outer), shown.has(center)]))
        return
    if feedback.texture_filter != CanvasItem.TEXTURE_FILTER_LINEAR_WITH_MIPMAPS:
        fail("The touch feedback ignores its mipmaps")
        return
    var samples := Array(feedback.get_meta("feedback_scales"))
    # Node2D replaces a scale of zero with a small number.
    if not shown.is_empty() and scales.all(func(value): return samples.any(func(sample): return absf(sample.x - value) < 0.0001)):
        fail("The touch feedback only used the samples of the source clip")
        return
    for sprite in shown:
        if peaks[sprite] <= 0 or sprite.texture != feedback.get_meta("feedback_texture"):
            fail("The original feedback clip or sprite was not applied")
            return
    if DisplayServer.get_name() != "headless":
        # macOS suppresses the frame signal for an obscured window.
        RenderingServer.force_draw(false)
        var pixels := root.get_texture().get_image()
        var coord := Vector2i(point * Vector2(pixels.get_size()) / root.get_visible_rect().size)
        var tint := pixels.get_pixelv(coord)
        if tint.b < 0.65 or tint.g < 0.6 or tint.r > 0.45:
            fail("Incorrect rendered contact color " + str([coord, tint]))
            return
    contact(point, false)
    contact(manager.global_position, false, 1)
    await process_frame
    await process_frame
    if markers.visible or not area.self_modulate.is_equal_approx(idle):
        fail("Contact radius or sensor state survived release")
        return
    if outer.visible or center.visible:
        fail("The touch feedback clip did not retire")
        return
    if await cancel_round(track):
        print("GODOT_SENSOR_VALIDATION_PASSED ", style, ", ", geometry.size(), " positions, two contacts")
        finish()

func check_failures(skins: String) -> void:
    # An unreadable skin folder fails the original loader. Title must still open, as under Unity.
    if OS.get_name() != "Windows":
        FileAccess.set_unix_permissions(skins, 0x1ed)
    var status: Label = root.get_node("PlayerSession/GlobalCanvas/Main_Display/Text (TMP)")
    while status.visible:
        await process_frame
    # A destination without a scene file closes the curtain. The failure has to open it again.
    root.get_node("PlayerSession").call("Switch", 99, false)
    while not status.visible:
        await process_frame
    while status.visible:
        await process_frame
    if current_scene.name != "Title":
        fail("The failed navigation replaced the current scene")
        return
    if not check_log_file():
        return
    while current_scene.get_node(MAIN + "Title echo bg/LoadingPrefab").visible:
        await process_frame
    # List is entered without the automatic reveal and opens the curtain itself.
    if not await enter_offline_list(false):
        return
    while status.visible:
        await process_frame
    # Uncached local covers wait for the original scroll delay behind their loading indicator.
    var covers: Array[Node] = []
    for i in range(3):
        await key_stroke(KEY_RIGHT)
        for item in current_scene.get_node(MAIN + "CoverList").find_children("LoadingPrefab", "", true, false):
            if item.is_visible_in_tree() and not covers.has(item):
                covers.append(item)
    if covers.is_empty():
        fail("Uncached local covers were decoded without the original delay")
        return
    while covers.any(func(item): return item.is_visible_in_tree()):
        await process_frame
    var decoded := func(item):
        return item.get_parent().find_children("*", "TextureRect", true, false).any(func(image): return image.texture is ImageTexture)
    if not covers.all(decoded):
        fail("A decoded cover did not reach its slot")
        return
    print("GODOT_FAILURE_VALIDATION_PASSED skin, scene, curtain and covers")
    finish()

func check_log_file() -> bool:
    # Saving flushes the queue, so the file is complete before the writer thread wakes up.
    var file := storage.get_current_dir().path_join("Logs/MajPlayRuntime.log")
    for attempt in range(5):
        var message := "Log probe %d" % attempt
        push_warning(message)
        root.get_node("PlayerSession").call("Save")
        if not FileAccess.get_file_as_string(file).contains("[W]" + message):
            fail("Saving did not flush the engine warning into the game log")
            return false
    var text := FileAccess.get_file_as_string(file)
    for entry in ["MajdataPlay Startup Check", "     Processor: ", "[I]PID: %d" % OS.get_process_id(), "[I]Version: ",
            "][E]Failed loading resource: res://Scenes/99.tscn.", "][E][PlayerSession]Could not load 99"]:
        if text.count(entry) != 1:
            fail("The game log does not contain one entry of " + entry)
            return false
    return true

func check_mobile_suspend() -> bool:
    # A suspended mobile process may end without a quit notification.
    var file := storage.get_current_dir().path_join("settings.json")
    for event in [NOTIFICATION_APPLICATION_FOCUS_OUT, NOTIFICATION_APPLICATION_PAUSED]:
        if FileAccess.file_exists(file) and DirAccess.remove_absolute(file) != OK:
            fail("Could not clear the saved settings of the isolated profile")
            return false
        root.propagate_notification(event)
        if not FileAccess.file_exists(file):
            fail("The mobile player did not save when it lost the foreground " + str(event))
            return false
    root.propagate_notification(NOTIFICATION_APPLICATION_RESUMED)
    root.propagate_notification(NOTIFICATION_APPLICATION_FOCUS_IN)
    return true

func check_frame_pacing() -> void:
    if Engine.max_fps != 0:
        fail("Desktop VSync must replace the frame limit as in Unity " + str(Engine.max_fps))
        return
    var driver := RenderingServer.get_current_rendering_driver_name()
    var vsync := DisplayServer.window_get_vsync_mode()
    if vsync != DisplayServer.VSYNC_ENABLED:
        fail("VSync did not start enabled in the test profile")
        return
    for iteration in range(3):
        await process_frame
    print("GODOT_PACING_ON ", driver)
    DisplayServer.window_set_vsync_mode(DisplayServer.VSYNC_DISABLED)
    for iteration in range(6):
        await process_frame
    if DisplayServer.window_get_vsync_mode() != DisplayServer.VSYNC_DISABLED:
        fail("The desktop driver did not disable VSync")
        return
    print("GODOT_PACING_OFF ", driver)
    DisplayServer.window_set_vsync_mode(vsync)
    for iteration in range(6):
        await process_frame
    print("GODOT_PACING_PASSED ", driver)
    finish()

func check_runtime_info() -> void:
    var label: Label = root.get_node("PlayerSession/Canvas_Background/Sub_Display/RuntimeInfoDisplayer")
    if OS.get_cmdline_user_args().has("--hide-runtime"):
        if label.visible:
            fail("Rendering.DisplayRuntimeInfo did not disable the original overlay")
            return
        print("GODOT_RUNTIME_INFO_VALIDATION_PASSED hidden")
        finish()
        return
    var end := Time.get_ticks_msec() + 14000
    while Time.get_ticks_msec() < end:
        var lines := label.text.split("\n")
        var sampled := lines.size() == 2 and not lines[0].contains("--.--")
        var complete := sampled and not lines[1].contains("measuring")
        if complete:
            if not label.is_visible_in_tree() or not lines[0].begins_with("FPS ") or lines[0].contains("<mspace"):
                fail("The source FPS label was hidden or displayed TMP markup")
                return
            if not lines[0].contains("1% ") or not lines[0].contains("Ver. "):
                fail("The frame counters or version label are missing")
                return
            if DisplayServer.get_name() == "headless":
                if not lines[1].contains("unavailable"):
                    fail("The headless driver should not publish GPU timings")
                    return
            elif not lines[1].contains("CPU ") or not lines[1].contains("GPU ") or not lines[1].contains("start->present n/a") or not lines[1].contains("pacing "):
                fail("The desktop viewport did not report the available timing measurements")
                return
            print("GODOT_RUNTIME_INFO_VALIDATION_PASSED ", lines[0], " / ", lines[1])
            finish()
            return
        await process_frame
    fail("The frame diagnostic window did not complete. " + label.text)

func verify_target(percent: int) -> bool:
    RenderingServer.force_draw(false)
    var expected := Vector2i(Vector2(root.size) * (percent / 100.0))
    var buffer := root.get_texture().get_image()
    if not buffer or buffer.get_size() != expected:
        var actual := buffer.get_size() if buffer else Vector2i.ZERO
        fail("Unexpected physical render target " + str([percent, root.size, expected, actual]))
        return false
    print("[Validation] Render scale ", percent, " window ", root.size, " target ", buffer.get_size())
    return true

func check_layout(percent: int) -> void:
    # ScreenPosCanvasLayoutTests.Calculate_MainScale_ScalesReferenceResolution
    # uses this exact combination of main scale, main offset and sub offsets.
    var canvas: Control = current_scene.get_node("CanvasTemplate")
    var main: Control = canvas.get_node("Main_Display")
    var sub: Control = canvas.get_node("Sub_Display")
    var cover: Control = canvas.get_node("Sub_Cover")
    var bottom: Control = canvas.get_node("Sub_Cover_Bottom")
    var background: Control = root.get_node("PlayerSession/Canvas_Background/Main_Display")
    var factor := 1.0
    if percent != 100:
        root.size = Vector2i(433, 769)
        await process_frame
        await process_frame
        if not await verify_target(percent):
            return
        root.size = Vector2i(432, 768)
        await process_frame
        await process_frame
        if not await verify_target(percent):
            return
        factor = 432.0 / 1080.0 * percent / 100.0
    if not canvas.size.is_equal_approx(Vector2(2160, 3840)) or not canvas.scale.is_equal_approx(Vector2(0.5, 0.5) * factor):
        fail("The Unity half-scale reference resolution was lost " + str([canvas.size, canvas.scale]))
        return
    if not main.get_global_rect().get_center().is_equal_approx(Vector2(540, 1035) * factor):
        fail("Wrong bottom-center origin " + str(main.get_global_rect()))
        return
    if not sub.get_global_rect().is_equal_approx(Rect2(0 * factor, 267.5 * factor, 1080 * factor, 450 * factor)):
        fail("Wrong transformed secondary display " + str(sub.get_global_rect()))
        return
    if not cover.get_global_rect().is_equal_approx(Rect2(270 * factor, 717.5 * factor, 540 * factor, 47.5 * factor)):
        fail("Wrong gap cover " + str(cover.get_global_rect()))
        return
    if not bottom.get_global_rect().is_equal_approx(Rect2(270 * factor, 1305 * factor, 540 * factor, 615 * factor)):
        fail("Wrong bottom cover " + str(bottom.get_global_rect()))
        return
    root.size = Vector2i(360, 780)
    await process_frame
    await process_frame
    if percent != 100:
        if not await verify_target(percent):
            return
        factor = 360.0 / 1080.0 * percent / 100.0
    var expected := Rect2(270 * factor, 1080 * factor, 540 * factor, 540 * factor)
    if not main.get_global_rect().is_equal_approx(expected) or not background.get_global_rect().is_equal_approx(expected):
        fail("Resize separated the two canvas layers " + str([main.get_global_rect(), background.get_global_rect()]))
        return
    await key_stroke(KEY_ENTER)
    await scene_named("Game")
    var track: AudioStreamPlayer = current_scene.get_node("NoteAudioManager")
    while not track.playing:
        await process_frame
    var pool: Node2D = current_scene.get_node("Notes")
    main = current_scene.get_node(MAIN.trim_suffix("/"))
    if not is_equal_approx(main.rotation_degrees, 90) or not pool.position.is_equal_approx(expected.get_center()):
        fail("The rotated UI and note layers drifted apart " + str([main.rotation_degrees, pool.position]))
        return
    if not pool.scale.is_equal_approx(Vector2(0.5, 0.5) * factor):
        fail("The note pool did not follow the camera zoom")
        return
    # MAJTITLE Easy starts with A4. The original 90-degree rotation moves it to A6.
    await at_beat(track, 8)
    var point := expected.get_center() + Vector2.UP.rotated(5.5 * PI / 4) * 205.0 * factor
    contact(point, true)
    await process_frame
    await process_frame
    contact(point, false)
    await at_beat(track, 9)
    if live_counts() != Vector2i(1, 0):
        fail("Touch failed on rotated A6 " + str(live_counts()))
        return
    if await cancel_round(track):
        print("GODOT_LAYOUT_VALIDATION_PASSED Unity covers, resize, 90 degrees, A6")
        finish()

func verify_recording(takes := 1) -> bool:
    if DisplayServer.has_additional_outputs():
        fail("The capture output survived the completed take")
        return false
    var output := storage.get_current_dir().path_join("RecordOutputs")
    var files := DirAccess.get_files_at(output)
    var complete := Array(files).all(func(file): return file.begins_with("MAJTITLE_") and file.ends_with(".mp4"))
    if files.size() != takes or not complete:
        fail("Expected a finalized MP4 for every take and no video-only fallback " + str(files))
        return false
    var path := output.path_join(files[0])
    var recording := FileAccess.open(path, FileAccess.READ)
    if not recording or recording.get_length() <= 0:
        fail("The gameplay recording was empty")
        return false
    var count := recording.get_length()
    recording.close()
    var target := OS.get_environment("MAJDATA_TEST_RECORDING")
    if not target.is_empty():
        if FileAccess.file_exists(target) or DirAccess.copy_absolute(path, target) != OK:
            fail("Cannot retain the recording for external verification")
            return false
    print("GODOT_RECORDING_VALIDATION_PASSED ", count, " bytes")
    return true

func watch_messages() -> Array[String]:
    # Collect the texts shown on the closed canvas.
    var messages: Array[String] = []
    var label := loading_label()
    process_frame.connect(func():
        if not label.text.is_empty() and (messages.is_empty() or messages[-1] != label.text):
            messages.append(label.text))
    return messages

func check_exit_messages(messages: Array[String]) -> bool:
    print("[Validation] Messages of the closing round ", messages)
    if not messages.any(func(text): return is_localized(text, "MAJTEXT_WAITING_FOR_RECORDER", "...")):
        fail("The round closed without waiting for the recorder " + str(messages))
        return false
    if messages.any(func(text): return is_localized(text, "MAJTEXT_SAVING_RECORDING")):
        fail("The recording was still being saved during the scene switch " + str(messages))
        return false
    return true

func check_recording() -> void:
    if DisplayServer.has_additional_outputs():
        fail("Unexpected additional output before the recording")
        return
    await key_stroke(KEY_ENTER)
    await scene_named("Game")
    var track: AudioStreamPlayer = current_scene.get_node("NoteAudioManager")
    while not track.playing:
        if not current_scene or current_scene.name != "Game":
            fail("Could not start capture")
            return
        await process_frame
    var indicator: TextureRect = current_scene.get_node(SUB + "Static/Indicators/RecorderStateDisplayer")
    if not indicator.is_visible_in_tree() or indicator.texture != indicator.get_meta("recording"):
        fail("The converted recorder status is inactive during capture")
        return
    if not obs and not DisplayServer.has_additional_outputs():
        fail("Godot may skip frame capture when this window is obscured")
        return
    if OS.get_cmdline_user_args().has("--minimize"):
        root.mode = Window.MODE_MINIMIZED
        # The system animates the window away, which takes longer on a busy machine.
        var deadline := Time.get_ticks_msec() + 5000
        while DisplayServer.window_can_draw() and Time.get_ticks_msec() < deadline:
            await process_frame
        print("[Validation] Minimized capture mode ", root.mode, " visible ", DisplayServer.window_can_draw())
        if DisplayServer.window_can_draw():
            fail("The display did not hide the recording window")
            return
    await at_beat(track, 8)
    await key_stroke(KEY_C)
    await at_beat(track, 10)
    if live_counts().x < 1:
        fail("Judgment failed while recording")
        return
    # OBS confirms a stop by an event, so only the built-in recorder keeps the source waiting for its file.
    var messages := watch_messages()
    var takes := 1
    if not obs and not OS.get_cmdline_user_args().has("--minimize"):
        var attempt := current_scene.get_instance_id()
        await chord([3, 4, 5, 6], 0.61)
        while current_scene and current_scene.get_instance_id() == attempt:
            await process_frame
        await scene_named("Game")
        if not check_exit_messages(messages):
            return
        takes += 1
        track = current_scene.get_node("NoteAudioManager")
        while not track.playing:
            await process_frame
        await at_beat(track, 8)
    messages.clear()
    if not await cancel_round(track):
        return
    if not obs and not check_exit_messages(messages):
        return
    if obs:
        var source := storage.get_current_dir().path_join("isolated-obs-take.mp4")
        while FileAccess.file_exists(source):
            await process_frame
        while obs.is_running():
            await process_frame
        var files := DirAccess.get_files_at(storage.get_current_dir().path_join("RecordOutputs"))
        if files.size() != 1 or not files[0].begins_with("MAJTITLE_") or not files[0].ends_with(".mp4"):
            fail("The original OBS output transfer failed")
            return
    elif not verify_recording(takes):
        return
    finish(0)

func check_touch_groups() -> void:
    # DYDY之歌 Expert, 10.5 s. B1 and B2 share a head group with the adjacent E2 hold.
    # Two earlier slides time out in this window, so use the untouched run as a control.
    var control := Vector2i.ZERO
    for fingers in [0, 1, 2]:
        await key_stroke(KEY_ENTER)
        await scene_named("Game")
        var player: AudioStreamPlayer = current_scene.get_node("NoteAudioManager")
        while not player.playing:
            await process_frame
        var display: Control = current_scene.get_node(MAIN.trim_suffix("/"))
        var center := display.get_global_rect().get_center()
        while audio_time(player) < 10.2:
            await process_frame
        var before := live_counts()
        while audio_time(player) < 10.5:
            await process_frame
        for pressed in [true, false]:
            for i in range(fingers):
                var point := center + Vector2.UP.rotated((i + 0.5) * PI / 4) * 220
                contact(point, pressed, i)
            await process_frame
            await process_frame
        while audio_time(player) < 11.15:
            await process_frame
        var delta := live_counts() - before
        if fingers == 0:
            control = delta
        var expected_hits := 3 if fingers == 2 else int(fingers)
        print("[Validation] ", fingers, " contacts, ", delta.x, " hits, ", delta.y, " misses")
        if delta.x != expected_hits or delta.y != control.y - expected_hits:
            fail("Unexpected shared touch judgment")
            return
        if not await cancel_round(player):
            return
    print("TOUCH_GROUP_VALIDATION_PASSED")
    finish(0)

func check_movie() -> void:
    await key_stroke(KEY_ENTER)
    await scene_named("Game")
    var player: AudioStreamPlayer = current_scene.get_node("NoteAudioManager")
    var movie: TextureRect = current_scene.get_node(MAIN + "Background/VideoRenderer")
    var cover: TextureRect = current_scene.get_node(MAIN + "Background/Cover")
    while not player.playing:
        await process_frame
    while not movie.texture and audio_time(player) < 5.0:
        await process_frame
    if not movie.visible or not movie.texture or cover.visible or not movie.flip_v:
        fail("The converted movie surface did not replace the jacket")
        return
    var first := movie.texture.get_image()
    var data := first.get_data()
    var initial_time := float(current_scene.VideoPosition)
    var target := audio_time(player) + 2.5
    # Trigger a real transport seek and require the decoder to replace the previous frame.
    player.seek(target)
    while audio_time(player) < target + 1.5:
        await process_frame
    var after := movie.texture.get_image().get_data()
    var video_time := float(current_scene.VideoPosition)
    if video_time <= initial_time or abs(video_time - audio_time(player)) > 0.2:
        fail("Movie timestamps did not follow the audio seek")
        return
    # Dummy rendering keeps the initial ImageTexture data on readback.
    if DisplayServer.get_name() != "headless" and (data == after or after.count(0) == after.size()):
        fail("No new video frame was presented after seeking")
        return
    print("[Validation] MajFFmpeg frame ", first.get_size(), " seek ", target, " presented ", video_time)
    if not await cancel_round(player):
        return
    print("VIDEO_VALIDATION_PASSED")
    finish(0)

func open_search() -> LineEdit:
    await key_stroke(KEY_E)
    await scene_named("SortFind")
    var field: LineEdit = current_scene.get_node(MAIN + "Search input/Text Area/Text (Legacy)")
    check_field_frame(field)
    return field

# TMP draws no frame around the active field.
func check_field_frame(field: LineEdit) -> bool:
    if field.get_theme_stylebox("focus") is StyleBoxEmpty:
        return true
    fail("The active field has a frame which the source does not draw")
    return false

func type_keyword(field: LineEdit, value: String) -> void:
    field.select_all()
    if value.is_empty():
        await key_stroke(KEY_BACKSPACE)
        return
    for c in value:
        var input := InputEventKey.new()
        input.keycode = c.to_upper().unicode_at(0) as Key
        input.physical_keycode = input.keycode
        input.unicode = c.unicode_at(0)
        input.pressed = true
        dispatch(input)
        await process_frame
        input.pressed = false
        dispatch(input)
        await process_frame

# The highest canvas order used below a node.
func top_order(node: Node, parent := 0) -> int:
    var order := parent
    if node is CanvasItem:
        order = node.z_index + (parent if node.z_as_relative else 0)
    var result := order
    for child in node.get_children():
        result = maxi(result, top_order(child, order))
    return result

func check_edges() -> void:
    # GlobalCanvas is a DontDestroyOnLoad canvas on the GlobalMask layer. SceneSwitcher only hides
    # its transition graphics, so the circular mask, bottom cover and edge bars always remain.
    var canvas: Control = root.get_node("PlayerSession/GlobalCanvas")
    var status: Label = canvas.get_node("Main_Display/Text (TMP)")
    var spinner: Control = canvas.get_node("Main_Display/Image/LoadingPrefab")
    var overlay: Control = canvas.get_node("Sub_Display/OverlayBG")
    var bars: Control = canvas.get_node("EdgeCanvas")
    while status.visible:
        await process_frame
    if not is_zero_approx(spinner.modulate.a) or not is_zero_approx(overlay.modulate.a):
        fail("The transition graphics survived the reveal")
        return
    for path in ["Main_Display/Mask", "Sub_Cover_Bottom", "EdgeCanvas/UpCanvas", "EdgeCanvas/LeftCanvas", "EdgeCanvas/RightCanvas"]:
        if not canvas.get_node(path).is_visible_in_tree():
            fail("The reveal also hid " + path)
            return
    if bars.get_node("DownCanvas").visible:
        fail("The inactive source bar was shown")
        return
    var scene_order := top_order(current_scene)
    if canvas.z_index <= scene_order or overlay.z_index <= canvas.z_index or status.z_index <= canvas.z_index:
        fail("Wrong global canvas order " + str([scene_order, canvas.z_index, overlay.z_index, status.z_index]))
        return
    for window_size in [Vector2i(1280, 720), Vector2i(360, 960), Vector2i(540, 960)]:
        root.size = window_size
        for i in range(4):
            await process_frame
        var view := root.get_visible_rect().size
        var unit := minf(view.x / 1080, view.y / 1920)
        var display: Rect2 = current_scene.get_node(MAIN.trim_suffix("/")).get_global_rect()
        var mask: Rect2 = canvas.get_node("Main_Display/Mask").get_global_rect()
        var left: Rect2 = bars.get_node("LeftCanvas").get_global_rect()
        var right: Rect2 = bars.get_node("RightCanvas").get_global_rect()
        var up: Rect2 = bars.get_node("UpCanvas").get_global_rect()
        # Bars of ten million units leave about one pixel of single precision.
        var edges := [absf(left.end.x - (view.x / 2 - 540 * unit)), absf(right.position.x - (view.x / 2 + 540 * unit)),
                absf(up.end.y - (view.y / 2 - 960 * unit))]
        if edges.max() > 1.0 or not mask.is_equal_approx(display):
            fail("Wrong mask geometry " + str([window_size, view, edges, mask, display]))
            return
        if DisplayServer.get_name() == "headless":
            continue
        var image := await capture_canvas()
        var density := Vector2(image.get_size()) / view
        var probes := [display.position + Vector2.ONE * 8 * unit, display.end - Vector2.ONE * 8 * unit]
        if left.end.x > 8:
            probes.append_array([Vector2(left.end.x / 2, view.y / 2), Vector2(left.end.x - 4, view.y - 8), Vector2(right.position.x + 4, 8)])
        if up.end.y > 8:
            probes.append(Vector2(view.x / 2, up.end.y - 4))
        for probe in probes:
            var tint := image.get_pixelv(Vector2i(probe * density))
            if maxf(tint.r, maxf(tint.g, tint.b)) > 0.01:
                fail("The scene shows through the global mask " + str([window_size, probe, tint]))
                return
        var lit := 0
        for i in range(64):
            var probe := display.get_center() + Vector2.from_angle(i * TAU / 64) * display.size.x * 0.3
            var tint := image.get_pixelv(Vector2i(probe * density))
            lit += int(maxf(tint.r, maxf(tint.g, tint.b)) > 0.05)
        if lit < 16:
            fail("The global mask covered the main display " + str([window_size, lit]))
            return
        var folder := OS.get_environment("MAJDATA_TEST_CAPTURE")
        if not folder.is_empty():
            image.save_png(folder.path_join("edges-%dx%d.png" % [window_size.x, window_size.y]))
    print("GODOT_EDGE_VALIDATION_PASSED masks, order, wide and tall windows")
    finish()

# SceneSwitcher boots fully open, and GameManager closes the curtain before it starts loading.
func check_boot() -> bool:
    while not current_scene or current_scene.name != "Init":
        await process_frame
    var canvas: Control = current_scene.get_node("GlobalCanvas")
    var shader: ShaderMaterial = canvas.get_node("Main_Display/Image/Image").material
    var message: Label = canvas.get_node("Main_Display/Text (TMP)")
    var overlay: TextureRect = canvas.get_node("Sub_Display/OverlayBG")
    var covered := func(): return float(shader.get_shader_parameter("_MajSceneTransitionProgress"))
    if not is_zero_approx(covered.call()) or message.visible or not is_zero_approx(overlay.modulate.a):
        fail("The player booted behind a closed curtain")
        return false
    # The eased mask rounds to one a few milliseconds before the delayed overlay does.
    while current_scene and current_scene.name == "Init" and (covered.call() < 1.0 or overlay.modulate.a < 1.0):
        await process_frame
    if not current_scene or current_scene.name != "Init" or not message.visible or overlay.modulate.a < 1.0:
        fail("Init was left before its curtain had closed")
        return false
    return true

func check_transition() -> void:
    var overlay: Control = root.get_node("PlayerSession/GlobalCanvas")
    var sprite: TextureRect = overlay.get_node("Main_Display/Image/Image")
    var spinner: TextureRect = overlay.get_node("Main_Display/Image/LoadingPrefab")
    var text: Label = overlay.get_node("Main_Display/Text (TMP)")
    var shader: ShaderMaterial = sprite.material
    if not shader or not is_plain(sprite, Color.WHITE) or sprite.texture.get_image().get_pixel(0, 0) != Color.BLACK:
        fail("Expected the original curtain with a plain black surface")
        return
    while text.visible:
        await process_frame
    if not overlay.visible or not is_zero_approx(float(shader.get_shader_parameter("_MajSceneTransitionProgress"))):
        fail("The opening motion did not release the initial loading canvas")
        return
    # Exercise the translated shader independently of the player's empty splash.
    # Duplicate the serialized quad and use an opaque source sprite as an alpha probe.
    var surface := SubViewport.new()
    surface.size = Vector2i(sprite.size)
    surface.transparent_bg = true
    surface.render_target_update_mode = SubViewport.UPDATE_ALWAYS
    root.add_child(surface)
    var probe := sprite.duplicate() as TextureRect
    var material := shader.duplicate() as ShaderMaterial
    probe.material = material
    probe.texture = load("res://Assets/Sprites/Game/UIs/color.png")
    probe.scale = Vector2.ONE
    surface.add_child(probe)
    probe.show()
    for amount in [0.0, 0.5, 1.0]:
        material.set_shader_parameter("_MajSceneTransitionProgress", amount)
        material.set_shader_parameter("_MajSceneTriangleClosing", 1.0)
        await process_frame
        RenderingServer.force_draw(false)
        var image := surface.get_texture().get_image()
        var center := image.get_pixelv(surface.size / 2).a
        var edge := image.get_pixelv(Vector2i(surface.size.x / 10, surface.size.y / 2)).a
        var corner := image.get_pixel(1, 1).a
        if corner > 0.01 or (center > 0.95) != (amount == 1.0) or (edge > 0.95) != (amount >= 0.5):
            fail("Incorrect triangle mask %s at center, edge, corner %s" % [amount, [center, edge, corner]])
            return
    surface.queue_free()
    await title_scanned()
    await key_stroke(KEY_C)
    var partial_close := false
    var rotated := false
    var previous := spinner.rotation
    while current_scene and current_scene.name == "Title":
        var coverage := float(shader.get_shader_parameter("_MajSceneTransitionProgress"))
        if coverage > 0.1 and coverage < 0.95:
            partial_close = true
            rotated = rotated or not is_equal_approx(previous, spinner.rotation)
            if absf(spinner.modulate.a - smoothstep(0.0, 1.0, coverage)) > 0.001 or text.modulate.a > 0.01:
                fail("Incorrect decoration or loading text timing")
                return
        await process_frame
    await scene_named("List")
    if not partial_close or not rotated or not text.visible:
        fail("The closing mask skipped its animation")
        return
    # Leave for the settings while the prior reveal is still active.
    while text.visible and float(shader.get_shader_parameter("_MajSceneTransitionProgress")) > 0.9:
        await process_frame
    if not text.visible:
        fail("The list was revealed without an animation")
        return
    await key_stroke(KEY_A)
    await scene_named("Setting")
    while text.visible:
        await process_frame
    if text.visible or float(shader.get_shader_parameter("_MajSceneTransitionProgress")) > 0.0001:
        fail("Interrupted transition left a closed canvas")
        return
    print("GODOT_TRANSITION_VALIDATION_PASSED triangle mask, spinner, close, reverse and reveal")
    finish()

func check_title_motion() -> bool:
    var logo: TextureRect = current_scene.get_node(MAIN + "MajdataPlay")
    var ribbon: TextureRect = current_scene.get_node(MAIN + "Ribbon")
    var panel: Control = current_scene.get_node(MAIN + "Title echo bg")
    var echo: Label = panel.get_node("Echo")
    var spinner: TextureRect = panel.get_node("LoadingPrefab")
    var initial := logo.position.x
    var width := panel.size.x
    var origin := panel.position.x
    var mask := ribbon.material as ShaderMaterial
    if not mask or logo.self_modulate.a >= 1 or echo.modulate.a != 0 or spinner.modulate.a != 0:
        fail("The source title sequence was not initialized")
        return false
    var saw_ribbon := false
    var saw_echo := false
    var start := Time.get_ticks_msec()
    while Time.get_ticks_msec() - start < 2700:
        var amount := float(mask.get_shader_parameter("amount"))
        saw_ribbon = saw_ribbon or (amount > 0 and amount < 1)
        saw_echo = saw_echo or (echo.modulate.a > 0 and echo.modulate.a < 1)
        await process_frame
    if not saw_ribbon or not saw_echo or not is_equal_approx(logo.self_modulate.a, 1.0) or logo.position.x >= initial:
        fail("A title animation was skipped or failed to reach its target")
        return false
    if abs(panel.position.x - origin) > 0.02 or abs(panel.size.x - width) > 0.02:
        fail("The status animation changed the authored layout")
        return false
    if spinner.modulate.a < 0.99 or spinner.rotation == 0:
        fail("The loading indicator did not start after the title reveal")
        return false
    print("[Validation] Title logo, ribbon, echo, background and loading spinner")
    return true

func check_button_motion() -> void:
    var button: Control = current_scene.get_node(MAIN + "Buttons/Button3")
    var indicators: Control = current_scene.get_node(MAIN + "CoverList/Inicators")
    var random: TextureRect = indicators.get_node("Random")
    var favorite: Control = current_scene.get_node(MAIN + "CoverList/CenterCoverDisplayer/Favorite")
    var ring: TextureRect = favorite.get_node("ButtonHoldCircle")
    var icon: TextureRect = favorite.get_node("icon")
    var mask := ring.material as ShaderMaterial
    if not mask or not random.is_visible_in_tree() or not random.material or indicators.get_node("List filtered").visible:
        fail("Missing authored indicators or radial masks")
        return
    var duration := float(button.get_meta("animationDuration"))
    var splash: TextureRect = root.get_node("PlayerSession/GlobalCanvas/Main_Display/Image/Image")
    var span := float(splash.material.get_shader_parameter("_MajSceneTriangleFadeSpan"))
    var covered := 0
    while float(splash.material.get_shader_parameter("_MajSceneTransitionProgress")) > span:
        covered += 1
        if button.modulate.a != 0:
            fail("The button faded in behind the loading canvas")
            return
        await process_frame
    if covered == 0:
        fail("The list was revealed before its buttons could be observed")
        return
    await create_timer(2 * duration).timeout
    if button.modulate.a < 0.99:
        fail("The button did not fade in after the ring was revealed")
        return
    var released := float(button.get_meta("releasedScale"))
    if abs(button.scale.x - released) > 0.001 or float(mask.get_shader_parameter("amount")) != 0:
        fail("Buttons did not reveal at their released scale")
        return
    var minimum := button.scale.x
    send_key(KEY_RIGHT, true)
    for _frame in range(2):
        await process_frame
    send_key(KEY_RIGHT, false)
    var until := Time.get_ticks_msec() + int(2600 * duration)
    while Time.get_ticks_msec() < until:
        minimum = minf(minimum, button.scale.x)
        await process_frame
    if abs(minimum - float(button.get_meta("pressedScale"))) > 0.025 or abs(button.scale.x - released) > 0.001:
        fail("The source press and release were not observed exactly once")
        return
    send_key(KEY_F, true)
    var hold_time := float(favorite.get_meta("holdTriggerTime"))
    await create_timer(hold_time * 0.55).timeout
    var middle := float(mask.get_shader_parameter("amount"))
    if middle <= 0.05 or middle >= 1 or icon.texture != icon.get_meta("add_icon"):
        fail("The hold indicator did not precede the favorite action")
        return
    await create_timer(hold_time * 0.86).timeout
    send_key(KEY_F, false)
    if icon.texture != icon.get_meta("remove_icon") or float(mask.get_shader_parameter("amount")) < 0.99:
        fail("The full hold did not toggle the original favorite")
        return
    await create_timer(0.25).timeout
    if ring.self_modulate.a > 0.01 or abs(favorite.scale.x - released) > 0.001:
        fail("Completed favorite feedback was not released")
        return
    var field := await open_search()
    await type_keyword(field, "majtitle")
    await key_stroke(KEY_ENTER)
    await scene_named("List")
    var filter_panel: Control = current_scene.get_node(MAIN + "CoverList/Inicators/List filtered")
    var filter_label: RichTextLabel = filter_panel.get_node("Text (TMP)")
    if not filter_panel.is_visible_in_tree() or not filter_label.get_parsed_text().ends_with("majtitle"):
        fail("The converted search indicator did not show the confirmed keyword")
        return
    print("GODOT_BUTTON_MOTION_PASSED ", minimum, " ", middle)
    finish()

func check_search() -> void:
    var count_path := MAIN + "CoverList/Progress"
    var title_path := MAIN + "CoverList/CenterCoverDisplayer/ChartMetadataDisplayer/Title"
    var total := current_scene.get_node(count_path).text.get_slice("/", 1) as String
    var field := await open_search()
    var slot: Label = current_scene.get_node(MAIN + "Text (TMP) (3)")
    var original := slot.text
    var labels: Array[String] = [original]
    for i in range(5):
        await key_stroke(KEY_UP)
        if slot.text.is_empty() or labels.has(slot.text):
            fail("Sort choice did not reach all six localized modes")
            return
        labels.append(slot.text)
    await key_stroke(KEY_UP)
    if slot.text != original:
        fail("Forward selection did not wrap to Default")
        return
    await key_stroke(KEY_DOWN)
    if slot.text != labels[-1]:
        fail("Reverse selection did not wrap to the last slot")
        return
    await key_stroke(KEY_UP)
    await key_stroke(KEY_UP)
    if slot.text == original:
        fail("Did not advance the sort order")
        return
    var changed := slot.text
    await type_keyword(field, "majtitle")
    if field.text != "majtitle":
        fail("Keyboard input was not routed to LineEdit")
        return
    await key_stroke(KEY_ENTER)
    await scene_named("List")
    if current_scene.get_node(title_path).text != "MAJTITLE" or current_scene.get_node(count_path).text != "1/1":
        fail("SongCollection did not filter by keyword")
        return
    if not is_formatted(current_scene.get_node(count_path)):
        fail("The source size tag of the song count was not rendered")
        return
    field = await open_search()
    if field.text != "majtitle" or current_scene.get_node(MAIN + "Text (TMP) (3)").text != changed:
        fail("Did not restore the last confirmed keyword and order")
        return
    await type_keyword(field, "absent")
    await key_stroke(KEY_DOWN)
    await key_stroke(KEY_ESCAPE)
    await scene_named("List")
    if current_scene.get_node(count_path).text != "1/1":
        fail("Cancelling search committed the pending edits")
        return
    field = await open_search()
    await type_keyword(field, "missingmajtitletest")
    await key_stroke(KEY_ENTER)
    await scene_named("List")
    if current_scene.get_node(count_path).text != "Ciallo～(∠・ω< )⌒★":
        fail("No empty selection indicator")
        return
    if current_scene.get_node(MAIN + "CoverList/CenterCoverDisplayer").visible or not current_scene.get_node(MAIN + "CoverList/WhenCollectionIsEmpty").visible:
        fail("The empty collection kept the panels of the previous song")
        return
    field = await open_search()
    await type_keyword(field, "")
    await key_stroke(KEY_DOWN)
    await key_stroke(KEY_ENTER)
    await scene_named("List")
    if current_scene.get_node(count_path).text.get_slice("/", 1) != total:
        fail("Clearing the search did not restore the library")
        return
    var selected: String = current_scene.get_node(title_path).text
    send_key(KEY_F3, true)
    await scene_named("Empty")
    send_key(KEY_F3, false)
    await scene_named("List")
    if current_scene.get_node(title_path).text != selected:
        fail("Refreshing the library lost the selection")
        return
    print("SEARCH_VALIDATION_PASSED ", selected, " / ", total)
    finish(0)

# Tells whether TextMeshPro markup is drawn by the formatted renderer while the label holds the plain text.
func is_formatted(label: Label) -> bool:
    for child in label.get_children(true):
        if child is Control and child.visible and child.size.is_equal_approx(label.size):
            return label.visible_characters == 0 and not label.text.is_empty() and not label.text.contains("<")
    return false

func selected_tab(parent: Control) -> Control:
    for item in parent.get_children():
        if item.visible and item.has_meta("selectedWidth") and is_equal_approx(item.size.x, item.get_meta("selectedWidth")):
            return item
    return null

func selected_collection() -> String:
    var tab := selected_tab(current_scene.get_node(MAIN + "CollectionList/Collections"))
    return tab.get_node("TitleViewport/Name").text if tab else ""

func selected_option(field: String) -> Label:
    var pool: Control = current_scene.get_node(MAIN + "MenuList/Menus/Menu/Options")
    for item in pool.get_children():
        if item.visible and is_equal_approx(item.scale.x, 1.0):
            return item.get_node(field)
    return null

func selected_setting() -> String:
    var tab := selected_tab(current_scene.get_node(MAIN + "MenuList/TitleDisplayers"))
    return tab.get_node("TitleViewport/Title").text if tab else ""

func hold(code: Key, seconds: float) -> void:
    send_key(code, true)
    await create_timer(seconds).timeout
    send_key(code, false)
    await process_frame
    await process_frame

func chord(lanes: Array, duration: float) -> void:
    for lane in lanes:
        send_key(KEYS[lane - 1], true)
    await create_timer(duration).timeout
    for lane in lanes:
        send_key(KEYS[lane - 1], false)
    await process_frame
    await process_frame

func time_display_seconds(label: String) -> float:
    var fields := label.trim_prefix("-").split(":")
    if fields.size() != 3 or fields[1].length() != 2 or fields[2].length() != 3:
        return INF
    var seconds := float(fields[0]) * 60.0 + float(fields[1]) + float(fields[2]) * 0.001
    return -seconds if label.begins_with("-") else seconds

func check_timebar(section: Control, clock: float, length: float) -> bool:
    var current := time_display_seconds(section.get_node("TimeText").text)
    var remaining := time_display_seconds(section.get_node("RTimeText").text)
    var fill: Control = section.get_node("Progress/Fill Area/Fill")
    if absf(current - clock) > 0.0011 or absf(remaining - (length - clock)) > 0.0011:
        fail("Chart time labels do not match the active clock " + str([current, remaining, clock, length]))
        return false
    if absf(fill.anchor_right - clampf(clock / length, 0.0, 1.0)) > 0.0001:
        fail("The source slider did not follow the active clock")
        return false
    return true

func check_game_diagnostics() -> bool:
    var status: Label = current_scene.get_node("CanvasTemplate/Sub_Cover/ErrText")
    if not status.is_visible_in_tree():
        fail("The source playback diagnostics label is hidden")
        return false
    var lines := status.text.split("\n")
    var keys := ["Audio ", "Video ", "Lat ", "Rate "]
    if lines.size() != keys.size() or not lines[3].ends_with("ppm"):
        fail("Missing source audio, video, latency or playback rate")
        return false
    for i in range(lines.size()):
        var value := lines[i].trim_prefix(keys[i]).trim_suffix("ppm").replace(",", ".")
        if not lines[i].begins_with(keys[i]) or not value.is_valid_float() or not is_finite(value.to_float()):
            fail("Invalid playback diagnostic " + lines[i])
            return false
    return true

func loading_label() -> Label:
    return root.get_node("PlayerSession/GlobalCanvas/Main_Display/Text (TMP)")

func is_localized(text: String, key: String, suffix := "") -> bool:
    # The interface follows the language of the host system.
    for code in ["zh-CN", "zh-TW", "en-US", "ja-JP"]:
        var file := ProjectSettings.globalize_path("res://../Assets/Resources/Langs/" + code + ".json")
        var language: Dictionary = JSON.parse_string(FileAccess.get_file_as_string(file))
        if text.begins_with(language.Translations[key] + suffix):
            return true
    return false

func start_manual() -> bool:
    var status := loading_label()
    while not status.text.ends_with("...") or not is_localized(status.text, "MAJTEXT_GAME_PRESS_4TH_BUTTON_TO_CONTINUE"):
        await process_frame
    var player: AudioStreamPlayer = current_scene.get_node("NoteAudioManager")
    await key_stroke(KEY_D)
    await create_timer(0.15).timeout
    if not status.is_visible_in_tree() or player.stream:
        fail("The manual start prompt accepted a non-A4 button")
        return false
    await key_stroke(KEY_C)
    var section: Control = current_scene.get_node(SUB + "Dynamic/Time")
    var negative := false
    while not player.playing:
        await process_frame
        if player.stream and current_scene.Seconds < -0.1 and section.get_node("TimeText").text.begins_with("-"):
            negative = check_timebar(section, current_scene.Seconds, player.stream.get_length())
            if not negative:
                return false
    if not negative:
        fail("Missing source negative pre-roll display")
        return false
    await create_timer(0.2).timeout
    var metadata := current_scene.get_node(SUB + "Static/ChartInfo")
    var cover := metadata.get_node("EmbeddedSongCoverDisplayer")
    if metadata.get_node("Metadata/Title").text != "MAJTITLE" or metadata.get_node("LoadingPrefab").visible:
        fail("The selected song metadata and jacket did not finish loading")
        return false
    if cover.get_node("LevelCircle").self_modulate != cover.get_node("BG/LevelColor").self_modulate:
        fail("The two source level decorations have inconsistent colors")
        return false
    return check_timebar(section, current_scene.Seconds, player.stream.get_length())

func check_judge_options() -> void:
    await key_stroke(KEY_C)
    await scene_named("Game")
    var track: AudioStreamPlayer = current_scene.get_node("NoteAudioManager")
    while not track.playing:
        await process_frame
    await at_beat(track, 8, 0.018)
    await key_stroke(KEY_C)
    await at_beat(track, 16, -0.070)
    await key_stroke(KEY_D)
    await at_beat(track, 24, 0.092)
    await key_stroke(KEY_E)
    await at_beat(track, 25)
    if live_counts() != Vector2i(3, 0):
        fail("The judgment display options changed the underlying scores")
        return
    if await cancel_round(track):
        print("GODOT_JUDGE_LABEL_INPUT_PASSED")
        finish()

func check_hud(gauge_enabled: bool) -> void:
    await key_stroke(KEY_C)
    await scene_named("Game")
    var track: AudioStreamPlayer = current_scene.get_node("NoteAudioManager")
    while not track.playing:
        await process_frame
    var center: Label = current_scene.get_node(MAIN + "CenterInfoDisplayer")
    var secondary: Label = current_scene.get_node(MAIN + "SecondaryInfoDisplayer")
    var gauge: Control = current_scene.get_node(MAIN + "JudgeTimingGauge")
    var top := current_scene.get_node(MAIN + "TopInfoDisplayer")
    var rate: Label = current_scene.get_node(SUB + "Dynamic/ObjectRate")
    var scales: Control = gauge.get_node("Scales")
    var cursor: Control = gauge.get_node("Cursor")
    if center.visible or gauge.visible != gauge_enabled or secondary.visible == gauge_enabled:
        fail("The HUD did not apply its initial visibility or gauge priority")
        return
    if top.get_node("TopInfo_Judge").visible != gauge_enabled or top.get_node("TopInfo_FastLate").visible == gauge_enabled:
        fail("The top display did not honor its selected mode")
        return
    var zero := cursor.position
    if gauge_enabled:
        for line in scales.get_children():
            if line.visible:
                fail("The gauge started with a stale sample")
                return
    await at_beat(track, 8, 0.085)
    await key_stroke(KEY_C)
    await process_frame
    if not center.visible or center.text != "1" or center.get_node("Header").text != "Combo":
        fail("The source combo display did not advance to 1")
        return
    if not rate.text.ends_with("%") or rate.text.to_float() <= 0:
        fail("The upper display did not update its achievement")
        return
    if gauge_enabled:
        var line: ColorRect = scales.get_child(-1)
        if not line.visible or cursor.position.x <= zero.x:
            fail("The late tap did not move the timing cursor to the right")
            return
        var offset := cursor.position.x - zero.x
        var sample := line.position.x + line.size.x / 2 - scales.size.x / 2
        if absf(offset - sample) > 0.01:
            fail("The gauge's single sample and its average disagree")
            return
        var judge = top.get_node("TopInfo_Judge")
        var count := int(judge.get_node("P").text) + int(judge.get_node("Gr").text) + int(judge.get_node("Gd").text)
        if count != 1:
            fail("The top judgment counters did not reflect the tap")
            return
        await create_timer(2.6).timeout
        if line.self_modulate.a != 0:
            fail("The original 2.5 second gauge fade did not complete")
            return
        print("[Validation] Late gauge displacement ", offset, " on ", scales.get_child_count(), " samples")
    else:
        var timing = top.get_node("TopInfo_FastLate")
        if timing.get_node("L").text != "1" or secondary.get_node("Header").text != "Achievement":
            fail("The timing or secondary display did not use the source values")
            return
    if not await cancel_round(track):
        return
    print("GODOT_HUD_VALIDATION_PASSED gauge=", gauge_enabled)
    finish()

## Creates a checkerboard of single pixels in a color and black.
func checkerboard(side: int, color: Color) -> Image:
    var image := Image.create_empty(side, side, false, Image.FORMAT_RGBA8)
    for y in range(side):
        for x in range(side):
            image.set_pixel(x, y, color if (x + y) % 2 == 0 else Color.BLACK)
    return image

## Tells whether a minified checkerboard became an even gray in a square of a picture.
func is_even(picture: Image, center: Vector2i, radius: int) -> bool:
    var values: Array[float] = []
    for y in range(-radius, radius):
        for x in range(-radius, radius):
            values.append(picture.get_pixelv(center + Vector2i(x, y)).r)
    var mean: float = values.reduce(func(sum, value): return sum + value, 0.0) / values.size()
    var spread := sqrt(values.reduce(func(sum, value): return sum + (value - mean) ** 2, 0.0) / values.size())
    print("[Validation] Checkerboard radius ", radius, " average ", mean, " spread ", spread)
    return absf(mean - 0.5) <= 0.08 and spread <= 0.05

func region_image() -> Image:
    RenderingServer.force_draw(false)
    var display: Control = current_scene.get_node(MAIN.trim_suffix("/"))
    var area := display.get_global_rect()
    var pixels := root.get_texture().get_image()
    var ratio := Vector2(pixels.get_size()) / root.get_visible_rect().size
    return pixels.get_region(Rect2i(area.position * ratio, area.size * ratio))

func check_ring_flash(classic: bool) -> void:
    if DisplayServer.get_name() == "headless":
        fail("A rendering device is required for the ring check")
        return
    await key_stroke(KEY_C)
    await scene_named("Game")
    if Input.mouse_mode != Input.MOUSE_MODE_HIDDEN:
        fail("The pointer stayed visible during gameplay")
        return
    var controller := current_scene.get_node("Outline")
    var alpha: PackedFloat32Array = controller.get_meta("ring_alpha")
    var rate: float = controller.get_meta("ring_rate")
    if alpha.size() != 17 or rate != 60 or alpha[0] != 0 or alpha[-1] != 0 or not is_equal_approx(alpha[8], 0.7):
        fail("The source outline clip was not sampled at its original frame rate")
        return
    var player: AudioStreamPlayer = current_scene.get_node("NoteAudioManager")
    while not player.playing:
        await process_frame
    await at_beat(player, 8, -0.25)
    var before := region_image()
    await at_beat(player, 8, 0.01)
    await key_stroke(KEY_C)
    while live_counts() == Vector2i.ZERO and float(current_scene.Seconds) < 4.05:
        await process_frame
    if live_counts() != Vector2i(1, 0):
        fail("The first ring tap did not reach the original counter")
        return
    await create_timer(0.09).timeout
    var peak := region_image()
    await create_timer((alpha.size() - 1) / rate).timeout
    var after := region_image()
    # The first A4 judgment is below the center. Measure the opposite half of the ring.
    var lit := 0
    var returned := 0
    var samples := 0
    for y in range(0, peak.get_height() / 2, 2):
        for x in range(0, peak.get_width(), 2):
            var uv := Vector2(x, y) / Vector2(peak.get_size()) - Vector2(0.5, 0.5)
            if uv.length() < 0.35 or uv.length() > 0.46:
                continue
            var start := before.get_pixel(x, y)
            var middle := peak.get_pixel(x, y)
            var end := after.get_pixel(x, y)
            if middle.get_luminance() > maxf(start.get_luminance(), end.get_luminance()) + 0.05:
                lit += 1
                if absf(start.get_luminance() - end.get_luminance()) < 0.025:
                    returned += 1
            samples += 1
    print("[Validation] Outline classic=", classic, " lit=", lit, " returned=", returned, " sampled=", samples)
    if samples == 0 or (classic and returned < samples * 0.02) or (not classic and lit > samples * 0.01):
        fail("The classic-only outline did not follow the original animation")
        return
    await skip_track("List")
    if Input.mouse_mode != Input.MOUSE_MODE_VISIBLE:
        fail("The pointer was not restored after gameplay")
        return
    print("GODOT_RING_FLASH_PASSED classic=", classic)
    finish()

func check_draw_order() -> bool:
    # Back to front, following the NoteLayer enum and the world depths of the Unity Game scene.
    var layers := [
        "Effects/NoteEffects/FireworkEffect/Firework", "Effects/NoteEffects/FireworkEffect/Firework/ColorBalls",
        "Notes/SlideTracks", "Notes/SlideStars", "Notes/SlideResults", "Notes/TapLines", "Notes/EachLines",
        "Notes/TapPool", "Notes/TouchHoldPool", "Notes/TouchPool", "Notes/Judgments",
        "Effects/NoteEffects/TouchFeedbackEffects", "Notes/TouchBorders"
    ]
    var previous: CanvasItem = current_scene.get_node("Notes")
    for path in layers:
        var layer: CanvasItem = current_scene.get_node(path)
        var back := layer_depth(previous)
        var front := layer_depth(layer)
        if front < back or (front == back and not layer.is_greater_than(previous)):
            fail("%s at %d is not drawn in front of %s at %d" % [path, front, previous.name, back])
            return false
        previous = layer
    return true

func layer_depth(item: CanvasItem) -> int:
    var depth := item.z_index
    var parent := item.get_parent() as CanvasItem
    while parent and item.z_as_relative:
        item = parent
        depth += item.z_index
        parent = item.get_parent() as CanvasItem
    return depth

func check_masks() -> void:
    if DisplayServer.get_name() == "headless":
        fail("A rendering device is required for the mask check")
        return
    await key_stroke(KEY_A)
    await scene_named("Setting")
    for i in range(20):
        if selected_setting() in ["Mod", "模組"]:
            break
        await key_stroke(KEY_PAGEDOWN)
    for i in range(14):
        if selected_option("Name").text in ["Note遮罩", "Note Mask", "隠しモード"]:
            break
        if selected_option("Name").text in ["全Ex", "All EX", "すべてEX"]:
            await key_stroke(KEY_UP)
        await key_stroke(KEY_RIGHT)
    if selected_option("Name").text not in ["Note遮罩", "Note Mask", "隠しモード"]:
        fail("The mask setting was not reachable")
        return
    await key_stroke(KEY_UP)
    await key_stroke(KEY_C)
    await scene_named("List")
    await key_stroke(KEY_C)
    await scene_named("Game")
    var player: AudioStreamPlayer = current_scene.get_node("NoteAudioManager")
    while not player.playing:
        await process_frame
    if not check_draw_order():
        return
    var field: Node2D = current_scene.get_node("Notes")
    var source := current_scene.get_node("NoteMask")
    var taps: Node2D = field.get_node("TapPool")
    var lines: Node2D = field.get_node("TapLines")
    var material: ShaderMaterial = taps.material
    if not material or material.get_shader_parameter("mask_texture") != source.get_meta("mask_B"):
        fail("The original inner mask was not assigned")
        return
    if field.get_node("TouchPool").material or field.get_node("TouchHoldPool").material == material:
        fail("The ring mask also affected touch notes")
        return
    # Freeze only the replay around MAJTITLE's A4 so all samples use exactly the same pose.
    while float(current_scene.Seconds) < 3.51:
        await process_frame
    current_scene.set_process(false)
    player.stream_paused = true
    var inner := await region_image()
    material.set_shader_parameter("mask_texture", source.get_meta("mask_A"))
    var outer := await region_image()
    taps.material = null
    lines.material = null
    var visible := await region_image()
    taps.hide()
    lines.hide()
    var hidden := await region_image()
    var base := hidden.get_data()
    print("[Validation] Mask pose ", current_scene.Seconds, " size ", visible.get_size(), " transforms ", taps.global_transform,
        " visible ", visible.get_data() != base, " inner ", inner.get_data() != base,
        " outer ", outer.get_data() != base, " different ", inner.get_data() != outer.get_data())
    if visible.get_data() == base or inner.get_data() == outer.get_data():
        fail("The converted mask did not change the rendered tap or guide")
        return
    print("GODOT_MASK_VALIDATION_PASSED ", visible.get_size(), " inner and outer, EX note and guide")
    finish()

func check_saved_indicator(rotate: bool) -> bool:
    var status: Control = current_scene.get_node(MAIN + "Indicators")
    var saving: Control = status.get_node("RecordSave")
    var icon: TextureRect = saving.get_node("Icons/Success")
    if not icon.is_visible_in_tree() or saving.get_node("Icons/Saving").visible:
        fail("The successful recording did not publish the checked disk")
        return false
    if not icon.texture or not icon.texture.resource_path.ends_with("/save-check.svg") or saving.get_node("Text").text.is_empty():
        fail("The original record status artwork or localized message is missing")
        return false
    if status.get_meta("indicator_paths") != ["Mod", "ScoreUpload/Content", "RecordSave"]:
        fail("Result status order changed")
        return false
    if rotate:
        var mod: Control = status.get_node("Mod")
        var turned := false
        var deadline_ms := Time.get_ticks_msec() + 10000
        while Time.get_ticks_msec() < deadline_ms:
            if mod.modulate.a > 0.01 and saving.modulate.a > 0.01:
                fail("Two result messages were displayed simultaneously")
                return false
            if saving.modulate.a > 0.999 and mod.modulate.a == 0:
                turned = true
            elif turned and mod.modulate.a > 0.999 and saving.modulate.a == 0:
                print("GODOT_INDICATOR_ROTATION_PASSED")
                return true
            await process_frame
        fail("The modifier and recording statuses did not each get a turn")
        return false
    await process_frame
    if saving.modulate.a < 0.999:
        fail("The active recording result remained hidden")
        return false
    print("GODOT_RECORD_STATUS_PASSED")
    return true

func check_save_failure(confirm: Control) -> bool:
    # Only obstruct the fresh, empty test directory. The encoder keeps its own separate temporary files.
    if OS.get_environment("MAJDATA_TEST_PROFILE") != "":
        fail("The recording fault test requires a fresh temporary profile")
        return false
    var folder := storage.get_current_dir().path_join("RecordOutputs")
    var backup := folder + ".empty"
    if not DirAccess.get_files_at(folder).is_empty() or not DirAccess.get_directories_at(folder).is_empty():
        fail("The test output directory was not empty")
        return false
    if DirAccess.rename_absolute(folder, backup) != OK:
        fail("Could not isolate the recording output")
        return false
    var obstruction := FileAccess.open(folder, FileAccess.WRITE)
    if not obstruction:
        fail("Could not block the temporary destination")
        return false
    obstruction.close()
    var record: Control = current_scene.get_node(MAIN + "Indicators/RecordSave")
    var disk: TextureRect = record.get_node("Icons/Saving")
    var started := 0
    var presented := false
    while not confirm.visible:
        await process_frame
        var failed := disk.self_modulate.is_equal_approx(Color8(255, 53, 0))
        if failed and disk.is_visible_in_tree():
            if started == 0:
                started = Time.get_ticks_msec()
            if record.modulate.a >= 0.999 and not record.get_node("Text").text.is_empty():
                presented = true
    if DirAccess.remove_absolute(folder) != OK or DirAccess.rename_absolute(backup, folder) != OK:
        fail("Could not restore the temporary output path")
        return false
    var duration := Time.get_ticks_msec() - started
    if not presented or started == 0 or duration < 2400 or record.get_node("Icons/Success").visible:
        fail("The failed recording was not shown before confirmation " + str([presented, duration]))
        return false
    # The console may only receive the first line of a managed exception. Check the actual recovery files.
    var cache := storage.get_current_dir().path_join("Cache/Temp")
    var recovered := 0
    for file in DirAccess.get_files_at(cache):
        if file.begins_with("record_") and file.ends_with(".muxed.mp4"):
            var prefix := cache.path_join(file.trim_suffix(".muxed.mp4"))
            for suffix in [".muxed.mp4", ".audio.pcm", ".video.mkv"]:
                var part := FileAccess.open(prefix + suffix, FileAccess.READ)
                if not part or part.get_length() < 1024:
                    fail("The recording could not be recovered after transfer failed " + suffix)
                    return false
                part.close()
            recovered += 1
    if recovered != 1:
        fail("Expected one recoverable recording after a transfer error")
        return false
    print("GODOT_RECORD_FAILURE_PASSED ", duration, " ms before confirmation, MP4, video and PCM retained")
    return true

func select_auto(steps: int) -> String:
    await key_stroke(KEY_A)
    await scene_named("Setting")
    for i in range(20):
        if selected_setting() in ["Mod", "模組"]:
            break
        await key_stroke(KEY_PAGEDOWN)
    if selected_setting() not in ["Mod", "模組"]:
        fail("The original Mod category is missing")
        return ""
    await key_stroke(KEY_RIGHT)
    var initial := selected_option("Value").text
    for i in range(steps):
        await key_stroke(KEY_UP)
    var mode := selected_option("Value").text
    if mode == initial or (steps > 1 and not mode.contains("DJAuto")):
        fail("Cannot select the original autoplay mode " + mode)
        return ""
    print("[Validation] Selected ", mode)
    await key_stroke(KEY_ENTER)
    await scene_named("List")
    return mode

func check_library() -> void:
    # Select using the live cover controls, including unavailable levels and wraparound.
    var song := OS.get_environment("MAJDATA_TEST_SONG")
    var levels := OS.get_environment("MAJDATA_TEST_LEVELS").split(",", false)
    var title_path := MAIN + "CoverList/CenterCoverDisplayer/ChartMetadataDisplayer/Title"
    var count := int(current_scene.get_node(MAIN + "CoverList/Progress").text.get_slice("/", 1))
    for i in range(count):
        if current_scene.get_node(title_path).text == song:
            break
        await key_stroke(KEY_RIGHT)
    if song.is_empty() or levels.is_empty() or current_scene.get_node(title_path).text != song:
        fail("Could not select original chart " + song)
        return
    if (await select_auto(1)).is_empty():
        return
    for round_index in range(levels.size()):
        deadline = Time.get_ticks_msec() + 360000
        await key_stroke(KEY_UP)
        var level := selected_level()
        if current_scene.get_node(title_path).text != song or not levels.has(level):
            fail("Wrong song or repeated difficulty for " + song + " " + level)
            return
        levels.remove_at(levels.find(level))
        print("[Validation] Playing ", song, " ", level)
        await key_stroke(KEY_C)
        await scene_named("Game")
        var player: AudioStreamPlayer = current_scene.get_node("NoteAudioManager")
        while not player.playing:
            await process_frame
        await scene_named("Result")
        while not current_scene.get_node(MAIN + "Buttons/Button4").visible:
            await process_frame
        var counts := current_scene.get_node(MAIN + "SongResult/JudgmentDetail/Count")
        var critical := int(counts.get_node("Critical").text)
        var correct_song: bool = current_scene.get_node(MAIN + "SongInfo/Title").text == song
        if critical <= 0 or not correct_song or not current_scene.get_node(MAIN + "Indicators/Mod").visible:
            fail("Missing song, automatic play or judgments for " + song + " " + level)
            return
        for grade in ["Perfect", "Great", "Good", "Miss"]:
            if counts.get_node(grade).text != "0":
                fail("Unexpected " + grade + " judgment for " + song + " " + level)
                return
        await key_stroke(KEY_C)
        await scene_named("List")
        if current_scene.get_node(MAIN + "CoverList/CenterCoverDisplayer/MaiScoreDisplayer").visible:
            fail("Automatic play was recorded as a personal score for " + song + " " + level)
            return
        if current_scene.get_node(title_path).text != song or selected_level() != level:
            fail("Selection did not survive the round for " + song + " " + level)
            return
        print("GODOT_LIBRARY_ROUND ", song, " ", level, " ", critical)
    print("GODOT_LIBRARY_VALIDATION_PASSED ", song)
    finish()

func check_auto(steps: int) -> void:
    var mode := await select_auto(steps)
    if mode.is_empty():
        return
    await key_stroke(KEY_C)
    await scene_named("Game")
    var player: AudioStreamPlayer = current_scene.get_node("NoteAudioManager")
    while not player.playing:
        await process_frame
    await at_beat(player, 67)
    if live_counts() != Vector2i(8, 0):
        fail("The simulated input did not trigger the opening eight notes " + str(live_counts()))
        return
    await scene_named("Result")
    var confirm := current_scene.get_node(MAIN + "Buttons/Button4")
    if OS.get_cmdline_user_args().has("--fail-save") and not await check_save_failure(confirm):
        return
    while not confirm.visible:
        await process_frame
    var counts := PackedInt32Array()
    for grade in ["Critical", "Perfect", "Great", "Good", "Miss"]:
        counts.append(int(current_scene.get_node(MAIN + "SongResult/JudgmentDetail/Count/" + grade).text))
    var total := 0
    for value in counts:
        total += value
    if total != 39 or counts[4] != 0 or (steps == 1 and counts[0] != 39):
        fail("Unexpected automatic judgment totals for " + mode + " " + str(counts))
        return
    var rate: String = current_scene.get_node(MAIN + "SongResult/Acc/Current").text
    if steps == 1:
        var output := current_scene.get_node(MAIN + "SongResult")
        var outcome: Label = current_scene.get_node(MAIN + "Omg")
        if not outcome.visible or outcome.text != "您赢了":
            fail("The source victory text is missing")
            return
        if output.get_node("Rank").text != "SSS+" or output.get_node("ClearMark").text != "AP+":
            fail("The original theoretical result labels did not appear")
            return
        if current_scene.get_node(SUB + "NoteResult/Break_Perfect").text != "0":
            fail("A critical break appeared in the two noncritical Perfect bins")
            return
    if not current_scene.get_node(MAIN + "Indicators/Mod").visible:
        fail("The result did not mark the active gameplay modifier")
        return
    var complete := OS.get_cmdline_user_args().has("--complete-take")
    if complete and not await check_saved_indicator(true):
        return
    await key_stroke(KEY_C)
    await scene_named("List")
    if complete and not verify_recording():
        return
    if current_scene.get_node(MAIN + "CoverList/CenterCoverDisplayer/MaiScoreDisplayer").visible:
        fail("Automatic play was recorded as a personal score")
        return
    print("GODOT_AUTOPLAY_VALIDATION_PASSED ", mode, " ", counts, " ", rate)
    finish()

func check_controls() -> void:
    # Without the focus, the source sees an ordinary release of the held key, which starts the song.
    send_key(KEY_C, true)
    await process_frame
    await process_frame
    root.propagate_notification(NOTIFICATION_APPLICATION_FOCUS_OUT)
    await create_timer(1.0).timeout
    if current_scene and current_scene.name == "List" and not loading_label().visible:
        fail("Losing the focus discarded the held key instead of releasing it")
        return
    send_key(KEY_C, false)
    await scene_named("Game")
    if not await start_manual():
        return
    var attempt := current_scene.get_instance_id()
    # The mask of the loading canvas stays, but its message only shows during a transition.
    var message: Label = root.get_node("PlayerSession/GlobalCanvas/Main_Display/Text (TMP)")
    while message.visible:
        await process_frame
    await key_stroke(KEY_ESCAPE)
    await create_timer(0.3).timeout
    if current_scene.get_instance_id() != attempt or message.visible:
        fail("Escape closed the round without a source shortcut")
        return
    await chord([3, 4, 5, 6], 0.25)
    if current_scene.get_instance_id() != attempt or not current_scene.get_node("NoteAudioManager").playing:
        fail("The retry chord ignored its minimum duration")
        return
    await chord([3, 4, 5, 6], 0.61)
    while not message.visible:
        await process_frame
    var closing := float(current_scene.Seconds)
    var closed := closing
    while current_scene and current_scene.get_instance_id() == attempt:
        if not current_scene.get_node("NoteAudioManager").playing:
            fail("The retry stopped the music before reloading")
            return
        closed = current_scene.Seconds
        await process_frame
    if closed - closing < 0.1:
        fail("The retry froze the chart before the canvas had closed")
        return
    await scene_named("Game")
    if not await start_manual():
        return
    # Advance past the clamped beginning so both source-time boundaries are visible.
    while float(current_scene.Seconds) < 6.0:
        await process_frame
    var first := float(current_scene.Seconds)
    await chord([7, 8, 1, 2], 0.62)
    await scene_named("Practice")
    while not current_scene.get_node(MAIN + "Image/ChartAnalyzer").texture:
        await process_frame
    await process_frame
    var begin: String = current_scene.get_node(MAIN + "Text (TMP) (2)").text
    var end: String = current_scene.get_node(MAIN + "Text (TMP) (3)").text
    var expected := first + 0.5 - OFFSET
    var start_error := absf(float(begin.get_slice(":", 1)) - (expected - 5.0))
    var end_error := absf(float(end.get_slice(":", 1)) - (expected + 10.0))
    if start_error > 0.15 or end_error > 0.15:
        fail("Fast practice ignored the source time window " + begin + " to " + end)
        return
    await key_stroke(KEY_ESCAPE)
    await scene_named("List")
    await key_stroke(KEY_C)
    await scene_named("Game")
    if not await start_manual():
        return
    await chord([2, 3, 6, 7], 0.61)
    await scene_named("List")
    if current_scene.get_node(MAIN + "CoverList/CenterCoverDisplayer/MaiScoreDisplayer").visible:
        fail("A shortcut recorded an unfinished song")
        return
    print("GODOT_CONTROL_VALIDATION_PASSED manual A4, retry, practice ", begin, " to ", end, ", track skip")
    finish()

func check_failure(retry: bool) -> void:
    await key_stroke(KEY_C)
    await scene_named("Game")
    var attempt := current_scene.get_instance_id()
    var effect: TextureRect = current_scene.get_node("Effects/GameOverEffect")
    while not effect.visible:
        await process_frame
    if not effect.texture or effect.texture.get_size() != Vector2(1080, 1080):
        fail("The original game-over movie did not reach the converted renderer")
        return
    if live_counts() != Vector2i(0, 1) or current_scene.get_node("NoteAudioManager").playing:
        fail("Enforced FC did not stop playback on the first miss")
        return
    while current_scene and current_scene.get_instance_id() == attempt:
        await process_frame
    if retry:
        await scene_named("Game")
        var player: AudioStreamPlayer = current_scene.get_node("NoteAudioManager")
        while not player.playing:
            await process_frame
        if live_counts() != Vector2i.ZERO:
            fail("The retried chart still contains the failed attempt")
            return
        if not await cancel_round(player):
            return
    else:
        await scene_named("List")
    print("GODOT_ENFORCED_VALIDATION_PASSED ", "retry" if retry else "skip")
    finish()

func add_chart(folder: String, chart: String, files: Dictionary, commands := "", title := folder) -> bool:
    # Test charts contain only commands and notes. Their media are the installed originals.
    var target := storage.get_current_dir().path_join("MaiCharts/Test").path_join(folder)
    if DirAccess.make_dir_recursive_absolute(target) != OK:
        return false
    var file := FileAccess.open(target.path_join("maidata.txt"), FileAccess.WRITE)
    file.store_string("&title=%s\n&artist=Test\n&first=0\n%s&des_1=Test\n&lv_1=1\n&inote_1=%s\n" % [title, commands, chart])
    file.close()
    for name in files:
        if DirAccess.copy_absolute(files[name], target.path_join(name)) != OK:
            return false
    return true

func select_test_chart(name: String) -> bool:
    for i in range(12):
        if selected_collection() == "Test":
            break
        await key_stroke(KEY_PAGEDOWN)
    var title: Label = current_scene.get_node(MAIN + "CoverList/CenterCoverDisplayer/ChartMetadataDisplayer/Title")
    for i in range(12):
        if title.text == name:
            return true
        await key_stroke(KEY_RIGHT)
    fail("The test chart was not listed " + name)
    return false

func add_test_charts() -> bool:
    var song := original_song()
    var movie := song.get_base_dir().path_join("EX-AID/bg.mp4")
    var track := {"track.opus": song.path_join("track.opus")}
    var media := track.merged({"bg.mp4": movie, "bg.jpg": song.path_join("bg.jpg")})
    if OS.get_cmdline_user_args().has("--load-errors"):
        return add_chart("Empty", "E", track) and add_chart("Syntax", "(120){4}1,(x)2,E", track) \
            and add_chart("Track", "(120){4}1,E", {"track.mp3": song.path_join("maidata.txt")}) \
            and add_chart("Chain", "(120){4}1,1-3[4:1]-5,E", track) and add_chart("Long", "(120){8}" + "1,".repeat(400) + "E", track)
    if OS.get_cmdline_user_args().has("--markup"):
        return add_chart("Styles", "(120){4}1,E", track, "", MARKUP) and add_chart("Long", "(120){4}1,E", track, "", LONG_MARKUP)
    if OS.get_cmdline_user_args().has("--covers"):
        # The source detects the format of a cover from its content, whatever its file is called.
        var picture := storage.get_current_dir().path_join("picture.webp")
        var broken := {"bg.png": song.path_join("maidata.txt")}
        return Image.load_from_file(song.path_join("bg.jpg")).save_webp(picture) == OK and add_chart("Broken", "(120){4}1,E", track.merged(broken)) \
            and add_chart("WebP", "(120){4}1,E", track.merged({"bg.jpg": picture})) and add_chart("NoCover", "(120){4}1,E", track)
    if OS.get_cmdline_user_args().has("--mines"):
        return add_chart("Mines", "(120){2},,1f,C1m,1-5m[2:1],,B1f,,,,,,,,,,,,,,,,,,,,,,,,2,E", track)
    if OS.get_cmdline_user_args().has("--background"):
        var options := FileAccess.open(storage.get_current_dir().path_join("settings.json"), FileAccess.WRITE)
        options.store_string(JSON.stringify({"Game": {"EnforceGameFailure": "TrackSkip_FC"},
            "Display": {"BGInfo": "Achievement_101"}}))
        options.close()
        return add_chart("Delayed", "(120){1},,,,,,,,1,E", media, "&mv_seek=2\n&mv_wait=14\n") \
            and add_chart("Ended", "(120){1},,1,E", media, "&mv_seek=100000\n&mv_wait=-1\n")
    return true

# Song titles may use the tags of TextMeshPro, which hides every known one and shows the others as text.
const MARKUP := "<color=red>R</COLOR><#0F08>g</color> <b>b<i>i</b></i><u>u</u><s>s</s><sub>1</sub><alpha=#80>a<link=\"x\">l</link> <x> 1<2 <color=pink> <noparse><b></noparse>"
const MARKUP_TEXT := "Rg bius1al <x> 1<2 <color=pink> <b>"
const LONG_MARKUP := "<size=200%>Twice the size, twice the size, twice the size, twice the size, twice the size"

func check_markup() -> void:
    if not await select_test_chart(MARKUP_TEXT):
        return
    var title: Label = current_scene.get_node(SONG_TITLE)
    if not title.get_node("FormattedText").visible or title.visible_characters != 0 or title.has_node("Marquee Text"):
        fail("The tags of a short title were not rendered")
        return
    var plain := LONG_MARKUP.trim_prefix("<size=200%>")
    if not await select_test_chart(plain):
        return
    await process_frame
    await process_frame
    var run: Label = title.get_node_or_null("Marquee Text")
    if not run or not run.visible or run.text != plain or not is_formatted(run) or title.get_node("FormattedText").visible:
        fail("The marquee did not render the tags of a long title")
        return
    var size := title.get_theme_font_size("font_size") * 2
    var width := ceilf(title.get_theme_font("font").get_string_size(plain, HORIZONTAL_ALIGNMENT_LEFT, -1, size).x)
    if absf(run.size.x - width) > 0.01:
        fail("The marquee measured the tags of its title " + str([run.size.x, width]))
        return
    await key_stroke(KEY_C)
    await scene_named("Game")
    var info: Label = current_scene.get_node(SUB + "Static/ChartInfo/Metadata/Title")
    if info.text != plain:
        fail("The round showed the tags of the title " + info.text)
        return
    while not current_scene.get_node("NoteAudioManager").playing:
        await process_frame
    await skip_track("List")
    print("GODOT_MARKUP_VALIDATION_PASSED styles, unknown tags and marquee width")
    finish()

## Gives the color of a texture with a single pixel, or null for a picture.
func plain_color(image: TextureRect) -> Variant:
    return image.texture.get_image().get_pixel(0, 0) if image.texture and image.texture.get_size() == Vector2.ONE else null

func check_covers() -> void:
    var slots: Array[Node] = []
    for item in current_scene.get_node(MAIN + "CoverList").find_children("LoadingPrefab", "", true, false):
        slots.append(item)
    var counts := [0, 0]
    var watch := func():
        for item in slots.filter(func(item): return is_instance_valid(item) and item.is_visible_in_tree()):
            var parent: Node = item.get_parent()
            var cover: TextureRect = parent.get_node("SongCover") if parent.has_node("SongCover") else parent.get_node("Cover")
            counts[int(plain_color(cover) == Color.WHITE)] += 1
    process_frame.connect(watch)
    var expected := {"Broken": null, "WebP": null, "NoCover": Color.BLACK}
    for name in expected:
        if not await select_test_chart(name):
            return
        var selected: Control = current_scene.get_node(MAIN + "CoverList/SongCovers").get_child(-1)
        while selected.get_node("LoadingPrefab").visible:
            await process_frame
        # The background is requested when the selection has settled, and waits for the same delay again.
        await create_timer(1.0).timeout
        for cover in [selected.get_node("SongCover"), current_scene.get_node(MAIN + "Background/SongCover")]:
            var is_picture: bool = cover.texture != null and cover.texture.get_width() > 1
            if is_picture and not cover.texture.get_image().has_mipmaps():
                fail("The cover of " + name + " has no mipmaps")
                return
            if plain_color(cover) != expected[name] or is_picture != (name == "WebP"):
                fail("Wrong cover of " + name + " " + str([cover.get_path(), cover.texture, plain_color(cover)]))
                return
    process_frame.disconnect(watch)
    if counts[0] > 0 or counts[1] == 0:
        fail("A cover did not show the white disc of the source while loading " + str(counts))
        return
    await key_stroke(KEY_C)
    await scene_named("Game")
    var info: Control = current_scene.get_node(SUB + "Static/ChartInfo")
    while info.get_node("LoadingPrefab").visible:
        await process_frame
    if plain_color(info.get_node("EmbeddedSongCoverDisplayer/CoverImage")) != Color.BLACK:
        fail("The round did not show the empty cover")
        return
    while not current_scene.get_node("NoteAudioManager").playing:
        await process_frame
    await skip_track("List")
    print("GODOT_COVER_VALIDATION_PASSED loading ", counts[1], ", empty, unreadable and WebP")
    finish()

func check_mines() -> void:
    # The verifier compares the logged displays and fireworks of this automatic round.
    await select_auto(1)
    if not await select_test_chart("Mines"):
        return
    await key_stroke(KEY_C)
    await scene_named("Game")
    var player: AudioStreamPlayer = current_scene.get_node("NoteAudioManager")
    while not player.playing:
        await process_frame
    while float(current_scene.Seconds) < 8:
        await process_frame
    await skip_track("List")
    print("GODOT_MINE_VALIDATION_PASSED")
    finish()

func check_load_errors() -> void:
    var label := loading_label()
    var expected := {
        "Empty": ["MAJTEXT_ERR_EMPTY_CHART", ""],
        "Syntax": ["MAJTEXT_ERR_INVALID_SYNTAX", "\n(at L"],
        "Track": ["MAJTEXT_ERR_LOAD_CHART_FAILED", "\nFailed to decode audio track"]
    }
    for name in expected:
        if not await select_test_chart(name):
            return
        await key_stroke(KEY_C)
        await scene_named("Game")
        while label.self_modulate != Color.RED:
            await process_frame
        print("[Validation] ", name, " displayed ", label.text.c_escape())
        var message := label.text
        if not label.is_visible_in_tree() or not is_localized(message, expected[name][0], expected[name][1]):
            fail("The source message is missing for " + name)
            return
        var shown := Time.get_ticks_msec()
        if name == "Empty":
            await scene_named("List")
            if Time.get_ticks_msec() - shown < 1400:
                fail("The empty chart message did not stay for its original delay")
                return
            continue
        await create_timer(2.5).timeout
        if current_scene.name != "Game" or label.text != message:
            fail("The error screen was closed without a command")
            return
        await skip_track("List")
    if not await check_loader_failure() or not await check_loading_progress():
        return
    print("GODOT_LOAD_ERROR_VALIDATION_PASSED")
    finish()

func are_lights(color: Color) -> bool:
    var lights: PackedColorArray = current_scene.ButtonLights
    return lights.size() == 8 and lights.count(color) == 8

func check_loader_failure() -> bool:
    # The parser accepts this slide chain. Creating its notes fails, and the source replaces the text of the
    # loader in the same frame with the message for a syntax error.
    var label := loading_label()
    if not await select_test_chart("Chain"):
        return false
    await key_stroke(KEY_C)
    await scene_named("Game")
    while label.self_modulate != Color.RED:
        await process_frame
    print("[Validation] Chain displayed ", label.text.c_escape())
    if not is_localized(label.text, "MAJTEXT_ERR_INVALID_SYNTAX", "\n(at L1:C") or not label.text.ends_with(" is not a valid note syntax"):
        fail("The error of the note loader is missing")
        return false
    await process_frame
    await process_frame
    if not are_lights(Color.RED):
        fail("The button ring did not report the failed chart " + str(current_scene.ButtonLights))
        return false
    await skip_track("List")
    return true

func check_loading_progress() -> bool:
    var label := loading_label()
    if not await select_test_chart("Long"):
        return false
    await key_stroke(KEY_C)
    await scene_named("Game")
    var steps: Array[float] = []
    var lit := false
    while label.text != "Loading...":
        if is_localized(label.text, "MAJTEXT_LOADING_CHART", "...\n") and label.text.ends_with("%"):
            var percent := label.text.get_slice("\n", 1).trim_suffix("%").to_float()
            if steps.is_empty() or steps[-1] != percent:
                steps.append(percent)
            var lights: PackedColorArray = current_scene.ButtonLights
            lit = lit or (percent > 0 and percent < 100 and lights[0] == Color.GREEN)
        await process_frame
    print("[Validation] Loading progress ", steps)
    if steps.size() < 3 or steps[0] >= 50 or steps[-1] != 100 or not steps.any(func(step): return step > 0 and step < 100):
        fail("The loading percentage did not follow the note loader " + str(steps))
        return false
    if not lit:
        fail("The button ring did not follow the note loader")
        return false
    await process_frame
    await process_frame
    if not are_lights(Color.WHITE):
        fail("The button ring did not turn white after the notes were loaded " + str(current_scene.ButtonLights))
        return false
    var player: AudioStreamPlayer = current_scene.get_node("NoteAudioManager")
    while not player.playing:
        await process_frame
    await skip_track("List")
    return true

func info_header() -> Label:
    return current_scene.get_node(MAIN + "CenterInfoDisplayer/Header")

func check_background() -> void:
    if not await select_test_chart("Delayed"):
        return
    await key_stroke(KEY_C)
    await scene_named("Game")
    var opened := Time.get_ticks_msec()
    var movie: TextureRect = current_scene.get_node(MAIN + "Background/VideoRenderer")
    var cover: TextureRect = current_scene.get_node(MAIN + "Background/Cover")
    var player: AudioStreamPlayer = current_scene.get_node("NoteAudioManager")
    var faded := false
    while not player.playing:
        var level := movie.self_modulate.r
        if level != cover.self_modulate.r or (level != 0 and float(current_scene.Seconds) >= 0):
            fail("The background was visible before the lead-in")
            return
        faded = faded or level > 0
        if info_header().scale.x > 0.001:
            fail("The title of the center display was visible before the music")
            return
        await process_frame
    await process_frame
    var brightness := movie.self_modulate.r
    if not faded or not is_equal_approx(brightness, 0.2) or cover.visible or not movie.visible or current_scene.VideoPosition != 0:
        fail("The first movie frame or the source fade is missing %s %s" % [faded, brightness])
        return
    var shown := -1.0
    var hidden := -1.0
    while float(current_scene.VideoPosition) == 0:
        if shown < 0 and info_header().scale.x == 1:
            shown = float(current_scene.Seconds)
        elif shown >= 0 and hidden < 0 and info_header().scale.x < 0.001:
            hidden = float(current_scene.Seconds)
        await process_frame
    print("[Validation] Score title shown at ", shown, " and hidden at ", hidden)
    if absf(shown - 0.3) > 0.2 or absf(hidden - 3.3) > 0.3:
        fail("The score title did not fade in with the music and out after three seconds")
        return
    var waited := (Time.get_ticks_msec() - opened) / 1000.0
    var origin := float(current_scene.Seconds)
    if absf(waited - 14) > 0.4 or absf(float(current_scene.VideoPosition) - 2) > 0.2:
        fail("The movie commands were not applied from the scene start %s %s" % [waited, current_scene.VideoPosition])
        return
    var effect: TextureRect = current_scene.get_node("Effects/GameOverEffect")
    while not effect.visible:
        await process_frame
    var frame := float(current_scene.VideoPosition)
    if absf(frame - 2 - (float(current_scene.Seconds) - origin)) > 0.25:
        fail("The movie did not follow the chart clock")
        return
    if layer_depth(effect) <= layer_depth(current_scene.get_node("Notes/TouchPool")) or \
        layer_depth(effect) >= layer_depth(current_scene.get_node("Notes/Judgments")):
        fail("The game over movie is not between the notes and the judgment effects")
        return
    await create_timer(1.5).timeout
    if current_scene.VideoPosition < frame + 1:
        fail("The background movie froze after the round had ended")
        return
    await scene_named("List")
    if not await select_test_chart("Ended"):
        return
    await key_stroke(KEY_C)
    await scene_named("Game")
    movie = current_scene.get_node(MAIN + "Background/VideoRenderer")
    player = current_scene.get_node("NoteAudioManager")
    while not player.playing:
        await process_frame
    await create_timer(1).timeout
    if not movie.visible or movie.self_modulate.r != 0:
        fail("The finished movie did not darken the background")
        return
    await skip_track("List")
    print("GODOT_BACKGROUND_VALIDATION_PASSED ", waited)
    finish()

func original_song() -> String:
    return ProjectSettings.globalize_path("res://../Assets/StreamingAssets/MaiCharts/Original/MAJTITLE").simplify_path()

func check_import() -> void:
    # Feed only the existing MAJTITLE files to the window's regular drop signal.
    var original := original_song()
    var sources := PackedStringArray([original])
    var names := ["maidata.txt", "track.opus", "bg.jpg"]
    for suffix in ["zip", "adx"]:
        var path := storage.get_current_dir().path_join("existing." + suffix)
        var writer := ZIPPacker.new()
        if writer.open(path) != OK:
            fail("Cannot create the temporary MAJTITLE package")
            return
        for name in names:
            writer.start_file(suffix + "/" + name)
            writer.write_file(FileAccess.get_file_as_bytes(original.path_join(name)))
            writer.close_file()
        writer.close()
        sources.append(path)
    root.files_dropped.emit(sources)
    await scene_named("Empty")
    await scene_named("List")
    for folder in ["MAJTITLE", "zip", "adx"]:
        for name in names:
            var source := original.path_join(name)
            var target := storage.get_current_dir().path_join("MaiCharts/Import").path_join(folder).path_join(name)
            if not FileAccess.file_exists(target) or FileAccess.get_sha256(source) != FileAccess.get_sha256(target):
                fail("The import did not preserve " + folder + "/" + name)
                return
    if not FileAccess.file_exists(sources[1]) or not FileAccess.file_exists(sources[2]):
        fail("Import consumed a user-owned archive")
        return
    for step in range(12):
        if selected_collection() == "Import":
            break
        await key_stroke(KEY_PAGEDOWN)
    var title := MAIN + "CoverList/CenterCoverDisplayer/ChartMetadataDisplayer/Title"
    if selected_collection() != "Import" or current_scene.get_node(title).text != "MAJTITLE":
        fail("The imported song was not selectable")
        return
    print("GODOT_IMPORT_VALIDATION_PASSED MAJTITLE folder, ZIP, ADX, refresh and selection")
    finish()

func sample_graphic(item: Control) -> Image:
    var surface := SubViewport.new()
    surface.size = Vector2i(item.size.ceil())
    surface.transparent_bg = true
    surface.render_target_update_mode = SubViewport.UPDATE_ALWAYS
    root.add_child(surface)
    var probe := item.duplicate() as Control
    for child in probe.get_children():
        child.free()
    surface.add_child(probe)
    probe.set_anchors_preset(Control.PRESET_TOP_LEFT)
    probe.position = Vector2.ZERO
    probe.size = item.size
    probe.scale = Vector2.ONE
    probe.rotation = 0.0
    probe.show()
    await process_frame
    RenderingServer.force_draw(false)
    var result := surface.get_texture().get_image()
    surface.queue_free()
    return result

func capture_canvas() -> Image:
    await process_frame
    RenderingServer.force_draw(false)
    return root.get_texture().get_image()

func drawn_rows(item: Control) -> Vector2i:
    # Nothing advances between the two draws, so every difference comes from this branch.
    RenderingServer.force_draw(false)
    var shown := root.get_texture().get_image()
    item.visible = false
    RenderingServer.force_draw(false)
    var hidden := root.get_texture().get_image()
    item.visible = true
    var rows := Vector2i(shown.get_height(), -1)
    for y in shown.get_height():
        for x in shown.get_width():
            var change := shown.get_pixel(x, y) - hidden.get_pixel(x, y)
            if absf(change.r) + absf(change.g) + absf(change.b) > 0.02:
                rows = Vector2i(mini(rows.x, y), maxi(rows.y, y))
                break
    return rows

func check_main_clip() -> void:
    # MainDisplayUiClip keeps the oversized upper ring buttons below the secondary display.
    await create_timer(1.0).timeout
    var main: Control = current_scene.get_node(MAIN.trim_suffix("/"))
    var sub: Control = current_scene.get_node(SUB.trim_suffix("/"))
    var ratio := root.get_final_transform().get_scale().y
    var edge := sub.get_global_rect().end.y * ratio
    if edge < main.get_global_rect().position.y * ratio + 1:
        fail("The clipping fixture requires overlapping displays")
        return
    var overflow := false
    for item in main.get_node("Buttons").get_children():
        overflow = overflow or item.is_visible_in_tree() and item.get_global_rect().position.y * ratio < edge - 1
    if not overflow:
        fail("No upper button reaches the secondary display")
        return
    var rows := drawn_rows(main)
    if absf(rows.x - edge) > 1.5:
        fail("Main_Display drew from row " + str(rows.x) + " with the secondary display ending at " + str(edge))
        return
    print("GODOT_MAIN_CLIP_PASSED rows ", rows, " edge ", edge)
    finish()

func check_backdrop(mode: String) -> void:
    var status: Label = root.get_node("PlayerSession/GlobalCanvas/Main_Display/Text (TMP)")
    while status.visible:
        await process_frame
    var background: VideoStreamPlayer = root.get_node("PlayerSession/Canvas_Background/Main_Display/GlobalBackgroundVideo/BG")
    background.paused = true
    await create_timer(0.4).timeout
    var canvas: Control = current_scene.get_node("CanvasTemplate")
    for queue in [2900, 2990, 3500]:
        var copy := canvas.get_node_or_null("Backdrop" + str(queue)) as BackBufferCopy
        if not copy or copy.copy_mode != BackBufferCopy.COPY_MODE_VIEWPORT or copy.z_index != queue - 3001:
            fail("Missing or misplaced source UI capture at " + str(queue))
            return
    var category: Control = selected_tab(current_scene.get_node(MAIN + "CollectionList/Collections"))
    var title: ColorRect = category.get_node("BG")
    var ring: TextureRect = current_scene.get_node(MAIN + "Background/RingCircle")
    var key: TextureRect = current_scene.get_node(MAIN + "Buttons/Button4/BG")
    var liquid := mode == "LiquidGlass"
    for graphic in [key.get_parent().get_node("Image"), key.get_parent().get_node("Image (1)"),
            category.get_node("TitleViewport/Name"), category.get_node("Icon")]:
        if graphic.z_as_relative or graphic.z_index != int(graphic.get_meta("draw_queue")) - 3000:
            fail("Incorrect source foreground stage for " + str(graphic.get_path()))
            return
    if key.get_parent().get_node("Image").z_index <= key.z_index:
        fail("The button glyph was hidden by its own panel")
        return
    var covers: Control = current_scene.get_node(MAIN + "CoverList/SongCovers")
    var selected: Control = covers.get_child(-1)
    var frame: Control = selected.get_node("BG")
    var art: TextureRect = selected.get_node("SongCover")
    var shader: ShaderMaterial = frame.material
    if liquid:
        if not shader.shader.resource_path.ends_with("CoverDecorationGlass.gdshader"):
            fail("Missing liquid cover frame")
            return
        if frame.z_index != 500 or art.z_index != 501 or not art.material.get_shader_parameter("smooth_cover"):
            fail("Incorrect cover and frame rendering order")
            return
        var inlay: Vector2 = shader.get_shader_parameter("inlay")
        if not inlay.is_equal_approx(Vector2(0.5 * 310.0 / 365.0, 1.0)):
            fail("Incorrect selected cover inlay " + str(inlay))
            return
    elif not shader.shader.resource_path.ends_with("CircleOutlineShadow.gdshader") or not art.z_as_relative:
        fail("Gaussian mode incorrectly enabled the liquid frame")
        return
    for panel in [title, ring, key]:
        var material := panel.material as ShaderMaterial
        if not material or not material.shader.resource_path.ends_with("PvGlass.gdshader"):
            fail("The selected source UI material is missing on " + str(panel.get_path()))
            return
        if liquid != (float(material.get_shader_parameter("MAJ_UI_LIQUID_STYLE")) > 0.5):
            fail("Incorrect glass keyword")
            return
        if not liquid:
            continue
        var profile: Texture2D = material.get_shader_parameter("_LiquidProfileTex")
        if not profile or profile.get_size() != Vector2(256, 1):
            fail("Unbound Unity optical profile")
            return
        if panel == title:
            if float(material.get_shader_parameter("_LiquidNativeContourReady")) != 1.0:
                fail("The rounded tab did not use its native contour")
                return
        else:
            var atlas: Texture2D = material.get_shader_parameter("_LiquidContourTex")
            if not atlas or atlas.get_size() != Vector2(4096, 2048):
                fail("Unbound optical contour atlas")
                return
    var original := title.material
    var rendered := await capture_canvas()
    var ratio := Vector2(rendered.get_size()) / root.get_visible_rect().size
    var region := title.get_global_rect()
    var area := Rect2i(region.position * ratio, region.size * ratio)
    var pixels := rendered.get_region(area)
    title.material = null
    var flat := (await capture_canvas()).get_region(area)
    title.material = original
    var changed := 0
    var inner := area.size / 4
    for y in range(inner.y, area.size.y - inner.y):
        for x in range(inner.x, area.size.x - inner.x):
            if flat.get_pixel(x, y) != pixels.get_pixel(x, y):
                changed += 1
    if changed < 15:
        fail("The material did not change interior panel pixels")
        return
    if liquid:
        var glass: ShaderMaterial = original
        glass.set_shader_parameter("MAJ_UI_LIQUID_STYLE", 0.0)
        var gaussian := (await capture_canvas()).get_region(area)
        glass.set_shader_parameter("MAJ_UI_LIQUID_STYLE", 1.0)
        if gaussian.get_data() == pixels.get_data():
            fail("The raw profile and Gaussian category rendered identically")
            return
        send_key(KEY_RIGHT, true)
        await process_frame
        await process_frame
        send_key(KEY_RIGHT, false)
        await create_timer(0.4).timeout
        var next: Control = covers.get_child(-1)
        var next_frame: ShaderMaterial = next.get_node("BG").material
        var former_inlay: Vector2 = shader.get_shader_parameter("inlay")
        var next_inlay: Vector2 = next_frame.get_shader_parameter("inlay")
        if selected == next or former_inlay.y > 0.001 or not next_inlay.is_equal_approx(Vector2(0.5 * 310.0 / 365.0, 1.0)):
            fail("Glass inlay did not follow the selection " + str([former_inlay, next_inlay]))
            return
    background.paused = false
    print("GODOT_BACKDROP_PASSED ", mode, " changed interior samples ", changed)
    finish()

func check_quality(mode: String) -> void:
    var ring: TextureRect = current_scene.get_node(MAIN + "Background/RingCircle")
    var line: TextureRect = current_scene.get_node(MAIN + "Background/RingLine")
    var button: TextureRect = current_scene.get_node(MAIN + "Buttons/Button4/BG")
    for control in [ring, line, button]:
        var mesh: MeshTexture = control.texture
        var expanded: bool = mode == "All" or (mode == "Performance" and control.get_meta("ui_alpha"))
        var key := "ui_expanded" if expanded else "ui_legacy"
        if not mesh or mesh.base_texture != control.get_meta(key + "_atlas"):
            fail("Wrong source atlas for " + str(control.get_path()) + " in " + mode)
            return
        var original: PackedVector4Array = control.get_meta(key)
        var geometry := mesh.mesh.surface_get_arrays(0)
        var vertices: PackedVector2Array = geometry[Mesh.ARRAY_VERTEX]
        var uv: PackedVector2Array = geometry[Mesh.ARRAY_TEX_UV]
        if vertices.size() != original.size() or uv.size() != original.size():
            fail("Lost triangles from the Unity UI geometry")
            return
        for i in range(original.size()):
            var point := original[i]
            if not vertices[i].is_equal_approx(Vector2(point.x, point.y)) or not uv[i].is_equal_approx(Vector2(point.z, point.w)):
                fail("Unexpected geometry or atlas mapping")
                return
    var pixels := await sample_graphic(button)
    var visible := 0
    var partial := 0
    for y in range(0, pixels.get_height(), 2):
        for x in range(0, pixels.get_width(), 2):
            var alpha := pixels.get_pixel(x, y).a
            visible += int(alpha > 0.0)
            partial += int(alpha > 0.0 and alpha < 1.0)
    if visible < 100 or (mode == "All") != (partial > 0):
        fail("Missing button or incorrect edge mode " + str([mode, pixels.get_size(), visible, partial]))
        return
    var selected := selected_tab(current_scene.get_node(MAIN + "CollectionList/Collections"))
    var category: ColorRect = selected.get_node("BG")
    var shape := await sample_graphic(category)
    var center := shape.get_pixelv(shape.get_size() / 2)
    if shape.get_pixel(0, 0).a > 0.01 or center.a < 0.99:
        fail("Rounded category mask lost the original corner radius")
        return
    var covers: Control = current_scene.get_node(MAIN + "CoverList/SongCovers")
    var cover := await sample_graphic(covers.get_child(-1).get_node("BG"))
    if cover.get_pixel(0, 0).a > 0.01 or cover.get_pixelv(cover.get_size() / 2).a < 0.99:
        fail("Missing source circular cover frame and shadow")
        return
    print("GODOT_QUALITY_PASSED ", mode, " samples ", visible, " partially covered ", partial)
    finish()

func check_fonts() -> void:
    var label: Label = current_scene.get_node(MAIN + "CoverList/CenterCoverDisplayer/ChartMetadataDisplayer/Title")
    var stack := label.get_theme_font("font") as FontVariation
    var names: Array[String] = []
    for font in [stack.base_font] + Array(stack.fallbacks):
        names.append(font.resource_path.get_file())
    var expected := ["Jua-Regular.ttf", "NotoSansSymbols2-Regular.ttf", "GenJyuuGothicX-Medium.ttf",
                     "SourceHanSans-Medium.ttc", "LiberationSans.ttf"]
    if names != expected:
        fail("Incorrect Unity title fallback order " + str(names))
        return
    var sample: Label
    var pool := current_scene.get_node(MAIN + "CoverList/SongCovers")
    for item in pool.find_children("Text", "Label", true, false):
        if item.is_visible_in_tree() and item.has_meta("size_range") and not item.text.is_empty():
            sample = item
            break
    if not sample:
        fail("The original difficulty badge is missing")
        return
    var limits: Vector2 = sample.get_meta("size_range")
    var original := sample.text
    var rect := sample.get_rect()
    var long_title := label.text
    if long_title.is_empty():
        fail("The bound song has no title")
        return
    var face := sample.get_theme_font("font")
    while face.get_string_size(long_title, HORIZONTAL_ALIGNMENT_LEFT, -1, ceili(limits.x)).x < rect.size.x * 2:
        long_title += label.text
    var draws := [0]
    var count_draw := func() -> void: draws[0] += 1
    sample.draw.connect(count_draw)
    sample.text = long_title
    await process_frame
    await process_frame
    var smallest := sample.get_theme_font_size("font_size")
    # Text is drawn before it is measured, so a new size needs a second pass.
    if draws[0] < 2:
        fail("The fitted text kept the glyphs of its previous size")
        return
    sample.draw.disconnect(count_draw)
    sample.text = original.left(1)
    await process_frame
    await process_frame
    var largest := sample.get_theme_font_size("font_size")
    sample.text = original
    if smallest != ceili(limits.x) or largest != floori(limits.y) or sample.get_rect() != rect:
        fail("Adaptive text changed the Unity rectangle or ignored its limits " + str([limits, smallest, largest, rect, sample.get_rect()]))
        return
    var centered := 0
    for item in current_scene.find_children("*", "Label", true, false):
        if item.vertical_alignment != VERTICAL_ALIGNMENT_CENTER or not item.is_visible_in_tree() or item.get_parent() is Container:
            continue
        # The offsets hold the converted rectangle even while Godot's fallback line box is taller.
        var authored: float = ((item.anchor_top + item.anchor_bottom) * item.get_parent_area_size().y + item.offset_top + item.offset_bottom) / 2
        if absf(item.position.y + item.size.y / 2 - authored) > 0.51:
            fail("A fallback line box moved a centered text " + str([item.get_path(), item.get_rect(), authored]))
            return
        centered += 1
    for path in ["CoverList/Inicators/List filtered", "CoverList/CenterCoverDisplayer/OnlineInfoDisplayer/CommentBox"]:
        if not await check_content_fit(current_scene.get_node(MAIN + path)):
            return
    print("GODOT_FONTS_PASSED ", names, " sizes ", smallest, " to ", largest, ", ", centered, " centered")
    finish()

# ContentSizeFitter resizes the panel around its pivot whenever the text changes.
func check_content_fit(panel: Control) -> bool:
    var content := panel.get_child(0)
    var slot := "normal_font" if content is RichTextLabel else "font"
    var hidden: Array[CanvasItem] = []
    var ancestor: Node = panel
    while ancestor is CanvasItem:
        if not ancestor.visible:
            hidden.append(ancestor)
            ancestor.show()
        ancestor = ancestor.get_parent()
    var original: String = content.text
    var padding: Vector4 = panel.get_meta("content_padding")
    var widths: Array[float] = []
    var pivots: Array[float] = []
    var draws := [0]
    var count_draw := func() -> void: draws[0] += 1
    content.draw.connect(count_draw)
    for value in ["Majdata", "Majdata Majdata Majdata"]:
        draws[0] = 0
        content.text = value
        await process_frame
        await process_frame
        var font: Font = content.get_theme_font(slot)
        var text_width := font.get_string_size(value, HORIZONTAL_ALIGNMENT_LEFT, -1, content.get_theme_font_size(slot + "_size")).x
        widths.append(panel.size.x)
        pivots.append(panel.position.x + panel.size.x * panel.pivot_offset_ratio.x)
        if absf(panel.size.x - text_width - padding.x - padding.z) > 1.01 or content.get_line_count() != 1:
            fail("A ContentSizeFitter did not follow its text " + str([panel.get_path(), panel.size, text_width, content.get_line_count()]))
            return false
        if draws[0] < 2:
            fail("The fitted text kept the clip of its previous size " + str(panel.get_path()))
            return false
    content.draw.disconnect(count_draw)
    content.text = original
    for item in hidden:
        item.hide()
    if widths[1] <= widths[0] or absf(pivots[1] - pivots[0]) > 0.01:
        fail("A ContentSizeFitter moved its pivot " + str([panel.get_path(), widths, pivots]))
        return false
    return true

func check_marquee() -> void:
    var label: Label = current_scene.get_node(MAIN + "CoverList/CenterCoverDisplayer/ChartMetadataDisplayer/Title")
    var short_text := label.text
    var pose := label.get_rect()
    var controls: Vector3 = label.get_meta("marquee")
    var original_limit := label.visible_characters
    var original_clip := label.clip_contents
    var wide := short_text
    var font := label.get_theme_font("font")
    var size := label.get_theme_font_size("font_size")
    if wide.is_empty() or controls.y <= 0 or pose.size.x <= 0:
        fail("Invalid original chart title or scroll parameters")
        return
    while font.get_string_size(wide, HORIZONTAL_ALIGNMENT_LEFT, -1, size).x < pose.size.x * 2:
        wide += short_text
    label.text = wide
    await process_frame
    await process_frame
    var initial := label.get_node_or_null("Marquee Text") as Label
    var copy := label.get_node_or_null("Marquee Copy") as Label
    if not initial or not copy or not label.clip_contents or label.visible_characters != 0:
        fail("The two original marquee strings were not bound to the converted viewport")
        return
    if initial.text != wide or copy.text != wide or label.get_rect() != pose:
        fail("The loop changed its content or the Unity text rectangle")
        return
    var distance := initial.size.x + pose.size.x * controls.z
    if absf(copy.position.x - initial.position.x - distance) > 0.01:
        fail("The configured gap between marquee runs was lost")
        return
    await create_timer(controls.x * 0.8).timeout
    if not is_zero_approx(initial.position.x):
        fail("The Unity marquee start delay was skipped")
        return
    await create_timer(controls.x * 0.2 + 0.6).timeout
    var moved := -initial.position.x
    if absf(moved - 0.6 * controls.y) > controls.y * 0.15 or absf(copy.position.x + moved - distance) > 0.01:
        fail("The source title scroll speed or second run is incorrect " + str(moved))
        return
    label.hide()
    await process_frame
    await process_frame
    label.show()
    await process_frame
    await process_frame
    if not is_zero_approx(initial.position.x):
        fail("A reactivated marquee did not resume at the original start")
        return
    label.text = short_text
    await process_frame
    await process_frame
    if initial.visible or copy.visible or label.visible_characters != original_limit or label.clip_contents != original_clip:
        fail("The short title retained the marquee mask or duplicate strings")
        return
    print("GODOT_MARQUEE_PASSED ", moved, " px in 0.6s, gap ", distance - initial.size.x)
    finish()

func check_carousel() -> void:
    var covers: Control = current_scene.get_node(MAIN + "CoverList/SongCovers")
    var previews: Control = current_scene.get_node(MAIN + "CoverList/Thumbnails")
    var details: Label = current_scene.get_node(MAIN + "CoverList/CenterCoverDisplayer/ChartMetadataDisplayer/Title")
    var progress: Label = current_scene.get_node(MAIN + "CoverList/Progress")
    var title := details.text
    var pool := covers.get_children()
    var original: Control = covers.get_child(-1)
    var art: TextureRect = original.get_node("SongCover")
    var ring: Control = original.get_node("LevelColor")
    if not original.visible or absf(art.size.x - 285.0) > 0.01 or not is_equal_approx(original.scale.x, 1.0):
        fail("The original pool did not move the selected cover to the front")
        return
    if not ring.visible or absf(ring.size.x - 310.0) > 0.01:
        fail("Incorrect centered difficulty ring")
        return
    send_key(KEY_RIGHT, true)
    await process_frame
    await process_frame
    send_key(KEY_RIGHT, false)
    await create_timer(0.06).timeout
    var x := original.position.x + original.size.x / 2.0 - covers.size.x / 2.0
    var delta := -x / 264.0
    var eased := smoothstep(0.0, 1.0, delta)
    var scale := lerpf(1.0, 0.86, eased)
    var alpha := smoothstep(0.0, 1.0, 1.0 - eased)
    var width := lerpf(145.0, 285.0, alpha)
    if delta <= 0.0 or delta >= 1.0 or absf(original.scale.x - scale) > 0.001:
        fail("The shared cover position and scale tracks disagreed %s" % [delta])
        return
    if absf(art.size.x - width) > 0.02 or absf(ring.self_modulate.a - alpha) > 0.001 or details.text != title:
        fail("Cover, ring and delayed details did not share the original cursor")
        return
    if not progress.text.begins_with("2/"):
        fail("Desired cursor failed to advance ahead of presentation")
        return
    await key_stroke(KEY_LEFT)
    if details.text != title or not progress.text.begins_with("1/") or covers.get_child(-1) != original:
        fail("A stale completion overwrote the reversed selection")
        return
    for i in range(7):
        await key_stroke(KEY_RIGHT)
    var visible_covers := 0
    var visible_previews := 0
    for slot in covers.get_children():
        if not pool.has(slot):
            fail("Scrolling allocated a replacement slot")
            return
        if slot.visible:
            visible_covers += 1
    for slot in previews.get_children():
        if slot.visible:
            visible_previews += 1
    if visible_covers != 7 or visible_previews != 13 or selected_level() == "":
        fail("Unexpected source binding window %s" % [[visible_covers, visible_previews]])
        return
    # The default filter of the canvas has to sample the mipmaps of covers and sprites.
    var checker := checkerboard(1024, Color.WHITE)
    checker.generate_mipmaps()
    var selected: TextureRect = covers.get_child(-1).get_node("SongCover")
    selected.texture = ImageTexture.create_from_image(checker)
    await process_frame
    var picture := region_image()
    var screen: Rect2 = current_scene.get_node(MAIN.trim_suffix("/")).get_global_rect()
    var ratio := picture.get_width() / screen.size.x
    var area := selected.get_global_rect()
    if not is_even(picture, Vector2i((area.get_center() - screen.position) * ratio), int(area.size.x * ratio / 8)):
        fail("A minified cover is not sampled from its mipmaps")
        return
    print("GODOT_CAROUSEL_VALIDATION_PASSED original pool, 7 covers, 13 thumbnails, reversal and ring")
    finish()

func sensor_center(name: String) -> Vector2:
    var sensors: Node2D = root.get_node("PlayerSession/IOManager")
    var polygon: PackedVector2Array = sensors.get_node(name).get_meta("sensor_triangles")
    return sensors.to_global((polygon[0] + polygon[1] + polygon[2]) / 3)

func swipe_three(left: bool) -> void:
    # QuickSlide_OppositeSwipesCancelPendingSteps uses C, then simultaneous B7/E7 or B3/E3.
    var names := ["C1", "B7", "E7"] if left else ["C1", "B3", "E3"]
    var points: Array[Vector2] = []
    for name in names:
        points.append(sensor_center(name))
    # Timer timeouts run after input dispatch. Submit C on a process boundary so it gets
    # its own published frame before the two simultaneous outer contacts.
    await process_frame
    contact(points[0], true, 0)
    await process_frame
    contact(points[1], true, 1)
    contact(points[2], true, 2)
    await process_frame
    for index in range(3):
        contact(points[index], false, index)
    await process_frame

func check_reverse_swipe() -> void:
    var progress: Label = current_scene.get_node(MAIN + "CoverList/Progress")
    var title: Label = current_scene.get_node(MAIN + "CoverList/CenterCoverDisplayer/ChartMetadataDisplayer/Title")
    var origin := progress.text
    var original_collection := selected_collection()
    var song := title.text
    if origin.get_slice("/", 0) != "1" or int(origin.get_slice("/", 1)) < 10:
        fail("The original swipe test requires at least ten songs in All")
        return
    # Confirm each direction separately so a pair of ignored gestures cannot pass the cancellation check.
    await swipe_three(true)
    await create_timer(0.75).timeout
    if progress.text.get_slice("/", 0) != "10":
        fail("C-B7/E7 did not advance nine steps " + progress.text)
        return
    await swipe_three(false)
    await create_timer(0.75).timeout
    if progress.text != origin or title.text != song or selected_collection() != original_collection:
        fail("C-B3/E3 did not return to the first song " + progress.text + " " + selected_collection())
        return
    await swipe_three(true)
    await swipe_three(false)
    var until := Time.get_ticks_msec() + 700
    while Time.get_ticks_msec() < until:
        if progress.text != origin or title.text != song or selected_collection() != original_collection:
            fail("Opposite swipes left pending steps " + progress.text + " " + selected_collection())
            return
        await process_frame
    print("GODOT_REVERSE_SWIPE_PASSED C-B7/E7 and C-B3/E3")
    finish()

func check_collections() -> void:
    var progress := MAIN + "CoverList/Progress"
    var heart_path := MAIN + "CoverList/CenterCoverDisplayer/Favorite/icon"
    var title_path := MAIN + "CoverList/CenterCoverDisplayer/ChartMetadataDisplayer/Title"
    var song: String = current_scene.get_node(title_path).text
    var heart: TextureRect = current_scene.get_node(heart_path)
    # A fresh profile starts with the first chart folder, as the original storage orders it.
    if selected_collection() != "Original":
        fail("The first source collection was not selected " + selected_collection())
        return
    for tab in current_scene.get_node(MAIN + "CollectionList/Collections").get_children():
        var viewport: Control = tab.get_node("TitleViewport")
        var name_label: Label = viewport.get_node("Name")
        if tab.visible and absf(name_label.position.y + name_label.size.y / 2 - viewport.size.y / 2) > 0.51:
            fail("A collection title left the middle of its tab " + str([name_label.position, name_label.size]))
            return
    var award: Label = current_scene.get_node(MAIN + "CoverList/CenterCoverDisplayer/MaiScoreDisplayer/AP/Rate (1)")
    if award.clip_text or award.grow_horizontal != Control.GROW_DIRECTION_BOTH:
        fail("An unwrapped source text is cut at its rectangle")
        return
    await key_stroke(KEY_PAGEDOWN)
    if selected_collection() != "All" or heart.texture != heart.get_meta("add_icon"):
        fail("The original All collection and add icon were not bound")
        return
    await key_stroke(KEY_F)
    if heart.texture != heart.get_meta("add_icon"):
        fail("A short B2 press added a favorite")
        return
    await hold(KEY_F, 0.63)
    if heart.texture != heart.get_meta("remove_icon"):
        fail("B2 did not add the selected song")
        return
    await key_stroke(KEY_PAGEDOWN)
    if selected_collection() != "MyFavorites" or current_scene.get_node(progress).text != "1/1":
        fail("The favorites collection was not refreshed")
        return
    send_key(KEY_F3, true)
    await scene_named("Empty")
    send_key(KEY_F3, false)
    await scene_named("List")
    if selected_collection() != "MyFavorites" or current_scene.get_node(title_path).text != song:
        fail("Refreshing the library lost the favorite or the current collection")
        return
    var filename := storage.get_current_dir().path_join("MaiCharts/MyFavorites.json")
    var export_data = JSON.parse_string(FileAccess.get_file_as_string(filename))
    if not export_data or export_data.get("SongHashs", []).size() != 1:
        fail("The original favorite export was not persisted")
        return
    await hold(KEY_F, 0.65)
    heart = current_scene.get_node(heart_path)
    if heart.texture != heart.get_meta("add_icon") or current_scene.get_node(MAIN + "CoverList/WhenCollectionIsEmpty").visible or current_scene.get_node(title_path).text != song:
        fail("Toggling the favorite rebound the visible list")
        return
    await key_stroke(KEY_PAGEUP)
    await key_stroke(KEY_PAGEDOWN)
    if selected_collection() != "MyFavorites" or not current_scene.get_node(MAIN + "CoverList/WhenCollectionIsEmpty").visible:
        fail("The emptied favorites did not show the empty panel " + selected_collection())
        return
    await key_stroke(KEY_LEFT)
    if selected_collection() != "All":
        fail("Leaving the empty collection did not restore All")
        return
    await key_stroke(KEY_PAGEUP)
    if selected_collection() != "Original":
        fail("Cannot reach the packaged collection")
        return
    await key_stroke(KEY_PAGEDOWN)
    var center := (current_scene.get_node(MAIN.trim_suffix("/")) as Control).get_global_rect().get_center()
    for point in [Vector2.UP.rotated(1.5 * PI / 4) * 220, Vector2.RIGHT * 48, Vector2.UP.rotated(5.5 * PI / 4) * 220]:
        contact(center + point, true)
        await process_frame
        await process_frame
        contact(center + point, false)
        await process_frame
    await create_timer(0.65).timeout
    if current_scene.get_node(progress).text.get_slice("/", 0) != "10":
        fail("The source B2-C-B6 swipe did not advance nine songs " + current_scene.get_node(progress).text)
        return
    print("GODOT_COLLECTION_VALIDATION_PASSED ", song, " add, refresh, remove, swipe")
    finish()

func check_course(force_exit: bool) -> void:
    # Use the production favorite export to obtain the installed charts' stable simai hashes.
    var title_path := MAIN + "CoverList/CenterCoverDisplayer/ChartMetadataDisplayer/Title"
    await hold(KEY_F, 0.6)
    await key_stroke(KEY_LEFT)
    await key_stroke(KEY_LEFT)
    if current_scene.get_node(title_path).text != "EX-AID":
        fail("Second course chart was not found")
        return
    await hold(KEY_F, 0.6)
    await key_stroke(KEY_E)
    await scene_named("SortFind")
    await key_stroke(KEY_ESCAPE)
    await scene_named("List")
    var library := storage.get_current_dir().path_join("MaiCharts")
    var course = JSON.parse_string(FileAccess.get_file_as_string(library.path_join("MyFavorites.json")))
    if not course or course.get("SongHashs", []).size() != 2:
        fail("Missing original song hashes for the test course")
        return
    var initial_hp := 1 if force_exit else 5000
    # Keep the integer damage table in DanInfo. Godot parses JSON numbers as floats.
    course.erase("Damages")
    course.Name = "MAJTITLE + EX-AID"
    course.SongLevels = [0, 3]
    course.StartHP = initial_hp
    course.RestoreHP = 10
    course.IsPlayList = false
    course.IsForceGameover = force_exit
    course.Mods = {"PlaybackSpeed": 2.0}
    var manifest := FileAccess.open(library.path_join("course.json"), FileAccess.WRITE)
    manifest.store_string(JSON.stringify(course))
    manifest.close()
    send_key(KEY_F3, true)
    await scene_named("Empty")
    send_key(KEY_F3, false)
    await scene_named("List")
    for i in range(5):
        if selected_collection() == course.Name:
            break
        await key_stroke(KEY_PAGEDOWN)
    if selected_collection() != course.Name:
        fail("Failed to rebind the course after refresh")
        return
    await key_stroke(KEY_ENTER)
    var expected_total := 0.0
    for stage in range(1 if force_exit else 2):
        await scene_named("Game")
        var track: AudioStreamPlayer = current_scene.get_node("NoteAudioManager")
        while not track.playing:
            await process_frame
        var heading: String = current_scene.get_node(SUB + "Static/ChartInfo/Metadata/Title").text
        var source_length: float = [87.824, 110.982][stage]
        var tempo_ok: bool = abs(track.stream.get_length() * 2.0 - source_length) < 0.2 and track.pitch_scale == 1
        if heading != ["MAJTITLE", "EX-AID"][stage] or not tempo_ok:
            fail("The course order or playback override did not reach the game")
            return
        var life: Label = current_scene.get_node(MAIN + "CenterInfoDisplayer")
        if int(life.text) != initial_hp:
            fail("Incorrect initial or recovered life at stage " + str(stage + 1) + " " + life.text)
            return
        var section: Control = current_scene.get_node(SUB + "Dynamic/Time")
        await process_frame
        if not check_timebar(section, current_scene.Seconds, track.stream.get_length() * 2.0):
            return
        if info_header().text != "LIFE":
            fail("The life display has no title")
            return
        while info_header().scale.x != 1:
            await process_frame
        if force_exit:
            break
        if stage == 0:
            await at_beat(track, 8, 0.0, 2.0)
            await key_stroke(KEY_C)
            await at_beat(track, 187, 0.0, 2.0)
            if info_header().scale.x != 1:
                fail("The title of the life display was hidden")
                return
            var counts := live_counts()
            if counts != Vector2i(1, 38) or int(life.text) >= initial_hp:
                fail("The first stage did not apply course life damage " + str(counts))
                return
            initial_hp = int(life.text) + 10
        await scene_named("Result")
        while not current_scene.get_node(MAIN + "Buttons/Button4").visible:
            await process_frame
        var played_level: Label = current_scene.get_node(MAIN + "SongInfo/EmbeddedSongCoverDisplayer/LevelCircle/Level")
        if played_level.text != ["3", "9+"][stage]:
            fail("Result metadata does not match the course stage " + str(stage))
            return
        var accuracy := float(current_scene.get_node(MAIN + "SongResult/Acc/Current").text.trim_suffix("%"))
        expected_total += accuracy
        if stage == 0 and accuracy <= 0:
            fail("The played stage did not contribute to the course total")
            return
        await key_stroke(KEY_ENTER)
    await scene_named("TotalResult")
    var rows := current_scene.get_node(MAIN + "SongDisplayers")
    var hp: Label = current_scene.get_node(MAIN + "HPDisplayer/Text")
    var total: String = current_scene.get_node(MAIN + "AchievementDisplayer/Achievement").text
    if current_scene.get_node(MAIN + "Title").text != course.Name or rows.get_child(2).visible:
        fail("Course name or displayer count mismatch")
        return
    if rows.get_child(0).get_node("Title").text != "MAJTITLE" or rows.get_child(1).get_node("Title").text != "EX-AID":
        fail("Course order changed on the final panel")
        return
    if force_exit:
        if hp.text != "0/1" or rows.get_child(1).get_node("Achievement").text != "---.----%":
            fail("Force game over did not keep unplayed stages empty")
            return
    elif abs(float(total.trim_suffix("%")) - expected_total) > 0.0002 or int(hp.text.get_slice("/", 0)) <= 0:
        fail("Wrong course total or final life " + total + " " + hp.text)
        return
    print("[Validation] Course total ", total, " HP ", hp.text)
    await create_timer(1.1).timeout
    await key_stroke(KEY_C)
    await scene_named("List")
    if selected_collection() != course.Name:
        fail("The selected course was lost")
        return
    print("GODOT_COURSE_VALIDATION_PASSED force_exit=", force_exit)
    finish()

func practice_seconds(label: Label) -> float:
    return label.text.get_slice(":", 0).to_float() * 60 + label.text.get_slice(":", 1).to_float()

func check_practice() -> void:
    send_key(KEY_C, true)
    await create_timer(1.12).timeout
    send_key(KEY_C, false)
    await scene_named("Practice")
    var graph: TextureRect = current_scene.get_node(MAIN + "Image/ChartAnalyzer")
    while not graph.texture or not current_scene.has_node("Preview"):
        await process_frame
    var preview: AudioStreamPlayer = current_scene.get_node("Preview")
    while not preview.playing:
        await process_frame
    await process_frame
    var start: Label = current_scene.get_node(MAIN + "Text (TMP) (2)")
    var end: Label = current_scene.get_node(MAIN + "Text (TMP) (3)")
    var speed: Label = current_scene.get_node(MAIN + "PlaybackSpeed/Value")
    if graph.texture.get_width() != int(graph.size.x) or practice_seconds(end) < 87.0:
        fail("Practice preview did not use the selected chart and original graph rectangle")
        return
    await key_stroke(KEY_UP)
    if not is_equal_approx(speed.text.to_float(), 1.01):
        fail("Practice speed did not change")
        return
    await key_stroke(KEY_RIGHT)
    if abs(practice_seconds(start) - 0.2) > 0.005:
        fail("Practice fine adjustment failed " + start.text)
        return
    send_key(KEY_RIGHT, true)
    while practice_seconds(start) < 5:
        await process_frame
    send_key(KEY_RIGHT, false)
    await process_frame
    send_key(KEY_PAGEUP, true)
    while practice_seconds(end) > 9.5:
        await process_frame
    send_key(KEY_PAGEUP, false)
    await process_frame
    var selection: Control = graph.get_node("Image")
    var width := (practice_seconds(end) - practice_seconds(start)) / preview.stream.get_length()
    if abs(selection.size.x / graph.size.x - width) > 0.002:
        fail("Practice highlight does not match the selected range")
        return
    var saved := start.text
    print("[Validation] Practice interval ", saved, " to ", end.text, " at ", speed.text)
    await key_stroke(KEY_ENTER)
    await scene_named("Game")
    var first := current_scene.get_instance_id()
    var track: AudioStreamPlayer = current_scene.get_node("NoteAudioManager")
    while not track.playing:
        await process_frame
    var rate_ok: bool = abs(track.stream.get_length() * 1.01 - 87.824) < 0.2 and track.pitch_scale == 1
    if abs(track.get_playback_position() * 1.01 - 2.04) > 0.4 or not rate_ok:
        fail("Practice preroll or rate was not applied")
        return
    var opened := float(current_scene.Seconds)
    while info_header().scale.x != 1:
        await process_frame
    while info_header().scale.x > 0.001:
        await process_frame
    var visible_for := float(current_scene.Seconds) - opened
    print("[Validation] Practice score title hidden after ", visible_for)
    if visible_for > 1.5:
        fail("The score title stayed visible in practice")
        return
    await at_beat(track, 16, 0.0, 1.01)
    await key_stroke(KEY_D)
    if live_counts() != Vector2i(1, 0):
        fail("Expected only the selected range to be judged")
        return
    while current_scene and current_scene.get_instance_id() == first:
        await process_frame
    await scene_named("Game")
    track = current_scene.get_node("NoteAudioManager")
    while not track.playing:
        await process_frame
    if live_counts() != Vector2i.ZERO:
        fail("Practice counters carried over to the next round")
        return
    await skip_track("Practice")
    while not current_scene.get_node(MAIN + "Image/ChartAnalyzer").texture:
        await process_frame
    await process_frame
    if current_scene.get_node(MAIN + "Text (TMP) (2)").text != saved:
        fail("Practice time range was lost after returning from gameplay")
        return
    await key_stroke(KEY_ESCAPE)
    await scene_named("List")
    var system = JSON.parse_string(FileAccess.get_file_as_string(storage.get_current_dir().path_join("system-settings.json")))
    if not system or system.has("Mod"):
        fail("Transient game modifiers were serialized")
        return
    if current_scene.get_node(MAIN + "CoverList/CenterCoverDisplayer/MaiScoreDisplayer").visible:
        fail("A practice score was written to the normal song record")
        return
    await key_stroke(KEY_ENTER)
    await scene_named("Game")
    track = current_scene.get_node("NoteAudioManager")
    while not track.playing:
        await process_frame
    if track.pitch_scale != 1 or track.get_playback_position() > 1:
        fail("The next normal round retained the practice transport")
        return
    if not await cancel_round(track):
        return
    print("GODOT_PRACTICE_VALIDATION_PASSED")
    finish()

func view_hud() -> Array:
    var labels := []
    for item in ["CenterDisplayer/ComboText", "ObjectRate", "JudgeResult/JudgeResultCount", "TimeText"]:
        labels.append(current_scene.get_node("Main_Display/" + item).text)
    return labels

# Requests may complete out of order. Replies of the skipped type belong to an earlier request.
func editor_request(peer: WebSocketPeer, command: String, response: String, payload := {}, skipped := "") -> Dictionary:
    var request := JSON.stringify({"requestType": command, "requestData": payload})
    if peer.send_text(request) != OK:
        fail("Cannot send the editor command " + command)
        return {}
    var timeout := Time.get_ticks_msec() + 12000
    while Time.get_ticks_msec() < timeout:
        await process_frame
        peer.poll()
        if peer.get_ready_state() == WebSocketPeer.STATE_CLOSED:
            fail("Editor socket closed during " + command)
            return {}
        while peer.get_available_packet_count():
            var envelope = JSON.parse_string(peer.get_packet().get_string_from_utf8())
            if envelope.responseType == "Heartbeat" or envelope.responseType == skipped:
                continue
            if envelope.responseType != response:
                fail("Unexpected response type " + str(envelope.responseType) + " for " + command)
                return {}
            return envelope.responseData
    fail("Timed out waiting for " + command)
    return {}

func open_view_settings() -> bool:
    var settings: Control = current_scene.get_node("Main_Display/SettingButton")
    var hit := settings.get_global_rect().get_center()
    print("[Validation] Settings button at ", hit, " viewport ", root.get_visible_rect(), " visible ", settings.is_visible_in_tree())
    # Keep GUI capture intact across the down and up events of a single synchronous click.
    root.gui_disable_input = false
    for pressed in [true, false]:
        var click := InputEventMouseButton.new()
        click.position = hit
        click.global_position = hit
        click.button_index = MOUSE_BUTTON_LEFT
        click.pressed = pressed
        root.push_input(click, true)
    root.gui_disable_input = true
    var ready_by := Time.get_ticks_msec() + 6000
    while (not current_scene or current_scene.name != "Setting") and Time.get_ticks_msec() < ready_by:
        await process_frame
    if not current_scene or current_scene.name != "Setting":
        fail("The editor settings button did not open the source settings")
        return false
    await scene_named("Setting")
    return true

func check_view() -> void:
    await scene_named("View")
    # A headless window keeps its portrait size, while the player turns a real one.
    if DisplayServer.get_name() == "headless":
        root.size = root.content_scale_size
        await process_frame
        await process_frame
    # The scaler of the persistent portrait canvas fits its height of 1920 units into the landscape preview.
    var shown: Rect2 = root.get_node("PlayerSession/Canvas_Background/Sub_Display/BG").get_global_rect()
    var preview := root.get_visible_rect().size
    var unit := preview.y / 1920
    var expected := Rect2(preview.x / 2 - 540 * unit, 0, 1080 * unit, 450 * unit)
    if not shown.position.is_equal_approx(expected.position) or shown.size.distance_to(expected.size) > 2:
        fail("The persistent background does not fit the editor preview " + str([shown, expected]))
        return
    var peer := WebSocketPeer.new()
    if peer.connect_to_url("ws://127.0.0.1:8083/majdata") != OK:
        fail("Cannot connect to the local View service")
        return
    while peer.get_ready_state() == WebSocketPeer.STATE_CONNECTING:
        peer.poll()
        await process_frame
    var status := await editor_request(peer, "State", "Ok")
    if status.get("State") != "Idle":
        fail("The initial editor state is incorrect")
        return
    var folder := ProjectSettings.globalize_path("res://../Assets/StreamingAssets/MaiCharts/Original/MAJTITLE/")
    var chart := FileAccess.get_file_as_string(folder + "maidata.txt").replace("\r\n", "\n")
    var fumen := chart.get_slice("&inote_1=", 1).get_slice("\n&", 0)
    var first := chart.get_slice("&first=", 1).get_slice("\n", 0).to_float()
    var hud := view_hud()
    # A wide picture shows whether the source aspect is retained.
    var picture := storage.get_current_dir().path_join("wide.png")
    Image.create(640, 360, false, Image.FORMAT_RGB8).save_png(picture)
    # The source handler returns at its first await, so State answers while the track is still loading.
    peer.send_text(JSON.stringify({"requestType": "Load", "requestData": {
        "TrackPath": folder + "track.opus", "ImagePath": picture, "VideoPath": ""}}))
    status = await editor_request(peer, "State", "Ok")
    if status.get("State") != "Busy":
        fail("A State request waited for the pending Load " + str(status))
        return
    status = await editor_request(peer, "State", "LoadOk", {}, "Ok")
    if status.get("State") != "Loaded":
        fail("Editor failed to load the installed song")
        return
    var cover: TextureRect = current_scene.get_node("Background/BackgroundCanvas/Cover")
    # BGManager shows its default cover, which the converted project replaces with one black pixel.
    if cover.texture.get_size() != Vector2.ONE:
        fail("The cover was shown before a chart was parsed for Play")
        return
    if not native_audio and current_scene.SourceVolume != 1:
        fail("The editor track did not keep the source unit volume " + str(current_scene.SourceVolume))
        return
    status = await editor_request(peer, "Play", "PlayStarted", {
        "StartAt": 3.0, "SimaiFumen": fumen, "Offset": first, "Speed": 1.0
    })
    if status.get("State") != "Playing":
        fail("Editor did not enter playback")
        return
    if cover.texture.get_width() != 640 or cover.self_modulate != Color.WHITE or not cover.scale.is_equal_approx(Vector2(1, 360.0 / 640.0)):
        fail("The preview changed the source cover size or brightness " + str([cover.texture, cover.self_modulate, cover.scale]))
        return
    var player: AudioStreamPlayer = current_scene.Mixer
    if native_audio != current_scene.HasNativeAudio or native_audio == is_instance_valid(player):
        fail("Editor playback ignored the active audio backend")
        return
    if native_audio:
        var peak_only := OS.get_cmdline_user_args().has("--peak-only")
        if current_scene.NormalizingLoudness == peak_only:
            fail("The original volume option was not applied to the editor channel")
            return
        if current_scene.SourceVolume <= 0 or not is_equal_approx(current_scene.SourceVolume, current_scene.SourceGain):
            fail("The source gain does not agree with the original BASS measurement")
            return
        print("[Validation] Editor normalization ", current_scene.NormalizingLoudness, " gain ", current_scene.SourceVolume)
    await create_timer(1.2).timeout
    if native_audio and (not current_scene.HasAnswerTrack or abs(current_scene.MusicPosition - current_scene.AnswerPosition) > 0.08):
        fail("The editor failed to align the native answer and music tracks")
        return
    if not current_scene.IsMusicPlaying or current_scene.CriticalCount != 1:
        fail("Editor did not apply autoplay to the first source note " + str(current_scene.CriticalCount))
        return
    if view_hud() != hud:
        fail("The preview wrote source labels that the original View leaves untouched " + str(view_hud()))
        return
    status = await editor_request(peer, "Pause", "PlayPaused")
    var paused_audio: bool = not current_scene.IsMusicPlaying if native_audio else player.stream_paused
    if status.get("State") != "Paused" or not paused_audio:
        fail("Editor pause did not reach the mixer")
        return
    var clock: float = current_scene.Seconds
    if not check_timebar(current_scene.get_node("Main_Display/Time"), clock, current_scene.MusicDuration):
        return
    var paused: float = status.Timeline
    await create_timer(0.3).timeout
    status = await editor_request(peer, "State", "Ok")
    if abs(float(status.Timeline) - paused) > 0.0001:
        fail("Editor timeline advanced while paused")
        return
    status = await editor_request(peer, "Resume", "PlayResumed")
    await create_timer(0.45).timeout
    status = await editor_request(peer, "State", "Ok")
    print("[Validation] Editor resume from ", paused, " to ", status.Timeline, ", mixer ", audio_time(player))
    if status.get("State") != "Playing" or float(status.Timeline) <= paused + 0.3:
        fail("Editor did not resume")
        return
    status = await editor_request(peer, "Stop", "PlayStopped")
    if status.get("State") != "Loaded" or status.Timeline != 0 or current_scene.IsMusicPlaying:
        fail("Editor stop did not clear timing and retain the loaded media")
        return
    if cover.texture.get_size() != Vector2.ONE or cover.scale != Vector2.ONE:
        fail("Editor stop did not restore the default cover " + str([cover.texture, cover.scale]))
        return
    var stream_id := player.stream.get_instance_id() if player else 0
    if not await open_view_settings():
        return
    peer.poll()
    while peer.get_available_packet_count():
        peer.get_packet()
    await create_timer(1.15).timeout
    peer.poll()
    var heartbeat := false
    while peer.get_available_packet_count():
        var packet = JSON.parse_string(peer.get_packet().get_string_from_utf8())
        if packet.responseType == "Heartbeat" and packet.responseData.State == "Loaded":
            heartbeat = true
    if not heartbeat or peer.get_ready_state() != WebSocketPeer.STATE_OPEN:
        fail("The editor heartbeat or connection stopped while viewing settings")
        return
    await key_stroke(KEY_ESCAPE)
    await scene_named("View")
    status = await editor_request(peer, "State", "Ok")
    player = current_scene.Mixer
    var retained: bool = current_scene.HasNativeAudio if native_audio else player and player.stream and player.stream.get_instance_id() == stream_id
    if status.get("State") != "Loaded" or not retained:
        fail("The original editor stream was lost while editing settings")
        return
    cover = current_scene.get_node("Background/BackgroundCanvas/Cover")
    if cover.texture.get_width() != 640:
        fail("The loaded cover was not restored with the View scene")
        return
    print("[Validation] View settings retained heartbeat, connection and loaded media")
    status = await editor_request(peer, "Play", "PlayStarted", {
        "StartAt": 7.0, "SimaiFumen": fumen, "Offset": first, "Speed": 1.0
    })
    await create_timer(0.8).timeout
    if current_scene.CriticalCount != 1 or current_scene.MissCount != 0:
        fail("Editor restart did not clamp the chart at the requested time")
        return
    await editor_request(peer, "Stop", "PlayStopped")
    status = await editor_request(peer, "Play", "PlayStarted", {
        "StartAt": 0.0, "SimaiFumen": fumen, "Offset": first, "Speed": 1.25
    })
    var started := Time.get_ticks_msec()
    await create_timer(1.0).timeout
    status = await editor_request(peer, "State", "Ok")
    var elapsed := (Time.get_ticks_msec() - started) / 1000.0
    var speed := (float(status.Timeline) + first) / elapsed
    if abs(speed - 1.25) > 0.08 or current_scene.HasAnswerTrack or not current_scene.IsMusicPlaying:
        fail("The editor did not use its speed-dependent answer path " + str([speed, status]))
        return
    print("[Validation] Editor speed ", speed, " music ", current_scene.MusicPosition)
    await editor_request(peer, "Pause", "PlayPaused")
    status = await editor_request(peer, "Stop", "PlayStopped")
    if status.get("State") != "Loaded" or current_scene.IsMusicPlaying:
        fail("Stopping a paused editor preview did not release its channels")
        return
    if OS.get_cmdline_user_args().has("--editor-video"):
        var movie_dir := folder.trim_suffix("/").get_base_dir().path_join("EX-AID")
        var other := FileAccess.get_file_as_string(movie_dir.path_join("maidata.txt")).replace("\r\n", "\n")
        var expert := other.get_slice("&inote_4=", 1).get_slice("\n&", 0)
        var offset := other.get_slice("&first=", 1).get_slice("\n", 0).to_float()
        status = await editor_request(peer, "Load", "LoadOk", {
            "TrackPath": movie_dir.path_join("track.opus"), "ImagePath": movie_dir.path_join("bg.png"),
            "VideoPath": movie_dir.path_join("bg.mp4")
        })
        if status.get("State") != "Loaded":
            fail("Editor did not replace the old track with EX-AID")
            return
        var surface: TextureRect = current_scene.get_node("Background/BackgroundCanvas/VideoRenderer")
        var movie_cover: TextureRect = current_scene.get_node("Background/BackgroundCanvas/Cover")
        for start_at in [28.0, 5.0]:
            await editor_request(peer, "Play", "PlayStarted", {
                "StartAt": start_at, "SimaiFumen": expert, "Offset": offset, "Speed": 1.0
            })
            # The source prepares the first frame before it answers Play.
            if not surface.visible or not surface.texture or movie_cover.visible or current_scene.VideoPosition < 0:
                fail("The first movie frame was not ready when playback started")
                return
            if surface.self_modulate != Color.WHITE:
                fail("The movie did not share the material of the cover " + str(surface.self_modulate))
                return
            await create_timer(1.1).timeout
            var frame: float = current_scene.VideoPosition
            print("[Validation] Editor EX-AID seek ", start_at, " music ", current_scene.MusicPosition, " video ", frame)
            if not surface.is_visible_in_tree() or not surface.texture or abs(frame - current_scene.MusicPosition) > 0.2:
                fail("Editor movie did not follow the requested position")
                return
            await editor_request(peer, "Pause", "PlayPaused")
            var paused_frame: float = current_scene.VideoPosition
            await create_timer(0.15).timeout
            if paused_frame != current_scene.VideoPosition:
                fail("The editor video advanced while paused")
                return
            await editor_request(peer, "Resume", "PlayResumed")
            await create_timer(0.4).timeout
            if current_scene.VideoPosition < paused_frame + 0.2:
                fail("Editor movie failed to resume")
                return
            await editor_request(peer, "Stop", "PlayStopped")
            if surface.visible or surface.texture or movie_cover.texture.get_size() != Vector2.ONE:
                fail("The editor retained a stale movie frame after Stop")
                return
        # Returning to View prepares the movie again without starting its clock.
        if not await open_view_settings():
            return
        await key_stroke(KEY_ESCAPE)
        await scene_named("View")
        surface = current_scene.get_node("Background/BackgroundCanvas/VideoRenderer")
        movie_cover = current_scene.get_node("Background/BackgroundCanvas/Cover")
        while not surface.visible:
            await process_frame
        await create_timer(0.3).timeout
        status = await editor_request(peer, "State", "Ok")
        if status.get("State") != "Loaded" or movie_cover.visible or current_scene.VideoPosition > 0.1:
            fail("The movie was not prepared with the View scene " + str([status, current_scene.VideoPosition]))
            return
        # A file without a video stream keeps the cover and does not stop the preview.
        await editor_request(peer, "Load", "LoadOk", {
            "TrackPath": movie_dir.path_join("track.opus"), "ImagePath": movie_dir.path_join("bg.png"),
            "VideoPath": movie_dir.path_join("track.opus")
        })
        status = await editor_request(peer, "Play", "PlayStarted", {
            "StartAt": 5.0, "SimaiFumen": expert, "Offset": offset, "Speed": 1.0
        })
        if status.get("State") != "Playing" or not movie_cover.visible or movie_cover.texture.get_width() == 1 or surface.visible:
            fail("The cover did not replace an unreadable movie")
            return
        await editor_request(peer, "Stop", "PlayStopped")
        print("GODOT_VIEW_VIDEO_PASSED")
    peer.close()
    peer.poll()
    print("GODOT_VIEW_VALIDATION_PASSED Load Play Pause State Resume Stop Play Stop")
    finish()

func check_cabinet() -> void:
    deadline = Time.get_ticks_msec() + 25000
    await scene_named("Test")
    var sensors := current_scene.get_node("Objects/Sensors")
    var buttons := current_scene.get_node("Objects/ButtonState Texts")
    print("PIPE_READY")
    while sensors.get_node("C2").color != Color.RED or sensors.get_node("E8").color != Color.RED:
        await process_frame
    if sensors.get_node("C1").color != Color.BLUE:
        fail("Named pipe merged the raw center contacts")
        return
    print("PIPE_TOUCH_SEEN")
    while not buttons.visible:
        await process_frame
    while buttons.get_child(2).text != "ON":
        await process_frame
    print("PIPE_BUTTON_SEEN")
    while buttons.get_child(2).text != "OFF":
        await process_frame
    while not sensors.visible:
        await process_frame
    print("PIPE_SENSORS_RETURNED")
    await scene_named("Title")
    while current_scene.get_node(MAIN + "Title echo bg/LoadingPrefab").visible:
        await process_frame
    print("PIPE_TITLE_READY")
    await scene_named("List")
    await create_timer(0.5).timeout
    print("PIPE_INPUT_PASSED")
    finish()

func sensor_point(polygon: Polygon2D) -> Vector2:
    var vertices := polygon.polygon
    return polygon.to_global((vertices[0] + vertices[1] + vertices[2]) / 3)

func mouse_contact(position: Vector2, pressed: bool) -> void:
    var event := InputEventMouseButton.new()
    event.button_index = MOUSE_BUTTON_LEFT
    event.position = position
    event.pressed = pressed
    dispatch(event)

func check_pointer_priority(sensors: Node) -> bool:
    var mouse: Polygon2D = sensors.get_node("C1")
    var finger: Polygon2D = sensors.get_node("E8")
    mouse_contact(sensor_point(mouse), true)
    await process_frame
    await process_frame
    if mouse.color != Color.RED:
        fail("The original mouse panel did not register a left button contact")
        return false
    contact(sensor_point(finger), true)
    await process_frame
    await process_frame
    if finger.color != Color.RED or mouse.color != Color.BLUE:
        fail("An active touch should suppress the mouse panel")
        return false
    contact(sensor_point(finger), false)
    await process_frame
    await process_frame
    if finger.color != Color.BLUE or mouse.color != Color.RED:
        fail("Mouse sampling did not resume after the last touch")
        return false
    mouse_contact(sensor_point(mouse), false)
    await process_frame
    await process_frame
    if mouse.color != Color.BLUE:
        fail("The mouse contact survived a release")
        return false
    print("[Validation] Touch priority, mouse release and resume")
    return true

func check_service() -> void:
    await scene_named("Test")
    var sensors := current_scene.get_node("Objects/Sensors")
    var buttons := current_scene.get_node("Objects/ButtonState Texts")
    if sensors.get_child_count() != 34 or buttons.get_child_count() != 12:
        fail("The original service page geometry is incomplete")
        return
    if not await check_pointer_priority(sensors):
        return
    for node in sensors.get_children():
        var polygon := node as Polygon2D
        var point := sensor_point(polygon)
        contact(point, true)
        await process_frame
        await process_frame
        if polygon.color != Color.RED:
            fail("Wrong physical mesh for sensor " + str(node.name))
            return
        if node.name == "C1" and sensors.get_node("C2").color != Color.BLUE:
            fail("The two raw center contacts were merged on the service page")
            return
        contact(point, false)
        await process_frame
        await process_frame
        if polygon.color != Color.BLUE:
            fail("Sensor did not clear on release " + str(node.name))
            return
    await key_stroke(KEY_KP_9)
    if not buttons.visible or sensors.visible:
        fail("The test button did not switch to cabinet buttons")
        return
    var codes := KEYS + [KEY_KP_9, KEY_KP_MULTIPLY, KEY_KP_7, KEY_KP_3]
    for i in range(codes.size()):
        send_key(codes[i], true)
        await process_frame
        await process_frame
        if buttons.get_child(i).text != "ON":
            fail("Button failed to turn on " + str(i))
            return
        send_key(codes[i], false)
        await process_frame
        await process_frame
        if buttons.get_child(i).text != "OFF":
            fail("Button failed to turn off " + str(i))
            return
    for code in [KEY_UP, KEY_DOWN, KEY_LEFT, KEY_RIGHT, KEY_ENTER, KEY_SPACE, KEY_F3, KEY_PAGEUP]:
        var event := InputEventKey.new()
        event.physical_keycode = code
        event.pressed = true
        dispatch(event)
        await process_frame
        await process_frame
        for child in buttons.get_children():
            if child.text != "OFF":
                fail("Only the original bindings may press the ring " + OS.get_keycode_string(code))
                return
        event.pressed = false
        dispatch(event)
    var pad := [JOY_BUTTON_Y, JOY_BUTTON_B, JOY_BUTTON_A, JOY_BUTTON_X, JOY_BUTTON_DPAD_UP,
        JOY_BUTTON_DPAD_RIGHT, JOY_BUTTON_DPAD_DOWN, JOY_BUTTON_DPAD_LEFT, JOY_BUTTON_LEFT_SHOULDER,
        JOY_BUTTON_RIGHT_SHOULDER, JOY_BUTTON_LEFT_STICK, JOY_BUTTON_RIGHT_STICK]
    for i in range(pad.size()):
        var event := InputEventJoypadButton.new()
        event.button_index = pad[i]
        event.pressed = true
        dispatch(event)
        await process_frame
        await process_frame
        if buttons.get_child(i).text != "OFF":
            fail("A desktop gamepad must not press the ring " + str(i))
            return
        event.pressed = false
        dispatch(event)
    await hold(KEY_KP_9, 5.15)
    if not sensors.visible or buttons.visible:
        fail("Holding TEST did not return to the sensor page")
        return
    await key_stroke(KEY_X)
    await scene_named("Title")
    while current_scene.get_node(MAIN + "Title echo bg/LoadingPrefab").visible:
        await process_frame
    await key_stroke(KEY_KP_9)
    await scene_named("Test")
    await key_stroke(KEY_X)
    # The --test-mode start keeps Title as the scene that follows the tester.
    await scene_named("Title")
    print("GODOT_SERVICE_VALIDATION_PASSED 34 contacts, 12 keyboard bindings, original keys only")
    finish()

# A busy computer decodes the track later. A preview which is lost or stale still fails after the limit.
func preview_started(path: String, previous := 0) -> void:
    var limit := Time.get_ticks_msec() + 10000
    while Time.get_ticks_msec() < limit:
        var replaced := previous == 0 or not is_instance_id_valid(previous)
        if replaced and current_scene.has_node(path) and current_scene.get_node(path).playing:
            return
        await process_frame

func check_preview() -> void:
    var player := MAIN + "PreviewPlayer/Preview"
    var graph: TextureRect = current_scene.get_node(SUB + "ChartVisualDisplayer/Graph")
    var panel: Control = current_scene.get_node(SUB + "MajRadar")
    var metadata: Control = current_scene.get_node(MAIN + "CoverList/CenterCoverDisplayer/ChartMetadataDisplayer/InfoB")
    var details: Array[Control] = [panel, graph.get_parent(), metadata]
    if not details.all(func(item): return item.is_visible_in_tree()):
        fail("The radar, density graph or length row was hidden on entry")
        return
    await create_timer(2.15).timeout
    await preview_started(player)
    if current_scene.has_node(player):
        var audio: AudioStreamPlayer = current_scene.get_node(player)
        print("[Validation] Preview mixer playing=", audio.playing, " position=", audio_time(audio), " loop_end=", audio.stream.loop_end)
    if not current_scene.has_node(player) or not current_scene.get_node(player).playing:
        fail("The selected song preview was not started")
        return
    var preview: AudioStreamPlayer = current_scene.get_node(player)
    var initial := preview.get_instance_id()
    if not graph.texture or not panel.visible or metadata.get_node("BPM/Text").text != "130":
        fail("The selected MAJTITLE metadata or graph is missing " + metadata.get_node("BPM/Text").text)
        return
    var background: TextureRect = current_scene.get_node(MAIN + "Background/SongCover")
    var current: Control = current_scene.get_node(MAIN + "CoverList/SongCovers").get_child(-1)
    if metadata.get_parent().get_node("ID").text != "" or metadata.get_node("Length/Text").text == "--:--":
        fail("The local chart should expose its duration and no online identifier")
        return
    if not background.texture or background.texture != current.get_node("SongCover").texture:
        fail("The foreground and background did not resolve to the same cached cover")
        return
    if absf(background.self_modulate.a - 0.3) > 0.001 or absf(background.position.y) > 0.01:
        fail("The source cover fade and vertical offset did not settle " + str([background.self_modulate, background.position]))
        return
    var material: ShaderMaterial = panel.get_node("Radar").material
    if not material or material.get_shader_parameter("_V0") == null:
        fail("The original chart radar scores did not reach the shader")
        return
    var graph_id := graph.texture.get_instance_id()
    var seconds := audio_time(preview)
    await key_stroke(KEY_UP)
    await create_timer(1.15).timeout
    if not is_instance_id_valid(initial) or audio_time(preview) <= seconds:
        fail("Changing only difficulty restarted the preview")
        return
    if not graph.texture or graph.texture.get_instance_id() == graph_id:
        fail("The density graph did not follow the selected difficulty")
        return
    await key_stroke(KEY_DOWN)
    await create_timer(0.65).timeout
    if not graph.texture or graph.texture.get_instance_id() != graph_id:
        fail("Returning to the same chart did not use the original density graph cache")
        return
    if not is_instance_id_valid(initial) or absf(background.self_modulate.a - 0.3) > 0.001:
        fail("A difficulty change restarted the settled selection")
        return
    await key_stroke(KEY_UP)
    send_key(KEY_RIGHT, true)
    for frame in range(12):
        await process_frame
        if not details.all(func(item): return item.is_visible_in_tree()):
            fail("The radar, density graph or length row vanished during the song animation")
            return
    send_key(KEY_RIGHT, false)
    await create_timer(0.3).timeout
    await key_stroke(KEY_LEFT)
    await key_stroke(KEY_LEFT)
    await key_stroke(KEY_LEFT)
    await create_timer(1.85).timeout
    await preview_started(player, initial)
    if is_instance_id_valid(initial) or not current_scene.has_node(player):
        fail("A rapid selection change retained a stale preview or lost the new one")
        return
    preview = current_scene.get_node(player)
    if not preview.playing or abs(preview.stream.get_length() - 110.982) > 0.01:
        fail("The active preview belongs to the wrong song")
        return
    initial = preview.get_instance_id()
    await key_stroke(KEY_A)
    await scene_named("Setting")
    await create_timer(0.25).timeout
    if is_instance_id_valid(initial):
        fail("The preview survived its owning List scene")
        return
    await key_stroke(KEY_ESCAPE)
    await scene_named("List")
    print("GODOT_PREVIEW_VALIDATION_PASSED")
    finish()

## Tells whether an upper background has a plain color instead of the picture of a skin.
func is_plain(image: TextureRect, tint: Color) -> bool:
    return image.texture and image.texture.get_size() == Vector2.ONE and image.self_modulate == tint

# LoadSubBg keeps both upper backgrounds black until the skin is ready.
func check_dark_start() -> bool:
    while not current_scene or current_scene.name != "Init":
        await process_frame
    for path in ["GlobalCanvas/Sub_Display/OverlayBG", "Canvas_Background/Sub_Display/BG"]:
        if not is_plain(current_scene.get_node(path), Color.BLACK):
            fail("The upper display was not black before the skin was loaded " + path)
            return false
    return true

func check_skin() -> void:
    var background: TextureRect = root.get_node("PlayerSession/Canvas_Background/Sub_Display/BG")
    var overlay: TextureRect = root.get_node("PlayerSession/GlobalCanvas/Sub_Display/OverlayBG")
    var splash: TextureRect = root.get_node("PlayerSession/GlobalCanvas/Main_Display/Image/Image")
    if is_plain(background, Color.WHITE) or background.self_modulate != Color.WHITE:
        fail("The background of the default skin was not shown")
        return
    await key_stroke(KEY_A)
    await scene_named("Setting")
    for i in range(20):
        if selected_setting() in ["显示设定", "顯示設定", "Display Settings", "表示"]:
            break
        await key_stroke(KEY_PAGEDOWN)
    await key_stroke(KEY_RIGHT)
    if selected_option("Value").text != "default":
        fail("Cannot find the default skin " + selected_setting() + "/" + selected_option("Value").text)
        return
    for expected in ["partial", "default", "partial"]:
        await key_stroke(KEY_UP)
        # Loading an atlas delays the input of the following frames, but the skin changes together with its name.
        while selected_option("Value").text != expected:
            await process_frame
        for image in [background, overlay]:
            if is_plain(image, Color.WHITE) != (expected == "partial") or image.self_modulate != Color.WHITE:
                fail("The retained background did not follow the selected skin " + expected)
                return
    await key_stroke(KEY_ENTER)
    await scene_named("List")
    if not is_plain(background, Color.BLACK) or not is_plain(overlay, Color.BLACK):
        fail("The scene switch did not darken a skin without an upper background")
        return
    if not is_plain(splash, Color.WHITE):
        fail("The curtain showed the loading splash of a skin")
        return
    var settings = JSON.parse_string(FileAccess.get_file_as_string(storage.get_current_dir().path_join("settings.json")))
    if settings.Display.Skin != "partial":
        fail("The original skin enumerator did not save its selection")
        return
    await key_stroke(KEY_C)
    await scene_named("Game")
    if not is_plain(current_scene.get_node(SUB + "Static/BG"), Color.WHITE):
        fail("The round did not apply the skin to its own upper background")
        return
    var player: AudioStreamPlayer = current_scene.get_node("NoteAudioManager")
    while not player.playing:
        await process_frame
    # One hit and many misses reach every renderer with sprites that this skin does not have.
    await at_beat(player, 8, 0.01)
    await key_stroke(KEY_C)
    await create_timer(20).timeout
    if live_counts().x < 1 or live_counts().y < 1:
        fail("The round without most sprites was not judged " + str(live_counts()))
        return
    if not await cancel_round(player):
        return
    print("GODOT_SKIN_VALIDATION_PASSED upper backgrounds, atlas swap and missing sprites")
    finish()

func write_sampling_skin(limited: bool) -> bool:
    var folder := storage.get_current_dir().path_join("Skins/partial")
    for name in ["TapSkins", "HoldSkins"]:
        if DirAccess.make_dir_recursive_absolute(folder.path_join(name)) != OK:
            return false
    var tap := Image.create_empty(122, 122, false, Image.FORMAT_RGBA8)
    tap.fill(Color.MAGENTA)
    if limited:
        # Two images which only fit an 8192 pixel atlas when every sprite is reduced.
        var large := Image.create_empty(8192, 6000, false, Image.FORMAT_L8)
        for name in ["hold_each.png", "hold_break.png"]:
            if large.save_png(folder.path_join("HoldSkins").path_join(name)) != OK:
                return false
    else:
        tap = checkerboard(122, Color.MAGENTA)
    if tap.save_png(folder.path_join("TapSkins/tap.png")) != OK:
        return false
    var options := FileAccess.open(storage.get_current_dir().path_join("settings.json"), FileAccess.WRITE)
    options.store_string(JSON.stringify({"Display": {"Skin": "partial"}}))
    options.close()
    return true

func check_skin_sampling(limited: bool) -> void:
    if DisplayServer.get_name() == "headless":
        fail("A rendering device is required for the skin check")
        return
    await key_stroke(KEY_C)
    await scene_named("Game")
    var player: AudioStreamPlayer = current_scene.get_node("NoteAudioManager")
    while not player.playing:
        await process_frame
    await at_beat(player, 8, -0.03)
    var picture := region_image()
    # The 10.8 unit display and the 100 pixels per unit of the source sprites.
    var side := 1.22 * picture.get_width() / 10.8
    var brightness := 0.8 if limited else 0.3
    var count := 0
    var center := Vector2.ZERO
    for y in range(picture.get_height()):
        for x in range(picture.get_width()):
            var color := picture.get_pixel(x, y)
            if color.r > brightness and color.b > brightness and color.g < 0.15:
                count += 1
                center += Vector2(x, y)
    if count < side:
        fail("The test tap was not drawn")
        return
    center /= count
    var folder := OS.get_environment("MAJDATA_TEST_CAPTURE")
    if not folder.is_empty():
        # Only keep the note, because the cover of the chart is not free to redistribute.
        var area := Rect2i(Vector2i(center - Vector2.ONE * side), Vector2i.ONE * int(2 * side))
        picture.get_region(area).save_png(folder.path_join("skin-limit.png" if limited else "skin-mipmaps.png"))
    if limited:
        print("[Validation] Tap side ", sqrt(count), " expected ", side)
        if absf(sqrt(count) - side) > side * 0.05:
            fail("The reduced atlas changed the size of the notes")
            return
    else:
        if not is_even(picture, Vector2i(center), int(side / 4)):
            fail("A minified note is not sampled from its mipmaps")
            return
    if not await cancel_round(player):
        return
    print("GODOT_SKIN_SAMPLING_PASSED limit=", limited)
    finish()

func check_option_pool() -> void:
    await key_stroke(KEY_A)
    await scene_named("Setting")
    var pool: Control = current_scene.get_node(MAIN + "MenuList/Menus/Menu/Options")
    var instances := pool.get_children()
    var arrows: Control = current_scene.get_node(MAIN + "MenuList/TitleDisplayers/CategoryNavigation")
    var start := selected_setting()
    if instances.size() != 4 or start.is_empty():
        fail("Setting did not bind the original four option slots and selected category")
        return
    var first: Control = selected_option("Name").get_parent()
    var original_value := selected_option("Value").text
    await key_stroke(KEY_RIGHT)
    var second: Control = selected_option("Name").get_parent()
    var initial_touch_speed := selected_option("Value").text
    if first == second or not first.visible or absf(first.scale.x - 0.6) > 0.001:
        fail("The same central slot incorrectly displayed two adjacent settings")
        return
    await key_stroke(KEY_LEFT)
    send_key(KEY_UP, true)
    await create_timer(0.07).timeout
    var revised := selected_option("Value").text
    if revised == original_value:
        fail("A fresh press did not change the first setting")
        return
    send_key(KEY_RIGHT, true)
    await process_frame
    await process_frame
    send_key(KEY_RIGHT, false)
    await create_timer(0.05).timeout
    if first.scale.x <= 0.6 or first.scale.x >= 1.0 or second.scale.x <= 0.6 or second.scale.x >= 1.0:
        fail("The original option scale interpolation did not run")
        return
    await create_timer(0.6).timeout
    send_key(KEY_UP, false)
    await process_frame
    await process_frame
    if selected_option("Value").text != initial_touch_speed or selected_option("Name").get_parent() != second:
        fail("Held value input leaked across the option pool")
        return
    await key_stroke(KEY_UP)
    if selected_option("Value").text == initial_touch_speed:
        fail("The second setting did not rearm after release")
        return
    send_key(KEY_PAGEDOWN, true)
    await process_frame
    await process_frame
    send_key(KEY_PAGEDOWN, false)
    await create_timer(0.09).timeout
    var hidden := arrows.modulate.a < 0.01
    await create_timer(0.2).timeout
    if not hidden or not is_equal_approx(arrows.modulate.a, 1.0) or selected_setting() == start:
        fail("The source category motion and navigation arrows did not share one transition")
        return
    await key_stroke(KEY_PAGEUP)
    if selected_setting() != start or pool.get_children() != instances:
        fail("A page transition lost the original category or replaced the option pool")
        return
    print("GODOT_OPTION_POOL_PASSED 4 slots, position, held-input suppression, arrow animation")
    finish()

func calibration_playing() -> bool:
    var length := AudioStreamOggVorbis.load_from_file("res://../Assets/StreamingAssets/SFX/calibrate.ogg").get_length()
    for player in root.get_node("PlayerSession/AudioManager").find_children("*", "AudioStreamPlayer", true, false):
        if player.playing and abs(player.stream.get_length() - length) < 0.05:
            return true
    return false

func check_settings() -> void:
    await key_stroke(KEY_A)
    await scene_named("Setting")
    var initial: String = selected_setting()
    var value: Label = selected_option("Value")
    var title: Label = selected_option("Name")
    if title.text.is_empty() or not is_equal_approx(value.text.to_float(), 7.5):
        fail("Wrong initial game option " + title.text + " " + value.text)
        return
    await key_stroke(KEY_UP)
    if not is_equal_approx(value.text.to_float(), 7.75):
        fail("The source value enumerator did not increment tap speed " + value.text)
        return
    var tap: String = title.text
    await key_stroke(KEY_RIGHT)
    if selected_option("Name").text == tap:
        fail("Option navigation failed")
        return
    await key_stroke(KEY_LEFT)
    await key_stroke(KEY_PAGEDOWN)
    if selected_setting() == initial:
        fail("Category navigation failed")
        return
    await key_stroke(KEY_PAGEUP)
    await key_stroke(KEY_W)
    await scene_named("Calibrator")
    var file := storage.get_current_dir().path_join("settings.json")
    var setting = JSON.parse_string(FileAccess.get_file_as_string(file))
    if not setting or setting.get("Game", {}).get("TapSpeed") != 7.75:
        fail("Settings were not saved on scene exit")
        return
    var label: Label = current_scene.get_node(MAIN + "AvgOffset")
    await create_timer(0.3).timeout
    # The original event covers the A4 sensor as well as the ring button, with one tap per source.
    var display: Control = current_scene.get_node(MAIN.trim_suffix("/"))
    var point := display.get_global_rect().get_center()
    point += Vector2.UP.rotated(3.5 * PI / 4) * 400 * display.get_global_transform().get_scale().x
    var start := Time.get_ticks_msec()
    contact(point, true)
    await process_frame
    await process_frame
    if not calibration_playing() or not label.text.is_empty():
        fail("The A4 sensor did not start the calibration")
        return
    send_key(KEY_ENTER, true)
    await process_frame
    await process_frame
    if current_scene.get_node(MAIN + "Offset1").text != "--":
        fail("The initial debounce was ignored")
        return
    # Both sources are still held. Only the next press may record a beat.
    while Time.get_ticks_msec() < start + 700:
        await process_frame
    if current_scene.get_node(MAIN + "Offset1").text != "--":
        fail("A held calibration source repeated its tap")
        return
    contact(point, false)
    send_key(KEY_ENTER, false)
    await process_frame
    var sum := 0
    for i in range(4):
        var beat := start + 1000 + i * 2000
        while Time.get_ticks_msec() < beat:
            await process_frame
        if i % 2:
            contact(point, true)
            await process_frame
            await process_frame
            contact(point, false)
            await process_frame
        else:
            await key_stroke(KEY_ENTER)
        var reading: String = current_scene.get_node(MAIN + "Offset" + str(i + 1)).text
        if not reading.is_valid_int() or abs(int(reading)) > 120:
            fail("Unexpected calibration offset " + reading)
            return
        sum += int(reading)
    var average := label.text.get_slice(" ", 1).trim_suffix("ms")
    if not average.is_valid_int() or abs(int(average) - sum / 4.0) > 1:
        fail("Unexpected calibration average " + label.text)
        return
    await key_stroke(KEY_ESCAPE)
    await scene_named("Setting")
    if selected_setting() != initial:
        fail("The selected category was not restored after calibration")
        return
    await key_stroke(KEY_ENTER)
    await scene_named("List")
    print("GODOT_SETTING_VALIDATION_PASSED ", tap, " 7.75 ", average, "ms")
    finish()

func configure_loopback(port: int) -> void:
    var endpoint := {"Name": "Loopback", "Url": "http://127.0.0.1:%d/api/" % port, "AutoLogin": false}
    var online := {"Enable": true, "ApiEndpoints": [endpoint],
        "Machine": {"Name": "Cabinet", "Description": "Private"}}
    var file := FileAccess.open(storage.get_current_dir().path_join("system-settings.json"), FileAccess.WRITE)
    file.store_string(JSON.stringify({"Network": {"Online": online}}))
    file.close()
    deadline = Time.get_ticks_msec() + 35000

## Shows every indicator which uses the source loading animation, and checks that it turns only while it is visible.
func check_spinners(expected: int) -> bool:
    var spinners := current_scene.find_children("Loading*", "TextureRect", true, false).filter(func(item): return item.has_meta("spinner_speed"))
    if spinners.size() != expected:
        fail("Expected %d loading indicators in %s and found %d" % [expected, current_scene.name, spinners.size()])
        return false
    var shown := spinners.filter(func(item): return item.get_parent().is_visible_in_tree())
    var failed := []
    var pending := shown
    for attempt in range(5):
        var interrupted := []
        var states := pending.map(func(item): return item.visible)
        for item in pending:
            item.hide()
            item.show()
        # The scene hides an indicator itself when its work ends. Such a sample says nothing and is repeated.
        var changed := {}
        var watches := pending.map(func(item): return func(): changed[item] = true)
        for i in range(pending.size()):
            pending[i].visibility_changed.connect(watches[i])
        var start := Time.get_ticks_usec()
        await create_timer(0.3).timeout
        var degrees := 120.0 * (Time.get_ticks_usec() - start) / 1000000.0
        for i in range(pending.size()):
            var item: Control = pending[i]
            item.visibility_changed.disconnect(watches[i])
            if changed.has(item):
                interrupted.append(item)
                continue
            if absf(item.rotation_degrees - degrees) > 12:
                failed.append(item)
            item.hide()
            if item.rotation != 0:
                failed.append(item)
            item.visible = states[i]
        pending = interrupted
        if pending.is_empty():
            break
        print("[Validation] Sampling again after the scene changed ", pending.map(func(item): return item.get_path()))
    if shown.is_empty() or not pending.is_empty() or not failed.is_empty():
        fail("Loading indicators of %s do not follow their source animation: %s, never sampled: %s" % [current_scene.name, failed, pending])
        return false
    return true

# TMP draws the caret and the selected text in the color of the text, also while the field is read only.
func check_field_colors(field: LineEdit) -> bool:
    if not check_field_frame(field):
        return false
    var tint := Color(0.9921569, 0.9058824, 0.8078432)
    for name in ["font_color", "font_uneditable_color", "font_selected_color", "caret_color"]:
        if not (field.get_theme_color(name) * field.self_modulate).is_equal_approx(tint):
            fail("The field does not use the text color of the source for " + name)
            return false
    var selection := field.get_theme_color("selection_color") * field.self_modulate
    if not selection.is_equal_approx(Color(0.9647059, 0.88235295, 0.7882353, 0.33333334)):
        fail("The field does not use the selection color of the source")
        return false
    return true

func check_online() -> void:
    var panel: Control = current_scene.get_node(MAIN + "Components")
    var qr: TextureRect = panel.get_node("QRContainer/QRCode")
    if not is_plain(qr, Color(0.5, 0.5, 0.5)) or not qr.get_node("Loading").visible:
        fail("The QR code did not show the gray square of the source while loading")
        return
    while not qr.texture or qr.get_node("Loading").visible:
        await process_frame
    if not await check_spinners(2):
        return
    var username: LineEdit = panel.get_node("Username input/Text Area/Text (Legacy)")
    var password: LineEdit = panel.get_node("Password input/Text Area/Text (Legacy)")
    if not password.secret or not username.editable or panel.get_node("Title").text != "Login to Loopback":
        fail("The configured endpoint or login fields were not bound")
        return
    var hint: Label = panel.get_node("Username input/Placeholder")
    if not hint.is_visible_in_tree() or hint.self_modulate.a > 0.5 or not username.placeholder_text.is_empty():
        fail("The empty field did not show the placeholder of the source")
        return
    if not check_field_colors(username) or not check_field_colors(password):
        return
    username.grab_focus()
    await type_keyword(username, "player")
    if hint.visible:
        fail("The placeholder remained behind the typed text")
        return
    if username.text != "player" or not panel.get_node("Username input/Clear_button").visible:
        fail("Username input was consumed by cabinet controls")
        return
    password.grab_focus()
    await type_keyword(password, "test")
    await key_stroke(KEY_ENTER)
    await create_timer(0.5).timeout
    if current_scene.name != "Login" or panel.get_node("Loading").visible:
        fail("Enter submitted the account, which only the A4 control does")
        return
    if password.has_focus():
        password.release_focus()
    await key_stroke(KEY_C)
    await scene_named("List")
    if current_scene.get_node(SUB + "UserInfo/UserName").text != "Player":
        fail("The account profile did not reach the list")
        return
    if not await check_spinners(27):
        return
    for i in range(6):
        if selected_collection() == "Loopback":
            break
        await key_stroke(KEY_PAGEDOWN)
    if selected_collection() != "Loopback":
        fail("The online collection was unavailable")
        return
    await create_timer(1.6).timeout
    var info := current_scene.get_node(MAIN + "CoverList/CenterCoverDisplayer/OnlineInfoDisplayer")
    var ranking := current_scene.get_node(SUB + "OnlineScoreRankDisplayer")
    var rank_value: String = ranking.get_node("Rank/Value").text
    var first: String = ranking.get_node("Rankers/Ranker #1/Username").text
    if rank_value != "#2" or first != "rival":
        fail("The ranking order or current player's position was lost")
        return
    var rate: Label = ranking.get_node("Rankers/Ranker #1/Accurate")
    if not is_formatted(rate) or not rate.text.ends_with("%"):
        fail("The source tags of the ranking rows were not rendered " + rate.text)
        return
    if info.get_node("OnlineInteraction/Play/Text").text != "3" or info.get_node("OnlineInteraction/Thumb/Text").text != "4":
        fail("The activity counters were not refreshed")
        return
    if not info.get_node("CommentBox").visible or not info.get_node("CommentBox/Comment").text.contains("MAJTITLE"):
        fail("Comment rotation did not reach the selected song")
        return
    var graph: TextureRect = current_scene.get_node(SUB + "ChartVisualDisplayer/Graph")
    if graph.texture == null:
        fail("The online selection did not resolve the Simai chart")
        return
    if OS.get_cmdline_user_args().has("--online-media"):
        var preview: AudioStreamPlayer = current_scene.get_node_or_null(MAIN + "PreviewPlayer/Preview")
        var jacket: TextureRect = current_scene.get_node(MAIN + "Background/SongCover")
        if not preview or not preview.playing or abs(preview.stream.get_length() - 87.824) > 0.01:
            fail("An uncached online track did not start its original preview")
            return
        if not jacket.texture:
            fail("The current online jacket was not bound")
            return
        print("[Validation] SDK preview and jacket ready")
    print("[Validation] Online MAJTITLE, profile Player, rank ", rank_value, ", activity and chart")
    if OS.get_cmdline_user_args().has("--online-round"):
        deadline = Time.get_ticks_msec() + 165000
        for i in range(7):
            if selected_level() == "Easy":
                break
            await key_stroke(KEY_UP)
        var messages := watch_messages()
        var discs := []
        var watch := func():
            if current_scene and current_scene.name == "Game" and current_scene.get_node(SUB + "Static/ChartInfo/LoadingPrefab").visible:
                discs.append(plain_color(current_scene.get_node(SUB + "Static/ChartInfo/EmbeddedSongCoverDisplayer/CoverImage")))
        process_frame.connect(watch)
        await play_easy()
        process_frame.disconnect(watch)
        if not current_scene or current_scene.name != "List":
            return
        if OS.get_cmdline_user_args().has("--online-media"):
            if discs.is_empty() or discs.any(func(tint): return tint != Color.WHITE):
                fail("The round did not show the white disc of the source while downloading its cover " + str(discs.size()))
                return
            print("[Validation] Messages of the online round ", messages)
            if not messages.any(func(text): return is_localized(text, "MAJTEXT_DOWNLOADING_AUDIO_TRACK", "...\n0.00%")):
                fail("The download did not start at the source percentage")
                return
        info = current_scene.get_node(MAIN + "CoverList/CenterCoverDisplayer/OnlineInfoDisplayer")
        ranking = current_scene.get_node(SUB + "OnlineScoreRankDisplayer")
        if OS.get_cmdline_user_args().has("--online-media"):
            await create_timer(1.8).timeout
            var cached: AudioStreamPlayer = current_scene.get_node_or_null(MAIN + "PreviewPlayer/Preview")
            if not cached or not cached.playing:
                fail("The cached track did not resume after the result")
                return
    if OS.get_cmdline_user_args().has("--heartbeat"):
        deadline = Time.get_ticks_msec() + 340000
        # Retain the session without triggering the original idle timeout.
        for interval in range(6):
            await create_timer(51.0).timeout
            if not current_scene or current_scene.name != "List":
                fail("The active session left song selection before its heartbeat")
                return
            await key_stroke(KEY_UP)
    if OS.get_cmdline_user_args().has("--recommend"):
        for visit in range(2):
            for step in range(10):
                if selected_collection().ends_with("(Loopback)"):
                    break
                await key_stroke(KEY_PAGEDOWN)
            if not selected_collection().ends_with("(Loopback)"):
                fail("The test recommendation feed was not presented")
                return
            # The source keeps running without the focus, so the dwell still counts.
            root.propagate_notification(NOTIFICATION_APPLICATION_FOCUS_OUT)
            await create_timer(1.25).timeout
            await key_stroke(KEY_PAGEDOWN)
            await create_timer(1.25).timeout
    for step in range(10):
        if selected_collection() == "All":
            break
        await key_stroke(KEY_PAGEUP)
    # PreviousCollection lands on the last chart of All, which also includes online entries.
    var local_title := current_scene.get_node(MAIN + "CoverList/CenterCoverDisplayer/ChartMetadataDisplayer/Title")
    var progress: String = current_scene.get_node(MAIN + "CoverList/Progress").text
    for step in range(int(progress.get_slice("/", 1)) - 1):
        if local_title.text == "EX-AID":
            break
        await key_stroke(KEY_LEFT)
    if selected_collection() != "All" or local_title.text != "EX-AID":
        fail("Could not select the local EX-AID chart after the online selection")
        return
    await create_timer(0.6).timeout
    if info.visible or ranking.modulate.a > 0.01:
        fail("Old activity or rank panels remained after selecting the local chart")
        return
    send_key(KEY_X, true)
    await create_timer(1.2).timeout
    send_key(KEY_X, false)
    await scene_named("Login")
    panel = current_scene.get_node(MAIN + "Components")
    qr = panel.get_node("QRContainer/QRCode")
    while not qr.texture or qr.get_node("Loading").visible:
        await process_frame
    await key_stroke(KEY_ESCAPE)
    await scene_named("List")
    if current_scene.get_node(SUB + "UserInfo/UserName").text != "Guest":
        fail("The previous player survived logout")
        return
    # The covers requested at the reveal are still decoding. Closing now would abandon their textures.
    await create_timer(0.5).timeout
    print("ONLINE_VALIDATION_PASSED")
    finish(0)

func run() -> void:
    if OS.get_cmdline_user_args().has("--mobile-cache"):
        # The harness owns this fresh folder for the full sequence of cold and warm launches.
        var profile := OS.get_environment("MAJDATA_TEST_PROFILE")
        if profile.is_empty() or not FileAccess.file_exists(profile.path_join("data.mobile")):
            fail("No isolated mobile cache test profile")
            return
        storage = DirAccess.open(profile.path_join("player"))
    else:
        storage = DirAccess.create_temp("majdata-play-validation")
    if not storage:
        fail("Cannot create isolated score storage")
        return
    root.get_node("PlayerSession").DataDirectory = storage.get_current_dir()
    if OS.get_cmdline_user_args().has("--online-media"):
        # Give the empty mobile pack just one local comparison chart. MAJTITLE must use the SDK.
        var local := storage.get_current_dir().path_join("MaiCharts/Original/EX-AID")
        var source := original_song().get_base_dir().path_join("EX-AID")
        if DirAccess.make_dir_recursive_absolute(local) != OK:
            fail("Could not mount the local comparison chart")
            return
        for item in ["maidata.txt", "track.opus", "bg.png"]:
            if DirAccess.copy_absolute(source.path_join(item), local.path_join(item)) != OK:
                fail("Missing EX-AID source file " + item)
                return
    if not add_test_charts():
        fail("Cannot prepare the test charts")
        return
    root.get_node("PlayerSession").UseCabinetDevices = OS.get_cmdline_user_args().has("--cabinet")
    if OS.get_cmdline_user_args().has("--cabinet"):
        var file := FileAccess.open(storage.get_current_dir().path_join("system-settings.json"), FileAccess.WRITE)
        file.store_string(JSON.stringify({"IO": {"Manufacturer": 9999, "Player": 2}}))
        file.close()
    var sensor := ""
    for name in ["RedGreen", "Classic", "Brightness"]:
        if OS.get_cmdline_user_args().has("--sensors-" + name.to_lower()):
            sensor = name
            var display := {"DisplaySensor": true, "SensorStyle": name, "SensorOpacity": 40,
                "TouchRadiusDisplay": "All", "SensorPosition": "SubScreen" if name == "Classic" else "MainScreen"}
            display.TouchFeedback = {"RedGreen": "All", "Brightness": "Inner_Only", "Classic": "Outer_Only"}[name]
            var options := FileAccess.open(storage.get_current_dir().path_join("settings.json"), FileAccess.WRITE)
            options.store_string(JSON.stringify({"Display": display}))
            options.close()
    var runtime_info := OS.get_cmdline_user_args().has("--runtime-info") or OS.get_cmdline_user_args().has("--hide-runtime")
    if runtime_info:
        var options := FileAccess.open(storage.get_current_dir().path_join("system-settings.json"), FileAccess.WRITE)
        var visible := OS.get_cmdline_user_args().has("--runtime-info")
        options.store_string(JSON.stringify({"Rendering": {"DisplayRuntimeInfo": visible}, "Debug": {"FrameTimingDiagnostics": true}}))
        options.close()
    var style := OS.get_cmdline_user_args().find("--quality")
    if style >= 0:
        var options := FileAccess.open(storage.get_current_dir().path_join("system-settings.json"), FileAccess.WRITE)
        var settings := {"RenderQuality": "Custom", "AntiAliasing": "Disabled",
            "UIOutlineMode": OS.get_cmdline_user_args()[style + 1], "CompatibilityMode": false}
        if OS.get_cmdline_user_args().has("--main-clip"):
            # The enlarged secondary display covers the upper 125 units of the main display.
            settings.merge({"MainScreenTransform": true, "MainScreenOffset": 0, "MainScreenScale": 1.0,
                "SubDisplayOffset": -2, "SubDisplayScale": 1.2})
        options.store_string(JSON.stringify({"Rendering": settings}))
        options.close()
    var layout := OS.get_cmdline_user_args().has("--display-layout")
    var render_percent := 100
    if layout:
        root.size = Vector2i(432, 768)
        var options := FileAccess.open(storage.get_current_dir().path_join("system-settings.json"), FileAccess.WRITE)
        var rendering := {"MainScreenTransform": true, "MainScreenOffset": 0, "MainScreenScale": 0.5,
            "SubDisplayOffset": 2, "SubDisplayScale": 2, "GameplayScreenRotationAngle": "_90"}
        for percent in [50, 75, 125]:
            if OS.get_cmdline_user_args().has("--scale-" + str(percent)):
                render_percent = percent
                rendering.RenderQuality = "Custom"
                rendering.RenderScale = 125 if percent == 50 else percent
                rendering.CompatibilityMode = percent == 50
        options.store_string(JSON.stringify({"Rendering": rendering}))
        options.close()
    if OS.get_cmdline_user_args().has("--obs"):
        var script: String = get_script().resource_path.get_base_dir().path_join("obs.gd")
        obs = load(script).new()
        if not obs.listen(storage.get_current_dir()):
            fail("Local OBS test port is unavailable. No connection attempted.")
            return
    var recording := OS.get_cmdline_user_args().has("--record") or obs != null
    if recording:
        var options := FileAccess.open(storage.get_current_dir().path_join("system-settings.json"), FileAccess.WRITE)
        var encoder := "Hardware" if OS.get_cmdline_user_args().has("--hardware") else "Software"
        var mode := "OBSTrigger" if obs else "FFmpeg"
        options.store_string(JSON.stringify({"Common": {"RecordMode": mode},
            "Encoding": {"PreferredEncoder": encoder, "EncodingFormat": "H264",
                "ResolutionScale": 0.5, "ContainerFormat": "MP4", "FrameRate": 30}}))
        options.close()
    var online_index := OS.get_cmdline_user_args().find("--online")
    if online_index >= 0:
        configure_loopback(int(OS.get_cmdline_user_args()[online_index + 1]))
    if OS.get_cmdline_user_args().has("--no-endpoint"):
        var options := FileAccess.open(storage.get_current_dir().path_join("system-settings.json"), FileAccess.WRITE)
        options.store_string(JSON.stringify({"Network": {"Online": {"Enable": true, "ApiEndpoints": []}}}))
        options.close()
    if OS.get_cmdline_user_args().has("--skin"):
        var folder := storage.get_current_dir().path_join("Skins/partial/TapSkins")
        var tap := "res://../Assets/StreamingAssets/Skins/default/TapSkins/tap.png"
        if DirAccess.make_dir_recursive_absolute(folder) != OK:
            fail("Cannot create the isolated skin directory")
            return
        if DirAccess.copy_absolute(ProjectSettings.globalize_path(tap), folder.path_join("tap.png")) != OK:
            fail("Cannot copy the original tap texture into the isolated profile")
            return
        # The source ignores the splash of a skin.
        DirAccess.copy_absolute(ProjectSettings.globalize_path(tap), folder.get_base_dir().path_join("now_loading.png"))
    var skin_limit := OS.get_cmdline_user_args().has("--skin-limit")
    var skin_mipmaps := OS.get_cmdline_user_args().has("--skin-mipmaps")
    if (skin_limit or skin_mipmaps) and not write_sampling_skin(skin_limit):
        fail("Cannot create the isolated test skin")
        return
    if OS.get_cmdline_user_args().has("--break-detail"):
        # Use the chart's written first offset so the single scheduled break has a known time.
        var options := FileAccess.open(storage.get_current_dir().path_join("settings.json"), FileAccess.WRITE)
        options.store_string(JSON.stringify({"Judge": {"AutoAdjustAudioOffset": false}}))
        options.close()
    var filter_grade := OS.get_cmdline_user_args().has("--hide-grades")
    var critical := OS.get_cmdline_user_args().has("--critical-label")
    if filter_grade or critical:
        var options := FileAccess.open(storage.get_current_dir().path_join("settings.json"), FileAccess.WRITE)
        options.store_string(JSON.stringify({"Judge": {"DisplayCriticalPerfect": true,
            "NoteJudgeType": "Disable" if filter_grade else "All", "FastLateType": "All"}}))
        options.close()
    var gauge := OS.get_cmdline_user_args().has("--gauge")
    var timing_hud := OS.get_cmdline_user_args().has("--timing-hud")
    if gauge or timing_hud:
        var user := {"Display": {"BGInfo": "Combo", "SecondaryBGInfo": "Achievement", "TopInfo": "Judge" if gauge else "Timing"},
                     "Judge": {"EnableJudgeTimingGauge": gauge, "FastLateType": "All"}}
        var options := FileAccess.open(storage.get_current_dir().path_join("settings.json"), FileAccess.WRITE)
        options.store_string(JSON.stringify(user))
        options.close()
    var ring_test := OS.get_cmdline_user_args().find("--ring-flash")
    if ring_test >= 0:
        var options := FileAccess.open(storage.get_current_dir().path_join("settings.json"), FileAccess.WRITE)
        options.store_string(JSON.stringify({"Judge": {"Mode": OS.get_cmdline_user_args()[ring_test + 1]}}))
        options.close()
    if OS.get_cmdline_user_args().has("--hold-effects"):
        var options := FileAccess.open(storage.get_current_dir().path_join("settings.json"), FileAccess.WRITE)
        options.store_string(JSON.stringify({"Judge": {"DisplayHoldHeadJudgeResult": true}}))
        options.close()
    if OS.get_cmdline_user_args().has("--slow-queue"):
        var options := FileAccess.open(storage.get_current_dir().path_join("settings.json"), FileAccess.WRITE)
        options.store_string(JSON.stringify({"Game": {"TapSpeed": 1.0, "TouchSpeed": 1.0}}))
        options.close()
    var controls := OS.get_cmdline_user_args().has("--controls")
    var retry := OS.get_cmdline_user_args().has("--fail-retry")
    var skip := OS.get_cmdline_user_args().has("--fail-skip")
    var auto_mode := 0
    for name in ["--auto", "--dj-ring", "--dj-touch"]:
        if OS.get_cmdline_user_args().has(name):
            auto_mode = ["--auto", "--dj-ring", "--dj-touch"].find(name) + 1
    if auto_mode > 0:
        var user := {"Game": {}, "Judge": {}}
        if OS.get_cmdline_user_args().has("--classic"):
            user.Judge.Mode = "Classic"
        if OS.get_cmdline_user_args().has("--rotate"):
            user.Game.Rotation = 3
        if OS.get_cmdline_user_args().has("--random"):
            user.Game.Random = "RANDOM"
        if OS.get_cmdline_user_args().has("--s-random"):
            user.Game.Random = "S_RANDOM"
        var options := FileAccess.open(storage.get_current_dir().path_join("settings.json"), FileAccess.WRITE)
        options.store_string(JSON.stringify(user))
        options.close()
    if ["--practice", "--course", "--game-over"].any(OS.get_cmdline_user_args().has):
        var options := FileAccess.open(storage.get_current_dir().path_join("settings.json"), FileAccess.WRITE)
        options.store_string(JSON.stringify({"Display": {"BGInfo": "Achievement_101"}}))
        options.close()
    if controls or retry or skip:
        var game_options := {"ManualStartGame": true, "FastPractice": true}
        if retry or skip:
            game_options = {"EnforceGameFailure": "Retry_FC" if retry else "TrackSkip_FC"}
        var options := FileAccess.open(storage.get_current_dir().path_join("settings.json"), FileAccess.WRITE)
        options.store_string(JSON.stringify({"Game": game_options}))
        options.close()
    native_audio = OS.get_cmdline_user_args().has("--native-audio")
    if native_audio:
        # Mute the native output downstream of the recording tap while retaining real device timing.
        var user_options := FileAccess.open(storage.get_current_dir().path_join("settings.json"), FileAccess.WRITE)
        var volume := {"Global": 0}
        if OS.get_cmdline_user_args().has("--peak-only"):
            volume.LoudnessNormalization = false
        user_options.store_string(JSON.stringify({"Volume": volume}))
        user_options.close()
        var native_settings := {"Audio": {"Backend": "BassSimple"}}
        if recording:
            native_settings.merge(JSON.parse_string(FileAccess.get_file_as_string(storage.get_current_dir().path_join("system-settings.json"))))
        var system_options := FileAccess.open(storage.get_current_dir().path_join("system-settings.json"), FileAccess.WRITE)
        system_options.store_string(JSON.stringify(native_settings))
        system_options.close()
    var skins := storage.get_current_dir().path_join("Skins")
    var failures := OS.get_cmdline_user_args().has("--failures")
    if failures and OS.get_name() != "Windows":
        if DirAccess.make_dir_absolute(skins) != OK or FileAccess.set_unix_permissions(skins, 0) != OK:
            fail("Could not lock the isolated skin directory")
            return
    var main_scene: String = ProjectSettings.get_setting("application/run/main_scene")
    if change_scene_to_file(main_scene) != OK:
        fail("Cannot open the configured main scene")
        return
    if OS.get_cmdline_user_args().has("--transition") and not await check_boot():
        return
    if OS.get_cmdline_user_args().has("--skin") and not await check_dark_start():
        return
    await scene_named("Init")
    # Only the mobile pack reports the progress of its resource check here.
    var status: Label = current_scene.get_node("GlobalCanvas/Main_Display/Text (TMP)")
    if status.text != "" and not FileAccess.file_exists("res://Majdata.mobile"):
        fail("Init showed a status that the source does not publish there")
        return
    var startup_import := OS.get_cmdline_user_args().has("--startup-import")
    if startup_import:
        root.files_dropped.emit(PackedStringArray([original_song()]))
    var sensors = current_scene.get_node("IOManager").get_children()
    if sensors.size() != 34 or not sensors.all(func(sensor): return sensor.has_meta("sensor_triangles")):
        fail("Unexpected touch mesh count")
        return
    if OS.get_cmdline_user_args().has("--view-mode"):
        await check_view()
        return
    if OS.get_cmdline_user_args().has("--slide-test"):
        var script: String = get_script().resource_path.get_base_dir().path_join("slide_test.gd")
        if await load(script).new().run(self):
            print("GODOT_SLIDE_TEST_PASSED")
            finish()
        return
    if OS.get_cmdline_user_args().has("--cabinet"):
        await check_cabinet()
        return
    if OS.get_cmdline_user_args().has("--test-mode") or OS.get_cmdline_user_args().has("--unseparated"):
        await check_service()
        return
    await scene_named("Title")
    if failures:
        await check_failures(skins)
        return
    if OS.get_cmdline_user_args().has("--pacing"):
        await check_frame_pacing()
        return
    if OS.get_cmdline_user_args().has("--mobile-cache"):
        # TitleManager opens the score store after nine frames. Close the player while it is being created.
        while not FileAccess.file_exists(storage.get_current_dir().path_join("MajScores.db")):
            await process_frame
        print("GODOT_MOBILE_CACHE_READY")
        finish()
        return
    if OS.get_cmdline_user_args().has("--edges"):
        await check_edges()
        return
    if OS.get_cmdline_user_args().has("--transition"):
        await check_transition()
        return
    var buttons := OS.get_cmdline_user_args().has("--button-motion")
    if buttons and not await check_title_motion():
        return
    await title_scanned()
    if not await check_title_releases():
        return
    if online_index >= 0:
        await key_stroke(KEY_C)
        await scene_named("Login")
        await check_online()
        return
    if OS.get_cmdline_user_args().has("--no-endpoint"):
        await key_stroke(KEY_C)
        await scene_named("List")
        print("GODOT_LOGIN_SKIP_PASSED")
        finish()
        return
    if not await enter_offline_list(buttons):
        return
    var title: Label = current_scene.get_node(MAIN + "CoverList/CenterCoverDisplayer/ChartMetadataDisplayer/Title")
    if OS.get_cmdline_user_args().has("--library"):
        await check_library()
        return
    if buttons:
        await check_button_motion()
        return
    if runtime_info:
        await check_runtime_info()
        return
    if startup_import:
        var target := storage.get_current_dir().path_join("MaiCharts/Import/MAJTITLE/track.opus")
        if not FileAccess.file_exists(target) or FileAccess.get_sha256(target) != FileAccess.get_sha256(original_song().path_join("track.opus")):
            fail("The archive queued during Init did not survive the transition to the title screen")
            return
        if not check_mobile_suspend():
            return
        if title.text != "MAJTITLE" or not title.is_visible_in_tree():
            fail("The startup import was unavailable at the first song selection")
            return
        print("GODOT_STARTUP_IMPORT_VALIDATION_PASSED MAJTITLE")
        finish()
        return
    if OS.get_cmdline_user_args().has("--empty-import"):
        var covers := MAIN + "CoverList/"
        if not current_scene.get_node(covers + "WhenCollectionIsEmpty").visible or current_scene.get_node(covers + "Progress").text != "Ciallo～(∠・ω< )⌒★":
            fail("Expected a fresh mobile profile with no mounted chart directories")
            return
        await check_import()
        return
    if OS.get_cmdline_user_args().has("--main-clip"):
        await check_main_clip()
        return
    if style >= 0:
        var active_style := OS.get_cmdline_user_args()[style + 1]
        if active_style in ["LiquidGlass", "GaussianBlur"]:
            await check_backdrop(active_style)
        else:
            await check_quality(active_style)
        return
    if OS.get_cmdline_user_args().has("--fonts"):
        await check_fonts()
        return
    if OS.get_cmdline_user_args().has("--marquee"):
        await check_marquee()
        return
    if OS.get_cmdline_user_args().has("--carousel"):
        await check_carousel()
        return
    var previous := title.text
    await key_stroke(KEY_RIGHT)
    if title.text == previous:
        fail("The song selection did not move")
        return
    await key_stroke(KEY_LEFT)
    if OS.get_cmdline_user_args().has("--import-chart"):
        await check_import()
        return
    if OS.get_cmdline_user_args().has("--load-errors"):
        await check_load_errors()
        return
    if OS.get_cmdline_user_args().has("--covers"):
        await check_covers()
        return
    if OS.get_cmdline_user_args().has("--markup"):
        await check_markup()
        return
    if OS.get_cmdline_user_args().has("--mines"):
        await check_mines()
        return
    if OS.get_cmdline_user_args().has("--background"):
        await check_background()
        return
    if OS.get_cmdline_user_args().has("--reverse-swipe"):
        await check_reverse_swipe()
        return
    if OS.get_cmdline_user_args().has("--collections"):
        await check_collections()
        return
    if OS.get_cmdline_user_args().has("--option-pool"):
        await check_option_pool()
        return
    if OS.get_cmdline_user_args().has("--settings"):
        await check_settings()
        return
    if OS.get_cmdline_user_args().has("--search"):
        await check_search()
        return
    var groups := OS.get_cmdline_user_args().has("--touch-groups")
    var song := "DYDY之歌" if groups else "MAJTITLE"
    var difficulty := "Expert" if groups else "Easy"
    var movie := OS.get_cmdline_user_args().has("--video")
    if movie:
        song = "EX-AID"
        difficulty = "Expert"
    var progress: Label = current_scene.get_node(MAIN + "CoverList/Progress")
    var song_count := int(progress.text.get_slice("/", 1))
    for i in range(song_count):
        if title.text == song:
            break
        await key_stroke(KEY_RIGHT)
    if title.text != song:
        fail("Packaged song was not found " + song)
        return
    for i in range(7):
        if selected_level() == difficulty:
            break
        await key_stroke(KEY_UP)
    if selected_level() != difficulty:
        fail("Could not select " + difficulty)
        return
    if OS.get_cmdline_user_args().has("--skin"):
        await check_skin()
        return
    if skin_limit or skin_mipmaps:
        await check_skin_sampling(skin_limit)
        return
    if filter_grade or critical:
        await check_judge_options()
        return
    if not sensor.is_empty():
        await check_sensors(sensor)
        return
    if layout:
        await check_layout(render_percent)
        return
    if native_audio:
        await play_easy()
        if current_scene and current_scene.name == "List":
            finish()
        return
    if recording:
        if auto_mode > 0:
            await check_auto(auto_mode)
        elif OS.get_cmdline_user_args().has("--complete-take"):
            await play_easy()
            if current_scene and current_scene.name == "List":
                finish(0)
        else:
            await check_recording()
        return
    if gauge or timing_hud:
        await check_hud(gauge)
        return
    if ring_test >= 0:
        await check_ring_flash(OS.get_cmdline_user_args()[ring_test + 1] == "Classic")
        return
    if OS.get_cmdline_user_args().has("--masks"):
        await check_masks()
        return
    if auto_mode > 0:
        await check_auto(auto_mode)
        return
    if controls:
        await check_controls()
        return
    if retry or skip:
        await check_failure(retry)
        return
    if OS.get_cmdline_user_args().has("--preview"):
        await check_preview()
        return
    if OS.get_cmdline_user_args().has("--course") or OS.get_cmdline_user_args().has("--game-over"):
        await check_course(OS.get_cmdline_user_args().has("--game-over"))
        return
    if OS.get_cmdline_user_args().has("--practice"):
        await check_practice()
        return
    if movie:
        await check_movie()
        return
    if groups:
        await check_touch_groups()
        return
    await key_stroke(KEY_ENTER)
    await scene_named("Game")
    var first: AudioStreamPlayer = current_scene.get_node("NoteAudioManager")
    while not first.playing:
        await process_frame
    await at_beat(first, 1)
    if not await cancel_round(first):
        return
    if selected_level() != "Easy":
        fail("The selected difficulty changed after the interrupted round")
        return
    print("[Validation] Cancelled song released without recording a score")
    await play_easy()
    if current_scene and current_scene.name == "List" and await check_rank_order():
        finish(0)

# The new score makes ByRank order the levels differently. The cursor must follow the song, not its index.
func check_rank_order() -> bool:
    var title_path := MAIN + "CoverList/CenterCoverDisplayer/ChartMetadataDisplayer/Title"
    var progress_path := MAIN + "CoverList/Progress"
    var song: String = current_scene.get_node(title_path).text
    await open_search()
    await key_stroke(KEY_DOWN)
    await key_stroke(KEY_ENTER)
    await scene_named("List")
    var level := selected_level()
    var position: String = current_scene.get_node(progress_path).text
    if current_scene.get_node(title_path).text != song:
        fail("Sorting by rank lost the selected song")
        return false
    await key_stroke(KEY_UP)
    await create_timer(0.3).timeout
    var moved: String = current_scene.get_node(progress_path).text
    if selected_level() == level or moved == position:
        fail("The rank order did not follow the level " + str([level, position, selected_level(), moved]))
        return false
    if current_scene.get_node(title_path).text != song:
        fail("Changing the level by rank replaced %s with %s" % [song, current_scene.get_node(title_path).text])
        return false
    print("[Validation] Rank order moved ", song, " from ", position, " to ", moved)
    return true

func play_easy() -> void:
    await key_stroke(KEY_C)
    await scene_named("Game")
    var field := current_scene.get_node("Notes")
    for clip in ["judge", "judge_break", "slide", "slide_break"]:
        var frames: PackedVector4Array = field.get_meta(clip + "_frames")
        var rate := float(field.get_meta(clip + "_rate"))
        if frames.size() < 2 or rate != 60 or frames[-1].y != 0:
            fail("Missing or invalid animation samples for " + clip)
            return
    var player: AudioStreamPlayer = current_scene.get_node("NoteAudioManager")
    if native_audio:
        while is_instance_valid(player) and not current_scene.IsMusicPlaying:
            await process_frame
        if not is_instance_valid(player) or not current_scene.HasNativeAudio or not current_scene.HasAnswerTrack:
            fail("Expected native music and the original independent BASS answer track")
            return
        if current_scene.MusicPosition >= 0 or current_scene.AnswerPosition >= 0:
            fail("The native music and answer channels did not start in their shared pre-roll")
            return
        print("[Validation] Native pre-roll ", current_scene.MusicPosition, " / ", current_scene.AnswerPosition)
    else:
        while not player.playing:
            await process_frame
        if not player.stream is AudioStreamWAV or player.stream.get_length() < 87:
            fail("Expected the full MAJTITLE track")
            return
        for channel in player.get_children():
            if channel is AudioStreamPlayer:
                effects.append(channel)
        var data: PackedByteArray = player.stream.data
        if data.count(0) == data.size():
            fail("Empty audio buffer")
            return
    # The first note is deliberately missed and the second is late.
    var lanes := [4, 3, 2, 1, 5, 6, 7, 8]
    for i in range(1, 8):
        await at_beat(player, (i + 1) * 8, 0.070 if i == 1 else 0.0)
        if not check_game_diagnostics():
            return
        if native_audio:
            var difference: float = current_scene.MusicPosition - current_scene.AnswerPosition
            if not is_finite(difference) or abs(difference) > 0.05:
                fail("Native answer track drift exceeded 50 ms. Difference " + str(difference))
                return
        if OS.get_cmdline_user_args().has("--clock"):
            print("[Validation] Audio ", audio_time(player), " game ", current_scene.Seconds, " diff ", current_scene.Seconds - audio_time(player))
        await key_stroke(KEYS[lanes[i] - 1])
    var title: Label = current_scene.get_node(MAIN + "CenterInfoDisplayer/Header")
    if title.text != "Combo" or not title.is_visible_in_tree() or title.scale.x != 1:
        fail("The combo title is missing " + str([title.text, title.scale]))
        return
    if live_counts() != Vector2i(7, 1):
        fail("The live judgment panel did not reflect the first eight inputs " + str(live_counts()))
        return
    await at_beat(player, 68)
    await key_stroke(KEY_W)
    # Follow the first 1-5 slide across the actual panel.
    for j in range(17):
        await tap_sensor(player, 69 + j / 8.0, 1, 480.0 - 60.0 * j)
    var touch_lanes := [2, 6, 1, 8, 2, 6, 1, 8]
    for i in range(touch_lanes.size()):
        await tap_sensor(player, 72 + i * 4, touch_lanes[i], 220)
    for i in range(2):
        var code: Key = KEY_Z if i == 0 else KEY_D
        await at_beat(player, 104 + i * 8)
        send_key(code, true)
        await at_beat(player, 110 + i * 8)
        send_key(code, false)
    # Hit the first break, leave the rest to time out and let the mixer finish.
    var break_detail := OS.get_cmdline_user_args().has("--break-detail")
    if break_detail:
        # The simulated mixer may move ahead of the chart clock during a buffer refill.
        while current_scene.Seconds < OFFSET + 120.0 * BEAT + 0.024:
            await process_frame
    else:
        await at_beat(player, 120)
    await key_stroke(KEY_A)
    await at_beat(player, 184)
    if not current_scene.IsMusicPlaying:
        fail("Audio ended before the final note")
        return
    await scene_named("Result")
    effects.clear()
    var confirm: Control = current_scene.get_node(MAIN + "Buttons/Button4")
    if confirm.visible:
        fail("Result was confirmed before the original delay")
        return
    while not confirm.visible:
        await process_frame
    if OS.get_cmdline_user_args().has("--complete-take") and not await check_saved_indicator(false):
        return
    var histogram: TextureRect = current_scene.get_node(SUB + "NoteDiffGraph/Graph")
    if not histogram.texture or histogram.texture.get_size() != histogram.size.floor():
        fail("The shared judgment histogram was not rendered at the exported size")
        return
    var pixels := histogram.texture.get_image().get_data()
    if pixels.count(0) == pixels.size():
        fail("The result timing histogram was empty")
        return
    if not native_audio:
        for sound in [&"tap_perfect", &"slide", &"touch", &"break_tap", &"answer", &"answer_clock"]:
            if not played.has(sound):
                fail("No playback request reached the mixer for " + str(sound))
                return
        print("[Validation] Hit sounds ", played.keys())
    var counts := ["Critical", "Perfect", "Great", "Good", "Miss"]
    var totals := [0, 0, 0, 0, 0]
    var expected_misses := {"Note": 11, "Touch": 0, "Hold": 2, "Slide": 2, "Break": 4}
    var expected := {"Note": 19, "Touch": 8, "Hold": 4, "Slide": 3, "Break": 5}
    for kind in expected:
        var sum := 0
        var misses := 0
        for i in range(counts.size()):
            var path: String = SUB + "NoteResult/" + kind + "_" + counts[i]
            var cell: String = current_scene.get_node(path).text
            var value := int(cell)
            if kind == "Break" and counts[i] == "Perfect":
                if cell != "0":
                    var parts := cell.split("+")
                    if parts.size() != 2 or not parts[0].is_valid_int() or not parts[1].is_valid_int():
                        fail("Expected 2550+2500 break counts, got " + cell)
                        return
                    value = int(parts[0]) + int(parts[1])
                if break_detail:
                    if cell not in ["1+0", "0+1"]:
                        fail("Expected one noncritical Perfect break, got " + cell)
                        return
                    print("GODOT_BREAK_DETAIL_PASSED ", cell)
            totals[i] += value
            sum += value
            if i == 4:
                misses = value
        print("[Validation] ", kind, " ", sum, " missed ", misses)
        if sum != expected[kind] or misses != expected_misses[kind]:
            fail("Missing judgments or hits for " + kind)
            return
    var outcome: Label = current_scene.get_node(MAIN + "Omg")
    if not outcome.visible or outcome.text != "您输了":
        fail("The source loss text is missing")
        return
    var info := current_scene.get_node(MAIN + "SongInfo/EmbeddedSongCoverDisplayer")
    var palette: PackedColorArray = current_scene.get_meta("difficulty_colors")
    if not info.get_node("LevelCircle").self_modulate.is_equal_approx(palette[0]) or not info.get_node("BG/LevelColor").self_modulate.is_equal_approx(palette[0]):
        fail("Both source difficulty colors must follow the played level")
        return
    var previous_y := -INF
    for i in range(counts.size()):
        var path: String = MAIN + "SongResult/JudgmentDetail/Count/" + counts[i]
        var label: Label = current_scene.get_node(path)
        if label.global_position.y <= previous_y:
            fail("The result rows overlap at " + counts[i])
            return
        previous_y = label.global_position.y
        if int(label.text) != totals[i]:
            fail("Incorrect total for " + counts[i])
            return
    var accuracy := float(current_scene.get_node(MAIN + "SongResult/Acc/Current").text.trim_suffix("%"))
    var dx: String = current_scene.get_node(MAIN + "SongResult/DXScoreDisplayer/DxScore").text
    if not is_formatted(current_scene.get_node(MAIN + "SongResult/DXScoreDisplayer/DxScore")):
        fail("The source color tags of the DX score were not rendered")
        return
    # Accept frame jitter at grade boundaries while checking the actual DX and accuracy values.
    var expected_dx: int = totals[0] * 3 + totals[1] * 2 + totals[2]
    var actual_dx := int(dx.get_slice("/", 0).get_slice(" ", dx.count(" ")))
    if actual_dx != expected_dx or not dx.ends_with("/117") or accuracy <= 0 or accuracy >= 100:
        fail("Invalid score for the mixed input replay")
        return
    if totals == [19, 0, 1, 0, 19] and abs(accuracy - 40.4898) > 0.00001:
        fail("Unexpected break bonus or achievement score")
        return
    if OS.get_cmdline_user_args().has("--online-round"):
        if not current_scene.get_node(MAIN + "Indicators/ScoreUpload/Content/Icons/Success").visible:
            fail("The original score sender did not report a successful upload")
            return
        await key_stroke(KEY_C)
        var feedback := current_scene.get_node(MAIN + "SongFeedback")
        var comment: LineEdit = feedback.get_node("CommentInput/Text Area/Text (Legacy)")
        var ready_by := Time.get_ticks_msec() + 6000
        while (not feedback.visible or not comment.editable) and Time.get_ticks_msec() < ready_by:
            await process_frame
        if not feedback.visible or not comment.editable or not feedback.get_node("Like/SelectionOutline").visible:
            fail("The first play did not restore the server vote. Panel %s, selection %s" % [
                feedback.visible, feedback.get_node("Like/SelectionOutline").visible])
            return
        var center := (current_scene.get_node(MAIN.trim_suffix("/")) as Control).get_global_rect().get_center()
        contact(center, true)
        await create_timer(0.08).timeout
        var responded: bool = not feedback.get_node("Like/SelectionOutline").visible
        contact(center, false)
        await process_frame
        await process_frame
        if not responded or feedback.get_node("Like/SelectionOutline").visible:
            fail("The original like toggle did not handle a center contact")
            return
        comment.grab_focus()
        await type_keyword(comment, "test")
        comment.release_focus()
        if comment.text != "test" or not feedback.get_node("CommentInput/Image").visible:
            fail("The converted comment input did not accept a keyboard edit")
            return
        var clear: Control = feedback.get_node("CommentInput/Image")
        if clear.modulate != Color.WHITE:
            fail("The clear button is tinted before sending " + str(clear.modulate))
            return
        await key_stroke(KEY_C)
        var sending_by := Time.get_ticks_msec() + 3000
        while comment.editable and Time.get_ticks_msec() < sending_by:
            await process_frame
        await create_timer(0.3).timeout
        # Disabled color of the source ColorBlock.
        if comment.editable or not clear.visible or not clear.modulate.is_equal_approx(Color(0.78431374, 0.78431374, 0.78431374, 0.5019608)):
            fail("The clear button was not disabled while sending " + str([comment.editable, clear.visible, clear.modulate]))
            return
    await key_stroke(KEY_C)
    await scene_named("List")
    if OS.get_cmdline_user_args().has("--complete-take") and not verify_recording():
        return
    if current_scene.get_node(MAIN + "CoverList/CenterCoverDisplayer/ChartMetadataDisplayer/Title").text != "MAJTITLE":
        fail("The selected song was lost after the round")
        return
    var panel = current_scene.get_node(MAIN + "CoverList/CenterCoverDisplayer/MaiScoreDisplayer")
    var stored_rate := float(panel.get_node("Rate").text.trim_suffix("%"))
    if not panel.visible or abs(stored_rate - accuracy) > 0.00011:
        fail("The previous score was not displayed after returning to List")
        return
    if not FileAccess.file_exists(storage.get_current_dir().path_join("MajScores.db")):
        fail("The isolated score database is missing")
        return
    print("GODOT_PLAYER_VALIDATION_PASSED ", totals, " ", dx, " ", accuracy, "%")
