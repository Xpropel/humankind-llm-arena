#pragma once

#include "gzip_inflate.hpp"

#include <cstdint>
#include <initializer_list>
#include <string>

namespace native_arena::action_tree_tests {

// These fixtures need only the two bit orders used by a dynamic DEFLATE block.
// The low bits of ordinary fields go first. Huffman codewords go MSB first.
struct Bits {
    std::string bytes;
    unsigned used = 0u;

    void field(unsigned value, unsigned width) {
        for (unsigned i = 0; i < width; ++i) {
            if (used == 0u) bytes.push_back('\0');
            const unsigned byte = static_cast<unsigned char>(bytes.back());
            bytes.back() = static_cast<char>(byte | (((value >> i) & 1u) << used));
            used = (used + 1u) % 8u;
        }
    }

    void code(unsigned value, unsigned width) {
        while (width > 0u) {
            --width;
            field(value >> width, 1u);
        }
    }
};

enum class Body { Space, Repeat, End, LongEnd, MissingEnd, BadAlphabet };

// The alphabet for code lengths 0, 1, 2 and 3 has codes 00, 01, 10 and 11.
// No repeat codes are used. Each test deliberately chooses the distance lengths.
inline std::string final_block(std::initializer_list<unsigned> distances, Body body) {
    Bits bits;
    bits.field(1u, 1u);  // BFINAL
    bits.field(2u, 2u);  // dynamic
    bits.field(1u, 5u);  // 258 literal/length entries, including length symbol 257
    bits.field(static_cast<unsigned>(distances.size() - 1u), 5u);
    bits.field(14u, 4u); // 18 code-length entries, through symbol 1
    for (unsigned symbol : {16u, 17u, 18u, 0u, 8u, 7u, 9u, 6u, 10u, 5u, 11u, 4u, 12u, 3u, 13u, 2u, 14u, 1u}) {
        const bool present = symbol <= 3u && !(symbol == 3u && body == Body::BadAlphabet);
        bits.field(present ? 2u : 0u, 3u);
    }
    const bool end_only = body == Body::End || body == Body::LongEnd || body == Body::MissingEnd;
    const unsigned end_width = body == Body::LongEnd ? 2u : 1u;
    for (unsigned i = 0u; i < 258u; ++i) {
        unsigned width = 0u;
        if (end_only) {
            if (i == 256u && body != Body::MissingEnd) width = end_width;
        } else {
            if (i == 32u) width = 1u;
            if (i == 256u || i == 257u) width = 2u;
        }
        bits.code(width, 2u);
    }
    for (unsigned width : distances) bits.code(width, 2u);
    if (end_only) {
        bits.code(0u, end_width);
    } else {
        // Space = 0, end of block = 10, length three = 11. For the match
        // cases the first distance is code zero, denoting distance one.
        bits.code(0u, 1u);
        if (body == Body::Repeat) {
            bits.code(3u, 2u);
            bits.code(0u, *distances.begin());
        }
        bits.code(2u, 2u);
    }
    return bits.bytes;
}

template<class Member, class Archive, class Check>
void run(const std::string& prefix, Member member, Archive archive, Check check) {
    const auto test = [&](std::initializer_list<unsigned> distances, Body body,
                          bool accepted, bool old_accepted, const char* label) {
        const auto spaces = body == Body::Repeat ? 4u : (body == Body::Space || body == Body::BadAlphabet ? 1u : 0u);
        const auto raw = prefix + std::string(spaces, ' ');
        // Keep the header and first stored block of a real synthetic page.
        // The second block adds only JSON whitespace. Seal the expected raw
        // bytes independently so a malformed tree cannot fail just on CRC.
        auto wire = member(prefix);
        const auto sealed = member(raw);
        if (wire.size() < 19u || sealed.size() < 19u || distances.size() == 0u) {
            check(false, label);
            return;
        }
        wire[10] = '\0'; // first block is no longer final
        wire.resize(wire.size() - 8u);
        wire += final_block(distances, body);
        wire.append(sealed, sealed.size() - 8u, 8u);

        std::string decoded, error;
        const bool legacy = inflate_gzip_bytes(wire, decoded, error, raw.size());
        const bool old_ok = legacy == old_accepted &&
            (legacy ? decoded == raw && error.empty() : decoded.empty() && !error.empty());
        const bool page = inflate_single_action_gzip(wire, decoded, error, raw.size());
        const bool page_ok = page == accepted &&
            (page ? decoded == raw && error.empty() : decoded.empty() && !error.empty());
        const bool retained = archive(raw, wire);
        check(old_ok && page_ok && retained == accepted, std::string("dynamic tree: ") + label);
    };
    test({0}, Body::Space, true, true, "literal without distances");
    test({0, 0}, Body::Space, true, true, "unused empty distance table");
    test({0, 1}, Body::Space, true, true, "single distance at a later symbol");
    test({1}, Body::Repeat, true, true, "one-bit distance in use");
    test({1, 1}, Body::Repeat, true, true, "complete one-bit distances");
    test({1, 2, 2}, Body::Repeat, true, true, "complete mixed distances");
    test({1, 2, 3, 3}, Body::Repeat, true, true, "complete three-level distances");
    test({2, 2, 2, 2}, Body::Repeat, true, true, "complete two-bit distances");
    test({0}, Body::Repeat, false, false, "match without distances");
    test({1, 1, 1}, Body::Space, false, false, "oversubscribed distances");
    test({2}, Body::Space, false, true, "unused long singleton");
    test({2}, Body::Repeat, false, true, "long singleton in use");
    test({1, 2}, Body::Repeat, false, true, "partial mixed distances");
    test({2, 2}, Body::Repeat, false, true, "partial distances in use");
    test({2, 2}, Body::Space, false, true, "unused partial distances");
    test({2, 2, 2, 0}, Body::Space, false, true, "partial distances with an unused symbol");
    test({0}, Body::End, true, true, "one-bit end alone");
    test({0}, Body::LongEnd, false, true, "long end alone");
    test({0}, Body::MissingEnd, false, false, "missing end");
    test({0}, Body::BadAlphabet, false, false, "partial code-length alphabet");
}

}  // namespace native_arena::action_tree_tests
