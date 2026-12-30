#include "audit_eliminations.hpp"

#include <algorithm>
#include <climits>
#include <limits>
#include <string>

namespace native_arena {
namespace {

void emit_conflict(std::vector<AuditExtraFailure>* out_conflicts,
                   std::set<int>& conflicted_seats,
                   int seat,
                   const std::string& detail) {
    if (seat >= 0) conflicted_seats.insert(seat);
    if (out_conflicts != nullptr) {
        out_conflicts->push_back({"ELIMINATION_STATE_CONFLICT", detail});
    }
}

void record_elim(std::map<int, std::int64_t>& out, int seat, std::int64_t turn) {
    if (seat < 0 || turn < 0) return;
    const auto it = out.find(seat);
    if (it == out.end() || turn < it->second) {
        out[seat] = turn;
    }
}

void parse_empire_snapshot(const JsonValue* empires,
                           const std::string& ctx,
                           std::map<int, bool>& out_alive,
                           std::set<int>& conflicted_seats,
                           std::vector<AuditExtraFailure>* out_conflicts) {
    out_alive.clear();
    if (empires == nullptr || !empires->is_array()) return;
    for (const auto& emp : empires->arr_val) {
        if (!emp.is_object()) continue;
        const JsonValue* seat_v = emp.find("EmpireIndex");
        const JsonValue* alive_v = emp.find("IsAlive");
        if (seat_v == nullptr || !seat_v->is_int() || seat_v->int_val < 0 || seat_v->int_val > INT_MAX ||
            alive_v == nullptr || !alive_v->is_bool()) {
            continue;
        }
        const int seat = static_cast<int>(seat_v->int_val);
        const bool is_alive = alive_v->bool_val;
        const auto prev = out_alive.find(seat);
        if (prev != out_alive.end()) {
            emit_conflict(out_conflicts, conflicted_seats, seat,
                          ctx + " duplicate EmpireIndex=" + std::to_string(seat) +
                              (prev->second != is_alive ? " with conflicting IsAlive" : ""));
            if (prev->second != is_alive) {
                prev->second = true;  // Fail-closed: treat conflicted seat as alive.
            }
        } else {
            out_alive.emplace(seat, is_alive);
        }
    }
}

void apply_snapshot_elims(const std::map<int, bool>& snap,
                          std::int64_t turn,
                          bool has_valid_frame,
                          const std::string& ctx,
                          std::map<int, std::int64_t>& out_elim,
                          std::map<int, std::int64_t>& seen_dead_turn,
                          std::set<int>& conflicted_seats,
                          std::vector<AuditExtraFailure>* out_conflicts) {
    for (const auto& kv : snap) {
        const int seat = kv.first;
        const bool alive = kv.second;
        if (!alive) {
            if (!has_valid_frame) {
                emit_conflict(out_conflicts, conflicted_seats, seat,
                              ctx + " disappearance for seat=" + std::to_string(seat) + " lacks valid non-negative frame");
                continue;
            }
            if (turn < 0) {
                emit_conflict(out_conflicts, conflicted_seats, seat,
                              ctx + " disappearance for seat=" + std::to_string(seat) + " has negative turn");
                continue;
            }
            const auto dit = seen_dead_turn.find(seat);
            if (dit == seen_dead_turn.end() || turn < dit->second) {
                seen_dead_turn[seat] = turn;
            }
            if (conflicted_seats.count(seat) == 0u) {
                record_elim(out_elim, seat, turn);
            }
        } else {
            const auto dit = seen_dead_turn.find(seat);
            if (dit != seen_dead_turn.end() && turn >= dit->second) {
                emit_conflict(out_conflicts, conflicted_seats, seat,
                              ctx + " seat=" + std::to_string(seat) + " reported alive after dead at T" +
                                  std::to_string(dit->second));
            }
        }
    }
}

void scan_explicit_elims_checked(const JsonValue* arr,
                                 const std::string& field_name,
                                 std::int64_t expected_turn,
                                 bool has_open_frame,
                                 std::int64_t open_frame,
                                 bool has_max_frame,
                                 std::int64_t max_frame,
                                 const std::map<int, bool>& snap_alive,
                                 const std::string& ctx,
                                 std::map<int, std::int64_t>& out_elim,
                                 std::map<int, std::int64_t>& seen_dead_turn,
                                 std::set<int>& conflicted_seats,
                                 std::vector<AuditExtraFailure>* out_conflicts) {
    if (arr == nullptr) return;
    if (!arr->is_array()) {
        emit_conflict(out_conflicts, conflicted_seats, 0, ctx + " " + field_name + " must be an array");
        return;
    }
    for (std::size_t i = 0u; i < arr->arr_val.size(); ++i) {
        const JsonValue& item = arr->arr_val[i];
        const std::string item_ctx = ctx + " " + field_name + "[" + std::to_string(i) + "]";
        if (!item.is_object()) {
            emit_conflict(out_conflicts, conflicted_seats, 0, item_ctx + " must be an object");
            continue;
        }
        const JsonValue* seat_v = item.find("Seat");
        if (seat_v == nullptr) seat_v = item.find("EmpireIndex");
        if (seat_v == nullptr || !seat_v->is_int() || seat_v->int_val < 0 || seat_v->int_val > INT_MAX) {
            emit_conflict(out_conflicts, conflicted_seats, 0, item_ctx + " invalid seat");
            continue;
        }
        const int seat = static_cast<int>(seat_v->int_val);
        const JsonValue* turn_v = item.find("Turn");
        if (turn_v == nullptr || !turn_v->is_int() || turn_v->int_val < 0) {
            emit_conflict(out_conflicts, conflicted_seats, seat,
                          item_ctx + " seat=" + std::to_string(seat) + " missing or negative Turn");
            continue;
        }
        const std::int64_t entry_turn = turn_v->int_val;
        const JsonValue* frame_v = item.find("Frame");
        if (frame_v == nullptr || !frame_v->is_int() || frame_v->int_val < 0) {
            emit_conflict(out_conflicts, conflicted_seats, seat,
                          item_ctx + " seat=" + std::to_string(seat) + " missing or negative Frame");
            continue;
        }
        const std::int64_t entry_frame = frame_v->int_val;
        if (entry_turn != expected_turn) {
            emit_conflict(out_conflicts, conflicted_seats, seat,
                          item_ctx + " seat=" + std::to_string(seat) + " Turn=" + std::to_string(entry_turn) +
                              " disagrees with expected T" + std::to_string(expected_turn));
            continue;
        }
        if (has_open_frame && entry_frame < open_frame) {
            emit_conflict(out_conflicts, conflicted_seats, seat,
                          item_ctx + " seat=" + std::to_string(seat) + " Frame=" + std::to_string(entry_frame) +
                              " precedes OpeningFrame=" + std::to_string(open_frame));
            continue;
        }
        if (has_max_frame && entry_frame > max_frame) {
            emit_conflict(out_conflicts, conflicted_seats, seat,
                          item_ctx + " seat=" + std::to_string(seat) + " Frame=" + std::to_string(entry_frame) +
                              " exceeds snapshot max frame=" + std::to_string(max_frame));
            continue;
        }
        const auto sit = snap_alive.find(seat);
        if (sit != snap_alive.end() && sit->second) {
            emit_conflict(out_conflicts, conflicted_seats, seat,
                          item_ctx + " seat=" + std::to_string(seat) + " conflicts with IsAlive=true at T" +
                              std::to_string(expected_turn));
            continue;
        }
        const auto dit = seen_dead_turn.find(seat);
        if (dit == seen_dead_turn.end() || entry_turn < dit->second) {
            seen_dead_turn[seat] = entry_turn;
        }
        if (conflicted_seats.count(seat) == 0u) {
            record_elim(out_elim, seat, entry_turn);
        }
    }
}

}  // namespace

void extract_verified_eliminations(const std::vector<JsonValue>& tm_rows,
                                   std::map<int, std::int64_t>& out_elim_from_turn,
                                   std::vector<AuditExtraFailure>* out_conflicts) {
    out_elim_from_turn.clear();
    std::set<int> conflicted_seats;
    std::map<int, std::int64_t> seen_dead_turn;
    bool has_prev_fol = false;
    std::int64_t prev_fol_turn = 0;
    std::map<int, bool> prev_fol_alive;
    bool has_prev_open_frame = false;
    std::int64_t prev_open_frame = 0;

    std::vector<std::size_t> order(tm_rows.size());
    for (std::size_t i = 0u; i < order.size(); ++i) order[i] = i;
    std::sort(order.begin(), order.end(), [&](std::size_t a, std::size_t b) {
        const JsonValue* ta = tm_rows[a].is_object() ? tm_rows[a].find("Turn") : nullptr;
        const JsonValue* tb = tm_rows[b].is_object() ? tm_rows[b].find("Turn") : nullptr;
        const bool oka = (ta != nullptr && ta->is_int() && ta->int_val >= 0);
        const bool okb = (tb != nullptr && tb->is_int() && tb->int_val >= 0);
        if (oka != okb) return oka;
        if (oka && ta->int_val != tb->int_val) return ta->int_val < tb->int_val;
        return a < b;
    });

    for (std::size_t idx : order) {
        const JsonValue& row = tm_rows[idx];
        if (!row.is_object()) continue;
        const JsonValue* turn_v = row.find("Turn");
        const bool has_row_turn = (turn_v != nullptr && turn_v->is_int() && turn_v->int_val >= 0);
        const std::int64_t row_turn = has_row_turn ? turn_v->int_val : 0;
        const std::string row_ctx = "turn_metrics.jsonl:" + std::to_string(idx + 1) + " T" + std::to_string(row_turn);

        const JsonValue* open_frame_v = row.find("OpeningFrame");
        const bool has_open_frame = has_row_turn &&
                                    (open_frame_v != nullptr && open_frame_v->is_int() && open_frame_v->int_val >= 0);
        const std::int64_t open_frame = has_open_frame ? open_frame_v->int_val : 0;

        const JsonValue* following = row.find("Following");
        bool has_fol_obj = (following != nullptr && following->is_object());
        bool has_fol_turn = false;
        std::int64_t fol_turn = 0;
        bool has_fol_frame = false;
        std::int64_t fol_frame = 0;
        if (has_fol_obj) {
            const JsonValue* ft = following->find("Turn");
            const JsonValue* ff = following->find("Frame");
            has_fol_turn = (ft != nullptr && ft->is_int() && ft->int_val >= 0);
            fol_turn = has_fol_turn ? ft->int_val : 0;
            has_fol_frame = (ff != nullptr && ff->is_int() && ff->int_val >= 0);
            fol_frame = has_fol_frame ? ff->int_val : 0;
        }
        const bool has_max_frame = has_fol_frame && (!has_open_frame || fol_frame >= open_frame);
        const std::int64_t max_frame = has_max_frame ? fol_frame : open_frame;

        std::map<int, bool> open_alive;
        parse_empire_snapshot(row.find("Empires"), row_ctx, open_alive, conflicted_seats, out_conflicts);

        if (has_prev_fol && has_row_turn && row_turn == prev_fol_turn) {
            for (const auto& kv : open_alive) {
                const auto pit = prev_fol_alive.find(kv.first);
                if (pit != prev_fol_alive.end() && pit->second != kv.second) {
                    emit_conflict(out_conflicts, conflicted_seats, kv.first,
                                  row_ctx + " seat=" + std::to_string(kv.first) +
                                      " IsAlive flipped from " + (pit->second ? "true" : "false") +
                                      " (prior Following) to " + (kv.second ? "true" : "false") + " (Opening)");
                }
            }
        }

        apply_snapshot_elims(open_alive, row_turn, has_open_frame, row_ctx,
                             out_elim_from_turn, seen_dead_turn, conflicted_seats, out_conflicts);

        if (has_row_turn) {
            const bool has_explicit_floor = has_prev_open_frame || has_open_frame;
            const std::int64_t explicit_floor = (has_prev_open_frame && (!has_open_frame || open_alive.empty()))
                                                    ? prev_open_frame
                                                    : open_frame;
            scan_explicit_elims_checked(row.find("SeatEliminations"), "SeatEliminations", row_turn,
                                        has_explicit_floor, explicit_floor, has_fol_frame || has_open_frame, max_frame,
                                        open_alive, row_ctx, out_elim_from_turn, seen_dead_turn,
                                        conflicted_seats, out_conflicts);
            scan_explicit_elims_checked(row.find("EliminatedSeats"), "EliminatedSeats", row_turn,
                                        has_explicit_floor, explicit_floor, has_fol_frame || has_open_frame, max_frame,
                                        open_alive, row_ctx, out_elim_from_turn, seen_dead_turn,
                                        conflicted_seats, out_conflicts);
        }

        if (has_open_frame) {
            has_prev_open_frame = true;
            prev_open_frame = open_frame;
        }

        has_prev_fol = false;
        prev_fol_alive.clear();
        if (has_fol_obj) {
            const std::string fol_ctx = row_ctx + ".Following";
            std::map<int, bool> fol_alive;
            parse_empire_snapshot(following->find("Empires"), fol_ctx, fol_alive, conflicted_seats, out_conflicts);
            if (has_fol_turn) {
                // Following is observed after the ready pass. Even if a terminal
                // transition kept the turn number, it cannot erase that turn's
                // opening, calls, marker or posted ready. Validate explicit entries
                // against their recorded turn before deriving the next opening.
                std::map<int, std::int64_t> following_bounds;
                apply_snapshot_elims(fol_alive, fol_turn, has_fol_frame, fol_ctx,
                                     following_bounds, seen_dead_turn, conflicted_seats, out_conflicts);
                scan_explicit_elims_checked(following->find("SeatEliminations"), "SeatEliminations", fol_turn,
                                            has_open_frame, open_frame, has_fol_frame, fol_frame,
                                            fol_alive, fol_ctx, following_bounds, seen_dead_turn,
                                            conflicted_seats, out_conflicts);
                scan_explicit_elims_checked(following->find("EliminatedSeats"), "EliminatedSeats", fol_turn,
                                            has_open_frame, open_frame, has_fol_frame, fol_frame,
                                            fol_alive, fol_ctx, following_bounds, seen_dead_turn,
                                            conflicted_seats, out_conflicts);
                for (const auto& loss : following_bounds) {
                    if (!has_row_turn || fol_turn < row_turn ||
                        row_turn == (std::numeric_limits<std::int64_t>::max)()) {
                        emit_conflict(out_conflicts, conflicted_seats, loss.first, fol_ctx + " invalid elimination window");
                        continue;
                    }
                    record_elim(out_elim_from_turn, loss.first, fol_turn == row_turn ? row_turn + 1 : fol_turn);
                }
                has_prev_fol = true;
                prev_fol_turn = fol_turn;
                prev_fol_alive = fol_alive;
            }
        }
    }

    // Fail-closed: any seat with a state contradiction loses elimination exemption.
    for (int seat : conflicted_seats) {
        out_elim_from_turn.erase(seat);
    }
}

bool is_seat_active_at_turn(int seat,
                            std::int64_t turn,
                            const std::map<int, std::int64_t>& elim_from_turn) {
    const auto it = elim_from_turn.find(seat);
    return (it == elim_from_turn.end()) || (turn < it->second);
}

std::set<int> active_seats_at_turn(const std::set<int>& required_seats,
                                   std::int64_t turn,
                                   const std::map<int, std::int64_t>& elim_from_turn) {
    std::set<int> out;
    for (int seat : required_seats) {
        if (is_seat_active_at_turn(seat, turn, elim_from_turn)) out.insert(seat);
    }
    return out;
}

std::int64_t required_turns_for_seat(int seat,
                                     std::int64_t min_turns,
                                     const std::set<std::int64_t>& ref_turns,
                                     const std::map<int, std::int64_t>& elim_from_turn) {
    const auto it = elim_from_turn.find(seat);
    if (it == elim_from_turn.end()) return min_turns;
    std::int64_t active = 0;
    for (std::int64_t t : ref_turns) {
        if (t < it->second) ++active;
    }
    return active < min_turns ? active : min_turns;
}

}  // namespace native_arena
