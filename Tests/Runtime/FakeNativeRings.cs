using System;
using System.Collections.Generic;
using System.Text;
using BugSplatUnity.Runtime.Native;

namespace BugSplatUnity.RuntimeTests
{
    internal sealed class FakeNativeRings : INativeRings
    {
        internal sealed class Entry
        {
            public bool IsLogLine;
            public string Category;
            public int Level;
            public string Message;
            public string Data;
            public int MessageBytes;
            public int DataBytes;
        }

        public readonly List<Entry> Entries = new List<Entry>();
        public readonly List<(uint count, uint capacity, uint interval, uint width, uint height)> Begins = new List<(uint, uint, uint, uint, uint)>();
        public readonly List<(int length, int width, int height, long captureTimeUs)> Frames = new List<(int, int, int, long)>();
        public long Clock = 1_700_000_000_000_000;
        public bool Breadcrumbs = true;
        public bool Replay = true;
        public Exception Throw;
        public int ReplayBeginResult;
        public byte[] BreadcrumbRegion;
        public byte[] ReplayRegion;
        public IntPtr RegionPointer = new IntPtr(0x10000);
        public bool BreadcrumbsAreEmpty;
        public byte[] RegionAfterSizeQuery;
        public int SnapshotCalls;
        public Exception ThrowFromRegions;

        public bool HasCapability(BugSplatNative.Capability capability) =>
            capability == BugSplatNative.Capability.Breadcrumbs ? Breadcrumbs :
            capability == BugSplatNative.Capability.Replay && Replay;

        public int AddBreadcrumb(ReadOnlySpan<byte> category, int level, ReadOnlySpan<byte> message, ReadOnlySpan<byte> data)
        {
            if (Throw != null) throw Throw;
            Entries.Add(new Entry
            {
                Category = Text(category), Level = level, Message = Text(message), Data = Text(data),
                MessageBytes = Length(message), DataBytes = Length(data)
            });
            return 0;
        }

        public int AddLogLine(ReadOnlySpan<byte> category, int level, ReadOnlySpan<byte> message, ReadOnlySpan<byte> data)
        {
            if (Throw != null) throw Throw;
            Entries.Add(new Entry
            {
                IsLogLine = true, Category = Text(category), Level = level, Message = Text(message), Data = Text(data),
                MessageBytes = Length(message), DataBytes = Length(data)
            });
            return 0;
        }

        public int ReplayBegin(uint slotCount, uint slotCapacity, uint intervalMs, uint maxWidth, uint maxHeight)
        {
            Begins.Add((slotCount, slotCapacity, intervalMs, maxWidth, maxHeight));
            return ReplayBeginResult;
        }

        public long SessionClockUs() => Clock;

        public int ReplayAddFrame(byte[] jpeg, int width, int height, long captureTimeUs)
        {
            Frames.Add((jpeg.Length, width, height, captureTimeUs));
            return 0;
        }

        public void ReplayEnd()
        {
        }

        public int Buffer(bool replay, out IntPtr data, out UIntPtr size)
        {
            if (ThrowFromRegions != null) throw ThrowFromRegions;
            var region = replay ? ReplayRegion : BreadcrumbRegion;
            data = region == null ? IntPtr.Zero : RegionPointer;
            size = (UIntPtr)(region?.Length ?? 0);
            return region == null ? (int)BugSplatNative.Result.NotInitialized : 0;
        }

        public int Snapshot(bool replay, byte[] output, out UIntPtr size)
        {
            if (ThrowFromRegions != null) throw ThrowFromRegions;
            SnapshotCalls++;
            var region = replay ? ReplayRegion : BreadcrumbRegion;
            size = (UIntPtr)(region?.Length ?? 0);
            if (region == null) return (int)BugSplatNative.Result.NotInitialized;
            if (output == null && RegionAfterSizeQuery != null)
            {
                if (replay) ReplayRegion = RegionAfterSizeQuery; else BreadcrumbRegion = RegionAfterSizeQuery;
                RegionAfterSizeQuery = null;
            }

            if (output == null || output.Length < region.Length) return (int)BugSplatNative.Result.LimitExceeded;
            Array.Copy(region, output, region.Length);
            return 0;
        }

        public bool BreadcrumbsEmpty(byte[] data) => BreadcrumbsAreEmpty;

        static int Length(ReadOnlySpan<byte> text)
        {
            var end = text.IndexOf((byte)0);
            if (end < 0) throw new InvalidOperationException("the native SDK needs a NUL-terminated string");
            return end;
        }

        static string Text(ReadOnlySpan<byte> text) => Encoding.UTF8.GetString(text.Slice(0, Length(text)).ToArray());
    }
}
