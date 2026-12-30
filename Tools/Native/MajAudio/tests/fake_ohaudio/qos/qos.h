// The part of the OpenHarmony QoS interface that output_ohaudio.cpp uses.
#pragma once

extern "C" {
typedef enum QoS_Level { QOS_USER_INITIATED = 3 } QoS_Level;
int OH_QoS_SetThreadQoS(QoS_Level);
}
