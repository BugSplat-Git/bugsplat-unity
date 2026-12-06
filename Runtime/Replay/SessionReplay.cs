using System;
using System.IO;
using UnityEngine;

namespace BugSplatUnity.Runtime.Replay
{
    internal sealed class SessionReplaySettings
    {
        internal const int DefaultIntervalMs = 1000;
        internal const int DefaultFrameCount = 20;
        internal const int DefaultMaxSize = 640;
        internal const int JpegQuality = 60;
        internal const int MinIntervalMs = 100;
        internal const int MinMaxSize = 64;
        internal const int MaxMaxSize = 4096;

        public int IntervalMs { get; }
        public int FrameCount { get; }
        public int MaxSize { get; }

        public SessionReplaySettings(int intervalMs, int frameCount, int maxSize)
        {
            IntervalMs = Math.Max(MinIntervalMs, intervalMs);
            FrameCount = Mathf.Clamp(frameCount, 1, SessionReplayRing.MaxFrameCount);
            MaxSize = Mathf.Clamp(maxSize, MinMaxSize, MaxMaxSize);
        }

        public static int FitFrameCount(int frameCount, int otherAttachments, int attachmentLimit)
        {
            return Math.Min(frameCount, attachmentLimit - otherAttachments - 1);
        }

        public static (int width, int height) ScaleToFit(int width, int height, int maxSize)
        {
            if (width <= 0 || height <= 0)
            {
                return (0, 0);
            }

            var longEdge = Math.Max(width, height);
            if (longEdge <= maxSize)
            {
                return (width, height);
            }

            var scale = (double)maxSize / longEdge;
            return (
                Math.Max(1, (int)Math.Round(width * scale)),
                Math.Max(1, (int)Math.Round(height * scale)));
        }
    }

    internal sealed class SessionReplay
    {
        internal const string DirectoryName = "bugsplat-replay";

        private volatile bool paused;

        public SessionReplaySettings Settings { get; }
        public SessionReplayRing Ring { get; }

        // Time to leave the previous run's files untouched, for a native reporter that reads them after start.
        public float PreviousRunGraceSeconds { get; set; }

        public bool Paused => paused;

        public SessionReplay(string directory, SessionReplaySettings settings)
        {
            Settings = settings;
            Ring = new SessionReplayRing(directory, settings.FrameCount, settings.IntervalMs);
        }

        public static string DefaultDirectory()
        {
            var root = Application.persistentDataPath;
            if (string.IsNullOrEmpty(root))
            {
                root = Application.temporaryCachePath;
            }

            return string.IsNullOrEmpty(root) ? null : Path.Combine(root, DirectoryName);
        }

        public static bool IsSupported(out string reason)
        {
            if (Application.isBatchMode)
            {
                reason = "batch mode has no frames to capture";
                return false;
            }

            if (!SystemInfo.supportsAsyncGPUReadback)
            {
                reason = $"asynchronous GPU readback is not supported here ({SystemInfo.graphicsDeviceType})";
                return false;
            }

            if (Application.platform == RuntimePlatform.WebGLPlayer)
            {
                reason = "this player has no background threads to encode frames on";
                return false;
            }

            reason = null;
            return true;
        }

        public bool PreviousRunCleared { get; private set; }

        public bool TryClearPreviousRun()
        {
            try
            {
                Ring.Reset();
                PreviousRunCleared = true;
            }
            catch (Exception)
            {
                PreviousRunCleared = false;
            }

            return PreviousRunCleared;
        }

        public void Pause() => paused = true;

        public void Resume() => paused = false;
    }
}
