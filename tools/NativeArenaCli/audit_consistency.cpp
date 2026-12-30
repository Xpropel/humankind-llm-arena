#include "audit_consistency.hpp"

#include "audit_scoreboard_manifest.hpp"
#include "audit_strict_evidence.hpp"

#include <algorithm>
#include <cctype>
#include <cstdint>
#include <map>
#include <set>
#include <string>
#include <utility>

namespace native_arena {
namespace {

namespace fs = std::filesystem;

bool load_json_obj_optional(const fs::path& path,
                            const std::string& code,
                            bool& out_exists,
                            JsonValue& out_doc,
                            std::vector<AuditExtraFailure>& failures) {
    std::error_code ec;
    out_exists = fs::exists(fs::symlink_status(path, ec));
    if (!out_exists) return false;
    std::string raw;
    if (!read_utf8_no_bom_file(path, code, code, raw, failures)) return false;
    std::string err;
    if (!parse_json_strict(raw, out_doc, err) || !out_doc.is_object()) {
        failures.push_back({code, path.filename().string() + " invalid JSON: " + (err.empty() ? "expected object" : err)});
        return false;
    }
    return true;
}

std::string normalize_decimal_exact(const std::string& raw_in) {
    std::string s = raw_in;
    if (s.find('e') != std::string::npos || s.find('E') != std::string::npos) return "";
    bool neg = false;
    std::size_t pos = 0;
    if (!s.empty() && (s[0] == '-' || s[0] == '+')) { neg = (s[0] == '-'); pos = 1; }
    std::size_t dot = s.find('.', pos);
    std::string int_p = (dot == std::string::npos) ? s.substr(pos) : s.substr(pos, dot - pos);
    std::string frac_p = (dot == std::string::npos) ? "" : s.substr(dot + 1);
    if (int_p.empty()) return "";
    for (char c : int_p) if (!std::isdigit(static_cast<unsigned char>(c))) return "";
    for (char c : frac_p) if (!std::isdigit(static_cast<unsigned char>(c))) return "";
    while (int_p.size() > 1 && int_p.front() == '0') int_p.erase(int_p.begin());
    while (!frac_p.empty() && frac_p.back() == '0') frac_p.pop_back();
    if (int_p == "0" && frac_p.empty()) return "0";
    return (neg ? "-" : "") + int_p + (frac_p.empty() ? "" : "." + frac_p);
}

bool numeric_exact_equal(const JsonValue* a, const JsonValue* b) {
    if (a == nullptr || b == nullptr) return false;
    auto norm = [](const JsonValue& v) -> std::string {
        if (v.is_int()) return normalize_decimal_exact(std::to_string(v.int_val));
        if (v.is_double()) return normalize_decimal_exact(v.raw_num);
        return "";
    };
    const std::string na = norm(*a), nb = norm(*b);
    return !na.empty() && na == nb;
}

bool str_eq_non_empty(const JsonValue* a, const std::string& exp) {
    return a != nullptr && a->is_string() && !a->str_val.empty() && a->str_val == exp;
}

bool is_ready_like(const JsonValue& row) {
    const JsonValue* at = row.find("ActionType");
    const JsonValue* ot = row.find("OrderType");
    const JsonValue* ph = row.find("PhaseKind");
    const std::string ats = (at != nullptr && at->is_string()) ? at->str_val : "";
    const std::string ots = (ot != nullptr && ot->is_string()) ? ot->str_val : "";
    const std::string phs = (ph != nullptr && ph->is_string()) ? ph->str_val : "";
    return ats == "end_turn" || ats == "EndTurnReady" || ots == "OrderEmpireReady" || ots == "OrderEndTurn" || phs == "BarrierRelease";
}

void check_turn_metrics_frames(const std::vector<JsonValue>& tm_rows,
                               bool has_terminal_schema,
                               bool has_full_schema,
                               bool& out_has_min_frame,
                               std::int64_t& out_min_board_frame,
                               std::vector<AuditExtraFailure>& failures) {
    out_has_min_frame = false;
    out_min_board_frame = 0;
    bool prev_valid = false;
    std::int64_t prev_frame = 0;
    bool prev_has_fol_frame = false;
    std::int64_t prev_fol_frame = 0;
    for (std::size_t i = 0; i < tm_rows.size(); ++i) {
        const JsonValue& row = tm_rows[i];
        const std::string loc = "turn_metrics.jsonl:" + std::to_string(i + 1);
        const JsonValue* tn = row.find("Turn");
        const JsonValue* ofn = row.find("OpeningFrame");
        if (has_terminal_schema && ofn != nullptr) {
            if (!ofn->is_int() || ofn->int_val <= 0) {
                failures.push_back({"TURN_METRICS_OPENING_FRAME_INVALID", loc + " OpeningFrame must be > 0"});
            } else {
                if (prev_valid && ofn->int_val <= prev_frame) {
                    failures.push_back({"TURN_METRICS_OPENING_FRAME_NON_MONOTONIC", loc});
                }
                if (has_full_schema && prev_has_fol_frame && ofn->int_val < prev_fol_frame) {
                    failures.push_back({"TURN_METRICS_OPENING_BEFORE_FOLLOWING", loc + " OpeningFrame precedes prior Following.Frame"});
                }
                prev_valid = true;
                prev_frame = ofn->int_val;
                if (!out_has_min_frame || ofn->int_val > out_min_board_frame) {
                    out_has_min_frame = true;
                    out_min_board_frame = ofn->int_val;
                }
            }
        }
        prev_has_fol_frame = false;
        const JsonValue* fol = row.find("Following");
        if (fol == nullptr) {
            if (has_full_schema) {
                failures.push_back({"TURN_METRICS_FOLLOWING_MISSING", loc + " missing Following object"});
            }
        } else {
            if (!fol->is_object()) {
                failures.push_back({"TURN_METRICS_FOLLOWING_INVALID", loc + " Following must be object"});
                continue;
            }
            const JsonValue* ft = fol->find("Turn");
            const JsonValue* ff = fol->find("Frame");
            const JsonValue* fs_node = fol->find("Status");
            const bool is_end = (fs_node != nullptr && fs_node->is_string() && fs_node->str_val == "EndGame");
            if (tn == nullptr || !tn->is_int() || ft == nullptr || !ft->is_int() ||
                !(ft->int_val == tn->int_val + 1 || (is_end && ft->int_val == tn->int_val))) {
                failures.push_back({"TURN_METRICS_FOLLOWING_INVALID", loc + " Following.Turn mismatch"});
            }
            if (ff != nullptr) {
                if (!ff->is_int() || ff->int_val <= 0 ||
                    (ofn != nullptr && ofn->is_int() && ff->int_val < ofn->int_val)) {
                    failures.push_back({"TURN_METRICS_FOLLOWING_INVALID", loc + " Following.Frame invalid"});
                } else {
                    prev_has_fol_frame = true;
                    prev_fol_frame = ff->int_val;
                    if (!out_has_min_frame || ff->int_val > out_min_board_frame) {
                        out_has_min_frame = true;
                        out_min_board_frame = ff->int_val;
                    }
                }
            }
        }
    }
}

void check_ordinary_actions_and_ledger(const std::vector<JsonValue>& aa_rows,
                                       const std::set<std::int64_t>& ref_turns,
                                       const JsonValue* manifest_doc,
                                       bool has_manifest,
                                       std::vector<AuditExtraFailure>& failures) {
    std::int64_t first_t = 0, last_t = 0;
    bool has_bounds = false;
    if (has_manifest && manifest_doc != nullptr) {
        const JsonValue* fn = manifest_doc->find("FirstRecordedTurn");
        const JsonValue* ln = manifest_doc->find("LastRecordedTurn");
        if (fn != nullptr && fn->is_int() && ln != nullptr && ln->is_int()) {
            first_t = fn->int_val;
            last_t = ln->int_val;
            has_bounds = true;
        }
    }
    std::int64_t applied = 0, rejected = 0, succeeded = 0, failed = 0, pending = 0;
    std::set<std::string> seen_action_ids;
    std::map<std::string, std::string> receipt_owner;
    std::set<std::string> seen_receipt_action;
    for (std::size_t i = 0; i < aa_rows.size(); ++i) {
        const JsonValue& row = aa_rows[i];
        const std::string loc = "action_audit.jsonl:" + std::to_string(i + 1);
        const JsonValue* tn = row.find("Turn");
        const JsonValue* sn = row.find("EmpireIndex");
        if (tn != nullptr && tn->is_int()) {
            const bool out_bounds = has_bounds && (tn->int_val < first_t || tn->int_val > last_t);
            const bool out_ref = !ref_turns.empty() && ref_turns.find(tn->int_val) == ref_turns.end();
            if (out_bounds || out_ref) {
                failures.push_back({"ACTION_AUDIT_TURN_OUT_OF_RANGE", loc + " T" + std::to_string(tn->int_val)});
            }
        }
        const JsonValue* out_n = row.find("Outcome");
        const std::string out_s = (out_n != nullptr && out_n->is_string()) ? out_n->str_val : "";
        if (out_s == "Applied") ++applied;
        else if (out_s == "Rejected") ++rejected;
        else if (out_s == "PendingOrUnverified") ++pending;
        const JsonValue* succ_n = row.find("Succeeded");
        const bool is_succ = (succ_n != nullptr && succ_n->is_bool() && succ_n->bool_val);
        if (is_succ) ++succeeded; else ++failed;

        const JsonValue* aid_n = row.find("ActionId");
        const std::string aid = (aid_n != nullptr && aid_n->is_string()) ? aid_n->str_val : "";
        if (!aid.empty() && !seen_action_ids.insert(aid).second) {
            failures.push_back({"ACTION_AUDIT_DUPLICATE_ACTION_ID", loc + " ActionId=" + aid});
        }
        const JsonValue* rid_n = row.find("ReceiptId");
        const std::string rid = (rid_n != nullptr && rid_n->is_string()) ? rid_n->str_val : "";
        if (!rid.empty()) {
            const std::string owner = (tn != nullptr && tn->is_int() ? std::to_string(tn->int_val) : "?") + ":" +
                                      (sn != nullptr && sn->is_int() ? std::to_string(sn->int_val) : "?");
            const auto it = receipt_owner.find(rid);
            if (it == receipt_owner.end()) receipt_owner.emplace(rid, owner);
            else if (it->second != owner) failures.push_back({"ACTION_AUDIT_DUPLICATE_RECEIPT_ID", loc + " cross-owner ReceiptId"});
            const std::string pair_key = rid + "\x1f" + aid;
            if (!seen_receipt_action.insert(pair_key).second) {
                failures.push_back({"ACTION_AUDIT_DUPLICATE_RECEIPT_ID", loc + " duplicate ReceiptId/ActionId"});
            }
        }

        if (!is_ready_like(row)) {
            const JsonValue* resp = row.find("OrderResponse");
            const JsonValue* post = row.find("PostOrderResponse");
            const JsonValue* to_n = row.find("IsTimeout");
            const JsonValue* ot_n = row.find("OrderType");
            const bool has_resp = (resp != nullptr && resp->is_string() && !resp->str_val.empty());
            const bool has_post = (post != nullptr && post->is_string() && !post->str_val.empty());
            const bool pre_dispatch_ot = (ot_n == nullptr || ot_n->is_null() ||
                                          (ot_n->is_string() && (ot_n->str_val.empty() || ot_n->str_val == "PreFlightValidation")));
            const bool explicit_not_timeout = (to_n != nullptr && to_n->is_bool() && !to_n->bool_val);
            const bool explicit_failed = (succ_n != nullptr && succ_n->is_bool() && !succ_n->bool_val);
            const bool post_absent_or_null = (post == nullptr || post->is_null());
            const bool client_preflight_reject = (out_s == "Rejected") && explicit_failed && explicit_not_timeout &&
                                                 has_resp && post_absent_or_null && pre_dispatch_ot;
            if ((out_s == "Applied" || out_s == "Rejected") && !client_preflight_reject) {
                if (!has_resp || !has_post) {
                    failures.push_back({"ACTION_AUDIT_MISSING_RESPONSE", loc});
                }
            }
            if (out_s == "Applied") {
                const bool ok_t = (to_n == nullptr) || (to_n->is_bool() && !to_n->bool_val);
                if (!is_succ || !ok_t || !str_eq_non_empty(resp, "Valid") || !str_eq_non_empty(post, "Valid")) {
                    failures.push_back({"ACTION_AUDIT_INVALID_APPLIED", loc});
                }
            }
        }
    }

    if (!has_manifest || manifest_doc == nullptr) return;
    auto check_cnt = [&](const char* key, std::int64_t expected, const char* code) {
        const JsonValue* v = manifest_doc->find(key);
        if (v == nullptr) return;
        if (!v->is_int() || v->int_val != expected) {
            failures.push_back({code, std::string(key) + " expected=" + std::to_string(expected)});
        }
    };
    check_cnt("TotalCommandsExecuted", static_cast<std::int64_t>(aa_rows.size()), "MANIFEST_COMMANDS_TOTAL_MISMATCH");
    check_cnt("AppliedOrders", applied, "MANIFEST_APPLIED_MISMATCH");
    check_cnt("RejectedOrders", rejected, "MANIFEST_REJECTED_MISMATCH");
    check_cnt("TotalCommandsSucceeded", succeeded, "MANIFEST_SUCCEEDED_MISMATCH");
    check_cnt("TotalCommandsFailed", failed, "MANIFEST_FAILED_MISMATCH");
    check_cnt("PendingOrders", pending, "MANIFEST_PENDING_ORDERS_MISMATCH");
}

void check_redacted_config(const JsonValue& manifest_doc,
                           const std::set<int>& required_seats,
                           bool require_full_fields,
                           std::vector<AuditExtraFailure>& failures) {
    const JsonValue* cfg = manifest_doc.find("RedactedConfig");
    if (cfg == nullptr || !cfg->is_object()) {
        if (require_full_fields) failures.push_back({"MANIFEST_CONFIG_MISSING", "RedactedConfig missing"});
        return;
    }
    const JsonValue* seats_n = cfg->find("PlayerSeats");
    if (seats_n != nullptr || require_full_fields) {
        std::set<int> got;
        bool ok = (seats_n != nullptr && seats_n->is_array() && !seats_n->arr_val.empty());
        if (ok) {
            for (const auto& s : seats_n->arr_val) {
                if (!s.is_int() || s.int_val < 0 || s.int_val > 63 || !got.insert(static_cast<int>(s.int_val)).second) {
                    ok = false;
                    break;
                }
            }
        }
        if (ok) {
            for (int req : required_seats) {
                if (got.find(req) == got.end()) { ok = false; break; }
            }
        }
        if (!ok) failures.push_back({"MANIFEST_PLAYER_SEATS_INVALID", "RedactedConfig.PlayerSeats empty or incomplete"});
    }
    const JsonValue* man_n = cfg->find("RequireManualBattles");
    if (man_n != nullptr || require_full_fields) {
        if (man_n == nullptr || !man_n->is_bool() || !man_n->bool_val) {
            failures.push_back({"MANIFEST_MANUAL_BATTLES_DISABLED", "RedactedConfig.RequireManualBattles must be true"});
        }
    }
}

void verify_result_object(const JsonValue& res,
                          const std::string& label,
                          const JsonValue& board_doc,
                          const std::vector<std::int64_t>& ranked,
                          const std::vector<JsonValue>& fames,
                          std::vector<AuditExtraFailure>& failures) {
    const std::string gid = board_doc.find("GameId") && board_doc.find("GameId")->is_string() ? board_doc.find("GameId")->str_val : "";
    const std::string lid = board_doc.find("LoadId") && board_doc.find("LoadId")->is_string() ? board_doc.find("LoadId")->str_val : "";
    if (!str_eq_non_empty(res.find("GameId"), gid)) failures.push_back({"GAME_RESULT_MISMATCH", label + " GameId mismatch"});
    if (!str_eq_non_empty(res.find("LoadId"), lid)) failures.push_back({"GAME_RESULT_MISMATCH", label + " LoadId mismatch"});
    const JsonValue* bt = board_doc.find("Turn");
    const JsonValue* bf = board_doc.find("SandboxFrame");
    const JsonValue* rt = res.find("Turn");
    const JsonValue* rf = res.find("SandboxFrame");
    if (bt == nullptr || !bt->is_int() || rt == nullptr || !rt->is_int() || rt->int_val != bt->int_val) {
        failures.push_back({"GAME_RESULT_MISMATCH", label + " Turn mismatch"});
    }
    if (bf == nullptr || !bf->is_int() || rf == nullptr || !rf->is_int() || rf->int_val != bf->int_val) {
        failures.push_back({"GAME_RESULT_MISMATCH", label + " SandboxFrame mismatch"});
    }
    const JsonValue* fsb = board_doc.find("FinalScoreboard");
    if (fsb != nullptr && fsb->is_object()) {
        const JsonValue* bdef = fsb->find("DefinitionName");
        const JsonValue* rdef = res.find("DefinitionName");
        if (bdef != nullptr && (rdef == nullptr || !rdef->is_string() || !bdef->is_string() || rdef->str_val != bdef->str_val)) {
            failures.push_back({"GAME_RESULT_MISMATCH", label + " DefinitionName mismatch"});
        }
        const JsonValue* btrig = fsb->find("TriggeredConditionType");
        const JsonValue* rtrig = res.find("TriggeredConditionType");
        if (btrig != nullptr && (rtrig == nullptr || !rtrig->is_string() || !btrig->is_string() || rtrig->str_val != btrig->str_val)) {
            failures.push_back({"GAME_RESULT_MISMATCH", label + " TriggeredConditionType mismatch"});
        }
    }
    const JsonValue* first = res.find("FirstPlaceEmpireIndex");
    if (ranked.empty() || first == nullptr || !first->is_int() || first->int_val != ranked[0]) {
        failures.push_back({"GAME_RESULT_WINNER_CONFLICT", label + " FirstPlaceEmpireIndex disagrees with scoreboard"});
    }
    const JsonValue* st = res.find("Standings");
    if (st == nullptr || !st->is_array() || st->arr_val.size() != ranked.size()) {
        failures.push_back({"GAME_RESULT_STANDINGS_MISMATCH", label + " Standings length mismatch"});
        return;
    }
    for (std::size_t k = 0; k < ranked.size(); ++k) {
        const JsonValue& row = st->arr_val[k];
        const std::int64_t seat = ranked[k];
        if (!row.is_object()) { failures.push_back({"GAME_RESULT_STANDINGS_MISMATCH", label + " non-object row"}); return; }
        const JsonValue* rk = row.find("Rank");
        const JsonValue* emp = row.find("EmpireIndex");
        const JsonValue* ff = row.find("FinalFame");
        if (rk == nullptr || !rk->is_int() || rk->int_val != static_cast<std::int64_t>(k + 1) ||
            emp == nullptr || !emp->is_int() || emp->int_val != seat ||
            static_cast<std::size_t>(seat) >= fames.size() || !numeric_exact_equal(ff, &fames[static_cast<std::size_t>(seat)])) {
            failures.push_back({"GAME_RESULT_STANDINGS_MISMATCH", label + " Standings[" + std::to_string(k) + "] mismatch"});
            return;
        }
    }
}

void verify_four_way_terminal(const fs::path& run_dir,
                              const std::set<std::int64_t>& ref_turns,
                              const JsonValue& manifest_doc,
                              bool has_manifest,
                              const JsonValue& board_doc,
                              bool has_board,
                              bool has_terminal_schema,
                              bool has_full_schema,
                              bool manifest_confirmed_end,
                              bool has_min_frame,
                              std::int64_t min_board_frame,
                              const std::vector<JsonValue>& tm_rows,
                              const std::vector<JsonValue>& aa_rows,
                              bool& out_has_full_terminal,
                              std::vector<AuditExtraFailure>& failures) {
    JsonValue res_doc;
    bool has_res_file = false;
    const bool res_parsed = load_json_obj_optional(run_dir / "game_result.json", "GAME_RESULT_INVALID", has_res_file, res_doc, failures);
    if (has_full_schema) {
        audit_strict_reference_and_terminal_extras(
            run_dir, ref_turns, has_manifest ? &manifest_doc : nullptr, has_manifest,
            has_board ? &board_doc : nullptr, has_board, res_parsed ? &res_doc : nullptr,
            has_res_file, res_parsed, has_min_frame, min_board_frame, tm_rows, aa_rows, failures);
    }
    const JsonValue* m_gr = has_manifest ? manifest_doc.find("GameResult") : nullptr;
    const JsonValue* m_fs = has_manifest ? manifest_doc.find("FinalStandings") : nullptr;
    const JsonValue* b_ies = has_board ? board_doc.find("InitialEndSignal") : nullptr;
    out_has_full_terminal = has_res_file || (m_gr != nullptr) || (m_fs != nullptr) || (b_ies != nullptr) || manifest_confirmed_end;

    if (has_board && has_terminal_schema) {
        const JsonValue* bt = board_doc.find("Turn");
        std::int64_t last_t = ref_turns.empty() ? 0 : *ref_turns.rbegin();
        std::int64_t first_t = ref_turns.empty() ? 0 : *ref_turns.begin();
        bool has_last = !ref_turns.empty();
        if (has_manifest) {
            if (const JsonValue* lt = manifest_doc.find("LastRecordedTurn"); lt != nullptr && lt->is_int()) { last_t = lt->int_val; has_last = true; }
            if (const JsonValue* ft = manifest_doc.find("FirstRecordedTurn"); ft != nullptr && ft->is_int()) first_t = ft->int_val;
        }
        if (bt == nullptr || !bt->is_int() || (has_last && (bt->int_val < last_t || bt->int_val > last_t + 1))) {
            failures.push_back({"SCOREBOARD_TURN_INVALID", "scoreboard Turn missing or outside [LastRecordedTurn, LastRecordedTurn+1]"});
        }
        const JsonValue* bf = board_doc.find("SandboxFrame");
        if (bf == nullptr || !bf->is_int() || bf->int_val < 0 || (has_min_frame && bf->int_val < min_board_frame)) {
            failures.push_back({"SCOREBOARD_FRAME_INVALID", "scoreboard SandboxFrame missing, negative, or earlier than turn OpeningFrame/Following"});
        }
        if (b_ies != nullptr) {
            if (!b_ies->is_object()) {
                failures.push_back({"SCOREBOARD_INITIAL_END_SIGNAL_INVALID", "InitialEndSignal must be object"});
            } else {
                const JsonValue* it = b_ies->find("Turn");
                const JsonValue* isf = b_ies->find("SandboxFrame");
                const bool bt_ok = (bt != nullptr && bt->is_int());
                const bool bf_ok = (bf != nullptr && bf->is_int());
                if (it == nullptr || !it->is_int() || it->int_val < first_t || (bt_ok && it->int_val > bt->int_val) ||
                    isf == nullptr || !isf->is_int() || isf->int_val < 0 ||
                    (bt_ok && bf_ok && it->int_val == bt->int_val && isf->int_val > bf->int_val)) {
                    failures.push_back({"SCOREBOARD_INITIAL_END_SIGNAL_INVALID", "InitialEndSignal Turn/SandboxFrame contradicts final board"});
                }
            }
        }
    }

    if (!out_has_full_terminal) return;
    if (!has_res_file) {
        failures.push_back({"GAME_RESULT_MISSING", "game_result.json is required for terminal 4-way verification"});
    }
    if (!has_board) return;
    const JsonValue* fsb = board_doc.find("FinalScoreboard");
    if (fsb == nullptr || !fsb->is_object()) return;
    const JsonValue* rn = fsb->find("RankedEmpireIndexes");
    const JsonValue* fn = fsb->find("FinalFamePerEmpireIndex");
    if (rn == nullptr || !rn->is_array() || fn == nullptr || !fn->is_array()) return;
    std::vector<std::int64_t> ranked;
    for (const auto& s : rn->arr_val) if (s.is_int()) ranked.push_back(s.int_val);
    if (ranked.size() != rn->arr_val.size() || ranked.empty()) return;

    if (has_manifest && !has_full_schema) {
        const JsonValue* m_mod = manifest_doc.find("Modules");
        const JsonValue* b_mod = board_doc.find("Modules");
        if (m_mod != nullptr && b_mod != nullptr && serialize_json_canonical(*m_mod) != serialize_json_canonical(*b_mod)) {
            failures.push_back({"SCOREBOARD_MODULES_MISMATCH", "native_scoreboard.json Modules differ from match_manifest.json"});
        }
    }
    if (res_parsed) verify_result_object(res_doc, "game_result.json", board_doc, ranked, fn->arr_val, failures);
    if (m_gr == nullptr || !m_gr->is_object()) {
        failures.push_back({"GAME_RESULT_MISMATCH", "match_manifest.json missing GameResult"});
    } else {
        verify_result_object(*m_gr, "manifest.GameResult", board_doc, ranked, fn->arr_val, failures);
        if (res_parsed && serialize_json_canonical(*m_gr) != serialize_json_canonical(res_doc)) {
            failures.push_back({"GAME_RESULT_MISMATCH", "manifest.GameResult differs from game_result.json"});
        }
    }
    if (m_fs == nullptr || !m_fs->is_array() || m_fs->arr_val.size() != ranked.size()) {
        failures.push_back({"MANIFEST_FINAL_STANDINGS_MISMATCH", "match_manifest.json FinalStandings missing or wrong length"});
    } else {
        for (std::size_t k = 0; k < ranked.size(); ++k) {
            const JsonValue& row = m_fs->arr_val[k];
            const std::int64_t seat = ranked[k];
            if (!row.is_object()) { failures.push_back({"MANIFEST_FINAL_STANDINGS_MISMATCH", "non-object FinalStandings row"}); break; }
            const JsonValue* rk = row.find("FameRank");
            const JsonValue* emp = row.find("EmpireIndex");
            const JsonValue* fe = row.find("FameExact");
            if (rk == nullptr || !rk->is_int() || rk->int_val != static_cast<std::int64_t>(k + 1) ||
                emp == nullptr || !emp->is_int() || emp->int_val != seat ||
                static_cast<std::size_t>(seat) >= fn->arr_val.size() || !numeric_exact_equal(fe, &fn->arr_val[static_cast<std::size_t>(seat)])) {
                failures.push_back({"MANIFEST_FINAL_STANDINGS_MISMATCH", "FinalStandings[" + std::to_string(k) + "] disagrees with scoreboard"});
                break;
            }
        }
    }
}

}  // namespace

void audit_sr16_consistency(const fs::path& run_dir,
                            const std::set<int>& required_seats,
                            const std::set<std::int64_t>& ref_turns,
                            const std::vector<JsonValue>& aa_rows,
                            bool aa_loaded,
                            const std::vector<JsonValue>& tm_rows,
                            bool tm_loaded,
                            const ScoreboardSummary& board,
                            const ManifestSummary& manifest,
                            std::vector<AuditExtraFailure>& out_failures) {
    JsonValue manifest_doc, board_doc;
    bool has_m_file = false, has_b_file = false;
    std::vector<AuditExtraFailure> ignored;
    const bool has_m = load_json_obj_optional(run_dir / "match_manifest.json", "MANIFEST_INVALID_JSON", has_m_file, manifest_doc, ignored);
    const bool has_b = load_json_obj_optional(run_dir / "native_scoreboard.json", "SCOREBOARD_INVALID_JSON", has_b_file, board_doc, ignored);
    const bool has_terminal_schema = manifest.has_run_id || manifest.has_total_llm_calls || board.has_schema ||
                                       (has_m && (manifest_doc.find("GameResult") != nullptr || manifest_doc.find("FinalStandings") != nullptr)) ||
                                       (has_b && board_doc.find("InitialEndSignal") != nullptr);

    bool has_min_frame = false;
    std::int64_t min_board_frame = 0;
    const bool full_schema = has_full_admission_schema(run_dir, has_m ? &manifest_doc : nullptr, has_m, has_b ? &board_doc : nullptr, has_b);
    if (tm_loaded) check_turn_metrics_frames(tm_rows, has_terminal_schema, full_schema, has_min_frame, min_board_frame, out_failures);
    if (aa_loaded) {
        check_ordinary_actions_and_ledger(aa_rows, ref_turns, has_m ? &manifest_doc : nullptr, has_m, out_failures);
        if (full_schema) audit_strict_ordinary_action_fields(aa_rows, out_failures, &run_dir);
    }

    bool has_full_terminal = false;
    const bool manifest_confirmed_end = manifest.has_confirmed_end && manifest.confirmed_game_end;
    verify_four_way_terminal(run_dir, ref_turns, manifest_doc, has_m, board_doc, has_b,
                             has_terminal_schema, full_schema, manifest_confirmed_end, has_min_frame, min_board_frame,
                             tm_rows, aa_rows, has_full_terminal, out_failures);
    if (has_m) check_redacted_config(manifest_doc, required_seats, has_full_terminal, out_failures);
}

}  // namespace native_arena
