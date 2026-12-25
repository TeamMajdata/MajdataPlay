// SPDX-License-Identifier: GPL-3.0-only
#import <UIKit/UIKit.h>

// Godot 4.8 forwards application and scene delegate messages to registered services.
@interface GDTAppDelegate : UIResponder
+ (void)addService:(id<UIApplicationDelegate, UIWindowSceneDelegate>)service;
@end

// The category loads after the delegate's own +load initializes its registry.
@implementation GDTAppDelegate (MajdataChartImports)
+ (void)load
{
    id service = [NSClassFromString(@"MajdataOpenFileBridge") new];
    if (service) {
        [self addService:service];
    } else {
        NSLog(@"[ChartImporter] The iOS file bridge did not load.");
    }
}
@end
