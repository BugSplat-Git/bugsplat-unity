using BugSplatUnity.Runtime.Breadcrumbs;
using BugSplatUnity.Runtime.Replay;
using NUnit.Framework;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine.TestTools.Constraints;
using Is = UnityEngine.TestTools.Constraints.Is;

namespace BugSplatUnity.RuntimeTests.Breadcrumbs
{
    public class BreadcrumbBufferTests
    {
        const long T0 = 1796650000000000L;
        const byte Info = 1, Warning = 2;

        string directory;
        long now;

        [SetUp]
        public void SetUp()
        {
            directory = Path.Combine(Path.GetTempPath(), "bugsplat-breadcrumb-tests", Guid.NewGuid().ToString("N"));
            now = T0;
        }

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, true);
            }
        }

        BreadcrumbBuffer Buffer(int slots = 16, int size = 256)
        {
            return new BreadcrumbBuffer(new[] { new Bsb1Lane(Bsb1.KindBreadcrumbs, slots, size) }, T0, Guid.NewGuid(), "unity", "1.2.3", () => now);
        }

        static byte[] Raw(BreadcrumbBuffer buffer)
        {
            var bytes = new byte[buffer.Size];
            Marshal.Copy(buffer.Pointer, bytes, 0, buffer.Size);
            return bytes;
        }

        [Test]
        public void Constructor_ShouldAllocateA64ByteAlignedBlobWithTheDefaultLanes()
        {
            var sut = new BreadcrumbBuffer(Bsb1.DefaultLanes, T0, Guid.NewGuid(), "unity", "1.2.3", () => T0);

            Assert.AreEqual(0, sut.Pointer.ToInt64() % 64);
            Assert.AreEqual(524480, sut.Size);
            var result = Bsb1Reader.Read(Raw(sut));
            Assert.True(result.Valid);
            Assert.AreEqual("unity", result.Sdk);
            Assert.AreEqual("1.2.3", result.SdkVersion);
            Assert.AreEqual(T0, result.SessionStartUs);
            Assert.IsEmpty(result.Entries);
        }

        [Test]
        public void Constructor_ShouldRejectLanesOutsideTheFormatsLimits()
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => new BreadcrumbBuffer(new[] { new Bsb1Lane(1, 0, 128) }, T0, Guid.Empty, "unity", "", () => 0));
            Assert.Throws<ArgumentOutOfRangeException>(() => new BreadcrumbBuffer(new[] { new Bsb1Lane(1, 4, 100) }, T0, Guid.Empty, "unity", "", () => 0));
            Assert.Throws<ArgumentOutOfRangeException>(() => new BreadcrumbBuffer(new[] { new Bsb1Lane(1, 4096, 4096) }, T0, Guid.Empty, "unity", "", () => 0));
        }

        [Test]
        public void Add_ShouldStampTheEntryWithTheClock()
        {
            var sut = Buffer();
            now = T0 + 1234;

            Assert.AreEqual(BreadcrumbWrite.Added, sut.Add(0, Info, "ui", "Clicked Play", null, true));

            var entry = Bsb1Reader.Read(Raw(sut)).Entries.Single();
            Assert.AreEqual(T0 + 1234, entry.TimeUs);
            Assert.AreEqual(T0 + 1234, entry.LastTimeUs);
            Assert.AreEqual(1u, entry.Seq);
            Assert.AreEqual("ui", entry.Category);
            Assert.AreEqual("Clicked Play", entry.Message);
            Assert.AreEqual("info", entry.Level);
        }

        [Test]
        public void Add_ShouldStoreDataAsACompactJsonObjectWithEscapes()
        {
            var sut = Buffer();
            var data = new Dictionary<string, string> { { "sku", "gems_100" }, { "quote", "a \"b\" \\ c\n\u0001" }, { "empty", null } };

            sut.Add(0, Info, "store", "Purchase started", data, true);

            Assert.AreEqual("{\"sku\":\"gems_100\",\"quote\":\"a \\\"b\\\" \\\\ c\\n\\u0001\",\"empty\":\"\"}", Bsb1Reader.Read(Raw(sut)).Entries.Single().Data);
        }

        [Test]
        public void Add_ShouldTreatEmptyDataAsNone()
        {
            var sut = Buffer();

            sut.Add(0, Info, "ui", "Nothing extra", new Dictionary<string, string>(), true);

            var entry = Bsb1Reader.Read(Raw(sut)).Entries.Single();
            Assert.IsNull(entry.Data);
            Assert.False(entry.Truncated);
        }

        [Test]
        public void Add_ShouldDropDataThatDoesNotFitWholeAndKeepTheMessage()
        {
            var sut = Buffer(size: 128);

            sut.Add(0, Info, "ui", "Short", new Dictionary<string, string> { { "text", new string('x', 200) } }, true);

            var entry = Bsb1Reader.Read(Raw(sut)).Entries.Single();
            Assert.AreEqual("Short", entry.Message);
            Assert.IsNull(entry.Data);
            Assert.True(entry.Truncated);
        }

        [Test]
        public void Add_ShouldCutALongMessageAtACharacterBoundary()
        {
            var sut = Buffer(size: 128);

            sut.Add(0, Info, "", string.Concat(Enumerable.Repeat("\U0001F600", 30)), null, true);

            var entry = Bsb1Reader.Read(Raw(sut)).Entries.Single();
            Assert.AreEqual(string.Concat(Enumerable.Repeat("\U0001F600", 22)), entry.Message);
            Assert.True(entry.Truncated);
        }

        [Test]
        public void Add_ShouldFoldAnEntryThatRepeatsTheLatestOne()
        {
            var sut = Buffer();

            for (var frame = 0; frame < 500; frame++)
            {
                now = T0 + frame * 16000L;
                sut.Add(0, Warning, "log", "Shader not found", null, true);
            }

            var entry = Bsb1Reader.Read(Raw(sut)).Entries.Single();
            Assert.AreEqual(500u, entry.Repeat);
            Assert.AreEqual(T0, entry.TimeUs);
            Assert.AreEqual(T0 + 499 * 16000L, entry.LastTimeUs);
            Assert.AreEqual(1u, sut.Written(0));
        }

        [Test]
        public void Add_ShouldSaturateAFoldedRepeatCount()
        {
            var sut = Buffer();
            sut.Add(0, Info, "ui", "Clicked", null, true);
            sut.SeedLastRepeatForTests(0, 0xFFFFFFFEu);

            for (var i = 0; i < 3; i++)
            {
                now = T0 + (i + 1) * 1000L;
                Assert.AreEqual(BreadcrumbWrite.Folded, sut.Add(0, Info, "ui", "Clicked", null, true));
            }

            var entry = Bsb1Reader.Read(Raw(sut)).Entries.Single();
            Assert.AreEqual(0xFFFFFFFFu, entry.Repeat);
            Assert.AreEqual(T0 + 3000L, entry.LastTimeUs);
        }

        [Test]
        public void Add_ShouldStopBeforeTheSequenceWraps()
        {
            var sut = Buffer(4, 128);
            sut.SeedWrittenForTests(0, Bsb1.MaxEntries - 1);

            Assert.AreEqual(BreadcrumbWrite.Added, sut.Add(0, Info, "ui", "Last", null, true));
            var before = Raw(sut);
            Assert.AreEqual(BreadcrumbWrite.Full, sut.Add(0, Info, "ui", "Next", null, true));
            Assert.AreEqual(BreadcrumbWrite.Full, sut.Add(0, Info, "ui", "Last", null, false));
            CollectionAssert.AreEqual(before, Raw(sut));
            Assert.AreEqual(BreadcrumbWrite.Folded, sut.Add(0, Info, "ui", "Last", null, true));

            var entry = Bsb1Reader.Read(Raw(sut)).Entries.Single();
            Assert.AreEqual(Bsb1.MaxEntries, entry.Seq);
            Assert.AreEqual(2u, entry.Repeat);
            Assert.AreEqual(Bsb1.MaxEntries, sut.Written(0));
        }

        [Test]
        public void Add_ShouldNotFoldEntriesThatDifferInLevelOrData()
        {
            var sut = Buffer();

            sut.Add(0, Info, "ui", "Clicked", null, true);
            sut.Add(0, Warning, "ui", "Clicked", null, true);
            sut.Add(0, Warning, "ui", "Clicked", new Dictionary<string, string> { { "id", "1" } }, true);
            sut.Add(0, Warning, "ui", "Clicked", new Dictionary<string, string> { { "id", "2" } }, true);
            sut.Add(0, Warning, "ui", "Clicked", new Dictionary<string, string> { { "id", "2" } }, false);

            Assert.AreEqual(5, Bsb1Reader.Read(Raw(sut)).Entries.Count);
        }

        [Test]
        public void Add_ShouldNotFoldEntriesThatWereCut()
        {
            var sut = Buffer(size: 128);
            var prefix = new string('x', 200);

            sut.Add(0, Warning, "log", prefix + " first", null, true);
            sut.Add(0, Warning, "log", prefix + " second", null, true);

            var entries = Bsb1Reader.Read(Raw(sut)).Entries;
            Assert.AreEqual(2, entries.Count);
            Assert.True(entries.All(e => e.Truncated && e.Repeat == 1));
        }

        [Test]
        public void Add_ShouldNotFoldEntriesWhoseCategoriesWereCut()
        {
            var sut = Buffer();
            var prefix = new string('c', 64);

            sut.Add(0, Info, prefix + "A", "Clicked", null, true);
            sut.Add(0, Info, prefix + "B", "Clicked", null, true);

            Assert.AreEqual(2, Bsb1Reader.Read(Raw(sut)).Entries.Count);
        }

        [Test]
        public void Add_ShouldNotFoldAWholeEntryIntoACutOne()
        {
            var sut = Buffer();
            var category = new string('c', 64);

            sut.Add(0, Info, category + "A", "Clicked", null, true);
            sut.Add(0, Info, category, "Clicked", null, true);

            Assert.AreEqual(2, Bsb1Reader.Read(Raw(sut)).Entries.Count);
        }

        [Test]
        public void Add_ShouldKeepTheLatestEntriesWhenALaneWraps()
        {
            var sut = Buffer(slots: 4);

            for (var i = 1; i <= 10; i++)
            {
                sut.Add(0, Info, "default", $"Checkpoint {i}", null, true);
            }

            CollectionAssert.AreEqual(new[] { "Checkpoint 7", "Checkpoint 8", "Checkpoint 9", "Checkpoint 10" },
                Bsb1Reader.Read(Raw(sut)).Entries.Select(e => e.Message).ToArray());
        }

        // A raw copy taken while a slot is rewritten can hold the slot's old committed seq next to its new
        // contents and CRC. The CRC covers the seq, so the reader drops that slot rather than misplace it.
        [Test]
        public void Read_WhenACopyHoldsASlotsOldSeqNextToItsNewEntry_ShouldDropTheSlot()
        {
            var sut = Buffer(slots: 4);
            for (var i = 1; i <= 4; i++)
            {
                sut.Add(0, Info, "default", $"Checkpoint {i}", null, true);
            }

            var before = Raw(sut);
            sut.Add(0, Info, "default", "Checkpoint 5", null, true);
            var torn = Raw(sut);
            var slot = (int)BitConverter.ToUInt32(torn, 128 + 12); // checkpoint 5 replaced checkpoint 1 in slot 0
            Assert.AreEqual(10u, BitConverter.ToUInt32(torn, slot));
            System.Buffer.BlockCopy(before, slot, torn, slot, 4);

            var result = Bsb1Reader.Read(torn);
            Assert.AreEqual(1, result.InvalidSlots);
            CollectionAssert.AreEqual(
                new[] { "Checkpoint 2", "Checkpoint 3", "Checkpoint 4" },
                result.Entries.Select(e => e.Message).ToArray());

            // A fold keeps the seq, so a copy taken during one can mix the old repeat count with the new CRC.
            var unfolded = Raw(sut);
            Assert.AreEqual(BreadcrumbWrite.Folded, sut.Add(0, Info, "default", "Checkpoint 5", null, true));
            var folded = Raw(sut);
            torn = unfolded;
            System.Buffer.BlockCopy(folded, slot + 4, torn, slot + 4, 4);
            result = Bsb1Reader.Read(torn);
            Assert.AreEqual(1, result.InvalidSlots);
            Assert.AreEqual(3, result.Entries.Count);
        }

        [Test]
        public void Add_FromManyThreads_ShouldOnlyEverLeaveValidEntriesForALockFreeReader()
        {
            var sut = Buffer(slots: 32);
            var stop = 0;
            var tornCopies = 0;
            var reader = Task.Run(() =>
            {
                var copy = new byte[sut.Size];
                while (Volatile.Read(ref stop) == 0)
                {
                    Marshal.Copy(sut.Pointer, copy, 0, sut.Size);
                    var result = Bsb1Reader.Read(copy);
                    Assert.True(result.Valid);
                    foreach (var entry in result.Entries)
                    {
                        StringAssert.StartsWith("thread ", entry.Message);
                    }

                    tornCopies += result.InvalidSlots;
                }
            });

            var writers = Enumerable.Range(0, 8).Select(t => Task.Run(() =>
            {
                for (var i = 0; i < 2000; i++)
                {
                    sut.Add(0, Info, "default", $"thread {t} entry {i}", null, true);
                }
            })).ToArray();

            Task.WaitAll(writers);
            Volatile.Write(ref stop, 1);
            reader.Wait();

            var final = Bsb1Reader.Read(sut.Snapshot());
            Assert.AreEqual(0, final.InvalidSlots);
            Assert.AreEqual(32, final.Entries.Count);
            Assert.AreEqual(16000u, sut.Written(0));
            UnityEngine.Debug.Log($"Breadcrumb buffer: {tornCopies} slots were skipped as torn across the lock-free copies.");
        }

        [Test]
        public void FileSink_ShouldMapTheFileAndKeepItInStep()
        {
            var sut = Buffer();
            sut.Add(0, Info, "default", "Before the file", null, true);
            var path = Path.Combine(directory, Bsb1.FileName);
            Directory.CreateDirectory(directory);
            File.WriteAllBytes(path, new byte[] { 1, 2, 3 });
            var sink = new BreadcrumbFileSink(path);

            sink.Open(sut.Size);
            sut.SetSink(sink);
            sut.Add(0, Info, "default", "After the file", null, true);
            sut.Add(0, Warning, "log", "Repeated", null, true);
            sut.Add(0, Warning, "log", "Repeated", null, true);

            Assert.True(sink.Mapped);
            var onDisk = ReadShared(path);
            Assert.AreEqual(sut.Size, onDisk.Length);
            var result = Bsb1Reader.Read(onDisk);
            CollectionAssert.AreEqual(new[] { "Before the file", "After the file", "Repeated" }, result.Entries.Select(e => e.Message).ToArray());
            Assert.AreEqual(2u, result.LogMessages.Single().Repeat);
            Assert.AreEqual(0, result.InvalidSlots);
            Assert.AreEqual((int)sut.Written(0), BitConverter.ToInt32(onDisk, Bsb1.HeaderSize + Bsb1.LaneWrittenOffset), "the written count");
        }

        [Test]
        public void FileSink_WhenItCannotMap_ShouldWriteTheFileFromABackgroundThread()
        {
            var sut = Buffer();
            var path = Path.Combine(directory, Bsb1.FileName);
            var sink = new BreadcrumbFileSink(path) { ForceWriteBehind = true };

            try
            {
                sink.Open(sut.Size);
                sut.SetSink(sink);
                for (var i = 0; i < 20; i++)
                {
                    sut.Add(0, Info, "default", $"Entry {i}", null, true);
                }

                Assert.False(sink.Mapped);
                Assert.True(sink.WaitForWriteBehind(5000));
                CollectionAssert.AreEqual(sut.Snapshot(), ReadShared(path));
            }
            finally
            {
                sink.Close();
            }
        }

        [Test]
        public void SetSink_AfterAFailedWrite_ShouldCloseTheFailedFileSink()
        {
            var sut = Buffer();
            var sink = new BreadcrumbFileSink(Path.Combine(directory, Bsb1.FileName)) { ForceWriteBehind = true };
            sut.SetSink(sink);
            sink.FailWritesForTests(new IOException("disk full"));
            UnityEngine.TestTools.LogAssert.Expect(UnityEngine.LogType.Warning, new System.Text.RegularExpressions.Regex("will not include breadcrumbs.*disk full"));

            sut.Add(0, Info, "default", "Dropped from the file", null, true);
            Assert.True(sink.IsOpen);
            sut.SetSink(null);

            Assert.False(sink.IsOpen);
        }

        [Test]
        public void MemorySink_ShouldRegisterTheBlobUnderTheBreadcrumbsFileName()
        {
            var sut = Buffer();
            string name = null;
            var registered = (IntPtr.Zero, 0);

            sut.SetSink(new ReplayMemorySink((fileName, data, size) =>
            {
                name = fileName;
                registered = (data, size);
                return true;
            }, Bsb1.FileName));

            Assert.AreEqual("breadcrumbs.bsb", name);
            Assert.AreEqual((sut.Pointer, sut.Size), registered);
        }

        [Test]
        public void StoreWithNoFilter_ShouldNotAllocateForBreadcrumbsOrLogMessages()
        {
            BreadcrumbStore.ResetForTests();
            new BreadcrumbSettings { Enabled = true }.Apply();
            try
            {
                TestDelegate add = () =>
                {
                    BugSplatBreadcrumbs.Add("Clicked Play");
                    BugSplatBreadcrumbs.Add("Opened map", "ui", BugSplatBreadcrumbLevel.Info);
                    BreadcrumbStore.AddLogMessage("Texture has no mipmaps", UnityEngine.LogType.Warning);
                    BreadcrumbStore.AddLogMessage("Shader not found", UnityEngine.LogType.Error);
                };
                add();

                Assert.That(add, Is.Not.AllocatingGCMemory());
                Assert.AreEqual(8, Bsb1Reader.Read(BreadcrumbStore.Snapshot()).Entries.Sum(e => e.Repeat));
            }
            finally
            {
                BreadcrumbStore.ResetForTests();
            }
        }

        [Test]
        public void Add_HeldInBeforeAddWhileCaptureStops_ShouldNotBeWritten([Values] bool startsAgain)
        {
            BreadcrumbStore.ResetForTests();
            new BreadcrumbSettings { Enabled = true }.Apply();
            using var held = new ManualResetEventSlim();
            using var release = new ManualResetEventSlim();
            BreadcrumbStore.BeforeAdd = entry =>
            {
                if (entry.Message == "Held")
                {
                    held.Set();
                    release.Wait(5000);
                }

                return true;
            };
            try
            {
                BugSplatBreadcrumbs.Add("Before");
                var worker = Task.Run(() => BugSplatBreadcrumbs.Add("Held"));
                Assert.True(held.Wait(5000));

                // As Shutdown does, and then as the next Initialize does.
                BreadcrumbStore.Disable();
                if (startsAgain)
                {
                    new BreadcrumbSettings { Enabled = true }.Apply();
                }

                release.Set();
                Assert.True(worker.Wait(5000));
                BugSplatBreadcrumbs.Add("After");

                var expected = startsAgain ? new[] { "Before", "After" } : new[] { "Before" };
                CollectionAssert.AreEqual(expected, Bsb1Reader.Read(BreadcrumbStore.Buffer.Snapshot()).Entries.Select(e => e.Message).ToArray());
            }
            finally
            {
                BreadcrumbStore.ResetForTests();
            }
        }

        [Test]
        public void Add_HeldInBeforeAddWhileCaptureStops_ShouldNotCreateTheBuffer()
        {
            BreadcrumbStore.ResetForTests();
            new BreadcrumbSettings { Enabled = true }.Apply();
            using var held = new ManualResetEventSlim();
            using var release = new ManualResetEventSlim();
            BreadcrumbStore.BeforeAdd = entry =>
            {
                held.Set();
                release.Wait(5000);
                return true;
            };
            try
            {
                // The first breadcrumb of the run: the buffer is created when it is written, after BeforeAdd.
                var worker = Task.Run(() => BugSplatBreadcrumbs.Add("Held"));
                Assert.True(held.Wait(5000));
                Assert.IsNull(BreadcrumbStore.Buffer);

                BreadcrumbStore.Disable();
                release.Set();
                Assert.True(worker.Wait(5000));

                Assert.IsNull(BreadcrumbStore.Buffer);
            }
            finally
            {
                BreadcrumbStore.ResetForTests();
            }
        }

        [Test]
        public void AddReport_WhileBreadcrumbsOrReportsAreOff_ShouldNotAllocate([Values] bool breadcrumbs)
        {
            BreadcrumbStore.ResetForTests();
            new BreadcrumbSettings { Enabled = breadcrumbs, Reports = false }.Apply();
            try
            {
                TestDelegate add = () => BreadcrumbStore.AddReport("InvalidOperationException: the message");
                add();

                Assert.That(add, Is.Not.AllocatingGCMemory());
            }
            finally
            {
                BreadcrumbStore.ResetForTests();
            }
        }

        [Test]
        public void Add_ShouldNotAllocate()
        {
            var sut = new BreadcrumbBuffer(Bsb1.DefaultLanes, T0, Guid.NewGuid(), "unity", "1.2.3", () => T0);
            var data = new Dictionary<string, string> { { "scene", "Level1" } };
            TestDelegate add = () =>
            {
                sut.Add(0, Info, "navigation", "Scene loaded", data, true);
                sut.Add(0, Info, "navigation", "Scene loaded", data, true);
                sut.Add(0, Info, "ui", "Clicked Play", null, true);
                sut.Add(0, Warning, "log", "Texture has no mipmaps", null, true);
            };
            add();

            Assert.That(add, Is.Not.AllocatingGCMemory());
        }

        [Test]
        public void Add_Cost_ShouldBeAMemoryCopyEvenWithAFileSink()
        {
            const int calls = 20000;
            var memory = Buffer(slots: 256, size: 2048);
            var mapped = Buffer(slots: 256, size: 2048);
            var sink = new BreadcrumbFileSink(Path.Combine(directory, "mapped.bsb"));
            sink.Open(mapped.Size);
            mapped.SetSink(sink);

            var memoryNs = Measure(memory, calls);
            var mappedNs = Measure(mapped, calls);
            var writeNs = MeasureFileWrites(calls / 10);

            UnityEngine.Debug.Log($"Breadcrumb cost per call: {memoryNs:F0} ns in memory only, {mappedNs:F0} ns with the mapped file, versus {writeNs:F0} ns for one write call per breadcrumb.");
            Assert.True(sink.Mapped);
            Assert.Less(mappedNs, 50000);
        }

        static double Measure(BreadcrumbBuffer buffer, int calls)
        {
            for (var i = 0; i < 1000; i++)
            {
                buffer.Add(0, Info, "default", i % 2 == 0 ? "Warm up A" : "Warm up B", null, false);
            }

            var watch = Stopwatch.StartNew();
            for (var i = 0; i < calls; i++)
            {
                buffer.Add(0, Info, "default", "A breadcrumb of an ordinary length, about sixty bytes", null, false);
            }

            return watch.Elapsed.TotalMilliseconds * 1e6 / calls;
        }

        double MeasureFileWrites(int calls)
        {
            Directory.CreateDirectory(directory);
            var slot = new byte[2048];
            using (var file = new FileStream(Path.Combine(directory, "written.bsb"), FileMode.Create, FileAccess.ReadWrite, FileShare.ReadWrite))
            {
                file.SetLength(524480);
                var watch = Stopwatch.StartNew();
                for (var i = 0; i < calls; i++)
                {
                    file.Seek(192 + (i % 256) * 2048, SeekOrigin.Begin);
                    file.Write(slot, 0, slot.Length);
                    file.Flush();
                }

                return watch.Elapsed.TotalMilliseconds * 1e6 / calls;
            }
        }

        static byte[] ReadShared(string path)
        {
            using (var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            {
                var bytes = new byte[file.Length];
                var read = 0;
                while (read < bytes.Length)
                {
                    read += file.Read(bytes, read, bytes.Length - read);
                }

                return bytes;
            }
        }
    }
}
