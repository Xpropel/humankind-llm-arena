#pragma once

#include "audit_extras.hpp"
#include "json_mini.hpp"

#include <cstddef>
#include <cstdint>
#include <filesystem>
#include <map>
#include <set>
#include <string>
#include <vector>

namespace native_arena {

struct ParseRecoveryRow {
    int seat = 0;
    bool has_turn = false;
    std::int64_t turn = 0;
    bool has_phase_kind = false;
    std::string phase_kind;
    std::int64_t sub_phase_index = 0;
    bool has_round = false;
    std::int64_t round = 0;
    bool has_seq = false;
    std::int64_t call_seq = 0;
    std::size_t file_index = 0;
    std::int64_t command_count = 0;
    std::size_t returned_tool_digest_count = 0;
    bool http_200 = false;
    bool succeeded = false;
    bool has_parse = false;
    bool parse_ok = false;
    bool stream_false = false;
};

struct ParseStats {
    std::size_t field_seen = 0;
    std::size_t ok_count = 0;
    std::size_t fail_count = 0;
    std::size_t missing_rows = 0;
    std::map<int, std::size_t> seat_seen;
    std::map<int, std::size_t> seat_ok;
    std::map<int, std::size_t> seat_fail;
    std::map<std::int64_t, std::map<int, std::size_t>> turn_seat_ok;
    std::map<std::int64_t, std::map<int, std::size_t>> turn_seat_fail;
    std::vector<ParseRecoveryRow> recovery_rows;
    std::vector<int> recovered_seats;
};

// Records one llm_calls.jsonl row for both parse counts and C02 chronological recovery tracking.
void record_parse_row(const JsonValue& row,
                      int seat,
                      bool has_turn,
                      std::int64_t turn,
                      std::size_t file_index,
                      ParseStats& out_ps);

// Classifies and validates an action_audit.jsonl ready row.
bool evaluate_ready_row(const JsonValue& row,
                        bool strict_admission,
                        std::size_t line_num,
                        ActionAuditSummary& out_summary,
                        std::vector<AuditExtraFailure>& out_failures);

// Enforces per-turn-per-seat ParseSucceeded == true, 0 missing rows, and C02 chronological same-tuple recovery.
void finalize_parse_checks(const ParseStats& ps,
                           const std::set<int>& required_seats,
                           const std::set<std::int64_t>& common_turns,
                           const std::map<int, std::int64_t>& elim_from_turn,
                           std::vector<int>& out_recovered_seats,
                           std::vector<AuditExtraFailure>& out_failures,
                           bool require_recovery_phase = false,
                           const std::set<std::int64_t>* invalid_tool_batch_seqs = nullptr);

// Computes recoveredParseFailureSeats using C02 chronological same-(Seat,Turn,PhaseKind,SubPhaseIndex) ordering.
void compute_recovered_parse_seats(const ParseStats& ps,
                                   const std::set<int>& required_seats,
                                   const std::set<std::int64_t>& ref_turns,
                                   const std::map<int, std::int64_t>& elim_from_turn,
                                   std::vector<int>& out_recovered_seats,
                                   const std::set<std::int64_t>* invalid_tool_batch_seqs = nullptr);

// Lightweight llm_calls.jsonl parse/HTTP200 reader for cmd_summarize_run.cpp.
void scan_llm_calls_summary_stats(const std::filesystem::path& run_dir,
                                  std::int64_t& out_http200,
                                  ParseStats& out_ps,
                                  const std::set<std::int64_t>* invalid_tool_batch_seqs = nullptr);

}  // namespace native_arena
