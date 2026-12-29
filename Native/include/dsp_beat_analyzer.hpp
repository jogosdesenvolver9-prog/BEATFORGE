#pragma once
#include <godot_cpp/classes/ref_counted.hpp>
#include <godot_cpp/variant/packed_float32_array.hpp>
#include <godot_cpp/variant/array.hpp>

namespace godot {
class DspBeatAnalyzer : public RefCounted {
    GDCLASS(DspBeatAnalyzer, RefCounted)
protected:
    static void _bind_methods();
public:
    Array analyze_pcm(const PackedFloat32Array& pcm, int sample_rate) const;
};
}
