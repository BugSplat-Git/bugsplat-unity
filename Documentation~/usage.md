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

## Session Replay

Session replay shows what was on screen in the seconds before a crash. While the game runs, BugSplat keeps the last 20 seconds as low frame rate screenshots on disk: one frame a second, scaled so the long edge is at most 640 pixels, saved as JPEG at quality 60. When a report is sent, the frames go with it. Nothing is uploaded unless a report is sent, and this is not a recording of the whole session.

It is off by default. Check **Capture Session Replay** on your `BugSplatOptions` asset to turn it on, and change **Session Replay Interval Ms**, **Session Replay Frame Count** (up to 100) and **Session Replay Max Size** if the defaults don't suit your game.

Pause capture while a screen shows chat, account or payment details. Nothing is captured while paused, and the frames already captured are kept:

```cs
void OnEnable() => BugSplat.Instance?.PauseSessionReplay();
void OnDisable() => BugSplat.Instance?.ResumeSessionReplay();
```

Frames are captured at the end of a frame, scaled on the GPU, and read back with `AsyncGPUReadback`; JPEG encoding and file writes run on a background thread. It runs on any player target that supports asynchronous GPU readback and has a writable directory. It turns itself off, with one line in the log, where that isn't true: on WebGL, in batch mode, and on devices without asynchronous GPU readback. It also runs in play mode in the editor. Session replay starts with clients created by `BugSplat.Initialize` or **Initialize Automatically**, not with a `BugSplat` constructed in code.

### Files

The frames are a ring of fixed file names, `bugsplat-replay-00.jpg` to `bugsplat-replay-19.jpg` (one per frame kept), next to a manifest, `bugsplat-replay.json`, which lists the frames that hold a valid image, oldest first, with the UTC time each was captured. They are kept in `bugsplat-replay` under `Application.persistentDataPath`. Every file is attached to a report under its own name.

| Report | Frames attached |
| --- | --- |
| C# exceptions and `Post(exception)` | Yes, a copy of the frames captured so far this run |
| Windows native crashes and hangs | Yes, read when the crash happens. The native reporter takes at most 24 attachments, so fewer frames are kept if `Player.log` and your own files leave no room for all of them; see `SessionReplayFrameCount` in [API](api.md#bugsplat-options) |
| macOS and iOS native crashes and fatal hangs | Yes, the crashed run's frames, read when the report is prepared at the next launch |
| Android native crashes, Android 8 to 11 | Yes, read when the crash happens |
| Android native crashes, Android 12 and later | Yes, the crashed run's frames, read at the next launch. Capture waits 5 seconds after launch so those frames are read before they are replaced |
| Android ANRs, `PostFeedback`, `Post(FileInfo minidump)` | No |

At startup, once the native crash reporter has picked up the previous run's frames, BugSplat deletes them, so a report from this run never carries frames from an earlier one.

### For add-on packages

A package that reports crashes another way can attach the same files:

- `BugSplat.SessionReplayDirectoryOverride`: set before BugSplat initializes to keep the frames in a different writable directory.
- `bugsplat.SessionReplayDirectory`: the directory in use, or null when session replay is off.
- `bugsplat.GetSessionReplayFixedPaths()`: the manifest and every frame slot, for a crash handler that names its attachments ahead of time.
- `bugsplat.GetSessionReplayFiles()`: the manifest and the frames that hold an image now, oldest first.
- `bugsplat.CopySessionReplayFiles(directory)`: a consistent copy of those files, for an upload that reads them later.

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
