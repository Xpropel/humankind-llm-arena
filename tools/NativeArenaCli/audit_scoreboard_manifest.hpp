#pragma once

#include "audit_extras.hpp"

#include <filesystem>
#include <iosfwd>
#include <string>
#include <vector>

namespace native_arena {

bool read_utf8_no_bom_file(const std::filesystem::path& path,
                           const std::string& bom_code,
                           const std::string& io_code,
                           std::string& out_text,
                           std::vector<AuditExtraFailure>& failures);

void audit_native_scoreboard(const std::filesystem::path& run_dir,
                             bool require_scoreboard,
                             ScoreboardSummary& out_summary,
                             std::vector<AuditExtraFailure>& out_failures);

void audit_match_manifest(const std::filesystem::path& run_dir,
                          ManifestSummary& out_summary,
                          std::vector<AuditExtraFailure>& out_failures);

void write_audit_extras_json(std::ostream& out_json,
                             const MarkerCoverageSummary& markers,
                             const ActionAuditSummary& actions,
                             const ScoreboardSummary& board,
                             const ManifestSummary& manifest);

}  // namespace native_arena
