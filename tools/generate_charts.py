#!/usr/bin/env python3
"""Offline pre-cache beatmap builder for MP3, OGG and WAV using librosa.

The analysis is heuristic. Output charts are playable drafts and must be reviewed
before they are used for ranked/competitive scoring.
"""
from __future__ import annotations
import argparse
import json
from pathlib import Path

import librosa
import numpy as np


def feature_bands(y: np.ndarray, sr: int, hop: int):
    spectrum = np.abs(librosa.stft(y, n_fft=2048, hop_length=hop))
    freqs = librosa.fft_frequencies(sr=sr, n_fft=2048)
    low = np.sum(spectrum[freqs < 140.0], axis=0)
    mid = np.sum(spectrum[(freqs >= 140.0) & (freqs < 2400.0)], axis=0)
    high = np.sum(spectrum[freqs >= 2400.0], axis=0)
    centroid = librosa.feature.spectral_centroid(S=spectrum, sr=sr)[0]
    return low, mid, high, centroid


def choose_lane(t: float, frame_times: np.ndarray, low: np.ndarray, mid: np.ndarray,
                high: np.ndarray, centroid: np.ndarray, centroid_median: float) -> int:
    lo = float(np.interp(t, frame_times, low))
    me = float(np.interp(t, frame_times, mid))
    hi = float(np.interp(t, frame_times, high))
    ce = float(np.interp(t, frame_times, centroid))
    # Bass-heavy transient -> left lane; high-frequency transient -> right lane.
    # Midrange is split by spectral centroid to use the two middle lanes.
    if lo >= me * 1.12 and lo >= hi * 1.12:
        return 0
    if hi >= me * 1.12 and hi >= lo * 1.05:
        return 3
    return 1 if ce <= centroid_median else 2


def make_chart(audio: Path, track_id: str, title: str, artist: str,
               cover_art: str, audio_path: str, out: Path) -> None:
    y, sr = librosa.load(str(audio), sr=22050, mono=True)
    duration = float(librosa.get_duration(y=y, sr=sr))
    tempo, beat_times = librosa.beat.beat_track(y=y, sr=sr, units="time", trim=False)
    bpm = float(np.asarray(tempo).reshape(-1)[0])
    hop = 256
    onset_env = librosa.onset.onset_strength(y=y, sr=sr, hop_length=hop)
    frames = librosa.onset.onset_detect(
        onset_envelope=onset_env, sr=sr, hop_length=hop,
        backtrack=False, pre_max=4, post_max=4, pre_avg=8, post_avg=8,
        delta=0.10, wait=7,
    )
    onset_times = librosa.frames_to_time(frames, sr=sr, hop_length=hop)
    low, mid, high, centroid = feature_bands(y, sr, hop)
    frame_times = librosa.frames_to_time(np.arange(len(centroid)), sr=sr, hop_length=hop)
    centroid_median = float(np.median(centroid))
    max_env = max(float(np.max(onset_env)), 1e-9)

    def event_at(t: float, strength: float):
        frame = int(round(t * sr / hop))
        frame = min(max(frame, 0), len(onset_env) - 1)
        return {
            "t": float(t),
            "strength": float(np.clip(strength, 0.0, 1.0)),
            "lane": choose_lane(t, frame_times, low, mid, high, centroid, centroid_median),
        }

    raw = []
    for t, frame in zip(onset_times, frames):
        t = float(t)
        if 0.10 < t < duration - 0.10:
            raw.append(event_at(t, onset_env[min(int(frame), len(onset_env) - 1)] / max_env))

    beats = []
    for t in beat_times:
        t = float(t)
        if 0.10 < t < duration - 0.10:
            beats.append(event_at(t, 0.58))

    beat_values = np.asarray([item["t"] for item in beats], dtype=np.float32)
    offbeats = [event for event in raw
                if not len(beat_values) or float(np.min(np.abs(beat_values - event["t"]))) > 0.085]

    def encode(events, min_gap_ms):
        result = []
        last_ms = -100000
        last_lane = -1
        same_lane_run = 0
        lane_counts = [0, 0, 0, 0]
        for event in sorted(events, key=lambda item: item["t"]):
            ms = round(event["t"] * 1000)
            if ms - last_ms < min_gap_ms:
                continue
            lane = int(event["lane"])
            # Keep spectral preference, but avoid leaving one or more play lanes
            # nearly empty on songs whose mix is dominated by only two bands.
            total = sum(lane_counts)
            if total >= 6:
                least_used = min(range(4), key=lambda i: lane_counts[i])
                if lane != least_used and lane_counts[lane] / total >= 0.36 and lane_counts[least_used] / total < 0.18:
                    lane = least_used
            # Keep long runs from sticking to one column. This is a readability
            # rule, not a claim that the source instrument moved between bands.
            if lane == last_lane:
                same_lane_run += 1
            else:
                same_lane_run = 1
            if same_lane_run >= 3:
                lane = (lane + (1 if lane < 3 else -1))
                same_lane_run = 1
            result.append({
                "time_ms": ms, "lane": lane, "type": "tap", "end_ms": ms,
                "direction": "up", "accent": round(float(event["strength"]), 3),
            })
            lane_counts[lane] += 1
            last_ms, last_lane = ms, lane
        return result

    hard_notes = encode(beats + [e for e in offbeats if e["strength"] >= 0.18], 112)
    forge_notes = encode(beats + [e for e in offbeats if e["strength"] >= 0.08], 92)

    # AUDIT FIX: on a short/sparse track the Hard and Forge gates above can both become
    # no-ops (no onset falls in the 92-112ms gap window or the 0.08-0.18 strength window),
    # silently producing a Forge tier that is byte-identical to Hard -- confirmed on
    # track_002 in this project (see audit report). Rather than trust the thresholds blindly,
    # progressively relax Forge's strength floor until it actually differs from Hard (or we
    # hit a floor low enough that further relaxing would just be noise).
    if forge_notes == hard_notes:
        for relaxed_floor in (0.05, 0.03, 0.0):
            forge_notes = encode(beats + [e for e in offbeats if e["strength"] >= relaxed_floor], 92)
            if forge_notes != hard_notes:
                break

    difficulties = {
        "Easy": {"level": 2, "notes": encode(beats[::2], 260)},
        "Normal": {"level": 5, "notes": encode(beats, 150)},
        "Hard": {"level": 9, "notes": hard_notes},
        "Forge": {"level": 12, "notes": forge_notes},
    }
    chart = {
        "format": "beatforge.bfchart",
        "format_version": 1,
        "track": {
            "track_id": track_id, "title": title, "artist": artist,
            "bpm": round(bpm, 2), "audio_offset_ms": 0,
            "preview_start_ms": min(8000, round(duration * 100)),
            "duration_ms": round(duration * 1000), "cover_art": cover_art,
            "audio_path": audio_path,
        },
        "analysis": {
            "method": "offline librosa beat tracking + onset detection + sub/mid/high spectral bands",
            "sample_rate_hz": sr, "automatic_chart": True, "manually_verified": False,
            "note": "Automatic chart draft; human timing and lane review plus device calibration are required before ranked play.",
        },
        "difficulties": difficulties,
    }
    out.parent.mkdir(parents=True, exist_ok=True)
    out.write_text(json.dumps(chart, ensure_ascii=False, indent=2), encoding="utf-8")
    counts = ", ".join(f"{name}={len(data['notes'])}" for name, data in difficulties.items())
    print(f"{title}: BPM≈{bpm:.2f}; {counts}")


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("audio", type=Path, help="MP3, OGG ou WAV")
    parser.add_argument("output", type=Path, help="Saída .bfchart")
    parser.add_argument("--id", default="bf_track_imported")
    parser.add_argument("--title", default="Imported Track")
    parser.add_argument("--artist", default="Unknown")
    parser.add_argument("--cover", default="")
    parser.add_argument("--audio-path", default="")
    args = parser.parse_args()
    make_chart(args.audio, args.id, args.title, args.artist, args.cover, args.audio_path, args.output)
