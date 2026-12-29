#!/usr/bin/env python3
"""Structural and playability checks for every bundled BEATFORGE difficulty."""
from __future__ import annotations
import json
from collections import Counter
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
CHART_DIR = ROOT / "Assets" / "Charts"
ALLOWED_TYPES = {"tap", "hold", "flick", "slide"}
DIFFICULTIES = ("Easy", "Normal", "Hard", "Forge")
GOOD_WINDOW_MS = 130


def fail(message: str) -> None:
    raise SystemExit(f"[FAIL] {message}")


def main() -> None:
    charts = sorted(CHART_DIR.glob("*.bfchart"))
    if not charts:
        fail("nenhum arquivo .bfchart encontrado")
    warnings: list[str] = []
    for path in charts:
        try:
            chart = json.loads(path.read_text(encoding="utf-8"))
        except Exception as exc:
            fail(f"JSON inválido em {path.name}: {exc}")
        if chart.get("format") != "beatforge.bfchart" or chart.get("format_version") != 1:
            fail(f"formato/versão inválidos em {path.name}")
        track = chart.get("track", {})
        duration = int(track.get("duration_ms", 0))
        if duration <= 0:
            fail(f"duration_ms inválido em {path.name}")
        difficulties = chart.get("difficulties", {})
        if not all(name in difficulties for name in DIFFICULTIES):
            fail(f"faltam dificuldades em {path.name}; esperadas: {', '.join(DIFFICULTIES)}")

        summaries = {}
        for difficulty_name in DIFFICULTIES:
            difficulty = difficulties[difficulty_name]
            notes = difficulty.get("notes")
            if not isinstance(notes, list) or not notes:
                fail(f"{path.name} [{difficulty_name}]: chart vazio ou notes inválido")
            lane_counts = Counter()
            type_counts = Counter()
            previous_time = -1
            last_time_by_lane: dict[int, int] = {}
            last_hold_end_by_lane: dict[int, int] = {}
            min_gap = None
            for index, note in enumerate(notes):
                try:
                    time_ms = int(note["time_ms"])
                    lane = int(note["lane"])
                    note_type = str(note["type"]).lower()
                    end_ms = int(note.get("end_ms", time_ms))
                except Exception as exc:
                    fail(f"{path.name} [{difficulty_name}] nota {index}: campos inválidos ({exc})")
                if lane not in range(4):
                    fail(f"{path.name} [{difficulty_name}] nota {index}: lane fora de 0-3")
                if note_type not in ALLOWED_TYPES:
                    fail(f"{path.name} [{difficulty_name}] nota {index}: tipo desconhecido {note_type}")
                if time_ms < 0 or time_ms > duration:
                    fail(f"{path.name} [{difficulty_name}] nota {index}: timestamp fora do áudio")
                if end_ms < time_ms or (note_type == "hold" and end_ms <= time_ms):
                    fail(f"{path.name} [{difficulty_name}] nota {index}: hold/end_ms inválido")
                if end_ms > duration:
                    fail(f"{path.name} [{difficulty_name}] nota {index}: end_ms ultrapassa a faixa")
                if time_ms < previous_time:
                    fail(f"{path.name} [{difficulty_name}]: notas não estão em ordem temporal")
                active_hold_end = last_hold_end_by_lane.get(lane, -1)
                if time_ms < active_hold_end:
                    fail(f"{path.name} [{difficulty_name}]: nota {index} invade hold ativo na lane {lane}")
                if note_type == "hold":
                    last_hold_end_by_lane[lane] = end_ms
                if lane in last_time_by_lane:
                    gap = time_ms - last_time_by_lane[lane]
                    min_gap = gap if min_gap is None else min(min_gap, gap)
                    if gap == 0:
                        fail(f"{path.name} [{difficulty_name}]: duas notas simultâneas na mesma lane {lane}")
                last_time_by_lane[lane] = time_ms
                lane_counts[lane] += 1
                type_counts[note_type] += 1
                previous_time = time_ms

            last_judgable_end = max(int(note.get("end_ms", note["time_ms"])) if str(note["type"]).lower() == "hold" else int(note["time_ms"]) for note in notes)
            margin = duration - last_judgable_end
            if margin < GOOD_WINDOW_MS:
                fail(f"{path.name} [{difficulty_name}]: margem final {margin} ms é menor que GOOD ({GOOD_WINDOW_MS} ms)")
            max_share = max(lane_counts.values()) / len(notes)
            min_share = min(lane_counts.get(lane, 0) for lane in range(4)) / len(notes)
            if max_share > 0.60 or min_share < 0.02:
                warnings.append(f"{path.name} [{difficulty_name}]: distribuição de pistas assimétrica ({dict(lane_counts)})")
            summaries[difficulty_name] = (len(notes), type_counts, dict(lane_counts), margin, min_gap)

        hard = difficulties["Hard"]["notes"]
        forge = difficulties["Forge"]["notes"]
        if hard == forge:
            fail(f"{path.name}: Hard e Forge são idênticos")
        has_variety = any(len(summary[1]) > 1 for summary in summaries.values())
        if not has_variety:
            warnings.append(f"{path.name}: todas as notas são tap; variedade musical ainda não foi criada/validada")
        for diff, (count, types, lanes, margin, min_gap) in summaries.items():
            print(f"[PASS] {path.name} [{diff}] {count} notas | tipos={dict(types)} | lanes={lanes} | margem={margin} ms | menor gap same-lane={min_gap}")

    for warning in warnings:
        print(f"[WARN] {warning}")
    print(f"[PASS] {len(charts)} charts de faixa e {len(charts) * 4} dificuldades passaram na validação estrutural.")


if __name__ == "__main__":
    main()
