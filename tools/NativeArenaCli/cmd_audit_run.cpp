#include "audit_codex.hpp"
#include "cmd_audit_run.hpp"

#include "audit_consistency.hpp"
#include "audit_in_transit.hpp"
#include "audit_action_pages.hpp"
#include "audit_eliminations.hpp"
#include "audit_release.hpp"
#include "audit_readiness.hpp"
#include "audit_request_proof.hpp"
#include "audit_extras.hpp"
#include "audit_run_helpers.hpp"
#include "audit_strict_evidence.hpp"
#include "audit_terminal.hpp"
#include "audit_terminal_crosscheck.hpp"
#include "audit_scoreboard_manifest.hpp"
#include "json_mini.hpp"
#include "secret_scan.hpp"

#include <cctype>
#include <cstdint>
#include <cstdlib>
#include <filesystem>
#include <fstream>
#include <iostream>
#include <map>
#include <set>
#include <sstream>
#include <string>
#include <vector>

namespace native_arena {
namespace {

namespace fs = std::filesystem;

using Failure = AuditFailure;
using SeatStats = AuditSeatStats;

inline void add_failure(std::vector<Failure>& failures, const std::string& code, const std::string& detail) {
    audit_add_failure(failures, code, detail);
}

void write_audit_json(std::ostream& out_json,
                      const AuditRunOptions& opts,
                      bool passed,
                      bool zero_1017,
                      bool wire_all_true,
                      std::size_t llm_count,
                      std::int64_t total_http_200,
                      std::int64_t total_served_eq_req,
                      std::int64_t total_stream_false,
                      std::size_t calls_to_1017,
                      std::size_t wire_checked,
                      std::int64_t required_turns,
                      const std::set<std::int64_t>& global_turns,
                      std::size_t files_scanned,
                      bool scan_complete,
                      const std::vector<SecretFinding>& secret_findings,
                      const std::vector<std::string>& skipped_large,
                      const std::map<int, SeatStats>& seat_stats,
                      const MarkerCoverageSummary& markers,
                      const ActionAuditSummary& actions,
                      const ScoreboardSummary& board,
                      const ManifestSummary& manifest,
                      const ParseStats& parse_stats,
                      const std::string& battle_policy_stratum,
                      const DeferredSettlementSummary& deferred_settlements,
                      const std::vector<Failure>& failures) {
    out_json << "{\n  \"schema\": \"NativeArenaCli-AuditRun-v1\",\n"
             << "  \"status\": " << json_quote(passed ? "PASS" : "FAIL") << ", \"runDir\": " << json_quote(opts.run_dir) << ",\n"
             << "  \"llmCallCount\": " << llm_count << ", \"http200Count\": " << total_http_200
             << ", \"parseSucceededCount\": " << parse_stats.ok_count << ", \"parseFailedCount\": " << parse_stats.fail_count << ",\n"
             << "  \"recoveredParseFailureSeats\": [";
    for (std::size_t i = 0; i < parse_stats.recovered_seats.size(); ++i) { if (i > 0) out_json << ","; out_json << parse_stats.recovered_seats[i]; }
    out_json << "],\n  \"servedMatchesRequestedCount\": " << total_served_eq_req << ", \"streamFalseCount\": " << total_stream_false
             << ", \"callsTo1017Count\": " << calls_to_1017 << ", \"zeroCallsTo1017\": " << (zero_1017 ? "true" : "false") << ",\n"
             << "  \"wireMatchesRequired\": " << (opts.require_wire_matches ? "true" : "false")
             << ", \"wireMatchesCheckedCount\": " << wire_checked << ", \"wireMatchesAllTrue\": ";
    if (wire_checked > 0 || opts.require_wire_matches) { out_json << (wire_all_true ? "true" : "false"); } else { out_json << "null"; }
    out_json << ",\n  \"minTurnsRequired\": " << required_turns << ", \"distinctSucceededTurns\": " << global_turns.size() << ", \"turns\": [";
    std::size_t ti = 0;
    for (std::int64_t t : global_turns) {
        if (ti++ > 0) out_json << ",";
        out_json << t;
    }
    out_json << "],\n";
    out_json << "  \"secretFilesScanned\": " << files_scanned << ",\n";
    out_json << "  \"secretScanComplete\": " << (scan_complete ? "true" : "false") << ",\n";
    out_json << "  \"secretLeakCount\": ";
    if (scan_complete) out_json << secret_findings.size();
    else out_json << "null";
    out_json << ",\n";
    out_json << "  \"secretFindings\": [";
    for (std::size_t i = 0; i < secret_findings.size(); ++i) {
        if (i > 0) out_json << ",";
        out_json << "{\"rule\":" << json_quote(secret_findings[i].rule)
                 << ",\"file\":" << json_quote(secret_findings[i].file)
                 << ",\"line\":" << secret_findings[i].line << "}";
    }
    out_json << "],\n";
    write_audit_json_tail(out_json, skipped_large, seat_stats, markers, actions, board, manifest, battle_policy_stratum, deferred_settlements, failures);
    out_json << "}\n";
}

}  // namespace

const char* audit_token_count_issue(const JsonValue* tn, std::int64_t prior) {
    if (!tn || !tn->is_int() || tn->int_val < 0 ||
        tn->int_val > INT32_MAX ||
        prior > INT64_MAX - tn->int_val)
        return "LLM_INVALID_TOKEN_COUNT";
    return nullptr;
}

int run_audit_to_stream(const AuditRunOptions& opts, std::ostream& out_json) {
    const fs::path run_dir = utf8_to_path_portable(opts.run_dir);
    std::error_code ec;
    if (!fs::is_directory(run_dir, ec)) {
        out_json << "{\"schema\":\"NativeArenaCli-AuditRun-v1\",\"status\":\"FAIL\","
                 << "\"failures\":[{\"code\":\"RUN_DIR_MISSING\",\"detail\":"
                 << json_quote("not a directory: " + opts.run_dir) << "}]}\n";
        return 2;
    }

    std::vector<Failure> failures;
    std::map<int, SeatStats> seat_stats;
    std::vector<JsonValue> llm_rows;
    const bool llm_ok = audit_read_jsonl_file(run_dir / "llm_calls.jsonl", "LLM_CALLS", llm_rows, failures);

    std::size_t calls_to_1017 = 0;
    std::size_t wire_checked = 0;
    bool wire_all_true = true;
    std::set<std::int64_t> global_turns;
    std::int64_t total_http_200 = 0;
    std::int64_t total_served_eq_req = 0;
    std::int64_t total_stream_false = 0;
    ParseStats parse_stats;

    if (llm_ok) {
        for (std::size_t i = 0; i < llm_rows.size(); ++i) {
            const std::size_t idx = i + 1;
            const JsonValue& row = llm_rows[i];

            const JsonValue* seat_node = row.find("EmpireIndex");
            if (seat_node == nullptr || !seat_node->is_int() || seat_node->int_val < 0 || seat_node->int_val > 63) {
                add_failure(failures, "LLM_INVALID_SEAT",
                            "llm_calls.jsonl:" + std::to_string(idx) + " invalid EmpireIndex");
                continue;
            }
            const int seat = static_cast<int>(seat_node->int_val);
            SeatStats& st = seat_stats[seat];
            ++st.calls;

            const JsonValue* turn_node = row.find("Turn");
            const bool turn_ok = (turn_node != nullptr && turn_node->is_int() && turn_node->int_val >= 0);
            if (!turn_ok) {
                add_failure(failures, "LLM_INVALID_TURN",
                            "llm_calls.jsonl:" + std::to_string(idx) + " invalid Turn");
            }

            const JsonValue* req_node = row.find("RequestedModel");
            const JsonValue* srv_node = row.find("ServedModel");
            const bool req_ok = audit_is_non_empty_string(req_node);
            const bool srv_ok = audit_is_non_empty_string(srv_node);
            if (!req_ok) {
                add_failure(failures, "LLM_MISSING_REQUESTED_MODEL",
                            "llm_calls.jsonl:" + std::to_string(idx) + " seat=" + std::to_string(seat));
            } else {
                st.requested_models.insert(req_node->str_val);
                if (to_lower_ascii(req_node->str_val).find("1017") != std::string::npos) {
                    ++calls_to_1017;
                    add_failure(failures, "CALL_TO_1017",
                                "llm_calls.jsonl:" + std::to_string(idx) + " seat=" + std::to_string(seat) +
                                " RequestedModel contains 1017");
                }
            }
            if (!srv_ok) {
                add_failure(failures, "LLM_MISSING_SERVED_MODEL",
                            "llm_calls.jsonl:" + std::to_string(idx) + " seat=" + std::to_string(seat));
            } else {
                st.served_models.insert(srv_node->str_val);
                if (to_lower_ascii(srv_node->str_val).find("1017") != std::string::npos) {
                    ++calls_to_1017;
                    add_failure(failures, "CALL_TO_1017",
                                "llm_calls.jsonl:" + std::to_string(idx) + " seat=" + std::to_string(seat) +
                                " ServedModel contains 1017");
                }
            }
            if (req_ok && srv_ok) {
                if (srv_node->str_val == req_node->str_val) {
                    ++total_served_eq_req;
                } else {
                    add_failure(failures, "LLM_SERVED_NE_REQUESTED",
                                "llm_calls.jsonl:" + std::to_string(idx) + " seat=" + std::to_string(seat) +
                                " served=" + srv_node->str_val + " requested=" + req_node->str_val);
                }
            }
            if (opts.has_expected_models) {
                const auto exp_it = opts.expected_models.find(seat);
                if (exp_it == opts.expected_models.end()) {
                    add_failure(failures, "LLM_UNEXPECTED_SEAT",
                                "llm_calls.jsonl:" + std::to_string(idx) + " unexpected seat=" + std::to_string(seat));
                } else {
                    if (req_ok && req_node->str_val != exp_it->second) {
                        add_failure(failures, "LLM_REQUESTED_MODEL_MISMATCH",
                                    "llm_calls.jsonl:" + std::to_string(idx) + " seat=" + std::to_string(seat) +
                                    " expected=" + exp_it->second + " got=" + req_node->str_val);
                    }
                    if (srv_ok && srv_node->str_val != exp_it->second) {
                        add_failure(failures, "LLM_SERVED_MODEL_MISMATCH",
                                    "llm_calls.jsonl:" + std::to_string(idx) + " seat=" + std::to_string(seat) +
                                    " expected=" + exp_it->second + " got=" + srv_node->str_val);
                    }
                }
            }

            const JsonValue* stream_node = row.find("StreamRequested");
            if (stream_node != nullptr && stream_node->is_bool() && !stream_node->bool_val) {
                ++total_stream_false;
            } else {
                add_failure(failures, "LLM_STREAM_REQUESTED_TRUE_OR_MISSING",
                            "llm_calls.jsonl:" + std::to_string(idx) + " seat=" + std::to_string(seat));
            }
            const JsonValue* sse_node = row.find("SseChunkCount");
            if (sse_node != nullptr && (!sse_node->is_int() || sse_node->int_val != 0)) {
                add_failure(failures, "LLM_SSE_CHUNKS_NONZERO",
                            "llm_calls.jsonl:" + std::to_string(idx) + " seat=" + std::to_string(seat));
            }
            const JsonValue* http_node = row.find("HttpStatusCode");
            const bool http_ok = (http_node != nullptr && http_node->is_int() && http_node->int_val == 200);
            if (http_ok) {
                ++total_http_200;
            } else {
                add_failure(failures, "LLM_HTTP_STATUS_NOT_200",
                            "llm_calls.jsonl:" + std::to_string(idx) + " seat=" + std::to_string(seat));
            }
            const JsonValue* succ_node = row.find("Succeeded");
            const bool succ_ok = (succ_node != nullptr && succ_node->is_bool() && succ_node->bool_val);
            if (!succ_ok) {
                add_failure(failures, "LLM_CALL_NOT_SUCCEEDED",
                            "llm_calls.jsonl:" + std::to_string(idx) + " seat=" + std::to_string(seat));
            }

            const char* wire_keys[2] = {"WireMatches", "wireMatches"};
            bool has_pascal_wire = false;
            for (const char* wk : wire_keys) {
                const JsonValue* wn = row.find(wk);
                if (wn != nullptr) {
                    if (std::string(wk) == "WireMatches") {
                        has_pascal_wire = true;
                    }
                    ++wire_checked;
                    if (!wn->is_bool() || !wn->bool_val) {
                        wire_all_true = false;
                        add_failure(failures, "LLM_WIRE_MATCH_FAILED",
                                    "llm_calls.jsonl:" + std::to_string(idx) + " seat=" + std::to_string(seat));
                    }
                }
            }
            if (opts.require_wire_matches && !has_pascal_wire) {
                wire_all_true = false;
                add_failure(failures, "LLM_WIRE_MATCH_MISSING",
                            "llm_calls.jsonl:" + std::to_string(idx) + " seat=" + std::to_string(seat));
            }

            const bool has_err_msg = audit_is_non_empty_string(row.find("ErrorMessage"));
            record_parse_row(row, seat, turn_ok, turn_ok ? turn_node->int_val : 0, i, parse_stats);
            if (!succ_ok || !http_ok || has_err_msg) {
                ++st.error_count;
            } else if (turn_ok) {
                st.succeeded_turns.insert(turn_node->int_val);
                global_turns.insert(turn_node->int_val);
            }
            audit_record_token_counts(st, row, idx, failures);
            const JsonValue* elapsed_node = row.find("TotalElapsedMs");
            if (elapsed_node != nullptr) {
                if (!elapsed_node->is_number() || elapsed_node->as_double() < 0.0) {
                    add_failure(failures, "LLM_INVALID_ELAPSED_MS",
                                "llm_calls.jsonl:" + std::to_string(idx));
                } else {
                    st.elapsed_ms += elapsed_node->as_double();
                }
            }
        }
    }

    const std::int64_t required_turns = (opts.min_turns < 0) ? 0 : opts.min_turns;
    std::vector<AuditExtraFailure> extra_failures;
    std::set<std::int64_t> seen_tm;
    std::map<int, std::int64_t> elim_from_turn;
    LlmTerminalStats llm_term;
    if (llm_ok) inspect_llm_terminal_fields(llm_rows, llm_term);
    TurnMetricsTerminalStats tm_term;
    std::vector<JsonValue> tm_rows;
    bool tm_loaded = false;
    const fs::path tm_path = run_dir / "turn_metrics.jsonl";
    if (fs::exists(tm_path, ec)) {
        if (audit_read_jsonl_file(tm_path, "TURN_METRICS", tm_rows, failures)) {
            tm_loaded = true;
            extract_verified_eliminations(tm_rows, elim_from_turn, opts.strict_admission ? &extra_failures : nullptr);
            inspect_turn_metrics_terminal_fields(tm_rows, tm_term);
            for (std::size_t i = 0; i < tm_rows.size(); ++i) {
                const JsonValue* tn = tm_rows[i].find("Turn");
                if (tn == nullptr || !tn->is_int() || tn->int_val < 0) {
                    add_failure(failures, "TURN_METRICS_INVALID_TURN", "turn_metrics.jsonl:" + std::to_string(i + 1));
                } else {
                    const JsonValue* played = tm_rows[i].find("Played");
                    if (played == nullptr || !played->is_bool() || played->bool_val) seen_tm.insert(tn->int_val);
                }
                if (opts.strict_admission) {
                    if (const JsonValue* ro = tm_rows[i].find("ReadinessOk"); ro != nullptr && (!ro->is_bool() || !ro->bool_val))
                        add_failure(failures, "TURN_METRICS_READINESS_FAILED", "turn_metrics.jsonl:" + std::to_string(i + 1));
                }
            }
            if (static_cast<std::int64_t>(seen_tm.size()) < required_turns) {
                add_failure(failures, "TURN_METRICS_INSUFFICIENT_TURNS",
                            "turn_metrics.jsonl playedTurns=" + std::to_string(seen_tm.size()) + " need>=" + std::to_string(required_turns));
            }
        }
    }
    const std::set<std::int64_t>& ref_turns = seen_tm.empty() ? global_turns : seen_tm;
    if (opts.has_expected_models) {
        for (const auto& kv : opts.expected_models) {
            const auto it = seat_stats.find(kv.first);
            const std::int64_t got = (it == seat_stats.end()) ? 0 : static_cast<std::int64_t>(it->second.succeeded_turns.size());
            const std::int64_t need = opts.strict_admission ? required_turns_for_seat(kv.first, required_turns, ref_turns, elim_from_turn) : required_turns;
            if (got < need) {
                add_failure(failures, "MISSING_SEAT_TURNS",
                            "seat=" + std::to_string(kv.first) + " turns=" + std::to_string(got) +
                            " need>=" + std::to_string(need));
            }
        }
    } else {
        if (static_cast<int>(seat_stats.size()) < opts.min_seats) {
            add_failure(failures, "INSUFFICIENT_SEATS",
                        "observedSeats=" + std::to_string(seat_stats.size()) +
                        " need>=" + std::to_string(opts.min_seats));
        }
        for (const auto& kv : seat_stats) {
            const std::int64_t got = static_cast<std::int64_t>(kv.second.succeeded_turns.size());
            const std::int64_t need = opts.strict_admission ? required_turns_for_seat(kv.first, required_turns, ref_turns, elim_from_turn) : required_turns;
            if (got < need) {
                add_failure(failures, "MISSING_SEAT_TURNS",
                            "seat=" + std::to_string(kv.first) + " turns=" + std::to_string(got) +
                            " need>=" + std::to_string(need));
            }
        }
    }
    if (static_cast<std::int64_t>(global_turns.size()) < required_turns) {
        add_failure(failures, "INSUFFICIENT_TURN_PROGRESSION",
                    "distinctSucceededTurns=" + std::to_string(global_turns.size()) +
                    " need>=" + std::to_string(required_turns));
    }

    std::set<int> required_seats;
    if (opts.has_expected_models) {
        for (const auto& kv : opts.expected_models) required_seats.insert(kv.first);
    } else {
        for (int s = 0; s < opts.min_seats; ++s) required_seats.insert(s);
    }
    ManifestSummary manifest;
    audit_match_manifest(run_dir, manifest, extra_failures);
    if (llm_ok) audit_codex_rows(run_dir, llm_rows, extra_failures);
    MarkerCoverageSummary markers;
    const bool review_loss = opts.strict_admission &&
        release_detail::needs_check(run_dir, tm_rows, required_seats, elim_from_turn);
    if (!review_loss) {
        audit_session_complete_markers(run_dir, required_seats, required_turns, manifest.game_id, manifest.last_load_id,
                                       opts.strict_admission, ref_turns, elim_from_turn, markers, extra_failures);
    }

    ActionAuditSummary actions;
    std::vector<JsonValue> aa_rows;
    bool aa_loaded = false;
    const fs::path aa_path = run_dir / "action_audit.jsonl";
    const bool aa_exists = fs::exists(fs::symlink_status(aa_path, ec));
    if (aa_exists || opts.require_action_audit || opts.strict_admission) {
        if (!aa_exists) {
            add_failure(failures, "ACTION_AUDIT_MISSING", "missing file: action_audit.jsonl");
        } else {
            if (audit_read_jsonl_file(aa_path, "ACTION_AUDIT", aa_rows, failures)) {
                aa_loaded = true;
                std::set<int> valid_aa_seats = required_seats;
                for (const auto& kv : seat_stats) valid_aa_seats.insert(kv.first);
                audit_action_audit_rows(aa_rows, valid_aa_seats, opts.strict_admission, actions, extra_failures);
                audit_classify_in_transit_pending(run_dir, aa_rows, actions);
            }
        }
    }
    ScoreboardSummary board;
    audit_native_scoreboard(run_dir, opts.require_scoreboard, board, extra_failures);
    if (opts.require_hash_chain && actions.exists && !actions.hash_chain_present) {
        extra_failures.push_back({"ACTION_AUDIT_HASH_CHAIN_ABSENT", "action_audit.jsonl lacks R24 PrevHash/Hash chain"});
    }
    std::string battle_policy_stratum = "Unknown";
    DeferredSettlementSummary deferred_settlements;
    deferred_settlements.present = actions.deferred_present;
    deferred_settlements.opened_count = actions.deferred_opened_count;
    deferred_settlements.settled_count = actions.deferred_settled_count;
    deferred_settlements.unresolved_count = actions.deferred_unresolved_count;
    if (opts.strict_admission) {
        for (const auto& df : actions.deferred_failures) extra_failures.push_back(df);
        JsonValue mdoc, bdoc;
        std::string mraw, merr, braw, berr;
        std::vector<AuditExtraFailure> ignored_mb;
        const bool m_ok = fs::exists(run_dir / "match_manifest.json", ec) && read_utf8_no_bom_file(run_dir / "match_manifest.json", "M_BOM", "M_ERR", mraw, ignored_mb) && parse_json_strict(mraw, mdoc, merr) && mdoc.is_object();
        const bool b_ok = fs::exists(run_dir / "native_scoreboard.json", ec) && read_utf8_no_bom_file(run_dir / "native_scoreboard.json", "B_BOM", "B_ERR", braw, ignored_mb) && parse_json_strict(braw, bdoc, berr) && bdoc.is_object();
        const bool req_proof = opts.require_request_proof || has_request_proof_schema(run_dir, llm_rows, m_ok ? &mdoc : nullptr, m_ok);
        const bool full_schema = opts.require_request_proof || has_full_admission_schema(run_dir, m_ok ? &mdoc : nullptr, m_ok, b_ok ? &bdoc : nullptr, b_ok);
        auto release_from_turn = elim_from_turn;
        const bool early_proof = review_loss && m_ok && full_schema && llm_ok && req_proof;
        if (review_loss) {
            std::vector<JsonValue> tools;
            if (early_proof) {
                audit_request_and_raw_response_proof(run_dir, llm_rows, aa_rows, aa_loaded, extra_failures);
                audit_tool_calls_and_ledger_binding(run_dir, llm_rows, aa_rows, aa_loaded, &mdoc, true, extra_failures, &tools);
            }
            if (!early_proof || !aa_loaded || !tm_loaded || !extra_failures.empty() || !failures.empty() ||
                !release_detail::verify(run_dir, required_seats, tm_rows, mdoc,
                                        {llm_rows, tools, aa_rows, actions}, elim_from_turn, release_from_turn)) {
                extra_failures.push_back({"ELIMINATION_STATE_CONFLICT",
                    "cannot bind pre-release loss to the original opening, life, clocks and order ledgers"});
            }
            audit_session_complete_markers(run_dir, required_seats, required_turns, manifest.game_id, manifest.last_load_id,
                                           true, ref_turns, release_from_turn, markers, extra_failures);
        }
        std::set<std::int64_t> invalid_batch_seqs;
        collect_invalid_tool_batch_seqs(run_dir, aa_rows, aa_loaded, invalid_batch_seqs);
        std::map<int, std::set<std::int64_t>> turns_by_seat;
        for (const auto& kv : seat_stats) turns_by_seat.emplace(kv.first, kv.second.succeeded_turns);
        audit_strict_admission_checks(required_seats, required_turns, turns_by_seat, seen_tm, global_turns,
                                      parse_stats, actions, board, manifest, elim_from_turn, release_from_turn,
                                      parse_stats.recovered_seats, extra_failures, full_schema, &invalid_batch_seqs);
        audit_strict_terminal_and_consistency(required_seats, seen_tm, global_turns, llm_term, tm_term,
                                              actions, board, manifest, release_from_turn, extra_failures);
        audit_sr16_consistency(run_dir, required_seats, ref_turns, aa_rows, aa_loaded, tm_rows, tm_loaded, board, manifest, extra_failures);
        audit_terminal_crosscheck(run_dir, required_seats, ref_turns, tm_rows, tm_loaded, m_ok ? &mdoc : nullptr, m_ok, b_ok ? &bdoc : nullptr, b_ok, extra_failures);
        if (m_ok && full_schema) {
            audit_strict_model_overrides(mdoc, opts.expected_models, opts.has_expected_models, extra_failures);
            if (llm_ok && req_proof && !early_proof) {
                audit_request_and_raw_response_proof(run_dir, llm_rows, aa_rows, aa_loaded, extra_failures);
                audit_tool_calls_and_ledger_binding(run_dir, llm_rows, aa_rows, aa_loaded, &mdoc, m_ok, extra_failures);
            } else if (llm_ok && !req_proof) {
                audit_tool_call_seq_binding_only(run_dir, llm_rows, extra_failures);
            }
        }
        battle_policy_stratum = compute_battle_policy_stratum(run_dir, m_ok ? &mdoc : nullptr, m_ok, aa_rows, aa_loaded);
    } else {
        std::set<std::int64_t> invalid_batch_seqs;
        collect_invalid_tool_batch_seqs(run_dir, aa_rows, aa_loaded, invalid_batch_seqs);
        compute_recovered_parse_seats(parse_stats, required_seats, ref_turns, elim_from_turn, parse_stats.recovered_seats, &invalid_batch_seqs);
        JsonValue mdoc;
        std::string mraw, merr;
        std::vector<AuditExtraFailure> ignored_m;
        const bool m_ok = fs::exists(run_dir / "match_manifest.json", ec) && read_utf8_no_bom_file(run_dir / "match_manifest.json", "M_BOM", "M_ERR", mraw, ignored_m) && parse_json_strict(mraw, mdoc, merr) && mdoc.is_object();
        battle_policy_stratum = compute_battle_policy_stratum(run_dir, m_ok ? &mdoc : nullptr, m_ok, aa_rows, aa_loaded);
    }

    for (const auto& ef : extra_failures) {
        add_failure(failures, ef.code, ef.detail);
    }

    std::vector<SecretFinding> secret_findings;
    std::vector<std::string> skipped_large;
    std::vector<SecretScanIoError> scan_errors;
    std::size_t files_scanned = 0;
    scan_secrets_recursive(run_dir, run_dir, secret_findings, skipped_large, files_scanned, scan_errors);
    const bool scan_complete = scan_errors.empty() && skipped_large.empty();
    if (!action_pages::verify_archive(run_dir)) {
        add_failure(failures, "ACTION_PAGE_INTEGRITY", "Invalid action page storage");
    }
    if (!skipped_large.empty()) {
        add_failure(failures, "SECRET_SCAN_INCOMPLETE", "One or more files exceeded the scan limit");
    }
    for (const auto& io_err : scan_errors) {
        add_failure(failures, io_err.code, io_err.detail);
    }
    for (const auto& sf : secret_findings) {
        add_failure(failures, "SECRET_LEAK_" + to_lower_ascii(sf.rule),
                    sf.file + ":" + std::to_string(sf.line));
    }

    const bool passed = failures.empty();
    const bool zero_1017 = llm_ok && (calls_to_1017 == 0);
    write_audit_json(out_json, opts, passed, zero_1017, wire_all_true, llm_rows.size(),
                     total_http_200, total_served_eq_req, total_stream_false, calls_to_1017,
                     wire_checked, required_turns, global_turns, files_scanned, scan_complete,
                     secret_findings, skipped_large, seat_stats, markers, actions, board, manifest, parse_stats, battle_policy_stratum, deferred_settlements, failures);
    return passed ? 0 : 1;
}

int cmd_audit_run(const std::vector<std::string>& args) {
    AuditRunOptions opts;
    bool got_dir = false;

    for (std::size_t i = 0; i < args.size(); ++i) {
        if (args[i] == "--require-wire-matches") {
            opts.require_wire_matches = true;
        } else if (args[i] == "--require-scoreboard") {
            opts.require_scoreboard = true;
        } else if (args[i] == "--require-action-audit") {
            opts.require_action_audit = true;
        } else if (args[i] == "--strict-admission") {
            opts.strict_admission = true;
        } else if (args[i] == "--require-hash-chain") {
            opts.require_hash_chain = true;
        } else if (args[i] == "--require-request-proof") {
            opts.require_request_proof = true;
        } else if (args[i] == "--min-turns" || args[i] == "--min-seats") {
            const bool is_turns = (args[i] == "--min-turns");
            if (i + 1 >= args.size() || args[i + 1].empty()) {
                std::cerr << "audit-run: missing integer after " << args[i] << "\n";
                return 2;
            }
            const std::string& val = args[++i];
            for (char c : val) {
                if (!std::isdigit(static_cast<unsigned char>(c))) {
                    std::cerr << "audit-run: invalid numeric option value\n";
                    return 2;
                }
            }
            if (is_turns) {
                opts.min_turns = static_cast<std::int64_t>(std::strtoll(val.c_str(), nullptr, 10));
            } else {
                opts.min_seats = static_cast<int>(std::strtol(val.c_str(), nullptr, 10));
            }
        } else if (args[i] == "--expected-models") {
            if (i + 1 >= args.size()) {
                std::cerr << "audit-run: missing spec after --expected-models\n";
                return 2;
            }
            std::string err;
            if (!parse_expected_models_spec(args[++i], opts.expected_models, err)) {
                std::cerr << "audit-run: " << err << "\n";
                return 2;
            }
            opts.has_expected_models = true;
        } else if (!args[i].empty() && args[i][0] == '-') {
            std::cerr << "audit-run: unknown option: " << args[i] << "\n";
            return 2;
        } else if (!got_dir) {
            opts.run_dir = args[i];
            got_dir = true;
        } else {
            std::cerr << "audit-run: unexpected extra positional argument: " << args[i] << "\n";
            return 2;
        }
    }

    if (!got_dir) {
        std::cerr << "audit-run: usage: audit-run <run_dir> [--require-wire-matches] [--min-turns N] [--expected-models SPEC] [--min-seats K]\n";
        return 2;
    }
    return run_audit_to_stream(opts, std::cout);
}

}  // namespace native_arena
