using System;
using BugSplatUnity.Runtime.Native;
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

        // The limits of bugsplat-native's replay ring (BSR1).
        internal const int MaxSlots = 120;
        internal const int MinSlotCapacity = 4 * 1024;
        internal const int MaxSlotCapacity = 1024 * 1024;
        internal const int MaxTotalSize = 16 * 1024 * 1024;

        public int IntervalMs { get; }
        public int FrameCount { get; }
        public int SlotCapacity { get; }
        public int MaxSize { get; }

        public ReplaySettings(int intervalMs, int frameCount, int slotCapacityKB, int maxSize)
        {
            IntervalMs = Math.Max(MinIntervalMs, intervalMs);
            SlotCapacity = Mathf.Clamp(slotCapacityKB, MinSlotCapacity / 1024, MaxSlotCapacity / 1024) * 1024;
            FrameCount = Math.Min(Mathf.Clamp(frameCount, 1, MaxSlots), MaxFrameCountWithin(MaxTotalSize, SlotCapacity));
            MaxSize = Mathf.Clamp(maxSize, MinMaxSize, MaxMaxSize);
        }

        public static int TotalSize(int slotCount, int slotCapacity)
        {
            var dataOffset = (128 + 32 * slotCount + 4095) / 4096 * 4096;
            return dataOffset + slotCount * slotCapacity;
        }

        public static int MaxFrameCountWithin(int totalSize, int slotCapacity)
        {
            var count = MaxSlots;
            while (count > 1 && TotalSize(count, slotCapacity) > totalSize)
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

    // The frames themselves are kept by bugsplat-native; this is what the recorder needs to feed it.
    internal sealed class ReplayCapture
    {
        private volatile bool paused;

        public ReplaySettings Settings { get; }

        public bool Paused => paused;

        public ReplayCapture(ReplaySettings settings)
        {
            Settings = settings;
        }

        public bool Begin(out string reason)
        {
            return NativeRings.BeginReplay(Settings.FrameCount, Settings.SlotCapacity, Settings.IntervalMs, Settings.MaxSize, out reason);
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
