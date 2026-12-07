using System;
using System.Runtime.InteropServices;
using System.Threading;

namespace BugSplatUnity.Runtime.Replay
{
    internal interface IReplaySink
    {
        string AttachmentPath { get; }
        void Attach(IntPtr blob, int size);
        void FrameWritten(IntPtr blob, int slotOffset, int slotBytes, int entryOffset);
    }

    internal sealed class SessionReplayRing
    {
        private readonly object gate = new object();
        private readonly IntPtr allocation;
        private readonly int[] lengths;
        private readonly int dataOffset;
        private readonly byte[] zeros;
        private uint frameNumber;
        private IReplaySink sink;

        public IntPtr Pointer { get; }
        public int Size { get; }
        public int SlotCount { get; }
        public int SlotCapacity { get; }

        public SessionReplayRing(int slotCount, int slotCapacity, int intervalMs, int maxWidth, int maxHeight, DateTime sessionStartUtc, Guid sessionId, string sdk = "unity", string sdkVersion = "")
        {
            if (slotCount < 1 || slotCount > Bsr1.MaxSlots)
            {
                throw new ArgumentOutOfRangeException(nameof(slotCount), slotCount, $"must be between 1 and {Bsr1.MaxSlots}");
            }

            if (slotCapacity < Bsr1.MinSlotCapacity || slotCapacity > Bsr1.MaxSlotCapacity || slotCapacity % 64 != 0)
            {
                throw new ArgumentOutOfRangeException(nameof(slotCapacity), slotCapacity, "must be a multiple of 64 between 4 KiB and 1 MiB");
            }

            Size = Bsr1.TotalSize(slotCount, slotCapacity);
            if (Size > Bsr1.MaxTotalSize)
            {
                throw new ArgumentOutOfRangeException(nameof(slotCount), Size, "the ring would exceed 16 MiB");
            }

            SlotCount = slotCount;
            SlotCapacity = slotCapacity;
            dataOffset = Bsr1.DataOffset(slotCount);
            lengths = new int[slotCount];
            zeros = new byte[slotCapacity];

            // Never freed: a crash handler may copy this memory at any moment while the process lives.
            allocation = Marshal.AllocHGlobal(Size + Bsr1.DataAlignment);
            var address = allocation.ToInt64();
            Pointer = new IntPtr((address + Bsr1.DataAlignment - 1) & ~(long)(Bsr1.DataAlignment - 1));

            for (var offset = 0; offset < Size; offset += zeros.Length)
            {
                Marshal.Copy(zeros, 0, Pointer + offset, Math.Min(zeros.Length, Size - offset));
            }

            var header = Bsr1.BuildHeader(slotCount, slotCapacity, intervalMs, maxWidth, maxHeight, sessionStartUtc, sdk, sdkVersion, sessionId);
            Marshal.Copy(header, 0, Pointer, header.Length);
        }

        public int FramesWritten
        {
            get
            {
                lock (gate)
                {
                    return (int)frameNumber;
                }
            }
        }

        public void SetSink(IReplaySink replaySink)
        {
            lock (gate)
            {
                sink = null;
                if (replaySink != null)
                {
                    replaySink.Attach(Pointer, Size);
                    for (var slot = 0; slot < SlotCount; slot++)
                    {
                        if (lengths[slot] > 0)
                        {
                            replaySink.FrameWritten(Pointer, dataOffset + slot * SlotCapacity, lengths[slot], Bsr1.DirectoryOffset + Bsr1.DirectoryEntrySize * slot);
                        }
                    }
                }

                sink = replaySink;
            }
        }

        public bool Write(byte[] jpeg, int width, int height, DateTime captureTimeUtc)
        {
            if (jpeg == null || jpeg.Length == 0 || jpeg.Length > SlotCapacity)
            {
                return false;
            }

            lock (gate)
            {
                var k = frameNumber + 1;
                var slot = (int)((k - 1) % (uint)SlotCount);
                var entry = Bsr1.DirectoryOffset + Bsr1.DirectoryEntrySize * slot;
                var slotOffset = dataOffset + slot * SlotCapacity;
                var previousLength = lengths[slot];

                Marshal.WriteInt32(Pointer, entry, unchecked((int)(2 * k - 1)));
                Thread.MemoryBarrier();

                Marshal.Copy(jpeg, 0, Pointer + slotOffset, jpeg.Length);
                if (previousLength > jpeg.Length)
                {
                    Marshal.Copy(zeros, 0, Pointer + slotOffset + jpeg.Length, previousLength - jpeg.Length);
                }

                Marshal.WriteInt32(Pointer, entry + 4, jpeg.Length);
                Marshal.WriteInt32(Pointer, entry + 8, unchecked((int)Bsr1.Crc32(jpeg, 0, jpeg.Length)));
                Marshal.WriteInt16(Pointer, entry + 12, unchecked((short)Math.Min(width, ushort.MaxValue)));
                Marshal.WriteInt16(Pointer, entry + 14, unchecked((short)Math.Min(height, ushort.MaxValue)));
                Marshal.WriteInt64(Pointer, entry + 16, Bsr1.ToUnixMicroseconds(captureTimeUtc));

                Thread.MemoryBarrier();
                Marshal.WriteInt32(Pointer, entry, unchecked((int)(2 * k)));

                frameNumber = k;
                lengths[slot] = jpeg.Length;

                sink?.FrameWritten(Pointer, slotOffset, Math.Max(previousLength, jpeg.Length), entry);
            }

            return true;
        }

        public byte[] Snapshot(bool markInProcess = true)
        {
            var copy = new byte[Size];

            lock (gate)
            {
                Marshal.Copy(Pointer, copy, 0, Size);
            }

            if (markInProcess)
            {
                Bsr1.WriteUInt32(copy, Bsr1.FlagsOffset, Bsr1.FlagInProcess);
                Bsr1.SealHeader(copy);
            }

            return copy;
        }

    }
}
