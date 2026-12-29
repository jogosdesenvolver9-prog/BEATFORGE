#!/usr/bin/env python3
"""Measure chart/audio phase offsets from all five bundled MP3s.

The source MP3 and .bfchart files are read-only. Results are written to
Assets/AudioAlignment.json and applied at runtime as a separate, confidence-gated layer.
"""
from __future__ import annotations

import argparse
import hashlib
import json
import subprocess
import tempfile
import wave
from pathlib import Path

import numpy as np

ROOT = Path(__file__).resolve().parents[1]
SAMPLE_RATE = 22050
FFT_SIZE = 2048
HOP = 256
MAX_OFFSET_MS = 120
MIN_MATCH_EVENTS = 8


def detect_onsets(audio_path: Path) -> np.ndarray:
    command = [
        "ffmpeg", "-v", "error", "-i", str(audio_path),
        "-f", "f32le", "-ac", "1", "-ar", str(SAMPLE_RATE), "pipe:1",
    ]
    decoded = subprocess.run(command, check=True, stdout=subprocess.PIPE, stderr=subprocess.PIPE)
    samples = np.frombuffer(decoded.stdout, dtype="<f4").copy()
    if samples.size < FFT_SIZE * 4:
        raise ValueError(f"áudio curto demais para FFT: {audio_path.name}")
    samples[~np.isfinite(samples)] = 0.0
    np.clip(samples, -1.0, 1.0, out=samples)

    frames = np.lib.stride_tricks.sliding_window_view(samples, FFT_SIZE)[::HOP]
    window = np.hanning(FFT_SIZE).astype(np.float32)
    flux = np.zeros(len(frames), dtype=np.float32)
    previous = np.zeros(FFT_SIZE // 2 + 1, dtype=np.float32)
    batch_size = 1024

    for start in range(0, len(frames), batch_size):
        block = frames[start:start + batch_size] * window[None, :]
        magnitude = np.abs(np.fft.rfft(block, axis=1)).astype(np.float32)
        differences = magnitude.copy()
        differences[0] -= previous
        if len(magnitude) > 1:
            differences[1:] -= magnitude[:-1]
        np.maximum(differences, 0.0, out=differences)

        # Symmetric normalization prevents near-silent previous frames from making
        # the onset ratio explode. The very first frame has no predecessor and is
        # explicitly excluded below instead of dominating the global threshold.
        current_energy = magnitude.sum(axis=1)
        previous_energy = np.empty(len(magnitude), dtype=np.float32)
        previous_energy[0] = previous.sum()
        if len(magnitude) > 1:
            previous_energy[1:] = magnitude[:-1].sum(axis=1)
        denominators = np.maximum(1e-4, (current_energy + previous_energy) * 0.5)
        flux[start:start + len(magnitude)] = differences.sum(axis=1) / denominators
        previous = magnitude[-1].copy()

    if flux.size:
        flux[0] = 0.0  # no valid spectral difference exists before the first frame
    robust_maximum = float(np.quantile(flux, 0.995)) if flux.size else 0.0
    if robust_maximum <= 1e-8:
        return np.empty(0, dtype=np.float64)

    baseline = np.empty_like(flux)
    radius = 12
    for i in range(len(flux)):
        baseline[i] = np.median(flux[max(0, i-radius):min(len(flux), i+radius+1)])

    minimum_frames = max(1, round(0.092 * SAMPLE_RATE / HOP))
    peaks: list[int] = []
    last_frame = -minimum_frames
    for frame in range(2, len(flux) - 2):
        value = flux[frame]
        threshold = baseline[frame] * 1.50 + robust_maximum * 0.025
        if value < threshold or value < flux[frame-1] or value <= flux[frame+1]:
            continue
        if frame - last_frame < minimum_frames:
            continue
        peaks.append(frame)
        last_frame = frame

    return (np.asarray(peaks, dtype=np.float64) * HOP + FFT_SIZE * 0.5) * 1000.0 / SAMPLE_RATE


def nearest_distances(targets: np.ndarray, onsets: np.ndarray) -> np.ndarray:
    indexes = np.searchsorted(onsets, targets)
    right = np.clip(indexes, 0, len(onsets)-1)
    left = np.clip(indexes-1, 0, len(onsets)-1)
    return np.minimum(np.abs(onsets[right] - targets), np.abs(onsets[left] - targets))


def estimate_offset(onsets: np.ndarray, chart_times: np.ndarray) -> dict[str, float | int]:
    if len(onsets) == 0 or len(chart_times) < MIN_MATCH_EVENTS:
        return {
            "audio_offset_ms": 0,
            "confidence": 0.0,
            "match_rate": 0.0,
            "p95_residual_ms": 999.0,
            "matched_events": 0,
        }

    best_offset = 0
    best_score = -1.0
    best_distances = np.empty(0, dtype=np.float64)
    # Positive offset moves SongTimeMs backward. If a real transient appears
    # later than a chart note, chart_time + offset should meet that transient.
    for offset in range(-MAX_OFFSET_MS, MAX_OFFSET_MS + 1, 2):
        distances = nearest_distances(chart_times + offset, onsets)
        score = float(np.exp(-0.5 * (distances / 42.0) ** 2).mean())
        if score > best_score:
            best_score = score
            best_offset = offset
            best_distances = distances

    matched_distances = best_distances[best_distances <= 55.0]
    matched = int(matched_distances.size)
    match_rate = matched / max(1, len(chart_times))
    # Unmatched chart notes are not timing residuals: many valid musical notes
    # are not strong enough to appear in a generic spectral-flux onset detector.
    # Measure residual quality only on events that actually matched a detected
    # transient, while keeping match_rate as the penalty for unmatched events.
    p95 = float(np.percentile(matched_distances, 95)) if matched else 999.0
    timing_quality = float(np.exp(-p95 / 65.0)) if matched else 0.0
    confidence = float(np.clip(match_rate * timing_quality, 0.0, 1.0))

    if matched < MIN_MATCH_EVENTS or match_rate < 0.18 or confidence < 0.12:
        best_offset = 0

    return {
        "audio_offset_ms": int(best_offset),
        "confidence": round(confidence, 4),
        "match_rate": round(match_rate, 4),
        "p95_residual_ms": round(p95, 2),
        "matched_events": matched,
    }


def self_test() -> None:
    # Verify the sign convention and confidence calculation independently of audio I/O.
    synthetic_onsets = np.arange(500.0, 8500.0, 500.0)
    alignment = estimate_offset(synthetic_onsets, synthetic_onsets - 34.0)
    assert alignment["audio_offset_ms"] == 34, alignment
    assert alignment["confidence"] >= 0.8, alignment

    # Verify the real ffmpeg + FFT onset path using a deterministic transient train.
    samples = np.zeros(SAMPLE_RATE * 6, dtype=np.float32)
    for timestamp in np.arange(0.5, 5.6, 0.5):
        start = int(timestamp * SAMPLE_RATE)
        index = np.arange(900, dtype=np.float32)
        burst = 0.92 * np.exp(-index / 175.0) * np.sin(
            2.0 * np.pi * 120.0 * index / SAMPLE_RATE
        )
        samples[start:start + burst.size] += burst
    pcm16 = np.round(np.clip(samples, -1.0, 1.0) * 32767.0).astype("<i2")

    with tempfile.TemporaryDirectory(prefix="beatforge-sync-") as directory:
        fixture = Path(directory) / "synthetic_transients.wav"
        with wave.open(str(fixture), "wb") as wav_file:
            wav_file.setnchannels(1)
            wav_file.setsampwidth(2)
            wav_file.setframerate(SAMPLE_RATE)
            wav_file.writeframes(pcm16.tobytes())
        detected = detect_onsets(fixture)
        assert len(detected) >= 8, f"onset detector returned only {len(detected)} transients"

    print(
        f"[PASS] alignment sign/phase (+34 ms) and onset detector "
        f"({len(detected)} synthetic transients)"
    )


def main() -> None:
    parser = argparse.ArgumentParser()
    parser.add_argument("--output", type=Path, default=ROOT / "Assets" / "AudioAlignment.json")
    parser.add_argument("--report", type=Path, default=ROOT / "build" / "chart-alignment-report.json")
    parser.add_argument("--self-test", action="store_true")
    args = parser.parse_args()
    if args.self_test:
        self_test()
        return

    catalog = json.loads((ROOT / "Assets" / "Catalog.json").read_text(encoding="utf-8"))
    result: dict[str, object] = {
        "version": 1,
        "algorithm": "22050 Hz mono + 2048 Hann FFT + 256 hop + spectral flux + bounded robust phase search",
        "sample_rate_hz": SAMPLE_RATE,
        "tracks": {},
    }
    report: list[dict[str, object]] = []

    for track in catalog["tracks"]:
        track_id = str(track["track_id"])
        audio_path = ROOT / str(track["audio_path"]).removeprefix("res://")
        chart_path = ROOT / str(track["chart_path"]).removeprefix("res://")
        chart = json.loads(chart_path.read_text(encoding="utf-8"))
        times = sorted({
            int(note["time_ms"])
            for difficulty in chart.get("difficulties", {}).values()
            for note in difficulty.get("notes", [])
        })
        if not times:
            raise ValueError(f"chart sem timestamps: {chart_path.name}")

        onsets = detect_onsets(audio_path)
        if len(onsets) < MIN_MATCH_EVENTS:
            raise ValueError(
                f"detector encontrou apenas {len(onsets)} ataques em {audio_path.name}; "
                "não será gerado um mapa de sincronização vazio"
            )
        alignment = estimate_offset(onsets, np.asarray(times, dtype=np.float64))
        entry = {
            **alignment,
            "estimated_bpm": round(float(track.get("bpm", 0.0)), 2),
            "chart_event_count": len(times),
            "audio_onset_count": len(onsets),
            "audio_sha256": hashlib.sha256(audio_path.read_bytes()).hexdigest(),
        }
        result["tracks"][track_id] = entry
        report.append({"track_id": track_id, "title": track.get("title", ""), **entry})
        print(
            f"[SYNC] {track_id}: offset={entry['audio_offset_ms']:+d} ms, "
            f"confidence={entry['confidence']:.0%}, match={entry['match_rate']:.0%}, "
            f"matched={entry['matched_events']}/{len(times)}, onsets={len(onsets)}"
        )

    args.output.parent.mkdir(parents=True, exist_ok=True)
    args.output.write_text(json.dumps(result, ensure_ascii=False, indent=2), encoding="utf-8")
    args.report.parent.mkdir(parents=True, exist_ok=True)
    args.report.write_text(json.dumps(report, ensure_ascii=False, indent=2), encoding="utf-8")
    print(f"[PASS] alignment map saved: {args.output}")


if __name__ == "__main__":
    main()
