#include "cmd_self_test_gzip.hpp"

#include "gzip_inflate.hpp"

#include <cstddef>
#include <iostream>
#include <string>

namespace native_arena {
namespace {

void gz_check(bool cond, const std::string& label, int& passed, int& failed) {
    if (cond) {
        ++passed;
        std::cout << "[PASS] " << label << "\n";
    } else {
        ++failed;
        std::cerr << "[FAIL] " << label << "\n";
    }
}

std::string bytes_to_str(const unsigned char* data, std::size_t n) {
    return std::string(reinterpret_cast<const char*>(data), n);
}

// kGzEmpty: plain_len=0, gz_len=20
static const unsigned char kGzEmpty[] = {
    0x1f, 0x8b, 0x08, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x13, 0x03, 0x00, 0x00, 0x00, 0x00, 0x00,
    0x00, 0x00, 0x00, 0x00,
};
// kGzStored: plain_len=35, gz_len=58
static const unsigned char kGzStored[] = {
    0x1f, 0x8b, 0x08, 0x00, 0x00, 0x00, 0x00, 0x00, 0x04, 0x13, 0x01, 0x23, 0x00, 0xdc, 0xff, 0x7b,
    0x22, 0x4d, 0x65, 0x74, 0x61, 0x22, 0x3a, 0x7b, 0x22, 0x54, 0x75, 0x72, 0x6e, 0x22, 0x3a, 0x31,
    0x2c, 0x22, 0x45, 0x6d, 0x70, 0x69, 0x72, 0x65, 0x49, 0x6e, 0x64, 0x65, 0x78, 0x22, 0x3a, 0x30,
    0x7d, 0x7d, 0x07, 0x9b, 0x5b, 0x9b, 0x23, 0x00, 0x00, 0x00,
};
// kGzFixedRle: plain_len=120, gz_len=26
static const unsigned char kGzFixedRle[] = {
    0x1f, 0x8b, 0x08, 0x00, 0x00, 0x00, 0x00, 0x00, 0x04, 0x13, 0x73, 0x74, 0xa4, 0x3d, 0x70, 0xc2,
    0x02, 0x00, 0x6b, 0x3a, 0xb4, 0x1b, 0x78, 0x00, 0x00, 0x00,
};
// kGzDynamicUtf8: plain_len=211, gz_len=183
static const unsigned char kGzDynamicUtf8[] = {
    0x1f, 0x8b, 0x08, 0x00, 0x00, 0x00, 0x00, 0x00, 0x02, 0x13, 0x4d, 0xce, 0x3d, 0x0a, 0xc2, 0x40,
    0x10, 0x05, 0xe0, 0xbb, 0xbc, 0x3a, 0x82, 0xf9, 0x41, 0xc3, 0x96, 0x82, 0x86, 0x80, 0xa9, 0x4c,
    0x27, 0x16, 0x1b, 0x76, 0x08, 0x0b, 0x9b, 0x8d, 0xac, 0x1b, 0x88, 0x84, 0x34, 0xf6, 0x5e, 0xc5,
    0xde, 0x0b, 0xe9, 0x35, 0x9c, 0x28, 0x8a, 0xe5, 0x7b, 0xc3, 0xfb, 0x98, 0x01, 0x05, 0x79, 0x09,
    0x31, 0x20, 0x93, 0x0d, 0xe5, 0x0a, 0x02, 0x75, 0x88, 0x00, 0xdb, 0x56, 0xaa, 0x77, 0x32, 0x53,
    0x2a, 0x3b, 0x67, 0x21, 0xc2, 0x24, 0x0d, 0xb0, 0x6e, 0x8e, 0xda, 0x51, 0x6e, 0x15, 0xf5, 0x10,
    0xf3, 0x00, 0x3b, 0x69, 0x55, 0xd5, 0xf6, 0x1b, 0xc7, 0x73, 0x88, 0x34, 0x8c, 0x47, 0xee, 0xc8,
    0x7b, 0x43, 0x0d, 0x59, 0x7f, 0x82, 0xd8, 0x0f, 0x7f, 0x39, 0xeb, 0x34, 0xa3, 0xcb, 0x74, 0x11,
    0x33, 0xaa, 0xcd, 0xd7, 0x89, 0x92, 0x88, 0xa9, 0x42, 0x6a, 0x5b, 0x92, 0x73, 0xda, 0xb7, 0xee,
    0xfc, 0xbb, 0x30, 0xe7, 0xa5, 0xef, 0x58, 0xc2, 0x8a, 0xb4, 0xad, 0x3f, 0x98, 0x9a, 0x7e, 0x94,
    0x15, 0x19, 0xae, 0x1f, 0xd7, 0xdb, 0xf3, 0x72, 0x9f, 0x4d, 0x2a, 0xc6, 0xc3, 0xf8, 0x02, 0x1f,
    0xde, 0xd2, 0xe7, 0xd3, 0x00, 0x00, 0x00,
};

}  // namespace

void run_gzip_selftest(int& passed, int& failed) {
    const std::string crc_vec = "123456789";
    gz_check(crc32_ieee(crc_vec.data(), crc_vec.size()) == 0xCBF43926u,
             "gzip IEEE CRC-32 standard vector", passed, failed);

    std::string out;
    std::string err;
    gz_check(inflate_gzip_bytes(bytes_to_str(kGzEmpty, sizeof(kGzEmpty)), out, err) && out.empty(),
             "gzip inflate empty member", passed, failed);

    const std::string want_stored = "{\"Meta\":{\"Turn\":1,\"EmpireIndex\":0}}";
    gz_check(inflate_gzip_bytes(bytes_to_str(kGzStored, sizeof(kGzStored)), out, err) && out == want_stored,
             "gzip inflate stored block (BTYPE=00)", passed, failed);

    const std::string want_rle = std::string(100u, 'A') + std::string(20u, 'B');
    gz_check(inflate_gzip_bytes(bytes_to_str(kGzFixedRle, sizeof(kGzFixedRle)), out, err) && out == want_rle,
             "gzip inflate fixed Huffman with overlapping LZ77 RLE", passed, failed);

    const std::string want_utf8 =
        "{\"Meta\":{\"GameId\":\"g1\",\"LoadId\":\"l1\",\"Turn\":148,\"EmpireIndex\":0,\"SandboxFrame\":813},"
        "\"Settlements\":[{\"SettlementGuid\":7863,\"TileIndex\":2420,\"MainTerritoryIndex\":24,"
        "\"Status\":\"BeingSettled\",\"Label\":\"\xE6\x8D\xAE\xE7\x82\xB9-7863\"}]}";
    gz_check(inflate_gzip_bytes(bytes_to_str(kGzDynamicUtf8, sizeof(kGzDynamicUtf8)), out, err) && out == want_utf8,
             "gzip inflate dynamic Huffman UTF-8 JSON", passed, failed);

    const std::string concat = bytes_to_str(kGzStored, sizeof(kGzStored)) + bytes_to_str(kGzFixedRle, sizeof(kGzFixedRle));
    gz_check(inflate_gzip_bytes(concat, out, err) && out == want_stored + want_rle,
             "gzip inflate multi-member concatenated stream", passed, failed);

    std::string bad_crc = bytes_to_str(kGzStored, sizeof(kGzStored));
    bad_crc[bad_crc.size() - 8u] = static_cast<char>(bad_crc[bad_crc.size() - 8u] ^ 0xFF);
    gz_check(!inflate_gzip_bytes(bad_crc, out, err) && err.find("CRC-32") != std::string::npos,
             "gzip rejects corrupt CRC-32", passed, failed);

    std::string bad_isize = bytes_to_str(kGzStored, sizeof(kGzStored));
    bad_isize[bad_isize.size() - 1u] = static_cast<char>(bad_isize[bad_isize.size() - 1u] ^ 0x01);
    gz_check(!inflate_gzip_bytes(bad_isize, out, err) && err.find("ISIZE") != std::string::npos,
             "gzip rejects corrupt ISIZE", passed, failed);

    std::string bad_magic = bytes_to_str(kGzEmpty, sizeof(kGzEmpty));
    bad_magic[0] = 'X';
    gz_check(!inflate_gzip_bytes(bad_magic, out, err) && err.find("magic") != std::string::npos,
             "gzip rejects invalid magic bytes", passed, failed);

    std::string bad_btype = bytes_to_str(kGzEmpty, sizeof(kGzEmpty));
    bad_btype[10] = 0x07;  // BFINAL=1, BTYPE=11 (reserved)
    gz_check(!inflate_gzip_bytes(bad_btype, out, err) && err.find("type 3") != std::string::npos,
             "gzip rejects reserved DEFLATE BTYPE=3", passed, failed);

    const std::string trunc = bytes_to_str(kGzDynamicUtf8, 40u);
    gz_check(!inflate_gzip_bytes(trunc, out, err),
             "gzip rejects truncated stream", passed, failed);

    gz_check(!inflate_gzip_bytes(bytes_to_str(kGzFixedRle, sizeof(kGzFixedRle)), out, err, 64u) &&
                 err.find("size cap") != std::string::npos,
             "gzip enforces decompression bomb cap", passed, failed);
}

}  // namespace native_arena
