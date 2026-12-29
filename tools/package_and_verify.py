#!/usr/bin/env python3
"""Create a clean, self-verifying BEATFORGE source ZIP with the project at archive root."""
from __future__ import annotations
import argparse
import hashlib
import json
import subprocess
import sys
import zipfile
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
EXCLUDE_DIRS = {".git", ".godot", ".mono", ".vs", "bin", "obj", "build", "__pycache__", "godot-cpp"}
EXCLUDE_SUFFIXES = {".pyc", ".tmp", ".bak"}


def sha256(data: bytes) -> str:
    return hashlib.sha256(data).hexdigest()


def main() -> None:
    parser = argparse.ArgumentParser()
    parser.add_argument("output", nargs="?", default="../BEATFORGE_REFINED_SOURCE.zip")
    args = parser.parse_args()
    output = Path(args.output).expanduser().resolve()

    for tool in ("verify_assets.py", "validate_charts.py", "verify_audio_alignment.py"):
        subprocess.run([sys.executable, str(ROOT / "tools" / tool)], cwd=ROOT, check=True)
    subprocess.run(["bash", str(ROOT / "tests" / "run_dsp_core_test.sh")], cwd=ROOT, check=True)
    for script in sorted((ROOT / "tools").glob("*.py")):
        compile(script.read_text(encoding="utf-8"), str(script), "exec")

    manifest = json.loads((ROOT / "ASSET_MANIFEST.json").read_text(encoding="utf-8"))
    expected_audio = {entry["asset"]: entry["sha256"] for entry in manifest["tracks"]}
    output.parent.mkdir(parents=True, exist_ok=True)
    files: list[Path] = []
    for path in ROOT.rglob("*"):
        if not path.is_file():
            continue
        relative = path.relative_to(ROOT)
        if any(part in EXCLUDE_DIRS for part in relative.parts):
            continue
        if path.suffix in EXCLUDE_SUFFIXES:
            continue
        files.append(path)

    with zipfile.ZipFile(output, "w", compression=zipfile.ZIP_DEFLATED, compresslevel=6) as archive:
        for path in sorted(files):
            archive.write(path, path.relative_to(ROOT).as_posix())

    with zipfile.ZipFile(output, "r") as archive:
        bad = archive.testzip()
        if bad is not None:
            raise SystemExit(f"[FAIL] ZIP corrompido no membro {bad}")
        names = set(archive.namelist())
        required = {
            "project.godot", "BeatForge.csproj", "ASSET_MANIFEST.json", "Assets/AudioAlignment.json",
            ".github/workflows/build-android.yml", "Assets/Catalog.json",
        }
        missing = required - names
        if missing:
            raise SystemExit("[FAIL] arquivos essenciais ausentes: " + ", ".join(sorted(missing)))
        for relative, expected_hash in expected_audio.items():
            actual = sha256(archive.read(relative))
            if actual != expected_hash:
                raise SystemExit(f"[FAIL] hash de áudio divergente dentro do ZIP: {relative}")
        backups = {
            "Assets/Charts/legacy_backup/track_001.bfchart",
            "Assets/Charts/legacy_backup/track_002.bfchart",
        }
        if not backups.issubset(names):
            raise SystemExit("[FAIL] backup dos charts originais ausente no ZIP")

    digest = sha256(output.read_bytes())
    print(f"[PASS] ZIP: {output}")
    print(f"[PASS] Arquivos empacotados: {len(files)}")
    print(f"[PASS] Tamanho: {output.stat().st_size} bytes")
    print(f"[PASS] SHA-256: {digest}")
    print("[PASS] Estrutura na raiz, backups e hashes dos MP3 verificados.")


if __name__ == "__main__":
    main()
