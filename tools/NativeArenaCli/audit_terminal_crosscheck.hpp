#pragma once

#include "audit_extras.hpp"
#include "json_mini.hpp"

#include <cstdint>
#include <filesystem>
#include <set>
#include <vector>

namespace native_arena {

// F01 (SR-31): Closes all 18 terminaltests.py gaps under --strict-admission:
// 1. 4-way terminal standings reconciliation (LatestStandings 0-based FameRank,
//    FinalStandings 1-based FameRank, StandingsObservedTurn/Frame, IsAlive parity,
//    and turn_metrics[-1].Following.Empires exact seat/fame/alive/frame parity).
// 2. scenario_reference.json (Players, RequireManualBattles, PreparationId/Id) and
//    operator_control/turn_XXXX.json binding (Turn, GameId, LoadId, PreparationId,
//    Config.{HoldTurnUntilLlmReady, SuppressNativeAiBrainOnLlmEmpires,
//            AutoDelegateActiveBattlesOnEndTurn, RequireManualBattles}).
// Safely gated on presence of terminal/control schemas so legacy self-tests stay green.
void audit_terminal_crosscheck(const std::filesystem::path& run_dir,
                               const std::set<int>& required_seats,
                               const std::set<std::int64_t>& ref_turns,
                               const std::vector<JsonValue>& tm_rows,
                               bool tm_loaded,
                               const JsonValue* manifest_doc,
                               bool has_manifest,
                               const JsonValue* board_doc,
                               bool has_board,
                               std::vector<AuditExtraFailure>& out_failures);

}  // namespace native_arena
