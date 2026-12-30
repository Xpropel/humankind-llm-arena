#pragma once

#include "audit_extras.hpp"
#include "json_mini.hpp"

#include <cstdint>
#include <filesystem>
#include <map>
#include <set>
#include <string>
#include <vector>

namespace native_arena {

struct DeferredSettlementSummary {
    bool present = false;
    std::int64_t opened_count = 0;
    std::int64_t settled_count = 0;
    std::int64_t unresolved_count = 0;
};

bool has_full_admission_schema(const std::filesystem::path& run_dir,
                               const JsonValue* manifest_doc,
                               bool has_manifest,
                               const JsonValue* board_doc,
                               bool has_board);

void audit_strict_model_overrides(const JsonValue& manifest_doc,
                                  const std::map<int, std::string>& expected_models,
                                  bool has_expected_models,
                                  std::vector<AuditExtraFailure>& failures);

// Backwards-compatible wrappers forwarding to audit_request_proof.{hpp,cpp}.
void audit_strict_tool_call_bindings(const std::filesystem::path& run_dir,
                                     const std::vector<JsonValue>& llm_rows,
                                     std::vector<AuditExtraFailure>& failures);

void audit_strict_request_digests(const std::filesystem::path& run_dir,
                                  const std::vector<JsonValue>& llm_rows,
                                  std::vector<AuditExtraFailure>& failures);

// E03: strict ordinary + ready action field checks (EngineFailureFlags array/object/number/string,
// PostOrderResponseValue/OrderResponseValue enum alignment, ActionType <-> battle OrderType check).
void audit_strict_ordinary_action_fields(const std::vector<JsonValue>& aa_rows,
                                         std::vector<AuditExtraFailure>& failures,
                                         const std::filesystem::path* run_dir = nullptr);

void collect_invalid_tool_batch_seqs(const std::filesystem::path& run_dir,
                                     const std::vector<JsonValue>& aa_rows,
                                     bool aa_loaded,
                                     std::set<std::int64_t>& out_seqs);

// E09: mandatory scenario_reference.json, manifest/ref Build.Game, sibling Build.Client parity,
// and strict v14 InitialEndSignal.{EndGameStatus,CurrentSandboxState} with the final played clock.
void audit_strict_reference_and_terminal_extras(const std::filesystem::path& run_dir,
                                                const std::set<std::int64_t>& ref_turns,
                                                const JsonValue* manifest_doc,
                                                bool has_manifest,
                                                const JsonValue* board_doc,
                                                bool has_board,
                                                const JsonValue* res_doc,
                                                bool has_res_file,
                                                bool res_parsed,
                                                bool has_min_frame,
                                                std::int64_t min_board_frame,
                                                const std::vector<JsonValue>& tm_rows,
                                                const std::vector<JsonValue>& aa_rows,
                                                std::vector<AuditExtraFailure>& failures);

std::string compute_battle_policy_stratum(const std::filesystem::path& run_dir,
                                          const JsonValue* manifest_doc,
                                          bool has_manifest,
                                          const std::vector<JsonValue>& aa_rows,
                                          bool aa_loaded);

void scan_deferred_settlement_receipts(const std::filesystem::path& run_dir,
                                       DeferredSettlementSummary& out);

}  // namespace native_arena
