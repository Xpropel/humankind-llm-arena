#pragma once

#include "audit_extras.hpp"
#include "audit_strict_evidence.hpp"
#include "json_mini.hpp"

#include <cstdint>
#include <filesystem>
#include <map>
#include <string>
#include <vector>

namespace native_arena {

struct VerifiedDeferredSettlement {
    std::string action_id;
    std::string order_type;
    std::string game_id;
    std::string load_id;
    std::int64_t seat = 0;
    std::int64_t origin_turn = 0;
    std::uint64_t army_guid = 0u;
    std::int64_t tile_index = 0;
    bool has_territory = false;
    std::int64_t territory_index = 0;
    bool convert_into_city = false;
    std::string status;
    std::int64_t observed_turn = 0;
    std::int64_t observed_frame = 0;
    std::uint64_t settlement_guid = 0u;
    std::string settlement_status;
    std::int64_t observed_territory_index = 0;
};

// Strictly validates deferred_settlement_receipts.jsonl:
// - Schema==1, valid hex64 ActionAuditHash, non-empty GameId/LoadId matching manifest
// - Opened must precede Resolved; duplicate identical Resolved rows deduplicate to 1
// - Conflicting duplicate Opened/Resolved or invalid fields emit DEFERRED_SETTLEMENT_CONFLICT
// - SettledObserved entries are cross-checked against an independently inflated
//   turns/turn_NNNN/empire_S/human_view.json.gz (via pure RFC 1951/1952 gzip_inflate)
//   or ALL matching action_view_index.jsonl entries for (Seat, ObservedTurn, ObservedFrame),
//   verifying Bytes + Sha256 on disk, preferring exact ObservedSha256 when bound, and
//   failing closed order-invariantly when unbound same-frame candidates disagree (F02).
void load_and_verify_deferred_settlements(const std::filesystem::path& run_dir,
                                          const std::string& expected_game_id,
                                          const std::string& expected_load_id,
                                          const std::vector<JsonValue>& av_index,
                                          bool has_av_index,
                                          bool has_max_turn,
                                          std::int64_t max_allowed_turn,
                                          std::map<std::string, VerifiedDeferredSettlement>& out_settled_map,
                                          DeferredSettlementSummary& out_summary,
                                          std::vector<AuditExtraFailure>* out_failures);

bool row_matches_verified_deferred(const JsonValue& row,
                                   const std::map<std::string, VerifiedDeferredSettlement>& settled_map);

}  // namespace native_arena
