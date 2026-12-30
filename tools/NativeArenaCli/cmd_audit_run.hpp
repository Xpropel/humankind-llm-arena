#pragma once

#include <cstdint>
#include <iosfwd>
#include <map>
#include <string>
#include <vector>

namespace native_arena {

struct AuditRunOptions {
    std::string run_dir;
    bool require_wire_matches = false;
    bool require_scoreboard = false;
    bool require_action_audit = false;
    bool strict_admission = false;
    bool require_hash_chain = false;
    bool require_request_proof = false;
    std::int64_t min_turns = 1;
    bool has_expected_models = false;
    std::map<int, std::string> expected_models;
    int min_seats = 4;
};

// Executes audit-run logic and writes structured JSON summary to out_json.
// Returns 0 on PASS, 1 on audit FAIL, 2 on invalid input arguments.
int run_audit_to_stream(const AuditRunOptions& opts, std::ostream& out_json);

// Implements:
//   audit-run <run_dir> [--require-wire-matches] [--require-scoreboard]
//                       [--require-action-audit] [--min-turns N]
//                       [--expected-models 0=m0,1=m1,...] [--min-seats K]
int cmd_audit_run(const std::vector<std::string>& args);

}  // namespace native_arena
