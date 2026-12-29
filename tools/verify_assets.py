#!/usr/bin/env python3
"""Verify BeatForge source assets, manifest, catalog and chart references.

Run from the project root: python3 tools/verify_assets.py
Requires ffprobe (FFmpeg) for independent MP3 duration checks.
"""
from __future__ import annotations
import hashlib
import json
import shutil
import subprocess
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
MANIFEST = ROOT / "ASSET_MANIFEST.json"
CATALOG = ROOT / "Assets" / "Catalog.json"
EXPECTED_SFX = {
    "Assets/Sfx/calibration_click.wav": (4894, "b9f46d52d81b621b40eb8f233366a99496939929d87f3537f9cad9a515ff90a2"),
    "Assets/Sfx/hit.wav": (3130, "d2e8643bb9532231bbf22d4c1bdbee70f09e462dad33fe78d9d8daa54f706a81"),
}


def fail(message: str) -> None:
    raise SystemExit(f"[FAIL] {message}")


def sha256(path: Path) -> str:
    digest = hashlib.sha256()
    with path.open("rb") as stream:
        for chunk in iter(lambda: stream.read(1024 * 1024), b""):
            digest.update(chunk)
    return digest.hexdigest()


def read_json(path: Path):
    try:
        return json.loads(path.read_text(encoding="utf-8"))
    except Exception as exc:
        fail(f"JSON inválido em {path.relative_to(ROOT)}: {exc}")


def probe_duration(path: Path) -> float:
    ffprobe = shutil.which("ffprobe")
    if not ffprobe:
        fail("ffprobe não encontrado; instale FFmpeg para validar a duração real dos MP3s.")
    result = subprocess.run(
        [ffprobe, "-v", "error", "-select_streams", "a:0", "-show_entries", "format=duration", "-of", "default=noprint_wrappers=1:nokey=1", str(path)],
        check=True, capture_output=True, text=True,
    )
    try:
        return float(result.stdout.strip())
    except ValueError:
        fail(f"ffprobe não retornou duração válida para {path.name}")


def main() -> None:
    manifest = read_json(MANIFEST)
    catalog = read_json(CATALOG)
    if manifest.get("asset_manifest_version") != 1:
        fail("asset_manifest_version incompatível; esperado 1")
    if not isinstance(manifest.get("tracks"), list) or not manifest["tracks"]:
        fail("manifest sem lista tracks")
    catalog_tracks = catalog.get("tracks")
    if not isinstance(catalog_tracks, list) or not catalog_tracks:
        fail("catálogo sem lista tracks")
    catalog_by_id = {item.get("track_id"): item for item in catalog_tracks}
    if len(catalog_by_id) != len(catalog_tracks):
        fail("track_id duplicado em Assets/Catalog.json")

    seen = set()
    for entry in manifest["tracks"]:
        track_id = entry.get("track_id")
        if not track_id or track_id in seen:
            fail(f"track_id vazio ou duplicado no manifesto: {track_id}")
        seen.add(track_id)
        relative = entry.get("asset", "")
        if not relative or relative.startswith("/") or ".." in Path(relative).parts:
            fail(f"caminho inseguro no manifesto: {relative}")
        path = ROOT / relative
        if not path.is_file():
            fail(f"arquivo de áudio ausente: {relative}")
        actual_size = path.stat().st_size
        actual_hash = sha256(path)
        if actual_size != int(entry.get("bytes", -1)):
            fail(f"tamanho divergente em {relative}: {actual_size} != {entry.get('bytes')}")
        if actual_hash.lower() != str(entry.get("sha256", "")).lower():
            fail(f"SHA-256 divergente em {relative}: {actual_hash}")
        expected_resource = "res://" + relative.replace("\\", "/")
        if entry.get("resource_path") != expected_resource:
            fail(f"resource_path divergente no manifesto para {track_id}")
        meta = catalog_by_id.get(track_id)
        if meta is None:
            fail(f"{track_id} existe no manifesto, mas não no catálogo")
        if meta.get("audio_path") != expected_resource:
            fail(f"audio_path do catálogo não aponta para {expected_resource}")
        duration = probe_duration(path)
        if abs(duration - float(entry.get("duration_seconds", -999))) > 0.025:
            fail(f"duração medida ({duration:.6f}s) diverge do manifesto para {track_id}")
        measured_ms = round(duration * 1000)
        if abs(measured_ms - int(entry.get("duration_ms", -999))) > 1:
            fail(f"duration_ms divergente no manifesto para {track_id}")
        if abs(int(meta.get("duration_ms", -999)) - measured_ms) > 2:
            fail(f"duration_ms do catálogo diverge do MP3 para {track_id}")
        chart_path = meta.get("chart_path", "")
        if not chart_path.startswith("res://"):
            fail(f"chart_path não é res:// para {track_id}")
        chart_file = ROOT / chart_path.removeprefix("res://")
        chart = read_json(chart_file)
        track = chart.get("track", {})
        if track.get("track_id") != track_id:
            fail(f"track_id do chart diverge do catálogo para {track_id}")
        if track.get("audio_path") != expected_resource:
            fail(f"audio_path dentro do chart diverge para {track_id}")
        if abs(int(track.get("duration_ms", -999)) - measured_ms) > 2:
            fail(f"duration_ms do chart diverge do MP3 para {track_id}")
        if not 0 <= int(meta.get("preview_start_ms", -1)) < measured_ms:
            fail(f"preview_start_ms inválido para {track_id}")
        print(f"[PASS] {track_id}: {relative} | {actual_size} bytes | {actual_hash} | {duration:.6f}s")

    if set(catalog_by_id) != seen:
        fail("catálogo e manifesto não contêm exatamente os mesmos track_id")

    for relative, (expected_size, expected_hash) in EXPECTED_SFX.items():
        path = ROOT / relative
        if not path.is_file():
            fail(f"SFX ausente: {relative}")
        actual_hash = sha256(path)
        if path.stat().st_size != expected_size or actual_hash != expected_hash:
            fail(f"SFX alterado ou corrompido: {relative}")
        manifest_sfx = {item.get("asset"): item for item in manifest.get("sound_effects", [])}
        item = manifest_sfx.get(relative)
        if item is None or item.get("sha256") != expected_hash or item.get("bytes") != expected_size:
            fail(f"manifesto de SFX não corresponde a {relative}")
        print(f"[PASS] {relative}: {expected_size} bytes | {actual_hash}")

    print("[PASS] Manifesto, catálogo, charts, MP3s e SFX consistentes.")


if __name__ == "__main__":
    main()
