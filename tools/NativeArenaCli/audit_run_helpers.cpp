#include "audit_run_helpers.hpp"
#include "audit_scoreboard_manifest.hpp"

#include <cctype>
#include <cstdlib>
#include <iomanip>

namespace native_arena {

// Legacy archives did not always record usage flags. Preserve numeric evidence
// separately from the number of calls for which a value is available.
void audit_record_token_counts(AuditSeatStats& st, const JsonValue& row, std::size_t line,
                               std::vector<AuditFailure>& failures) {
    struct Field {
        const char* name;
        const char* report;
        std::int64_t AuditSeatStats::* sum;
        std::int64_t AuditSeatStats::* known;
        bool detail;
    };
    static const Field fields[] = {
        {"PromptTokens", "PromptUsageReported", &AuditSeatStats::prompt_tokens, &AuditSeatStats::prompt_known, false},
        {"CachedTokens", "CacheUsageReported", &AuditSeatStats::cached_tokens, &AuditSeatStats::cached_known, true},
        {"CompletionTokens", "CompletionUsageReported", &AuditSeatStats::completion_tokens, &AuditSeatStats::completion_known, false},
        {"ReasoningTokens", "ReasoningUsageReported", &AuditSeatStats::reasoning_tokens, &AuditSeatStats::reasoning_known, true},
        {"TotalTokens", nullptr, &AuditSeatStats::total_tokens, &AuditSeatStats::total_known, false}
    };
    const JsonValue* usage = row.find("ProviderUsage");
    const JsonValue* reported = row.find("UsageReported");
    const auto flag = [&](const char* field, bool expected) {
        const auto* v = row.find(field);
        return v && v->is_bool() && v->bool_val == expected;
    };
    const auto omitted = [&](const char* key) {
        const auto* value = usage && usage->is_object() ? usage->find(key) : nullptr;
        return value && value->is_null();
    };
    const auto fail = [&](const char* code, const char* field) {
        audit_add_failure(failures, code, "llm_calls.jsonl:" + std::to_string(line) + " " + field);
    };
    const auto* stage = row.find("FinalTransportStage");
    const auto* attempts = row.find("Attempts");
    const auto* code = row.find("HttpStatusCode");
    const auto* returned = row.find("ReturnedToolDigests");
    const auto* commands = row.find("CommandCount");
    const bool unsent = flag("Succeeded", false) && stage && stage->is_string() && stage->str_val == "BudgetPreflight" &&
        attempts && attempts->is_int() && attempts->int_val == 0 && code && code->is_int() && code->int_val == 0 &&
        flag("UsageReported", false) && flag("PromptUsageReported", false) && flag("CompletionUsageReported", false) &&
        flag("ReasoningUsageReported", false) && flag("CacheUsageReported", false) && usage && usage->is_null() &&
        returned && returned->is_array() && returned->arr_val.empty() && commands && commands->is_int() && commands->int_val == 0;
    if (unsent) {
        for (const auto& f : fields) {
            const auto* v = row.find(f.name);
            if (!v || !v->is_null()) fail("LLM_UNSENT_USAGE_CONTRADICTION", f.name);
        }
        // Keep the failed call and all admission failures, but do not assign token counts.
        ++st.unsent_local;
        return;
    }
    for (const auto& f : fields) {
        const auto* v = row.find(f.name);
        const auto* marker = f.report ? row.find(f.report) : nullptr;
        if (!v && !marker && !reported) continue;  // legacy absence is not a measured zero
        if (f.detail && v && v->is_null() && flag(f.report, false)) {
            bool unavailable = f.known == &AuditSeatStats::cached_known ?
                omitted("Cache") && omitted("RelayCache") : omitted("Thinking");
            if (flag("UsageReported", true) && flag("PromptUsageReported", true) &&
                flag("CompletionUsageReported", true) && unavailable) continue;
            if (flag("Succeeded", false) && flag("UsageReported", false) && usage && usage->is_null()) continue;
        }
        if (const char* issue = audit_token_count_issue(v, st.*(f.sum))) {
            fail(issue, f.name);
            continue;
        }
        if (f.report && (marker || reported) && !flag(f.report, true)) {
            fail("LLM_USAGE_FLAG_MISMATCH", f.name);
            continue;
        }
        if (f.detail && reported) {
            const auto* parent = row.find(f.known == &AuditSeatStats::cached_known ? "PromptTokens" : "CompletionTokens");
            if (!parent || !parent->is_int() || v->int_val > parent->int_val) {
                fail("LLM_USAGE_DETAIL_EXCEEDS_TOTAL", f.name);
                continue;
            }
        }
        st.*(f.sum) += v->int_val;
        ++(st.*(f.known));
    }
}

static std::string complete_or_null(std::int64_t sum, std::int64_t known, std::int64_t calls) {
    return known == calls && calls > 0 ? std::to_string(sum) : "null";
}

bool audit_is_non_empty_string(const JsonValue* v) {
    if (v == nullptr || !v->is_string()) {
        return false;
    }
    for (char c : v->str_val) {
        if (!std::isspace(static_cast<unsigned char>(c))) {
            return true;
        }
    }
    return false;
}

void audit_add_failure(std::vector<AuditFailure>& failures,
                       const std::string& code,
                       const std::string& detail) {
    failures.push_back(AuditFailure{code, detail});
}

bool audit_read_jsonl_file(const std::filesystem::path& path,
                           const std::string& prefix,
                           std::vector<JsonValue>& out_rows,
                           std::vector<AuditFailure>& failures) {
    std::vector<AuditExtraFailure> errs;
    const bool ok = parse_jsonl_strict_file(path, prefix, out_rows, errs);
    for (const auto& e : errs) audit_add_failure(failures, e.code, e.detail);
    return ok;
}

bool parse_expected_models_spec(const std::string& spec,
                                std::map<int, std::string>& out,
                                std::string& err) {
    out.clear();
    std::size_t start = 0;
    while (start <= spec.size()) {
        std::size_t comma = spec.find(',', start);
        const std::size_t end = (comma == std::string::npos) ? spec.size() : comma;
        std::string part = spec.substr(start, end - start);
        start = (comma == std::string::npos) ? spec.size() + 1 : comma + 1;
        const std::size_t eq = part.find('=');
        if (eq == std::string::npos) {
            err = "invalid --expected-models entry (expected seat=model)";
            return false;
        }
        std::string seat_str = part.substr(0, eq);
        std::string model = part.substr(eq + 1);
        if (seat_str.empty() || model.empty()) {
            err = "empty seat or model in --expected-models";
            return false;
        }
        for (char c : seat_str) {
            if (!std::isdigit(static_cast<unsigned char>(c))) {
                err = "non-numeric seat in --expected-models";
                return false;
            }
        }
        const int seat = static_cast<int>(std::strtol(seat_str.c_str(), nullptr, 10));
        if (out.find(seat) != out.end()) {
            err = "duplicate seat in --expected-models";
            return false;
        }
        out.emplace(seat, std::move(model));
    }
    if (out.empty()) {
        err = "--expected-models cannot be empty";
        return false;
    }
    return true;
}

void write_audit_json_tail(std::ostream& out_json,
                           const std::vector<std::string>& skipped_large,
                           const std::map<int, AuditSeatStats>& seat_stats,
                           const MarkerCoverageSummary& markers,
                           const ActionAuditSummary& actions,
                           const ScoreboardSummary& board,
                           const ManifestSummary& manifest,
                           const std::string& battle_policy_stratum,
                           const DeferredSettlementSummary& deferred_settlements,
                           const std::vector<AuditFailure>& failures) {
    out_json << "  \"skippedLargeFiles\": [";
    for (std::size_t i = 0; i < skipped_large.size(); ++i) {
        if (i > 0) out_json << ",";
        out_json << json_quote(skipped_large[i]);
    }
    out_json << "],\n";
    out_json << "  \"perSeat\": {\n";
    std::size_t si = 0;
    for (const auto& kv : seat_stats) {
        if (si++ > 0) out_json << ",\n";
        const AuditSeatStats& st = kv.second;
        out_json << "    " << json_quote(std::to_string(kv.first)) << ": {"
                 << "\"calls\":" << st.calls
                 << ",\"errorCount\":" << st.error_count
                 << ",\"turnCount\":" << st.succeeded_turns.size()
                 << ",\"localBlockedCalls\":" << st.unsent_local
                 << ",\"promptTokens\":" << complete_or_null(st.prompt_tokens, st.prompt_known, st.calls)
                 << ",\"promptTokenReports\":" << st.prompt_known
                 << ",\"promptTokensObservedSum\":" << (st.prompt_known ? std::to_string(st.prompt_tokens) : "null")
                 << ",\"cachedTokens\":" << complete_or_null(st.cached_tokens, st.cached_known, st.calls)
                 << ",\"cachedTokenReports\":" << st.cached_known
                 << ",\"cachedTokensObservedSum\":" << (st.cached_known ? std::to_string(st.cached_tokens) : "null")
                 << ",\"completionTokens\":" << complete_or_null(st.completion_tokens, st.completion_known, st.calls)
                 << ",\"completionTokenReports\":" << st.completion_known
                 << ",\"completionTokensObservedSum\":" << (st.completion_known ? std::to_string(st.completion_tokens) : "null")
                 << ",\"reasoningTokens\":" << complete_or_null(st.reasoning_tokens, st.reasoning_known, st.calls)
                 << ",\"reasoningTokenReports\":" << st.reasoning_known
                 << ",\"reasoningTokensObservedSum\":" << (st.reasoning_known ? std::to_string(st.reasoning_tokens) : "null")
                 << ",\"totalTokens\":" << complete_or_null(st.total_tokens, st.total_known, st.calls)
                 << ",\"totalTokenReports\":" << st.total_known
                 << ",\"totalTokensObservedSum\":" << (st.total_known ? std::to_string(st.total_tokens) : "null")
                 << ",\"elapsedMs\":" << std::fixed << std::setprecision(2) << st.elapsed_ms
                 << "}";
    }
    out_json << "\n  },\n";
    write_audit_extras_json(out_json, markers, actions, board, manifest);
    out_json << "  \"battlePolicyStratum\": " << json_quote(battle_policy_stratum) << ",\n";
    out_json << "  \"deferredSettlementOpenedCount\": " << deferred_settlements.opened_count << ",\n";
    out_json << "  \"deferredSettlementSettledCount\": " << deferred_settlements.settled_count << ",\n";
    out_json << "  \"deferredSettlementUnresolvedCount\": " << deferred_settlements.unresolved_count << ",\n";
    out_json << "  \"failureCount\": " << failures.size() << ",\n";
    out_json << "  \"failures\": [";
    for (std::size_t i = 0; i < failures.size(); ++i) {
        if (i > 0) out_json << ",";
        out_json << "{\"code\":" << json_quote(failures[i].code)
                 << ",\"detail\":" << json_quote(failures[i].detail) << "}";
    }
    out_json << "]\n";
}

}  // namespace native_arena
