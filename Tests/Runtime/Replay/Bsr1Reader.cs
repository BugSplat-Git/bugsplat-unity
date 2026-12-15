using BugSplatUnity.Runtime.Replay;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace BugSplatUnity.RuntimeTests.Replay
{
    public sealed class Bsr1Frame
    {
        public int Slot;
        public uint Seq;
        public byte[] Payload;
        public int Width;
        public int Height;
        public long CaptureTimeUs;
    }

    public sealed class Bsr1ReadResult
    {
        public bool IsReplay;
        public uint SlotCount;
        public uint SlotCapacity;
        public uint Flags;
        public string Sdk;
        public List<Bsr1Frame> Frames = new List<Bsr1Frame>();
        public int InvalidSlots;
    }

    public static class Bsr1Reader
    {
        public static Bsr1ReadResult Read(byte[] blob)
        {
            var result = new Bsr1ReadResult();
            if (blob.Length < 128
                || Encoding.ASCII.GetString(blob, 0, 8) != "BSREPLAY"
                || BitConverter.ToUInt16(blob, 8) != 1
                || BitConverter.ToUInt32(blob, 124) != Bsr1.Crc32(blob, 0, 124))
            {
                return result;
            }

            var headerSize = BitConverter.ToUInt32(blob, 12);
            var n = BitConverter.ToUInt32(blob, 16);
            var c = BitConverter.ToUInt32(blob, 20);
            var directoryOffset = BitConverter.ToUInt32(blob, 24);
            var entrySize = BitConverter.ToUInt32(blob, 28);
            var dataOffset = BitConverter.ToUInt32(blob, 32);
            if (headerSize < 128 || n < 1 || n > 120 || c > 1024 * 1024 || entrySize < 32
                || (long)dataOffset < (long)directoryOffset + n * entrySize)
            {
                return result;
            }

            result.IsReplay = true;
            result.SlotCount = n;
            result.SlotCapacity = c;
            result.Flags = BitConverter.ToUInt32(blob, 52);
            result.Sdk = Encoding.UTF8.GetString(blob, 64, 16).TrimEnd('\0');

            for (var i = 0; i < n; i++)
            {
                var entry = (long)directoryOffset + (long)i * entrySize;
                if (entry + 32 > blob.Length)
                {
                    result.InvalidSlots++;
                    continue;
                }

                var e = (int)entry;
                var seq = BitConverter.ToUInt32(blob, e);
                if (seq == 0)
                {
                    continue;
                }

                var length = BitConverter.ToUInt32(blob, e + 4);
                var payload = (long)dataOffset + (long)i * c;
                if (seq % 2 != 0 || length > c || payload + length > blob.Length
                    || Bsr1.EntryCrc(blob, e, blob, (int)payload, (int)length) != BitConverter.ToUInt32(blob, e + 8))
                {
                    result.InvalidSlots++;
                    continue;
                }

                var bytes = new byte[length];
                Buffer.BlockCopy(blob, (int)payload, bytes, 0, (int)length);
                result.Frames.Add(new Bsr1Frame
                {
                    Slot = i,
                    Seq = seq,
                    Payload = bytes,
                    Width = BitConverter.ToUInt16(blob, e + 12),
                    Height = BitConverter.ToUInt16(blob, e + 14),
                    CaptureTimeUs = BitConverter.ToInt64(blob, e + 16)
                });
            }

            result.Frames = result.Frames.OrderBy(f => f.Seq).ToList();
            return result;
        }
    }
}
