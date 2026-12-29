#include "dsp_beat_analyzer.hpp"
#include <godot_cpp/core/class_db.hpp>
#include <godot_cpp/godot.hpp>

using namespace godot;

void initialize_beatforge_module(ModuleInitializationLevel level) {
    if (level != MODULE_INITIALIZATION_LEVEL_SCENE) return;
    ClassDB::register_class<DspBeatAnalyzer>();
}

void uninitialize_beatforge_module(ModuleInitializationLevel level) {
    // The extension owns no persistent global resources; its analyzer instances
    // are RefCounted and are released by Godot before the library is unloaded.
    static_cast<void>(level);
}

extern "C" {
GDExtensionBool GDE_EXPORT beatforge_dsp_library_init(
    GDExtensionInterfaceGetProcAddress get_proc_address,
    GDExtensionClassLibraryPtr library,
    GDExtensionInitialization* initialization) {
    GDExtensionBinding::InitObject init_obj(get_proc_address, library, initialization);
    init_obj.register_initializer(initialize_beatforge_module);
    init_obj.register_terminator(uninitialize_beatforge_module);
    init_obj.set_minimum_library_initialization_level(MODULE_INITIALIZATION_LEVEL_SCENE);
    return init_obj.init();
}
}
