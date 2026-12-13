using BugSplatUnity.Runtime.Client;

namespace BugSplatUnity.Runtime.Breadcrumbs
{
    internal sealed class BreadcrumbSettings
    {
        internal const int DefaultSlowFrameThresholdMs = 500;
        internal const int MinSlowFrameThresholdMs = 50;

        public bool Enabled { get; set; } = true;
        public bool SceneChanges { get; set; } = true;
        public bool Lifecycle { get; set; } = true;
        public bool LowMemory { get; set; } = true;
        public bool ScreenChanges { get; set; } = true;
        public bool SlowFrames { get; set; } = true;
        public int SlowFrameThresholdMs { get; set; } = DefaultSlowFrameThresholdMs;
        public bool Reachability { get; set; } = true;
        public bool Reports { get; set; } = true;
        public bool LogMessages { get; set; } = true;
        public BugSplatBreadcrumbLevel MinimumLogLevel { get; set; } = BugSplatBreadcrumbLevel.Warning;

        public static BreadcrumbSettings From(BugSplatOptions options)
        {
            return new BreadcrumbSettings
            {
                Enabled = options.CaptureBreadcrumbs,
                SceneChanges = options.BreadcrumbsForSceneChanges,
                Lifecycle = options.BreadcrumbsForLifecycle,
                LowMemory = options.BreadcrumbsForLowMemory,
                ScreenChanges = options.BreadcrumbsForScreenChanges,
                SlowFrames = options.BreadcrumbsForSlowFrames,
                SlowFrameThresholdMs = options.SlowFrameThresholdMs < MinSlowFrameThresholdMs ? MinSlowFrameThresholdMs : options.SlowFrameThresholdMs,
                Reachability = options.BreadcrumbsForReachability,
                Reports = options.BreadcrumbsForReports,
                LogMessages = options.CaptureLogMessages,
                MinimumLogLevel = options.MinimumLogLevel
            };
        }

        public void Apply()
        {
            BreadcrumbStore.Configure(Enabled, LogMessages, MinimumLogLevel, Reports);
        }
    }
}
