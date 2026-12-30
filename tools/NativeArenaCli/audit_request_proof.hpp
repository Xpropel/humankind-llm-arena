#pragma once

#include "audit_extras.hpp"
#include "json_mini.hpp"

#include <cstdint>
#include <filesystem>
#include <string>
#include <vector>

namespace native_arena {

// Computes exact tool digest matching ControlAuditPort.ToolDigest & elimination_cases.py:
//   SHA256_UPPER(SHA256_UPPER(ToolCallId) + SHA256_UPPER(ToolName) + SHA256_UPPER(ArgumentsJson))
std::string compute_tool_call_digest_upper(const std::string& tool_call_id,
                                           const std::string& tool_name,
                                           const std::string& arguments_json);

bool has_request_proof_schema(const std::filesystem::path& run_dir,
                              const std::vector<JsonValue>& llm_rows,
                              const JsonValue* manifest_doc,
                              bool has_manifest);

// E04: Full end-to-end verification of llm_calls.jsonl against:
// - per-call seat/turn path prefix (turns/turn_NNNN/empire_S/) and *_meta.json (if present)
// - *_request.json SHA-256 (mandatory RequestSha256; lowercase hex allowed), model, stream==false,
//   max_tokens == MaxOutputTokens, messages contains role=="user"
// - *_raw_response.json (for HttpStatusCode==200): model == ServedModel, tool_calls digest multiset
//   matching ReturnedToolDigests
// - token arithmetic (TotalTokens == PromptTokens + CompletionTokens [+ ReasoningTokens])
//   and CommandCount sanity
void audit_request_and_raw_response_proof(const std::filesystem::path& run_dir,
                                          const std::vector<JsonValue>& llm_rows,
                                          const std::vector<JsonValue>& aa_rows,
                                          bool aa_loaded,
                                          std::vector<AuditExtraFailure>& failures);

void audit_tool_call_seq_binding_only(const std::filesystem::path& run_dir,
                                      const std::vector<JsonValue>& llm_rows,
                                      std::vector<AuditExtraFailure>& failures);

// E04: Bijection between llm_calls.jsonl ReturnedToolDigests <-> tool_calls.jsonl
// (rejecting omitted/null/zero ProviderCallSequence, missing file, bad/dup/omitted digests,
// mismatched Turn/Seat/Round, failed call with succeeded tool), PLUS tool_calls.jsonl <->
// action_audit.jsonl receipt/count/VerifiedActions/outcome reconciliation, PLUS manifest.TotalToolCalls.
void audit_tool_calls_and_ledger_binding(const std::filesystem::path& run_dir,
                                         const std::vector<JsonValue>& llm_rows,
                                         const std::vector<JsonValue>& aa_rows,
                                         bool aa_loaded,
                                         const JsonValue* manifest_doc,
                                         bool has_manifest,
                                         std::vector<AuditExtraFailure>& failures,
                                         std::vector<JsonValue>* bound_tools = nullptr);

}  // namespace native_arena
