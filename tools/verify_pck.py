#!/usr/bin/env python3
"""Basic structural validation for a Godot PCK sidecar."""
from __future__ import annotations
import sys
from pathlib import Path

path = Path(sys.argv[1] if len(sys.argv) > 1 else "build/BEATFORGE-content.pck")
if not path.is_file() or path.stat().st_size < 64:
    raise SystemExit(f"[FAIL] PCK ausente ou pequeno demais: {path}")
with path.open("rb") as stream:
    magic = stream.read(4)
if magic != b"GDPC":
    raise SystemExit(f"[FAIL] assinatura PCK inválida: {magic!r}")
print(f"[PASS] Godot PCK válido: {path.name} ({path.stat().st_size:,} bytes)")
print("[PASS] assinatura GDPC reconhecida")
