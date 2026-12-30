#pragma once

#include <cstdint>
#include <filesystem>
#include <optional>
#include <string>
#include <vector>

namespace native_arena {

struct AgyOutcome {
    std::string requested_model;
    std::string served_model;
    std::string conversation_id;
    std::string status = "ERROR";
    std::string response_text;
    std::string structured_output_json;
    bool has_structured_output = false;
    bool saw_init = false;
    bool saw_result = false;
    bool invalid_usage = false;
    std::optional<std::int64_t> max_output_tokens;
    bool forbidden_step = false;
    std::string forbidden_step_type;
    bool has_ttft = false;
    double ttft_ms = 0.0;
    double duration_ms = 0.0;
    std::optional<std::int64_t> input_tokens;
    std::optional<std::int64_t> output_tokens;
    std::optional<std::int64_t> thinking_tokens;
    std::optional<std::int64_t> cache_read_tokens;
    std::optional<std::int64_t> total_tokens;
};

bool parse_agy_stream_line(const std::string& line, AgyOutcome& out, double elapsed_ms);
int spawn_agy_native(const std::vector<std::string>& argv,
                     const std::filesystem::path& jail_dir,
                     const std::string& ndjson_line,
                     AgyOutcome& out);

}  // namespace native_arena
