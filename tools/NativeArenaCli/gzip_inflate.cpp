#include "gzip_inflate.hpp"

#include <array>
#include <cstdint>
#include <fstream>
#include <sstream>
#include <vector>

namespace native_arena {
namespace {

namespace fs = std::filesystem;

constexpr std::size_t kMaxBits = 15u;

bool gzip_error(std::string& error, const char* reason) {
    error = reason;
    return false;
}

std::array<std::uint32_t, 256> make_crc32_table() {
    std::array<std::uint32_t, 256> tbl{};
    for (std::uint32_t i = 0u; i < 256u; ++i) {
        std::uint32_t c = i;
        for (int b = 0; b < 8; ++b) {
            c = (c & 1u) != 0u ? (0xEDB88320u ^ (c >> 1u)) : (c >> 1u);
        }
        tbl[i] = c;
    }
    return tbl;
}

class BitReader {
public:
    BitReader(const std::uint8_t* data, std::size_t len, std::size_t start_pos)
        : data_(data), len_(len), pos_(start_pos) {}

    bool read_bits(std::size_t count, std::uint32_t& out) {
        while (bit_count_ < count) {
            if (pos_ >= len_) return false;
            bit_buf_ |= static_cast<std::uint64_t>(data_[pos_++]) << bit_count_;
            bit_count_ += 8u;
        }
        const std::uint64_t mask = (count == 32u) ? 0xFFFFFFFFull : ((1ull << count) - 1ull);
        out = static_cast<std::uint32_t>(bit_buf_ & mask);
        bit_buf_ >>= count;
        bit_count_ -= count;
        return true;
    }

    void align_byte() {
        const std::size_t drop = bit_count_ & 7u;
        if (drop > 0u) {
            bit_buf_ >>= drop;
            bit_count_ -= drop;
        }
    }

    std::size_t byte_pos() const {
        return pos_ - (bit_count_ / 8u);
    }

    bool read_aligned_bytes(std::size_t count, std::uint8_t* dst) {
        align_byte();
        const std::size_t start = byte_pos();
        if (count > len_ || start > len_ - count) return false;
        for (std::size_t i = 0u; i < count; ++i) {
            dst[i] = data_[start + i];
        }
        pos_ = start + count;
        bit_buf_ = 0u;
        bit_count_ = 0u;
        return true;
    }

    bool read_u16_le(std::uint16_t& out) {
        std::uint8_t b[2] = {0u, 0u};
        if (!read_aligned_bytes(2u, b)) return false;
        out = static_cast<std::uint16_t>(static_cast<std::uint16_t>(b[0]) |
                                         static_cast<std::uint16_t>(static_cast<std::uint16_t>(b[1]) << 8u));
        return true;
    }

    std::size_t remaining_aligned() const {
        const std::size_t bp = pos_ - ((bit_count_ + 7u) / 8u);
        return (bp <= len_) ? (len_ - bp) : 0u;
    }

    bool skip_to_aligned(std::size_t new_pos) {
        if (new_pos > len_) return false;
        pos_ = new_pos;
        bit_buf_ = 0u;
        bit_count_ = 0u;
        return true;
    }

private:
    const std::uint8_t* data_ = nullptr;
    std::size_t len_ = 0u;
    std::size_t pos_ = 0u;
    std::uint64_t bit_buf_ = 0u;
    std::size_t bit_count_ = 0u;
};

enum class TreeRule { Legacy, LegacyDistance, Complete, ActionData };

struct HuffTable {
    std::array<std::uint32_t, kMaxBits + 1u> count{};
    std::vector<std::uint16_t> symbols;
    std::size_t max_len = 0u;

    bool build(const std::vector<std::uint8_t>& lengths, TreeRule rule, std::string& err) {
        count.fill(0u);
        max_len = 0u;
        std::size_t used = 0u;
        for (std::uint8_t len : lengths) {
            if (len > kMaxBits) return gzip_error(err, "Huffman code length exceeds 15 bits");
            if (len > 0u) {
                ++used;
                ++count[len];
                if (len > max_len) max_len = len;
            }
        }
        if (max_len == 0u) {
            symbols.clear();
            if (rule == TreeRule::Complete) return gzip_error(err, "Incomplete Huffman code table");
            return true;
        }
        std::int64_t left = 1;
        for (std::size_t bits = 1u; bits <= kMaxBits; ++bits) {
            left <<= 1;
            left -= static_cast<std::int64_t>(count[bits]);
            if (left < 0) return gzip_error(err, "Over-subscribed Huffman code table");
        }
        // gzip1 requires a complete code-length alphabet. A nonempty data tree
        // may leave space only for a lone one-bit code. An empty distance tree
        // above cannot decode a match. Preserve the old general gzip reader.
        if (left > 0 && (rule == TreeRule::Complete || (rule == TreeRule::ActionData && max_len != 1u) ||
                         (rule == TreeRule::Legacy && used > 1u)))
            return gzip_error(err, "Incomplete Huffman code table");
        std::array<std::uint32_t, kMaxBits + 1u> offs{};
        for (std::size_t bits = 1u; bits < kMaxBits; ++bits) {
            offs[bits + 1u] = offs[bits] + count[bits];
        }
        symbols.assign(lengths.size(), 0u);
        for (std::size_t sym = 0u; sym < lengths.size(); ++sym) {
            const std::uint8_t len = lengths[sym];
            if (len > 0u) symbols[offs[len]++] = static_cast<std::uint16_t>(sym);
        }
        return true;
    }

    bool decode(BitReader& br, std::uint16_t& out_sym) const {
        if (max_len == 0u) return false;
        std::uint32_t code = 0u;
        std::uint32_t first = 0u;
        std::uint32_t index = 0u;
        for (std::size_t len = 1u; len <= max_len; ++len) {
            std::uint32_t bit = 0u;
            if (!br.read_bits(1u, bit)) return false;
            code = (code << 1u) | bit;
            const std::uint32_t cnt = count[len];
            if (code >= first && (code - first) < cnt) {
                const std::size_t pos = static_cast<std::size_t>(index + (code - first));
                if (pos >= symbols.size()) return false;
                out_sym = symbols[pos];
                return true;
            }
            index += cnt;
            first = (first + cnt) << 1u;
        }
        return false;
    }
};

std::uint32_t read_u32_le(const std::uint8_t* p) {
    return static_cast<std::uint32_t>(p[0]) |
           (static_cast<std::uint32_t>(p[1]) << 8u) |
           (static_cast<std::uint32_t>(p[2]) << 16u) |
           (static_cast<std::uint32_t>(p[3]) << 24u);
}

bool build_fixed_tables(HuffTable& litlen, HuffTable& dist, std::string& err) {
    std::vector<std::uint8_t> ll(288u, 0u);
    for (std::size_t i = 0u; i <= 143u; ++i) ll[i] = 8u;
    for (std::size_t i = 144u; i <= 255u; ++i) ll[i] = 9u;
    for (std::size_t i = 256u; i <= 279u; ++i) ll[i] = 7u;
    for (std::size_t i = 280u; i <= 287u; ++i) ll[i] = 8u;
    if (!litlen.build(ll, TreeRule::Complete, err)) return false;
    std::vector<std::uint8_t> dl(32u, 5u);
    return dist.build(dl, TreeRule::Complete, err);
}

bool build_dynamic_tables(BitReader& br, HuffTable& litlen, HuffTable& dist, std::string& err, bool action_page) {
    std::uint32_t hlit_raw = 0u;
    std::uint32_t hdist_raw = 0u;
    std::uint32_t hclen_raw = 0u;
    if (!br.read_bits(5u, hlit_raw) || !br.read_bits(5u, hdist_raw) || !br.read_bits(4u, hclen_raw))
        return gzip_error(err, "Truncated dynamic Huffman header");
    const std::size_t nlen = static_cast<std::size_t>(hlit_raw) + 257u;
    const std::size_t ndist = static_cast<std::size_t>(hdist_raw) + 1u;
    const std::size_t ncode = static_cast<std::size_t>(hclen_raw) + 4u;
    if (nlen > 286u || ndist > 30u) return gzip_error(err, "Invalid dynamic Huffman table sizes");
    static const std::uint8_t kCodeOrder[19] = {
        16u, 17u, 18u, 0u, 8u, 7u, 9u, 6u, 10u, 5u,
        11u, 4u, 12u, 3u, 13u, 2u, 14u, 1u, 15u
    };
    std::vector<std::uint8_t> code_lens(19u, 0u);
    for (std::size_t i = 0u; i < ncode; ++i) {
        std::uint32_t v = 0u;
        if (!br.read_bits(3u, v)) return gzip_error(err, "Truncated code-length alphabet");
        code_lens[kCodeOrder[i]] = static_cast<std::uint8_t>(v);
    }
    HuffTable code_tbl;
    if (!code_tbl.build(code_lens, action_page ? TreeRule::Complete : TreeRule::Legacy, err)) return false;

    const std::size_t total = nlen + ndist;
    std::vector<std::uint8_t> lengths(total, 0u);
    std::size_t idx = 0u;
    while (idx < total) {
        std::uint16_t sym = 0u;
        if (!code_tbl.decode(br, sym)) return gzip_error(err, "Invalid code-length symbol in dynamic header");
        if (sym < 16u) {
            lengths[idx++] = static_cast<std::uint8_t>(sym);
        } else {
            std::uint8_t repeat_val = 0u;
            std::size_t extra_bits = 0u;
            std::size_t base_rep = 0u;
            if (sym == 16u) {
                if (idx == 0u) return gzip_error(err, "Repeat-previous code at index 0");
                repeat_val = lengths[idx - 1u];
                extra_bits = 2u;
                base_rep = 3u;
            } else if (sym == 17u) {
                extra_bits = 3u;
                base_rep = 3u;
            } else {
                extra_bits = 7u;
                base_rep = 11u;
            }
            std::uint32_t extra = 0u;
            if (!br.read_bits(extra_bits, extra)) return gzip_error(err, "Truncated dynamic code repeat count");
            const std::size_t count = base_rep + static_cast<std::size_t>(extra);
            if (idx + count > total) return gzip_error(err, "Dynamic Huffman code lengths overflow table");
            for (std::size_t r = 0u; r < count; ++r) {
                lengths[idx++] = repeat_val;
            }
        }
    }
    std::vector<std::uint8_t> ll(lengths.begin(), lengths.begin() + static_cast<std::ptrdiff_t>(nlen));
    std::vector<std::uint8_t> dl(lengths.begin() + static_cast<std::ptrdiff_t>(nlen), lengths.end());
    if (ll.size() <= 256u || ll[256u] == 0u)
        return gzip_error(err, "Dynamic Huffman table missing end-of-block symbol");
    if (!litlen.build(ll, action_page ? TreeRule::ActionData : TreeRule::Legacy, err)) return false;
    return dist.build(dl, action_page ? TreeRule::ActionData : TreeRule::LegacyDistance, err);
}

bool decode_huffman_block(BitReader& br,
                          const HuffTable& litlen,
                          const HuffTable& dist,
                          std::string& out_member,
                          std::size_t max_remaining,
                          std::string& err) {
    static const std::uint16_t kLenBase[29] = {
        3u, 4u, 5u, 6u, 7u, 8u, 9u, 10u, 11u, 13u,
        15u, 17u, 19u, 23u, 27u, 31u, 35u, 43u, 51u, 59u,
        67u, 83u, 99u, 115u, 131u, 163u, 195u, 227u, 258u
    };
    static const std::uint8_t kLenExtra[29] = {
        0u, 0u, 0u, 0u, 0u, 0u, 0u, 0u, 1u, 1u,
        1u, 1u, 2u, 2u, 2u, 2u, 3u, 3u, 3u, 3u,
        4u, 4u, 4u, 4u, 5u, 5u, 5u, 5u, 0u
    };
    static const std::uint16_t kDistBase[30] = {
        1u, 2u, 3u, 4u, 5u, 7u, 9u, 13u, 17u, 25u,
        33u, 49u, 65u, 97u, 129u, 193u, 257u, 385u, 513u, 769u,
        1025u, 1537u, 2049u, 3073u, 4097u, 6145u, 8193u, 12289u, 16385u, 24577u
    };
    static const std::uint8_t kDistExtra[30] = {
        0u, 0u, 0u, 0u, 1u, 1u, 2u, 2u, 3u, 3u,
        4u, 4u, 5u, 5u, 6u, 6u, 7u, 7u, 8u, 8u,
        9u, 9u, 10u, 10u, 11u, 11u, 12u, 12u, 13u, 13u
    };
    for (;;) {
        std::uint16_t sym = 0u;
        if (!litlen.decode(br, sym)) return gzip_error(err, "Invalid or truncated DEFLATE literal/length code");
        if (sym < 256u) {
            if (out_member.size() >= max_remaining)
                return gzip_error(err, "Gzip output exceeds maximum size cap");
            out_member.push_back(static_cast<char>(static_cast<unsigned char>(sym)));
            continue;
        }
        if (sym == 256u) return true;
        if (sym > 285u) return gzip_error(err, "Invalid DEFLATE length symbol");
        const std::size_t li = static_cast<std::size_t>(sym - 257u);
        std::uint32_t lextra = 0u;
        if (kLenExtra[li] > 0u && !br.read_bits(kLenExtra[li], lextra))
            return gzip_error(err, "Truncated DEFLATE length extra bits");
        const std::size_t match_len = static_cast<std::size_t>(kLenBase[li]) + static_cast<std::size_t>(lextra);
        std::uint16_t dsym = 0u;
        if (!dist.decode(br, dsym) || dsym >= 30u)
            return gzip_error(err, "Invalid or truncated DEFLATE distance code");
        std::uint32_t dextra = 0u;
        if (kDistExtra[dsym] > 0u && !br.read_bits(kDistExtra[dsym], dextra))
            return gzip_error(err, "Truncated DEFLATE distance extra bits");
        const std::size_t distance = static_cast<std::size_t>(kDistBase[dsym]) + static_cast<std::size_t>(dextra);
        if (distance == 0u || distance > out_member.size())
            return gzip_error(err, "DEFLATE back-reference precedes start of stream");
        if (match_len > max_remaining || out_member.size() > max_remaining - match_len)
            return gzip_error(err, "Gzip output exceeds maximum size cap");
        for (std::size_t k = 0u; k < match_len; ++k) {
            out_member.push_back(out_member[out_member.size() - distance]);
        }
    }
}

bool inflate_one_member(const std::uint8_t* data,
                        std::size_t len,
                        std::size_t& io_offset,
                        std::string& out_plain,
                        std::size_t max_output_bytes,
                        std::string& out_err, bool action_page) {
    if (len < io_offset + 10u) return gzip_error(out_err, "Truncated gzip header");
    const std::size_t hdr_start = io_offset;
    if (data[io_offset] != 0x1Fu || data[io_offset + 1u] != 0x8Bu)
        return gzip_error(out_err, "Invalid gzip magic bytes");
    if (data[io_offset + 2u] != 8u)
        return gzip_error(out_err, "Unsupported gzip compression method (expected DEFLATE)");
    const std::uint8_t flg = data[io_offset + 3u];
    if ((flg & 0xE0u) != 0u) return gzip_error(out_err, "Reserved gzip header flag bits set");
    io_offset += 10u;
    if ((flg & 0x04u) != 0u) {
        if (io_offset + 2u > len) return gzip_error(out_err, "Truncated gzip FEXTRA length");
        const std::size_t xlen = static_cast<std::size_t>(data[io_offset]) |
                                 (static_cast<std::size_t>(data[io_offset + 1u]) << 8u);
        io_offset += 2u;
        if (io_offset + xlen > len) return gzip_error(out_err, "Truncated gzip FEXTRA payload");
        io_offset += xlen;
    }
    if ((flg & 0x08u) != 0u) {
        while (io_offset < len && data[io_offset] != 0u) ++io_offset;
        if (io_offset >= len) return gzip_error(out_err, "Unterminated gzip FNAME");
        ++io_offset;
    }
    if ((flg & 0x10u) != 0u) {
        while (io_offset < len && data[io_offset] != 0u) ++io_offset;
        if (io_offset >= len) return gzip_error(out_err, "Unterminated gzip FCOMMENT");
        ++io_offset;
    }
    if ((flg & 0x02u) != 0u) {
        if (io_offset + 2u > len) return gzip_error(out_err, "Truncated gzip FHCRC");
        const std::uint16_t want_hcrc = static_cast<std::uint16_t>(
            static_cast<std::uint16_t>(data[io_offset]) |
            static_cast<std::uint16_t>(static_cast<std::uint16_t>(data[io_offset + 1u]) << 8u));
        const std::uint16_t got_hcrc = static_cast<std::uint16_t>(
            crc32_ieee(data + hdr_start, io_offset - hdr_start) & 0xFFFFu);
        if (got_hcrc != want_hcrc) return gzip_error(out_err, "Gzip header CRC16 mismatch");
        io_offset += 2u;
    }

    const std::size_t max_remaining = max_output_bytes - out_plain.size();
    std::string member;
    BitReader br(data, len, io_offset);
    bool bfinal = false;
    while (!bfinal) {
        std::uint32_t bf_bit = 0u;
        std::uint32_t btype = 0u;
        if (!br.read_bits(1u, bf_bit) || !br.read_bits(2u, btype))
            return gzip_error(out_err, "Truncated DEFLATE block header");
        bfinal = (bf_bit != 0u);
        if (btype == 0u) {
            std::uint16_t blen = 0u;
            std::uint16_t bnlen = 0u;
            if (!br.read_u16_le(blen) || !br.read_u16_le(bnlen))
                return gzip_error(out_err, "Truncated stored DEFLATE block header");
            if ((blen ^ bnlen) != 0xFFFFu) return gzip_error(out_err, "Stored DEFLATE block LEN/NLEN mismatch");
            if (static_cast<std::size_t>(blen) > max_remaining ||
                member.size() > max_remaining - static_cast<std::size_t>(blen)) {
                out_err = "Gzip output exceeds maximum size cap";
                return false;
            }
            const std::size_t cur_len = member.size();
            member.resize(cur_len + static_cast<std::size_t>(blen));
            if (blen > 0u &&
                !br.read_aligned_bytes(static_cast<std::size_t>(blen),
                                       reinterpret_cast<std::uint8_t*>(&member[cur_len]))) {
                out_err = "Truncated stored DEFLATE block payload";
                return false;
            }
        } else if (btype == 1u) {
            HuffTable litlen;
            HuffTable dist;
            if (!build_fixed_tables(litlen, dist, out_err)) return false;
            if (!decode_huffman_block(br, litlen, dist, member, max_remaining, out_err)) return false;
        } else if (btype == 2u) {
            HuffTable litlen;
            HuffTable dist;
            if (!build_dynamic_tables(br, litlen, dist, out_err, action_page)) return false;
            if (!decode_huffman_block(br, litlen, dist, member, max_remaining, out_err)) return false;
        } else {
            out_err = "Reserved DEFLATE block type 3";
            return false;
        }
    }

    std::uint8_t trailer[8] = {};
    if (!br.read_aligned_bytes(8u, trailer)) return gzip_error(out_err, "Truncated gzip trailer");
    const std::uint32_t want_crc = read_u32_le(trailer);
    const std::uint32_t want_isize = read_u32_le(trailer + 4u);
    const std::uint32_t got_crc = crc32_ieee(member.data(), member.size());
    const std::uint32_t got_isize = static_cast<std::uint32_t>(member.size() & 0xFFFFFFFFu);
    if (got_crc != want_crc) return gzip_error(out_err, "Gzip CRC-32 mismatch");
    if (got_isize != want_isize) return gzip_error(out_err, "Gzip ISIZE mismatch");
    out_plain.append(member);
    io_offset = br.byte_pos();
    return br.skip_to_aligned(io_offset) && br.remaining_aligned() <= len;
}

}  // namespace

std::uint32_t crc32_ieee(const void* data, std::size_t len, std::uint32_t seed) {
    static const std::array<std::uint32_t, 256> kTable = make_crc32_table();
    const std::uint8_t* bytes = static_cast<const std::uint8_t*>(data);
    std::uint32_t crc = seed ^ 0xFFFFFFFFu;
    for (std::size_t i = 0u; i < len; ++i) {
        crc = kTable[(crc ^ bytes[i]) & 0xFFu] ^ (crc >> 8u);
    }
    return crc ^ 0xFFFFFFFFu;
}

bool inflate_gzip_bytes(const std::string& gz_bytes,
                        std::string& out_plain,
                        std::string& out_err,
                        std::size_t max_output_bytes) {
    out_plain.clear();
    out_err.clear();
    if (gz_bytes.empty()) return gzip_error(out_err, "Empty gzip input");
    const std::uint8_t* data = reinterpret_cast<const std::uint8_t*>(gz_bytes.data());
    std::size_t offset = 0u;
    while (offset < gz_bytes.size()) {
        if (!inflate_one_member(data, gz_bytes.size(), offset, out_plain, max_output_bytes, out_err, false)) {
            out_plain.clear();
            return false;
        }
    }
    return true;
}

bool inflate_single_action_gzip(const std::string& gz_bytes,
                                std::string& out_plain,
                                std::string& out_err,
                                std::size_t max_output_bytes) {
    out_plain.clear();
    out_err.clear();
    constexpr std::size_t max_plain = 128u * 1024u * 1024u;
    constexpr std::size_t overhead = 1024u * 1024u;
    const std::size_t limit = max_output_bytes < max_plain ? max_output_bytes : max_plain;
    if (gz_bytes.size() < 18u || gz_bytes.size() > limit + overhead ||
        gz_bytes[3] != '\0' || limit == 0u) {
        out_err = "Invalid action page header or size";
        return false;
    }
    const auto* data = reinterpret_cast<const std::uint8_t*>(gz_bytes.data());
    std::size_t offset = 0u;
    if (!inflate_one_member(data, gz_bytes.size(), offset, out_plain, limit, out_err, true) ||
        offset != gz_bytes.size() || out_plain.empty() ||
        gz_bytes.size() > out_plain.size() + overhead) {
        out_plain.clear();
        out_err = "Invalid action page member";
        return false;
    }
    return true;
}

bool inflate_gzip_file_no_symlink(const fs::path& path,
                                  std::string& out_plain,
                                  std::string& out_err,
                                  std::size_t max_output_bytes) {
    out_plain.clear();
    out_err.clear();
    std::error_code ec;
    const fs::file_status st = fs::symlink_status(path, ec);
    if (ec || !fs::is_regular_file(st) || fs::is_symlink(st))
        return gzip_error(out_err, "Missing or symlinked gzip file");
    std::ifstream in(path, std::ios::binary);
    if (!in.is_open()) return gzip_error(out_err, "Failed opening gzip file");
    std::ostringstream ss;
    ss << in.rdbuf();
    if (in.bad()) return gzip_error(out_err, "I/O error reading gzip file");
    return inflate_gzip_bytes(ss.str(), out_plain, out_err, max_output_bytes);
}

}  // namespace native_arena
