using System;
using System.Text;

namespace BugSplatUnity.Runtime.Replay
{
    internal static class Bsr1
    {
        internal const string FileName = "bugsplat-replay.bsr";
        internal const int HeaderSize = 128;
        internal const int DirectoryOffset = 128;
        internal const int DirectoryEntrySize = 32;
        internal const int MaxSlots = 120;
        internal const int MinSlotCapacity = 4 * 1024;
        internal const int MaxSlotCapacity = 1024 * 1024;
        internal const int MaxTotalSize = 16 * 1024 * 1024;
        internal const int DataAlignment = 4096;
        internal const uint ContentTypeJpeg = 1;
        internal const uint FlagInProcess = 1;
        internal const int DataOffsetField = 32;
        internal const int FlagsOffset = 52;
        internal const int HeaderCrcOffset = 124;

        internal static readonly byte[] Magic = Encoding.ASCII.GetBytes("BSREPLAY");

        private static readonly uint[] CrcTable = BuildCrcTable();

        public static int DataOffset(int slotCount)
        {
            return AlignUp(HeaderSize + DirectoryEntrySize * slotCount, DataAlignment);
        }

        public static int TotalSize(int slotCount, int slotCapacity)
        {
            return DataOffset(slotCount) + slotCount * slotCapacity;
        }

        public static int AlignUp(int value, int alignment)
        {
            return (value + alignment - 1) / alignment * alignment;
        }

        public static byte[] BuildHeader(
            int slotCount, int slotCapacity, int intervalMs, int maxWidth, int maxHeight,
            DateTime sessionStartUtc, string sdk, string sdkVersion, Guid sessionId)
        {
            var header = new byte[HeaderSize];
            Buffer.BlockCopy(Magic, 0, header, 0, Magic.Length);
            WriteUInt16(header, 8, 1);
            WriteUInt16(header, 10, 0);
            WriteUInt32(header, 12, HeaderSize);
            WriteUInt32(header, 16, (uint)slotCount);
            WriteUInt32(header, 20, (uint)slotCapacity);
            WriteUInt32(header, 24, DirectoryOffset);
            WriteUInt32(header, 28, DirectoryEntrySize);
            WriteUInt32(header, DataOffsetField, (uint)DataOffset(slotCount));
            WriteUInt32(header, 36, (uint)TotalSize(slotCount, slotCapacity));
            WriteUInt32(header, 40, ContentTypeJpeg);
            WriteUInt32(header, 44, (uint)intervalMs);
            WriteUInt16(header, 48, (ushort)Math.Min(maxWidth, ushort.MaxValue));
            WriteUInt16(header, 50, (ushort)Math.Min(maxHeight, ushort.MaxValue));
            WriteUInt32(header, FlagsOffset, 0);
            WriteInt64(header, 56, ToUnixMicroseconds(sessionStartUtc));
            WriteAscii(header, 64, sdk, 16);
            WriteAscii(header, 80, sdkVersion, 16);
            Buffer.BlockCopy(UuidBytes(sessionId), 0, header, 96, 16);
            SealHeader(header);
            return header;
        }

        public static void SealHeader(byte[] blob)
        {
            WriteUInt32(blob, HeaderCrcOffset, Crc32(blob, 0, HeaderCrcOffset));
        }

        public static long ToUnixMicroseconds(DateTime timestamp)
        {
            return (timestamp.ToUniversalTime().Ticks - DateTime.UnixEpoch.Ticks) / 10;
        }

        // RFC 4122 byte order; Guid.ToByteArray swaps the first three fields.
        public static byte[] UuidBytes(Guid id)
        {
            var bytes = id.ToByteArray();
            Array.Reverse(bytes, 0, 4);
            Array.Reverse(bytes, 4, 2);
            Array.Reverse(bytes, 6, 2);
            return bytes;
        }

        public static uint Crc32(byte[] data, int offset, int length)
        {
            var crc = 0xFFFFFFFFu;
            for (var i = offset; i < offset + length; i++)
            {
                crc = CrcTable[(crc ^ data[i]) & 0xFF] ^ (crc >> 8);
            }

            return crc ^ 0xFFFFFFFFu;
        }

        public static void WriteUInt16(byte[] buffer, int offset, ushort value)
        {
            buffer[offset] = (byte)value;
            buffer[offset + 1] = (byte)(value >> 8);
        }

        public static void WriteUInt32(byte[] buffer, int offset, uint value)
        {
            buffer[offset] = (byte)value;
            buffer[offset + 1] = (byte)(value >> 8);
            buffer[offset + 2] = (byte)(value >> 16);
            buffer[offset + 3] = (byte)(value >> 24);
        }

        public static void WriteInt64(byte[] buffer, int offset, long value)
        {
            WriteUInt32(buffer, offset, (uint)value);
            WriteUInt32(buffer, offset + 4, (uint)(value >> 32));
        }

        private static void WriteAscii(byte[] buffer, int offset, string value, int length)
        {
            if (string.IsNullOrEmpty(value))
            {
                return;
            }

            var bytes = Encoding.UTF8.GetBytes(value);
            Buffer.BlockCopy(bytes, 0, buffer, offset, Math.Min(bytes.Length, length - 1));
        }

        private static uint[] BuildCrcTable()
        {
            var table = new uint[256];
            for (uint n = 0; n < 256; n++)
            {
                var c = n;
                for (var k = 0; k < 8; k++)
                {
                    c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
                }

                table[n] = c;
            }

            return table;
        }
    }
}
