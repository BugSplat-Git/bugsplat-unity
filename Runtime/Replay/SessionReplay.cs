using System;
using System.IO;
using BugSplatUnity.Runtime.Util;
using UnityEngine;

namespace BugSplatUnity.Runtime.Replay
{
    internal sealed class SessionReplaySettings
    {
        internal const int DefaultIntervalMs = 1000;
        internal const int DefaultFrameCount = 20;
        internal const int DefaultSlotCapacityKB = 96;
        internal const int DefaultMaxSize = 640;
        internal const int JpegQuality = 60;
        internal const int FallbackJpegQuality = 30;
        internal const int MinIntervalMs = 100;
        internal const int MinMaxSize = 64;
        internal const int MaxMaxSize = 4096;

        public int IntervalMs { get; }
        public int FrameCount { get; }
        public int SlotCapacity { get; }
        public int MaxSize { get; }

        public SessionReplaySettings(int intervalMs, int frameCount, int slotCapacityKB, int maxSize)
        {
            IntervalMs = Math.Max(MinIntervalMs, intervalMs);
            SlotCapacity = Mathf.Clamp(slotCapacityKB, Bsr1.MinSlotCapacity / 1024, Bsr1.MaxSlotCapacity / 1024) * 1024;
            FrameCount = Math.Min(Mathf.Clamp(frameCount, 1, Bsr1.MaxSlots), MaxFrameCountWithin(Bsr1.MaxTotalSize, SlotCapacity));
            MaxSize = Mathf.Clamp(maxSize, MinMaxSize, MaxMaxSize);
        }

        public static int MaxFrameCountWithin(int totalSize, int slotCapacity)
        {
            var count = Bsr1.MaxSlots;
            while (count > 1 && Bsr1.TotalSize(count, slotCapacity) > totalSize)
            {
                count--;
            }

            return count;
        }

        public static byte[] EncodeToFit(Func<int, byte[]> encodeAtQuality, int slotCapacity)
        {
            var jpeg = encodeAtQuality(JpegQuality);
            if (jpeg.Length > slotCapacity)
            {
                jpeg = encodeAtQuality(FallbackJpegQuality);
            }

            return jpeg.Length <= slotCapacity ? jpeg : null;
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
        private volatile bool paused;

        public SessionReplaySettings Settings { get; }
        public SessionReplayRing Ring { get; }

        // Attached after PreviousRunGraceSeconds, once the native reporter has read the previous run's copy.
        public IReplaySink PendingSink { get; set; }

        public float PreviousRunGraceSeconds { get; set; }

        public bool Paused => paused;

        public SessionReplay(SessionReplaySettings settings)
        {
            Settings = settings;
            Ring = new SessionReplayRing(
                settings.FrameCount, settings.SlotCapacity, settings.IntervalMs,
                settings.MaxSize, settings.MaxSize, SessionClock.StartUs, SessionClock.SessionId, SdkInfo.Name, SdkInfo.Version);
        }

        public static IReplaySink CreateFileSink(string directoryOverride)
        {
            var root = string.IsNullOrEmpty(directoryOverride) ? Application.persistentDataPath : directoryOverride;
            if (string.IsNullOrEmpty(root))
            {
                root = Application.temporaryCachePath;
            }

            return string.IsNullOrEmpty(root) ? null : new ReplayFileSink(Path.GetFullPath(Path.Combine(root, Bsr1.FileName)));
        }

        public bool TryAttachPendingSink(out Exception error)
        {
            error = null;
            var sink = PendingSink;
            if (sink == null)
            {
                return true;
            }

            try
            {
                Ring.SetSink(sink);
                PendingSink = null;
                return true;
            }
            catch (Exception ex)
            {
                error = ex;
                PendingSink = null;
                return false;
            }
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

        public void Pause() => paused = true;

        public void Resume() => paused = false;
    }
}
