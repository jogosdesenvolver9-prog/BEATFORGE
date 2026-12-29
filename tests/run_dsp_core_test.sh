#!/usr/bin/env bash
set -euo pipefail
ROOT="$(cd "$(dirname "$0")/.." && pwd)"
clang++ -std=c++17 -O2 -I"$ROOT/Native/include" "$ROOT/Native/src/dsp_core.cpp" "$ROOT/tests/dsp_core_test.cpp" -o /tmp/beatforge_dsp_core_test
/tmp/beatforge_dsp_core_test
rm -f /tmp/beatforge_dsp_core_test
