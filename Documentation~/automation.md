[&larr; BugSplat for Unity](../README.md)

# 🤖 Setting up without the Editor UI

Everything **Edit > Project Settings > BugSplat** does is a view over two files and one editor API, so a script, a CI job, or an AI agent can configure BugSplat without opening the editor's UI. This page is written for that reader.

There are three ways in. Pick the one that matches how the rest of your project is driven.

## 1. Write the options asset

BugSplat initializes from a `BugSplatOptions` asset. **A project with exactly one such asset needs nothing else** — it is selected automatically, in the editor and at build time. Put this at `Assets/BugSplat/BugSplatOptions.asset` (any path under `Assets/` works):

```yaml
%YAML 1.1
%TAG !u! tag:unity3d.com,2011:
--- !u!114 &11400000
MonoBehaviour:
  m_ObjectHideFlags: 0
  m_CorrespondingSourceObject: {fileID: 0}
  m_PrefabInstance: {fileID: 0}
  m_PrefabAsset: {fileID: 0}
  m_GameObject: {fileID: 0}
  m_Enabled: 1
  m_EditorHideFlags: 0
  m_Script: {fileID: 11500000, guid: 485e0e2b32558c54fb70b32dea6b7c38, type: 3}
  m_Name: BugSplatOptions
  m_EditorClassIdentifier: 
  Database: my-database
```

and next to it `BugSplatOptions.asset.meta`, with any fresh 32-hex-digit GUID:

```yaml
fileFormatVersion: 2
guid: 0123456789abcdef0123456789abcdef
NativeFormatImporter:
  externalObjects: {}
  mainObjectFileID: 11400000
  userData: 
  assetBundleName: 
  assetBundleVariant: 
```

The `m_Script` GUID is the package's `BugSplatOptions.cs` GUID and does not change between versions. Every field you leave out takes its default on import; the full list is in [API](api.md#bugsplat-options), and the field names in the YAML are exactly the C# names. `Database` is the only required one.

### If the project has more than one options asset

Nothing is picked silently — a build fails and tells you so. Select one explicitly by adding it to `ProjectSettings/EditorBuildSettings.asset`, using the GUID from the asset's `.meta`:

```yaml
  m_configObjects:
    com.bugsplat.unity.options: {fileID: 11400000, guid: <guid of the asset's .meta>, type: 2}
```

Or, from an editor script: `BugSplatUnity.Editor.BugSplatProjectOptions.Set(asset)`.

### Do not add the asset to Preloaded Assets yourself

BugSplat adds the selected asset to **Player Settings > Preloaded Assets** for the duration of a build and removes it again afterwards — that is how a player, which has no Project Settings to read, finds it. Leaving a `BugSplatOptions` in that list yourself is what you want to avoid: a player takes its options from the first one loaded, so two of them would make the choice depend on load order. A build that finds a `BugSplatOptions` there other than the selected one **fails** and names it.

## 2. Run one command

The editor can do all of the above for you in batch mode:

```sh
Unity -batchmode -quit -projectPath . \
  -executeMethod BugSplatUnity.Editor.BugSplatSetup.ConfigureFromCommandLine \
  -bugsplatDatabase my-database \
  [-bugsplatApplication "My Game"] [-bugsplatVersion 1.2.3] \
  [-bugsplatAssetPath Assets/BugSplat/BugSplatOptions.asset]
```

It updates the project's selected asset in place, or creates one at the given path (default `Assets/BugSplat/BugSplatOptions.asset`) and selects it. The process exits `0` on success and `1` with a logged reason on failure. Safe to run again with a new database.

The same call from an editor script:

```cs
using BugSplatUnity.Editor;

var options = BugSplatSetup.Configure("my-database", application: "My Game");
```

`BugSplatSetup.CreateAsset(path)` and `BugSplatProjectOptions.Get()` / `Set(asset)` / `FindAll()` are public for anything more particular.

## 3. Initialize from code

An options asset is always required: the build reads it to add the native crash reporting files, turn off Unity's own iOS crash reporter, and upload symbols. Your code decides when BugSplat starts, and can change values at runtime.

To time initialization yourself — a consent screen first, say — turn **Initialize Automatically** off on the asset and call:

```cs
BugSplat.Initialize();
```

To change values at runtime, pass them in. BugSplat initializes from a copy of the asset with your changes applied, and the asset is left alone:

```cs
BugSplat.Initialize(o =>
{
    o.Database = isProduction ? "my-game" : "my-game-qa";
    o.Version = buildNumber;
});
```

The per-platform native crash reporting switches can be turned off here but not on: the build reads them from the asset, so a player built with one off has no native files to start. Symbols are uploaded to the asset's database.

After initialization, `BugSplat.Instance` exposes `Attributes`, `Attachments`, the capture options and `ShouldPostException`, the `SetNative…` methods for user, email, notes, key, description and attributes on native reports, and the Windows crash dialog and hang detection setters.

To turn BugSplat **off**, define **`BUGSPLAT_DISABLED`** — no initialization, no build validation — or uncheck `Enabled` on the asset for a project-wide switch. Defining it per build target is how you keep BugSplat out of development builds while leaving it on for QA and release. Set the define per build target under **Edit > Project Settings > Player > Scripting Define Symbols**, from a script with `PlayerSettings.SetScriptingDefineSymbols`, or in `ProjectSettings/ProjectSettings.asset` under `scriptingDefineSymbols`.

## Building in CI with the Unity CLI

BugSplat's build steps run in every batch-mode build, so the [Unity CLI](https://unity.com/blog/meet-the-unity-cli)'s `unity build` needs nothing BugSplat-specific beyond credentials. The native crash reporting files are added and symbols are uploaded just as they are for a build from the editor. Set the [symbol upload credentials](symbol-upload.md#symbol-upload-credentials) as environment variables, then build:

```sh
export SYMBOL_UPLOAD_CLIENT_ID=...       # from your CI's secret store
export SYMBOL_UPLOAD_CLIENT_SECRET=...
unity build . --target Android --output-path ./out/MyGame.aab
```

With neither the variables nor a credentials file, the build still succeeds; symbol upload is skipped with a warning in the log. The Unity CLI is in beta, so check `unity build --help` for the flags your version takes.

An upload that fails, or runs longer than `SymbolUploadTimeoutMinutes` (30 by default; `0` waits indefinitely), is logged as an error, and the log gets a progress line every minute while an upload runs. The build still succeeds by default. To make a failed upload fail the CI job, turn on `FailBuildOnSymbolUploadError` in the options asset, or set it from your build script before calling `BuildPipeline.BuildPlayer`. See [Timeouts and Failures](symbol-upload.md#timeouts-and-failures).

In GitHub Actions, map the secrets onto the step that builds:

```yaml
- name: Build
  env:
    SYMBOL_UPLOAD_CLIENT_ID: ${{ secrets.SYMBOL_UPLOAD_CLIENT_ID }}
    SYMBOL_UPLOAD_CLIENT_SECRET: ${{ secrets.SYMBOL_UPLOAD_CLIENT_SECRET }}
  run: unity build . --target Android --output-path ./out/MyGame.aab
```

A platform's symbols are uploaded only when its `UploadDebugSymbolsFor…` option is on. Windows and Xbox default to on; macOS, Linux, iOS, and Android default to off. When they are uploaded depends on the platform:

- **Windows**: during `unity build`. Build on a Windows runner. **Copy PDB files** can only be read by a Windows editor, and Windows IL2CPP builds need one anyway. With it off, the build warns when it starts and uploads nothing. See [Windows](windows.md).
- **macOS**: during `unity build`, for a player built straight to a `.app`. An Xcode project export (**Create Xcode Project**) uploads nothing, and unlike iOS it gets no upload build phase, because the dSYMs don't exist until Xcode builds it. Upload them with the [BugSplat CLI](https://github.com/BugSplat-Git/bugsplat-cli) (`bugsplat symbols upload -b <database> -a <application> -v <version> -f "**/*.dSYM" --dump-syms`) after your `xcodebuild` step. See [macOS](macos.md).
- **Linux**: during `unity build`. The `.so`, `.debug` and `.x86_64` files in the build folder are uploaded as Breakpad `.sym` files. See [Linux](linux.md).
- **Android**: during `unity build`, from the `*.symbols.zip` Unity writes when **Debug Symbols** is **Full**. Nothing is uploaded from an **Export Project** build. See [Android](android.md).
- **iOS**: not during `unity build`, which only writes the Xcode project. The upload is an Xcode build phase that runs when you build that project, so set the two variables on the `xcodebuild` step too. See [iOS](ios.md).

## What you will see when it is wrong

Every message names both fixes, so a log is enough to act on:

- At startup with nothing configured: a warning, `BugSplat is not configured, so nothing will be reported. Open Edit > Project Settings > BugSplat, or add a BugSplatOptions asset anywhere under Assets/ …`
- At build time with nothing selected, several assets and none selected, or an empty database: a **release** build fails with the same guidance; a **development** build (`BuildOptions.Development`) only warns, so iterating never requires BugSplat to be configured first.
- A leftover `BugSplatManager` in a scene: a warning that it is no longer needed. It still works; see [Migrating from 4.x](migrating-from-4x.md).
