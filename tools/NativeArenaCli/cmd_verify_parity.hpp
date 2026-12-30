#pragma once

#include <string>
#include <vector>

namespace native_arena {

// Implements:
//   verify-parity <dirA> <dirB> [manifest.json] [--check-manifest <file.json>] [--write-manifest <file.json>]
// Recursively hashes all regular files via built-in FIPS 180-4 SHA-256, ignoring
// bin/, obj/, runs/, .pytest_cache/, __pycache__/, .DS_Store, and ._*.
// Supports both wrapped {"files": {...}} and flat {relPath: sha256} (source.sha256.json) manifests.
// Positional [manifest.json] and --check-manifest always verify (fail closed if missing, never write).
// Use explicit --write-manifest <file.json> to generate a manifest.
// Exits 0 only on 100% byte-identical match (and manifest match when checked).
int cmd_verify_parity(const std::vector<std::string>& args);

}  // namespace native_arena
