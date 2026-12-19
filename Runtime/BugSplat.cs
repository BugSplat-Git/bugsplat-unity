using BugSplatUnity.Runtime.Breadcrumbs;
using BugSplatUnity.Runtime.Client;
using BugSplatUnity.Runtime.Replay;
using BugSplatUnity.Runtime.Reporter;
using BugSplatUnity.Runtime.Settings;
using BugSplatUnity.Runtime.Util;
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Runtime.CompilerServices;
#if (UNITY_IOS || UNITY_STANDALONE_OSX || UNITY_STANDALONE_WIN || UNITY_GAMECORE) && !UNITY_EDITOR
using System.Runtime.InteropServices;
#endif
using System.Threading.Tasks;
using UnityEngine;

[assembly: InternalsVisibleTo("BugSplat.Unity.RuntimeTests")]
[assembly: InternalsVisibleTo("BugSplat.Unity.Editor")]
[assembly: InternalsVisibleTo("BugSplat.Unity.EditorTests")]
namespace BugSplatUnity
{
    /// <summary>
    /// A BugSplat implementation for Unity crash and exception reporting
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
        /// On platforms with native crash reporting, attributes are automatically synced to the native crash reporter,
        /// including removals and <c>Clear</c> (see <see cref="RemoveNativeAttribute"/>).
        /// Safe to use from any thread.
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
        /// Upload Player.log when Post is called. On platforms whose native crash reporter takes
        /// attachments (Windows, macOS, iOS, and Android), this also attaches or detaches it natively,
        /// leaving any file attached with AttachNativeLogFile in place. Android and iOS are special cases:
        /// Unity writes no Player.log on either, so there is nothing to attach.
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

        /// <summary>
        /// A default description that can be overridden by call to Post
        /// </summary>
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

        /// <summary>
        /// A default email that can be overridden by call to Post
        /// </summary>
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

        /// <summary>
        /// A default key that can be overridden by call to Post
        /// </summary>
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

        /// <summary>
        /// BugSplat truncates log files to this size in MB. Default is 10 MB.
        /// </summary>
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

        /// <summary>
        /// A general purpose field that can be overridden by call to Post.
        /// </summary>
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

        /// <summary>
        /// A default user that can be overridden by call to Post
        /// </summary>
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
        /// Experimental. The directory for the replay file that native crash reporters read, for every client created
        /// after it is set. Set it before BugSplat initializes (from a RuntimeInitializeOnLoadMethod with
        /// AfterAssembliesLoaded, for example) when the player needs it in a particular writable location. Null,
        /// the default, means Application.persistentDataPath, or Application.temporaryCachePath when there is no
        /// persistent data path; on Xbox the order is reversed. Nothing is written there unless a native crash
        /// reporter is on.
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
        /// Experimental. The start of the replay buffer: one replay.bsr blob holding the most recent frames,
        /// in native memory that never moves and is never freed while the process runs. A crash handler can copy
        /// ReplayBufferSize bytes from here raw at any time. A slot written during the copy fails its checksum,
        /// which covers its sequence number and capture time as well as the image, so readers drop that one frame
        /// rather than play it out of place. Copy while no frame is being written (GetReplaySnapshot does) to keep
        /// every frame. IntPtr.Zero when replay is off.
        /// </summary>
        public IntPtr ReplayBuffer => replay?.Ring.Pointer ?? IntPtr.Zero;

        /// <summary>
        /// Experimental. The size of ReplayBuffer in bytes, or 0 when replay is off.
        /// </summary>
        public int ReplayBufferSize => replay?.Ring.Size ?? 0;

        /// <summary>
        /// Experimental. The file native crash reports attach, kept in step with ReplayBuffer, or null when no
        /// native crash reporter needs one.
        /// </summary>
        public string ReplayFilePath => nativeReplaySinkPath;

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
            return replay?.Ring.Snapshot();
        }

        internal ReplayCapture replay;
        private string nativeReplaySinkPath;

        /// <summary>
        /// Experimental. The directory for the breadcrumbs file that native crash reporters read, for every client
        /// created after it is set. Null, the default, means Application.persistentDataPath, or
        /// Application.temporaryCachePath when there is no persistent data path; on Xbox the order is reversed.
        /// Nothing is written there unless breadcrumbs and a native crash reporter are on.
        /// </summary>
        public static string BreadcrumbsDirectoryOverride { get; set; }

        /// <summary>
        /// Experimental. The start of the breadcrumbs buffer: one breadcrumbs.bsb blob holding the latest
        /// breadcrumbs, in native memory that never moves and is never freed while the
        /// process runs. A crash handler can copy BreadcrumbsBufferSize bytes from here raw at any time; the format
        /// rejects an entry torn by a write in progress. IntPtr.Zero when breadcrumbs are off, the default; see
        /// CaptureBreadcrumbs on BugSplatOptions.
        /// </summary>
        public IntPtr BreadcrumbsBuffer => BreadcrumbsEnabled ? BreadcrumbStore.EnsureBuffer()?.Pointer ?? IntPtr.Zero : IntPtr.Zero;

        /// <summary>
        /// Experimental. The size of BreadcrumbsBuffer in bytes, or 0 when breadcrumbs are off.
        /// </summary>
        public int BreadcrumbsBufferSize => BreadcrumbsEnabled ? BreadcrumbStore.EnsureBuffer()?.Size ?? 0 : 0;

        /// <summary>
        /// Experimental. The file native crash reports attach, kept in step with BreadcrumbsBuffer, or null when no
        /// native crash reporter needs one.
        /// </summary>
        public string BreadcrumbsFilePath => nativeBreadcrumbSinkPath;

        /// <summary>
        /// Experimental. A consistent copy of BreadcrumbsBuffer, ready to attach to a report as
        /// breadcrumbs.bsb, or null when breadcrumbs are off or none have been added. Safe to call from any
        /// thread.
        /// </summary>
        public byte[] GetBreadcrumbsSnapshot()
        {
            return BreadcrumbsEnabled ? BreadcrumbStore.Snapshot() : null;
        }

        // The store is shared, so a client built without breadcrumbs must not read what another one captured.
        private bool BreadcrumbsEnabled => breadcrumbSettings.Enabled && BreadcrumbStore.Enabled;

        internal BreadcrumbSettings breadcrumbSettings = new BreadcrumbSettings();
        private string nativeBreadcrumbSinkPath;
        private ReplayMemorySink nativeBreadcrumbMemorySink;

        private IClientSettingsRepository clientSettings;
        internal IExceptionReporter exceptionReporter;
        internal IDotNetStandardFeedbackClient feedbackClient;
        private INativeCrashReportClient nativeCrashReportClient;
        private WebAssemblyCrashReporter webAssemblyCrashReporter;
#if UNITY_WEBGL
        internal WebGLExceptionClient webGLExceptionClient;
#endif
        private bool nativeCrashReportingEnabled;
        private readonly List<string> nativeAttachmentPaths = new List<string>();

        /// <summary>
        /// The Apple submission settings as constructed. Recorded on every platform, not just the
        /// Apple ones, so CreateFromOptions' mapping stays observable in the editor - the blocks
        /// that actually consume these are behind a platform #if and compile out there, which
        /// would otherwise leave the mapping untestable by the suite written to catch exactly a
        /// dropped argument.
        /// </summary>
        internal bool? AutoSubmitCrashReportSetting { get; }
        internal bool? AutoSubmitFatalHangReportSetting { get; }

        /// <summary>
        /// Paths resolved from PersistentDataFileAttachmentPaths and passed to the constructor for native
        /// registration, de-duplicated the way the native list is. Registration itself happens only when
        /// native crash reporting is enabled for the platform, and is compiled out in the editor entirely,
        /// so this is the only part of that wiring a PlayMode test can observe.
        /// </summary>
        internal IReadOnlyList<string> NativePersistentDataAttachmentPaths => nativePersistentDataAttachmentPaths.AsReadOnly();
        private readonly List<string> nativePersistentDataAttachmentPaths = new List<string>();
        private readonly string consoleLogPath;
        private bool windowsWerEnabled;

        /// <summary>
        /// True when BugSplat's Windows Error Reporting handler is registered for this process.
        /// Fail-fast terminations — stack buffer overrun (0xC0000409), heap corruption (0xC0000374),
        /// and __fastfail — bypass BugSplat's crash handler entirely and are reported only when this
        /// is true. Registration requires BugSplatWer.dll next to the game executable and a
        /// machine-wide registry value naming its full path. Always false in the editor and on
        /// non-Windows platforms.
        /// </summary>
        public bool WindowsWerEnabled => windowsWerEnabled;

        /// <summary>
        /// True when this player's native crash reporter started. False when the platform's
        /// UseNativeCrashReporting option is off, when the platform has no native reporter, when it
        /// failed to start (a macOS Mono player, a missing Android AAR), and always in the editor.
        /// While false, a native crash terminates the player without a report.
        /// </summary>
        public bool NativeCrashReportingEnabled => nativeCrashReportingEnabled;

        /// <summary>
        /// True when this WebGL player reports WebAssembly traps and aborts (memory access out of bounds,
        /// unreachable, out of memory) that end the player before any C# code can run. Always false on
        /// other platforms.
        /// </summary>
        public bool WebAssemblyCrashReportingEnabled => webAssemblyCrashReporter?.Enabled ?? false;

        /// <summary>
        /// Post Exceptions and minidump files to BugSplat
        /// </summary>
        /// <param name="database">The BugSplat database for your organization</param>
        /// <param name="application">Your application's name (must match value used to upload symbols)</param>
        /// <param name="version">Your application's version (must match value used to upload symbols)</param>
        /// <param name="useNativeLibIos">Whether to use the native library for crash reporting on iOS</param>
        /// <param name="useNativeLibAndroid">Whether to use the native library for crash reporting on Android</param>
        /// <param name="useNativeLibMac">Whether to use the native library for crash reporting on macOS</param>
        /// <param name="useNativeLibWin">Whether to use the native library for crash reporting on Windows (works with Mono and IL2CPP)</param>
        /// <param name="capturePlayerLog">Whether to upload Player.log with reports. Applied while the native crash reporter initializes so that native crash reports honor it too.</param>
        /// <param name="nativeAttachments">Files to attach to native crash reports, registered before the native reporter starts. On macOS and iOS that is the only time that counts: a report uploads at the next launch and its attachments are gathered while the reporter starts, so a path attached after construction never reaches it. Behaves exactly like AttachNativeLogFile on every platform otherwise.</param>
        /// <param name="captureWebAssemblyCrashes">Whether to report WebAssembly traps and aborts on WebGL, which end the player before C# can report them. Ignored on other platforms.</param>
        public BugSplat(
            string database,
            string application,
            string version,
            bool useNativeLibIos,
            bool useNativeLibAndroid,
            bool useNativeLibMac = false,
            bool useNativeLibWin = false,
            bool capturePlayerLog = true,
            bool? autoSubmitCrashReport = null,
            bool? autoSubmitFatalHangReport = null,
            float? hangDetectionThresholdSeconds = null,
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

            AutoSubmitCrashReportSetting = autoSubmitCrashReport;
            AutoSubmitFatalHangReportSetting = autoSubmitFatalHangReport;

            // Resolved once here so AttachNativeLogFile and DetachNativeLogFile never touch the Unity API,
            // which is main-thread only.
            consoleLogPath = NormalizeNativeAttachmentPath(Application.consoleLogPath);

            // Seeded before the native reporter starts. On Apple the reporter gathers a pending report's
            // attachments synchronously inside start, once, and persists them with the report, so a path
            // registered after construction returns has already missed the only moment it could matter.
            var seededNativeAttachments = SeedNativeAttachments(nativeAttachments);

#if (UNITY_IOS || UNITY_STANDALONE_OSX) && !UNITY_EDITOR
            // Applied before -start, which is where bugsplat-apple decides whether a pending
            // report from the previous session gets a dialog or goes straight up.
            // Sentinels differ by type: for the two flags -1 means "no preference" while 0 is an
            // explicit false; for the threshold, which has no meaningful zero, 0 means "no
            // preference". A caller who passes nothing keeps bugsplat-apple's own defaults, which
            // differ per platform and are not this class's to override. CreateFromOptions always
            // passes the platform's configured values.
            var autoSubmit = autoSubmitCrashReport.HasValue ? (autoSubmitCrashReport.Value ? 1 : 0) : -1;
            var autoSubmitHang = autoSubmitFatalHangReport.HasValue ? (autoSubmitFatalHangReport.Value ? 1 : 0) : -1;
            var hangThreshold = hangDetectionThresholdSeconds ?? 0f;

            // Both warnings below are gated on this. With native reporting off these settings
            // never reach bugsplat-apple at all, so warning about them would be noise about
            // something that has no effect either way.
#if UNITY_IOS
            var nativeReportingForThisPlatform = useNativeLibIos;
#else
            var nativeReportingForThisPlatform = useNativeLibMac;
#endif

            // A configured value of zero or less cannot be honoured - the bridges only apply a
            // positive threshold - so it silently becomes bugsplat-apple's own default. Say so,
            // rather than letting someone who typed 0 expecting the 0.1s floor wonder why hangs
            // are being declared at two seconds.
            if (nativeReportingForThisPlatform &&
                hangDetectionThresholdSeconds.HasValue && hangDetectionThresholdSeconds.Value <= 0f)
            {
                Debug.LogWarning(
                    "BugSplat: a hang detection threshold of " + hangDetectionThresholdSeconds.Value +
                    "s is not usable, so bugsplat-apple's own default applies instead. Set a positive " +
                    "value to override it.");
            }

            // Asking for a hang prompt only works if crashes are prompting too. Withholding the
            // hang's auto-submit flag routes it onto the normal submission path, and that path
            // then consults autoSubmitCrashReport - so leaving that on means the hang still
            // uploads without asking, which is the opposite of what was configured.
            if (nativeReportingForThisPlatform &&
                autoSubmitFatalHangReport == false && autoSubmitCrashReport == true)
            {
                Debug.LogWarning(
                    "BugSplat: the fatal hang report option is off while the crash report option is on, " +
                    "so fatal hangs will still upload without asking. Turn auto-submit off for crash " +
                    "reports on this platform as well to be prompted.");
            }
#endif

#if (UNITY_STANDALONE_WIN || UNITY_GAMECORE) && !UNITY_EDITOR
            if (useNativeLibWin)
            {
                if (TryInitWindowsSdk(database, application, version))
                {
                    nativeCrashReportingEnabled = true;

                    // Ahead of the seeded files: the native list is capped, and replay frames come last
                    // so they are what is lost if it fills, not Player.log.
                    SetNativePlayerLogAttachment(capturePlayerLog);

                    // Windows captures attachments at crash time, so after init is early enough.
                    foreach (var path in seededNativeAttachments)
                    {
                        AddNativeAttachment(path);
                    }
#if UNITY_GAMECORE
                    // A console has no desktop to show the crash dialog on.
                    BugSplat_SetQuietMode(1);
#else
                    // Show the native crash dialog by default; CreateFromOptions
                    // overrides this from WindowsShowCrashDialog.
                    BugSplat_SetQuietMode(0);
#endif
                    BugSplat_SetHangDetectionTimeout(0);
                    // Hard-terminate after a crash report uploads; a standalone Windows
                    // player's CRT shutdown can hang on the SDK's default exit() path.
                    // 1 == BUGSPLAT_CRASH_TERMINATE.
                    BugSplat_SetCrashCompletionBehavior(1);
                    // Tag native crashes as UnityNative (BugSplat crash type 15) so the
                    // backend applies LineNumberMappings.json to symbolicate C# frames.
                    BugSplat_SetCrashType(15);
#if UNITY_STANDALONE_WIN
                    RouteCoreClrFatalErrorsToBugSplat();
#endif

                    BugSplat_PostAllCrashesAsync();
#if !UNITY_GAMECORE
                    ReportWindowsWerStatus();
#endif
                }
            }

            UseDotNetHandler(database, application, version, capturePlayerLog);
#elif UNITY_WEBGL
            var webGLClientSettings = new WebGLClientSettingsRepository();
            webGLExceptionClient = new WebGLExceptionClient(database, application, version);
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
#elif UNITY_IOS && !UNITY_EDITOR
            if (useNativeLibIos)
            {
                // Same ordering constraint as macOS: the delegate is queried while start processes
                // crash reports left by the previous session, so the player log has to be tracked
                // before start rather than attached after it.
                var logPath = capturePlayerLog ? consoleLogPath : null;

                // Before start, for the reason in the constructor comment above. The bridge only records
                // the path and installs its delegate here, so this is safe ahead of start.
                foreach (var path in seededNativeAttachments)
                {
                    AddNativeAttachment(path);
                }

                _startBugSplat(database, application, version, logPath ?? "", autoSubmit, autoSubmitHang, hangThreshold);
                nativeCrashReportingEnabled = true;

                if (logPath != null && IndexOfNativeAttachment(logPath) < 0)
                {
                    // Uncontended - nothing else can reach this instance yet - but taken anyway so
                    // "every mutation of nativeAttachmentPaths happens under its lock" holds without
                    // exception. An invariant with two documented escapes is one nobody can audit.
                    lock (nativeAttachmentPaths)
                    {
                        nativeAttachmentPaths.Add(logPath);
                    }
                }
            }

            UseDotNetHandler(database, application, version, capturePlayerLog);
#elif UNITY_STANDALONE_OSX && !UNITY_EDITOR
#if !ENABLE_IL2CPP
            // Mono implements NullReferenceException with a signal handler: a null dereference faults,
            // and the handler turns the SIGSEGV into the managed exception. bugsplat-apple's default
            // Mach exception handler sees the fault first and would write each one as a crash. So
            // under Mono it uses BSD signal handlers instead, and Mono's are installed again after
            // start, on top: Mono handles its own faults and passes the rest on to bugsplat-apple.
            // 1: handed over now, so reinstall after start. 2: an earlier client in this process
            // already did it, so leave the handlers alone. 0: not possible in this player.
            var monoHandover = 0;
            if (useNativeLibMac)
            {
                monoHandover = InstallMonoSignalHandlers == null ? 0 : _useBSDSignalHandlersForMono();
                if (monoHandover == 0)
                {
                    Debug.LogWarning("BugSplat: this Mono player cannot hand native crashes on to BugSplat, so it " +
                        "reports managed exceptions only.");
                    useNativeLibMac = false;
                }
            }
#endif
            if (useNativeLibMac)
            {
                // The delegate is queried while start processes crash reports left by the previous
                // session, so the player log has to be tracked before start rather than attached after it.
                var logPath = capturePlayerLog ? consoleLogPath : null;

                // Before start, for the reason in the constructor comment above. The bridge only records
                // the path and installs its delegate here, so this is safe ahead of start.
                foreach (var path in seededNativeAttachments)
                {
                    AddNativeAttachment(path);
                }

                // Named even when not captured, so a later CapturePlayerLog = true still gets the
                // crashed session's log rather than the live one.
                _setNativePlayerLogPath(consoleLogPath ?? "");

                _startBugSplat(database, application, version, logPath ?? "", autoSubmit, autoSubmitHang, hangThreshold);
#if !ENABLE_IL2CPP
                if (monoHandover == 1)
                {
                    InstallMonoSignalHandlers.Invoke(null, null);
                    _restoreBugSplatSIGILLForMono();
                }
#endif
                nativeCrashReportingEnabled = true;

                if (logPath != null && IndexOfNativeAttachment(logPath) < 0)
                {
                    // Uncontended - nothing else can reach this instance yet - but taken anyway so
                    // "every mutation of nativeAttachmentPaths happens under its lock" holds without
                    // exception. An invariant with two documented escapes is one nobody can audit.
                    lock (nativeAttachmentPaths)
                    {
                        nativeAttachmentPaths.Add(logPath);
                    }
                }
            }

            UseDotNetHandler(database, application, version, capturePlayerLog);
#elif UNITY_ANDROID && !UNITY_EDITOR
#if ENABLE_IL2CPP
            // A managed report is written under Path.GetTempPath() before it uploads, and on Android 11
            // that path is one an app cannot write. Checked here, before the first report can be posted;
            // a temp path that works is left alone. IL2CPP players only: a Mono player is left as it was.
            AndroidTempDirectory.EnsureWritable(Application.temporaryCachePath);
#endif

            if (useNativeLibAndroid)
            {
                // Guarded so a missing or mismatched AAR costs native reporting only. Left to
                // propagate, the exception would abandon the constructor before UseDotNetHandler
                // below, and managed exception reporting would be lost along with it.
                try
                {
                    using var unityPlayer = new AndroidJavaClass("com.unity3d.player.UnityPlayer");
                    using var activity = unityPlayer.GetStatic<AndroidJavaObject>("currentActivity");

                    using var javaClass = new AndroidJavaClass("com.bugsplat.android.BugSplat");
                    javaClass.CallStatic("init", activity, database, application, version);
                    nativeCrashReportingEnabled = true;
                }
                catch (Exception ex)
                {
                    Debug.LogError($"BugSplat error: could not start native Android crash reporting: {ex.Message}. Native crashes will not be reported; managed exception reporting continues. This needs the bugsplat-android AAR bundled with this package (1.4.0 or later).");
                }

                if (nativeCrashReportingEnabled)
                {
                    // Android registers attachments for the session; they're read when the report uploads (at
                    // crash time below Android 12, at the next launch from 12 on), so after init is early enough.
                    foreach (var path in seededNativeAttachments)
                    {
                        AddNativeAttachment(path);
                    }
                }
            }

            UseDotNetHandler(database, application, version, capturePlayerLog);
#else
            UseDotNetHandler(database, application, version, capturePlayerLog);
#endif

#if (UNITY_STANDALONE_WIN || UNITY_GAMECORE) && !UNITY_EDITOR
            DeleteLeftoverFiles(seededNativeAttachments);
#elif (UNITY_STANDALONE_OSX || UNITY_IOS) && !UNITY_EDITOR
            // Only once the reporter has started: until then the files may belong to a crash it hasn't read yet.
            if (nativeCrashReportingEnabled)
            {
                DeleteLeftoverFiles(seededNativeAttachments);
            }
#endif
        }

        /// <summary>
        /// Normalizes and de-duplicates the constructor's native attachments into the tracked list, and
        /// returns them so each platform can hand them to its reporter at the right moment.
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
            var dotNetStandardClient = new DotNetStandardClient(bugsplat);
            var dotNetStandardExceptionReporter = new DotNetStandardExceptionReporter(dotNetStandardClientSettings, dotNetStandardClient);

            clientSettings = dotNetStandardClientSettings;
            exceptionReporter = dotNetStandardExceptionReporter;
            feedbackClient = dotNetStandardClient;
            nativeCrashReportClient = dotNetStandardClient;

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

            // Resolved before construction so the files reach the native reporter before it starts. On
            // macOS and iOS a pending report's attachments are gathered during start and never again, so
            // anything registered after the constructor returns is absent from that report.
            var persistentDataAttachments = ResolvePersistentDataAttachments(options.PersistentDataFileAttachmentPaths);
            var nativeAttachments = new List<string>();

            foreach (var fileInfo in persistentDataAttachments)
            {
                nativeAttachments.Add(fileInfo.FullName);
            }

            // Registered before the native reporter starts, so a crash reported at the next launch
            // picks up the file the crashed run left behind. Breadcrumbs come before replay, so on
            // Windows the larger replay file is the one left out if the attachment list is full.
            var breadcrumbSettings = BreadcrumbSettings.From(options);
            if (breadcrumbSettings.Enabled && Instance != null && !Instance.breadcrumbSettings.Enabled)
            {
                // Breadcrumbs are shared by every client, and the initialized one decides what is captured.
                breadcrumbSettings.Enabled = false;
                Debug.LogWarning("BugSplat warning: breadcrumbs stay off for this client, because the client from BugSplat.Initialize has them off.");
            }

            IReplaySink nativeBreadcrumbSink = null;
            if (breadcrumbSettings.Enabled)
            {
                // As for replay below: a bad BreadcrumbsDirectoryOverride must not stop reporting from starting.
                try
                {
                    nativeBreadcrumbSink = FitNativeSink(CreateNativeBreadcrumbSink(options), NativeAttachmentLimit(options), CountOtherNativeAttachments(nativeAttachments, options.CapturePlayerLog), "breadcrumbs");
                }
                catch (Exception ex)
                {
                    Debug.LogWarning($"BugSplat warning: native crash reports will not include breadcrumbs: {ex.Message}");
                }
            }

            // The buffer is shared and has one native sink. The initialized client's, a file or on WebGL the buffer's
            // memory, already holds every breadcrumb.
            if (nativeBreadcrumbSink != null && Instance != null && Instance.HasNativeBreadcrumbSink)
            {
                nativeBreadcrumbSink = null;
            }

            if (nativeBreadcrumbSink?.AttachmentPath != null)
            {
                nativeAttachments.Add(nativeBreadcrumbSink.AttachmentPath);
            }

            var replay = CreateReplay(options);
            IReplaySink nativeReplaySink = null;
            if (replay != null)
            {
                // A bad ReplayDirectoryOverride must not stop reporting from starting; frames stay in memory.
                try
                {
                    nativeReplaySink = FitNativeReplaySink(CreateNativeReplaySink(options), NativeAttachmentLimit(options), CountOtherNativeAttachments(nativeAttachments, options.CapturePlayerLog));
                }
                catch (Exception ex)
                {
                    Debug.LogWarning($"BugSplat warning: native crash reports will not include replay: {ex.Message}");
                }
            }

            // Only the initialized client records frames. Another client must not truncate the file it is writing, so
            // that client's replay stays in memory.
            if (nativeReplaySink?.AttachmentPath != null && nativeAttachmentPathComparer.Equals(nativeReplaySink.AttachmentPath, Instance?.nativeReplaySinkPath))
            {
                nativeReplaySink = null;
            }

            if (nativeReplaySink?.AttachmentPath != null)
            {
                nativeAttachments.Add(nativeReplaySink.AttachmentPath);
            }

            var bugSplat = new BugSplat(
                options.Database,
                application,
                version,
                options.UseNativeCrashReportingForIos,
                options.UseNativeCrashReportingForAndroid,
                options.UseNativeCrashReportingForMac,
#if UNITY_GAMECORE
                options.UseNativeCrashReportingForXbox,
#else
                options.UseNativeCrashReportingForWindows,
#endif
                options.CapturePlayerLog,
#if UNITY_IOS
                options.IosAutoSubmitCrashReport,
                options.IosAutoSubmitFatalHangReport,
                options.IosHangDetectionThresholdSeconds,
#elif UNITY_STANDALONE_OSX
                options.MacAutoSubmitCrashReport,
                options.MacAutoSubmitFatalHangReport,
                options.MacHangDetectionThresholdSeconds,
#else
                null,
                null,
                null,
#endif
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

            bugSplat.SetWindowsCrashDialogEnabled(options.WindowsShowCrashDialog);

            if (options.WindowsHangDetectionTimeoutMs > 0)
            {
                bugSplat.SetWindowsHangDetectionTimeout(options.WindowsHangDetectionTimeoutMs);
            }

            foreach (var fileInfo in persistentDataAttachments)
            {
                // Managed reports read Attachments; native reports were handed these paths through the
                // constructor, before the native reporter started (see nativeAttachments there).
                // nativePersistentDataAttachmentPaths records what was handed over, because native
                // registration is compiled out in the editor and this is what a PlayMode test can observe.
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

            bugSplat.UseBreadcrumbs(breadcrumbSettings, nativeBreadcrumbSink);

            if (replay != null)
            {
                bugSplat.UseReplay(replay, nativeReplaySink);
            }

            return bugSplat;
        }

        // Deletes the breadcrumbs and replay files this client won't write.
        // macOS and iOS read a crashed run's attachments at the next launch, from the paths that launch registers, so a
        // file left by an earlier run would go with this run's crash if the feature is on again by then. Not for
        // Android: its runs alternate files and the reporter may still be reading the last run's. A file this client
        // attaches stays, and so does one another client in this process is writing. Breadcrumbs being on is not
        // enough: a client without a native crash reporter keeps them in memory only, and the file is an earlier run's.
        internal static void DeleteLeftoverFiles(IReadOnlyCollection<string> nativeAttachments)
        {
            if (BreadcrumbStore.FilePath == null)
            {
                DeleteLeftoverFile(BreadcrumbsDirectoryOverride, Bsb1.FileName, Bsb1.Magic, nativeAttachments);
            }

            if (Instance?.nativeReplaySinkPath == null)
            {
                DeleteLeftoverFile(ReplayDirectoryOverride, Bsr1.FileName, Bsr1.Magic, nativeAttachments);
            }
        }

        private static void DeleteLeftoverFile(string directoryOverride, string fileName, byte[] magic, IReadOnlyCollection<string> nativeAttachments)
        {
            try
            {
                var root = ReplayCapture.FileSinkDirectory(directoryOverride, Application.persistentDataPath, Application.temporaryCachePath, ReplayCapture.TemporaryCacheFirst);
                var path = root != null ? NormalizeNativeAttachmentPath(Path.Combine(root, fileName)) : null;
                if (File.Exists(path) && !nativeAttachments.Contains(path, nativeAttachmentPathComparer) && StartsWith(path, magic))
                {
                    File.Delete(path);
                }
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"BugSplat warning: could not delete {fileName} from an earlier run: {ex.Message}");
            }
        }

        // The file names are plain, so a game may keep a file of its own under one of them. Only a file that starts
        // the way BugSplat's does is deleted.
        private static bool StartsWith(string path, byte[] magic)
        {
            using (var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            {
                var start = new byte[magic.Length];
                return file.Read(start, 0, start.Length) == start.Length && start.SequenceEqual(magic);
            }
        }

        internal delegate bool ReplaySupportCheck(out string reason);

        internal static ReplaySupportCheck IsReplaySupported = ReplayCapture.IsSupported;

        internal const int WindowsNativeAttachmentLimit = 24;

        private static int? NativeAttachmentLimit(BugSplatOptions options)
        {
#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
            return NativeAttachmentLimit(options.UseNativeCrashReportingForWindows);
#elif UNITY_GAMECORE && !UNITY_EDITOR
            return NativeAttachmentLimit(options.UseNativeCrashReportingForXbox);
#else
            return null;
#endif
        }

        internal static int? NativeAttachmentLimit(bool windowsReporterOn)
        {
            return windowsReporterOn ? WindowsNativeAttachmentLimit : (int?)null;
        }

        private static int CountOtherNativeAttachments(List<string> paths, bool capturePlayerLog)
        {
            var distinct = new HashSet<string>(paths, nativeAttachmentPathComparer);
            var playerLog = NormalizeNativeAttachmentPath(Application.consoleLogPath);
            if (capturePlayerLog && playerLog != null)
            {
                distinct.Add(playerLog);
            }

            return distinct.Count;
        }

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

            // Replay is optional, so a failure to allocate its memory must not stop reporting from starting.
            try
            {
                return AllocateReplay(new ReplaySettings(
                    options.ReplayIntervalMs,
                    options.ReplayFrameCount,
                    options.ReplaySlotCapacityKB,
                    options.ReplayMaxSize));
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"BugSplat warning: replay is off because its memory could not be allocated: {ex.Message}");
                return null;
            }
        }

        // Tests replace this to make the allocation fail.
        internal static Func<ReplaySettings, ReplayCapture> AllocateReplay = settings => new ReplayCapture(settings);

        // The single place that decides how native crash reports receive replay. Every bundled native
        // reporter reads files today; one that can copy process memory returns new ReplayMemorySink(...) here.
        internal static Func<BugSplatOptions, IReplaySink> CreateNativeReplaySink = DefaultNativeReplaySink;

        private static IReplaySink DefaultNativeReplaySink(BugSplatOptions options)
        {
#if UNITY_EDITOR
            return null;
#elif UNITY_STANDALONE_WIN
            return options.UseNativeCrashReportingForWindows ? ReplayCapture.CreateFileSink(ReplayDirectoryOverride) : null;
#elif UNITY_GAMECORE
            return options.UseNativeCrashReportingForXbox ? ReplayCapture.CreateFileSink(ReplayDirectoryOverride) : null;
#elif UNITY_STANDALONE_OSX
            return options.UseNativeCrashReportingForMac ? ReplayCapture.CreateFileSink(ReplayDirectoryOverride) : null;
#elif UNITY_IOS
            return options.UseNativeCrashReportingForIos ? ReplayCapture.CreateFileSink(ReplayDirectoryOverride) : null;
#elif UNITY_ANDROID
            return options.UseNativeCrashReportingForAndroid ? ReplayCapture.CreateFileSink(ReplayDirectoryOverride, alternateRuns: true) : null;
#else
            return null;
#endif
        }

        internal static IReplaySink FitNativeReplaySink(IReplaySink sink, int? nativeAttachmentLimit, int otherNativeAttachments)
        {
            return FitNativeSink(sink, nativeAttachmentLimit, otherNativeAttachments, "replay");
        }

        internal static IReplaySink FitNativeSink(IReplaySink sink, int? nativeAttachmentLimit, int otherNativeAttachments, string feature)
        {
            if (sink?.AttachmentPath == null || nativeAttachmentLimit == null || otherNativeAttachments < nativeAttachmentLimit)
            {
                return sink;
            }

            Debug.LogWarning($"BugSplat warning: the native crash reporter takes at most {nativeAttachmentLimit} attachments and {otherNativeAttachments} are already in use, so {feature} is attached to C# exception reports only, not to native crash and hang reports.");
            return null;
        }

        // The single place that decides how native crash reports receive breadcrumbs, as CreateNativeReplaySink does
        // for replay.
        internal static Func<BugSplatOptions, IReplaySink> CreateNativeBreadcrumbSink = DefaultNativeBreadcrumbSink;

        private static IReplaySink DefaultNativeBreadcrumbSink(BugSplatOptions options)
        {
#if UNITY_EDITOR
            return null;
#elif UNITY_STANDALONE_WIN
            return options.UseNativeCrashReportingForWindows ? CreateBreadcrumbFileSink() : null;
#elif UNITY_GAMECORE
            return options.UseNativeCrashReportingForXbox ? CreateBreadcrumbFileSink() : null;
#elif UNITY_STANDALONE_OSX
            return options.UseNativeCrashReportingForMac ? CreateBreadcrumbFileSink() : null;
#elif UNITY_IOS
            return options.UseNativeCrashReportingForIos ? CreateBreadcrumbFileSink() : null;
#elif UNITY_ANDROID
            return options.UseNativeCrashReportingForAndroid ? CreateBreadcrumbFileSink(alternateRuns: true) : null;
#elif UNITY_WEBGL
            return options.CaptureWebAssemblyCrashes ? new ReplayMemorySink(WebAssemblyCrashReporter.AddMemoryAttachment, Bsb1.FileName, WebAssemblyCrashReporter.RemoveMemoryAttachment) : null;
#else
            return null;
#endif
        }

        // alternateRuns: see ReplayCapture.CreateFileSink.
        internal static IReplaySink CreateBreadcrumbFileSink(string directoryOverride = null, bool alternateRuns = false)
        {
            var root = ReplayCapture.FileSinkDirectory(directoryOverride ?? BreadcrumbsDirectoryOverride,
                Application.persistentDataPath, Application.temporaryCachePath, ReplayCapture.TemporaryCacheFirst);
            if (root == null)
            {
                return null;
            }

            var path = alternateRuns ? ReplayCapture.AlternateRunPath(root, "BugSplatBreadcrumbs", Bsb1.FileName) : Path.Combine(root, Bsb1.FileName);
            return new BreadcrumbFileSink(Path.GetFullPath(path));
        }

        internal void UseBreadcrumbs(BreadcrumbSettings settings, IReplaySink nativeSink)
        {
            breadcrumbSettings = settings;
            if (settings.Enabled)
            {
                feedbackBreadcrumbsSnapshot = BreadcrumbStore.Snapshot;
                if (exceptionReporter is DotNetStandardExceptionReporter dotNetStandardExceptionReporter)
                {
                    dotNetStandardExceptionReporter.breadcrumbsSnapshot = BreadcrumbStore.Snapshot;
                }
#if UNITY_WEBGL
                webGLExceptionClient.BreadcrumbsSnapshot = BreadcrumbStore.Snapshot;
#endif
            }

            // As in UseReplay: no sink without a native reporter to read it. On WebGL that reporter is the
            // WebAssembly crash reporter.
            if (!nativeCrashReportingEnabled && webAssemblyCrashReporter == null && CreateNativeBreadcrumbSink == (Func<BugSplatOptions, IReplaySink>)DefaultNativeBreadcrumbSink)
            {
                nativeSink = null;
            }

            nativeBreadcrumbSinkPath = nativeSink?.AttachmentPath;
            nativeBreadcrumbMemorySink = nativeSink as ReplayMemorySink;
            if (nativeSink == null)
            {
                return;
            }

            // The buffer has one native sink, so this client's replaces the one an earlier client attached.
            var earlier = nativeBreadcrumbClient;
            nativeBreadcrumbClient = this;
            try
            {
                BreadcrumbStore.AttachSink(nativeSink);
            }
            catch (Exception ex)
            {
                DetachNativeLogFile(nativeBreadcrumbSinkPath);
                nativeBreadcrumbSinkPath = null;
                Debug.LogWarning($"BugSplat warning: native crash reports will not include breadcrumbs: {ex.Message}");
            }

            if (earlier != null && earlier != this)
            {
                earlier.ForgetNativeBreadcrumbs(nativeSink);
            }
        }

        private bool HasNativeBreadcrumbSink => nativeBreadcrumbSinkPath != null || nativeBreadcrumbMemorySink != null;

        // Another client's sink has replaced this client's, and that client is the one that stops it from now on, so
        // stopping this one later must not detach or unregister it. A different file is no longer kept up to date:
        // native reports stop attaching it and it is deleted.
        private void ForgetNativeBreadcrumbs(IReplaySink replacement)
        {
            if (nativeBreadcrumbSinkPath != null
                && !nativeAttachmentPathComparer.Equals(NormalizeNativeAttachmentPath(nativeBreadcrumbSinkPath), NormalizeNativeAttachmentPath(replacement.AttachmentPath)))
            {
                DetachNativeLogFile(nativeBreadcrumbSinkPath);
                try
                {
                    if (File.Exists(nativeBreadcrumbSinkPath))
                    {
                        File.Delete(nativeBreadcrumbSinkPath);
                    }
                }
                catch (Exception ex)
                {
                    Debug.LogWarning($"BugSplat warning: could not delete {nativeBreadcrumbSinkPath}: {ex.Message}");
                }
            }

            // A memory sink that replaces a memory sink registers the same memory under the same name.
            if (!(replacement is ReplayMemorySink))
            {
                nativeBreadcrumbMemorySink?.Detach();
            }

            nativeBreadcrumbSinkPath = null;
            nativeBreadcrumbMemorySink = null;
        }

        internal void UseReplay(ReplayCapture replay, IReplaySink nativeSink)
        {
            this.replay = replay;

            // The sink is chosen before the native reporter starts. If it then fails to start, frames stay in memory
            // for C# reports only. A replaced CreateNativeReplaySink is kept as given.
            if (!nativeCrashReportingEnabled && CreateNativeReplaySink == (Func<BugSplatOptions, IReplaySink>)DefaultNativeReplaySink)
            {
                nativeSink = null;
            }

            nativeReplaySinkPath = nativeSink?.AttachmentPath;

            if (exceptionReporter is DotNetStandardExceptionReporter dotNetStandardExceptionReporter)
            {
                dotNetStandardExceptionReporter.replaySnapshot = () => replay.Ring.Snapshot();
            }

            if (nativeSink == null)
            {
                return;
            }

            replay.PendingSink = nativeSink;

            // Straight after native start, so a crash before the recorder's first frame can't carry the last run's frames.
            if (!replay.TryAttachPendingSink(out var error))
            {
                DetachNativeLogFile(nativeReplaySinkPath);
                nativeReplaySinkPath = null;
                Debug.LogWarning($"BugSplat warning: native crash reports will not include replay: {error.Message}");
            }
        }

        // For Shutdown: no more frames reach the native replay file, and native reports stop attaching it, so a
        // later client (perhaps with replay off) never sends this client's frames.
        internal void StopNativeReplay()
        {
            replay?.DetachSink();
            if (nativeReplaySinkPath != null)
            {
                DetachNativeLogFile(nativeReplaySinkPath);
                nativeReplaySinkPath = null;
            }
        }

        // The client whose breadcrumbs native crash reports attach.
        private static BugSplat nativeBreadcrumbClient;

        // For Shutdown, as StopNativeReplay, and for Initialize with breadcrumbs off after an earlier client had them on:
        // a later client with breadcrumbs off must not send this client's file. deleteFile also removes the file, which
        // this run wrote, so a later launch with breadcrumbs on again can't attach it to a crash from this run.
        internal void StopNativeBreadcrumbs(bool deleteFile = false)
        {
            if (!HasNativeBreadcrumbSink)
            {
                return;
            }

            nativeBreadcrumbClient = null;
            BreadcrumbStore.DetachSink();
            if (nativeBreadcrumbSinkPath != null)
            {
                DetachNativeLogFile(nativeBreadcrumbSinkPath);
                if (deleteFile)
                {
                    try
                    {
                        File.Delete(nativeBreadcrumbSinkPath);
                    }
                    catch (Exception ex)
                    {
                        Debug.LogWarning($"BugSplat warning: could not delete {nativeBreadcrumbSinkPath}: {ex.Message}");
                    }
                }

                nativeBreadcrumbSinkPath = null;
            }

            // WebGL registers the buffer's memory, not a file.
            nativeBreadcrumbMemorySink?.Detach();
            nativeBreadcrumbMemorySink = null;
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
        /// <param name="callback">Optional callback that will be invoked with an HttpResponseMessage after exception is posted to BugSplat</param>
        public IEnumerator Post(Exception exception, IReportPostOptions options = null, Action<ExceptionReporterPostResult> callback = null)
        {
            return exceptionReporter.Post(exception, options, callback);
        }

        internal Func<byte[]> feedbackBreadcrumbsSnapshot;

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

            var breadcrumbs = feedbackBreadcrumbsSnapshot;
            var directory = breadcrumbs != null ? Path.Combine(Path.GetTempPath(), "bugsplat-unity", Guid.NewGuid().ToString("N")) : null;
            var postOptions = breadcrumbs != null ? options?.Copy() ?? new ReportPostOptions() : options;
            var task = Task.Run(async () =>
            {
                try
                {
                    if (breadcrumbs != null)
                    {
                        DotNetStandardExceptionReporter.AddBlobAttachment(breadcrumbs, directory, Bsb1.FileName, postOptions);
                    }

                    return await feedbackClient.PostFeedback(group, description, postOptions);
                }
                finally
                {
                    // In the task, so it still runs if the coroutine is stopped.
                    DotNetStandardExceptionReporter.DeleteTempDirectory(directory);
                }
            });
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
        /// Post a minidump file to BugSplat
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
        /// Set a key-value attribute on the native crash reporter. Attributes are included in native crash reports.
        /// </summary>
        public void SetNativeAttribute(string key, string value)
        {
            if (!nativeCrashReportingEnabled) return;
#if (UNITY_IOS || UNITY_STANDALONE_OSX) && !UNITY_EDITOR
            _setNativeAttribute(key, value);
#elif (UNITY_STANDALONE_WIN || UNITY_GAMECORE) && !UNITY_EDITOR
            BugSplat_SetAttribute(key, value);
#elif UNITY_ANDROID && !UNITY_EDITOR
            CallAndroid("setAttribute", key, value);
#endif
        }

        /// <summary>
        /// Remove an attribute from the native crash reporter, so native crash reports no longer carry it.
        /// Removing a key from <see cref="Attributes"/> calls this for you.
        /// </summary>
        /// <remarks>
        /// Every platform with native crash reporting removes the attribute. On Xbox this needs a
        /// <c>BugSplat.dll</c> from bugsplat-windows 9.6.0 or newer in the BugSplat Xbox package; with an older one
        /// the attribute stays on native crash reports with an empty value, and a warning is logged once.
        /// </remarks>
        public void RemoveNativeAttribute(string key)
        {
            if (!nativeCrashReportingEnabled) return;
#if (UNITY_IOS || UNITY_STANDALONE_OSX) && !UNITY_EDITOR
            _removeNativeAttribute(key);
#elif (UNITY_STANDALONE_WIN || UNITY_GAMECORE) && !UNITY_EDITOR
            RemoveWindowsAttribute(key);
#elif UNITY_ANDROID && !UNITY_EDITOR
            CallAndroid("removeAttribute", key);
#endif
        }

        /// <summary>
        /// Set the user name on the native crash reporter.
        /// </summary>
        public void SetNativeUser(string user)
        {
            if (!nativeCrashReportingEnabled) return;
#if (UNITY_IOS || UNITY_STANDALONE_OSX) && !UNITY_EDITOR
            _setNativeUser(user);
#elif (UNITY_STANDALONE_WIN || UNITY_GAMECORE) && !UNITY_EDITOR
            BugSplat_SetUser(user);
#elif UNITY_ANDROID && !UNITY_EDITOR
            CallAndroid("setUser", user);
#endif
        }

        /// <summary>
        /// Set the user email on the native crash reporter.
        /// </summary>
        public void SetNativeEmail(string email)
        {
            if (!nativeCrashReportingEnabled) return;
#if (UNITY_IOS || UNITY_STANDALONE_OSX) && !UNITY_EDITOR
            _setNativeEmail(email);
#elif (UNITY_STANDALONE_WIN || UNITY_GAMECORE) && !UNITY_EDITOR
            BugSplat_SetEmail(email);
#elif UNITY_ANDROID && !UNITY_EDITOR
            CallAndroid("setEmail", email);
#endif
        }

        /// <summary>
        /// Set notes on the native crash reporter.
        /// </summary>
        public void SetNativeNotes(string notes)
        {
            if (!nativeCrashReportingEnabled) return;
#if (UNITY_IOS || UNITY_STANDALONE_OSX) && !UNITY_EDITOR
            _setNativeNotes(notes);
#elif (UNITY_STANDALONE_WIN || UNITY_GAMECORE) && !UNITY_EDITOR
            BugSplat_SetNotes(notes);
#elif UNITY_ANDROID && !UNITY_EDITOR
            CallAndroid("setNotes", notes);
#endif
        }

        /// <summary>
        /// Set the key on the native crash reporter. Every native platform uses its own SDK's key setter.
        /// </summary>
        public void SetNativeKey(string key)
        {
            if (!nativeCrashReportingEnabled) return;
#if (UNITY_IOS || UNITY_STANDALONE_OSX) && !UNITY_EDITOR
            _setNativeKey(key);
#elif (UNITY_STANDALONE_WIN || UNITY_GAMECORE) && !UNITY_EDITOR
            BugSplat_SetKey(key);
#elif UNITY_ANDROID && !UNITY_EDITOR
            CallAndroid("setKey", key);
#endif
        }

        /// <summary>
        /// Set the description on the native crash reporter.
        /// </summary>
        public void SetNativeDescription(string description)
        {
            if (!nativeCrashReportingEnabled) return;
#if (UNITY_IOS || UNITY_STANDALONE_OSX) && !UNITY_EDITOR
            _setNativeAttribute("BugSplatDescription", description);
#elif (UNITY_STANDALONE_WIN || UNITY_GAMECORE) && !UNITY_EDITOR
            BugSplat_SetUserDescription(description);
#elif UNITY_ANDROID && !UNITY_EDITOR
            CallAndroid("setAttribute", "BugSplatDescription", description);
#endif
        }

        /// <summary>
        /// Show or hide the BugSplat crash dialog when a native crash occurs on Windows.
        /// Defaults to shown. Windows only; no-op on other platforms.
        /// </summary>
        public void SetWindowsCrashDialogEnabled(bool show)
        {
            if (!nativeCrashReportingEnabled) return;
#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
            BugSplat_SetQuietMode(show ? 0 : 1);
#endif
        }

#if (UNITY_STANDALONE_WIN || UNITY_GAMECORE) && !UNITY_EDITOR
        private static bool TryInitWindowsSdk(string database, string application, string version)
        {
            try
            {
                if (BugSplat_Init(database, application, version) == 1)
                {
                    return true;
                }

                Debug.LogError("BugSplat error: failed to initialize native crash reporting");
            }
            catch (DllNotFoundException)
            {
#if UNITY_GAMECORE
                // The GDKX BugSplat.dll ships in the BugSplat Xbox add-on, not in this package.
                Debug.LogWarning(
                    "BugSplat: native Xbox crash reporting needs the BugSplat Xbox add-on, available to verified " +
                    "Xbox developers from the Gaming Consoles tab of your database's Integrations page in BugSplat. " +
                    "Managed exceptions are still reported. To silence this, uncheck Use Native Crash Reporting " +
                    "For Xbox in Edit > Project Settings > BugSplat.");
#else
                Debug.LogError("BugSplat error: BugSplat.dll was not found next to the player, so native crashes will not be reported.");
#endif
            }

            return false;
        }
#endif

#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
        internal const string CoreClrFatalErrorHookUnavailableMessage =
            "BugSplat: couldn't register with this CoreCLR player's fatal-error callback " +
            "(coreclr_unity_set_on_fatal_error), so a native crash under C# code goes to Unity's crash handler " +
            "and is not reported to BugSplat.";

        // Unity's CoreCLR runtime treats a native fault under managed frames as a fatal error and hands it
        // to the callback UnityPlayer registers with coreclr_unity_set_on_fatal_error, so it never reaches
        // BugSplat's unhandled exception filter. Registering BugSplat_HandleException instead reports it
        // the way the filter would. Mono and IL2CPP players don't load coreclr.dll.
        private static void RouteCoreClrFatalErrorsToBugSplat()
        {
            var coreclr = GetModuleHandleW("coreclr.dll");
            if (coreclr == IntPtr.Zero) return;

            var setOnFatalError = GetProcAddress(coreclr, "coreclr_unity_set_on_fatal_error");
            var handleException = GetProcAddress(GetModuleHandleW(BugSplatDll + ".dll"), "BugSplat_HandleException");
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

        private void ReportWindowsWerStatus()
        {
            try
            {
                windowsWerEnabled = BugSplat_IsWerEnabled() == 1;
            }
            catch (EntryPointNotFoundException)
            {
                // BugSplat.dll predates the BugSplat_IsWerEnabled export (added in 8.1.0).
                windowsWerEnabled = false;
            }

            if (windowsWerEnabled) return;

            var werDll = Path.Combine(
                Path.GetDirectoryName(Application.dataPath) ?? string.Empty,
                "BugSplatWer.dll");

            var message =
                "BugSplat: Windows Error Reporting is not armed, so fail-fast crashes — stack buffer " +
                "overrun (0xC0000409), heap corruption (0xC0000374), and __fastfail — will not be " +
                $"reported. They bypass BugSplat's crash handler entirely. To arm it, \"{werDll}\" must " +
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
        }
#endif

        /// <summary>
        /// Set the native hang detection timeout in milliseconds on Windows. 0 disables hang detection (default).
        /// When a hang is detected, BugSplat uploads a hang report and terminates the process, so choose a
        /// timeout longer than your longest expected frame — long frames such as loading screens are otherwise
        /// falsely reported as hangs. Windows only; no-op on other platforms.
        /// </summary>
        public void SetWindowsHangDetectionTimeout(int ms)
        {
            if (!nativeCrashReportingEnabled) return;
#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
            BugSplat_SetHangDetectionTimeout(ms);
#endif
        }

        /// <summary>
        /// Attach a log file to native crash reports. The file is read and included when a crash is uploaded.
        /// Attaching is additive and idempotent: a path that is already attached is ignored, and attaching a
        /// file never displaces one attached earlier — including the Player.log that CapturePlayerLog manages.
        /// Paths are resolved to full paths before they are compared, so the same file named two ways is
        /// attached once. Supported on Windows, macOS, iOS, and Android. Safe to call from any thread.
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
                AddNativeAttachment(fullPath, isLog: true);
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
                RemoveNativeAttachment(attachedPath);
            }
        }

        private void SetNativePlayerLogAttachment(bool attach)
        {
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

#if UNITY_ANDROID && !UNITY_EDITOR
        /// <summary>
        /// Calls a static method on com.bugsplat.android.BugSplat, logging instead of throwing when the
        /// bundled AAR lacks it. Every Android call after init goes through here so a mismatched AAR
        /// degrades to missing data on a report rather than an exception in the game.
        /// InvokeAttached attaches the calling thread to the JVM when it isn't already (and detaches it after),
        /// because Attributes changes can arrive on any thread.
        /// </summary>
        private static void CallAndroid(string method, params object[] args)
        {
            AndroidJNI.InvokeAttached(() =>
            {
                try
                {
                    using var javaClass = new AndroidJavaClass("com.bugsplat.android.BugSplat");
                    javaClass.CallStatic(method, args);
                }
                catch (Exception ex)
                {
                    Debug.LogWarning($"BugSplat warning: com.bugsplat.android.BugSplat.{method} failed: {ex.Message}. This needs bugsplat-android 1.4.0 or later.");
                }
            });
        }
#endif

        // isLog: on macOS and iOS a log file is attached as its last 10 MiB of text; any other file
        // (the replay, persistent-data files) is attached whole. Other platforms attach every file whole.
        private void AddNativeAttachment(string path, bool isLog = false)
        {
#if (UNITY_IOS || UNITY_STANDALONE_OSX) && !UNITY_EDITOR
            if (isLog)
            {
                _attachNativeLogFile(path);
            }
            else
            {
                _attachNativeFile(path);
            }
#elif (UNITY_STANDALONE_WIN || UNITY_GAMECORE) && !UNITY_EDITOR
            BugSplat_AddAttachment(path);
#elif UNITY_ANDROID && !UNITY_EDITOR
            // CreateFromOptions attaches at startup, so an AAR without this method would otherwise
            // take the game down on launch; CallAndroid turns that into a warning.
            CallAndroid("addAttachment", path);
#endif
        }

        private void RemoveNativeAttachment(string path)
        {
#if (UNITY_IOS || UNITY_STANDALONE_OSX) && !UNITY_EDITOR
            _detachNativeLogFile(path);
            _detachNativeFile(path);
#elif (UNITY_STANDALONE_WIN || UNITY_GAMECORE) && !UNITY_EDITOR
            BugSplat_RemoveAttachment(path);
#elif UNITY_ANDROID && !UNITY_EDITOR
            CallAndroid("removeAttachment", path);
#endif
        }

#if (UNITY_IOS || UNITY_STANDALONE_OSX) && !UNITY_EDITOR
        // Both Apple bridges now export identical symbols with identical signatures. The iOS bridge
        // is compiled into the app; the macOS one ships precompiled, so Mono players can load it too.
#if UNITY_IOS
        const string BridgeLib = "__Internal";
#else
        const string BridgeLib = "BugSplatBridgeMac";
#endif

        [DllImport(BridgeLib)]
        static extern void _startBugSplat(string database, string application, string version, string logFilePath, int autoSubmitCrashReport, int autoSubmitFatalHangReport, float hangDetectionThresholdSeconds);

        [DllImport(BridgeLib)]
        static extern void _setNativeAttribute(string key, string value);

        [DllImport(BridgeLib)]
        static extern void _removeNativeAttribute(string key);

        [DllImport(BridgeLib)]
        static extern void _setNativeUser(string user);

        [DllImport(BridgeLib)]
        static extern void _setNativeEmail(string email);

        [DllImport(BridgeLib)]
        static extern void _setNativeNotes(string notes);

        [DllImport(BridgeLib)]
        static extern void _setNativeKey(string key);

        [DllImport(BridgeLib)]
        static extern void _attachNativeLogFile(string path);

#if UNITY_STANDALONE_OSX
        // macOS bridge only: the Player-prev.log substitution lives there.
        [DllImport(BridgeLib)]
        static extern void _setNativePlayerLogPath(string path);

#if !ENABLE_IL2CPP
        [DllImport(BridgeLib)]
        static extern int _useBSDSignalHandlersForMono();

        [DllImport(BridgeLib)]
        static extern void _restoreBugSplatSIGILLForMono();

        // Internal to mscorlib, so reached by reflection; link.xml keeps it from being stripped.
        static readonly System.Reflection.MethodInfo InstallMonoSignalHandlers = typeof(object).Assembly
            .GetType("Mono.Runtime")
            ?.GetMethod("InstallSignalHandlers", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
#endif
#endif

        [DllImport(BridgeLib)]
        static extern void _detachNativeLogFile(string path);

        [DllImport(BridgeLib)]
        static extern void _attachNativeFile(string path);

        [DllImport(BridgeLib)]
        static extern void _detachNativeFile(string path);

#elif (UNITY_STANDALONE_WIN || UNITY_GAMECORE) && !UNITY_EDITOR
        const string BugSplatDll = "BugSplat";

        [DllImport(BugSplatDll, CharSet = CharSet.Unicode, CallingConvention = CallingConvention.Cdecl)]
        static extern int BugSplat_Init(string database, string application, string version);

        [DllImport(BugSplatDll, CharSet = CharSet.Unicode, CallingConvention = CallingConvention.Cdecl)]
        static extern void BugSplat_SetKey(string key);

        [DllImport(BugSplatDll, CharSet = CharSet.Unicode, CallingConvention = CallingConvention.Cdecl)]
        static extern void BugSplat_SetUser(string user);

        [DllImport(BugSplatDll, CharSet = CharSet.Unicode, CallingConvention = CallingConvention.Cdecl)]
        static extern void BugSplat_SetEmail(string email);

        [DllImport(BugSplatDll, CharSet = CharSet.Unicode, CallingConvention = CallingConvention.Cdecl)]
        static extern void BugSplat_SetUserDescription(string description);

        [DllImport(BugSplatDll, CharSet = CharSet.Unicode, CallingConvention = CallingConvention.Cdecl)]
        static extern void BugSplat_SetNotes(string notes);

        [DllImport(BugSplatDll, CharSet = CharSet.Unicode, CallingConvention = CallingConvention.Cdecl)]
        static extern void BugSplat_SetAttribute(string key, string value);

        // Exported since bugsplat-windows 9.6.0.
        [DllImport(BugSplatDll, CharSet = CharSet.Unicode, CallingConvention = CallingConvention.Cdecl)]
        static extern void BugSplat_RemoveAttribute(string key);

        static bool removeAttributeExportMissing;

        // Windows players always load the BugSplat.dll this package ships, which has the export. An Xbox player
        // loads the one in the BugSplat Xbox package, which can be older: fall back to an empty value there.
        // A race on the flag costs at most a second warning, so it isn't locked.
        static void RemoveWindowsAttribute(string key)
        {
            if (!removeAttributeExportMissing)
            {
                try
                {
                    BugSplat_RemoveAttribute(key);
                    return;
                }
                catch (EntryPointNotFoundException)
                {
                    removeAttributeExportMissing = true;
                    Debug.LogWarning("BugSplat: this BugSplat.dll can't remove attributes (it needs bugsplat-windows 9.6.0 or newer), so removed attributes stay on native crash reports with an empty value. Update the BugSplat Xbox package.");
                }
            }
            BugSplat_SetAttribute(key, string.Empty);
        }

        [DllImport(BugSplatDll, CharSet = CharSet.Unicode, CallingConvention = CallingConvention.Cdecl)]
        static extern int BugSplat_AddAttachment(string path);

        [DllImport(BugSplatDll, CharSet = CharSet.Unicode, CallingConvention = CallingConvention.Cdecl)]
        static extern int BugSplat_RemoveAttachment(string path);

        [DllImport(BugSplatDll, CallingConvention = CallingConvention.Cdecl)]
        static extern void BugSplat_SetQuietMode(int quiet);

        [DllImport(BugSplatDll, CallingConvention = CallingConvention.Cdecl)]
        static extern void BugSplat_SetHangDetectionTimeout(int ms);

        [DllImport(BugSplatDll, CallingConvention = CallingConvention.Cdecl)]
        static extern void BugSplat_SetCrashCompletionBehavior(int behavior);

        [DllImport(BugSplatDll, CallingConvention = CallingConvention.Cdecl)]
        static extern void BugSplat_SetCrashType(int crashTypeId);

        [DllImport(BugSplatDll, CallingConvention = CallingConvention.Cdecl)]
        static extern int BugSplat_PostAllCrashesAsync();

        [DllImport(BugSplatDll, CallingConvention = CallingConvention.Cdecl)]
        static extern int BugSplat_IsWerEnabled();
#endif
    }
}