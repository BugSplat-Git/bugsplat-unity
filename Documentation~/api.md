[&larr; BugSplat for Unity](../README.md)

# 🧩 API

The following API methods are available to help you customize BugSplat to fit your needs.

## Initialization

BugSplat initializes itself from the `BugSplatOptions` asset selected in **Edit > Project Settings > BugSplat**, before the first scene loads. Nothing needs to be placed in a scene.

| Member | Description |
| --------------- | --------------- |
| `BugSplat.Instance` | The live client, or `null` before initialization. Set before the first scene loads when **Initialize Automatically** is on, so it is ready inside any `Awake`. |
| `BugSplat.IsInitialized` | Whether `Instance` is set. |
| `BugSplat.Initialize(configure = null)` | Initializes from the asset selected in **Edit > Project Settings > BugSplat** and returns the client. For projects that turn **Initialize Automatically** off — to wait for a consent screen, say. Pass `configure` to start from a copy of the asset with your changes applied: `BugSplat.Initialize(o => o.Database = database)`. The build reads the asset, so a per-platform native crash reporting switch can be turned off there but not on. Calling it again logs a warning and returns the existing instance; with no asset selected it warns and returns `null`. |
| `BugSplat.Initialize(BugSplatOptions)` | Initializes from the given options. |
| `BUGSPLAT_DISABLED` | Scripting define. BugSplat is off for that build target: no initialization, no build validation. The per-build-configuration form of the `Enabled` option. |

### Turning BugSplat on and off

Two independent questions:

| | On the asset | As a define | Effect |
| --- | --- | --- | --- |
| **Does BugSplat run at all?** | `Enabled` (default on) | `BUGSPLAT_DISABLED` | Off: no initialization, and builds are not validated. An explicit `BugSplat.Initialize` call is still honored. |
| **Who starts it?** | `InitializeAutomatically` (default on) | — | Off: BugSplat does not start itself; your code calls `BugSplat.Initialize`. The database is still validated, because you still intend to report. |

Use `Enabled` for a project-wide switch and `BUGSPLAT_DISABLED` for a per-build-target one — a build script that leaves it on for development and off for QA and release, for example. The define is set under **Edit > Project Settings > Player > Scripting Define Symbols**, or with `PlayerSettings.SetScriptingDefineSymbols`.

> [!NOTE]
> A misconfiguration — no asset selected, or an empty database — **fails a release build** and only **warns on a development build**. Iterating on something unrelated never needs BugSplat filled in first; shipping a release player that silently reports nothing does not slip through.


> [!NOTE]
> `BugSplatManager` is obsolete. A 4.x scene that still has one keeps working: the component adopts the instance created at startup, or initializes from its own asset when **Initialize Automatically** is off. Remove it when convenient — see [Migrating from 4.x](migrating-from-4x.md).

## BugSplat Options

| Option | Description |
| --------------- | --------------- |
| Database  | The name of your BugSplat database. | 
| Application| The name of your BugSplat application. Defaults to Application.productName if no value is set.|
| Version | The version of your BugSplat application. Defaults to Application.version if no value is set.|
| Enabled | Whether this project uses BugSplat at all. `true` by default. Off means it does not initialize and builds are not validated — see [Turning BugSplat on and off](#turning-bugsplat-on-and-off) |
| InitializeAutomatically | Initialize BugSplat from this asset before the first scene loads. `true` by default. Turn it off to call `BugSplat.Initialize` yourself, for example after a consent screen |
| RegisterLogMessageReceived | Register a callback and report `LogType.Exception` log messages as they happen. `true` by default |
| CaptureExceptionsOnBackgroundThreads | Also capture unhandled exceptions thrown on background threads. `true` by default. Requires RegisterLogMessageReceived. See [Background thread exceptions](usage.md#background-thread-exceptions) |
| CaptureUnobservedTaskExceptions | Also capture exceptions from Tasks that faulted and were never awaited — these never reach Unity's log at all. `true` by default. Requires RegisterLogMessageReceived. See [Unobserved task exceptions](usage.md#unobserved-task-exceptions) |
| Description | A default description that can be overridden by call to Post.|
| Email | A default email that can be overridden by call to Post.|
| Key | A default key that can be overridden by call to Post.|
| Notes | A default general purpose field that can be overridden by call to post |
| User | A default user that can be overridden by call to Post |
| Attributes | Name/value pairs attached to every report |
| CaptureEditorLog| Should BugSplat upload Editor.log when Post is called|
| CapturePlayerLog| Should BugSplat upload Player.log when Post is called. Enabled by default — see [Player.log and privacy](#playerlog-and-privacy) |
| LogFileMaxSizeMB | Maximum size, in MB, of each log file uploaded with a report. `10` by default |
| CaptureScreenshots | Should BugSplat a screenshot and upload it when Post is called |
| PostExceptionsInEditor | Should BugSplat upload exceptions when in editor. Defaults to false so play mode exceptions stay out of your database |
| PersistentDataFileAttachmentPaths |  Paths to files (relative to Application.persistentDataPath) to attach to managed reports, and to native crash reports on platforms where native crash reporting is enabled |
| CaptureBreadcrumbs | Experimental. Keep the most recent 256 breadcrumbs (events BugSplat records, Unity log messages in category `log`, and your own) in memory and attach them to crash, hang, error and feedback reports. They can contain personal data. On Xbox, native reports need a BugSplat Xbox package built with bugsplat-windows 9.11.0 or newer. `false` by default; the other breadcrumb and log message options below apply only when it is on. See [Breadcrumbs](usage.md#breadcrumbs) |
| BreadcrumbsForSceneChanges | Add a breadcrumb when a scene is loaded or unloaded, or the active scene changes. `true` by default |
| BreadcrumbsForLifecycle | Add a breadcrumb on focus, pause, resume and quit. `true` by default |
| BreadcrumbsForLowMemory | Add a breadcrumb on a low memory warning. `true` by default |
| BreadcrumbsForScreenChanges | Add a breadcrumb when the resolution, full screen mode or orientation changes. `true` by default |
| BreadcrumbsForSlowFrames | Add a breadcrumb for a frame longer than `SlowFrameThresholdMs`, at most one every 5 seconds. `true` by default |
| SlowFrameThresholdMs | How long a frame takes before it counts as slow. `500` by default, minimum `50` |
| BreadcrumbsForReachability | Add a breadcrumb when network reachability changes. `true` by default |
| BreadcrumbsForReports | Add a breadcrumb for each C# exception report BugSplat sends, with the exception's type, and its message if your code sent it with `Post`. `true` by default |
| CaptureLogMessages | Add Unity log messages at or above `MinimumLogLevel` as breadcrumbs in category `log`. `true` by default. They can contain personal data: turn this off to leave them out, or remove private text with `BugSplatBreadcrumbs.BeforeAdd` |
| MinimumLogLevel | The lowest level of Unity log message kept. `Warning` by default |
| CaptureReplay | Experimental. Keep the last few seconds of low frame rate screenshots in memory and attach them to crash, hang and error reports. They show everything on the screen, including personal data. On Xbox, native reports need a BugSplat Xbox package built with bugsplat-windows 9.11.0 or newer. `false` by default. See [Replay](usage.md#replay) |
| ReplayIntervalMs | Milliseconds between replay frames. `1000` by default, minimum `100` |
| ReplayFrameCount | How many replay frames to keep. `20` by default, between `1` and `120` |
| ReplaySlotCapacityKB | Room for one frame in KiB. `96` by default, between `4` and `1024`. A frame that doesn't fit is encoded again at lower quality, and skipped if it still doesn't fit. Frame count times slot capacity stays under 16 MiB, so fewer frames are kept when it wouldn't |
| ReplayMaxSize | Longest edge of a replay frame in pixels. `640` by default |
| SymbolUploadTimeoutMinutes | Minutes a post-build symbol upload may run before it is stopped and reported as failed. `30` by default; `0` waits indefinitely. See [Timeouts and Failures](symbol-upload.md#timeouts-and-failures) |
| FailBuildOnSymbolUploadError | Fail the build when a post-build symbol upload fails or times out. `false` by default, so a failed upload is logged as an error and the build succeeds |
| UseNativeCrashReportingForWindows | Use native crash reporting library (bugsplat-windows) for Windows builds. Works with both Mono and IL2CPP. On by default |
| UploadDebugSymbolsForWindows | Upload `.pdb`, `.dll` and `.exe` symbols to BugSplat for Windows builds. `true` by default — Windows has always uploaded automatically, so defaulting it off would silently stop existing projects symbolicating. Also needs **Copy PDB Files**, which only a Windows editor can check; from other editors the upload runs regardless and a warning is logged |
| WindowsLineNumberMappingsPath | Where to find IL2CPP's `LineNumberMappings.json` for Windows builds, if BugSplat's search doesn't find it. A file or a folder; relative to the project folder. Empty by default. See [Windows Symbols](windows.md#windows-symbols) |
| WindowsShowCrashDialog | Show the BugSplat crash dialog when a native crash occurs on Windows (default). When disabled, crash reports are sent silently |
| WindowsHangDetectionTimeoutMs | Native hang detection timeout in milliseconds for Windows. 0 (default) disables hang detection |
| UseNativeCrashReportingForMac | Use native crash reporting (bugsplat-apple) for macOS builds. Works with both Mono and IL2CPP. On by default. See [Mono players](macos.md#mono-players) |
| UploadDebugSymbolsForMac | Upload dSYMs to BugSplat for macOS builds. `false` by default |
| MacAutoSubmitCrashReport | Submit macOS crash reports without asking the user. `false` by default — the convention on desktop, and bugsplat-apple's own macOS default |
| MacAutoSubmitFatalHangReport | Submit macOS fatal hang reports without asking the user. `true` by default. Needs `MacAutoSubmitCrashReport` off too before a dialog can appear |
| MacHangDetectionThresholdSeconds | Seconds the macOS main thread must be blocked before BugSplat declares a hang. `5` by default, above bugsplat-apple's own 2 because Unity blocks the main thread for seconds on scene loads and shader warmup. Positive values below 0.1 are clamped to 0.1; zero or less is not usable and falls back to bugsplat-apple's own default with a warning |
| UseNativeCrashReportingForIos | Use native crash reporting (bugsplat-apple) for iOS builds. On by default |
| UploadDebugSymbolsForIos | Add an Xcode build phase that uploads dSYMs to BugSplat. `false` by default |
| IosAutoSubmitCrashReport | Submit iOS crash reports without asking the user. `true` by default — the convention on mobile, and bugsplat-apple's own iOS default |
| IosAutoSubmitFatalHangReport | Submit iOS fatal hang reports without asking the user. `true` by default. Needs `IosAutoSubmitCrashReport` off too before a dialog can appear |
| IosHangDetectionThresholdSeconds | Seconds the iOS main thread must be blocked before BugSplat declares a hang. `5` by default, above bugsplat-apple's own 2 because Unity blocks the main thread for seconds on scene loads and shader warmup. Positive values below 0.1 are clamped to 0.1; zero or less is not usable and falls back to bugsplat-apple's own default with a warning |
| UseNativeCrashReportingForAndroid | Use native crash reporting (bugsplat-android) for Android builds. On by default |
| UploadDebugSymbolsForAndroid | Upload the generated symbols archive to BugSplat for Android builds. `false` by default |
| CaptureWebAssemblyCrashes | Report WebAssembly traps and aborts on WebGL from JavaScript, including ones before BugSplat initializes. On by default. Off also leaves `BugSplatWebGL.jspre` out of the build. See [WebGL](webgl.md) |
| UploadDebugSymbolsForWebGL | Upload the function-name map, the WebAssembly source map and `LineNumberMappings-webgl.json` for WebGL builds, and set the build flags they need for the duration of each build. `false` by default. See [WebGL](webgl.md) |

> [!NOTE]
> `ShouldPostException` is not a field on the `BugSplatOptions` asset. It is a runtime-only property you assign on your `BugSplat` instance in code — see [Preventing Repeated Reports](usage.md#preventing-repeated-reports).

> [!NOTE]
> `PersistentDataFileAttachmentPaths` entries are relative to `Application.persistentDataPath`, so write `logs/session.log`, not `/Users/you/Desktop/session.log`. An absolute path is skipped with a warning that quotes the entry as you wrote it: a path from the machine that authored the options asset would not exist on a teammate's machine, in CI, or on a player's device, and the sandboxed platforms cannot read outside their own container at all.

## Attributes on Native Crash Reports

Where native crash reporting is enabled, `Attributes` is mirrored to the native crash reporter as it changes, so a native crash report carries the attributes set at the moment of the crash. Removing a key or calling `Clear` removes it there too:

```cs
bugsplat.Attributes["level"] = "3";
bugsplat.Attributes.Remove("level");
```

On every platform with native crash reporting the attribute is gone from later native crash reports. On Xbox that needs the BugSplat Xbox package's `BugSplat.dll` to come from bugsplat-windows 9.6.0 or newer; with an older one the attribute stays on native crash reports with an empty value, and BugSplat logs a warning the first time. `SetNativeAttribute` and `RemoveNativeAttribute` change the native reporter directly, without touching `Attributes` or managed posts.

`Attributes` can be read and changed from any thread.

## Player.log and privacy

`CapturePlayerLog` is **enabled by default** on both construction paths — a new `BugSplatOptions` asset and a `BugSplat` created in code both start with it on — because `Player.log` is the most useful attachment on a crash report. WebGL is the exception: the platform has no `Player.log`, so a `BugSplat` created in code there defaults to off and the setting has no effect. Unity doesn't write a `Player.log` on Android or iOS either, so there the setting is on but has nothing to attach. Be aware that Unity writes it under the user's profile directory on every desktop platform, and it records file system paths that contain the operating system username. If you would rather not collect that, uncheck **Capture Player Log** on your options asset, or set the property in code:

```cs
bugsplat.CapturePlayerLog = false;
```

> **Upgrading from 4.x:** `BugSplatOptions` assets created before 5.0.0 keep whatever value is already serialized in the asset file; only newly created assets pick up the new default. Check the field on your existing asset if you want the new behavior.

## Attaching Files to Native Crash Reports

`Attachments` adds files to managed posts only. A native crash is captured and uploaded by the platform's crash reporter, which never sees that list. Two things do reach native reports, both only when native crash reporting is enabled for the platform: `PersistentDataFileAttachmentPaths` on your options asset, which is applied to both mechanisms at startup, and `AttachNativeLogFile` in code:

```cs
bugsplat.AttachNativeLogFile("/path/to/support.log");
bugsplat.DetachNativeLogFile("/path/to/support.log");
```

Attaching is **additive and idempotent**. You can attach several files: attaching one never displaces another, and attaching the same file twice attaches it once. Windows and Xbox take at most 24 files, `Player.log` included. Paths are resolved to full paths before they are compared — and compared case-insensitively on Windows — so `"logs/support.log"` and `"C:\Game\Logs\Support.log"` are recognized as the file they name rather than as new attachments. `DetachNativeLogFile` removes one file and leaves the rest attached.

Support by platform:

| Platform | Native attachments |
|---|---|
| Windows, Xbox | Up to 24 |
| macOS | Multiple |
| iOS | Multiple |
| Android | Multiple |

On macOS and iOS a file attached with `AttachNativeLogFile`, including `Player.log`, is truncated to its last 10 MB; other files, such as `PersistentDataFileAttachmentPaths` and the replay, are attached whole.

> **Register native attachments during initialization.** On macOS and iOS a crash report is uploaded at the *next* launch, and BugSplat asks for that report's attachments then, in a fresh process. A path registered part-way through a session is not remembered across the crash, so it never reaches the report. `PersistentDataFileAttachmentPaths` is applied on every launch and is unaffected by this. On Windows, and on Android 8 to 11, the files are read when the crash happens. On Android 12 and later they are read at the next launch, from paths saved when you attached them. On both platforms `AttachNativeLogFile` takes effect whenever you call it.

`Player.log` ships with managed posts on every platform that writes one: Windows, macOS and Linux. Unity writes no `Player.log` on Android, iOS or WebGL.

`CapturePlayerLog` uses the same mechanism with `Application.consoleLogPath`, so the two cooperate: setting it `false` detaches only `Player.log`, and attaching your own file leaves `Player.log` alone. Prefer `CapturePlayerLog` for that file rather than attaching `Application.consoleLogPath` yourself — see [Player.log and privacy](#playerlog-and-privacy).
