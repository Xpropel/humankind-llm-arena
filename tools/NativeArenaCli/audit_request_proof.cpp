#include "audit_codex.hpp"
#include "audit_request_proof.hpp"

#include "audit_scoreboard_manifest.hpp"
#include "secret_scan.hpp"
#include "sha256.hpp"

#include <algorithm>
#include <cctype>
#include <fstream>
#include <map>
#include <set>
#include <sstream>

namespace native_arena {
namespace {

namespace fs = std::filesystem;

bool is_ne_str(const JsonValue* v) {
    if (v == nullptr || !v->is_string()) return false;
    for (char c : v->str_val) {
        if (!std::isspace(static_cast<unsigned char>(c))) return true;
    }
    return false;
}

bool is_hex64_any(const std::string& s) {
    if (s.size() != 64u) return false;
    for (char c : s) {
        if (!std::isxdigit(static_cast<unsigned char>(c))) return false;
    }
    return true;
}

bool is_hex64_upper(const std::string& s) {
    if (s.size() != 64u) return false;
    for (char c : s) {
        const bool ok = (c >= '0' && c <= '9') || (c >= 'A' && c <= 'F');
        if (!ok) return false;
    }
    return true;
}

std::string to_upper_ascii(const std::string& s) {
    std::string out = s;
    for (char& c : out) c = static_cast<char>(std::toupper(static_cast<unsigned char>(c)));
    return out;
}

std::string sha256_upper(const std::string& s) {
    return to_upper_ascii(Sha256::hash_string(s));
}

std::string norm_slashes(const std::string& rel) {
    std::string out = rel;
    for (std::size_t i = 0u; i < rel.size(); ++i) if (rel[i] == '\\') out[i] = '/';
    return out;
}

bool is_safe_rel(const std::string& rel) {
    if (rel.empty() || rel.front() == '/' || rel.front() == '\\' ||
        rel.find(':') != std::string::npos || rel.find('\0') != std::string::npos) return false;
    std::size_t start = 0u;
    while (start <= rel.size()) {
        const std::size_t sep = std::min(rel.find('/', start), rel.find('\\', start));
        const std::string part = (sep == std::string::npos) ? rel.substr(start) : rel.substr(start, sep - start);
        if (part.empty() || part == "." || part == "..") return false;
        if (sep == std::string::npos) break;
        start = sep + 1u;
    }
    return true;
}

bool read_bytes_no_symlink(const fs::path& p, std::string& out_bytes) {
    std::error_code ec;
    const fs::file_status st = fs::symlink_status(p, ec);
    if (ec || !fs::is_regular_file(st) || fs::is_symlink(st)) return false;
    std::ifstream in(p, std::ios::binary);
    if (!in.is_open()) return false;
    std::ostringstream ss;
    ss << in.rdbuf();
    if (in.bad()) return false;
    out_bytes = ss.str();
    return true;
}

std::string pad4_u(std::int64_t t) {
    std::string s = std::to_string(t);
    while (s.size() < 4u) s.insert(s.begin(), '0');
    return s;
}

bool replace_suffix(std::string& s, const std::string& old_suf, const std::string& new_suf) {
    if (s.size() >= old_suf.size() && s.compare(s.size() - old_suf.size(), old_suf.size(), old_suf) == 0) {
        s.replace(s.size() - old_suf.size(), old_suf.size(), new_suf);
        return true;
    }
    return false;
}

bool is_ready_row_rp(const JsonValue& row) {
    const JsonValue* at = row.find("ActionType");
    const JsonValue* ot = row.find("OrderType");
    const JsonValue* ph = row.find("PhaseKind");
    const std::string ats = (at != nullptr && at->is_string()) ? at->str_val : "";
    const std::string ots = (ot != nullptr && ot->is_string()) ? ot->str_val : "";
    const std::string phs = (ph != nullptr && ph->is_string()) ? ph->str_val : "";
    return ats == "end_turn" || ats == "EndTurnReady" || ots == "OrderEmpireReady" ||
           ots == "OrderEndTurn" || phs == "BarrierRelease";
}

bool parse_raw_tool_digests(const JsonValue& raw_doc,
                          std::map<std::string, int>& out_counts,
                          std::size_t& out_total,
                          std::string& out_err) {
    out_counts.clear();
    out_total = 0u;
    const JsonValue* choices = raw_doc.find("choices");
    if (choices == nullptr || !choices->is_array() || choices->arr_val.empty()) return true;
    const JsonValue& c0 = choices->arr_val[0u];
    if (!c0.is_object()) { out_err = "choices[0] must be an object"; return false; }
    const JsonValue* msg = c0.find("message");
    if (msg == nullptr || !msg->is_object()) return true;
    const JsonValue* tcs = msg->find("tool_calls");
    if (tcs == nullptr || tcs->is_null()) return true;
    if (!tcs->is_array()) { out_err = "choices[0].message.tool_calls must be an array"; return false; }
    for (const auto& tc : tcs->arr_val) {
        if (!tc.is_object()) { out_err = "tool_call entry must be an object"; return false; }
        const JsonValue* id_n = tc.find("id");
        const JsonValue* fn_n = tc.find("function");
        if (!fn_n || !fn_n->is_object()) { out_err = "tool_call missing function object"; return false; }
        const JsonValue* name_n = fn_n->find("name");
        const JsonValue* args_n = fn_n->find("arguments");
        const std::string id_s = (id_n != nullptr && id_n->is_string()) ? id_n->str_val : "";
        const std::string name_s = (name_n != nullptr && name_n->is_string()) ? name_n->str_val : "";
        const std::string args_s = (args_n != nullptr && args_n->is_string()) ? args_n->str_val : "";
        ++out_counts[compute_tool_call_digest_upper(id_s, name_s, args_s)];
        ++out_total;
    }
    return true;
}

bool same_int_field(const JsonValue& a, const JsonValue& b, const char* key) {
    const JsonValue* va = a.find(key);
    const JsonValue* vb = b.find(key);
    return va != nullptr && vb != nullptr && va->is_int() && vb->is_int() && va->int_val == vb->int_val;
}

bool same_str_field(const JsonValue& a, const JsonValue& b, const char* key) {
    const JsonValue* va = a.find(key);
    const JsonValue* vb = b.find(key);
    return va != nullptr && vb != nullptr && va->is_string() && vb->is_string() && va->str_val == vb->str_val;
}

bool is_partial_batch_stopped_early(const JsonValue& t, std::int64_t or_val) {
    const JsonValue* pv = t.find("PendingVerification");
    const JsonValue* err = t.find("ErrorCode");
    if (pv == nullptr || !pv->is_bool() || pv->bool_val || !is_ne_str(err) || err->str_val == "PendingOrUnverified") return false;
    const JsonValue* tn = t.find("ToolName");
    const JsonValue* args = t.find("ArgumentsJson");
    if (tn == nullptr || !tn->is_string() || args == nullptr || !args->is_string()) return false;
    JsonValue adoc;
    std::string aerr;
    if (!parse_json_strict(args->str_val, adoc, aerr) || !adoc.is_object()) return false;
    const JsonValue* op = adoc.find("op");
    if (op == nullptr || !op->is_string() || op->str_val != "add") return false;
    const JsonValue* arr = (tn->str_val == "research_queue") ? adoc.find("techs") :
                           (tn->str_val == "city_queue") ? adoc.find("items") : nullptr;
    return arr != nullptr && arr->is_array() && static_cast<std::int64_t>(arr->arr_val.size()) > or_val;
}

}  // namespace

std::string compute_tool_call_digest_upper(const std::string& tool_call_id,
                                           const std::string& tool_name,
                                           const std::string& arguments_json) {
    return sha256_upper(sha256_upper(tool_call_id) + sha256_upper(tool_name) + sha256_upper(arguments_json));
}

bool has_request_proof_schema(const fs::path&,
                              const std::vector<JsonValue>& llm_rows,
                              const JsonValue* manifest_doc,
                              bool has_manifest) {
    if (has_manifest && manifest_doc != nullptr && manifest_doc->find("TotalToolCalls") != nullptr) return true;
    for (const auto& r : llm_rows) {
        if (r.find("RelativePromptPath") != nullptr || r.find("RelativeRequestPath") != nullptr ||
            r.find("RequestSha256") != nullptr || r.find("ReturnedToolDigests") != nullptr) {
            return true;
        }
    }
    return false;
}

void audit_request_and_raw_response_proof(const fs::path& run_dir,
                                          const std::vector<JsonValue>& llm_rows,
                                          const std::vector<JsonValue>& aa_rows,
                                          bool aa_loaded,
                                          std::vector<AuditExtraFailure>& failures) {
    std::set<std::int64_t> seqs_with_orders;
    if (aa_loaded) {
        std::error_code ec;
        const fs::path tc_path = run_dir / "tool_calls.jsonl";
        if (fs::exists(fs::symlink_status(tc_path, ec))) {
            std::vector<JsonValue> tc_rows;
            std::vector<AuditExtraFailure> ignored;
            if (parse_jsonl_strict_file(tc_path, "TOOL_CALLS", tc_rows, ignored)) {
                for (const auto& t : tc_rows) {
                    const JsonValue* ps = t.find("ProviderCallSequence");
                    const JsonValue* orows = t.find("OrderRows");
                    if (ps != nullptr && ps->is_int() && ps->int_val >= 1 &&
                        orows != nullptr && orows->is_int() && orows->int_val > 0) {
                        seqs_with_orders.insert(ps->int_val);
                    }
                }
            }
        }
        (void)aa_rows;
    }

    for (std::size_t i = 0u; i < llm_rows.size(); ++i) {
        const JsonValue& row = llm_rows[i];
        const std::string loc = "llm_calls.jsonl:" + std::to_string(i + 1u);
        const JsonValue* turn_n = row.find("Turn");
        const JsonValue* seat_n = row.find("EmpireIndex");
        const JsonValue* seq_n = row.find("CallSequence");
        const bool has_ts = (turn_n != nullptr && turn_n->is_int() && turn_n->int_val >= 0 &&
                             seat_n != nullptr && seat_n->is_int() && seat_n->int_val >= 0);

        // 1. Token arithmetic sanity (Prompt + Completion [+ Reasoning] == Total).
        const JsonValue* pt_n = row.find("PromptTokens");
        const JsonValue* ct_n = row.find("CompletionTokens");
        const JsonValue* rt_n = row.find("ReasoningTokens");
        const JsonValue* tt_n = row.find("TotalTokens");
        // Respect the writer's Int32 fields before adding them in an Int64.
        // audit_record_token_counts reports the field error on an out-of-range value.
        auto count_ok = [](const JsonValue* v) {
            return v && v->is_int() && v->int_val >= 0 && v->int_val <= 2147483647;
        };
        if (count_ok(pt_n) && count_ok(ct_n) && count_ok(tt_n)) {
            const std::int64_t sum_base = pt_n->int_val + ct_n->int_val;
            const std::int64_t sum_with_reas = count_ok(rt_n) ? (sum_base + rt_n->int_val) : sum_base;
            if (tt_n->int_val != sum_base && (has_codex_marker(row) || tt_n->int_val != sum_with_reas)) {
                failures.push_back({"LLM_TOKEN_TOTAL_MISMATCH",
                                    loc + " TotalTokens=" + std::to_string(tt_n->int_val) +
                                        " expected=" + std::to_string(sum_base)});
            }
        }

        // 2. ReturnedToolDigests presence + CommandCount consistency.
        const JsonValue* rtd_n = row.find("ReturnedToolDigests");
        std::map<std::string, int> declared_digests;
        std::size_t declared_count = 0u;
        bool has_rtd = false;
        if (rtd_n == nullptr || !rtd_n->is_array()) {
            failures.push_back({"LLM_RETURNED_TOOL_DIGESTS_MISSING", loc + " missing ReturnedToolDigests array"});
        } else {
            has_rtd = true;
            for (const auto& dn : rtd_n->arr_val) {
                if (!dn.is_string() || !is_hex64_upper(dn.str_val)) {
                    failures.push_back({"LLM_RETURNED_TOOL_DIGESTS_INVALID", loc + " ReturnedToolDigests entry must be uppercase hex64"});
                } else {
                    ++declared_digests[dn.str_val];
                    ++declared_count;
                }
            }
        }
        const JsonValue* cc_n = row.find("CommandCount");
        if (has_rtd && cc_n != nullptr) {
            if (!cc_n->is_int() || cc_n->int_val < 0) {
                failures.push_back({"LLM_COMMAND_COUNT_MISMATCH", loc + " invalid CommandCount"});
            } else if (static_cast<std::size_t>(cc_n->int_val) > declared_count) {
                failures.push_back({"LLM_COMMAND_COUNT_MISMATCH", loc + " CommandCount exceeds ReturnedToolDigests"});
            } else if (cc_n->int_val == 0 && declared_count > 0u &&
                       seq_n != nullptr && seq_n->is_int() && seqs_with_orders.count(seq_n->int_val) > 0u) {
                failures.push_back({"LLM_COMMAND_COUNT_MISMATCH", loc + " CommandCount=0 despite emitted order rows"});
            }
        }

        // 3. Mandatory RequestSha256 & safe seat/turn request path.
        const JsonValue* sha_n = row.find("RequestSha256");
        std::string req_rel;
        if (const JsonValue* rr = row.find("RelativeRequestPath"); is_ne_str(rr)) {
            req_rel = norm_slashes(rr->str_val);
        } else if (const JsonValue* rp = row.find("RelativePromptPath"); is_ne_str(rp)) {
            req_rel = norm_slashes(rp->str_val);
            if (!replace_suffix(req_rel, "_prompt.md", "_request.json")) {
                req_rel.clear();
            }
        }
        if (req_rel.empty() || !is_safe_rel(req_rel)) {
            failures.push_back({"LLM_REQUEST_BODY_MISSING", loc + " missing safe request path"});
            continue;
        }
        if (has_ts) {
            const std::string exp_prefix = "turns/turn_" + pad4_u(turn_n->int_val) +
                                           "/empire_" + std::to_string(seat_n->int_val) + "/";
            if (req_rel.compare(0u, exp_prefix.size(), exp_prefix) != 0) {
                failures.push_back({"LLM_REQUEST_PATH_SEAT_MISMATCH",
                                    loc + " path " + req_rel + " does not match " + exp_prefix});
            }
        }
        if (sha_n == nullptr || sha_n->is_null()) {
            failures.push_back({"LLM_REQUEST_DIGEST_MISSING", loc + " missing RequestSha256"});
        } else if (!is_ne_str(sha_n) || !is_hex64_any(sha_n->str_val)) {
            failures.push_back({"LLM_REQUEST_DIGEST_MISMATCH", loc + " invalid RequestSha256 format"});
        }

        std::string req_raw;
        if (!read_bytes_no_symlink(run_dir / utf8_to_path_portable(req_rel), req_raw)) {
            failures.push_back({"LLM_REQUEST_BODY_MISSING", loc + " missing or symlinked " + req_rel});
        } else {
            if (sha_n != nullptr && is_ne_str(sha_n) && is_hex64_any(sha_n->str_val)) {
                const std::string got = Sha256::hash_string(req_raw);
                if (to_lower_ascii(sha_n->str_val) != got) {
                    failures.push_back({"LLM_REQUEST_DIGEST_MISMATCH", loc + " SHA-256 differs from " + req_rel});
                }
            }
            JsonValue req_doc;
            std::string jerr;
            if (!parse_json_strict(req_raw, req_doc, jerr) || !req_doc.is_object()) {
                failures.push_back({"LLM_REQUEST_BODY_INVALID", loc + " invalid JSON in " + req_rel});
            } else {
                const JsonValue* rm = req_doc.find("model");
                const JsonValue* lm = row.find("RequestedModel");
                if (lm != nullptr && lm->is_string() && (rm == nullptr || !rm->is_string() || rm->str_val != lm->str_val)) {
                    failures.push_back({"LLM_REQUEST_MODEL_MISMATCH", loc + " request model differs from RequestedModel"});
                }
                const JsonValue* st = req_doc.find("stream");
                if (st == nullptr || !st->is_bool() || st->bool_val) {
                    failures.push_back({"LLM_REQUEST_STREAM_INVALID", loc + " request stream must be false"});
                }
                const JsonValue* cap = row.find("MaxOutputTokens");
                if (cap != nullptr && cap->is_int() && cap->int_val > 0) {
                    const JsonValue* mt = req_doc.find("max_tokens");
                    if (mt == nullptr) mt = req_doc.find("max_completion_tokens");
                    if (mt == nullptr || !mt->is_int() || mt->int_val != cap->int_val) {
                        failures.push_back({"LLM_REQUEST_TOKEN_CAP_MISMATCH", loc + " request max_tokens differs from MaxOutputTokens"});
                    }
                }
                const JsonValue* msgs = req_doc.find("messages");
                bool has_user_msg = false;
                if (msgs != nullptr && msgs->is_array()) {
                    for (const auto& m : msgs->arr_val) {
                        const JsonValue* role = m.is_object() ? m.find("role") : nullptr;
                        if (role != nullptr && role->is_string() && role->str_val == "user") { has_user_msg = true; break; }
                    }
                }
                if (!has_user_msg) failures.push_back({"LLM_REQUEST_MISSING_USER_MESSAGE", loc + " request messages missing role=user"});
            }
        }

        // 4. Optional *_meta.json cross-check (if present).
        std::string meta_rel = req_rel;
        if (replace_suffix(meta_rel, "_request.json", "_meta.json")) {
            std::string meta_raw;
            if (read_bytes_no_symlink(run_dir / utf8_to_path_portable(meta_rel), meta_raw)) {
                JsonValue meta_doc;
                std::string merr;
                if (parse_json_strict(meta_raw, meta_doc, merr) && meta_doc.is_object()) {
                    if (has_ts && (!same_int_field(meta_doc, row, "Turn") || !same_int_field(meta_doc, row, "EmpireIndex"))) {
                        failures.push_back({"LLM_META_MISMATCH", loc + " meta Turn/EmpireIndex differs from llm_calls"});
                    }
                    if (seq_n != nullptr && seq_n->is_int() && meta_doc.find("CallSequence") != nullptr &&
                        !same_int_field(meta_doc, row, "CallSequence")) {
                        failures.push_back({"LLM_META_MISMATCH", loc + " meta CallSequence differs from llm_calls"});
                    }
                }
            }
        }

        // 5. Mandatory *_raw_response.json verification for HTTP 200 rows.
        const JsonValue* http_n = row.find("HttpStatusCode");
        if (http_n != nullptr && http_n->is_int() && http_n->int_val == 200) {
            std::string raw_rel = req_rel;
            if (!replace_suffix(raw_rel, "_request.json", "_raw_response.json")) {
                failures.push_back({"LLM_RAW_RESPONSE_MISSING", loc + " cannot derive raw_response path"});
                continue;
            }
            std::string raw_bytes;
            if (!read_bytes_no_symlink(run_dir / utf8_to_path_portable(raw_rel), raw_bytes)) {
                failures.push_back({"LLM_RAW_RESPONSE_MISSING", loc + " missing or symlinked " + raw_rel});
                continue;
            }
            JsonValue raw_doc;
            std::string rerr;
            if (!parse_json_strict(raw_bytes, raw_doc, rerr) || !raw_doc.is_object()) {
                failures.push_back({"LLM_RAW_RESPONSE_INVALID", loc + " invalid JSON in " + raw_rel});
                continue;
            }
            const JsonValue* srv_m = row.find("ServedModel");
            const JsonValue* raw_m = raw_doc.find("model");
            if (is_ne_str(srv_m) && (raw_m == nullptr || !raw_m->is_string() || raw_m->str_val != srv_m->str_val)) {
                failures.push_back({"LLM_RAW_MODEL_MISMATCH", loc + " raw response model differs from ServedModel"});
            }
            if (has_rtd) {
                std::map<std::string, int> raw_digests;
                std::size_t raw_total = 0u;
                std::string tc_err;
                if (!parse_raw_tool_digests(raw_doc, raw_digests, raw_total, tc_err)) {
                    failures.push_back({"LLM_RAW_TOOL_DIGEST_MISMATCH", loc + " " + tc_err});
                } else if (raw_total != declared_count || raw_digests != declared_digests) {
                    failures.push_back({"LLM_RAW_TOOL_DIGEST_MISMATCH",
                                        loc + " raw tool_calls digest multiset disagrees with ReturnedToolDigests"});
                }
            }
        }
    }
}

void audit_tool_call_seq_binding_only(const fs::path& run_dir,
                                      const std::vector<JsonValue>& llm_rows,
                                      std::vector<AuditExtraFailure>& failures) {
    std::error_code ec;
    const fs::path tc_path = run_dir / "tool_calls.jsonl";
    if (!fs::exists(fs::symlink_status(tc_path, ec))) return;
    std::vector<JsonValue> tc_rows;
    if (!parse_jsonl_strict_file(tc_path, "TOOL_CALLS", tc_rows, failures)) return;
    std::map<std::int64_t, const JsonValue*> by_seq;
    for (const auto& r : llm_rows) {
        const JsonValue* seq = r.find("CallSequence");
        if (seq != nullptr && seq->is_int() && seq->int_val >= 1) by_seq.emplace(seq->int_val, &r);
    }
    for (std::size_t i = 0u; i < tc_rows.size(); ++i) {
        const JsonValue& t = tc_rows[i];
        const std::string loc = "tool_calls.jsonl:" + std::to_string(i + 1u);
        const JsonValue* pseq = t.find("ProviderCallSequence");
        if (pseq == nullptr) continue;
        if (!pseq->is_int() || pseq->int_val < 1) { failures.push_back({"TOOL_CALL_LLM_BINDING_MISMATCH", loc + " invalid ProviderCallSequence"}); continue; }
        const auto it = by_seq.find(pseq->int_val);
        if (it == by_seq.end()) { failures.push_back({"TOOL_CALL_LLM_BINDING_MISMATCH", loc + " references missing CallSequence"}); continue; }
        const JsonValue& llm = *it->second;
        const bool ok = same_int_field(t, llm, "Turn") && same_int_field(t, llm, "EmpireIndex") &&
                        (t.find("Round") == nullptr || llm.find("Round") == nullptr || same_int_field(t, llm, "Round"));
        if (!ok) failures.push_back({"TOOL_CALL_LLM_BINDING_MISMATCH", loc + " Turn/Seat/Round disagrees with CallSequence"});
    }
}

void audit_tool_calls_and_ledger_binding(const fs::path& run_dir,
                                         const std::vector<JsonValue>& llm_rows,
                                         const std::vector<JsonValue>& aa_rows,
                                         bool aa_loaded,
                                         const JsonValue* manifest_doc,
                                         bool has_manifest,
                                         std::vector<AuditExtraFailure>& failures,
                                         std::vector<JsonValue>* bound_tools) {
    const std::size_t prior = failures.size();
    struct SeqSlot {
        const JsonValue* call = nullptr;
        std::map<std::string, int> remaining_digests;
        std::int64_t remaining_total = 0;
    };
    std::map<std::int64_t, SeqSlot> by_seq;
    bool any_expected_tools = false;
    for (const auto& r : llm_rows) {
        const JsonValue* seq = r.find("CallSequence");
        if (seq == nullptr || !seq->is_int() || seq->int_val < 1) continue;
        SeqSlot slot;
        slot.call = &r;
        const JsonValue* rtd = r.find("ReturnedToolDigests");
        if (rtd != nullptr && rtd->is_array()) {
            for (const auto& d : rtd->arr_val) {
                if (d.is_string() && is_hex64_upper(d.str_val)) {
                    ++slot.remaining_digests[d.str_val];
                    ++slot.remaining_total;
                    any_expected_tools = true;
                }
            }
        }
        by_seq.emplace(seq->int_val, std::move(slot));
    }

    std::error_code ec;
    const fs::path tc_path = run_dir / "tool_calls.jsonl";
    const bool tc_exists = fs::exists(fs::symlink_status(tc_path, ec));
    std::vector<JsonValue> tc_rows;
    bool tc_loaded = false;
    if (!tc_exists) {
        if (any_expected_tools) {
            failures.push_back({"TOOL_CALLS_MISSING", "tool_calls.jsonl missing despite ReturnedToolDigests"});
        }
    } else {
        tc_loaded = parse_jsonl_strict_file(tc_path, "TOOL_CALLS", tc_rows, failures);
    }
    // Group non-ready action_audit.jsonl rows by ReceiptId.
    std::map<std::string, std::vector<const JsonValue*>> aa_by_rid;
    if (aa_loaded) {
        for (const auto& a : aa_rows) {
            if (is_ready_row_rp(a)) continue;
            const JsonValue* rid = a.find("ReceiptId");
            if (is_ne_str(rid)) aa_by_rid[rid->str_val].push_back(&a);
        }
    }
    std::set<std::string> claimed_rids;

    if (tc_loaded) {
        for (std::size_t i = 0u; i < tc_rows.size(); ++i) {
            const JsonValue& t = tc_rows[i];
            const std::string loc = "tool_calls.jsonl:" + std::to_string(i + 1u);
            const JsonValue* pseq = t.find("ProviderCallSequence");
            if (pseq == nullptr || !pseq->is_int() || pseq->int_val < 1) {
                failures.push_back({"TOOL_CALL_LLM_BINDING_MISMATCH", loc + " missing or invalid ProviderCallSequence"});
                continue;
            }
            const auto it = by_seq.find(pseq->int_val);
            if (it == by_seq.end()) {
                failures.push_back({"TOOL_CALL_LLM_BINDING_MISMATCH", loc + " references missing CallSequence"});
                continue;
            }
            SeqSlot& slot = it->second;
            const JsonValue& llm = *slot.call;
            const JsonValue* l_succ = llm.find("Succeeded");
            const JsonValue* l_parse = llm.find("ParseSucceeded");
            const JsonValue* t_succ = t.find("Succeeded");
            const bool meta_match = same_int_field(t, llm, "Turn") &&
                                    same_int_field(t, llm, "EmpireIndex") &&
                                    same_int_field(t, llm, "Round");
            if (!meta_match || l_succ == nullptr || !l_succ->is_bool() || !l_succ->bool_val ||
                (t_succ != nullptr && t_succ->is_bool() && t_succ->bool_val &&
                 (l_parse == nullptr || !l_parse->is_bool() || !l_parse->bool_val)))
                failures.push_back({"TOOL_CALL_LLM_BINDING_MISMATCH", loc + " disagrees with CallSequence metadata or status"});
            const JsonValue* tid = t.find("ToolCallId");
            const JsonValue* tn = t.find("ToolName");
            const JsonValue* args = t.find("ArgumentsJson");
            if (!tid || !tid->is_string() || !tn || !tn->is_string() || !args || !args->is_string()) {
                failures.push_back({"TOOL_CALL_DIGEST_MISMATCH", loc + " missing ToolCallId/ToolName/ArgumentsJson"});
            } else {
                const auto dit = slot.remaining_digests.find(compute_tool_call_digest_upper(tid->str_val, tn->str_val, args->str_val));
                if (dit == slot.remaining_digests.end() || dit->second <= 0) failures.push_back({"TOOL_CALL_DIGEST_MISMATCH", loc + " digest missing from or duplicated in ReturnedToolDigests"});
                else { --dit->second; --slot.remaining_total; }
            }
            const JsonValue* va = t.find("VerifiedActions");
            std::int64_t va_val = 0;
            const bool has_va = (va != nullptr);
            if (has_va) { if (!va->is_int() || va->int_val < 0) failures.push_back({"TOOL_CALL_VERIFIED_ACTIONS_INVALID", loc + " VerifiedActions must be integer >= 0"}); else va_val = va->int_val; }
            const JsonValue* is_gate_n = t.find("IsEndTurnGate");
            const bool is_gate = (is_gate_n != nullptr && is_gate_n->is_bool() && is_gate_n->bool_val);
            const JsonValue* rid_n = t.find("ReceiptId");
            const JsonValue* or_n = t.find("OrderRows");
            const std::string rid_s = is_ne_str(rid_n) ? rid_n->str_val : "";
            const bool has_or = (or_n != nullptr && !or_n->is_null());
            if (has_or && (!or_n->is_int() || or_n->int_val < 0)) { failures.push_back({"TOOL_CALL_RECEIPT_MISMATCH", loc + " invalid OrderRows"}); continue; }
            const std::int64_t or_val = has_or ? or_n->int_val : 0;
            if (is_gate) { if (!rid_s.empty() || or_val != 0 || va_val != 0) failures.push_back({"TOOL_CALL_RECEIPT_MISMATCH", loc + " end_turn gate claimed order rows"}); continue; }
            if ((!has_or || or_val == 0) && rid_s.empty()) { if (va_val != 0) failures.push_back({"TOOL_CALL_RECEIPT_MISMATCH", loc + " OrderRows=0 with VerifiedActions>0"}); continue; }
            if (!aa_loaded || (!has_or && rid_s.empty())) continue;
            if (rid_s.empty() || !claimed_rids.insert(rid_s).second || !has_or || or_val < 1) { failures.push_back({"TOOL_CALL_RECEIPT_MISMATCH", loc + " missing, zero-count, or reused ReceiptId"}); continue; }
            const auto git = aa_by_rid.find(rid_s);
            if (git == aa_by_rid.end() || static_cast<std::int64_t>(git->second.size()) != or_val) { failures.push_back({"TOOL_CALL_RECEIPT_MISMATCH", loc + " OrderRows disagrees with action_audit batch size"}); continue; }
            std::int64_t verified = 0;
            bool has_qm = false;
            for (const JsonValue* a : git->second) {
                if (!same_str_field(t, *a, "ToolCallId") || !same_int_field(t, *a, "Turn") ||
                    !same_int_field(t, *a, "Round") || !same_int_field(t, *a, "EmpireIndex")) {
                    failures.push_back({"TOOL_CALL_RECEIPT_MISMATCH", loc + " action_audit row disagrees on ToolCallId/Turn/Round/Seat"});
                }
                const JsonValue* out_n = a->find("Outcome");
                if (out_n != nullptr && out_n->is_string()) { if (out_n->str_val == "Applied") ++verified; else if (out_n->str_val == "VerifiedQueueMember") has_qm = true; }
            }
            if (has_qm) ++verified;
            if (has_va && verified != va_val) failures.push_back({"TOOL_CALL_OUTCOME_MISMATCH", loc + " VerifiedActions disagrees with Applied count"});
            if (verified > 0 && verified == or_val && t_succ != nullptr && t_succ->is_bool() && !t_succ->bool_val && !is_partial_batch_stopped_early(t, or_val)) failures.push_back({"TOOL_CALL_OUTCOME_MISMATCH", loc + " tool marked Succeeded=false despite Applied order"});
        }
    }
    // Any leftover ReturnedToolDigests means a tool row was omitted.
    for (const auto& kv : by_seq) {
        if (kv.second.remaining_total > 0) {
            failures.push_back({"TOOL_CALL_OMITTED",
                                "CallSequence=" + std::to_string(kv.first) + " has " +
                                    std::to_string(kv.second.remaining_total) + " unmatched ReturnedToolDigests"});
        }
    }
    // Any non-ready action_audit ReceiptId unclaimed by tool_calls.jsonl.
    if (aa_loaded && tc_loaded) {
        for (const auto& kv : aa_by_rid) {
            if (claimed_rids.count(kv.first) == 0u) {
                failures.push_back({"UNMATCHED_ACTION_RECEIPT", "action_audit ReceiptId=" + kv.first + " has no tool_calls row"});
            }
        }
    }
    // Manifest TotalToolCalls required under full admission schema.
    if (has_manifest && manifest_doc != nullptr) {
        const JsonValue* ttc = manifest_doc->find("TotalToolCalls");
        if (ttc == nullptr || !ttc->is_int() || ttc->int_val < 0) {
            failures.push_back({"MANIFEST_TOOL_CALLS_MISSING", "match_manifest.json missing or invalid TotalToolCalls"});
        } else if (tc_loaded && ttc->int_val != static_cast<std::int64_t>(tc_rows.size())) {
            failures.push_back({"MANIFEST_TOOL_CALLS_MISMATCH",
                                "TotalToolCalls=" + std::to_string(ttc->int_val) +
                                    " actual=" + std::to_string(tc_rows.size())});
        } else if (!tc_exists && ttc->int_val != 0) {
            failures.push_back({"MANIFEST_TOOL_CALLS_MISMATCH",
                                "TotalToolCalls=" + std::to_string(ttc->int_val) + " actual=0"});
        }
    }
    if (bound_tools && tc_loaded && failures.size() == prior) bound_tools->swap(tc_rows);
}

}  // namespace native_arena
