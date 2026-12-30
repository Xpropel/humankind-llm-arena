#pragma once

namespace native_arena {

// Runs RFC 1951/1952 pure ISO C++17 gzip_inflate self-tests (stored, fixed, dynamic,
// UTF-8 JSON, overlapping LZ77, CRC/ISIZE/magic/BTYPE==11/truncation/bomb-cap).
void run_gzip_selftest(int& passed, int& failed);

}  // namespace native_arena
