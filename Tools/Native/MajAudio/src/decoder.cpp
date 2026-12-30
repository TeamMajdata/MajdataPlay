#include "decoder.h"

#include <utility>

#include "decoder_resampler.h"
#include "decoder_track.h"

namespace maj_audio {

MajAudioResult Track::Open(const void* data, size_t size, std::shared_ptr<Track>* track) {
    if (!data || size == 0) {
        return MAJ_AUDIO_ERROR_ARGUMENT;
    }
    auto created = std::make_shared<PacketTrack>();
    const MajAudioResult result = created->Load(data, size);
    if (result == MAJ_AUDIO_OK) {
        *track = std::move(created);
    }
    return result;
}

int64_t Track::FrameCountAt(int32_t sample_rate) const {
    return sample_rate > 0 ? ScaleFrames(info_.frame_count, info_.sample_rate, sample_rate) : info_.frame_count;
}

} // namespace maj_audio
