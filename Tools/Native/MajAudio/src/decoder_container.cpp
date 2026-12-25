#include "decoder_container.h"

#include <algorithm>
#include <cstdio>
#include <cstring>
#include <deque>
#include <utility>

#include "decoder_codec.h"
#include "decoder_frame_counter.h"
#include "decoder_mpeg.h"
#include "log.h"

namespace maj_audio {
namespace {

constexpr int kIoBufferSize = 32768;
// HE-AAC looks like plain AAC of half the sample rate until a packet with the extension comes. Encoders put it into the first
// packets.
constexpr int kAacProbePackets = 8;
constexpr int kMaximumProbePackets = 64;
constexpr int kMaximumErrors = 64;
// A shorter jump of the time stamps comes from an encoder that rounds them, a longer one from a damaged or restarted clock. What is
// left are lost pages, each of which holds many packets.
constexpr int kMinimumGapMilliseconds = 20;
constexpr int kMaximumGapMilliseconds = 10000;

// Lets FFmpeg read from an input, as a file that starts at the current position.
class InputContext {
public:
    explicit InputContext(Input* input) : input_(input), start_(input->position()) {}
    InputContext(const InputContext&) = delete;
    InputContext& operator=(const InputContext&) = delete;
    ~InputContext();
    bool Open();
    AVIOContext* get() const { return context_; }

private:
    static int Read(void* self, uint8_t* destination, int size);
    static int64_t Seek(void* self, int64_t offset, int origin);

    Input* const input_;
    const int64_t start_;
    AVIOContext* context_ = nullptr;
};

InputContext::~InputContext() {
    if (context_) {
        GetFfmpeg()->av_free(context_->buffer);
        GetFfmpeg()->avio_context_free(&context_);
    }
}

bool InputContext::Open() {
    auto* buffer = static_cast<uint8_t*>(GetFfmpeg()->av_malloc(kIoBufferSize));
    if (!buffer) {
        return false;
    }
    context_ = GetFfmpeg()->avio_alloc_context(buffer, kIoBufferSize, 0, this, Read, nullptr, input_->CanSeek() ? Seek : nullptr);
    if (!context_) {
        GetFfmpeg()->av_free(buffer);
    }
    return context_ != nullptr;
}

int InputContext::Read(void* self, uint8_t* destination, int size) {
    Input* input = static_cast<InputContext*>(self)->input_;
    size_t available = 0;
    const uint8_t* data = input->Peek(1, &available);
    if (available == 0) {
        return AVERROR_EOF;
    }
    const size_t count = std::min(available, static_cast<size_t>(size));
    std::memcpy(destination, data, count);
    input->Skip(count);
    return static_cast<int>(count);
}

int64_t InputContext::Seek(void* self, int64_t offset, int origin) {
    const auto* context = static_cast<InputContext*>(self);
    const int64_t size = context->input_->size() - context->start_;
    switch (origin & ~AVSEEK_FORCE) {
        case AVSEEK_SIZE:
            return size;
        case SEEK_CUR:
            offset += context->input_->position() - context->start_;
            break;
        case SEEK_END:
            offset += size;
            break;
        default:
            break;
    }
    if (offset < 0 || offset > size) {
        return AVERROR(EINVAL);
    }
    context->input_->Seek(context->start_ + offset);
    return offset;
}

struct ContextDeleter {
    void operator()(AVFormatContext* context) const { GetFfmpeg()->avformat_close_input(&context); }
};

// A packet as FFmpeg returns it.
struct DemuxedPacket {
    std::vector<uint8_t> data;
    int64_t pts = AV_NOPTS_VALUE;
    int64_t duration = 0;
    // The frames that FFmpeg would remove at the start and at the end.
    uint32_t skipped = 0;
    uint32_t discarded = 0;
    CodecParametersPointer parameters;
};

class ContainerReader : public PacketReader {
public:
    explicit ContainerReader(Input* input) : io_(input), is_download_(!input->CanSeek()) {}
    MajAudioResult Open(const char* format);

protected:
    bool ReadPacket(Packet* packet) override;

private:
    MajAudioResult OpenFile(const char* format);
    bool SelectStream();
    bool ReadFormatFromHeader();
    MajAudioResult Probe();
    void ApplyDelays();
    bool ReadITunesDelays(int64_t* delay, int64_t* padding) const;
    bool Demux(DemuxedPacket* packet);
    void CopyPacket(DemuxedPacket* packet) const;
    bool NextDemuxed(DemuxedPacket* packet);
    void Restart(CodecParametersPointer parameters, Packet* packet);
    void ApplyTimestamps(const DemuxedPacket& demuxed, Packet* packet);

    // Declared before the context, which uses it until it is closed.
    InputContext io_;
    const bool is_download_;
    std::unique_ptr<AVFormatContext, ContextDeleter> context_;
    PacketPointer packet_;
    AVStream* stream_ = nullptr;
    bool is_ogg_ = false;
    bool ignores_demuxer_delays_ = false;
    std::deque<DemuxedPacket> probed_;
    int32_t packet_length_ = 0;
    FrameCounter counter_;
    bool at_stream_start_ = true;
    int64_t expected_pts_ = AV_NOPTS_VALUE;
};

MajAudioResult ContainerReader::Open(const char* format) {
    packet_.reset(GetFfmpeg()->av_packet_alloc());
    if (!io_.Open() || !packet_) {
        return MAJ_AUDIO_ERROR_MEMORY;
    }
    MajAudioResult result = OpenFile(format);
    if (result == MAJ_AUDIO_OK) {
        result = Probe();
    }
    if (result == MAJ_AUDIO_OK) {
        result = counter_.Open(*format_.parameters, packet_length_);
    }
    if (result == MAJ_AUDIO_OK) {
        ApplyDelays();
    }
    return result;
}

MajAudioResult ContainerReader::OpenFile(const char* format) {
    const FfmpegLibrary& ffmpeg = *GetFfmpeg();
    const AVInputFormat* demuxer = ffmpeg.av_find_input_format(format);
    if (!demuxer) {
        Log(MAJ_AUDIO_LOG_ERROR, "FFmpeg was built without the %s format", format);
        return MAJ_AUDIO_ERROR_NOT_SUPPORTED;
    }
    AVFormatContext* context = ffmpeg.avformat_alloc_context();
    if (!context) {
        return MAJ_AUDIO_ERROR_MEMORY;
    }
    context->pb = io_.get();
    context->flags |= AVFMT_FLAG_CUSTOM_IO;
    // Else FFmpeg reads 32 packets of 16-bit PCM in search of a surround format in disguise before it returns the first one.
    context->max_probe_packets = 0;
    AVDictionary* options = nullptr;
    // Only the MP4 demuxer has this option. BASS ignores the edit list as well.
    ffmpeg.av_dict_set(&options, "ignore_editlist", "1", 0);
    const int result = ffmpeg.avformat_open_input(&context, "", demuxer, &options);
    ffmpeg.av_dict_free(&options);
    if (result < 0) {
        Log(MAJ_AUDIO_LOG_WARNING, "The %s file is damaged", format);
        return MAJ_AUDIO_ERROR_FORMAT;
    }
    context_.reset(context);
    format_.container = format;
    is_ogg_ = format_.container == "ogg";
    if (!SelectStream()) {
        Log(MAJ_AUDIO_LOG_WARNING, "The %s file has no audio that can be decoded", format);
        return MAJ_AUDIO_ERROR_NOT_SUPPORTED;
    }
    return MAJ_AUDIO_OK;
}

// Takes the default audio stream, else the first one. Pictures and videos are no audio streams.
bool ContainerReader::SelectStream() {
    for (unsigned i = 0; i < context_->nb_streams; ++i) {
        AVStream* stream = context_->streams[i];
        stream->discard = AVDISCARD_ALL;
        if (stream->codecpar->codec_type != AVMEDIA_TYPE_AUDIO || !IsSupportedCodec(stream->codecpar->codec_id)) {
            continue;
        }
        const bool is_default = stream->disposition & AV_DISPOSITION_DEFAULT;
        const bool has_default = stream_ && stream_->disposition & AV_DISPOSITION_DEFAULT;
        if (!stream_ || (is_default && !has_default)) {
            stream_ = stream;
        }
    }
    if (stream_) {
        stream_->discard = AVDISCARD_DEFAULT;
    }
    return stream_ != nullptr;
}

// Takes the format from the header where that is reliable, which AAC headers are not. Returns false when only the packets tell it.
bool ContainerReader::ReadFormatFromHeader() {
    constexpr int kStreamInformationSize = 34;
    const AVCodecParameters& parameters = *format_.parameters;
    if (parameters.codec_id == AV_CODEC_ID_AAC || parameters.codec_id == AV_CODEC_ID_AAC_LATM) {
        return false;
    }
    format_.sample_rate = parameters.sample_rate;
    format_.channels = parameters.ch_layout.nb_channels;
    if (parameters.codec_id == AV_CODEC_ID_FLAC && parameters.extradata_size >= kStreamInformationSize) {
        // FFmpeg fills in both only with the first packet, for which it needs ten of them. 20 bits of the sample rate are followed
        // by three with the number of channels minus one.
        const uint8_t* information = parameters.extradata + 10;
        format_.sample_rate = information[0] << 12 | information[1] << 4 | information[2] >> 4;
        format_.channels = (information[2] >> 1 & 7) + 1;
    }
    return format_.sample_rate > 0 && format_.channels > 0;
}

// Decodes the first packets, because many headers do not tell the format that the codec returns, and to reject files without
// anything that decodes. A download that can do without does not wait for them.
MajAudioResult ContainerReader::Probe() {
    format_.parameters = CopyParameters(*stream_->codecpar);
    if (!format_.parameters) {
        return MAJ_AUDIO_ERROR_MEMORY;
    }
    if (is_download_ && ReadFormatFromHeader()) {
        return MAJ_AUDIO_OK;
    }
    format_.sample_rate = 0;
    format_.channels = 0;
    CodecContext codec;
    const MajAudioResult result = codec.Open(*format_.parameters);
    if (result != MAJ_AUDIO_OK) {
        return result;
    }
    const AVCodecID id = format_.parameters->codec_id;
    const int wanted = id == AV_CODEC_ID_AAC || id == AV_CODEC_ID_AAC_LATM ? kAacProbePackets : 1;
    int decoded = 0;
    for (int i = 0; i < kMaximumProbePackets && decoded < wanted; ++i) {
        DemuxedPacket demuxed;
        if (!Demux(&demuxed)) {
            break;
        }
        const AVFrame* frame = codec.Send(demuxed.data.data(), demuxed.data.size()) ? codec.Receive() : nullptr;
        probed_.push_back(std::move(demuxed));
        if (!frame) {
            continue;
        }
        ++decoded;
        if (frame->sample_rate > format_.sample_rate) {
            format_.sample_rate = frame->sample_rate;
            packet_length_ = frame->nb_samples;
        }
        format_.channels = std::max(format_.channels, frame->ch_layout.nb_channels);
    }
    if (decoded == 0) {
        Log(MAJ_AUDIO_LOG_WARNING, "None of the first %d packets can be decoded", static_cast<int>(probed_.size()));
        return MAJ_AUDIO_ERROR_FORMAT;
    }
    return MAJ_AUDIO_OK;
}

// AAC follows BASS on Windows, which decodes it with Media Foundation and is where charts are made. Measured with files of
// afconvert and of FFmpeg, as offsets into everything that the codec returns:
//   ADTS, LC and HE           starts at 0, plays to the end
//   MP4 with iTunSMPB, LC     starts at 2112, ends 416 early               (both numbers from iTunSMPB)
//   MP4 with iTunSMPB, HE     starts at 4224, ends 1376 early              (the same, in samples of half the rate)
//   MP4 without iTunSMPB      starts at 0, plays to the end                (neither the edit list nor the duration count)
// Android and Linux differ because the game loads the BASS_AAC plugin there: it drops the first packet of ADTS files, so they play
// 1024 (LC) or 2048 (HE) samples earlier than on Windows; it starts HE files with iTunSMPB at 2112 and ends them 688 early; and it
// ends MP4 files without iTunSMPB at the duration of the track, 515 samples early in the measured file.
//
// The other codecs of MP4 have no delay of their own except Opus, whose delay FFmpeg reports with the first packet. Everything
// outside of MP4 follows what FFmpeg reports.
void ContainerReader::ApplyDelays() {
    const AVCodecID codec = format_.parameters->codec_id;
    const AVRational output_base { 1, format_.sample_rate };
    if (codec == AV_CODEC_ID_AAC && format_.container == "mov") {
        ignores_demuxer_delays_ = true;
        int64_t delay = 0;
        int64_t padding = 0;
        if (ReadITunesDelays(&delay, &padding)) {
            start_trim_ = GetFfmpeg()->av_rescale_q(delay, stream_->time_base, output_base);
            end_trim_ = GetFfmpeg()->av_rescale_q(padding, stream_->time_base, output_base);
        }
    } else if (codec == AV_CODEC_ID_ALAC) {
        ignores_demuxer_delays_ = true;
    } else if (codec == AV_CODEC_ID_MP3) {
        ignores_demuxer_delays_ = true;
        start_trim_ = kLayer3DecoderDelay;
    }
    if (stream_->duration > 0) {
        const int64_t duration = GetFfmpeg()->av_rescale_q(stream_->duration, stream_->time_base, output_base);
        format_.declared_frames = std::max<int64_t>(0, duration - start_trim_ - end_trim_);
    }
}

// Reads the delay and the padding that iTunes and afconvert store as hexadecimal text.
bool ContainerReader::ReadITunesDelays(int64_t* delay, int64_t* padding) const {
    // No encoder needs more, so larger values are errors.
    constexpr unsigned kLimit = 16384;
    const AVDictionaryEntry* entry = GetFfmpeg()->av_dict_get(context_->metadata, "iTunSMPB", nullptr, 0);
    unsigned values[2] = {};
    const bool has_values = entry && std::sscanf(entry->value, "%*x %x %x", &values[0], &values[1]) == 2;
    if (!has_values || values[0] >= kLimit || values[1] >= kLimit) {
        return false;
    }
    *delay = values[0];
    *padding = values[1];
    return true;
}

// Reads the next packet of the selected stream. Returns false at the end.
bool ContainerReader::Demux(DemuxedPacket* packet) {
    int errors = 0;
    while (errors < kMaximumErrors) {
        const int result = GetFfmpeg()->av_read_frame(context_.get(), packet_.get());
        if (result == AVERROR_EOF) {
            return false;
        }
        const bool is_wanted = result >= 0 && packet_->stream_index == stream_->index;
        if (is_wanted) {
            CopyPacket(packet);
        }
        if (result >= 0) {
            GetFfmpeg()->av_packet_unref(packet_.get());
        }
        if (is_wanted) {
            return true;
        }
        errors += result < 0 ? 1 : 0;
    }
    return false;
}

void ContainerReader::CopyPacket(DemuxedPacket* packet) const {
    if (packet_->size > 0) {
        packet->data.assign(packet_->data, packet_->data + packet_->size);
    }
    packet->pts = packet_->pts;
    packet->duration = packet_->duration;
    size_t size = 0;
    const uint8_t* delays = GetFfmpeg()->av_packet_get_side_data(packet_.get(), AV_PKT_DATA_SKIP_SAMPLES, &size);
    if (delays && size >= 2 * sizeof(uint32_t)) {
        std::memcpy(&packet->skipped, delays, sizeof(uint32_t));
        std::memcpy(&packet->discarded, delays + sizeof(uint32_t), sizeof(uint32_t));
    }
    const uint8_t* extradata = GetFfmpeg()->av_packet_get_side_data(packet_.get(), AV_PKT_DATA_NEW_EXTRADATA, &size);
    if (!extradata || size == 0) {
        return;
    }
    // Copied, not taken from the stream, whose own parameters FFmpeg may have changed already or may never change.
    CodecParametersPointer parameters = CopyParameters(*format_.parameters);
    auto* copy = static_cast<uint8_t*>(GetFfmpeg()->av_mallocz(size + AV_INPUT_BUFFER_PADDING_SIZE));
    if (!parameters || !copy) {
        GetFfmpeg()->av_free(copy);
        return;
    }
    std::memcpy(copy, extradata, size);
    GetFfmpeg()->av_free(parameters->extradata);
    parameters->extradata = copy;
    parameters->extradata_size = static_cast<int>(size);
    packet->parameters = std::move(parameters);
}

bool ContainerReader::NextDemuxed(DemuxedPacket* packet) {
    if (probed_.empty()) {
        return Demux(packet);
    }
    *packet = std::move(probed_.front());
    probed_.pop_front();
    return true;
}

bool ContainerReader::ReadPacket(Packet* packet) {
    DemuxedPacket demuxed;
    if (!NextDemuxed(&demuxed)) {
        return false;
    }
    if (demuxed.parameters) {
        Restart(std::move(demuxed.parameters), packet);
    }
    const AVCodecID codec = format_.parameters->codec_id;
    const bool has_blocks = codec == AV_CODEC_ID_ADPCM_MS || codec == AV_CODEC_ID_ADPCM_IMA_WAV;
    if (has_blocks && format_.parameters->block_align > 0) {
        // BASS does not play an incomplete block at the end of a cut file.
        demuxed.data.resize(demuxed.data.size() - demuxed.data.size() % static_cast<size_t>(format_.parameters->block_align));
    }
    packet->data = std::move(demuxed.data);
    packet->frames = counter_.Count(packet->data.data(), packet->data.size());
    packet->audible = packet->frames;
    if (codec == AV_CODEC_ID_VORBIS && at_stream_start_) {
        // Vorbis windows overlap, so the first packet only prepares the second one.
        start_trim_ = packet->frames;
    }
    if (!ignores_demuxer_delays_) {
        start_trim_ = std::max<int64_t>(start_trim_, demuxed.skipped);
        // BASS removes at most the whole last packet: with a padding of 2660 samples it plays 1024 less.
        packet->audible = static_cast<int32_t>(std::max<int64_t>(0, int64_t { packet->frames } - demuxed.discarded));
    }
    if (is_ogg_) {
        ApplyTimestamps(demuxed, packet);
    }
    at_stream_start_ = false;
    return true;
}

// Continues with the next one of several joined Ogg files, or after a change of the codec parameters.
void ContainerReader::Restart(CodecParametersPointer parameters, Packet* packet) {
    FrameCounter counter;
    if (counter.Open(*parameters, packet_length_) != MAJ_AUDIO_OK) {
        return;
    }
    counter_ = std::move(counter);
    packet->parameters = std::move(parameters);
    at_stream_start_ = true;
    expected_pts_ = AV_NOPTS_VALUE;
}

// Finds lost pages, and the start of a Vorbis stream that was cut out of a longer one. The time stamps of other containers follow
// from their own tables and cannot show a loss.
void ContainerReader::ApplyTimestamps(const DemuxedPacket& demuxed, Packet* packet) {
    if (demuxed.pts == AV_NOPTS_VALUE) {
        expected_pts_ = AV_NOPTS_VALUE;
        return;
    }
    // FFmpeg places the end of a packet right, but not the start of one that follows a longer window.
    const int64_t end = demuxed.pts + demuxed.duration + demuxed.discarded;
    const int64_t start = end - packet->frames;
    if (format_.parameters->codec_id == AV_CODEC_ID_VORBIS && start < 0) {
        start_trim_ = std::max(start_trim_, std::min<int64_t>(-start, packet->frames));
    }
    if (expected_pts_ != AV_NOPTS_VALUE) {
        const int64_t gap = start - expected_pts_;
        const int64_t milliseconds = gap * 1000 / format_.sample_rate;
        packet->gap = milliseconds >= kMinimumGapMilliseconds && milliseconds <= kMaximumGapMilliseconds ? gap : 0;
    }
    expected_pts_ = end;
}

} // namespace

MajAudioResult OpenContainer(Input* input, const char* format, std::unique_ptr<PacketReader>* reader) {
    auto created = std::make_unique<ContainerReader>(input);
    const MajAudioResult result = created->Open(format);
    if (result == MAJ_AUDIO_OK) {
        *reader = std::move(created);
    }
    return result;
}

} // namespace maj_audio
