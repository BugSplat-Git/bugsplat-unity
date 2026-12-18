#import <Foundation/Foundation.h>
#import <dlfcn.h>
#import <objc/runtime.h>
#import <signal.h>

static Class GetBugSplatClass() {
    static Class cls = nil;
    static dispatch_once_t onceToken;
    dispatch_once(&onceToken, ^{
        cls = NSClassFromString(@"BugSplat");
        if (!cls) {
            NSString *frameworksPath = [[NSBundle mainBundle] privateFrameworksPath];
            NSString *plugInsPath = [[NSBundle mainBundle] builtInPlugInsPath];

            NSArray *searchPaths = @[
                [frameworksPath stringByAppendingPathComponent:@"BugSplat-macOS.dylib"],
                [plugInsPath stringByAppendingPathComponent:@"BugSplat-macOS.dylib"],
            ];

            for (NSString *path in searchPaths) {
                void *handle = dlopen([path UTF8String], RTLD_LAZY);
                if (handle) {
                    cls = NSClassFromString(@"BugSplat");
                    if (cls) break;
                }
            }

            if (!cls) {
                NSLog(@"BugSplat: Failed to load BugSplat-macOS.dylib: %s", dlerror());
            }
        }
    });
    return cls;
}

static id GetBugSplatInstance() {
    Class cls = GetBugSplatClass();
    if (!cls) return nil;
    return [cls performSelector:@selector(shared)];
}

// The array owns the tracked paths, so they stay alive whether or not this file is compiled with ARC.
static NSMutableArray<NSString *> *LogFilePaths() {
    static NSMutableArray<NSString *> *paths = nil;
    static dispatch_once_t onceToken;
    dispatch_once(&onceToken, ^{
        paths = [[NSMutableArray alloc] init];
    });
    return paths;
}

static void AddLogFilePath(NSString *path) {
    if (path.length == 0) return;

    NSMutableArray<NSString *> *paths = LogFilePaths();
    @synchronized (paths) {
        if (![paths containsObject:path]) {
            [paths addObject:path];
        }
    }
}

static void RemoveLogFilePath(NSString *path) {
    if (path.length == 0) return;

    NSMutableArray<NSString *> *paths = LogFilePaths();
    @synchronized (paths) {
        [paths removeObject:path];
    }
}

// Files attached whole, such as the replay and the app's persistent-data files. Only log files are
// read from the end: a binary file cut at the front is unreadable.
static NSMutableArray<NSString *> *WholeFilePaths() {
    static NSMutableArray<NSString *> *paths = nil;
    static dispatch_once_t onceToken;
    dispatch_once(&onceToken, ^{
        paths = [[NSMutableArray alloc] init];
    });
    return paths;
}

static void AddWholeFilePath(NSString *path) {
    if (path.length == 0) return;

    NSMutableArray<NSString *> *paths = WholeFilePaths();
    @synchronized (paths) {
        if (![paths containsObject:path]) {
            [paths addObject:path];
        }
    }
}

static void RemoveWholeFilePath(NSString *path) {
    if (path.length == 0) return;

    NSMutableArray<NSString *> *paths = WholeFilePaths();
    @synchronized (paths) {
        [paths removeObject:path];
    }
}

// The path Unity writes this session's Player.log to. Kept apart from the generic list because it
// is the one tracked path whose contents are wrong by the time the delegate runs: a macOS crash
// report uploads at the NEXT launch, and by then Unity has renamed the crashed session's log to
// Player-prev.log and started a fresh Player.log that knows nothing about the crash.
static NSString *_playerLogPath = nil;

static void SetPlayerLogPath(NSString *path) {
    if (path.length == 0) return;
#if !__has_feature(objc_arc)
    [_playerLogPath release];
#endif
    _playerLogPath = [path copy];
}

// Unity keeps exactly one rotated log, as a sibling of Player.log.
static NSString *PreviousSessionPlayerLogPath(NSString *playerLogPath) {
    if (playerLogPath.length == 0) return nil;
    return [[playerLogPath stringByDeletingLastPathComponent] stringByAppendingPathComponent:@"Player-prev.log"];
}

// Each launch records which file Player.log was, together with the session ID it belongs to, so
// the delegate can tell whether Player-prev.log is the crashed session's log. It is a single
// record under one defaults key, not a per-session map: Unity keeps exactly one rotated log, so
// only the most recent launch's record can ever match. Unity rotates by renaming, which keeps
// the inode and creation date, so the identity survives to the next launch. The case this
// catches: the app crashes again before BugSplat starts, so that session is never recorded and
// its rotation leaves a different file behind. Attaching that file would describe the wrong
// session; the check turns it into no attachment instead.
static NSString *const kSessionLogRecordKey = @"com.bugsplat.unity.sessionLog";
static NSString *const kRecordSessionID = @"sessionID";
static NSString *const kRecordInode = @"inode";
static NSString *const kRecordCreated = @"created";

// Written by the previous launch that reached this code. Loaded before -start, because -start is
// where the delegate runs, and this launch's own record must not replace it until afterwards.
static NSDictionary *_previousSessionLogRecord = nil;

static NSDictionary *IdentityOfFile(NSString *path) {
    if (path.length == 0) return nil;
    NSDictionary *attrs = [[NSFileManager defaultManager] attributesOfItemAtPath:path error:nil];
    NSNumber *inode = attrs[NSFileSystemFileNumber];
    NSDate *created = attrs[NSFileCreationDate];
    if (!inode || !created) return nil;
    return @{ kRecordInode: inode, kRecordCreated: @([created timeIntervalSince1970]) };
}

static BOOL IdentityMatches(NSDictionary *record, NSDictionary *identity) {
    if (!record || !identity) return NO;
    if (![record[kRecordInode] isEqual:identity[kRecordInode]]) return NO;
    // Sessions are launches apart; one second of slack covers any plist round-trip loss.
    double recorded = [record[kRecordCreated] doubleValue];
    double actual = [identity[kRecordCreated] doubleValue];
    double drift = recorded - actual;
    return (drift < 0 ? -drift : drift) < 1.0;
}

// YES when Player-prev.log is shown to be the crashed session's log, or when there is nothing to
// compare against (a report or a launch predating this check), where it is the best available
// guess and matches what every earlier version attached. NO only when the evidence says the file
// belongs to a different session.
static BOOL PreviousLogBelongsToSession(NSUUID *crashedSessionID, NSString *previousLogPath) {
    NSDictionary *record = _previousSessionLogRecord;
    if (!crashedSessionID || !record) return YES;

    if (![record[kRecordSessionID] isEqualToString:crashedSessionID.UUIDString]) return NO;
    return IdentityMatches(record, IdentityOfFile(previousLogPath));
}

static void RecordCurrentSessionLog(id bugsplat, NSString *playerLogPath) {
    NSUserDefaults *defaults = [NSUserDefaults standardUserDefaults];

    NSString *sessionID = nil;
    if ([bugsplat respondsToSelector:@selector(sessionID)]) {
        sessionID = [[bugsplat valueForKey:@"sessionID"] UUIDString];
    }
    NSDictionary *identity = IdentityOfFile(playerLogPath);

    // A record that cannot be completed is removed rather than left stale: no record means the
    // next launch attaches on best effort, which is better than comparing against the wrong launch.
    if (sessionID.length == 0 || !identity) {
        [defaults removeObjectForKey:kSessionLogRecordKey];
        return;
    }

    [defaults setObject:@{ kRecordSessionID: sessionID,
                           kRecordInode: identity[kRecordInode],
                           kRecordCreated: identity[kRecordCreated] }
                 forKey:kSessionLogRecordKey];
}

static const unsigned long long kMaxLogAttachmentSizeBytes = 10ull * 1024ull * 1024ull;

static NSData *ReadLogTail(NSString *path) {
    NSFileHandle *fh = [NSFileHandle fileHandleForReadingAtPath:path];
    if (!fh) return nil;

    @try {
        unsigned long long fileSize = [fh seekToEndOfFile];
        unsigned long long readSize = MIN(fileSize, kMaxLogAttachmentSizeBytes);

        if (fileSize > readSize) {
            [fh seekToFileOffset:(fileSize - readSize)];
        } else {
            [fh seekToFileOffset:0];
        }

        NSData *data = [fh readDataToEndOfFile];
        [fh closeFile];
        return data;
    } @catch (__unused NSException *e) {
        [fh closeFile];
        return nil;
    }
}

// Creates a BugSplatAttachment through the runtime (this file doesn't link BugSplat) and adds it.
static void AddAttachment(NSMutableArray *attachments, Class attachmentClass, NSMethodSignature *sig, SEL initSel,
                          NSString *filename, NSData *data, NSString *contentType) {
    NSInvocation *inv = [NSInvocation invocationWithMethodSignature:sig];
    [inv setSelector:initSel];
    [inv setArgument:&filename atIndex:2];
    [inv setArgument:&data atIndex:3];
    [inv setArgument:&contentType atIndex:4];

    id rawAttachment = [attachmentClass alloc];
    [inv invokeWithTarget:rawAttachment];

    __unsafe_unretained id result = nil;
    [inv getReturnValue:&result];

    if (result) {
        [attachments addObject:result];
#if !__has_feature(objc_arc)
        [result release];
#endif
    }
}

static NSArray *AttachmentsForCrashedSession(NSUUID *crashedSessionID) {
    Class attachmentClass = NSClassFromString(@"BugSplatAttachment");
    if (!attachmentClass) return @[];

    SEL initSel = @selector(initWithFilename:attachmentData:contentType:);
    NSMethodSignature *sig = [attachmentClass instanceMethodSignatureForSelector:initSel];
    if (!sig) return @[];

    NSMutableArray<NSString *> *tracked = LogFilePaths();
    NSArray<NSString *> *paths = nil;
    @synchronized (tracked) {
        paths = [NSArray arrayWithArray:tracked];
    }

    NSMutableArray *attachments = [NSMutableArray array];
    NSFileManager *fileManager = [NSFileManager defaultManager];

    for (NSString *trackedPath in paths) {
        NSString *path = trackedPath;
        // Reported under the tracked name: on the report this is the crashed session's Player.log,
        // and "-prev" only describes when it was read.
        NSString *filename = [trackedPath lastPathComponent];

        if (_playerLogPath && [trackedPath isEqualToString:_playerLogPath]) {
            // Read the crashed session's log, not the one this launch is writing.
            path = PreviousSessionPlayerLogPath(trackedPath);

            if (!PreviousLogBelongsToSession(crashedSessionID, path)) {
                NSLog(@"BugSplat: Player-prev.log is not the crashed session's log (the app was "
                      @"relaunched and crashed again before BugSplat started); omitting Player.log "
                      @"rather than attaching the wrong one.");
                continue;
            }
        }

        // Existence is checked here rather than at attach time so a log file created after init still attaches.
        if (![fileManager fileExistsAtPath:path]) continue;

        NSData *data = ReadLogTail(path);
        if (!data || data.length == 0) continue;

        AddAttachment(attachments, attachmentClass, sig, initSel, filename, data, @"text/plain");
    }

    NSMutableArray<NSString *> *trackedWhole = WholeFilePaths();
    NSArray<NSString *> *wholePaths = nil;
    @synchronized (trackedWhole) {
        wholePaths = [NSArray arrayWithArray:trackedWhole];
    }

    for (NSString *path in wholePaths) {
        NSData *data = [NSData dataWithContentsOfFile:path options:NSDataReadingMappedIfSafe error:nil];
        if (!data || data.length == 0) continue;

        AddAttachment(attachments, attachmentClass, sig, initSel, [path lastPathComponent], data,
                      @"application/octet-stream");
    }

    return attachments;
}

// bugsplat-apple prefers the sessionID variant when the delegate responds to it, and passes the
// ID of the session that crashed. The plain variant stays for dylibs that predate it.
static NSArray *DelegateAttachmentsForBugSplatSession(id self, SEL _cmd, id bugSplat, NSUUID *sessionID) {
    return AttachmentsForCrashedSession(sessionID);
}

static NSArray *DelegateAttachmentsForBugSplat(id self, SEL _cmd, id bugSplat) {
    return AttachmentsForCrashedSession(nil);
}

// Delegate class built at runtime so the bridge does not have to link or import BugSplat's headers.
static id _delegateInstance = nil;

static id EnsureDelegate() {
    static dispatch_once_t onceToken;
    dispatch_once(&onceToken, ^{
        Class delegateClass = objc_allocateClassPair([NSObject class], "BugSplatUnityDelegate", 0);
        if (!delegateClass) return;

        Protocol *proto = NSProtocolFromString(@"BugSplatDelegate");
        if (proto) {
            class_addProtocol(delegateClass, proto);
        }
        class_addMethod(delegateClass, @selector(attachmentsForBugSplat:),
                        (IMP)DelegateAttachmentsForBugSplat, "@@:@");
        class_addMethod(delegateClass, @selector(attachmentsForBugSplat:sessionID:),
                        (IMP)DelegateAttachmentsForBugSplatSession, "@@:@@");
        objc_registerClassPair(delegateClass);

        // BugSplat's delegate property is weak, so this instance is never released.
        _delegateInstance = [[delegateClass alloc] init];
    });
    return _delegateInstance;
}

// bugsplat-apple's SIGILL handler, as -start installed it. See _restoreBugSplatSIGILLForMono.
static struct sigaction _bugsplatSIGILL;

// Set once a Mono player has handed its signals to bugsplat-apple. Process-wide, because -start runs
// only once per process: a later BugSplat client must not reset the signals again.
static bool _monoSignalsHandedOver = false;

static void SetValueForAttribute(NSString *v, const char* key) {
    id bugsplat = GetBugSplatInstance();
    if (!bugsplat) return;

    NSString *k = [NSString stringWithUTF8String:(key ?: "")];

    SEL sel = @selector(setValue:forAttribute:);
    if ([bugsplat respondsToSelector:sel]) {
        NSMethodSignature *sig = [bugsplat methodSignatureForSelector:sel];
        NSInvocation *inv = [NSInvocation invocationWithMethodSignature:sig];
        [inv setSelector:sel];
        [inv setArgument:&v atIndex:2];
        [inv setArgument:&k atIndex:3];
        [inv invokeWithTarget:bugsplat];
    }
}

extern "C" {
    void _startBugSplat(const char* database, const char* application, const char* version, const char* logFilePath,
                           int autoSubmitCrashReport, int autoSubmitFatalHangReport,
                           float hangDetectionThresholdSeconds) {
        id bugsplat = GetBugSplatInstance();
        if (!bugsplat) {
            NSLog(@"BugSplat: BugSplat class not available");
            return;
        }

        NSString *db = [NSString stringWithUTF8String:(database ?: "")];
        NSString *app = [NSString stringWithUTF8String:(application ?: "")];
        NSString *ver = [NSString stringWithUTF8String:(version ?: "")];

        [bugsplat setValue:db forKey:@"bugSplatDatabase"];
        [bugsplat setValue:app forKey:@"applicationName"];
        [bugsplat setValue:ver forKey:@"applicationVersion"];

        // Report fatal main-thread hangs. Coupled to macOS native crash reporting:
        // _startBugSplat is only invoked when UseNativeCrashReportingForMac is enabled.
        // Must be set before -start, which Unity calls on the main thread — the tracker
        // captures the main thread's Mach port there. respondsToSelector first: setValue:forKey:
        // against an older BugSplat-macOS.dylib without the property would raise
        // NSUnknownKeyException rather than silently doing nothing.
        if ([bugsplat respondsToSelector:@selector(setEnableHangDetection:)]) {
            [bugsplat setValue:@YES forKey:@"enableHangDetection"];
            // Must be set before -start, same as the flags above: the tracker reads it at start.
            // Guarded separately from enableHangDetection - the two are different keys, and
            // setValue:forKey: on a key the dylib lacks raises NSUnknownKeyException rather than
            // failing quietly. They shipped together, but that is not something to rely on.
            if (hangDetectionThresholdSeconds > 0 &&
                [bugsplat respondsToSelector:@selector(setHangDetectionThreshold:)]) {
                [bugsplat setValue:@(hangDetectionThresholdSeconds) forKey:@"hangDetectionThreshold"];
            }
        }

        // Both of these are read while -start scans the previous session's pending reports, so they
        // have to be applied here rather than by a setter called after the constructor returns.
        // Negative means the caller expressed no preference, so leave bugsplat-apple's own
        // per-platform default in place rather than picking one for them.
        if (autoSubmitCrashReport >= 0) {
            [bugsplat setValue:(autoSubmitCrashReport ? @YES : @NO) forKey:@"autoSubmitCrashReport"];
        }

        if (autoSubmitFatalHangReport >= 0 &&
            [bugsplat respondsToSelector:@selector(setAutoSubmitFatalHangReport:)]) {
            [bugsplat setValue:(autoSubmitFatalHangReport ? @YES : @NO)
                        forKey:@"autoSubmitFatalHangReport"];
        } else if (autoSubmitFatalHangReport == 0) {
            NSLog(@"BugSplat: this BugSplat-macOS.dylib predates autoSubmitFatalHangReport; "
                  @"fatal hang reports will continue to upload without asking.");
        }

        // Set up the attachment delegate BEFORE start so it's available when
        // pending crash reports are processed on launch.
        NSString *playerLog = [NSString stringWithUTF8String:(logFilePath ?: "")];
        SetPlayerLogPath(playerLog);
        AddLogFilePath(playerLog);
        [bugsplat setValue:EnsureDelegate() forKey:@"delegate"];

        // The delegate runs inside -start and must compare against the previous launch's record.
#if !__has_feature(objc_arc)
        [_previousSessionLogRecord release];
#endif
        _previousSessionLogRecord =
            [[[NSUserDefaults standardUserDefaults] dictionaryForKey:kSessionLogRecordKey] copy];

        [bugsplat performSelector:@selector(start)];
        sigaction(SIGILL, NULL, &_bugsplatSIGILL);

        RecordCurrentSessionLog(bugsplat, playerLog);
    }

    void _setNativeAttribute(const char* key, const char* value) {
        SetValueForAttribute([NSString stringWithUTF8String:(value ?: "")], key);
    }

    void _removeNativeAttribute(const char* key) {
        SetValueForAttribute(nil, key);
    }

    void _setNativeUser(const char* user) {
        id bugsplat = GetBugSplatInstance();
        if (!bugsplat) return;
        [bugsplat setValue:[NSString stringWithUTF8String:(user ?: "")] forKey:@"userName"];
    }

    void _setNativeEmail(const char* email) {
        id bugsplat = GetBugSplatInstance();
        if (!bugsplat) return;
        [bugsplat setValue:[NSString stringWithUTF8String:(email ?: "")] forKey:@"userEmail"];
    }

    void _setNativeNotes(const char* notes) {
        id bugsplat = GetBugSplatInstance();
        if (!bugsplat) return;
        [bugsplat setValue:[NSString stringWithUTF8String:(notes ?: "")] forKey:@"notes"];
    }

    void _setNativeKey(const char* key) {
        id bugsplat = GetBugSplatInstance();
        if (!bugsplat) return;
        [bugsplat setValue:[NSString stringWithUTF8String:(key ?: "")] forKey:@"appKey"];
    }

    // Tells the bridge which tracked path is Unity's Player.log without attaching it, so the
    // Player-prev.log substitution applies even when CapturePlayerLog was off at start and is
    // turned on later through AttachNativeLogFile. Called before _startBugSplat regardless of
    // whether the log is being captured.
    void _setNativePlayerLogPath(const char* path) {
        SetPlayerLogPath([NSString stringWithUTF8String:(path ?: "")]);
    }

    // Mono players only, called right before _startBugSplat. Afterwards the caller reinstalls
    // Mono's signal handlers (Mono.Runtime.InstallSignalHandlers), so Mono sees every fault first:
    // it turns its own into managed exceptions and passes the rest to bugsplat-apple. Returns 0,
    // having changed nothing, when this Mono or BugSplat-macOS.dylib lacks what that needs.
    // Returns 2, also changing nothing, when an earlier client already did the handover: -start
    // does nothing the second time, so resetting the signals then would remove bugsplat-apple's
    // handlers for good. The caller then skips the reinstall too.
    int _useBSDSignalHandlersForMono() {
        if (_monoSignalsHandedOver) {
            return 2;
        }

        id bugsplat = GetBugSplatInstance();
        void (*setSignalChaining)(int) = (void (*)(int))dlsym(RTLD_DEFAULT, "mono_set_signal_chaining");
        void (*setCrashChaining)(int) = (void (*)(int))dlsym(RTLD_DEFAULT, "mono_set_crash_chaining");
        if (!bugsplat || ![bugsplat respondsToSelector:@selector(setUseBSDSignalHandlers:)] ||
            !setSignalChaining || !setCrashChaining) {
            return 0;
        }

        // Signal chaining makes Mono save the handlers it replaces and pass them the faults that
        // are not its own. Crash chaining off makes it pass a native crash on at once, rather than
        // first writing its own crash dump from inside the signal handler.
        setSignalChaining(1);
        setCrashChaining(0);

        // The signals Mono installs handlers for. Back to the default action, so bugsplat-apple saves
        // that rather than Mono's handler as the one to call after writing a report: once Mono
        // reinstalls its handlers, the ones Mono chains to are bugsplat-apple's, and the two would
        // call each other forever.
        const int monoSignals[] = { SIGABRT, SIGBUS, SIGFPE, SIGILL, SIGQUIT, SIGSEGV };
        for (int signo : monoSignals) {
            signal(signo, SIG_DFL);
        }

        [bugsplat setValue:@YES forKey:@"useBSDSignalHandlers"];
        _monoSignalsHandedOver = true;
        return 1;
    }

    // Mono players only, called after Mono's signal handlers are reinstalled. Mono's SIGILL handler,
    // unlike its others, writes Mono's crash dump and aborts without passing the fault on, so an
    // illegal instruction (ud2 on x86_64, udf on arm64) would never reach bugsplat-apple. Mono does
    // not use SIGILL for managed code, so bugsplat-apple gets it back.
    void _restoreBugSplatSIGILLForMono() {
        sigaction(SIGILL, &_bugsplatSIGILL, NULL);
    }

    void _attachNativeLogFile(const char* path) {
        AddLogFilePath([NSString stringWithUTF8String:(path ?: "")]);

        id bugsplat = GetBugSplatInstance();
        if (!bugsplat) return;

        [bugsplat setValue:EnsureDelegate() forKey:@"delegate"];
    }

    void _detachNativeLogFile(const char* path) {
        RemoveLogFilePath([NSString stringWithUTF8String:(path ?: "")]);
    }

    void _attachNativeFile(const char* path) {
        AddWholeFilePath([NSString stringWithUTF8String:(path ?: "")]);

        id bugsplat = GetBugSplatInstance();
        if (!bugsplat) return;

        [bugsplat setValue:EnsureDelegate() forKey:@"delegate"];
    }

    void _detachNativeFile(const char* path) {
        RemoveWholeFilePath([NSString stringWithUTF8String:(path ?: "")]);
    }

    void _crashNative() {
        char *ptr = 0;
        *ptr += 1;
    }

    void _hangNative() {
        // Sample test hook: wedge the main thread. Unlike iOS, macOS has no watchdog that kills a
        // beachballing app, so a hang is only ever uploaded if the user force-quits it. The window
        // is about to stop drawing, so the instructions go to the log rather than on screen — and
        // deliberately not to an NSAlert, which would pull AppKit into a plugin that isn't linked
        // against it.
        NSLog(@"BugSplat: blocking the main thread indefinitely. To upload a hang report, force-quit "
              @"this app while it is frozen (Option-Command-Escape), then relaunch. Waiting the hang "
              @"out instead sends nothing - fatal hangs only.");

        // sleepUntilDate keeps the CPU idle while frozen (unlike a spin loop); the runloop still
        // stalls, so the hang tracker persists a report that uploads after a force-quit.
        [NSThread sleepUntilDate:[NSDate distantFuture]];
    }
}
