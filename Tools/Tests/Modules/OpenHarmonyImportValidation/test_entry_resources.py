"""Check that the OpenHarmony chart import refers only to names that exist on the other side, without a build."""

import importlib.util
import json
import re
import unittest
from pathlib import Path

ROOT = Path(__file__).resolve().parents[4]
PLUGIN = ROOT / "Assets/Plugins/OpenHarmony"
RESOURCES = PLUGIN / "EntryResources~"
SPEC = importlib.util.spec_from_file_location("convert_project", ROOT / "Tools/Tuanjie/convert_project.py")
converter = importlib.util.module_from_spec(SPEC)
SPEC.loader.exec_module(converter)


def read(path):
    return (ROOT / path).read_text(encoding="utf-8-sig")


def constant(text, name):
    """Gets the string assigned to a constant of ArkTS or C#."""
    return re.search(rf"\b{name}(?:: string)? = ['\"]([^'\"]+)['\"]", text)[1]


class EntryResourceTests(unittest.TestCase):
    def setUp(self):
        # The module file has trailing commas, which JSON5 allows.
        module = re.sub(r",(\s*[}\]])", r"\1", (PLUGIN / "module.json5").read_text(encoding="utf-8"))
        self.module = json.loads(module)["module"]
        self.ability = self.module["abilities"][0]
        self.shortcuts = json.loads((RESOURCES / "base/profile/shortcuts_config.json").read_text())["shortcuts"]
        self.receiver = read("Assets/Plugins/OpenHarmony/ChartImport.ets")

    def test_module_refers_to_the_shortcuts(self):
        resources = {entry["name"]: entry.get("resource") for entry in self.ability["metadata"]}
        self.assertEqual(resources["ohos.ability.shortcuts"], "$profile:shortcuts_config")

    def test_shortcuts_start_the_player_ability(self):
        for shortcut in self.shortcuts:
            (want,) = shortcut["wants"]
            self.assertEqual(want["bundleName"], converter.BUNDLE_NAME)
            self.assertEqual(want["moduleName"], self.module["name"])
            self.assertEqual(want["abilityName"], self.ability["name"])

    def test_shortcut_resources_exist(self):
        strings = json.loads((RESOURCES / "base/element/shortcuts.json").read_text())["string"]
        names = {entry["name"] for entry in strings}
        for shortcut in self.shortcuts:
            self.assertIn(shortcut["label"][len("$string:"):], names)
            icon = RESOURCES / "base/media" / (shortcut["icon"][len("$media:"):] + ".png")
            self.assertEqual(icon.read_bytes()[:8], b"\x89PNG\r\n\x1a\n")

    def test_shortcuts_equal_the_android_ones(self):
        android = read("Assets/Plugins/Android/MajdataShortcuts.androidlib/src/main/res/xml/shortcuts.xml")
        self.assertEqual([shortcut["shortcutId"] for shortcut in self.shortcuts],
                         re.findall(r'android:shortcutId="(\w+)"', android))

    def test_receiver_knows_every_shortcut(self):
        parameter = constant(self.receiver, "SHORTCUT_PARAMETER")
        values = {shortcut["wants"][0]["parameters"][parameter] for shortcut in self.shortcuts}
        self.assertEqual(values, {constant(self.receiver, "ARCHIVE_SHORTCUT"), constant(self.receiver, "FOLDER_SHORTCUT")})

    def test_file_types_are_declared(self):
        (skill,) = [skill for skill in self.ability["skills"] if "ohos.want.action.viewData" in skill["actions"]]
        types = json.loads((RESOURCES / "rawfile/arkdata/utd/utd.json5").read_text())["UniformDataTypeDeclarations"]
        (adx,) = [entry for entry in types if ".adx" in entry["FilenameExtensions"]]
        # The system rejects a type that does not start with the name of the bundle.
        self.assertTrue(adx["TypeId"].startswith(converter.BUNDLE_NAME + "."))
        self.assertEqual([uri["type"] for uri in skill["uris"]], ["general.zip-archive", adx["TypeId"]])
        for uri in skill["uris"]:
            self.assertEqual((uri["scheme"], uri["linkFeature"]), ("file", "FileOpen"))

    def test_game_calls_existing_methods(self):
        game = read("Assets/Scripts/Misc/Import/OpenHarmony/ChartImportReceiver.cs")
        self.assertEqual(constant(game, "InstanceName"), constant(self.receiver, "INSTANCE_NAME"))
        self.assertIn(f"this.state = '{constant(game, 'PendingState')}'", self.receiver)
        methods = re.findall(r'\(InstanceName, "(\w+)"', game)
        self.assertEqual(methods, ["startNext", "getState", "getPath"])
        for method in methods:
            self.assertRegex(self.receiver, rf"(?m)^  {method}\(\): ")

    def test_ability_calls_an_existing_message(self):
        ability = read("Assets/Plugins/OpenHarmony/TuanjiePlayerAbility.ets")
        target, method = re.search(r"TuanjieSendMessage\('(\w+)', '(\w+)'", ability).groups()
        self.assertEqual(target, "GameManager")
        self.assertIn(f"public void {method}()", read("Assets/Scripts/Global/Managers/GameManager.cs"))


if __name__ == "__main__":
    unittest.main()
