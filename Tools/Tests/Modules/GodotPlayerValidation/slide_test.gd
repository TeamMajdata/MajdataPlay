extends RefCounted

# Drive the original slide test manager through the exported properties of its converted scene.

var tree: SceneTree
var scene: Node

func fail(reason: String) -> bool:
    tree.fail(reason)
    return false

func until(state: String, seconds := 10.0) -> bool:
    var limit := Time.get_ticks_msec() + int(seconds * 1000)
    while scene.State != state:
        if Time.get_ticks_msec() > limit:
            return fail("SlideTest stayed in " + scene.State + " instead of " + state + " " + scene.LastError)
        await tree.process_frame
    return true

func generate(chart: String) -> bool:
    scene.Generate()
    if scene.State != "Loading":
        return fail("Generation did not start")
    if not await until("Playing"):
        return false
    if scene.Fumen != chart:
        return fail("Unexpected chart " + scene.Fumen)
    return true

func run(player: SceneTree) -> bool:
    tree = player
    await tree.scene_named("SlideTest")
    scene = tree.current_scene
    # Values serialized in SlideTest.unity.
    if [scene.Simai, scene.SlideCode, scene.TableName, scene.StartKey, scene.Duration] != ["1-5[4:1]", "1P6K7", "line3", 1, "[4:1]"]:
        return fail("The Unity settings were not converted")
    if [scene.Bpm, scene.LeadInSec, scene.TailSec, scene.PlaybackSpeed] != [120.0, 2.0, 1.0, 1.0]:
        return fail("The Unity clock settings were not converted")
    if not await until("Playing"):
        return false
    var cover: TextureRect = scene.get_node("CanvasTemplate/Main_Display/Background/Cover")
    if not cover.texture or not cover.visible or scene.get_node("CanvasTemplate/Main_Display/Background/VideoRenderer").visible:
        return fail("The default cover of BGManager is missing")
    if scene.Seconds < -2 or scene.Seconds > -1.5 or scene.Fumen != "(120){4}1K3[4:1],E":
        return fail("The scene did not generate its table on start " + str([scene.Seconds, scene.Fumen]))
    if not is_equal_approx(scene.Length, 2.0):
        return fail("Unexpected chart length " + str(scene.Length))
    var board: Control = scene.get_node("CanvasTemplate/Sub_Display")
    if not board.get_node("Static/ChartAnalyzer/Graph").texture or not scene.get_node("Notes").visible:
        return fail("The chart graph or the note pools are missing")
    # The original keeps updating while paused, but only steps advance the clock.
    scene.TogglePause()
    var paused: float = scene.Seconds
    await tree.create_timer(0.2).timeout
    if scene.State != "Paused" or scene.Seconds != paused:
        return fail("The clock advanced while paused")
    scene.StepFrames(10)
    await tree.process_frame
    await tree.process_frame
    if absf(scene.Seconds - paused - 10.0 / 60.0) > 0.001:
        return fail("Stepping advanced the clock by " + str(scene.Seconds - paused))
    if not tree.check_timebar(board.get_node("Dynamic/Time"), scene.Seconds, scene.Length):
        return false
    scene.TogglePause()
    # Unity limits the time of a stalled frame to a third of a second.
    var resumed: float = scene.Seconds
    OS.delay_msec(800)
    await tree.process_frame
    await tree.process_frame
    if scene.Seconds - resumed > 0.7:
        return fail("A stalled frame advanced the clock by " + str(scene.Seconds - resumed))
    if not await until("Paused"):
        return false
    if scene.Seconds < scene.Length or scene.JudgedCount != 2:
        return fail("Autoplay did not finish the star and its slide " + str([scene.Seconds, scene.JudgedCount]))

    # Every source loads a fresh chart through the shared note loader.
    scene.PlaybackSpeed = 2.0
    scene.Source = 0
    scene.Simai = "1-5-1[4:1]/2w6[4:1]"
    for style in [0, 2]:
        scene.SlidePathStyle = style
        if not await generate("(120){4}1-5-1[4:1]/2w6[4:1],E") or scene.JudgedCount != 0:
            return fail("The previous chart was not replaced " + str(scene.JudgedCount))
        if not await until("Paused") or scene.JudgedCount != 4:
            return fail("Unexpected judgments for simai notes " + str(scene.JudgedCount))
    scene.IsSimaiSlideTranslated = false
    if not await generate("(120){4}1-5-1[4:1]/2w6[4:1],E") or not await until("Paused"):
        return false
    scene.Source = 1
    if not await generate("(120){4}1P6K7[4:1],E") or not await until("Paused"):
        return false
    scene.Source = 2
    scene.TableName = "line9"
    scene.Generate()
    if not await until("Error") or not scene.LastError.contains("line9"):
        return fail("An unknown table was not reported")
    scene.TableName = "wifi"
    scene.StartKey = 3
    scene.IsLooping = true
    if not await generate("(120){4}3w7[4:1],E") or not await until("Loading") or not await until("Playing"):
        return fail("The finished chart did not loop")
    scene.IsLooping = false
    return await panel()

# The debugger tab shows the same status and actions as SlideTestManagerInspector.
func panel() -> bool:
    var tab: Control = load("res://addons/test_scenes/slide_test.gd").new()
    tree.root.add_child(tab)
    var actions := []
    tab.requested.connect(func(action: String, data: Array) -> void: actions.append([action, data]))
    if not tab.generate.disabled:
        return fail("The slide test actions are available without a player")
    tab.display(["Paused", true, 1.5, 2.0, 1.0, "chart", "", ["ExtendSlideDrop 1-3"], ["line3", "wifi"]])
    for button in [tab.generate, tab.pause, tab.steps, tab.tables.get_child(1)]:
        button.pressed.emit()
    if actions != [["generate", []], ["toggle_pause", []], ["step", [10]], ["generate_table", ["wifi"]]]:
        return fail("Unexpected slide test actions " + str(actions))
    if tab.pause.text != "Resume" or tab.progress.value != 0.75 or tab.slides.text != "ExtendSlideDrop 1-3":
        return fail("The slide test status is incomplete")
    tab.free()
    return true
