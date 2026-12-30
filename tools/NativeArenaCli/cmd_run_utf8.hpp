#pragma once

#include <string>
#include <vector>

namespace native_arena {

// Implements:
//   run-utf8 [--env-file-or-stdin-key <ENV_NAME>] -- <exe> [args...]
// Reads any requested secret strictly in-memory from piped stdin or inherited env,
// never persists or echoes it, forwards child stdout/stderr as raw UTF-8 binary bytes,
// and returns the exact child exit code.
int cmd_run_utf8(const std::vector<std::string>& args);

// Internal helper exposed for self-test verification of exact UTF-8 forwarding
// and in-memory env injection without needing shell/Python utilities.
int cmd_selftest_child(const std::vector<std::string>& args);

}  // namespace native_arena
