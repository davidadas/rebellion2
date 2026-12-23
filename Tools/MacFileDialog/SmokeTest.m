// Run on a Mac with a desktop session. Exercises the packaged plugin, without Unity.
#import <AppKit/AppKit.h>
#import <UniformTypeIdentifiers/UniformTypeIdentifiers.h>
#include <assert.h>
#include <unistd.h>

extern void *RebellionBeginDialog(int, const char *, const char *, const char *);
extern int RebellionPollDialog(void *, const char **);
extern void RebellionReleaseDialog(void *);

static NSWindow *window;

static void after(double seconds, dispatch_block_t block) {
    dispatch_after(dispatch_time(DISPATCH_TIME_NOW, seconds * NSEC_PER_SEC),
                   dispatch_get_main_queue(), block);
}

// AppKit can clear both key and main windows while returning from a sheet.
// Never send a request to a different window or retry a failed plugin call.
static void whenReady(dispatch_block_t run, int retries) {
    [window makeKeyAndOrderFront:nil];
    if (NSApp.isActive && NSApp.keyWindow == window && !window.attachedSheet) {
        run();
        return;
    }
    if (!retries) {
        NSLog(@"The test window did not regain focus.");
        exit(1);
    }
    after(0.1, ^{ whenReady(run, retries - 1); });
}

static void exercise(int step) {
    int kind = step % 3;
    const char *name = kind == 2 ? "Café.zip" : NULL;
    const char *filter = kind == 2 ? "zip" : kind == 0 ? "png,jpg,jpeg" : NULL;
    void *request = RebellionBeginDialog(kind, NSTemporaryDirectory().UTF8String, name, filter);
    assert(request);
    const char *path;
    assert(!RebellionPollDialog(request, &path));
    after(0.7, ^{
        NSSavePanel *panel = (NSSavePanel *)window.attachedSheet;
        NSLog(@"Testing %@, step %d", panel, step);
        assert([panel isKindOfClass:NSSavePanel.class]);
        if (kind == 2) {
            assert([panel.nameFieldStringValue isEqualToString:@(name)]);
            assert([panel.allowedContentTypes containsObject:UTTypeZIP]);
        } else {
            NSOpenPanel *open = (NSOpenPanel *)panel;
            assert(open.canChooseFiles == (kind == 0));
            assert(open.canChooseDirectories == (kind == 1));
            if (kind == 0) {
                assert([open.allowedContentTypes containsObject:UTTypePNG]);
                assert([open.allowedContentTypes containsObject:UTTypeJPEG]);
            }
        }
        if (step == 3)
            RebellionReleaseDialog(request);
        else
            [panel cancel:nil];
        after(0.7, ^{
            if (step != 3) {
                const char *result;
                assert(RebellionPollDialog(request, &result));
                assert(!result);
                RebellionReleaseDialog(request);
            }
            assert(!window.attachedSheet);
            if (step == 3) {
                puts("PASS");
                exit(0);
            }
            whenReady(^{ exercise(step + 1); }, 100);
        });
    });
}

// Verify both sides of the handoff. AppKit must select the fixture before the
// plugin returns its path, and the returned buffer is borrowed until release.
static void checkSelection(void *request, NSString *expected, int retries) {
    static BOOL selected = NO;
    NSOpenPanel *panel = (NSOpenPanel *)window.attachedSheet;
    if (!selected && [panel.URL.path.stringByResolvingSymlinksInPath isEqualToString:expected]) {
        selected = YES;
        NSLog(@"Selected %@", panel.URL.path);
    }
    const char *path = NULL;
    if (RebellionPollDialog(request, &path)) {
        assert(selected);
        assert(path && [@(path).stringByResolvingSymlinksInPath isEqualToString:expected]);
        NSLog(@"Accepted %@", @(path));
        RebellionReleaseDialog(request);
        puts("PASS");
        exit(0);
    }
    if (!retries) {
        RebellionReleaseDialog(request);
        NSLog(@"Timed out waiting for %@", expected);
        exit(1);
    }
    after(0.1, ^{ checkSelection(request, expected, retries - 1); });
}

static void acceptIcon(NSString *directory) {
    NSString *expected = [directory stringByAppendingPathComponent:@"icon.png"];
    void *request = RebellionBeginDialog(0, directory.UTF8String, NULL, "png,jpg,jpeg");
    assert(request);
    const char *path;
    assert(!RebellionPollDialog(request, &path));
    printf("%d\n", getpid());
    fflush(stdout);
    checkSelection(request, expected.stringByResolvingSymlinksInPath, 150);
}

int main(int argc, const char *argv[]) {
    @autoreleasepool {
        [NSApplication sharedApplication];
        NSString *directory = argc == 2 ? @(argv[1]) : nil;
        [NSApp setActivationPolicy:NSApplicationActivationPolicyRegular];
        window = [[NSWindow alloc] initWithContentRect:NSMakeRect(0, 0, 800, 600)
                                            styleMask:NSWindowStyleMaskTitled
                                              backing:NSBackingStoreBuffered defer:NO];
        [window center];
        [window makeKeyAndOrderFront:nil];
        [NSApp activateIgnoringOtherApps:YES];
        whenReady(^{
            if (directory) acceptIcon(directory);
            else exercise(0);
        }, 100);
        [NSApp run];
    }
}
