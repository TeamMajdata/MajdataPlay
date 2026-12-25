// Loaded into the test copy of the macOS editor. Godot 4.8 always registers itself as a regular
// application and activates it, which would take the keyboard focus from the desktop.
#import <AppKit/AppKit.h>
#import <objc/runtime.h>

static void (*set_policy)(id, SEL, NSApplicationActivationPolicy);

static void keep_accessory(id self, SEL command, NSApplicationActivationPolicy policy) {
    set_policy(self, command, NSApplicationActivationPolicyAccessory);
}

static void ignore_activation(id self, SEL command) {
}

static void ignore_forced_activation(id self, SEL command, BOOL force) {
}

static IMP replace(Class type, SEL selector, IMP implementation) {
    Method method = class_getInstanceMethod(type, selector);
    if (method == NULL) {
        return NULL;
    }
    return method_setImplementation(method, implementation);
}

__attribute__((constructor)) static void stay_in_background(void) {
    Class application = objc_getClass("GodotApplication");
    if (application == Nil) {
        // The variable is inherited by the processes that the editor starts.
        return;
    }
    IMP policy = replace(NSApplication.class, @selector(setActivationPolicy:), (IMP)keep_accessory);
    set_policy = (void (*)(id, SEL, NSApplicationActivationPolicy))policy;
    replace(NSApplication.class, @selector(activateIgnoringOtherApps:), (IMP)ignore_forced_activation);
    replace(NSApplication.class, @selector(activate), (IMP)ignore_activation);
    replace(application, sel_registerName("activateApplication"), (IMP)ignore_activation);
}
