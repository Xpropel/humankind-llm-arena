#pragma once

#include <array>
#include <cstddef>
#include <cstdint>
#include <filesystem>
#include <string>

namespace native_arena {

class Sha256 {
public:
    static constexpr std::size_t kDigestSize = 32;
    static constexpr std::size_t kBlockSize = 64;

    Sha256();
    void update(const std::uint8_t* data, std::size_t length);
    void update(const std::string& text);
    std::array<std::uint8_t, kDigestSize> finalize();

    static std::string to_hex_lower(const std::array<std::uint8_t, kDigestSize>& digest);
    static std::string hash_bytes(const std::uint8_t* data, std::size_t length);
    static std::string hash_string(const std::string& text);
    static bool hash_file(const std::filesystem::path& path,
                          std::string& out_hex,
                          std::uintmax_t& out_size,
                          std::string& out_error);

private:
    void transform(const std::uint8_t block[kBlockSize]);

    std::uint32_t state_[8];
    std::uint64_t bit_count_;
    std::array<std::uint8_t, kBlockSize> buffer_;
    std::size_t buffer_len_;
    bool finalized_;
};

}  // namespace native_arena
