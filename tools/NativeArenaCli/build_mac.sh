#!/usr/bin/env bash
set -euo pipefail

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
OUT_DIR="${SCRIPT_DIR}/bin"
RUN_SELF_TEST=0

for arg in "$@"; do
  case "${arg}" in
    --self-test) RUN_SELF_TEST=1 ;;
    --out-dir=*) OUT_DIR="${arg#--out-dir=}" ;;
    *)
      echo "Unknown option: ${arg}" >&2
      exit 2
      ;;
  esac
done

mkdir -p "${OUT_DIR}"
OUT_BIN="${OUT_DIR}/native_arena_cli"

clang++ -std=c++17 -O2 -Wall -Wextra -Werror \
  "${SCRIPT_DIR}/native_arena_cli.cpp" \
  "${SCRIPT_DIR}/sha256.cpp" \
  "${SCRIPT_DIR}/gzip_inflate.cpp" \
  "${SCRIPT_DIR}/json_mini.cpp" \
  "${SCRIPT_DIR}/secret_scan.cpp" \
  "${SCRIPT_DIR}/run_utf8_env.cpp" \
  "${SCRIPT_DIR}/cmd_run_utf8.cpp" \
  "${SCRIPT_DIR}/cmd_verify_parity.cpp" \
  "${SCRIPT_DIR}/audit_eliminations.cpp" \
  "${SCRIPT_DIR}/audit_readiness.cpp" \
  "${SCRIPT_DIR}/audit_extras.cpp" \
  "${SCRIPT_DIR}/audit_deferred_views.cpp" \
  "${SCRIPT_DIR}/audit_deferred_settlement.cpp" \
  "${SCRIPT_DIR}/audit_in_transit.cpp" \
  "${SCRIPT_DIR}/audit_terminal.cpp" \
  "${SCRIPT_DIR}/audit_terminal_crosscheck.cpp" \
  "${SCRIPT_DIR}/audit_consistency.cpp" \
  "${SCRIPT_DIR}/audit_scoreboard_manifest.cpp" \
  "${SCRIPT_DIR}/audit_request_proof.cpp" \
  "${SCRIPT_DIR}/audit_codex.cpp" \
  "${SCRIPT_DIR}/audit_strict_evidence.cpp" \
  "${SCRIPT_DIR}/audit_run_helpers.cpp" \
  "${SCRIPT_DIR}/cmd_audit_run.cpp" \
  "${SCRIPT_DIR}/cmd_summarize_run.cpp" \
  "${SCRIPT_DIR}/cmd_agy_local.cpp" \
  "${SCRIPT_DIR}/cmd_agy_local_spawn.cpp" \
  "${SCRIPT_DIR}/cmd_self_test_crosscheck.cpp" \
  "${SCRIPT_DIR}/cmd_self_test_gzip.cpp" \
  "${SCRIPT_DIR}/cmd_self_test.cpp" \
  -o "${OUT_BIN}"

echo "Built ${OUT_BIN}"

if [[ "${RUN_SELF_TEST}" -eq 1 ]]; then
  "${OUT_BIN}" self-test
fi
