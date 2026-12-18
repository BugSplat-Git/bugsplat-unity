[&larr; BugSplat for Unity](../README.md)

# 🍎 macOS

Native macOS crash reporting comes from [bugsplat-native](native.md): an out-of-process `BugSplatMonitor` built on Crashpad captures the crash and writes the minidump while the player is frozen, and `BugSplatReporter.app` shows the BugSplat dialog and uploads. Works with the **Mono** and **IL2CPP** scripting backends; IL2CPP is recommended, and is what produces `LineNumberMappings.json` so C# frames in native stacks symbolicate.

`UseNativeCrashReporting` is on by default. When it is on:

- Native crashes — `EXC_BAD_ACCESS`, aborts, uncaught C++ exceptions, stack overflows — are captured at crash time and, with `UploadPolicy.Dialog`, the BugSplat dialog appears immediately, as on Windows. Reports that can't be uploaded are sent on the next launch.
- `Player.log` is attached when `CapturePlayerLog` is enabled, and attachments can be added at any point in the session: the monitor copies them right after the dump.
- At build time, BugSplat copies `BugSplatMonitor`, `BugSplatReporter.app` and `theme/` into `<Game>.app/Contents/Helpers/`. For an Xcode project export, add them to the target yourself.
- Managed exceptions post through the same SDK as structured reports.

## Mono and CoreCLR players

Mono and CoreCLR handle some faults themselves: a null dereference in C# becomes a `NullReferenceException`, which BugSplat reports as a managed exception. Every other fault is a native crash, reported from the thread where it happened, including a thread that one of your native plugins created. There is nothing to set up.

## Signing and notarization

The helpers are executables inside your bundle, so they must be signed with your Developer ID (hardened runtime) along with the app before notarization — `codesign --deep` or an explicit pass over `Contents/Helpers` both work. `BugSplatMonitor` needs no entitlements of its own.

Unity signs the player ad hoc when it builds it, and BugSplat copies the helpers in afterwards without signing the app again. Until you sign the app, `codesign --verify` reports `a sealed resource is missing or invalid` for it. The build still runs on the Mac that built it, and signing for distribution replaces the ad hoc signature.

An explicit pass has to sign the two files in `Contents/Helpers/theme` as well as `BugSplatMonitor` and `BugSplatReporter.app`. `codesign` treats every file under `Contents/Helpers` as code, so signing the app while a file there is unsigned stops with `code object is not signed at all`.

**Mac App Store / App Sandbox:** the sandbox denies the Mach handshake the out-of-process monitor uses. Sandboxed builds are not supported by this version; leave `UseNativeCrashReporting` off for them and rely on managed exception reporting.

## Hang detection

Set `HangDetectionTimeoutMs` on the options asset. The SDK pings the main dispatch queue itself and BugSplat sends a heartbeat every frame; when both stop for longer than the timeout, the monitor dumps the live process and uploads a hang report. With `HangPolicy.Report` the game continues; with `ReportAndTerminate` the dialog offers Wait / Close.

## Testing Without the Debugger

A debugger claims the Mach exception ports before bugsplat-native's handler does, so **a crash that happens under the Xcode debugger never reaches BugSplat**. Xcode's **Build And Run** leaves the debugger on, so a crash triggered that way produces no report and no explanation.

Two ways to test:

- Uncheck **Product > Scheme > Edit Scheme > Run > Info > Debug executable**, then Run. Only the Run action changes; Test and Profile are unaffected.
- Or launch the app from the Finder instead of from Xcode.

## Symbols

Set `UploadDebugSymbolsForMac` to upload the build's dSYMs as Breakpad `.sym` files (`bugsplat symbols upload --dump-syms`) plus Unity's `LineNumberMappings.json` for IL2CPP builds, uploaded as `LineNumberMappings-macos.json` so a macOS build never overwrites the mappings of an iOS or Windows build that shares its version. Xcode project exports are skipped, since the dSYMs do not exist until Xcode builds. A Mono or CoreCLR build has a dSYM only when one of its native plugins ships one. With none, the dSYM upload is skipped and the build log says so. See [Symbol Upload](symbol-upload.md) for credentials.
