#pragma once
#include <cstdint>
#include <vector>

namespace beatforge {
struct Onset {
    int64_t time_ms;
    int lane;
    float strength;
    float sub;
    float mid;
    float high;
};
std::vector<Onset> analyze_pcm(const float* samples, int64_t count, int sample_rate);
}
