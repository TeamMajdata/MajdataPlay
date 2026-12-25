// See native_audiorenderer.h in this directory.
#pragma once

#include "native_audiorenderer.h"

extern "C" {

OH_AudioStream_Result OH_AudioStreamBuilder_Create(OH_AudioStreamBuilder**, OH_AudioStream_Type);
OH_AudioStream_Result OH_AudioStreamBuilder_Destroy(OH_AudioStreamBuilder*);
OH_AudioStream_Result OH_AudioStreamBuilder_SetSamplingRate(OH_AudioStreamBuilder*, int32_t);
OH_AudioStream_Result OH_AudioStreamBuilder_SetChannelCount(OH_AudioStreamBuilder*, int32_t);
OH_AudioStream_Result OH_AudioStreamBuilder_SetSampleFormat(OH_AudioStreamBuilder*, OH_AudioStream_SampleFormat);
OH_AudioStream_Result OH_AudioStreamBuilder_SetEncodingType(OH_AudioStreamBuilder*, OH_AudioStream_EncodingType);
OH_AudioStream_Result OH_AudioStreamBuilder_SetRendererInfo(OH_AudioStreamBuilder*, OH_AudioStream_Usage);
OH_AudioStream_Result OH_AudioStreamBuilder_SetLatencyMode(OH_AudioStreamBuilder*, OH_AudioStream_LatencyMode);
OH_AudioStream_Result OH_AudioStreamBuilder_SetFrameSizeInCallback(OH_AudioStreamBuilder*, int32_t);
OH_AudioStream_Result OH_AudioStreamBuilder_SetRendererCallback(OH_AudioStreamBuilder*, OH_AudioRenderer_Callbacks, void*);
OH_AudioStream_Result OH_AudioStreamBuilder_SetRendererWriteDataCallback(OH_AudioStreamBuilder*, OH_AudioRenderer_OnWriteDataCallback,
                                                                         void*);
OH_AudioStream_Result OH_AudioStreamBuilder_SetRendererInterruptCallback(OH_AudioStreamBuilder*, OH_AudioRenderer_OnInterruptCallback,
                                                                         void*);
OH_AudioStream_Result OH_AudioStreamBuilder_SetRendererErrorCallback(OH_AudioStreamBuilder*, OH_AudioRenderer_OnErrorCallback, void*);
OH_AudioStream_Result OH_AudioStreamBuilder_SetRendererOutputDeviceChangeCallback(OH_AudioStreamBuilder*,
                                                                                  OH_AudioRenderer_OutputDeviceChangeCallback, void*);
OH_AudioStream_Result OH_AudioStreamBuilder_SetRendererFastStatusChangeCallback(OH_AudioStreamBuilder*,
                                                                                OH_AudioRenderer_OnFastStatusChange, void*);
OH_AudioStream_Result OH_AudioStreamBuilder_GenerateRenderer(OH_AudioStreamBuilder*, OH_AudioRenderer**);
}
