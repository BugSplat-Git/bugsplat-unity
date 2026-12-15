using System;
using System.Collections.Generic;
using System.IO;
using BugSplatUnity.Runtime.Util;
using UnityEngine;

namespace BugSplatUnity.Runtime.Replay
{
    internal sealed class ReplaySettings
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

        internal const int MaxTotalSize = Bsr1.MaxTotalSize;

        public int IntervalMs { get; }
        public int FrameCount { get; }
        public int SlotCapacity { get; }
        public int MaxSize { get; }

        public ReplaySettings(int intervalMs, int frameCount, int slotCapacityKB, int maxSize)
        {
            IntervalMs = Math.Max(MinIntervalMs, intervalMs);
            SlotCapacity = Mathf.Clamp(slotCapacityKB, Bsr1.MinSlotCapacity / 1024, Bsr1.MaxSlotCapacity / 1024) * 1024;
            FrameCount = Math.Min(Mathf.Clamp(frameCount, 1, Bsr1.MaxSlots), MaxFrameCountWithin(MaxTotalSize, SlotCapacity));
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

    internal sealed class ReplayCapture
    {
        private volatile bool paused;

        public ReplaySettings Settings { get; }
        public ReplayRing Ring { get; }

        public IReplaySink PendingSink { get; set; }

        public bool Paused => paused;

        public ReplayCapture(ReplaySettings settings)
        {
            Settings = settings;
            Ring = new ReplayRing(
                settings.FrameCount, settings.SlotCapacity, settings.IntervalMs,
                settings.MaxSize, settings.MaxSize, SessionClock.StartUs, SessionClock.SessionId, SdkInfo.Name, SdkInfo.Version);
        }

        // alternateRuns: the native reporter reads the crashed run's file at the next launch, on its own thread and
        // at a time it doesn't report, so each run writes the file the run before it didn't. Moving the previous
        // file aside instead (as bugsplat-electron does) would lose it: bugsplat-android saves each run's attachment
        // paths and reads the crashed run's files from exactly those paths.
        public static IReplaySink CreateFileSink(string directoryOverride, bool alternateRuns = false)
        {
            var root = FileSinkDirectory(directoryOverride, Application.persistentDataPath, Application.temporaryCachePath, TemporaryCacheFirst);
            if (root == null)
            {
                return null;
            }

            var path = alternateRuns ? AlternateRunPath(root) : Path.Combine(root, Bsr1.FileName);
            return new ReplayFileSink(Path.GetFullPath(path));
        }

        internal static string AlternateRunPath(string root)
        {
            return AlternateRunPath(root, "BugSplatReplay", Bsr1.FileName);
        }

        private static readonly Dictionary<string, string> alternateRunPaths = new Dictionary<string, string>();

        // Chosen once per process, so a client created after Shutdown keeps this run's file instead of truncating
        // the last run's, which the native reporter may still be reading.
        internal static string AlternateRunPath(string root, string folder, string fileName)
        {
            var key = Path.Combine(root, folder);
            lock (alternateRunPaths)
            {
                if (!alternateRunPaths.TryGetValue(key, out var chosen))
                {
                    chosen = ChooseAlternateRunPath(root, folder, fileName);
                    alternateRunPaths[key] = chosen;
                }

                return chosen;
            }
        }

        // The run before this one is recorded in a marker file rather than read from file times, which a clock
        // corrected between runs would get wrong.
        internal static string ChooseAlternateRunPath(string root, string folder, string fileName)
        {
            var first = Path.Combine(root, folder + "A", fileName);
            var second = Path.Combine(root, folder + "B", fileName);
            var marker = Path.Combine(root, folder + ".last");

            string previous = null;
            try
            {
                if (File.Exists(marker))
                {
                    previous = File.ReadAllText(marker).Trim();
                }
            }
            catch (Exception)
            {
                // Unreadable: fall back to which files exist.
            }

            string chosen;
            if (previous == "A")
            {
                chosen = second;
            }
            else if (previous == "B")
            {
                chosen = first;
            }
            else
            {
                chosen = File.Exists(first) && !File.Exists(second) ? second : first;
            }

            try
            {
                Directory.CreateDirectory(root);
                File.WriteAllText(marker, chosen == first ? "A" : "B");
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"BugSplat warning: could not record which file this run uses in {marker}: {ex.Message}");
            }

            return chosen;
        }

        // Persistent storage there needs the title to configure it, while the temporary cache is always writable,
        // and the native reporter copies its attachments when the crash happens.
        internal const bool TemporaryCacheFirst =
#if UNITY_GAMECORE
            true;
#else
            false;
#endif

        internal static string FileSinkDirectory(string directoryOverride, string persistentDataPath, string temporaryCachePath, bool temporaryCacheFirst)
        {
            if (!string.IsNullOrEmpty(directoryOverride))
            {
                return directoryOverride;
            }

            var first = temporaryCacheFirst ? temporaryCachePath : persistentDataPath;
            var second = temporaryCacheFirst ? persistentDataPath : temporaryCachePath;
            return !string.IsNullOrEmpty(first) ? first : !string.IsNullOrEmpty(second) ? second : null;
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

        // Waits for a frame being written to finish and stops mirroring frames to the native sink's file, so a
        // client created after this one can reuse that file without a late frame from this ring landing in it.
        public void DetachSink()
        {
            PendingSink = null;
            Ring.SetSink(null);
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
