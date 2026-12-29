#include "dsp_core.hpp"
#include <algorithm>
#include <cmath>
#include <complex>
#include <numeric>
#include <utility>

namespace beatforge {
namespace {
constexpr int kFftSize = 2048;
constexpr int kHop = 256;
constexpr float kPi = 3.14159265358979323846f;

void fft(std::vector<std::complex<float>>& a) {
    const int n = static_cast<int>(a.size());
    for (int i = 1, j = 0; i < n; ++i) {
        int bit = n >> 1;
        for (; j & bit; bit >>= 1) j ^= bit;
        j ^= bit;
        if (i < j) std::swap(a[i], a[j]);
    }
    for (int len = 2; len <= n; len <<= 1) {
        const float angle = -2.0f * kPi / static_cast<float>(len);
        const std::complex<float> wlen(std::cos(angle), std::sin(angle));
        for (int i = 0; i < n; i += len) {
            std::complex<float> w(1.0f, 0.0f);
            for (int j = 0; j < len / 2; ++j) {
                const auto u = a[i + j];
                const auto v = a[i + j + len / 2] * w;
                a[i + j] = u + v;
                a[i + j + len / 2] = u - v;
                w *= wlen;
            }
        }
    }
}

float median_in_place(std::vector<float>& values) {
    if (values.empty()) return 0.0f;
    const size_t mid = values.size() / 2;
    std::nth_element(values.begin(), values.begin() + mid, values.end());
    return values[mid];
}
}

std::vector<Onset> analyze_pcm(const float* samples, int64_t count, int sample_rate) {
    std::vector<Onset> output;
    if (!samples || count < kFftSize || sample_rate < 8000) return output;

    const int bins = kFftSize / 2;
    std::vector<float> previous(bins, 0.0f);
    std::vector<float> flux;
    std::vector<float> sub_energy, mid_energy, high_energy;
    std::vector<float> window(kFftSize);
    std::vector<float> median_window;
    median_window.reserve(25);
    for (int i = 0; i < kFftSize; ++i) {
        window[i] = 0.5f - 0.5f * std::cos(2.0f * kPi * i / (kFftSize - 1));
    }
    std::vector<std::complex<float>> spectrum(kFftSize);
    const int64_t frames = 1 + (count - kFftSize) / kHop;
    flux.reserve(static_cast<size_t>(frames));
    sub_energy.reserve(static_cast<size_t>(frames));
    mid_energy.reserve(static_cast<size_t>(frames));
    high_energy.reserve(static_cast<size_t>(frames));

    // Frequency bands match the mobile reactive HUD: sub 20–150 Hz, mid 150–2 kHz, high 2–8 kHz.
    for (int64_t frame = 0; frame < frames; ++frame) {
        const int64_t base = frame * kHop;
        for (int i = 0; i < kFftSize; ++i) {
            const float source = samples[base + i];
            // Imported PCM may contain NaN/Inf or over-range values. Sanitize before
            // the FFT so a single malformed sample cannot poison the full spectrum.
            const float safe_sample = std::isfinite(source) ? std::clamp(source, -1.0f, 1.0f) : 0.0f;
            spectrum[i] = std::complex<float>(safe_sample * window[i], 0.0f);
        }
        fft(spectrum);
        float f = 0.0f, sub = 0.0f, mid = 0.0f, high = 0.0f;
        for (int b = 1; b < bins; ++b) {
            const float mag = std::abs(spectrum[b]) / static_cast<float>(kFftSize);
            const float positive = std::max(0.0f, mag - previous[b]);
            f += positive;
            previous[b] = mag;
            const float hz = static_cast<float>(b) * sample_rate / kFftSize;
            if (hz < 150.0f) sub += mag;
            else if (hz < 2000.0f) mid += mag;
            else if (hz <= 8000.0f) high += mag;
        }
        flux.push_back(f);
        sub_energy.push_back(sub);
        mid_energy.push_back(mid);
        high_energy.push_back(high);
    }

    std::vector<float> baseline;
    baseline.reserve(flux.size());
    for (size_t i = 0; i < flux.size(); ++i) {
        const size_t begin = i > 12 ? i - 12 : 0;
        const size_t end = std::min(flux.size(), i + 13);
        median_window.clear();
        for (size_t j = begin; j < end; ++j) median_window.push_back(flux[j]);
        baseline.push_back(median_in_place(median_window));
    }

    float max_flux = *std::max_element(flux.begin(), flux.end());
    if (max_flux <= 1e-8f) return output;
    int64_t last_ms = -1000;
    for (size_t i = 1; i + 1 < flux.size(); ++i) {
        const float threshold = baseline[i] * 1.55f + max_flux * 0.018f;
        if (flux[i] < threshold || flux[i] < flux[i - 1] || flux[i] <= flux[i + 1]) continue;
        const int64_t time_ms = static_cast<int64_t>(std::llround((i * kHop + kFftSize * 0.5) * 1000.0 / sample_rate));
        if (time_ms - last_ms < 92) continue;
        const float sub = sub_energy[i], mid = mid_energy[i], high = high_energy[i];
        int lane = 1;
        if (sub >= mid && sub >= high) lane = 0;
        else if (high >= mid) lane = 3;
        else if (mid > sub * 1.35f) lane = 2;
        const float total = std::max(1e-8f, sub + mid + high);
        const float strength = std::clamp(flux[i] / max_flux, 0.0f, 1.0f);
        output.push_back({time_ms, lane, strength, sub / total, mid / total, high / total});
        last_ms = time_ms;
    }
    return output;
}
}
