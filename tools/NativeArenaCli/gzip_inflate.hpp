#pragma once

#include <cstddef>
#include <cstdint>
#include <filesystem>
#include <string>

namespace native_arena {

// Packed action pages have a fixed header, a single member and no trailing data.
bool inflate_single_action_gzip(const std::string& gz_bytes,
                                std::string& out_plain,
                                std::string& out_err,
                                std::size_t max_output_bytes);

// Pure ISO C++17 RFC 1952 gzip + RFC 1951 DEFLATE decompressor (zero zlib/external deps).
// Verifies gzip header flags, optional FEXTRA/FNAME/FCOMMENT/FHCRC, stored/fixed/dynamic
// Huffman blocks, IEEE 802.3 CRC-32, ISIZE modulo 2^32, multi-member streams, and bomb cap.
bool inflate_gzip_bytes(const std::string& gz_bytes,
                        std::string& out_plain,
                        std::string& out_err,
                        std::size_t max_output_bytes = 64u * 1024u * 1024u);

// Reads a non-symlink regular file and inflates it via inflate_gzip_bytes.
bool inflate_gzip_file_no_symlink(const std::filesystem::path& path,
                                  std::string& out_plain,
                                  std::string& out_err,
                                  std::size_t max_output_bytes = 64u * 1024u * 1024u);

// Computes IEEE 802.3 CRC-32 (polynomial 0xEDB88320).
std::uint32_t crc32_ieee(const void* data, std::size_t len, std::uint32_t seed = 0u);

}  // namespace native_arena
