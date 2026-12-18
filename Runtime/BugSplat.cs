using BugSplatUnity.Runtime.Breadcrumbs;
using BugSplatUnity.Runtime.Client;
using BugSplatUnity.Runtime.Native;
using BugSplatUnity.Runtime.Replay;
using BugSplatUnity.Runtime.Reporter;
using BugSplatUnity.Runtime.Settings;
using BugSplatUnity.Runtime.Util;
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using UnityEngine;

[assembly: InternalsVisibleTo("BugSplat.Unity.RuntimeTests")]
[assembly: InternalsVisibleTo("BugSplat.Unity.Editor")]
[assembly: InternalsVisibleTo("BugSplat.Unity.EditorTests")]
namespace BugSplatUnity
{
    /// <summary>
    /// BugSplat crash and exception reporting for Unity.
    ///
    /// Two layers over one native SDK. Native crashes, hangs and non-fatal captures are handled by
    /// bugsplat-native: an out-of-process BugSplatMonitor writes the dump on Windows, macOS, Linux
    /// and Android (an in-process handler does on iOS), BugSplatReporter shows the dialog on
    /// desktop, and every report uploads through BugSplat's presigned-URL flow. Managed exceptions
    /// are captured by the .NET handler and, in a player, posted through the same native SDK as
    /// structured reports; in the editor and on WebGL they post directly over HTTP.
    /// </summary>
    public partial class BugSplat
    {
        /// <summary>
        /// A list of files to be uploaded every time Post is called
        /// </summary>
        public List<FileInfo> Attachments
        {
            get
            {
                return clientSettings.Attachments;
            }
        }

        /// <summary>
        /// A dictionary of key values pairs to be added every time Post is called.
        /// Attributes are synced to the native crash reporter as they change, including removals and
        /// <c>Clear</c> (see <see cref="RemoveNativeAttribute"/>), so the value at the instant of a
        /// crash is what the crash report carries. Safe to use from any thread.
        /// </summary>
        public IDictionary<string, string> Attributes
        {
            get
            {
                return clientSettings.Attributes;
            }
        }

        /// <summary>
        /// Upload Editor.log when Post is called
        /// </summary>
        public bool CaptureEditorLog
        {
            get
            {
                return clientSettings.CaptureEditorLog;
            }
            set
            {
                clientSettings.CaptureEditorLog = value;
            }
        }

        /// <summary>
        /// Upload Player.log when Post is called. With native crash reporting running this also
        /// attaches or detaches it from native crash reports, so the two stay in agreement.
        /// </summary>
        public bool CapturePlayerLog
        {
            get
            {
                return clientSettings.CapturePlayerLog;
            }
            set
            {
                clientSettings.CapturePlayerLog = value;
                SetNativePlayerLogAttachment(value);
            }
        }

        /// <summary>
        /// Take a screenshot and upload it when Post is called
        /// </summary>
        public bool CaptureScreenshots
        {
            get
            {
                return clientSettings.CaptureScreenshots;
            }
            set
            {
                clientSettings.CaptureScreenshots = value;
            }
        }

        /// <summary>
        /// Determines whether BugSplat should post exceptions when user is in the Unity editor.
        /// </summary>
        public bool PostExceptionsInEditor
        {
            get
            {
                return clientSettings.PostExceptionsInEditor;
            }
            set
            {
                clientSettings.PostExceptionsInEditor = value;
            }
        }

        /// <summary>
        /// A guard that decides whether a C# exception is posted, and must be able to handle null (logged exceptions arrive without an Exception object).
        /// The default posts each distinct exception (same type and call stack, ignoring the message) at most once every 10 seconds, and at most 20 reports
        /// in any 60 seconds; the next report of an exception that was skipped carries the skipped count in the SuppressedDuplicateReports attribute.
        /// Assigning your own guard replaces all of this.
        /// </summary>
        public Func<Exception, bool> ShouldPostException
        {
            get
            {
                return clientSettings.ShouldPostException;
            }
            set
            {
                clientSettings.ShouldPostException = value;
            }
        }

        public string Description
        {
            get
            {
                return clientSettings.Description;
            }
            set
            {
                clientSettings.Description = value;
                SetNativeDescription(value);
                webAssemblyCrashReporter?.Sync();
            }
        }

        public string Email
        {
            get
            {
                return clientSettings.Email;
            }
            set
            {
                clientSettings.Email = value;
                SetNativeEmail(value);
                webAssemblyCrashReporter?.Sync();
            }
        }

        public string Key
        {
            get
            {
                return clientSettings.Key;
            }
            set
            {
                clientSettings.Key = value;
                SetNativeKey(value);
                webAssemblyCrashReporter?.Sync();
            }
        }

        public int LogFileMaxSizeMB
        {
            get
            {
                return clientSettings.LogFileMaxSizeMB;
            }
            set
            {
                clientSettings.LogFileMaxSizeMB = value;
            }
        }

        public string Notes
        {
            get
            {
                return clientSettings.Notes;
            }
            set
            {
                clientSettings.Notes = value;
                SetNativeNotes(value);
                webAssemblyCrashReporter?.Sync();
            }
        }

        public string User
        {
            get
            {
                return clientSettings.User;
            }
            set
            {
                clientSettings.User = value;
                SetNativeUser(value);
                webAssemblyCrashReporter?.Sync();
            }
        }

        /// <summary>
        /// The OS and hardware the game is running on, as a first-class report property next to
        /// User and Email - "Windows 11 (10.0.26200) x64", "Android 14 (API 34) arm64-v8a; Google
        /// Pixel 8". Detected by the native SDK; set it to override, or set null to restore
        /// detection. Empty when native crash reporting is not running.
        /// </summary>
        public string Environment
        {
            get
            {
                return environmentOverride ?? NativeCrashReporter.GetEnvironment() ?? string.Empty;
            }
            set
            {
                environmentOverride = value;
                if (nativeCrashReportingEnabled) NativeCrashReporter.SetEnvironment(value);
            }
        }

        private static readonly StringComparer nativeAttachmentPathComparer =
#if UNITY_STANDALONE_WIN || UNITY_GAMECORE
            StringComparer.OrdinalIgnoreCase;
#else
            StringComparer.Ordinal;
#endif

        // The same case rule as nativeAttachmentPathComparer, for the APIs that take a comparison.
        private const StringComparison nativeAttachmentPathComparison =
#if UNITY_STANDALONE_WIN || UNITY_GAMECORE
            StringComparison.OrdinalIgnoreCase;
#else
            StringComparison.Ordinal;
#endif

        /// <summary>
        /// Kept so code written for earlier versions compiles. bugsplat-native keeps the replay frames in memory and
        /// writes no file, so this setting has no effect.
        /// </summary>
        public static string ReplayDirectoryOverride { get; set; }

        /// <summary>
        /// Experimental: the replay API and file format may change. True when replay is configured and supported
        /// here, so frames are being kept and attached to reports. Replay is off by default; see CaptureReplay on
        /// BugSplatOptions.
        /// </summary>
        public bool ReplayEnabled => replay != null;

        /// <summary>
        /// Experimental. True while replay capture is paused with PauseReplay.
        /// </summary>
        public bool ReplayPaused => replay?.Paused ?? false;

        /// <summary>
        /// Experimental. The start of the replay buffer: one replay.bsr blob holding the most recent frames, in the
        /// native memory bugsplat-native writes. A crash handler can copy ReplayBufferSize bytes from here raw at
        /// any time; the format rejects a frame torn by a write in progress. Read it when you copy, not earlier: the
        /// memory is never freed, but a new recording moves the frames elsewhere. IntPtr.Zero when replay is off.
        /// </summary>
        public IntPtr ReplayBuffer => replay != null ? NativeRings.Buffer(true, out _) : IntPtr.Zero;

        /// <summary>
        /// Experimental. The size of ReplayBuffer in bytes, or 0 when replay is off.
        /// </summary>
        public int ReplayBufferSize
        {
            get
            {
                if (replay == null)
                {
                    return 0;
                }

                NativeRings.Buffer(true, out var size);
                return size;
            }
        }

        /// <summary>
        /// Null: bugsplat-native reads the frames from memory, so no file is kept.
        /// </summary>
        public string ReplayFilePath => null;

        /// <summary>
        /// Experimental. Stop capturing replay frames. Replay takes screenshots of everything on the screen, so call
        /// this while a screen shows personal data, such as chat, account or payment details. Frames already captured
        /// are kept. Safe to call from any thread, and a no-op when replay is off.
        /// </summary>
        public void PauseReplay()
        {
            replay?.Pause();
        }

        /// <summary>
        /// Experimental. Resume replay capture after PauseReplay.
        /// </summary>
        public void ResumeReplay()
        {
            replay?.Resume();
        }

        /// <summary>
        /// Experimental. A consistent copy of ReplayBuffer, ready to attach to a report as replay.bsr, or null
        /// when replay is off. Safe to call from any thread.
        /// </summary>
        public byte[] GetReplaySnapshot()
        {
            return replay != null ? NativeRings.Snapshot(true) : null;
        }

        internal ReplayCapture replay;

        /// <summary>
        /// Kept so code written for earlier versions compiles. bugsplat-native keeps breadcrumbs in memory and writes
        /// no file, so this setting has no effect.
        /// </summary>
        public static string BreadcrumbsDirectoryOverride { get; set; }

        /// <summary>
        /// Experimental. The start of the breadcrumbs buffer: one breadcrumbs.bsb blob holding the latest
        /// breadcrumbs, in native memory that never moves and is never freed while the
        /// process runs. A crash handler can copy BreadcrumbsBufferSize bytes from here raw at any time; the format
        /// rejects an entry torn by a write in progress. IntPtr.Zero when breadcrumbs are off, the default; see
        /// CaptureBreadcrumbs on BugSplatOptions.
        /// </summary>
        public IntPtr BreadcrumbsBuffer => BreadcrumbsEnabled ? NativeRings.Buffer(false, out _) : IntPtr.Zero;

        /// <summary>
        /// Experimental. The size of BreadcrumbsBuffer in bytes, or 0 when breadcrumbs are off.
        /// </summary>
        public int BreadcrumbsBufferSize
        {
            get
            {
                if (!BreadcrumbsEnabled)
                {
                    return 0;
                }

                NativeRings.Buffer(false, out var size);
                return size;
            }
        }

        /// <summary>
        /// Null: bugsplat-native reads the breadcrumbs from memory, so no file is kept.
        /// </summary>
        public string BreadcrumbsFilePath => null;

        /// <summary>
        /// Experimental. A consistent copy of BreadcrumbsBuffer, ready to attach to a report as
        /// breadcrumbs.bsb, or null when breadcrumbs are off or none have been added. Safe to call from any
        /// thread.
        /// </summary>
        public byte[] GetBreadcrumbsSnapshot()
        {
            return BreadcrumbsEnabled ? NativeRings.Snapshot(false) : null;
        }

        // The store is shared, so a client built without breadcrumbs must not read what another one captured.
        private bool BreadcrumbsEnabled => breadcrumbSettings.Enabled && BreadcrumbStore.Enabled;

        internal BreadcrumbSettings breadcrumbSettings = new BreadcrumbSettings();

        private IClientSettingsRepository clientSettings;
        internal IExceptionReporter exceptionReporter;
        internal IDotNetStandardFeedbackClient feedbackClient;
        private INativeCrashReportClient nativeCrashReportClient;
        private WebAssemblyCrashReporter webAssemblyCrashReporter;
        private bool nativeCrashReportingEnabled;
        private string environmentOverride;
        private readonly List<string> nativeAttachmentPaths = new List<string>();

        /// <summary>
        /// The native settings this instance was constructed with. Read-only in intent: the native
        /// SDK reads them once at startup, so changing a field afterwards has no effect.
        /// </summary>
        public NativeSettings NativeSettings { get; }

        /// <summary>
        /// Paths resolved from PersistentDataFileAttachmentPaths and passed to the constructor for native
        /// registration, de-duplicated the way the native list is. Registration itself is a no-op in the
        /// editor, so this is the only part of that wiring a PlayMode test can observe.
        /// </summary>
        internal IReadOnlyList<string> NativePersistentDataAttachmentPaths => nativePersistentDataAttachmentPaths.AsReadOnly();
        private readonly List<string> nativePersistentDataAttachmentPaths = new List<string>();
        private readonly string consoleLogPath;
        private bool windowsWerEnabled;

        /// <summary>
        /// True when bugsplat-native started for this process: native crashes, hangs and captures
        /// are reported, and managed reports post through the native SDK. Always false in the
        /// editor and on WebGL; false in a player when the native runtime is missing next to it
        /// (the error is logged at construction).
        /// </summary>
        public bool NativeCrashReportingEnabled => nativeCrashReportingEnabled;

        /// <summary>The bugsplat-native version behind this instance, or empty when it is not running.</summary>
        public string NativeVersion => nativeCrashReportingEnabled ? NativeCrashReporter.Version : string.Empty;

        /// <summary>
        /// True when BugSplat's Windows Error Reporting handler is registered for this process.
        /// Fail-fast terminations — stack buffer overrun (0xC0000409), heap corruption (0xC0000374),
        /// and __fastfail — bypass every in-process crash handler and are reported only when this
        /// is true. Registration requires BugSplatWer.dll next to the game executable and a
        /// machine-wide registry value naming its full path. Always false in the editor and on
        /// non-Windows platforms.
        /// </summary>
        public bool WindowsWerEnabled => windowsWerEnabled;

        /// <summary>
        /// True when this WebGL player reports WebAssembly traps and aborts (memory access out of bounds,
        /// unreachable, out of memory) that end the player before any C# code can run. Always false on
        /// other platforms.
        /// </summary>
        public bool WebAssemblyCrashReportingEnabled => webAssemblyCrashReporter?.Enabled ?? false;

        /// <summary>
        /// Post Exceptions, native crashes and feedback to BugSplat
        /// </summary>
        /// <param name="database">The BugSplat database for your organization</param>
        /// <param name="application">Your application's name (must match value used to upload symbols)</param>
        /// <param name="version">Your application's version (must match value used to upload symbols)</param>
        /// <param name="useNativeCrashReporting">Start bugsplat-native for native crash, hang and capture reporting. Has no effect in the editor or on WebGL.</param>
        /// <param name="capturePlayerLog">Whether to upload Player.log with reports, managed and native alike.</param>
        /// <param name="nativeSettings">Upload policy, dump type, hang detection and the other settings the native SDK reads at startup. Null uses the defaults.</param>
        /// <param name="nativeAttachments">Files to attach to native crash reports from the first moment the reporter runs. Behaves exactly like AttachNativeLogFile afterwards.</param>
        /// <param name="captureWebAssemblyCrashes">Whether to report WebAssembly traps and aborts on WebGL, which end the player before C# can report them. Ignored on other platforms.</param>
        public BugSplat(
            string database,
            string application,
            string version,
            bool useNativeCrashReporting = true,
            bool capturePlayerLog = true,
            NativeSettings nativeSettings = null,
            IEnumerable<string> nativeAttachments = null,
            bool captureWebAssemblyCrashes = true
        )
        {
            if (string.IsNullOrEmpty(database))
            {
                throw new ArgumentException("BugSplat error: database cannot be null or empty");
            }

            if (string.IsNullOrEmpty(application))
            {
                throw new ArgumentException("BugSplat error: application cannot be null or empty");
            }

            if (string.IsNullOrEmpty(version))
            {
                throw new ArgumentException("BugSplat error: version cannot be null or empty");
            }

            NativeSettings = (nativeSettings ?? new NativeSettings()).Clone();

            // Resolved once here so AttachNativeLogFile and DetachNativeLogFile never touch the Unity API,
            // which is main-thread only. Empty on Android, which has no Player.log.
            consoleLogPath = NormalizeNativeAttachmentPath(Application.consoleLogPath);

            var startupAttachments = new List<string>(SeedNativeAttachments(nativeAttachments));

            if (capturePlayerLog && consoleLogPath != null && IndexOfNativeAttachment(consoleLogPath) < 0)
            {
                lock (nativeAttachmentPaths)
                {
                    nativeAttachmentPaths.Add(consoleLogPath);
                }
                startupAttachments.Add(consoleLogPath);
            }

            if (useNativeCrashReporting && NativeCrashReporter.IsSupportedPlatform)
            {
                // Attachments are handed over at init so a crash in the very first frame carries
                // them; everything registered later reaches the reporter through the same
                // per-session manifest, on every platform.
                nativeCrashReportingEnabled = NativeCrashReporter.Initialize(
                    database, application, version, NativeSettings,
                    null, null, null, null, null, null, startupAttachments);

                if (nativeCrashReportingEnabled)
                {
                    windowsWerEnabled = NativeCrashReporter.HasCapability(BugSplatNative.Capability.Wer);
                    ReportWindowsWerStatus();
#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
                    RouteCoreClrFatalErrorsToBugSplat();
#endif

                    // Reports an earlier session could not send go out now, on a background thread.
                    // Manual leaves them for the app's own PostPendingReportsAsync call.
                    if (NativeSettings.UploadPolicy != UploadPolicy.Manual)
                    {
                        NativeCrashReporter.PostPendingReportsAsync();
                    }
                }
                else if (NativeCrashReporter.Unsupported32BitArm || NativeCrashReporter.XboxAddOnMissing)
                {
                    Debug.LogWarning($"BugSplat warning: {NativeCrashReporter.LastError}");
                }
                else
                {
                    // A packaging problem, not a runtime one: the player was built without the
                    // BugSplat runtime next to it. Managed exception reporting continues over HTTP.
                    Debug.LogError(
                        $"BugSplat error: native crash reporting could not start: {NativeCrashReporter.LastError} " +
                        "Native crashes will not be reported; managed exception reporting continues.");
                }
            }

            NativeRings.Started(nativeCrashReportingEnabled, NativeSettings.Breadcrumbs);

#if UNITY_WEBGL
            var webGLClientSettings = new WebGLClientSettingsRepository();
            var webGLExceptionClient = new WebGLExceptionClient(database, application, version);
            var webGLReporter = new WebGLReporter(webGLClientSettings, webGLExceptionClient);
            clientSettings = webGLClientSettings;
            exceptionReporter = webGLReporter;

            webAssemblyCrashReporter = new WebAssemblyCrashReporter(database, application, version, webGLClientSettings);
            webGLClientSettings.ObservableAttributes.Changed += webAssemblyCrashReporter.Sync;
            if (captureWebAssemblyCrashes)
            {
                webAssemblyCrashReporter.Enable();
            }
            else
            {
                webAssemblyCrashReporter.Disable();
            }
#else
            UseDotNetHandler(database, application, version, capturePlayerLog);
#endif
        }

        /// <summary>
        /// Normalizes and de-duplicates the constructor's native attachments into the tracked list, and
        /// returns them so they can be handed to the native reporter at startup.
        /// </summary>
        private string[] SeedNativeAttachments(IEnumerable<string> paths)
        {
            if (paths == null)
            {
                return Array.Empty<string>();
            }

            var seeded = new List<string>();

            lock (nativeAttachmentPaths)
            {
                foreach (var path in paths)
                {
                    var fullPath = NormalizeNativeAttachmentPath(path);

                    if (fullPath == null || IndexOfNativeAttachment(fullPath) >= 0)
                    {
                        continue;
                    }

                    nativeAttachmentPaths.Add(fullPath);
                    seeded.Add(fullPath);
                }
            }

            return seeded.ToArray();
        }

        private void UseDotNetHandler(string database, string application, string version, bool capturePlayerLog)
        {
            var bugsplat = new BugSplatDotNetStandard.BugSplat(database, application, version)
            {
                MinidumpType = BugSplatDotNetStandard.BugSplat.MinidumpTypeId.UnityNativeWindows,
                ExceptionType = BugSplatDotNetStandard.BugSplat.ExceptionTypeId.Unity
            };
            var dotNetStandardClientSettings = new DotNetStandardClientSettingsRepository(bugsplat)
            {
                CapturePlayerLog = capturePlayerLog
            };
            var httpClient = new DotNetStandardClient(bugsplat);

            IDotNetStandardExceptionClient exceptionClient = httpClient;
            IDotNetStandardFeedbackClient feedback = httpClient;
            INativeCrashReportClient minidumpClient = httpClient;

            if (nativeCrashReportingEnabled)
            {
                // One upload path per player: managed exceptions and feedback go through the native
                // SDK's store and uploader. Minidump files posted by hand keep the HTTP client.
                var nativeClient = new NativeReportClient(dotNetStandardClientSettings, httpClient, NativeSettings.ManagedReportFormat);
                exceptionClient = nativeClient;
                feedback = nativeClient;
                minidumpClient = nativeClient;
            }

            clientSettings = dotNetStandardClientSettings;
            exceptionReporter = new DotNetStandardExceptionReporter(dotNetStandardClientSettings, exceptionClient);
            feedbackClient = feedback;
            nativeCrashReportClient = minidumpClient;

            if (clientSettings.Attributes is NativeSyncDictionary<string, string> syncDict)
            {
                syncDict.SetCallback(SetNativeAttribute, RemoveNativeAttribute);
            }
        }

        /// <summary>
        /// Constructs and returns a BugSplat object from BugSplatOptions
        /// </summary>
        /// <param name="options">collection of options which can be used to configure a BugSplat object </param>
        public static BugSplat CreateFromOptions(BugSplatOptions options)
        {
            var application = string.IsNullOrEmpty(options.Application) ? Application.productName : options.Application;
            var version = string.IsNullOrEmpty(options.Version) ? Application.version : options.Version;

            // Resolved before construction so the files reach the native reporter before it starts.
            var persistentDataAttachments = ResolvePersistentDataAttachments(options.PersistentDataFileAttachmentPaths);
            var nativeAttachments = new List<string>();

            foreach (var fileInfo in persistentDataAttachments)
            {
                nativeAttachments.Add(fileInfo.FullName);
            }

            var breadcrumbSettings = BreadcrumbSettings.From(options);
            if (breadcrumbSettings.Enabled && Instance != null && !Instance.breadcrumbSettings.Enabled)
            {
                // Breadcrumbs are shared by every client, and the initialized one decides what is captured.
                breadcrumbSettings.Enabled = false;
                Debug.LogWarning("BugSplat warning: breadcrumbs stay off for this client, because the client from BugSplat.Initialize has them off.");
            }

            var nativeSettings = new NativeSettings
            {
                UploadPolicy = options.UploadPolicy,
                DumpType = options.DumpType,
                HangDetectionTimeoutMs = options.HangDetectionTimeoutMs,
                HangPolicy = options.HangPolicy,
                OpenSupportUrl = options.OpenSupportUrl,
                ManagedReportFormat = options.ManagedReportFormat,
                Breadcrumbs = breadcrumbSettings.Enabled,
            };

            var bugSplat = new BugSplat(
                options.Database,
                application,
                version,
                NativeCrashReportingRequested(options, IsXboxPlayer),
                options.CapturePlayerLog,
                nativeSettings,
                nativeAttachments,
                options.CaptureWebAssemblyCrashes
            )
            {
                Description = options.Description,
                Email = options.Email,
                Key = options.Key,
                Notes = options.Notes,
                User = options.User,
                CaptureEditorLog = options.CaptureEditorLog,
                CapturePlayerLog = options.CapturePlayerLog,
                CaptureScreenshots = options.CaptureScreenshots,
                LogFileMaxSizeMB = options.LogFileMaxSizeMB,
                PostExceptionsInEditor = options.PostExceptionsInEditor
            };

            if (options.Attributes != null)
            {
                foreach (var attribute in options.Attributes)
                {
                    if (attribute == null || string.IsNullOrEmpty(attribute.Name))
                    {
                        continue;
                    }

                    bugSplat.Attributes[attribute.Name] = attribute.Value ?? string.Empty;
                }
            }

            foreach (var fileInfo in persistentDataAttachments)
            {
                // Managed reports read Attachments; native reports were handed these paths through the
                // constructor, before the native reporter started (see nativeAttachments there).
                // nativePersistentDataAttachmentPaths records what was handed over, because native
                // registration is a no-op in the editor and this is what a PlayMode test can observe.
                bugSplat.Attachments.Add(fileInfo);

                var alreadyRecorded = bugSplat.nativePersistentDataAttachmentPaths.FindIndex(
                    recorded => nativeAttachmentPathComparer.Equals(recorded, fileInfo.FullName)) >= 0;
                if (!alreadyRecorded)
                {
                    bugSplat.nativePersistentDataAttachmentPaths.Add(fileInfo.FullName);
                }
            }

            // Not before the constructor, which can throw: capture must not start for a client that was never created.
            // The store is shared: once there is an initialized client its settings hold, and before that a client with
            // breadcrumbs off leaves another client's capture alone.
            if (breadcrumbSettings.Enabled && Instance == null)
            {
                breadcrumbSettings.Apply();
            }

            bugSplat.breadcrumbSettings = breadcrumbSettings;
            bugSplat.UseReplay(CreateReplay(options));

            return bugSplat;
        }

        // Xbox has its own switch: its native library ships in the BugSplat Xbox add-on.
        internal static bool NativeCrashReportingRequested(BugSplatOptions options, bool xboxPlayer) =>
            xboxPlayer ? options.UseNativeCrashReportingForXbox : options.UseNativeCrashReporting;

        private static bool IsXboxPlayer =>
#if UNITY_GAMECORE
            true;
#else
            false;
#endif

        internal delegate bool ReplaySupportCheck(out string reason);

        internal static ReplaySupportCheck IsReplaySupported = ReplayCapture.IsSupported;

        private static ReplayCapture CreateReplay(BugSplatOptions options)
        {
            if (!options.CaptureReplay)
            {
                return null;
            }

            if (!IsReplaySupported(out var reason))
            {
                Debug.Log($"BugSplat info: replay is off because {reason}.");
                return null;
            }

            return new ReplayCapture(new ReplaySettings(
                options.ReplayIntervalMs,
                options.ReplayFrameCount,
                options.ReplaySlotCapacityKB,
                options.ReplayMaxSize));
        }

        internal void UseReplay(ReplayCapture capture)
        {
            if (capture == null)
            {
                return;
            }

            if (!capture.Begin(out var reason))
            {
                Debug.Log($"BugSplat info: replay is off because {reason}.");
                return;
            }

            replay = capture;
        }

        /// <summary>
        /// Resolves PersistentDataFileAttachmentPaths against persistentDataPath, dropping entries that are
        /// absolute, missing, or over the size limit, with a warning for each.
        /// </summary>
        private static List<FileInfo> ResolvePersistentDataAttachments(List<string> persistentDataFileAttachmentPaths)
        {
            var attachments = new List<FileInfo>();

            if (persistentDataFileAttachmentPaths != null)
            {
                foreach (var filePath in persistentDataFileAttachmentPaths)
                {
                    // An empty row in the Inspector list is not an attempt to attach anything.
                    if (string.IsNullOrWhiteSpace(filePath))
                    {
                        continue;
                    }

                    // Entries are relative to Application.persistentDataPath. An absolute path is rejected rather
                    // than resolved: it belongs to the machine that authored the options asset, so it would not
                    // exist on a teammate's machine, in CI, or on a player's device, and the sandboxed platforms
                    // cannot read outside their own container at all.
                    if (Path.IsPathRooted(filePath))
                    {
                        Debug.LogWarning($"Persistent data file attachment \"{filePath}\" is not a relative path, skipping... Paths are relative to Application.persistentDataPath (\"{Application.persistentDataPath}\"), for example \"logs/session.log\".");
                        continue;
                    }

                    var fullFilePath = Path.Combine(Application.persistentDataPath, filePath);
                    var fileInfo = new FileInfo(fullFilePath);

                    // Path.Combine resolves "../outside.log" to a sibling of persistentDataPath, so a
                    // relative-looking entry can still name a file outside it. That is the same problem
                    // as a rooted entry - a path that exists on the authoring machine and nowhere else,
                    // and unreadable on the sandboxed platforms - so it is refused the same way.
                    var persistentDataRoot = new DirectoryInfo(Application.persistentDataPath).FullName
                        .TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
                    if (!fileInfo.FullName.StartsWith(persistentDataRoot, nativeAttachmentPathComparison))
                    {
                        Debug.LogWarning($"Persistent data file attachment \"{filePath}\" resolves to \"{fileInfo.FullName}\", outside Application.persistentDataPath (\"{Application.persistentDataPath}\"), skipping... Paths may not escape it, for example with \"..\".");
                        continue;
                    }

                    var sizeLimit = 100 * 1024 * 1024; // 100 MB
                    if (!fileInfo.Exists)
                    {
                        Debug.LogWarning($"Persistent data file attachment \"{filePath}\" does not exist at \"{fileInfo.FullName}\", skipping...");
                        continue;
                    }
                    if (fileInfo.Length > sizeLimit)
                    {
                        Debug.LogWarning($"Persistent data file attachment \"{filePath}\" (\"{fileInfo.FullName}\") size limit exceeded. Limit is {sizeLimit}, size was {fileInfo.Length}. Skipping...");
                        continue;
                    }

                    attachments.Add(fileInfo);
                }
            }

            return attachments;
        }

        /// <summary>
        /// Event handler that will post the stackTrace to BugSplat if type equals LogType.Exception
        /// </summary>
        /// <param name="logMessage">logMessage provided by logMessageReceived event that will be used as post description</param>
        /// <param name="stackTrace">stackTrace provided by logMessageReceived event</param>
        /// <param name="type">type provided by logMessageReceived event</param>
        public IEnumerator LogMessageReceived(string logMessage, string stackTrace, LogType type)
        {
            yield return exceptionReporter.LogMessageReceived(logMessage, stackTrace, type);
        }

        /// <summary>
        /// Post an Exception to BugSplat
        /// </summary>
        /// <param name="exception">The Exception that will be serialized and posted to BugSplat</param>
        /// <param name="options">Optional parameters that will override the defaults if provided</param>
        /// <param name="callback">Optional callback that will be invoked with the result after the exception is posted to BugSplat</param>
        public IEnumerator Post(Exception exception, IReportPostOptions options = null, Action<ExceptionReporterPostResult> callback = null)
        {
            return exceptionReporter.Post(exception, options, callback);
        }

        /// <summary>
        /// Post user feedback to BugSplat
        /// </summary>
        /// <param name="group">The category the feedback is filed under, such as "Bug", "Friction", "Configuration" or "Idea"</param>
        /// <param name="description">The specifics of this report</param>
        /// <param name="options">Optional parameters that will override the defaults if provided</param>
        /// <param name="callback">Optional callback invoked with the result</param>
        public IEnumerator PostFeedback(string group, string description = "", IReportPostOptions options = null, Action<HttpResponseMessage> callback = null)
        {
            if (feedbackClient == null)
            {
                Debug.LogError("BugSplat error: PostFeedback is not supported on this platform");
                callback?.Invoke(null);
                yield break;
            }

            if (string.IsNullOrWhiteSpace(group))
            {
                Debug.LogError("BugSplat error: PostFeedback group must not be null, empty, or whitespace");
                callback?.Invoke(null);
                yield break;
            }

            var task = feedbackClient.PostFeedback(group, description, options);
            while (!task.IsCompleted)
            {
                yield return null;
            }

            if (task.IsFaulted)
            {
                Debug.LogError($"BugSplat error posting feedback: {task.Exception?.GetBaseException()}");
                callback?.Invoke(null);
            }
            else if (task.IsCanceled)
            {
                Debug.LogError("BugSplat error: PostFeedback task was canceled");
                callback?.Invoke(null);
            }
            else
            {
                callback?.Invoke(task.Result);
            }
        }

        /// <summary>
        /// Post a minidump file to BugSplat over HTTP. Native crashes captured by bugsplat-native
        /// upload themselves; this is for dumps produced elsewhere.
        /// </summary>
        /// <param name="minidump">The minidump file to post</param>
        /// <param name="options">Optional parameters that will override the defaults if provided</param>
        /// <param name="callback">Optional callback that will be invoked with an HttpResponseMessage after the minidump is posted to BugSplat</param>
        public IEnumerator Post(FileInfo minidump, IReportPostOptions options = null, Action<HttpResponseMessage> callback = null)
        {
            if (nativeCrashReportClient == null)
            {
                Debug.Log($"BugSplat info: Post is not implemented on this platform");
                yield return null;
                yield break;
            }

            options = options ?? new ReportPostOptions();
            options.SetNullOrEmptyValues(clientSettings);

            var task = nativeCrashReportClient.Post(minidump, options);
            while (!task.IsCompleted)
            {
                yield return null;
            }

            if (task.IsFaulted)
            {
                Debug.LogError($"BugSplat error: {task.Exception?.GetBaseException()}");
                callback?.Invoke(null);
            }
            else if (task.IsCanceled)
            {
                Debug.LogError("BugSplat error: Post task was canceled");
                callback?.Invoke(null);
            }
            else
            {
                callback?.Invoke(task.Result);
            }
        }

        /// <summary>
        /// Dump the live process out of process and report it like a crash, without crashing. The
        /// game keeps running. Use it to capture the state behind a condition you can detect but
        /// not explain. Returns false when native crash reporting is not running.
        /// </summary>
        public bool CaptureReport()
        {
            return nativeCrashReportingEnabled && NativeCrashReporter.CaptureReport();
        }

        /// <summary>
        /// Tell the hang detector the main thread is alive. BugSplatManager calls this every frame;
        /// call it yourself when you drive BugSplat without the manager and have hang detection on.
        /// </summary>
        public void Heartbeat()
        {
            if (nativeCrashReportingEnabled) NativeCrashReporter.Heartbeat();
        }

        /// <summary>
        /// Watch the calling thread for hangs in addition to the main thread; the thread then calls
        /// Heartbeat at least once per hang timeout. The name appears in the hang report.
        /// </summary>
        public bool WatchThread(string name)
        {
            return nativeCrashReportingEnabled && NativeCrashReporter.WatchThread(name);
        }

        public void UnwatchThread()
        {
            if (nativeCrashReportingEnabled) NativeCrashReporter.UnwatchThread();
        }

        /// <summary>
        /// Upload reports left on disk by earlier sessions (offline, or the MANUAL upload policy),
        /// on a background thread. Runs automatically at construction unless the upload policy is Manual.
        /// </summary>
        public void PostPendingReportsAsync()
        {
            if (nativeCrashReportingEnabled) NativeCrashReporter.PostPendingReportsAsync();
        }

        /// <summary>
        /// Set a key-value attribute on the native crash reporter. Attributes are included in native crash reports.
        /// </summary>
        public void SetNativeAttribute(string key, string value)
        {
            if (!nativeCrashReportingEnabled) return;
            NativeCrashReporter.SetAttribute(key, value);
        }

        /// <summary>
        /// Remove an attribute from the native crash reporter, so native crash reports no longer carry it.
        /// Removing a key from <see cref="Attributes"/> calls this for you.
        /// </summary>
        public void RemoveNativeAttribute(string key)
        {
            if (!nativeCrashReportingEnabled) return;
            NativeCrashReporter.RemoveAttribute(key);
        }

        /// <summary>
        /// Set the user name on the native crash reporter.
        /// </summary>
        public void SetNativeUser(string user)
        {
            if (!nativeCrashReportingEnabled) return;
            NativeCrashReporter.SetUser(user);
        }

        /// <summary>
        /// Set the user email on the native crash reporter.
        /// </summary>
        public void SetNativeEmail(string email)
        {
            if (!nativeCrashReportingEnabled) return;
            NativeCrashReporter.SetEmail(email);
        }

        /// <summary>
        /// Set notes on the native crash reporter.
        /// </summary>
        public void SetNativeNotes(string notes)
        {
            if (!nativeCrashReportingEnabled) return;
            NativeCrashReporter.SetNotes(notes);
        }

        /// <summary>
        /// Set the key on the native crash reporter.
        /// </summary>
        public void SetNativeKey(string key)
        {
            if (!nativeCrashReportingEnabled) return;
            NativeCrashReporter.SetKey(key);
        }

        /// <summary>
        /// Set the description on the native crash reporter.
        /// </summary>
        public void SetNativeDescription(string description)
        {
            if (!nativeCrashReportingEnabled) return;
            NativeCrashReporter.SetDescription(description);
        }

        /// <summary>
        /// Show or hide the BugSplat crash dialog when a native crash occurs on desktop platforms.
        /// Defaults to the upload policy the instance was constructed with. No-op on mobile, where
        /// there is no dialog at crash time.
        /// </summary>
        public void SetCrashDialogEnabled(bool show)
        {
            if (!nativeCrashReportingEnabled) return;
            NativeCrashReporter.SetQuietMode(!show);
        }

#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
        internal const string CoreClrFatalErrorHookUnavailableMessage =
            "BugSplat: couldn't register with this CoreCLR player's fatal-error callback " +
            "(coreclr_unity_set_on_fatal_error), so a native crash under C# code goes to Unity's crash handler " +
            "and is not reported to BugSplat.";

        // Unity's CoreCLR runtime treats a native fault under managed frames as a fatal error and hands it
        // to the callback UnityPlayer registers with coreclr_unity_set_on_fatal_error, so it never reaches
        // BugSplat's unhandled exception filter. Registering bugsplat_handle_exception, which takes the same
        // EXCEPTION_POINTERS*, instead reports it the way the filter would. Mono and IL2CPP players don't
        // load coreclr.dll.
        private static void RouteCoreClrFatalErrorsToBugSplat()
        {
            var coreclr = GetModuleHandleW("coreclr.dll");
            if (coreclr == IntPtr.Zero) return;

            var setOnFatalError = GetProcAddress(coreclr, "coreclr_unity_set_on_fatal_error");
            var handleException = GetProcAddress(GetModuleHandleW("bugsplat.dll"), "bugsplat_handle_exception");
            if (setOnFatalError == IntPtr.Zero || handleException == IntPtr.Zero)
            {
                Debug.LogWarning(CoreClrFatalErrorHookUnavailableMessage);
                return;
            }

            Marshal.GetDelegateForFunctionPointer<SetOnFatalErrorCallback>(setOnFatalError)(handleException);
        }

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        delegate void SetOnFatalErrorCallback(IntPtr callback);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        static extern IntPtr GetModuleHandleW(string moduleName);

        [DllImport("kernel32.dll", CharSet = CharSet.Ansi, BestFitMapping = false)]
        static extern IntPtr GetProcAddress(IntPtr module, string procName);
#endif

        private void ReportWindowsWerStatus()
        {
#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
            if (windowsWerEnabled) return;

            // The SDK registers the DLL next to BugSplat.dll, which Unity places under <Game>_Data/Plugins.
            var werDll = Path.Combine(Application.dataPath, "Plugins", IntPtr.Size == 8 ? "x86_64" : "x86", "BugSplatWer.dll");

            var message =
                "BugSplat: Windows Error Reporting is not armed, so fail-fast crashes — stack buffer " +
                "overrun (0xC0000409), heap corruption (0xC0000374), and __fastfail — will not be " +
                $"reported. They bypass every in-process crash handler. To arm it, \"{werDll}\" must " +
                "exist and be named by a REG_DWORD value under HKLM\\SOFTWARE\\Microsoft\\Windows\\" +
                "Windows Error Reporting\\RuntimeExceptionHelperModules, which requires administrator " +
                "rights. Your installer should add that value and remove it on uninstall; for local " +
                "builds use Tools > BugSplat > Windows > Register WER Handler in the editor. All other crashes " +
                "are reported normally.";

            // The registry value is absent on virtually every end-user machine unless the installer
            // wrote it, and a player can do nothing about it — so only nag in development builds.
            if (Debug.isDebugBuild)
            {
                Debug.LogWarning(message);
            }
            else
            {
                Debug.Log(message);
            }
#endif
        }

        /// <summary>
        /// Attach a log file to native crash reports. The file is copied into the report by the
        /// monitor right after the dump, so it can be attached before anything has written to it,
        /// and attaching at any point in the session counts. Attaching is additive and idempotent: a
        /// path that is already attached is ignored, and attaching a file never displaces one attached
        /// earlier — including the Player.log that CapturePlayerLog manages. Paths are resolved to
        /// full paths before they are compared, so the same file named two ways is attached once.
        /// Safe to call from any thread.
        /// </summary>
        public void AttachNativeLogFile(string path)
        {
            if (!nativeCrashReportingEnabled) return;

            var fullPath = NormalizeNativeAttachmentPath(path);
            if (fullPath == null) return;

            lock (nativeAttachmentPaths)
            {
                if (IndexOfNativeAttachment(fullPath) >= 0) return;

                nativeAttachmentPaths.Add(fullPath);
                NativeCrashReporter.AddAttachment(fullPath);
            }
        }

        /// <summary>
        /// Detach a log file previously attached with AttachNativeLogFile. Every other attachment is left
        /// in place. Detaching a file that is not attached does nothing. Safe to call from any thread.
        /// </summary>
        public void DetachNativeLogFile(string path)
        {
            if (!nativeCrashReportingEnabled) return;

            var fullPath = NormalizeNativeAttachmentPath(path);
            if (fullPath == null) return;

            lock (nativeAttachmentPaths)
            {
                var index = IndexOfNativeAttachment(fullPath);
                if (index < 0) return;

                // The native layer matches on the exact string it was given, which can differ in case
                // from the path this caller supplied.
                var attachedPath = nativeAttachmentPaths[index];
                nativeAttachmentPaths.RemoveAt(index);
                NativeCrashReporter.RemoveAttachment(attachedPath);
            }
        }

        private void SetNativePlayerLogAttachment(bool attach)
        {
            if (consoleLogPath == null) return;

            if (attach)
            {
                AttachNativeLogFile(consoleLogPath);
            }
            else
            {
                DetachNativeLogFile(consoleLogPath);
            }
        }

        private int IndexOfNativeAttachment(string fullPath)
        {
            for (var i = 0; i < nativeAttachmentPaths.Count; i++)
            {
                if (nativeAttachmentPathComparer.Equals(nativeAttachmentPaths[i], fullPath))
                {
                    return i;
                }
            }

            return -1;
        }

        private static string NormalizeNativeAttachmentPath(string path)
        {
            if (string.IsNullOrWhiteSpace(path)) return null;

            try
            {
                return Path.GetFullPath(path);
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"BugSplat warning: could not resolve native attachment path \"{path}\": {ex.Message}");
                return null;
            }
        }
    }
}
