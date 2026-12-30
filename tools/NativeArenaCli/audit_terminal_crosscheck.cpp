#include "audit_terminal_crosscheck.hpp"

#include "audit_scoreboard_manifest.hpp"

#include <cctype>
#include <map>
#include <string>

namespace native_arena {
namespace {

namespace fs = std::filesystem;

std::string pad4_tc(std::int64_t t) {
    std::string s = std::to_string(t);
    while (s.size() < 4u) s.insert(s.begin(), '0');
    return s;
}

bool is_non_empty_tc(const JsonValue* v) {
    return v != nullptr && v->is_string() && !v->str_val.empty();
}

std::string norm_dec(const std::string& raw_in) {
    if (raw_in.find('e') != std::string::npos || raw_in.find('E') != std::string::npos) return "";
    bool neg = false;
    std::size_t pos = 0u;
    if (!raw_in.empty() && (raw_in[0] == '-' || raw_in[0] == '+')) { neg = (raw_in[0] == '-'); pos = 1u; }
    const std::size_t dot = raw_in.find('.', pos);
    std::string int_p = (dot == std::string::npos) ? raw_in.substr(pos) : raw_in.substr(pos, dot - pos);
    std::string frac_p = (dot == std::string::npos) ? "" : raw_in.substr(dot + 1u);
    if (int_p.empty()) return "";
    for (char c : int_p) if (!std::isdigit(static_cast<unsigned char>(c))) return "";
    for (char c : frac_p) if (!std::isdigit(static_cast<unsigned char>(c))) return "";
    while (int_p.size() > 1u && int_p.front() == '0') int_p.erase(int_p.begin());
    while (!frac_p.empty() && frac_p.back() == '0') frac_p.pop_back();
    if (int_p == "0" && frac_p.empty()) return "0";
    return (neg ? "-" : "") + int_p + (frac_p.empty() ? "" : "." + frac_p);
}

bool num_exact_eq(const JsonValue* a, const JsonValue* b) {
    if (a == nullptr || b == nullptr) return false;
    auto to_norm = [](const JsonValue& v) -> std::string {
        if (v.is_int()) return norm_dec(std::to_string(v.int_val));
        if (v.is_double()) return norm_dec(v.raw_num);
        return "";
    };
    const std::string na = to_norm(*a);
    const std::string nb = to_norm(*b);
    return !na.empty() && na == nb;
}

bool read_json_obj(const fs::path& p,
                   const std::string& code,
                   bool& out_exists,
                   JsonValue& out_doc,
                   std::vector<AuditExtraFailure>& failures) {
    std::error_code ec;
    const fs::file_status st = fs::symlink_status(p, ec);
    out_exists = !ec && fs::exists(st);
    if (!out_exists) return false;
    if (fs::is_symlink(st) || !fs::is_regular_file(st)) {
        failures.push_back({code, p.filename().string() + " is symlink or non-file"});
        return false;
    }
    std::string raw;
    if (!read_utf8_no_bom_file(p, code, code, raw, failures)) return false;
    std::string err;
    if (!parse_json_strict(raw, out_doc, err) || !out_doc.is_object()) {
        failures.push_back({code, p.filename().string() + " invalid JSON: " + (err.empty() ? "expected object" : err)});
        return false;
    }
    return true;
}

bool index_standings_rows(const JsonValue* arr,
                          std::size_t n,
                          const std::string& label,
                          const std::string& code,
                          std::map<std::int64_t, const JsonValue*>& out_map,
                          std::vector<AuditExtraFailure>& failures) {
    out_map.clear();
    if (arr == nullptr || !arr->is_array()) {
        failures.push_back({code, label + " missing or not an array"});
        return false;
    }
    bool ok = true;
    for (std::size_t i = 0u; i < arr->arr_val.size(); ++i) {
        const JsonValue& row = arr->arr_val[i];
        if (!row.is_object()) {
            failures.push_back({code, label + "[" + std::to_string(i) + "] must be an object"});
            ok = false;
            continue;
        }
        const JsonValue* sn = row.find("EmpireIndex");
        if (sn == nullptr || !sn->is_int() || sn->int_val < 0 || static_cast<std::size_t>(sn->int_val) >= n) {
            failures.push_back({code, label + "[" + std::to_string(i) + "] invalid EmpireIndex"});
            ok = false;
            continue;
        }
        if (!out_map.emplace(sn->int_val, &row).second) {
            failures.push_back({code, label + " duplicate EmpireIndex=" + std::to_string(sn->int_val)});
            ok = false;
        }
    }
    if (out_map.size() != n) {
        failures.push_back({code, label + " seat count=" + std::to_string(out_map.size()) + " expected=" + std::to_string(n)});
        ok = false;
    }
    return ok;
}

bool extract_unique_id(const JsonValue& doc, const std::string& label, std::string& out_id, std::vector<AuditExtraFailure>& failures) {
    out_id.clear();
    const JsonValue* p = doc.find("PreparationId");
    const JsonValue* id = doc.find("Id");
    const bool has_p = is_non_empty_tc(p);
    const bool has_id = is_non_empty_tc(id);
    if (has_p && has_id && p->str_val != id->str_val) {
        failures.push_back({"REFERENCE_PREP_MISMATCH", label + " PreparationId differs from Id"});
        return false;
    }
    if (has_p) out_id = p->str_val;
    else if (has_id) out_id = id->str_val;
    return true;
}

void check_terminal_standings(const JsonValue& manifest_doc,
                              const JsonValue& board_doc,
                              const std::vector<JsonValue>& tm_rows,
                              bool tm_loaded,
                              std::vector<AuditExtraFailure>& failures) {
    const JsonValue* conf = manifest_doc.find("ConfirmedGameEnd");
    if (conf == nullptr || !conf->is_bool() || !conf->bool_val) return;
    const JsonValue* fsb = board_doc.find("FinalScoreboard");
    if (fsb == nullptr || !fsb->is_object()) return;
    const JsonValue* rn = fsb->find("RankedEmpireIndexes");
    const JsonValue* fn = fsb->find("FinalFamePerEmpireIndex");
    if (rn == nullptr || !rn->is_array() || fn == nullptr || !fn->is_array() || rn->arr_val.empty()) return;
    const std::size_t n = rn->arr_val.size();
    if (fn->arr_val.size() != n) return;
    std::vector<std::int64_t> ranks;
    ranks.reserve(n);
    std::set<std::int64_t> rank_seen;
    for (const auto& rv : rn->arr_val) {
        if (!rv.is_int() || rv.int_val < 0 || static_cast<std::size_t>(rv.int_val) >= n || !rank_seen.insert(rv.int_val).second) return;
        ranks.push_back(rv.int_val);
    }
    std::map<std::int64_t, std::int64_t> pos0_by_seat;
    for (std::size_t k = 0u; k < n; ++k) pos0_by_seat.emplace(ranks[k], static_cast<std::int64_t>(k));

    const JsonValue* bt = board_doc.find("Turn");
    const JsonValue* bf = board_doc.find("SandboxFrame");
    const JsonValue* latest_arr = manifest_doc.find("LatestStandings");
    const JsonValue* final_arr = manifest_doc.find("FinalStandings");
    const JsonValue* obs_t = manifest_doc.find("StandingsObservedTurn");
    const JsonValue* obs_f = manifest_doc.find("StandingsObservedFrame");
    const bool has_latest = (latest_arr != nullptr);
    const bool has_final = (final_arr != nullptr);

    if (obs_t != nullptr || has_latest) {
        if (bt == nullptr || !bt->is_int() || obs_t == nullptr || !obs_t->is_int() || obs_t->int_val != bt->int_val) {
            failures.push_back({"MANIFEST_STANDINGS_TIME_MISMATCH", "StandingsObservedTurn disagrees with scoreboard Turn"});
        }
    }
    if (obs_f != nullptr || has_latest) {
        if (bf == nullptr || !bf->is_int() || obs_f == nullptr || !obs_f->is_int() || obs_f->int_val != bf->int_val) {
            failures.push_back({"MANIFEST_STANDINGS_TIME_MISMATCH", "StandingsObservedFrame disagrees with scoreboard SandboxFrame"});
        }
    }

    std::map<std::int64_t, const JsonValue*> latest_map, final_map, fol_map;
    std::map<std::int64_t, bool> alive_latest, alive_final, alive_fol;
    if (has_latest && index_standings_rows(latest_arr, n, "LatestStandings", "MANIFEST_LATEST_STANDINGS_MISMATCH", latest_map, failures)) {
        for (const auto& kv : latest_map) {
            const std::int64_t seat = kv.first;
            const JsonValue& row = *kv.second;
            if (!num_exact_eq(row.find("FameExact"), &fn->arr_val[static_cast<std::size_t>(seat)])) {
                failures.push_back({"MANIFEST_LATEST_STANDINGS_MISMATCH", "LatestStandings fame mismatch seat=" + std::to_string(seat)});
            }
            const JsonValue* rk = row.find("FameRank");
            if (rk == nullptr || !rk->is_int() || rk->int_val != pos0_by_seat[seat]) {
                failures.push_back({"MANIFEST_LATEST_STANDINGS_MISMATCH", "LatestStandings 0-based FameRank mismatch seat=" + std::to_string(seat)});
            }
            const JsonValue* al = row.find("IsAlive");
            if (al == nullptr || !al->is_bool()) {
                failures.push_back({"MANIFEST_LATEST_STANDINGS_MISMATCH", "LatestStandings missing IsAlive seat=" + std::to_string(seat)});
            } else {
                alive_latest.emplace(seat, al->bool_val);
            }
        }
    }

    bool any_final_fame = false;
    if (has_final && index_standings_rows(final_arr, n, "FinalStandings", "MANIFEST_FINAL_STANDINGS_MISMATCH", final_map, failures)) {
        for (const auto& kv : final_map) {
            const std::int64_t seat = kv.first;
            const JsonValue& row = *kv.second;
            if (row.find("FameExact") != nullptr) any_final_fame = true;
            const JsonValue* rk = row.find("FameRank");
            if (rk == nullptr || !rk->is_int() || rk->int_val != pos0_by_seat[seat] + 1) {
                failures.push_back({"MANIFEST_FINAL_STANDINGS_MISMATCH", "FinalStandings 1-based FameRank mismatch seat=" + std::to_string(seat)});
            }
            const JsonValue* al = row.find("IsAlive");
            if (al != nullptr) {
                if (!al->is_bool()) {
                    failures.push_back({"MANIFEST_FINAL_STANDINGS_MISMATCH", "FinalStandings invalid IsAlive seat=" + std::to_string(seat)});
                } else {
                    alive_final.emplace(seat, al->bool_val);
                }
            } else if (!alive_latest.empty()) {
                failures.push_back({"MANIFEST_FINAL_STANDINGS_MISMATCH", "FinalStandings missing IsAlive seat=" + std::to_string(seat)});
            }
        }
    }

    // Cross-check last played turn_metrics.jsonl Following.Empires when present.
    const JsonValue* last_fol = nullptr;
    if (tm_loaded) {
        for (auto it = tm_rows.rbegin(); it != tm_rows.rend(); ++it) {
            const JsonValue* pl = it->find("Played");
            if (pl != nullptr && (!pl->is_bool() || !pl->bool_val)) continue;
            last_fol = it->find("Following");
            break;
        }
    }
    if (last_fol != nullptr && last_fol->is_object()) {
        const JsonValue* fe_arr = last_fol->find("Empires");
        bool any_fol_fame = false;
        if (fe_arr != nullptr && fe_arr->is_array()) {
            for (const auto& el : fe_arr->arr_val) {
                if (el.is_object() && el.find("FameExact") != nullptr) { any_fol_fame = true; break; }
            }
        }
        const bool strict_fol = has_latest || any_fol_fame || (any_final_fame && !alive_final.empty());
        if (strict_fol && fe_arr != nullptr) {
            if (has_latest && bt != nullptr && bt->is_int()) {
                const JsonValue* ft = last_fol->find("Turn");
                if (ft == nullptr || !ft->is_int() || ft->int_val != bt->int_val) {
                    failures.push_back({"TURN_METRICS_FOLLOWING_MISMATCH", "last Following.Turn disagrees with scoreboard Turn"});
                }
            }
            if (has_latest && bf != nullptr && bf->is_int()) {
                const JsonValue* ff = last_fol->find("Frame");
                if (ff == nullptr || !ff->is_int() || ff->int_val != bf->int_val) {
                    failures.push_back({"TURN_METRICS_FOLLOWING_MISMATCH", "last Following.Frame disagrees with scoreboard SandboxFrame"});
                }
            }
            if (index_standings_rows(fe_arr, n, "Following.Empires", "TURN_METRICS_FOLLOWING_MISMATCH", fol_map, failures)) {
                for (const auto& kv : fol_map) {
                    const std::int64_t seat = kv.first;
                    const JsonValue& row = *kv.second;
                    if (!num_exact_eq(row.find("FameExact"), &fn->arr_val[static_cast<std::size_t>(seat)])) {
                        failures.push_back({"TURN_METRICS_FOLLOWING_MISMATCH", "last Following.Empires FameExact missing or disagrees seat=" + std::to_string(seat)});
                    }
                    const JsonValue* al = row.find("IsAlive");
                    if (al == nullptr || !al->is_bool()) {
                        failures.push_back({"TURN_METRICS_FOLLOWING_MISMATCH", "last Following.Empires missing IsAlive seat=" + std::to_string(seat)});
                    } else {
                        alive_fol.emplace(seat, al->bool_val);
                    }
                }
            }
        }
    }

    for (std::size_t s = 0u; s < n; ++s) {
        const std::int64_t seat = static_cast<std::int64_t>(s);
        const bool has_l = alive_latest.count(seat) != 0u;
        const bool has_f = alive_final.count(seat) != 0u;
        const bool has_w = alive_fol.count(seat) != 0u;
        if (has_l && has_f && alive_latest[seat] != alive_final[seat]) {
            failures.push_back({"TERMINAL_ALIVE_MISMATCH", "LatestStandings vs FinalStandings IsAlive conflict seat=" + std::to_string(seat)});
        }
        if (has_l && has_w && alive_latest[seat] != alive_fol[seat]) {
            failures.push_back({"TERMINAL_ALIVE_MISMATCH", "LatestStandings vs Following IsAlive conflict seat=" + std::to_string(seat)});
        }
        if (has_f && has_w && alive_final[seat] != alive_fol[seat]) {
            failures.push_back({"TERMINAL_ALIVE_MISMATCH", "FinalStandings vs Following IsAlive conflict seat=" + std::to_string(seat)});
        }
    }
}

void check_ref_and_operator_control(const fs::path& run_dir,
                                      const std::set<int>& required_seats,
                                      const std::set<std::int64_t>& ref_turns,
                                      const JsonValue* manifest_doc,
                                      bool has_manifest,
                                      std::vector<AuditExtraFailure>& failures) {
    JsonValue ref_doc;
    bool has_ref_file = false;
    const bool has_ref = read_json_obj(run_dir / "scenario_reference.json", "REFERENCE_INVALID", has_ref_file, ref_doc, failures);
    std::string ref_prep, man_prep, exp_gid, exp_lid;
    bool exp_manual = true;
    bool has_exp_manual = false;

    if (has_manifest && manifest_doc != nullptr) {
        if (const JsonValue* g = manifest_doc->find("GameId"); is_non_empty_tc(g)) exp_gid = g->str_val;
        if (const JsonValue* l = manifest_doc->find("LastLoadId"); is_non_empty_tc(l)) exp_lid = l->str_val;
        extract_unique_id(*manifest_doc, "match_manifest.json", man_prep, failures);
        if (const JsonValue* cfg = manifest_doc->find("RedactedConfig"); cfg != nullptr && cfg->is_object()) {
            if (const JsonValue* rm = cfg->find("RequireManualBattles"); rm != nullptr && rm->is_bool()) {
                exp_manual = rm->bool_val;
                has_exp_manual = true;
            }
        }
    }

    if (has_ref) {
        extract_unique_id(ref_doc, "scenario_reference.json", ref_prep, failures);
        if (!ref_prep.empty() && !man_prep.empty() && ref_prep != man_prep) {
            failures.push_back({"REFERENCE_PREP_MISMATCH", "scenario_reference.json prep id differs from match_manifest.json"});
        }
        if (exp_gid.empty()) {
            if (const JsonValue* g = ref_doc.find("GameId"); is_non_empty_tc(g)) exp_gid = g->str_val;
        }
        if (exp_lid.empty()) {
            if (const JsonValue* l = ref_doc.find("LoadId"); is_non_empty_tc(l)) exp_lid = l->str_val;
        }
        if (const JsonValue* players = ref_doc.find("Players"); players != nullptr) {
            std::set<int> p_set;
            bool p_ok = players->is_array() && !players->arr_val.empty();
            if (p_ok) {
                for (const auto& pv : players->arr_val) {
                    if (!pv.is_int() || pv.int_val < 0 || pv.int_val > 63 || !p_set.insert(static_cast<int>(pv.int_val)).second) {
                        p_ok = false;
                        break;
                    }
                }
            }
            if (!p_ok || (!required_seats.empty() && p_set != required_seats)) {
                failures.push_back({"REFERENCE_SEATS_MISMATCH", "scenario_reference.json Players differs from required seats"});
            }
            if (p_ok && has_manifest && manifest_doc != nullptr) {
                if (const JsonValue* cfg = manifest_doc->find("RedactedConfig"); cfg != nullptr && cfg->is_object()) {
                    if (const JsonValue* ps = cfg->find("PlayerSeats"); ps != nullptr && ps->is_array()) {
                        std::set<int> m_set;
                        for (const auto& sv : ps->arr_val) if (sv.is_int()) m_set.insert(static_cast<int>(sv.int_val));
                        if (m_set != p_set) {
                            failures.push_back({"REFERENCE_SEATS_MISMATCH", "scenario_reference.json Players differs from RedactedConfig.PlayerSeats"});
                        }
                    }
                }
            }
        }
        if (const JsonValue* rm = ref_doc.find("RequireManualBattles"); rm != nullptr) {
            if (!rm->is_bool()) {
                failures.push_back({"REFERENCE_MODE_MISMATCH", "scenario_reference.json RequireManualBattles must be bool"});
            } else {
                if (has_exp_manual && rm->bool_val != exp_manual) {
                    failures.push_back({"REFERENCE_MODE_MISMATCH", "scenario_reference.json RequireManualBattles differs from RedactedConfig"});
                }
                if (!rm->bool_val) {
                    failures.push_back({"REFERENCE_MODE_MISMATCH", "scenario_reference.json RequireManualBattles must be true under strict admission"});
                }
                if (!has_exp_manual) { exp_manual = rm->bool_val; has_exp_manual = true; }
            }
        }
    }

    const std::string exp_prep = !ref_prep.empty() ? ref_prep : man_prep;
    std::error_code ec;
    const fs::path ctrl_dir = run_dir / "operator_control";
    if (!fs::exists(fs::symlink_status(ctrl_dir, ec)) || !fs::is_directory(ctrl_dir, ec)) return;

    for (std::int64_t t : ref_turns) {
        const fs::path cp = ctrl_dir / ("turn_" + pad4_tc(t) + ".json");
        bool c_exists = false;
        JsonValue cdoc;
        if (!read_json_obj(cp, "OPERATOR_CONTROL_INVALID", c_exists, cdoc, failures)) {
            if (!c_exists) failures.push_back({"OPERATOR_CONTROL_MISSING", "missing operator_control/turn_" + pad4_tc(t) + ".json"});
            continue;
        }
        const std::string loc = "operator_control/turn_" + pad4_tc(t) + ".json";
        if (const JsonValue* tn = cdoc.find("Turn"); tn == nullptr || !tn->is_int() || tn->int_val != t) {
            failures.push_back({"OPERATOR_CONTROL_MISMATCH", loc + " Turn mismatch"});
        }
        if (!exp_gid.empty()) {
            if (const JsonValue* g = cdoc.find("GameId"); !is_non_empty_tc(g) || g->str_val != exp_gid) {
                failures.push_back({"OPERATOR_CONTROL_MISMATCH", loc + " GameId mismatch"});
            }
        }
        if (!exp_lid.empty()) {
            if (const JsonValue* l = cdoc.find("LoadId"); !is_non_empty_tc(l) || l->str_val != exp_lid) {
                failures.push_back({"OPERATOR_CONTROL_MISMATCH", loc + " LoadId mismatch"});
            }
        }
        if (!exp_prep.empty()) {
            if (const JsonValue* p = cdoc.find("PreparationId"); !is_non_empty_tc(p) || p->str_val != exp_prep) {
                failures.push_back({"OPERATOR_CONTROL_PREP_MISMATCH", loc + " PreparationId differs from scenario_reference/manifest"});
            }
        }
        const JsonValue* cfg = cdoc.find("Config");
        if (cfg == nullptr || !cfg->is_object()) {
            failures.push_back({"OPERATOR_CONTROL_CONFIG_INVALID", loc + " missing Config object"});
            continue;
        }
        auto need_bool = [&](const char* key, bool expected) {
            const JsonValue* bv = cfg->find(key);
            if (bv == nullptr || !bv->is_bool() || bv->bool_val != expected) {
                failures.push_back({"OPERATOR_CONTROL_CONFIG_INVALID", loc + " Config." + key + " must be " + (expected ? "true" : "false")});
            }
        };
        need_bool("HoldTurnUntilLlmReady", true);
        need_bool("SuppressNativeAiBrainOnLlmEmpires", true);
        need_bool("AutoDelegateActiveBattlesOnEndTurn", false);
        need_bool("RequireManualBattles", has_exp_manual ? exp_manual : true);
    }
}

}  // namespace

void audit_terminal_crosscheck(const fs::path& run_dir,
                               const std::set<int>& required_seats,
                               const std::set<std::int64_t>& ref_turns,
                               const std::vector<JsonValue>& tm_rows,
                               bool tm_loaded,
                               const JsonValue* manifest_doc,
                               bool has_manifest,
                               const JsonValue* board_doc,
                               bool has_board,
                               std::vector<AuditExtraFailure>& out_failures) {
    if (has_manifest && manifest_doc != nullptr && has_board && board_doc != nullptr) {
        check_terminal_standings(*manifest_doc, *board_doc, tm_rows, tm_loaded, out_failures);
    }
    check_ref_and_operator_control(run_dir, required_seats, ref_turns, manifest_doc, has_manifest, out_failures);
}

}  // namespace native_arena
