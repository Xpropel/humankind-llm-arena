#pragma once

#include <ostream>
#include <string>
#include <vector>

namespace native_arena {

// Summarizes tool_calls.jsonl, action_audit.jsonl, and optional turn_metrics.jsonl
// using strict exact primary keys (ActionType|OrderType|currency, separate tool-call
// diagnostic text counts, and true per-seat EraIndex/CurrentFactionName/Fame deltas).
int cmd_summarize_run(const std::vector<std::string>& args);

int run_summarize_to_stream(const std::string& run_dir, std::ostream& out_json);

bool run_summarize_selftest(int& passed, int& failed);

}  // namespace native_arena
