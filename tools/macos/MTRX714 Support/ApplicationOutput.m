#import <AVFAudio/AVFAudio.h>
#import <AudioUnit/AudioUnit.h>
#import <CoreAudio/CoreAudio.h>
#import <objc/runtime.h>
#import <dlfcn.h>
#import <stdio.h>
#import <string.h>

// Changing the output AudioUnit posts one configuration notification.
// Wwise would rebuild the engine in response and repeat the same change.
static char pendingDeviceChange;
static void (*originalPostNamed)(NSNotificationCenter *, SEL, NSNotificationName, id, NSDictionary *);
static void (*originalPost)(NSNotificationCenter *, SEL, NSNotification *);

static BOOL consumeInitialDeviceChange(NSNotificationName name, id object) {
    if (![name isEqualToString:AVAudioEngineConfigurationChangeNotification] || !object) return NO;
    @synchronized (object) {
        NSNumber *deadline = objc_getAssociatedObject(object, &pendingDeviceChange);
        if (!deadline) return NO;
        objc_setAssociatedObject(object, &pendingDeviceChange, nil, OBJC_ASSOCIATION_RETAIN);
        return NSProcessInfo.processInfo.systemUptime <= deadline.doubleValue;
    }
}

static void postNamed(NSNotificationCenter *center, SEL command, NSNotificationName name, id object, NSDictionary *details) {
    if (!consumeInitialDeviceChange(name, object)) originalPostNamed(center, command, name, object, details);
}

static void post(NSNotificationCenter *center, SEL command, NSNotification *notification) {
    if (!consumeInitialDeviceChange(notification.name, notification.object)) originalPost(center, command, notification);
}

static AVAudioOutputNode *(*originalOutputNode)(AVAudioEngine *, SEL);

static AudioDeviceID deviceForUID(CFStringRef uid) {
    AudioDeviceID device = kAudioObjectUnknown;
    AudioValueTranslation translation = {&uid, sizeof(uid), &device, sizeof(device)};
    AudioObjectPropertyAddress property = {
        kAudioHardwarePropertyDeviceForUID, kAudioObjectPropertyScopeGlobal, kAudioObjectPropertyElementMain
    };
    UInt32 size = sizeof(translation);
    if (AudioObjectGetPropertyData(kAudioObjectSystemObject, &property, 0, NULL, &size, &translation)) return kAudioObjectUnknown;
    return device;
}

// Pass-Thru uses the virtual device's input side before monitoring to MTRX.
static void unmutePassThrough(AudioDeviceID device) {
    AudioObjectPropertyAddress property = {
        kAudioDevicePropertyMute, kAudioDevicePropertyScopeInput, kAudioObjectPropertyElementMain
    };
    UInt32 muted = 0;
    UInt32 size = sizeof(muted);
    OSStatus status = AudioObjectGetPropertyData(device, &property, 0, NULL, &size, &muted);
    if (status || !muted) return;

    muted = 0;
    status = AudioObjectSetPropertyData(device, &property, 0, NULL, sizeof(muted), &muted);
    fprintf(stderr, "MTRX714: Loopback input unmute status %d\n", status);
}

static AVAudioOutputNode *applicationOutputNode(AVAudioEngine *engine, SEL command) {
    AVAudioOutputNode *node = originalOutputNode(engine, command);
    Dl_info info;
    if (!dladdr(__builtin_return_address(0), &info) || !info.dli_fname ||
        !strstr(info.dli_fname, "/AkUnitySoundEngine.bundle/")) return node;
    AudioUnit unit = node.audioUnit;
    if (!unit) return node;
    AudioDeviceID target = deviceForUID(CFSTR("com.rogueamoeba.Loopback::7BB29321-8061-4003-B613-166A9F5E5EC5"));
    if (!target) {
        fprintf(stderr, "MTRX714: the Lab714 7.1.4 Test output is unavailable. Check Loopback.\n");
        return node;
    }
    AudioDeviceID active = kAudioObjectUnknown;
    UInt32 size = sizeof(active);
    OSStatus status = AudioUnitGetProperty(unit, kAudioOutputUnitProperty_CurrentDevice, kAudioUnitScope_Global, 0, &active, &size);
    if (status || active == target) return node;
    unmutePassThrough(target);
    objc_setAssociatedObject(engine, &pendingDeviceChange, @(NSProcessInfo.processInfo.systemUptime + 3), OBJC_ASSOCIATION_RETAIN);
    status = AudioUnitSetProperty(unit, kAudioOutputUnitProperty_CurrentDevice, kAudioUnitScope_Global, 0, &target, sizeof(target));
    if (status) objc_setAssociatedObject(engine, &pendingDeviceChange, nil, OBJC_ASSOCIATION_RETAIN);
    fprintf(stderr, "MTRX714 app-only output %u -> %u, status %d\n", active, target, status);
    return node;
}

__attribute__((constructor))
static void installOutputSelection(void) {
    Method method = class_getInstanceMethod(objc_getClass("AVAudioEngine"), @selector(outputNode));
    if (!method) return;
    Method named = class_getInstanceMethod(NSNotificationCenter.class, @selector(postNotificationName:object:userInfo:));
    Method plain = class_getInstanceMethod(NSNotificationCenter.class, @selector(postNotification:));
    if (!named || !plain) return;
    originalPostNamed = (void *)method_setImplementation(named, (IMP)postNamed);
    originalPost = (void *)method_setImplementation(plain, (IMP)post);
    originalOutputNode = (void *)method_getImplementation(method);
    method_setImplementation(method, (IMP)applicationOutputNode);
}
