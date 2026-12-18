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

Breadcrumbs are a timeline of the moments before a crash. Each entry is either an event, recorded by BugSplat or by your code, or a log message copied from Unity's log. BugSplat keeps the most recent ones in memory and sends them with each report as one file, `breadcrumbs.bsb`. Nothing is uploaded unless a report is sent.

> **Privacy:** breadcrumbs can contain personal data. Unity log warnings and errors, from your code and from the packages you use, go with every report unless you turn off **Capture Log Messages**. `BugSplatBreadcrumbs.BeforeAdd`, shown below, can remove private text.

Check **Capture Breadcrumbs** on your `BugSplatOptions` asset to turn breadcrumbs on, or call `BugSplat.Initialize(o => o.CaptureBreadcrumbs = true)` if you [initialize BugSplat yourself](api.md#initialization). While they are off, nothing is captured or attached, and their memory isn't allocated. A `BugSplat` constructed in code doesn't capture or attach breadcrumbs. Every client in the process shares the breadcrumbs, and the one from `BugSplat.Initialize` decides whether they are on and what is captured.

With **Capture Breadcrumbs** on, BugSplat records these events for you. Each has a checkbox on your `BugSplatOptions` asset:

| Option | Events |
| --- | --- |
| **Breadcrumbs For Scene Changes** | Scene loaded, scene unloaded, active scene changed |
| **Breadcrumbs For Lifecycle** | Focus gained and lost, paused and resumed, quitting |
| **Breadcrumbs For Low Memory** | Low memory warnings |
| **Breadcrumbs For Screen Changes** | Resolution, full screen mode and orientation changes |
| **Breadcrumbs For Slow Frames** | A frame longer than **Slow Frame Threshold Ms** (500 by default), at most one every 5 seconds |
| **Breadcrumbs For Reachability** | Network reachability changes |
| **Breadcrumbs For Reports** | Each C# exception report BugSplat sends: the exception's type, and its message too if your code sent it with `Post` |

BugSplat also copies messages from Unity's log, from your code and from the packages you use. **Capture Log Messages** turns them on and off, and **Minimum Log Level** sets the lowest level kept, `Warning` by default. Log messages are kept apart from events, so log spam never pushes events out. With **Capture Log Messages** off, events are still kept.

For steps your log doesn't contain, add your own events from any thread:

```cs
BugSplatBreadcrumbs.Add("Opened inventory");
BugSplatBreadcrumbs.Add("Purchase started", "store", BugSplatBreadcrumbLevel.Info,
    new Dictionary<string, string> { { "sku", "gems_100" } });
```

Each entry has a message, a category, a level (`Debug`, `Info`, `Warning`, `Error` or `Fatal`) and optional string data. `BugSplatBreadcrumbs.Add` does nothing while breadcrumbs are off, which includes the time before BugSplat initializes, so the calls can stay in your code. When the same entry is added several times in a row, it is stored once with a count and the time of the last one, so a message logged every frame does not push the others out.

To change or drop an event or log message before it is stored, for example to remove private text, set `BugSplatBreadcrumbs.BeforeAdd`. It sees both, and `IsLogLine` says which one it has. Return `false` to drop the entry; a filter that throws drops it too. It runs on the thread that added the event or logged the message, which for log messages can be any thread:

```cs
BugSplatBreadcrumbs.BeforeAdd = entry =>
{
    if (entry.IsLogLine && entry.Message.Contains("password")) return false;
    if (entry.Category == "store") entry.Data = null;
    return true;
};
```

BugSplat keeps the latest 128 events and the latest 256 log messages. Each one has an entry of 2,048 bytes, so the memory is about 790 KB, allocated once. A message too long for its entry is cut, and data that doesn't fit is left out. Adding an event or capturing a log message takes a few microseconds and allocates no memory unless `BeforeAdd` is set.

### Reports

| Report | Breadcrumbs attached |
| --- | --- |
| C# exceptions, `Post(exception)` and `PostFeedback` | Yes, copied from memory when the report is sent |
| Windows native crashes and hangs | Yes, read when the crash happens. Takes one of the native reporter's 24 attachments |
| Xbox native crashes | Yes, read when the crash happens, with the same 24 attachment limit as Windows |
| macOS and iOS native crashes and fatal hangs | Yes, the crashed run's breadcrumbs, read when the report is prepared at the next launch |
| Android native crashes | Yes. On Android 12 and later, the crashed run's breadcrumbs are read at the next launch |
| WebGL exceptions and WebAssembly crashes | Yes |
| Android ANRs, `Post(FileInfo minidump)` | No |

Native crash reporters read a file, so when one is on, BugSplat keeps `breadcrumbs.bsb` in the same directory as the [replay](#replay) file and up to date the same way it keeps that file. On Android it alternates between `BugSplatBreadcrumbsA` and `BugSplatBreadcrumbsB` folders from run to run, the way replay does. That keeps the crashed run's file at the path it registered, which is where bugsplat-android reads it at the next launch; see [replay](#replay) for why it isn't moved aside instead. The file is mapped into memory, so adding an event does not write to disk. Where the file can't be mapped, a background thread writes it instead, and a native crash report can miss the entries added just before the crash. With breadcrumbs off, BugSplat deletes a `breadcrumbs.bsb` that an earlier run left there, under the same rules as for the [replay](#replay) file. Breadcrumbs and replay share one clock and one session id, so a report's breadcrumbs line up with its frames.

### For add-on packages

- `bugsplat.BreadcrumbsBuffer` and `bugsplat.BreadcrumbsBufferSize`: the breadcrumbs as one blob in native memory that never moves and is never freed while the process runs. A crash handler can copy it raw at any time; an entry torn by a write in progress fails its checksum and is skipped.
- `bugsplat.GetBreadcrumbsSnapshot()`: a copy of the blob, ready to attach as `breadcrumbs.bsb`.
- `bugsplat.BreadcrumbsFilePath`: the file native crash reports attach, or null when there is none.
- `BugSplat.BreadcrumbsDirectoryOverride`: set before BugSplat initializes to keep that file in a different writable directory.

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

Frames are captured at the end of a frame, scaled on the GPU, and read back with `AsyncGPUReadback`; JPEG encoding runs on a background thread. A frame larger than its slot is encoded again at lower quality, and skipped if it still doesn't fit. It runs on any player target that supports asynchronous GPU readback. It turns itself off, with one line in the log, where that isn't true: on WebGL, in batch mode, and on devices without asynchronous GPU readback. It also runs in play mode in the editor. Replay starts with clients created by `BugSplat.Initialize` or **Initialize Automatically**, not with a `BugSplat` constructed in code.

### Reports

| Report | Frames attached |
| --- | --- |
| C# exceptions and `Post(exception)` | Yes, copied from memory when the report is sent |
| Windows native crashes and hangs | Yes, read when the crash happens. Takes one of the native reporter's 24 attachments; when `Player.log` and your own files use all 24, native reports go without frames and a warning says so |
| Xbox native crashes | Yes, read when the crash happens, with the same 24 attachment limit as Windows |
| macOS and iOS native crashes and fatal hangs | Yes, the crashed run's frames, read when the report is prepared at the next launch |
| Android native crashes, Android 8 to 11 | Yes, read when the crash happens |
| Android native crashes, Android 12 and later | Yes, the crashed run's frames, read at the next launch |
| Android ANRs, `PostFeedback`, `Post(FileInfo minidump)` | No |

Native crash reporters read a file, so when one is on, BugSplat also keeps `replay.bsr` in `Application.persistentDataPath` (on Xbox, `Application.temporaryCachePath`) up to date: each new frame is written into its place in that one file. On Android the file is in a `BugSplatReplayA` or `BugSplatReplayB` folder there, taking turns between runs, because a native crash can be uploaded at the next launch and the crashed run's file must still be there to read. With no native crash reporter, nothing is written to disk. With replay off, BugSplat deletes a `replay.bsr` that an earlier run left there, so a later report can't carry it. It checks the start of the file first, and leaves alone a file with that name that BugSplat didn't write. On macOS and iOS the deletion waits for a run with native crash reporting on, because the file may belong to a crash that hasn't been uploaded yet. On Android the file stays until a run with replay on replaces it, and only a report from the run that wrote it can attach it.

At startup, once the native crash reporter has had the previous run's file, BugSplat replaces it with an empty one, so a report from this run never carries frames from an earlier one. On Windows, Xbox and Android 8 to 11 that happens straight away, because those reporters read the file at crash time. On macOS and iOS it also happens straight away, because the reporter reads a pending report's attachments while BugSplat initializes. On Android 12 and later the previous run's report is prepared on a background thread after launch, so each run writes the folder the previous run didn't, and the crashed run's file is left alone. The file can't simply be moved aside at startup: bugsplat-android saves each run's attachment paths and, at the next launch, reads the crashed run's files from those paths, so the crashed run's file has to stay where that run registered it.

### For add-on packages

A package that reports crashes another way can attach the same frames:

- `bugsplat.ReplayBuffer` and `bugsplat.ReplayBufferSize`: the frames as one `replay.bsr` blob in native memory that never moves and is never freed while the process runs. A crash handler can copy it raw at any time, even mid-write: a slot written during the copy fails its checksum, which covers its sequence number and capture time as well as the image, so that frame is dropped rather than played out of place. `GetReplaySnapshot()` copies between writes and loses no frame.
- `bugsplat.GetReplaySnapshot()`: a copy of the blob, ready to attach as `replay.bsr`.
- `bugsplat.ReplayFilePath`: the file native crash reports attach, or null when there is none.
- `BugSplat.ReplayDirectoryOverride`: set before BugSplat initializes to keep that file in a different writable directory.

## Windows Crashes

BugSplat captures native Windows crashes via [BugSplat for Windows](https://docs.bugsplat.com/integrations/desktop/windows). See the [Windows](windows.md) section for setup details.

> [!IMPORTANT]
> `Utils.ForceCrash` goes through Unity's internal crash pipeline and will **not** be captured by native crash reporters on iOS, macOS, or Android. On those platforms, use a real native crash (such as a null pointer dereference in native code) to test crash reporting. The BugSplat sample app uses real native crashes to test native crash reporting.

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
