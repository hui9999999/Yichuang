// Self-contained Haidass-Translate2.0-143M (Q8_0 GGUF) CPU inference engine.
// Supports AVX2+FMA+F16C, dynamic FP16 KV cache, exact GPT-2/Qwen2 ByteLevel BPE,
// and an OpenAI-compatible loopback HTTP server (/v1/models, /v1/chat/completions).
//
// SPDX-License-Identifier: Apache-2.0

#ifndef NOMINMAX
#define NOMINMAX
#endif
#ifndef WIN32_LEAN_AND_MEAN
#define WIN32_LEAN_AND_MEAN
#endif

#include <winsock2.h>
#include <ws2tcpip.h>
#include <windows.h>
#include <shellapi.h>

#include <immintrin.h>

#include <algorithm>
#include <atomic>
#include <cmath>
#include <condition_variable>
#include <cstdint>
#include <cstdio>
#include <cstdlib>
#include <cstring>
#include <functional>
#include <limits>
#include <mutex>
#include <sstream>
#include <stdexcept>
#include <string>
#include <thread>
#include <unordered_map>
#include <vector>

#pragma comment(lib, "ws2_32.lib")

namespace {

// ============================================================================
// Low-level FP16 / Q8_0 helpers
// ============================================================================

#pragma pack(push, 1)
struct BlockQ8_0 {
    uint16_t d;
    int8_t qs[32];
};
#pragma pack(pop)
static_assert(sizeof(BlockQ8_0) == 34, "BlockQ8_0 must be 34 bytes");

inline float f16_to_f32(uint16_t h) {
#if defined(__AVX2__) || defined(__F16C__)
    return _mm_cvtss_f32(_mm_cvtph_ps(_mm_cvtsi32_si128((int)h)));
#else
    uint32_t s = (uint32_t)(h & 0x8000u) << 16;
    uint32_t e = (h >> 10) & 0x1fu;
    uint32_t m = h & 0x03ffu;
    uint32_t f;
    if (e == 0) {
        if (m == 0) { f = s; }
        else {
            e = 1;
            while ((m & 0x0400u) == 0) { m <<= 1; e--; }
            m &= 0x03ffu;
            f = s | ((e + 112) << 23) | (m << 13);
        }
    } else if (e == 31) {
        f = s | 0x7f800000u | (m << 13);
    } else {
        f = s | ((e + 112) << 23) | (m << 13);
    }
    float out;
    std::memcpy(&out, &f, 4);
    return out;
#endif
}

inline uint16_t f32_to_f16(float x) {
#if defined(__AVX2__) || defined(__F16C__)
    return (uint16_t)_mm_extract_epi16(_mm_cvtps_ph(_mm_set_ss(x), _MM_FROUND_TO_NEAREST_INT), 0);
#else
    uint32_t f;
    std::memcpy(&f, &x, 4);
    uint32_t s = (f >> 16) & 0x8000u;
    int32_t e = (int32_t)((f >> 23) & 0xffu) - 112;
    uint32_t m = f & 0x007fffffu;
    if (e <= 0) return (uint16_t)s;
    if (e >= 31) return (uint16_t)(s | 0x7c00u);
    return (uint16_t)(s | ((uint32_t)e << 10) | (m >> 13));
#endif
}

inline float dot_q8_0_f32(const BlockQ8_0* row, const float* x, int n_blocks) {
    __m256 acc = _mm256_setzero_ps();
    for (int b = 0; b < n_blocks; ++b) {
        const float d = f16_to_f32(row[b].d);
        const int8_t* qs = row[b].qs;
        const float* xp = x + b * 32;

        __m256 bacc = _mm256_setzero_ps();
        for (int k = 0; k < 32; k += 8) {
            __m128i q8 = _mm_loadl_epi64(reinterpret_cast<const __m128i*>(qs + k));
            __m256i q32 = _mm256_cvtepi8_epi32(q8);
            __m256 qf = _mm256_cvtepi32_ps(q32);
            __m256 xf = _mm256_loadu_ps(xp + k);
            bacc = _mm256_fmadd_ps(qf, xf, bacc);
        }
        acc = _mm256_fmadd_ps(_mm256_set1_ps(d), bacc, acc);
    }
    __m128 lo = _mm256_castps256_ps128(acc);
    __m128 hi = _mm256_extractf128_ps(acc, 1);
    __m128 s = _mm_add_ps(lo, hi);
    s = _mm_add_ps(s, _mm_movehl_ps(s, s));
    s = _mm_add_ss(s, _mm_shuffle_ps(s, s, 1));
    return _mm_cvtss_f32(s);
}

inline float dot_f32_f32(const float* a, const float* b, int n) {
    __m256 acc = _mm256_setzero_ps();
    int i = 0;
    for (; i + 8 <= n; i += 8) {
        acc = _mm256_fmadd_ps(_mm256_loadu_ps(a + i), _mm256_loadu_ps(b + i), acc);
    }
    __m128 lo = _mm256_castps256_ps128(acc);
    __m128 hi = _mm256_extractf128_ps(acc, 1);
    __m128 s = _mm_add_ps(lo, hi);
    s = _mm_add_ps(s, _mm_movehl_ps(s, s));
    s = _mm_add_ss(s, _mm_shuffle_ps(s, s, 1));
    float total = _mm_cvtss_f32(s);
    for (; i < n; ++i) total += a[i] * b[i];
    return total;
}

inline void dequant_q8_0(const BlockQ8_0* row, float* out, int n_blocks) {
    for (int b = 0; b < n_blocks; ++b) {
        const float d = f16_to_f32(row[b].d);
        const int8_t* qs = row[b].qs;
        float* op = out + b * 32;
        for (int k = 0; k < 32; ++k) op[k] = (float)qs[k] * d;
    }
}

inline void rmsnorm(const float* x, const float* w, float* out, int n, float eps) {
    float ss = dot_f32_f32(x, x, n);
    float scale = 1.0f / std::sqrt(ss / (float)n + eps);
    for (int i = 0; i < n; ++i) out[i] = x[i] * scale * w[i];
}

inline float silu(float x) {
    return x / (1.0f + std::exp(-x));
}

inline float sigmoid(float x) {
    return 1.0f / (1.0f + std::exp(-x));
}

// ============================================================================
// Lightweight persistent thread pool
// ============================================================================

class ThreadPool {
public:
    explicit ThreadPool(int n_threads) : stop_(false), pending_(0), generation_(0) {
        int extra = std::max(0, n_threads - 1);
        workers_.reserve(extra);
        for (int i = 0; i < extra; ++i) {
            workers_.emplace_back([this, i]() { worker_loop(i + 1); });
        }
        total_ = extra + 1;
    }

    ~ThreadPool() {
        {
            std::lock_guard<std::mutex> lk(mu_);
            stop_ = true;
            generation_++;
        }
        cv_work_.notify_all();
        for (auto& t : workers_) if (t.joinable()) t.join();
    }

    int size() const { return total_; }

    // fn(chunk_idx, begin, end)
    void parallel_for(int count, const std::function<void(int, int, int)>& fn) {
        if (total_ <= 1 || count < 128) {
            fn(0, 0, count);
            return;
        }
        {
            std::lock_guard<std::mutex> lk(mu_);
            count_ = count;
            fn_ = &fn;
            pending_ = total_ - 1;
            generation_++;
        }
        cv_work_.notify_all();
        run_slice(0);
        std::unique_lock<std::mutex> lk(mu_);
        cv_done_.wait(lk, [this]() { return pending_ == 0; });
        fn_ = nullptr;
    }

private:
    void run_slice(int tid) {
        int begin = (int)((int64_t)count_ * tid / total_);
        int end = (int)((int64_t)count_ * (tid + 1) / total_);
        if (begin < end) (*fn_)(tid, begin, end);
    }

    void worker_loop(int tid) {
        uint64_t seen = 0;
        for (;;) {
            {
                std::unique_lock<std::mutex> lk(mu_);
                cv_work_.wait(lk, [this, seen]() { return stop_ || generation_ != seen; });
                if (stop_) return;
                seen = generation_;
            }
            run_slice(tid);
            {
                std::lock_guard<std::mutex> lk(mu_);
                if (--pending_ == 0) cv_done_.notify_one();
            }
        }
    }

    int total_ = 1;
    int count_ = 0;
    const std::function<void(int, int, int)>* fn_ = nullptr;
    std::vector<std::thread> workers_;
    std::mutex mu_;
    std::condition_variable cv_work_;
    std::condition_variable cv_done_;
    bool stop_;
    int pending_;
    uint64_t generation_;
};

// ============================================================================
// UTF-8 & Windows path helpers
// ============================================================================

std::wstring utf8_to_wide(const std::string& s) {
    if (s.empty()) return std::wstring();
    int n = MultiByteToWideChar(CP_UTF8, 0, s.data(), (int)s.size(), nullptr, 0);
    if (n <= 0) return std::wstring();
    std::wstring out(n, L'\0');
    MultiByteToWideChar(CP_UTF8, 0, s.data(), (int)s.size(), out.data(), n);
    return out;
}

void append_utf8(std::string& out, uint32_t cp) {
    if (cp <= 0x7Fu) {
        out.push_back((char)cp);
    } else if (cp <= 0x7FFu) {
        out.push_back((char)(0xC0u | (cp >> 6)));
        out.push_back((char)(0x80u | (cp & 0x3Fu)));
    } else if (cp <= 0xFFFFu) {
        out.push_back((char)(0xE0u | (cp >> 12)));
        out.push_back((char)(0x80u | ((cp >> 6) & 0x3Fu)));
        out.push_back((char)(0x80u | (cp & 0x3Fu)));
    } else if (cp <= 0x10FFFFu) {
        out.push_back((char)(0xF0u | (cp >> 18)));
        out.push_back((char)(0x80u | ((cp >> 12) & 0x3Fu)));
        out.push_back((char)(0x80u | ((cp >> 6) & 0x3Fu)));
        out.push_back((char)(0x80u | (cp & 0x3Fu)));
    }
}

uint32_t next_utf8(const std::string& s, size_t& pos) {
    unsigned char c0 = (unsigned char)s[pos++];
    if (c0 < 0x80u) return c0;
    if ((c0 & 0xE0u) == 0xC0u && pos < s.size()) {
        unsigned char c1 = (unsigned char)s[pos++];
        return ((uint32_t)(c0 & 0x1Fu) << 6) | (c1 & 0x3Fu);
    }
    if ((c0 & 0xF0u) == 0xE0u && pos + 1 < s.size()) {
        unsigned char c1 = (unsigned char)s[pos++];
        unsigned char c2 = (unsigned char)s[pos++];
        return ((uint32_t)(c0 & 0x0Fu) << 12) | ((uint32_t)(c1 & 0x3Fu) << 6) | (c2 & 0x3Fu);
    }
    if ((c0 & 0xF8u) == 0xF0u && pos + 2 < s.size()) {
        unsigned char c1 = (unsigned char)s[pos++];
        unsigned char c2 = (unsigned char)s[pos++];
        unsigned char c3 = (unsigned char)s[pos++];
        return ((uint32_t)(c0 & 0x07u) << 18) | ((uint32_t)(c1 & 0x3Fu) << 12) | ((uint32_t)(c2 & 0x3Fu) << 6) | (c3 & 0x3Fu);
    }
    return 0xFFFDu;
}

// Drain valid complete UTF-8 prefixes while retaining trailing partial sequences.
std::string pop_valid_utf8(std::string& buf) {
    size_t i = 0;
    size_t n = buf.size();
    while (i < n) {
        unsigned char c = (unsigned char)buf[i];
        size_t need = 1;
        if (c < 0x80u) need = 1;
        else if ((c & 0xE0u) == 0xC0u) need = 2;
        else if ((c & 0xF0u) == 0xE0u) need = 3;
        else if ((c & 0xF8u) == 0xF0u) need = 4;
        else { i++; continue; }
        if (i + need > n) break;
        i += need;
    }
    if (i == 0) return std::string();
    std::string ready = buf.substr(0, i);
    buf.erase(0, i);
    return ready;
}

// ============================================================================
// Unicode character classes for Qwen2 pre-tokenization
// ============================================================================

inline bool is_space(uint32_t cp) {
    if (cp == ' ' || cp == '\t' || cp == '\r' || cp == '\n' || cp == '\v' || cp == '\f') return true;
    return cp == 0xA0u || cp == 0x1680u || (cp >= 0x2000u && cp <= 0x200Au) ||
           cp == 0x2028u || cp == 0x2029u || cp == 0x202Fu || cp == 0x205Fu || cp == 0x3000u;
}

inline bool is_newline(uint32_t cp) {
    return cp == '\r' || cp == '\n';
}

inline bool is_number(uint32_t cp) {
    if (cp >= '0' && cp <= '9') return true;
    if (cp == 0xB2u || cp == 0xB3u || cp == 0xB9u || (cp >= 0xBCu && cp <= 0xBEu)) return true;
    if (cp >= 0xFF10u && cp <= 0xFF19u) return true;
    if (cp >= 0x2160u && cp <= 0x2188u) return true;
    return false;
}

inline bool is_letter(uint32_t cp) {
    if ((cp >= 'A' && cp <= 'Z') || (cp >= 'a' && cp <= 'z')) return true;
    if (cp < 0x80u) return false;
    // Latin-1 & Latin Extended
    if ((cp >= 0xC0u && cp <= 0xD6u) || (cp >= 0xD8u && cp <= 0xF6u) || (cp >= 0xF8u && cp <= 0x2FFu)) return true;
    // Greek, Cyrillic, Armenian, Hebrew, Arabic, Devanagari, Thai
    if ((cp >= 0x370u && cp <= 0x1DFFu)) return !is_space(cp) && !is_number(cp);
    // Latin Extended Additional, Greek Extended
    if (cp >= 0x1E00u && cp <= 0x1FFFu) return true;
    // CJK, Kana, Hangul, Bopomofo, Yi
    if (cp >= 0x3040u && cp <= 0x30FFu) return cp != 0x309Bu && cp != 0x309Cu && cp != 0x30FBu;
    if (cp >= 0x3100u && cp <= 0x31BFu) return true;
    if (cp >= 0x3400u && cp <= 0x4DBFu) return true;
    if (cp >= 0x4E00u && cp <= 0x9FFFu) return true;
    if (cp >= 0xAC00u && cp <= 0xD7AFu) return true;
    if (cp >= 0xF900u && cp <= 0xFAFFu) return true;
    if ((cp >= 0xFF21u && cp <= 0xFF3Au) || (cp >= 0xFF41u && cp <= 0xFF5Au)) return true;
    if (cp >= 0xFF66u && cp <= 0xFF9Fu) return true;
    if (cp >= 0x20000u && cp <= 0x323AFu) return true;
    return false;
}

inline uint32_t ascii_lower(uint32_t cp) {
    return (cp >= 'A' && cp <= 'Z') ? (cp + 32) : cp;
}

// ============================================================================
// ByteLevel BPE Tokenizer
// ============================================================================

class Tokenizer {
public:
    int32_t eos_id = 0;
    int32_t eot_id = 36801;
    int32_t im_start_id = 36800;
    int32_t im_end_id = 36801;
    int32_t vocab_size = 0;

    void init(const std::vector<std::string>& tokens,
              const std::vector<int32_t>& token_types,
              const std::vector<std::string>& merges,
              int32_t eos, int32_t eot) {
        eos_id = eos;
        eot_id = eot;
        vocab_size = (int32_t)tokens.size();

        // Build GPT-2 bytes_to_unicode mapping
        bool assigned[256] = {};
        int32_t b2u[256] = {};
        for (int b = 33; b <= 126; ++b) { b2u[b] = b; assigned[b] = true; }
        for (int b = 161; b <= 172; ++b) { b2u[b] = b; assigned[b] = true; }
        for (int b = 174; b <= 255; ++b) { b2u[b] = b; assigned[b] = true; }
        int32_t next_cp = 256;
        for (int b = 0; b < 256; ++b) {
            if (!assigned[b]) b2u[b] = next_cp++;
        }
        std::unordered_map<uint32_t, uint8_t> u2b;
        for (int b = 0; b < 256; ++b) {
            byte_utf8_[b].clear();
            append_utf8(byte_utf8_[b], (uint32_t)b2u[b]);
            u2b[(uint32_t)b2u[b]] = (uint8_t)b;
        }

        token_to_id_.reserve(tokens.size() * 2);
        id_to_bytes_.resize(tokens.size());
        for (int32_t id = 0; id < (int32_t)tokens.size(); ++id) {
            const std::string& tok = tokens[id];
            token_to_id_[tok] = id;
            bool is_special = (id < (int32_t)token_types.size() && token_types[id] == 3);
            if (is_special) {
                specials_.push_back({tok, id});
                if (tok == "<|im_start|>") im_start_id = id;
                if (tok == "<|im_end|>") im_end_id = id;
                // Keep empty decoded bytes for control/special tokens
                id_to_bytes_[id] = "";
            } else {
                std::string raw;
                raw.reserve(tok.size());
                size_t p = 0;
                while (p < tok.size()) {
                    uint32_t cp = next_utf8(tok, p);
                    auto it = u2b.find(cp);
                    if (it != u2b.end()) raw.push_back((char)it->second);
                    else append_utf8(raw, cp);
                }
                id_to_bytes_[id] = std::move(raw);
            }
        }
        // Match longest special tokens first
        std::sort(specials_.begin(), specials_.end(),
                  [](const auto& a, const auto& b) { return a.first.size() > b.first.size(); });

        merge_ranks_.reserve(merges.size() * 2);
        for (uint32_t rank = 0; rank < (uint32_t)merges.size(); ++rank) {
            const std::string& m = merges[rank];
            size_t sp = m.find(' ');
            if (sp == std::string::npos) continue;
            auto ita = token_to_id_.find(m.substr(0, sp));
            auto itb = token_to_id_.find(m.substr(sp + 1));
            if (ita == token_to_id_.end() || itb == token_to_id_.end()) continue;
            uint64_t key = ((uint64_t)(uint32_t)ita->second << 32) | (uint32_t)itb->second;
            merge_ranks_[key] = rank;
        }
    }

    std::vector<int32_t> encode(const std::string& text) const {
        std::vector<int32_t> out;
        size_t pos = 0;
        while (pos < text.size()) {
            size_t best_pos = std::string::npos;
            size_t best_len = 0;
            int32_t best_id = -1;
            for (const auto& sp : specials_) {
                if (sp.first.empty()) continue;
                size_t found = text.find(sp.first, pos);
                if (found != std::string::npos &&
                    (found < best_pos || (found == best_pos && sp.first.size() > best_len))) {
                    best_pos = found;
                    best_len = sp.first.size();
                    best_id = sp.second;
                }
            }
            if (best_pos == std::string::npos) {
                encode_plain(text.substr(pos), out);
                break;
            }
            if (best_pos > pos) encode_plain(text.substr(pos, best_pos - pos), out);
            out.push_back(best_id);
            pos = best_pos + best_len;
        }
        return out;
    }

    std::vector<int32_t> encode_chat(const std::string& user_content) const {
        std::vector<int32_t> ids;
        ids.push_back(im_start_id);
        encode_plain("user\n" + user_content, ids);
        ids.push_back(im_end_id);
        encode_plain("\n", ids);
        ids.push_back(im_start_id);
        encode_plain("assistant\n", ids);
        return ids;
    }

    const std::string& token_bytes(int32_t id) const {
        static const std::string empty;
        if (id < 0 || id >= (int32_t)id_to_bytes_.size()) return empty;
        return id_to_bytes_[id];
    }

private:
    // Exact Qwen2 regex split:
    // (?i:'s|'t|'re|'ve|'m|'ll|'d)|[^\r\n\p{L}\p{N}]?\p{L}+|\p{N}| ?[^\s\p{L}\p{N}]+[\r\n]*|\s*[\r\n]+|\s+(?!\S)|\s+
    void encode_plain(const std::string& text, std::vector<int32_t>& out) const {
        if (text.empty()) return;
        std::vector<uint32_t> cps;
        std::vector<size_t> offs;
        cps.reserve(text.size());
        offs.reserve(text.size() + 1);
        size_t p = 0;
        while (p < text.size()) {
            offs.push_back(p);
            cps.push_back(next_utf8(text, p));
        }
        offs.push_back(text.size());
        const size_t n = cps.size();
        size_t i = 0;
        while (i < n) {
            size_t start = i;
            size_t end = i;

            // 1. Contractions (?i:'s|'t|'re|'ve|'m|'ll|'d)
            if (cps[i] == '\'' && i + 1 < n) {
                uint32_t c1 = ascii_lower(cps[i + 1]);
                if (c1 == 's' || c1 == 't' || c1 == 'm' || c1 == 'd') {
                    end = i + 2;
                } else if (i + 2 < n) {
                    uint32_t c2 = ascii_lower(cps[i + 2]);
                    if ((c1 == 'r' && c2 == 'e') || (c1 == 'v' && c2 == 'e') || (c1 == 'l' && c2 == 'l')) {
                        end = i + 3;
                    }
                }
            }

            // 2. [^\r\n\p{L}\p{N}]?\p{L}+
            if (end == start) {
                if (is_letter(cps[i])) {
                    size_t j = i + 1;
                    while (j < n && is_letter(cps[j])) ++j;
                    end = j;
                } else if (!is_newline(cps[i]) && !is_number(cps[i]) && i + 1 < n && is_letter(cps[i + 1])) {
                    size_t j = i + 2;
                    while (j < n && is_letter(cps[j])) ++j;
                    end = j;
                }
            }

            // 3. \p{N}
            if (end == start && is_number(cps[i])) {
                end = i + 1;
            }

            // 4.  ?[^\s\p{L}\p{N}]+[\r\n]*
            if (end == start) {
                size_t j = i;
                if (cps[j] == ' ' && j + 1 < n && !is_space(cps[j + 1]) && !is_letter(cps[j + 1]) && !is_number(cps[j + 1])) {
                    ++j;
                }
                if (j < n && !is_space(cps[j]) && !is_letter(cps[j]) && !is_number(cps[j])) {
                    while (j < n && !is_space(cps[j]) && !is_letter(cps[j]) && !is_number(cps[j])) ++j;
                    while (j < n && is_newline(cps[j])) ++j;
                    end = j;
                }
            }

            // 5. \s*[\r\n]+ | \s+(?!\S) | \s+
            if (end == start && is_space(cps[i])) {
                size_t j = i;
                size_t last_nl = std::string::npos;
                while (j < n && is_space(cps[j])) {
                    if (is_newline(cps[j])) last_nl = j;
                    ++j;
                }
                if (last_nl != std::string::npos) {
                    end = last_nl + 1;
                } else if (j < n && j - i > 1) {
                    end = j - 1;
                } else {
                    end = j;
                }
            }

            if (end == start) end = i + 1;
            bpe_piece(text.data() + offs[start], offs[end] - offs[start], out);
            i = end;
        }
    }

    void bpe_piece(const char* data, size_t len, std::vector<int32_t>& out) const {
        if (len == 0) return;
        std::string mapped;
        mapped.reserve(len * 2);
        for (size_t i = 0; i < len; ++i) {
            mapped.append(byte_utf8_[(unsigned char)data[i]]);
        }
        auto direct = token_to_id_.find(mapped);
        if (direct != token_to_id_.end()) {
            out.push_back(direct->second);
            return;
        }
        std::vector<int32_t> ids;
        ids.reserve(len);
        for (size_t i = 0; i < len; ++i) {
            const std::string& s = byte_utf8_[(unsigned char)data[i]];
            auto it = token_to_id_.find(s);
            if (it != token_to_id_.end()) ids.push_back(it->second);
        }
        while (ids.size() >= 2) {
            uint32_t best_rank = std::numeric_limits<uint32_t>::max();
            size_t best_idx = 0;
            int32_t best_merged = -1;
            for (size_t i = 0; i + 1 < ids.size(); ++i) {
                uint64_t key = ((uint64_t)(uint32_t)ids[i] << 32) | (uint32_t)ids[i + 1];
                auto it = merge_ranks_.find(key);
                if (it != merge_ranks_.end() && it->second < best_rank) {
                    std::string pair = tokens_raw_lookup(ids[i]) + tokens_raw_lookup(ids[i + 1]);
                    auto mit = token_to_id_.find(pair);
                    if (mit != token_to_id_.end()) {
                        best_rank = it->second;
                        best_idx = i;
                        best_merged = mit->second;
                    }
                }
            }
            if (best_merged < 0) break;
            ids[best_idx] = best_merged;
            ids.erase(ids.begin() + (ptrdiff_t)best_idx + 1);
        }
        for (int32_t id : ids) out.push_back(id);
    }

    // Encode raw bytes back to GPT-2 unicode string for merge pair lookup.
    std::string tokens_raw_lookup(int32_t id) const {
        const std::string& raw = id_to_bytes_[id];
        std::string out;
        out.reserve(raw.size() * 2);
        for (unsigned char b : raw) out.append(byte_utf8_[b]);
        return out;
    }

    std::string byte_utf8_[256];
    std::unordered_map<std::string, int32_t> token_to_id_;
    std::unordered_map<uint64_t, uint32_t> merge_ranks_;
    std::vector<std::string> id_to_bytes_;
    std::vector<std::pair<std::string, int32_t>> specials_;
};

// ============================================================================
// GGUF v3 mmap loader & Haidass 2.0 model weights
// ============================================================================

struct LayerWeights {
    const float* attn_norm = nullptr;
    const BlockQ8_0* attn_qkv = nullptr;
    const float* ssm_conv1d = nullptr;
    const float* attn_q_norm = nullptr;
    const float* attn_k_norm = nullptr;
    const float* attn_vres_lambda = nullptr; // null for layer 0
    const float* attn_gate = nullptr;
    const BlockQ8_0* attn_output = nullptr;
    const float* ffn_norm = nullptr;
    const BlockQ8_0* ffn_gate = nullptr;
    const BlockQ8_0* ffn_up = nullptr;
    const BlockQ8_0* ffn_down = nullptr;
};

struct TensorInfo {
    std::vector<uint64_t> dims;
    uint32_t type = 0;
    uint64_t offset = 0;
};

class HaidassModel {
public:
    int n_ctx = 2048;
    int n_embd = 512;
    int n_layer = 31;
    int n_ff = 1664;
    int n_head = 8;
    int n_kv = 8;
    int head_dim = 64;
    int rope_dim = 32;
    int ngram_insert = 2;
    int ngram_oov = 0;
    int ngram_rank = 64;
    int ngram_rows = 234376;
    int vocab_size = 36864;
    float rms_eps = 1e-5f;
    float rope_theta = 10000.0f;

    std::vector<uint64_t> bigram_keys;
    std::vector<int32_t> bigram_rows;
    std::vector<uint64_t> trigram_keys;
    std::vector<int32_t> trigram_rows;

    const BlockQ8_0* token_embd = nullptr;
    const BlockQ8_0* ngram_table = nullptr;
    const float* ngram_proj = nullptr;
    const float* output_norm = nullptr;
    std::vector<LayerWeights> layers;

    Tokenizer tokenizer;
    std::vector<float> rope_cos;
    std::vector<float> rope_sin;

    ~HaidassModel() { close(); }

    void close() {
        if (view_) { UnmapViewOfFile(view_); view_ = nullptr; }
        if (map_) { CloseHandle(map_); map_ = nullptr; }
        if (file_ != INVALID_HANDLE_VALUE) { CloseHandle(file_); file_ = INVALID_HANDLE_VALUE; }
    }

    void load(const std::wstring& path) {
        close();
        file_ = CreateFileW(path.c_str(), GENERIC_READ, FILE_SHARE_READ, nullptr,
                            OPEN_EXISTING, FILE_ATTRIBUTE_NORMAL, nullptr);
        if (file_ == INVALID_HANDLE_VALUE) throw std::runtime_error("Cannot open model file.");

        LARGE_INTEGER fsize;
        if (!GetFileSizeEx(file_, &fsize) || fsize.QuadPart < 64) throw std::runtime_error("Invalid model file size.");
        file_size_ = (uint64_t)fsize.QuadPart;

        map_ = CreateFileMappingW(file_, nullptr, PAGE_READONLY, 0, 0, nullptr);
        if (!map_) throw std::runtime_error("CreateFileMapping failed.");
        view_ = (const uint8_t*)MapViewOfFile(map_, FILE_MAP_READ, 0, 0, 0);
        if (!view_) throw std::runtime_error("MapViewOfFile failed.");

        uint64_t cur = 0;
        auto read_bytes = [&](void* dst, uint64_t len) {
            if (cur + len > file_size_) throw std::runtime_error("Unexpected EOF in GGUF.");
            std::memcpy(dst, view_ + cur, (size_t)len);
            cur += len;
        };
        auto read_u32 = [&]() { uint32_t v; read_bytes(&v, 4); return v; };
        auto read_i32 = [&]() { int32_t v; read_bytes(&v, 4); return v; };
        auto read_u64 = [&]() { uint64_t v; read_bytes(&v, 8); return v; };
        auto read_f32 = [&]() { float v; read_bytes(&v, 4); return v; };
        auto read_str = [&]() {
            uint64_t n = read_u64();
            if (cur + n > file_size_) throw std::runtime_error("Bad string in GGUF.");
            std::string s(reinterpret_cast<const char*>(view_ + cur), (size_t)n);
            cur += n;
            return s;
        };
        auto skip_val = [&](uint32_t t, auto&& self) -> void {
            if (t == 0 || t == 1 || t == 7) { cur += 1; }
            else if (t == 2 || t == 3) { cur += 2; }
            else if (t == 4 || t == 5 || t == 6) { cur += 4; }
            else if (t == 10 || t == 11 || t == 12) { cur += 8; }
            else if (t == 8) { uint64_t n = read_u64(); cur += n; }
            else if (t == 9) {
                uint32_t et = read_u32();
                uint64_t len = read_u64();
                if (et == 0 || et == 1 || et == 7) cur += len;
                else if (et == 2 || et == 3) cur += len * 2;
                else if (et == 4 || et == 5 || et == 6) cur += len * 4;
                else if (et == 10 || et == 11 || et == 12) cur += len * 8;
                else for (uint64_t i = 0; i < len; ++i) self(et, self);
            } else {
                throw std::runtime_error("Unknown GGUF metadata type.");
            }
            if (cur > file_size_) throw std::runtime_error("Metadata past EOF.");
        };

        char magic[4];
        read_bytes(magic, 4);
        if (std::memcmp(magic, "GGUF", 4) != 0) throw std::runtime_error("Not a GGUF file.");
        uint32_t version = read_u32();
        if (version != 3) throw std::runtime_error("Unsupported GGUF version.");
        uint64_t n_tensors = read_u64();
        uint64_t n_kv_meta = read_u64();

        uint64_t alignment = 32;
        std::string arch;
        std::vector<std::string> tokens;
        std::vector<int32_t> token_types;
        std::vector<std::string> merges;
        int32_t eos_id = 0, eot_id = 36801;

        for (uint64_t i = 0; i < n_kv_meta; ++i) {
            std::string k = read_str();
            uint32_t t = read_u32();
            if (k == "general.architecture" && t == 8) arch = read_str();
            else if (k == "general.alignment" && t == 4) alignment = read_u32();
            else if (k == "haidass.context_length" && t == 4) n_ctx = (int)read_u32();
            else if (k == "haidass.embedding_length" && t == 4) n_embd = (int)read_u32();
            else if (k == "haidass.block_count" && t == 4) n_layer = (int)read_u32();
            else if (k == "haidass.feed_forward_length" && t == 4) n_ff = (int)read_u32();
            else if (k == "haidass.attention.head_count" && t == 4) n_head = (int)read_u32();
            else if (k == "haidass.attention.head_count_kv" && t == 4) n_kv = (int)read_u32();
            else if (k == "haidass.attention.key_length" && t == 4) head_dim = (int)read_u32();
            else if (k == "haidass.attention.layer_norm_rms_epsilon" && t == 6) rms_eps = read_f32();
            else if (k == "haidass.rope.dimension_count" && t == 4) rope_dim = (int)read_u32();
            else if (k == "haidass.rope.freq_base" && t == 6) rope_theta = read_f32();
            else if (k == "haidass.ngram.insert_after" && t == 4) ngram_insert = (int)read_u32();
            else if (k == "haidass.ngram.oov_row" && t == 4) ngram_oov = (int)read_u32();
            else if (k == "tokenizer.ggml.eos_token_id" && t == 4) eos_id = (int32_t)read_u32();
            else if (k == "tokenizer.ggml.eot_token_id" && t == 4) eot_id = (int32_t)read_u32();
            else if (k == "haidass.ngram.bigram_keys" && t == 9) {
                uint32_t et = read_u32(); uint64_t len = read_u64();
                if (et != 10) throw std::runtime_error("Invalid bigram_keys type.");
                bigram_keys.resize((size_t)len);
                read_bytes(bigram_keys.data(), len * 8);
            } else if (k == "haidass.ngram.bigram_rows" && t == 9) {
                uint32_t et = read_u32(); uint64_t len = read_u64();
                if (et != 5) throw std::runtime_error("Invalid bigram_rows type.");
                bigram_rows.resize((size_t)len);
                read_bytes(bigram_rows.data(), len * 4);
            } else if (k == "haidass.ngram.trigram_keys" && t == 9) {
                uint32_t et = read_u32(); uint64_t len = read_u64();
                if (et != 10) throw std::runtime_error("Invalid trigram_keys type.");
                trigram_keys.resize((size_t)len);
                read_bytes(trigram_keys.data(), len * 8);
            } else if (k == "haidass.ngram.trigram_rows" && t == 9) {
                uint32_t et = read_u32(); uint64_t len = read_u64();
                if (et != 5) throw std::runtime_error("Invalid trigram_rows type.");
                trigram_rows.resize((size_t)len);
                read_bytes(trigram_rows.data(), len * 4);
            } else if (k == "tokenizer.ggml.tokens" && t == 9) {
                uint32_t et = read_u32(); uint64_t len = read_u64();
                if (et != 8) throw std::runtime_error("Invalid tokens type.");
                tokens.reserve((size_t)len);
                for (uint64_t j = 0; j < len; ++j) tokens.push_back(read_str());
            } else if (k == "tokenizer.ggml.token_type" && t == 9) {
                uint32_t et = read_u32(); uint64_t len = read_u64();
                if (et != 5) throw std::runtime_error("Invalid token_type type.");
                token_types.resize((size_t)len);
                read_bytes(token_types.data(), len * 4);
            } else if (k == "tokenizer.ggml.merges" && t == 9) {
                uint32_t et = read_u32(); uint64_t len = read_u64();
                if (et != 8) throw std::runtime_error("Invalid merges type.");
                merges.reserve((size_t)len);
                for (uint64_t j = 0; j < len; ++j) merges.push_back(read_str());
            } else {
                skip_val(t, skip_val);
            }
        }

        if (arch != "haidass") throw std::runtime_error("Unsupported architecture: " + arch);
        if (n_embd != 512 || head_dim != 64 || n_head != n_kv || (n_embd % 32) != 0 || (n_ff % 32) != 0) {
            throw std::runtime_error("Unsupported Haidass model dimensions.");
        }
        if (tokens.empty() || bigram_keys.size() != bigram_rows.size() || trigram_keys.size() != trigram_rows.size()) {
            throw std::runtime_error("Incomplete Haidass metadata.");
        }
        vocab_size = (int)tokens.size();

        std::unordered_map<std::string, TensorInfo> tensors;
        tensors.reserve((size_t)n_tensors * 2);
        for (uint64_t i = 0; i < n_tensors; ++i) {
            std::string name = read_str();
            uint32_t nd = read_u32();
            TensorInfo info;
            info.dims.resize(nd);
            for (uint32_t d = 0; d < nd; ++d) info.dims[d] = read_u64();
            info.type = read_u32();
            info.offset = read_u64();
            tensors[name] = std::move(info);
        }

        uint64_t data_base = ((cur + alignment - 1) / alignment) * alignment;
        if (data_base >= file_size_) throw std::runtime_error("Invalid GGUF data offset.");

        auto tensor_bytes = [](const TensorInfo& ti) -> uint64_t {
            uint64_t elems = 1;
            for (uint64_t d : ti.dims) elems *= d;
            if (ti.type == 0) return elems * 4;
            if (ti.type == 8) return (elems / 32) * 34;
            throw std::runtime_error("Unsupported tensor type in GGUF.");
        };

        auto get_f32 = [&](const std::string& name) -> const float* {
            auto it = tensors.find(name);
            if (it == tensors.end() || it->second.type != 0) throw std::runtime_error("Missing F32 tensor: " + name);
            uint64_t off = data_base + it->second.offset;
            if (off + tensor_bytes(it->second) > file_size_) throw std::runtime_error("Tensor OOB: " + name);
            return reinterpret_cast<const float*>(view_ + off);
        };
        auto get_q8 = [&](const std::string& name) -> const BlockQ8_0* {
            auto it = tensors.find(name);
            if (it == tensors.end() || it->second.type != 8) throw std::runtime_error("Missing Q8_0 tensor: " + name);
            uint64_t off = data_base + it->second.offset;
            if (off + tensor_bytes(it->second) > file_size_) throw std::runtime_error("Tensor OOB: " + name);
            return reinterpret_cast<const BlockQ8_0*>(view_ + off);
        };

        token_embd = get_q8("token_embd.weight");
        ngram_table = get_q8("per_layer_token_embd.weight");
        ngram_proj = get_f32("blk." + std::to_string(ngram_insert) + ".proj.weight");
        output_norm = get_f32("output_norm.weight");

        auto ng_it = tensors.find("per_layer_token_embd.weight");
        ngram_rank = (int)ng_it->second.dims[0];
        ngram_rows = (int)ng_it->second.dims[1];

        layers.resize(n_layer);
        for (int l = 0; l < n_layer; ++l) {
            std::string p = "blk." + std::to_string(l) + ".";
            LayerWeights& w = layers[l];
            w.attn_norm = get_f32(p + "attn_norm.weight");
            w.attn_qkv = get_q8(p + "attn_qkv.weight");
            w.ssm_conv1d = get_f32(p + "ssm_conv1d.weight");
            w.attn_q_norm = get_f32(p + "attn_q_norm.weight");
            w.attn_k_norm = get_f32(p + "attn_k_norm.weight");
            if (l > 0) w.attn_vres_lambda = get_f32(p + "attn_vres_lambda.weight");
            w.attn_gate = get_f32(p + "attn_gate.weight");
            w.attn_output = get_q8(p + "attn_output.weight");
            w.ffn_norm = get_f32(p + "ffn_norm.weight");
            w.ffn_gate = get_q8(p + "ffn_gate.weight");
            w.ffn_up = get_q8(p + "ffn_up.weight");
            w.ffn_down = get_q8(p + "ffn_down.weight");
        }

        // Precompute partial RoPE cos/sin table
        int half_rope = rope_dim / 2;
        rope_cos.resize((size_t)n_ctx * half_rope);
        rope_sin.resize((size_t)n_ctx * half_rope);
        for (int pos = 0; pos < n_ctx; ++pos) {
            for (int i = 0; i < half_rope; ++i) {
                float freq = 1.0f / std::pow(rope_theta, (float)(2 * i) / (float)rope_dim);
                float ang = (float)pos * freq;
                rope_cos[(size_t)pos * half_rope + i] = std::cos(ang);
                rope_sin[(size_t)pos * half_rope + i] = std::sin(ang);
            }
        }

        tokenizer.init(tokens, token_types, merges, eos_id, eot_id);
    }

    int32_t lookup_ngram(const std::vector<uint64_t>& keys, const std::vector<int32_t>& rows, uint64_t q) const {
        auto it = std::lower_bound(keys.begin(), keys.end(), q);
        if (it != keys.end() && *it == q) {
            return rows[(size_t)(it - keys.begin())];
        }
        return ngram_oov;
    }

private:
    HANDLE file_ = INVALID_HANDLE_VALUE;
    HANDLE map_ = nullptr;
    const uint8_t* view_ = nullptr;
    uint64_t file_size_ = 0;
};

// ============================================================================
// Runtime state & greedy generator (dynamic FP16 KV cache)
// ============================================================================

struct Runner {
    const HaidassModel& m;
    ThreadPool& pool;
    int kv_cap = 0;
    std::vector<uint16_t> k_cache; // [layer][pos][n_embd]
    std::vector<uint16_t> v_cache; // [layer][pos][n_embd]
    std::vector<float> canon1;     // [layer][3*n_embd]
    std::vector<float> canon2;     // [layer][3*n_embd]
    std::vector<float> h, x_norm, qkv, raw_qkv, v_first, attn_out, gate, up, ng_vec;
    std::vector<float> logits_buf;
    std::vector<int32_t> argmax_id;
    std::vector<float> argmax_val;

    Runner(const HaidassModel& model, ThreadPool& tp) : m(model), pool(tp) {
        int c = m.n_embd * 3;
        canon1.assign((size_t)m.n_layer * c, 0.0f);
        canon2.assign((size_t)m.n_layer * c, 0.0f);
        h.resize(m.n_embd);
        x_norm.resize(m.n_embd);
        qkv.resize(c);
        raw_qkv.resize(c);
        v_first.resize(m.n_embd);
        attn_out.resize(m.n_embd);
        gate.resize(m.n_ff);
        up.resize(m.n_ff);
        ng_vec.resize(m.ngram_rank);
        argmax_id.resize(pool.size());
        argmax_val.resize(pool.size());
        ensure_kv(256);
    }

    void reset() {
        std::fill(canon1.begin(), canon1.end(), 0.0f);
        std::fill(canon2.begin(), canon2.end(), 0.0f);
    }

    void ensure_kv(int need) {
        if (need <= kv_cap) return;
        int next = kv_cap == 0 ? 256 : kv_cap;
        while (next < need) next *= 2;
        if (next > m.n_ctx) next = m.n_ctx;
        std::vector<uint16_t> new_k((size_t)m.n_layer * next * m.n_embd);
        std::vector<uint16_t> new_v((size_t)m.n_layer * next * m.n_embd);
        if (kv_cap > 0) {
            size_t copy_elems = (size_t)kv_cap * m.n_embd;
            for (int l = 0; l < m.n_layer; ++l) {
                std::memcpy(new_k.data() + (size_t)l * next * m.n_embd,
                            k_cache.data() + (size_t)l * kv_cap * m.n_embd,
                            copy_elems * sizeof(uint16_t));
                std::memcpy(new_v.data() + (size_t)l * next * m.n_embd,
                            v_cache.data() + (size_t)l * kv_cap * m.n_embd,
                            copy_elems * sizeof(uint16_t));
            }
        }
        kv_cap = next;
        k_cache.swap(new_k);
        v_cache.swap(new_v);
    }

    void matvec_q8(const BlockQ8_0* w, const float* x, float* y, int rows, int cols) {
        const int nb = cols / 32;
        pool.parallel_for(rows, [&](int, int b, int e) {
            for (int r = b; r < e; ++r) {
                y[r] = dot_q8_0_f32(w + (size_t)r * nb, x, nb);
            }
        });
    }

    void matvec_q8_add(const BlockQ8_0* w, const float* x, float* y, int rows, int cols) {
        const int nb = cols / 32;
        pool.parallel_for(rows, [&](int, int b, int e) {
            for (int r = b; r < e; ++r) {
                y[r] += dot_q8_0_f32(w + (size_t)r * nb, x, nb);
            }
        });
    }

    int32_t forward_token(int32_t tok, int32_t tok1, int32_t tok2, int pos, bool need_logits) {
        ensure_kv(pos + 1);
        const int E = m.n_embd;
        const int C = E * 3;
        const int H = m.n_head;
        const int HD = m.head_dim;
        const int HR = m.rope_dim / 2;
        const int E_nb = E / 32;
        const int FF = m.n_ff;
        const int FF_nb = FF / 32;

        dequant_q8_0(m.token_embd + (size_t)tok * E_nb, h.data(), E_nb);

        const float* cos_p = m.rope_cos.data() + (size_t)pos * HR;
        const float* sin_p = m.rope_sin.data() + (size_t)pos * HR;
        const float attn_scale = 1.0f / std::sqrt((float)HD);

        for (int l = 0; l < m.n_layer; ++l) {
            const LayerWeights& lw = m.layers[l];

            // N-gram lookup inserted before layer ngram_insert (layer 2)
            if (l == m.ngram_insert) {
                int32_t bi = m.ngram_oov;
                int32_t tri = m.ngram_oov;
                uint64_t V = (uint64_t)m.vocab_size;
                if (pos >= 1 && tok1 >= 0) {
                    bi = m.lookup_ngram(m.bigram_keys, m.bigram_rows, (uint64_t)tok1 * V + (uint64_t)tok);
                }
                if (pos >= 2 && tok1 >= 0 && tok2 >= 0) {
                    uint64_t tk = ((uint64_t)tok2 * V + (uint64_t)tok1) * V + (uint64_t)tok;
                    tri = m.lookup_ngram(m.trigram_keys, m.trigram_rows, tk);
                }
                int32_t row = (tri != m.ngram_oov) ? tri : bi;
                int ng_nb = m.ngram_rank / 32;
                dequant_q8_0(m.ngram_table + (size_t)row * ng_nb, ng_vec.data(), ng_nb);
                for (int r = 0; r < E; ++r) {
                    h[r] += dot_f32_f32(m.ngram_proj + (size_t)r * m.ngram_rank, ng_vec.data(), m.ngram_rank);
                }
            }

            // Attention norm
            rmsnorm(h.data(), lw.attn_norm, x_norm.data(), E, m.rms_eps);

            // QKV projection
            matvec_q8(lw.attn_qkv, x_norm.data(), qkv.data(), C, E);

            // GGUF ssm_conv1d.weight stores causal [w_{t-2}, w_{t-1}, w_t] with identity folded into w_t.
            float* p1 = canon1.data() + (size_t)l * C;
            float* p2 = canon2.data() + (size_t)l * C;
            std::memcpy(raw_qkv.data(), qkv.data(), (size_t)C * sizeof(float));
            const float* cw = lw.ssm_conv1d;
            for (int c = 0; c < C; ++c) {
                float v0 = raw_qkv[c];
                float v1 = pos >= 1 ? p1[c] : 0.0f;
                float v2 = pos >= 2 ? p2[c] : 0.0f;
                qkv[c] = v0 * cw[c * 3 + 2] + v1 * cw[c * 3 + 1] + v2 * cw[c * 3 + 0];
            }
            std::memcpy(p2, p1, (size_t)C * sizeof(float));
            std::memcpy(p1, raw_qkv.data(), (size_t)C * sizeof(float));

            float* Q = qkv.data();
            float* K = qkv.data() + E;
            float* V = qkv.data() + E * 2;

            // Per-head QK RMSNorm + partial RoPE (NeoX half-split)
            for (int hd_i = 0; hd_i < H; ++hd_i) {
                float* qh = Q + hd_i * HD;
                float* kh = K + hd_i * HD;
                rmsnorm(qh, lw.attn_q_norm, qh, HD, m.rms_eps);
                rmsnorm(kh, lw.attn_k_norm, kh, HD, m.rms_eps);
                for (int r = 0; r < HR; ++r) {
                    float c_ = cos_p[r], s_ = sin_p[r];
                    float qa = qh[r], qb = qh[r + HR];
                    qh[r] = qa * c_ - qb * s_;
                    qh[r + HR] = qa * s_ + qb * c_;
                    float ka = kh[r], kb = kh[r + HR];
                    kh[r] = ka * c_ - kb * s_;
                    kh[r + HR] = ka * s_ + kb * c_;
                }
            }

            // Value residual
            if (l == 0) {
                std::memcpy(v_first.data(), V, (size_t)E * sizeof(float));
            } else {
                float lam0 = lw.attn_vres_lambda[0];
                float lam1 = lw.attn_vres_lambda[1];
                for (int i = 0; i < E; ++i) V[i] = lam0 * V[i] + lam1 * v_first[i];
            }

            // Store FP16 KV cache
            uint16_t* k_layer = k_cache.data() + (size_t)l * kv_cap * E;
            uint16_t* v_layer = v_cache.data() + (size_t)l * kv_cap * E;
            uint16_t* k_dst = k_layer + (size_t)pos * E;
            uint16_t* v_dst = v_layer + (size_t)pos * E;
            for (int i = 0; i < E; ++i) {
                k_dst[i] = f32_to_f16(K[i]);
                v_dst[i] = f32_to_f16(V[i]);
            }

            // Causal multi-head attention
            std::vector<float> scores(pos + 1);
            for (int hd_i = 0; hd_i < H; ++hd_i) {
                const float* qh = Q + hd_i * HD;
                float max_s = -std::numeric_limits<float>::infinity();
                for (int t = 0; t <= pos; ++t) {
                    const uint16_t* kh = k_layer + (size_t)t * E + hd_i * HD;
                    float dot = 0.0f;
                    for (int d = 0; d < HD; ++d) dot += qh[d] * f16_to_f32(kh[d]);
                    float sc = dot * attn_scale;
                    scores[t] = sc;
                    if (sc > max_s) max_s = sc;
                }
                float sum = 0.0f;
                for (int t = 0; t <= pos; ++t) {
                    float ex = std::exp(scores[t] - max_s);
                    scores[t] = ex;
                    sum += ex;
                }
                float inv = 1.0f / sum;
                float* oh = attn_out.data() + hd_i * HD;
                std::fill(oh, oh + HD, 0.0f);
                for (int t = 0; t <= pos; ++t) {
                    float wt = scores[t] * inv;
                    const uint16_t* vh = v_layer + (size_t)t * E + hd_i * HD;
                    for (int d = 0; d < HD; ++d) oh[d] += wt * f16_to_f32(vh[d]);
                }
                // Per-head sigmoid gate (computed on post-attn_norm x_norm)
                float g = sigmoid(dot_f32_f32(lw.attn_gate + (size_t)hd_i * E, x_norm.data(), E));
                for (int d = 0; d < HD; ++d) oh[d] *= g;
            }

            // Output projection + residual
            matvec_q8_add(lw.attn_output, attn_out.data(), h.data(), E, E);

            // FFN norm + SwiGLU
            rmsnorm(h.data(), lw.ffn_norm, x_norm.data(), E, m.rms_eps);
            pool.parallel_for(FF, [&](int, int b, int e) {
                for (int r = b; r < e; ++r) {
                    float g_val = dot_q8_0_f32(lw.ffn_gate + (size_t)r * E_nb, x_norm.data(), E_nb);
                    float u_val = dot_q8_0_f32(lw.ffn_up + (size_t)r * E_nb, x_norm.data(), E_nb);
                    gate[r] = silu(g_val) * u_val;
                }
            });
            matvec_q8_add(lw.ffn_down, gate.data(), h.data(), E, FF);
        }

        if (!need_logits) return -1;

        rmsnorm(h.data(), m.output_norm, x_norm.data(), E, m.rms_eps);
        std::fill(argmax_val.begin(), argmax_val.end(), -std::numeric_limits<float>::infinity());
        std::fill(argmax_id.begin(), argmax_id.end(), 0);
        pool.parallel_for(m.vocab_size, [&](int tid, int b, int e) {
            float best_v = -std::numeric_limits<float>::infinity();
            int32_t best_i = 0;
            for (int v = b; v < e; ++v) {
                float val = dot_q8_0_f32(m.token_embd + (size_t)v * E_nb, x_norm.data(), E_nb);
                if (val > best_v) { best_v = val; best_i = v; }
            }
            argmax_val[tid] = best_v;
            argmax_id[tid] = best_i;
        });
        float best_v = -std::numeric_limits<float>::infinity();
        int32_t best_i = 0;
        for (int t = 0; t < pool.size(); ++t) {
            if (argmax_val[t] > best_v) { best_v = argmax_val[t]; best_i = argmax_id[t]; }
        }
        return best_i;
    }

    // Returns finish_reason: "stop" or "length" (or "" if canceled by callback).
    std::string generate(const std::string& user_content, int max_tokens,
                         const std::function<bool(const std::string&)>& emit) {
        reset();
        auto prompt = m.tokenizer.encode_chat(user_content);
        if (prompt.empty()) return "stop";
        int max_pos = m.n_ctx - 1;
        if ((int)prompt.size() >= max_pos) return "length";
        int limit = std::min(max_tokens, max_pos - (int)prompt.size());
        if (limit <= 0) return "length";

        int32_t next_tok = -1;
        int pos = 0;
        for (size_t i = 0; i < prompt.size(); ++i) {
            int32_t t0 = prompt[i];
            int32_t t1 = i >= 1 ? prompt[i - 1] : -1;
            int32_t t2 = i >= 2 ? prompt[i - 2] : -1;
            bool last = (i + 1 == prompt.size());
            next_tok = forward_token(t0, t1, t2, pos++, last);
        }

        std::string utf8_buf;
        int32_t prev1 = prompt.back();
        int32_t prev2 = prompt.size() >= 2 ? prompt[prompt.size() - 2] : -1;

        for (int step = 0; step < limit; ++step) {
            if (next_tok == m.tokenizer.eos_id || next_tok == m.tokenizer.eot_id ||
                next_tok == m.tokenizer.im_end_id || next_tok == m.tokenizer.im_start_id) {
                std::string tail = pop_valid_utf8(utf8_buf);
                if (!tail.empty() && emit && !emit(tail)) return "";
                return "stop";
            }
            const std::string& piece = m.tokenizer.token_bytes(next_tok);
            if (!piece.empty()) {
                utf8_buf.append(piece);
                std::string ready = pop_valid_utf8(utf8_buf);
                if (!ready.empty() && emit && !emit(ready)) return "";
            }
            if (step + 1 >= limit || pos >= max_pos) break;
            int32_t cur = next_tok;
            next_tok = forward_token(cur, prev1, prev2, pos++, true);
            prev2 = prev1;
            prev1 = cur;
        }
        return "length";
    }
};

// ============================================================================
// Minimal JSON helpers & loopback HTTP server
// ============================================================================

std::string json_escape(const std::string& s) {
    std::string out;
    out.reserve(s.size() + 8);
    for (unsigned char c : s) {
        if (c == '"') out.append("\\\"");
        else if (c == '\\') out.append("\\\\");
        else if (c == '\b') out.append("\\b");
        else if (c == '\f') out.append("\\f");
        else if (c == '\n') out.append("\\n");
        else if (c == '\r') out.append("\\r");
        else if (c == '\t') out.append("\\t");
        else if (c < 0x20u) {
            char buf[8];
            std::snprintf(buf, sizeof(buf), "\\u%04x", c);
            out.append(buf);
        } else {
            out.push_back((char)c);
        }
    }
    return out;
}

void skip_ws(const std::string& s, size_t& i) {
    while (i < s.size() && (s[i] == ' ' || s[i] == '\t' || s[i] == '\r' || s[i] == '\n')) ++i;
}

uint32_t parse_hex4(const std::string& s, size_t& i) {
    uint32_t v = 0;
    for (int k = 0; k < 4 && i < s.size(); ++k) {
        char c = s[i++];
        v <<= 4;
        if (c >= '0' && c <= '9') v |= (uint32_t)(c - '0');
        else if (c >= 'a' && c <= 'f') v |= (uint32_t)(c - 'a' + 10);
        else if (c >= 'A' && c <= 'F') v |= (uint32_t)(c - 'A' + 10);
    }
    return v;
}

std::string parse_json_string(const std::string& s, size_t& i) {
    std::string out;
    if (i >= s.size() || s[i] != '"') return out;
    ++i;
    while (i < s.size()) {
        char c = s[i++];
        if (c == '"') break;
        if (c == '\\' && i < s.size()) {
            char e = s[i++];
            if (e == '"' || e == '\\' || e == '/') out.push_back(e);
            else if (e == 'b') out.push_back('\b');
            else if (e == 'f') out.push_back('\f');
            else if (e == 'n') out.push_back('\n');
            else if (e == 'r') out.push_back('\r');
            else if (e == 't') out.push_back('\t');
            else if (e == 'u') {
                uint32_t cp = parse_hex4(s, i);
                if (cp >= 0xD800u && cp <= 0xDBFFu && i + 2 <= s.size() && s[i] == '\\' && s[i + 1] == 'u') {
                    i += 2;
                    uint32_t lo = parse_hex4(s, i);
                    if (lo >= 0xDC00u && lo <= 0xDFFFu) {
                        cp = 0x10000u + (((cp - 0xD800u) << 10) | (lo - 0xDC00u));
                    }
                }
                append_utf8(out, cp);
            }
        } else {
            out.push_back(c);
        }
    }
    return out;
}

struct ChatRequest {
    std::string user_content;
    bool stream = false;
    int max_tokens = 640;
};

void skip_json_value(const std::string& s, size_t& i) {
    skip_ws(s, i);
    if (i >= s.size()) return;
    char c = s[i];
    if (c == '"') { parse_json_string(s, i); }
    else if (c == '{') {
        ++i;
        for (;;) {
            skip_ws(s, i);
            if (i >= s.size() || s[i] == '}') { if (i < s.size()) ++i; break; }
            if (s[i] == ',') { ++i; continue; }
            parse_json_string(s, i);
            skip_ws(s, i);
            if (i < s.size() && s[i] == ':') ++i;
            skip_json_value(s, i);
        }
    } else if (c == '[') {
        ++i;
        for (;;) {
            skip_ws(s, i);
            if (i >= s.size() || s[i] == ']') { if (i < s.size()) ++i; break; }
            if (s[i] == ',') { ++i; continue; }
            skip_json_value(s, i);
        }
    } else {
        while (i < s.size() && s[i] != ',' && s[i] != '}' && s[i] != ']') ++i;
    }
}

ChatRequest parse_chat_request(const std::string& body) {
    ChatRequest req;
    size_t i = 0;
    skip_ws(body, i);
    if (i >= body.size() || body[i] != '{') return req;
    ++i;
    while (i < body.size()) {
        skip_ws(body, i);
        if (i >= body.size() || body[i] == '}') break;
        if (body[i] == ',') { ++i; continue; }
        std::string key = parse_json_string(body, i);
        skip_ws(body, i);
        if (i < body.size() && body[i] == ':') ++i;
        skip_ws(body, i);
        if (key == "stream") {
            if (body.compare(i, 4, "true") == 0) { req.stream = true; i += 4; }
            else if (body.compare(i, 5, "false") == 0) { req.stream = false; i += 5; }
            else skip_json_value(body, i);
        } else if (key == "max_tokens") {
            size_t start = i;
            while (i < body.size() && (body[i] == '-' || (body[i] >= '0' && body[i] <= '9'))) ++i;
            if (i > start) {
                int v = std::atoi(body.substr(start, i - start).c_str());
                if (v > 0 && v <= 2048) req.max_tokens = v;
            }
        } else if (key == "messages" && i < body.size() && body[i] == '[') {
            ++i;
            while (i < body.size()) {
                skip_ws(body, i);
                if (i >= body.size() || body[i] == ']') { if (i < body.size()) ++i; break; }
                if (body[i] == ',') { ++i; continue; }
                if (body[i] == '{') {
                    ++i;
                    std::string role, content;
                    while (i < body.size()) {
                        skip_ws(body, i);
                        if (i >= body.size() || body[i] == '}') { if (i < body.size()) ++i; break; }
                        if (body[i] == ',') { ++i; continue; }
                        std::string mk = parse_json_string(body, i);
                        skip_ws(body, i);
                        if (i < body.size() && body[i] == ':') ++i;
                        skip_ws(body, i);
                        if (mk == "role" && i < body.size() && body[i] == '"') role = parse_json_string(body, i);
                        else if (mk == "content" && i < body.size() && body[i] == '"') content = parse_json_string(body, i);
                        else skip_json_value(body, i);
                    }
                    if (role == "user") req.user_content = content;
                } else skip_json_value(body, i);
            }
        } else {
            skip_json_value(body, i);
        }
    }
    return req;
}

bool send_all(SOCKET s, const char* data, size_t len) {
    size_t sent = 0;
    while (sent < len) {
        int n = send(s, data + sent, (int)std::min<size_t>(len - sent, 65536), 0);
        if (n <= 0) return false;
        sent += (size_t)n;
    }
    return true;
}

bool send_all(SOCKET s, const std::string& str) {
    return send_all(s, str.data(), str.size());
}

void send_http(SOCKET s, int code, const char* status, const char* content_type, const std::string& body) {
    std::ostringstream oss;
    oss << "HTTP/1.1 " << code << " " << status << "\r\n"
        << "Content-Type: " << content_type << "\r\n"
        << "Content-Length: " << body.size() << "\r\n"
        << "Connection: close\r\n\r\n"
        << body;
    send_all(s, oss.str());
}

bool constant_time_eq(const std::string& a, const std::string& b) {
    if (a.size() != b.size()) return false;
    unsigned char diff = 0;
    for (size_t i = 0; i < a.size(); ++i) diff |= (unsigned char)(a[i] ^ b[i]);
    return diff == 0;
}

std::string decode_chunked(const std::string& raw) {
    std::string out;
    size_t pos = 0;
    while (pos < raw.size()) {
        size_t nl = raw.find("\r\n", pos);
        if (nl == std::string::npos) break;
        size_t chunk_len = 0;
        std::istringstream iss(raw.substr(pos, nl - pos));
        iss >> std::hex >> chunk_len;
        if (chunk_len == 0) break;
        pos = nl + 2;
        if (pos + chunk_len > raw.size()) break;
        out.append(raw, pos, chunk_len);
        pos += chunk_len + 2;
    }
    return out;
}

std::string get_env_var(const char* name) {
    char buf[512];
    DWORD n = GetEnvironmentVariableA(name, buf, sizeof(buf));
    if (n == 0 || n >= sizeof(buf)) return std::string();
    return std::string(buf, n);
}

bool read_http_request(SOCKET s, std::string& method, std::string& path,
                       std::string& auth_header, std::string& body) {
    std::string buf;
    buf.reserve(4096);
    char tmp[4096];
    size_t header_end = std::string::npos;
    while ((header_end = buf.find("\r\n\r\n")) == std::string::npos) {
        if (buf.size() > 65536) return false;
        int n = recv(s, tmp, sizeof(tmp), 0);
        if (n <= 0) return false;
        buf.append(tmp, (size_t)n);
    }
    std::string headers = buf.substr(0, header_end);
    body = buf.substr(header_end + 4);

    size_t line_end = headers.find("\r\n");
    std::string req_line = headers.substr(0, line_end);
    size_t sp1 = req_line.find(' ');
    size_t sp2 = sp1 == std::string::npos ? std::string::npos : req_line.find(' ', sp1 + 1);
    if (sp1 == std::string::npos || sp2 == std::string::npos) return false;
    method = req_line.substr(0, sp1);
    path = req_line.substr(sp1 + 1, sp2 - sp1 - 1);

    size_t content_length = 0;
    bool chunked = false;
    size_t pos = line_end == std::string::npos ? headers.size() : line_end + 2;
    while (pos < headers.size()) {
        size_t next = headers.find("\r\n", pos);
        std::string line = headers.substr(pos, next == std::string::npos ? headers.size() - pos : next - pos);
        pos = next == std::string::npos ? headers.size() : next + 2;
        size_t colon = line.find(':');
        if (colon == std::string::npos) continue;
        std::string k = line.substr(0, colon);
        for (char& ch : k) ch = (char)ascii_lower((unsigned char)ch);
        std::string v = line.substr(colon + 1);
        size_t vs = 0;
        while (vs < v.size() && (v[vs] == ' ' || v[vs] == '\t')) ++vs;
        v = v.substr(vs);
        if (k == "content-length") content_length = (size_t)std::strtoull(v.c_str(), nullptr, 10);
        else if (k == "authorization") auth_header = v;
        else if (k == "transfer-encoding" && v.find("chunked") != std::string::npos) chunked = true;
    }

    if (content_length > 2 * 1024 * 1024) return false;
    if (chunked) {
        while (body.find("0\r\n\r\n") == std::string::npos && body.size() < 2 * 1024 * 1024) {
            int n = recv(s, tmp, sizeof(tmp), 0);
            if (n <= 0) break;
            body.append(tmp, (size_t)n);
        }
        body = decode_chunked(body);
    } else {
        while (body.size() < content_length) {
            int n = recv(s, tmp, sizeof(tmp), 0);
            if (n <= 0) return false;
            body.append(tmp, (size_t)n);
        }
        if (body.size() > content_length) body.resize(content_length);
    }
    return true;
}

} // namespace

int main(int argc, char** argv) {
    SetConsoleOutputCP(CP_UTF8);
    std::string model_path;
    std::string alias = "haidass-translate-2.0";
    std::string host = "127.0.0.1";
    std::string once_prompt;
    int port = 0;
    int max_tokens = 640;
    int threads = (int)std::max(1u, std::min(8u, std::thread::hardware_concurrency() / 2));

    for (int i = 1; i < argc; ++i) {
        std::string a = argv[i];
        if (a == "--model" && i + 1 < argc) model_path = argv[++i];
        else if (a == "--alias" && i + 1 < argc) alias = argv[++i];
        else if (a == "--host" && i + 1 < argc) host = argv[++i];
        else if (a == "--port" && i + 1 < argc) port = std::atoi(argv[++i]);
        else if (a == "-t" && i + 1 < argc) threads = std::max(1, std::min(16, std::atoi(argv[++i])));
        else if (a == "--once" && i + 1 < argc) once_prompt = argv[++i];
        else if (a == "--max-tokens" && i + 1 < argc) max_tokens = std::max(1, std::min(2048, std::atoi(argv[++i])));
    }

    if (model_path.empty()) {
        std::fprintf(stderr, "Usage: Yichuang.Haidass.exe --model <path> [--port <port> --alias <id>] | [--once <prompt>]\n");
        return 1;
    }

    HaidassModel model;
    try {
        // Convert ACP/UTF-8 path properly: read wide command line arguments for Unicode paths like d:\code\翻译
        int wargc = 0;
        LPWSTR* wargv = CommandLineToArgvW(GetCommandLineW(), &wargc);
        std::wstring wmodel_path;
        if (wargv) {
            for (int i = 1; i < wargc; ++i) {
                if (std::wcscmp(wargv[i], L"--model") == 0 && i + 1 < wargc) {
                    wmodel_path = wargv[i + 1];
                    break;
                }
            }
            LocalFree(wargv);
        }
        if (wmodel_path.empty()) wmodel_path = utf8_to_wide(model_path);
        model.load(wmodel_path);
    } catch (const std::exception& ex) {
        std::fprintf(stderr, "Failed to load model: %s\n", ex.what());
        return 2;
    }

    ThreadPool pool(threads);
    Runner runner(model, pool);

    if (!once_prompt.empty()) {
        LARGE_INTEGER freq, t0, t1;
        QueryPerformanceFrequency(&freq);
        QueryPerformanceCounter(&t0);
        std::string result;
        // Read --once verbatim from wide command line to avoid ACP mangling of Chinese text.
        std::string utf8_prompt = once_prompt;
        int wargc = 0;
        LPWSTR* wargv = CommandLineToArgvW(GetCommandLineW(), &wargc);
        if (wargv) {
            for (int i = 1; i < wargc; ++i) {
                if (std::wcscmp(wargv[i], L"--once") == 0 && i + 1 < wargc) {
                    int n = WideCharToMultiByte(CP_UTF8, 0, wargv[i + 1], -1, nullptr, 0, nullptr, nullptr);
                    if (n > 1) {
                        utf8_prompt.assign((size_t)(n - 1), '\0');
                        WideCharToMultiByte(CP_UTF8, 0, wargv[i + 1], -1, utf8_prompt.data(), n - 1, nullptr, nullptr);
                    }
                    break;
                }
            }
            LocalFree(wargv);
        }
        std::string finish = runner.generate(utf8_prompt, max_tokens, [&](const std::string& piece) {
            result.append(piece);
            return true;
        });
        QueryPerformanceCounter(&t1);
        double ms = (double)(t1.QuadPart - t0.QuadPart) * 1000.0 / (double)freq.QuadPart;
        std::printf("%s\n", result.c_str());
        std::fprintf(stderr, "[haidass] finish=%s time=%.1f ms threads=%d\n", finish.c_str(), ms, pool.size());
        return 0;
    }

    if (port <= 0 || port > 65535) {
        std::fprintf(stderr, "Invalid port.\n");
        return 1;
    }

    std::string api_key = get_env_var("LLAMA_API_KEY");
    std::string expected_auth = api_key.empty() ? std::string() : ("Bearer " + api_key);

    WSADATA wsa;
    if (WSAStartup(MAKEWORD(2, 2), &wsa) != 0) return 3;

    SOCKET listen_sock = socket(AF_INET, SOCK_STREAM, IPPROTO_TCP);
    if (listen_sock == INVALID_SOCKET) { WSACleanup(); return 3; }

    int opt = 1;
    setsockopt(listen_sock, SOL_SOCKET, SO_REUSEADDR, reinterpret_cast<const char*>(&opt), sizeof(opt));

    sockaddr_in addr = {};
    addr.sin_family = AF_INET;
    addr.sin_port = htons((u_short)port);
    inet_pton(AF_INET, "127.0.0.1", &addr.sin_addr);

    if (bind(listen_sock, reinterpret_cast<sockaddr*>(&addr), sizeof(addr)) != 0 ||
        listen(listen_sock, 16) != 0) {
        std::fprintf(stderr, "Failed to bind 127.0.0.1:%d\n", port);
        closesocket(listen_sock);
        WSACleanup();
        return 4;
    }

    std::fprintf(stderr, "Haidass ready on 127.0.0.1:%d alias=%s threads=%d\n", port, alias.c_str(), pool.size());
    std::fflush(stderr);

    std::mutex infer_mu;
    for (;;) {
        SOCKET client = accept(listen_sock, nullptr, nullptr);
        if (client == INVALID_SOCKET) break;
        DWORD rcv_timeout = 30000;
        setsockopt(client, SOL_SOCKET, SO_RCVTIMEO, reinterpret_cast<const char*>(&rcv_timeout), sizeof(rcv_timeout));

        std::string method, path, auth, body;
        if (!read_http_request(client, method, path, auth, body)) {
            closesocket(client);
            continue;
        }
        if (!expected_auth.empty() && !constant_time_eq(auth, expected_auth)) {
            send_http(client, 401, "Unauthorized", "application/json", "{\"error\":\"unauthorized\"}");
            closesocket(client);
            continue;
        }
        if (method == "GET" && path == "/v1/models") {
            send_http(client, 200, "OK", "application/json",
                      "{\"object\":\"list\",\"data\":[{\"id\":\"" + json_escape(alias) + "\"}]}");
            closesocket(client);
            continue;
        }
        if (method == "POST" && path == "/v1/chat/completions") {
            ChatRequest req = parse_chat_request(body);
            std::lock_guard<std::mutex> lk(infer_mu);
            if (req.stream) {
                std::string hdr =
                    "HTTP/1.1 200 OK\r\n"
                    "Content-Type: text/event-stream; charset=utf-8\r\n"
                    "Cache-Control: no-cache\r\n"
                    "Connection: close\r\n\r\n";
                bool ok = send_all(client, hdr);
                std::string finish = ok ? runner.generate(req.user_content, req.max_tokens, [&](const std::string& piece) {
                    std::string frame = "data: {\"choices\":[{\"delta\":{\"content\":\"" + json_escape(piece) + "\"}}]}\n\n";
                    return send_all(client, frame);
                }) : "";
                if (!finish.empty()) {
                    send_all(client, "data: {\"choices\":[{\"delta\":{},\"finish_reason\":\"" + finish + "\"}]}\n\n");
                    send_all(client, "data: [DONE]\n\n");
                }
            } else {
                std::string result;
                std::string finish = runner.generate(req.user_content, req.max_tokens, [&](const std::string& piece) {
                    result.append(piece);
                    return true;
                });
                std::string resp = "{\"choices\":[{\"message\":{\"content\":\"" + json_escape(result) +
                                   "\"},\"finish_reason\":\"" + finish + "\"}]}";
                send_http(client, 200, "OK", "application/json; charset=utf-8", resp);
            }
            closesocket(client);
            continue;
        }
        send_http(client, 404, "Not Found", "application/json", "{\"error\":\"not found\"}");
        closesocket(client);
    }

    closesocket(listen_sock);
    WSACleanup();
    return 0;
}
