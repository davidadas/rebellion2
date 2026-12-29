#import <AppKit/AppKit.h>
#import <UniformTypeIdentifiers/UniformTypeIdentifiers.h>

// The managed caller owns the request and polls it on Unity's main thread.
// AppKit never calls back into managed code, including during domain teardown.
@interface RebellionFileRequest : NSObject
@property(nonatomic, strong) NSSavePanel *panel;
@property(nonatomic, copy) NSString *path;
@property(nonatomic) BOOL finished;
@end

@implementation RebellionFileRequest
@end

// Keep these values in sync with ContentEditorFileDialog.
enum DialogKind { OpenFile, OpenFolder, SaveFile };

void *RebellionBeginDialog(int kind, const char *directory, const char *name,
                           const char *extensions) {
    if (![NSThread isMainThread]) return NULL;
    NSWindow *parent = NSApp.keyWindow ?: NSApp.mainWindow;
    if (!parent || parent.attachedSheet || parent.sheetParent) return NULL;

    RebellionFileRequest *request = [RebellionFileRequest new];
    NSSavePanel *panel;
    if (kind == SaveFile) {
        panel = NSSavePanel.savePanel;
        if (name) panel.nameFieldStringValue = @(name);
    } else {
        NSOpenPanel *open = NSOpenPanel.openPanel;
        open.canChooseFiles = kind == OpenFile;
        open.canChooseDirectories = kind == OpenFolder;
        open.allowsMultipleSelection = NO;
        panel = open;
    }
    if (directory && *directory)
        panel.directoryURL = [NSURL fileURLWithPath:@(directory) isDirectory:YES];
    if (extensions && *extensions) {
        NSMutableOrderedSet *types = [NSMutableOrderedSet orderedSet];
        for (NSString *extension in [@(extensions) componentsSeparatedByString:@","]) {
            UTType *type = [UTType typeWithFilenameExtension:extension];
            if (type) [types addObject:type];
        }
        if (types.count) panel.allowedContentTypes = types.array;
    }

    request.panel = panel;
    __weak RebellionFileRequest *weakRequest = request;
    [panel beginSheetModalForWindow:parent completionHandler:^(NSModalResponse response) {
        RebellionFileRequest *result = weakRequest;
        if (response == NSModalResponseOK) result.path = result.panel.URL.path;
        result.finished = YES;
    }];
    return (__bridge_retained void *)request;
}

// The path is borrowed until the managed caller releases the request.
int RebellionPollDialog(void *handle, const char **path) {
    RebellionFileRequest *request = (__bridge RebellionFileRequest *)handle;
    *path = request.path.UTF8String;
    return request.finished;
}

void RebellionReleaseDialog(void *handle) {
    RebellionFileRequest *request = (__bridge_transfer RebellionFileRequest *)handle;
    if (!request.finished) [request.panel cancel:nil];
}
