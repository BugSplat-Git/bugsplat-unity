[&larr; BugSplat for Unity](../README.md)

# ⌨️ Usage

BugSplat initializes itself from the options asset selected in **Edit > Project Settings > BugSplat** and configures an `Application.logMessageReceived` handler that posts reports when it encounters a log message of type `Exception`. You can also extend your BugSplat integration and [customize report metadata](#adding-metadata), [report exceptions in try/catch blocks](#trycatch-reporting), [prevent repeated reports](#preventing-repeated-reports), and [upload windows minidumps](windows.md) from native crashes.

## Adding Metadata

Your instance of `BugSplat` is `BugSplat.Instance`. It is set before the first scene loads, so it is safe to read in any `Awake`:

```cs
var bugsplat = BugSplat.Instance;
```

You can extend `BugSplat` by setting the following properties:

```cs
bugsplat.Attachments.Add(new FileInfo("/path/to/attachment.txt"));
bugsplat.Description = "description!";
bugsplat.Email = "fred@bugsplat.com";
bugsplat.Key = "key!";
bugsplat.Notes = "notes!";
bugsplat.User = "Fred";
bugsplat.CaptureEditorLog = true;
bugsplat.CapturePlayerLog = false;
bugsplat.CaptureScreenshots = true;
```

You can use the `Notes` field to capture arbitrary data such as system information:

```cs
void Start()
{
    bugsplat = BugSplat.Instance;
    bugsplat.Notes = GetSystemInfo();
}

private string GetSystemInfo()
{
    var info = new Dictionary<string, string>();
    info.Add("OS", SystemInfo.operatingSystem);
    info.Add("CPU", SystemInfo.processorType);
    info.Add("MEMORY", $"{SystemInfo.systemMemorySize} MB");
    info.Add("GPU", SystemInfo.graphicsDeviceName);
    info.Add("GPU MEMORY", $"{SystemInfo.graphicsMemorySize} MB");

    var sections = info.Select(section => $"{section.Key}: {section.Value}");
    return string.Join(Environment.NewLine, sections);
}
```

## Try/Catch Reporting

Exceptions can be sent to BugSplat in a try/catch block by calling `Post`.

```cs
try
{
    throw new Exception("BugSplat rocks!");
}
catch (Exception ex)
{
    StartCoroutine(bugsplat.Post(ex));
}
```

The default values specified on the instance of `BugSplat` can be overridden in the call to `Post`. Additionally, you can provide a `callback` to `Post` that will be invoked with the result once the upload is complete. `ExceptionReporterPostResult` is in the `BugSplatUnity.Runtime.Reporter` namespace.

```cs
var options = new ReportPostOptions()
{
    Description = "a new description",
    Email = "barney@bugsplat.com",
    Key = "a new key!",
    Notes = "some new notes!",
    User = "Barney"
};

options.AdditionalAttachments.Add(new FileInfo("/path/to/additional.txt"));

static void callback(ExceptionReporterPostResult result)
{
    Debug.Log($"Exception post callback! Uploaded: {result.Uploaded}");
}

StartCoroutine(bugsplat.Post(ex, options, callback));
```

## Preventing Repeated Reports

By default, BugSplat posts each distinct C# exception at most once every 10 seconds. Two exceptions count as the same when they have the same type and call stack. The message is ignored, so an id or counter in it doesn't make every report look new. Repeats inside those 10 seconds are skipped and counted. The next report of that exception that does post carries the count in a `SuppressedDuplicateReports` attribute.

Different exceptions don't hold each other back, but BugSplat posts at most 20 reports in any 60 seconds, so a burst of distinct exceptions can't flood your database. Reports over that cap are counted the same way. Every BugSplat client in the process shares these limits, and they reset when Play mode starts.

To change this, assign `ShouldPostException` on your BugSplat instance a new `Func<Exception, bool>`. Your guard replaces the default entirely, so there is no per-exception deduplication and no `SuppressedDuplicateReports` attribute unless you add them. It must handle a null `Exception`: exceptions BugSplat captures from Unity's log, which include unhandled exceptions and `Debug.LogException`, arrive as null because Unity passes only their text.

The following example demonstrates how you could implement your own time-based report throttling mechanism:

```cs
var lastPost = new DateTime(0);

bugsplat.ShouldPostException = (ex) =>
{
    var now = DateTime.Now;

    if (now - lastPost < TimeSpan.FromSeconds(3))
    {
        Debug.LogWarning("ShouldPostException returns false. Skipping BugSplat report...");
        return false;
    }

    Debug.Log("ShouldPostException returns true. Posting BugSplat report...");
    lastPost = now;

    return true;
};
```

## Background Thread Exceptions

Unity raises `Application.logMessageReceived` only for logs written on the main thread. An unhandled exception on a background thread is written to the player log but never reaches that callback, so BugSplat captures these through `Application.logMessageReceivedThreaded` instead, buffers them, and posts them from the main thread on the next frame.

This is on by default. Uncheck **Capture Exceptions On Background Threads** on your `BugSplatOptions` asset to restore the previous behavior of reporting only main-thread exceptions.

Because the threaded callback also fires for main-thread logs that `logMessageReceived` already delivered, BugSplat ignores anything raised on the main thread there — main-thread exceptions are reported exactly once either way.

At most 64 background exceptions are buffered at a time. A thread failing in a tight loop can produce them faster than they can be uploaded, so the excess is dropped and a single warning is logged rather than queueing unbounded work.

## Unobserved Task Exceptions

A `Task` that faults with nobody awaiting it never writes to the Unity log at all, so neither log callback sees it. BugSplat subscribes to `TaskScheduler.UnobservedTaskException` and posts these through the same main-thread queue as background thread exceptions. Each exception inside the `AggregateException` is reported separately, so unrelated failures land in separate buckets rather than one.

This is on by default. Uncheck **Capture Unobserved Task Exceptions** on your `BugSplatOptions` asset to disable it.

Two things are worth knowing about the timing. The runtime raises this event only when a garbage collection notices the faulted `Task`, so reports arrive well after the failure and a `Task` that is never collected is never reported. And BugSplat deliberately does **not** call `SetObserved()` on these — marking the exception observed would suppress whatever your project does with it next, and reporting a failure must not change whether that failure happens.

## Breadcrumbs

> **Experimental:** the breadcrumbs API and file format may change in a later release. Breadcrumbs are off by default.

Breadcrumbs are one timeline of what happened before the crash: events BugSplat records on its own, Unity's log warnings and errors (added with category `log`), and breadcrumbs your code adds. BugSplat keeps the most recent ones in memory and sends them with each report as one file, `breadcrumbs.bsb`. Nothing is uploaded unless a report is sent.

> **Privacy:** breadcrumbs can contain personal data. Unity log warnings and errors, from your code and from the packages you use, go with every report unless you turn off **Capture Log Messages**. `BugSplatBreadcrumbs.BeforeAdd`, shown below, can remove private text.

Check **Capture Breadcrumbs** on your `BugSplatOptions` asset to turn breadcrumbs on, or call `BugSplat.Initialize(o => o.CaptureBreadcrumbs = true)` if you [initialize BugSplat yourself](api.md#initialization). While they are off, nothing is captured or attached. A `BugSplat` constructed in code doesn't turn breadcrumbs on.

The native crash reporter starts once in a process, with the first client that uses it, and keeps one set of breadcrumbs for every client. If your game creates more than one client:

- Every report the native crash reporter sends carries the breadcrumbs, whichever client posted it. A `BugSplat` constructed in code sends them too when the client from `BugSplat.Initialize` has breadcrumbs on.
- The first client decides whether breadcrumbs are kept until the game exits. If it had them off, a later client that turns them on captures nothing, and BugSplat logs a warning. Create the client from `BugSplat.Initialize` before any other.
- If the first client had breadcrumbs on and `BugSplat.Initialize` then runs with them off, no new breadcrumbs are added. The ones already kept still go with reports.
- The client from `BugSplat.Initialize` decides which breadcrumbs are added. The options below are its options.

With **Capture Breadcrumbs** on, BugSplat adds these breadcrumbs for you. Each has a checkbox on your `BugSplatOptions` asset:

| Option | Breadcrumbs |
| --- | --- |
| **Breadcrumbs For Scene Changes** | Scene loaded, scene unloaded, active scene changed |
| **Breadcrumbs For Lifecycle** | Focus gained and lost, paused and resumed, quitting |
| **Breadcrumbs For Low Memory** | Low memory warnings |
| **Breadcrumbs For Screen Changes** | Resolution, full screen mode and orientation changes |
| **Breadcrumbs For Slow Frames** | A frame longer than **Slow Frame Threshold Ms** (500 by default), at most one every 5 seconds |
| **Breadcrumbs For Reachability** | Network reachability changes |
| **Breadcrumbs For Reports** | Each C# exception report BugSplat sends: the exception's type, and its message too if your code sent it with `Post` |

BugSplat also adds messages from Unity's log, from your code and from the packages you use, as breadcrumbs in category `log` with the message's level. **Capture Log Messages** turns them on and off, and **Minimum Log Level** sets the lowest level kept, `Warning` by default. With **Capture Log Messages** off, the other breadcrumbs are still kept.

For steps your log doesn't contain, add your own breadcrumbs from any thread:

```cs
BugSplatBreadcrumbs.Add("Opened inventory");
BugSplatBreadcrumbs.Add("Purchase started", "store", BugSplatBreadcrumbLevel.Info,
    new Dictionary<string, string> { { "sku", "gems_100" } });
```

Each entry has a message, a category, a level (`Debug`, `Info`, `Warning`, `Error` or `Fatal`) and optional string data. `BugSplatBreadcrumbs.Add` does nothing while breadcrumbs are off, which includes the time before BugSplat initializes, so the calls can stay in your code. When the same entry is added several times in a row, it is stored once with a count and the time of the last one, so a message logged every frame does not push the others out.

To change or drop a breadcrumb before it is stored, for example to remove private text, set `BugSplatBreadcrumbs.BeforeAdd`. Messages from Unity's log have `Category` `"log"`. Return `false` to drop the breadcrumb; a filter that throws drops it too. It runs on the thread that added the breadcrumb or logged the message, which for log messages can be any thread:

```cs
BugSplatBreadcrumbs.BeforeAdd = entry =>
{
    if (entry.Category == "log" && entry.Message.Contains("password")) return false;
    if (entry.Category == "store") entry.Data = null;
    return true;
};
```

BugSplat keeps the latest 256 breadcrumbs, in memory the native crash reporter allocates once. A message longer than 480 bytes of UTF-8 is cut, and data that doesn't fit in the breadcrumb's entry is left out. Adding a breadcrumb takes about a microsecond and allocates no memory unless `BeforeAdd` is set.

### Reports

Breadcrumbs are kept by the [native crash reporter](native.md), which puts them in every report it sends: native crashes, hangs and captures, C# exceptions and `PostFeedback`. Breadcrumbs and replay share one clock and one session id, so a report's breadcrumbs line up with its frames.

Breadcrumbs need native crash reporting, so they are off in the editor, on WebGL, and when **Use Native Crash Reporting** is off. They are also off, with one line in the log, when the native library in the player is older than breadcrumbs. `Post(FileInfo minidump)` sends no breadcrumbs.

### For add-on packages

The native crash reporter attaches breadcrumbs to every report itself. A package that builds its own crash reports can attach the same file:

- `bugsplat.BreadcrumbsBuffer` and `bugsplat.BreadcrumbsBufferSize`: the breadcrumbs as one blob in native memory that never moves and is never freed while the process runs. A crash handler can copy it raw at any time; an entry torn by a write in progress fails its checksum and is skipped.
- `bugsplat.GetBreadcrumbsSnapshot()`: a copy of the blob, ready to attach as `breadcrumbs.bsb`, or null when no breadcrumb has been added.

`bugsplat.BreadcrumbsFilePath` and `BugSplat.BreadcrumbsDirectoryOverride` are kept so code written for 5.x still compiles. The native crash reporter keeps no file, so the path is `null` and the override has no effect.

## Replay

> **Experimental:** replay's API and file format may change in a later release. Replay is off by default.

Replay shows what was on screen in the seconds before a crash. While the game runs, BugSplat keeps the last 20 seconds as low frame rate screenshots in memory: one frame a second, scaled so the long edge is at most 640 pixels, saved as JPEG at quality 60. When a report is sent, the frames go with it as one file, `replay.bsr`. Nothing is uploaded unless a report is sent, and this is not a recording of the whole session.

> **Privacy:** replay takes screenshots of everything on the screen, including personal data a player types or your game shows. Pause it on every screen that can show any, as shown below.

Check **Capture Replay** on your `BugSplatOptions` asset to turn replay on, and change **Replay Interval Ms**, **Replay Frame Count** (up to 120), **Replay Slot Capacity KB** and **Replay Max Size** if the defaults don't suit your game. The frames take frame count times slot capacity of memory, about 1.9 MB with the defaults, allocated once at startup.

Pause capture while a screen shows chat, account or payment details. Nothing is captured while paused, and the frames already captured are kept:

```cs
void OnEnable() => BugSplat.Instance?.PauseReplay();
void OnDisable() => BugSplat.Instance?.ResumeReplay();
```

Frames are captured at the end of a frame, scaled on the GPU, and read back with `AsyncGPUReadback`; JPEG encoding runs on a background thread. A frame larger than its slot is encoded again at lower quality, and skipped if it still doesn't fit. Replay starts with clients created by `BugSplat.Initialize` or **Initialize Automatically**, not with a `BugSplat` constructed in code.

### Reports

The [native crash reporter](native.md) keeps the frames in memory and puts them in every report it sends: native crashes, hangs and captures, C# exceptions and `PostFeedback`. Nothing is written to disk until a report is.

Replay turns itself off, with one line in the log, where it can't run: in the editor, on WebGL, when **Use Native Crash Reporting** is off, in batch mode, on devices without asynchronous GPU readback, and when the native library in the player is older than replay.

### For add-on packages

The native crash reporter attaches the frames to every report itself. A package that builds its own crash reports can attach the same file:

- `bugsplat.ReplayBuffer` and `bugsplat.ReplayBufferSize`: the frames as one `replay.bsr` blob in native memory that is never freed while the process runs. A crash handler can copy it raw at any time, even mid-write; a frame torn by a write in progress fails its checksum and is skipped. Read both when you copy rather than keeping them: the memory stays valid, but it is no longer written once replay starts again.
- `bugsplat.GetReplaySnapshot()`: a copy of the blob, ready to attach as `replay.bsr`.

`bugsplat.ReplayFilePath` and `BugSplat.ReplayDirectoryOverride` are kept so code written for 5.x still compiles. The native crash reporter keeps no file, so the path is `null` and the override has no effect.

## Native Crashes, Hangs and Captures

In a player, BugSplat captures native crashes out of process on every platform through [bugsplat-native](native.md); nothing beyond `UseNativeCrashReporting` (on by default) is needed. Hang detection is opt-in (`HangDetectionTimeoutMs`), and `bugsplat.CaptureReport()` reports the live process without crashing:

```cs
if (somethingLooksWrong)
{
    bugsplat.Attributes["state"] = DescribeState();
    bugsplat.CaptureReport();   // the game keeps running
}
```

> [!IMPORTANT]
> `Utils.ForceCrash` goes through Unity's internal crash pipeline and may **not** reach the native crash reporter. Use a real native fault (the sample's null pointer write, for instance) to test crash reporting.

## Support Response

BugSplat has the ability to display a support response to users who encounter a crash. You can show your users a generalized support response for all crashes, or a custom support response that corresponds to the type of crash that occurred. Defining a support response allows you to alert users that bug has been fixed in a new version, or that they need to update their graphics drivers.

Next, pass a callback to `bugsplat.Post`. In the callback handler add code to open the support response in the user's browser:

```cs
private string infoUrl = "";

public void CatchExceptionThenPostNewBugSplat()
{
    try
    {
        MethodThatThrows();
    }
    catch (Exception ex)
    {
        var options = new ReportPostOptions()
        {
            Description = "a new description"
        };

        StartCoroutine(bugsplat.Post(ex, options, ExceptionCallback));
    }
}

void ExceptionCallback(ExceptionReporterPostResult result)
{
    UnityEngine.Debug.Log($"Exception post callback result: {result.Message}");

    if (result.Response == null) {
        return;
    }

    UnityEngine.Debug.Log($"BugSplat Status: {result.Response.status}");
    UnityEngine.Debug.Log($"BugSplat Crash ID: {result.Response.crashId}");
    UnityEngine.Debug.Log($"BugSplat Support URL: {result.Response.infoUrl}");

    infoUrl = result.Response.infoUrl;
}

private void OpenUrl(string url)
{
    var escaped = url.Replace("?", "\\?").Replace("&", "\\&").Replace(" ", "%20").Replace("!", "\\!");

#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
    Process.Start(url);
#elif UNITY_STANDALONE_OSX || UNITY_EDITOR_OSX
    Process.Start("open", escaped);
#elif UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
    Process.Start("xdg-open", escaped);
#else
    UnityEngine.Debug.Log($"OpenUrl unsupported platform: {Application.platform}");
#endif
}
```

When an exception occurs, a page similar to the following will open in the user's browser on Windows, macOS, and Linux.

<img width="1086" alt="image" src="https://github.com/user-attachments/assets/3a3d6f82-e3bf-42bc-ae7f-582ba35cd499">

More information on support responses can be found [here](https://docs.bugsplat.com/guides/production/setting-up-custom-support-responses).
