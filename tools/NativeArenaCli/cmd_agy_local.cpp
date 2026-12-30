#include "cmd_agy_local.hpp"
#include "cmd_agy_local_internal.hpp"
#include "json_mini.hpp"

#include <atomic>
#include <chrono>
#include <charconv>
#include <filesystem>
#include <fstream>
#include <iomanip>
#include <iostream>
#include <sstream>
#include <string>
#include <thread>
#include <vector>

namespace native_arena {
namespace {

namespace fs = std::filesystem;

constexpr const char* kSettingsJson =
    "{\"agentMode\":\"\",\"sharedServer\":\"off\",\"allowNonWorkspaceAccess\":false,"
    "\"enableTerminalSandbox\":true,\"disableSlashCommands\":true,\"notifications\":false,"
    "\"showTips\":false,\"showFeedbackSurvey\":false,\"toolPermission\":\"strict\","
    "\"permissions\":{\"deny\":[\"read_file(*)\",\"write_file(*)\",\"command(*)\","
    "\"read_url(*)\",\"execute_url(*)\",\"download_url(*)\",\"mcp(*)\"]}}";

struct AgyLocalOptions {
    std::string model = "gemini-helium-xhigh";
    std::optional<std::int64_t> max_output_tokens;
    std::string prompt;
    bool has_prompt = false;
    std::string schema_file;
    std::string agy_bin;
    std::string out_file;
    std::vector<std::string> prepend_args;
};

std::string json_dump(const JsonValue& v) {
    if (v.is_null()) return "null";
    if (v.is_bool()) return v.bool_val ? "true" : "false";
    if (v.is_int()) return std::to_string(v.int_val);
    if (v.is_double()) return v.raw_num.empty() ? std::to_string(v.double_val) : v.raw_num;
    if (v.is_string()) return json_quote(v.str_val);
    if (v.is_array()) {
        std::string s = "[";
        for (std::size_t i = 0; i < v.arr_val.size(); ++i) {
            if (i > 0) s.push_back(',');
            s += json_dump(v.arr_val[i]);
        }
        s.push_back(']');
        return s;
    }
    std::string s = "{";
    bool first = true;
    for (const auto& kv : v.obj_val) {
        if (!first) s.push_back(',');
        first = false;
        s += json_quote(kv.first) + ":" + json_dump(kv.second);
    }
    s.push_back('}');
    return s;
}

const JsonValue* unwrap_obj(const JsonValue& root, const char* k1, const char* k2 = nullptr) {
    if (const JsonValue* a = root.find(k1); a != nullptr && a->is_object()) return a;
    if (k2 != nullptr) {
        if (const JsonValue* b = root.find(k2); b != nullptr && b->is_object()) return b;
    }
    return &root;
}

std::string get_str(const JsonValue& obj, const char* key) {
    const JsonValue* v = obj.find(key);
    return (v != nullptr && v->is_string()) ? v->str_val : std::string();
}

std::optional<std::int64_t> get_count(const JsonValue& obj, const char* key, AgyOutcome& out) {
    const JsonValue* v = obj.find(key);
    if (v && (!v->is_int() || v->int_val < 0)) out.invalid_usage = true;
    if (v && v->is_int()) return v->int_val;
    return std::nullopt;
}

std::string count_json(std::optional<std::int64_t> value) {
    return value ? std::to_string(*value) : "null";
}

bool has_non_null(const JsonValue& obj, const char* key) {
    const JsonValue* v = obj.find(key);
    return v != nullptr && !v->is_null();
}

std::string build_result_json(const AgyOutcome& out) {
    std::ostringstream oss;
    oss << std::fixed << std::setprecision(2)
        << "{\"status\":" << json_quote(out.status)
        << ",\"requested_model\":" << json_quote(out.requested_model)
        << ",\"served_model\":" << json_quote(out.served_model)
        << ",\"conversation_id\":" << json_quote(out.conversation_id)
        << ",\"duration_ms\":" << out.duration_ms
        << ",\"ttft_ms\":" << (out.has_ttft ? out.ttft_ms : out.duration_ms)
        << ",\"usage_anomaly\":" << (out.invalid_usage ? "true" : "false")
        << ",\"max_output_tokens\":" << count_json(out.max_output_tokens)
        << ",\"output_cap_exceeded\":" << (!out.max_output_tokens || !out.output_tokens || *out.output_tokens < 0
            ? "null" : (*out.output_tokens > *out.max_output_tokens ? "true" : "false"))
        << ",\"input_tokens\":" << count_json(out.input_tokens)
        << ",\"output_tokens\":" << count_json(out.output_tokens)
        << ",\"thinking_tokens\":" << count_json(out.thinking_tokens)
        << ",\"cache_read_tokens\":" << count_json(out.cache_read_tokens)
        << ",\"total_tokens\":" << count_json(out.total_tokens)
        << ",\"response\":" << json_quote(out.response_text);
    if (out.forbidden_step) oss << ",\"forbidden_step_type\":" << json_quote(out.forbidden_step_type);
    if (out.has_structured_output) oss << ",\"structured_output\":" << out.structured_output_json;
    oss << "}\n";
    return oss.str();
}

bool read_file_all(const fs::path& path, std::string& out) {
    std::ifstream ifs(path, std::ios::binary);
    if (!ifs) return false;
    std::ostringstream buf;
    buf << ifs.rdbuf();
    out = buf.str();
    return true;
}

bool write_file_all(const fs::path& path, const std::string& data) {
    std::ofstream ofs(path, std::ios::binary | std::ios::trunc);
    if (!ofs) return false;
    ofs.write(data.data(), static_cast<std::streamsize>(data.size()));
    return static_cast<bool>(ofs);
}

std::string default_agy_bin() {
#ifdef _WIN32
    return "agy.exe";
#else
    return "agy";
#endif
}

std::string make_nonce() {
    const auto now = std::chrono::steady_clock::now().time_since_epoch().count();
    static std::atomic<unsigned long long> counter{0};
    return std::to_string(static_cast<unsigned long long>(now)) + "_" + std::to_string(++counter);
}

int execute_agy_local(const AgyLocalOptions& opts, std::string& result_json, AgyOutcome& out) {
    out = AgyOutcome{};
    out.requested_model = opts.model;
    out.max_output_tokens = opts.max_output_tokens;
    const std::string bin = opts.agy_bin.empty() ? default_agy_bin() : opts.agy_bin;
    std::error_code ec;
    const fs::path base = fs::temp_directory_path(ec);
    if (ec) return 1;
    const std::string nonce = make_nonce();
    const fs::path cfg_dir = base / "hk_arena_agy_native_cfg";
    const fs::path jail_dir = base / "hk_arena_agy_native_jails" / ("jail_" + nonce);
    fs::create_directories(cfg_dir, ec);
    fs::create_directories(jail_dir, ec);
    if (ec || !fs::is_empty(jail_dir, ec)) return 1;
    const fs::path settings_path = cfg_dir / ("settings_" + nonce + ".json");
    if (!write_file_all(settings_path, kSettingsJson)) {
        fs::remove_all(jail_dir, ec);
        return 1;
    }
    std::vector<std::string> argv;
    argv.push_back(bin);
    for (const auto& a : opts.prepend_args) argv.push_back(a);
    argv.push_back("--no-server");
    argv.push_back("--disable-slash-commands");
    argv.push_back("--model");
    argv.push_back(opts.model);
    argv.push_back("--settings");
    argv.push_back(settings_path.u8string());
    if (!opts.schema_file.empty()) {
        argv.push_back("--json-schema");
        argv.push_back(opts.schema_file);
    }
    argv.push_back("--input-format");
    argv.push_back("stream-json");
    argv.push_back("--output-format");
    argv.push_back("stream-json");
    const std::string ndjson = "{\"event\":\"user\",\"message\":{\"content\":" + json_quote(opts.prompt) + "}}\n";
    int rc = spawn_agy_native(argv, jail_dir, ndjson, out);
    if (rc == 0 && (out.served_model.empty() || out.served_model != out.requested_model)) {
        out.status = "SERVED_MODEL_MISMATCH";
        rc = 4;
    } else if (rc == 0 && opts.max_output_tokens && (!out.output_tokens || *out.output_tokens < 0 ||
               *out.output_tokens > *opts.max_output_tokens)) {
        out.status = !out.output_tokens || *out.output_tokens < 0 ? "OUTPUT_UNVERIFIED" : "OUTPUT_CAP_EXCEEDED";
        rc = 5;
    }
    if (rc != 0) {
        out.response_text.clear();
        out.has_structured_output = false;
    }
    fs::remove(settings_path, ec);
    fs::remove_all(jail_dir, ec);
    result_json = build_result_json(out);
    if (!opts.out_file.empty()) write_file_all(opts.out_file, result_json);
    return rc;
}

}  // namespace

bool parse_agy_stream_line(const std::string& line, AgyOutcome& out, double elapsed_ms) {
    if (line.empty()) return true;
    JsonValue root;
    std::string err;
    if (!parse_json_strict(line, root, err) || !root.is_object()) return false;
    std::string ev = get_str(root, "event");
    if (ev.empty()) ev = get_str(root, "type");
    if (ev == "init") {
        if (out.saw_init || out.saw_result) return false;
        out.saw_init = true;
        const JsonValue* sub = unwrap_obj(root, "init");
        std::string cid = get_str(*sub, "conversation_id");
        if (cid.empty()) cid = get_str(root, "conversation_id");
        if (!cid.empty()) out.conversation_id = cid;
        std::string mdl = get_str(*sub, "model");
        if (mdl.find_first_not_of(" \t\r\n") != std::string::npos) out.served_model = mdl;
    } else if (ev == "step_update") {
        const JsonValue* sub = unwrap_obj(root, "step_update", "step");
        std::string cid = get_str(*sub, "conversation_id");
        if (cid.empty()) cid = get_str(root, "conversation_id");
        if (!cid.empty() && out.conversation_id.empty()) out.conversation_id = cid;
        const std::string st = get_str(*sub, "step_type");
        if (st == "agent_response" && !out.has_ttft) {
            out.has_ttft = true;
            out.ttft_ms = elapsed_ms;
        }
        const bool ti = has_non_null(*sub, "tool_info") || has_non_null(root, "tool_info");
        const bool si = has_non_null(*sub, "subagent_info") || has_non_null(root, "subagent_info");
        const bool tn = !get_str(*sub, "tool_name").empty() || !get_str(root, "tool_name").empty();
        if (st == "tool" || st == "subagent" || ti || si || tn) {
            out.forbidden_step = true;
            out.forbidden_step_type = !st.empty() ? st : (si ? "subagent" : "tool");
            out.status = "FORBIDDEN_STEP";
        }
    } else if (ev == "result") {
        if (out.saw_result) return false;
        if (!out.has_ttft) {
            out.has_ttft = true;
            out.ttft_ms = elapsed_ms;
        }
        const JsonValue* sub = unwrap_obj(root, "result");
        out.saw_result = true;
        out.status = get_str(*sub, "status");
        std::string cid = get_str(*sub, "conversation_id");
        if (cid.empty()) cid = get_str(root, "conversation_id");
        if (!cid.empty()) out.conversation_id = cid;
        out.response_text = get_str(*sub, "response");
        if (const JsonValue* so = sub->find("structured_output"); so != nullptr && so->is_object()) {
            out.has_structured_output = true;
            out.structured_output_json = json_dump(*so);
        }
        if (const JsonValue* u = sub->find("usage"); u != nullptr && u->is_object()) {
            out.input_tokens = get_count(*u, "input_tokens", out);
            out.output_tokens = get_count(*u, "output_tokens", out);
            out.thinking_tokens = get_count(*u, "thinking_tokens", out);
            out.cache_read_tokens = get_count(*u, "cache_read_tokens", out);
            out.total_tokens = get_count(*u, "total_tokens", out);
            if ((out.input_tokens && out.cache_read_tokens && *out.cache_read_tokens > *out.input_tokens) ||
                (out.output_tokens && out.thinking_tokens && *out.thinking_tokens > *out.output_tokens))
                out.invalid_usage = true;
        }
    }
    return true;
}

int cmd_agy_local(const std::vector<std::string>& args) {
    AgyLocalOptions opts;
    std::string prompt_file;
    for (std::size_t i = 0; i < args.size(); ++i) {
        const std::string& a = args[i];
        if (a == "--model" && i + 1 < args.size()) opts.model = args[++i];
        else if (a == "--max-output-tokens" && i + 1 < args.size()) {
            const std::string& value = args[++i];
            std::int64_t limit = 0;
            const auto parsed = std::from_chars(value.data(), value.data() + value.size(), limit);
            if (parsed.ec != std::errc() || parsed.ptr != value.data() + value.size() || limit <= 0) return 2;
            opts.max_output_tokens = limit;
        }
        else if (a == "--prompt" && i + 1 < args.size()) { opts.prompt = args[++i]; opts.has_prompt = true; }
        else if (a == "--prompt-file" && i + 1 < args.size()) prompt_file = args[++i];
        else if (a == "--schema-file" && i + 1 < args.size()) opts.schema_file = args[++i];
        else if (a == "--agy-bin" && i + 1 < args.size()) opts.agy_bin = args[++i];
        else if (a == "--out" && i + 1 < args.size()) opts.out_file = args[++i];
        else { std::cerr << "agy-local: invalid or incomplete arg: " << a << "\n"; return 2; }
    }
    if (!prompt_file.empty()) {
        if (opts.has_prompt || !read_file_all(prompt_file, opts.prompt)) return 2;
        opts.has_prompt = true;
    }
    if (!opts.has_prompt) {
        std::cerr << "Usage: native_arena_cli agy-local [--model <slug>] [--max-output-tokens <n>] (--prompt <text> | --prompt-file <utf8.txt>) [--schema-file <schema.json>] [--agy-bin <path>] [--out <result.json>]\n";
        return 2;
    }
    std::string json_out;
    AgyOutcome out;
    const int rc = execute_agy_local(opts, json_out, out);
    std::cout << json_out;
    return rc;
}

int cmd_selftest_mock_agy(const std::vector<std::string>& args) {
    std::string model = "gemini-helium-xhigh";
    for (std::size_t i = 0; i + 1 < args.size(); ++i)
        if (args[i] == "--model") model = args[i + 1];
    std::string line;
    std::getline(std::cin, line);
    if (model != "mock-missing-init") std::cout << "{\"event\":\"init\",\"conversation_id\":\"conv-12345678\",\"init\":{\"model\":" << json_quote(model) << ",\"permission_mode\":\"strict\"}}\n" << std::flush;
    if (model == "mock-tool") {
        std::cout << "{\"event\":\"step_update\",\"step_update\":{\"step_type\":\"tool\",\"tool_info\":{\"name\":\"read_file\"}}}\n" << std::flush;
        std::this_thread::sleep_for(std::chrono::seconds(2));
        return 0;
    }
    if (model == "mock-subagent") {
        std::cout << "{\"event\":\"step_update\",\"step_update\":{\"step_type\":\"agent_response\",\"subagent_info\":{}}}\n" << std::flush;
        std::this_thread::sleep_for(std::chrono::seconds(2));
        return 0;
    }
    std::cout << "{\"event\":\"step_update\",\"step_update\":{\"step_type\":\"agent_response\"}}\n"
              << "{\"event\":\"result\",\"result\":{\"conversation_id\":\"conv-12345678\",\"status\":\"SUCCESS\","
              << "\"response\":\"OK\",\"structured_output\":{\"assistant_message\":\"done\",\"tool_calls\":[]},"
              << "\"usage\":{\"input_tokens\":13239,\"output_tokens\":857,\"thinking_tokens\":800,\"cache_read_tokens\":0,\"total_tokens\":14096}}}\n"
              << std::flush;
    return 0;
}

void run_agy_local_self_test(const std::string& self_exe_path, int& passed, int& failed) {
    auto check = [&](bool cond, const std::string& name) {
        if (cond) { ++passed; std::cout << "[PASS] " << name << "\n"; }
        else { ++failed; std::cerr << "[FAIL] " << name << "\n"; }
    };
    AgyLocalOptions ok_opts;
    ok_opts.agy_bin = self_exe_path;
    ok_opts.prepend_args.push_back("__selftest-mock-agy");
    ok_opts.model = "gemini-helium-xhigh";
    ok_opts.prompt = "hello";
    std::string j;
    AgyOutcome o;
    const int rc_ok = execute_agy_local(ok_opts, j, o);
    check(rc_ok == 0 && o.served_model == "gemini-helium-xhigh" && o.input_tokens == 13239 &&
              o.output_tokens == 857 && o.thinking_tokens == 800 && o.total_tokens == 14096 &&
              o.has_structured_output && o.has_ttft && j.find("\"status\":\"SUCCESS\"") != std::string::npos,
          "agy-local nested v1.6.4 stream-json success + usage + structured_output");
    AgyOutcome bad;
    check(parse_agy_stream_line(R"({"event":"result","usage":{"input_tokens":100,"cache_read_tokens":101}})", bad, 1) &&
          bad.invalid_usage && bad.cache_read_tokens == 101 && !parse_agy_stream_line(R"({"event":"result"})", bad, 2),
          "agy-local flags out-of-range cache and rejects duplicate result");
    AgyLocalOptions capped = ok_opts;
    capped.max_output_tokens = 856;
    check(execute_agy_local(capped, j, o) == 5 && o.output_tokens == 857 && !o.has_structured_output &&
          j.find("\"output_cap_exceeded\":true") != std::string::npos, "agy-local response over limit cannot dispatch tools");
    capped.max_output_tokens = 857;
    check(execute_agy_local(capped, j, o) == 0 && o.has_structured_output &&
          j.find("\"output_cap_exceeded\":false") != std::string::npos, "agy-local accepts output at limit");
    AgyOutcome partial;
    check(parse_agy_stream_line(R"({"event":"result","usage":{"input_tokens":0,"thinking_tokens":0}})", partial, 1) &&
          partial.input_tokens == 0 && partial.thinking_tokens == 0 && !partial.output_tokens && !partial.cache_read_tokens &&
          !partial.total_tokens && build_result_json(partial).find("\"cache_read_tokens\":null") != std::string::npos,
          "agy-local missing usage fields differ from explicit zero");
    AgyLocalOptions missing = ok_opts;
    missing.model = "mock-missing-init";
    check(execute_agy_local(missing, j, o) == 4 && o.served_model.empty() && !o.has_structured_output &&
          j.find("\"served_model\":\"\"") != std::string::npos, "agy-local missing init never inherits requested model");
    AgyLocalOptions tool_opts = ok_opts;
    tool_opts.model = "mock-tool";
    check(execute_agy_local(tool_opts, j, o) == 3 && o.forbidden_step && o.forbidden_step_type == "tool",
          "agy-local kills child and exits 3 on nested tool step_update");
    AgyLocalOptions sub_opts = ok_opts;
    sub_opts.model = "mock-subagent";
    check(execute_agy_local(sub_opts, j, o) == 3 && o.forbidden_step,
          "agy-local kills child and exits 3 on nested subagent_info");
}

}  // namespace native_arena
