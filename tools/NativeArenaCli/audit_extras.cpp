#include "audit_extras.hpp"

#include "audit_eliminations.hpp"
#include "audit_readiness.hpp"
#include "audit_scoreboard_manifest.hpp"
#include "secret_scan.hpp"
#include "sha256.hpp"

#include <cctype>
#include <cstdint>
#include <cstdlib>
#include <utility>

namespace native_arena {
namespace {

namespace fs = std::filesystem;

constexpr const char* kZeroHash =
    "0000000000000000000000000000000000000000000000000000000000000000";
constexpr const char* kB1BuyAllOrder = "OrderBuyAllTradeResourceAccesses";

bool is_hex64_str(const std::string& s) {
    if (s.size() != 64) return false;
    for (unsigned char c : s) {
        if (!((c >= '0' && c <= '9') || (c >= 'a' && c <= 'f') || (c >= 'A' && c <= 'F'))) {
            return false;
        }
    }
    return true;
}

std::string normalize_float_token(const std::string& raw) {
    if (raw.find('e') != std::string::npos || raw.find('E') != std::string::npos) {
        return to_lower_ascii(raw);
    }
    std::string out = raw;
    const std::size_t dot = out.find('.');
    if (dot != std::string::npos) {
        while (out.size() > dot + 2 && out.back() == '0') {
            out.pop_back();
        }
    }
    return out;
}

void write_canonical_node(const JsonValue& val, std::string& out, const std::string& exclude_key) {
    switch (val.type) {
        case JsonType::Null: out += "null"; break;
        case JsonType::Bool: out += val.bool_val ? "true" : "false"; break;
        case JsonType::Int: out += std::to_string(val.int_val); break;
        case JsonType::Double: out += normalize_float_token(val.raw_num); break;
        case JsonType::String: out += json_quote(val.str_val); break;
        case JsonType::Array:
            out.push_back('[');
            for (std::size_t i = 0; i < val.arr_val.size(); ++i) {
                if (i > 0) out.push_back(',');
                write_canonical_node(val.arr_val[i], out, "");
            }
            out.push_back(']');
            break;
        case JsonType::Object: {
            out.push_back('{');
            bool first = true;
            for (const auto& kv : val.obj_val) {
                if (!exclude_key.empty() && kv.first == exclude_key) continue;
                if (!first) out.push_back(',');
                first = false;
                out += json_quote(kv.first);
                out.push_back(':');
                write_canonical_node(kv.second, out, "");
            }
            out.push_back('}');
            break;
        }
    }
}

bool is_digits_only(const std::string& s, std::size_t start, std::size_t len) {
    if (len == 0 || start + len > s.size()) return false;
    for (std::size_t i = start; i < start + len; ++i) {
        if (!std::isdigit(static_cast<unsigned char>(s[i]))) return false;
    }
    return true;
}

bool parse_marker_path(const std::string& rel, std::int64_t& out_turn, int& out_seat) {
    const std::string prefix = "turns/turn_";
    const std::string mid = "/empire_";
    const std::string suffix = "/session_complete.marker";
    if (rel.compare(0, prefix.size(), prefix) != 0) return false;
    if (!is_digits_only(rel, prefix.size(), 4)) return false;
    const std::size_t mid_pos = prefix.size() + 4;
    if (rel.compare(mid_pos, mid.size(), mid) != 0) return false;
    const std::size_t seat_start = mid_pos + mid.size();
    const std::size_t suf_pos = rel.find(suffix, seat_start);
    if (suf_pos == std::string::npos || suf_pos + suffix.size() != rel.size()) return false;
    const std::size_t seat_len = suf_pos - seat_start;
    if (!is_digits_only(rel, seat_start, seat_len)) return false;
    out_turn = static_cast<std::int64_t>(std::strtoll(rel.substr(prefix.size(), 4).c_str(), nullptr, 10));
    out_seat = static_cast<int>(std::strtol(rel.substr(seat_start, seat_len).c_str(), nullptr, 10));
    return true;
}

struct MarkerFileEntry {
    fs::path path;
    std::int64_t turn = 0;
    int seat = 0;
};

void walk_markers(const fs::path& root,
                  const fs::path& current,
                  std::map<int, std::set<std::int64_t>>& turns_by_seat,
                  std::vector<MarkerFileEntry>& out_files,
                  std::size_t& markers_found) {
    std::error_code ec;
    fs::directory_iterator it(current, fs::directory_options::skip_permission_denied, ec);
    if (ec) return;
    fs::directory_iterator end;
    for (; it != end; it.increment(ec)) {
        if (ec) break;
        const fs::path entry = it->path();
        std::error_code st_ec;
        const fs::file_status st = fs::symlink_status(entry, st_ec);
        if (st_ec || fs::is_symlink(st)) continue;
        if (fs::is_directory(st)) {
            walk_markers(root, entry, turns_by_seat, out_files, markers_found);
            continue;
        }
        if (fs::is_regular_file(st) && path_to_utf8_portable(entry.filename()) == "session_complete.marker") {
            const std::string rel = path_to_utf8_portable(entry.lexically_relative(root));
            std::int64_t turn = 0;
            int seat = 0;
            if (parse_marker_path(rel, turn, seat)) {
                turns_by_seat[seat].insert(turn);
                out_files.push_back(MarkerFileEntry{entry, turn, seat});
                ++markers_found;
            }
        }
    }
}

bool is_sensitive_b1_key(const std::string& lower_key) {
    return lower_key == "prompt" || lower_key == "prompts" || lower_key == "decision" ||
           lower_key == "decisions" || lower_key == "reasoning" || lower_key == "reasoning_content" ||
           lower_key == "credential" || lower_key == "credentials" || lower_key == "api_key" ||
           lower_key == "apikey" || lower_key == "token" || lower_key == "authorization" ||
           lower_key == "subject" || lower_key == "body";
}

bool is_order_type_key(const std::string& key) {
    return key == "OrderType" || key == "orderType" || key == "order_type";
}

std::string trim_ascii_ex(const std::string& s) {
    std::size_t a = 0;
    while (a < s.size() && std::isspace(static_cast<unsigned char>(s[a]))) ++a;
    std::size_t b = s.size();
    while (b > a && std::isspace(static_cast<unsigned char>(s[b - 1]))) --b;
    return s.substr(a, b - a);
}

void scan_b1_node(const JsonValue& node,
                  const std::string& turn_str,
                  const std::string& seat_str,
                  const std::string& path,
                  ActionAuditSummary& out) {
    if (node.is_object()) {
        std::string cur_turn = turn_str;
        std::string cur_seat = seat_str;
        const JsonValue* tv = node.find("Turn");
        if (tv == nullptr) tv = node.find("turn");
        if (tv != nullptr) {
            if (tv->is_int()) cur_turn = std::to_string(tv->int_val);
            else if (tv->is_string()) cur_turn = tv->str_val;
        }
        const JsonValue* sv = node.find("Seat");
        if (sv == nullptr) sv = node.find("seat");
        if (sv == nullptr) sv = node.find("EmpireIndex");
        if (sv != nullptr) {
            if (sv->is_int()) cur_seat = std::to_string(sv->int_val);
            else if (sv->is_string()) cur_seat = sv->str_val;
        }
        bool matched_here = false;
        for (const auto& kv : node.obj_val) {
            if (is_order_type_key(kv.first) && kv.second.is_string() &&
                trim_ascii_ex(kv.second.str_val) == kB1BuyAllOrder && !matched_here) {
                matched_here = true;
                ++out.b1_buy_all_trade_count;
                out.b1_warnings.push_back(
                    std::string("B1 audit warning: ") + kB1BuyAllOrder + " at " +
                    (path.empty() ? "root" : path) + " (turn=" + cur_turn + ", seat=" + cur_seat + ")");
            }
        }
        for (const auto& kv : node.obj_val) {
            if (is_order_type_key(kv.first) || is_sensitive_b1_key(to_lower_ascii(kv.first))) continue;
            if (kv.second.is_object() || kv.second.is_array()) {
                const std::string next_path = path.empty() ? kv.first : (path + "." + kv.first);
                scan_b1_node(kv.second, cur_turn, cur_seat, next_path, out);
            }
        }
    } else if (node.is_array()) {
        for (std::size_t i = 0; i < node.arr_val.size(); ++i) {
            scan_b1_node(node.arr_val[i], turn_str, seat_str, path + "[" + std::to_string(i) + "]", out);
        }
    }
}

}  // namespace

bool parse_jsonl_strict_file(const fs::path& path,
                             const std::string& prefix,
                             std::vector<JsonValue>& out_rows,
                             std::vector<AuditExtraFailure>& out_failures) {
    std::string raw;
    if (!read_utf8_no_bom_file(path, prefix + "_BOM", prefix + "_INVALID_JSON", raw, out_failures)) {
        return false;
    }
    const std::string fname = path_to_utf8_portable(path.filename());
    std::size_t line_no = 0;
    std::size_t start = 0;
    while (start < raw.size()) {
        const std::size_t nl = raw.find('\n', start);
        const std::size_t end = (nl == std::string::npos) ? raw.size() : nl;
        std::string line = raw.substr(start, end - start);
        if (!line.empty() && line.back() == '\r') line.pop_back();
        start = (nl == std::string::npos) ? raw.size() : (nl + 1);
        ++line_no;
        bool all_ws = true;
        for (char c : line) {
            if (!std::isspace(static_cast<unsigned char>(c))) {
                all_ws = false;
                break;
            }
        }
        if (all_ws) {
            out_failures.push_back({prefix + "_INVALID_JSON", fname + ":" + std::to_string(line_no) + " is blank"});
            return false;
        }
        JsonValue row;
        std::string err;
        if (!parse_json_strict(line, row, err) || !row.is_object()) {
            out_failures.push_back({prefix + "_INVALID_JSON",
                                    fname + ":" + std::to_string(line_no) + " invalid JSON object: " +
                                        (err.empty() ? "expected object" : err)});
            return false;
        }
        out_rows.push_back(std::move(row));
    }
    if (out_rows.empty()) {
        out_failures.push_back({prefix + "_EMPTY", fname + " is empty"});
        return false;
    }
    return true;
}

std::string serialize_json_canonical(const JsonValue& value, const std::string& exclude_root_key) {
    std::string out;
    write_canonical_node(value, out, exclude_root_key);
    return out;
}

void audit_session_complete_markers(const fs::path& run_dir,
                                    const std::set<int>& required_seats,
                                    std::int64_t min_turns,
                                    const std::string& expected_game_id,
                                    const std::string& expected_load_id,
                                    bool strict_admission,
                                    const std::set<std::int64_t>& ref_turns,
                                    const std::map<int, std::int64_t>& elim_from_turn,
                                    MarkerCoverageSummary& out_summary,
                                    std::vector<AuditExtraFailure>& out_failures) {
    std::error_code ec;
    const fs::path turns_dir = run_dir / "turns";
    std::map<int, std::set<std::int64_t>> turns_by_seat;
    std::vector<MarkerFileEntry> marker_files;
    if (fs::is_directory(turns_dir, ec)) {
        walk_markers(run_dir, turns_dir, turns_by_seat, marker_files, out_summary.markers_found);
    }
    for (const auto& entry : marker_files) {
        const fs::path& mpath = entry.path;
        const std::int64_t mturn = entry.turn;
        const int mseat = entry.seat;
        std::string raw;
        std::vector<AuditExtraFailure> read_errs;
        if (!read_utf8_no_bom_file(mpath, "SESSION_MARKER_MISBOUND", "SESSION_MARKER_MISBOUND", raw, read_errs)) {
            if (strict_admission) out_failures.insert(out_failures.end(), read_errs.begin(), read_errs.end());
            continue;
        }
        const std::string trimmed = trim_ascii_ex(raw);
        if (!trimmed.empty() && trimmed.front() == '{') {
            JsonValue doc;
            std::string err;
            if (!parse_json_strict(trimmed, doc, err) || !doc.is_object()) {
                out_failures.push_back({"SESSION_MARKER_MISBOUND", path_to_utf8_portable(mpath.filename()) + " invalid JSON"});
                continue;
            }
            const JsonValue* tv = doc.find("Turn");
            if (tv == nullptr || !tv->is_int() || tv->int_val != mturn) {
                out_failures.push_back({"SESSION_MARKER_MISBOUND", "Turn mismatch at T" + std::to_string(mturn) + " E" + std::to_string(mseat)});
                continue;
            }
            const JsonValue* sv = doc.find("Seat");
            if (sv == nullptr) sv = doc.find("EmpireIndex");
            if (sv == nullptr || !sv->is_int() || sv->int_val != mseat) {
                out_failures.push_back({"SESSION_MARKER_MISBOUND", "Seat mismatch at T" + std::to_string(mturn) + " E" + std::to_string(mseat)});
                continue;
            }
            const JsonValue* gv = doc.find("GameId");
            if (strict_admission) {
                if (gv == nullptr || !gv->is_string() || gv->str_val.empty() ||
                    (!expected_game_id.empty() && gv->str_val != expected_game_id)) {
                    out_failures.push_back({"SESSION_MARKER_MISBOUND", "GameId missing/empty/mismatch at T" + std::to_string(mturn) + " E" + std::to_string(mseat)});
                    continue;
                }
            } else if (!expected_game_id.empty() && gv != nullptr && (!gv->is_string() || gv->str_val != expected_game_id)) {
                out_failures.push_back({"SESSION_MARKER_MISBOUND", "GameId mismatch at T" + std::to_string(mturn) + " E" + std::to_string(mseat)});
                continue;
            }
            const JsonValue* lv = doc.find("LoadId");
            if (strict_admission) {
                if (lv == nullptr || !lv->is_string() || lv->str_val.empty() ||
                    (!expected_load_id.empty() && lv->str_val != expected_load_id)) {
                    out_failures.push_back({"SESSION_MARKER_MISBOUND", "LoadId missing/empty/mismatch at T" + std::to_string(mturn) + " E" + std::to_string(mseat)});
                    continue;
                }
            } else if (!expected_load_id.empty() && lv != nullptr && (!lv->is_string() || lv->str_val != expected_load_id)) {
                out_failures.push_back({"SESSION_MARKER_MISBOUND", "LoadId mismatch at T" + std::to_string(mturn) + " E" + std::to_string(mseat)});
                continue;
            }
            if (strict_admission && !ref_turns.empty() && ref_turns.find(mturn) == ref_turns.end()) {
                out_failures.push_back({"SESSION_MARKER_MISBOUND", "turn outside played turns at T" + std::to_string(mturn) + " E" + std::to_string(mseat)});
                continue;
            }
        } else if (strict_admission) {
            out_failures.push_back({"SESSION_MARKER_MISBOUND", "non-JSON marker at T" + std::to_string(mturn) + " E" + std::to_string(mseat)});
        }
    }
    for (int seat : required_seats) {
        std::vector<std::int64_t> list;
        const auto it = turns_by_seat.find(seat);
        if (it != turns_by_seat.end()) list.assign(it->second.begin(), it->second.end());
        const std::int64_t seat_need = strict_admission
            ? required_turns_for_seat(seat, min_turns, ref_turns, elim_from_turn) : min_turns;
        bool missing_expected_turn = false;
        if (strict_admission && !ref_turns.empty()) {
            const auto s_set_it = turns_by_seat.find(seat);
            for (std::int64_t rt : ref_turns) {
                if (!is_seat_active_at_turn(seat, rt, elim_from_turn)) continue;
                if (s_set_it == turns_by_seat.end() || s_set_it->second.find(rt) == s_set_it->second.end()) {
                    missing_expected_turn = true;
                    break;
                }
            }
        }
        if (((strict_admission || out_summary.markers_found > 0) && static_cast<std::int64_t>(list.size()) < seat_need) ||
            missing_expected_turn) {
            out_failures.push_back({
                "MISSING_SESSION_COMPLETE_MARKERS",
                "seat=" + std::to_string(seat) + " markers=" + std::to_string(list.size()) +
                    " need>=" + std::to_string(seat_need)
            });
        }
        out_summary.marker_turns_by_seat.emplace(seat, std::move(list));
    }
}

void audit_action_audit_rows(const std::vector<JsonValue>& rows,
                             const std::set<int>& valid_seats,
                             bool strict_admission,
                             ActionAuditSummary& out_summary,
                             std::vector<AuditExtraFailure>& out_failures) {
    out_summary.exists = true;
    out_summary.row_count = rows.size();
    bool has_camel = false;
    bool has_pascal = false;

    for (std::size_t i = 0; i < rows.size(); ++i) {
        const JsonValue& row = rows[i];
        const std::string line_s = std::to_string(i + 1);
        const JsonValue* seat_node = row.find("EmpireIndex");
        if (seat_node != nullptr) {
            if (!seat_node->is_int() || valid_seats.find(static_cast<int>(seat_node->int_val)) == valid_seats.end()) {
                out_failures.push_back({"ACTION_AUDIT_INVALID_SEAT", "action_audit.jsonl:" + line_s});
            } else {
                ++out_summary.rows_by_seat[std::to_string(seat_node->int_val)];
            }
        }
        const JsonValue* turn_node = row.find("Turn");
        if (turn_node != nullptr && (!turn_node->is_int() || turn_node->int_val < 0)) {
            out_failures.push_back({"ACTION_AUDIT_INVALID_TURN", "action_audit.jsonl:" + line_s});
        }
        const JsonValue* phase_node = row.find("PhaseKind");
        if (phase_node != nullptr && phase_node->is_string() && !phase_node->str_val.empty()) {
            ++out_summary.phase_kinds[phase_node->str_val];
        }
        const JsonValue* out_node = row.find("Outcome");
        if (out_node != nullptr && out_node->is_string() && out_node->str_val == "PendingOrUnverified") {
            ++out_summary.pending_order_count;
            ++out_summary.unresolved_pending_count;
        }
        evaluate_ready_row(row, strict_admission, i + 1, out_summary, out_failures);
        if (row.find("prevHash") != nullptr || row.find("hash") != nullptr) has_camel = true;
        if (row.find("PrevHash") != nullptr || row.find("Hash") != nullptr) has_pascal = true;
        scan_b1_node(row, "None", "None", "records[" + std::to_string(i) + "]", out_summary);
    }

    if (!has_camel && !has_pascal) {
        out_summary.hash_chain_status = "absent";
        return;
    }
    out_summary.hash_chain_present = true;
    if (has_camel && has_pascal) {
        out_summary.hash_chain_valid = false;
        out_summary.hash_chain_status = "invalid";
        out_failures.push_back({"ACTION_AUDIT_HASH_CHAIN_MIXED_KEYS", "action_audit.jsonl mixes prevHash/hash and PrevHash/Hash"});
        return;
    }

    const std::string prev_key = has_camel ? "prevHash" : "PrevHash";
    const std::string hash_key = has_camel ? "hash" : "Hash";
    bool valid = true;
    std::string prev_hash;
    for (std::size_t i = 0; i < rows.size(); ++i) {
        const JsonValue& row = rows[i];
        const std::string line_s = std::to_string(i + 1);
        const JsonValue* prev_node = row.find(prev_key);
        const JsonValue* hash_node = row.find(hash_key);
        if (prev_node == nullptr || hash_node == nullptr) {
            out_failures.push_back({"ACTION_AUDIT_HASH_CHAIN_PARTIAL", "action_audit.jsonl:" + line_s + " missing " + prev_key + " or " + hash_key});
            valid = false;
            continue;
        }
        if (!hash_node->is_string() || !is_hex64_str(hash_node->str_val)) {
            out_failures.push_back({"ACTION_AUDIT_HASH_FORMAT_INVALID", "action_audit.jsonl:" + line_s + " invalid " + hash_key});
            valid = false;
            continue;
        }
        if (i == 0) {
            const bool genesis_ok = prev_node->is_null() ||
                                    (prev_node->is_string() && (prev_node->str_val.empty() || prev_node->str_val == kZeroHash));
            if (!genesis_ok) {
                out_failures.push_back({"ACTION_AUDIT_HASH_CHAIN_BROKEN", "action_audit.jsonl:1 invalid genesis " + prev_key});
                valid = false;
            }
        } else if (!prev_node->is_string() || to_lower_ascii(prev_node->str_val) != to_lower_ascii(prev_hash)) {
            out_failures.push_back({"ACTION_AUDIT_HASH_CHAIN_BROKEN", "action_audit.jsonl:" + line_s + " " + prev_key + " mismatch"});
            valid = false;
        }
        const std::string digest = Sha256::hash_string(serialize_json_canonical(row, hash_key));
        if (to_lower_ascii(hash_node->str_val) != digest) {
            out_failures.push_back({"ACTION_AUDIT_HASH_MISMATCH", "action_audit.jsonl:" + line_s + " SHA-256 tamper detected"});
            valid = false;
        }
        prev_hash = hash_node->str_val;
    }
    out_summary.hash_chain_valid = valid;
    out_summary.hash_chain_status = valid ? "valid" : "invalid";
}

void audit_strict_admission_checks(const std::set<int>& required_seats,
                                   std::int64_t required_turns,
                                   const std::map<int, std::set<std::int64_t>>& turns_by_seat,
                                   const std::set<std::int64_t>& tm_turns,
                                   const std::set<std::int64_t>& global_turns,
                                   const ParseStats& parse_stats,
                                   const ActionAuditSummary& actions,
                                   const ScoreboardSummary& board,
                                   const ManifestSummary& manifest,
                                   const std::map<int, std::int64_t>& elim_from_turn,
                                   const std::map<int, std::int64_t>& release_from_turn,
                                   std::vector<int>& out_recovered_seats,
                                   std::vector<AuditExtraFailure>& out_failures,
                                   bool require_recovery_phase,
                                   const std::set<std::int64_t>* invalid_tool_batch_seqs) {
    // 1. Disjoint seat turns: require >= required_turns shared across active (non-eliminated) seats.
    std::set<std::int64_t> common;
    for (std::int64_t t : global_turns) {
        const std::set<int> act = active_seats_at_turn(required_seats, t, elim_from_turn);
        bool all_present = !act.empty();
        for (int seat : act) {
            const auto it = turns_by_seat.find(seat);
            if (it == turns_by_seat.end() || it->second.find(t) == it->second.end()) {
                all_present = false;
                break;
            }
        }
        if (all_present) common.insert(t);
    }
    if (static_cast<std::int64_t>(common.size()) < required_turns) {
        out_failures.push_back({"DISJOINT_SEAT_TURNS",
                                "commonTurns=" + std::to_string(common.size()) +
                                    " need>=" + std::to_string(required_turns)});
    }
    // The minimum-turn threshold must not hide a missing original caller
    // just because this is the last played turn before a verified loss.
    for (const auto& loss : elim_from_turn) {
        if (static_cast<std::int64_t>(common.size()) >= required_turns &&
            loss.second > 0 && required_seats.count(loss.first) != 0u &&
            tm_turns.count(loss.second - 1) != 0u && common.count(loss.second - 1) == 0u) {
            out_failures.push_back({"DISJOINT_SEAT_TURNS", "incomplete opening calls before loss at T" +
                                                        std::to_string(loss.second - 1)});
            break;
        }
    }
    // 1b. Strict contiguous completed turns (turn_gap) + per-turn exact unique valid-ready seat coverage.
    if (!common.empty()) {
        std::vector<std::int64_t> sorted_common(common.begin(), common.end());
        for (std::size_t i = 1; i < sorted_common.size(); ++i) {
            if (sorted_common[i] != sorted_common[i - 1] + 1) {
                out_failures.push_back({"STRICT_ADMISSION_TURN_GAP",
                                        "gap between T" + std::to_string(sorted_common[i - 1]) +
                                            " and T" + std::to_string(sorted_common[i])});
                break;
            }
        }
        for (std::int64_t t : sorted_common) {
            const auto t_it = actions.valid_ready_counts_by_turn_seat.find(t);
            if (t_it == actions.valid_ready_counts_by_turn_seat.end()) {
                out_failures.push_back({"MISSING_READY_SEAT", "T" + std::to_string(t) + " has no valid ready rows"});
                continue;
            }
            for (int seat : active_seats_at_turn(required_seats, t, release_from_turn)) {
                const auto s_it = t_it->second.find(seat);
                if (s_it == t_it->second.end() || s_it->second == 0) {
                    out_failures.push_back({"MISSING_READY_SEAT",
                                            "T" + std::to_string(t) + " missing valid ready for seat=" + std::to_string(seat)});
                } else if (s_it->second > 1) {
                    out_failures.push_back({"DUPLICATE_READY_SEAT",
                                            "T" + std::to_string(t) + " duplicate valid ready for seat=" + std::to_string(seat) +
                                                " count=" + std::to_string(s_it->second)});
                }
            }
        }
    }
    // 2. Manifest status, turns completed, and last recorded turn.
    if (!manifest.present) {
        out_failures.push_back({"MANIFEST_MISSING", "match_manifest.json is required under --strict-admission"});
    } else {
        if (!manifest.has_status || manifest.status != "Completed") {
            out_failures.push_back({"MANIFEST_STATUS_NOT_COMPLETED",
                                    "status=" + (manifest.has_status ? manifest.status : "(missing)")});
        }
        if (!manifest.has_total_turns || manifest.total_turns_completed < required_turns) {
            out_failures.push_back({"MANIFEST_TURNS_INSUFFICIENT",
                                    "totalTurnsCompleted=" +
                                        (manifest.has_total_turns ? std::to_string(manifest.total_turns_completed) : "(missing)") +
                                        " need>=" + std::to_string(required_turns)});
        }
        const std::set<std::int64_t>& ref_turns = tm_turns.empty() ? global_turns : tm_turns;
        const std::int64_t expected_completed = tm_turns.empty()
                                                    ? static_cast<std::int64_t>(common.size())
                                                    : static_cast<std::int64_t>(tm_turns.size());
        if (manifest.has_total_turns && manifest.total_turns_completed != expected_completed) {
            out_failures.push_back({"MANIFEST_COMPLETED_TURNS_MISMATCH",
                                    "totalTurnsCompleted=" + std::to_string(manifest.total_turns_completed) +
                                        " expected=" + std::to_string(expected_completed)});
        }
        if (manifest.has_last_recorded_turn && !ref_turns.empty() &&
            manifest.last_recorded_turn != *ref_turns.rbegin()) {
            out_failures.push_back({"MANIFEST_LAST_TURN_MISMATCH",
                                    "manifestLast=" + std::to_string(manifest.last_recorded_turn) +
                                        " observedLast=" + std::to_string(*ref_turns.rbegin())});
        }
    }
    // 3. Per-turn-per-seat ParseSucceeded == true & 0 missing rows.
    finalize_parse_checks(parse_stats, required_seats, common, elim_from_turn, out_recovered_seats, out_failures, require_recovery_phase, invalid_tool_batch_seqs);
    // 4. Scoreboard game/load binding & endgame consistency.
    if (board.present && manifest.present) {
        if (!board.game_id.empty() && !manifest.game_id.empty() && board.game_id != manifest.game_id) {
            out_failures.push_back({"SCOREBOARD_GAME_ID_MISMATCH", "scoreboard GameId differs from manifest GameId"});
        }
        if (!board.load_id.empty() && !manifest.last_load_id.empty() && board.load_id != manifest.last_load_id) {
            out_failures.push_back({"SCOREBOARD_LOAD_ID_MISMATCH", "scoreboard LoadId differs from manifest LastLoadId"});
        }
        if (manifest.confirmed_game_end && !board.end_game_status.empty() && board.end_game_status != "EndGame") {
            out_failures.push_back({"SCOREBOARD_ENDGAME_STATUS_MISMATCH", "EndGameStatus=" + board.end_game_status});
        }
    }
    // 5. Failed EndTurnReady & absent hash chain.
    if (actions.failed_ready_count > 0) {
        out_failures.push_back({"END_TURN_READY_FAILED", "failedReadyCount=" + std::to_string(actions.failed_ready_count)});
    }
    if (actions.exists && !actions.hash_chain_present) {
        out_failures.push_back({"ACTION_AUDIT_HASH_CHAIN_ABSENT", "action_audit.jsonl lacks R24 PrevHash/Hash chain"});
    }
}

}  // namespace native_arena
