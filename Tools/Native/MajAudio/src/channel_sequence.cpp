#include "channel_sequence.h"

#include <algorithm>
#include <cmath>
#include <cstring>
#include <new>
#include <utility>

namespace maj_audio {

SequenceChannel::SequenceChannel(std::vector<Part> parts, int32_t pre_roll, int64_t frame_count)
    : MemoryChannel(pre_roll, frame_count), parts_(std::move(parts)) {}

bool SequenceChannel::CopyClip(const MajAudioClip& clip, SampleBuffer* samples) {
    if (!samples->Resize(clip.frames)) {
        return false;
    }
    if (clip.frames > 0) {
        std::memcpy(samples->data(), clip.samples, sizeof(float) * static_cast<size_t>(clip.frames) * clip.channels);
    }
    if (clip.channels == 1) {
        DuplicateMono(samples->data(), clip.frames);
    }
    return true;
}

void SequenceChannel::ResolveOverlaps(Part* part, int64_t frame_count) {
    std::vector<Onset>& onsets = part->onsets;
    std::stable_sort(onsets.begin(), onsets.end(), [](const Onset& a, const Onset& b) { return a.start < b.start; });
    for (size_t i = 0; i < onsets.size(); ++i) {
        const int64_t limit = i + 1 < onsets.size() ? onsets[i + 1].start : frame_count;
        onsets[i].end = std::min(onsets[i].start + part->samples.frames(), limit);
    }
}

MajAudioResult SequenceChannel::Create(const MajAudioSequenceConfig& config, int32_t pre_roll, std::unique_ptr<Channel>* channel) {
    if (config.clip_count < 0 || (config.clip_count > 0 && !config.clips) || config.event_count < 0
        || (config.event_count > 0 && !config.events) || config.frame_count < 0) {
        return MAJ_AUDIO_ERROR_ARGUMENT;
    }
    std::vector<Part> parts(static_cast<size_t>(config.clip_count));
    for (size_t i = 0; i < parts.size(); ++i) {
        const MajAudioClip& clip = config.clips[i];
        if (clip.frames < 0 || (clip.frames > 0 && !clip.samples) || (clip.channels != 1 && clip.channels != 2)) {
            return MAJ_AUDIO_ERROR_ARGUMENT;
        }
        if (!CopyClip(clip, &parts[i].samples)) {
            return MAJ_AUDIO_ERROR_MEMORY;
        }
    }
    for (int32_t i = 0; i < config.event_count; ++i) {
        const MajAudioSequenceEvent& event = config.events[i];
        if (event.clip < 0 || event.clip >= config.clip_count || !std::isfinite(event.volume)) {
            return MAJ_AUDIO_ERROR_ARGUMENT;
        }
        if (event.frame < config.frame_count) {
            parts[static_cast<size_t>(event.clip)].onsets.push_back({ std::max<int64_t>(event.frame, 0), 0, event.volume });
        }
    }
    for (Part& part : parts) {
        ResolveOverlaps(&part, config.frame_count);
    }
    channel->reset(new (std::nothrow) SequenceChannel(std::move(parts), pre_roll, config.frame_count));
    return *channel ? MAJ_AUDIO_OK : MAJ_AUDIO_ERROR_MEMORY;
}

void SequenceChannel::SeekContent(int64_t frame) {
    for (Part& part : parts_) {
        const auto after = std::partition_point(part.onsets.begin(), part.onsets.end(),
                                                [frame](const Onset& onset) { return onset.end <= frame; });
        part.cursor = static_cast<size_t>(after - part.onsets.begin());
    }
}

void SequenceChannel::MixContent(float* destination, int64_t frame, int32_t frames, const GainRamp& gain, int32_t gain_offset) {
    const int64_t range_end = frame + frames;
    for (Part& part : parts_) {
        while (part.cursor < part.onsets.size() && part.onsets[part.cursor].end <= frame) {
            ++part.cursor;
        }
        for (size_t i = part.cursor; i < part.onsets.size() && part.onsets[i].start < range_end; ++i) {
            const Onset& onset = part.onsets[i];
            const int64_t from = std::max(onset.start, frame);
            const int64_t to = std::min(onset.end, range_end);
            if (from < to) {
                const auto offset = static_cast<int32_t>(from - frame);
                gain.Mix(destination + kStereo * offset, part.samples.data() + kStereo * (from - onset.start),
                         static_cast<int32_t>(to - from), gain_offset + offset, onset.volume);
            }
        }
    }
}

} // namespace maj_audio
