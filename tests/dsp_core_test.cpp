#include "dsp_core.hpp"
#include <algorithm>
#include <cmath>
#include <iostream>
#include <limits>
#include <vector>

int main() {
    constexpr int sr = 22050;
    constexpr int seconds = 4;
    std::vector<float> pcm(sr * seconds, 0.0f);
    for (int beat = 0; beat < 4; ++beat) {
        int start = beat * sr + 1000;
        for (int i = 0; i < 900; ++i) {
            float envelope = std::exp(-i / 180.0f);
            pcm[start + i] = 0.7f * envelope * std::sin(2.0f * 3.14159265f * 90.0f * i / sr);
        }
    }
    const auto hits = beatforge::analyze_pcm(pcm.data(), static_cast<int64_t>(pcm.size()), sr);
    if (hits.size() < 3) {
        std::cerr << "Expected at least three transient detections, got " << hits.size() << "\n";
        return 1;
    }
    for (const auto& hit : hits) {
        if (hit.time_ms < 0 || hit.time_ms > seconds * 1000 || hit.lane < 0 || hit.lane > 3) return 2;
        if (!std::isfinite(hit.strength) || !std::isfinite(hit.sub) || !std::isfinite(hit.mid) || !std::isfinite(hit.high)) return 3;
    }

    std::vector<float> short_buffer(1024, 0.5f);
    if (!beatforge::analyze_pcm(short_buffer.data(), static_cast<int64_t>(short_buffer.size()), sr).empty()) return 4;

    std::vector<float> silence(sr, 0.0f);
    if (!beatforge::analyze_pcm(silence.data(), static_cast<int64_t>(silence.size()), sr).empty()) return 5;

    std::vector<float> malformed = pcm;
    malformed[0] = std::numeric_limits<float>::quiet_NaN();
    malformed[1] = std::numeric_limits<float>::infinity();
    malformed[2] = -std::numeric_limits<float>::infinity();
    malformed[3] = 8.0f;
    malformed[4] = -8.0f;
    const auto sanitized = beatforge::analyze_pcm(malformed.data(), static_cast<int64_t>(malformed.size()), sr);
    if (sanitized.size() < 3) return 6;
    for (const auto& hit : sanitized) {
        if (!std::isfinite(hit.strength) || !std::isfinite(hit.sub) || !std::isfinite(hit.mid) || !std::isfinite(hit.high)) return 7;
    }

    std::vector<float> clipped = pcm;
    for (float& sample : clipped) sample *= 20.0f;
    const auto clipped_hits = beatforge::analyze_pcm(clipped.data(), static_cast<int64_t>(clipped.size()), sr);
    if (clipped_hits.size() < 3) return 8;
    for (const auto& hit : clipped_hits) {
        if (!std::isfinite(hit.strength) || !std::isfinite(hit.sub) || !std::isfinite(hit.mid) || !std::isfinite(hit.high)) return 9;
    }

    std::cout << "DSP core test passed: " << hits.size() << " transient candidates; silence, short buffers, clipping and NaN/Inf guarded\n";
    return 0;
}
