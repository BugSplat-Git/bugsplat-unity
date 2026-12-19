using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using BugSplatUnity.Runtime.Client;
using BugSplatUnity.Runtime.Replay;

namespace BugSplatUnity.Runtime.Breadcrumbs
{
    internal enum BreadcrumbWrite
    {
        Added,
        Folded,
        Rejected,
        Full
    }

    // One BSB1 blob in native memory. Writers to a lane take that lane's lock for a few memory copies only.
    internal sealed class BreadcrumbBuffer
    {
        private sealed class Lane
        {
            public readonly object Gate = new object();
            public readonly int SlotCount;
            public readonly int SlotSize;
            public readonly int SlotsOffset;
            public readonly int EntryOffset;
            public readonly int[] SlotUsed;
            public byte[] Compose;
            public byte[] Last;
            public int LastUsed;
            public bool LastWhole;
            public uint Written;

            public Lane(Bsb1Lane config, int slotsOffset, int entryOffset)
            {
                SlotCount = config.SlotCount;
                SlotSize = config.SlotSize;
                SlotsOffset = slotsOffset;
                EntryOffset = entryOffset;
                SlotUsed = new int[config.SlotCount];
                Compose = new byte[config.SlotSize];
                Last = new byte[config.SlotSize];
            }
        }

        private readonly Lane[] lanes;
        private readonly Func<long> clock;
        private volatile IReplaySink sink;
        // The file sink to close at the next SetSink. A failed write clears sink but not this.
        private BreadcrumbFileSink openFile;
        private Exception sinkError;
        // Read under a lane's lock and written under all of them.
        private int epoch;

        public IntPtr Pointer { get; }
        public int Size { get; }

        // The file this buffer is mirrored to, or null.
        public string FilePath => (sink as BreadcrumbFileSink)?.AttachmentPath;

        public int LaneCount => lanes.Length;

        public BreadcrumbBuffer(Bsb1Lane[] laneConfigs, long sessionStartUs, Guid sessionId, string sdk, string sdkVersion, Func<long> clock)
        {
            var header = Bsb1.BuildHeader(laneConfigs, sessionStartUs, sdk, sdkVersion, Bsr1.UuidBytes(sessionId));
            Size = Bsb1.TotalSize(laneConfigs);
            this.clock = clock;

            // Never freed: a crash handler may copy this memory at any moment while the process lives.
            var allocation = Marshal.AllocHGlobal(Size + Bsb1.Alignment);
            Pointer = new IntPtr((allocation.ToInt64() + Bsb1.Alignment - 1) & ~(long)(Bsb1.Alignment - 1));

            var zeros = new byte[Math.Min(Size, 64 * 1024)];
            for (var offset = 0; offset < Size; offset += zeros.Length)
            {
                Marshal.Copy(zeros, 0, Pointer + offset, Math.Min(zeros.Length, Size - offset));
            }

            Marshal.Copy(header, 0, Pointer, header.Length);

            lanes = new Lane[laneConfigs.Length];
            var slotsOffset = Bsb1.FirstSlotsOffset(laneConfigs.Length);
            for (var i = 0; i < lanes.Length; i++)
            {
                lanes[i] = new Lane(laneConfigs[i], slotsOffset, Bsb1.HeaderSize + Bsb1.LaneEntrySize * i);
                slotsOffset += laneConfigs[i].SlotCount * laneConfigs[i].SlotSize;
            }
        }

        public BreadcrumbWrite Add(int laneIndex, byte level, string category, string message, IReadOnlyDictionary<string, string> data, bool collapse)
        {
            return Write(laneIndex, 0, true, level, category, message, data, null, collapse, null);
        }

        // Rejects the entry unless SetEpoch was last called with this value.
        public BreadcrumbWrite Add(int laneIndex, byte level, string category, string message, IReadOnlyDictionary<string, string> data, bool collapse, int startedEpoch)
        {
            return Write(laneIndex, 0, true, level, category, message, data, null, collapse, startedEpoch);
        }

        public BreadcrumbWrite Add(int laneIndex, long timeUs, byte level, string category, string message, string dataJson, bool collapse)
        {
            return Write(laneIndex, timeUs, false, level, category, message, null, dataJson, collapse, null);
        }

        // Waits for writes in progress, so no entry that started under an earlier value is written after this returns.
        public void SetEpoch(int value)
        {
            LockAll();
            try
            {
                epoch = value;
            }
            finally
            {
                UnlockAll();
            }
        }

        public uint Written(int laneIndex)
        {
            var lane = lanes[laneIndex];
            lock (lane.Gate)
            {
                return lane.Written;
            }
        }

        private BreadcrumbWrite Write(int laneIndex, long timeUs, bool stampNow, byte level, string category, string message,
            IReadOnlyDictionary<string, string> data, string dataJson, bool collapse, int? startedEpoch)
        {
            if (laneIndex < 0 || laneIndex >= lanes.Length || level > 4)
            {
                return BreadcrumbWrite.Rejected;
            }

            var lane = lanes[laneIndex];
            BreadcrumbWrite result;
            Exception error;

            lock (lane.Gate)
            {
                if (startedEpoch.HasValue && startedEpoch.Value != epoch)
                {
                    return BreadcrumbWrite.Rejected;
                }

                if (stampNow)
                {
                    timeUs = clock();
                }

                var slot = lane.Compose;
                var size = lane.SlotSize;
                var categoryLength = Utf8.Encode(category, slot, Bsb1.SlotHeaderSize, Bsb1.MaxCategory, out var categoryCut);
                var room = size - Bsb1.SlotHeaderSize - categoryLength;
                var messageLength = Utf8.Encode(message, slot, Bsb1.SlotHeaderSize + categoryLength, room, out var messageCut);
                room -= messageLength;
                var flags = messageCut ? Bsb1.FlagMessageTruncated : (byte)0;

                var dataLength = 0;
                var dataStart = Bsb1.SlotHeaderSize + categoryLength + messageLength;
                if ((data != null && data.Count > 0) || !string.IsNullOrEmpty(dataJson))
                {
                    var encoded = -1;
                    if (!messageCut)
                    {
                        if (dataJson != null)
                        {
                            encoded = Utf8.Encode(dataJson, slot, dataStart, room, out var dataCut);
                            encoded = dataCut ? -1 : encoded;
                        }
                        else
                        {
                            encoded = Utf8.EncodeJson(data, slot, dataStart, room);
                        }
                    }

                    if (encoded < 0)
                    {
                        flags |= Bsb1.FlagDataDropped;
                    }
                    else
                    {
                        dataLength = encoded;
                    }
                }

                var used = dataStart + dataLength;
                slot[28] = level;
                slot[29] = flags;
                Bsr1.WriteUInt16(slot, 30, (ushort)categoryLength);
                Bsr1.WriteUInt16(slot, 32, (ushort)messageLength);
                Bsr1.WriteUInt16(slot, 34, (ushort)dataLength);
                Bsr1.WriteUInt32(slot, 36, 0);

                // A cut category or message, or dropped data, can hide a difference, so only an entry and a
                // latest entry that are both whole are counted as repeats.
                var whole = !categoryCut && (flags & (Bsb1.FlagMessageTruncated | Bsb1.FlagDataDropped)) == 0;
                result = collapse && whole && lane.LastWhole && lane.Written > 0 && lane.LastUsed == used && SameEntry(lane.Last, slot, used)
                    ? Fold(lane, timeUs, used)
                    : lane.Written >= Bsb1.MaxEntries
                        ? BreadcrumbWrite.Full
                        : Commit(lane, timeUs, used, whole);

                if (result != BreadcrumbWrite.Full && sink is WindowsBreadcrumbSink windows)
                {
                    AddTo(windows, level, category, message, dataLength > 0 ? Encoding.UTF8.GetString(slot, dataStart, dataLength) : null);
                }

                error = Interlocked.Exchange(ref sinkError, null);
            }

            if (error != null)
            {
                UnityEngine.Debug.LogWarning($"BugSplat warning: native crash reports will not include breadcrumbs: {error.Message}");
            }

            return result;
        }

        private static bool SameEntry(byte[] last, byte[] slot, int used)
        {
            for (var i = 28; i < used; i++)
            {
                if (last[i] != slot[i])
                {
                    return false;
                }
            }

            return true;
        }

        private BreadcrumbWrite Fold(Lane lane, long timeUs, int used)
        {
            var k = lane.Written;
            var last = lane.Last;
            var slotOffset = lane.SlotsOffset + (int)((k - 1) % (uint)lane.SlotCount) * lane.SlotSize;

            Bsr1.WriteInt64(last, 16, timeUs);
            // Saturates: readers drop an entry whose count wrapped to 0.
            var repeat = ReadUInt32(last, 24);
            if (repeat != uint.MaxValue)
            {
                Bsr1.WriteUInt32(last, 24, repeat + 1);
            }

            Bsr1.WriteUInt32(last, 4, Bsb1.SlotCrc(2 * k, last, 0, used));

            Marshal.WriteInt32(Pointer, slotOffset, unchecked((int)(2 * k - 1)));
            Thread.MemoryBarrier();
            Marshal.Copy(last, 4, Pointer + slotOffset + 4, 24);
            Thread.MemoryBarrier();
            Marshal.WriteInt32(Pointer, slotOffset, unchecked((int)(2 * k)));

            Mirror(slotOffset, 24);
            return BreadcrumbWrite.Folded;
        }

        private BreadcrumbWrite Commit(Lane lane, long timeUs, int used, bool whole)
        {
            var k = lane.Written + 1;
            var slot = lane.Compose;
            var size = lane.SlotSize;
            var slotIndex = (int)((k - 1) % (uint)lane.SlotCount);
            var slotOffset = lane.SlotsOffset + slotIndex * size;
            // Bytes past the previous entry in this slot are already zero, so only that much is copied.
            var copied = Math.Max(used, lane.SlotUsed[slotIndex]);

            Bsr1.WriteUInt32(slot, 0, 0);
            Bsr1.WriteInt64(slot, 8, timeUs);
            Bsr1.WriteInt64(slot, 16, timeUs);
            Bsr1.WriteUInt32(slot, 24, 1);
            Array.Clear(slot, used, copied - used);
            Bsr1.WriteUInt32(slot, 4, Bsb1.SlotCrc(2 * k, slot, 0, used));

            Marshal.WriteInt32(Pointer, slotOffset, unchecked((int)(2 * k - 1)));
            Thread.MemoryBarrier();
            Marshal.Copy(slot, 4, Pointer + slotOffset + 4, copied - 4);
            Thread.MemoryBarrier();
            Marshal.WriteInt32(Pointer, slotOffset, unchecked((int)(2 * k)));
            Marshal.WriteInt32(Pointer, lane.EntryOffset + Bsb1.LaneWrittenOffset, unchecked((int)k));

            lane.Written = k;
            lane.SlotUsed[slotIndex] = used;
            lane.Compose = lane.Last;
            lane.Last = slot;
            lane.LastUsed = used;
            lane.LastWhole = whole;

            Mirror(slotOffset, copied - 4);
            MirrorLaneWritten(lane);
            return BreadcrumbWrite.Added;
        }

        // The slot body goes first and the 32 bytes holding its seq last, so a copy of the mirror torn mid-write
        // fails the slot's checksum.
        private void Mirror(int slotOffset, int bodyBytes)
        {
            var target = sink;
            if (target == null)
            {
                return;
            }

            try
            {
                target.FrameWritten(Pointer, slotOffset + 4, bodyBytes, slotOffset);
            }
            catch (Exception ex)
            {
                sink = null;
                sinkError = ex;
            }
        }

        private void AddTo(WindowsBreadcrumbSink target, byte level, string category, string message, string dataJson)
        {
            try
            {
                target.Add(level, category, message, dataJson);
            }
            catch (Exception ex)
            {
                sink = null;
                sinkError = ex;
            }
        }

        private void MirrorLaneWritten(Lane lane)
        {
            if (!(sink is BreadcrumbFileSink target))
            {
                return;
            }

            try
            {
                target.Mirror(Pointer, lane.EntryOffset + Bsb1.LaneWrittenOffset, 4);
            }
            catch (Exception ex)
            {
                sink = null;
                sinkError = ex;
            }
        }

        // Test hooks: start a lane's entry count, or its latest entry's repeat count, near the format's limits.
        internal void SeedWrittenForTests(int laneIndex, uint written)
        {
            var lane = lanes[laneIndex];
            lock (lane.Gate)
            {
                lane.Written = written;
                Marshal.WriteInt32(Pointer, lane.EntryOffset + Bsb1.LaneWrittenOffset, unchecked((int)written));
            }
        }

        internal void SeedLastRepeatForTests(int laneIndex, uint repeat)
        {
            var lane = lanes[laneIndex];
            lock (lane.Gate)
            {
                Bsr1.WriteUInt32(lane.Last, 24, repeat);
            }
        }

        public void SetSink(IReplaySink replaySink)
        {
            LockAll();
            try
            {
                sink = null;

                // Closed before the next sink opens, which may be the same file: no write from the old one can land after.
                if (!ReferenceEquals(openFile, replaySink))
                {
                    openFile?.Close();
                }

                openFile = replaySink as BreadcrumbFileSink;
                replaySink?.Attach(Pointer, Size);
                sink = replaySink;
            }
            finally
            {
                UnlockAll();
            }
        }

        public byte[] Snapshot()
        {
            var copy = new byte[Size];
            LockAll();
            try
            {
                Marshal.Copy(Pointer, copy, 0, Size);
            }
            finally
            {
                UnlockAll();
            }

            return copy;
        }

        private void LockAll()
        {
            foreach (var lane in lanes)
            {
                Monitor.Enter(lane.Gate);
            }
        }

        private void UnlockAll()
        {
            for (var i = lanes.Length - 1; i >= 0; i--)
            {
                Monitor.Exit(lanes[i].Gate);
            }
        }

        private static uint ReadUInt32(byte[] buffer, int offset)
        {
            return (uint)(buffer[offset] | buffer[offset + 1] << 8 | buffer[offset + 2] << 16 | buffer[offset + 3] << 24);
        }
    }
}
