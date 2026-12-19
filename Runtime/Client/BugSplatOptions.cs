using System;
using System.Collections.Generic;
using UnityEngine;

namespace BugSplatUnity.Runtime.Client
{
	/// <summary>
	/// A single report attribute. Unity cannot serialize a Dictionary, so attributes are authored
	/// as a list of pairs.
	/// </summary>
	[Serializable]
	public class BugSplatAttribute
	{
		public string Name;
		public string Value;
	}

	[CreateAssetMenu(menuName = "BugSplat Options")]
	public class BugSplatOptions : ScriptableObject
	{
		[Header("BugSplat Account")]
		[Tooltip("The name of a database in your BugSplat account (sign up at app.bugsplat.com). Required.")]
		public string Database;

		[Tooltip("The name of your BugSplat application. Defaults to Application.productName if no value is set.")]
		public string Application;

		[Tooltip("The version of your BugSplat application. Defaults to Application.version if no value is set.")]
		public string Version;

		[Header("Initialization")]
		[Tooltip("Whether this project uses BugSplat at all. Off means BugSplat does not start itself and builds are not checked for a database, so you can keep it out of development builds without filling anything in. An explicit BugSplat.Initialize call is still honored. For per-build-target control from a build script, define BUGSPLAT_DISABLED instead.")]
		public bool Enabled = true;

		[Tooltip("Initialize BugSplat from this asset before the first scene loads. On by default, so nothing has to be placed in a scene. Turn it off to call BugSplat.Initialize yourself - after a consent screen, for example.")]
		public bool InitializeAutomatically = true;

		[Tooltip("Register a callback and report LogType.Exception log messages as they happen.")]
		public bool RegisterLogMessageReceived = true;

		[Tooltip("Also capture unhandled exceptions thrown on background threads. Unity only raises logMessageReceived for main-thread logs, so without this those exceptions are written to the log but never reported. Requires Register Log Message Received.")]
		public bool CaptureExceptionsOnBackgroundThreads = true;

		[Tooltip("Also capture exceptions from Tasks that faulted and were never awaited. These never reach Unity's log at all, so they are otherwise invisible. They surface only after a garbage collection notices the Task, so they are reported late and are not guaranteed to be reported before the process exits. Requires Register Log Message Received.")]
		public bool CaptureUnobservedTaskExceptions = true;

		[Header("Report Metadata")]
		[Tooltip("A default description that can be overridden by a call to Post.")]
		public string Description;

		[Tooltip("A default email that can be overridden by a call to Post.")]
		public string Email;

		[Tooltip("A default key that can be overridden by a call to Post.")]
		public string Key;

		[Tooltip("A default general purpose field that can be overridden by a call to Post.")]
		public string Notes;

		[Tooltip("A default user that can be overridden by a call to Post.")]
		public string User;

		[Tooltip("Attributes to attach to reports.")]
		public List<BugSplatAttribute> Attributes = new List<BugSplatAttribute>();

		[Header("Capture")]
		[Tooltip("Upload Editor.log when Post is called.")]
		public bool CaptureEditorLog;

		[Tooltip("Upload Player.log when Post is called (default). Player.log paths contain the OS username - uncheck to opt out. Has no effect on WebGL, Android or iOS, where Unity writes no Player.log.")]
		public bool CapturePlayerLog = true;

		[Tooltip("Maximum size of the log files to upload in MB. Defaults to 10MB if not set.")]
		public int LogFileMaxSizeMB = 10;

		[Tooltip("Take a screenshot and upload it when Post is called.")]
		public bool CaptureScreenshots;

		[Tooltip("Should BugSplat upload exceptions when in editor. Off by default so play mode exceptions stay out of your database.")]
		public bool PostExceptionsInEditor;

		[Tooltip("Paths to files, relative to Application.persistentDataPath, to attach to managed reports, and to native crash reports where native crash reporting is enabled. Entries that are not relative are skipped with a warning.")]
		public List<string> PersistentDataFileAttachmentPaths;

		[Header("Replay (Experimental)")]
		[Tooltip("Experimental: the API and file format may change. Keep the last few seconds of low frame rate screenshots in memory and attach them to crash, hang and error reports. Off by default. Nothing is uploaded unless a report is sent. The screenshots show everything on the screen, including personal data a player types or your game shows; call BugSplat.Instance.PauseReplay() while a screen shows any. Not available on WebGL, in batch mode, or on devices without asynchronous GPU readback.")]
		public bool CaptureReplay;

		[Tooltip("Milliseconds between replay frames. Defaults to 1000, one frame per second. Minimum 100.")]
		public int ReplayIntervalMs = 1000;

		[Tooltip("How many replay frames to keep. Defaults to 20. Between 1 and 120.")]
		public int ReplayFrameCount = 20;

		[Tooltip("Room for one replay frame in KiB. Defaults to 96. Between 4 and 1024. A frame that does not fit is encoded again at lower quality, and dropped if it still does not fit. Frame count times this stays under 16 MiB.")]
		public int ReplaySlotCapacityKB = 96;

		[Tooltip("Longest edge of a replay frame in pixels; larger screens are scaled down to fit. Defaults to 640.")]
		public int ReplayMaxSize = 640;

		[Header("Breadcrumbs (Experimental)")]
		[Tooltip("Experimental: the API and file format may change. Keep one timeline of what happened before a crash in memory, the latest 256 breadcrumbs, and attach it to crash, hang, error and feedback reports: events BugSplat records on its own (the options below), Unity log warnings and errors (category log), and breadcrumbs you add with BugSplatBreadcrumbs.Add. Off by default; while it is off, nothing is kept and BugSplatBreadcrumbs.Add does nothing. Breadcrumbs, and log messages above all, can contain personal data; remove it with BugSplatBreadcrumbs.BeforeAdd. Independent of replay.")]
		public bool CaptureBreadcrumbs;

		[Tooltip("Add a breadcrumb when a scene is loaded or unloaded and when the active scene changes.")]
		public bool BreadcrumbsForSceneChanges = true;

		[Tooltip("Add a breadcrumb when the player gains or loses focus, is paused or resumed, and when it quits.")]
		public bool BreadcrumbsForLifecycle = true;

		[Tooltip("Add a breadcrumb when the operating system reports low memory.")]
		public bool BreadcrumbsForLowMemory = true;

		[Tooltip("Add a breadcrumb when the resolution, full screen mode or orientation changes.")]
		public bool BreadcrumbsForScreenChanges = true;

		[Tooltip("Add a breadcrumb when a frame takes longer than Slow Frame Threshold Ms, at most one every 5 seconds.")]
		public bool BreadcrumbsForSlowFrames = true;

		[Tooltip("How long a frame must take, in milliseconds, to count as slow. Defaults to 500. Minimum 50.")]
		public int SlowFrameThresholdMs = 500;

		[Tooltip("Add a breadcrumb when internet reachability changes.")]
		public bool BreadcrumbsForReachability = true;

		[Tooltip("Add a breadcrumb for each C# exception report BugSplat sends, so later reports show it. It has the exception's type, and its message too if your code sent it with Post.")]
		public bool BreadcrumbsForReports = true;

		[Tooltip("Add messages from Unity's log, from any thread, as breadcrumbs in category log, keeping their level. A message repeated back to back is kept once with a count. Log messages can contain personal data; turn this off to leave them out and keep the other breadcrumbs. Only applies when Capture Breadcrumbs is on.")]
		public bool CaptureLogMessages = true;

		[Tooltip("The least important log messages kept. Defaults to Warning, so Debug.LogWarning, Debug.LogError, Debug.LogException and failed asserts are kept and Debug.Log is not.")]
		public BugSplatBreadcrumbLevel MinimumLogLevel = BugSplatBreadcrumbLevel.Warning;

		[Header("Symbol Upload")]
		[Tooltip("Minutes the post-build symbol upload may run before it is stopped and reported as failed. Defaults to 30, room for gigabytes of .pdb files on a slow uplink while still ending a stalled upload - a network outage, or security software holding the uploader - well inside a typical CI job limit. 0 waits indefinitely. Applies to every platform the editor uploads symbols for.")]
		public int SymbolUploadTimeoutMinutes = 30;

		[Tooltip("Fail the build when a post-build symbol upload fails or times out. Off by default: the player is already built and works, so a failed upload is logged as an error and the build succeeds. Turn it on in CI to stop a build whose crash reports would not symbolicate. Missing symbol upload credentials are not a failure - the upload is skipped with a warning.")]
		public bool FailBuildOnSymbolUploadError;

		[Header("Windows")]
		[Tooltip("Use native crash reporting library (bugsplat-windows) for Windows builds. Captures native crashes in addition to .NET exceptions. Works with both Mono and IL2CPP. On by default. If set to false, will only use .NET handler.")]
		public bool UseNativeCrashReportingForWindows = true;

		[Tooltip("Upload .pdb, .dll and .exe symbols to BugSplat for Windows builds. On by default, unlike the other platforms - Windows has always uploaded automatically, so defaulting this off would silently stop existing projects symbolicating. Also requires Copy PDB Files in Build Settings - only a Windows editor can check that setting, so from other editors the upload runs regardless and a warning is logged.")]
		public bool UploadDebugSymbolsForWindows = true;

		[Tooltip("Where to find IL2CPP's LineNumberMappings.json for Windows builds, if BugSplat does not find it on its own. A file, or a folder holding one; relative paths are relative to the project folder. Leave empty (default) to search the player's IL2CPP backup folder and Library/Bee.")]
		public string WindowsLineNumberMappingsPath;

		[Tooltip("Show the BugSplat crash dialog when a native crash occurs on Windows (default). When disabled, crash reports are sent silently.")]
		public bool WindowsShowCrashDialog = true;

		[Tooltip("Native hang detection timeout in milliseconds for Windows. 0 (default) disables hang detection. When a hang is detected, BugSplat uploads a hang report and terminates the process, so choose a timeout longer than your longest expected frame (e.g. loading screens).")]
		public int WindowsHangDetectionTimeoutMs = 0;

		[Header("Xbox")]
		[Tooltip("Use native crash reporting for Xbox (GDK) builds. On by default. Requires the BugSplat Xbox add-on, available to verified Xbox developers from the Gaming Consoles tab of your database's Integrations page in BugSplat; without it the player logs a warning and reports managed exceptions only.")]
		public bool UseNativeCrashReportingForXbox = true;

		[Tooltip("Upload .pdb, .exe and .dll symbols to BugSplat for Xbox builds. On by default, as on Windows: Xbox crashes don't symbolicate without them, and Unity's public symbol server doesn't have the Xbox player's symbols. Done by the BugSplat Xbox add-on's build step, with the same symbol upload credentials as the other platforms.")]
		public bool UploadDebugSymbolsForXbox = true;

		[Header("macOS")]
		[Tooltip("Use native crash reporting framework for macOS builds. Works with both Mono and IL2CPP. On by default.")]
		public bool UseNativeCrashReportingForMac = true;

		[Tooltip("Upload debug symbols (dSYMs) to BugSplat for macOS builds.")]
		public bool UploadDebugSymbolsForMac;

		[Tooltip("Submit macOS crash reports without asking the user. Off by default - the convention on desktop, and bugsplat-apple's own macOS default - so a native crash shows the BugSplat dialog on the next launch and the user can describe what happened. Maps to bugsplat-apple's autoSubmitCrashReport.")]
		public bool MacAutoSubmitCrashReport;

		[Tooltip("Submit macOS fatal hang reports without asking the user. On by default, because the app was frozen and then terminated so the user was never in a position to consent. Turn this off to ask instead, which also requires Mac Auto Submit Crash Report to be off. Maps to bugsplat-apple's autoSubmitFatalHangReport.")]
		public bool MacAutoSubmitFatalHangReport = true;

		[Tooltip("Seconds the macOS main thread must be blocked before BugSplat declares a hang. Defaults to 5, the top of bugsplat-apple's recommended 1-5 range, because Unity routinely blocks the main thread for seconds at a time on scene loads and shader warmup and a false positive costs a bogus hang report. Positive values below 0.1 are clamped to 0.1 by the tracker. Zero or less is not a usable threshold, so it falls back to bugsplat-apple's own default and logs a warning.")]
		public float MacHangDetectionThresholdSeconds = 5f;

		[Header("iOS")]
		[Tooltip("Use crash reporting framework for iOS builds. On by default. If set to false, will only use .NET handler.")]
		public bool UseNativeCrashReportingForIos = true;

		[Tooltip("Add a build script phase to the Xcode project to upload the Debug symbols to BugSplat.")]
		public bool UploadDebugSymbolsForIos;

		[Tooltip("Submit iOS crash reports without asking the user. On by default - the convention on mobile, and bugsplat-apple's own iOS default. Turn this off to show the BugSplat dialog on the next launch instead. Maps to bugsplat-apple's autoSubmitCrashReport.")]
		public bool IosAutoSubmitCrashReport = true;

		[Tooltip("Submit iOS fatal hang reports without asking the user. On by default, because the app was frozen and then terminated so the user was never in a position to consent. Turn this off to ask instead, which also requires Ios Auto Submit Crash Report to be off. Maps to bugsplat-apple's autoSubmitFatalHangReport.")]
		public bool IosAutoSubmitFatalHangReport = true;

		[Tooltip("Seconds the iOS main thread must be blocked before BugSplat declares a hang. Defaults to 5, the top of bugsplat-apple's recommended 1-5 range, because Unity routinely blocks the main thread for seconds at a time on scene loads and shader warmup and a false positive costs a bogus hang report. Positive values below 0.1 are clamped to 0.1 by the tracker. Zero or less is not a usable threshold, so it falls back to bugsplat-apple's own default and logs a warning.")]
		public float IosHangDetectionThresholdSeconds = 5f;

		[Header("Android")]
		[Tooltip("Use crash reporting library for Android builds. On by default. If set to false, will only use .NET handler.")]
		public bool UseNativeCrashReportingForAndroid = true;

		[Tooltip("Add a build script phase to upload the Debug symbols to BugSplat.")]
		public bool UploadDebugSymbolsForAndroid;

		[Header("WebGL")]
		[Tooltip("Report WebAssembly traps and aborts (memory access out of bounds, unreachable, out of memory, stack overflow) on WebGL. These end the player before any C# runs, so they are reported from JavaScript, with the last 100 console lines attached. On by default. Off also leaves BugSplat's .jspre out of the build.")]
		public bool CaptureWebAssemblyCrashes = true;

		[Tooltip("Upload symbols for WebGL builds: the function name map, the WebAssembly source map and IL2CPP's C# line mappings. Turning this on also sets Debug Symbols to External and adds -gsource-map, IL2CPP -g and source mapping, and UnityLinker --link-symbols for the duration of each WebGL build, then restores your settings. Function names and line numbers in WebGL crash reports need it. Slows WebGL builds; see Documentation~/webgl.md.")]
		public bool UploadDebugSymbolsForWebGL;

		/// <summary>
		/// The key under which the editor stores the project's options asset in EditorBuildSettings.
		/// The build step carries that asset into the player as a preloaded asset.
		/// </summary>
		internal const string ConfigObjectKey = "com.bugsplat.unity.options";

		/// <summary>
		/// Scripting define that turns BugSplat off for a build target: it does not initialize itself
		/// and builds are not validated. The per-build-configuration form of <see cref="Enabled"/>.
		/// </summary>
		internal const string DisabledDefine = "BUGSPLAT_DISABLED";

		/// <summary>
		/// The fix every "not configured" message ends with. It names the menu and the file, because the
		/// reader may be a person at the editor or a script reading a log - and both fixes work.
		/// </summary>
		internal const string ConfigureHint =
			"Open Edit > Project Settings > BugSplat, or add a BugSplatOptions asset anywhere under Assets/ - a " +
			"single asset is selected automatically. Scripted setup: " +
			"https://github.com/BugSplat-Git/bugsplat-unity/blob/main/Documentation~/automation.md";

#if !UNITY_EDITOR
		private static BugSplatOptions preloaded;

		// In a player the configured asset arrives as a preloaded asset, loaded before
		// RuntimeInitializeOnLoadMethod(BeforeSceneLoad) runs, and OnEnable is where a preloaded
		// ScriptableObject can announce itself. First wins: preloaded assets load ahead of any scene,
		// so an asset referenced by an obsolete BugSplatManager in a scene never displaces it.
		//
		// Player-only. In the editor the selection comes from EditorBuildSettings, and OnEnable runs
		// for any asset the editor happens to load - merely inspecting one would set this.
		private void OnEnable()
		{
			if (preloaded == null)
			{
				preloaded = this;
			}
		}
#endif

		/// <summary>
		/// The options asset the project initializes from, or null when none is selected. In the editor
		/// this is the Project Settings selection; in a player it is the preloaded asset the build step
		/// added from that selection.
		/// </summary>
		internal static BugSplatOptions ResolveConfigured()
		{
#if UNITY_EDITOR
			return UnityEditor.EditorBuildSettings.TryGetConfigObject(ConfigObjectKey, out BugSplatOptions options)
				? options
				: null;
#else
			return preloaded;
#endif
		}
	}
}
