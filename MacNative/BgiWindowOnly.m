// 从 BgiMacNative 的单窗口接口派生。日常库只提供窗口核验与单窗口流，不导出桌面输入。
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
    uint64_t _sampleTime;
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
                BgiMacWindowInfo expected;
                if (w.windowID == self.windowId &&
                    bgi_mac_get_window_info(self.windowId, &expected) &&
                    w.owningApplication.processID == expected.pid &&
                    ([w.owningApplication.bundleIdentifier isEqualToString:@"com.miHoYo.Yuanshen"] ||
                     [w.owningApplication.bundleIdentifier isEqualToString:@"com.miHoYo.Nap"])) {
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
            _sampleTime = clock_gettime_nsec_np(CLOCK_UPTIME_RAW);
        }
        os_unfair_lock_unlock(&_lock);
    }

    CVPixelBufferUnlockBaseAddress(pixelBuffer, kCVPixelBufferLock_ReadOnly);
}

- (void)stream:(SCStream *)stream didStopWithError:(NSError *)error {
    NSLog(@"[BgiMacCapture] stream stopped with error: %@", error);
    _isRunning = NO;
    os_unfair_lock_lock(&_lock);
    _hasFrame = NO;
    os_unfair_lock_unlock(&_lock);
}

- (int32_t)getFrameSizeWidth:(int32_t *)outW height:(int32_t *)outH {
    os_unfair_lock_lock(&_lock);
    BOOL ok = _hasFrame && clock_gettime_nsec_np(CLOCK_UPTIME_RAW) - _sampleTime <= 1500000000ULL;
    if (ok) {
        if (outW) *outW = _frameWidth;
        if (outH) *outH = _frameHeight;
    }
    os_unfair_lock_unlock(&_lock);
    return ok ? 1 : 0;
}

- (int32_t)copyFrameTo:(uint8_t *)outBgra maxBytes:(int32_t)maxBytes width:(int32_t *)outW height:(int32_t *)outH stride:(int32_t *)outStride {
    os_unfair_lock_lock(&_lock);
    if (!_hasFrame || !_frameBuffer ||
        clock_gettime_nsec_np(CLOCK_UPTIME_RAW) - _sampleTime > 1500000000ULL) {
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
