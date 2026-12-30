#include "audit_terminal.hpp"

#include "audit_eliminations.hpp"

#include <string>

namespace native_arena {

void inspect_llm_terminal_fields(const std::vector<JsonValue>& llm_rows, LlmTerminalStats& out) {
    out = LlmTerminalStats{};
    out.row_count = llm_rows.size();
    std::set<std::int64_t> seen_seq;
    for (const auto& row : llm_rows) {
        if (!row.is_object()) continue;
        const JsonValue* turn_node = row.find("Turn");
        if (turn_node != nullptr && turn_node->is_int() && turn_node->int_val >= 0) {
            out.all_turns.insert(turn_node->int_val);
            ++out.calls_per_turn[turn_node->int_val];
        }
        const JsonValue* seq_node = row.find("CallSequence");
        if (seq_node != nullptr) {
            out.has_call_sequence = true;
            if (!seq_node->is_int() || seq_node->int_val < 1) {
                ++out.call_seq_invalid;
            } else if (!seen_seq.insert(seq_node->int_val).second) {
                ++out.call_seq_duplicates;
            }
        } else {
            ++out.call_seq_missing;
        }
    }
    if (out.has_call_sequence && out.call_seq_missing == 0 && out.call_seq_invalid == 0 && out.call_seq_duplicates == 0) {
        if (seen_seq.size() != out.row_count || seen_seq.empty() ||
            *seen_seq.begin() != 1 || *seen_seq.rbegin() != static_cast<std::int64_t>(out.row_count)) {
            out.call_seq_not_contiguous = true;
        }
    }
}

void inspect_turn_metrics_terminal_fields(const std::vector<JsonValue>& tm_rows, TurnMetricsTerminalStats& out) {
    out = TurnMetricsTerminalStats{};
    out.present = true;
    for (const auto& row : tm_rows) {
        if (!row.is_object()) continue;
        const JsonValue* tn = row.find("Turn");
        const bool has_t = (tn != nullptr && tn->is_int() && tn->int_val >= 0);
        const std::int64_t turn_val = has_t ? tn->int_val : 0;
        if (has_t && !out.all_row_turns.insert(turn_val).second) {
            out.duplicate_turn = true;
        }
        const JsonValue* of_node = row.find("OpeningFrame");
        if (of_node == nullptr || !of_node->is_int() || of_node->int_val < 0) {
            out.opening_frame_missing_turns.push_back(turn_val);
        }
        const JsonValue* lcc = row.find("LlmCallCount");
        if (lcc != nullptr) {
            out.has_llm_call_count = true;
            if (!lcc->is_int() || lcc->int_val < 0) {
                ++out.llm_call_count_invalid;
            } else if (has_t) {
                out.declared_llm_calls_by_turn[turn_val] = lcc->int_val;
            }
        }
        const JsonValue* af_sess = row.find("RoundCapAutoFinalizedSessions");
        if (af_sess != nullptr) {
            out.has_auto_finalized = true;
            if (!af_sess->is_int() || af_sess->int_val < 0) {
                ++out.auto_finalized_invalid;
            } else if (af_sess->int_val != 0) {
                out.auto_finalized_violation = true;
            }
        }
        const JsonValue* af_emps = row.find("RoundCapAutoFinalizedEmpires");
        if (af_emps != nullptr) {
            out.has_auto_finalized = true;
            if (!af_emps->is_array()) {
                ++out.auto_finalized_invalid;
            } else if (!af_emps->arr_val.empty()) {
                out.auto_finalized_violation = true;
            }
        }
    }
}

void audit_strict_terminal_and_consistency(const std::set<int>& required_seats,
                                           const std::set<std::int64_t>& tm_turns,
                                           const std::set<std::int64_t>& global_succeeded_turns,
                                           const LlmTerminalStats& llm_term,
                                           const TurnMetricsTerminalStats& tm_term,
                                           const ActionAuditSummary& actions,
                                           const ScoreboardSummary& board,
                                           const ManifestSummary& manifest,
                                           const std::map<int, std::int64_t>& elim_from_turn,
                                           std::vector<AuditExtraFailure>& out_failures) {
    const std::set<std::int64_t>& ref_turns = tm_turns.empty() ? llm_term.all_turns : tm_turns;

    // 1. Cross-file turn set equality between turn_metrics.jsonl and llm_calls.jsonl.
    if (tm_term.present) {
        if (tm_term.duplicate_turn) {
            out_failures.push_back({"TURN_METRICS_DUPLICATE_TURN", "turn_metrics.jsonl contains duplicate Turn rows"});
        }
        if (tm_turns != llm_term.all_turns || tm_turns != global_succeeded_turns) {
            out_failures.push_back({"TURN_METRICS_LLM_TURN_MISMATCH",
                                    "turn_metrics.jsonl played turns differ from llm_calls.jsonl turns"});
        }
    }

    // 2. CallSequence uniqueness/completeness when present on any llm_calls row.
    if (llm_term.has_call_sequence) {
        if (llm_term.call_seq_duplicates > 0) {
            out_failures.push_back({"LLM_DUPLICATE_CALL_SEQUENCE",
                                    "duplicates=" + std::to_string(llm_term.call_seq_duplicates)});
        }
        if (llm_term.call_seq_missing > 0 || llm_term.call_seq_invalid > 0 || llm_term.call_seq_not_contiguous) {
            out_failures.push_back({"LLM_CALL_SEQUENCE_INVALID",
                                    "missing=" + std::to_string(llm_term.call_seq_missing) +
                                        " invalid=" + std::to_string(llm_term.call_seq_invalid) +
                                        (llm_term.call_seq_not_contiguous ? " nonContiguous=true" : "")});
        }
    }

    // 3. Ready timeout mixed-presence, PendingOrUnverified rows, and out-of-range ready rows.
    if (actions.ready_timeout_seen > 0 && actions.ready_timeout_missing > 0) {
        out_failures.push_back({"READY_TIMEOUT_MISSING",
                                "seen=" + std::to_string(actions.ready_timeout_seen) +
                                    " missing=" + std::to_string(actions.ready_timeout_missing)});
    }
    if (actions.unresolved_pending_count > 0) {
        out_failures.push_back({"ACTION_AUDIT_PENDING_ORDER",
                                "pendingOrUnverified=" + std::to_string(actions.unresolved_pending_count)});
    }
    for (const auto& t_kv : actions.valid_ready_counts_by_turn_seat) {
        const bool turn_valid = (ref_turns.find(t_kv.first) != ref_turns.end());
        for (const auto& s_kv : t_kv.second) {
            if (!turn_valid || !is_seat_active_at_turn(s_kv.first, t_kv.first, elim_from_turn) ||
                required_seats.find(s_kv.first) == required_seats.end()) {
                out_failures.push_back({"EXTRA_READY_ROW",
                                        "unexpected valid ready row at T" + std::to_string(t_kv.first) +
                                            " seat=" + std::to_string(s_kv.first)});
            }
        }
    }

    // 4. turn_metrics terminal fields (LlmCallCount, auto-finalize, OpeningFrame on terminal schema).
    const bool has_terminal_schema = manifest.has_run_id || manifest.has_total_llm_calls ||
                                       board.has_schema || tm_term.has_llm_call_count || tm_term.has_auto_finalized;
    if (tm_term.present) {
        if (tm_term.llm_call_count_invalid > 0) {
            out_failures.push_back({"TURN_METRICS_LLM_CALL_COUNT_MISMATCH", "invalid non-integer LlmCallCount"});
        }
        for (const auto& kv : tm_term.declared_llm_calls_by_turn) {
            const auto it = llm_term.calls_per_turn.find(kv.first);
            const std::int64_t actual = (it == llm_term.calls_per_turn.end()) ? 0 : static_cast<std::int64_t>(it->second);
            if (kv.second != actual) {
                out_failures.push_back({"TURN_METRICS_LLM_CALL_COUNT_MISMATCH",
                                        "T" + std::to_string(kv.first) + " declared=" + std::to_string(kv.second) +
                                            " actual=" + std::to_string(actual)});
            }
        }
        if (tm_term.auto_finalized_violation || tm_term.auto_finalized_invalid > 0) {
            out_failures.push_back({"TURN_METRICS_AUTO_FINALIZED",
                                    "RoundCapAutoFinalizedSessions/Empires nonzero or invalid"});
        }
        if (has_terminal_schema && !tm_term.opening_frame_missing_turns.empty()) {
            out_failures.push_back({"TURN_METRICS_OPENING_FRAME_MISSING",
                                    "missingCount=" + std::to_string(tm_term.opening_frame_missing_turns.size())});
        }
    }

    // 5. Manifest strict required + optional-when-present consistency checks.
    if (manifest.present) {
        if (!manifest.has_confirmed_end || !manifest.confirmed_end_is_bool) {
            out_failures.push_back({"MANIFEST_CONFIRMED_END_MISSING", "ConfirmedGameEnd missing or non-bool"});
        } else if (!manifest.confirmed_game_end) {
            out_failures.push_back({"MANIFEST_GAME_END_NOT_CONFIRMED", "ConfirmedGameEnd=false"});
        }
        if (!manifest.has_last_recorded_turn || !manifest.last_recorded_turn_valid) {
            out_failures.push_back({"MANIFEST_LAST_TURN_MISSING", "LastRecordedTurn missing or non-integer"});
        }
        if (manifest.game_id.empty()) {
            out_failures.push_back({"MANIFEST_MISSING_GAME_ID", "manifest GameId missing or empty"});
        }
        if (manifest.last_load_id.empty()) {
            out_failures.push_back({"MANIFEST_MISSING_LOAD_ID", "manifest LastLoadId missing or empty"});
        }
        if (manifest.has_first_recorded_turn) {
            if (!manifest.first_recorded_turn_valid || ref_turns.empty() ||
                manifest.first_recorded_turn != *ref_turns.begin()) {
                out_failures.push_back({"MANIFEST_FIRST_TURN_MISMATCH", "FirstRecordedTurn differs from first turn"});
            }
        }
        if (manifest.has_num_major_empires) {
            if (!manifest.num_major_empires_valid ||
                manifest.num_major_empires != static_cast<std::int64_t>(required_seats.size())) {
                out_failures.push_back({"MANIFEST_SEAT_COUNT_MISMATCH",
                                        "NumberOfMajorEmpires differs from required seat count"});
            }
        }
        if (manifest.has_total_llm_calls) {
            if (!manifest.total_llm_calls_valid ||
                manifest.total_llm_calls != static_cast<std::int64_t>(llm_term.row_count)) {
                out_failures.push_back({"MANIFEST_LLM_CALLS_MISMATCH", "TotalLlmCalls differs from llm_calls.jsonl"});
            }
        }
        if (manifest.has_pending_orders) {
            const std::int64_t verified_pending =
                static_cast<std::int64_t>(actions.verified_in_transit_count + actions.verified_deferred_settled_count);
            if (!manifest.pending_orders_valid || manifest.pending_orders != verified_pending) {
                out_failures.push_back({"MANIFEST_PENDING_ORDERS_NONZERO",
                                        "PendingOrders must be 0 (or match verified in-transit marches / deferred settled)"});
            }
        }
        if (manifest.has_turn_control_rows) {
            if (!manifest.turn_control_rows_valid ||
                manifest.turn_control_rows != static_cast<std::int64_t>(actions.turn_control_rows)) {
                out_failures.push_back({"MANIFEST_TURN_CONTROL_MISMATCH",
                                        "TurnControlRows differs from action_audit ready rows"});
            }
        }
    }

    // 6. Scoreboard strict game/load/run/version/endgame/turn cross-checks.
    if (board.present) {
        if (board.game_id.empty()) {
            out_failures.push_back({"SCOREBOARD_MISSING_GAME_ID", "scoreboard GameId missing or empty"});
        }
        if (board.load_id.empty()) {
            out_failures.push_back({"SCOREBOARD_MISSING_LOAD_ID", "scoreboard LoadId missing or empty"});
        }
        if (board.has_run_id || manifest.has_run_id) {
            if (board.run_id.empty() || manifest.run_id.empty() || board.run_id != manifest.run_id) {
                out_failures.push_back({"SCOREBOARD_RUN_ID_MISMATCH", "RunId mismatch between scoreboard and manifest"});
            }
        }
        if (board.has_plugin_version || manifest.has_plugin_version) {
            if (board.plugin_version.empty() || manifest.plugin_version.empty() ||
                board.plugin_version != manifest.plugin_version) {
                out_failures.push_back({"SCOREBOARD_PLUGIN_VERSION_MISMATCH",
                                        "PluginVersion mismatch between scoreboard and manifest"});
            }
        }
        const bool has_any_end_status = board.has_top_end_game_status || board.has_board_end_game_status;
        if (!has_any_end_status) {
            out_failures.push_back({"SCOREBOARD_ENDGAME_STATUS_MISMATCH", "EndGameStatus missing on scoreboard"});
        }
        if (board.has_top_end_game_status && board.top_end_game_status != "EndGame") {
            out_failures.push_back({"SCOREBOARD_ENDGAME_STATUS_MISMATCH",
                                    "top-level EndGameStatus=" + board.top_end_game_status});
        }
        if (board.has_board_end_game_status && board.board_end_game_status != "EndGame") {
            out_failures.push_back({"SCOREBOARD_ENDGAME_STATUS_MISMATCH",
                                    "FinalScoreboard.EndGameStatus=" + board.board_end_game_status});
        }
        if (board.has_sandbox_state && board.sandbox_state != "SandboxState_GameOver") {
            out_failures.push_back({"SCOREBOARD_ENDGAME_STATUS_MISMATCH",
                                    "CurrentSandboxState=" + board.sandbox_state});
        }
        if (board.has_turn) {
            if (!board.turn_valid || ref_turns.empty() || board.turn < *ref_turns.rbegin()) {
                out_failures.push_back({"SCOREBOARD_PRIOR_TURN", "scoreboard Turn precedes final played turn"});
            }
        }
    }
}

}  // namespace native_arena
