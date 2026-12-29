#!/usr/bin/env python3
"""Validate case-sensitive .NET identity and recoverable Godot startup."""
from pathlib import Path
import json, re
ROOT=Path(__file__).resolve().parents[1]
project=(ROOT/"project.godot").read_text(encoding="utf-8")
csproj=(ROOT/"BeatForge.csproj").read_text(encoding="utf-8")
scene=(ROOT/"Scenes/Main.tscn").read_text(encoding="utf-8")
boot=(ROOT/"Scripts/StartupGuard.gd").read_text(encoding="utf-8")
game=(ROOT/"Scripts/GameRoot.cs").read_text(encoding="utf-8")
catalog=json.loads((ROOT/"Assets/Catalog.json").read_text(encoding="utf-8"))
a=re.search(r'(?m)^project/assembly_name="([^"]+)"$',project)
b=re.search(r'<AssemblyName>([^<]+)</AssemblyName>',csproj)
if not a or not b or a.group(1)!=b.group(1): raise SystemExit("[FAIL] project.godot and csproj assembly names differ")
assembly=a.group(1)
sln=ROOT/f"{assembly}.sln"
if not sln.is_file() or "BeatForge.csproj" not in sln.read_text(encoding="utf-8"): raise SystemExit(f"[FAIL] missing/invalid root solution: {sln.name}")
if "res://Scripts/StartupGuard.gd" not in scene: raise SystemExit("[FAIL] Main.tscn is missing StartupGuard.gd")
if "res://Scripts/GameRoot.cs" not in boot or "script_resource.new()" not in boot: raise SystemExit("[FAIL] startup guard does not instantiate GameRoot")
if not re.search(r'public\s+partial\s+class\s+GameRoot\s*:\s*Control',game): raise SystemExit("[FAIL] GameRoot class not found")
if len(catalog.get("tracks",[]))!=5: raise SystemExit("[FAIL] expected five bundled tracks")
for track in catalog["tracks"]:
    for key in ("audio_path","chart_path","cover_art"):
        p=track[key].removeprefix("res://")
        if not (ROOT/p).is_file(): raise SystemExit(f"[FAIL] missing {key} for {track['track_id']}: {p}")
print(f"[PASS] assembly identity, {assembly}.sln, csproj and GameRoot match")
print("[PASS] main scene uses recoverable GDScript startup guard")
print("[PASS] five tracks resolve to bundled audio, charts and covers")
