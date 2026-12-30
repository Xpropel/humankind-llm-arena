#pragma once

#include "audit_extras.hpp"
#include "json_mini.hpp"

#include <cstdint>
#include <map>
#include <set>
#include <vector>

namespace native_arena {

struct LlmTerminalStats {
    std::size_t row_count = 0;
    std::set<std::int64_t> all_turns;
    std::map<std::int64_t, std::size_t> calls_per_turn;
    bool has_call_sequence = false;
    std::size_t call_seq_missing = 0;
    std::size_t call_seq_invalid = 0;
    std::size_t call_seq_duplicates = 0;
    bool call_seq_not_contiguous = false;
};

struct TurnMetricsTerminalStats {
    bool present = false;
    bool has_llm_call_count = false;
    bool has_auto_finalized = false;
    bool duplicate_turn = false;
    bool auto_finalized_violation = false;
    std::vector<std::int64_t> opening_frame_missing_turns;
    std::map<std::int64_t, std::int64_t> declared_llm_calls_by_turn;
    std::set<std::int64_t> all_row_turns;
    std::size_t llm_call_count_invalid = 0;
    std::size_t auto_finalized_invalid = 0;
};

// Collects strict cross-archive fields from llm_calls.jsonl (CallSequence, all turns, per-turn counts).
void inspect_llm_terminal_fields(const std::vector<JsonValue>& llm_rows, LlmTerminalStats& out);

// Collects strict cross-archive fields from turn_metrics.jsonl (duplicate turns, OpeningFrame, LlmCallCount, auto-finalize).
void inspect_turn_metrics_terminal_fields(const std::vector<JsonValue>& tm_rows, TurnMetricsTerminalStats& out);

// Enforces SR-10/SR-15 R05 cross-archive consistency and optional-when-present terminal schema gates.
// Keeps compatibility with legacy fixtures that omit terminal-only fields while rejecting any invalid or contradictory value.
void audit_strict_terminal_and_consistency(const std::set<int>& required_seats,
                                           const std::set<std::int64_t>& tm_turns,
                                           const std::set<std::int64_t>& global_succeeded_turns,
                                           const LlmTerminalStats& llm_term,
                                           const TurnMetricsTerminalStats& tm_term,
                                           const ActionAuditSummary& actions,
                                           const ScoreboardSummary& board,
                                           const ManifestSummary& manifest,
                                           const std::map<int, std::int64_t>& elim_from_turn,
                                           std::vector<AuditExtraFailure>& out_failures);

}  // namespace native_arena
