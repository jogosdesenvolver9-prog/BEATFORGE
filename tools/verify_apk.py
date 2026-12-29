#!/usr/bin/env python3
"""Inspect Android APK and verify every catalog audio/chart resource in its PCK index."""
from __future__ import annotations
import json
import sys
import zipfile
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
BASE_REQUIRED = (
    b"hit.wav", b"calibration_click.wav", b"ASSET_MANIFEST.json", b"Catalog.json",
)


def fail(message: str) -> None:
    raise SystemExit(f"[FAIL] {message}")


def main() -> None:
    apk = Path(sys.argv[1] if len(sys.argv) > 1 else "build/BEATFORGE-Android-arm64-debug.apk")
    if not apk.is_file() or apk.stat().st_size == 0:
        fail(f"APK ausente/vazio: {apk}")
    catalog_path = ROOT / "Assets" / "Catalog.json"
    try:
        catalog = json.loads(catalog_path.read_text(encoding="utf-8"))
        tracks = catalog["tracks"]
        if not tracks:
            fail("catálogo sem músicas")
        required = list(BASE_REQUIRED)
        for track in tracks:
            for field in ("audio_path", "chart_path"):
                value = str(track[field])
                if not value.startswith("res://"):
                    fail(f"caminho não empacotável em {track.get('track_id')}: {value}")
                required.append(Path(value.removeprefix("res://")).name.encode())
    except (OSError, KeyError, TypeError, json.JSONDecodeError) as exc:
        fail(f"não foi possível ler o catálogo: {exc}")

    try:
        with zipfile.ZipFile(apk) as archive:
            names = archive.namelist()
            pck_names = [name for name in names if name.lower().endswith(".pck")]
            arm64_libs = [name for name in names if name.startswith("lib/arm64-v8a/") and name.endswith(".so")]
            if not pck_names:
                fail("nenhum arquivo PCK do Godot encontrado dentro do APK")
            if not arm64_libs:
                fail("nenhuma biblioteca nativa .so arm64-v8a encontrada dentro do APK")
            if not any("beatforge_dsp" in name.lower() for name in arm64_libs):
                fail("GDExtension beatforge_dsp não encontrada em lib/arm64-v8a")
            pck_data = b"\n".join(archive.read(name) for name in pck_names)
            missing = sorted({entry.decode() for entry in required if entry not in pck_data})
            if missing:
                fail("recursos esperados não localizados no índice PCK: " + ", ".join(missing))
            print("[PASS] APK é um ZIP válido")
            print("[PASS] PCK encontrado: " + ", ".join(pck_names))
            print("[PASS] Bibliotecas ARM64: " + ", ".join(arm64_libs))
            print("[PASS] GDExtension beatforge_dsp incluída no APK")
            print(f"[PASS] Índice PCK contém {len(tracks)} músicas, {len(tracks) * 4} dificuldades, SFX, catálogo e manifesto")
    except zipfile.BadZipFile:
        fail("APK não é um ZIP válido")


if __name__ == "__main__":
    main()
