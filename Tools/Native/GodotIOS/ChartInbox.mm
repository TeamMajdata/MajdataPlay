// SPDX-License-Identifier: GPL-3.0-only
#import <Foundation/Foundation.h>
#include <string.h>

// The native delegate can receive URLs before the managed player has entered Init.
static NSMutableArray<NSString *> *inbox;

static void MajdataQueueChart(NSString *path);

// The bridge keeps the original security-scoped URL handling and staging rules.
#define GODOT_IOS 1
#import "../../../Assets/Plugins/iOS/OpenFileBridge.mm"

static void MajdataQueueChart(NSString *path)
{
    @synchronized ([MajdataOpenFileBridge class]) {
        if (!inbox) {
            inbox = [NSMutableArray new];
        }
        [inbox addObject:path];
    }
}

// The caller owns the returned C string. No Objective-C pointer escapes this call.
extern "C" char *majdata_take_chart()
{
    @synchronized ([MajdataOpenFileBridge class]) {
        NSString *path = inbox.firstObject;
        if (!path) {
            return nullptr;
        }
        char *copy = strdup(path.fileSystemRepresentation);
        if (copy) {
            [inbox removeObjectAtIndex:0];
        }
        return copy;
    }
}
