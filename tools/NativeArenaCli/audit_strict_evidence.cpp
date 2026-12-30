#include "audit_strict_evidence.hpp"

#include "audit_deferred_settlement.hpp"
#include "audit_request_proof.hpp"
#include "audit_scoreboard_manifest.hpp"
#include "audit_signal_clock.hpp"
#include "secret_scan.hpp"

#include <cctype>
#include <cstdlib>
#include <fstream>
#include <sstream>

namespace native_arena {
namespace {

namespace fs = std::filesystem;

bool is_non_empty_str(const JsonValue* v) {
    if (v == nullptr || !v->is_string()) return false;
    for (char c : v->str_val) {
        if (!std::isspace(static_cast<unsigned char>(c))) return true;
    }
    return false;
}

bool is_ready_row_se(const JsonValue& row) {
    const JsonValue* at = row.find("ActionType");
    const JsonValue* ot = row.find("OrderType");
    const JsonValue* ph = row.find("PhaseKind");
    const std::string ats = (at != nullptr && at->is_string()) ? at->str_val : "";
    const std::string ots = (ot != nullptr && ot->is_string()) ? ot->str_val : "";
    const std::string phs = (ph != nullptr && ph->is_string()) ? ph->str_val : "";
    return ats == "end_turn" || ats == "EndTurnReady" || ots == "OrderEmpireReady" ||
           ots == "OrderEndTurn" || phs == "BarrierRelease";
}

bool read_file_bytes_no_symlink(const fs::path& p, std::string& out_bytes) {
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

bool str_eq_ne(const JsonValue* a, const std::string& expected) {
    return a != nullptr && a->is_string() && !a->str_val.empty() && a->str_val == expected;
}

bool is_allowed_outcome(const std::string& s) {
    return s == "Applied" || s == "Rejected" || s == "PendingOrUnverified" ||
           s == "TurnControl" || s == "VerifiedQueueMember" || s == "NotGameOrder";
}

bool is_instant_battle_order(const std::string& ot) {
    const std::string low = to_lower_ascii(ot);
    return low == "ordertoggleautoresolvebattle" || low == "orderbattleinstantresolve" ||
           low == "orderresolvebattleinstant" || low.find("autoresolve") != std::string::npos;
}

bool is_battle_phase_order(const std::string& ot) {
    return ot == "OrderBattleEndDeployment" || ot == "OrderBattleEndRound" ||
           ot == "OrderBattleEndUnitRound" || ot == "OrderBattleUnitConfirmDeployment" ||
           ot == "OrderBattleMove" || ot == "OrderBattleAttack" ||
           ot == "OrderBattleChangeReserveUnitOrder" || ot == "OrderBattleRetreat" ||
           ot == "OrderBattleConfirmation" || ot == "OrderBattleResultAcknowledge" ||
           ot == "OrderBattleSurrender";
}

// E03: type-strict EngineFailureFlags validator.
// On success rows (Applied or successful ready): only absent/null, "", "None", or [] are permitted.
// Non-empty arrays, objects, numbers, bools, and non-"None" strings fail with ACTION_AUDIT_INVALID_APPLIED.
void check_engine_failure_flags(const JsonValue& row,
                                bool is_success_row,
                                const std::string& loc,
                                std::vector<AuditExtraFailure>& failures) {
    const JsonValue* ff = row.find("EngineFailureFlags");
    if (ff == nullptr || ff->is_null()) return;
    if (is_success_row) {
        if (ff->is_string()) {
            if (!ff->str_val.empty() && ff->str_val != "None") {
                failures.push_back({"ACTION_AUDIT_INVALID_APPLIED", loc + " success row has EngineFailureFlags=" + ff->str_val});
            }
            return;
        }
        if (ff->is_array()) {
            if (!ff->arr_val.empty()) {
                failures.push_back({"ACTION_AUDIT_INVALID_APPLIED", loc + " success row has non-empty EngineFailureFlags array"});
            }
            return;
        }
        failures.push_back({"ACTION_AUDIT_INVALID_APPLIED", loc + " success row has invalid EngineFailureFlags type"});
        return;
    }
    if (ff->is_string()) return;
    if (ff->is_array()) {
        for (const auto& el : ff->arr_val) {
            if (!el.is_string()) {
                failures.push_back({"ACTION_AUDIT_SCHEMA_INVALID", loc + " EngineFailureFlags array contains non-string"});
                return;
            }
        }
        return;
    }
    failures.push_back({"ACTION_AUDIT_SCHEMA_INVALID", loc + " EngineFailureFlags must be null, string, or string array"});
}

// E03: cross-check numeric response enum value (Valid==1, Invalid==2 per live SR19r2..SR23A CSV 55).
void check_response_value(const JsonValue& row,
                          const char* str_key,
                          const char* val_key,
                          const std::string& out_s,
                          bool is_ready,
                          const std::string& loc,
                          std::vector<AuditExtraFailure>& failures) {
    const JsonValue* val_n = row.find(val_key);
    if (val_n == nullptr || val_n->is_null()) return;
    const std::string code = (out_s == "Applied") ? "ACTION_AUDIT_INVALID_APPLIED"
                             : (is_ready ? "READY_RESPONSE_NOT_VALID" : "ACTION_AUDIT_RESPONSE_VALUE_MISMATCH");
    if (!val_n->is_int()) {
        failures.push_back({code, loc + " " + val_key + " must be integer"});
        return;
    }
    const JsonValue* str_n = row.find(str_key);
    const std::string str_s = (str_n != nullptr && str_n->is_string()) ? str_n->str_val : "";
    if (str_s == "Valid" && val_n->int_val != 1) {
        failures.push_back({code, loc + " " + val_key + "=" + std::to_string(val_n->int_val) + " contradicts Valid (expected 1)"});
    } else if (str_s == "Invalid" && val_n->int_val != 2) {
        failures.push_back({code, loc + " " + val_key + "=" + std::to_string(val_n->int_val) + " contradicts Invalid (expected 2)"});
    }
}

}  // namespace

bool has_full_admission_schema(const fs::path& run_dir,
                               const JsonValue* manifest_doc,
                               bool has_manifest,
                               const JsonValue* board_doc,
                               bool has_board) {
    std::error_code ec;
    if (fs::exists(fs::symlink_status(run_dir / "scenario_reference.json", ec))) return true;
    if (has_manifest && manifest_doc != nullptr && manifest_doc->find("Build") != nullptr) return true;
    if (has_board && board_doc != nullptr && board_doc->find("Modules") != nullptr) return true;
    return false;
}

void audit_strict_model_overrides(const JsonValue& manifest_doc,
                                  const std::map<int, std::string>& expected_models,
                                  bool has_expected_models,
                                  std::vector<AuditExtraFailure>& failures) {
    const JsonValue* cfg = manifest_doc.find("RedactedConfig");
    if (cfg == nullptr || !cfg->is_object()) return;
    const JsonValue* ovr = cfg->find("EmpireModelOverrides");
    if (ovr == nullptr) return;
    if (!ovr->is_object()) {
        failures.push_back({"MANIFEST_MODEL_OVERRIDE_INVALID", "EmpireModelOverrides must be an object"});
        return;
    }
    for (const auto& kv : ovr->obj_val) {
        const std::string& seat_k = kv.first;
        const JsonValue& prof = kv.second;
        if (!prof.is_object()) {
            failures.push_back({"MANIFEST_MODEL_OVERRIDE_INVALID", "override for seat " + seat_k + " is not an object"});
            continue;
        }
        const JsonValue* st = prof.find("Stream");
        if (st != nullptr && (!st->is_bool() || st->bool_val)) {
            failures.push_back({"MANIFEST_MODEL_OVERRIDE_STREAM", "seat " + seat_k + " override Stream must be false"});
        }
        bool digits_ok = !seat_k.empty();
        for (char c : seat_k) {
            if (!std::isdigit(static_cast<unsigned char>(c))) digits_ok = false;
        }
        if (has_expected_models && digits_ok) {
            const int seat = static_cast<int>(std::strtol(seat_k.c_str(), nullptr, 10));
            const auto it = expected_models.find(seat);
            const JsonValue* mod = prof.find("Model");
            if (it != expected_models.end() &&
                (mod == nullptr || !mod->is_string() || mod->str_val != it->second)) {
                failures.push_back({"MANIFEST_MODEL_OVERRIDE_MISMATCH",
                                    "seat " + seat_k + " override Model differs from expected model"});
            }
        }
    }
}

void audit_strict_tool_call_bindings(const fs::path& run_dir,
                                     const std::vector<JsonValue>& llm_rows,
                                     std::vector<AuditExtraFailure>& failures) {
    audit_tool_calls_and_ledger_binding(run_dir, llm_rows, {}, false, nullptr, false, failures);
}

void audit_strict_request_digests(const fs::path& run_dir,
                                  const std::vector<JsonValue>& llm_rows,
                                  std::vector<AuditExtraFailure>& failures) {
    audit_request_and_raw_response_proof(run_dir, llm_rows, {}, false, failures);
}

void audit_strict_ordinary_action_fields(const std::vector<JsonValue>& aa_rows,
                                         std::vector<AuditExtraFailure>& failures,
                                         const fs::path* run_dir) {
    struct ReceiptBatch {
        std::int64_t turn = 0;
        std::int64_t seat = 0;
        bool has_round = false;
        std::int64_t round = 0;
        bool has_sub = false;
        std::int64_t sub_phase = 0;
        std::string phase_kind;
        std::string tool_call_id;
        std::string first_action_id;
        bool is_ready = false;
        std::int64_t count = 0;
        std::string last_loc;
    };
    bool tc_loaded = false;
    std::map<std::string, std::pair<bool, std::int64_t>> tc_rid_info;
    if (run_dir != nullptr) {
        std::error_code ec;
        const fs::path tc_path = *run_dir / "tool_calls.jsonl";
        if (fs::exists(fs::symlink_status(tc_path, ec))) {
            std::vector<JsonValue> tc_rows;
            std::vector<AuditExtraFailure> ignored_err;
            if (parse_jsonl_strict_file(tc_path, "TOOL_CALLS", tc_rows, ignored_err)) {
                tc_loaded = true;
                for (const auto& t : tc_rows) {
                    const JsonValue* r_n = t.find("ReceiptId");
                    const JsonValue* o_n = t.find("OrderRows");
                    if (!is_non_empty_str(r_n)) continue;
                    const bool valid_o = (o_n != nullptr && o_n->is_int() && o_n->int_val >= 0);
                    const auto it = tc_rid_info.find(r_n->str_val);
                    if (it == tc_rid_info.end()) tc_rid_info.emplace(r_n->str_val, std::make_pair(valid_o, valid_o ? o_n->int_val : 0));
                    else it->second.first = false;
                }
            }
        }
    }
    std::map<std::string, ReceiptBatch> receipt_batches;
    for (std::size_t i = 0u; i < aa_rows.size(); ++i) {
        const JsonValue& row = aa_rows[i];
        const std::string loc = "action_audit.jsonl:" + std::to_string(i + 1u);
        const JsonValue* aid = row.find("ActionId");
        const JsonValue* rid = row.find("ReceiptId");
        const JsonValue* tn = row.find("Turn");
        const JsonValue* sn = row.find("EmpireIndex");
        const JsonValue* at = row.find("ActionType");
        const JsonValue* ot = row.find("OrderType");
        const JsonValue* to_n = row.find("IsTimeout");
        const JsonValue* out_n = row.find("Outcome");
        const JsonValue* succ_n = row.find("Succeeded");
        const bool is_ready = is_ready_row_se(row);
        const std::string out_s = (out_n != nullptr && out_n->is_string()) ? out_n->str_val : "";
        const std::string at_s = (at != nullptr && at->is_string()) ? at->str_val : "";
        const std::string ot_s = (ot != nullptr && ot->is_string()) ? ot->str_val : "";
        const bool succ_true = (succ_n != nullptr && succ_n->is_bool() && succ_n->bool_val);

        const bool barrier_ready_no_rid = is_ready && out_s == "TurnControl" &&
                                          str_eq_ne(row.find("PhaseKind"), "BarrierRelease") &&
                                          str_eq_ne(ot, "OrderEmpireReady");
        if (!is_non_empty_str(aid)) failures.push_back({"ACTION_AUDIT_REQUIRED_FIELD_MISSING", loc + " ActionId"});
        if (!barrier_ready_no_rid && !is_non_empty_str(rid)) failures.push_back({"ACTION_AUDIT_REQUIRED_FIELD_MISSING", loc + " ReceiptId"});
        if (tn == nullptr || !tn->is_int() || tn->int_val < 0) failures.push_back({"ACTION_AUDIT_REQUIRED_FIELD_MISSING", loc + " Turn"});
        if (sn == nullptr || !sn->is_int() || sn->int_val < 0) failures.push_back({"ACTION_AUDIT_REQUIRED_FIELD_MISSING", loc + " EmpireIndex"});
        if (!is_non_empty_str(at)) failures.push_back({"ACTION_AUDIT_REQUIRED_FIELD_MISSING", loc + " ActionType"});
        if (to_n == nullptr || !to_n->is_bool()) failures.push_back({"ACTION_AUDIT_REQUIRED_FIELD_MISSING", loc + " IsTimeout"});
        if (out_s.empty() || !is_allowed_outcome(out_s)) {
            failures.push_back({"ACTION_AUDIT_UNKNOWN_OUTCOME", loc + " Outcome=" + out_s});
        }

        const bool client_preflight_reject =
            (out_s == "Rejected") && (succ_n != nullptr && succ_n->is_bool() && !succ_n->bool_val) &&
            (to_n != nullptr && to_n->is_bool() && !to_n->bool_val) &&
            (ot == nullptr || ot->is_null() || (ot->is_string() && (ot->str_val.empty() || ot->str_val == "PreFlightValidation")));
        if (!is_ready && !client_preflight_reject && !is_non_empty_str(ot)) {
            failures.push_back({"ACTION_AUDIT_REQUIRED_FIELD_MISSING", loc + " OrderType"});
        }
        if (!is_ready && is_battle_phase_order(ot_s) && at_s == "move_army") {
            failures.push_back({"ACTION_AUDIT_ORDER_ACTION_MISMATCH", loc + " " + ot_s + " cannot be issued via move_army"});
        }
        if (!is_ready && out_s == "NotGameOrder" && is_non_empty_str(ot)) {
            const bool allowed_meta_ot = (ot_s == "PreFlightValidation" || ot_s == "EmpireMemoryScratchpad" || ot_s == "DiplomaticTelegram");
            const JsonValue* or_n = row.find("OrderResponse");
            const bool meta_resp_ok = (ot_s == "PreFlightValidation") || (or_n == nullptr) ||
                                      (or_n->is_string() && (or_n->str_val.empty() || or_n->str_val == "NotGameOrder"));
            if (!allowed_meta_ot || !meta_resp_ok) {
                failures.push_back({"ACTION_AUDIT_OUTCOME_MISMATCH", loc + " NotGameOrder carries game OrderType"});
            }
        }
        if (out_s == "Rejected" && succ_true) {
            failures.push_back({"ACTION_AUDIT_REJECT_SUCCEEDED", loc + " Rejected row has Succeeded=true"});
        }
        // E03: type-strict EngineFailureFlags and numeric response enum checks on Applied & ready rows.
        const bool check_success_flags = (out_s == "Applied") || (is_ready && succ_true);
        check_engine_failure_flags(row, check_success_flags, loc, failures);
        check_response_value(row, "OrderResponse", "OrderResponseValue", out_s, is_ready, loc, failures);
        check_response_value(row, "PostOrderResponse", "PostOrderResponseValue", out_s, is_ready, loc, failures);
        if (out_s == "Applied") {
            const JsonValue* vm = row.find("VerificationMessage");
            const bool retreat_prose_ok = str_eq_ne(ot, "OrderBattleRetreat") && is_non_empty_str(vm) &&
                                          vm->str_val.find("final outcome and army destination are unverified.") != std::string::npos;
            const bool ping_prose_ok = str_eq_ne(ot, "OrderCreatePingAt") && is_non_empty_str(vm) &&
                                       vm->str_val.find("marker is present. Recipient delivery is unverified.") != std::string::npos;
            if (!retreat_prose_ok && !ping_prose_ok && is_non_empty_str(vm) && to_lower_ascii(vm->str_val).find("unverified") != std::string::npos) {
                failures.push_back({"ACTION_AUDIT_INVALID_APPLIED", loc + " Applied row reports unverified target"});
            }
        }
        if (is_non_empty_str(rid) && is_non_empty_str(aid)) {
            const JsonValue* rd_n = row.find("Round");
            const JsonValue* sp_n = row.find("SubPhaseIndex");
            const JsonValue* ph_n = row.find("PhaseKind");
            const JsonValue* tc_n = row.find("ToolCallId");
            ReceiptBatch cur;
            cur.turn = (tn != nullptr && tn->is_int()) ? tn->int_val : 0;
            cur.seat = (sn != nullptr && sn->is_int()) ? sn->int_val : 0;
            cur.has_round = (rd_n != nullptr && rd_n->is_int());
            cur.round = cur.has_round ? rd_n->int_val : 0;
            cur.has_sub = (sp_n != nullptr && sp_n->is_int());
            cur.sub_phase = cur.has_sub ? sp_n->int_val : 0;
            cur.phase_kind = (ph_n != nullptr && ph_n->is_string()) ? ph_n->str_val : "";
            cur.tool_call_id = (tc_n != nullptr && tc_n->is_string()) ? tc_n->str_val : "";
            cur.first_action_id = aid->str_val;
            cur.is_ready = is_ready;
            cur.count = 1;
            cur.last_loc = loc;
            const auto it = receipt_batches.find(rid->str_val);
            if (it == receipt_batches.end()) {
                receipt_batches.emplace(rid->str_val, std::move(cur));
            } else {
                ReceiptBatch& prev = it->second;
                const bool same_batch = !prev.is_ready && !cur.is_ready &&
                                        prev.turn == cur.turn && prev.seat == cur.seat &&
                                        prev.has_round == cur.has_round && prev.round == cur.round &&
                                        prev.has_sub == cur.has_sub && prev.sub_phase == cur.sub_phase &&
                                        prev.phase_kind == cur.phase_kind && prev.tool_call_id == cur.tool_call_id &&
                                        (cur.first_action_id == prev.first_action_id || !prev.tool_call_id.empty());
                if (!same_batch) {
                    failures.push_back({"ACTION_AUDIT_DUPLICATE_RECEIPT_ID", loc + " ReceiptId reused across distinct ActionId"});
                } else {
                    ++prev.count;
                    prev.last_loc = loc;
                }
            }
        }
    }
    if (tc_loaded) {
        for (const auto& kv : receipt_batches) {
            if (kv.second.count <= 1) continue;
            const auto tit = tc_rid_info.find(kv.first);
            if (tit == tc_rid_info.end() || !tit->second.first || tit->second.second != kv.second.count) {
                failures.push_back({"ACTION_AUDIT_DUPLICATE_RECEIPT_ID",
                                    kv.second.last_loc + " ReceiptId batch count disagrees with tool_calls.jsonl"});
            }
        }
    }
}

void collect_invalid_tool_batch_seqs(const fs::path& run_dir,
                                     const std::vector<JsonValue>& aa_rows,
                                     bool aa_loaded,
                                     std::set<std::int64_t>& out_seqs) {
    out_seqs.clear();
    if (!aa_loaded) return;
    std::error_code ec;
    const fs::path tc_path = run_dir / "tool_calls.jsonl";
    if (!fs::exists(fs::symlink_status(tc_path, ec))) return;
    std::vector<JsonValue> tc_rows;
    std::vector<AuditExtraFailure> ignored;
    if (!parse_jsonl_strict_file(tc_path, "TOOL_CALLS", tc_rows, ignored)) return;
    std::set<std::string> aa_tids;
    for (const auto& a : aa_rows) {
        if (const JsonValue* tid = a.find("ToolCallId"); is_non_empty_str(tid)) aa_tids.insert(tid->str_val);
    }
    std::map<std::int64_t, bool> all_invalid_batch;
    for (const auto& t : tc_rows) {
        const JsonValue* ps = t.find("ProviderCallSequence");
        if (ps == nullptr || !ps->is_int() || ps->int_val < 1) continue;
        const JsonValue* succ = t.find("Succeeded");
        const JsonValue* orows = t.find("OrderRows");
        const JsonValue* err = t.find("ErrorCode");
        const JsonValue* tid = t.find("ToolCallId");
        const bool tid_clean = (tid == nullptr || !tid->is_string() || tid->str_val.empty() || aa_tids.count(tid->str_val) == 0u);
        const bool ok_row = (succ != nullptr && succ->is_bool() && !succ->bool_val) &&
                            (orows != nullptr && orows->is_int() && orows->int_val == 0) &&
                            (err != nullptr && err->is_string() && err->str_val == "InvalidToolBatch") && tid_clean;
        const auto it = all_invalid_batch.find(ps->int_val);
        if (it == all_invalid_batch.end()) all_invalid_batch.emplace(ps->int_val, ok_row);
        else if (!ok_row) it->second = false;
    }
    for (const auto& kv : all_invalid_batch) {
        if (kv.second) out_seqs.insert(kv.first);
    }
}

void audit_strict_reference_and_terminal_extras(const fs::path& run_dir,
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
                                                std::vector<AuditExtraFailure>& failures) {
    // 1. E09: scenario_reference.json is mandatory under strict full admission schema.
    std::string ref_raw;
    JsonValue ref_doc;
    bool has_ref = false;
    bool strict_v14 = false;
    if (!read_file_bytes_no_symlink(run_dir / "scenario_reference.json", ref_raw)) {
        failures.push_back({"REFERENCE_MISSING", "scenario_reference.json is required under strict full admission"});
    } else {
        std::string err;
        if (parse_json_strict(ref_raw, ref_doc, err) && ref_doc.is_object()) {
            has_ref = true;
            const JsonValue* fpv = ref_doc.find("FingerprintVersion");
            strict_v14 = (fpv != nullptr && fpv->is_int() && fpv->int_val >= 14);
            const JsonValue* ver = ref_doc.find("Verified");
            if (ver == nullptr || !ver->is_bool() || !ver->bool_val) {
                failures.push_back({"REFERENCE_UNVERIFIED", "scenario_reference.json Verified must be true"});
            }
            if (has_manifest && manifest_doc != nullptr) {
                const JsonValue* mg = manifest_doc->find("GameId");
                const JsonValue* ml = manifest_doc->find("LastLoadId");
                const JsonValue* mf = manifest_doc->find("FirstRecordedTurn");
                if (mg != nullptr && mg->is_string() && !str_eq_ne(ref_doc.find("GameId"), mg->str_val)) {
                    failures.push_back({"REFERENCE_MISMATCH", "scenario_reference.json GameId differs from manifest"});
                }
                if (ml != nullptr && ml->is_string() && !str_eq_ne(ref_doc.find("LoadId"), ml->str_val)) {
                    failures.push_back({"REFERENCE_MISMATCH", "scenario_reference.json LoadId differs from manifest"});
                }
                if (mf != nullptr && mf->is_int()) {
                    const JsonValue* rt = ref_doc.find("Turn");
                    if (rt == nullptr || !rt->is_int() || rt->int_val != mf->int_val) {
                        failures.push_back({"REFERENCE_MISMATCH", "scenario_reference.json Turn differs from FirstRecordedTurn"});
                    }
                }
            }
        } else {
            failures.push_back({"REFERENCE_INVALID", "scenario_reference.json invalid JSON"});
        }
    }

    // 2. E09: mandatory Build.Game & sibling Build.{Client,Host,Manuals} parity.
    const JsonValue* m_build = (has_manifest && manifest_doc != nullptr) ? manifest_doc->find("Build") : nullptr;
    const JsonValue* r_build = has_ref ? ref_doc.find("Build") : nullptr;
    const JsonValue* m_game = (m_build != nullptr && m_build->is_object()) ? m_build->find("Game") : nullptr;
    const JsonValue* r_game = (r_build != nullptr && r_build->is_object()) ? r_build->find("Game") : nullptr;
    if (has_manifest && m_build != nullptr && (m_game == nullptr || !m_game->is_object())) {
        failures.push_back({"MANIFEST_BUILD_GAME_MISSING", "match_manifest.json missing Build.Game object"});
    }
    if (has_ref && (r_game == nullptr || !r_game->is_object())) {
        failures.push_back({"REFERENCE_BUILD_GAME_MISSING", "scenario_reference.json missing Build.Game object"});
    }
    if (m_build != nullptr && m_build->is_object() && r_build != nullptr && r_build->is_object()) {
        std::set<std::string> siblings;
        for (const auto& kv : m_build->obj_val) if (kv.first != "Game") siblings.insert(kv.first);
        for (const auto& kv : r_build->obj_val) if (kv.first != "Game") siblings.insert(kv.first);
        for (const std::string& key : siblings) {
            const JsonValue* mv = m_build->find(key);
            const JsonValue* rv = r_build->find(key);
            if (mv == nullptr || rv == nullptr || serialize_json_canonical(*mv) != serialize_json_canonical(*rv)) {
                failures.push_back({"REFERENCE_BUILD_CLIENT_MISMATCH", "Build." + key + " differs between manifest and scenario_reference"});
            }
        }
    }

    if (has_board && board_doc != nullptr) {
        const JsonValue* b_mod = board_doc->find("Modules");
        if (b_mod == nullptr || !b_mod->is_object()) {
            failures.push_back({"SCOREBOARD_MODULES_MISSING", "native_scoreboard.json missing Modules object"});
        } else {
            const std::string b_canon = serialize_json_canonical(*b_mod);
            if (m_game != nullptr && m_game->is_object() && serialize_json_canonical(*m_game) != b_canon) {
                failures.push_back({"SCOREBOARD_MODULES_MISMATCH", "native_scoreboard.json Modules differ from manifest.Build.Game"});
            }
            if (r_game != nullptr && r_game->is_object() && serialize_json_canonical(*r_game) != b_canon) {
                failures.push_back({"REFERENCE_MISMATCH", "native_scoreboard.json Modules differ from scenario_reference.Build.Game"});
            }
        }

        // 3. E09: InitialEndSignal presence & mandatory state/kind on v14.
        const JsonValue* b_ies = board_doc->find("InitialEndSignal");
        const std::int64_t last_t = ref_turns.empty() ? 0 : *ref_turns.rbegin();
        const JsonValue* bt = board_doc->find("Turn");
        const JsonValue* bf = board_doc->find("SandboxFrame");
        if (b_ies == nullptr || !b_ies->is_object()) {
            failures.push_back({"SCOREBOARD_INITIAL_END_SIGNAL_MISSING", "native_scoreboard.json missing InitialEndSignal"});
        } else if (!(strict_v14 && has_manifest && manifest_doc && has_min_frame && has_res_file && res_parsed && res_doc &&
                     signal_clock::separate_publication(*board_doc, *manifest_doc, ref_doc, *res_doc,
                                                        tm_rows, ref_turns, min_board_frame))) {
            const JsonValue* es = b_ies->find("EndGameStatus");
            const JsonValue* css = b_ies->find("CurrentSandboxState");
            const JsonValue* it = b_ies->find("Turn");
            const JsonValue* isf = b_ies->find("SandboxFrame");
            if ((strict_v14 && es == nullptr) || (es != nullptr && (!es->is_string() || es->str_val != "EndGame"))) {
                failures.push_back({"SCOREBOARD_INITIAL_END_SIGNAL_INVALID", "InitialEndSignal.EndGameStatus must be EndGame"});
            }
            if ((strict_v14 && css == nullptr) || (css != nullptr && (!css->is_string() || css->str_val != "SandboxState_GameOver"))) {
                failures.push_back({"SCOREBOARD_INITIAL_END_SIGNAL_INVALID", "InitialEndSignal.CurrentSandboxState must be SandboxState_GameOver"});
            }
            if (it == nullptr || !it->is_int() || (!ref_turns.empty() && it->int_val < last_t) ||
                (bt != nullptr && bt->is_int() && it->int_val > bt->int_val)) {
                failures.push_back({"SCOREBOARD_INITIAL_END_SIGNAL_INVALID", "InitialEndSignal.Turn outside [lastPlayedTurn, board.Turn]"});
            }
            if (isf == nullptr || !isf->is_int() || isf->int_val < 0 || (has_min_frame && isf->int_val < min_board_frame) ||
                (bt != nullptr && bt->is_int() && bf != nullptr && bf->is_int() && it != nullptr && it->is_int() &&
                 it->int_val == bt->int_val && isf->int_val > bf->int_val)) {
                failures.push_back({"SCOREBOARD_INITIAL_END_SIGNAL_INVALID", "InitialEndSignal.SandboxFrame invalid or out of bounds"});
            }
        }

        // 4. Non-empty DefinitionName & TriggeredConditionType.
        const JsonValue* fsb = board_doc->find("FinalScoreboard");
        if (fsb != nullptr && fsb->is_object() &&
            (!is_non_empty_str(fsb->find("DefinitionName")) || !is_non_empty_str(fsb->find("TriggeredConditionType")))) {
            failures.push_back({"GAME_RESULT_DEFINITION_MISSING", "FinalScoreboard missing DefinitionName/TriggeredConditionType"});
        }
        if (has_res_file && res_parsed && res_doc != nullptr &&
            (!is_non_empty_str(res_doc->find("DefinitionName")) || !is_non_empty_str(res_doc->find("TriggeredConditionType")))) {
            failures.push_back({"GAME_RESULT_DEFINITION_MISSING", "game_result.json missing DefinitionName/TriggeredConditionType"});
        }
        if (has_manifest && manifest_doc != nullptr) {
            const JsonValue* m_gr = manifest_doc->find("GameResult");
            if (m_gr != nullptr && m_gr->is_object() &&
                (!is_non_empty_str(m_gr->find("DefinitionName")) || !is_non_empty_str(m_gr->find("TriggeredConditionType")))) {
                failures.push_back({"GAME_RESULT_DEFINITION_MISSING", "manifest.GameResult missing DefinitionName/TriggeredConditionType"});
            }
        }
    }

    // 5. Required manifest ledger count keys + optional NonGameRows check.
    if (has_manifest && manifest_doc != nullptr) {
        static const char* kReqCounts[] = {
            "TotalCommandsExecuted", "AppliedOrders", "RejectedOrders",
            "TotalCommandsSucceeded", "TotalCommandsFailed", "PendingOrders", "TurnControlRows"
        };
        for (const char* key : kReqCounts) {
            const JsonValue* v = manifest_doc->find(key);
            if (v == nullptr || !v->is_int() || v->int_val < 0) {
                failures.push_back({"MANIFEST_LEDGER_COUNT_MISSING", std::string("missing or invalid ") + key});
            }
        }
        if (const JsonValue* ngr = manifest_doc->find("NonGameRows"); ngr != nullptr) {
            std::int64_t actual_ng = 0;
            for (const auto& r : aa_rows) {
                const JsonValue* out_n = r.find("Outcome");
                if (out_n != nullptr && out_n->is_string() && out_n->str_val == "NotGameOrder") ++actual_ng;
            }
            if (!ngr->is_int() || ngr->int_val != actual_ng) {
                failures.push_back({"MANIFEST_NON_GAME_ROWS_MISMATCH", "NonGameRows disagrees with action_audit.jsonl"});
            }
        }
    }
}

std::string compute_battle_policy_stratum(const fs::path&,
                                          const JsonValue* manifest_doc,
                                          bool has_manifest,
                                          const std::vector<JsonValue>& aa_rows,
                                          bool aa_loaded) {
    if (!has_manifest || manifest_doc == nullptr) return "Unknown";
    const JsonValue* cfg = manifest_doc->find("RedactedConfig");
    if (cfg == nullptr || !cfg->is_object()) return "Unknown";
    const JsonValue* man = cfg->find("RequireManualBattles");
    if (man == nullptr || !man->is_bool()) return "Unknown";
    if (!man->bool_val) return "MixedAutoOrInstant";
    if (aa_loaded) {
        for (const auto& r : aa_rows) {
            const JsonValue* ot = r.find("OrderType");
            if (ot != nullptr && ot->is_string() && is_instant_battle_order(ot->str_val)) {
                return "MixedAutoOrInstant";
            }
        }
    }
    return "ManualAll";
}

void scan_deferred_settlement_receipts(const fs::path& run_dir, DeferredSettlementSummary& out) {
    std::map<std::string, VerifiedDeferredSettlement> verified;
    load_and_verify_deferred_settlements(run_dir, "", "", {}, false, false, 0, verified, out, nullptr);
}

}  // namespace native_arena
