using BugSplatUnity.Runtime.Breadcrumbs;
using BugSplatUnity.Runtime.Replay;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace BugSplatUnity.RuntimeTests.Breadcrumbs
{
    public sealed class Bsb1Entry
    {
        public int Lane;
        public uint Seq;
        public long TimeUs;
        public long LastTimeUs;
        public uint Repeat;
        public string Level;
        public string Category;
        public string Message;
        public string Data;
        public bool Truncated;
    }

    public sealed class Bsb1ReadResult
    {
        public bool Valid;
        public string Sdk;
        public string SdkVersion;
        public long SessionStartUs;
        public string SessionId;
        public int InvalidSlots;
        public int SkippedLanes;
        public List<Bsb1Entry> Entries = new List<Bsb1Entry>();

        public IEnumerable<Bsb1Entry> LogMessages => Entries.Where(e => e.Category == BreadcrumbStore.LogCategory);
        public IEnumerable<Bsb1Entry> WithoutLogMessages => Entries.Where(e => e.Category != BreadcrumbStore.LogCategory);
    }

    // The reader rule from the format, written independently of the writer.
    public static class Bsb1Reader
    {
        static readonly string[] Levels = { "debug", "info", "warning", "error", "fatal" };

        public static Bsb1ReadResult Read(byte[] blob)
        {
            var result = new Bsb1ReadResult();
            if (blob == null || blob.Length < 128
                || Encoding.ASCII.GetString(blob, 0, 8) != "BSCRUMBS"
                || BitConverter.ToUInt16(blob, 8) != 1
                || BitConverter.ToUInt32(blob, 124) != Bsr1.Crc32(blob, 0, 124))
            {
                return result;
            }

            var headerSize = BitConverter.ToUInt32(blob, 12);
            var laneCount = BitConverter.ToUInt32(blob, 16);
            var tableOffset = BitConverter.ToUInt32(blob, 20);
            var entrySize = BitConverter.ToUInt32(blob, 24);
            if (headerSize < 128 || laneCount < 1 || laneCount > 4 || entrySize < 32 || tableOffset + laneCount * entrySize > blob.Length)
            {
                return result;
            }

            result.Valid = true;
            result.Sdk = Encoding.UTF8.GetString(blob, 40, 16).TrimEnd('\0');
            result.SdkVersion = Encoding.UTF8.GetString(blob, 56, 16).TrimEnd('\0');
            result.SessionStartUs = BitConverter.ToInt64(blob, 32);
            result.SessionId = BitConverter.ToString(blob, 72, 16).Replace("-", "").ToLowerInvariant();

            for (var lane = 0; lane < laneCount; lane++)
            {
                var entry = (int)(tableOffset + lane * entrySize);
                var kind = BitConverter.ToUInt32(blob, entry);
                var count = BitConverter.ToUInt32(blob, entry + 4);
                var size = BitConverter.ToUInt32(blob, entry + 8);
                var offset = BitConverter.ToUInt32(blob, entry + 12);
                if (BitConverter.ToUInt32(blob, entry + 16) != Bsr1.Crc32(blob, entry, 16) || (kind != 1 && kind != 2)
                    || count < 1 || count > 4096 || size < 128 || size > 4096)
                {
                    result.SkippedLanes++;
                    continue;
                }

                for (var index = 0; index < count; index++)
                {
                    var start = (long)offset + index * size;
                    if (start + size > blob.Length)
                    {
                        break;
                    }

                    var s = (int)start;
                    var seq = BitConverter.ToUInt32(blob, s);
                    if (seq == 0)
                    {
                        continue;
                    }

                    var level = blob[s + 28];
                    var flags = blob[s + 29];
                    var repeat = BitConverter.ToUInt32(blob, s + 24);
                    var categoryLength = BitConverter.ToUInt16(blob, s + 30);
                    var messageLength = BitConverter.ToUInt16(blob, s + 32);
                    var dataLength = BitConverter.ToUInt16(blob, s + 34);
                    var used = 40 + categoryLength + messageLength + dataLength;
                    if (seq % 2 != 0 || level > 4 || repeat < 1 || categoryLength > 64 || used > size
                        || Bsb1.SlotCrc(seq, blob, s, used) != BitConverter.ToUInt32(blob, s + 4))
                    {
                        result.InvalidSlots++;
                        continue;
                    }

                    var category = Encoding.UTF8.GetString(blob, s + 40, categoryLength);
                    result.Entries.Add(new Bsb1Entry
                    {
                        Lane = lane,
                        Seq = seq / 2,
                        TimeUs = BitConverter.ToInt64(blob, s + 8),
                        LastTimeUs = BitConverter.ToInt64(blob, s + 16),
                        Repeat = repeat,
                        Level = Levels[level],
                        Category = category.Length == 0 ? "default" : category,
                        Message = Encoding.UTF8.GetString(blob, s + 40 + categoryLength, messageLength),
                        Data = dataLength == 0 ? null : Encoding.UTF8.GetString(blob, s + 40 + categoryLength + messageLength, dataLength),
                        Truncated = (flags & 3) != 0
                    });
                }
            }

            result.Entries = result.Entries
                .OrderBy(e => e.TimeUs)
                .ThenBy(e => e.Lane)
                .ThenBy(e => e.Seq)
                .ToList();
            return result;
        }
    }
}
