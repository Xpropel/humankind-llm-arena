#pragma once

#include "audit_extras.hpp"
#include "json_mini.hpp"

#include <filesystem>
#include <vector>

namespace native_arena {

// Classifies Outcome == "PendingOrUnverified" rows in action_audit.jsonl into:
//   - actions.verified_in_transit_count (strictly proven OrderGoToAndSettle march en route)
//   - actions.verified_deferred_settled_count (E05-verified SettledObserved via human_view.json.gz)
//   - actions.unresolved_pending_count  (everything else; still triggers ACTION_AUDIT_PENDING_ORDER)
// Keeps actions.pending_order_count as the raw ledger count for manifest recount parity.
void audit_classify_in_transit_pending(const std::filesystem::path& run_dir,
                                       const std::vector<JsonValue>& aa_rows,
                                       ActionAuditSummary& actions);

}  // namespace native_arena
