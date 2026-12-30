#pragma once

#include "audit_eliminations.hpp"
#include "audit_scoreboard_manifest.hpp"
#include "gzip_inflate.hpp"
#include "sha256.hpp"

#include <algorithm>
#include <climits>
#include <cstdint>
#include <filesystem>
#include <map>
#include <set>
#include <string>
#include <system_error>
#include <vector>

namespace native_arena::release_detail {

// The opening still owns the model-call and parse obligations. Only an
// independently recorded loss before dispatch can move a release boundary.
using Bounds = std::map<int, std::int64_t>;
using Seats = std::set<int>;
using Rows = std::vector<JsonValue>;
using Time = std::int64_t;
// No frame or seat has been observed until a nonnegative identifier is read.
inline constexpr int NoIndex = -1; // native-sentinel: Invalid or unobserved nonnegative index.
// A barrier release has no model round and cannot be a player tool receipt.
inline constexpr int NoPlayerRound = -1; // native-sentinel: Required wire marker for barrier records.
using Path = std::filesystem::path;

inline const JsonValue& at(const JsonValue& obj, const char* key) {
    static const JsonValue absent;
    const auto* value = obj.find(key);
    return value ? *value : absent;
}

inline bool flag(const JsonValue& obj, const char* key, bool expected = true) {
    const auto& v = at(obj, key);
    return v.is_bool() && v.bool_val == expected;
}

inline bool number(const JsonValue& obj, const char* key, Time expected) {
    const auto& v = at(obj, key);
    return v.is_int() && v.int_val == expected;
}

inline bool nil(const JsonValue& obj, const char* key) {
    const auto* v = obj.find(key);
    return v && v->is_null();
}

inline int index(const JsonValue& obj, const char* key) {
    const auto& v = at(obj, key);
    return v.is_int() && v.int_val >= 0 && v.int_val <= INT_MAX ? static_cast<int>(v.int_val) : NoIndex;
}

inline std::string word(const JsonValue& obj, const char* key) {
    const auto& v = at(obj, key);
    return v.is_string() && v.str_val.find_first_not_of(" \r\n\t") != std::string::npos ? v.str_val : "";
}

inline bool same(const JsonValue& obj, const JsonValue& m, bool run, bool optional = false) {
    return ((optional && !obj.find("GameId")) || word(obj, "GameId") == word(m, "GameId")) &&
           ((optional && !obj.find("LoadId")) || word(obj, "LoadId") == word(m, "LastLoadId")) &&
           ((!run && !obj.find("RunId")) || word(obj, "RunId") == word(m, "RunId"));
}

inline bool playable(const std::string& status) {
    return status == "NotEnded" || status == "InProgress" || status == "None" ||
           status == "LastTurn" || status == "Undefined";
}

inline bool empty_array(const JsonValue& doc, const char* key) {
    const auto& v = at(doc, key);
    return v.is_array() && v.arr_val.empty();
}

inline bool members(const JsonValue& v, const Seats& all) {
    Seats seen;
    if (!v.is_array()) return false;
    for (const auto& id : v.arr_val) {
        if (!id.is_int() || id.int_val < 0 || id.int_val > INT_MAX ||
            !seen.insert(static_cast<int>(id.int_val)).second) return false;
    }
    return seen == all;
}

inline bool roster(const JsonValue& list, const Seats& all, Seats& alive, bool controls = false) {
    Seats seen;
    alive.clear();
    if (!list.is_array()) return false;
    for (const auto& e : list.arr_val) {
        const int seat = index(e, "EmpireIndex");
        if (!all.count(seat) || !seen.insert(seat).second || !at(e, "IsAlive").is_bool()) return false;
        if (controls && !flag(e, "IsLlmControlled")) return false;
        if (flag(e, "IsAlive")) {
            if (controls && (!flag(e, "IsEngineReady", false) ||
                !flag(e, "HasSubmittedEndTurnForCurrentTurn", false))) return false;
            alive.insert(seat);
        }
    }
    return seen == all;
}

inline bool hook(const JsonValue& d, Time t) {
    const auto& last = at(d, "LastCheckedTurn");
    return flag(d, "HookBound") && flag(d, "Enabled") && number(d, "ReadFailures", 0) &&
           number(d, "ObservedForcedReleases", 0) &&
           (last.is_null() || (last.is_int() && last.int_val >= 0 && last.int_val <= t));
}

inline bool folder(const Path& path) {
    std::error_code ec;
    return std::filesystem::is_directory(std::filesystem::symlink_status(path, ec)) && !ec;
}

inline bool document(const Path& file, JsonValue& out) {
    std::vector<AuditExtraFailure> ignored;
    std::string bytes, error;
    return read_utf8_no_bom_file(file, "ELIMINATION_DOCUMENT", "ELIMINATION_DOCUMENT", bytes, ignored) &&
           parse_json_strict(bytes, out, error) && out.is_object();
}

inline std::string turn_dir(Time turn) {
    std::string digits = std::to_string(turn);
    while (digits.size() < 4u) digits.insert(digits.begin(), '0');
    return "turn_" + digits;
}

struct Window {
    Time turn = 0;
    int opening{NoIndex};
    int before{NoIndex};
    int barrier{NoIndex};
    Seats alive, lost, due;
};

inline bool start(const JsonValue& op, const JsonValue& ref, const JsonValue& m,
                  const JsonValue& row, const Seats& all, const Window& w) {
    const auto& initial = at(op, "MetricOpening");
    const auto& policy = at(op, "Config");
    const auto& cfg = at(m, "RedactedConfig");
    const auto count = static_cast<Time>(all.size());
    Seats tmp;
    return number(op, "Schema", 1) && word(op, "Mode") == "IndependentPlayerOpening" &&
           same(op, m, true) && !word(ref, "Id").empty() && word(op, "PreparationId") == word(ref, "Id") &&
           number(op, "Turn", w.turn) && number(op, "SandboxFrame", w.opening) &&
           number(op, "NumberOfMajorEmpires", count) && index(op, "BarrierFrame") >= w.opening &&
           index(op, "BarrierFrame") <= w.before && hook(at(op, "ManualBattleWait"), w.turn) &&
           flag(op, "BarrierEnabled") && flag(op, "RequireModelDecisions") &&
           flag(policy, "Enabled") && flag(policy, "HoldTurnUntilLlmReady") &&
           flag(policy, "SuppressNativeAiBrainOnLlmEmpires") && flag(policy, "EnableTacticalBattles") &&
           flag(policy, "RequireManualBattles") && flag(policy, "AutoDelegateActiveBattlesOnEndTurn", false) &&
           members(at(policy, "LlmControlledEmpireIndices"), all) && number(cfg, "EmpireCount", count) &&
           flag(cfg, "EnableTacticalBattles") && flag(cfg, "RequireManualBattles") && flag(cfg, "RequireModelDecisions") &&
           (members(at(cfg, "PlayerSeats"), all) || nil(cfg, "PlayerSeats")) &&
           number(initial, "Turn", w.turn) && number(initial, "Frame", w.opening) && same(initial, m, false, true) &&
           playable(word(initial, "Status")) && word(initial, "Status") == word(row, "EndGameStatus") &&
           roster(at(initial, "Empires"), all, tmp) && tmp == w.alive &&
           roster(at(op, "Control"), all, tmp, true) && tmp == w.alive;
}

inline bool life_window(const JsonValue& row, const JsonValue& claim, const JsonValue& m,
                        const Seats& all, const Bounds& openings, Window& w) {
    const auto& before = at(row, "BeforeRelease");
    const auto& wait = at(row, "BeforeReadyWait");
    const auto& after = at(row, "Following");
    w.turn = index(row, "Turn");
    w.opening = index(row, "OpeningFrame");
    w.before = index(before, "Frame");
    w.barrier = index(wait, "BarrierFrame");
    const int finish = index(after, "Frame");
    const Time next = index(after, "Turn");
    if (w.turn <= 0 || w.opening <= 0 || w.before <= w.opening || w.barrier < w.before || finish < w.barrier ||
        !same(row, m, false, true) || !same(before, m, false, true) || !same(wait, m, false, true) ||
        !same(after, m, false, true) || !flag(row, "Played") || !number(row, "RoundCapAutoFinalizedSessions", 0) ||
        !empty_array(row, "RoundCapAutoFinalizedEmpires") || !playable(word(before, "Status")) ||
        !number(before, "Turn", w.turn) || !number(wait, "Turn", w.turn) || !hook(wait, w.turn) ||
        claim.obj_val.size() != 9u || !number(claim, "Schema", 1) || !same(claim, m, true) ||
        word(claim, "Mode") != "EliminatedBeforeRelease" || !number(claim, "Turn", w.turn) ||
        !number(claim, "OverviewFrame", w.before) || !number(claim, "BarrierFrame", w.barrier)) return false;
    Seats following;
    if (!roster(at(row, "Empires"), all, w.alive) || w.alive != active_seats_at_turn(all, w.turn, openings) ||
        !roster(at(before, "Empires"), all, w.due) || w.due.empty() ||
        !roster(at(after, "Empires"), all, following) ||
        !std::includes(w.alive.begin(), w.alive.end(), w.due.begin(), w.due.end()) ||
        !std::includes(w.due.begin(), w.due.end(), following.begin(), following.end()) ||
        following != active_seats_at_turn(all, w.turn + 1, openings)) return false;
    // Require a one-to-one match. Deaths already present at opening or first
    // recorded in Following cannot appear in this receipt.
    const auto& listed = at(claim, "Seats");
    if (!listed.is_array() || listed.arr_val.empty()) return false;
    int last{NoIndex};
    for (const auto& item : listed.arr_val) {
        const int seat = index(item, "Seat");
        if (item.obj_val.size() != 4u || seat <= last || !w.alive.count(seat) || w.due.count(seat) ||
            !flag(item, "Controlled") || !flag(item, "OverviewAlive", false) ||
            !flag(item, "ControlAlive", false) || !w.lost.insert(seat).second) return false;
        last = seat;
    }
    if (w.lost.size() + w.due.size() != w.alive.size()) return false;
    if (word(after, "Status") != "EndGame") return playable(word(after, "Status")) && next == w.turn + 1;
    const auto& result = at(m, "GameResult");
    return (next == w.turn || next == w.turn + 1) && flag(m, "ConfirmedGameEnd") &&
           word(m, "Status") == "Completed" && number(m, "LastRecordedTurn", w.turn) &&
           same(result, m, false) && number(result, "Turn", next) && number(result, "SandboxFrame", finish);
}

inline bool player_opening(const Path& dir, const JsonValue& m, const Window& w,
                           int seat, const std::string& digest) {
    std::string raw, error;
    if (!inflate_gzip_file_no_symlink(dir / "human_view.json.gz", raw, error)) return false;
    std::string expected = Sha256::hash_string(raw);
    for (char& c : expected) if (c >= 'a' && c <= 'f') c = static_cast<char>(c - 'a' + 'A');
    JsonValue view;
    if (digest != expected || !is_valid_utf8(raw, error) || !parse_json_strict(raw, view, error)) return false;
    const auto& meta = at(view, "Meta");
    return empty_array(view, "UnavailableSections") && same(meta, m, false) &&
           number(meta, "Turn", w.turn) && number(meta, "SandboxFrame", w.opening) &&
           number(meta, "EmpireIndex", seat) && flag(meta, "IsAlive") && at(meta, "WorldSeed").is_null() &&
           number(meta, "NumberOfMajorEmpires", index(m, "NumberOfMajorEmpires"));
}

inline bool release_like(const JsonValue& a) {
    const auto action = word(a, "ActionType");
    const auto order = word(a, "OrderType");
    return action == "end_turn" || action == "EndTurnReady" || order == "OrderEmpireReady" ||
           order == "OrderEndTurn" || word(a, "PhaseKind") == "BarrierRelease" ||
           word(a, "Outcome") == "TurnControl";
}

inline bool ready(const JsonValue& a) {
    return word(a, "PhaseKind") == "BarrierRelease" && number(a, "SubPhase", 99) &&
           number(a, "Round", NoPlayerRound) && number(a, "SubPhaseIndex", NoPlayerRound) &&
           word(a, "ActionType") == "end_turn" && word(a, "OrderType") == "OrderEmpireReady" &&
           word(a, "Outcome") == "TurnControl" && flag(a, "Succeeded") && flag(a, "IsTimeout", false) &&
           word(a, "OrderResponse") == "Valid" && word(a, "PostOrderResponse") == "Valid" &&
           number(a, "PostOrderResponseValue", 1) && nil(a, "ReceiptId") && nil(a, "ToolCallId") &&
           !word(a, "ActionId").empty();
}

inline bool ordinary_99(const Path& path, Time turn, int seat) {
    // A normal round 99 may share the filename reserved for a barrier post.
    JsonValue artifact;
    if (!document(path, artifact) || !number(artifact, "Turn", turn) || !number(artifact, "EmpireIndex", seat) ||
        !number(artifact, "SubPhase", 99) || index(artifact, "Round") < 1 || index(artifact, "SubPhaseIndex") < 1 ||
        (word(artifact, "PhaseKind") != "Interactive" && word(artifact, "PhaseKind") != "WakeUp")) return false;
    const auto& request = at(at(artifact, "Request"), "Commands");
    const auto& response = at(artifact, "Response");
    const auto& results = at(response, "Results");
    if (!request.is_array() || request.arr_val.empty() || !results.is_array() || results.arr_val.empty() ||
        !flag(response, "EmpireMarkedReady", false)) return false;
    for (const auto* list : {&request, &results})
        for (const auto& a : list->arr_val)
            if (word(a, "ActionType").empty() || release_like(a)) return false;
    return true;
}

inline bool marker_id(const std::string& id, std::string& compact) {
    if (id.size() != 36u) return false;
    for (std::size_t i = 0u; i < id.size(); ++i) {
        const char c = id[i];
        if (i == 8u || i == 13u || i == 18u || i == 23u) {
            if (c != '-') return false;
        } else if ((c >= 'a' && c <= 'f') || (c >= '0' && c <= '9')) compact += c;
        else return false;
    }
    return compact.find_first_not_of('0') != std::string::npos;
}

// An unused marker is a model decision, never a release. A claim file is
// already an attempt, even when the ledger contains no completed ticket.
inline bool dispatch(const Path& dir, const JsonValue& m, const Window& w, int seat,
                     const std::string& call, bool posted) {
    const std::string name = "session_complete.marker";
    std::string expected;
    JsonValue marker;
    if (!call.empty()) {
        std::string compact;
        if (!document(dir / name, marker) || marker.obj_val.size() != 6u || !same(marker, m, false) ||
            !number(marker, "Turn", w.turn) || !number(marker, "Seat", seat) ||
            word(marker, "CallId") != call || !marker_id(word(marker, "Id"), compact)) return false;
        expected = name + "." + compact + ".attempt";
    }
    bool observed = false, attempted = false;
    std::error_code ec;
    std::filesystem::directory_iterator it(dir, ec), end;
    for (; !ec && it != end; it.increment(ec)) {
        const auto file = it->path();
        auto label = file.filename().u8string();
        for (char& c : label) if (c >= 'A' && c <= 'Z') c = static_cast<char>(c - 'A' + 'a');
        if (label == name) {
            if (observed || call.empty()) return false;
            observed = true;
        } else if (label.compare(0, name.size() + 1u, name + ".") == 0) {
            JsonValue claim;
            if (!posted || attempted || label != expected || !document(file, claim) ||
                serialize_json_canonical(marker) != serialize_json_canonical(claim)) return false;
            attempted = true;
        } else if (!posted && (label == "execution_subphase_99.json" ||
                   label.find("execution_subphase_99_") == 0u) && !ordinary_99(file, w.turn, seat)) return false;
    }
    return !ec && observed == !call.empty() && attempted == posted;
}

struct Ledger {
    const Rows& calls;
    const Rows& tools;
    const Rows& orders;
    const ActionAuditSummary& actions;
};

inline bool final_gate(const JsonValue& tool, const JsonValue& call, const Window& w) {
    const auto& receipt = at(tool, "Delivery");
    const auto& gate = at(tool, "GateDecision");
    const int frame = index(receipt, "InputFrame");
    return flag(tool, "IsEndTurnGate") && flag(tool, "PendingVerification", false) &&
           flag(tool, "DegradedSoftGatePass", false) && empty_array(tool, "GateBlockingCategories") &&
           nil(tool, "ReceiptId") && nil(tool, "OrderRows") && number(tool, "VerifiedActions", 0) &&
           number(gate, "Schema", 1) && flag(gate, "Allowed") && number(gate, "Blockers", 0) &&
           word(gate, "Session") == word(call, "PhaseKind") && number(receipt, "Schema", 1) &&
           frame >= w.opening && frame <= w.before && number(receipt, "ReturnedFrame", frame);
}

inline bool bind_ledger(const Ledger& ledger, const Window& w, const JsonValue& m,
                        std::map<int, std::string>& gates) {
    std::map<Time, const JsonValue*> decisions;
    std::map<int, Time> earliest;
    // Provider call ids may recur on another turn. A marker binds one seat
    // in one turn, through that seat's provider sequence and action row.
    std::map<int, std::set<std::string>> gate_ids;
    Seats callers, posted;
    for (const auto& c : ledger.calls) {
        const int seat = index(c, "EmpireIndex");
        const int turn = index(c, "Turn");
        if (turn < 0 || seat < 0 || (turn > w.turn && w.lost.count(seat))) return false;
        if (turn != w.turn) continue;
        const auto& seq = at(c, "CallSequence");
        const auto& d = at(c, "DecisionView");
        const auto kind = word(c, "PhaseKind");
        if (!same(c, m, false, true) || !w.alive.count(seat) || !seq.is_int() || seq.int_val < 1 ||
            !decisions.emplace(seq.int_val, &c).second || index(c, "Round") < 1 ||
            !((kind == "Interactive" && number(c, "SubPhaseIndex", 1)) ||
              (kind == "WakeUp" && index(c, "SubPhaseIndex") > 1))) return false;
        if (w.lost.count(seat)) {
            if (!flag(c, "Succeeded") || !flag(c, "ParseSucceeded") || !flag(c, "WireMatches") ||
                !number(c, "HttpStatusCode", 200) || !at(c, "ReturnedToolDigests").is_array()) return false;
            if (c.find("DecisionView") && (!same(d, m, false, true) ||
                !number(d, "Schema", 1) || !number(d, "Turn", w.turn) ||
                !number(d, "Seat", seat) || index(d, "Frame") < w.opening || index(d, "Frame") > w.before)) return false;
        }
        if (flag(c, "Succeeded") && flag(c, "ParseSucceeded") && kind == "Interactive") callers.insert(seat);
    }
    if (callers != w.alive) return false;
    for (const auto& tool : ledger.tools) {
        const int seat = index(tool, "EmpireIndex");
        const int turn = index(tool, "Turn");
        if (turn < 0 || seat < 0 || (turn > w.turn && w.lost.count(seat))) return false;
        if (turn != w.turn) continue;
        const auto& seq = at(tool, "ProviderCallSequence");
        const auto c = decisions.find(seq.int_val);
        if (!same(tool, m, false, true) || word(tool, "ToolName").empty() || word(tool, "ToolCallId").empty() ||
            !seq.is_int() || c == decisions.end() || !number(*c->second, "EmpireIndex", seat) ||
            !number(*c->second, "Round", index(tool, "Round"))) return false;
        const bool gate = word(tool, "ToolName") == "end_turn";
        if (!flag(tool, "IsEndTurnGate", gate) || !at(tool, "Succeeded").is_bool()) return false;
        if (w.lost.count(seat)) {
            const auto& d = at(tool, "Delivery");
            if (!number(d, "Schema", 1) || index(d, "InputFrame") < w.opening ||
                index(d, "ReturnedFrame") < index(d, "InputFrame") || index(d, "ReturnedFrame") > w.before) return false;
        }
        if (!gate || !flag(tool, "Succeeded")) continue;
        const auto id = word(tool, "ToolCallId");
        if (id.empty() || !gate_ids[seat].insert(id).second) return false;
        if (!earliest.count(seat) || seq.int_val < earliest.at(seat)) earliest[seat] = seq.int_val;
    }
    // A later WakeUp end_turn need not replace the original marker.
    for (const auto& tool : ledger.tools) {
        if (!number(tool, "Turn", w.turn)) continue;
        const auto id = word(tool, "ToolCallId");
        const int seat = index(tool, "EmpireIndex");
        if (!gate_ids[seat].count(id)) continue;
        if (word(tool, "ToolName") != "end_turn" || !flag(tool, "Succeeded") || !earliest.count(seat)) return false;
        const Time seq = at(tool, "ProviderCallSequence").int_val;
        if (earliest.at(seat) == seq &&
            (!final_gate(tool, *decisions.at(seq), w) || !gates.emplace(seat, id).second)) return false;
    }
    const auto by_turn = ledger.actions.valid_ready_counts_by_turn_seat.find(w.turn);
    if (by_turn == ledger.actions.valid_ready_counts_by_turn_seat.end() || by_turn->second.size() != w.due.size()) return false;
    for (const auto& a : ledger.orders) {
        const int seat = index(a, "EmpireIndex");
        const int turn = index(a, "Turn");
        if (turn < 0 || seat < 0 || (turn > w.turn && w.lost.count(seat))) return false;
        if (turn != w.turn) continue;
        const auto id = word(a, "ActionId");
        if (!same(a, m, false, true) || !w.alive.count(seat)) return false;
        if (!release_like(a)) {
            const auto kind = word(a, "PhaseKind");
            if (gate_ids[seat].count(id) ||
                (number(a, "SubPhase", 99) && kind != "Interactive" && kind != "WakeUp")) return false;
            continue;
        }
        if (!w.due.count(seat) || !posted.insert(seat).second || !ready(a) || !gates.count(seat) ||
            gates.at(seat) != id || !by_turn->second.count(seat) || by_turn->second.at(seat) != 1u) return false;
    }
    return posted == w.due;
}

inline bool needs_check(const Path& run, const Rows& metrics, const Seats& all, const Bounds& openings) {
    std::error_code ec;
    const auto st = std::filesystem::symlink_status(run / "operator_eliminations.jsonl", ec);
    if (st.type() != std::filesystem::file_type::not_found ||
        (ec && ec != std::errc::no_such_file_or_directory)) return true;
    for (const auto& row : metrics) {
        const auto turn = index(row, "Turn");
        for (const auto& e : at(at(row, "BeforeRelease"), "Empires").arr_val) {
            const int seat = index(e, "EmpireIndex");
            if (all.count(seat) && flag(e, "IsAlive", false) && is_seat_active_at_turn(seat, turn, openings)) return true;
        }
    }
    return false;
}

inline bool archives(const Path& run, const JsonValue& m, const JsonValue& op, const Window& w,
                     const std::map<int, std::string>& gates) {
    const auto turn = run / "turns" / turn_dir(w.turn);
    if (!folder(turn)) return false;
    Seats seen;
    for (const auto& hash : at(op, "ArchiveSeatSha256").arr_val) {
        const int seat = index(hash, "Seat");
        if (!w.alive.count(seat) || !seen.insert(seat).second) return false;
        const auto dir = turn / ("empire_" + std::to_string(seat));
        if (!folder(dir) || !player_opening(dir, m, w, seat, word(hash, "Sha256")) ||
            !dispatch(dir, m, w, seat, gates.count(seat) ? gates.at(seat) : "", w.due.count(seat) != 0u))
            return false;
    }
    return seen == w.alive;
}

// Only called after the existing request, response, digest and action receipt
// audits. Reuse those exact tool rows. Never splice together two file reads.
inline bool verify(const Path& run, const Seats& all, const Rows& metrics, const JsonValue& m,
                   const Ledger& ledger, const Bounds& openings, Bounds& releases) {
    releases = openings;
    const auto& audit = ledger.actions;
    if (all.size() < 2u || all.size() > 64u || *all.begin() != 0 ||
        *all.rbegin() != static_cast<int>(all.size()) - 1 ||
        word(m, "GameId").empty() || word(m, "LastLoadId").empty() || word(m, "RunId").empty() ||
        !number(m, "NumberOfMajorEmpires", static_cast<Time>(all.size())) ||
        !number(m, "TotalLlmCalls", static_cast<Time>(ledger.calls.size())) ||
        !number(m, "TotalToolCalls", static_cast<Time>(ledger.tools.size())) ||
        !number(m, "TotalCommandsExecuted", static_cast<Time>(ledger.orders.size())) ||
        !number(m, "TurnControlRows", static_cast<Time>(audit.turn_control_rows)) ||
        !audit.exists || !audit.hash_chain_present || !audit.hash_chain_valid || audit.failed_ready_count != 0u ||
        audit.row_count != ledger.orders.size() || !folder(run) || !folder(run / "operator_control") ||
        !folder(run / "turns")) return false;
    JsonValue ref;
    Rows journal;
    std::vector<AuditExtraFailure> ignored;
    if (!document(run / "scenario_reference.json", ref) || !same(ref, m, false) ||
        !flag(ref, "Verified") || !flag(ref, "RequireManualBattles") || !members(at(ref, "Players"), all) ||
        !parse_jsonl_strict_file(run / "operator_eliminations.jsonl", "ELIMINATION", journal, ignored) ||
        !ignored.empty() || journal.empty() || journal.size() >= all.size()) return false;

    Bounds proposed = openings;
    Time prior = 0;
    int prior_frame{NoIndex};
    std::size_t used = 0u;
    for (const auto& row : metrics) {
        const Time t = index(row, "Turn");
        const int frame = index(row, "OpeningFrame");
        const auto& before = at(row, "BeforeRelease");
        const auto& after = at(row, "Following");
        Seats active, due, following;
        if (t <= prior || !flag(row, "Played") || frame < prior_frame || frame <= 0 ||
            !roster(at(row, "Empires"), all, active) || active != active_seats_at_turn(all, t, openings) ||
            !roster(at(after, "Empires"), all, following) ||
            !std::includes(active.begin(), active.end(), following.begin(), following.end()) ||
            index(after, "Frame") < frame || !same(row, m, false, true) || !same(after, m, false, true) ||
            (word(after, "Status") == "EndGame" && !number(m, "LastRecordedTurn", t))) return false;
        prior_frame = index(after, "Frame");
        prior = t;
        if (before.is_null()) continue;
        if (!roster(at(before, "Empires"), all, due) ||
            !std::includes(active.begin(), active.end(), due.begin(), due.end()) ||
            !std::includes(due.begin(), due.end(), following.begin(), following.end())) return false;
        if (active == due) continue;

        Window w;
        JsonValue op;
        std::map<int, std::string> gates;
        if (used >= journal.size() || !life_window(row, journal[used], m, all, openings, w) ||
            !document(run / "operator_control" / (turn_dir(t) + ".json"), op) ||
            !start(op, ref, m, row, all, w) || !bind_ledger(ledger, w, m, gates) ||
            !archives(run, m, op, w, gates)) return false;
        for (int seat : w.lost) {
            if (!proposed.count(seat) || proposed.at(seat) != t + 1) return false;
            proposed.at(seat) = t;
        }
        ++used;
    }
    if (used != journal.size()) return false;
    releases.swap(proposed);
    return true;
}

}  // namespace native_arena::release_detail
