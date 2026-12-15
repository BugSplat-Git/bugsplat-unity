using BugSplatUnity.Runtime.Replay;
using NUnit.Framework;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace BugSplatUnity.RuntimeTests.Replay
{
    public class ReplayRingTests
    {
        const int Capacity = 4096;

        static readonly DateTime SessionStart = new DateTime(2026, 12, 5, 14, 3, 0, DateTimeKind.Utc);

        string directory;

        [SetUp]
        public void SetUp()
        {
            directory = Path.Combine(Path.GetTempPath(), "bugsplat-replay-tests", Guid.NewGuid().ToString("N"));
        }

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, true);
            }
        }

        static ReplayRing Ring(int slots = 3, int capacity = Capacity)
        {
            return new ReplayRing(slots, capacity, 1000, 640, 640, Bsr1.ToUnixMicroseconds(SessionStart), Guid.Parse("00112233-4455-6677-8899-aabbccddeeff"), "unity", "1.2.3");
        }

        static byte[] Frame(int id, int length = 5)
        {
            var bytes = Enumerable.Repeat((byte)id, length).ToArray();
            bytes[0] = 0xFF;
            bytes[1] = 0xD8;
            return bytes;
        }

        static long At(int second)
        {
            return Bsr1.ToUnixMicroseconds(SessionStart.AddSeconds(second));
        }

        static byte[] Raw(ReplayRing ring)
        {
            var bytes = new byte[ring.Size];
            Marshal.Copy(ring.Pointer, bytes, 0, ring.Size);
            return bytes;
        }

        static int Entry(int slot) => 128 + 32 * slot;

        [Test]
        public void Crc32_ShouldMatchTheZipCheckValue()
        {
            var data = Encoding.ASCII.GetBytes("123456789");

            Assert.AreEqual(0xCBF43926u, Bsr1.Crc32(data, 0, data.Length));
        }

        [TestCase(1, 4096)]
        [TestCase(20, 4096)]
        [TestCase(120, 4096)]
        public void DataOffset_ShouldBeThe4KiBAlignedEndOfTheDirectory(int slots, int expected)
        {
            Assert.AreEqual(expected, Bsr1.DataOffset(slots));
        }

        [Test]
        public void Constructor_ShouldWriteTheHeaderIntoAlignedNativeMemory()
        {
            var sut = Ring(20, 96 * 1024);
            var raw = Raw(sut);

            Assert.AreEqual(0, sut.Pointer.ToInt64() % 4096);
            Assert.AreEqual(4096 + 20 * 96 * 1024, sut.Size);
            Assert.AreEqual("BSREPLAY", Encoding.ASCII.GetString(raw, 0, 8));
            Assert.AreEqual(1, BitConverter.ToUInt16(raw, 8));
            Assert.AreEqual(0, BitConverter.ToUInt16(raw, 10));
            Assert.AreEqual(128u, BitConverter.ToUInt32(raw, 12));
            Assert.AreEqual(20u, BitConverter.ToUInt32(raw, 16));
            Assert.AreEqual(96u * 1024, BitConverter.ToUInt32(raw, 20));
            Assert.AreEqual(128u, BitConverter.ToUInt32(raw, 24));
            Assert.AreEqual(32u, BitConverter.ToUInt32(raw, 28));
            Assert.AreEqual(4096u, BitConverter.ToUInt32(raw, 32));
            Assert.AreEqual((uint)sut.Size, BitConverter.ToUInt32(raw, 36));
            Assert.AreEqual(1u, BitConverter.ToUInt32(raw, 40));
            Assert.AreEqual(1000u, BitConverter.ToUInt32(raw, 44));
            Assert.AreEqual(640, BitConverter.ToUInt16(raw, 48));
            Assert.AreEqual(640, BitConverter.ToUInt16(raw, 50));
            Assert.AreEqual(0u, BitConverter.ToUInt32(raw, 52));
            Assert.AreEqual(1796479380000000L, BitConverter.ToInt64(raw, 56));
            Assert.AreEqual("unity\0\0\0\0\0\0\0\0\0\0\0", Encoding.UTF8.GetString(raw, 64, 16));
            Assert.AreEqual("1.2.3", Encoding.UTF8.GetString(raw, 80, 16).TrimEnd('\0'));
            CollectionAssert.AreEqual(new byte[] { 0x00, 0x11, 0x22, 0x33, 0x44, 0x55, 0x66, 0x77, 0x88, 0x99, 0xaa, 0xbb, 0xcc, 0xdd, 0xee, 0xff }, raw.Skip(96).Take(16).ToArray());
            Assert.AreEqual(Bsr1.Crc32(raw, 0, 124), BitConverter.ToUInt32(raw, 124));
            Assert.True(raw.Skip(128).All(b => b == 0));
        }

        [TestCase(0, Capacity)]
        [TestCase(121, Capacity)]
        [TestCase(1, 2048)]
        [TestCase(1, Capacity + 1)]
        [TestCase(1, 2 * 1024 * 1024)]
        [TestCase(20, 1024 * 1024)]
        public void Constructor_ShouldRejectSizesOutsideTheFormatsLimits(int slots, int capacity)
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => Ring(slots, capacity));
        }

        [Test]
        public void Read_WhenEmpty_ShouldBeAReplayWithNoFrames()
        {
            var result = Bsr1Reader.Read(Raw(Ring()));

            Assert.True(result.IsReplay);
            Assert.AreEqual("unity", result.Sdk);
            Assert.IsEmpty(result.Frames);
            Assert.AreEqual(0, result.InvalidSlots);
        }

        [Test]
        public void Write_ShouldCommitTheFrameWithAnEvenSeqAndItsDirectoryEntry()
        {
            var sut = Ring();
            var jpeg = Frame(7, 100);

            Assert.True(sut.Write(jpeg, 640, 360, At(1)));

            var raw = Raw(sut);
            Assert.AreEqual(2u, BitConverter.ToUInt32(raw, Entry(0)));
            Assert.AreEqual(100u, BitConverter.ToUInt32(raw, Entry(0) + 4));
            Assert.AreEqual(Bsr1.EntryCrc(raw, Entry(0), raw, 4096, 100), BitConverter.ToUInt32(raw, Entry(0) + 8));
            Assert.AreEqual(640, BitConverter.ToUInt16(raw, Entry(0) + 12));
            Assert.AreEqual(360, BitConverter.ToUInt16(raw, Entry(0) + 14));
            Assert.AreEqual(1796479381000000L, BitConverter.ToInt64(raw, Entry(0) + 16));
            Assert.AreEqual(0ul, BitConverter.ToUInt64(raw, Entry(0) + 24));
            CollectionAssert.AreEqual(jpeg, raw.Skip(4096).Take(100).ToArray());
            Assert.AreEqual(1, sut.FramesWritten);
        }

        [Test]
        public void Write_WhenRingWraps_ShouldReuseTheOldestSlotAndReadOldestFirst()
        {
            var sut = Ring(3);

            for (var k = 1; k <= 5; k++)
            {
                sut.Write(Frame(k), 4, 2, At(k));
            }

            var raw = Raw(sut);
            CollectionAssert.AreEqual(new uint[] { 8, 10, 6 }, new[] { 0, 1, 2 }.Select(i => BitConverter.ToUInt32(raw, Entry(i))).ToArray());

            var frames = Bsr1Reader.Read(raw).Frames;
            CollectionAssert.AreEqual(new[] { 3, 4, 5 }, frames.Select(f => (int)f.Payload[2]).ToArray());
            CollectionAssert.AreEqual(new[] { 2, 0, 1 }, frames.Select(f => f.Slot).ToArray());
            CollectionAssert.AreEqual(new[] { At(3), At(4), At(5) }, frames.Select(f => f.CaptureTimeUs).ToArray());
        }

        [Test]
        public void Write_WhenAShorterFrameReplacesALongerOne_ShouldZeroTheStaleTail()
        {
            var sut = Ring(1);
            sut.Write(Frame(1, 3000), 4, 2, At(1));

            sut.Write(Frame(2, 10), 4, 2, At(2));

            var slot = Raw(sut).Skip(4096).Take(Capacity).ToArray();
            CollectionAssert.AreEqual(Frame(2, 10), slot.Take(10).ToArray());
            Assert.True(slot.Skip(10).All(b => b == 0));
        }

        [Test]
        public void Write_WhenTheFrameIsLargerThanASlot_ShouldDropItAndLeaveTheRingUntouched()
        {
            var sut = Ring(2);
            sut.Write(Frame(1), 4, 2, At(1));
            var before = Raw(sut);

            Assert.False(sut.Write(Frame(2, Capacity + 1), 4, 2, At(2)));

            CollectionAssert.AreEqual(before, Raw(sut));
            Assert.AreEqual(1, sut.FramesWritten);
            sut.Write(Frame(3), 4, 2, At(3));
            Assert.AreEqual(4u, BitConverter.ToUInt32(Raw(sut), Entry(1)));
        }

        [Test]
        public void EncodeToFit_ShouldEncodeAgainAtLowerQualityOnceThenGiveUp()
        {
            var qualities = new List<int>();

            var fits = ReplaySettings.EncodeToFit(q => { qualities.Add(q); return new byte[q == ReplaySettings.JpegQuality ? 200 : 50]; }, 100);
            var tooBig = ReplaySettings.EncodeToFit(q => new byte[200], 100);
            var firstTry = ReplaySettings.EncodeToFit(q => new byte[80], 100);

            Assert.AreEqual(50, fits.Length);
            CollectionAssert.AreEqual(new[] { ReplaySettings.JpegQuality, ReplaySettings.FallbackJpegQuality }, qualities);
            Assert.IsNull(tooBig);
            Assert.AreEqual(80, firstTry.Length);
        }

        [Test]
        public void Snapshot_ShouldCopyTheBlobAndMarkItInProcessWithAValidHeader()
        {
            var sut = Ring();
            sut.Write(Frame(1), 4, 2, At(1));
            sut.Write(Frame(2), 4, 2, At(2));

            var snapshot = sut.Snapshot();
            var result = Bsr1Reader.Read(snapshot);

            Assert.AreEqual(sut.Size, snapshot.Length);
            Assert.True(result.IsReplay);
            Assert.AreEqual(1u, result.Flags);
            Assert.AreEqual(2, result.Frames.Count);
            Assert.AreEqual(0u, BitConverter.ToUInt32(Raw(sut), 52));
        }

        [Test]
        public void Read_ShouldSkipATornSlotAndABadCrcAndCountThem()
        {
            var sut = Ring(3);
            for (var k = 1; k <= 3; k++)
            {
                sut.Write(Frame(k), 4, 2, At(k));
            }

            var blob = sut.Snapshot(false);
            Bsr1.WriteUInt32(blob, Entry(0), 7);
            blob[4096 + Capacity + 3] ^= 0xFF;
            var result = Bsr1Reader.Read(blob);

            CollectionAssert.AreEqual(new[] { 3 }, result.Frames.Select(f => (int)f.Payload[2]).ToArray());
            Assert.AreEqual(2, result.InvalidSlots);
        }

        [Test]
        public void Read_WhenACopyHoldsASlotsOldSeqNextToItsNewFrame_ShouldDropTheSlot()
        {
            var sut = Ring(3);
            for (var k = 1; k <= 3; k++)
            {
                sut.Write(Frame(k, 100), 4, 2, At(k));
            }

            var before = Raw(sut);
            sut.Write(Frame(4, 120), 4, 2, At(4));
            var torn = Raw(sut);
            Buffer.BlockCopy(before, Entry(0), torn, Entry(0), 4); // frame 4 replaced frame 1 in slot 0
            var result = Bsr1Reader.Read(torn);

            Assert.AreEqual(1, result.InvalidSlots);
            CollectionAssert.AreEqual(new uint[] { 4, 6 }, result.Frames.Select(f => f.Seq).ToArray());

            // The metadata outside the payload is covered too.
            torn = Raw(sut);
            torn[Entry(0) + 16] ^= 1; // capture time of frame 4
            Assert.AreEqual(1, Bsr1Reader.Read(torn).InvalidSlots);
        }

        [Test]
        public void Read_WhenTheHeaderIsDamaged_ShouldNotBeAReplay()
        {
            var sut = Ring();
            var badCrc = sut.Snapshot(false);
            badCrc[44] ^= 1;
            var badMajor = sut.Snapshot(false);
            Bsr1.WriteUInt16(badMajor, 8, 2);
            Bsr1.SealHeader(badMajor);

            Assert.False(Bsr1Reader.Read(badCrc).IsReplay);
            Assert.False(Bsr1Reader.Read(badMajor).IsReplay);
            Assert.False(Bsr1Reader.Read(sut.Snapshot(false).Take(127).ToArray()).IsReplay);
        }

        [Test]
        public void Read_WhenTruncated_ShouldReturnTheSlotsThatAreFullyPresent()
        {
            var sut = Ring(3);
            for (var k = 1; k <= 3; k++)
            {
                sut.Write(Frame(k, 100), 4, 2, At(k));
            }

            var result = Bsr1Reader.Read(sut.Snapshot(false).Take(4096 + Capacity + 50).ToArray());

            CollectionAssert.AreEqual(new[] { 1 }, result.Frames.Select(f => (int)f.Payload[2]).ToArray());
            Assert.AreEqual(2, result.InvalidSlots);
        }

        [Test]
        public void RawCopiesTakenWhileWriting_ShouldOnlyEverYieldCommittedFrames()
        {
            var sut = Ring(4);
            var stop = 0;
            using var firstWrite = new ManualResetEventSlim();
            var writer = Task.Run(() =>
            {
                for (var k = 1; Volatile.Read(ref stop) == 0; k++)
                {
                    sut.Write(Frame(k % 251, 1000 + k % 3000), 4, 2, At(k % 60));
                    firstWrite.Set();
                }
            });

            var frames = 0;
            try
            {
                Assert.True(firstWrite.Wait(TimeSpan.FromSeconds(10)), "the writer committed a frame");
                for (var i = 0; i < 300; i++)
                {
                    foreach (var frame in Bsr1Reader.Read(Raw(sut)).Frames)
                    {
                        // The CRC covers the seq, so a frame that reads back is the one written under that seq.
                        var k = (int)(frame.Seq / 2);
                        CollectionAssert.AreEqual(Frame(k % 251, 1000 + k % 3000), frame.Payload);
                        frames++;
                    }
                }
            }
            finally
            {
                Volatile.Write(ref stop, 1);
                writer.Wait();
            }

            Assert.Greater(frames, 0);
        }

        [Test]
        public void FileSink_ShouldMirrorTheBlobInOneFileFrameByFrame()
        {
            var sut = Ring(3);
            sut.Write(Frame(1, 3000), 4, 2, At(1));
            var path = Path.Combine(directory, Bsr1.FileName);

            sut.SetSink(new ReplayFileSink(path));
            CollectionAssert.AreEqual(Raw(sut), File.ReadAllBytes(path));

            for (var k = 2; k <= 5; k++)
            {
                sut.Write(Frame(k, 10 * k), 4, 2, At(k));
                CollectionAssert.AreEqual(Raw(sut), File.ReadAllBytes(path));
            }

            CollectionAssert.AreEqual(new[] { Bsr1.FileName }, Directory.GetFiles(directory).Select(Path.GetFileName).ToArray());
        }

        [Test]
        public void FileSink_ShouldReplaceThePreviousRunsFileOnAttach()
        {
            Directory.CreateDirectory(directory);
            var path = Path.Combine(directory, Bsr1.FileName);
            var previous = Ring(5);
            previous.Write(Frame(9), 4, 2, At(1));
            File.WriteAllBytes(path, previous.Snapshot(false).Concat(new byte[50000]).ToArray());

            var sut = Ring(3);
            sut.SetSink(new ReplayFileSink(path));

            var result = Bsr1Reader.Read(File.ReadAllBytes(path));
            Assert.AreEqual(sut.Size, new FileInfo(path).Length);
            Assert.AreEqual(3u, result.SlotCount);
            Assert.IsEmpty(result.Frames);
        }

        [Test]
        public void MemorySink_ShouldRegisterTheBlobUnderTheReportFileName()
        {
            var sut = Ring();
            string name = null;
            var registered = (IntPtr.Zero, 0);

            sut.SetSink(new ReplayMemorySink((fileName, data, size) =>
            {
                name = fileName;
                registered = (data, size);
                return true;
            }));

            Assert.AreEqual("bugsplat-replay.bsr", name);
            Assert.AreEqual((sut.Pointer, sut.Size), registered);
            Assert.Throws<InvalidOperationException>(() => sut.SetSink(new ReplayMemorySink((f, d, s) => false)));
        }

        [Test]
        public void Settings_ShouldClampToTheFormatsLimits()
        {
            var tiny = new ReplaySettings(10, 0, 1, 1);
            var huge = new ReplaySettings(1000, 500, 4096, 99999);
            var defaults = new ReplaySettings(1000, 20, 96, 640);

            Assert.AreEqual(ReplaySettings.MinIntervalMs, tiny.IntervalMs);
            Assert.AreEqual(1, tiny.FrameCount);
            Assert.AreEqual(4096, tiny.SlotCapacity);
            Assert.AreEqual(ReplaySettings.MinMaxSize, tiny.MaxSize);
            Assert.AreEqual(1024 * 1024, huge.SlotCapacity);
            Assert.AreEqual(ReplaySettings.MaxFrameCountWithin(ReplaySettings.MaxTotalSize, 1024 * 1024), huge.FrameCount);
            Assert.LessOrEqual(Bsr1.TotalSize(huge.FrameCount, huge.SlotCapacity), ReplaySettings.MaxTotalSize);
            Assert.AreEqual(ReplaySettings.MaxMaxSize, huge.MaxSize);
            Assert.AreEqual(20, defaults.FrameCount);
            Assert.AreEqual(96 * 1024, defaults.SlotCapacity);
            Assert.AreEqual(ReplaySettings.MaxFrameCountWithin(ReplaySettings.MaxTotalSize, 96 * 1024), new ReplaySettings(1000, 500, 96, 640).FrameCount);
        }

        [TestCase(16 * 1024 * 1024, 1024 * 1024, 15)]
        [TestCase(10 * 1024 * 1024, 1024 * 1024, 9)]
        [TestCase(16 * 1024 * 1024, 96 * 1024, 120)]
        [TestCase(10 * 1024 * 1024, 96 * 1024, 106)]
        public void MaxFrameCountWithin_ShouldKeepTheBlobWithinTheLimit(int totalSize, int slotCapacity, int expected)
        {
            Assert.AreEqual(expected, ReplaySettings.MaxFrameCountWithin(totalSize, slotCapacity));
        }

        [TestCase(1920, 1080, 640, 640, 360)]
        [TestCase(1080, 2400, 640, 288, 640)]
        [TestCase(320, 200, 640, 320, 200)]
        [TestCase(0, 1080, 640, 0, 0)]
        public void ScaleToFit_ShouldKeepAspectWithLongEdgeAtMostMaxSize(int width, int height, int maxSize, int expectedWidth, int expectedHeight)
        {
            var (scaledWidth, scaledHeight) = ReplaySettings.ScaleToFit(width, height, maxSize);

            Assert.AreEqual(expectedWidth, scaledWidth);
            Assert.AreEqual(expectedHeight, scaledHeight);
        }
    }
}
