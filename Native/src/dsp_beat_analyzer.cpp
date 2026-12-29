#include "dsp_beat_analyzer.hpp"
#include "dsp_core.hpp"
#include <godot_cpp/variant/dictionary.hpp>
#include <godot_cpp/core/class_db.hpp>

using namespace godot;

void DspBeatAnalyzer::_bind_methods() {
    ClassDB::bind_method(D_METHOD("analyze_pcm", "pcm", "sample_rate"), &DspBeatAnalyzer::analyze_pcm);
}

Array DspBeatAnalyzer::analyze_pcm(const PackedFloat32Array& pcm, int sample_rate) const {
    Array result;
    const std::vector<beatforge::Onset> onsets = beatforge::analyze_pcm(pcm.ptr(), pcm.size(), sample_rate);
    for (const beatforge::Onset& onset : onsets) {
        Dictionary item;
        item["time_ms"] = onset.time_ms;
        item["lane"] = onset.lane;
        item["strength"] = onset.strength;
        item["sub"] = onset.sub;
        item["mid"] = onset.mid;
        item["high"] = onset.high;
        result.push_back(item);
    }
    return result;
}
