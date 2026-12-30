#pragma once

#include <string>

namespace native_arena {

// Runs built-in self-tests for FIPS 180-4 SHA-256, strict JSON parsing,
// verify-parity, audit-run (wire-match, 1017, HTTP 200, stream, turns, zero-leak
// secret scanner), and run-utf8 child spawning with piped secret + raw UTF-8 I/O.
int cmd_self_test(const std::string& self_exe_path);

}  // namespace native_arena
