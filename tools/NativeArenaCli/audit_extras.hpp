#pragma once

#include "json_mini.hpp"

#include <cstdint>
#include <filesystem>
#include <map>
#include <set>
#include <string>
#include <vector>

namespace native_arena {

struct ParseStats;

struct AuditExtraFailure {
    std::string code;
    std::string detail;
};

struct ActionAuditSummary {
    bool exists = false;
    std::size_t row_count = 0;
    std::map<std::string, std::int64_t> rows_by_seat;
    std::map<std::string, std::int64_t> phase_kinds;
    bool hash_chain_present = false;
    bool hash_chain_valid = false;
    std::string hash_chain_status = "absent";
    std::size_t failed_ready_count = 0;
    std::size_t legacy_ready_count = 0;
    std::size_t ready_timeout_seen = 0;
    std::size_t ready_timeout_missing = 0;
    std::size_t ready_timeout_invalid = 0;
    std::size_t pending_order_count = 0;
    std::size_t verified_in_transit_count = 0;
    std::size_t verified_deferred_settled_count = 0;
    std::size_t unresolved_pending_count = 0;
    bool deferred_present = false;
    std::int64_t deferred_opened_count = 0;
    std::int64_t deferred_settled_count = 0;
    std::int64_t deferred_unresolved_count = 0;
    std::vector<AuditExtraFailure> deferred_failures;
    std::size_t turn_control_rows = 0;
    std::map<std::int64_t, std::map<int, std::size_t>> valid_ready_counts_by_turn_seat;
    std::size_t b1_buy_all_trade_count = 0;
    std::vector<std::string> b1_warnings;
};

struct ScoreboardSummary {
    bool present = false;
    bool required = false;
    bool has_rule_matched = false;
    bool rule_matched = false;
    bool has_witness = false;
    bool witness_reported = false;
    bool has_ranked = false;
    std::vector<std::int64_t> ranked_seats;
    bool has_schema = false;
    bool has_run_id = false;
    std::string run_id;
    bool has_plugin_version = false;
    std::string plugin_version;
    bool has_top_end_game_status = false;
    std::string top_end_game_status;
    bool has_board_end_game_status = false;
    std::string board_end_game_status;
    bool has_sandbox_state = false;
    std::string sandbox_state;
    bool has_turn = false;
    bool turn_valid = false;
    std::int64_t turn = 0;
    std::string game_id;
    std::string load_id;
    std::string end_game_status;
};

struct ManifestSummary {
    bool present = false;
    bool has_status = false;
    std::string status;
    bool has_total_turns = false;
    std::int64_t total_turns_completed = 0;
    bool has_last_recorded_turn = false;
    bool last_recorded_turn_valid = false;
    std::int64_t last_recorded_turn = 0;
    bool has_first_recorded_turn = false;
    bool first_recorded_turn_valid = false;
    std::int64_t first_recorded_turn = 0;
    bool has_num_major_empires = false;
    bool num_major_empires_valid = false;
    std::int64_t num_major_empires = 0;
    bool has_pending_orders = false;
    bool pending_orders_valid = false;
    std::int64_t pending_orders = 0;
    bool has_total_llm_calls = false;
    bool total_llm_calls_valid = false;
    std::int64_t total_llm_calls = 0;
    bool has_turn_control_rows = false;
    bool turn_control_rows_valid = false;
    std::int64_t turn_control_rows = 0;
    bool has_confirmed_end = false;
    bool confirmed_end_is_bool = false;
    bool confirmed_game_end = false;
    bool has_run_id = false;
    std::string run_id;
    bool has_plugin_version = false;
    std::string plugin_version;
    std::string game_id;
    std::string last_load_id;
    std::size_t models_1017_hits = 0;
};

struct MarkerCoverageSummary {
    std::size_t markers_found = 0;
    std::map<int, std::vector<std::int64_t>> marker_turns_by_seat;
};

// Shared strict JSONL parser (rejects symlinks, UTF-8 BOM, invalid UTF-8, blank lines, dup keys).
bool parse_jsonl_strict_file(const std::filesystem::path& path,
                             const std::string& prefix,
                             std::vector<JsonValue>& out_rows,
                             std::vector<AuditExtraFailure>& out_failures);

// Canonical compact sorted-key UTF-8 JSON matching Python:
//   json.dumps(obj, sort_keys=True, separators=(',', ':'), ensure_ascii=False)
std::string serialize_json_canonical(const JsonValue& value, const std::string& exclude_root_key = "");

void audit_session_complete_markers(const std::filesystem::path& run_dir,
                                    const std::set<int>& required_seats,
                                    std::int64_t min_turns,
                                    const std::string& expected_game_id,
                                    const std::string& expected_load_id,
                                    bool strict_admission,
                                    const std::set<std::int64_t>& ref_turns,
                                    const std::map<int, std::int64_t>& elim_from_turn,
                                    MarkerCoverageSummary& out_summary,
                                    std::vector<AuditExtraFailure>& out_failures);

void audit_action_audit_rows(const std::vector<JsonValue>& rows,
                             const std::set<int>& valid_seats,
                             bool strict_admission,
                             ActionAuditSummary& out_summary,
                             std::vector<AuditExtraFailure>& out_failures);

void audit_strict_admission_checks(const std::set<int>& required_seats,
                                   std::int64_t required_turns,
                                   const std::map<int, std::set<std::int64_t>>& turns_by_seat,
                                   const std::set<std::int64_t>& tm_turns,
                                   const std::set<std::int64_t>& global_turns,
                                   const ParseStats& parse_stats,
                                   const ActionAuditSummary& actions,
                                   const ScoreboardSummary& board,
                                   const ManifestSummary& manifest,
                                   const std::map<int, std::int64_t>& elim_from_turn,
                                   const std::map<int, std::int64_t>& release_from_turn,
                                   std::vector<int>& out_recovered_seats,
                                   std::vector<AuditExtraFailure>& out_failures,
                                   bool require_recovery_phase = false,
                                   const std::set<std::int64_t>* invalid_tool_batch_seqs = nullptr);

}  // namespace native_arena
