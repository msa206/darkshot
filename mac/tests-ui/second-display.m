// Adds a pretend Retina display (1280 x 800 points, 2560 x 1600 pixels) for as long as this runs. Only for tests: these
// classes are part of macOS but private.
#import <CoreGraphics/CoreGraphics.h>
#import <Foundation/Foundation.h>

@interface CGVirtualDisplayMode : NSObject
- (instancetype)initWithWidth:(NSUInteger)width height:(NSUInteger)height refreshRate:(CGFloat)rate;
@end
@interface CGVirtualDisplaySettings : NSObject
@property(nonatomic) unsigned int hiDPI;
@property(nonatomic, retain) NSArray<CGVirtualDisplayMode *> *modes;
@end
@interface CGVirtualDisplayDescriptor : NSObject
@property(nonatomic, retain) NSString *name;
@property(nonatomic) unsigned int maxPixelsWide, maxPixelsHigh, productID, vendorID, serialNum;
@property(nonatomic) CGSize sizeInMillimeters;
@property(nonatomic, retain) dispatch_queue_t queue;
@end
@interface CGVirtualDisplay : NSObject
@property(readonly, nonatomic) CGDirectDisplayID displayID;
- (instancetype)initWithDescriptor:(CGVirtualDisplayDescriptor *)descriptor;
- (BOOL)applySettings:(CGVirtualDisplaySettings *)settings;
@end

int main(void) {
    CGVirtualDisplayDescriptor *what = [CGVirtualDisplayDescriptor new];
    what.name = @"Retina test";
    what.maxPixelsWide = 2560;
    what.maxPixelsHigh = 1600;
    what.sizeInMillimeters = CGSizeMake(300, 190);
    what.productID = 0x1234;
    what.vendorID = 0x3456;
    what.serialNum = 1;
    what.queue = dispatch_get_main_queue();
    CGVirtualDisplay *display = [[CGVirtualDisplay alloc] initWithDescriptor:what];
    CGVirtualDisplaySettings *settings = [CGVirtualDisplaySettings new];
    settings.hiDPI = 1;
    settings.modes = @[ [[CGVirtualDisplayMode alloc] initWithWidth:1280 height:800 refreshRate:60] ];
    BOOL ok = [display applySettings:settings];
    sleep(1);
    CGDisplayConfigRef change;
    CGBeginDisplayConfiguration(&change);
    CGConfigureDisplayOrigin(change, display.displayID, (int)CGDisplayBounds(CGMainDisplayID()).size.width, 0); // to the right of the main one
    CGCompleteDisplayConfiguration(change, kCGConfigureForSession);
    printf("second display %u: %s\n", display.displayID, ok ? "on" : "failed");
    fflush(stdout);
    dispatch_main();
}
