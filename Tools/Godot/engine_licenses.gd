extends SceneTree
## Writes the license texts compiled into this engine to the directory given on the command line.

func _init() -> void:
    var directory := OS.get_cmdline_user_args()[0]
    write(directory.path_join("LICENSE.txt"), Engine.get_license_text())
    var components := PackedStringArray()
    for component in Engine.get_copyright_info():
        components.append(component.name)
        for part in component.parts:
            components.append("Files: " + ", ".join(part.files))
            for copyright in part.copyright:
                components.append("Copyright: " + copyright)
            components.append("License: " + part.license)
        components.append("")
    write(directory.path_join("COPYRIGHT.txt"), "\n".join(components))
    var texts := Engine.get_license_info()
    for id in texts:
        write(directory.path_join("Texts").path_join(id + ".txt"), texts[id])
    quit()

func write(path: String, text: String) -> void:
    DirAccess.make_dir_recursive_absolute(path.get_base_dir())
    var file := FileAccess.open(path, FileAccess.WRITE)
    file.store_string(text)
    file.close()
