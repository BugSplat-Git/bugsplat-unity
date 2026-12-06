using BugSplatUnity.Runtime.Replay;
using NUnit.Framework;
using System;
using System.IO;
using System.Linq;

namespace BugSplatUnity.RuntimeTests.Replay
{
    public class SessionReplayRingTests
    {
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

        static DateTime At(int second, int millisecond = 0)
        {
            return new DateTime(2026, 12, 5, 14, 3, second, millisecond, DateTimeKind.Utc);
        }

        static byte[] Jpeg(int id)
        {
            return new byte[] { 0xFF, 0xD8, (byte)id, 0xFF, 0xD9 };
        }

        [Test]
        public void FrameFileName_ShouldBeTwoDigitsZeroBased()
        {
            Assert.AreEqual("bugsplat-replay-00.jpg", SessionReplayRing.FrameFileName(0));
            Assert.AreEqual("bugsplat-replay-07.jpg", SessionReplayRing.FrameFileName(7));
            Assert.AreEqual("bugsplat-replay-19.jpg", SessionReplayRing.FrameFileName(19));
        }

        [Test]
        public void FixedPaths_ShouldListManifestAndEveryFixedSlot()
        {
            var sut = new SessionReplayRing(directory, 20, 1000);

            var names = sut.FixedPaths().Select(Path.GetFileName).ToList();

            Assert.AreEqual(21, names.Count);
            Assert.AreEqual("bugsplat-replay.json", names[0]);
            Assert.AreEqual("bugsplat-replay-00.jpg", names[1]);
            Assert.AreEqual("bugsplat-replay-19.jpg", names[20]);
            Assert.That(sut.FixedPaths(), Has.All.StartsWith(directory));
        }

        [Test]
        public void Manifest_WhenEmpty_ShouldListNoFrames()
        {
            var sut = new SessionReplayRing(directory, 20, 1000);

            Assert.AreEqual("{\"version\":1,\"sdk\":\"unity\",\"intervalMs\":1000,\"width\":0,\"height\":0,\"frames\":[]}", sut.BuildManifest());
        }

        [Test]
        public void Write_ShouldWriteFrameAndManifestWithMillisecondUtcTimestamp()
        {
            var sut = new SessionReplayRing(directory, 20, 1000);
            sut.Reset();

            sut.Write(Jpeg(1), 640, 360, At(11, 250));

            CollectionAssert.AreEqual(Jpeg(1), File.ReadAllBytes(Path.Combine(directory, "bugsplat-replay-00.jpg")));
            Assert.AreEqual(
                "{\"version\":1,\"sdk\":\"unity\",\"intervalMs\":1000,\"width\":640,\"height\":360,\"frames\":[{\"file\":\"bugsplat-replay-00.jpg\",\"timestamp\":\"2026-12-05T14:03:11.250Z\"}]}",
                File.ReadAllText(Path.Combine(directory, "bugsplat-replay.json")));
        }

        [Test]
        public void Write_ShouldLeaveNoTempFiles()
        {
            var sut = new SessionReplayRing(directory, 3, 1000);
            sut.Reset();

            for (var i = 0; i < 5; i++)
            {
                sut.Write(Jpeg(i), 4, 2, At(i));
            }

            Assert.IsEmpty(Directory.GetFiles(directory, "*.tmp"));
            Assert.AreEqual(4, Directory.GetFiles(directory).Length);
        }

        [Test]
        public void Write_WhenRingWraps_ShouldReuseSlotsAndListOldestFirst()
        {
            var sut = new SessionReplayRing(directory, 3, 1000);
            sut.Reset();

            for (var i = 0; i < 5; i++)
            {
                sut.Write(Jpeg(i), 4, 2, At(i));
            }

            var manifest = File.ReadAllText(Path.Combine(directory, "bugsplat-replay.json"));
            StringAssert.Contains(
                "\"frames\":[" +
                "{\"file\":\"bugsplat-replay-02.jpg\",\"timestamp\":\"2026-12-05T14:03:02.000Z\"}," +
                "{\"file\":\"bugsplat-replay-00.jpg\",\"timestamp\":\"2026-12-05T14:03:03.000Z\"}," +
                "{\"file\":\"bugsplat-replay-01.jpg\",\"timestamp\":\"2026-12-05T14:03:04.000Z\"}]",
                manifest);
            CollectionAssert.AreEqual(Jpeg(3), File.ReadAllBytes(Path.Combine(directory, "bugsplat-replay-00.jpg")));
            CollectionAssert.AreEqual(Jpeg(4), File.ReadAllBytes(Path.Combine(directory, "bugsplat-replay-01.jpg")));
            CollectionAssert.AreEqual(Jpeg(2), File.ReadAllBytes(Path.Combine(directory, "bugsplat-replay-02.jpg")));
        }

        [Test]
        public void Reset_ShouldRemoveAPreviousRunsFramesAndManifest()
        {
            Directory.CreateDirectory(directory);
            File.WriteAllBytes(Path.Combine(directory, "bugsplat-replay-00.jpg"), Jpeg(9));
            File.WriteAllBytes(Path.Combine(directory, "bugsplat-replay-42.jpg"), Jpeg(9));
            File.WriteAllText(Path.Combine(directory, "bugsplat-replay.json"), "{}");
            File.WriteAllText(Path.Combine(directory, "unrelated.txt"), "keep");
            var sut = new SessionReplayRing(directory, 20, 1000);

            sut.Reset();

            CollectionAssert.AreEqual(new[] { "unrelated.txt" }, Directory.GetFiles(directory).Select(Path.GetFileName).ToArray());
            Assert.IsEmpty(sut.CurrentPaths());
        }

        [Test]
        public void CurrentPaths_WhenNothingWrittenThisRun_ShouldNotListAPreviousRunsFiles()
        {
            Directory.CreateDirectory(directory);
            File.WriteAllBytes(Path.Combine(directory, "bugsplat-replay-00.jpg"), Jpeg(9));
            File.WriteAllText(Path.Combine(directory, "bugsplat-replay.json"), "{}");
            var sut = new SessionReplayRing(directory, 20, 1000);

            Assert.IsEmpty(sut.CurrentPaths());
            Assert.IsEmpty(sut.CopyTo(Path.Combine(directory, "copy")));
        }

        [Test]
        public void CurrentPaths_ShouldListManifestThenFramesOldestFirst()
        {
            var sut = new SessionReplayRing(directory, 2, 500);
            sut.Reset();
            sut.Write(Jpeg(1), 8, 6, At(1));
            sut.Write(Jpeg(2), 8, 6, At(2));
            sut.Write(Jpeg(3), 8, 6, At(3));

            CollectionAssert.AreEqual(
                new[] { "bugsplat-replay.json", "bugsplat-replay-01.jpg", "bugsplat-replay-00.jpg" }.Select(n => Path.Combine(directory, n)).ToArray(),
                sut.CurrentPaths());
        }

        [Test]
        public void CopyTo_ShouldCopyManifestThenFramesOldestFirstUnderTheirOwnNames()
        {
            var sut = new SessionReplayRing(directory, 2, 500);
            sut.Reset();
            sut.Write(Jpeg(1), 8, 6, At(1));
            sut.Write(Jpeg(2), 8, 6, At(2));
            sut.Write(Jpeg(3), 8, 6, At(3));
            var destination = Path.Combine(directory, "copy");

            var copies = sut.CopyTo(destination);

            CollectionAssert.AreEqual(
                new[] { "bugsplat-replay.json", "bugsplat-replay-01.jpg", "bugsplat-replay-00.jpg" }.Select(n => Path.Combine(destination, n)).ToArray(),
                copies);
            Assert.AreEqual(File.ReadAllText(Path.Combine(directory, "bugsplat-replay.json")), File.ReadAllText(copies[0]));
            CollectionAssert.AreEqual(Jpeg(2), File.ReadAllBytes(copies[1]));
            CollectionAssert.AreEqual(Jpeg(3), File.ReadAllBytes(copies[2]));
        }

        [Test]
        public void CopyTo_WhenAFrameFileWasRemoved_ShouldLeaveItOutOfFilesAndManifest()
        {
            var sut = new SessionReplayRing(directory, 3, 1000);
            sut.Reset();
            sut.Write(Jpeg(1), 4, 2, At(1));
            sut.Write(Jpeg(2), 4, 2, At(2));
            File.Delete(Path.Combine(directory, "bugsplat-replay-00.jpg"));

            var copies = sut.CopyTo(Path.Combine(directory, "copy"));

            CollectionAssert.AreEqual(
                new[] { "bugsplat-replay.json", "bugsplat-replay-01.jpg" },
                copies.Select(Path.GetFileName).ToArray());
            StringAssert.DoesNotContain("bugsplat-replay-00.jpg", File.ReadAllText(copies[0]));
        }

        [Test]
        public void Constructor_ShouldRejectFrameCountsThatDoNotFitTwoDigits()
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => new SessionReplayRing(directory, 0, 1000));
            Assert.Throws<ArgumentOutOfRangeException>(() => new SessionReplayRing(directory, 101, 1000));
        }

        [Test]
        public void Settings_ShouldClampToUsableValues()
        {
            var sut = new SessionReplaySettings(10, 500, 1);

            Assert.AreEqual(SessionReplaySettings.MinIntervalMs, sut.IntervalMs);
            Assert.AreEqual(SessionReplayRing.MaxFrameCount, sut.FrameCount);
            Assert.AreEqual(SessionReplaySettings.MinMaxSize, sut.MaxSize);
        }

        [TestCase(20, 0, 24, 20)]
        [TestCase(20, 1, 24, 20)]
        [TestCase(20, 3, 24, 20)]
        [TestCase(20, 4, 24, 19)]
        [TestCase(100, 1, 24, 22)]
        [TestCase(20, 22, 24, 1)]
        [TestCase(20, 23, 24, 0)]
        [TestCase(20, 30, 24, -7)]
        public void FitFrameCount_ShouldLeaveRoomForOtherAttachmentsAndTheManifest(int frameCount, int otherAttachments, int limit, int expected)
        {
            Assert.AreEqual(expected, SessionReplaySettings.FitFrameCount(frameCount, otherAttachments, limit));
        }

        [TestCase(1920, 1080, 640, 640, 360)]
        [TestCase(1080, 2400, 640, 288, 640)]
        [TestCase(320, 200, 640, 320, 200)]
        [TestCase(0, 1080, 640, 0, 0)]
        public void ScaleToFit_ShouldKeepAspectWithLongEdgeAtMostMaxSize(int width, int height, int maxSize, int expectedWidth, int expectedHeight)
        {
            var (scaledWidth, scaledHeight) = SessionReplaySettings.ScaleToFit(width, height, maxSize);

            Assert.AreEqual(expectedWidth, scaledWidth);
            Assert.AreEqual(expectedHeight, scaledHeight);
        }
    }
}
