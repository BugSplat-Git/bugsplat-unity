using BugSplatUnity.Runtime.Client;
using BugSplatUnity.Runtime.Native;
using BugSplatUnity.Runtime.Replay;
using NUnit.Framework;
using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.TestTools;

namespace BugSplatUnity.RuntimeTests.Replay
{
    public class ReplayTests
    {
        BugSplatOptions options;
        FakeNativeRings rings;
        INativeRings originalRings;
        BugSplat.ReplaySupportCheck originalCheck;

        [SetUp]
        public void SetUp()
        {
            BugSplat.Shutdown();
            options = ScriptableObject.CreateInstance<BugSplatOptions>();
            options.Database = "database";
            options.Application = "application";
            options.Version = "version";
            originalRings = NativeRings.Rings;
            originalCheck = BugSplat.IsReplaySupported;
            BugSplat.IsReplaySupported = (out string reason) =>
            {
                reason = null;
                return true;
            };
            rings = new FakeNativeRings();
        }

        [TearDown]
        public void TearDown()
        {
            BugSplat.Shutdown();
            BugSplat.IsReplaySupported = originalCheck;
            NativeRings.ResetForTests(originalRings);
            UnityEngine.Object.DestroyImmediate(options);
        }

        BugSplat CreateWithNative()
        {
            var sut = BugSplat.CreateFromOptions(options);
            NativeRings.ResetForTests(rings);
            NativeRings.Started(true, true);
            return sut;
        }

        static ReplayCapture Capture() => new ReplayCapture(new ReplaySettings(500, 30, 64, 800));

        [Test]
        public void CreateFromOptions_ByDefault_ShouldLeaveReplayOff()
        {
            var sut = BugSplat.CreateFromOptions(options);

            Assert.False(options.CaptureReplay);
            Assert.False(sut.ReplayEnabled);
            Assert.False(sut.ReplayPaused);
            Assert.AreEqual(IntPtr.Zero, sut.ReplayBuffer);
            Assert.AreEqual(0, sut.ReplayBufferSize);
            Assert.IsNull(sut.ReplayFilePath);
            Assert.IsNull(sut.GetReplaySnapshot());
            Assert.DoesNotThrow(() => sut.PauseReplay());
        }

        [Test]
        public void Constructor_ShouldLeaveReplayOff()
        {
            var sut = new BugSplat("database", "application", "version", false, false);

            Assert.False(sut.ReplayEnabled);
            Assert.AreEqual(IntPtr.Zero, sut.ReplayBuffer);
            Assert.IsNull(sut.ReplayFilePath);
            Assert.IsNull(sut.GetReplaySnapshot());
        }

        [Test]
        public void CreateFromOptions_WithoutNativeCrashReporting_ShouldLeaveReplayOff()
        {
            options.CaptureReplay = true;

            var sut = BugSplat.CreateFromOptions(options);

            LogAssert.Expect(LogType.Log, "BugSplat info: replay is off because native crash reporting is not running.");
            Assert.False(sut.ReplayEnabled);
        }

        [Test]
        public void CreateFromOptions_WhenUnsupported_ShouldLeaveReplayOff()
        {
            options.CaptureReplay = true;
            BugSplat.IsReplaySupported = (out string reason) =>
            {
                reason = "batch mode has no frames to capture";
                return false;
            };

            var sut = BugSplat.CreateFromOptions(options);

            LogAssert.Expect(LogType.Log, "BugSplat info: replay is off because batch mode has no frames to capture.");
            Assert.False(sut.ReplayEnabled);
        }

        [Test]
        public void UseReplay_ShouldBeginANativeRecordingWithTheSettings()
        {
            var sut = CreateWithNative();

            sut.UseReplay(Capture());

            Assert.True(sut.ReplayEnabled);
            Assert.AreEqual((30u, 64u * 1024, 500u, 800u, 800u), rings.Begins[0]);
        }

        [Test]
        public void UseReplay_WhenTheLibraryLacksReplay_ShouldLeaveItOff()
        {
            rings.Replay = false;
            var sut = CreateWithNative();

            sut.UseReplay(Capture());

            LogAssert.Expect(LogType.Log, "BugSplat info: replay is off because the native library in this player does not support it.");
            Assert.False(sut.ReplayEnabled);
            Assert.IsEmpty(rings.Begins);
        }

        [Test]
        public void UseReplay_WhenTheNativeRecordingDoesNotStart_ShouldLeaveItOff()
        {
            rings.ReplayBeginResult = (int)BugSplatNative.Result.InvalidArgument;
            var sut = CreateWithNative();

            sut.UseReplay(Capture());

            LogAssert.Expect(LogType.Log, "BugSplat info: replay is off because the native library could not start it (InvalidArgument).");
            Assert.False(sut.ReplayEnabled);
        }

        [Test]
        public void AddFrame_ShouldHandTheEncodedFrameAndItsCaptureTimeToTheNativeSdk()
        {
            NativeRings.ResetForTests(rings);
            NativeRings.Started(true, true);
            var captured = NativeRings.SessionClockUs();
            rings.Clock += 250_000;

            var result = NativeRings.AddFrame(new byte[] { 0xFF, 0xD8, 1, 2 }, 640, 360, captured);

            Assert.AreEqual(BugSplatNative.Result.Ok, result);
            Assert.AreEqual((4, 640, 360, 1_700_000_000_000_000L), rings.Frames[0]);
        }

        [Test]
        public void SessionClockUs_WhenReplayIsOff_ShouldBeZeroSoTheNativeSdkStampsTheFrameNow()
        {
            rings.Replay = false;
            NativeRings.ResetForTests(rings);
            NativeRings.Started(true, true);

            Assert.AreEqual(0, NativeRings.SessionClockUs());
        }

        [Test]
        public void PauseAndResume_ShouldToggleReplayPaused()
        {
            var sut = CreateWithNative();
            sut.UseReplay(Capture());

            sut.PauseReplay();
            Assert.True(sut.ReplayPaused);
            sut.ResumeReplay();
            Assert.False(sut.ReplayPaused);
        }

        [Test]
        public void ReplayBuffer_ShouldBeTheNativeLiveRegion()
        {
            var sut = CreateWithNative();
            sut.UseReplay(Capture());
            rings.ReplayRegion = new byte[] { 1, 2, 3, 4 };

            Assert.AreEqual(rings.RegionPointer, sut.ReplayBuffer);
            Assert.AreEqual(4, sut.ReplayBufferSize);
            Assert.IsNull(sut.ReplayFilePath);
        }

        [Test]
        public void GetReplaySnapshot_ShouldCopyTheNativeRegion()
        {
            var sut = CreateWithNative();
            sut.UseReplay(Capture());
            rings.ReplayRegion = new byte[] { 1, 2, 3, 4 };

            CollectionAssert.AreEqual(new byte[] { 1, 2, 3, 4 }, sut.GetReplaySnapshot());
        }

        [Test]
        public void GetReplaySnapshot_WhenTheRegionGrowsBetweenCalls_ShouldAskAgain()
        {
            var sut = CreateWithNative();
            sut.UseReplay(Capture());
            rings.ReplayRegion = new byte[] { 1, 2 };
            rings.RegionAfterSizeQuery = new byte[] { 1, 2, 3, 4, 5 };

            CollectionAssert.AreEqual(new byte[] { 1, 2, 3, 4, 5 }, sut.GetReplaySnapshot());
            Assert.AreEqual(3, rings.SnapshotCalls);
        }

        [Test]
        public void ReplayMembers_WhenReplayIsOff_ShouldReturnNothing()
        {
            var sut = CreateWithNative();
            rings.ReplayRegion = new byte[] { 1, 2, 3, 4 };

            Assert.AreEqual(IntPtr.Zero, sut.ReplayBuffer);
            Assert.AreEqual(0, sut.ReplayBufferSize);
            Assert.IsNull(sut.GetReplaySnapshot());
        }

        [Test]
        public void ReplayMembers_WhenTheNativeLibraryHasNoRegion_ShouldReturnNothing()
        {
            var sut = CreateWithNative();
            sut.UseReplay(Capture());

            Assert.AreEqual(IntPtr.Zero, sut.ReplayBuffer);
            Assert.AreEqual(0, sut.ReplayBufferSize);
            Assert.IsNull(sut.GetReplaySnapshot());
        }

        [Test]
        public void ReplayMembers_WhenTheNativeLibraryPredatesThem_ShouldReturnNothing()
        {
            var sut = CreateWithNative();
            sut.UseReplay(Capture());
            rings.ReplayRegion = new byte[] { 1, 2, 3, 4 };
            rings.ThrowFromRegions = new EntryPointNotFoundException("bugsplat_replay_buffer");

            Assert.AreEqual(IntPtr.Zero, sut.ReplayBuffer);
            Assert.AreEqual(0, sut.ReplayBufferSize);
            Assert.IsNull(sut.GetReplaySnapshot());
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
            Assert.AreEqual(15, huge.FrameCount);
            Assert.LessOrEqual(ReplaySettings.TotalSize(huge.FrameCount, huge.SlotCapacity), 16 * 1024 * 1024);
            Assert.AreEqual(ReplaySettings.MaxMaxSize, huge.MaxSize);
            Assert.AreEqual(20, defaults.FrameCount);
            Assert.AreEqual(96 * 1024, defaults.SlotCapacity);
            Assert.AreEqual(120, new ReplaySettings(1000, 500, 96, 640).FrameCount);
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
