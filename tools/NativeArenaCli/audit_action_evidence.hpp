#pragma once

#include "audit_deferred_settlement.hpp"
#include "audit_extras.hpp"
#include "json_mini.hpp"

#include <cstddef>
#include <cstdint>
#include <filesystem>
#include <fstream>
#include <string>
#include <system_error>
#include <vector>

namespace native_arena::action_pages {

// Match the committed gzip1 index framing. A CR is legal only as part of
// CRLF, including when the pair crosses a read boundary. JSON escapes are
// ordinary bytes here. The existing strict parser validates the rows.
inline bool packed_index_lines(const std::filesystem::path& file, std::uintmax_t bytes) {
    std::ifstream stream(file, std::ios::binary);
    if (!stream) return false;
    char block[16384];
    char last = 0;
    while (bytes != 0u) {
        const auto n = bytes < sizeof(block) ? static_cast<std::size_t>(bytes) : sizeof(block);
        if (!stream.read(block, static_cast<std::streamsize>(n))) return false;
        for (std::size_t i = 0; i < n; ++i) {
            if (last == '\r' && block[i] != '\n') return false;
            last = block[i];
        }
        bytes -= n;
    }
    return last == '\n' && stream.peek() == std::char_traits<char>::eof() && !stream.bad();
}

// A successful native order rules out an empty packed archive. This is a
// loss check only. It does not bind a page to an order or establish an effect.
inline bool requires_action_page(const JsonValue& row) {
    const auto* outcome = row.find("Outcome");
    const auto* type = row.find("OrderType");
    const auto* response = row.find("PostOrderResponse");
    const auto* value = row.find("PostOrderResponseValue");
    return outcome && outcome->is_string() && outcome->str_val == "Applied" &&
           type && type->is_string() && type->str_val.size() >= 6u &&
           type->str_val.compare(0u, 5u, "Order") == 0 &&
           type->str_val[5] >= 'A' && type->str_val[5] <= 'Z' &&
           response && response->is_string() && response->str_val == "Valid" &&
           value && value->is_int() && value->int_val == 1;
}

// Only called for an existing, direct action ledger when no index rows exist.
inline bool permits_empty_action_index(const std::filesystem::path& ledger) {
    std::error_code ec;
    const auto size = std::filesystem::file_size(ledger, ec);
    if (ec) return false;
    if (size == 0u) return true;
    std::vector<JsonValue> orders;
    std::vector<AuditExtraFailure> errors;
    if (!parse_jsonl_strict_file(ledger, "AA", orders, errors)) return false;
    for (const auto& order : orders) {
        if (requires_action_page(order)) return false;
    }
    return true;
}

}  // namespace native_arena::action_pages
