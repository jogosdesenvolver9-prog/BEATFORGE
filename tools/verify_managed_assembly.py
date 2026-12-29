#!/usr/bin/env python3
"""Verify the managed Debug assembly before Godot startup."""
from pathlib import Path
import sys
path=Path(sys.argv[1]) if len(sys.argv)>1 else Path(".godot/mono/temp/bin/Debug/BeatForge.dll")
if not path.is_file(): raise SystemExit(f"[FAIL] missing managed Debug assembly: {path}")
data=path.read_bytes()
if len(data)<4096 or data[:2]!=b"MZ" or b"BSJB" not in data: raise SystemExit(f"[FAIL] invalid managed PE/CLI assembly: {path}")
if b"GameRoot" not in data or b"BeatForge" not in data: raise SystemExit("[FAIL] BeatForge.GameRoot type identifiers not found")
print(f"[PASS] managed Debug assembly: {path} ({len(data):,} bytes)")
