#!/usr/bin/env python3
"""Verify the real Godot Android APK layout (loose assets in assets/, not a PCK)."""
from __future__ import annotations

import json
import re
import sys
import zipfile
from pathlib import Path, PurePosixPath

ROOT = Path(__file__).resolve().parents[1]
APK_ASSETS = "assets/"
EXPECTED_DIFFICULTIES = ("Easy", "Normal", "Hard", "Forge")
EXPECTED_TRACKS = (
    "track_001.mp3",
    "track_002.mp3",
    "imported_001.mp3",
    "imported_002.mp3",
    "imported_003.mp3",
)
EXPECTED_SFX = (
    "Assets/Sfx/hit.wav",
    "Assets/Sfx/calibration_click.wav",
)


def fail(message: str) -> None:
    raise SystemExit(f"[FAIL] {message}")


def resource_relative(value: str, track_id: str, field: str) -> str:
    if not value.startswith("res://"):
        fail(f"{field} não usa caminho res:// em {track_id}: {value}")
    path = value.removeprefix("res://").replace("\\", "/")
    normalized = str(PurePosixPath(path))
    if normalized.startswith("../") or normalized == "..":
        fail(f"caminho inseguro em {track_id}: {value}")
    return normalized


def imported_payload_path(archive: zipfile.ZipFile, import_file: str) -> str:
    try:
        content = archive.read(import_file).decode("utf-8", errors="replace")
    except KeyError:
        fail(f"metadado de importação ausente: {import_file}")
    match = re.search(r'^path="res://([^"]+)"', content, flags=re.MULTILINE)
    if not match:
        fail(f"metadado sem caminho de saída reconhecível: {import_file}")
    return APK_ASSETS + match.group(1)


def require_entry(names: set[str], path: str, label: str) -> None:
    if path not in names:
        fail(f"{label} ausente do APK: {path}")


def verify_imported_audio(archive: zipfile.ZipFile, names: set[str], resource_path: str) -> None:
    import_file = APK_ASSETS + resource_path + ".import"
    payload_file = imported_payload_path(archive, import_file)
    require_entry(names, import_file, "metadado de áudio")
    require_entry(names, payload_file, "áudio importado")
    if archive.getinfo(payload_file).file_size <= 128:
        fail(f"áudio importado vazio ou truncado: {payload_file}")


def main() -> None:
    apk = Path(sys.argv[1] if len(sys.argv) > 1 else "build/BEATFORGE-10.0-Android-arm64-debug.apk")
    if not apk.is_file() or apk.stat().st_size == 0:
        fail(f"APK ausente/vazio: {apk}")

    try:
        catalog = json.loads((ROOT / "Assets" / "Catalog.json").read_text(encoding="utf-8"))
        manifest = json.loads((ROOT / "ASSET_MANIFEST.json").read_text(encoding="utf-8"))
        tracks = catalog["tracks"]
        manifest_tracks = manifest["tracks"]
        if not tracks:
            fail("catálogo sem músicas")
        if len(manifest_tracks) != len(tracks):
            fail("quantidade de faixas diverge entre catálogo e manifesto")
    except (OSError, KeyError, TypeError, json.JSONDecodeError) as exc:
        fail(f"não foi possível ler catálogo/manifesto: {exc}")

    try:
        with zipfile.ZipFile(apk) as archive:
            names = set(archive.namelist())

            # Godot's native Android export stores project files directly under assets/.
            # It does not have to contain a standalone .pck file.
            managed_assembly = "assets/.godot/mono/publish/arm64/BeatForge.dll"
            require_entry(names, managed_assembly, "assembly C# BeatForge.dll")
            managed_bytes = archive.read(managed_assembly)
            if len(managed_bytes) < 4096 or managed_bytes[:2] != b"MZ" or b"BSJB" not in managed_bytes:
                fail("BeatForge.dll ausente, truncado ou sem assinatura PE/CLI válida")
            for runtime_file in (
                "assets/.godot/mono/publish/arm64/BeatForge.deps.json",
                "assets/.godot/mono/publish/arm64/BeatForge.runtimeconfig.json",
            ):
                require_entry(names, runtime_file, "metadado de runtime .NET")

            for path, label in (
                ("assets/project.binary", "configuração binária do projeto"),
                ("assets/ASSET_MANIFEST.json", "manifesto"),
                ("assets/Assets/Catalog.json", "catálogo"),
                ("assets/Scenes/Main.tscn.remap", "cena principal"),
                ("assets/Native/beatforge_dsp.gdextension", "descritor GDExtension"),
                ("assets/Assets/AudioAlignment.json", "alinhamento por faixa"),
            ):
                require_entry(names, path, label)

            managed_assembly = "assets/.godot/mono/publish/arm64/BeatForge.dll"
            require_entry(names, managed_assembly, "assembly C# do jogo")
            managed_bytes = archive.read(managed_assembly)
            if len(managed_bytes) < 4096 or not managed_bytes.startswith(b"MZ") or b"BSJB" not in managed_bytes:
                fail("BeatForge.dll está vazio, truncado ou não parece uma assembly .NET PE/CLI")

            arm64_libs = sorted(
                name for name in names
                if name.startswith("lib/arm64-v8a/") and name.endswith(".so")
            )
            if "lib/arm64-v8a/libgodot_android.so" not in names:
                fail("runtime Godot ARM64 não encontrado")
            native_libs = [name for name in arm64_libs if "beatforge_dsp" in name.lower()]
            if not native_libs:
                fail("GDExtension beatforge_dsp não encontrada em lib/arm64-v8a")

            for track in tracks:
                track_id = str(track.get("track_id", "<sem id>"))
                audio = resource_relative(str(track["audio_path"]), track_id, "audio_path")
                chart = resource_relative(str(track["chart_path"]), track_id, "chart_path")
                chart_entry = APK_ASSETS + chart
                require_entry(names, chart_entry, f"chart de {track_id}")
                verify_imported_audio(archive, names, audio)

                try:
                    chart_data = json.loads(archive.read(chart_entry).decode("utf-8"))
                except (KeyError, UnicodeDecodeError, json.JSONDecodeError) as exc:
                    fail(f"chart inválido no APK ({track_id}): {exc}")
                if chart_data.get("format") != "beatforge.bfchart":
                    fail(f"formato de chart inesperado: {chart_entry}")
                difficulties = chart_data.get("difficulties", {})
                for difficulty in EXPECTED_DIFFICULTIES:
                    notes = difficulties.get(difficulty, {}).get("notes", [])
                    if not notes:
                        fail(f"chart sem dificuldade/notas {difficulty}: {chart_entry}")

            for source_track in EXPECTED_TRACKS:
                rel = f"Assets/Audio/{source_track}"
                verify_imported_audio(archive, names, rel)

            for sfx in EXPECTED_SFX:
                verify_imported_audio(archive, names, sfx)

            if "assets/tests/" in names or any(n.startswith("assets/tests/") for n in names):
                fail("arquivos/pastas de teste foram incluídos no APK")
            if any(n.startswith("assets/tools/") for n in names):
                fail("ferramentas de desenvolvimento foram incluídas no APK")

            print("[PASS] APK Android ARM64 é um ZIP válido")
            print("[PASS] Layout Android do Godot: project.binary e recursos em assets/")
            print(f"[PASS] {len(tracks)} músicas, {len(tracks) * len(EXPECTED_DIFFICULTIES)} dificuldades e charts .bfchart incluídos")
            print(f"[PASS] {len(EXPECTED_TRACKS)} MP3s e {len(EXPECTED_SFX)} SFXs importados e referenciados")
            print("[PASS] Manifesto, catálogo, cena principal e descritor GDExtension incluídos")
            print("[PASS] Assembly .NET BeatForge.dll presente e com assinatura PE/CLI")
            print("[PASS] Runtime Godot e GDExtension ARM64 encontrados")
            print("[PASS] Arquivos de teste e ferramentas de desenvolvimento excluídos")
            print("Bibliotecas ARM64: " + ", ".join(arm64_libs))
    except zipfile.BadZipFile:
        fail("APK não é um ZIP válido")


if __name__ == "__main__":
    main()
