#pragma once

#include "audit_extras.hpp"
#include "json_mini.hpp"

#include <cstdint>
#include <filesystem>
#include <set>
#include <vector>

namespace native_arena {

// Enforces SR-16 / IndependentReview-SR15 C03 (4-way terminal result, FinalStandings,
// board Turn/SandboxFrame, InitialEndSignal), C04 (ordinary action validity, turn bounds,
// ActionId/ReceiptId uniqueness, manifest ledger recounts), C07 (RedactedConfig PlayerSeats
// and RequireManualBattles), and turn_metrics OpeningFrame/Following monotonicity.
// Backward-compatible with legacy SR-10 fixtures that omit SR-15 terminal fields.
void audit_sr16_consistency(const std::filesystem::path& run_dir,
                            const std::set<int>& required_seats,
                            const std::set<std::int64_t>& ref_turns,
                            const std::vector<JsonValue>& aa_rows,
                            bool aa_loaded,
                            const std::vector<JsonValue>& tm_rows,
                            bool tm_loaded,
                            const ScoreboardSummary& board,
                            const ManifestSummary& manifest,
                            std::vector<AuditExtraFailure>& out_failures);

}  // namespace native_arena
