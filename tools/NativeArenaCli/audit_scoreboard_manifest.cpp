#include "audit_scoreboard_manifest.hpp"

#include "json_mini.hpp"
#include "secret_scan.hpp"

#include <algorithm>
#include <cctype>
#include <cerrno>
#include <cstdint>
#include <cstdlib>
#include <fstream>
#include <set>
#include <sstream>
#include <utility>

namespace native_arena {
namespace {

namespace fs = std::filesystem;

std::string trim_ascii_sm(const std::string& s) {
    std::size_t a = 0;
    while (a < s.size() && std::isspace(static_cast<unsigned char>(s[a]))) ++a;
    std::size_t b = s.size();
    while (b > a && std::isspace(static_cast<unsigned char>(s[b - 1]))) --b;
    return s.substr(a, b - a);
}

bool parse_decimal_trunc_i64(const std::string& raw_in, std::int64_t& out_val) {
    const std::string s = trim_ascii_sm(raw_in);
    if (s.empty()) return false;
    std::size_t pos = 0;
    bool neg = false;
    if (s[pos] == '-' || s[pos] == '+') {
        neg = (s[pos] == '-');
        ++pos;
    }
    if (pos >= s.size() || s.find('e') != std::string::npos || s.find('E') != std::string::npos) {
        return false;
    }
    const std::size_t int_start = pos;
    while (pos < s.size() && std::isdigit(static_cast<unsigned char>(s[pos]))) ++pos;
    if (pos == int_start) return false;
    const std::string int_part = s.substr(int_start, pos - int_start);
    if (pos < s.size()) {
        if (s[pos] != '.') return false;
        ++pos;
        const std::size_t frac_start = pos;
        while (pos < s.size() && std::isdigit(static_cast<unsigned char>(s[pos]))) ++pos;
        if (pos == frac_start || pos != s.size()) return false;
    }
    const std::string signed_int = (neg ? "-" : "") + int_part;
    char* endptr = nullptr;
    errno = 0;
    const long long parsed = std::strtoll(signed_int.c_str(), &endptr, 10);
    if (errno != 0 || endptr != signed_int.c_str() + signed_int.size()) return false;
    out_val = static_cast<std::int64_t>(parsed);
    return true;
}

bool parse_fame_trunc_i64(const JsonValue& node, std::int64_t& out_val) {
    if (node.is_int()) {
        out_val = node.int_val;
        return true;
    }
    if (node.is_double()) return parse_decimal_trunc_i64(node.raw_num, out_val);
    if (node.is_string()) return parse_decimal_trunc_i64(node.str_val, out_val);
    return false;
}

bool extract_standings(const JsonValue& doc,
                       std::vector<std::pair<std::int64_t, std::int64_t>>& observed,
                       std::vector<std::int64_t>& ranked_out,
                       std::string& err) {
    const JsonValue* board = doc.find("FinalScoreboard");
    if (board != nullptr && board->is_object()) {
        const JsonValue* ranked = board->find("RankedEmpireIndexes");
        const JsonValue* fames = board->find("FinalFamePerEmpireIndex");
        if (ranked == nullptr || !ranked->is_array() || ranked->arr_val.empty() ||
            fames == nullptr || !fames->is_array()) {
            err = "FinalScoreboard missing RankedEmpireIndexes or FinalFamePerEmpireIndex";
            return false;
        }
        std::set<std::int64_t> seen;
        for (const auto& seat_node : ranked->arr_val) {
            if (!seat_node.is_int() || seat_node.int_val < 0 ||
                seen.find(seat_node.int_val) != seen.end() ||
                static_cast<std::size_t>(seat_node.int_val) >= fames->arr_val.size()) {
                err = "invalid or duplicate ranked seat in FinalScoreboard";
                return false;
            }
            const JsonValue& fame_node = fames->arr_val[static_cast<std::size_t>(seat_node.int_val)];
            std::int64_t fame_i = 0;
            if (fame_node.is_null() || !parse_fame_trunc_i64(fame_node, fame_i)) {
                err = "invalid or null fame entry for ranked seat";
                return false;
            }
            seen.insert(seat_node.int_val);
            observed.emplace_back(seat_node.int_val, fame_i);
            ranked_out.push_back(seat_node.int_val);
        }
        const JsonValue* num_emp = doc.find("NumberOfMajorEmpires");
        if (num_emp != nullptr && num_emp->is_int() && num_emp->int_val >= 0) {
            if (static_cast<std::int64_t>(seen.size()) != num_emp->int_val) {
                err = "RankedEmpireIndexes does not cover 0..NumberOfMajorEmpires-1";
                return false;
            }
            for (std::int64_t s = 0; s < num_emp->int_val; ++s) {
                if (seen.find(s) == seen.end()) {
                    err = "RankedEmpireIndexes missing expected seat";
                    return false;
                }
            }
        }
        return true;
    }

    const JsonValue* standings = doc.find("Standings");
    if (standings != nullptr && standings->is_array() && !standings->arr_val.empty()) {
        std::set<std::int64_t> seen;
        for (const auto& row : standings->arr_val) {
            if (!row.is_object()) {
                err = "Standings entry must be an object";
                return false;
            }
            const JsonValue* emp_i = row.find("EmpireIndex");
            const JsonValue* seat_k = row.find("seat");
            const JsonValue* ff = row.find("FinalFame");
            const JsonValue* fk = row.find("fame");
            const JsonValue* seat_node = nullptr;
            const JsonValue* fame_node = nullptr;
            if (seat_k != nullptr && fk != nullptr && emp_i == nullptr && ff == nullptr) {
                seat_node = seat_k;
                fame_node = fk;
            } else if (emp_i != nullptr && ff != nullptr && seat_k == nullptr && fk == nullptr) {
                seat_node = emp_i;
                fame_node = ff;
            } else {
                err = "standing must contain ('seat','fame') or ('EmpireIndex','FinalFame')";
                return false;
            }
            std::int64_t fame_i = 0;
            if (!seat_node->is_int() || seat_node->int_val < 0 ||
                seen.find(seat_node->int_val) != seen.end() ||
                !parse_fame_trunc_i64(*fame_node, fame_i)) {
                err = "invalid standing seat or fame";
                return false;
            }
            seen.insert(seat_node->int_val);
            observed.emplace_back(seat_node->int_val, fame_i);
            ranked_out.push_back(seat_node->int_val);
        }
        return true;
    }

    err = "native_scoreboard.json missing FinalScoreboard or Standings";
    return false;
}

}  // namespace

bool read_utf8_no_bom_file(const fs::path& path,
                           const std::string& bom_code,
                           const std::string& io_code,
                           std::string& out_text,
                           std::vector<AuditExtraFailure>& failures) {
    std::error_code ec;
    const fs::file_status st = fs::symlink_status(path, ec);
    const std::string fname = path_to_utf8_portable(path.filename());
    if (ec || !fs::is_regular_file(st) || fs::is_symlink(st)) {
        failures.push_back({io_code, "missing or symlinked file: " + fname});
        return false;
    }
    std::ifstream in(path, std::ios::binary);
    if (!in.is_open()) {
        failures.push_back({io_code, "failed reading " + fname});
        return false;
    }
    std::ostringstream ss;
    ss << in.rdbuf();
    if (in.bad()) {
        failures.push_back({io_code, "I/O error reading " + fname});
        return false;
    }
    std::string raw = ss.str();
    if (has_utf8_bom(raw)) {
        failures.push_back({bom_code, fname + " starts with UTF-8 BOM"});
        return false;
    }
    std::string utf8_err;
    if (!is_valid_utf8(raw, utf8_err)) {
        failures.push_back({io_code, fname + " is not valid UTF-8: " + utf8_err});
        return false;
    }
    out_text = std::move(raw);
    return true;
}

void audit_native_scoreboard(const fs::path& run_dir,
                             bool require_scoreboard,
                             ScoreboardSummary& out_summary,
                             std::vector<AuditExtraFailure>& out_failures) {
    out_summary.required = require_scoreboard;
    const fs::path path = run_dir / "native_scoreboard.json";
    std::error_code ec;
    if (!fs::exists(path, ec)) {
        if (require_scoreboard) {
            out_failures.push_back({"SCOREBOARD_MISSING", "native_scoreboard.json is required but missing"});
        }
        return;
    }
    out_summary.present = true;
    std::string text;
    if (!read_utf8_no_bom_file(path, "SCOREBOARD_BOM", "SCOREBOARD_INVALID_JSON", text, out_failures)) {
        out_summary.has_rule_matched = true;
        out_summary.rule_matched = false;
        return;
    }
    JsonValue doc;
    std::string err;
    std::vector<std::pair<std::int64_t, std::int64_t>> observed;
    if (!parse_json_strict(text, doc, err) || !doc.is_object() ||
        !extract_standings(doc, observed, out_summary.ranked_seats, err)) {
        out_summary.has_rule_matched = true;
        out_summary.rule_matched = false;
        out_failures.push_back({"SCOREBOARD_MALFORMED", "native_scoreboard.json invalid: " + (err.empty() ? "expected object" : err)});
        return;
    }
    out_summary.has_ranked = true;
    out_summary.has_schema = (doc.find("Schema") != nullptr);
    const JsonValue* gid = doc.find("GameId");
    if (gid != nullptr && gid->is_string()) out_summary.game_id = gid->str_val;
    const JsonValue* lid = doc.find("LoadId");
    if (lid != nullptr && lid->is_string()) out_summary.load_id = lid->str_val;
    const JsonValue* rid = doc.find("RunId");
    if (rid != nullptr) {
        out_summary.has_run_id = true;
        if (rid->is_string()) out_summary.run_id = rid->str_val;
    }
    const JsonValue* pv = doc.find("PluginVersion");
    if (pv != nullptr) {
        out_summary.has_plugin_version = true;
        if (pv->is_string()) out_summary.plugin_version = pv->str_val;
    }
    const JsonValue* css = doc.find("CurrentSandboxState");
    if (css != nullptr) {
        out_summary.has_sandbox_state = true;
        if (css->is_string()) out_summary.sandbox_state = css->str_val;
    }
    const JsonValue* bt = doc.find("Turn");
    if (bt != nullptr) {
        out_summary.has_turn = true;
        if (bt->is_int()) {
            out_summary.turn_valid = true;
            out_summary.turn = bt->int_val;
        }
    }
    const JsonValue* board_obj = doc.find("FinalScoreboard");
    const JsonValue* eg_board = (board_obj != nullptr && board_obj->is_object()) ? board_obj->find("EndGameStatus") : nullptr;
    if (eg_board != nullptr) {
        out_summary.has_board_end_game_status = true;
        if (eg_board->is_string()) out_summary.board_end_game_status = eg_board->str_val;
    }
    const JsonValue* eg_top = doc.find("EndGameStatus");
    if (eg_top != nullptr) {
        out_summary.has_top_end_game_status = true;
        if (eg_top->is_string()) out_summary.top_end_game_status = eg_top->str_val;
    }
    const JsonValue* eg = eg_board != nullptr ? eg_board : eg_top;
    if (eg != nullptr && eg->is_string()) out_summary.end_game_status = eg->str_val;
    auto expected = observed;
    std::sort(expected.begin(), expected.end(),
              [](const std::pair<std::int64_t, std::int64_t>& a, const std::pair<std::int64_t, std::int64_t>& b) {
                  if (a.second != b.second) return a.second > b.second;
                  return a.first > b.first;
              });
    const bool matched = (observed == expected);
    out_summary.has_rule_matched = true;
    out_summary.rule_matched = matched;
    const JsonValue* witness = doc.find("NativeTieBreakRuleMatched");
    if (witness != nullptr) {
        if (!witness->is_bool()) {
            out_failures.push_back({"SCOREBOARD_WITNESS_DISAGREEMENT", "NativeTieBreakRuleMatched must be bool"});
        } else {
            out_summary.has_witness = true;
            out_summary.witness_reported = witness->bool_val;
            if (witness->bool_val != matched) {
                out_failures.push_back({"SCOREBOARD_WITNESS_DISAGREEMENT", "NativeTieBreakRuleMatched disagrees with audited order"});
            }
        }
    }
    if (!matched) {
        out_failures.push_back({"SCOREBOARD_TIE_BREAK_MISMATCH", "native_scoreboard.json differs from FameScoreEmpireSorter"});
    }
}

void audit_match_manifest(const fs::path& run_dir,
                          ManifestSummary& out_summary,
                          std::vector<AuditExtraFailure>& out_failures) {
    const fs::path path = run_dir / "match_manifest.json";
    std::error_code ec;
    if (!fs::exists(path, ec)) {
        return;
    }
    out_summary.present = true;
    std::string text;
    if (!read_utf8_no_bom_file(path, "MANIFEST_BOM", "MANIFEST_INVALID_JSON", text, out_failures)) {
        return;
    }
    JsonValue doc;
    std::string err;
    if (!parse_json_strict(text, doc, err) || !doc.is_object()) {
        out_failures.push_back({"MANIFEST_INVALID_JSON", "match_manifest.json invalid: " + (err.empty() ? "expected object" : err)});
        return;
    }
    const JsonValue* status = doc.find("Status");
    if (status != nullptr && status->is_string()) {
        out_summary.has_status = true;
        out_summary.status = status->str_val;
    }
    const JsonValue* turns = doc.find("TotalTurnsCompleted");
    if (turns != nullptr && turns->is_int()) {
        out_summary.has_total_turns = true;
        out_summary.total_turns_completed = turns->int_val;
    }
    const JsonValue* ended = doc.find("ConfirmedGameEnd");
    if (ended != nullptr) {
        out_summary.has_confirmed_end = true;
        if (ended->is_bool()) {
            out_summary.confirmed_end_is_bool = true;
            out_summary.confirmed_game_end = ended->bool_val;
        }
    }
    const JsonValue* last_turn = doc.find("LastRecordedTurn");
    if (last_turn != nullptr) {
        out_summary.has_last_recorded_turn = true;
        if (last_turn->is_int()) {
            out_summary.last_recorded_turn_valid = true;
            out_summary.last_recorded_turn = last_turn->int_val;
        }
    }
    const JsonValue* first_turn = doc.find("FirstRecordedTurn");
    if (first_turn != nullptr) {
        out_summary.has_first_recorded_turn = true;
        if (first_turn->is_int()) {
            out_summary.first_recorded_turn_valid = true;
            out_summary.first_recorded_turn = first_turn->int_val;
        }
    }
    const JsonValue* nme = doc.find("NumberOfMajorEmpires");
    if (nme != nullptr) {
        out_summary.has_num_major_empires = true;
        if (nme->is_int()) {
            out_summary.num_major_empires_valid = true;
            out_summary.num_major_empires = nme->int_val;
        }
    }
    const JsonValue* po = doc.find("PendingOrders");
    if (po != nullptr) {
        out_summary.has_pending_orders = true;
        if (po->is_int()) {
            out_summary.pending_orders_valid = true;
            out_summary.pending_orders = po->int_val;
        }
    }
    const JsonValue* tlc = doc.find("TotalLlmCalls");
    if (tlc != nullptr) {
        out_summary.has_total_llm_calls = true;
        if (tlc->is_int()) {
            out_summary.total_llm_calls_valid = true;
            out_summary.total_llm_calls = tlc->int_val;
        }
    }
    const JsonValue* tcr = doc.find("TurnControlRows");
    if (tcr != nullptr) {
        out_summary.has_turn_control_rows = true;
        if (tcr->is_int()) {
            out_summary.turn_control_rows_valid = true;
            out_summary.turn_control_rows = tcr->int_val;
        }
    }
    const JsonValue* rid = doc.find("RunId");
    if (rid != nullptr) {
        out_summary.has_run_id = true;
        if (rid->is_string()) out_summary.run_id = rid->str_val;
    }
    const JsonValue* pv = doc.find("PluginVersion");
    if (pv != nullptr) {
        out_summary.has_plugin_version = true;
        if (pv->is_string()) out_summary.plugin_version = pv->str_val;
    }
    const JsonValue* gid = doc.find("GameId");
    if (gid != nullptr && gid->is_string()) out_summary.game_id = gid->str_val;
    const JsonValue* lid = doc.find("LastLoadId");
    if (lid != nullptr && lid->is_string()) out_summary.last_load_id = lid->str_val;
    const JsonValue* redacted = doc.find("RedactedConfig");
    if (redacted != nullptr && redacted->is_object()) {
        auto check_profile = [&](const std::string& label, const JsonValue* profile) {
            if (profile == nullptr || !profile->is_object()) return;
            const JsonValue* model = profile->find("Model");
            if (model != nullptr && model->is_string() &&
                to_lower_ascii(model->str_val).find("1017") != std::string::npos) {
                ++out_summary.models_1017_hits;
                out_failures.push_back({"MANIFEST_MODEL_1017", "RedactedConfig." + label + ".Model contains 1017"});
            }
        };
        check_profile("DefaultModelProfile", redacted->find("DefaultModelProfile"));
        const JsonValue* overrides = redacted->find("EmpireModelOverrides");
        if (overrides != nullptr && overrides->is_object()) {
            for (const auto& kv : overrides->obj_val) {
                check_profile("EmpireModelOverrides[" + kv.first + "]", &kv.second);
            }
        }
    }
}

void write_audit_extras_json(std::ostream& out_json,
                             const MarkerCoverageSummary& markers,
                             const ActionAuditSummary& actions,
                             const ScoreboardSummary& board,
                             const ManifestSummary& manifest) {
    out_json << "  \"turnCoverage\": {\"markersFound\":" << markers.markers_found
             << ",\"completedMarkerTurnsBySeat\":{";
    std::size_t mi = 0;
    for (const auto& kv : markers.marker_turns_by_seat) {
        if (mi++ > 0) out_json << ",";
        out_json << json_quote(std::to_string(kv.first)) << ":[";
        for (std::size_t j = 0; j < kv.second.size(); ++j) {
            if (j > 0) out_json << ",";
            out_json << kv.second[j];
        }
        out_json << "]";
    }
    out_json << "}},\n";

    out_json << "  \"actionAudit\":{\"exists\":" << (actions.exists ? "true" : "false")
             << ",\"rowCount\":" << actions.row_count
             << ",\"hashChainPresent\":" << (actions.hash_chain_present ? "true" : "false")
             << ",\"hashChainValid\":" << (actions.hash_chain_present ? (actions.hash_chain_valid ? "true" : "false") : "null")
             << ",\"hashChainStatus\":" << json_quote(actions.hash_chain_status)
             << ",\"legacyReadyCount\":" << actions.legacy_ready_count
             << ",\"failedReadyCount\":" << actions.failed_ready_count
             << ",\"pendingOrderCount\":" << actions.pending_order_count
             << ",\"verifiedInTransitOrderCount\":" << actions.verified_in_transit_count
             << ",\"verifiedDeferredSettledCount\":" << actions.verified_deferred_settled_count
             << ",\"unresolvedPendingOrderCount\":" << actions.unresolved_pending_count
             << ",\"b1BuyAllTradeCount\":" << actions.b1_buy_all_trade_count
             << ",\"b1Warnings\":[";
    for (std::size_t i = 0; i < actions.b1_warnings.size(); ++i) {
        if (i > 0) out_json << ",";
        out_json << json_quote(actions.b1_warnings[i]);
    }
    out_json << "],\"rowsBySeat\":{";
    std::size_t ri = 0;
    for (const auto& kv : actions.rows_by_seat) {
        if (ri++ > 0) out_json << ",";
        out_json << json_quote(kv.first) << ":" << kv.second;
    }
    out_json << "},\"phaseKinds\":{";
    std::size_t pi = 0;
    for (const auto& kv : actions.phase_kinds) {
        if (pi++ > 0) out_json << ",";
        out_json << json_quote(kv.first) << ":" << kv.second;
    }
    out_json << "}},\n";

    out_json << "  \"scoreboard\":{\"present\":" << (board.present ? "true" : "false")
             << ",\"required\":" << (board.required ? "true" : "false")
             << ",\"scoreboardRuleMatched\":" << (board.has_rule_matched ? (board.rule_matched ? "true" : "false") : "null")
             << ",\"witnessReported\":" << (board.has_witness ? (board.witness_reported ? "true" : "false") : "null")
             << ",\"rankedSeats\":";
    if (!board.has_ranked) {
        out_json << "null";
    } else {
        out_json << "[";
        for (std::size_t i = 0; i < board.ranked_seats.size(); ++i) {
            if (i > 0) out_json << ",";
            out_json << board.ranked_seats[i];
        }
        out_json << "]";
    }
    out_json << "},\n";

    out_json << "  \"manifest\":{\"present\":" << (manifest.present ? "true" : "false")
             << ",\"status\":" << (manifest.has_status ? json_quote(manifest.status) : "null")
             << ",\"totalTurnsCompleted\":" << (manifest.has_total_turns ? std::to_string(manifest.total_turns_completed) : "null")
             << ",\"confirmedGameEnd\":" << (manifest.has_confirmed_end ? (manifest.confirmed_game_end ? "true" : "false") : "null")
             << ",\"models1017Hits\":" << manifest.models_1017_hits << "},\n";
}

}  // namespace native_arena
