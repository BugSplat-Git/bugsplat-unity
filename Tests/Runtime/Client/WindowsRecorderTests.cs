using BugSplatUnity.Runtime.Breadcrumbs;
using BugSplatUnity.Runtime.Client;
using BugSplatUnity.Runtime.Replay;
using BugSplatUnity.Runtime.Util;
using BugSplatUnity.RuntimeTests.Breadcrumbs;
using BugSplatUnity.RuntimeTests.Replay;
using NUnit.Framework;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using UnityEngine;
using UnityEngine.TestTools;

namespace BugSplatUnity.RuntimeTests.Client
{
    public class WindowsRecorderTests
    {
        sealed class FakeApi : IWindowsRecorderApi
        {
            // BugSplat.dll's clock starts at its own moment, so it never matches Unity's exactly.
            public const long ClockOffsetUs = 5_000_000;

            public readonly List<string> Calls = new List<string>();
            public readonly List<(string category, int level, string message, string data)> Breadcrumbs = new List<(string, int, string, string)>();
            public readonly List<(byte[] jpeg, uint width, uint height, long timeUs)> Frames = new List<(byte[], uint, uint, long)>();
            public Exception ClockError;
            public Exception AddError;
            public bool Accept = true;

            public bool SetBreadcrumbs(bool enabled, uint slots)
            {
                Calls.Add($"SetBreadcrumbs {enabled} {slots}");
                return Accept;
            }

            public bool AddBreadcrumb(string category, int level, string message, string dataJson)
            {
                if (AddError != null)
                {
                    throw AddError;
                }

                Breadcrumbs.Add((category, level, message, dataJson));
                return true;
            }

            public bool ReplayBegin(uint slotCount, uint slotCapacity, uint intervalMs, uint maxWidth, uint maxHeight)
            {
                Calls.Add($"ReplayBegin {slotCount} {slotCapacity} {intervalMs} {maxWidth} {maxHeight}");
                return Accept;
            }

            public bool ReplayAddFrame(IntPtr jpeg, int size, uint width, uint height, long captureTimeUs)
            {
                var copy = new byte[size];
                Marshal.Copy(jpeg, copy, 0, size);
                Frames.Add((copy, width, height, captureTimeUs));
                return true;
            }

            public void ReplayEnd() => Calls.Add("ReplayEnd");

            public long SessionClockUs()
            {
                if (ClockError != null)
                {
                    throw ClockError;
                }

                return SessionClock.NowUs() + ClockOffsetUs;
            }
        }

        BugSplatOptions options;
        string directory;
        FakeApi api;
        Func<BugSplatOptions, IReplaySink> originalReplaySink;
        Func<BugSplatOptions, IReplaySink> originalBreadcrumbSink;
        BugSplat.ReplaySupportCheck originalCheck;

        static bool Supported(out string reason)
        {
            reason = null;
            return true;
        }

        [SetUp]
        public void SetUp()
        {
            BugSplat.Shutdown();
            BreadcrumbStore.ResetForTests();
            options = ScriptableObject.CreateInstance<BugSplatOptions>();
            options.Database = "database";
            options.Application = "application";
            options.Version = "version";
            options.CaptureUnobservedTaskExceptions = false;
            options.CaptureBreadcrumbs = true;
            options.CaptureReplay = true;
            directory = Path.Combine(Path.GetTempPath(), "bugsplat-windows-recorder-tests", Guid.NewGuid().ToString("N"));
            BugSplat.ReplayDirectoryOverride = directory;
            BugSplat.BreadcrumbsDirectoryOverride = directory;

            api = new FakeApi();
            var recorder = new WindowsRecorder(api);
            originalCheck = BugSplat.IsReplaySupported;
            originalReplaySink = BugSplat.CreateNativeReplaySink;
            originalBreadcrumbSink = BugSplat.CreateNativeBreadcrumbSink;
            BugSplat.IsReplaySupported = Supported;
            BugSplat.CreateNativeReplaySink = _ => recorder.CreateReplaySink();
            BugSplat.CreateNativeBreadcrumbSink = _ => recorder.CreateBreadcrumbSink();
        }

        [TearDown]
        public void TearDown()
        {
            BugSplat.Shutdown();
            BugSplat.IsReplaySupported = originalCheck;
            BugSplat.CreateNativeReplaySink = originalReplaySink;
            BugSplat.CreateNativeBreadcrumbSink = originalBreadcrumbSink;
            BugSplat.ReplayDirectoryOverride = null;
            BugSplat.BreadcrumbsDirectoryOverride = null;
            BreadcrumbStore.ResetForTests();
            UnityEngine.Object.DestroyImmediate(options);
        }

        [Test]
        public void WithBothFeaturesOff_ShouldNotCallTheDll()
        {
            options.CaptureBreadcrumbs = false;
            options.CaptureReplay = false;
            api.ClockError = new EntryPointNotFoundException("BugSplat_SessionClockUs");

            BugSplat.CreateFromOptions(options);
            BugSplatBreadcrumbs.Add("ignored");

            Assert.IsEmpty(api.Calls);
            Assert.IsEmpty(api.Breadcrumbs);
        }

        [Test]
        public void Breadcrumbs_ShouldReachTheDllAndUnitysBufferWithoutAFile()
        {
            BugSplatBreadcrumbs.Add("before BugSplat starts");
            options.CaptureReplay = false;
            var sut = BugSplat.CreateFromOptions(options);

            BugSplatBreadcrumbs.Add("Opened inventory");
            BugSplatBreadcrumbs.Add("Purchase \"started\" \u00e9\U0001F600", null, BugSplatBreadcrumbLevel.Fatal,
                new Dictionary<string, string> { { "sku", "gems \"100\" \u00e9" }, { "none", null } });
            BreadcrumbStore.AddLogMessage("low disk", LogType.Warning);
            BreadcrumbStore.AddLogMessage("below the minimum level", LogType.Log);

            CollectionAssert.AreEqual(new[] { "SetBreadcrumbs True 256" }, api.Calls);
            CollectionAssert.AreEqual(new[]
            {
                ("default", 1, "Opened inventory", null),
                (null, 4, "Purchase \"started\" \u00e9\U0001F600", "{\"sku\":\"gems \\\"100\\\" \u00e9\",\"none\":\"\"}"),
                ("log", 2, "low disk", (string)null)
            }, api.Breadcrumbs);
            Assert.AreEqual(3, Bsb1Reader.Read(sut.GetBreadcrumbsSnapshot()).Entries.Count);
            Assert.IsNull(sut.BreadcrumbsFilePath);
            Assert.False(Directory.Exists(directory));
        }

        [Test]
        public void BeforeAdd_ShouldDecideWhatTheDllGets()
        {
            BugSplat.CreateFromOptions(options);
            BugSplatBreadcrumbs.BeforeAdd = entry =>
            {
                entry.Message = entry.Message.Replace("fred@bedrock.com", "[email]");
                return entry.Category != "secret";
            };

            BugSplatBreadcrumbs.Add("mailed fred@bedrock.com");
            BugSplatBreadcrumbs.Add("dropped", "secret");

            CollectionAssert.AreEqual(new[] { "mailed [email]" }, api.Breadcrumbs.Select(b => b.message));
        }

        [Test]
        public void RepeatedBreadcrumbs_ShouldEachReachTheDllWhichCountsThem()
        {
            var sut = BugSplat.CreateFromOptions(options);

            for (var i = 0; i < 3; i++)
            {
                BugSplatBreadcrumbs.Add("again");
            }

            Assert.AreEqual(3, api.Breadcrumbs.Count);
            Assert.AreEqual(3u, Bsb1Reader.Read(sut.GetBreadcrumbsSnapshot()).Entries.Single().Repeat);
        }

        [TestCase(1000, 20, 96, 640, "ReplayBegin 20 98304 1000 640 640")]
        [TestCase(0, 0, 0, 0, "ReplayBegin 1 4096 100 64 64")]
        [TestCase(5000, 500, 5000, 100000, "ReplayBegin 15 1048576 5000 4096 4096")]
        [TestCase(250, 500, 7, 101, "ReplayBegin 120 7168 250 101 101")]
        public void Replay_ShouldBeginWithTheClampedOptions(int intervalMs, int frames, int slotKB, int maxSize, string expected)
        {
            options.CaptureBreadcrumbs = false;
            options.ReplayIntervalMs = intervalMs;
            options.ReplayFrameCount = frames;
            options.ReplaySlotCapacityKB = slotKB;
            options.ReplayMaxSize = maxSize;

            BugSplat.CreateFromOptions(options);

            CollectionAssert.AreEqual(new[] { expected }, api.Calls);
        }

        [Test]
        public void Frames_ShouldReachTheDllOnItsOwnClockAndUnitysRingWithoutAFile()
        {
            options.ReplayFrameCount = 2;
            var sut = BugSplat.CreateFromOptions(options);
            var captured = SessionClock.NowUs() - 750_000;

            // The third frame reuses the first one's slot, which held a longer JPEG.
            sut.replay.Ring.Write(new byte[] { 0xFF, 0xD8, 1, 1, 1 }, 640, 360, captured);
            sut.replay.Ring.Write(new byte[] { 0xFF, 0xD8, 2 }, 640, 360, captured);
            sut.replay.Ring.Write(new byte[] { 0xFF, 0xD8, 3 }, 360, 640, captured);

            CollectionAssert.AreEqual(new byte[] { 0xFF, 0xD8, 1, 1, 1 }, api.Frames[0].jpeg);
            CollectionAssert.AreEqual(new byte[] { 0xFF, 0xD8, 2 }, api.Frames[1].jpeg);
            CollectionAssert.AreEqual(new byte[] { 0xFF, 0xD8, 3 }, api.Frames[2].jpeg);
            Assert.AreEqual((360u, 640u), (api.Frames[2].width, api.Frames[2].height));
            foreach (var frame in api.Frames)
            {
                Assert.AreEqual(captured + FakeApi.ClockOffsetUs, frame.timeUs, 100_000);
            }

            Assert.AreEqual(2, Bsr1Reader.Read(sut.GetReplaySnapshot()).Frames.Count);
            Assert.IsNull(sut.ReplayFilePath);
            Assert.False(Directory.Exists(directory));
        }

        [Test]
        public void WithoutTheExports_ShouldWarnOnceAndKeepUnitysOwnBuffers()
        {
            api.ClockError = new EntryPointNotFoundException("BugSplat_SessionClockUs");

            LogAssert.Expect(LogType.Warning, WindowsRecorder.ExportsMissingMessage);
            BugSplat.CreateFromOptions(options);
            var sut = BugSplat.CreateFromOptions(options);
            BugSplatBreadcrumbs.Add("kept");
            sut.replay.Ring.Write(new byte[] { 0xFF, 0xD8, 1 }, 4, 2, SessionClock.NowUs());

            LogAssert.NoUnexpectedReceived();
            Assert.IsEmpty(api.Calls);
            Assert.IsEmpty(api.Breadcrumbs);
            Assert.IsEmpty(api.Frames);
            Assert.AreEqual(1, Bsb1Reader.Read(sut.GetBreadcrumbsSnapshot()).Entries.Count);
            Assert.AreEqual(1, Bsr1Reader.Read(sut.GetReplaySnapshot()).Frames.Count);
            Assert.False(Directory.Exists(directory));
        }

        [Test]
        public void WithoutTheDll_ShouldLeaveTheWarningToTheNativeReporter()
        {
            api.ClockError = new DllNotFoundException("BugSplat");

            BugSplat.CreateFromOptions(options);

            LogAssert.NoUnexpectedReceived();
            Assert.IsEmpty(api.Calls);
        }

        [Test]
        public void WhenTheDllRefuses_ShouldWarnAndKeepUnitysOwnBuffers()
        {
            api.Accept = false;

            LogAssert.Expect(LogType.Warning, new Regex("will not include breadcrumbs: BugSplat.dll could not turn breadcrumbs on"));
            LogAssert.Expect(LogType.Warning, new Regex("will not include replay: BugSplat.dll could not start a replay recording"));
            var sut = BugSplat.CreateFromOptions(options);
            BugSplatBreadcrumbs.Add("kept");
            sut.replay.Ring.Write(new byte[] { 0xFF, 0xD8, 1 }, 4, 2, SessionClock.NowUs());

            Assert.IsEmpty(api.Breadcrumbs);
            Assert.IsEmpty(api.Frames);
            Assert.AreEqual(1, Bsb1Reader.Read(sut.GetBreadcrumbsSnapshot()).Entries.Count);
        }

        [Test]
        public void AddBreadcrumb_ThatThrows_ShouldWarnOnceAndNotReachTheGame()
        {
            var sut = BugSplat.CreateFromOptions(options);
            api.AddError = new EntryPointNotFoundException("BugSplat_AddBreadcrumbEx");

            LogAssert.Expect(LogType.Warning, new Regex("will not include breadcrumbs: BugSplat_AddBreadcrumbEx"));
            BugSplatBreadcrumbs.Add("one");
            BugSplatBreadcrumbs.Add("two");

            LogAssert.NoUnexpectedReceived();
            Assert.AreEqual(2, Bsb1Reader.Read(sut.GetBreadcrumbsSnapshot()).Entries.Count);
        }

        [Test]
        public void Shutdown_ShouldStopBothRecordings()
        {
            var ring = BugSplat.Initialize(options).replay.Ring;
            api.Calls.Clear();

            BugSplat.Shutdown();
            api.Breadcrumbs.Clear();
            BugSplatBreadcrumbs.Add("late");
            ring.Write(new byte[] { 0xFF, 0xD8, 1 }, 4, 2, SessionClock.NowUs());

            CollectionAssert.AreEqual(new[] { "ReplayEnd", "SetBreadcrumbs False 0" }, api.Calls);
            Assert.IsEmpty(api.Breadcrumbs);
            Assert.IsEmpty(api.Frames);
        }

        [Test]
        public void Initialize_WithBreadcrumbsOff_ShouldTurnOffAnEarlierClientsRecording()
        {
            options.CaptureReplay = false;
            BugSplat.CreateFromOptions(options);

            options.CaptureBreadcrumbs = false;
            BugSplat.Initialize(options);

            CollectionAssert.AreEqual(new[] { "SetBreadcrumbs True 256", "SetBreadcrumbs False 0" }, api.Calls);
        }
    }
}
