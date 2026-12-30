#include "sha256.hpp"

#include <cstring>
#include <fstream>
#include <vector>

namespace native_arena {
namespace {

constexpr std::uint32_t kRoundConstants[64] = {
    0x428a2f98u, 0x71374491u, 0xb5c0fbcfu, 0xe9b5dba5u,
    0x3956c25bu, 0x59f111f1u, 0x923f82a4u, 0xab1c5ed5u,
    0xd807aa98u, 0x12835b01u, 0x243185beu, 0x550c7dc3u,
    0x72be5d74u, 0x80deb1feu, 0x9bdc06a7u, 0xc19bf174u,
    0xe49b69c1u, 0xefbe4786u, 0x0fc19dc6u, 0x240ca1ccu,
    0x2de92c6fu, 0x4a7484aau, 0x5cb0a9dcu, 0x76f988dau,
    0x983e5152u, 0xa831c66du, 0xb00327c8u, 0xbf597fc7u,
    0xc6e00bf3u, 0xd5a79147u, 0x06ca6351u, 0x14292967u,
    0x27b70a85u, 0x2e1b2138u, 0x4d2c6dfcu, 0x53380d13u,
    0x650a7354u, 0x766a0abbu, 0x81c2c92eu, 0x92722c85u,
    0xa2bfe8a1u, 0xa81a664bu, 0xc24b8b70u, 0xc76c51a3u,
    0xd192e819u, 0xd6990624u, 0xf40e3585u, 0x106aa070u,
    0x19a4c116u, 0x1e376c08u, 0x2748774cu, 0x34b0bcb5u,
    0x391c0cb3u, 0x4ed8aa4au, 0x5b9cca4fu, 0x682e6ff3u,
    0x748f82eeu, 0x78a5636fu, 0x84c87814u, 0x8cc70208u,
    0x90befffau, 0xa4506cebu, 0xbef9a3f7u, 0xc67178f2u
};

inline std::uint32_t rotr(std::uint32_t value, unsigned int bits) {
    return (value >> bits) | (value << (32u - bits));
}

inline std::uint32_t load_be32(const std::uint8_t* p) {
    return (static_cast<std::uint32_t>(p[0]) << 24) |
           (static_cast<std::uint32_t>(p[1]) << 16) |
           (static_cast<std::uint32_t>(p[2]) << 8) |
           static_cast<std::uint32_t>(p[3]);
}

inline void store_be32(std::uint8_t* p, std::uint32_t v) {
    p[0] = static_cast<std::uint8_t>((v >> 24) & 0xffu);
    p[1] = static_cast<std::uint8_t>((v >> 16) & 0xffu);
    p[2] = static_cast<std::uint8_t>((v >> 8) & 0xffu);
    p[3] = static_cast<std::uint8_t>(v & 0xffu);
}

inline void store_be64(std::uint8_t* p, std::uint64_t v) {
    p[0] = static_cast<std::uint8_t>((v >> 56) & 0xffu);
    p[1] = static_cast<std::uint8_t>((v >> 48) & 0xffu);
    p[2] = static_cast<std::uint8_t>((v >> 40) & 0xffu);
    p[3] = static_cast<std::uint8_t>((v >> 32) & 0xffu);
    p[4] = static_cast<std::uint8_t>((v >> 24) & 0xffu);
    p[5] = static_cast<std::uint8_t>((v >> 16) & 0xffu);
    p[6] = static_cast<std::uint8_t>((v >> 8) & 0xffu);
    p[7] = static_cast<std::uint8_t>(v & 0xffu);
}

}  // namespace

Sha256::Sha256()
    : state_{0x6a09e667u, 0xbb67ae85u, 0x3c6ef372u, 0xa54ff53au,
             0x510e527fu, 0x9b05688cu, 0x1f83d9abu, 0x5be0cd19u},
      bit_count_(0),
      buffer_{},
      buffer_len_(0),
      finalized_(false) {}

void Sha256::transform(const std::uint8_t block[kBlockSize]) {
    std::uint32_t w[64];
    for (std::size_t i = 0; i < 16; ++i) {
        w[i] = load_be32(block + i * 4);
    }
    for (std::size_t i = 16; i < 64; ++i) {
        const std::uint32_t s0 = rotr(w[i - 15], 7) ^ rotr(w[i - 15], 18) ^ (w[i - 15] >> 3);
        const std::uint32_t s1 = rotr(w[i - 2], 17) ^ rotr(w[i - 2], 19) ^ (w[i - 2] >> 10);
        w[i] = w[i - 16] + s0 + w[i - 7] + s1;
    }

    std::uint32_t a = state_[0];
    std::uint32_t b = state_[1];
    std::uint32_t c = state_[2];
    std::uint32_t d = state_[3];
    std::uint32_t e = state_[4];
    std::uint32_t f = state_[5];
    std::uint32_t g = state_[6];
    std::uint32_t h = state_[7];

    for (std::size_t i = 0; i < 64; ++i) {
        const std::uint32_t S1 = rotr(e, 6) ^ rotr(e, 11) ^ rotr(e, 25);
        const std::uint32_t ch = (e & f) ^ ((~e) & g);
        const std::uint32_t temp1 = h + S1 + ch + kRoundConstants[i] + w[i];
        const std::uint32_t S0 = rotr(a, 2) ^ rotr(a, 13) ^ rotr(a, 22);
        const std::uint32_t maj = (a & b) ^ (a & c) ^ (b & c);
        const std::uint32_t temp2 = S0 + maj;

        h = g;
        g = f;
        f = e;
        e = d + temp1;
        d = c;
        c = b;
        b = a;
        a = temp1 + temp2;
    }

    state_[0] += a;
    state_[1] += b;
    state_[2] += c;
    state_[3] += d;
    state_[4] += e;
    state_[5] += f;
    state_[6] += g;
    state_[7] += h;
}

void Sha256::update(const std::uint8_t* data, std::size_t length) {
    if (finalized_ || data == nullptr || length == 0) {
        return;
    }
    bit_count_ += static_cast<std::uint64_t>(length) * 8u;
    std::size_t offset = 0;
    if (buffer_len_ > 0) {
        const std::size_t needed = kBlockSize - buffer_len_;
        const std::size_t take = (length < needed) ? length : needed;
        std::memcpy(buffer_.data() + buffer_len_, data, take);
        buffer_len_ += take;
        offset += take;
        if (buffer_len_ == kBlockSize) {
            transform(buffer_.data());
            buffer_len_ = 0;
        }
    }
    while (offset + kBlockSize <= length) {
        transform(data + offset);
        offset += kBlockSize;
    }
    if (offset < length) {
        buffer_len_ = length - offset;
        std::memcpy(buffer_.data(), data + offset, buffer_len_);
    }
}

void Sha256::update(const std::string& text) {
    if (!text.empty()) {
        update(reinterpret_cast<const std::uint8_t*>(text.data()), text.size());
    }
}

std::array<std::uint8_t, Sha256::kDigestSize> Sha256::finalize() {
    if (!finalized_) {
        buffer_[buffer_len_++] = 0x80u;
        if (buffer_len_ > 56) {
            while (buffer_len_ < kBlockSize) {
                buffer_[buffer_len_++] = 0u;
            }
            transform(buffer_.data());
            buffer_len_ = 0;
        }
        while (buffer_len_ < 56) {
            buffer_[buffer_len_++] = 0u;
        }
        store_be64(buffer_.data() + 56, bit_count_);
        transform(buffer_.data());
        finalized_ = true;
    }
    std::array<std::uint8_t, kDigestSize> digest{};
    for (std::size_t i = 0; i < 8; ++i) {
        store_be32(digest.data() + i * 4, state_[i]);
    }
    return digest;
}

std::string Sha256::to_hex_lower(const std::array<std::uint8_t, kDigestSize>& digest) {
    static constexpr char kHex[] = "0123456789abcdef";
    std::string out;
    out.resize(kDigestSize * 2);
    for (std::size_t i = 0; i < kDigestSize; ++i) {
        out[i * 2] = kHex[(digest[i] >> 4) & 0x0fu];
        out[i * 2 + 1] = kHex[digest[i] & 0x0fu];
    }
    return out;
}

std::string Sha256::hash_bytes(const std::uint8_t* data, std::size_t length) {
    Sha256 ctx;
    ctx.update(data, length);
    return to_hex_lower(ctx.finalize());
}

std::string Sha256::hash_string(const std::string& text) {
    Sha256 ctx;
    ctx.update(text);
    return to_hex_lower(ctx.finalize());
}

bool Sha256::hash_file(const std::filesystem::path& path,
                       std::string& out_hex,
                       std::uintmax_t& out_size,
                       std::string& out_error) {
    std::ifstream in(path, std::ios::binary);
    if (!in.is_open()) {
        out_error = "cannot open file for reading";
        return false;
    }
    Sha256 ctx;
    std::vector<char> chunk(65536);
    std::uintmax_t total = 0;
    while (in.good()) {
        in.read(chunk.data(), static_cast<std::streamsize>(chunk.size()));
        const std::streamsize got = in.gcount();
        if (got > 0) {
            ctx.update(reinterpret_cast<const std::uint8_t*>(chunk.data()),
                       static_cast<std::size_t>(got));
            total += static_cast<std::uintmax_t>(got);
        }
    }
    if (in.bad()) {
        out_error = "I/O error while reading file";
        return false;
    }
    out_hex = to_hex_lower(ctx.finalize());
    out_size = total;
    return true;
}

}  // namespace native_arena
