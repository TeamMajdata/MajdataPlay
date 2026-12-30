// Decodes a file while it is still being downloaded.
#include <algorithm>
#include <memory>
#include <utility>
#include <vector>

#include "decoder_codec.h"
#include "decoder_output.h"
#include "decoder_packets.h"
#include "feed.h"

namespace maj_audio {
namespace {

// Keeps the bytes that were looked at but not consumed.
class FeedInput : public Input {
public:
    explicit FeedInput(std::shared_ptr<FeedQueue> feed) : feed_(std::move(feed)) {}
    const uint8_t* Peek(size_t wanted, size_t* available) override;
    void Skip(size_t size) override;
    bool CanSeek() const override { return false; }
    void Seek(int64_t) override {}
    int64_t position() const override { return position_; }
    int64_t size() const override { return feed_->content_length(); }

private:
    const std::shared_ptr<FeedQueue> feed_;
    std::vector<uint8_t> bytes_;
    // The consumed part of the bytes.
    size_t start_ = 0;
    int64_t position_ = 0;
};

const uint8_t* FeedInput::Peek(size_t wanted, size_t* available) {
    if (bytes_.size() - start_ < wanted) {
        bytes_.erase(bytes_.begin(), bytes_.begin() + static_cast<std::ptrdiff_t>(start_));
        start_ = 0;
    }
    while (bytes_.size() - start_ < wanted && feed_->Read(&bytes_)) {
    }
    *available = bytes_.size() - start_;
    return bytes_.data() + start_;
}

void FeedInput::Skip(size_t size) {
    while (size > 0) {
        size_t available = 0;
        Peek(1, &available);
        const size_t skipped = std::min(size, available);
        if (skipped == 0) {
            return;
        }
        start_ += skipped;
        position_ += static_cast<int64_t>(skipped);
        size -= skipped;
    }
}

class FeedDecoder : public Decoder {
public:
    explicit FeedDecoder(const std::shared_ptr<FeedQueue>& feed) : input_(feed) {}
    MajAudioResult Open(int32_t* sample_rate, int32_t* channels, MajAudioTrackInfo* info);
    int32_t Read(float* destination, int32_t frames) override;
    MajAudioResult Seek(int64_t) override { return MAJ_AUDIO_ERROR_NOT_SUPPORTED; }

private:
    bool DecodeNext();
    MajAudioResult CreateCodec(const AVCodecParameters& parameters);

    FeedInput input_;
    std::unique_ptr<PacketReader> reader_;
    std::unique_ptr<PacketDecoder> codec_;
    int32_t sample_rate_ = 0;
    int32_t channels_ = 0;
    Packet packet_;
    // The silence in front of the samples, and the samples from the next one to play on.
    int64_t gap_ = 0;
    std::vector<float> samples_;
    size_t next_sample_ = 0;
    size_t end_ = 0;
};

MajAudioResult FeedDecoder::Open(int32_t* sample_rate, int32_t* channels, MajAudioTrackInfo* info) {
    MajAudioResult result = OpenPackets(&input_, &reader_);
    if (result == MAJ_AUDIO_OK) {
        result = DescribeFormat(reader_->format(), info);
    }
    if (result == MAJ_AUDIO_OK) {
        result = ResolveOutputFormat(*info, sample_rate, channels);
    }
    if (result != MAJ_AUDIO_OK) {
        return result;
    }
    SetLength(reader_->format().declared_frames, info);
    sample_rate_ = info->sample_rate;
    channels_ = *channels;
    return CreateCodec(*reader_->format().parameters);
}

MajAudioResult FeedDecoder::CreateCodec(const AVCodecParameters& parameters) {
    codec_.reset();
    return PacketDecoder::Create(parameters, sample_rate_, channels_, &codec_);
}

int32_t FeedDecoder::Read(float* destination, int32_t frames) {
    const auto channels = static_cast<size_t>(channels_);
    int32_t written = 0;
    while (written < frames) {
        float* const output = destination + static_cast<size_t>(written) * channels;
        const auto wanted = static_cast<size_t>(frames - written);
        if (gap_ > 0) {
            const size_t count = std::min(wanted, static_cast<size_t>(gap_));
            std::fill_n(output, count * channels, 0.0f);
            gap_ -= static_cast<int64_t>(count);
            written += static_cast<int32_t>(count);
        } else if (next_sample_ < end_) {
            const size_t count = std::min(wanted, (end_ - next_sample_) / channels);
            std::copy_n(samples_.data() + next_sample_, count * channels, output);
            next_sample_ += count * channels;
            written += static_cast<int32_t>(count);
        } else if (!DecodeNext()) {
            break;
        }
    }
    return written;
}

bool FeedDecoder::DecodeNext() {
    if (!codec_ || !reader_->Next(&packet_)) {
        return false;
    }
    if (packet_.parameters && CreateCodec(*packet_.parameters) != MAJ_AUDIO_OK) {
        return false;
    }
    const auto channels = static_cast<size_t>(channels_);
    samples_.resize(static_cast<size_t>(packet_.frames) * channels);
    codec_->Decode(packet_.data.data(), packet_.data.size(), samples_.data(), packet_.frames);
    gap_ = packet_.gap;
    next_sample_ = static_cast<size_t>(packet_.lead) * channels;
    end_ = next_sample_ + static_cast<size_t>(packet_.audible) * channels;
    return true;
}

} // namespace

MajAudioResult Feed::CreateDecoder(const std::shared_ptr<Feed>& feed, int32_t sample_rate, int32_t channels,
                                   MajAudioTrackInfo* info, std::unique_ptr<Decoder>* decoder) {
    // Feed::Create makes no other kind of feed.
    const auto queue = std::static_pointer_cast<FeedQueue>(feed);
    auto source = std::make_unique<FeedDecoder>(queue);
    MajAudioTrackInfo opened;
    MajAudioResult result = source->Open(&sample_rate, &channels, &opened);
    if (result == MAJ_AUDIO_OK) {
        result = ConvertSampleRate(std::move(source), opened.sample_rate, sample_rate, channels, decoder);
    }
    if (result != MAJ_AUDIO_OK) {
        const bool was_aborted = queue->aborted();
        // The bytes that were read are gone, so nobody can read the rest. This tells the writer.
        queue->Abort();
        return was_aborted ? MAJ_AUDIO_ERROR_UNAVAILABLE : result;
    }
    *info = opened;
    return MAJ_AUDIO_OK;
}

} // namespace maj_audio
