// BetterGI macOS Native Bridge (ScreenCaptureKit + CGEvent + Window Management + Global Hotkeys)
// Compiled to libBgiMacNative.dylib for osx-arm64.

#import <Foundation/Foundation.h>
#import <AppKit/AppKit.h>
#import <CoreGraphics/CoreGraphics.h>
#import <ApplicationServices/ApplicationServices.h>
#import <ScreenCaptureKit/ScreenCaptureKit.h>
#import <CoreMedia/CoreMedia.h>
#import <CoreVideo/CoreVideo.h>
#import <os/lock.h>
#import <string.h>
#import <math.h>

#pragma mark - C ABI Structs

typedef struct {
    uint32_t windowId;
    int32_t pid;
    double x;
    double y;
    double width;
    double height;
    double backingScale;
    int32_t contentOffsetY;
    int32_t isOnScreen;
    char ownerName[256];
    char windowTitle[256];
    char bundleId[256];
} BgiMacWindowInfo;

typedef void (*BgiMacHotkeyCallback)(uint16_t keyCode, uint64_t modifiers, int32_t isDown);

#pragma mark - Permissions

int32_t bgi_mac_get_main_screen_info(double *outLogicalW, double *outLogicalH, double *outScale) {
    @autoreleasepool {
        NSScreen *main = [NSScreen screens].firstObject;
        if (!main) {
            if (outLogicalW) *outLogicalW = 1920.0;
            if (outLogicalH) *outLogicalH = 1080.0;
            if (outScale) *outScale = 1.0;
            return 0;
        }
        if (outLogicalW) *outLogicalW = main.frame.size.width;
        if (outLogicalH) *outLogicalH = main.frame.size.height;
        if (outScale) *outScale = main.backingScaleFactor > 0 ? main.backingScaleFactor : 1.0;
        return 1;
    }
}

int32_t bgi_mac_has_screen_capture_permission(void) {
    return CGPreflightScreenCaptureAccess() ? 1 : 0;
}

int32_t bgi_mac_request_screen_capture_permission(void) {
    return CGRequestScreenCaptureAccess() ? 1 : 0;
}

int32_t bgi_mac_has_accessibility_permission(void) {
    return AXIsProcessTrusted() ? 1 : 0;
}

int32_t bgi_mac_request_accessibility_permission(void) {
    NSDictionary *opts = @{ (__bridge id)kAXTrustedCheckOptionPrompt : @YES };
    return AXIsProcessTrustedWithOptions((__bridge CFDictionaryRef)opts) ? 1 : 0;
}

#pragma mark - Helpers

static double get_backing_scale_for_point(double x, double y) {
    double scale = 2.0;
    NSArray<NSScreen *> *screens = [NSScreen screens];
    if (screens.count == 0) return scale;
    NSScreen *primary = screens.firstObject;
    CGFloat primaryHeight = primary.frame.size.height;
    // Convert CG top-left point to Cocoa bottom-left point
    NSPoint pt = NSMakePoint(x, primaryHeight - y);
    for (NSScreen *scr in screens) {
        if (NSPointInRect(pt, scr.frame)) {
            return scr.backingScaleFactor;
        }
    }
    return primary.backingScaleFactor;
}

static int32_t estimate_titlebar_offset(double w, double h) {
    if (w <= 0 || h <= 0) return 0;
    // Check if window is fullscreen (matches any screen frame)
    for (NSScreen *scr in [NSScreen screens]) {
        if (fabs(w - scr.frame.size.width) <= 2.0 && fabs(h - scr.frame.size.height) <= 2.0) {
            return 0;
        }
    }
    // Standard macOS PlayCover titlebar is 28 pt.
    // If removing 28 pt makes aspect ratio closer to 16:9 (1.7778), use 28.
    double ratioRaw = w / h;
    double ratioCropped = (h > 28.0) ? (w / (h - 28.0)) : ratioRaw;
    double target169 = 16.0 / 9.0;
    if (fabs(ratioCropped - target169) < fabs(ratioRaw - target169) && fabs(ratioCropped - target169) < 0.08) {
        return 28;
    }
    return 0;
}

static void fill_window_info(NSDictionary *dict, BgiMacWindowInfo *outInfo) {
    memset(outInfo, 0, sizeof(BgiMacWindowInfo));
    outInfo->windowId = [dict[(__bridge NSString *)kCGWindowNumber] unsignedIntValue];
    outInfo->pid = [dict[(__bridge NSString *)kCGWindowOwnerPID] intValue];
    outInfo->isOnScreen = [dict[(__bridge NSString *)kCGWindowIsOnscreen] boolValue] ? 1 : 0;

    NSDictionary *boundsDict = dict[(__bridge NSString *)kCGWindowBounds];
    CGRect bounds = CGRectZero;
    if (boundsDict) {
        CGRectMakeWithDictionaryRepresentation((__bridge CFDictionaryRef)boundsDict, &bounds);
    }
    outInfo->x = bounds.origin.x;
    outInfo->y = bounds.origin.y;
    outInfo->width = bounds.size.width;
    outInfo->height = bounds.size.height;
    outInfo->backingScale = get_backing_scale_for_point(bounds.origin.x + bounds.size.width * 0.5,
                                                        bounds.origin.y + bounds.size.height * 0.5);
    outInfo->contentOffsetY = estimate_titlebar_offset(bounds.size.width, bounds.size.height);

    NSString *owner = dict[(__bridge NSString *)kCGWindowOwnerName] ?: @"";
    NSString *title = dict[(__bridge NSString *)kCGWindowName] ?: @"";
    strncpy(outInfo->ownerName, owner.UTF8String, sizeof(outInfo->ownerName) - 1);
    strncpy(outInfo->windowTitle, title.UTF8String, sizeof(outInfo->windowTitle) - 1);

    NSRunningApplication *app = [NSRunningApplication runningApplicationWithProcessIdentifier:outInfo->pid];
    if (app && app.bundleIdentifier) {
        // Keep the game process name consistent with bgi_mac_get_frontmost_process_name.
        if ([app.bundleIdentifier isEqualToString:@"com.miHoYo.Yuanshen"] ||
            [app.bundleIdentifier isEqualToString:@"com.miHoYo.GenshinImpact"]) {
            NSString *executable = app.executableURL.lastPathComponent;
            if (executable.length > 0) {
                strlcpy(outInfo->ownerName, executable.UTF8String, sizeof(outInfo->ownerName));
            }
        }
        strncpy(outInfo->bundleId, app.bundleIdentifier.UTF8String, sizeof(outInfo->bundleId) - 1);
    }
}

#pragma mark - Window Discovery & Control

int32_t bgi_mac_find_genshin_window(const char *customProcessName, BgiMacWindowInfo *outInfo) {
    if (!outInfo) return 0;
    @autoreleasepool {
        NSArray<NSString *> *targetBundles = @[
            @"com.miHoYo.GenshinImpact",
            @"com.miHoYo.Yuanshen",
            @"com.miHoYo.GenshinImpact.PlayCover",
            @"com.miHoYo.Yuanshen.PlayCover"
        ];
        NSMutableArray<NSString *> *targetNames = [NSMutableArray arrayWithArray:@[
            @"GenshinImpact",
            @"Genshin Impact",
            @"Yuanshen",
            @"YuanShen",
            @"原神"
        ]];
        if (customProcessName && customProcessName[0] != '\0') {
            [targetNames addObject:[NSString stringWithUTF8String:customProcessName]];
        }

        // Collect candidate PIDs from running applications
        NSMutableSet<NSNumber *> *candidatePids = [NSMutableSet set];
        for (NSRunningApplication *app in [NSWorkspace sharedWorkspace].runningApplications) {
            NSString *bid = app.bundleIdentifier ?: @"";
            NSString *name = app.localizedName ?: @"";
            NSString *execName = app.executableURL.lastPathComponent ?: @"";
            BOOL matched = NO;
            for (NSString *tb in targetBundles) {
                if ([bid caseInsensitiveCompare:tb] == NSOrderedSame) {
                    matched = YES;
                    break;
                }
            }
            if (!matched) {
                for (NSString *tn in targetNames) {
                    if ([name caseInsensitiveCompare:tn] == NSOrderedSame ||
                        [execName caseInsensitiveCompare:tn] == NSOrderedSame) {
                        matched = YES;
                        break;
                    }
                }
            }
            if (matched) {
                [candidatePids addObject:@(app.processIdentifier)];
            }
        }

        CFArrayRef windowList = CGWindowListCopyWindowInfo(
            kCGWindowListOptionAll | kCGWindowListExcludeDesktopElements,
            kCGNullWindowID);
        if (!windowList) return 0;

        NSArray *windows = (__bridge_transfer NSArray *)windowList;
        NSDictionary *best = nil;
        double bestArea = 0;

        for (NSDictionary *dict in windows) {
            int layer = [dict[(__bridge NSString *)kCGWindowLayer] intValue];
            if (layer != 0) continue;

            NSNumber *pidNum = dict[(__bridge NSString *)kCGWindowOwnerPID];
            NSString *owner = dict[(__bridge NSString *)kCGWindowOwnerName] ?: @"";
            BOOL pidMatch = [candidatePids containsObject:pidNum];
            if (!pidMatch) {
                for (NSString *tn in targetNames) {
                    if ([owner caseInsensitiveCompare:tn] == NSOrderedSame) {
                        pidMatch = YES;
                        break;
                    }
                }
            }
            if (!pidMatch) continue;

            NSDictionary *boundsDict = dict[(__bridge NSString *)kCGWindowBounds];
            CGRect bounds = CGRectZero;
            if (boundsDict) {
                CGRectMakeWithDictionaryRepresentation((__bridge CFDictionaryRef)boundsDict, &bounds);
            }
            double area = bounds.size.width * bounds.size.height;
            if (bounds.size.width >= 300 && bounds.size.height >= 200 && area > bestArea) {
                bestArea = area;
                best = dict;
            }
        }

        if (best) {
            fill_window_info(best, outInfo);
            return 1;
        }
        return 0;
    }
}

int32_t bgi_mac_get_window_info(uint32_t windowId, BgiMacWindowInfo *outInfo) {
    if (!outInfo || windowId == 0) return 0;
    @autoreleasepool {
        CFArrayRef list = CGWindowListCopyWindowInfo(kCGWindowListOptionIncludingWindow, windowId);
        if (!list) return 0;
        NSArray *windows = (__bridge_transfer NSArray *)list;
        if (windows.count == 0) return 0;
        fill_window_info(windows.firstObject, outInfo);
        return 1;
    }
}

int32_t bgi_mac_list_windows(BgiMacWindowInfo *outList, int32_t maxCount) {
    if (!outList || maxCount <= 0) return 0;
    @autoreleasepool {
        CFArrayRef list = CGWindowListCopyWindowInfo(
            kCGWindowListOptionOnScreenOnly | kCGWindowListExcludeDesktopElements,
            kCGNullWindowID);
        if (!list) return 0;
        NSArray *windows = (__bridge_transfer NSArray *)list;
        int32_t count = 0;
        for (NSDictionary *dict in windows) {
            if (count >= maxCount) break;
            int layer = [dict[(__bridge NSString *)kCGWindowLayer] intValue];
            if (layer != 0) continue;
            NSDictionary *boundsDict = dict[(__bridge NSString *)kCGWindowBounds];
            CGRect bounds = CGRectZero;
            if (boundsDict) {
                CGRectMakeWithDictionaryRepresentation((__bridge CFDictionaryRef)boundsDict, &bounds);
            }
            if (bounds.size.width < 200 || bounds.size.height < 150) continue;
            fill_window_info(dict, &outList[count]);
            count++;
        }
        return count;
    }
}

int32_t bgi_mac_is_window_alive(uint32_t windowId) {
    BgiMacWindowInfo info;
    if (!bgi_mac_get_window_info(windowId, &info)) return 0;
    NSRunningApplication *app = [NSRunningApplication runningApplicationWithProcessIdentifier:info.pid];
    return (app != nil && !app.isTerminated) ? 1 : 0;
}

int32_t bgi_mac_is_window_foreground(uint32_t windowId) {
    @autoreleasepool {
        BgiMacWindowInfo info;
        if (!bgi_mac_get_window_info(windowId, &info)) return 0;
        NSRunningApplication *front = [NSWorkspace sharedWorkspace].frontmostApplication;
        return (front != nil && front.processIdentifier == info.pid) ? 1 : 0;
    }
}

int32_t bgi_mac_is_window_minimized(uint32_t windowId) {
    BgiMacWindowInfo info;
    if (!bgi_mac_get_window_info(windowId, &info)) return 1;
    return (info.isOnScreen == 0) ? 1 : 0;
}

int32_t bgi_mac_activate_window(uint32_t windowId) {
    @autoreleasepool {
        BgiMacWindowInfo info;
        if (!bgi_mac_get_window_info(windowId, &info)) return 0;
        NSRunningApplication *app = [NSRunningApplication runningApplicationWithProcessIdentifier:info.pid];
        if (!app) return 0;
        BOOL ok = [app activateWithOptions:NSApplicationActivateIgnoringOtherApps];
        // Also raise the window via Accessibility API if trusted
        if (AXIsProcessTrusted()) {
            AXUIElementRef axApp = AXUIElementCreateApplication(info.pid);
            if (axApp) {
                CFTypeRef axWindowsRef = NULL;
                if (AXUIElementCopyAttributeValue(axApp, kAXWindowsAttribute, &axWindowsRef) == kAXErrorSuccess && axWindowsRef) {
                    NSArray *axWindows = (__bridge_transfer NSArray *)axWindowsRef;
                    if (axWindows.count > 0) {
                        AXUIElementRef win = (__bridge AXUIElementRef)axWindows.firstObject;
                        AXUIElementSetAttributeValue(win, kAXMinimizedAttribute, kCFBooleanFalse);
                        AXUIElementPerformAction(win, kAXRaiseAction);
                    }
                }
                CFRelease(axApp);
            }
        }
        return ok ? 1 : 0;
    }
}

int32_t bgi_mac_get_frontmost_process_name(char *outBuf, int32_t bufSize) {
    if (!outBuf || bufSize <= 0) return 0;
    @autoreleasepool {
        NSRunningApplication *front = [NSWorkspace sharedWorkspace].frontmostApplication;
        if (!front) return 0;
        NSString *name = front.executableURL.lastPathComponent ?: front.localizedName ?: @"";
        strncpy(outBuf, name.UTF8String, (size_t)(bufSize - 1));
        outBuf[bufSize - 1] = '\0';
        return 1;
    }
}

int32_t bgi_mac_launch_app(const char *appPath) {
    if (!appPath || appPath[0] == '\0') return 0;
    @autoreleasepool {
        NSString *path = [NSString stringWithUTF8String:appPath];
        NSURL *url = [NSURL fileURLWithPath:path];
        if (![[NSFileManager defaultManager] fileExistsAtPath:path]) {
            return 0;
        }
        NSWorkspaceOpenConfiguration *cfg = [NSWorkspaceOpenConfiguration configuration];
        cfg.activates = YES;
        dispatch_semaphore_t sem = dispatch_semaphore_create(0);
        __block BOOL success = NO;
        [[NSWorkspace sharedWorkspace] openApplicationAtURL:url
                                              configuration:cfg
                                          completionHandler:^(NSRunningApplication *app, NSError *error) {
            success = (app != nil && error == nil);
            dispatch_semaphore_signal(sem);
        }];
        dispatch_semaphore_wait(sem, dispatch_time(DISPATCH_TIME_NOW, 10 * NSEC_PER_SEC));
        return success ? 1 : 0;
    }
}

int32_t bgi_mac_terminate_pid(int32_t pid) {
    @autoreleasepool {
        NSRunningApplication *app = [NSRunningApplication runningApplicationWithProcessIdentifier:pid];
        if (!app) return 0;
        return [app terminate] ? 1 : 0;
    }
}

#pragma mark - ScreenCaptureKit Capture Engine

@interface BgiMacCaptureSession : NSObject <SCStreamOutput, SCStreamDelegate>
@property (nonatomic, assign) uint32_t windowId;
@property (nonatomic, assign) int32_t targetFps;
@property (nonatomic, assign) int32_t cropTitleBar;
@property (nonatomic, strong) SCStream *stream;
@property (nonatomic, strong) dispatch_queue_t sampleQueue;
@property (nonatomic, assign) BOOL isRunning;
@end

@implementation BgiMacCaptureSession {
    os_unfair_lock _lock;
    uint8_t *_frameBuffer;
    size_t _frameCapacity;
    int32_t _frameWidth;
    int32_t _frameHeight;
    int32_t _frameStride;
    BOOL _hasFrame;
}

- (instancetype)initWithWindowId:(uint32_t)windowId fps:(int32_t)fps cropTitleBar:(int32_t)cropTitleBar {
    self = [super init];
    if (self) {
        _windowId = windowId;
        _targetFps = (fps > 0 && fps <= 120) ? fps : 30;
        _cropTitleBar = cropTitleBar;
        _lock = OS_UNFAIR_LOCK_INIT;
        _sampleQueue = dispatch_queue_create("com.bettergi.mac.capture", DISPATCH_QUEUE_SERIAL);
    }
    return self;
}

- (void)dealloc {
    [self stopCapture];
    os_unfair_lock_lock(&_lock);
    if (_frameBuffer) {
        free(_frameBuffer);
        _frameBuffer = NULL;
    }
    os_unfair_lock_unlock(&_lock);
}

- (BOOL)startCapture {
    if (_isRunning) return YES;

    dispatch_semaphore_t sem = dispatch_semaphore_create(0);
    __block SCWindow *targetWindow = nil;
    __block NSError *shareError = nil;

    [SCShareableContent getShareableContentExcludingDesktopWindows:YES
                                               onScreenWindowsOnly:NO
                                                 completionHandler:^(SCShareableContent *content, NSError *error) {
        shareError = error;
        if (content) {
            for (SCWindow *w in content.windows) {
                if (w.windowID == self.windowId) {
                    targetWindow = w;
                    break;
                }
            }
        }
        dispatch_semaphore_signal(sem);
    }];
    dispatch_semaphore_wait(sem, dispatch_time(DISPATCH_TIME_NOW, 5 * NSEC_PER_SEC));

    if (!targetWindow || shareError) {
        NSLog(@"[BgiMacCapture] Failed to find SCWindow %u: %@", _windowId, shareError);
        return NO;
    }

    SCContentFilter *filter = [[SCContentFilter alloc] initWithDesktopIndependentWindow:targetWindow];
    SCStreamConfiguration *cfg = [[SCStreamConfiguration alloc] init];

    BgiMacWindowInfo winfo;
    double scale = 2.0;
    int32_t titlebarPt = 0;
    if (bgi_mac_get_window_info(_windowId, &winfo)) {
        scale = winfo.backingScale > 0 ? winfo.backingScale : 2.0;
        titlebarPt = _cropTitleBar ? winfo.contentOffsetY : 0;
    }

    CGRect frame = targetWindow.frame;
    double logicalW = frame.size.width;
    double logicalH = frame.size.height;
    if (titlebarPt > 0 && logicalH > titlebarPt) {
        cfg.sourceRect = CGRectMake(0, titlebarPt, logicalW, logicalH - titlebarPt);
        logicalH -= titlebarPt;
    }

    // Capture at exact physical pixel size (logical * backingScale) so ScreenRect matches frame 1:1
    double pixelW = logicalW * scale;
    double pixelH = logicalH * scale;

    cfg.width = (size_t)fmax(1.0, round(pixelW));
    cfg.height = (size_t)fmax(1.0, round(pixelH));
    cfg.pixelFormat = kCVPixelFormatType_32BGRA;
    cfg.showsCursor = NO;
    cfg.queueDepth = 3;
    cfg.minimumFrameInterval = CMTimeMake(1, _targetFps);

    _stream = [[SCStream alloc] initWithFilter:filter configuration:cfg delegate:self];
    NSError *addErr = nil;
    if (![_stream addStreamOutput:self type:SCStreamOutputTypeScreen sampleHandlerQueue:_sampleQueue error:&addErr]) {
        NSLog(@"[BgiMacCapture] addStreamOutput failed: %@", addErr);
        _stream = nil;
        return NO;
    }

    __block BOOL started = NO;
    dispatch_semaphore_t startSem = dispatch_semaphore_create(0);
    [_stream startCaptureWithCompletionHandler:^(NSError *error) {
        if (error) {
            NSLog(@"[BgiMacCapture] startCapture failed: %@", error);
            started = NO;
        } else {
            started = YES;
        }
        dispatch_semaphore_signal(startSem);
    }];
    dispatch_semaphore_wait(startSem, dispatch_time(DISPATCH_TIME_NOW, 5 * NSEC_PER_SEC));

    _isRunning = started;
    return started;
}

- (void)stopCapture {
    if (!_isRunning || !_stream) return;
    _isRunning = NO;
    dispatch_semaphore_t sem = dispatch_semaphore_create(0);
    [_stream stopCaptureWithCompletionHandler:^(NSError *error) {
        dispatch_semaphore_signal(sem);
    }];
    dispatch_semaphore_wait(sem, dispatch_time(DISPATCH_TIME_NOW, 3 * NSEC_PER_SEC));
    _stream = nil;
}

- (void)stream:(SCStream *)stream didOutputSampleBuffer:(CMSampleBufferRef)sampleBuffer ofType:(SCStreamOutputType)type {
    if (type != SCStreamOutputTypeScreen || !CMSampleBufferIsValid(sampleBuffer)) return;

    CVPixelBufferRef pixelBuffer = CMSampleBufferGetImageBuffer(sampleBuffer);
    if (!pixelBuffer) return;

    CVPixelBufferLockBaseAddress(pixelBuffer, kCVPixelBufferLock_ReadOnly);
    void *baseAddr = CVPixelBufferGetBaseAddress(pixelBuffer);
    int32_t width = (int32_t)CVPixelBufferGetWidth(pixelBuffer);
    int32_t height = (int32_t)CVPixelBufferGetHeight(pixelBuffer);
    int32_t bytesPerRow = (int32_t)CVPixelBufferGetBytesPerRow(pixelBuffer);

    if (baseAddr && width > 0 && height > 0) {
        int32_t tightStride = width * 4;
        size_t needed = (size_t)tightStride * (size_t)height;

        os_unfair_lock_lock(&_lock);
        if (needed > _frameCapacity) {
            uint8_t *newBuf = (uint8_t *)realloc(_frameBuffer, needed);
            if (newBuf) {
                _frameBuffer = newBuf;
                _frameCapacity = needed;
            }
        }
        if (_frameBuffer && needed <= _frameCapacity) {
            if (bytesPerRow == tightStride) {
                memcpy(_frameBuffer, baseAddr, needed);
            } else {
                const uint8_t *src = (const uint8_t *)baseAddr;
                uint8_t *dst = _frameBuffer;
                for (int32_t row = 0; row < height; row++) {
                    memcpy(dst + (size_t)row * tightStride, src + (size_t)row * bytesPerRow, (size_t)tightStride);
                }
            }
            _frameWidth = width;
            _frameHeight = height;
            _frameStride = tightStride;
            _hasFrame = YES;
        }
        os_unfair_lock_unlock(&_lock);
    }

    CVPixelBufferUnlockBaseAddress(pixelBuffer, kCVPixelBufferLock_ReadOnly);
}

- (void)stream:(SCStream *)stream didStopWithError:(NSError *)error {
    NSLog(@"[BgiMacCapture] stream stopped with error: %@", error);
    _isRunning = NO;
}

- (int32_t)getFrameSizeWidth:(int32_t *)outW height:(int32_t *)outH {
    os_unfair_lock_lock(&_lock);
    BOOL ok = _hasFrame;
    if (ok) {
        if (outW) *outW = _frameWidth;
        if (outH) *outH = _frameHeight;
    }
    os_unfair_lock_unlock(&_lock);
    return ok ? 1 : 0;
}

- (int32_t)copyFrameTo:(uint8_t *)outBgra maxBytes:(int32_t)maxBytes width:(int32_t *)outW height:(int32_t *)outH stride:(int32_t *)outStride {
    os_unfair_lock_lock(&_lock);
    if (!_hasFrame || !_frameBuffer) {
        os_unfair_lock_unlock(&_lock);
        return 0;
    }
    size_t total = (size_t)_frameStride * (size_t)_frameHeight;
    if ((size_t)maxBytes < total) {
        if (outW) *outW = _frameWidth;
        if (outH) *outH = _frameHeight;
        if (outStride) *outStride = _frameStride;
        os_unfair_lock_unlock(&_lock);
        return -1; // Buffer too small
    }
    memcpy(outBgra, _frameBuffer, total);
    if (outW) *outW = _frameWidth;
    if (outH) *outH = _frameHeight;
    if (outStride) *outStride = _frameStride;
    os_unfair_lock_unlock(&_lock);
    return 1;
}

@end

void *bgi_mac_capture_create(uint32_t windowId, int32_t targetFps, int32_t cropTitleBar) {
    @autoreleasepool {
        BgiMacCaptureSession *session = [[BgiMacCaptureSession alloc] initWithWindowId:windowId
                                                                                   fps:targetFps
                                                                          cropTitleBar:cropTitleBar];
        return (__bridge_retained void *)session;
    }
}

int32_t bgi_mac_capture_start(void *handle) {
    if (!handle) return 0;
    @autoreleasepool {
        BgiMacCaptureSession *session = (__bridge BgiMacCaptureSession *)handle;
        return [session startCapture] ? 1 : 0;
    }
}

int32_t bgi_mac_capture_get_frame_size(void *handle, int32_t *outWidth, int32_t *outHeight) {
    if (!handle) return 0;
    BgiMacCaptureSession *session = (__bridge BgiMacCaptureSession *)handle;
    return [session getFrameSizeWidth:outWidth height:outHeight];
}

int32_t bgi_mac_capture_get_frame(void *handle, uint8_t *outBgra, int32_t maxBytes,
                                  int32_t *outWidth, int32_t *outHeight, int32_t *outStride) {
    if (!handle || !outBgra) return 0;
    BgiMacCaptureSession *session = (__bridge BgiMacCaptureSession *)handle;
    return [session copyFrameTo:outBgra maxBytes:maxBytes width:outWidth height:outHeight stride:outStride];
}

void bgi_mac_capture_stop(void *handle) {
    if (!handle) return;
    @autoreleasepool {
        BgiMacCaptureSession *session = (__bridge BgiMacCaptureSession *)handle;
        [session stopCapture];
    }
}

void bgi_mac_capture_destroy(void *handle) {
    if (!handle) return;
    @autoreleasepool {
        BgiMacCaptureSession *session = (__bridge_transfer BgiMacCaptureSession *)handle;
        [session stopCapture];
        session = nil;
    }
}

#pragma mark - CGEvent Input Injection (Keyboard + Mouse + Relative Camera Delta)

// 只向本次连接的原神进程投递事件。切换前台程序时仅允许向原进程释放按键。
#include <stdatomic.h>
static _Atomic(uint32_t) g_inputWindow = 0;
void bgi_mac_bind_input_window(uint32_t windowId) {
    atomic_store(&g_inputWindow,windowId);
}

static void bgi_post_game(CGEventRef event) {
    @autoreleasepool {
        const uint32_t wid = atomic_load(&g_inputWindow);
        BgiMacWindowInfo w;
        if (!wid || !bgi_mac_get_window_info(wid, &w) || w.pid <= 0 ||
            (strcmp(w.bundleId, "com.miHoYo.Yuanshen") && strcmp(w.bundleId, "com.miHoYo.GenshinImpact"))) return;
        CGEventType type = CGEventGetType(event);
        BOOL release = type == kCGEventKeyUp || type == kCGEventLeftMouseUp ||
            type == kCGEventRightMouseUp || type == kCGEventOtherMouseUp ||
            (type == kCGEventFlagsChanged && !CGEventGetFlags(event));
        if (!release && (!w.isOnScreen || NSWorkspace.sharedWorkspace.frontmostApplication.processIdentifier != w.pid)) return;
        if (!release && type != kCGEventKeyDown && type != kCGEventFlagsChanged) {
            CGPoint pt = CGEventGetLocation(event);
            if (pt.x < w.x || pt.x >= w.x+w.width || pt.y < w.y+w.contentOffsetY || pt.y >= w.y+w.height) return;
            if (type == kCGEventMouseMoved && CGWarpMouseCursorPosition(pt) != kCGErrorSuccess) return;
        }
        CGEventPostToPid(w.pid,event);
    }
}

static uint64_t g_activeModifierFlags = 0;

static uint64_t modifier_flag_for_keycode(uint16_t keyCode) {
    switch (keyCode) {
        case 0x38: // LShift
        case 0x3C: // RShift
            return (uint64_t)kCGEventFlagMaskShift;
        case 0x3B: // LControl
        case 0x3E: // RControl
            return (uint64_t)kCGEventFlagMaskControl;
        case 0x3A: // LOption/Alt
        case 0x3D: // ROption/Alt
            return (uint64_t)kCGEventFlagMaskAlternate;
        case 0x37: // LCommand
        case 0x36: // RCommand
            return (uint64_t)kCGEventFlagMaskCommand;
        case 0x39: // CapsLock
            return (uint64_t)kCGEventFlagMaskAlphaShift;
        default:
            return 0;
    }
}

void bgi_mac_key_event(uint16_t keyCode, int32_t isDown, uint64_t flags) {
    uint64_t modFlag = modifier_flag_for_keycode(keyCode);
    if (modFlag != 0) {
        if (isDown) {
            g_activeModifierFlags |= modFlag;
        } else {
            g_activeModifierFlags &= ~modFlag;
        }
    }

    CGEventSourceRef src = CGEventSourceCreate(kCGEventSourceStateHIDSystemState);
    CGEventRef ev = CGEventCreateKeyboardEvent(src, (CGKeyCode)keyCode, isDown != 0);
    if (ev) {
        if (modFlag != 0) {
            // AppKit (UnideskInput AppKit mode) expects kCGEventFlagsChanged for Shift/Alt/Ctrl/Cmd
            CGEventSetType(ev, kCGEventFlagsChanged);
        }
        uint64_t finalFlags = g_activeModifierFlags | flags;
        CGEventSetFlags(ev, (CGEventFlags)finalFlags);
        bgi_post_game(ev);
        CFRelease(ev);
    }
    if (src) CFRelease(src);
}

void bgi_mac_get_mouse_position(double *outX, double *outY) {
    CGEventRef ev = CGEventCreate(NULL);
    CGPoint pt = ev ? CGEventGetLocation(ev) : CGPointZero;
    if (ev) CFRelease(ev);
    if (outX) *outX = pt.x;
    if (outY) *outY = pt.y;
}

void bgi_mac_mouse_move(double screenX, double screenY) {
    CGPoint pt = CGPointMake(screenX, screenY);
    CGEventSourceRef src = CGEventSourceCreate(kCGEventSourceStateHIDSystemState);
    CGEventRef ev = CGEventCreateMouseEvent(src, kCGEventMouseMoved, pt, kCGMouseButtonLeft);
    if (ev) {
        if (g_activeModifierFlags != 0) {
            CGEventSetFlags(ev, (CGEventFlags)g_activeModifierFlags);
        }
        bgi_post_game(ev);
        CFRelease(ev);
    }
    if (src) CFRelease(src);
}

void bgi_mac_mouse_move_relative(int32_t dx, int32_t dy, int32_t leftButtonDown, int32_t rightButtonDown) {
    double curX = 0, curY = 0;
    bgi_mac_get_mouse_position(&curX, &curY);
    CGPoint nextPt = CGPointMake(curX + dx, curY + dy);
    // PlayCover consumes relative deltas, but the game also needs the pointer inside the content.
    // Rebase only relative camera movement at an edge. Never clamp a click or drag.
    if (!leftButtonDown && !rightButtonDown && (dx || dy)) {
        BgiMacWindowInfo w;
        if (!bgi_mac_get_window_info(atomic_load(&g_inputWindow), &w) || !w.isOnScreen) return;
        double top=w.y+w.contentOffsetY, height=w.height-w.contentOffsetY;
        if (nextPt.x<w.x+4 || nextPt.x>=w.x+w.width-4) nextPt.x=w.x+w.width/2;
        if (nextPt.y<top+4 || nextPt.y>=top+height-4) nextPt.y=top+height/2;
    }

    CGEventType evType = kCGEventMouseMoved;
    CGMouseButton btn = kCGMouseButtonLeft;
    if (leftButtonDown) {
        evType = kCGEventLeftMouseDragged;
        btn = kCGMouseButtonLeft;
    } else if (rightButtonDown) {
        evType = kCGEventRightMouseDragged;
        btn = kCGMouseButtonRight;
    }

    CGEventSourceRef src = CGEventSourceCreate(kCGEventSourceStateHIDSystemState);
    CGEventRef ev = CGEventCreateMouseEvent(src, evType, nextPt, btn);
    if (ev) {
        CGEventSetIntegerValueField(ev, kCGMouseEventDeltaX, dx);
        CGEventSetIntegerValueField(ev, kCGMouseEventDeltaY, dy);
        if (g_activeModifierFlags != 0) {
            CGEventSetFlags(ev, (CGEventFlags)g_activeModifierFlags);
        }
        bgi_post_game(ev);
        CFRelease(ev);
    }
    if (src) CFRelease(src);
}

void bgi_mac_mouse_button(double screenX, double screenY, int32_t button, int32_t isDown, int32_t clickCount) {
    CGPoint pt;
    if (screenX < -1e6 || screenY < -1e6) {
        double cx = 0, cy = 0;
        bgi_mac_get_mouse_position(&cx, &cy);
        pt = CGPointMake(cx, cy);
    } else {
        pt = CGPointMake(screenX, screenY);
    }

    CGEventType evType;
    CGMouseButton cgBtn;
    switch (button) {
        case 0:
            evType = isDown ? kCGEventLeftMouseDown : kCGEventLeftMouseUp;
            cgBtn = kCGMouseButtonLeft;
            break;
        case 1:
            evType = isDown ? kCGEventRightMouseDown : kCGEventRightMouseUp;
            cgBtn = kCGMouseButtonRight;
            break;
        default:
            evType = isDown ? kCGEventOtherMouseDown : kCGEventOtherMouseUp;
            cgBtn = (CGMouseButton)button;
            break;
    }

    CGEventSourceRef src = CGEventSourceCreate(kCGEventSourceStateHIDSystemState);
    CGEventRef ev = CGEventCreateMouseEvent(src, evType, pt, cgBtn);
    if (ev) {
        CGEventSetIntegerValueField(ev, kCGMouseEventClickState, clickCount > 0 ? clickCount : 1);
        if (g_activeModifierFlags != 0) {
            CGEventSetFlags(ev, (CGEventFlags)g_activeModifierFlags);
        }
        bgi_post_game(ev);
        CFRelease(ev);
    }
    if (src) CFRelease(src);
}

void bgi_mac_mouse_scroll(int32_t deltaY, int32_t deltaX) {
    CGEventSourceRef src = CGEventSourceCreate(kCGEventSourceStateHIDSystemState);
    CGEventRef ev = CGEventCreateScrollWheelEvent(src, kCGScrollEventUnitLine, 2, deltaY, deltaX);
    if (ev) {
        bgi_post_game(ev);
        CFRelease(ev);
    }
    if (src) CFRelease(src);
}

int32_t bgi_mac_is_key_down(uint16_t keyCode) {
    return CGEventSourceKeyState(kCGEventSourceStateCombinedSessionState, (CGKeyCode)keyCode) ? 1 : 0;
}

int32_t bgi_mac_is_mouse_button_down(int32_t button) {
    return CGEventSourceButtonState(kCGEventSourceStateCombinedSessionState, (CGMouseButton)button) ? 1 : 0;
}

#pragma mark - Global Hotkey EventTap

typedef struct {
    CFMachPortRef tap;
    CFRunLoopSourceRef source;
    CFRunLoopRef runLoop;
    BgiMacHotkeyCallback callback;
    volatile int32_t running;
} BgiMacHotkeyContext;

static CGEventRef hotkey_tap_callback(CGEventTapProxy proxy, CGEventType type, CGEventRef event, void *refcon) {
    BgiMacHotkeyContext *ctx = (BgiMacHotkeyContext *)refcon;
    if (!ctx || !ctx->running) return event;

    if (type == kCGEventTapDisabledByTimeout || type == kCGEventTapDisabledByUserInput) {
        if (ctx->tap) {
            CGEventTapEnable(ctx->tap, true);
        }
        return event;
    }

    if (type == kCGEventKeyDown || type == kCGEventKeyUp) {
        uint16_t keyCode = (uint16_t)CGEventGetIntegerValueField(event, kCGKeyboardEventKeycode);
        uint64_t flags = (uint64_t)CGEventGetFlags(event);
        int32_t isDown = (type == kCGEventKeyDown) ? 1 : 0;
        if (ctx->callback) {
            ctx->callback(keyCode, flags, isDown);
        }
    }
    return event;
}

void *bgi_mac_hotkey_tap_start(BgiMacHotkeyCallback callback) {
    if (!callback) return NULL;
    BgiMacHotkeyContext *ctx = (BgiMacHotkeyContext *)calloc(1, sizeof(BgiMacHotkeyContext));
    if (!ctx) return NULL;
    ctx->callback = callback;
    ctx->running = 1;

    dispatch_semaphore_t readySem = dispatch_semaphore_create(0);
    __block BOOL created = NO;

    [NSThread detachNewThreadWithBlock:^{
        @autoreleasepool {
            CGEventMask mask = CGEventMaskBit(kCGEventKeyDown) | CGEventMaskBit(kCGEventKeyUp);
            ctx->tap = CGEventTapCreate(kCGSessionEventTap,
                                        kCGHeadInsertEventTap,
                                        kCGEventTapOptionListenOnly,
                                        mask,
                                        hotkey_tap_callback,
                                        ctx);
            if (!ctx->tap) {
                dispatch_semaphore_signal(readySem);
                return;
            }
            ctx->source = CFMachPortCreateRunLoopSource(kCFAllocatorDefault, ctx->tap, 0);
            ctx->runLoop = CFRunLoopGetCurrent();
            CFRunLoopAddSource(ctx->runLoop, ctx->source, kCFRunLoopCommonModes);
            CGEventTapEnable(ctx->tap, true);
            created = YES;
            dispatch_semaphore_signal(readySem);
            CFRunLoopRun();

            CFRunLoopRemoveSource(ctx->runLoop, ctx->source, kCFRunLoopCommonModes);
            CFRelease(ctx->source);
            CFRelease(ctx->tap);
            ctx->source = NULL;
            ctx->tap = NULL;
            ctx->runLoop = NULL;
        }
    }];

    dispatch_semaphore_wait(readySem, dispatch_time(DISPATCH_TIME_NOW, 3 * NSEC_PER_SEC));
    if (!created) {
        free(ctx);
        return NULL;
    }
    return ctx;
}

void bgi_mac_hotkey_tap_stop(void *handle) {
    if (!handle) return;
    BgiMacHotkeyContext *ctx = (BgiMacHotkeyContext *)handle;
    ctx->running = 0;
    if (ctx->runLoop) {
        CFRunLoopStop(ctx->runLoop);
    }
}
