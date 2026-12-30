#pragma once

#include "audit_run_helpers.hpp"
#include "cmd_audit_run.hpp"

#include <filesystem>
#include <sstream>
#include <string>

namespace native_arena {

// Share the standard per-run harness and temporary directory with the other audit tests.
template<class Write, class Check, class Example>
void run_usage_selftest(const std::filesystem::path& base, Write write_file, Check check, Example example_row,
                        int& passed, int& failed) {
    {
        const std::string unsent = R"({"Succeeded":false,"Attempts":0,"HttpStatusCode":0,"FinalTransportStage":"BudgetPreflight",)"
            R"("UsageReported":false,"PromptUsageReported":false,"CompletionUsageReported":false,"CacheUsageReported":false,)"
            R"("ReasoningUsageReported":false,"ProviderUsage":null,"CommandCount":0,"ReturnedToolDigests":[],)"
            R"("PromptTokens":null,"CompletionTokens":null,"ReasoningTokens":null,"CachedTokens":null,"TotalTokens":null})";
        auto receipt = [&](std::string row, bool valid) {
            JsonValue v;
            std::string err;
            AuditSeatStats st;
            std::vector<AuditFailure> errors;
            if (!parse_json_strict(row, v, err)) return false;
            audit_record_token_counts(st, v, 1, errors);
            return valid ? errors.empty() && st.unsent_local == 1 && st.prompt_known == 0 : !errors.empty();
        };
        check(receipt(unsent, true), "usage block retains a failed call with unreported counts", passed, failed);
        std::string sent = unsent;
        sent.replace(sent.find("Attempts\":0")+10, 1, "1");
        check(receipt(sent, false), "usage block requires zero attempts", passed, failed);
        std::string invented = unsent;
        invented.replace(invented.rfind("null"), 4, "0");
        check(receipt(invented, false), "usage block rejects fabricated zero total", passed, failed);
    }

    {
        // A missing provider detail is different from a measured zero. Keep
        // partial sums separate and reject contradictory flags or raw evidence.
        auto detail = [&](const std::string& name, const std::string& replacement, bool pass,
                          const std::string& key, bool mix = false) {
            std::string example = example_row(1);
            const auto pos = example.find("\"PromptTokens\":");
            example.replace(pos, example.find("\"TotalElapsedMs\":") - pos, replacement + ",");
            const auto root = base / name;
            std::string lines = example + "\n";
            if (mix) lines += example_row(2) + "\n";
            write_file(root / "llm_calls.jsonl", lines);
            std::ostringstream result;
            AuditRunOptions opt;
            opt.run_dir = root.string();
            opt.require_wire_matches = true;
            opt.min_turns = opt.min_seats = 1;
            const int code = run_audit_to_stream(opt, result);
            const bool accepted = (pass && code == 0) || (!pass && code == 1);
            check(accepted && result.str().find(key) != std::string::npos,
                  "audit-run " + name, passed, failed);
        };
        const std::string usage = R"("PromptTokens":100,"CompletionTokens":30,"TotalTokens":130,"UsageReported":true,"PromptUsageReported":true,"CompletionUsageReported":true,)";
        const std::string omitted = R"("CachedTokens":null,"ReasoningTokens":null,"CacheUsageReported":false,"ReasoningUsageReported":false,)";
        const std::string empty = R"("ProviderUsage":{"Thinking":null,"Cache":null,"RelayCache":null})";
        detail("usage-absent", usage+omitted+empty, true, "\"cachedTokensObservedSum\":null");
        detail("usage-some", usage+omitted+empty, true, "\"cachedTokens\":null,\"cachedTokenReports\":1,\"cachedTokensObservedSum\":20", true);
        detail("usage-zero", usage+R"("CachedTokens":0,"ReasoningTokens":0,"CacheUsageReported":true,"ReasoningUsageReported":true)",
               true, "\"reasoningTokens\":0,\"reasoningTokenReports\":1");
        detail("usage-uncorroborated", usage+omitted+R"("ProviderUsage":{})", false, "LLM_INVALID_TOKEN_COUNT");
        detail("usage-omitted-hides-value", usage+omitted+R"("ProviderUsage":{"Thinking":"4","Cache":null,"RelayCache":null})",
               false, "LLM_INVALID_TOKEN_COUNT");
        detail("usage-false-flag", usage+R"("CachedTokens":0,"ReasoningTokens":0,"CacheUsageReported":false,"ReasoningUsageReported":true)",
               false, "LLM_USAGE_FLAG_MISMATCH");
        detail("usage-excess", usage+R"("CachedTokens":101,"ReasoningTokens":31,"CacheUsageReported":true,"ReasoningUsageReported":true)",
               false, "LLM_USAGE_DETAIL_EXCEEDS_TOTAL");
        detail("usage-bad-main", R"("PromptTokens":null,"CompletionTokens":90,"TotalTokens":90)", false, "LLM_INVALID_TOKEN_COUNT");
        detail("usage-bad-type", usage+R"("CachedTokens":"0","ReasoningTokens":0,"CacheUsageReported":true,"ReasoningUsageReported":true)",
               false, "LLM_INVALID_TOKEN_COUNT");
        detail("usage-out-of-bound", R"("PromptTokens":9223372036854775807,"CompletionTokens":90,"TotalTokens":90)",
               false, "LLM_INVALID_TOKEN_COUNT");
    }
}

}  // namespace native_arena
