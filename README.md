[![bugsplat-github-banner-basic-outline](https://user-images.githubusercontent.com/20464226/149019306-3186103c-5315-4dad-a499-4fd1df408475.png)](https://bugsplat.com)
<br/>
# <div align="center">BugSplat</div> 
### **<div align="center">Crash and error reporting built for busy developers.</div>**
<div align="center">
    <a href="https://twitter.com/BugSplatCo">
        <img alt="Follow @bugsplatco on Twitter" src="https://img.shields.io/twitter/follow/bugsplatco?label=Follow%20BugSplat&style=social">
    </a>
    <a href="https://discord.gg/K4KjjRV5ve">
        <img alt="Join BugSplat on Discord" src="https://img.shields.io/discord/664965194799251487?label=Join%20Discord&logo=Discord&style=social">
    </a>
    <br/>
    <a href="https://openupm.com/packages/com.bugsplat.sdk/">
        <img alt="BugSplatUnity on OpenUPM" src="https://img.shields.io/npm/v/com.bugsplat.sdk?label=openupm&registry_uri=https://package.openupm.com">
    </a>
</div>

## 👋 Introduction

BugSplat's `com.bugsplat.sdk` package reports native crashes, C# exceptions, hangs, log files, screenshots, and user feedback from Unity games on Windows, macOS, Linux, iOS, Android, WebGL, Xbox, PlayStation 5, and Nintendo Switch 2. On Windows, macOS, Linux, Android and iOS, native crashes and hangs go through one native reporter, [bugsplat-native](https://github.com/BugSplat-Git/bugsplat-native). See **Platform Support** below for what each platform captures.

Before you proceed, please make sure you have completed the following checklist:
* [Sign Up](https://app.bugsplat.com/v2/sign-up) as a new BugSplat user
* [Log In](https://app.bugsplat.com/cognito/login) to your account
* Note the name of the database in your account that this project will report to — you'll enter it in Project Settings

## 🏗 Installation

BugSplat's `com.bugsplat.sdk` package can be added to your project via [OpenUPM](https://openupm.com/packages/com.bugsplat.sdk/) or a URL to our git [repository](https://github.com/BugSplat-Git/bugsplat-unity.git).

> [!NOTE]
> BugSplat 5.0.1 and earlier were published as `com.bugsplat.unity`. To upgrade, remove `com.bugsplat.unity` from your project's `Packages/manifest.json`, then add `com.bugsplat.sdk` using one of the options below. Your Project Settings > BugSplat configuration is kept.

### OpenUPM
Information on installing OpenUPM can be found [here](https://openupm.com). After installing OpenUPM, run the following command to add BugSplat to your project.

```sh
openupm add com.bugsplat.sdk
```

### Git
Information on adding a Unity package via a git URL can be found [here](https://docs.unity3d.com/Manual/upm-ui-giturl.html).

```sh
https://github.com/BugSplat-Git/bugsplat-unity.git
```

## 🧑‍🏫 Sample

> [!TIP]
> BugSplat recommends building with the IL2CPP backend for the best crash reporting experience. For more information please see the [Player Settings](#-player-settings) section.

After installing `com.bugsplat.sdk`, you can import a sample project to help you get started with BugSplat. Click here if you'd like to skip the sample project and get straight to the [usage](Documentation~/usage.md) instructions.

To import the sample, select **BugSplat** in the Package Manager, open the **Samples** tab, and click **Import** next to **my-unity-crasher**.

![Importing the Sample](Documentation~/images/package-manager-import-sample.png)


In the Project Assets browser, open the **Sample** scene from `Samples > BugSplat > Version > my-unity-crasher > Scenes`.

![Finding the Sample](Documentation~/images/sample-scene-in-project.png)

Next, open **Edit > Project Settings > BugSplat**, click **Create** (or pick your project's existing asset), and enter the name of a database from your BugSplat account. The sample ships no options asset of its own, so it always reports to your database. To exercise everything it offers, also check **Post Exceptions In Editor** and every platform under **Upload Debug Symbols For** — see the [sample's README](Samples~/my-unity-crasher/README.md).

![Configuring BugSplat](Documentation~/images/options.png)

> [!NOTE]
> The sample's UI labels use TextMeshPro. If the button text appears blank, import TMP Essentials via **Window > TextMeshPro > Import TMP Essential Resources**. TextMeshPro can't render without its default font asset, which is imported per-project and can't be bundled in the sample.

Click **Play** and run a scenario from the **Crash Scenarios** menu to send an error report to BugSplat. Scenarios are grouped by the mechanism that captures them, and the menu is platform-aware — each platform lists only what it can capture. Native scenarios are disabled in the editor and need a built player; see the [sample README](https://github.com/BugSplat-Git/bugsplat-unity/blob/main/Samples~/my-unity-crasher/README.md) for the full scenario matrix. To view the error report, navigate to the BugSplat [Dashboard](https://app.bugsplat.com/v2/dashboard) and ensure you have selected the correct database.

![Running the Sample](Documentation~/images/sample-crash-scenarios.png)

Navigate to the [Crashes](https://app.bugsplat.com/v2/crashes) page, and click the value in the ID column to see the details of your report, including the call stack, log file, and screenshot of your app when the error occurred.

![BugSplat Crash Page](https://github.com/BugSplat-Git/bugsplat-unity/assets/2646053/f108d7e9-ee90-4a09-a7b4-8a9b5d764942)

## 🧰 Player Settings

For best results, BugSplat recommends building with the `IL2CPP` backend. The `Mono` backend is supported, but has several limitations. With `IL2CPP`, BugSplat can capture fully symbolicated C# exception traces in production, as well as native crashes that contain call stacks mapped back to their original C# function names, file names, and line numbers.

To optimize your game for crash reporting, open `Player Settings` (`Edit > Player Settings`). Navigate to the `Configuration` section. For `Scripting Backend` choose `IL2CPP` and for `IL2CPP StackTrace Information` choose `Method Name, File Name, and Line Number`.

![Unity Player Settings](https://github.com/user-attachments/assets/ed459d7e-8580-4e8d-b6aa-386ecaa51a56)

## ⚙️ Configuration

Open **Edit > Project Settings > BugSplat** and click **Create**, or select an existing `BugSplatOptions` asset, then enter the name of a database from your BugSplat account ([sign up](https://app.bugsplat.com/v2/sign-up) if you don't have one). That is the whole setup: BugSplat initializes itself from that asset before the first scene loads, in the editor and in every player, and nothing needs to be placed in a scene.

If **Application** or **Version** are left empty, BugSplat defaults them to `Application.productName` and `Application.version`.

Exceptions thrown in the editor are not uploaded by default, so play mode errors never reach the database you ship with. Check **Post Exceptions In Editor** on the options asset (or set `BugSplat.Instance.PostExceptionsInEditor = true` in code) while you verify your integration.

A **release** build fails if no options asset is selected or its database is empty, so a misconfigured project cannot ship a player that silently reports nothing. A **development** build only warns, so iterating never requires BugSplat to be filled in first.

Not using BugSplat yet, or only in QA and release? Uncheck **Enabled** on the asset, or define `BUGSPLAT_DISABLED` for the build targets you want it off for. Both mean no initialization and no build validation — see [Turning BugSplat on and off](Documentation~/api.md#turning-bugsplat-on-and-off).

Your code reaches the client through `BugSplat.Instance`, which is ready inside any `Awake`:

```cs
BugSplat.Instance.Attributes["level"] = currentLevel;
```

To start BugSplat yourself — after a consent screen, for example — turn off **Initialize Automatically** on the asset and call `BugSplat.Initialize()` when you are ready. To change values at runtime, such as a database chosen per environment, pass them in: `BugSplat.Initialize(o => o.Database = database)` initializes from a copy of the asset with your changes applied.

Scripts, CI, and AI agents can do all of this without the Editor UI: one options asset on disk is enough, and there is a batch-mode command. See [Automation](Documentation~/automation.md).

> [!NOTE]
> Upgrading from 4.x? A `BugSplatManager` left in a scene keeps working but is no longer needed. See [Migrating from 4.x](Documentation~/migrating-from-4x.md).

## 🧭 Platform Support

Every player platform runs the same native reporter, [bugsplat-native](Documentation~/native.md); the per-platform pages cover setup: [Windows](Documentation~/windows.md), [macOS](Documentation~/macos.md), [Linux](Documentation~/linux.md), [Android](Documentation~/android.md), [iOS](Documentation~/ios.md). WebGL has no native code and keeps its own reporter, covered in [WebGL](Documentation~/webgl.md).

| Capability | Windows | macOS | Linux | Android | iOS | WebGL |
| --- | --- | --- | --- | --- | --- | --- |
| Managed C# exceptions | Yes | Yes | Yes | Yes | Yes | Yes |
| Native crashes | Yes (Mono or IL2CPP) | Yes | Yes | Yes | Yes (in process) | WebAssembly traps and aborts (in the page) |
| Crash dialog at crash time | Yes | Yes | Yes | No (next launch) | No (next launch) | No |
| Hang detection | Yes | Yes | Yes | Yes | Yes | No |
| Non-fatal capture (`CaptureReport`) | Yes | Yes | Yes | Yes | Yes | No |
| Heap / full memory dumps | Yes | Yes | Yes | Yes | No | No |
| Offline retry of reports | Yes | Yes | Yes | Yes | Yes | No |
| User feedback (`PostFeedback`) | Yes | Yes | Yes | Yes | Yes | No |
| Automatic symbol upload | Yes | Yes | Yes | Yes | Yes | Yes |

- **Managed C# exceptions** are captured on every platform through Unity's log callbacks — including [background threads](Documentation~/usage.md#background-thread-exceptions). In a player they are posted through the native SDK as structured reports, with a crash id and support-response URL like any other report; in the editor and on WebGL they post directly over HTTPS. WebGL uses a separate reporter that cannot attach log files or screenshots.
- **Native crashes** are on by default (`UseNativeCrashReporting`). An out-of-process `BugSplatMonitor` writes the dump while the player is frozen on Windows, macOS, Linux and Android; iOS uses an in-process handler. On WebGL, a WebAssembly trap or abort (memory access out of bounds, out of memory) is reported from JavaScript, with the last 100 console lines attached; turn it off with `CaptureWebAssemblyCrashes`. See [WebGL](Documentation~/webgl.md). The runtime is compiled out of the editor, so play mode exercises the managed rows only.
- **Hang detection** is opt-in through `HangDetectionTimeoutMs` (`0`, disabled, by default) and works the same way everywhere: BugSplat sends a heartbeat every frame and the SDK's watchdog reports when it stops.
- **Offline retry**: every report is written to disk first and uploaded on a later launch if it cannot go out now.
- **Replay** (experimental) is off by default. With `CaptureReplay` on, the last 20 seconds of low frame rate screenshots are kept in memory by the native crash reporter and attached to crash, hang, error and feedback reports as one `replay.bsr` file. The screenshots show everything on the screen, including personal data, so pause replay on private screens. It needs native crash reporting and asynchronous GPU readback, so it is off in the editor and on WebGL. See [Replay](Documentation~/usage.md#replay).
- **Breadcrumbs** (experimental) are off by default. They are one timeline of what happened before the crash: events BugSplat records on its own (scene loads, focus changes and more), Unity's log warnings and errors (added with category `log`), and breadcrumbs your code adds with `BugSplatBreadcrumbs.Add`. With `CaptureBreadcrumbs` on, the latest 256 are kept in memory by the native crash reporter and attached to crash, hang, error and feedback reports as one `breadcrumbs.bsb` file. They need native crash reporting, so they are off in the editor and on WebGL. They can contain personal data, log messages above all: `CaptureLogMessages` turns log messages off, and `BugSplatBreadcrumbs.BeforeAdd` can change or drop anything before it is kept. See [Breadcrumbs](Documentation~/usage.md#breadcrumbs).
- **User feedback** is posted with `bugsplat.PostFeedback(group, description)`. The group is the category the report is filed under, such as `Bug`, `Friction`, `Configuration`, or `Idea`; the specifics of one report go in the description. WebGL has no feedback client and logs an error instead.
- **Automatic symbol upload** runs as a post-build step and needs [symbol upload credentials](Documentation~/symbol-upload.md#symbol-upload-credentials). Windows uploads `.pdb`, `.dll`, and `.exe` files. **Copy PDB files** (Build Settings → Windows) can only be read from a Windows editor, so that is the only host where the upload is skipped when it's off; from any other host the upload runs regardless and a warning is logged, because a build made without it contains no `.pdb` files and its crash reports will not symbolicate. macOS, Linux, iOS and Android upload Breakpad `.sym` files produced from dSYMs, ELF debug files and `.so` files (`--dump-syms`). WebGL uploads the function-name map, the WebAssembly source map and `LineNumberMappings-webgl.json` when `UploadDebugSymbolsForWebGL` is set, which also changes several build settings for the duration of each WebGL build ([WebGL](Documentation~/webgl.md#symbol-upload)).

**Consoles.** On Xbox (GDK), native crash reporting needs the BugSplat Xbox add-on, which is available to verified Xbox developers from the **Gaming Consoles** tab of your database's **Integrations** page in BugSplat. Without the add-on, an Xbox player reports managed exceptions only. PlayStation 5 and Nintendo Switch 2 crashes are collected by each platform's own crash reporting and processed by BugSplat; the console guides on the same tab cover Unity setup.

Two things that don't fit the table: `Post(FileInfo minidump)` posts a minidump you produced yourself over HTTPS on every platform except WebGL; and IL2CPP's `LineNumberMappings.json`, which maps generated C++ frames back to C# names, files, and line numbers, is uploaded on Windows, macOS, iOS, Android, and WebGL, under a per-platform name on macOS, iOS, Android, and WebGL so builds of one version don't overwrite each other's mappings. Unity writes that file only when **Player Settings > Other Settings > IL2CPP Stacktrace Information** is set to **Method Name, File Name, and Line Number**; the default, **Method Name**, leaves IL2CPP crash reports with generated C++ files and lines.

## 📚 Documentation

Everything above gets you reporting. These pages cover the rest.

| Page | What's in it |
| --- | --- |
| [Usage](Documentation~/usage.md) | Adding metadata, try/catch reporting, throttling, background thread and unobserved task exceptions, breadcrumbs (experimental), replay (experimental), support responses |
| [Native crash reporting](Documentation~/native.md) | How bugsplat-native works in a player, the files to ship, every native option |
| [Windows](Documentation~/windows.md) | Heap dumps, hang detection, symbols, Windows Error Reporting |
| [macOS](Documentation~/macos.md) | Helpers in `Contents/Helpers`, signing and notarization, hang detection, dSYM upload |
| [Linux](Documentation~/linux.md) | Helpers next to the player, hang detection, symbol upload |
| [Android](Documentation~/android.md) | Player settings, `symbols.zip`, hang and ANR reporting |
| [iOS](Documentation~/ios.md) | In-process capture, dSYM upload, hang detection |
| [WebGL](Documentation~/webgl.md) | WebAssembly crash reporting from JavaScript, reports before initialization, symbol upload and the build settings it changes |
| [API](Documentation~/api.md) | Initialization (`BugSplat.Instance`, `BugSplat.Initialize`), every `BugSplatOptions` field, `Player.log` and privacy, native crash report attachments |
| [Symbol Upload](Documentation~/symbol-upload.md) | Credentials, where they resolve from, environment variables |
| [Migrating from 4.x](Documentation~/migrating-from-4x.md) | What 5.0.0 removed and renamed (options, constructor, shipped files), and what to change |
| [Automation](Documentation~/automation.md) | Setting up without the Editor UI — the options asset on disk, one batch-mode command, code-only initialization — and building in CI with the Unity CLI, for scripts, CI, and AI agents |

## 🧑‍💻 Contributing

BugSplat ❤️s open source! If you feel that this package can be improved, please open an [Issue](https://github.com/BugSplat-Git/bugsplat-unity/issues). If you have an awesome new feature you'd like to implement, we'd love to merge your [Pull Request](https://github.com/BugSplat-Git/bugsplat-unity/pulls). You can also send us an [email](mailto:support@bugsplat.com), join us on [Discord](https://discord.gg/K4KjjRV5ve), or message us via the in-app chat on [bugsplat.com](https://bugsplat.com).
