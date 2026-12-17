[&larr; BugSplat for Unity](../README.md)

# 🍎 iOS

The bugsplat-unity plugin supports native crash reporting on iOS via [bugsplat-apple](https://github.com/BugSplat-Git/bugsplat-apple), which uses PLCrashReporter to capture crashes via Mach exception handling. Native crash reporting (`UseNativeCrashReportingForIos`) is on by default; to upload symbols as well, set `UploadDebugSymbolsForIos` to `true` on your `BugSplatOptions` asset (**Edit > Project Settings > BugSplat**).

When native crash reporting is enabled, BugSplat automatically disables Unity's built-in crash reporter during the build to prevent conflicts with PLCrashReporter. Crashes are captured at crash time and uploaded on the next app launch.

For IL2CPP builds, BugSplat will also upload Unity's `LineNumberMappings.json` alongside dSYMs. This enables BugSplat to map IL2CPP-generated C++ symbols back to original C# method names, file names, and line numbers. The Unity build copies it into the Xcode project as `LineNumberMappings-ios.json`, and the upload script uploads that, so an iOS build never overwrites the mappings of a macOS or Windows build that shares its version. Exporting into an existing Xcode project removes the `LineNumberMappings.json` copy older versions left there. Unity only generates the file when **Edit > Project Settings > Player > Other Settings > IL2CPP Stacktrace Information** is set to **Method Name, File Name, and Line Number**; without it, the build log warns and names the setting.

Unity does not write a `Player.log` on iOS — log output goes to the device console, which Xcode and Console.app show — so `CapturePlayerLog` has no effect on iOS reports. To attach your own log file to native iOS crash reports, see [Attachments](#attachments).

### Symbol Upload Build Phase

With `UploadDebugSymbolsForIos` on, the Unity build writes `bugsplat-upload-symbols.sh` into the Xcode project and adds an **Upload symbols to BugSplat** build phase that runs it. Every export rewrites the script, so it always uploads under the current version. If you check the Xcode project into version control, check in the script too.

**If you export with Append, or keep the Xcode project in version control, delete the old phase once.** BugSplat for Unity 5.2.0 and older put the whole script in a build phase named **Upload dSYM files to BugSplat**. That phase stays in an existing Xcode project and keeps uploading under the version it was exported with. The Unity build logs a warning while it's there. To remove it, do one of these:

- In Xcode, select the project, then the **Unity-iPhone** target, open **Build Phases**, and delete **Upload dSYM files to BugSplat**.
- Export again from Unity with **Replace**. This also discards any other change you made to the Xcode project.

A phase generated before 5.0.0 contains your Client ID and Secret in plain text, so rotate them if the project was ever shared or committed.

## Attachments

A native crash report is uploaded at the **next launch**, not at crash time, and BugSplat asks for its attachments then — in a fresh process that did not experience the crash. A file registered with `AttachNativeLogFile` part-way through a session is therefore not remembered across the crash and never reaches the report.

Register native attachments during initialization instead. `BugSplatOptions.PersistentDataFileAttachmentPaths` is applied on every launch and is unaffected by this. Log files attached with `AttachNativeLogFile`, including `Player.log`, are truncated to their last 10 MB; other files are attached whole. See [Attaching Files to Native Crash Reports](api.md#attaching-files-to-native-crash-reports).

## Testing on Device

A debugger claims the Mach exception ports before PLCrashReporter does, so **a crash that happens under the Xcode debugger never reaches BugSplat**. Hang detection is suppressed outright while a debugger is attached. Xcode's **Build And Run** leaves the debugger on, so a crash triggered that way produces no report and no explanation.

Two ways to test:

- Uncheck **Product > Scheme > Edit Scheme > Run > Info > Debug executable**, then Run. Only the Run action changes; Test and Profile are unaffected.
- Or launch the app from the home screen instead of from Xcode.

Either way the report uploads on the **next** launch, not at crash time, so relaunch the app after the crash.

## Hang Detection

When `UseNativeCrashReportingForIos` is enabled, BugSplat also detects fatal main-thread hangs. No additional configuration is required. If the main thread stalls past the detection threshold and the app is subsequently terminated without recovering — by the OS watchdog at launch/resume, or by the user force-quitting — BugSplat uploads an `App Hang (Fatal)` report on the next launch. Hangs the app recovers from are not reported. Detection is suppressed while a debugger is attached, so test hang reporting on a build run without the Xcode debugger.
