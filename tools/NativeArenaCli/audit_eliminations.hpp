#pragma once

#include "audit_extras.hpp"
#include "json_mini.hpp"

#include <cstdint>
#include <map>
#include <set>
#include <vector>

namespace native_arena {

// Extracts verified per-seat elimination turn bounds from turn_metrics.jsonl.
// A seat is treated as eliminated from turn T onward ONLY when IsAlive == false
// (or an explicit SeatEliminations/EliminatedSeats entry) is paired with a verified
// non-negative frame within the row's [OpeningFrame, Following.Frame] window AND
// agrees with all snapshots for that turn. Any contradiction emits
// ELIMINATION_STATE_CONFLICT (when out_conflicts != nullptr) and disqualifies the
// seat from elimination exemption (fail-closed).
void extract_verified_eliminations(const std::vector<JsonValue>& tm_rows,
                                   std::map<int, std::int64_t>& out_elim_from_turn,
                                   std::vector<AuditExtraFailure>* out_conflicts = nullptr);

// Returns true iff seat is required to be active/ready at turn t.
bool is_seat_active_at_turn(int seat,
                            std::int64_t turn,
                            const std::map<int, std::int64_t>& elim_from_turn);

// Returns the subset of required_seats active at turn t.
std::set<int> active_seats_at_turn(const std::set<int>& required_seats,
                                   std::int64_t turn,
                                   const std::map<int, std::int64_t>& elim_from_turn);

// Computes required turn count for a seat, clamping to pre-elimination turns
// ONLY when a verified elimination bound exists in elim_from_turn.
std::int64_t required_turns_for_seat(int seat,
                                     std::int64_t min_turns,
                                     const std::set<std::int64_t>& ref_turns,
                                     const std::map<int, std::int64_t>& elim_from_turn);

}  // namespace native_arena
