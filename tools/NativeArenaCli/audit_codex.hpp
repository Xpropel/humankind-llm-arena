#pragma once
#include "audit_extras.hpp"

namespace native_arena {
bool has_codex_marker(const JsonValue& row);
void audit_codex_rows(const std::filesystem::path& run_dir,
                      const std::vector<JsonValue>& rows,
                      std::vector<AuditExtraFailure>& failures);
}  // namespace native_arena
