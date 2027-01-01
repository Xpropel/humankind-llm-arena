#pragma once

#include "audit_extras.hpp"
#include "audit_strict_evidence.hpp"
#include "json_mini.hpp"

#include <cstdint>
#include <filesystem>
#include <map>
#include <ostream>
#include <set>
#include <string>
#include <vector>

namespace native_arena {

struct AuditFailure {
    std::string code;
    std::string detail;
};

struct AuditSeatStats {
    std::int64_t calls = 0;
    std::int64_t error_count = 0;
    std::int64_t prompt_tokens = 0;
    std::int64_t cached_tokens = 0;
    std::int64_t completion_tokens = 0;
    std::int64_t reasoning_tokens = 0;
    std::int64_t total_tokens = 0;
    std::int64_t unsent_local = 0;
    std::int64_t prompt_known = 0;
    std::int64_t cached_known = 0;
    std::int64_t completion_known = 0;
    std::int64_t reasoning_known = 0;
    std::int64_t total_known = 0;
    double elapsed_ms = 0.0;
    std::set<std::string> requested_models;
    std::set<std::string> served_models;
    std::set<std::int64_t> succeeded_turns;
};

const char* audit_token_count_issue(const JsonValue* tn, std::int64_t prior);
void audit_record_token_counts(AuditSeatStats& st, const JsonValue& row, std::size_t line,
                               std::vector<AuditFailure>& failures);

bool audit_is_non_empty_string(const JsonValue* v);

void audit_add_failure(std::vector<AuditFailure>& failures,
                       const std::string& code,
                       const std::string& detail);

bool audit_read_jsonl_file(const std::filesystem::path& path,
                           const std::string& prefix,
                           std::vector<JsonValue>& out_rows,
                           std::vector<AuditFailure>& failures);

bool parse_expected_models_spec(const std::string& spec,
                                std::map<int, std::string>& out,
                                std::string& err);

void write_audit_json_tail(std::ostream& out_json,
                           const std::vector<std::string>& skipped_large,
                           const std::map<int, AuditSeatStats>& seat_stats,
                           const MarkerCoverageSummary& markers,
                           const ActionAuditSummary& actions,
                           const ScoreboardSummary& board,
                           const ManifestSummary& manifest,
                           const std::string& battle_policy_stratum,
                           const DeferredSettlementSummary& deferred_settlements,
                           const std::vector<AuditFailure>& failures);

}  // namespace native_arena
