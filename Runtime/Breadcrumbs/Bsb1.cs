using System;
using System.Text;
using BugSplatUnity.Runtime.Replay;

namespace BugSplatUnity.Runtime.Breadcrumbs
{
    internal readonly struct Bsb1Lane
    {
        public readonly uint Kind;
        public readonly int SlotCount;
        public readonly int SlotSize;

        public Bsb1Lane(uint kind, int slotCount, int slotSize)
        {
            Kind = kind;
            SlotCount = slotCount;
            SlotSize = slotSize;
        }
    }

    internal static class Bsb1
    {
        internal const string FileName = "bugsplat-breadcrumbs.bsb";
        internal const int HeaderSize = 128;
        internal const int LaneEntrySize = 32;
        internal const int SlotHeaderSize = 40;
        internal const int MaxLanes = 4;
        internal const int MaxSlots = 4096;
        internal const int MinSlotSize = 128;
        internal const int MaxSlotSize = 4096;
        internal const int MaxCategory = 64;
        internal const int MaxTotalSize = 4 * 1024 * 1024;
        internal const int Alignment = 64;

        internal const uint KindBreadcrumbs = 1;
        internal const uint KindLogs = 2;

        internal const byte FlagMessageTruncated = 0x01;
        internal const byte FlagDataDropped = 0x02;

        internal const int LaneWrittenOffset = 20;

        // The committed seq 2k must stay above zero, so a lane stops taking new entries at 2^31 - 1.
        internal const uint MaxEntries = 0x7FFFFFFF;

        internal static readonly Bsb1Lane[] DefaultLanes =
        {
            new Bsb1Lane(KindBreadcrumbs, 128, 2048),
            new Bsb1Lane(KindLogs, 256, 2048)
        };

        private static readonly byte[] Magic = Encoding.ASCII.GetBytes("BSCRUMBS");

        // A slot's CRC (slot bytes 4..7): its committed even seq as 4 little-endian bytes, then slot bytes
        // 8..used. Covering the seq means a raw copy that pairs a slot's old seq with its new contents fails
        // the check, so readers drop the slot.
        public static uint SlotCrc(uint seq, byte[] slot, int offset, int used)
        {
            return Bsr1.Crc32Update(Bsr1.Crc32(seq), slot, offset + 8, used - 8);
        }

        public static int FirstSlotsOffset(int laneCount)
        {
            return Bsr1.AlignUp(HeaderSize + LaneEntrySize * laneCount, Alignment);
        }

        public static int TotalSize(Bsb1Lane[] lanes)
        {
            if (lanes == null || lanes.Length < 1 || lanes.Length > MaxLanes)
            {
                return 0;
            }

            long total = FirstSlotsOffset(lanes.Length);
            foreach (var lane in lanes)
            {
                if (lane.SlotCount < 1 || lane.SlotCount > MaxSlots || lane.SlotSize < MinSlotSize || lane.SlotSize > MaxSlotSize || lane.SlotSize % Alignment != 0)
                {
                    return 0;
                }

                total += (long)lane.SlotCount * lane.SlotSize;
            }

            return total <= MaxTotalSize ? (int)total : 0;
        }

        public static byte[] BuildHeader(Bsb1Lane[] lanes, long sessionStartUs, string sdk, string sdkVersion, byte[] sessionId)
        {
            var totalSize = TotalSize(lanes);
            if (totalSize == 0)
            {
                throw new ArgumentOutOfRangeException(nameof(lanes), "the lanes are outside the format's limits");
            }

            var header = new byte[FirstSlotsOffset(lanes.Length)];
            Buffer.BlockCopy(Magic, 0, header, 0, Magic.Length);
            Bsr1.WriteUInt16(header, 8, 1);
            Bsr1.WriteUInt16(header, 10, 0);
            Bsr1.WriteUInt32(header, 12, HeaderSize);
            Bsr1.WriteUInt32(header, 16, (uint)lanes.Length);
            Bsr1.WriteUInt32(header, 20, HeaderSize);
            Bsr1.WriteUInt32(header, 24, LaneEntrySize);
            Bsr1.WriteUInt32(header, 28, (uint)totalSize);
            Bsr1.WriteInt64(header, 32, sessionStartUs);
            WritePadded(header, 40, sdk);
            WritePadded(header, 56, sdkVersion);
            if (sessionId != null)
            {
                Buffer.BlockCopy(sessionId, 0, header, 72, 16);
            }

            Bsr1.WriteUInt32(header, 124, Bsr1.Crc32(header, 0, 124));

            var offset = FirstSlotsOffset(lanes.Length);
            for (var i = 0; i < lanes.Length; i++)
            {
                var entry = HeaderSize + LaneEntrySize * i;
                Bsr1.WriteUInt32(header, entry, lanes[i].Kind);
                Bsr1.WriteUInt32(header, entry + 4, (uint)lanes[i].SlotCount);
                Bsr1.WriteUInt32(header, entry + 8, (uint)lanes[i].SlotSize);
                Bsr1.WriteUInt32(header, entry + 12, (uint)offset);
                Bsr1.WriteUInt32(header, entry + 16, Bsr1.Crc32(header, entry, 16));
                offset += lanes[i].SlotCount * lanes[i].SlotSize;
            }

            return header;
        }

        private static void WritePadded(byte[] buffer, int offset, string value)
        {
            if (!string.IsNullOrEmpty(value))
            {
                Utf8.Encode(value, buffer, offset, 16, out _);
            }
        }
    }
}
