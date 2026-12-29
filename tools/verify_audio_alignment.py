#!/usr/bin/env python3
"""Verify generated per-track audio alignment against the catalog and MP3 manifest."""
from __future__ import annotations

import hashlib
import json
import math
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]


def fail(message: str) -> None:
    raise SystemExit(f"[FAIL] {message}")


def main() -> None:
    catalog = json.loads((ROOT / "Assets" / "Catalog.json").read_text(encoding="utf-8"))
    manifest = json.loads((ROOT / "ASSET_MANIFEST.json").read_text(encoding="utf-8"))
    alignment = json.loads((ROOT / "Assets" / "AudioAlignment.json").read_text(encoding="utf-8"))

    catalog_tracks = {str(track["track_id"]): track for track in catalog.get("tracks", [])}
    manifest_tracks = {str(track["track_id"]): track for track in manifest.get("tracks", [])}
    aligned_tracks = alignment.get("tracks", {})

    if len(catalog_tracks) != 5:
        fail(f"catalog expected exactly 5 bundled tracks, found {len(catalog_tracks)}")
    if set(catalog_tracks) != set(manifest_tracks):
        fail("catalog track ids and manifest track ids differ")
    if set(catalog_tracks) != set(aligned_tracks):
        fail("alignment map does not contain exactly the five catalog track ids")

    for track_id, track in catalog_tracks.items():
        entry = aligned_tracks[track_id]
        manifest_entry = manifest_tracks[track_id]
        offset = float(entry.get("audio_offset_ms", float("nan")))
        confidence = float(entry.get("confidence", float("nan")))
        match_rate = float(entry.get("match_rate", float("nan")))
        p95 = float(entry.get("p95_residual_ms", float("nan")))
        matched = int(entry.get("matched_events", 0))
        chart_events = int(entry.get("chart_event_count", 0))
        onset_count = int(entry.get("audio_onset_count", 0))

        if not all(math.isfinite(value) for value in (offset, confidence, match_rate, p95)):
            fail(f"{track_id}: non-finite offset/confidence/residual")
        if not -120.0 <= offset <= 120.0:
            fail(f"{track_id}: offset outside +/-120 ms: {offset}")
        if not 0.12 <= confidence <= 1.0:
            fail(f"{track_id}: confidence too weak: {confidence}")
        if not 0.18 <= match_rate <= 1.0:
            fail(f"{track_id}: match rate too weak: {match_rate}")
        if not 0.0 <= p95 <= 55.0:
            fail(f"{track_id}: matched-event p95 residual too high: {p95}")
        if matched < 8 or chart_events <= 0 or onset_count < 8 or matched > chart_events:
            fail(f"{track_id}: invalid matched/chart/onset counts")
        if abs(matched / chart_events - match_rate) > 0.002:
            fail(f"{track_id}: matched count and match rate disagree")
        expected_confidence = match_rate * math.exp(-p95 / 65.0)
        if abs(expected_confidence - confidence) > 0.002:
            fail(f"{track_id}: confidence does not match matched-event residuals")

        audio_path = ROOT / str(track["audio_path"]).removeprefix("res://")
        expected_hash = str(manifest_entry["sha256"]).lower()
        map_hash = str(entry.get("audio_sha256", "")).lower()
        actual_hash = hashlib.sha256(audio_path.read_bytes()).hexdigest()
        if actual_hash != expected_hash or map_hash != actual_hash:
            fail(f"{track_id}: alignment hash does not match bundled MP3")

        print(
            f"[PASS] {track_id}: offset={offset:+.0f} ms, confidence={confidence:.0%}, "
            f"match={match_rate:.0%}, matched={matched}/{chart_events}, audio onsets={onset_count}"
        )

    print(f"[PASS] all {len(aligned_tracks)} bundled songs have verified audio alignment data")


if __name__ == "__main__":
    main()
