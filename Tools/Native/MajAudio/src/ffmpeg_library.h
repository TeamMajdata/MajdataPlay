// The FFmpeg libraries that the game ships, loaded at run time because other parts of the game own them.
#pragma once

#include <memory>

extern "C" {
#include <libavcodec/avcodec.h>
#include <libavcodec/vorbis_parser.h>
#include <libavformat/avformat.h>
#include <libavutil/channel_layout.h>
#include <libavutil/dict.h>
#include <libavutil/error.h>
#include <libavutil/mem.h>
#include <libavutil/opt.h>
#include <libswresample/swresample.h>
}

namespace maj_audio {

#define MAJ_AUDIO_AVUTIL_FUNCTIONS(X) \
    X(av_channel_layout_default)      \
    X(av_dict_free)                   \
    X(av_dict_get)                    \
    X(av_dict_set)                    \
    X(av_frame_alloc)                 \
    X(av_frame_free)                  \
    X(av_free)                        \
    X(av_malloc)                      \
    X(av_mallocz)                     \
    X(av_opt_set_double)              \
    X(av_rescale_q)

#define MAJ_AUDIO_SWRESAMPLE_FUNCTIONS(X) \
    X(swr_alloc_set_opts2)                \
    X(swr_convert)                        \
    X(swr_free)                           \
    X(swr_init)

#define MAJ_AUDIO_AVCODEC_FUNCTIONS(X) \
    X(av_get_audio_frame_duration2)    \
    X(av_packet_alloc)                 \
    X(av_packet_free)                  \
    X(av_packet_get_side_data)         \
    X(av_packet_unref)                 \
    X(av_vorbis_parse_frame)           \
    X(av_vorbis_parse_free)            \
    X(av_vorbis_parse_init)            \
    X(avcodec_alloc_context3)          \
    X(avcodec_find_decoder)            \
    X(avcodec_find_decoder_by_name)    \
    X(avcodec_free_context)            \
    X(avcodec_get_name)                \
    X(avcodec_open2)                   \
    X(avcodec_parameters_alloc)        \
    X(avcodec_parameters_copy)         \
    X(avcodec_parameters_free)         \
    X(avcodec_parameters_to_context)   \
    X(avcodec_receive_frame)           \
    X(avcodec_send_packet)

#define MAJ_AUDIO_AVFORMAT_FUNCTIONS(X) \
    X(av_find_input_format)             \
    X(av_read_frame)                    \
    X(avformat_alloc_context)           \
    X(avformat_close_input)             \
    X(avformat_open_input)              \
    X(avio_alloc_context)               \
    X(avio_context_free)

struct FfmpegLibrary {
#define MAJ_AUDIO_DECLARE_FUNCTION(name) decltype(&::name) name = nullptr;
    MAJ_AUDIO_AVUTIL_FUNCTIONS(MAJ_AUDIO_DECLARE_FUNCTION)
    MAJ_AUDIO_SWRESAMPLE_FUNCTIONS(MAJ_AUDIO_DECLARE_FUNCTION)
    MAJ_AUDIO_AVCODEC_FUNCTIONS(MAJ_AUDIO_DECLARE_FUNCTION)
    MAJ_AUDIO_AVFORMAT_FUNCTIONS(MAJ_AUDIO_DECLARE_FUNCTION)
#undef MAJ_AUDIO_DECLARE_FUNCTION
};

// Loads the libraries on the first call, from any thread. Null when one is missing or has another major version than the headers;
// the log says which. Everything below needs a loaded library.
const FfmpegLibrary* GetFfmpeg();

struct FfmpegDeleter {
    void operator()(AVPacket* packet) const { GetFfmpeg()->av_packet_free(&packet); }
    void operator()(AVFrame* frame) const { GetFfmpeg()->av_frame_free(&frame); }
    void operator()(AVCodecContext* context) const { GetFfmpeg()->avcodec_free_context(&context); }
    void operator()(AVCodecParameters* parameters) const { GetFfmpeg()->avcodec_parameters_free(&parameters); }
    void operator()(AVVorbisParseContext* context) const { GetFfmpeg()->av_vorbis_parse_free(&context); }
    void operator()(SwrContext* context) const { GetFfmpeg()->swr_free(&context); }
};

using PacketPointer = std::unique_ptr<AVPacket, FfmpegDeleter>;
using FramePointer = std::unique_ptr<AVFrame, FfmpegDeleter>;
using CodecContextPointer = std::unique_ptr<AVCodecContext, FfmpegDeleter>;
using CodecParametersPointer = std::unique_ptr<AVCodecParameters, FfmpegDeleter>;
using VorbisParserPointer = std::unique_ptr<AVVorbisParseContext, FfmpegDeleter>;
using ResamplerPointer = std::unique_ptr<SwrContext, FfmpegDeleter>;

// Null when there is not enough memory.
CodecParametersPointer CopyParameters(const AVCodecParameters& source);

} // namespace maj_audio
