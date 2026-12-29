extends Control

const GAME_ROOT_SCRIPT := "res://Scripts/GameRoot.cs"
var _booting := false
var _error_panel: Control


func _ready() -> void:
    mouse_filter = Control.MOUSE_FILTER_STOP
    set_anchors_and_offsets_preset(Control.PRESET_FULL_RECT)
    call_deferred("_boot_game")


func _boot_game() -> void:
    if _booting:
        return
    _booting = true
    _clear_error()

    var script_resource = ResourceLoader.load(GAME_ROOT_SCRIPT)
    if script_resource == null:
        _show_error("Não foi possível carregar Scripts/GameRoot.cs. Confira BeatForge.sln, BeatForge.csproj e BeatForge.dll.")
        return

    var game_instance = script_resource.new()
    if game_instance == null:
        _show_error("O Godot encontrou GameRoot.cs, mas não conseguiu resolver BeatForge.GameRoot dentro de BeatForge.dll.")
        return
    if not game_instance is Control:
        game_instance.free()
        _show_error("BeatForge.GameRoot foi carregada, mas não é um Control válido.")
        return

    game_instance.name = "GameRoot"
    game_instance.set_anchors_and_offsets_preset(Control.PRESET_FULL_RECT)
    add_child(game_instance)
    _booting = false
    print("BEATFORGE_BOOTSTRAP_READY: GameRoot instantiated")


func _clear_error() -> void:
    if is_instance_valid(_error_panel):
        _error_panel.queue_free()
    _error_panel = null


func _show_error(message: String) -> void:
    _booting = false
    _clear_error()
    _error_panel = Control.new()
    _error_panel.set_anchors_and_offsets_preset(Control.PRESET_FULL_RECT)
    _error_panel.mouse_filter = Control.MOUSE_FILTER_STOP
    add_child(_error_panel)

    var background := ColorRect.new()
    background.color = Color("#070b18")
    background.set_anchors_and_offsets_preset(Control.PRESET_FULL_RECT)
    background.mouse_filter = Control.MOUSE_FILTER_IGNORE
    _error_panel.add_child(background)

    var title := Label.new()
    title.text = "BEATFORGE 10.0"
    title.horizontal_alignment = HORIZONTAL_ALIGNMENT_CENTER
    title.add_theme_font_size_override("font_size", 30)
    title.add_theme_color_override("font_color", Color("#55eaff"))
    title.set_anchors_preset(Control.PRESET_CENTER_TOP)
    title.position = Vector2(20, 110)
    title.size = Vector2(500, 52)
    _error_panel.add_child(title)

    var heading := Label.new()
    heading.text = "FALHA AO INICIAR O MOTOR C#"
    heading.horizontal_alignment = HORIZONTAL_ALIGNMENT_CENTER
    heading.add_theme_font_size_override("font_size", 18)
    heading.add_theme_color_override("font_color", Color("#ff6c9e"))
    heading.set_anchors_preset(Control.PRESET_CENTER_TOP)
    heading.position = Vector2(20, 205)
    heading.size = Vector2(500, 42)
    _error_panel.add_child(heading)

    var details := Label.new()
    details.text = message
    details.autowrap_mode = TextServer.AUTOWRAP_WORD_SMART
    details.horizontal_alignment = HORIZONTAL_ALIGNMENT_CENTER
    details.vertical_alignment = VERTICAL_ALIGNMENT_CENTER
    details.add_theme_font_size_override("font_size", 14)
    details.add_theme_color_override("font_color", Color("#e4edff"))
    details.set_anchors_preset(Control.PRESET_CENTER)
    details.position = Vector2(26, -120)
    details.size = Vector2(488, 240)
    _error_panel.add_child(details)

    var retry := Button.new()
    retry.text = "TENTAR NOVAMENTE"
    retry.set_anchors_preset(Control.PRESET_CENTER_BOTTOM)
    retry.position = Vector2(85, -125)
    retry.size = Vector2(370, 58)
    retry.add_theme_font_size_override("font_size", 17)
    retry.pressed.connect(_boot_game)
    _error_panel.add_child(retry)
    push_error("BEATFORGE_BOOT_FAILURE: " + message)
