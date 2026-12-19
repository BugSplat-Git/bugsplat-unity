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

    // A sink whose data the native reporter takes from memory. Detach stops the reporter attaching it.
    internal interface INativeMemorySink : IReplaySink
    {
        void Detach();
    }

    internal sealed class ReplayRing
    {
        private readonly object gate = new object();
        private readonly IntPtr allocation;
        private readonly int[] lengths;
        private readonly int dataOffset;
        private readonly byte[] zeros;
        private readonly byte[] next = new byte[Bsr1.DirectoryEntrySize];
        private uint frameNumber;
        private IReplaySink sink;

        public IntPtr Pointer { get; }
        public int Size { get; }
        public int SlotCount { get; }
        public int SlotCapacity { get; }

        public ReplayRing(int slotCount, int slotCapacity, int intervalMs, int maxWidth, int maxHeight, long sessionStartUs, Guid sessionId, string sdk = "unity", string sdkVersion = "")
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

            var header = Bsr1.BuildHeader(slotCount, slotCapacity, intervalMs, maxWidth, maxHeight, sessionStartUs, sdk, sdkVersion, sessionId);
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

        public bool Write(byte[] jpeg, int width, int height, long captureTimeUs)
        {
            if (jpeg == null || jpeg.Length == 0 || jpeg.Length > SlotCapacity)
            {
                return false;
            }

            lock (gate)
            {
                // The committed seq 2k must stay above zero, so frame numbers stop at 2^31 - 1.
                if (frameNumber >= 0x7FFFFFFFu)
                {
                    return false;
                }

                var k = frameNumber + 1;
                var slot = (int)((k - 1) % (uint)SlotCount);
                var entry = Bsr1.DirectoryOffset + Bsr1.DirectoryEntrySize * slot;
                var slotOffset = dataOffset + slot * SlotCapacity;
                var previousLength = lengths[slot];

                // The entry as it reads once committed, its CRC computed with the even seq it will carry.
                Array.Clear(next, 0, next.Length);
                Bsr1.WriteUInt32(next, 0, 2 * k);
                Bsr1.WriteUInt32(next, 4, (uint)jpeg.Length);
                Bsr1.WriteUInt16(next, 12, (ushort)Math.Min(width, ushort.MaxValue));
                Bsr1.WriteUInt16(next, 14, (ushort)Math.Min(height, ushort.MaxValue));
                Bsr1.WriteInt64(next, 16, captureTimeUs);
                Bsr1.WriteUInt32(next, 8, Bsr1.EntryCrc(next, 0, jpeg, 0, jpeg.Length));

                Marshal.WriteInt32(Pointer, entry, unchecked((int)(2 * k - 1)));
                Thread.MemoryBarrier();

                Marshal.Copy(jpeg, 0, Pointer + slotOffset, jpeg.Length);
                if (previousLength > jpeg.Length)
                {
                    Marshal.Copy(zeros, 0, Pointer + slotOffset + jpeg.Length, previousLength - jpeg.Length);
                }

                Marshal.Copy(next, 4, Pointer + entry + 4, Bsr1.DirectoryEntrySize - 4);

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
