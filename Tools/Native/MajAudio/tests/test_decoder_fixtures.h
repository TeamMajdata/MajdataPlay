// Creates the encoded files of the decoder tests on the fly, so none of them has to be stored in the repository.
#pragma once

#include <dlfcn.h>

#include <algorithm>
#include <cmath>
#include <cstdint>
#include <cstdio>
#include <cstdlib>
#include <cstring>
#include <string>
#include <vector>

extern "C" {
#include <libavcodec/avcodec.h>
#include <libavformat/avformat.h>
#include <libavutil/channel_layout.h>
#include <libavutil/dict.h>
#include <libavutil/mem.h>
}

namespace fixtures {

using Bytes = std::vector<uint8_t>;

// ---------------------------------------------------------------------------------------------------------------- Signal

struct Pcm {
    int rate = 0;
    int channels = 0;
    // Interleaved.
    std::vector<float> samples;

    int64_t frames() const { return channels > 0 ? static_cast<int64_t>(samples.size()) / channels : 0; }
};

class Random {
public:
    explicit Random(uint64_t seed) : state_(seed * 0x9E3779B97F4A7C15ull + 0x1234567ull) {}

    uint32_t Next() {
        state_ ^= state_ << 13;
        state_ ^= state_ >> 7;
        state_ ^= state_ << 17;
        return static_cast<uint32_t>(state_ >> 32);
    }
    uint32_t Below(uint32_t limit) { return limit == 0 ? 0 : Next() % limit; }
    // Uniform from -1 to 1.
    float Noise() { return static_cast<float>(static_cast<int32_t>(Next())) * (1.0f / 2147483648.0f); }

private:
    uint64_t state_;
};

// Tones, noise and sharp bursts at irregular times. The bursts and the noise make correlations unambiguous.
inline Pcm MakeSignal(int rate, int channels, double seconds, uint64_t seed = 1) {
    Pcm pcm;
    pcm.rate = rate;
    pcm.channels = channels;
    const int64_t frames = static_cast<int64_t>(seconds * rate + 0.5);
    pcm.samples.resize(static_cast<size_t>(frames * channels));
    Random random(seed);
    double envelope = 0.0;
    int64_t next_onset = rate / 50;
    const double decay = std::exp(-1.0 / (0.012 * rate));
    for (int64_t frame = 0; frame < frames; frame++) {
        if (frame == next_onset) {
            envelope = 0.7;
            next_onset += rate / 10 + random.Below(static_cast<uint32_t>(rate / 3));
        }
        const float burst = random.Noise();
        for (int channel = 0; channel < channels; channel++) {
            const double phase = 2.0 * M_PI * (220.0 + 110.0 * channel) * static_cast<double>(frame) / rate;
            const double noise = 0.5 * (burst + random.Noise());
            pcm.samples[static_cast<size_t>(frame * channels + channel)] =
                static_cast<float>(0.12 * std::sin(phase) + 0.02 * noise + envelope * noise);
        }
        envelope *= decay;
    }
    return pcm;
}

// -------------------------------------------------------------------------------------------------------------- Encoding

#define FIXTURE_FFMPEG_FUNCTIONS(X)                                                                                            \
    X(avutil, av_frame_alloc) X(avutil, av_frame_free) X(avutil, av_frame_get_buffer) X(avutil, av_frame_make_writable)       \
    X(avutil, av_malloc) X(avutil, av_freep) X(avutil, av_dict_set) X(avutil, av_dict_free) X(avutil, av_dict_parse_string)   \
    X(avutil, av_channel_layout_default) X(avutil, av_channel_layout_copy)                                                    \
    X(avcodec, avcodec_find_encoder_by_name) X(avcodec, avcodec_alloc_context3) X(avcodec, avcodec_free_context)              \
    X(avcodec, avcodec_open2) X(avcodec, avcodec_send_frame) X(avcodec, avcodec_receive_packet)                               \
    X(avcodec, avcodec_parameters_from_context) X(avcodec, avcodec_get_supported_config)                                      \
    X(avcodec, av_packet_alloc) X(avcodec, av_packet_free) X(avcodec, av_packet_rescale_ts)                                   \
    X(avformat, avformat_alloc_output_context2) X(avformat, avformat_free_context) X(avformat, avformat_new_stream)           \
    X(avformat, avformat_write_header) X(avformat, av_interleaved_write_frame) X(avformat, av_write_trailer)                  \
    X(avformat, avio_alloc_context) X(avformat, avio_context_free) X(avformat, avio_flush)

// The production loader has no encoder functions, so the tests look up their own.
struct Ffmpeg {
#define X(library, name) decltype(&::name) name = nullptr;
    FIXTURE_FFMPEG_FUNCTIONS(X)
#undef X

    static const Ffmpeg& Get() {
        static const Ffmpeg instance;
        return instance;
    }

private:
    Ffmpeg() {
        void* avutil = Open("avutil", LIBAVUTIL_VERSION_MAJOR);
        Open("swresample", 7);
        void* avcodec = Open("avcodec", LIBAVCODEC_VERSION_MAJOR);
        void* avformat = Open("avformat", LIBAVFORMAT_VERSION_MAJOR);
#define X(library, name) name = reinterpret_cast<decltype(&::name)>(Symbol(library, #name));
        FIXTURE_FFMPEG_FUNCTIONS(X)
#undef X
    }

    static void* Open(const char* name, int major) {
        const char* directory = std::getenv("MAJ_AUDIO_FFMPEG_DIR");
        std::string path = directory != nullptr ? std::string(directory) + "/" : "";
#if defined(__APPLE__)
        path += "lib" + std::string(name) + "." + std::to_string(major) + ".dylib";
#else
        path += "lib" + std::string(name) + ".so." + std::to_string(major);
#endif
        void* library = dlopen(path.c_str(), RTLD_NOW | RTLD_LOCAL);
        if (library == nullptr) {
            std::fprintf(stderr, "cannot load %s: %s\n", path.c_str(), dlerror());
            std::exit(1);
        }
        return library;
    }

    static void* Symbol(void* library, const char* name) {
        void* symbol = dlsym(library, name);
        if (symbol == nullptr) {
            std::fprintf(stderr, "FFmpeg has no %s\n", name);
            std::exit(1);
        }
        return symbol;
    }
};

struct EncoderSpec {
    const char* muxer;
    const char* encoder;
    int64_t bit_rate = 0;
    // The variable bit rate quality of the encoder, or a negative value for a constant bit rate.
    int quality = -1;
    // Options as key=value pairs that are separated by colons.
    const char* encoder_options = "";
    const char* muxer_options = "";
};

struct MemoryFile {
    Bytes bytes;
    int64_t position = 0;

    static int Write(void* opaque, const uint8_t* data, int size) {
        auto* file = static_cast<MemoryFile*>(opaque);
        const size_t end = static_cast<size_t>(file->position) + static_cast<size_t>(size);
        file->bytes.resize(std::max(file->bytes.size(), end));
        std::memcpy(file->bytes.data() + file->position, data, static_cast<size_t>(size));
        file->position = static_cast<int64_t>(end);
        return size;
    }
    static int64_t Seek(void* opaque, int64_t offset, int whence) {
        auto* file = static_cast<MemoryFile*>(opaque);
        const int64_t size = static_cast<int64_t>(file->bytes.size());
        if (whence == AVSEEK_SIZE) {
            return size;
        }
        file->position = offset + (whence == SEEK_CUR ? file->position : whence == SEEK_END ? size : 0);
        return file->position;
    }
};

inline void StoreSample(AVFrame* frame, int index, int channel, int channels, float value) {
    const bool planar = frame->format >= AV_SAMPLE_FMT_U8P && frame->format <= AV_SAMPLE_FMT_DBLP;
    uint8_t* plane = frame->extended_data[planar ? channel : 0];
    const int offset = planar ? index : index * channels + channel;
    const double clipped = std::clamp(static_cast<double>(value), -1.0, 1.0);
    switch (frame->format) {
    case AV_SAMPLE_FMT_U8: plane[offset] = static_cast<uint8_t>(std::lrint(clipped * 127.0) + 128); break;
    case AV_SAMPLE_FMT_S16:
    case AV_SAMPLE_FMT_S16P: reinterpret_cast<int16_t*>(plane)[offset] = static_cast<int16_t>(std::lrint(clipped * 32767.0)); break;
    case AV_SAMPLE_FMT_S32:
    case AV_SAMPLE_FMT_S32P: reinterpret_cast<int32_t*>(plane)[offset] = static_cast<int32_t>(std::llrint(clipped * 2147483647.0)); break;
    case AV_SAMPLE_FMT_FLT:
    case AV_SAMPLE_FMT_FLTP: reinterpret_cast<float*>(plane)[offset] = value; break;
    case AV_SAMPLE_FMT_DBL: reinterpret_cast<double*>(plane)[offset] = value; break;
    default: std::abort();
    }
}

// Encodes and muxes with the encoders of the game's own FFmpeg build. Returns nothing when this build lacks the encoder.
inline Bytes Encode(const Pcm& pcm, const EncoderSpec& spec) {
    const Ffmpeg& ff = Ffmpeg::Get();
    const AVCodec* codec = ff.avcodec_find_encoder_by_name(spec.encoder);
    if (codec == nullptr) {
        return {};
    }
    const auto check = [&](bool condition, const char* step) {
        if (!condition) {
            std::fprintf(stderr, "the fixture %s/%s failed at %s\n", spec.muxer, spec.encoder, step);
            std::exit(1);
        }
    };

    AVCodecContext* encoder = ff.avcodec_alloc_context3(codec);
    const void* formats = nullptr;
    int format_count = 0;
    ff.avcodec_get_supported_config(nullptr, codec, AV_CODEC_CONFIG_SAMPLE_FORMAT, 0, &formats, &format_count);
    check(formats != nullptr && format_count > 0, "the sample formats");
    encoder->sample_fmt = static_cast<const AVSampleFormat*>(formats)[0];
    for (int i = 0; i < format_count; i++) {
        const AVSampleFormat format = static_cast<const AVSampleFormat*>(formats)[i];
        if (format == AV_SAMPLE_FMT_FLT || format == AV_SAMPLE_FMT_FLTP) {
            encoder->sample_fmt = format;
        }
    }
    encoder->sample_rate = pcm.rate;
    encoder->time_base = AVRational {1, pcm.rate};
    ff.av_channel_layout_default(&encoder->ch_layout, pcm.channels);
    encoder->bit_rate = spec.bit_rate;
    if (spec.quality >= 0) {
        encoder->flags |= AV_CODEC_FLAG_QSCALE;
        encoder->global_quality = spec.quality * FF_QP2LAMBDA;
    }

    AVFormatContext* muxer = nullptr;
    ff.avformat_alloc_output_context2(&muxer, nullptr, spec.muxer, nullptr);
    check(muxer != nullptr, "the muxer");
    if ((muxer->oformat->flags & AVFMT_GLOBALHEADER) != 0) {
        encoder->flags |= AV_CODEC_FLAG_GLOBAL_HEADER;
    }
    AVDictionary* options = nullptr;
    ff.av_dict_parse_string(&options, spec.encoder_options, "=", ":", 0);
    check(ff.avcodec_open2(encoder, codec, &options) >= 0, "the encoder");
    ff.av_dict_free(&options);

    MemoryFile file;
    constexpr int kIoSize = 65536;
    muxer->pb = ff.avio_alloc_context(static_cast<uint8_t*>(ff.av_malloc(kIoSize)), kIoSize, 1, &file, nullptr,
                                      &MemoryFile::Write, &MemoryFile::Seek);
    AVStream* stream = ff.avformat_new_stream(muxer, nullptr);
    stream->time_base = encoder->time_base;
    ff.avcodec_parameters_from_context(stream->codecpar, encoder);
    ff.av_dict_parse_string(&options, spec.muxer_options, "=", ":", 0);
    check(ff.avformat_write_header(muxer, &options) >= 0, "the header");
    ff.av_dict_free(&options);

    AVPacket* packet = ff.av_packet_alloc();
    const auto drain = [&] {
        while (ff.avcodec_receive_packet(encoder, packet) >= 0) {
            ff.av_packet_rescale_ts(packet, encoder->time_base, stream->time_base);
            packet->stream_index = 0;
            check(ff.av_interleaved_write_frame(muxer, packet) >= 0, "a packet");
        }
    };
    const int frame_size = encoder->frame_size > 0 ? encoder->frame_size : 1024;
    for (int64_t start = 0; start < pcm.frames(); start += frame_size) {
        AVFrame* frame = ff.av_frame_alloc();
        frame->format = encoder->sample_fmt;
        frame->sample_rate = pcm.rate;
        frame->nb_samples = static_cast<int>(std::min<int64_t>(frame_size, pcm.frames() - start));
        frame->pts = start;
        ff.av_channel_layout_copy(&frame->ch_layout, &encoder->ch_layout);
        ff.av_frame_get_buffer(frame, 0);
        for (int i = 0; i < frame->nb_samples; i++) {
            for (int channel = 0; channel < pcm.channels; channel++) {
                StoreSample(frame, i, channel, pcm.channels, pcm.samples[static_cast<size_t>((start + i) * pcm.channels + channel)]);
            }
        }
        check(ff.avcodec_send_frame(encoder, frame) >= 0, "a frame");
        ff.av_frame_free(&frame);
        drain();
    }
    ff.avcodec_send_frame(encoder, nullptr);
    drain();
    ff.av_write_trailer(muxer);
    ff.avio_flush(muxer->pb);
    ff.av_packet_free(&packet);
    ff.avcodec_free_context(&encoder);
    ff.av_freep(&muxer->pb->buffer);
    ff.avio_context_free(&muxer->pb);
    ff.avformat_free_context(muxer);
    return file.bytes;
}

// ----------------------------------------------------------------------------------------------------------------- Files

// Ends the program when the file cannot be read, because no test means anything without it.
inline Bytes LoadFile(const std::string& path) {
    std::FILE* file = std::fopen(path.c_str(), "rb");
    if (!file) {
        std::fprintf(stderr, "Cannot open %s\n", path.c_str());
        std::exit(1);
    }
    std::fseek(file, 0, SEEK_END);
    Bytes bytes(static_cast<size_t>(std::ftell(file)));
    std::rewind(file);
    const size_t size = std::fread(bytes.data(), 1, bytes.size(), file);
    std::fclose(file);
    if (size != bytes.size()) {
        std::fprintf(stderr, "Cannot read %s\n", path.c_str());
        std::exit(1);
    }
    return bytes;
}

inline bool SaveFile(const std::string& path, const Bytes& bytes) {
    std::FILE* file = std::fopen(path.c_str(), "wb");
    if (file == nullptr) {
        return false;
    }
    const bool written = std::fwrite(bytes.data(), 1, bytes.size(), file) == bytes.size();
    std::fclose(file);
    return written;
}

// The sounds that the game ships. FFmpeg has no Vorbis encoder, so calibrate.ogg is the source of all Vorbis tests.
inline std::string SoundPath(const char* name) {
    char* path = realpath(__FILE__, nullptr);
    std::string root = path ? path : "";
    std::free(path);
    for (int i = 0; i < 5; i++) {
        root.resize(std::min(root.size(), root.find_last_of('/')));
    }
    return root + "/Assets/StreamingAssets/SFX/" + name;
}

inline void Append(Bytes* bytes, const void* data, size_t size) {
    const auto* begin = static_cast<const uint8_t*>(data);
    bytes->insert(bytes->end(), begin, begin + size);
}

inline void AppendText(Bytes* bytes, const char* text) { Append(bytes, text, std::strlen(text)); }

inline void AppendLittle(Bytes* bytes, uint64_t value, int size) {
    for (int i = 0; i < size; i++) {
        bytes->push_back(static_cast<uint8_t>(value >> (8 * i)));
    }
}

inline void AppendBig(Bytes* bytes, uint64_t value, int size) {
    for (int i = size - 1; i >= 0; i--) {
        bytes->push_back(static_cast<uint8_t>(value >> (8 * i)));
    }
}

inline uint32_t ReadBig32(const uint8_t* data) {
    return static_cast<uint32_t>(data[0]) << 24 | static_cast<uint32_t>(data[1]) << 16 | static_cast<uint32_t>(data[2]) << 8 | data[3];
}

inline void WriteBig(uint8_t* data, uint32_t value, int size) {
    for (int i = 0; i < size; i++) {
        data[i] = static_cast<uint8_t>(value >> (8 * (size - 1 - i)));
    }
}

inline int64_t Find(const Bytes& bytes, const char* text, size_t from = 0) {
    const size_t length = std::strlen(text);
    const auto found = std::search(bytes.begin() + static_cast<std::ptrdiff_t>(std::min(from, bytes.size())), bytes.end(), text, text + length);
    return found == bytes.end() ? -1 : found - bytes.begin();
}

// An ID3v2 tag with a cover picture of the given size whose content looks like MPEG audio frames in places.
inline Bytes Id3Tag(size_t picture_size) {
    Bytes picture;
    AppendBig(&picture, 0, 1);
    AppendText(&picture, "image/jpeg");
    AppendBig(&picture, 0, 1);
    AppendBig(&picture, 3, 1);
    AppendBig(&picture, 0, 1);
    Random random(7);
    for (size_t i = 0; i < picture_size; i++) {
        picture.push_back(static_cast<uint8_t>(random.Next()));
        if (i % 1000 == 0) {
            const uint8_t header[] = {0xFF, 0xFB, 0x90, 0x64};
            Append(&picture, header, sizeof(header));
        }
    }
    Bytes tag;
    AppendText(&tag, "ID3");
    AppendBig(&tag, 0x030000, 3);
    const uint32_t size = static_cast<uint32_t>(picture.size() + 10);
    AppendBig(&tag, (size >> 21 & 0x7F) << 24 | (size >> 14 & 0x7F) << 16 | (size >> 7 & 0x7F) << 8 | (size & 0x7F), 4);
    AppendText(&tag, "APIC");
    AppendBig(&tag, picture.size(), 4);
    AppendBig(&tag, 0, 2);
    Append(&tag, picture.data(), picture.size());
    return tag;
}

// ------------------------------------------------------------------------------------------------------------ MPEG audio

struct MpegFrame {
    int size = 0;
    int samples = 0;
    int rate = 0;
    int channels = 0;
    bool low_rate = false;
};

// Reads a header of MPEG 1, 2 or 2.5, layer II or III.
inline bool ParseMpegHeader(const uint8_t* data, MpegFrame* frame) {
    static const int kLayer3[2][15] = {{0, 32, 40, 48, 56, 64, 80, 96, 112, 128, 160, 192, 224, 256, 320},
                                       {0, 8, 16, 24, 32, 40, 48, 56, 64, 80, 96, 112, 128, 144, 160}};
    static const int kLayer2[2][15] = {{0, 32, 48, 56, 64, 80, 96, 112, 128, 160, 192, 224, 256, 320, 384},
                                       {0, 8, 16, 24, 32, 40, 48, 56, 64, 80, 96, 112, 128, 144, 160}};
    static const int kRates[3] = {44100, 48000, 32000};
    const int version = data[1] >> 3 & 3;
    const int layer = 4 - (data[1] >> 1 & 3);
    const int bit_rate = data[2] >> 4;
    const int rate = data[2] >> 2 & 3;
    if (data[0] != 0xFF || (data[1] & 0xE0) != 0xE0 || version == 1 || (layer != 2 && layer != 3) || bit_rate == 0 || bit_rate == 15 ||
        rate == 3) {
        return false;
    }
    frame->low_rate = version != 3;
    frame->rate = kRates[rate] >> (version == 3 ? 0 : version == 2 ? 1 : 2);
    frame->channels = data[3] >> 6 == 3 ? 1 : 2;
    frame->samples = layer == 3 && frame->low_rate ? 576 : 1152;
    const int kilobits = (layer == 3 ? kLayer3 : kLayer2)[frame->low_rate ? 1 : 0][bit_rate];
    frame->size = frame->samples / 8 * kilobits * 1000 / frame->rate + (data[2] >> 1 & 1);
    return true;
}

// The size of the ID3v2 tag at the start.
inline size_t Id3Size(const Bytes& bytes) {
    if (Find(bytes, "ID3") != 0) {
        return 0;
    }
    return 10 + (static_cast<size_t>(bytes[6]) << 21 | static_cast<size_t>(bytes[7]) << 14 | static_cast<size_t>(bytes[8]) << 7 | bytes[9]);
}

// The offsets of all frames of an undamaged MPEG audio file.
inline std::vector<size_t> MpegFrames(const Bytes& bytes) {
    std::vector<size_t> offsets;
    size_t offset = Id3Size(bytes);
    MpegFrame frame;
    while (offset + 4 <= bytes.size() && ParseMpegHeader(bytes.data() + offset, &frame)) {
        offsets.push_back(offset);
        offset += static_cast<size_t>(frame.size);
    }
    return offsets;
}

// Removes the tags and the Xing or Info frame, as files of old encoders and cut files have none.
inline Bytes WithoutInfoFrame(const Bytes& mp3) {
    const std::vector<size_t> frames = MpegFrames(mp3);
    return frames.size() < 2 ? mp3 : Bytes(mp3.begin() + static_cast<std::ptrdiff_t>(frames[1]), mp3.end());
}

class BitWriter {
public:
    void Write(uint32_t value, int bits) {
        for (int i = bits - 1; i >= 0; i--) {
            if (used_ % 8 == 0) {
                bytes_.push_back(0);
            }
            bytes_.back() = static_cast<uint8_t>(bytes_.back() | (value >> i & 1) << (7 - used_ % 8));
            used_++;
        }
    }
    Bytes Take(size_t size) {
        bytes_.resize(size);
        used_ = 0;
        return std::move(bytes_);
    }

private:
    Bytes bytes_;
    size_t used_ = 0;
};

// MPEG 1 layer II at 44.1 kHz and 320 kbit/s. No encoder is at hand, so the subband samples themselves are random bursts, which
// is enough to compare two decoders with each other.
inline Bytes MakeLayer2(int frames, uint64_t seed = 3) {
    constexpr int kChannels = 2;
    constexpr int kActiveBands = 23;
    constexpr int kBands = 30;
    // The number of allocation bits of a band, and the allocation that selects 15 levels in it.
    const auto allocation_bits = [](int band) { return band < 11 ? 4 : band < 23 ? 3 : 2; };
    const auto allocation = [](int band) { return band >= kActiveBands ? 0u : band < 3 ? 3u : 5u; };
    Random random(seed);
    BitWriter writer;
    Bytes file;
    for (int frame = 0; frame < frames; frame++) {
        const bool padding = frame % 2 == 0;
        writer.Write(0xFFFD, 16);
        writer.Write(0xD0 | (padding ? 2 : 0), 8);
        writer.Write(0x00, 8);
        for (int band = 0; band < kBands; band++) {
            for (int channel = 0; channel < kChannels; channel++) {
                writer.Write(allocation(band), allocation_bits(band));
            }
        }
        for (int i = 0; i < kActiveBands * kChannels; i++) {
            writer.Write(2, 2);
        }
        const bool loud = random.Below(4) == 0;
        for (int i = 0; i < kActiveBands * kChannels; i++) {
            writer.Write((loud ? 12 : 24) + random.Below(6), 6);
        }
        for (int i = 0; i < 36 * kActiveBands * kChannels; i++) {
            writer.Write(random.Below(15), 4);
        }
        const Bytes bytes = writer.Take(static_cast<size_t>(1152 / 8 * 320000 / 44100) + (padding ? 1 : 0));
        Append(&file, bytes.data(), bytes.size());
    }
    return file;
}

// ------------------------------------------------------------------------------------------------------------------- WAVE

enum class SampleFormat { kUnsigned8, kInteger16, kInteger24, kInteger32, kFloat32, kFloat64 };

inline int SampleSize(SampleFormat format) {
    static const int kSizes[] = {1, 2, 3, 4, 4, 8};
    return kSizes[static_cast<int>(format)];
}

inline double Clip(double value) { return std::min(1.0, std::max(-1.0, value)); }

inline Bytes EncodeSamples(const Pcm& pcm, SampleFormat format) {
    Bytes bytes;
    for (const float sample : pcm.samples) {
        switch (format) {
            case SampleFormat::kUnsigned8: AppendLittle(&bytes, static_cast<uint64_t>(128 + std::lrint(Clip(sample) * 127)), 1); break;
            case SampleFormat::kInteger16: AppendLittle(&bytes, static_cast<uint64_t>(std::lrint(Clip(sample) * 32767)), 2); break;
            case SampleFormat::kInteger24: AppendLittle(&bytes, static_cast<uint64_t>(std::lrint(Clip(sample) * 8388607)), 3); break;
            case SampleFormat::kInteger32: AppendLittle(&bytes, static_cast<uint64_t>(std::llrint(Clip(sample) * 2147483647.0)), 4); break;
            case SampleFormat::kFloat32: Append(&bytes, &sample, 4); break;
            case SampleFormat::kFloat64: {
                const double wide = sample;
                Append(&bytes, &wide, 8);
                break;
            }
        }
    }
    return bytes;
}

struct WavSpec {
    int tag = 1;
    int channels = 2;
    int rate = 44100;
    int bits = 16;
    int block_size = 4;
    int byte_rate = 176400;
    // Follows the size field of the format chunk.
    Bytes extension;
    // Negative values stand for the correct sizes.
    int64_t riff_size = -1;
    int64_t data_size = -1;
};

inline Bytes WavFile(const WavSpec& spec, const Bytes& data) {
    Bytes format;
    AppendLittle(&format, static_cast<uint64_t>(spec.tag), 2);
    AppendLittle(&format, static_cast<uint64_t>(spec.channels), 2);
    AppendLittle(&format, static_cast<uint64_t>(spec.rate), 4);
    AppendLittle(&format, static_cast<uint64_t>(spec.byte_rate), 4);
    AppendLittle(&format, static_cast<uint64_t>(spec.block_size), 2);
    AppendLittle(&format, static_cast<uint64_t>(spec.bits), 2);
    if (!spec.extension.empty()) {
        AppendLittle(&format, spec.extension.size(), 2);
        Append(&format, spec.extension.data(), spec.extension.size());
    }
    Bytes file;
    AppendText(&file, "RIFF");
    AppendLittle(&file, spec.riff_size >= 0 ? static_cast<uint64_t>(spec.riff_size) : 20 + format.size() + data.size(), 4);
    AppendText(&file, "WAVEfmt ");
    AppendLittle(&file, format.size(), 4);
    Append(&file, format.data(), format.size());
    AppendText(&file, "data");
    AppendLittle(&file, spec.data_size >= 0 ? static_cast<uint64_t>(spec.data_size) : data.size(), 4);
    Append(&file, data.data(), data.size());
    return file;
}

inline WavSpec PcmWavSpec(const Pcm& pcm, SampleFormat format, bool extensible) {
    const bool is_float = format == SampleFormat::kFloat32 || format == SampleFormat::kFloat64;
    WavSpec spec;
    spec.tag = extensible ? 0xFFFE : is_float ? 3 : 1;
    spec.channels = pcm.channels;
    spec.rate = pcm.rate;
    spec.bits = SampleSize(format) * 8;
    spec.block_size = SampleSize(format) * pcm.channels;
    spec.byte_rate = spec.block_size * pcm.rate;
    if (extensible) {
        // The masks of mono, stereo, 3.0, quadraphonic, 5.0, 5.1, 6.1 and 7.1.
        static const uint32_t kMasks[] = {0x4, 0x3, 0x7, 0x33, 0x37, 0x3F, 0x70F, 0x63F};
        const uint8_t guid_end[] = {0, 0, 0, 0, 0x10, 0, 0x80, 0, 0, 0xAA, 0, 0x38, 0x9B, 0x71};
        AppendLittle(&spec.extension, static_cast<uint64_t>(spec.bits), 2);
        AppendLittle(&spec.extension, kMasks[pcm.channels - 1], 4);
        AppendLittle(&spec.extension, is_float ? 3 : 1, 2);
        Append(&spec.extension, guid_end, sizeof(guid_end));
    }
    return spec;
}

inline Bytes MakeWav(const Pcm& pcm, SampleFormat format, bool extensible = false) {
    return WavFile(PcmWavSpec(pcm, format, extensible), EncodeSamples(pcm, format));
}

inline int ToInteger16(float sample) { return static_cast<int>(std::lrint(Clip(sample) * 32767)); }

// IMA ADPCM as Windows writes it. The last block is filled with the last sample.
inline Bytes MakeImaWav(const Pcm& pcm, int block_size) {
    static const int kIndexSteps[8] = {-1, -1, -1, -1, 2, 4, 6, 8};
    static const int kSteps[89] = {
        7,    8,    9,    10,   11,   12,   13,   14,   16,   17,   19,   21,   23,   25,   28,   31,    34,    37,    41,    45,    50,    55,    60,
        66,   73,   80,   88,   97,   107,  118,  130,  143,  157,  173,  190,  209,  230,  253,  279,   307,   337,   371,   408,   449,   494,   544,
        598,  658,  724,  796,  876,  963,  1060, 1166, 1282, 1411, 1552, 1707, 1878, 2066, 2272, 2499,  2749,  3024,  3327,  3660,  4026,  4428,  4871,
        5358, 5894, 6484, 7132, 7845, 8630, 9493, 10442, 11487, 12635, 13899, 15289, 16818, 18500, 20350, 22385, 24623, 27086, 29794, 32767};
    const int channels = pcm.channels;
    const int64_t block_frames = (block_size - 4 * channels) * 2 / channels + 1;
    std::vector<int> index(static_cast<size_t>(channels), 0);
    Bytes data;
    for (int64_t start = 0; start < pcm.frames(); start += block_frames) {
        const auto sample = [&](int64_t frame, int channel) {
            const int64_t clamped = std::min(start + frame, pcm.frames() - 1);
            return ToInteger16(pcm.samples[static_cast<size_t>(clamped * channels + channel)]);
        };
        std::vector<int> predictor;
        for (int channel = 0; channel < channels; channel++) {
            predictor.push_back(sample(0, channel));
            AppendLittle(&data, static_cast<uint64_t>(predictor.back()), 2);
            AppendLittle(&data, static_cast<uint64_t>(index[static_cast<size_t>(channel)]), 2);
        }
        for (int64_t frame = 1; frame < block_frames; frame += 8) {
            for (int channel = 0; channel < channels; channel++) {
                uint32_t nibbles = 0;
                for (int i = 0; i < 8; i++) {
                    int& value = predictor[static_cast<size_t>(channel)];
                    int& position = index[static_cast<size_t>(channel)];
                    const int step = kSteps[position];
                    const int difference = sample(frame + i, channel) - value;
                    const int magnitude = std::min(7, std::abs(difference) * 4 / step);
                    const int change = step * (2 * magnitude + 1) / 8;
                    value = std::min(32767, std::max(-32768, difference < 0 ? value - change : value + change));
                    position = std::min(88, std::max(0, position + kIndexSteps[magnitude]));
                    nibbles |= static_cast<uint32_t>(magnitude | (difference < 0 ? 8 : 0)) << (4 * i);
                }
                AppendLittle(&data, nibbles, 4);
            }
        }
    }
    WavSpec spec;
    spec.tag = 0x11;
    spec.channels = channels;
    spec.rate = pcm.rate;
    spec.bits = 4;
    spec.block_size = block_size;
    spec.byte_rate = static_cast<int>(pcm.rate * int64_t {block_size} / block_frames);
    AppendLittle(&spec.extension, static_cast<uint64_t>(block_frames), 2);
    return WavFile(spec, data);
}

// Microsoft ADPCM. Always uses the first predictor, which repeats the previous sample.
inline Bytes MakeMicrosoftWav(const Pcm& pcm, int block_size) {
    static const int kAdaptation[8] = {230, 230, 230, 230, 307, 409, 512, 614};
    static const int kCoefficients[7][2] = {{256, 0}, {512, -256}, {0, 0}, {192, 64}, {240, 0}, {460, -208}, {392, -232}};
    const int channels = pcm.channels;
    const int64_t block_frames = (block_size - 7 * channels) * 2 / channels + 2;
    std::vector<int> delta(static_cast<size_t>(channels), 16);
    Bytes data;
    for (int64_t start = 0; start < pcm.frames(); start += block_frames) {
        const auto sample = [&](int64_t frame, int channel) {
            const int64_t clamped = std::min(start + frame, pcm.frames() - 1);
            return ToInteger16(pcm.samples[static_cast<size_t>(clamped * channels + channel)]);
        };
        std::vector<int> value;
        AppendLittle(&data, 0, channels);
        for (int channel = 0; channel < channels; channel++) {
            AppendLittle(&data, static_cast<uint64_t>(delta[static_cast<size_t>(channel)]), 2);
        }
        for (int channel = 0; channel < channels; channel++) {
            value.push_back(sample(1, channel));
            AppendLittle(&data, static_cast<uint64_t>(value.back()), 2);
        }
        for (int channel = 0; channel < channels; channel++) {
            AppendLittle(&data, static_cast<uint64_t>(sample(0, channel)), 2);
        }
        int pending = -1;
        for (int64_t i = 0; i < (block_frames - 2) * channels; i++) {
            const int channel = static_cast<int>(i % channels);
            int& step = delta[static_cast<size_t>(channel)];
            int& last = value[static_cast<size_t>(channel)];
            const int code = std::min(7, std::max(-7, static_cast<int>(std::lrint((sample(2 + i / channels, channel) - last) / static_cast<double>(step)))));
            last = std::min(32767, std::max(-32768, last + code * step));
            step = std::max(16, step * kAdaptation[std::abs(code)] / 256);
            if (pending < 0) {
                pending = code & 15;
            } else {
                AppendLittle(&data, static_cast<uint64_t>(pending << 4 | (code & 15)), 1);
                pending = -1;
            }
        }
    }
    WavSpec spec;
    spec.tag = 2;
    spec.channels = channels;
    spec.rate = pcm.rate;
    spec.bits = 4;
    spec.block_size = block_size;
    spec.byte_rate = static_cast<int>(pcm.rate * int64_t {block_size} / block_frames);
    AppendLittle(&spec.extension, static_cast<uint64_t>(block_frames), 2);
    AppendLittle(&spec.extension, 7, 2);
    for (const auto& pair : kCoefficients) {
        AppendLittle(&spec.extension, static_cast<uint64_t>(pair[0]), 2);
        AppendLittle(&spec.extension, static_cast<uint64_t>(pair[1]), 2);
    }
    return WavFile(spec, data);
}


// ------------------------------------------------------------------------------------------------------------------- AIFF

inline Bytes MakeAiff(const Pcm& pcm) {
    // The sample rate is an 80-bit float.
    int exponent = 16383 + 31;
    uint32_t mantissa = static_cast<uint32_t>(pcm.rate);
    while (!(mantissa & 0x80000000u)) {
        mantissa <<= 1;
        exponent--;
    }
    Bytes chunks;
    AppendText(&chunks, "AIFFCOMM");
    AppendBig(&chunks, 18, 4);
    AppendBig(&chunks, static_cast<uint64_t>(pcm.channels), 2);
    AppendBig(&chunks, static_cast<uint64_t>(pcm.frames()), 4);
    AppendBig(&chunks, 16, 2);
    AppendBig(&chunks, static_cast<uint64_t>(exponent), 2);
    AppendBig(&chunks, uint64_t {mantissa} << 32, 8);
    AppendText(&chunks, "SSND");
    AppendBig(&chunks, pcm.samples.size() * 2 + 8, 4);
    AppendBig(&chunks, 0, 8);
    for (const float sample : pcm.samples) {
        AppendBig(&chunks, static_cast<uint64_t>(ToInteger16(sample)), 2);
    }
    Bytes file;
    AppendText(&file, "FORM");
    AppendBig(&file, chunks.size(), 4);
    Append(&file, chunks.data(), chunks.size());
    return file;
}

// ------------------------------------------------------------------------------------------------------------------- FLAC

inline uint32_t Crc(const uint8_t* data, size_t size, int bits, uint32_t polynomial) {
    uint32_t crc = 0;
    for (size_t i = 0; i < size; i++) {
        crc ^= static_cast<uint32_t>(data[i]) << (bits - 8);
        for (int bit = 0; bit < 8; bit++) {
            crc = crc >> (bits - 1) & 1 ? crc << 1 ^ polynomial : crc << 1;
        }
    }
    return bits == 32 ? crc : crc & ((1u << bits) - 1);
}

struct FlacStream {
    // The stream information as an Ogg packet and a FLAC file hold it.
    Bytes information;
    std::vector<Bytes> frames;
};

// Stores the samples in 16 bits without compression.
inline FlacStream MakeFlacStream(const Pcm& pcm, int block_frames) {
    FlacStream stream;
    BitWriter header;
    header.Write(static_cast<uint32_t>(block_frames), 16);
    header.Write(static_cast<uint32_t>(block_frames), 16);
    header.Write(0, 24);
    header.Write(0, 24);
    header.Write(static_cast<uint32_t>(pcm.rate), 20);
    header.Write(static_cast<uint32_t>(pcm.channels - 1), 3);
    header.Write(15, 5);
    header.Write(0, 4);
    header.Write(static_cast<uint32_t>(pcm.frames()), 32);
    stream.information = header.Take(34);
    int number = 0;
    for (int64_t start = 0; start < pcm.frames(); start += block_frames, number++) {
        const auto count = static_cast<int>(std::min<int64_t>(block_frames, pcm.frames() - start));
        BitWriter writer;
        // Fixed block size, whose length minus one follows in 16 bits. The sample rate comes from the stream information.
        writer.Write(0xFFF8, 16);
        writer.Write(0x70, 8);
        writer.Write(static_cast<uint32_t>(pcm.channels - 1) << 4 | 4 << 1, 8);
        size_t size = 4;
        if (number < 0x80) {
            writer.Write(static_cast<uint32_t>(number), 8);
            size += 1;
        } else {
            writer.Write(static_cast<uint32_t>(0xC0 | number >> 6), 8);
            writer.Write(static_cast<uint32_t>(0x80 | (number & 0x3F)), 8);
            size += 2;
        }
        writer.Write(static_cast<uint32_t>(count - 1), 16);
        size += 2;
        Bytes frame = writer.Take(size);
        AppendBig(&frame, Crc(frame.data(), frame.size(), 8, 0x07), 1);
        for (int channel = 0; channel < pcm.channels; channel++) {
            AppendBig(&frame, 1 << 1, 1);
            for (int i = 0; i < count; i++) {
                AppendBig(&frame, static_cast<uint64_t>(ToInteger16(pcm.samples[static_cast<size_t>((start + i) * pcm.channels + channel)])), 2);
            }
        }
        AppendBig(&frame, Crc(frame.data(), frame.size(), 16, 0x8005), 2);
        stream.frames.push_back(std::move(frame));
    }
    return stream;
}

inline Bytes MakeFlac(const Pcm& pcm, int block_frames = 4096) {
    const FlacStream stream = MakeFlacStream(pcm, block_frames);
    Bytes file;
    AppendText(&file, "fLaC");
    AppendBig(&file, 0x80, 1);
    AppendBig(&file, stream.information.size(), 3);
    Append(&file, stream.information.data(), stream.information.size());
    for (const Bytes& frame : stream.frames) {
        Append(&file, frame.data(), frame.size());
    }
    return file;
}

// -------------------------------------------------------------------------------------------------------------------- Ogg

struct OggPage {
    Bytes bytes;

    int flags() const { return bytes[5]; }
    int64_t granule() const {
        uint64_t value = 0;
        for (size_t i = 0; i < 8; i++) {
            value |= static_cast<uint64_t>(bytes[6 + i]) << (8 * i);
        }
        return static_cast<int64_t>(value);
    }
    void SetGranule(int64_t granule) {
        for (size_t i = 0; i < 8; i++) {
            bytes[6 + i] = static_cast<uint8_t>(static_cast<uint64_t>(granule) >> (8 * i));
        }
    }
    void UpdateChecksum() {
        std::fill(bytes.begin() + 22, bytes.begin() + 26, uint8_t {0});
        const uint32_t crc = Crc(bytes.data(), bytes.size(), 32, 0x04C11DB7);
        for (size_t i = 0; i < 4; i++) {
            bytes[22 + i] = static_cast<uint8_t>(crc >> (8 * i));
        }
    }
};

inline std::vector<OggPage> SplitOgg(const Bytes& file) {
    std::vector<OggPage> pages;
    for (size_t start = 0; start + 27 <= file.size();) {
        size_t size = 27 + file[start + 26];
        for (size_t i = 0; i < file[start + 26]; i++) {
            size += file[start + 27 + i];
        }
        pages.push_back({Bytes(file.begin() + static_cast<std::ptrdiff_t>(start), file.begin() + static_cast<std::ptrdiff_t>(start + size))});
        start += size;
    }
    return pages;
}

inline Bytes JoinOgg(std::vector<OggPage> pages) {
    Bytes file;
    for (OggPage& page : pages) {
        page.UpdateChecksum();
        Append(&file, page.bytes.data(), page.bytes.size());
    }
    return file;
}

// Puts each packet on a page of its own.
inline Bytes MakeOggFlac(const Pcm& pcm, int block_frames = 1024) {
    const FlacStream stream = MakeFlacStream(pcm, block_frames);
    std::vector<OggPage> pages;
    const auto add_page = [&pages](const Bytes& packet, int flags, int64_t granule) {
        OggPage page;
        AppendText(&page.bytes, "OggS");
        AppendBig(&page.bytes, 0, 1);
        AppendBig(&page.bytes, static_cast<uint64_t>(flags), 1);
        AppendLittle(&page.bytes, static_cast<uint64_t>(granule), 8);
        AppendLittle(&page.bytes, 77, 4);
        AppendLittle(&page.bytes, pages.size(), 4);
        AppendLittle(&page.bytes, 0, 4);
        AppendLittle(&page.bytes, packet.size() / 255 + 1, 1);
        for (size_t i = 0; i < packet.size() / 255; i++) {
            AppendLittle(&page.bytes, 255, 1);
        }
        AppendLittle(&page.bytes, packet.size() % 255, 1);
        Append(&page.bytes, packet.data(), packet.size());
        pages.push_back(std::move(page));
    };
    Bytes header;
    AppendBig(&header, 0x7F, 1);
    AppendText(&header, "FLAC");
    AppendBig(&header, 0x01000001, 4);
    AppendText(&header, "fLaC");
    AppendBig(&header, stream.information.size(), 4);
    Append(&header, stream.information.data(), stream.information.size());
    add_page(header, 2, 0);
    // An empty comment block, the last one of the header.
    Bytes comment;
    AppendBig(&comment, 0x84000008, 4);
    AppendBig(&comment, 0, 8);
    add_page(comment, 0, 0);
    int64_t granule = 0;
    for (const Bytes& frame : stream.frames) {
        granule = std::min(granule + block_frames, pcm.frames());
        add_page(frame, granule == pcm.frames() ? 4 : 0, granule);
    }
    return JoinOgg(std::move(pages));
}

// -------------------------------------------------------------------------------------------------------------------- MP4

inline Bytes Atom(const char* type, const Bytes& content) {
    Bytes atom;
    AppendBig(&atom, content.size() + 8, 4);
    AppendText(&atom, type);
    Append(&atom, content.data(), content.size());
    return atom;
}

// Adds the delay and the padding as iTunes stores them. The file must have its index at the end.
inline Bytes WithITunesDelays(const Bytes& mp4, int delay, int padding) {
    char text[128];
    std::snprintf(text, sizeof(text), " 00000000 %08X %08X 0000000000000000", static_cast<unsigned>(delay), static_cast<unsigned>(padding));
    const auto text_atom = [](const char* type, uint32_t prefix, int prefix_size, const char* value) {
        Bytes content;
        AppendBig(&content, prefix, prefix_size);
        AppendText(&content, value);
        return Atom(type, content);
    };
    Bytes entry = text_atom("mean", 0, 4, "com.apple.iTunes");
    const Bytes name = text_atom("name", 0, 4, "iTunSMPB");
    Append(&entry, name.data(), name.size());
    Bytes value;
    AppendBig(&value, 1, 4);
    AppendBig(&value, 0, 4);
    AppendText(&value, text);
    const Bytes data = Atom("data", value);
    Append(&entry, data.data(), data.size());
    Bytes handler;
    AppendBig(&handler, 0, 8);
    AppendText(&handler, "mdirappl");
    AppendBig(&handler, 0, 8);
    AppendBig(&handler, 0, 1);
    Bytes meta;
    AppendBig(&meta, 0, 4);
    const Bytes handler_atom = Atom("hdlr", handler);
    const Bytes list = Atom("ilst", Atom("----", entry));
    Append(&meta, handler_atom.data(), handler_atom.size());
    Append(&meta, list.data(), list.size());
    const Bytes user_data = Atom("udta", Atom("meta", meta));
    Bytes file = mp4;
    const auto index = static_cast<size_t>(Find(file, "moov") - 4);
    WriteBig(file.data() + index, ReadBig32(file.data() + index) + static_cast<uint32_t>(user_data.size()), 4);
    Append(&file, user_data.data(), user_data.size());
    return file;
}

// Moves the index from the end of the file in front of the audio.
inline Bytes WithIndexFirst(const Bytes& mp4) {
    const auto index = static_cast<size_t>(Find(mp4, "moov") - 4);
    const auto audio = static_cast<size_t>(Find(mp4, "mdat") - 4);
    Bytes moved(mp4.begin() + static_cast<std::ptrdiff_t>(index), mp4.end());
    const auto table = static_cast<size_t>(Find(moved, "stco"));
    const uint32_t count = ReadBig32(moved.data() + table + 8);
    for (uint32_t i = 0; i < count; i++) {
        uint8_t* entry = moved.data() + table + 12 + 4 * i;
        WriteBig(entry, ReadBig32(entry) + static_cast<uint32_t>(moved.size()), 4);
    }
    Bytes file(mp4.begin(), mp4.begin() + static_cast<std::ptrdiff_t>(audio));
    Append(&file, moved.data(), moved.size());
    file.insert(file.end(), mp4.begin() + static_cast<std::ptrdiff_t>(audio), mp4.begin() + static_cast<std::ptrdiff_t>(index));
    return file;
}

} // namespace fixtures
