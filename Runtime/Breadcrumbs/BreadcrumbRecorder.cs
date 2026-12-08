using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Threading.Tasks;
using BugSplatUnity.Runtime.Replay;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace BugSplatUnity.Runtime.Breadcrumbs
{
    [AddComponentMenu("")]
    internal sealed class BreadcrumbRecorder : MonoBehaviour
    {
        internal const float SlowFrameIntervalSeconds = 5f;
        internal const float ReachabilityPollSeconds = 1f;

        private BreadcrumbSettings settings;
        private double lastFrameTime = -1;
        private double lastSlowFrame = double.NegativeInfinity;
        private float nextReachabilityPoll;
        private int width;
        private int height;
        private FullScreenMode fullScreenMode;
        private ScreenOrientation orientation;
        private NetworkReachability reachability;
        private bool subscribed;

        internal static BreadcrumbRecorder Attach(GameObject host, BreadcrumbSettings settings, IReplaySink pendingSink, float graceSeconds)
        {
            var recorder = host.AddComponent<BreadcrumbRecorder>();
            recorder.settings = settings;
            recorder.Subscribe();
            if (pendingSink != null)
            {
                recorder.StartCoroutine(recorder.AttachPendingSink(pendingSink, graceSeconds));
            }

            return recorder;
        }

        private void Subscribe()
        {
            subscribed = true;
            if (settings.LogMessages)
            {
                Application.logMessageReceivedThreaded += OnLogMessage;
            }

            if (settings.SceneChanges)
            {
                SceneManager.sceneLoaded += OnSceneLoaded;
                SceneManager.sceneUnloaded += OnSceneUnloaded;
                SceneManager.activeSceneChanged += OnActiveSceneChanged;
            }

            if (settings.LowMemory)
            {
                Application.lowMemory += OnLowMemory;
            }

            if (settings.Lifecycle)
            {
                Application.quitting += OnQuitting;
            }

            width = Screen.width;
            height = Screen.height;
            fullScreenMode = Screen.fullScreenMode;
            orientation = Screen.orientation;
            reachability = Application.internetReachability;
        }

        internal void Detach()
        {
            if (!subscribed)
            {
                return;
            }

            subscribed = false;
            Application.logMessageReceivedThreaded -= OnLogMessage;
            SceneManager.sceneLoaded -= OnSceneLoaded;
            SceneManager.sceneUnloaded -= OnSceneUnloaded;
            SceneManager.activeSceneChanged -= OnActiveSceneChanged;
            Application.lowMemory -= OnLowMemory;
            Application.quitting -= OnQuitting;
        }

        private void OnDestroy()
        {
            Detach();
        }

        private IEnumerator AttachPendingSink(IReplaySink sink, float graceSeconds)
        {
            if (graceSeconds > 0)
            {
                yield return new WaitForSecondsRealtime(graceSeconds);
            }

            Exception error = null;
            var attach = Task.Run(() =>
            {
                try
                {
                    BreadcrumbStore.AttachSink(sink);
                }
                catch (Exception ex)
                {
                    error = ex;
                }
            });

            while (!attach.IsCompleted)
            {
                yield return null;
            }

            if (error != null)
            {
                Debug.LogWarning($"BugSplat warning: native crash reports will not include breadcrumbs: {error.Message}");
            }
        }

        private static void OnLogMessage(string message, string stackTrace, LogType type)
        {
            BreadcrumbStore.AddLogLine(message, type);
        }

        private static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            BugSplatBreadcrumbs.Add("Scene loaded", "navigation", BugSplatBreadcrumbLevel.Info,
                new Dictionary<string, string> { { "scene", scene.name }, { "mode", mode == LoadSceneMode.Additive ? "additive" : "single" } });
        }

        private static void OnSceneUnloaded(Scene scene)
        {
            BugSplatBreadcrumbs.Add("Scene unloaded", "navigation", BugSplatBreadcrumbLevel.Info,
                new Dictionary<string, string> { { "scene", scene.name } });
        }

        private static void OnActiveSceneChanged(Scene previous, Scene next)
        {
            var data = new Dictionary<string, string> { { "scene", next.name } };
            if (!string.IsNullOrEmpty(previous.name))
            {
                data["previous"] = previous.name;
            }

            BugSplatBreadcrumbs.Add("Active scene changed", "navigation", BugSplatBreadcrumbLevel.Info, data);
        }

        private static void OnLowMemory()
        {
            BugSplatBreadcrumbs.Add("Low memory", "memory", BugSplatBreadcrumbLevel.Warning);
        }

        private static void OnQuitting()
        {
            BugSplatBreadcrumbs.Add("Quitting", "lifecycle");
        }

        private void OnApplicationFocus(bool hasFocus)
        {
            lastFrameTime = -1;
            if (settings != null && settings.Lifecycle)
            {
                BugSplatBreadcrumbs.Add(hasFocus ? "Focus gained" : "Focus lost", "lifecycle");
            }
        }

        private void OnApplicationPause(bool paused)
        {
            lastFrameTime = -1;
            if (settings != null && settings.Lifecycle)
            {
                BugSplatBreadcrumbs.Add(paused ? "Paused" : "Resumed", "lifecycle");
            }
        }

        private void Update()
        {
            if (settings == null)
            {
                return;
            }

            if (settings.SlowFrames)
            {
                CheckFrameTime(Time.realtimeSinceStartupAsDouble);
            }

            if (settings.ScreenChanges)
            {
                CheckScreen();
            }

            if (settings.Reachability && Time.realtimeSinceStartup >= nextReachabilityPoll)
            {
                nextReachabilityPoll = Time.realtimeSinceStartup + ReachabilityPollSeconds;
                CheckReachability(Application.internetReachability);
            }
        }

        internal void CheckFrameTime(double now)
        {
            var previous = lastFrameTime;
            lastFrameTime = now;
            if (previous < 0)
            {
                return;
            }

            var milliseconds = (now - previous) * 1000.0;
            if (milliseconds < settings.SlowFrameThresholdMs || now - lastSlowFrame < SlowFrameIntervalSeconds)
            {
                return;
            }

            lastSlowFrame = now;
            BugSplatBreadcrumbs.Add("Slow frame", "performance", BugSplatBreadcrumbLevel.Warning,
                new Dictionary<string, string> { { "ms", Math.Round(milliseconds).ToString(CultureInfo.InvariantCulture) } });
        }

        private void CheckScreen()
        {
            var currentWidth = Screen.width;
            var currentHeight = Screen.height;
            if (currentWidth != width || currentHeight != height)
            {
                width = currentWidth;
                height = currentHeight;
                BugSplatBreadcrumbs.Add("Resolution changed", "window", BugSplatBreadcrumbLevel.Info, new Dictionary<string, string>
                {
                    { "width", currentWidth.ToString(CultureInfo.InvariantCulture) },
                    { "height", currentHeight.ToString(CultureInfo.InvariantCulture) }
                });
            }

            var currentMode = Screen.fullScreenMode;
            if (currentMode != fullScreenMode)
            {
                fullScreenMode = currentMode;
                BugSplatBreadcrumbs.Add("Full screen mode changed", "window", BugSplatBreadcrumbLevel.Info,
                    new Dictionary<string, string> { { "mode", currentMode.ToString() } });
            }

            var currentOrientation = Screen.orientation;
            if (currentOrientation != orientation)
            {
                orientation = currentOrientation;
                BugSplatBreadcrumbs.Add("Orientation changed", "window", BugSplatBreadcrumbLevel.Info,
                    new Dictionary<string, string> { { "orientation", currentOrientation.ToString() } });
            }
        }

        internal void CheckReachability(NetworkReachability current)
        {
            if (current == reachability)
            {
                return;
            }

            reachability = current;
            BugSplatBreadcrumbs.Add("Reachability changed", "network", BugSplatBreadcrumbLevel.Info,
                new Dictionary<string, string> { { "reachability", ReachabilityName(current) } });
        }

        private static string ReachabilityName(NetworkReachability value)
        {
            switch (value)
            {
                case NetworkReachability.ReachableViaCarrierDataNetwork:
                    return "carrier";
                case NetworkReachability.ReachableViaLocalAreaNetwork:
                    return "local area network";
                default:
                    return "not reachable";
            }
        }
    }
}
