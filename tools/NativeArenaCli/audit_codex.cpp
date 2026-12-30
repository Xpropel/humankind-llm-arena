#include "audit_codex.hpp"

#include "audit_request_proof.hpp"
#include "sha256.hpp"
#include <algorithm>
#include <cmath>
#include <fstream>
#include <optional>
#include <set>
#include <string_view>
#ifdef _WIN32
#ifndef NOMINMAX
#define NOMINMAX
#endif
#include <windows.h>
#endif

namespace native_arena {
namespace {
namespace fs = std::filesystem;
using J = JsonValue;
using I = std::int64_t;
using S = std::string;
constexpr char model[] = "gpt-6.3-astra";
constexpr I window = 828400, output_limit = 221616, character_limit = 1048576;
const J& at(const J& obj, const S& key) {
    static const J absent;
    const auto* v = obj.find(key);
    return v ? *v : absent;
}
const S& str(const J& obj, const S& key) { return at(obj, key).str_val; }
struct MissingNumber {};
I num(const J& obj, const S& key) {
    const auto& v = at(obj, key);
    if (!v.is_int()) throw MissingNumber{};
    return v.int_val;
}
bool flag(const J& obj, const S& key, bool expected = true) {
    const auto& v = at(obj, key);
    return v.is_bool() && v.bool_val == expected;
}
bool yes(const J& obj, std::initializer_list<const char*> names) {
    for (auto k : names) if (!flag(obj, k)) return false;
    return true;
}
bool absent(const J& obj, std::initializer_list<const char*> names) {
    for (auto k : names) if (!at(obj, k).is_null()) return false;
    return true;
}
bool nothing(const J& v, bool object = false) {
    return v.is_null() || (object ? v.is_object() && v.obj_val.empty() : v.is_array() && v.arr_val.empty());
}
S digest(const S& bytes) {
    S s = Sha256::hash_string(bytes);
    for (auto& ch : s) if (ch >= 'a' && ch <= 'f') ch = static_cast<char>(ch - 'a' + 'A');
    return s;
}
bool hex(const S& s) { return s.size() == 64 && s.find_first_not_of("0123456789ABCDEF") == S::npos; }
S lower(S s) {
    for (auto& ch : s) if (ch >= 'A' && ch <= 'Z') ch = static_cast<char>(ch - 'A' + 'a');
    return s;
}
bool unique_ascii_keys(const J& obj) {
    std::set<S> names;
    for (const auto& kv : obj.obj_val)
        if (!names.insert(lower(kv.first)).second || !unique_ascii_keys(kv.second)) return false;
    for (const auto& v : obj.arr_val) if (!unique_ascii_keys(v)) return false;
    return true;
}
bool local(const S& s) {
    S t;
    const auto digit = [](char c)->std::optional<int> {
        if (c >= '0' && c <= '9') return c-'0';
        if (c >= 'a' && c <= 'f') return c-'a'+10;
        if (c >= 'A' && c <= 'F') return c-'A'+10;
        return std::nullopt;
    };
    for (size_t i = 0; i < s.size(); ++i) {
        char ch = s[i];
        if (ch == '%' && i+2 < s.size()) {
            auto hi = digit(s[i+1]), lo = digit(s[i+2]);
            if (hi && lo) {
                ch = static_cast<char>(*hi*16 + *lo);
                i += 2;
            }
        }
        if (ch >= 'A' && ch <= 'Z') ch = static_cast<char>(ch - 'A' + 'a');
        if ((ch >= 'a' && ch <= 'z') || (ch >= '0' && ch <= '9')) t += ch;
    }
    return t == "codex" || t.find("gpt63astra") != S::npos || t.find("codexcli") != S::npos;
}
bool route(const J& p) {
    static const std::set<S> keys{"ProviderName","BaseUrl","Model","ReasoningEffort","MaxOutputTokens","Stream",
        "ParallelToolCalls","RequestTimeoutSeconds","MaxRetries","RequireServedModelMatch","PerChunkIdleTimeoutSeconds",
        "ApiKey","AgyCliExecutablePath","ThinkingBudget","Temperature","RequestFields"};
    for (const auto& kv : p.obj_val) if (!keys.count(kv.first)) return false;
    return str(p,"ProviderName") == "codex-cli" && str(p,"BaseUrl") == "http://codex-cli.local/v1" &&
        str(p,"Model") == model && str(p,"ReasoningEffort") == "max" && num(p,"MaxOutputTokens") == output_limit &&
        flag(p,"Stream",false) && yes(p,{"ParallelToolCalls","RequireServedModelMatch"}) &&
        num(p,"RequestTimeoutSeconds") == 1200 && num(p,"MaxRetries") == 1 &&
        (!p.find("PerChunkIdleTimeoutSeconds") || num(p,"PerChunkIdleTimeoutSeconds") == 180) &&
        (at(p,"ApiKey").is_null() || (at(p,"ApiKey").is_string() && str(p,"ApiKey").empty())) &&
        absent(p,{"AgyCliExecutablePath","ThinkingBudget","Temperature","RequestFields"}) && unique_ascii_keys(p);
}

// Match CodexWriteReceipt.Binding exactly. This verifies internal consistency,
// not the identity of an untrusted writer or a remote backend.
bool sealed(const J& r) {
    static constexpr const char* fields[] = {
        "Schema","Provider","Model","Effort","ExitCode","Isolated","Ephemeral","ReadOnly","NoApprovalRequests",
        "ModelContextWindow","OutputLimit","InputTokens","OutputTokens","ReasoningTokens","CachedTokens","TotalTokens",
        "PayloadSha256","SchemaSha256","InputEchoSha256","ThreadSha256","TurnSha256","CliSha256","WritesSha256",
        "WrittenBytes","WrittenLines","AnswerSha256","ReplySha256","AgentAnswers","UsageReports","Reroutes",
        "ThreadBound","TurnBound","Completed","Closed"
    };
    S binding;
    for (auto key : fields) {
        const J& v = at(r,key);
        if (!binding.empty()) binding += '\n';
        if (v.is_int()) binding += std::to_string(v.int_val);
        else if (v.is_bool()) binding += v.bool_val ? "True" : "False";
        else if (v.is_string()) binding += v.str_val;
        else return false;
    }
    return digest(binding) == str(r,"EvidenceSha256") && unique_ascii_keys(r);
}
bool receipt(const J& c, const J& r) {
    const J& usage = at(c,"ProviderUsage");
    const I in = num(r,"InputTokens"), out = num(r,"OutputTokens"), cache = num(r,"CachedTokens"),
        reason = num(r,"ReasoningTokens"), total = num(r,"TotalTokens");
    for (auto k : {"Payload","Schema","Thread","Turn","Cli","Writes","Answer","Reply"})
        if (!hex(str(r,S(k)+"Sha256"))) return false;
    return sealed(r) && yes(r,{"Verified","Isolated","Ephemeral","ReadOnly","NoApprovalRequests",
        "ThreadBound","TurnBound","Completed","Closed"}) && num(r,"Schema") == 1 && num(r,"ExitCode") == 0 &&
        str(r,"Provider") == "codex-cli" && str(r,"Effort") == "max" && str(r,"Model") == model &&
        num(r,"ModelContextWindow") == window && num(r,"OutputLimit") == output_limit &&
        num(r,"WrittenBytes") > 0 && num(r,"WrittenLines") == 4 && num(r,"AgentAnswers") == 1 &&
        num(r,"UsageReports") == 1 && num(r,"Reroutes") == 0 &&
        in > 0 && in <= window && out > 0 && out <= output_limit && in + out == total && total <= window &&
        reason >= 0 && reason <= out && cache >= 0 && cache <= in &&
        str(r,"ThreadSha256") != str(r,"TurnSha256") && str(r,"InputEchoSha256") == str(r,"PayloadSha256") &&
        str(c,"RequestSha256") == str(r,"PayloadSha256") && str(c,"RequestId") == "codex_"+str(r,"TurnSha256") &&
        str(c,"RequestedModel") == model && str(c,"ServedModel") == model && str(c,"ReasoningEffort") == "max" &&
        num(c,"MaxOutputTokens") == output_limit && str(c,"FinalTransportStage") == "CodexCli" &&
        yes(c,{"Succeeded","ParseSucceeded","WireMatches","UsageReported","PromptUsageReported",
               "CompletionUsageReported","CacheUsageReported","ReasoningUsageReported"}) &&
        flag(c,"StreamRequested",false) && num(c,"SseChunkCount") == 0 && flag(c,"OutputCapExceeded",false) &&
        num(c,"HttpStatusCode") == 200 && num(c,"Attempts") == 1 && num(c,"TransportTraceVersion") == 1 &&
        flag(usage,"TotalDerived",false) && at(usage,"Issues").is_array() && at(usage,"Issues").arr_val.empty() &&
        at(usage,"RelayCache").is_null() && str(usage,"Input") == std::to_string(in) &&
        str(usage,"Output") == std::to_string(out) && str(usage,"Total") == std::to_string(total) &&
        str(usage,"Cache") == std::to_string(cache) && str(usage,"Thinking") == std::to_string(reason) &&
        absent(c,{"AgyWrite","RetryNotBeforeUtc"}) && nothing(at(c,"PriorRetries")) &&
        nothing(at(c,"PriorHttpStatuses")) && nothing(at(c,"PriorConnectionFailures"),true) &&
        num(c,"PromptTokens") == in && num(c,"CompletionTokens") == out && num(c,"TotalTokens") == total &&
        num(c,"CachedTokens") == cache && num(c,"ReasoningTokens") == reason;
}

// Inputs are already strict UTF-8. Count .NET UTF-16 code units, including
// both surrogate units for an astral scalar, without changing JSON escapes.
I units(std::string_view s) {
    I n = 0;
    for (unsigned char b : s) n += (b < 0x80 || b >= 0xc0) + (b >= 0xf0);
    return n;
}
I cjk_count(const S& s) {
    I n = 0;
    for (size_t i = 0; i + 2 < s.size(); ++i) {
        const auto b = static_cast<unsigned char>(s[i]);
        if ((b == 0xe4 && static_cast<unsigned char>(s[i+1]) >= 0xb8) || (b >= 0xe5 && b <= 0xe9)) ++n;
    }
    return n;
}
// Read the original top-level array span. Re-serializing the map could
// change escaping, whitespace and field order in the charged tool schema.
bool tool_size(const S& raw, I& output) {
    int depth = 0;
    size_t start = S::npos;
    for (size_t i = 0; i < raw.size(); ++i) {
        if (raw[i] == '"') {
            const size_t first = i;
            while (++i < raw.size() && raw[i] != '"') if (raw[i] == '\\') ++i;
            if (depth == 1 && raw.compare(first,i-first+1,"\"tools\"") == 0) {
                auto pos = raw.find_first_not_of(" \t\r\n",i+1);
                if (pos == S::npos || raw[pos] != ':') continue;
                start = raw.find_first_not_of(" \t\r\n",pos+1);
                if (start == S::npos || raw[start] != '[') return false;
            }
        } else if (raw[i] == '{' || raw[i] == '[') ++depth;
        else if (raw[i] == '}' || raw[i] == ']') {
            if (--depth == 1 && start != S::npos) {
                output = units(std::string_view(raw).substr(start,i-start+1));
                return output > 0;
            }
        }
    }
    return false;
}
struct Contract {
    std::set<S> tools;
    S schema;
    I system = 0, tool_chars = 0, overhead = 0;
    bool required = false, parallel = false;
};
bool contract(const J& c, const J& req, const S& bytes, Contract& plan) {
    if (str(req,"model") != model || str(req,"reasoning_effort") != "max" || num(req,"max_tokens") != output_limit ||
        !flag(req,"stream",false) || !unique_ascii_keys(req)) return false;
    static const std::set<S> keys{"model","reasoning_effort","max_tokens","stream","messages",
                                  "tools","tool_choice","parallel_tool_calls"};
    for (const auto& kv : req.obj_val) if (!keys.count(kv.first)) return false;
    const J* sys = nullptr;
    bool user = false;
    for (const auto& m : at(req,"messages").arr_val) {
        const S& role = str(m,"role");
        const J& rc = at(m,"reasoning_content");
        if (!rc.is_null() && (!rc.is_string() || !rc.str_val.empty())) return false;
        if (role == "system") {
            if (sys || !at(m,"content").is_string()) return false;
            sys = &m;
        } else if (role == "user") user = true;
        else if (role != "developer" && role != "assistant" && role != "tool") return false;
    }
    if (!user || !sys) return false;
    const S& text = str(*sys,"content");
    plan.system = units(text);
    plan.required = str(req,"tool_choice") == "required";
    plan.parallel = flag(req,"parallel_tool_calls");
    S names;
    if (req.find("tools")) {
        const J& tools = at(req,"tools");
        if (tools.arr_val.empty() || (!plan.required && str(req,"tool_choice") != "auto") ||
            !plan.parallel || !flag(c,"ParallelToolCallsWireSent") || !tool_size(bytes,plan.tool_chars)) return false;
        for (const auto& entry : tools.arr_val) {
            const auto& fn = at(entry,"function");
            const S& n = str(fn,"name");
            if (str(entry,"type") != "function" || !at(fn,"parameters").is_object() || n.empty() || n.size() > 128 ||
                n.find_first_not_of("ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789_-") != S::npos ||
                !plan.tools.insert(n).second) return false;
            if (!names.empty()) names += ',';
            names += json_quote(n);
        }
    } else {
        if (!absent(req,{"tool_choice","parallel_tool_calls"}) || flag(c,"ParallelToolCallsWireSent")) return false;
        names = "\"unavailable\"";
    }
    plan.overhead = (plan.system*10+cjk_count(text)*11+29)/30 + (plan.tool_chars*2+4)/5;
    plan.schema = R"({"type":"object","additionalProperties":false,"required":["assistant_message","tool_calls"],"properties":{"assistant_message":{"type":"string")";
    if (plan.required) plan.schema += R"(,"enum":[""])";
    plan.schema += R"(},"tool_calls":{"type":"array","minItems":)";
    plan.schema += plan.required ? "1" : "0";
    plan.schema += R"(,"maxItems":)";
    plan.schema += plan.tools.empty() ? "0" : "64";
    plan.schema += R"(,"items":{"type":"object","additionalProperties":false,"required":["name","arguments_json"],"properties":{"name":{"type":"string","enum":[)";
    plan.schema += names + R"(]},"arguments_json":{"type":"string"}}}}}})";
    return true;
}

const J& profile(const J& cfg, I seat) {
    const auto* p = at(cfg,"EmpireModelOverrides").find(std::to_string(seat));
    return p ? *p : at(cfg,"DefaultModelProfile");
}
// R180 equal-budget runs use a shared input allowance but a local output
// reserve. Derive both from the active seats rather than assuming a lineup.
bool allowance(const J& cfg, const J& c, const J& b, const Contract& plan) {
    const auto& policy = at(cfg,"ContextBudget");
    const auto& seats = at(cfg,"PlayerSeats");
    const I all = num(cfg,"EmpireCount"), seat = num(c,"EmpireIndex");
    const I capacity = num(policy,"ContextWindowTokens"), shared = num(policy,"OutputReserveTokens"),
            minimum = num(policy,"SystemAndToolSchemaReserveTokens");
    const auto& target = at(policy,"TargetContextUtilizationRatio");
    if (!yes(policy,{"EnableHighCapacityPromptBudget","EqualBudgetResearchMode"}) || !flag(policy,"HighContextFullDetailMode",false) ||
        capacity <= 0 || capacity > INT32_MAX || shared < 0 || shared > INT32_MAX || minimum < 0 || minimum > INT32_MAX ||
        !target.is_number() || !at(c,"ConfiguredTargetUtilizationRatio").is_number() ||
        at(c,"ConfiguredTargetUtilizationRatio").as_double() != target.as_double() ||
        num(c,"SystemChars") != plan.system || num(c,"ToolSchemaChars") != plan.tool_chars ||
        num(c,"EstimatedSystemAndToolTokens") != plan.overhead) return false;
    I common = std::max(output_limit,shared);
    bool found = false;
    const auto include = [&](I index) {
        if (index < 0 || index > INT32_MAX) return false;
        const auto maximum = num(profile(cfg,index),"MaxOutputTokens");
        if (maximum <= 0 || maximum > INT32_MAX) return false;
        common = std::max(common,maximum);
        if (index == seat) found = true;
        return true;
    };
    if (seats.is_array() && !seats.arr_val.empty()) {
        for (const auto& e : seats.arr_val) if (!e.is_int() || !include(e.int_val)) return false;
    } else {
        if (!nothing(seats) || all <= 0 || all > 1024) return false;
        for (I i = 0; i < all; ++i) if (!include(i)) return false;
    }
    const auto available = [&](I context, I reserve) {
        const auto ratio = std::clamp(target.as_double(),0.1,0.9);
        return std::min(static_cast<I>(std::floor(static_cast<double>(context)*ratio)),
                        context-reserve-std::max(minimum,plan.overhead));
    };
    const I local_window = std::min(capacity,window);
    I limit = available(capacity,common);
    if (!at(policy,"EqualInputBudgetTokensCap").is_null())
        limit = std::min(limit,num(policy,"EqualInputBudgetTokensCap"));
    return found && limit > 0 && limit == num(b,"InputLimit") && limit <= available(local_window,output_limit) &&
        num(b,"ContextWindow") == local_window && num(c,"ConfiguredContextWindowTokens") == local_window &&
        str(c,"BudgetMode") == "EqualBudgetResearch" && str(b,"Mode") == str(c,"BudgetMode") &&
        num(c,"EffectiveInputTokenCap") == limit && num(c,"EffectiveInputBudgetTokens") == limit &&
        num(c,"EffectiveOutputReserveTokens") == output_limit;
}
bool budget(const J& cfg, const J& c, const S& raw, const Contract& plan) {
    const auto& b = at(c,"BudgetCheck");
    const I limit = num(b,"InputLimit"), input = num(c,"PromptTokens"), count = units(raw);
    const I bytes = static_cast<I>(raw.size()), charged = bytes + 826 + static_cast<I>(plan.schema.size());
    const I estimate = (charged*2+4)/5, context = num(b,"ContextWindow");
    return count <= character_limit && flag(b,"Enforced") && num(b,"CodexInputCharacters") == count &&
        num(b,"CandidateUtf8Bytes") == bytes && num(b,"CodexInputBytes") == charged &&
        str(b,"Estimator") == "CodexInputAndContractUtf8BytesDiv2.5" &&
        absent(b,{"AgyPromptAndSchemaBytes","PreflightViolation","PostflightViolation"}) &&
        num(b,"EstimatedInputTokens") == estimate && num(b,"ActualInput") == input && num(b,"OutputReserve") == output_limit &&
        estimate <= limit && input <= limit && input+output_limit <= context && estimate+output_limit <= context &&
        allowance(cfg,c,b,plan) &&
        num(b,"RemainingInput") == limit-input && num(b,"RemainingWithReserve") == context-output_limit-input &&
        at(b,"InputEstimateError").is_int() && num(b,"InputEstimateError") == input-estimate;
}
bool reply(const J& c, const J& r, const J& response, const Contract& plan) {
    const auto& usage = at(response,"usage");
    const auto& choices = at(response,"choices").arr_val;
    if (!unique_ascii_keys(response) || choices.size() != 1 || str(response,"id") != str(c,"RequestId") ||
        !absent(usage,{"prompt_cache_hit_tokens","total_tokens_derived"}) || str(response,"model") != model || num(usage,"prompt_tokens") != num(r,"InputTokens") ||
        num(usage,"completion_tokens") != num(r,"OutputTokens") || num(usage,"total_tokens") != num(r,"TotalTokens") ||
        num(at(usage,"completion_tokens_details"),"reasoning_tokens") != num(r,"ReasoningTokens") ||
        num(at(usage,"prompt_tokens_details"),"cached_tokens") != num(r,"CachedTokens")) return false;
    const auto& choice = choices.front();
    const auto& msg = at(choice,"message");
    const auto& calls = at(msg,"tool_calls");
    const auto& evidence = at(c,"ReturnedToolDigests");
    const size_t n = calls.arr_val.size();
    if (!calls.is_array() || !evidence.is_array() || n != evidence.arr_val.size() || n > (plan.parallel ? 64u : 1u) ||
        num(choice,"index") != 0 || str(msg,"role") != "assistant" || !at(msg,"content").is_string() ||
        str(choice,"finish_reason") != (n == 0 ? "stop" : "tool_calls") || str(c,"FinishReason") != str(choice,"finish_reason") ||
        (n == 0 && (plan.required || str(msg,"content").find_first_not_of(" \t\r\n") == S::npos)) ||
        (plan.required && !str(msg,"content").empty())) return false;
    for (size_t i = 0; i < n; ++i) {
        const auto& call = calls.arr_val[i];
        const auto& fn = at(call,"function");
        const auto& name = str(fn,"name");
        const auto& args = str(fn,"arguments");
        S err;
        J obj;
        const S id = "call_"+str(r,"TurnSha256").substr(0,20)+"_"+std::to_string(i);
        if (str(call,"id") != id || str(call,"type") != "function" || !plan.tools.count(name) ||
            !parse_json_strict(args,obj,err) || !obj.is_object() || !unique_ascii_keys(obj) ||
            compute_tool_call_digest_upper(id,name,args) != evidence.arr_val[i].str_val) return false;
    }
    return true;
}

S pad(I value, size_t width) {
    S s = std::to_string(value);
    if (s.size() < width) s.insert(0,width-s.size(),'0');
    return s;
}
// Only numeric writer-derived paths reach the filesystem.
S prefix(const J& c) {
    const I turn = num(c,"Turn"), seat = num(c,"EmpireIndex"), call = num(c,"CallIndexWithinTurn"), seq = num(c,"CallSequence");
    if (turn < 0 || seat < 0 || call < 0 || seq <= 0 || turn > INT32_MAX || seat > INT32_MAX || call > INT32_MAX) return {};
    const S root = "turns/turn_"+pad(turn,4)+"/empire_"+std::to_string(seat)+"/call_"+pad(call,2);
    const auto matches = [&](S path, const S& name) {
        std::replace(path.begin(),path.end(),'\\','/');
        return path == name;
    };
    for (const S& key : {root,root+"_seq"+pad(seq,6)}) {
        if (!matches(str(c,"RelativePromptPath"),key+"_prompt.md")) continue;
        if (!at(c,"RelativeRequestPath").is_null() && !matches(str(c,"RelativeRequestPath"),key+"_request.json")) continue;
        return key;
    }
    return {};
}
bool load_object(const fs::path& root, const S& relative, S& raw, J& value, bool request = false) {
    std::error_code ec;
    fs::path path = root;
    for (const auto& part : fs::path(relative)) {
        path /= part;
        if (fs::is_symlink(fs::symlink_status(path,ec)) || ec) return false;
#ifdef _WIN32
        const DWORD attr = GetFileAttributesW(path.c_str());
        if (attr == INVALID_FILE_ATTRIBUTES || (attr & FILE_ATTRIBUTE_REPARSE_POINT)) return false;
#endif
    }
    if (!fs::is_regular_file(path,ec) || ec) return false;
    if (request && (fs::file_size(path,ec) > 3u*character_limit || ec)) return false;
    std::ifstream input(path,std::ios::binary);
    if (!input) return false;
    raw.assign(std::istreambuf_iterator<char>(input),std::istreambuf_iterator<char>());
    S error;
    return !input.bad() && !raw.empty() && (!request || (raw.front() == '{' && raw.back() == '}')) &&
        is_valid_utf8(raw,error) && parse_json_strict(raw,value,error) && value.is_object();
}
const char* verify(const fs::path& dir, const J& cfg, const J& c, const J& p) {
    const char* stage = "ROUTE";
    try {
        const J& r = at(c,"CodexWrite");
        if (!route(p) || !unique_ascii_keys(c)) return stage;
        stage = "RECEIPT";
        if (!receipt(c,r)) return stage;
        stage = "BINDING";
        const S path = prefix(c);
        S raw;
        J req, meta, response;
        if (path.empty() || !load_object(dir,path+"_meta.json",raw,meta) ||
            serialize_json_canonical(meta) != serialize_json_canonical(c)) return stage;
        stage = "REQUEST";
        Contract plan;
        if (!load_object(dir,path+"_request.json",raw,req,true) || num(r,"WrittenBytes") <= static_cast<I>(raw.size()) ||
            digest(raw) != str(r,"PayloadSha256") || !contract(c,req,raw,plan) || digest(plan.schema) != str(r,"SchemaSha256"))
            return stage;
        stage = "BUDGET";
        if (!budget(cfg,c,raw,plan)) return stage;
        stage = "REPLY";
        if (!load_object(dir,path+"_raw_response.json",raw,response) || digest(raw) != str(r,"ReplySha256") ||
            !reply(c,r,response,plan)) return stage;
        return nullptr;
    } catch (const MissingNumber&) {
        return stage;
    }
}
}  // namespace

bool has_codex_marker(const JsonValue& c) {
    return local(str(c,"RequestedModel")) || local(str(c,"ServedModel")) || !at(c,"CodexWrite").is_null() ||
        lower(str(c,"FinalTransportStage")) == "codexcli" || (str(c,"RequestId").rfind("codex_",0) == 0 && hex(str(c,"RequestId").substr(6))) ||
        !absent(at(c,"BudgetCheck"),{"CodexInputBytes","CodexInputCharacters"});
}
void audit_codex_rows(const fs::path& dir, const std::vector<JsonValue>& rows,
                      std::vector<AuditExtraFailure>& failures) {
    J manifest;
    S raw;
    const bool loaded = load_object(dir,"match_manifest.json",raw,manifest);
    const auto& cfg = at(manifest,"RedactedConfig");
    std::set<S> threads, turns;
    std::map<I,size_t> sequences;
    for (const auto& c : rows) {
        const auto& sequence = at(c,"CallSequence");
        if (sequence.is_int()) ++sequences[sequence.int_val];
    }
    for (size_t i = 0; i < rows.size(); ++i) {
        const auto& c = rows[i];
        const auto& seat = at(c,"EmpireIndex");
        const auto& p = seat.is_int() ? profile(cfg,seat.int_val) : at(cfg,"DefaultModelProfile");
        if (!has_codex_marker(c) && !local(str(p,"ProviderName")) && !local(str(p,"Model")) && !local(str(p,"BaseUrl"))) continue;
        const auto& r = at(c,"CodexWrite");
        const char* issue = loaded ? verify(dir,cfg,c,p) : "MANIFEST";
        if (!issue && (sequences[num(c,"CallSequence")] != 1 || !threads.insert(str(r,"ThreadSha256")).second ||
            !turns.insert(str(r,"TurnSha256")).second)) issue = "REPLAY";
        if (issue) failures.push_back({S("LLM_CODEX_")+issue,"llm_calls.jsonl:"+std::to_string(i+1)});
    }
}
}  // namespace native_arena
