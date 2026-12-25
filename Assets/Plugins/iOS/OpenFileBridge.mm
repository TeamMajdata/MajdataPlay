#import <Foundation/Foundation.h>
#import <UIKit/UIKit.h>
#if defined(GODOT_IOS)
@interface MajdataOpenFileBridge : NSObject <UIApplicationDelegate, UIWindowSceneDelegate>
@end

@implementation MajdataOpenFileBridge

- (void)scene:(UIScene *)scene willConnectToSession:(UISceneSession *)session options:(UISceneConnectionOptions *)options
{
    [self scene:scene openURLContexts:options.URLContexts];
}

- (void)scene:(UIScene *)scene openURLContexts:(NSSet<UIOpenURLContext *> *)contexts
{
    for (UIOpenURLContext *context in contexts) {
        [self application:UIApplication.sharedApplication openURL:context.URL options:@{}];
    }
}
#else
#import "UnityAppController.h"
#import "UnityInterface.h"

@interface OpenFileBridge : UnityAppController
@end

@implementation OpenFileBridge
#endif

- (BOOL)application:(UIApplication*)app
            openURL:(NSURL*)url
            options:(NSDictionary<UIApplicationOpenURLOptionsKey,id>*)options
{
#if defined(GODOT_IOS)
    if (!url.isFileURL) return NO;
#else
    if (!url) return [super application:app openURL:url options:options];
#endif

    NSString* ext = url.pathExtension.lowercaseString ?: @"";
    if (!([ext isEqualToString:@"zip"] || [ext isEqualToString:@"adx"])) {
#if defined(GODOT_IOS)
        return NO;
#else
        return [super application:app openURL:url options:options];
#endif
    }

    BOOL needStop = NO;
    if (url.isFileURL) {
        if ([url startAccessingSecurityScopedResource]) {
            needStop = YES;
        }
    }

    
    NSString* tempDir = [NSTemporaryDirectory() stringByAppendingPathComponent:@"maicharts_inbox"];
#if defined(GODOT_IOS)
    // Two providers may send the same file name before the player has started.
    tempDir = [tempDir stringByAppendingPathComponent:NSUUID.UUID.UUIDString];
#endif
    [[NSFileManager defaultManager] createDirectoryAtPath:tempDir
                              withIntermediateDirectories:YES
                                               attributes:nil
                                                    error:nil];

    NSString* fileName = url.lastPathComponent;
    NSString* destPath = [tempDir stringByAppendingPathComponent:fileName];

    NSError* err = nil;
    [[NSFileManager defaultManager] removeItemAtPath:destPath error:nil];

    if (![[NSFileManager defaultManager] copyItemAtURL:url
                                                 toURL:[NSURL fileURLWithPath:destPath]
                                                 error:&err]) {
        NSLog(@"[OpenFileBridge] copy failed: %@", err);
        if (needStop) [url stopAccessingSecurityScopedResource];
        return YES;
    }

    if (needStop) 
    {
        [url stopAccessingSecurityScopedResource];
    }
#if defined(GODOT_IOS)
    MajdataQueueChart(destPath);
#else
    UnitySendMessage("GameManager", "IOS_OnFileOpen", destPath.UTF8String);
#endif
    return YES;
}

@end

#if !defined(GODOT_IOS)
IMPL_APP_CONTROLLER_SUBCLASS(OpenFileBridge)
#endif
