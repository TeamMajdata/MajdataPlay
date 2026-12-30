// The part of OHAudio that output_ohaudio.cpp uses, declared for the simulated library of the host test.
// Names, types and values follow the public documentation of OpenHarmony.
#pragma once

#include <cstdint>
#include <ctime>

extern "C" {

typedef enum {
    AUDIOSTREAM_SUCCESS = 0,
    AUDIOSTREAM_ERROR_INVALID_PARAM = 1,
    AUDIOSTREAM_ERROR_ILLEGAL_STATE = 2,
    AUDIOSTREAM_ERROR_SYSTEM = 3
} OH_AudioStream_Result;
typedef enum { AUDIOSTREAM_TYPE_RENDERER = 1 } OH_AudioStream_Type;
typedef enum { AUDIOSTREAM_SAMPLE_S16LE = 1, AUDIOSTREAM_SAMPLE_F32LE = 4 } OH_AudioStream_SampleFormat;
typedef enum { AUDIOSTREAM_ENCODING_TYPE_RAW = 0 } OH_AudioStream_EncodingType;
typedef enum { AUDIOSTREAM_USAGE_GAME = 11 } OH_AudioStream_Usage;
typedef enum { AUDIOSTREAM_LATENCY_MODE_NORMAL = 0, AUDIOSTREAM_LATENCY_MODE_FAST = 1 } OH_AudioStream_LatencyMode;
typedef enum { AUDIOSTREAM_EVENT_ROUTING_CHANGED = 0 } OH_AudioStream_Event;
typedef enum { AUDIOSTREAM_INTERRUPT_FORCE = 0, AUDIOSTREAM_INTERRUPT_SHARE = 1 } OH_AudioInterrupt_ForceType;
typedef enum {
    AUDIOSTREAM_INTERRUPT_HINT_RESUME = 1,
    AUDIOSTREAM_INTERRUPT_HINT_PAUSE = 2,
    AUDIOSTREAM_INTERRUPT_HINT_STOP = 3
} OH_AudioInterrupt_Hint;
typedef enum { AUDIOSTREAM_FASTSTATUS_NORMAL = 0, AUDIOSTREAM_FASTSTATUS_FAST = 1 } OH_AudioStream_FastStatus;
typedef enum { REASON_NEW_DEVICE_AVAILABLE = 1 } OH_AudioStream_DeviceChangeReason;
typedef enum { AUDIO_DATA_CALLBACK_RESULT_VALID = 0 } OH_AudioData_Callback_Result;
typedef enum { AUDIOSTREAM_LATENCY_TYPE_ALL = 0, AUDIOSTREAM_LATENCY_TYPE_HARDWARE = 2 } OH_AudioStream_LatencyType;

typedef struct OH_AudioStreamBuilderStruct OH_AudioStreamBuilder;
typedef struct OH_AudioRendererStruct OH_AudioRenderer;

typedef struct OH_AudioRenderer_Callbacks_Struct {
    int32_t (*OH_AudioRenderer_OnWriteData)(OH_AudioRenderer*, void*, void*, int32_t);
    int32_t (*OH_AudioRenderer_OnStreamEvent)(OH_AudioRenderer*, void*, OH_AudioStream_Event);
    int32_t (*OH_AudioRenderer_OnInterruptEvent)(OH_AudioRenderer*, void*, OH_AudioInterrupt_ForceType, OH_AudioInterrupt_Hint);
    int32_t (*OH_AudioRenderer_OnError)(OH_AudioRenderer*, void*, OH_AudioStream_Result);
} OH_AudioRenderer_Callbacks;

typedef OH_AudioData_Callback_Result (*OH_AudioRenderer_OnWriteDataCallback)(OH_AudioRenderer*, void*, void*, int32_t);
typedef void (*OH_AudioRenderer_OnInterruptCallback)(OH_AudioRenderer*, void*, OH_AudioInterrupt_ForceType, OH_AudioInterrupt_Hint);
typedef void (*OH_AudioRenderer_OnErrorCallback)(OH_AudioRenderer*, void*, OH_AudioStream_Result);
typedef void (*OH_AudioRenderer_OutputDeviceChangeCallback)(OH_AudioRenderer*, void*, OH_AudioStream_DeviceChangeReason);
typedef void (*OH_AudioRenderer_OnFastStatusChange)(OH_AudioRenderer*, void*, OH_AudioStream_FastStatus);

OH_AudioStream_Result OH_AudioRenderer_Start(OH_AudioRenderer*);
OH_AudioStream_Result OH_AudioRenderer_Stop(OH_AudioRenderer*);
OH_AudioStream_Result OH_AudioRenderer_Release(OH_AudioRenderer*);
OH_AudioStream_Result OH_AudioRenderer_GetLatencyMode(OH_AudioRenderer*, OH_AudioStream_LatencyMode*);
OH_AudioStream_Result OH_AudioRenderer_GetFrameSizeInCallback(OH_AudioRenderer*, int32_t*);
OH_AudioStream_Result OH_AudioRenderer_GetUnderflowCount(OH_AudioRenderer*, uint32_t*);
OH_AudioStream_Result OH_AudioRenderer_GetTimestamp(OH_AudioRenderer*, clockid_t, int64_t*, int64_t*);
OH_AudioStream_Result OH_AudioRenderer_GetAudioTimestampInfo(OH_AudioRenderer*, int64_t*, int64_t*);
OH_AudioStream_Result OH_AudioRenderer_GetFastStatus(OH_AudioRenderer*, OH_AudioStream_FastStatus*);
OH_AudioStream_Result OH_AudioRenderer_GetLatency(OH_AudioRenderer*, OH_AudioStream_LatencyType, int32_t*);
}
