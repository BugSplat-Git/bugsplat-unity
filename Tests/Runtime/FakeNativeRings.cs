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
        public readonly List<(int length, int width, int height)> Frames = new List<(int, int, int)>();
        public bool Breadcrumbs = true;
        public bool Replay = true;
        public Exception Throw;
        public int ReplayBeginResult;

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

        public int AddLogLine(ReadOnlySpan<byte> category, int level, ReadOnlySpan<byte> message)
        {
            if (Throw != null) throw Throw;
            Entries.Add(new Entry { IsLogLine = true, Category = Text(category), Level = level, Message = Text(message), MessageBytes = Length(message) });
            return 0;
        }

        public int ReplayBegin(uint slotCount, uint slotCapacity, uint intervalMs, uint maxWidth, uint maxHeight)
        {
            Begins.Add((slotCount, slotCapacity, intervalMs, maxWidth, maxHeight));
            return ReplayBeginResult;
        }

        public int ReplayAddFrame(byte[] jpeg, int width, int height)
        {
            Frames.Add((jpeg.Length, width, height));
            return 0;
        }

        public void ReplayEnd()
        {
        }

        static int Length(ReadOnlySpan<byte> text)
        {
            var end = text.IndexOf((byte)0);
            if (end < 0) throw new InvalidOperationException("the native SDK needs a NUL-terminated string");
            return end;
        }

        static string Text(ReadOnlySpan<byte> text) => Encoding.UTF8.GetString(text.Slice(0, Length(text)).ToArray());
    }
}
