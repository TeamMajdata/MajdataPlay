"""Stage Godot's Android template with the project's existing picker and activity sources."""

from contextlib import contextmanager
import os
from pathlib import Path
import shutil
import sys
import xml.etree.ElementTree as ET
from zipfile import ZipFile


REPO = Path(__file__).resolve().parents[2]
ANDROID = REPO / "Assets/Plugins/Android"
JAVA = Path("net/majdata/majdataplay")
SOURCES = ANDROID / "src/java" / JAVA
RESOURCES = ANDROID / "MajdataShortcuts.androidlib/src/main/res"
HOST = REPO / "Tools/Native/GodotAndroid"
ATTR = "{http://schemas.android.com/apk/res/android}"
ET.register_namespace("android", "http://schemas.android.com/apk/res/android")
ET.register_namespace("tools", "http://schemas.android.com/tools")


def template_path(engine):
    """Use an explicitly installed source archive or the standard editor data directory."""
    if os.environ.get("MAJDATA_ANDROID_TEMPLATE"):
        return Path(os.environ["MAJDATA_ANDROID_TEMPLATE"])
    if sys.platform == "darwin":
        root = Path.home() / "Library/Application Support/Godot"
    elif os.name == "nt":
        root = Path(os.environ["APPDATA"]) / "Godot"
    else:
        root = Path(os.environ.get("XDG_DATA_HOME", Path.home() / ".local/share")) / "godot"
    program = Path(shutil.which(engine) or engine).resolve()
    portable = program.parent
    if sys.platform == "darwin" and portable.name == "MacOS":
        portable = portable.parents[2]
    if any((portable / name).is_file() for name in ("_sc_", "._sc_")):
        root = portable / "editor_data"
    return root / "export_templates/4.8.stable.mono/android_source.zip"


def replace_once(text, old, new):
    """Fail the export when the source host or the Godot template changes its activity API."""
    if text.count(old) != 1:
        raise RuntimeError(f"Unexpected Android activity declaration {old!r}")
    return text.replace(old, new)


def merge_manifest(module, root):
    """Keep the Godot launcher alias and add the original VIEW filters and static shortcuts."""
    manifest = module / "AndroidManifest.xml"
    target = ET.parse(manifest)
    app = target.find("application")
    exported = []
    source = ET.parse(ANDROID / "AndroidManifest.xml")
    activities = {element.get(ATTR + "name").split(".")[-1]: element
                  for element in source.findall("./application/activity")}
    app.append(activities["MajdataShortcutActivity"])
    for item in activities["MajdataPlayActivity"]:
        if item.tag == "intent-filter" and item.find("action").get(ATTR + "name") == "android.intent.action.VIEW":
            exported.append(ET.tostring(item, encoding="unicode"))
        if item.tag == "meta-data" and item.get(ATTR + "name") == "android.app.shortcuts":
            exported.append(ET.tostring(item, encoding="unicode"))
    if len(exported) != 4:
        raise RuntimeError("Expected three Android VIEW filters and the static shortcut declaration")
    (root / "activity.xml").write_text("\n".join(exported), encoding="utf-8")
    target.write(manifest, encoding="utf-8", xml_declaration=True)
    for resource, name in (("xml/shortcuts.xml", "shortcuts.xml"), ("values/strings.xml", "majdata_shortcuts.xml")):
        directory = module / "res" / Path(resource).parent
        directory.mkdir(exist_ok=True, parents=True)
        shutil.copyfile(RESOURCES / resource, directory / name)


def adapt_activity(module):
    """Retain the template's splash and rendering lifecycle around the existing Java activity."""
    java = module / "java"
    package = java / JAVA
    package.mkdir(parents=True)
    for name in ("CSharpOnActivityResultCallback", "CSharpOnNewIntentCallback", "CSharpOnDispatchKeyEventCallback",
                 "FileIOKit", "SurfaceRefreshRate"):
        shutil.copyfile(SOURCES / (name + ".java"), package / (name + ".java"))
    shutil.copyfile(HOST / "GodotActivityEvents.java", package / "GodotActivityEvents.java")
    activity = (SOURCES / "MajdataPlayActivity.java").read_text(encoding="utf-8")
    activity = replace_once(activity, "import com.unity3d.player.UnityPlayer;", "")
    activity = replace_once(activity, "import com.unity3d.player.UnityPlayerActivity;",
                            "import org.godotengine.godot.GodotActivity;")
    activity = replace_once(activity, "extends UnityPlayerActivity", "extends GodotActivity")
    # Godot stores user:// in Android's private files directory. Keep the original CA initializer and importer.
    importer = Path("runtime/SystemCAImporter.java")
    (package / importer.parent).mkdir(exist_ok=True)
    source = (SOURCES / importer).read_text(encoding="utf-8")
    source = replace_once(source, "context.getExternalFilesDir(null)", "context.getFilesDir()")
    (package / importer).write_text(source, encoding="utf-8")
    activity = replace_once(activity, "currentActivity = this;", "currentActivity = this;\n        GodotActivityEvents.install();")
    touch = """    @Override
    public boolean dispatchTouchEvent(android.view.MotionEvent original)
    {
        android.view.MotionEvent event = GodotActivityEvents.surfaceTouch(this, original);
        try
        {
            return super.dispatchTouchEvent(event);
        }
        finally
        {
            if (event != original)
            {
                event.recycle();
            }
        }
    }
"""
    marker = "    public static Activity getCurrentActivity()"
    activity = replace_once(activity, marker, touch + marker)
    (package / "MajdataPlayActivity.java").write_text(activity, encoding="utf-8")
    launcher = java / "com/godot/game/GodotApp.java"
    app = replace_once(launcher.read_text(encoding="utf-8"), "import org.godotengine.godot.GodotActivity;",
                       "import net.majdata.majdataplay.MajdataPlayActivity;")
    launcher.write_text(replace_once(app, "extends GodotActivity", "extends MajdataPlayActivity"), encoding="utf-8")
    shortcut = (SOURCES / "MajdataShortcutActivity.java").read_text(encoding="utf-8")
    shortcut = replace_once(shortcut, "MajdataPlayActivity.class", "com.godot.game.GodotApp.class")
    (package / "MajdataShortcutActivity.java").write_text(shortcut, encoding="utf-8")
    storage = (SOURCES / "StorageAccess.java").read_text(encoding="utf-8")
    storage = replace_once(storage, "import com.unity3d.player.UnityPlayer;", "")
    storage = replace_once(storage, "UnityPlayer.currentActivity", "MajdataPlayActivity.getCurrentActivity()")
    (package / "StorageAccess.java").write_text(storage, encoding="utf-8")


@contextmanager
def stage_android_template(engine, project):
    """Prepare a fresh ignored build directory, leaving any existing Android project untouched."""
    root = project / ".godot/majdata-android"
    root.mkdir()
    try:
        build = root / "build"
        with ZipFile(template_path(engine)) as template:
            template.extractall(build)
        (build / ".gdignore").touch()
        (root / ".build_version").write_text("4.8.stable.mono\n", encoding="utf-8")
        (build / "gradlew").chmod(0o755)
        # Keep the library on the same SDK tools as the main Godot app.
        library = build / "dataLib/build.gradle"
        gradle = replace_once(library.read_text(encoding="utf-8"), "    compileSdk = versions.compileSdk",
                              "    compileSdk = versions.compileSdk\n    buildToolsVersion versions.buildTools")
        library.write_text(gradle, encoding="utf-8")
        module = build / "dataLib/src/main"
        adapt_activity(module)
        merge_manifest(module, root)
        yield
    finally:
        shutil.rmtree(root)
